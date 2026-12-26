using System;
using Bz2TerFile;
using Xunit;

namespace BZMapTools.Tests;

/// <summary>
/// Exercises <see cref="TerrainMath.GuessZoneDimensions"/>, the heuristic that infers the most
/// plausible zone-grid dimensions (cols × rows) for a header-less zone file given only its total
/// cell count. The heuristic prefers "engine-friendly" arrangements (fewer, larger zones) and,
/// when it cannot otherwise decide, arrangements closer to square.
/// </summary>
public class ZoneDimensionHeuristicTests
{
    [Fact]
    public void Guess_EmptyOrNonPositive_ReturnsSingleCell()
    {
        Assert.Equal(1, TerrainMath.GuessZoneDimensions(0).TotalZones);
        Assert.Equal(1, TerrainMath.GuessZoneDimensions(-5).TotalZones);
    }

    [Fact]
    public void Guess_PrimeCellCount_FallsBackToSingleRow()
    {
        // A prime number of cells has only the 1×N factorisation; the heuristic returns it.
        var g = TerrainMath.GuessZoneDimensions(7);
        Assert.Equal(7, g.Cols * g.Rows);
        Assert.True(g.Cols == 1 || g.Rows == 1);
    }

    [Fact]
    public void Guess_PerfectSquare_PrefersSquare()
    {
        // 64 = 8×8 is the most square arrangement; the heuristic should pick it.
        var g = TerrainMath.GuessZoneDimensions(64);
        Assert.Equal(8, g.Cols);
        Assert.Equal(8, g.Rows);
    }

    [Fact]
    public void Guess_NearSquare_PrefersClosestToSquare()
    {
        // 36 = 6×6 (square) beats 4×9, 3×12, 2×18, 1×36.
        var g = TerrainMath.GuessZoneDimensions(36);
        Assert.Equal(6, g.Cols);
        Assert.Equal(6, g.Rows);
    }

    [Fact]
    public void Guess_TiesPreferSquare()
    {
        // 100 = 10×10 (square) beats 5×20, 4×25, 2×50, 1×100.
        var g = TerrainMath.GuessZoneDimensions(100);
        Assert.Equal(10, g.Cols);
        Assert.Equal(10, g.Rows);
    }

    [Fact]
    public void Guess_KeepsTotalCellsConstant()
    {
        // For any cell count, the returned arrangement must multiply back to the total.
        long[] counts = { 1, 2, 3, 4, 6, 8, 12, 16, 24, 36, 48, 64, 100, 144, 256, 625, 1024, 4096, 65536 };
        foreach (var c in counts)
        {
            var g = TerrainMath.GuessZoneDimensions(c);
            Assert.Equal(c, g.TotalZones);
            Assert.True(g.Cols >= 1 && g.Rows >= 1);
        }
    }

    [Fact]
    public void Guess_MinEdgeExcludesTinySides()
    {
        // With minEdge=4, the 1×N and 2×N arrangements are rejected; only sides >= 4 survive.
        var g = TerrainMath.GuessZoneDimensions(64, minEdge: 4);
        Assert.True(g.Cols >= 4 && g.Rows >= 4);
        Assert.Equal(64, g.TotalZones);
    }

    [Fact]
    public void Guess_InvalidMinEdge_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TerrainMath.GuessZoneDimensions(64, minEdge: 0));
    }

    // ---- Sample-driven (adjacency-similarity) ranking ----------------------------------------

    /// <summary>Builds a flat sample run laid out as <paramref name="cols"/>×<paramref name="rows"/> zones of <paramref name="edge"/>² samples, each zone a constant.</summary>
    private static ushort[] UShortZones(int edge, int cols, int rows, Func<int, int, ushort> zoneValue)
    {
        var data = new ushort[(long)edge * edge * cols * rows];
        for (int zy = 0; zy < rows; zy++)
            for (int zx = 0; zx < cols; zx++)
            {
                ushort v = zoneValue(zx, zy);
                long start = ((long)(zy * cols + zx)) * edge * edge;
                for (int i = 0; i < edge * edge; i++) data[start + i] = v;
            }
        return data;
    }

    [Fact]
    public void Guess_ushort_Height_DrivenByAdjacencyNotSquareness()
    {
        // 12 samples with zoneEdge 1 => 12 zones. Factor pairs of 12: (1,12),(2,6),(3,4),(4,3),(6,2),(12,1).
        // The OLD count-only heuristic tied them all and squareness picked 3x4. The sample-driven scorer
        // must pick the arrangement whose implied adjacent zones match best. Use data where samples 3
        // apart are equal (data[i]==data[i+3]) but consecutive samples differ: read as 3 cols x 4 rows,
        // every VERTICAL pair (samples 3 apart) is an exact match, while the 1x12 reading (consecutive
        // samples) has only mismatches. Adjacency similarity must therefore pick 3x4, not 1x12.
        var data = new ushort[] { 0, 100, 200, 0, 100, 200, 0, 100, 200, 0, 100, 200 };
        var g = TerrainMath.GuessZoneDimensions(data, zoneEdge: 1, TerrainMath.ZoneSampleKind.Height);
        Assert.Equal(12, g.TotalZones);
        // The arrangement with the most matching adjacency must win; it need not be square.
        Assert.Equal(3, g.Cols);
        Assert.Equal(4, g.Rows);
    }

    [Fact]
    public void Guess_ushort_Material_FoldsRotationAndPicksMatchingLayout()
    {
        // 16 samples with zoneEdge 2 => 4 zones of 4 samples each (2x2 per zone). The true layout is
        // 2 cols x 2 rows of zones: A A / A B where B is a 90-degree rotation of A. Material ranking
        // must fold the rotation so B matches A, and must prefer the 2x2 layout (whose horizontal pair
        // is an exact match) over the flat 1x4/4x1 readings. This proves rotation-folding + adjacency.
        var data = new ushort[16];
        // Zone (0,0) = A = [1,2 / 3,4];  zone (1,0) = A (horizontal match);
        // zone (0,1) = A;                  zone (1,1) = B = 90-deg rotation of A = [3,1 / 4,2].
        data[0] = 1; data[1] = 2; data[2] = 3; data[3] = 4;     // (0,0) A
        data[4] = 1; data[5] = 2; data[6] = 3; data[7] = 4;     // (1,0) A
        data[8] = 1; data[9] = 2; data[10] = 3; data[11] = 4;   // (0,1) A
        data[12] = 3; data[13] = 1; data[14] = 4; data[15] = 2; // (1,1) B
        var g = TerrainMath.GuessZoneDimensions(data, zoneEdge: 2, TerrainMath.ZoneSampleKind.Material);
        Assert.Equal(4, g.TotalZones);
        Assert.Equal(2, g.Cols);
        Assert.Equal(2, g.Rows);
    }

    [Fact]
    public void Guess_byte_Light_UsesClosenessOfByteValues()
    {
        // LGT light values: 16 samples with zoneEdge 2 => 4 zones. Smooth neighbouring byte values are
        // ranked by closeness; the call must not throw and return a valid grid.
        var data = new byte[16];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(i % 8);
        var g = TerrainMath.GuessZoneDimensions(data, zoneEdge: 2);
        Assert.Equal(4, g.TotalZones);
    }

    [Fact]
    public void Guess_Sample_RaggedCount_Throws()
    {
        // A sample count that is not a whole number of zone edges is rejected.
        var data = new ushort[6]; // 6 % 4 != 0 for edge 4
        Assert.Throws<ArgumentException>(() => TerrainMath.GuessZoneDimensions(data, zoneEdge: 4, TerrainMath.ZoneSampleKind.Height));
    }
}