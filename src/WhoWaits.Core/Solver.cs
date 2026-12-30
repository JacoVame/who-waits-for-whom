using System.Threading.Tasks.Dataflow;

namespace WhoWaits.Core;

public static class Solver
{
    /// <summary>Advances the field to level <c>Levels - 1</c>, which is where the result is found.</summary>
    public static async Task RunAsync(WaveProblem p, WaveField f, Strategy strategy, CancellationToken ct = default)
    {
        await (strategy switch
        {
            Serial s => Task.Run(() => RunSerial(p, f, s, ct), ct),
            Bands b => Task.Run(() => RunBands(p, f, b, ct), ct),
            TimeTiles t => Task.Run(() => RunTimeTiles(p, f, t, ct), ct),
            Actors a => RunActorsAsync(p, f, a, ct),
        }).ConfigureAwait(false);
    }

    private static void RunSerial(WaveProblem p, WaveField f, Serial s, CancellationToken ct)
    {
        for (var level = 2; level < p.Levels; level++)
        {
            ct.ThrowIfCancellationRequested();
            if (s.AgainstTheGrain)
            {
                Kernel.AgainstTheGrain(f, p.Lambda2, level);
            }
            else
            {
                Kernel.Rows(f, p.Lambda2, level, 1, f.Points - 1, s.Simd);
            }
        }
    }

    private static void RunBands(WaveProblem p, WaveField f, Bands b, CancellationToken ct)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = b.Workers, CancellationToken = ct };
        for (var level = 2; level < p.Levels; level++)
        {
            var current = level;
            Parallel.For(0, b.Workers, options, w =>
            {
                var (from, to) = Split(f.Points - 2, b.Workers, w);
                Kernel.Rows(f, p.Lambda2, current, from + 1, to + 1, simd: true);
            });
        }
    }

    /// <summary>
    /// Split tiling. Phase 1: every tile shrinks by one row per step on its inner sides, so tiles never
    /// read each other's unfinished rows. Phase 2: the gaps left at the seams are filled, growing by one row per step.
    /// </summary>
    private static void RunTimeTiles(WaveProblem p, WaveField f, TimeTiles t, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(t.Depth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(t.Height, 2 * t.Depth);

        var rows = f.Points - 2;
        var tiles = Math.Max(1, rows / t.Height);
        var depthLimit = tiles == 1 ? int.MaxValue : t.Depth;
        var options = new ParallelOptions { MaxDegreeOfParallelism = t.Workers, CancellationToken = ct };

        for (var level = 2; level < p.Levels;)
        {
            var first = level;
            var depth = Math.Min(depthLimit, p.Levels - level);

            Parallel.For(0, tiles, options, k =>
            {
                var (from, to) = Split(rows, tiles, k);
                for (var s = 0; s < depth; s++)
                {
                    var top = k == 0 ? from : from + s;
                    var bottom = k == tiles - 1 ? to : to - s;
                    Kernel.Rows(f, p.Lambda2, first + s, top + 1, bottom + 1, simd: true);
                }
            });

            Parallel.For(1, tiles, options, k =>
            {
                var seam = Split(rows, tiles, k).From;
                for (var s = 1; s < depth; s++)
                {
                    Kernel.Rows(f, p.Lambda2, first + s, seam - s + 1, seam + s + 1, simd: true);
                }
            });

            level += depth;
        }
    }

    /// <summary>
    /// The heir of MPI_SEND / MPI_RECV. Each band is an ActionBlock that owns its rows. Messages carry
    /// permission, not data: "your neighbour has completed level n". The rows stay where they are.
    /// </summary>
    private static async Task RunActorsAsync(WaveProblem p, WaveField f, Actors a, CancellationToken ct)
    {
        var rows = f.Points - 2;
        var count = Math.Clamp(a.Workers * a.BandsPerWorker, 1, rows);
        var gate = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, a.Workers);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var options = new ExecutionDataflowBlockOptions
        {
            TaskScheduler = gate.ConcurrentScheduler,
            CancellationToken = stop.Token,
        };

        var blocks = new ActionBlock<Completed>[count];
        for (var b = 0; b < count; b++)
        {
            var me = b;
            var (from, to) = Split(rows, count, me);

            // Touched only by this block, which handles one message at a time.
            var mine = 1;
            var above = me == 0 ? int.MaxValue : 1;
            var below = me == count - 1 ? int.MaxValue : 1;

            blocks[me] = new ActionBlock<Completed>(message =>
            {
                if (message.Band < me)
                {
                    above = message.Level;
                }
                else if (message.Band > me)
                {
                    below = message.Level;
                }

                // Level n needs the neighbours at level n - 1. They cannot run further ahead and
                // overwrite it, because they are waiting for this band in turn.
                while (mine < p.Levels - 1 && above >= mine && below >= mine)
                {
                    mine++;
                    Kernel.Rows(f, p.Lambda2, mine, from + 1, to + 1, simd: true);
                    if (me > 0)
                    {
                        blocks[me - 1].Post(new(me, mine));
                    }

                    if (me < count - 1)
                    {
                        blocks[me + 1].Post(new(me, mine));
                    }
                }

                if (mine == p.Levels - 1)
                {
                    blocks[me].Complete();
                }
            }, options);
        }

        for (var b = 0; b < count; b++)
        {
            blocks[b].Post(new(b, 1));
        }

        // If one band faults, its neighbours would wait forever: cancel them all.
        var all = Task.WhenAll(blocks.Select(x => x.Completion));
        foreach (var block in blocks)
        {
            _ = block.Completion.ContinueWith(_ => stop.Cancel(), CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        await all.ConfigureAwait(false);
    }

    /// <summary>Spreads the remainder one row each, instead of giving it all to the last worker as calc_limit did.</summary>
    public static (int From, int To) Split(int length, int parts, int index)
    {
        var (size, rest) = Math.DivRem(length, parts);
        var from = (index * size) + Math.Min(index, rest);
        return (from, from + size + (index < rest ? 1 : 0));
    }

    private readonly record struct Completed(int Band, int Level);
}
