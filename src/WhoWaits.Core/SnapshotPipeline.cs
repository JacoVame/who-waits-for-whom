using System.Threading.Tasks.Dataflow;

namespace WhoWaits.Core;

public sealed record Residual(int Level, double Time, float Numeric, float Exact, float MaxError);

/// <summary>
/// Where Dataflow earns its keep: coarse, independent stages with back-pressure.
/// The solver produces fields, several workers compare them with the exact solution, one consumer writes in order.
/// </summary>
public static class SnapshotPipeline
{
    public static async Task RunAsync(WaveProblem p, IReadOnlySet<int> levels, Action<Residual> write, CancellationToken ct = default)
    {
        // A consumer that fails must stop the producer, or SendAsync would wait forever on a full pipeline.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var compare = new TransformBlock<(int Level, float[] Field), Residual>(
            s => Compare(p, s.Level, s.Field),
            new ExecutionDataflowBlockOptions
            {
                BoundedCapacity = 4, // Memory stays bounded: a slow consumer slows the solver down.
                MaxDegreeOfParallelism = Environment.ProcessorCount,
                EnsureOrdered = true,
                CancellationToken = stop.Token,
            });
        var sink = new ActionBlock<Residual>(write, new ExecutionDataflowBlockOptions { BoundedCapacity = 4, CancellationToken = stop.Token });
        compare.LinkTo(sink, new DataflowLinkOptions { PropagateCompletion = true });

        var all = Task.WhenAll(compare.Completion, sink.Completion);
        foreach (var completion in new[] { compare.Completion, sink.Completion })
        {
            _ = completion.ContinueWith(_ => stop.Cancel(), CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        try
        {
            using var field = new WaveField(p);
            for (var level = 0; level < p.Levels; level++)
            {
                stop.Token.ThrowIfCancellationRequested();
                if (level >= 2)
                {
                    Kernel.Rows(field, p.Lambda2, level, 1, field.Points - 1, simd: true);
                }

                if (levels.Contains(level))
                {
                    await compare.SendAsync((level, Copy(field, level)), stop.Token).ConfigureAwait(false);
                }
            }

            compare.Complete();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // A stage has failed. Awaiting the pipeline below throws the original exception.
        }

        await all.ConfigureAwait(false);
    }

    public static float[] Copy(WaveField f, int level)
    {
        var copy = new float[f.Points * f.Points];
        for (var i = 0; i < f.Points; i++)
        {
            f.ReadRow(level, i).CopyTo(copy.AsSpan(i * f.Points));
        }

        return copy;
    }

    public static Residual Compare(WaveProblem p, int level, float[] field)
    {
        var n = p.Cells + 1;
        var t = p.TimeOf(level);
        var cos = Math.Cos(2 * Math.PI * t);
        var worst = 0d;
        for (var i = 0; i < n; i++)
        {
            var sx = Math.Sin(Math.PI * i * p.Dx);
            for (var j = 0; j < n; j++)
            {
                worst = Math.Max(worst, Math.Abs(field[(i * n) + j] - (sx * Math.Sin(Math.PI * j * p.Dx) * cos)));
            }
        }

        // The point (1/2, 1/2) is a crest: there the exact solution is just cos(2 pi t).
        var quarter = n / 4;
        return new(level, t, field[(quarter * n) + quarter], (float)cos, (float)worst);
    }
}
