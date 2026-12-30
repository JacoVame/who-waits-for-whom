namespace WhoWaits.Core;

/// <summary>How the second time level is obtained from the first.</summary>
public enum FirstStep
{
    /// <summary>u1 = u0, exactly as in the 2005 code. Global error O(dt).</summary>
    Copy2005,

    /// <summary>u1 = u0 + (lambda^2 / 2) * L(u0). Global error O(dt^2).</summary>
    Taylor,
}

/// <summary>
/// 2D wave equation on [0,2]x[0,2], zero Dirichlet boundary, c = sqrt(2),
/// exact solution sin(pi x) sin(pi y) cos(2 pi t).
/// </summary>
public sealed record WaveProblem
{
    /// <summary>2D CFL limit for the five-point leapfrog scheme with dx = dy.</summary>
    public static readonly float MaxLambda = 1f / MathF.Sqrt(2f);

    public WaveProblem(int cells, int levels, float lambda = 0.6f, FirstStep firstStep = FirstStep.Taylor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cells, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(levels, 2);

        // Written so that NaN is rejected too.
        if (!(lambda > 0f && lambda <= MaxLambda))
        {
            throw new ArgumentOutOfRangeException(nameof(lambda), lambda,
                $"Unstable: in 2D lambda = c*dt/dx must be in (0, {MaxLambda:F4}]. The 2005 menu accepted up to 1.");
        }

        Cells = cells;
        Levels = levels;
        FirstStep = firstStep;

        // Same single-precision operations, in the same order, as the Fortran source.
        Dx = 2f / cells;
        Dt = lambda * Dx / MathF.Sqrt(2f);
        Lambda = MathF.Sqrt(2f) * Dt / Dx;
        Lambda2 = Lambda * Lambda;
    }

    /// <summary>Cells per side. The grid has Cells + 1 points per side.</summary>
    public int Cells { get; }

    /// <summary>Time levels, including the two initial ones. The last level is Levels - 1.</summary>
    public int Levels { get; }

    public FirstStep FirstStep { get; }
    public float Dx { get; }
    public float Dt { get; }
    public float Lambda { get; }
    public float Lambda2 { get; }

    /// <summary>Leapfrog updates to perform after the two initial levels.</summary>
    public int Steps => Levels - 2;

    public double TimeOf(int level) => level * (double)Dt;
}
