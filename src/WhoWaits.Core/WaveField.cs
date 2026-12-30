using System.Runtime.InteropServices;

namespace WhoWaits.Core;

/// <summary>
/// Two time levels in 64-byte aligned native memory, one padded row after another.
/// Two are enough: the new value replaces the old one at the same point, and nobody else reads it.
/// </summary>
public sealed unsafe class WaveField : IDisposable
{
    private float* _even;
    private float* _odd;

    public WaveField(WaveProblem problem)
    {
        Points = problem.Cells + 1;

        // Round rows up to whole cache lines, then add one line so that vertically adjacent
        // points do not sit at a power-of-two distance (cache set conflicts).
        Stride = ((Points + 15) & ~15) + 16;

        var bytes = checked((nuint)Stride * (nuint)Points * sizeof(float));
        _even = (float*)NativeMemory.AlignedAlloc(bytes, 64);
        try
        {
            _odd = (float*)NativeMemory.AlignedAlloc(bytes, 64);
        }
        catch
        {
            NativeMemory.AlignedFree(_even);
            _even = null;
            throw;
        }

        Initialize(problem);
    }

    ~WaveField() => Free();

    public int Points { get; }
    public int Stride { get; }

    /// <summary>Row of a time level. Levels alternate between the two buffers.</summary>
    internal float* Row(int level, int row) => ((level & 1) == 0 ? _even : _odd) + ((nint)row * Stride);

    public ReadOnlySpan<float> ReadRow(int level, int row)
    {
        ObjectDisposedException.ThrowIf(_even is null, this);
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, Points);
        return new(Row(level, row), Points);
    }

    private void Initialize(WaveProblem p)
    {
        const float pi = MathF.PI;
        var sin = new float[Points];
        for (var i = 1; i < Points - 1; i++)
        {
            sin[i] = MathF.Sin(pi * (p.Dx * i));
        }

        // Parallel first touch: on NUMA machines a page lives near the thread that first writes it.
        Parallel.For(0, Points, i =>
        {
            var even = new Span<float>(Row(0, i), Stride);
            var odd = new Span<float>(Row(1, i), Stride);
            even.Clear();
            if (i > 0 && i < Points - 1) // On the border 0 * negative would leave a minus zero.
            {
                for (var j = 1; j < Points - 1; j++)
                {
                    even[j] = sin[i] * sin[j];
                }
            }

            even.CopyTo(odd);
        });

        if (p.FirstStep is FirstStep.Taylor)
        {
            Parallel.For(1, Points - 1, i =>
            {
                float* n = Row(1, i), c = Row(0, i), up = Row(0, i - 1), down = Row(0, i + 1);
                for (var j = 1; j < Points - 1; j++)
                {
                    n[j] = c[j] + (0.5f * p.Lambda2 * (down[j] + c[j + 1] + up[j] + c[j - 1] - (4f * c[j])));
                }
            });
        }
    }

    public void Dispose()
    {
        Free();
        GC.SuppressFinalize(this);
    }

    private void Free()
    {
        NativeMemory.AlignedFree(_even);
        NativeMemory.AlignedFree(_odd);
        _even = _odd = null;
    }
}
