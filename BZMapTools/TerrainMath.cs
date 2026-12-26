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
/// game) is SUSPECTED to load and use the stored byte normal - no BZ2 logic was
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

    #region Zone grid dimension heuristic

    /// <summary>
    /// The kind of zone sample being ranked, which selects the format-specific similarity
    /// comparison used by <see cref="TerrainMath.GuessZoneDimensions(ReadOnlySpan{ushort}, int, int)"/>
    /// and <see cref="TerrainMath.GuessZoneDimensions(ReadOnlySpan{byte}, int, int)"/>.
    /// </summary>
    public enum ZoneSampleKind
    {
        /// <summary><c>.HGT</c> elevation: compare raw height values (closer is a better match).</summary>
        Height,
        /// <summary><c>.MAT</c> material index: the same texture (ignoring 90° rotation) is a better match.</summary>
        Material,
        /// <summary><c>.LGT</c> light luma: compare byte values (closer is a better match).</summary>
        Light,
    }

    /// <summary>
    /// A candidate zone-grid arrangement: the number of zones east-west and north-south, together
    /// with a confidence score produced by <see cref="TerrainMath.GuessZoneDimensions"/>.
    /// </summary>
    public readonly struct ZoneGrid
    {
        /// <summary>The number of zones east-west (columns).</summary>
        public int Cols { get; }
        /// <summary>The number of zones north-south (rows).</summary>
        public int Rows { get; }
        /// <summary>The heuristic confidence score (higher is more likely; not a probability).</summary>
        public double Score { get; }

        internal ZoneGrid(int cols, int rows, double score)
        {
            Cols = cols;
            Rows = rows;
            Score = score;
        }

        /// <summary>Total number of zones (the product <see cref="Cols"/> × <see cref="Rows"/>).</summary>
        public int TotalZones => Cols * Rows;

        public override string ToString() => $"{Cols}x{Rows} (score {Score:F3})";
    }

    /// <summary>
    /// Heuristically guesses the most plausible zone-grid dimensions (rows × cols) for a BZ1-style
    /// header-less zone file whose total cell count is known but whose grid layout is not stored.
    /// </summary>
    /// <remarks>
    /// The engine lays zone samples out row-major, so a file of <paramref name="totalCells"/> cells
    /// could be arranged as any factor pair (cols, rows). This ranks every exact factor pair by a
    /// plausibility score and returns the best. The score favours "engine-friendly" arrangements:
    /// fewer, larger zones (each factor pair is scored by a size-and-compactness heuristic), and —
    /// when the system cannot otherwise decide — arrangements closer to square. Two arrangements
    /// that score identically are considered equally likely; the closest-to-square one wins.
    /// </remarks>
    /// <param name="totalCells">The total number of sample cells in the file (must be ≥ 1).</param>
    /// <param name="minEdge">The smallest acceptable zone-grid edge (columns or rows); pairs with a side below this are ignored. Must be ≥ 1.</param>
    /// <returns>The most plausible <see cref="ZoneGrid"/>, or a 1×1 grid if <paramref name="totalCells"/> ≤ 0.</returns>
    /// <exception cref="ArgumentOutOfRangeException">If <paramref name="minEdge"/> &lt; 1.</exception>
    public static ZoneGrid GuessZoneDimensions(long totalCells, int minEdge = 1)
    {
        if (minEdge < 1) throw new ArgumentOutOfRangeException(nameof(minEdge));
        if (totalCells <= 0) return new ZoneGrid(1, 1, 0.0);

        // Find the largest divisor of totalCells not exceeding sqrt(totalCells), so the smaller
        // side of the most square pair is found first.
        int small = 1;
        long limit = (long)MathF.Sqrt((float)totalCells);
        for (long d = limit; d >= minEdge; d--)
            if (totalCells % d == 0) { small = (int)d; break; }

        long big = totalCells / small;

        // Candidate (cols, rows) pairs: the most-square pair first, then progressively wider ones.
        var candidates = new List<ZoneGrid>();
        for (int cols = small; cols * cols <= totalCells && cols <= big; cols++)
        {
            if (totalCells % cols != 0) continue;
            int rows = (int)(totalCells / cols);
            if (rows < minEdge) continue;
            candidates.Add(new ZoneGrid(cols, rows, ScoreZoneArrangement(cols, rows)));
            if (cols != rows)
                candidates.Add(new ZoneGrid(rows, cols, ScoreZoneArrangement(rows, cols)));
        }

        if (candidates.Count == 0) return new ZoneGrid(1, 1, 0.0);

        // Pick the best: highest score; ties broken by the arrangement closest to square.
        ZoneGrid best = candidates[0];
        foreach (var cand in candidates)
            if (BetterThan(cand, best)) best = cand;
        return best;
    }

    /// <summary>
    /// Scores how plausible a zone-grid arrangement (cols × rows) is for a header-less zone file.
    /// The score is a heuristic confidence, not a probability: higher means more likely.
    /// </summary>
    /// <remarks>
    /// Two effects are combined (additively, in log space):
    /// <list type="bullet">
    /// <item><b>Compactness / engine friendliness.</b> The engine prefers fewer, larger zones, so
    /// a smaller total zone count is favoured. The penalty is <c>-ln(cols·rows)</c>, i.e. it grows
    /// logarithmically with the number of zones.</item>
    /// <item><b>Squareness.</b> When the system cannot otherwise decide, arrangements closer to
    /// square are preferred; this is the tie-breaker. The penalty is <c>-k·|ln(cols/rows)|</c>,
    /// where <c>k</c> is small so squareness only breaks ties rather than overriding compactness.</item>
    /// </list>
    /// </remarks>
    /// <param name="cols">The number of zones east-west.</param>
    /// <param name="rows">The number of zones north-south.</param>
    /// <returns>A heuristic confidence score (higher is more likely).</returns>
    private static double ScoreZoneArrangement(int cols, int rows)
    {
        if (cols <= 0 || rows <= 0) return double.NegativeInfinity;
        double total = (double)cols * rows;
        // Compactness: prefer fewer, larger zones (log of total, negated).
        double compact = -Math.Log(total);
        // Squareness: prefer |ln(cols/rows)| close to 0 (a square grid), with a small weight so it
        // only breaks ties rather than dominating the compactness term.
        const double squareWeight = 0.1;
        double square = -squareWeight * Math.Abs(Math.Log((double)cols / rows));
        return compact + square;
    }

    /// <summary>Returns <c>true</c> when <paramref name="a"/> is a more plausible arrangement than <paramref name="b"/>.</summary>
    private static bool BetterThan(ZoneGrid a, ZoneGrid b)
    {
        if (a.Score != b.Score) return a.Score > b.Score;
        // Tie-break: closer to square is better. Compare the aspect ratio's distance from 1.
        return AspectDistance(a) < AspectDistance(b);
    }

    /// <summary>The absolute deviation of an arrangement's aspect ratio from 1 (0 for a perfect square).</summary>
    private static double AspectDistance(ZoneGrid g)
    {
        if (g.Cols <= 0 || g.Rows <= 0) return double.PositiveInfinity;
        return Math.Abs(Math.Log((double)g.Cols / g.Rows));
    }

    // ---- Sample-driven (adjacency-similarity) ranking ------------------------------------------

    /// <summary>
    /// Guesses the zone-grid dimensions (cols × rows) of a header-less zone file by splitting its
    /// flat, row-major sample run for every exact factor pair and ranking the arrangements by how
    /// well the implied neighbouring zones agree. The comparison is format-specific:
    /// <see cref="ZoneSampleKind.Height"/> (BZ1 <c>.HGT</c>) compares raw elevation values,
    /// <see cref="ZoneSampleKind.Light"/> (BZ1 <c>.LGT</c>) compares byte luma values, and
    /// <see cref="ZoneSampleKind.Material"/> (BZ98R <c>.MAT</c>) treats the same texture — ignoring
    /// 90° rotation — as a better match. Closeness-to-square is only the tie-breaker.
    /// </summary>
    /// <typeparam name="T">The sample element type (<see cref="ushort"/> or <see cref="byte"/>).</typeparam>
    /// <param name="samples">The flat, row-major sample run of the file.</param>
    /// <param name="zoneEdge">Samples per zone edge (128 for HGT/MAT, 128 for LGT).</param>
    /// <param name="kind">The sample kind, which selects the similarity comparison.</param>
    /// <param name="minEdge">The smallest acceptable zone-grid edge; pairs with a side below this are ignored. Must be ≥ 1.</param>
    /// <returns>The most plausible <see cref="ZoneGrid"/>, or a 1×1 grid when the samples are empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException">If <paramref name="zoneEdge"/> or <paramref name="minEdge"/> &lt; 1.</exception>
    public static ZoneGrid GuessZoneDimensions<T>(ReadOnlySpan<T> samples, int zoneEdge, ZoneSampleKind kind, int minEdge = 1)
        where T : unmanaged
    {
        if (zoneEdge < 1) throw new ArgumentOutOfRangeException(nameof(zoneEdge));
        if (minEdge < 1) throw new ArgumentOutOfRangeException(nameof(minEdge));
        if (samples.Length == 0) return new ZoneGrid(1, 1, 0.0);

        long sampleCount = samples.Length;
        long zoneEdgeSq = (long)zoneEdge * zoneEdge;
        if (sampleCount % zoneEdgeSq != 0)
            throw new ArgumentException($"Sample count {sampleCount} is not a whole number of {zoneEdge}x{zoneEdge} zone edges.", nameof(samples));

        // The number of zones is the sample count divided by the per-zone sample area.
        long zoneCount = sampleCount / zoneEdgeSq;

        // Candidate (cols, rows) factor pairs of the ZONE count, most-square first.
        var candidates = new List<ZoneGrid>();
        for (int cols = 1; (long)cols * cols <= zoneCount; cols++)
        {
            if (zoneCount % cols != 0) continue;
            int rows = (int)(zoneCount / cols);
            if (rows < minEdge || cols < minEdge) continue;
            candidates.Add(new ZoneGrid(cols, rows, ScoreArrangement(samples, zoneEdge, cols, rows, kind)));
            if (cols != rows && cols >= minEdge)
                candidates.Add(new ZoneGrid(rows, cols, ScoreArrangement(samples, zoneEdge, rows, cols, kind)));
        }

        if (candidates.Count == 0) return new ZoneGrid(1, 1, 0.0);

        ZoneGrid best = candidates[0];
        foreach (var cand in candidates)
            if (BetterThan(cand, best)) best = cand;
        return best;
    }

    /// <summary>
    /// Guesses the zone-grid dimensions of a header-less <see cref="ushort"/> zone file (BZ1 <c>.HGT</c>
    /// elevation or BZ98R <c>.MAT</c> material) by adjacency similarity. See
    /// <see cref="GuessZoneDimensions{T}(ReadOnlySpan{T}, int, ZoneSampleKind, int)"/>.
    /// </summary>
    /// <param name="samples">The flat, row-major sample run of the file.</param>
    /// <param name="zoneEdge">Samples per zone edge (128 for HGT, 64 for MAT).</param>
    /// <param name="kind"><see cref="ZoneSampleKind.Height"/> to compare raw heights, or <see cref="ZoneSampleKind.Material"/> to score matching textures (ignoring rotation).</param>
    /// <param name="minEdge">The smallest acceptable zone-grid edge; must be ≥ 1.</param>
    public static ZoneGrid GuessZoneDimensions(ReadOnlySpan<ushort> samples, int zoneEdge, ZoneSampleKind kind, int minEdge = 1)
        => GuessZoneDimensions<ushort>(samples, zoneEdge, kind, minEdge);

    /// <summary>
    /// Guesses the zone-grid dimensions of a header-less <see cref="byte"/> zone file (BZ1 <c>.LGT</c>
    /// light luma) by adjacency similarity. See
    /// <see cref="GuessZoneDimensions{T}(ReadOnlySpan{T}, int, ZoneSampleKind, int)"/>.
    /// </summary>
    /// <param name="samples">The flat, row-major sample run of the file.</param>
    /// <param name="zoneEdge">Samples per zone edge (128 for LGT).</param>
    /// <param name="minEdge">The smallest acceptable zone-grid edge; must be ≥ 1.</param>
    public static ZoneGrid GuessZoneDimensions(ReadOnlySpan<byte> samples, int zoneEdge, int minEdge = 1)
        => GuessZoneDimensions<byte>(samples, zoneEdge, ZoneSampleKind.Light, minEdge);

    /// <summary>
    /// Scores a (cols × rows) arrangement of the flat sample run by how well the implied adjacent zones
    /// agree, using the format-appropriate comparison. Higher is more likely.
    /// </summary>
    private static double ScoreArrangement<T>(ReadOnlySpan<T> samples, int zoneEdge, int cols, int rows, ZoneSampleKind kind)
        where T : unmanaged
    {
        if (cols <= 0 || rows <= 0) return double.NegativeInfinity;
        long totalCells = (long)cols * rows;
        if (samples.Length < totalCells) return double.NegativeInfinity;

        return kind switch
        {
            ZoneSampleKind.Material => MaterialAdjacencySimilarity(samples, zoneEdge, cols, rows),
            _ => AdjacencySimilarity(samples, zoneEdge, cols, rows, (a, b) => NumericCloseness(a, b)),
        };
    }

    /// <summary>
    /// Splits the flat, row-major sample run into <paramref name="cols"/> × <paramref name="rows"/>
    /// zones of <paramref name="zoneEdge"/>² samples each and scores adjacent-zone agreement.
    /// </summary>
    private static double AdjacencySimilarity<T>(ReadOnlySpan<T> samples, int zoneEdge, int cols, int rows, Func<T, T, double> scorePair)
        where T : unmanaged
    {
        double total = 0.0;
        long pairs = 0;

        for (int zoneRow = 0; zoneRow < rows; zoneRow++)
            for (int zoneCol = 0; zoneCol < cols; zoneCol++)
            {
                long start = ((long)zoneRow * cols + zoneCol) * zoneEdge * zoneEdge;

                if (zoneCol + 1 < cols) // right neighbour
                {
                    total += scorePair(samples[(int)start], samples[(int)(start + zoneEdge * zoneEdge)]);
                    pairs++;
                }
                if (zoneRow + 1 < rows) // down neighbour
                {
                    total += scorePair(samples[(int)start], samples[(int)(start + (long)cols * zoneEdge * zoneEdge)]);
                    pairs++;
                }
            }

        return pairs == 0 ? 0.0 : total / pairs;
    }

    /// <summary>Closeness of two numeric samples: 1 for an exact match, decaying with distance.</summary>
    private static double NumericCloseness<T>(T a, T b) where T : unmanaged
    {
        double x = Convert.ToDouble(a);
        double y = Convert.ToDouble(b);
        return 1.0 / (1.0 + Math.Abs(x - y));
    }

    /// <summary>
    /// MAT material adjacency: two adjacent zones score highly when they carry the same texture
    /// (same material index set), ignoring 90° rotation. Each zone is reduced to a rotation-
    /// invariant signature and the neighbour pair is scored by signature agreement.
    /// </summary>
    private static double MaterialAdjacencySimilarity<T>(ReadOnlySpan<T> samples, int zoneEdge, int cols, int rows) where T : unmanaged
    {
        var signatures = new double[(long)cols * rows];
        for (int z = 0; z < signatures.Length; z++)
        {
            long start = z * (long)zoneEdge * zoneEdge;
            signatures[z] = RotationInvariantSignature(samples, (int)start, zoneEdge);
        }

        double total = 0.0;
        long pairs = 0;
        for (int zoneRow = 0; zoneRow < rows; zoneRow++)
            for (int zoneCol = 0; zoneCol < cols; zoneCol++)
            {
                int zi = zoneRow * cols + zoneCol;
                if (zoneCol + 1 < cols) { total += SignatureMatch(signatures[zi], signatures[zi + 1]); pairs++; }
                if (zoneRow + 1 < rows) { total += SignatureMatch(signatures[zi], signatures[zi + cols]); pairs++; }
            }
        return pairs == 0 ? 0.0 : total / pairs;
    }

    /// <summary>
    /// Computes a rotation-invariant signature for one <paramref name="zoneEdge"/>² zone starting at
    /// <paramref name="start"/>: the minimum hash over the identity and the three 90° rotations, so a
    /// zone and any rotation of it share the same value.
    /// </summary>
    private static double RotationInvariantSignature<T>(ReadOnlySpan<T> samples, int start, int zoneEdge) where T : unmanaged
    {
        double best = double.MaxValue;
        for (int rot = 0; rot < 4; rot++)
        {
            double hash = 17.0;
            for (int y = 0; y < zoneEdge; y++)
                for (int x = 0; x < zoneEdge; x++)
                {
                    int sx, sy;
                    switch (rot)
                    {
                        case 0: sx = x; sy = y; break;
                        case 1: sx = zoneEdge - 1 - y; sy = x; break;
                        case 2: sx = zoneEdge - 1 - x; sy = zoneEdge - 1 - y; break;
                        default: sx = y; sy = zoneEdge - 1 - x; break;
                    }
                    hash = hash * 31.0 + Convert.ToDouble(samples[start + sy * zoneEdge + sx]);
                }
            if (hash < best) best = hash;
        }
        return best;
    }

    private static double SignatureMatch(double a, double b)
    {
        if (a == b) return 1.0;
        return 1.0 / (1.0 + Math.Abs(a - b));
    }

    #endregion Zone grid dimension heuristic

    #region B98R HGT -> HG2 upscale (ported from MakeTRN.c)

    /// <summary>
    /// The legacy BZ1 <c>.HGT</c> grid constants used by the B98R <c>MakeTRN</c> converter:
    /// 128x128 samples per zone, 10 m per grid cell, 0.1 m height granularity, and the
    /// 12-bit elevation mask (<c>ELEVATION_MASK</c> = 4095) the converter applies to strip the
    /// non-elevation bits before resampling.
    /// </summary>
    public static class HgtToHg2
    {
        /// <summary>Legacy zone edge in samples (BZ1 HGT). <c>1 &lt;&lt; 7 = 128</c>.</summary>
        public const int LegacyPageBits = 7;
        /// <summary>Legacy samples per zone edge.</summary>
        public const int LegacyPageWidth = 1 << LegacyPageBits;
        /// <summary>Legacy meters per grid cell.</summary>
        public const double LegacyMetersPerGrid = 10.0;
        /// <summary>Legacy height granularity (meters per height unit).</summary>
        public const double LegacyHeightGranularity = 0.1;
        /// <summary>The 12-bit elevation mask (<c>ELEVATION_MASK</c> = 4095) applied to legacy samples.</summary>
        public const int ElevationMask = 4095;

        /// <summary>New (B98R HG2) zone edge in samples. <c>1 &lt;&lt; 8 = 256</c>.</summary>
        public const int NewZoneBits = 8;
        /// <summary>New samples per zone edge.</summary>
        public const int NewZoneWidth = 1 << NewZoneBits;
        /// <summary>New meters per grid cell.</summary>
        public const double NewMetersPerGrid = 5.0;
    }

    /// <summary>
    /// Upsamples a header-less BZ1 <c>.HGT</c> height grid (128x128 samples per zone, 10 m/grid)
    /// into a BZ98R <c>.HG2</c> height grid (256x256 samples per zone, 5 m/grid) — a 2x linear
    /// upscale in each axis.
    /// </summary>
    /// <remarks>
    /// This is the algorithm from <c>Battlezone98/source/MakeTRN/MakeTRN.c</c>
    /// (<c>UpscaleHGTToHG2</c> + <c>hgt_to_hg2_smooth_map</c>), which is <b>unique to B98R</b>
    /// and distinct from the BZCC <see cref="UpsampleCluster"/> polyphase-kernel convolution.
    ///
    /// <para>Per destination cell the converter plane-interpolates the legacy height field at the
    /// half-integer legacy coordinate <c>(256*px+x)/2, (256*pz+z)/2</c> (via
    /// <c>TerrainLegacy_GetHeight</c>, which builds the surface normal of the diagonal-split
    /// triangle and evaluates it), then runs a single 3x3 box-blur smoothing pass weighted
    /// <c>(2*sum + count) / (2*count)</c>.</para>
    ///
    /// <para>Unlike <see cref="UpsampleCluster"/>, which maps a 4- or 8-wide source cluster onto a
    /// 16x16 destination using a fixed decimated kernel, this is a pure spatial 2x resample of an
    /// existing height grid; it is the B98R-specific path for ingesting legacy BZ1 HGT terrain.</para>
    /// </remarks>
    /// <param name="source">The legacy height grid as <c>[rows, cols]</c>, row-major from the southwest corner. Apply the <see cref="HgtToHg2.ElevationMask"/> to the samples beforehand if your source carries the non-elevation bits (MakeTRN does).</param>
    /// <returns>The upscaled grid as <c>[rows*2, cols*2]</c>, row-major.</returns>
    public static ushort[,] UpscaleHgtToHg2(ushort[,] source)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        int rows = source.GetLength(0);
        int cols = source.GetLength(1);
        if (rows <= 0) throw new ArgumentException("Source grid must have a positive row count.", nameof(source));
        if (cols <= 0) throw new ArgumentException("Source grid must have a positive column count.", nameof(source));

        // TerrainLegacy_GetHeightHelper: legacy height lookup; returns 0 off-map (matching the C
        // helper, which returns 0 for x/z beyond pagesX*LEGACY_PAGE_WIDTH / pagesZ*LEGACY_PAGE_WIDTH).
        ushort GetHeight(long x, long z)
        {
            if (x < 0 || x >= cols || z < 0 || z >= rows) return 0;
            return source[z, (int)x];
        }

        // TerrainLegacy_GetHeight: plane-interpolated sample at fractional legacy grid coordinates
        // (fx, fz). The C version uses float for the fractional coordinate and the normal components
        // (VECTOR_3D N is float; Sc is float), so we mirror that precision to stay bit-faithful.
        float gridSize = (float)HgtToHg2.LegacyMetersPerGrid;                 // LEGACY_METERS_PER_GRID
        float gridScale = (float)(1.0 / HgtToHg2.LegacyMetersPerGrid);        // LEGACY_GRIDS_PER_METER
        // Compute in float (not double) to match MakeTRN.c exactly: the C defines
        // HEIGHT_GRANULARITY as 0.1f and Grid_Scale as 1.0f/LEGACY_METERS_PER_GRID, so Sc is a float
        // product. A double intermediate would round differently at truncation boundaries.
        float sc = (float)HgtToHg2.LegacyHeightGranularity * gridScale;       // HEIGHT_GRANULARITY * Grid_Scale
        float heightGranularity = (float)HgtToHg2.LegacyHeightGranularity;     // LEGACY_HEIGHT_GRANULARITY

        ushort SampleAt(float fx, float fz)
        {
            long ix = (long)fx;                 // GetInt: cast truncates toward zero
            long iz = (long)fz;
            // The C helper clamps at pagesX*LEGACY_PAGE_WIDTH (total grids). Here `cols`/`rows` ARE the
            // total grid dimensions, so the edge test is against cols-1 / rows-1 directly.
            int ixo = (ix >= cols - 1) ? 0 : 1;
            int izo = (iz >= rows - 1) ? 0 : 1;
            float ffx = fx - ix;
            float ffz = fz - iz;

            long h00 = GetHeight(ix, iz);
            long h11 = GetHeight(ix + ixo, iz + izo);

            float nx, nz;
            if (ffx < ffz)
            {
                // Top triangle
                long h10 = GetHeight(ix, iz + izo);
                nx = (h10 - h11) * sc;
                nz = (h00 - h10) * sc;
            }
            else
            {
                // Bottom triangle
                long h01 = GetHeight(ix + ixo, iz);
                nx = (h00 - h01) * sc;
                nz = (h01 - h11) * sc;
            }

            long height = (long)(h00 - (ffx * nx + ffz * nz) * gridSize / heightGranularity);
            return (ushort)height;
        }

        // Pass 1: spatial 2x upsample (UpscaleHGTToHG2). Each destination cell maps to the legacy
        // coordinate (globalX / 2, globalZ / 2). The C version expresses this per legacy zone as
        // fx = (256*px + x) / 2; flattened over the whole grid that is exactly fx = globalX / 2, so we
        // iterate the destination grid directly (this works for any grid size, not only 128-aligned ones).
        int newCols = cols * 2;
        int newRows = rows * 2;
        var upsampled = new ushort[newRows, newCols];
        for (int z = 0; z < newRows; z++)
            for (int x = 0; x < newCols; x++)
            {
                float fx = (float)x / 2.0f;
                float fz = (float)z / 2.0f;
                upsampled[z, x] = SampleAt(fx, fz);
            }

        // Pass 2: hgt_to_hg2_smooth_map — 3x3 box blur, weighted (2*sum + count) / (2*count).
        var result = SmoothMap(upsampled, newRows, newCols);
        return result;
    }

    /// <summary>
    /// The <c>hgt_to_hg2_smooth_map</c> 3x3 box blur (softness = 1) from MakeTRN.c: each cell becomes
    /// the weighted average <c>(2*sum + count) / (2*count)</c> over its in-range 3x3 neighbourhood.
    /// </summary>
    private static ushort[,] SmoothMap(ushort[,] map, int rows, int cols)
    {
        var src = (ushort[,])map.Clone();
        var result = new ushort[rows, cols];
        const int softness = 1;
        for (int z = 0; z < rows; z++)
            for (int x = 0; x < cols; x++)
            {
                ulong sum = 0;
                ulong count = 0;
                for (int b = -softness; b <= softness; b++)
                    for (int a = -softness; a <= softness; a++)
                    {
                        int nx = x + a, nz = z + b;
                        if (nx >= 0 && nx < cols && nz >= 0 && nz < rows)
                        {
                            sum += src[nz, nx];
                            count++;
                        }
                    }
                // value1 = (2 * sum + count) / (2 * count)
                result[z, x] = (ushort)((2 * sum + count) / (2 * count));
            }
        return result;
    }

    #endregion B98R HGT -> HG2 upscale (ported from MakeTRN.c)
}
