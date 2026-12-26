using System.Text;
using Bz1TrnFile;
using Xunit;

namespace BZMapTools.Tests;

/// <summary>
/// Exercises <see cref="Trn1File"/>, the parser/writer for the Battlezone (BZ1/BZ98R) mission/terrain
/// configuration file <c>&lt;name&gt;.TRN</c>. The parser keeps the raw text as the source of truth and
/// layers the documented section/key lookups on top, so these tests cover both the raw key access and
/// the engine-faithful value parsing (<c>atoi</c>/<c>atof</c> semantics).
/// </summary>
public class Trn1FileTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory("bztrn1-tests-").FullName;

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

    private static Trn1File Parse(params (string Section, string Key, string Value)[] entries)
        => Trn1File.Read(Text(entries));

    // ---- raw key access -------------------------------------------------------------

    [Fact]
    public void Read_EnumeratesSectionsInFileOrder()
    {
        var trn = Parse(("Sky", "SkyHeight", "100"), ("World", "MusicTrack", "3"));
        Assert.Equal(new[] { "Sky", "World" }, trn.SectionNames);
        Assert.Equal(new[] { "SkyHeight" }, trn.KeyNames("Sky"));
        Assert.True(trn.HasSection("Sky"));
        Assert.False(trn.HasSection("Color"));
        Assert.True(trn.Has("Sky", "SkyHeight"));
        Assert.False(trn.Has("Sky", "Missing"));
    }

    [Fact]
    public void Read_IsCaseInsensitiveOnSectionAndKeyNames()
    {
        var trn = Parse(("sky", "skyheight", "250"));
        Assert.True(trn.Has("SKY", "SKYHEIGHT"));
        Assert.Equal(250, trn.SkyHeight);
    }

    [Fact]
    public void Read_IgnoresCommentLines()
    {
        var trn = Trn1File.Read(Encoding.UTF8.GetBytes("; a comment\r\n# another\r\n[Sky]\r\nSkyHeight = 64\r\n"));
        Assert.Equal(64, trn.SkyHeight);
    }

    // ---- typed [Sky] properties ----------------------------------------------------

    [Fact]
    public void Sky_Properties_ReadWithDefaults()
    {
        var trn = Parse(("Sky", "SkyHeight", "100"));
        Assert.Equal(100, trn.SkyHeight);
        Assert.Equal(0, trn.SkyType);          // default
        Assert.Equal(400, trn.BackdropDistance); // default
        Assert.Equal(50, trn.BackdropHeight);    // default
        Assert.Equal(0, trn.BackdropBase);       // default
        Assert.Equal(0, trn.BackdropType);       // default
        Assert.Equal("", trn.SkyTexture);        // default
    }

    [Fact]
    public void Sky_Properties_RoundTrip()
    {
        var trn = new Trn1File();
        trn.SkyHeight = 200;
        trn.SkyType = 1;
        trn.SkyTexture = "clouds";
        trn.SunTexture = "sun";
        trn.BackdropTexture = "backdrop";
        trn.BackdropDistance = 800;
        trn.BackdropHeight = 100;
        trn.BackdropBase = 10;
        trn.BackdropType = 1;

        var read = Trn1File.Read(trn.ToBytes());
        Assert.Equal(200, read.SkyHeight);
        Assert.Equal(1, read.SkyType);
        Assert.Equal("clouds", read.SkyTexture);
        Assert.Equal("sun", read.SunTexture);
        Assert.Equal("backdrop", read.BackdropTexture);
        Assert.Equal(800, read.BackdropDistance);
        Assert.Equal(100, read.BackdropHeight);
        Assert.Equal(10, read.BackdropBase);
        Assert.Equal(1, read.BackdropType);
    }

    // ---- typed [LightningBolt] properties --------------------------------------------

    [Fact]
    public void LightningBolt_Properties_RoundTrip()
    {
        var trn = new Trn1File();
        trn.LightningBolts = 8;
        trn.LightningColor = 42;
        trn.LightningMinDelay = 1000;
        trn.LightningMaxDelay = 5000;
        trn.LightningDuration = 300;
        trn.LightningDistance = 150;
        trn.LightningSound = "bolt";

        var read = Trn1File.Read(trn.ToBytes());
        Assert.Equal(8, read.LightningBolts);
        Assert.Equal(42, read.LightningColor);
        Assert.Equal(1000, read.LightningMinDelay);
        Assert.Equal(5000, read.LightningMaxDelay);
        Assert.Equal(300, read.LightningDuration);
        Assert.Equal(150, read.LightningDistance);
        Assert.Equal("bolt", read.LightningSound);
    }

    // ---- typed [AnimatedScrounge] / [AnimatedSky] ------------------------------------

    [Fact]
    public void AnimatedScrounge_TypeIndexers_RoundTrip()
    {
        var trn = new Trn1File();
        trn.SetScroungeType(0, "scr0");
        trn.SetScroungeType(7, "scr7");
        trn.ScroungeRate = 200;
        trn.ScroungeSize = 400;
        trn.ScroungeCount = 16;
        trn.ScroungeDiameter = 100;

        var read = Trn1File.Read(trn.ToBytes());
        Assert.Equal("scr0", read.ScroungeType(0));
        Assert.Equal("scr7", read.ScroungeType(7));
        Assert.Equal("", read.ScroungeType(3)); // unset
        Assert.Equal(200, read.ScroungeRate);
        Assert.Equal(400, read.ScroungeSize);
        Assert.Equal(16, read.ScroungeCount);
        Assert.Equal(100, read.ScroungeDiameter);
    }

    [Fact]
    public void AnimatedSky_TypeIndexers_RoundTrip()
    {
        var trn = new Trn1File();
        trn.SetAnimatedSkyAnim(0, "sky0");
        trn.SetAnimatedSkyAnim(2, "sky2");
        trn.AnimatedSkyCount = 8;
        trn.AnimatedSkyDiameter = 300;
        trn.AnimatedSkyMinDelay = 50;
        trn.AnimatedSkyMaxDelay = 250;

        var read = Trn1File.Read(trn.ToBytes());
        Assert.Equal("sky0", read.AnimatedSkyAnim(0));
        Assert.Equal("sky2", read.AnimatedSkyAnim(2));
        Assert.Equal(8, read.AnimatedSkyCount);
        Assert.Equal(300, read.AnimatedSkyDiameter);
        Assert.Equal(50, read.AnimatedSkyMinDelay);
        Assert.Equal(250, read.AnimatedSkyMaxDelay);
    }

    [Fact]
    public void TypeIndexers_RejectOutOfRange()
    {
        var trn = new Trn1File();
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.ScroungeType(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.ScroungeType(8));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.AnimatedSkyAnim(8));
        Assert.Throws<ArgumentOutOfRangeException>(() => trn.GetLayer(8));
    }

    // ---- typed [World] / [Color] ----------------------------------------------------

    [Fact]
    public void World_And_Color_Properties_RoundTrip()
    {
        var trn = new Trn1File();
        trn.WorldMusicTrack = 5;
        trn.WorldIntroMovie = "intro";
        trn.WorldOutroMovie = "outro";
        trn.ColorPalette = "pal.act";
        trn.ColorLuma = "luma.lum";
        trn.ColorTranslucency = "trans.tbl";
        trn.ColorAlpha = "alpha.alb";

        var read = Trn1File.Read(trn.ToBytes());
        Assert.Equal(5, read.WorldMusicTrack);
        Assert.Equal("intro", read.WorldIntroMovie);
        Assert.Equal("outro", read.WorldOutroMovie);
        Assert.Equal("pal.act", read.ColorPalette);
        Assert.Equal("luma.lum", read.ColorLuma);
        Assert.Equal("trans.tbl", read.ColorTranslucency);
        Assert.Equal("alpha.alb", read.ColorAlpha);
    }

    [Fact]
    public void WorldMusicTrack_DefaultsToMinusOne()
    {
        var trn = new Trn1File();
        Assert.Equal(-1, trn.WorldMusicTrack);
    }

    // ---- typed [Layer0..7] -----------------------------------------------------------

    [Fact]
    public void Layer_Properties_RoundTrip()
    {
        var trn = new Trn1File();
        trn.SetLayer(0, new Trn1File.TerrainLayer(100, 200, 10, 30, 3));
        trn.SetLayer(7, new Trn1File.TerrainLayer(0, 4095, 0, 90, 8));

        var read = Trn1File.Read(trn.ToBytes());
        var l0 = read.GetLayer(0);
        Assert.Equal(100, l0.ElevationStart);
        Assert.Equal(200, l0.ElevationEnd);
        Assert.Equal(10, l0.SlopeStart);
        Assert.Equal(30, l0.SlopeEnd);
        Assert.Equal(3, l0.Material);

        var l7 = read.GetLayer(7);
        Assert.Equal(0, l7.ElevationStart);
        Assert.Equal(4095, l7.ElevationEnd);
        Assert.Equal(8, l7.Material);
    }

    [Fact]
    public void Layer_Defaults_MatchDocumented()
    {
        var trn = new Trn1File();
        var layer = trn.GetLayer(0);
        Assert.Equal(4095, layer.ElevationStart);
        Assert.Equal(4095, layer.ElevationEnd);
        Assert.Equal(90, layer.SlopeStart);
        Assert.Equal(90, layer.SlopeEnd);
        Assert.Equal(8, layer.Material);
    }

    // ---- writing --------------------------------------------------------------------

    [Fact]
    public void Write_ToDisk_And_ReadBack()
    {
        var path = Path.Combine(_tempDir, "mission.trn");
        var trn = new Trn1File();
        trn.SkyHeight = 123;
        trn.WorldMusicTrack = 7;
        trn.SetLayer(1, new Trn1File.TerrainLayer(1, 2, 3, 4, 5));
        trn.Write(path);

        var read = Trn1File.Read(path);
        Assert.Equal(123, read.SkyHeight);
        Assert.Equal(7, read.WorldMusicTrack);
        Assert.Equal(5, read.GetLayer(1).Material);
    }

    [Fact]
    public void Read_NullStream_Throws() => Assert.Throws<ArgumentNullException>(() => Trn1File.Read((System.IO.Stream)null!));
}