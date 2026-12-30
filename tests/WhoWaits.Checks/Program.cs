using System.Globalization;
using System.Runtime.InteropServices;
using WhoWaits.Core;
using WhoWaits.Messages;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
    failures += ok ? 0 : 1;
}

// Every strategy must give the same bits as the plain scalar loop.
foreach (var (cells, levels) in new[] { (2, 5), (17, 40), (100, 118), (257, 90), (1000, 500) })
{
    var p = new WaveProblem(cells, levels, firstStep: FirstStep.Copy2005);
    var reference = await SolveAsync(p, new Serial(Simd: false));
    Strategy[] all =
    [
        new Serial(), new Serial(Simd: false, AgainstTheGrain: true),
        new Bands(1), new Bands(3), new Bands(16),
        new TimeTiles(2), new TimeTiles(4, Depth: 5, Height: 10), new TimeTiles(3, Depth: 1, Height: 2),
        new Actors(1), new Actors(2), new Actors(4, BandsPerWorker: 5),
    ];
    foreach (var s in all)
    {
        var got = await SolveAsync(p, s);
        Check($"{cells,4} cells, {levels,3} levels, {s.Describe()}",
            MemoryMarshal.AsBytes(got.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(reference.AsSpan())));
    }
}

// Processes that only exchange messages must reach the same bits, whatever choices they make.
{
    var p = new WaveProblem(100, 118, firstStep: FirstStep.Copy2005);
    var reference = await SolveAsync(p, new Serial(Simd: false));
    Choices[] choices =
    [
        Choices.Of2005,
        Choices.Repaired,
        new(Walk.AlongTheRows, TurnPage.CopyWholeGrid, FirstCall.EverybodyLeft),
        new(Walk.AgainstTheGrain, TurnPage.CopyOwnPart, FirstCall.Alternate),
    ];
    foreach (var choice in choices)
    {
        foreach (var (rows, columns) in new[] { (1, 1), (1, 2), (3, 1), (2, 2), (1, 16), (4, 4), (3, 5) })
        {
            var got = await Simulation.run(p, choice, new Layout(rows, columns), CancellationToken.None);
            Check($"messages, {rows}x{columns}, {choice.Walk}, {choice.TurnPage}, {choice.FirstCall}",
                MemoryMarshal.AsBytes(got.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(reference.AsSpan())));
        }
    }

    using var halt = new CancellationTokenSource();
    halt.Cancel();
    var stopped = false;
    try { await Simulation.run(p, Choices.Of2005, new Layout(2, 2), halt.Token).WaitAsync(TimeSpan.FromSeconds(20)); }
    catch (OperationCanceledException) { stopped = true; }
    Check("cancellation honoured by the message-passing processes", stopped);
}

Check("sixteen processes in a row need 15 turns if everybody starts from the left", Exchange.turns(16, FirstCall.EverybodyLeft) == 15);
Check("the same sixteen need 2 turns if they alternate", Exchange.turns(16, FirstCall.Alternate) == 2);

foreach (var (length, parts) in new[] { (999, 16), (16, 16), (1999, 7), (5, 1) })
{
    var ranges = Enumerable.Range(0, parts).Select(i => Solver.Split(length, parts, i)).ToArray();
    Check($"{length} rows in {parts} parts: no gaps, sizes differ by at most one",
        ranges[0].From == 0 && ranges[^1].To == length
        && ranges.Zip(ranges.Skip(1)).All(x => x.First.To == x.Second.From)
        && ranges.Max(r => r.To - r.From) - ranges.Min(r => r.To - r.From) <= 1);
}

// More snapshots than the pipeline can hold: without a stop signal the solver would hang here.
{
    var p = new WaveProblem(50, 200);
    var run = SnapshotPipeline.RunAsync(p, Enumerable.Range(0, 200).ToHashSet(), _ => throw new InvalidDataException("disk full"));
    var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(20))) == run;
    Check("a failing consumer stops the solver and its error comes back", finished && run.Exception?.InnerException is InvalidDataException);
}

{
    var p = new WaveProblem(100, 119);
    var seen = new List<Residual>();
    await SnapshotPipeline.RunAsync(p, Enumerable.Range(0, 119).ToHashSet(), seen.Add);
    Check("snapshots arrive in order, none missing", seen.Select(r => r.Level).SequenceEqual(Enumerable.Range(0, 119)));
    Check($"distance from the exact solution = {seen.Max(r => r.MaxError):E2} (limit 3E-04)", seen.Max(r => r.MaxError) < 3e-4f);
}

foreach (var bad in new[] { 0f, -1f, 0.72f, 0.8f, 1f, float.NaN })
{
    var rejected = false;
    try { _ = new WaveProblem(100, 10, bad); }
    catch (ArgumentOutOfRangeException) { rejected = true; }
    Check($"lambda = {bad} rejected", rejected);
}

using var cancelled = new CancellationTokenSource();
cancelled.Cancel();
foreach (Strategy s in new Strategy[] { new Serial(), new Bands(2), new TimeTiles(2), new Actors(2) })
{
    var stopped = false;
    try { await SolveAsync(new WaveProblem(100, 100), s, cancelled.Token); }
    catch (OperationCanceledException) { stopped = true; }
    Check($"cancellation honoured by {s.Describe()}", stopped);
}

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} checks failed.");
return failures == 0 ? 0 : 1;

static async Task<float[]> SolveAsync(WaveProblem p, Strategy s, CancellationToken ct = default)
{
    using var f = new WaveField(p);
    await Solver.RunAsync(p, f, s, ct);
    return SnapshotPipeline.Copy(f, p.Levels - 1);
}
