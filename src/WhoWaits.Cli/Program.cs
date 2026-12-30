using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using WhoWaits.Core;
using WhoWaits.Messages;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
return args switch
{
    ["residual"] => await ResidualAsync(),
    ["bench", .. var sizes] => await BenchAsync(sizes.Length == 0 ? [1000, 2000, 4000] : [.. sizes.Select(int.Parse)]),
    ["ablation", .. var sizes] => await AblationAsync(sizes.Length == 0 ? [1000, 2000] : [.. sizes.Select(int.Parse)]),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("usage: residual | bench [cells ...] | ablation [cells ...]");
    return 2;
}

static async Task<int> ResidualAsync()
{
    foreach (var first in Enum.GetValues<FirstStep>())
    {
        Console.WriteLine($"\n{first}: level, t, numeric crest, exact crest, max |error|");
        var p = new WaveProblem(100, 119, firstStep: first);
        await SnapshotPipeline.RunAsync(p, new HashSet<int> { 1, 14, 27, 40, 53, 66, 118 },
            r => Console.WriteLine($"{r.Level,4} {r.Time:F3} {r.Numeric,8:F4} {r.Exact,8:F4} {r.MaxError:E2}"));
    }

    return 0;
}

static async Task<int> BenchAsync(int[] sizes)
{
    var cores = Environment.ProcessorCount;
    Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {cores} logical CPUs, "
        + $"V512 {Vector512.IsHardwareAccelerated}, V256 {Vector256.IsHardwareAccelerated}, V128 {Vector128.IsHardwareAccelerated}");
    Console.WriteLine("500 levels as in 2005; median of 7 runs after 2 warm-ups; initialisation excluded");
    foreach (var cells in sizes)
    {
        var p = new WaveProblem(cells, 500);
        List<Strategy> all = [new Serial(Simd: false), new Serial()];
        if (cells <= 2000)
        {
            all.Insert(0, new Serial(Simd: false, AgainstTheGrain: true));
        }

        for (var w = 1; w <= cores; w = w == cores ? w + 1 : Math.Min(w * 2, cores))
        {
            all.AddRange([new Bands(w), new Actors(w), new TimeTiles(w)]);
        }

        Console.WriteLine($"\n{cells} x {cells}\n{"strategy",-34}{"median s",10}{"min s",10}{"Mpoints/s",12}");
        foreach (var s in all)
        {
            var times = new List<double>();
            for (var run = -2; run < 7; run++)
            {
                using var f = new WaveField(p);
                var start = Stopwatch.GetTimestamp();
                await Solver.RunAsync(p, f, s);
                if (run >= 0)
                {
                    times.Add(Stopwatch.GetElapsedTime(start).TotalSeconds);
                }
            }

            times.Sort();
            var updates = (double)(cells - 1) * (cells - 1) * p.Steps;
            Console.WriteLine($"{s.Describe(),-34}{times[3],10:F4}{times[0],10:F4}{updates / times[3] / 1e6,12:F0}");
        }
    }

    return 0;
}

// The 2005 method, repaired one mistake at a time. Prints CSV.
static async Task<int> AblationAsync(int[] sizes)
{
    (string Name, Choices Choices)[] variants =
    [
        ("as in 2005", Choices.Of2005),
        ("rows in the right order", new(Walk.AlongTheRows, TurnPage.CopyWholeGrid, FirstCall.EverybodyLeft)),
        ("and only own part copied", new(Walk.AlongTheRows, TurnPage.CopyOwnPart, FirstCall.EverybodyLeft)),
        ("and no copies", new(Walk.AlongTheRows, TurnPage.SwapGrids, FirstCall.EverybodyLeft)),
        ("and alternating calls", Choices.Repaired),
    ];
    Console.WriteLine("cells,variant,processes,layout,median_s,min_s");
    foreach (var cells in sizes)
    {
        var p = new WaveProblem(cells, 500, firstStep: FirstStep.Copy2005);
        foreach (var (name, choices) in variants)
        {
            for (var processes = 1; processes <= Environment.ProcessorCount; processes *= 2)
            {
                var times = new List<double>();
                for (var run = -1; run < 5; run++)
                {
                    var start = Stopwatch.GetTimestamp();
                    await Simulation.run(p, choices, new Layout(processes, 1), CancellationToken.None);
                    if (run >= 0)
                    {
                        times.Add(Stopwatch.GetElapsedTime(start).TotalSeconds);
                    }
                }

                times.Sort();
                Console.WriteLine($"{cells},{name},{processes},{processes}x1,{times[2]:F3},{times[0]:F3}");
            }
        }
    }

    return 0;
}
