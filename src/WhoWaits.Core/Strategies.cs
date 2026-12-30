namespace WhoWaits.Core;

/// <summary>One thread, one row at a time. <c>AgainstTheGrain</c> reproduces the 2005 memory walk.</summary>
public sealed record Serial(bool Simd = true, bool AgainstTheGrain = false);

/// <summary>TPL: at every step all bands start together and all wait for the slowest one.</summary>
public sealed record Bands(int Workers);

/// <summary>TPL + temporal blocking: each tile advances several steps while its data is still in cache.</summary>
public sealed record TimeTiles(int Workers, int Depth = 16, int Height = 64);

/// <summary>TPL Dataflow: no global barrier. A band advances as soon as its neighbours allow it.</summary>
public sealed record Actors(int Workers, int BandsPerWorker = 2);

/// <summary>C# 15 union: the solver must handle every case, and the compiler checks that it does.</summary>
public union Strategy(Serial, Bands, TimeTiles, Actors);

public static class StrategyNames
{
    public static string Describe(this Strategy strategy) => strategy switch
    {
        Serial { AgainstTheGrain: true } => "serial, 2005 memory walk",
        Serial { Simd: false } => "serial, scalar",
        Serial => "serial, SIMD",
        Bands b => $"bands x{b.Workers}",
        TimeTiles t => $"time tiles x{t.Workers} ({t.Depth}/{t.Height})",
        Actors a => $"dataflow x{a.Workers} ({a.Workers * a.BandsPerWorker} bands)",
    };
}
