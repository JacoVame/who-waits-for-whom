using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace WhoWaits.Core;

/// <summary>
/// The five-point stencil. All variants evaluate the same operations in the same order and
/// avoid fused multiply-add, so their results are bitwise identical.
/// </summary>
internal static unsafe class Kernel
{
    /// <summary>Updates rows [from, to) of <paramref name="level"/> from the two previous levels.</summary>
    public static void Rows(WaveField f, float lambda2, int level, int from, int to, bool simd)
    {
        var last = f.Points - 1;
        for (var i = from; i < to; i++)
        {
            float* target = f.Row(level, i);
            float* c = f.Row(level - 1, i);
            float* up = f.Row(level - 1, i - 1);
            float* down = f.Row(level - 1, i + 1);
            var j = simd ? Vectorized(target, c, up, down, 1, last, lambda2) : 1;
            Scalar(target, c, up, down, j, last, lambda2);
        }
    }

    /// <summary>The 2005 memory walk: the inner loop jumps one whole row at every iteration.</summary>
    public static void AgainstTheGrain(WaveField f, float lambda2, int level)
    {
        var last = f.Points - 1;
        nint s = f.Stride;
        float* t = f.Row(level, 0);
        float* c = f.Row(level - 1, 0);
        for (var j = 1; j < last; j++)
        {
            for (var i = 1; i < last; i++)
            {
                var k = (i * s) + j;
                t[k] = (2f * c[k]) - t[k] + (lambda2 * (c[k + s] + c[k + 1] + c[k - s] + c[k - 1] - (4f * c[k])));
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Scalar(float* t, float* c, float* up, float* down, int from, int to, float l2)
    {
        for (var j = from; j < to; j++)
        {
            t[j] = (2f * c[j]) - t[j] + (l2 * (down[j] + c[j + 1] + up[j] + c[j - 1] - (4f * c[j])));
        }
    }

    /// <summary>Processes whole vectors and returns the first column left to the scalar tail.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Vectorized(float* t, float* c, float* up, float* down, int from, int to, float l2)
    {
        var j = from;
        if (Vector512.IsHardwareAccelerated)
        {
            var k = Vector512.Create(l2);
            var four = Vector512.Create(4f);
            for (; j <= to - Vector512<float>.Count; j += Vector512<float>.Count)
            {
                var m = Vector512.Load(c + j);
                var sum = Vector512.Load(down + j) + Vector512.Load(c + j + 1) + Vector512.Load(up + j)
                        + Vector512.Load(c + j - 1) - (four * m);
                (m + m - Vector512.Load(t + j) + (k * sum)).Store(t + j);
            }
        }
        else if (Vector256.IsHardwareAccelerated)
        {
            var k = Vector256.Create(l2);
            var four = Vector256.Create(4f);
            for (; j <= to - Vector256<float>.Count; j += Vector256<float>.Count)
            {
                var m = Vector256.Load(c + j);
                var sum = Vector256.Load(down + j) + Vector256.Load(c + j + 1) + Vector256.Load(up + j)
                        + Vector256.Load(c + j - 1) - (four * m);
                (m + m - Vector256.Load(t + j) + (k * sum)).Store(t + j);
            }
        }
        else if (Vector128.IsHardwareAccelerated)
        {
            var k = Vector128.Create(l2);
            var four = Vector128.Create(4f);
            for (; j <= to - Vector128<float>.Count; j += Vector128<float>.Count)
            {
                var m = Vector128.Load(c + j);
                var sum = Vector128.Load(down + j) + Vector128.Load(c + j + 1) + Vector128.Load(up + j)
                        + Vector128.Load(c + j - 1) - (four * m);
                (m + m - Vector128.Load(t + j) + (k * sum)).Store(t + j);
            }
        }

        return j;
    }
}
