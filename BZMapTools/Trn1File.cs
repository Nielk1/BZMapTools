using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Bz1TrnFile;

/// <summary>
/// Reads and writes the Battlezone (BZ1 / BZ98R) mission/terrain configuration file
/// <c>&lt;name&gt;.TRN</c>.
///
/// <para>
/// The TRN file is a plain-text, Microsoft-INI-style file: <c>[Section]</c> headers followed by
/// <c>Key = Value</c> lines. BZ1/BZ98R address keys by section and name and parse values with
/// <c>atoi</c>/<c>atof</c>-style helpers rather than a typed schema, so <em>any</em> key is
/// readable and an unknown key simply falls back to a default. This class therefore keeps the raw
/// text (sections, keys, ordering, comments) as the source of truth and layers the documented
/// lookups on top.
/// </para>
///
/// <para>
/// This is the <b>BZ1/BZ98R</b> flavour of the TRN format. It is deliberately independent of the
/// BZ2/BZCC parser (<see cref="Bz2TrnFile.Trn2File"/>): the two games use different section and
/// key sets, and sharing a core would couple their evolution. The BZ1/BZ98R sections documented by
/// the format reference are:
/// </para>
/// <list type="bullet">
/// <item><c>[Sky]</c> — SkyHeight, SkyType, SkyTexture, SunTexture, BackdropTexture, BackdropDistance, BackdropHeight, BackdropBase, BackdropType.</item>
/// <item><c>[LightningBolt]</c> — Bolts, Color, minDelay, maxDelay, Duration, Distance, Sound.</item>
/// <item><c>[AnimatedScrounge]</c> — Type0..Type7, Rate, Size, Count, Diameter.</item>
/// <item><c>[AnimatedSky]</c> — Count, Diameter, MinDelay, MaxDelay, Anim0..Anim7.</item>
/// <item><c>[World]</c> — MusicTrack, IntroMovie, OutroMovie.</item>
/// <item><c>[Color]</c> — Palette, Luma, Translucency, Alpha.</item>
/// <item><c>[Layer0]</c>..<c>[Layer7]</c> — ElevationStart, ElevationEnd, SlopeStart, SlopeEnd, Material.</item>
/// </list>
/// </summary>
public sealed class Trn1File
{
    /// <summary>The number of procedural terrain-material layers the BZ1 TRN can describe (<c>[Layer0]</c>..<c>[Layer7]</c>).</summary>
    public const int LAYER_COUNT = 8;

    private readonly Dictionary<string, Dictionary<string, string>> _sections =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _sectionOrder = new();
    private readonly List<string> _comments = new();

    /// <summary>Creates an empty TRN. Sections are added on demand via <see cref="Set"/> / <see cref="EnsureSection"/>.</summary>
    public Trn1File() { }

    #region Reading

    /// <summary>Reads a TRN file from disk.</summary>
    public static Trn1File Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    /// <summary>Reads a TRN file from its raw bytes.</summary>
    public static Trn1File Read(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        return Read(stream);
    }

    /// <summary>
    /// Reads a TRN file from a stream. The stream is not disposed here (the caller owns its
    /// lifetime), matching the convention used by the other BZMapTools parsers.
    /// </summary>
    public static Trn1File Read(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        var file = new Trn1File();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        string current = "";
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            if (trimmed[0] == ';' || trimmed[0] == '#')
            {
                file._comments.Add(trimmed);
                continue;
            }
            if (trimmed[0] == '[' && trimmed.EndsWith("]", StringComparison.Ordinal))
            {
                current = trimmed[1..^1].Trim();
                file.EnsureSection(current);
                continue;
            }
            int eq = trimmed.IndexOf('=');
            if (eq < 0) continue;
            var key = trimmed[..eq].Trim();
            var value = trimmed[(eq + 1)..].Trim();
            if (key.Length == 0) continue;
            file.EnsureSection(current);
            file._sections[current][key] = value;
        }
        return file;
    }

    #endregion Reading

    #region Section / key access

    /// <summary>The section names, in file order (an empty leading section is included when present).</summary>
    public IReadOnlyList<string> SectionNames => _sectionOrder;

    /// <summary>The keys of <paramref name="section"/>, in file order. Empty when the section is absent.</summary>
    public IReadOnlyList<string> KeyNames(string section)
        => _sections.TryGetValue(section ?? "", out var keys) ? keys.Keys.ToArray() : Array.Empty<string>();

    /// <summary>True when <paramref name="section"/> exists.</summary>
    public bool HasSection(string section) => _sections.ContainsKey(section ?? "");

    /// <summary>True when <paramref name="section"/> exists and contains <paramref name="key"/>.</summary>
    public bool Has(string section, string key)
        => _sections.TryGetValue(section ?? "", out var keys) && keys.ContainsKey(key ?? "");

    /// <summary>Returns the named section's key/value map, creating it (and its order entry) when absent.</summary>
    public string EnsureSection(string section)
    {
        section ??= "";
        if (!_sections.TryGetValue(section, out var keys))
        {
            keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _sections[section] = keys;
            _sectionOrder.Add(section);
        }
        return section;
    }

    /// <summary>Sets a key in a section, creating the section when needed.</summary>
    public void Set(string section, string key, string value)
    {
        EnsureSection(section);
        _sections[section][key] = value;
    }

    /// <summary>Sets an integer key.</summary>
    public void Set(string section, string key, int value) => Set(section, key, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Sets a floating-point key.</summary>
    public void Set(string section, string key, float value) => Set(section, key, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Sets a boolean key (written as 1/0).</summary>
    public void Set(string section, string key, bool value) => Set(section, key, value ? "1" : "0");

    /// <summary>Removes a key; returns true when it was present.</summary>
    public bool Remove(string section, string key)
        => _sections.TryGetValue(section ?? "", out var keys) && keys.Remove(key ?? "");

    /// <summary>Removes a whole section; returns true when it was present.</summary>
    public bool RemoveSection(string section)
    {
        section ??= "";
        if (!_sections.Remove(section)) return false;
        _sectionOrder.Remove(section);
        return true;
    }

    #endregion Section / key access

    #region Value parsing (mirrors the engine's atoi/atof helpers)

    /// <summary>Reads a raw string value, or null when the key is absent.</summary>
    public string? GetString(string section, string key)
        => _sections.TryGetValue(section ?? "", out var keys) && keys.TryGetValue(key ?? "", out var value) ? value : null;

    /// <summary>Reads a string value, falling back to <paramref name="fallback"/> when absent.</summary>
    public string GetStringOr(string section, string key, string fallback)
        => GetString(section, key) ?? fallback;

    /// <summary>Reads an integer value, falling back to <paramref name="fallback"/> when absent or unparseable.</summary>
    public int GetInt(string section, string key, int fallback) => ParseInt(GetString(section, key), fallback);

    /// <summary>Reads a floating-point value, falling back to <paramref name="fallback"/> when absent or unparseable.</summary>
    public float GetFloat(string section, string key, float fallback) => ParseFloat(GetString(section, key), fallback);

    /// <summary>Reads a boolean value; any non-zero integer is true.</summary>
    public bool GetBool(string section, string key, bool fallback)
    {
        var raw = GetString(section, key);
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return ParseInt(raw, fallback ? 1 : 0) != 0;
    }

    internal static int ParseInt(string? raw, int fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        raw = raw.Trim();
        // The engine's atoi stops at the first non-digit; mirror that by taking the leading integer.
        int end = 0;
        if (end < raw.Length && (raw[end] == '+' || raw[end] == '-')) end++;
        int start = end;
        while (end < raw.Length && char.IsDigit(raw[end])) end++;
        if (end == start) return fallback;
        return int.TryParse(raw.AsSpan(start, end - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) ? value : fallback;
    }

    internal static float ParseFloat(string? raw, float fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return float.TryParse(raw.Trim(), NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out float value) ? value : fallback;
    }

    #endregion Value parsing

    #region Writing

    /// <summary>Writes the TRN to disk as UTF-8 text.</summary>
    public void Write(string path) => Write(path, append: false);

    /// <summary>Writes the TRN to disk as UTF-8 text, optionally appending.</summary>
    public void Write(string path, bool append)
    {
        using var stream = new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write);
        Write(stream);
    }

    /// <summary>Writes the TRN to a byte array (UTF-8, no BOM).</summary>
    public byte[] ToBytes()
    {
        using var stream = new MemoryStream();
        Write(stream);
        return stream.ToArray();
    }

    /// <summary>Writes the TRN to a stream as UTF-8 text (no BOM).</summary>
    public void Write(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        foreach (var comment in _comments)
            writer.WriteLine(comment);
        if (_comments.Count > 0) writer.WriteLine();
        foreach (var section in _sectionOrder)
        {
            writer.WriteLine($"[{section}]");
            if (_sections.TryGetValue(section, out var keys))
                foreach (var pair in keys)
                    writer.WriteLine($"{pair.Key} = {pair.Value}");
            writer.WriteLine();
        }
    }

    #endregion Writing

    #region Core-game properties: [Sky]

    /// <summary>Height of the sky plane in meters. Default 100.</summary>
    public int SkyHeight
    {
        get => GetInt("Sky", "SkyHeight", 100);
        set => Set("Sky", "SkyHeight", value);
    }

    /// <summary>Type of sky to draw: 0 = stationary non-tiled clouds, 1 = "wind-blown" tiled clouds. Default 0.</summary>
    public int SkyType
    {
        get => GetInt("Sky", "SkyType", 0);
        set => Set("Sky", "SkyType", value);
    }

    /// <summary>Texture asset name applied to the sky cloud layer. Default "".</summary>
    public string SkyTexture
    {
        get => GetStringOr("Sky", "SkyTexture", "");
        set => Set("Sky", "SkyTexture", value);
    }

    /// <summary>Name of the sprite to use for the sun. Default "".</summary>
    public string SunTexture
    {
        get => GetStringOr("Sky", "SunTexture", "");
        set => Set("Sky", "SunTexture", value);
    }

    /// <summary>Texture asset name for the textured sky backdrop; empty or nonexistent disables it. Default "".</summary>
    public string BackdropTexture
    {
        get => GetStringOr("Sky", "BackdropTexture", "");
        set => Set("Sky", "BackdropTexture", value);
    }

    /// <summary>Distance in meters to the sky backdrop. Default 400.</summary>
    public int BackdropDistance
    {
        get => GetInt("Sky", "BackdropDistance", 400);
        set => Set("Sky", "BackdropDistance", value);
    }

    /// <summary>Height in meters of the sky backdrop. Default 50.</summary>
    public int BackdropHeight
    {
        get => GetInt("Sky", "BackdropHeight", 50);
        set => Set("Sky", "BackdropHeight", value);
    }

    /// <summary>Height in meters of the base of the sky backdrop. Default 0.</summary>
    public int BackdropBase
    {
        get => GetInt("Sky", "BackdropBase", 0);
        set => Set("Sky", "BackdropBase", value);
    }

    /// <summary>Texture blend type for the sky backdrop: 0 = normal, 1 = 1/3 translucent. Default 0.</summary>
    public int BackdropType
    {
        get => GetInt("Sky", "BackdropType", 0);
        set => Set("Sky", "BackdropType", value);
    }

    #endregion Core-game properties: [Sky]

    #region Core-game properties: [LightningBolt]

    /// <summary>Number of lightning bolts to track at once (0 disables the effect). Range 0..16, default 0.</summary>
    public int LightningBolts
    {
        get => GetInt("LightningBolt", "Bolts", 0);
        set => Set("LightningBolt", "Bolts", value);
    }

    /// <summary>Colour palette index for lightning bolts (0..255). Default 0 (white).</summary>
    public int LightningColor
    {
        get => GetInt("LightningBolt", "Color", 0);
        set => Set("LightningBolt", "Color", value);
    }

    /// <summary>Minimum time in milliseconds between lightning strikes on a channel. Default 5000.</summary>
    public int LightningMinDelay
    {
        get => GetInt("LightningBolt", "minDelay", 5000);
        set => Set("LightningBolt", "minDelay", value);
    }

    /// <summary>Maximum time in milliseconds between lightning strikes on a channel. Default 10000.</summary>
    public int LightningMaxDelay
    {
        get => GetInt("LightningBolt", "maxDelay", 10000);
        set => Set("LightningBolt", "maxDelay", value);
    }

    /// <summary>Duration in milliseconds of each lightning bolt. Default 200.</summary>
    public int LightningDuration
    {
        get => GetInt("LightningBolt", "Duration", 200);
        set => Set("LightningBolt", "Duration", value);
    }

    /// <summary>Distance in meters from the camera to generate a lightning bolt. Default 100.</summary>
    public int LightningDistance
    {
        get => GetInt("LightningBolt", "Distance", 100);
        set => Set("LightningBolt", "Distance", value);
    }

    /// <summary>Sound asset name to play on generating a lightning bolt. Default "".</summary>
    public string LightningSound
    {
        get => GetStringOr("LightningBolt", "Sound", "");
        set => Set("LightningBolt", "Sound", value);
    }

    #endregion Core-game properties: [LightningBolt]

    #region Core-game properties: [AnimatedScrounge]

    /// <summary>Reads the texture asset name for animated scrounge type <paramref name="type"/> (0..7). Default "".</summary>
    public string ScroungeType(int type)
    {
        if (type < 0 || type >= LAYER_COUNT) throw new ArgumentOutOfRangeException(nameof(type), $"Scrounge type must be 0..{LAYER_COUNT - 1}.");
        return GetStringOr("AnimatedScrounge", $"Type{type}", "");
    }

    /// <summary>Sets the texture asset name for animated scrounge type <paramref name="type"/> (0..7).</summary>
    public void SetScroungeType(int type, string value)
    {
        if (type < 0 || type >= LAYER_COUNT) throw new ArgumentOutOfRangeException(nameof(type), $"Scrounge type must be 0..{LAYER_COUNT - 1}.");
        Set("AnimatedScrounge", $"Type{type}", value);
    }

    /// <summary>Time in milliseconds between animation frames (technically the animation period). Default 100.</summary>
    public int ScroungeRate
    {
        get => GetInt("AnimatedScrounge", "Rate", 100);
        set => Set("AnimatedScrounge", "Rate", value);
    }

    /// <summary>Size in centimeters of each scrounge billboard sprite. Default 200.</summary>
    public int ScroungeSize
    {
        get => GetInt("AnimatedScrounge", "Size", 200);
        set => Set("AnimatedScrounge", "Size", value);
    }

    /// <summary>Maximum number of active scrounge objects. Range 1..64, default 32.</summary>
    public int ScroungeCount
    {
        get => GetInt("AnimatedScrounge", "Count", 32);
        set => Set("AnimatedScrounge", "Count", value);
    }

    /// <summary>Diameter in meters of the axis-aligned square area around the camera in which to generate scrounge objects. Default 200.</summary>
    public int ScroungeDiameter
    {
        get => GetInt("AnimatedScrounge", "Diameter", 200);
        set => Set("AnimatedScrounge", "Diameter", value);
    }

    #endregion Core-game properties: [AnimatedScrounge]

    #region Core-game properties: [AnimatedSky]

    /// <summary>Number of animated sky sprites to draw. Range 1..32, default 32.</summary>
    public int AnimatedSkyCount
    {
        get => GetInt("AnimatedSky", "Count", 32);
        set => Set("AnimatedSky", "Count", value);
    }

    /// <summary>Diameter in meters of the axis-aligned square area around the camera in which to generate animated sky objects. Default 400.</summary>
    public int AnimatedSkyDiameter
    {
        get => GetInt("AnimatedSky", "Diameter", 400);
        set => Set("AnimatedSky", "Diameter", value);
    }

    /// <summary>Minimum starting delay in milliseconds. Default 100.</summary>
    public int AnimatedSkyMinDelay
    {
        get => GetInt("AnimatedSky", "MinDelay", 100);
        set => Set("AnimatedSky", "MinDelay", value);
    }

    /// <summary>Maximum starting delay in milliseconds. Default 500.</summary>
    public int AnimatedSkyMaxDelay
    {
        get => GetInt("AnimatedSky", "MaxDelay", 500);
        set => Set("AnimatedSky", "MaxDelay", value);
    }

    /// <summary>Reads the texture asset name for animated sky type <paramref name="type"/> (0..7). Default "".</summary>
    public string AnimatedSkyAnim(int type)
    {
        if (type < 0 || type >= LAYER_COUNT) throw new ArgumentOutOfRangeException(nameof(type), $"Animated sky type must be 0..{LAYER_COUNT - 1}.");
        return GetStringOr("AnimatedSky", $"Anim{type}", "");
    }

    /// <summary>Sets the texture asset name for animated sky type <paramref name="type"/> (0..7).</summary>
    public void SetAnimatedSkyAnim(int type, string value)
    {
        if (type < 0 || type >= LAYER_COUNT) throw new ArgumentOutOfRangeException(nameof(type), $"Animated sky type must be 0..{LAYER_COUNT - 1}.");
        Set("AnimatedSky", $"Anim{type}", value);
    }

    #endregion Core-game properties: [AnimatedSky]

    #region Core-game properties: [World]

    /// <summary>CD track number to play (-1 disables music; 1..99). Default -1.</summary>
    public int WorldMusicTrack
    {
        get => GetInt("World", "MusicTrack", -1);
        set => Set("World", "MusicTrack", value);
    }

    /// <summary>Intro movie for the level (currently unsupported by the game). Default "".</summary>
    public string WorldIntroMovie
    {
        get => GetStringOr("World", "IntroMovie", "");
        set => Set("World", "IntroMovie", value);
    }

    /// <summary>Outro movie for the level (currently unsupported by the game). Default "".</summary>
    public string WorldOutroMovie
    {
        get => GetStringOr("World", "OutroMovie", "");
        set => Set("World", "OutroMovie", value);
    }

    #endregion Core-game properties: [World]

    #region Core-game properties: [Color]

    /// <summary>Palette asset name (.act): a 256-entry array of 3-byte RGB triplets. Default "".</summary>
    public string ColorPalette
    {
        get => GetStringOr("Color", "Palette", "");
        set => Set("Color", "Palette", value);
    }

    /// <summary>Luma table asset name (.lum): a 256×256 array of colour indices indexed by fog and illumination level. Default "".</summary>
    public string ColorLuma
    {
        get => GetStringOr("Color", "Luma", "");
        set => Set("Color", "Luma", value);
    }

    /// <summary>Translucency table asset name (.tbl) for software rendering: a 256×256 array of colour indices. Default "".</summary>
    public string ColorTranslucency
    {
        get => GetStringOr("Color", "Translucency", "");
        set => Set("Color", "Translucency", value);
    }

    /// <summary>Alpha table asset name (.alb) for software rendering: a 256×256 array of colour indices. Default "".</summary>
    public string ColorAlpha
    {
        get => GetStringOr("Color", "Alpha", "");
        set => Set("Color", "Alpha", value);
    }

    #endregion Core-game properties: [Color]

    #region Core-game properties: [Layer0]..[Layer7]

    /// <summary>Reads a procedural terrain-material layer definition (<see cref="TerrainLayer"/>). <paramref name="index"/> is 0..7.</summary>
    public TerrainLayer GetLayer(int index)
    {
        if (index < 0 || index >= LAYER_COUNT) throw new ArgumentOutOfRangeException(nameof(index), $"Layer index must be 0..{LAYER_COUNT - 1}.");
        var section = $"Layer{index}";
        return new TerrainLayer(
            GetInt(section, "ElevationStart", 4095),
            GetInt(section, "ElevationEnd", 4095),
            GetInt(section, "SlopeStart", 90),
            GetInt(section, "SlopeEnd", 90),
            GetInt(section, "Material", 8));
    }

    /// <summary>Writes a procedural terrain-material layer definition. <paramref name="index"/> is 0..7.</summary>
    public void SetLayer(int index, TerrainLayer layer)
    {
        if (index < 0 || index >= LAYER_COUNT) throw new ArgumentOutOfRangeException(nameof(index), $"Layer index must be 0..{LAYER_COUNT - 1}.");
        var section = $"Layer{index}";
        Set(section, "ElevationStart", layer.ElevationStart);
        Set(section, "ElevationEnd", layer.ElevationEnd);
        Set(section, "SlopeStart", layer.SlopeStart);
        Set(section, "SlopeEnd", layer.SlopeEnd);
        Set(section, "Material", layer.Material);
    }

    #endregion Core-game properties: [Layer0]..[Layer7]

    /// <summary>A single procedural terrain-material layer (<c>[Layer0]</c>..<c>[Layer7]</c>). MakeTRN uses these to assign materials procedurally; the game currently ignores them.</summary>
    public readonly struct TerrainLayer
    {
        /// <summary>Minimum elevation in decimeters for the layer (0..4095). Default 4095.</summary>
        public readonly int ElevationStart;
        /// <summary>Maximum elevation in decimeters for the layer (0..4095). Default 4095.</summary>
        public readonly int ElevationEnd;
        /// <summary>Minimum slope in degrees for the layer (0..90). Default 90.</summary>
        public readonly int SlopeStart;
        /// <summary>Maximum slope in degrees for the layer (0..90). Default 90.</summary>
        public readonly int SlopeEnd;
        /// <summary>Terrain material index to assign (0..7); 8 disables the layer.</summary>
        public readonly int Material;

        public TerrainLayer(int elevationStart, int elevationEnd, int slopeStart, int slopeEnd, int material)
        {
            ElevationStart = elevationStart;
            ElevationEnd = elevationEnd;
            SlopeStart = slopeStart;
            SlopeEnd = slopeEnd;
            Material = material;
        }
    }
}