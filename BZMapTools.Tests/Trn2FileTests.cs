using System.Text;
using Bz2TrnFile;
using Xunit;

namespace BZMapTools.Tests;

/// <summary>
/// Exercises <see cref="Trn2File"/>, the parser/writer for the Battlezone mission/terrain
/// configuration file <c>&lt;name&gt;.TRN</c>. The parser keeps the raw text as the source of
/// truth and layers the engine's own <c>ParameterDB</c> lookups on top, so these tests cover both
/// the raw key access and the engine-faithful value parsing (<c>atoi</c>/<c>atof</c> semantics).
/// </summary>
public class Trn2FileTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory("bztrn-tests-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { /* best effort */ }
    }

    /// <summary>Builds an in-memory TRN text from a (section, key, value) list.</summary>
    private static byte[] Text(params (string Section, string Key, string Value)[] entries)
    {
        var lines = new List<string>();
        string current = "";
        foreach (var (section, key, value) in entries)
        {
            if (section != current)
            {
                if (current.Length > 0) lines.Add("");
                lines.Add($"[{section}]");
                current = section;
            }
            lines.Add($"{key} = {value}");
        }
        return Encoding.UTF8.GetBytes(string.Join("\r\n", lines) + "\r\n");
    }

    private static Trn2File Parse(params (string Section, string Key, string Value)[] entries)
        => Trn2File.Read(Text(entries));

    // ---- raw key access -------------------------------------------------------------

    [Fact]
    public void Read_EnumeratesSectionsInFileOrder()
    {
        var trn = Parse(("Size", "Width", "2048"), ("Size", "Depth", "2048"), ("World", "Gravity", "12.5"));
        Assert.Equal(new[] { "Size", "World" }, trn.SectionNames);
        Assert.Equal(new[] { "Width", "Depth" }, trn.KeyNames("Size"));
        Assert.True(trn.HasSection("Size"));
        Assert.False(trn.HasSection("NormalView"));
        Assert.True(trn.Has("Size", "Width"));
        Assert.False(trn.Has("Size", "Missing"));
    }

    [Fact]
    public void Read_IsCaseInsensitiveOnSectionAndKeyNames()
    {
        var trn = Parse(("size", "width", "512"));
        Assert.True(trn.Has("SIZE", "WIDTH"));
        Assert.Equal(512, trn.SizeWidth);
    }

    [Fact]
    public void Read_IgnoresCommentLines()
    {
        var trn = Trn2File.Read(Encoding.UTF8.GetBytes("; a comment\r\n# another\r\n[Size]\r\nWidth = 64\r\n"));
        Assert.Equal(64, trn.SizeWidth);
    }

    [Fact]
    public void Remove_And_RemoveSection_Work()
    {
        var trn = Parse(("Size", "Width", "512"), ("World", "Gravity", "9.81"));
        Assert.True(trn.Remove("Size", "Width"));
        Assert.False(trn.Has("Size", "Width"));
        Assert.True(trn.RemoveSection("World"));
        Assert.False(trn.HasSection("World"));
    }

    // ---- engine-faithful value parsing -----------------------------------------------

    [Theory]
    [InlineData(null, 7)]                       // missing key -> fallback
    [InlineData("", 7)]                           // empty -> fallback
    [InlineData("42", 42)]
    [InlineData("-42", -42)]                       // atoi() honours a leading sign
    [InlineData("42abc", 42)]                      // atoi() stops at the first non-digit
    [InlineData("  42  ", 42)]
    [InlineData("\"42\"", 7)]                       // a bare quoted token is not a number to atoi()
    [InlineData("8.9", 8)]                         // atoi() truncates
    public void GetInt_MatchesAtoiSemantics(string? raw, int expected)
    {
        var trn = new Trn2File();
        if (raw is not null) trn.Set("S", "K", raw);
        Assert.Equal(expected, trn.GetInt("S", "K", 7));
    }

    [Theory]
    [InlineData(null, 1.5f)]
    [InlineData("", 1.5f)]
    [InlineData("2.5", 2.5f)]
    [InlineData("-2.5", -2.5f)]
    [InlineData("1e3", 1000f)]
    [InlineData("0.1", 0.1f)]
    [InlineData("nonsense", 1.5f)]
    public void GetFloat_MatchesAtofSemantics(string? raw, float expected)
    {
        var trn = new Trn2File();
        if (raw is not null) trn.Set("S", "K", raw);
        Assert.Equal(expected, trn.GetFloat("S", "K", 1.5f));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("00", false)]
    [InlineData("1", true)]
    [InlineData("7", true)]
    [InlineData("false", true)]   // the engine's GetBool is digit-based, not textual
    public void GetBool_MatchesTheEnginesDigitSemantics(string? raw, bool expected)
    {
        var trn = new Trn2File();
        if (raw is not null) trn.Set("S", "K", raw);
        Assert.Equal(expected, trn.GetBool("S", "K", false));
    }

    [Fact]
    public void GetColor_ParsesFourSpaceSeparatedComponents()
    {
        var trn = Parse(("S", "K", "10 20 30 40"));
        Assert.Equal(new Color32(10, 20, 30, 40), trn.GetColor("S", "K", Color32.White));
        Assert.Equal(0x280A141Eu, trn.GetColor("S", "K", Color32.White).ToRgba());
    }

    [Fact]
    public void GetColor_AcceptsAQuotedValue()
    {
        // Hand-written TRN files routinely quote the value; the engine's sscanf("%d %d %d %d")
        // skips the leading quote, so the first component must still parse.
        var trn = Parse(("S", "K", "\"255 255 255 255\""));
        Assert.Equal(Color32.White, trn.GetColor("S", "K", Color32.Transparent));
    }

    [Fact]
    public void GetColor_ClampsComponentsTo0_255()
    {
        var trn = Parse(("S", "K", "999 -5 128 255"));
        Assert.Equal(new Color32(255, 0, 128, 255), trn.GetColor("S", "K", Color32.Transparent));
    }

    [Fact]
    public void GetVector3F_ParsesThreeComponents()
    {
        var trn = Parse(("S", "K", "1.5 2.5 3.5"));
        Assert.Equal(new Trn2File.Vector3F(1.5f, 2.5f, 3.5f), trn.GetVector3F("S", "K", default));
    }

    // ---- engine defaults -------------------------------------------------------------

    [Fact]
    public void EngineDefaults_MatchTheBz2TerrainClass()
    {
        var empty = new Trn2File();
        Assert.Equal(12.5f, empty.WorldGravity);              // DEFAULT_GRAVITY
        Assert.Equal(1.0f, empty.WorldAtmosphericDensity);
        Assert.Equal(1.0f, empty.WorldWaterDensity);
        Assert.Equal(0.0f, empty.WorldCollisionLinearDamping);
        Assert.Equal(0.0f, empty.WorldCollisionAngularDamping);
        Assert.Equal(0.2f, empty.WorldCollisionFriction);
        Assert.Equal(0.0f, empty.WorldCollisionRestitution);
        Assert.Equal(3, empty.NormalViewFogMode);             // BZDXFOG_LINEAR
        Assert.Equal(0.01f, empty.NormalViewExponentFogDensity);
        Assert.Equal(0.3f, empty.CellTypeGradeSloped);
        Assert.Equal(0.75f, empty.CellTypeGradeCliff);
        Assert.Equal(0.5f, empty.CellTypeGridBoxMinHeight);
        Assert.Equal(16.0f, empty.CellTypeGridBoxMaxHeight);
        Assert.Equal(0.0f, empty.CellTypeGridBoxPadding);
        Assert.Equal(64, empty.NormalViewLocalFogSlices);
        Assert.Equal(0.025f, empty.NormalViewLocalFogDensityMult);
        Assert.Equal(0.95f, empty.NormalViewMaxDomeRadiusPct);
        Assert.Equal(0.5f, empty.NormalViewSkyPointsSizeVariance);
        Assert.Equal(0.3f, empty.NormalViewSkyPointsHorizonFadeMax);
        Assert.Equal(0.05f, empty.NormalViewSkyDomeHorizonFadeMin);
        Assert.Equal(7, empty.NormalViewInsideReverbIndex);
        Assert.Equal(23, empty.NormalViewUnderwaterReverbIndex);
        Assert.Equal(Trn2File.MAX_SOUND_DIST, empty.NormalViewWeaponMaxDist);
        Assert.Equal(0.0f, empty.NormalViewReticleInteractRage);
        Assert.Equal(-1, empty.NormalViewDomeFogging);
        Assert.Equal(Color32.White, empty.SizeColor);
    }

    [Theory]
    [InlineData(0, 0.00006f)]
    [InlineData(1, 0.00002f)]
    [InlineData(2, 0.000008f)]
    public void PerLayerDefaults_MatchTheEnginesErrorLimits(int layer, float expected)
    {
        var empty = new Trn2File();
        Assert.Equal(expected, empty.NormalViewHeightErrorLimit(layer));
        Assert.Equal(Trn2File.DEFAULT_HEIGHT_ERROR_LIMIT[layer], empty.NormalViewHeightErrorLimit(layer));
        Assert.Equal(Trn2File.DEFAULT_COLOR_ERROR_LIMIT[layer], empty.NormalViewColorErrorLimit(layer));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(15)]
    public void PerLayerAccessors_RejectOutOfRangeIndices(int layer)
    {
        var trn = new Trn2File();
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.NormalViewHeightErrorLimit(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.NormalViewColorErrorLimit(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SizeAlpha(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetSizeAlpha(layer, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.WorldMusicTrack(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetWorldMusicTrack(layer, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.NormalViewMusicTrack(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetNormalViewMusicTrack(layer, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.WaterTexture(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetWaterTexture(layer, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.BumpTexture(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetBumpTexture(layer, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.WaterDiffuse(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetWaterDiffuse(layer, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.WaterSpecular(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetWaterSpecular(layer, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.WaterName(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetWaterName(layer, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.WaterUnderground(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetWaterUnderground(layer, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.UseWaterHeightUnderground(layer));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.SetUseWaterHeightUnderground(layer, true));
    }

    // ---- Size section ----------------------------------------------------------------

    [Fact]
    public void Size_ParsesWidthDepthAndOrigin()
    {
        var trn = Parse(("Size", "Width", "2048.0"), ("Size", "Depth", "2048.0"),
                        ("Size", "MinX", "-1024.0"), ("Size", "MinZ", "-1024.0"));
        Assert.Equal(2048, trn.SizeWidth);
        Assert.Equal(2048, trn.SizeDepth);
        Assert.Equal(-1024, trn.SizeMinX);
        Assert.Equal(-1024, trn.SizeMinZ);
    }

    [Fact]
    public void Size_MinXAndMinZ_FallBackToMinusHalfExtent()
    {
        var trn = Parse(("Size", "Width", "512"), ("Size", "Depth", "256"));
        Assert.Equal(-256, trn.SizeMinX);   // the engine's own default is -Width/2
        Assert.Equal(-128, trn.SizeMinZ);
    }

    [Fact]
    public void Size_ReportsTheEngineDefaultsForMissingKeys()
    {
        var empty = new Trn2File();
        Assert.Equal(-1, empty.SizeWidth);       // the engine's default for Width/Depth is -1
        Assert.Equal(-1, empty.SizeDepth);
        Assert.Equal(8.0f, empty.SizeMetersPerGrid);
        Assert.Equal(0.1f, empty.SizeHeightGranularity);
        Assert.Equal(0.0f, empty.SizeHeight);
        Assert.Equal(0, empty.SizeTile);
        Assert.Equal(255, empty.SizeAlpha(0));
    }

    [Fact]
    public void Size_WritesBackThroughTheTypedProperties()
    {
        var trn = new Trn2File();
        trn.SizeWidth = 512;
        trn.SizeDepth = 256;
        trn.SizeMinX = -256;
        trn.SizeMinZ = -128;
        trn.SizeMetersPerGrid = 4.0f;
        trn.SizeHeightGranularity = 0.25f;
        trn.SizeTile = 3;
        trn.SetSizeAlpha(1, 200);
        Assert.Equal(512, trn.SizeWidth);
        Assert.Equal(256, trn.SizeDepth);
        Assert.Equal(-256, trn.SizeMinX);
        Assert.Equal(-128, trn.SizeMinZ);
        Assert.Equal(4.0f, trn.SizeMetersPerGrid);
        Assert.Equal(0.25f, trn.SizeHeightGranularity);
        Assert.Equal(3, trn.SizeTile);
        Assert.Equal(200, trn.SizeAlpha(1));
    }

    // ---- write round trip ----------------------------------------------------------------

    [Fact]
    public void Write_RoundTripsSectionsAndValues()
    {
        var trn = new Trn2File();
        trn.SizeWidth = 512;
        trn.SizeDepth = 256;
        trn.SizeMinX = -256;
        trn.SizeMinZ = -128;
        trn.WorldGravity = 9.81f;
        trn.CellTypeGradeCliff = 0.5f;
        trn.NormalViewLocalFogSlices = 128;
        trn.SetNormalViewHeightErrorLimit(2, 0.5f);
        trn.SetWaterTexture(1, "water.tga");
        trn.Set("DLL", "CaptureTarget1", "VSRCap3");
        trn.Set("DLL", "CaptureIsRandom", false);

        var back = Trn2File.Read(trn.ToBytes());
        Assert.Equal(trn.SectionNames, back.SectionNames);
        Assert.Equal(512, back.SizeWidth);
        Assert.Equal(256, back.SizeDepth);
        Assert.Equal(-256, back.SizeMinX);
        Assert.Equal(-128, back.SizeMinZ);
        Assert.Equal(9.81f, back.WorldGravity);
        Assert.Equal(0.5f, back.CellTypeGradeCliff);
        Assert.Equal(128, back.NormalViewLocalFogSlices);
        Assert.Equal(0.5f, back.NormalViewHeightErrorLimit(2));
        Assert.Equal("water.tga", back.WaterTexture(1));
        Assert.Equal("VSRCap3", back.GetString("DLL", "CaptureTarget1"));
        Assert.Equal("0", back.GetString("DLL", "CaptureIsRandom"));
    }

    [Fact]
    public void Write_ProducesReadableIniText()
    {
        var trn = new Trn2File();
        trn.SizeWidth = 64;
        var text = Encoding.UTF8.GetString(trn.ToBytes());
        Assert.Contains("[Size]", text);
        Assert.Contains("Width=64", text);
    }

    [Fact]
    public void Write_ToFile_AndBack()
    {
        var path = Path.Combine(_tempDir, "roundtrip.trn");
        var trn = new Trn2File();
        trn.SizeWidth = 32;
        trn.WorldGravity = 5.0f;
        trn.Write(path);

        var back = Trn2File.Read(path);
        Assert.Equal(32, back.SizeWidth);
        Assert.Equal(5.0f, back.WorldGravity);
    }

    [Fact]
    public void Read_FromStream_DoesNotDisposeTheStream()
    {
        using var stream = new MemoryStream(Text(("Size", "Width", "64")));
        var trn = Trn2File.Read(stream);
        Assert.Equal(64, trn.SizeWidth);
        Assert.True(stream.CanRead);   // the caller still owns it
    }

    [Fact]
    public void Read_NullStream_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => Trn2File.Read((Stream)null!));
    }
}