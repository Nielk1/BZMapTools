using System;
using Bz2TerFile;
using Xunit;

namespace BZMapTools.Tests;

/// <summary>
/// Exercises <see cref="TerrainMath.UpscaleHgtToHg2"/> — the B98R MakeTRN HGT→HG2 upscale
/// (plane-interpolated 2x spatial resample + 3x3 box-blur smoothing) ported from
/// <c>Battlezone98/source/MakeTRN/MakeTRN.c</c>.
/// </summary>
public class HgtToHg2UpscaleTests
{
    /// <summary>Builds a <c>[rows, cols]</c> grid where every cell is <paramref name="value"/>.</summary>
    private static ushort[,] ConstantGrid(int rows, int cols, ushort value)
    {
        var g = new ushort[rows, cols];
        for (int z = 0; z < rows; z++)
            for (int x = 0; x < cols; x++)
                g[z, x] = value;
        return g;
    }

    [Fact]
    public void Upscale_ConstantField_StaysConstant()
    {
        // A uniform height field must upscale to the same uniform value: the plane interpolation of
        // a flat surface yields the flat height everywhere, and the box blur of a constant is that constant.
        var src = ConstantGrid(128, 128, 100);
        var dst = TerrainMath.UpscaleHgtToHg2(src);

        Assert.Equal(256, dst.GetLength(0));
        Assert.Equal(256, dst.GetLength(1));
        for (int z = 0; z < 256; z++)
            for (int x = 0; x < 256; x++)
                Assert.Equal(100, dst[z, x]);
    }

    [Fact]
    public void Upscale_DoublesBothDimensions()
    {
        var src = ConstantGrid(64, 64, 50);
        var dst = TerrainMath.UpscaleHgtToHg2(src);
        Assert.Equal(128, dst.GetLength(0));
        Assert.Equal(128, dst.GetLength(1));
    }

    [Fact]
    public void Upscale_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => TerrainMath.UpscaleHgtToHg2(null!));
    }

    [Fact]
    public void Upscale_RejectsEmptyGrid()
    {
        Assert.Throws<ArgumentException>(() => TerrainMath.UpscaleHgtToHg2(new ushort[0, 0]));
        Assert.Throws<ArgumentException>(() => TerrainMath.UpscaleHgtToHg2(new ushort[0, 8]));
        Assert.Throws<ArgumentException>(() => TerrainMath.UpscaleHgtToHg2(new ushort[8, 0]));
    }

    [Fact]
    public void Upscale_SingleZone_ProducesOneZone()
    {
        // The B98R converter processes the legacy grid zone-by-zone (128x128 -> 256x256). A single
        // 128x128 zone must upscale to a single 256x256 zone.
        var src = ConstantGrid(128, 128, 200);
        var dst = TerrainMath.UpscaleHgtToHg2(src);
        Assert.Equal(256, dst.GetLength(0));
        Assert.Equal(256, dst.GetLength(1));
    }

    [Fact]
    public void Upscale_MultipleZones_ProducesDoubleZoneGrid()
    {
        // Two zones per axis (256x256 legacy) upscale to four zones per axis (512x512 new).
        var src = ConstantGrid(256, 256, 77);
        var dst = TerrainMath.UpscaleHgtToHg2(src);
        Assert.Equal(512, dst.GetLength(0));
        Assert.Equal(512, dst.GetLength(1));
    }

    [Fact]
    public void Upscale_Ramp_IncreasesMonotonically()
    {
        // A linear ramp along X in the legacy grid must produce a monotonically non-decreasing ramp
        // along X in the upscaled grid (the plane interpolation preserves the gradient direction).
        int legacyEdge = 128;
        var src = new ushort[legacyEdge, legacyEdge];
        for (int z = 0; z < legacyEdge; z++)
            for (int x = 0; x < legacyEdge; x++)
                src[z, x] = (ushort)(x * 4); // 0..508 ramp
        var dst = TerrainMath.UpscaleHgtToHg2(src);

        // Along the middle row of the upscaled grid, heights must be non-decreasing in X across the
        // interior. The outermost cells are excluded because the converter's off-map-zero behaviour and
        // the 3x3 edge blur introduce a boundary artefact there (faithful to MakeTRN, which also reads 0
        // beyond the legacy grid).
        int midZ = dst.GetLength(0) / 2;
        int prev = dst[midZ, 4];
        for (int x = 5; x < dst.GetLength(1) - 4; x++)
        {
            int cur = dst[midZ, x];
            Assert.True(cur >= prev - 1, $"Upscaled ramp decreased at x={x}: {prev} -> {cur}");
            prev = cur;
        }
    }

    [Fact]
    public void Upscale_ElevationMaskConstant_DoesNotOverflowUShort()
    {
        // The legacy ELEVATION_MASK is 4095 (12-bit). A full-scale constant must not overflow ushort.
        var src = ConstantGrid(128, 128, 4095);
        var dst = TerrainMath.UpscaleHgtToHg2(src);
        Assert.Equal(4095, dst[0, 0]);
        Assert.Equal(4095, dst[255, 255]);
    }

    [Fact]
    public void Upscale_AgreesWithReferenceOnSmallRamp()
    {
        // Cross-check against a direct C-faithful reimplementation for a tiny grid. This guards the
        // plane-interpolation + smoothing math against transcription errors.
        int legacyEdge = 4; // 4x4 legacy grid
        var src = new ushort[legacyEdge, legacyEdge];
        for (int z = 0; z < legacyEdge; z++)
            for (int x = 0; x < legacyEdge; x++)
                src[z, x] = (ushort)(x + z * 2);
        var dst = TerrainMath.UpscaleHgtToHg2(src);

        Assert.Equal(legacyEdge * 2, dst.GetLength(0));
        Assert.Equal(legacyEdge * 2, dst.GetLength(1));

        // Reference: replicate UpscaleHGTToHG2 + hgt_to_hg2_smooth_map exactly.
        var reference = ReferenceUpscale(src, legacyEdge, legacyEdge);
        for (int z = 0; z < legacyEdge * 2; z++)
            for (int x = 0; x < legacyEdge * 2; x++)
                Assert.Equal(reference[z, x], dst[z, x]);
    }

    /// <summary>A literal, line-by-line transcription of MakeTRN.c's UpscaleHGTToHG2 + hgt_to_hg2_smooth_map, used as a cross-check. Works on any grid size (the C assumes 128-aligned zones; here we operate on the raw grid dims).</summary>
    private static ushort[,] ReferenceUpscale(ushort[,] terrain, int width, int height)
    {
        ushort GetHeight(long x, long z)
        {
            if (x >= width) return 0;
            if (z >= height) return 0;
            if (x < 0 || z < 0) return 0;
            return terrain[z, (int)x];
        }

        float gridSize = 10.0f;          // LEGACY_METERS_PER_GRID
        float gridScale = 1.0f / 10.0f; // LEGACY_GRIDS_PER_METER
        float sc = 0.1f * gridScale;    // HEIGHT_GRANULARITY * Grid_Scale
        float hg = 0.1f;                 // LEGACY_HEIGHT_GRANULARITY

        ushort SampleAt(float fx, float fz)
        {
            long ix = (long)fx;
            long iz = (long)fz;
            int ixo = (ix >= width - 1) ? 0 : 1;
            int izo = (iz >= height - 1) ? 0 : 1;
            float ffx = fx - ix;
            float ffz = fz - iz;

            long h00 = GetHeight(ix, iz);
            long h11 = GetHeight(ix + ixo, iz + izo);
            float hn, nn;
            if (ffx < ffz)
            {
                long h10 = GetHeight(ix, iz + izo);
                hn = (h10 - h11) * sc;
                nn = (h00 - h10) * sc;
            }
            else
            {
                long h01 = GetHeight(ix + ixo, iz);
                hn = (h00 - h01) * sc;
                nn = (h01 - h11) * sc;
            }
            long h = (long)(h00 - (ffx * hn + ffz * nn) * gridSize / hg);
            return (ushort)h;
        }

        int newWidth = width * 2;
        int newHeight = height * 2;
        var up = new ushort[newHeight, newWidth];
        for (int z = 0; z < newHeight; z++)
            for (int x = 0; x < newWidth; x++)
            {
                float fx = (float)x / 2.0f;
                float fz = (float)z / 2.0f;
                up[z, x] = SampleAt(fx, fz);
            }

        // hgt_to_hg2_smooth_map (softness=1, smoothEdges=1)
        var result = new ushort[newHeight, newWidth];
        for (int z = 0; z < newHeight; z++)
            for (int x = 0; x < newWidth; x++)
            {
                ulong sum = 0, count = 0;
                for (int b = -1; b <= 1; b++)
                    for (int a = -1; a <= 1; a++)
                    {
                        int nx = x + a, nz = z + b;
                        if (nx >= 0 && nx < newWidth && nz >= 0 && nz < newHeight)
                        {
                            sum += up[nz, nx];
                            count++;
                        }
                    }
                result[z, x] = (ushort)((2 * sum + count) / (2 * count));
            }
        return result;
    }
}