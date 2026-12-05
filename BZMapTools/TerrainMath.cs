using System;

namespace Bz2TerFile;

/// <summary>
/// Terrain math utilities ported from the Battlezone II engine. They reproduce the two
/// pieces of terrain handling the game does when it loads an older TER into its BZCC
/// (16x16) in-memory format:
///
///   * <see cref="UpsampleCluster"/>  - a polyphase decimated kernel convolution that
///     turns a srcClusterSize (4 or 8) grid into a 16x16 grid.
///   * <see cref="GenerateNormal"/>   - the six-neighbor triangle-normal average BZCC
///     uses to regenerate normals (v4+ TER stores no normals at all).
///
/// Note: BZCC SKIPS the stored BZ2 byte-normal entirely and always regenerates
/// normals from the height field via GenerateNormal (observed). BZ2 (the original
/// game) is SUSPECTED to load and use the stored byte normal - no BZ2 code was
/// reviewed to confirm.
/// </summary>
public static class TerrainMath
{
    /// <summary>Upsampling kernel selection (mirrors the game's upsample-mode setting).</summary>
    public enum UpsampleMode
    {
        /// <summary>Windowed 1/(1+(x/r)^2n), r=0.75, n=2. The game's default mode.</summary>
        Smooth,
        /// <summary>Piecewise-linear "tesselate" kernel. Forced in multiplayer for determinism.</summary>
        Tesselate
    }

    #region Upsample kernels (ported from the game engine)

    // Tesselate, 7x7, center 3  (srcClusterSize == 4)
    private static readonly float[] TesselateKernel4 =
    {
        0.25f, 0.25f, 0.25f, 0.25f, 0.00f, 0.00f, 0.00f,
        0.25f, 0.50f, 0.50f, 0.50f, 0.25f, 0.00f, 0.00f,
        0.25f, 0.50f, 0.75f, 0.75f, 0.50f, 0.25f, 0.00f,
        0.25f, 0.50f, 0.75f, 1.00f, 0.75f, 0.50f, 0.25f,
        0.00f, 0.25f, 0.50f, 0.75f, 0.75f, 0.50f, 0.25f,
        0.00f, 0.00f, 0.25f, 0.50f, 0.50f, 0.50f, 0.25f,
        0.00f, 0.00f, 0.00f, 0.25f, 0.25f, 0.25f, 0.25f,
    };
    private const int TesselateSize4 = 7;
    private const int TesselateCenter4 = 3;

    // Tesselate, 3x3, center 1  (srcClusterSize == 8)
    private static readonly float[] TesselateKernel8 =
    {
        0.5f, 0.5f, 0.0f,
        0.5f, 1.0f, 0.5f,
        0.0f, 0.5f, 0.5f,
    };
    private const int TesselateSize8 = 3;
    private const int TesselateCenter8 = 1;

    // Smooth, 15x15, center 7  (srcClusterSize == 4)  Windowed 1/(1+(x/r)^2n) r=0.75 n=2
    private static readonly float[] SmoothKernel4 =
    {
        0.000000000f, 0.000000000f, 0.000000000f, 0.000000000f, 0.001805611f, 0.003647123f, 0.005254693f, 0.006018228f, 0.005254693f, 0.003647123f, 0.001805611f, 0.000000000f, 0.000000000f, 0.000000000f, 0.000000000f,
        0.000000000f, 0.000000000f, 0.000807772f, 0.004133283f, 0.008053625f, 0.012061375f, 0.015402344f, 0.016815323f, 0.015402344f, 0.012061375f, 0.008053625f, 0.004133283f, 0.000807772f, 0.000000000f, 0.000000000f,
        0.000000000f, 0.000807772f, 0.005254693f, 0.012078470f, 0.020196685f, 0.028912773f, 0.038391288f, 0.043326202f, 0.038391288f, 0.028912773f, 0.020196685f, 0.012078470f, 0.005254693f, 0.000807772f, 0.000000000f,
        0.000000000f, 0.004133283f, 0.012078470f, 0.025917506f, 0.043326202f, 0.063543044f, 0.090673809f, 0.106227167f, 0.090673809f, 0.063543044f, 0.043326202f, 0.025917506f, 0.012078470f, 0.004133283f, 0.000000000f,
        0.001805611f, 0.008053625f, 0.020196685f, 0.043326202f, 0.079144204f, 0.128644306f, 0.187607138f, 0.218409358f, 0.187607138f, 0.128644306f, 0.079144204f, 0.043326202f, 0.020196685f, 0.008053625f, 0.001805611f,
        0.003647123f, 0.012061375f, 0.028912773f, 0.063543044f, 0.128644306f, 0.225877249f, 0.314532057f, 0.347832021f, 0.314532057f, 0.225877249f, 0.128644306f, 0.063543044f, 0.028912773f, 0.012061375f, 0.003647123f,
        0.005254693f, 0.015402344f, 0.038391288f, 0.090673809f, 0.187607138f, 0.314532057f, 0.409090273f, 0.440089250f, 0.409090273f, 0.314532057f, 0.187607138f, 0.090673809f, 0.038391288f, 0.015402344f, 0.005254693f,
        0.006018228f, 0.016815323f, 0.043326202f, 0.106227167f, 0.218409358f, 0.347832021f, 0.440089250f, 0.471421306f, 0.440089250f, 0.347832021f, 0.218409358f, 0.106227167f, 0.043326202f, 0.016815323f, 0.006018228f,
        0.005254693f, 0.015402344f, 0.038391288f, 0.090673809f, 0.187607138f, 0.314532057f, 0.409090273f, 0.440089250f, 0.409090273f, 0.314532057f, 0.187607138f, 0.090673809f, 0.038391288f, 0.015402344f, 0.005254693f,
        0.003647123f, 0.012061375f, 0.028912773f, 0.063543044f, 0.128644306f, 0.225877249f, 0.314532057f, 0.347832021f, 0.314532057f, 0.225877249f, 0.128644306f, 0.063543044f, 0.028912773f, 0.012061375f, 0.003647123f,
        0.001805611f, 0.008053625f, 0.020196685f, 0.043326202f, 0.079144204f, 0.128644306f, 0.187607138f, 0.218409358f, 0.187607138f, 0.128644306f, 0.079144204f, 0.043326202f, 0.020196685f, 0.008053625f, 0.001805611f,
        0.000000000f, 0.004133283f, 0.012078470f, 0.025917506f, 0.043326202f, 0.063543044f, 0.090673809f, 0.106227167f, 0.090673809f, 0.063543044f, 0.043326202f, 0.025917506f, 0.012078470f, 0.004133283f, 0.000000000f,
        0.000000000f, 0.000807772f, 0.005254693f, 0.012078470f, 0.020196685f, 0.028912773f, 0.038391288f, 0.043326202f, 0.038391288f, 0.028912773f, 0.020196685f, 0.012078470f, 0.005254693f, 0.000807772f, 0.000000000f,
        0.000000000f, 0.000000000f, 0.000807772f, 0.004133283f, 0.008053625f, 0.012061375f, 0.015402344f, 0.016815323f, 0.015402344f, 0.012061375f, 0.008053625f, 0.004133283f, 0.000807772f, 0.000000000f, 0.000000000f,
        0.000000000f, 0.000000000f, 0.000000000f, 0.000000000f, 0.001805611f, 0.003647123f, 0.005254693f, 0.006018228f, 0.005254693f, 0.003647123f, 0.001805611f, 0.000000000f, 0.000000000f, 0.000000000f, 0.000000000f,
    };
    private const int SmoothSize4 = 15;
    private const int SmoothCenter4 = 7;

    // Smooth, 7x7, center 3  (srcClusterSize == 8)
    private static readonly float[] SmoothKernel8 =
    {
        0.000000000f, 0.004133283f, 0.012061375f, 0.016815323f, 0.012061375f, 0.004133283f, 0.000000000f,
        0.004133283f, 0.025917506f, 0.063543044f, 0.106227167f, 0.063543044f, 0.025917506f, 0.004133283f,
        0.012061375f, 0.063543044f, 0.225877249f, 0.347832021f, 0.225877249f, 0.063543044f, 0.012061375f,
        0.016815323f, 0.106227167f, 0.347832021f, 0.471421306f, 0.347832021f, 0.106227167f, 0.016815323f,
        0.012061375f, 0.063543044f, 0.225877249f, 0.347832021f, 0.225877249f, 0.063543044f, 0.012061375f,
        0.004133283f, 0.025917506f, 0.063543044f, 0.106227167f, 0.063543044f, 0.025917506f, 0.004133283f,
        0.000000000f, 0.004133283f, 0.012061375f, 0.016815323f, 0.012061375f, 0.004133283f, 0.000000000f,
    };
    private const int SmoothSize8 = 7;
    private const int SmoothCenter8 = 3;

    #endregion

    /// <summary>
    /// Returns the kernel (data, size, center) for the requested mode and source cluster
    /// size, mirroring the game's selection by upsample mode and source cluster size.
    /// </summary>
    public static (float[] data, int size, int center) GetKernel(UpsampleMode mode, int srcClusterSize)
    {
        if (srcClusterSize is not (4 or 8))
            throw new ArgumentException($"Unsupported source cluster size {srcClusterSize}; expected 4 or 8.", nameof(srcClusterSize));

        return mode switch
        {
            UpsampleMode.Smooth =>
                srcClusterSize == 4
                    ? (SmoothKernel4, SmoothSize4, SmoothCenter4)
                    : (SmoothKernel8, SmoothSize8, SmoothCenter8),
            UpsampleMode.Tesselate =>
                srcClusterSize == 4
                    ? (TesselateKernel4, TesselateSize4, TesselateCenter4)
                    : (TesselateKernel8, TesselateSize8, TesselateCenter8),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown upsample mode."),
        };
    }

    /// <summary>
    /// Upsamples a single destination cluster of <c>dstClusterSize x dstClusterSize</c>
    /// from a 3x3 neighborhood of <paramref name="srcClusterSize"/>-wide source clusters.
    ///
    /// <paramref name="src"/> must be a row-major array of
    /// <c>(3*srcClusterSize) x (3*srcClusterSize)</c> samples (the 3x3 region the game
    /// gathers around the target cluster). <paramref name="dst"/> must have
    /// <c>dstClusterSize * dstClusterSize</c> slots. Result values are in the same units as
    /// <paramref name="src"/> (the game separately scales heights to its world units).
    /// </summary>
    public static void UpsampleCluster(
        ReadOnlySpan<float> src, int srcClusterSize, int dstClusterSize,
        UpsampleMode mode, Span<float> dst)
    {
        if (dstClusterSize % srcClusterSize != 0)
            throw new ArgumentException("dstClusterSize must be a multiple of srcClusterSize.", nameof(dstClusterSize));

        int upscale = dstClusterSize / srcClusterSize;
        int numCols = 3 * srcClusterSize;
        var (kernel, kernelSize, kernelCenter) = GetKernel(mode, srcClusterSize);
        int origin = (srcClusterSize - kernelCenter / upscale) * numCols
                   + (srcClusterSize - kernelCenter / upscale);

        for (int z = 0; z < dstClusterSize; ++z)
        {
            int iz = z / upscale;
            int sz = z - iz * upscale;
            for (int x = 0; x < dstClusterSize; ++x)
            {
                int ix = x / upscale;
                int sx = x - ix * upscale;

                int offset = origin + iz * numCols + ix;
                float height = 0f;

                for (int oz = kernelCenter % upscale - sz; oz < kernelSize; oz += upscale)
                {
                    if (oz >= 0)
                    {
                        int offsetbase = offset;
                        for (int ox = kernelCenter % upscale - sx; ox < kernelSize; ox += upscale)
                        {
                            if (ox >= 0)
                            {
                                float scale = kernel[oz * kernelSize + ox];
                                if (offset < src.Length)
                                    height += src[offset] * scale;
                            }
                            ++offset;
                        }
                        offset = offsetbase;
                    }
                    offset += numCols;
                }

                dst[z * dstClusterSize + x] = height;
            }
        }
    }

    /// <summary>A terrain surface normal (unit vector, Y up).</summary>
    public readonly record struct Normal(float X, float Y, float Z)
    {
        public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
    }

    /// <summary>
    /// Computes the vertex normal at <c>(x, z)</c> from the six immediate neighbors (the
    /// game's exact six-triangle average). <paramref name="gridsPerMeter"/> converts a
    /// height delta to the grid units the game uses (0.5 for the BZCC 16-wide grid).
    /// Out-of-range neighbors are clamped to the edge.
    /// </summary>
    public static Normal GenerateNormal(
        Func<int, int, float> heightAt, int width, int height,
        int x, int z, float gridsPerMeter = 0.5f)
    {
        float H(int cx, int cz) =>
            heightAt(Math.Clamp(cx, 0, width - 1), Math.Clamp(cz, 0, height - 1)) * gridsPerMeter;

        // center height in grid units
        float y = H(x, z);

        // delta heights from center to the six neighbors
        float dy0 = H(x - 1, z - 1) - y;
        float dy1 = H(x, z - 1) - y;
        float dy2 = H(x + 1, z) - y;
        float dy3 = H(x + 1, z + 1) - y;
        float dy4 = H(x, z + 1) - y;
        float dy5 = H(x - 1, z) - y;

        // lengths of the six cross-products (each is a normalized normal)
        float l0 = 1.0f / MathF.Sqrt((dy1 - dy0) * (dy1 - dy0) + dy1 * dy1 + 1.0f);
        float l1 = 1.0f / MathF.Sqrt(dy2 * dy2 + dy1 * dy1 + 1.0f);
        float l2 = 1.0f / MathF.Sqrt(dy2 * dy2 + (dy3 - dy2) * (dy3 - dy2) + 1.0f);
        float l3 = 1.0f / MathF.Sqrt((dy3 - dy4) * (dy3 - dy4) + dy4 * dy4 + 1.0f);
        float l4 = 1.0f / MathF.Sqrt(dy5 * dy5 + dy4 * dy4 + 1.0f);
        float l5 = 1.0f / MathF.Sqrt(dy5 * dy5 + (dy5 - dy0) * (dy5 - dy0) + 1.0f);

        // sum the six normals
        float nx = (dy1 - dy0) * l0 + dy2 * l1 + dy2 * l2 + (dy3 - dy4) * l3 - dy5 * l4 - dy5 * l5;
        float ny = l0 - l1 - l2 - l3 - l4 - l5;
        float nz = -dy1 * l0 - dy1 * l1 + (dy3 - dy2) * l2 + dy4 * l3 + dy4 * l4 + (dy5 - dy0) * l5;

        // normalize
        float inv = -1.0f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        return new Normal(nx * inv, ny * inv, nz * inv);
    }

    #region Stored byte normals (BZ2 packed normal)

    /// <summary>
    /// The 256-entry table BZ2 uses to store a vertex normal as a single byte: the byte is an
    /// index into this table (8 pitch levels x 32 yaw levels, scanned zigzag so adjacent indices
    /// are adjacent directions). Y is up. All entries are unit vectors pointing upward (terrain
    /// normals never dip below the horizon).
    /// </summary>
    public static readonly Normal[] StoredNormalTable = CreateStoredNormalTable();

    private static Normal[] CreateStoredNormalTable()
    {
        var table = new Normal[256];
        int n = 0;

        // initial pitch angle
        double pitchAngle = -Math.PI * 15 / 32;

        // for each pitch...
        for (int p = 0; p < 8; p++)
        {
            double pSin = Math.Sin(pitchAngle);
            double pCos = Math.Cos(pitchAngle);

            // advance to next pitch angle
            pitchAngle += Math.PI / 16;

            // zigzag: odd rows start half a yaw step over
            double yawAngle = (p & 1) != 0 ? Math.PI / 32 : 0.0;

            // for each yaw...
            for (int y = 0; y < 32; y++)
            {
                double ySin = Math.Sin(yawAngle);
                double yCos = Math.Cos(yawAngle);

                // advance to next yaw angle
                yawAngle += Math.PI * 2 / 32;

                // calculate normal
                table[n] = new Normal((float)(ySin * pCos), (float)(-pSin), (float)(yCos * pCos));
                n++;
            }
        }
        return table;
    }

    /// <summary>Converts a stored byte normal (a TER <c>NormalMap</c> entry) into its three floats (X, Y, Z; Y up).</summary>
    public static Normal DecodeStoredNormal(byte packed) => StoredNormalTable[packed];

    /// <summary>
    /// Converts three floats (X, Y, Z; Y up) into the stored byte normal: the index of the table
    /// entry most aligned with the direction (the game's quantization; the vector need not be
    /// normalized). Ties resolve to the lowest index.
    /// </summary>
    public static byte EncodeStoredNormal(float x, float y, float z)
    {
        int best = 0;
        float bestDot = float.MinValue;
        for (int i = 0; i < StoredNormalTable.Length; i++)
        {
            var n = StoredNormalTable[i];
            float dot = n.X * x + n.Y * y + n.Z * z;
            if (dot > bestDot)
            {
                bestDot = dot;
                best = i;
            }
        }
        return (byte)best;
    }

    #endregion Stored byte normals (BZ2 packed normal)
}
