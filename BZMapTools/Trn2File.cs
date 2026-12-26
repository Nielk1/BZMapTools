using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Bz2TrnFile;

/// <summary>An 8-bit RGBA colour, stored as four bytes (the engine's <c>DWORD</c> RGBA value).</summary>
public record Color32(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>The all-black, fully-transparent colour (0).</summary>
    public static readonly Color32 Transparent = new(0, 0, 0, 0);

    /// <summary>The opaque white colour used by the engine for <c>[Size] Color</c>.</summary>
    public static readonly Color32 White = new(255, 255, 255, 255);

    /// <summary>The engine's <c>RGBA_MAKE</c> packing: 0xAARRGGBB.</summary>
    public uint ToRgba() => (uint)(((uint)A << 24) | ((uint)R << 16) | ((uint)G << 8) | B);

    /// <summary>Unpacks an engine <c>DWORD</c> RGBA value (0xAARRGGBB) into a <see cref="Color32"/>.</summary>
    public static Color32 FromRgba(uint rgba) =>
        new((byte)((rgba >> 16) & 0xFF), (byte)((rgba >> 8) & 0xFF), (byte)(rgba & 0xFF), (byte)((rgba >> 24) & 0xFF));

    /// <summary>Formats the colour the way the engine writes colours: four space-separated 0-255 integers.</summary>
    public override string ToString() => $"{R} {G} {B} {A}";
}

/// <summary>
/// Reads and writes the Battlezone mission/terrain configuration file <c>&lt;name&gt;.TRN</c>.
///
/// <para>
/// The TRN file is a plain-text, Microsoft-INI-style file: <c>[Section]</c> headers followed by
/// <c>Key = Value</c> lines. BZCC/BZ2 read it through <c>ParameterDB</c>, which addresses keys by a
/// 32-bit CRC of the section name and of the key name, and parses values with <c>atoi</c>/<c>atof</c>/
/// <c>sscanf</c> rather than a typed schema â€” so <em>any</em> key is readable and an unknown key
/// simply falls back to a default. This class therefore keeps the raw text (sections, keys,
/// ordering, comments) as the source of truth and layers the engine's own lookups on top.
/// </para>
///
/// <para>
/// The keys the BZCC/BZ2 engine actually consumes from a TRN are modelled as first-class
/// properties below, each with the engine's own default. Those are:
/// </para>
/// <list type="bullet">
/// <item><c>[Size]</c> â€” Width, Depth, MinX, MinZ, MetersPerGrid, HeightGranularity, Height,
/// Color, Tile, Alpha1..Alpha3.</item>
/// <item><c>[NormalView]</c> â€” the view/atmosphere/sound block (DiffuseColor, SpecularColor,
/// SpecularPower, EmissiveColor, fog, sky, audio distances, error limits, ...).</item>
/// <item><c>[World]</c> â€” Gravity, AtmosphericDensity, WaterDensity, collision
/// damping/friction/restitution, MusicTrack.</item>
/// <item><c>[CellType]</c> â€” GradeSloped, GradeCliff, GridBoxMin/MaxHeight, GridBoxPadding.</item>
/// <item><c>[Texture]</c> â€” invisibletexture and friends.</item>
/// <item><c>[Water]</c> â€” WaterTexture&lt;N&gt;, BumpTexture&lt;N&gt;, WaterDiffuse&lt;N&gt;, ...</item>
/// </list>
/// </summary>
public sealed class Trn2File
{
    /// <summary>The number of tile/texture layers a BZCC/BZ2 map uses.</summary>
    public const int TILE_LAYERS = 4;

    /// <summary>
    /// The number of water layers the engine allocates (<c>terrain.h</c>: <c>MAX_WATERLAYERS</c>).
    /// The engine itself only reads <c>MAX_WATERLAYERS - 1</c> of them, so the accessible range of
    /// the per-layer accessors is 0..<c>MAX_WATERLAYERS - 2</c>.
    /// </summary>
    public const int MAX_WATERLAYERS = 15;

    /// <summary>The highest water-layer index the engine reads (<c>MAX_WATERLAYERS - 1</c>, i.e. 14).</summary>
    public const int MAX_WATERLAYERS_READABLE = MAX_WATERLAYERS - 1;

    private readonly Dictionary<string, Dictionary<string, string>> _sections =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _sectionOrder = new();
    private readonly List<string> _comments = new();

    /// <summary>Creates an empty TRN. Sections are added on demand via <see cref="Set"/> / <see cref="EnsureSection"/>.</summary>
    public Trn2File() { }

    #region Reading

    /// <summary>Reads a TRN file from disk.</summary>
    public static Trn2File Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    /// <summary>Reads a TRN file from its raw bytes.</summary>
    public static Trn2File Read(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        return Read(stream);
    }

    /// <summary>
    /// Reads a TRN file from a stream. The stream is not disposed here (the caller owns its
    /// lifetime), matching the convention used by <see cref="Bz2TerFile.TerFileBase"/>.
    /// </summary>
    public static Trn2File Read(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        var file = new Trn2File();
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
        => _sections.TryGetValue(section ?? "", out var keys)
            ? keys.Keys.ToArray()
            : (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>True when the section exists (even if it has no keys).</summary>
    public bool HasSection(string section) => _sections.ContainsKey(section ?? "");

    /// <summary>True when the section+key pair exists.</summary>
    public bool Has(string section, string key)
        => _sections.TryGetValue(section ?? "", out var keys) && keys.ContainsKey(key ?? "");

    /// <summary>Ensures <paramref name="section"/> exists, preserving file order, and returns it.</summary>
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

    /// <summary>Sets <c>Section.Key = Value</c>, creating the section when needed.</summary>
    public void Set(string section, string key, string value)
    {
        EnsureSection(section);
        _sections[section][key] = value;
    }

    /// <summary>Sets an integer key using the invariant culture.</summary>
    public void Set(string section, string key, int value) => Set(section, key, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Sets a floating-point key using the invariant culture.</summary>
    public void Set(string section, string key, float value) => Set(section, key, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Sets a boolean key the way the engine writes booleans (1/0).</summary>
    public void Set(string section, string key, bool value) => Set(section, key, value ? "1" : "0");

    /// <summary>Removes a key; returns true when it was present.</summary>
    public bool Remove(string section, string key)
        => _sections.TryGetValue(section ?? "", out var keys) && keys.Remove(key ?? "");

    /// <summary>Removes an entire section; returns true when it was present.</summary>
    public bool RemoveSection(string section)
    {
        if (!_sections.Remove(section ?? "")) return false;
        _sectionOrder.Remove(section ?? "");
        return true;
    }

    #endregion Section / key access

    #region Value parsing (mirrors ParameterDB)

    /// <summary>The raw string value of <c>Section.Key</c>, or null when absent.</summary>
    public string? GetString(string section, string key)
        => _sections.TryGetValue(section ?? "", out var keys) && keys.TryGetValue(key ?? "", out var value) ? value : null;

    /// <summary>Like <see cref="GetString"/>, but returns <paramref name="fallback"/> when the key is absent.</summary>
    public string GetStringOr(string section, string key, string fallback)
        => GetString(section, key) ?? fallback;

    /// <summary>
    /// Parses an integer the way the engine's <c>ParameterDB::GetInt</c> does: <c>atoi</c>, i.e.
    /// "read leading digits, stop at the first non-digit". A missing key yields
    /// <paramref name="fallback"/>.
    /// </summary>
    public int GetInt(string section, string key, int fallback) => ParseInt(GetString(section, key), fallback);

    /// <summary>Parses a float the way the engine's <c>ParameterDB::GetFloat</c> does (<c>atof</c>).</summary>
    public float GetFloat(string section, string key, float fallback) => ParseFloat(GetString(section, key), fallback);

    /// <summary>
    /// Parses a boolean the way the engine's <c>ParameterDB::GetBool</c> does: a leading non-zero
    /// digit is true, otherwise false. A missing key yields <paramref name="fallback"/>.
    /// </summary>
    public bool GetBool(string section, string key, bool fallback)
    {
        var raw = GetString(section, key);
        if (raw is null) return fallback;
        raw = raw.Trim();
        return raw.Length > 0 && raw[0] != '0';
    }

    /// <summary>
    /// Parses a colour the way the engine's <c>ParameterDB::GetColor</c> does: one to four
    /// whitespace-separated integers (R G B A, 0-255; missing components come from
    /// <paramref name="fallback"/>). A missing key yields <paramref name="fallback"/>.
    /// </summary>
    public Color32 GetColor(string section, string key, Color32 fallback)
    {
        var raw = GetString(section, key);
        if (raw is null) return fallback;
        var parts = SplitList(raw);
        if (parts.Length == 0) return fallback;
        return new Color32(
            parts.Length > 0 ? Clamp255(parts[0]) : fallback.R,
            parts.Length > 1 ? Clamp255(parts[1]) : fallback.G,
            parts.Length > 2 ? Clamp255(parts[2]) : fallback.B,
            parts.Length > 3 ? Clamp255(parts[3]) : fallback.A);
    }

    /// <summary>Parses a 3-component vector the way <c>ParameterDB::GetVector3D</c> does (<c>sscanf "%f %f %f"</c>).</summary>
    public Vector3F GetVector3F(string section, string key, Vector3F fallback)
    {
        var raw = GetString(section, key);
        if (raw is null) return fallback;
        var parts = SplitList(raw);
        return new Vector3F(
            parts.Length > 0 ? ParseFloat(parts[0], fallback.X) : fallback.X,
            parts.Length > 1 ? ParseFloat(parts[1], fallback.Y) : fallback.Y,
            parts.Length > 2 ? ParseFloat(parts[2], fallback.Z) : fallback.Z);
    }

    /// <summary>
    /// Splits a value into its components the way the engine's <c>sscanf</c>/<c>atoi</c> readers do:
    /// surrounding double quotes are ignored (they are common in hand-written TRN files), then the
    /// value is split on whitespace and commas.
    /// </summary>
    internal static string[] SplitList(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
            trimmed = trimmed[1..^1].Trim();
        return trimmed.Split(new[] { ' ', '\t', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
    }

    internal static int ParseInt(string? raw, int fallback)
    {
        if (raw is null) return fallback;
        raw = raw.Trim();
        if (raw.Length == 0) return fallback;
        int i = raw[0] == '+' || raw[0] == '-' ? 1 : 0;
        if (i >= raw.Length) return fallback;
        int start = i;
        while (i < raw.Length && raw[i] >= '0' && raw[i] <= '9') i++;
        if (i == start) return fallback;
        // atoi() parses a leading sign, then stops at the first non-digit; the sign is restored here.
        var digits = raw.AsSpan(start, i - start);
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return fallback;
        return raw[0] == '-' ? -value : value;
    }

    internal static float ParseFloat(string? raw, float fallback)
    {
        if (raw is null) return fallback;
        raw = raw.Trim();
        if (raw.Length == 0) return fallback;
        return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }

    private static byte Clamp255(string value) => (byte)Math.Clamp(ParseInt(value, 0), 0, 255);

    #endregion Value parsing (mirrors ParameterDB)

    #region Writing

    /// <summary>Writes the TRN file to disk.</summary>
    public void Write(string path)
    {
        using var stream = File.Create(path);
        Write(stream);
    }

    /// <summary>Writes the TRN file to a byte array.</summary>
    public byte[] ToBytes()
    {
        using var stream = new MemoryStream();
        Write(stream);
        return stream.ToArray();
    }

    /// <summary>Writes the TRN file to a stream (the stream is left open for the caller).</summary>
    public void Write(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        foreach (var section in _sectionOrder)
        {
            if (section.Length > 0)
            {
                writer.Write('[');
                writer.Write(section);
                writer.Write("]\r\n");
            }
            if (_sections.TryGetValue(section, out var keys))
                foreach (var pair in keys)
                {
                    writer.Write(pair.Key);
                    writer.Write('=');
                    writer.Write(pair.Value);
                    writer.Write("\r\n");
                }
            writer.Write("\r\n");
        }
        writer.Flush();
    }

    #endregion Writing

    #region Supporting value types

    /// <summary>A three-component single-precision vector (the engine's <c>Vector3D</c>).</summary>
    public readonly struct Vector3F
    {
        public readonly float X, Y, Z;
        public Vector3F(float x, float y, float z) { X = x; Y = y; Z = z; }
        public override string ToString() => $"{X} {Y} {Z}";
    }

    #endregion Supporting value types

    #region Core-game properties: [Size]

    /// <summary>
    /// The map's width in <em>meters</em>. The engine converts this to a grid count with
    /// <c>GridWidth = Width * (1/MetersPerGrid)</c> and rounds it up to a multiple of 32.
    /// The engine's default when the key is absent is -1, which produces a degenerate map.
    /// </summary>
    public int SizeWidth
    {
        get => GetInt("Size", "Width", -1);
        set => Set("Size", "Width", value);
    }

    /// <summary>The map's depth in meters (see <see cref="SizeWidth"/>).</summary>
    public int SizeDepth
    {
        get => GetInt("Size", "Depth", -1);
        set => Set("Size", "Depth", value);
    }

    /// <summary>The map's minimum X in meters. Default is <c>-Width/2</c> when absent.</summary>
    public int SizeMinX
    {
        get => GetInt("Size", "MinX", -SizeWidth / 2);
        set => Set("Size", "MinX", value);
    }

    /// <summary>The map's minimum Z in meters. Default is <c>-Depth/2</c> when absent.</summary>
    public int SizeMinZ
    {
        get => GetInt("Size", "MinZ", -SizeDepth / 2);
        set => Set("Size", "MinZ", value);
    }

    /// <summary>
    /// Meters per grid cell, as written in the file. Note the engine then rescales it:
    /// <c>METERS_PER_GRID = value * 4 / CLUSTER_SIZE</c> (so a file value of 8.0 becomes
    /// 2.0 m per vertex for a 16-vertex cluster). Default 8.0.
    /// </summary>
    public float SizeMetersPerGrid
    {
        get => GetFloat("Size", "MetersPerGrid", 8.0f);
        set => Set("Size", "MetersPerGrid", value);
    }

    /// <summary>
    /// Meters per height step: a height value of N maps to <c>N * HeightGranularity</c> meters.
    /// The engine clamps it to at least EPSILON to avoid a divide by zero. Default 0.1.
    /// </summary>
    public float SizeHeightGranularity
    {
        get => GetFloat("Size", "HeightGranularity", 0.1f);
        set => Set("Size", "HeightGranularity", value);
    }

    /// <summary>
    /// The height (in meters) used for clusters outside the map's terrain â€” the "empty zone"
    /// height. The engine stores it as an elevation (<c>Height / HeightGranularity</c>) and
    /// re-derives it, so the stored value is what was quantised. Default 0.0.
    /// </summary>
    public float SizeHeight
    {
        get => GetFloat("Size", "Height", 0.0f);
        set => Set("Size", "Height", value);
    }

    /// <summary>
    /// The colour of the empty-zone clusters (four 0-255 integers). Default opaque white.
    /// </summary>
    public Color32 SizeColor
    {
        get => GetColor("Size", "Color", new Color32(255, 255, 255, 255));
        set => Set("Size", "Color", $"{value.R} {value.G} {value.B} {value.A}");
    }

    /// <summary>The default tile index used for every layer when the per-layer keys are absent. Default 0.</summary>
    public int SizeTile
    {
        get => GetInt("Size", "Tile", 0);
        set => Set("Size", "Tile", value);
    }

    /// <summary>
    /// The default alpha of tile layer <paramref name="layer"/> (0-based, 0..2). The engine reads
    /// <c>Alpha1</c>..<c>Alpha3</c> â€” note it starts at 1 and stops short of layer 3.
    /// </summary>
    public int SizeAlpha(int layer)
    {
        if (layer < 0 || layer > 2) throw new ArgumentOutOfRangeException(nameof(layer), "Alpha1..Alpha3 only.");
        return GetInt("Size", $"Alpha{layer + 1}", 255);
    }

    /// <summary>Sets the default alpha of tile layer <paramref name="layer"/> (0-based, 0..2).</summary>
    public void SetSizeAlpha(int layer, int value)
    {
        if (layer < 0 || layer > 2) throw new ArgumentOutOfRangeException(nameof(layer), "Alpha1..Alpha3 only.");
        Set("Size", $"Alpha{layer + 1}", value);
    }

    #endregion Core-game properties: [Size]

    #region Core-game properties: [NormalView] (material, sky, fog, audio)

    /// <summary>The terrain material's diffuse colour, as written (float components 0-1, see <c>GetColorValue</c>).</summary>
    public string NormalViewDiffuseColor
    {
        get => GetStringOr("NormalView", "DiffuseColor", "1 1 1 1");
        set => Set("NormalView", "DiffuseColor", value);
    }

    /// <summary>The terrain material's specular colour.</summary>
    public string NormalViewSpecularColor
    {
        get => GetStringOr("NormalView", "SpecularColor", "1 1 1 1");
        set => Set("NormalView", "SpecularColor", value);
    }

    /// <summary>The terrain material's specular exponent. Default 100.0 in shipped maps.</summary>
    public float NormalViewSpecularPower
    {
        get => GetFloat("NormalView", "SpecularPower", 100.0f);
        set => Set("NormalView", "SpecularPower", value);
    }

    /// <summary>The terrain material's emissive colour.</summary>
    public string NormalViewEmissiveColor
    {
        get => GetStringOr("NormalView", "EmissiveColor", "0 0 0 1");
        set => Set("NormalView", "EmissiveColor", value);
    }

    /// <summary>Whether sky points are drawn as points rather than sprites. Default false.</summary>
    public bool NormalViewSkyPointsArePoints
    {
        get => GetBool("NormalView", "SkyPointsArePoints", false);
        set => Set("NormalView", "SkyPointsArePoints", value);
    }

    /// <summary>Whether sky points are drawn on both hemispheres. Default false.</summary>
    public bool NormalViewSkyPointsBothHemispheres
    {
        get => GetBool("NormalView", "SkyPointsBothHemispheres", false);
        set => Set("NormalView", "SkyPointsBothHemispheres", value);
    }

    /// <summary>Whether the sky is rendered in satellite view. Default false.</summary>
    public bool NormalViewSkyRenderInSatelliteView
    {
        get => GetBool("NormalView", "SkyRenderInSatelliteView", false);
        set => Set("NormalView", "SkyRenderInSatelliteView", value);
    }

    /// <summary>Random size variance applied to sky points. Default 0.5.</summary>
    public float NormalViewSkyPointsSizeVariance
    {
        get => GetFloat("NormalView", "SkyPointsSizeVariance", 0.5f);
        set => Set("NormalView", "SkyPointsSizeVariance", value);
    }

    /// <summary>Nearest horizon distance at which sky points begin to fade. Default 0.0.</summary>
    public float NormalViewSkyPointsHorizonFadeMin
    {
        get => GetFloat("NormalView", "SkyPointsHorizonFadeMin", 0.0f);
        set => Set("NormalView", "SkyPointsHorizonFadeMin", value);
    }

    /// <summary>Farthest horizon distance at which sky points have fully faded. Default 0.3.</summary>
    public float NormalViewSkyPointsHorizonFadeMax
    {
        get => GetFloat("NormalView", "SkyPointsHorizonFadeMax", 0.3f);
        set => Set("NormalView", "SkyPointsHorizonFadeMax", value);
    }

    /// <summary>Nearest horizon distance at which the sky dome begins to fade. Default 0.05.</summary>
    public float NormalViewSkyDomeHorizonFadeMin
    {
        get => GetFloat("NormalView", "SkyDomeHorizonFadeMin", 0.05f);
        set => Set("NormalView", "SkyDomeHorizonFadeMin", value);
    }

    /// <summary>Farthest horizon distance at which the sky dome has fully faded. Default 0.3.</summary>
    public float NormalViewSkyDomeHorizonFadeMax
    {
        get => GetFloat("NormalView", "SkyDomeHorizonFadeMax", 0.3f);
        set => Set("NormalView", "SkyDomeHorizonFadeMax", value);
    }

    /// <summary>Whether the sky dome receives lighting. Default true.</summary>
    public bool NormalViewApplyDomeLights
    {
        get => GetBool("NormalView", "ApplyDomeLights", true);
        set => Set("NormalView", "ApplyDomeLights", value);
    }

    /// <summary>
    /// Fog mode. The engine's default is <c>BZDXFOG_LINEAR</c> (3; the modes are NONE=0, EXP=1,
    /// EXP2=2, LINEAR=3). The engine clamps it to 0..3.
    /// </summary>
    public int NormalViewFogMode
    {
        get => GetInt("NormalView", "FogMode", 3);
        set => Set("NormalView", "FogMode", value);
    }

    /// <summary>Exponent applied to the fog density, used by the EXP/EXP2 modes. Default 0.01.</summary>
    public float NormalViewExponentFogDensity
    {
        get => GetFloat("NormalView", "ExponentFogDensity", 0.01f);
        set => Set("NormalView", "ExponentFogDensity", value);
    }

    /// <summary>Dome fogging mode, clamped by the engine to -1..1. Default -1 (off).</summary>
    public int NormalViewDomeFogging
    {
        get => GetInt("NormalView", "DomeFogging", -1);
        set => Set("NormalView", "DomeFogging", value);
    }

    /// <summary>Whether the dome is lit. Default true.</summary>
    public bool NormalViewDomeLighting
    {
        get => GetBool("NormalView", "DomeLighting", true);
        set => Set("NormalView", "DomeLighting", value);
    }

    /// <summary>Number of local-fog slices; the engine clamps it to 2..1024. Default 64.</summary>
    public int NormalViewLocalFogSlices
    {
        get => GetInt("NormalView", "LocalFogSlices", 64);
        set => Set("NormalView", "LocalFogSlices", value);
    }

    /// <summary>Multiplier on the local fog density. Default 0.025.</summary>
    public float NormalViewLocalFogDensityMult
    {
        get => GetFloat("NormalView", "LocalFogDensityMult", 0.025f);
        set => Set("NormalView", "LocalFogDensityMult", value);
    }

    /// <summary>The name of the local-fog volume texture used when the device supports one.</summary>
    public string NormalViewLocalFogTexturename
    {
        get => GetStringOr("NormalView", "LocalFogTexturename", "localfog_volumetexture.dds");
        set => Set("NormalView", "LocalFogTexturename", value);
    }

    /// <summary>Whether the water surface texture is drawn. Default true.</summary>
    public bool NormalViewDrawWaterTexture
    {
        get => GetBool("NormalView", "DrawWaterTexture", true);
        set => Set("NormalView", "DrawWaterTexture", value);
    }

    /// <summary>Whether standing below height zero in water damages the player. Default true.</summary>
    public bool NormalViewWaterDamageBelowHeightZero
    {
        get => GetBool("NormalView", "WaterDamageBelowHeightZero", true);
        set => Set("NormalView", "WaterDamageBelowHeightZero", value);
    }

    /// <summary>The alpha of the water's reflection of the world. Default 0.25.</summary>
    public float NormalViewReflectionAlpha
    {
        get => GetFloat("NormalView", "ReflectionAlpha", 0.25f);
        set => Set("NormalView", "ReflectionAlpha", value);
    }

    /// <summary>How far the reticle can interact with the terrain (the engine's key is misspelled "Rage"). Default 0.0.</summary>
    public float NormalViewReticleInteractRage
    {
        get => GetFloat("NormalView", "ReticleInteractRage", 0.0f);
        set => Set("NormalView", "ReticleInteractRage", value);
    }

    /// <summary>Whether buildings may be placed on water. Default false.</summary>
    public bool NormalViewAllowBuildingOnWater
    {
        get => GetBool("NormalView", "AllowBuildingOnWater", false);
        set => Set("NormalView", "AllowBuildingOnWater", value);
    }

    /// <summary>Whether underwater buildings are checked at all. Default true.</summary>
    public bool NormalViewCheckUnderwaterBuildings
    {
        get => GetBool("NormalView", "CheckUnderwaterBuildings", true);
        set => Set("NormalView", "CheckUnderwaterBuildings", value);
    }

    /// <summary>Fraction of the maximum dome radius the dome may reach. Default 0.95.</summary>
    public float NormalViewMaxDomeRadiusPct
    {
        get => GetFloat("NormalView", "MaxDomeRadiusPct", 0.95f);
        set => Set("NormalView", "MaxDomeRadiusPct", value);
    }

    /// <summary>Reverb index used outside (XAUDIO2FX_I3DL2_PRESET_FOREST). Default 0.</summary>
    public int NormalViewOutsideReverbIndex
    {
        get => GetInt("NormalView", "OutsideReverbIndex", 0);
        set => Set("NormalView", "OutsideReverbIndex", value);
    }

    /// <summary>Reverb index used inside (XAUDIO2FX_I3DL2_PRESET_STONEROOM). Default 7.</summary>
    public int NormalViewInsideReverbIndex
    {
        get => GetInt("NormalView", "InsideReverbIndex", 7);
        set => Set("NormalView", "InsideReverbIndex", value);
    }

    /// <summary>Reverb index used underwater (XAUDIO2FX_I3DL2_PRESET_UNDERWATER). Default 23.</summary>
    public int NormalViewUnderwaterReverbIndex
    {
        get => GetInt("NormalView", "UnderwaterReverbIndex", 23);
        set => Set("NormalView", "UnderwaterReverbIndex", value);
    }

    /// <summary>The engine's <c>MAX_SOUND_DIST</c>: the default maximum audible distance for
    /// every sound category. 500.0 (see GAS.H).</summary>
    public const float MAX_SOUND_DIST = 500.0f;

    /// <summary>The engine's default minimum audible distance for every sound category. 20.0.</summary>
    public const float MIN_SOUND_DIST = 20.0f;

    /// <summary>Maximum audible distance for weapons. Default <see cref="MAX_SOUND_DIST"/> (500.0).</summary>
    public float NormalViewWeaponMaxDist
    {
        get => GetFloat("NormalView", "WeaponMaxDist", MAX_SOUND_DIST);
        set => Set("NormalView", "WeaponMaxDist", value);
    }

    /// <summary>Maximum audible distance for vehicles. Default <see cref="MAX_SOUND_DIST"/> (500.0).</summary>
    public float NormalViewVehicleMaxDist
    {
        get => GetFloat("NormalView", "VehicleMaxDist", MAX_SOUND_DIST);
        set => Set("NormalView", "VehicleMaxDist", value);
    }

    /// <summary>Maximum audible distance for ordnance. Default <see cref="MAX_SOUND_DIST"/> (500.0).</summary>
    public float NormalViewOrdnanceMaxDist
    {
        get => GetFloat("NormalView", "OrdnanceMaxDist", MAX_SOUND_DIST);
        set => Set("NormalView", "OrdnanceMaxDist", value);
    }

    /// <summary>Maximum audible distance for explosions. Default <see cref="MAX_SOUND_DIST"/> (500.0).</summary>
    public float NormalViewExplosionMaxDist
    {
        get => GetFloat("NormalView", "ExplosionMaxDist", MAX_SOUND_DIST);
        set => Set("NormalView", "ExplosionMaxDist", value);
    }

    /// <summary>Maximum audible distance for ambient sound. Default <see cref="MAX_SOUND_DIST"/> (500.0).</summary>
    public float NormalViewAmbientMaxDist
    {
        get => GetFloat("NormalView", "AmbientMaxDist", MAX_SOUND_DIST);
        set => Set("NormalView", "AmbientMaxDist", value);
    }

    /// <summary>Per-layer terrain height LOD error limit, 0-based index 0..2. The engine's defaults
    /// are 0.00006, 0.00002 and 0.000008 for layers 0, 1 and 2.</summary>
    public float NormalViewHeightErrorLimit(int index)
    {
        if (index < 0 || index > 2) throw new ArgumentOutOfRangeException(nameof(index), "HeightErrorLimit0..2 only.");
        return GetFloat("NormalView", $"HeightErrorLimit{index}", DEFAULT_HEIGHT_ERROR_LIMIT[index]);
    }

    /// <summary>Sets a per-layer terrain height LOD error limit (0..2).</summary>
    public void SetNormalViewHeightErrorLimit(int index, float value)
    {
        if (index < 0 || index > 2) throw new ArgumentOutOfRangeException(nameof(index), "HeightErrorLimit0..2 only.");
        Set("NormalView", $"HeightErrorLimit{index}", value);
    }

    /// <summary>Per-layer terrain colour LOD error limit, 0-based index 0..2. The engine's defaults
    /// are 0.1, 0.01 and 0.001 for layers 0, 1 and 2.</summary>
    public float NormalViewColorErrorLimit(int index)
    {
        if (index < 0 || index > 2) throw new ArgumentOutOfRangeException(nameof(index), "ColorErrorLimit0..2 only.");
        return GetFloat("NormalView", $"ColorErrorLimit{index}", DEFAULT_COLOR_ERROR_LIMIT[index]);
    }

    /// <summary>Sets a per-layer terrain colour LOD error limit (0..2).</summary>
    public void SetNormalViewColorErrorLimit(int index, float value)
    {
        if (index < 0 || index > 2) throw new ArgumentOutOfRangeException(nameof(index), "ColorErrorLimit0..2 only.");
        Set("NormalView", $"ColorErrorLimit{index}", value);
    }

    /// <summary>The engine's per-layer default terrain height LOD error limits (see <c>TerrainClass::s_HeightErrorLimit</c>).</summary>
    public static readonly float[] DEFAULT_HEIGHT_ERROR_LIMIT = { 0.00006f, 0.00002f, 0.000008f };

    /// <summary>The engine's per-layer default terrain colour LOD error limits (see <c>TerrainClass::s_ColorErrorLimit</c>).</summary>
    public static readonly float[] DEFAULT_COLOR_ERROR_LIMIT = { 0.1f, 0.01f, 0.001f };

    /// <summary>The audio track index for a given world index (0-based). The engine reads
    /// <c>MusicTrack</c> as a single value, or <c>MusicTrack1</c>..<c>MusicTrack7</c> individually.</summary>
    public int NormalViewMusicTrack(int index)
    {
        if (index < 0 || index > 2) throw new ArgumentOutOfRangeException(nameof(index), "MusicTrack1..MusicTrack3 only.");
        return GetInt("NormalView", $"MusicTrack{index + 1}", -1);
    }

    /// <summary>Sets the audio track index for a given world index (0-based).</summary>
    public void SetNormalViewMusicTrack(int index, int value)
    {
        if (index < 0 || index > 2) throw new ArgumentOutOfRangeException(nameof(index), "MusicTrack1..MusicTrack3 only.");
        Set("NormalView", $"MusicTrack{index + 1}", value);
    }

    #endregion Core-game properties: [NormalView] (material, sky, fog, audio)

    #region Core-game properties: [World]

    /// <summary>Downward acceleration in meters per second squared. Default 12.5 (<c>DEFAULT_GRAVITY</c>).</summary>
    public float WorldGravity
    {
        get => GetFloat("World", "Gravity", 12.5f);
        set => Set("World", "Gravity", value);
    }

    /// <summary>How quickly the atmosphere thins with altitude. Default 1.0.</summary>
    public float WorldAtmosphericDensity
    {
        get => GetFloat("World", "AtmosphericDensity", 1.0f);
        set => Set("World", "AtmosphericDensity", value);
    }

    /// <summary>Low-pass filter applied to the atmospheric density. Default 0.0.</summary>
    public float WorldAtmosphericDensityLPF
    {
        get => GetFloat("World", "AtmosphericDensityLPF", 0.0f);
        set => Set("World", "AtmosphericDensityLPF", value);
    }

    /// <summary>How dense the water is (drag on submerged objects). Default 1.0.</summary>
    public float WorldWaterDensity
    {
        get => GetFloat("World", "WaterDensity", 1.0f);
        set => Set("World", "WaterDensity", value);
    }

    /// <summary>Damping applied to linear collision motion. Default 0.0.</summary>
    public float WorldCollisionLinearDamping
    {
        get => GetFloat("World", "CollisionLinearDamping", 0.0f);
        set => Set("World", "CollisionLinearDamping", value);
    }

    /// <summary>Damping applied to angular collision motion. Default 0.0.</summary>
    public float WorldCollisionAngularDamping
    {
        get => GetFloat("World", "CollisionAngularDamping", 0.0f);
        set => Set("World", "CollisionAngularDamping", value);
    }

    /// <summary>Friction applied to collisions. Default 0.2 (the engine uses 0.1 at the second call site).</summary>
    public float WorldCollisionFriction
    {
        get => GetFloat("World", "CollisionFriction", 0.2f);
        set => Set("World", "CollisionFriction", value);
    }

    /// <summary>Bounciness applied to collisions. Default 0.0.</summary>
    public float WorldCollisionRestitution
    {
        get => GetFloat("World", "CollisionRestitution", 0.0f);
        set => Set("World", "CollisionRestitution", value);
    }

    /// <summary>The music track index for a given world index (0-based).</summary>
    public int WorldMusicTrack(int index)
    {
        if (index < 0 || index > 2) throw new ArgumentOutOfRangeException(nameof(index), "MusicTrack1..MusicTrack3 only.");
        return GetInt("World", $"MusicTrack{index + 1}", -1);
    }

    /// <summary>Sets the music track index for a given world index (0-based).</summary>
    public void SetWorldMusicTrack(int index, int value)
    {
        if (index < 0 || index > 2) throw new ArgumentOutOfRangeException(nameof(index), "MusicTrack1..MusicTrack3 only.");
        Set("World", $"MusicTrack{index + 1}", value);
    }

    #endregion Core-game properties: [World]

    #region Core-game properties: [CellType]

    /// <summary>
    /// The default cell type used for the whole map. Default 0 (LAND).
    /// The engine reads this as the fallback for every cell that has no explicit
    /// <c>CellType0</c>..<c>CellTypeN</c> entry.
    /// </summary>
    public int CellTypeDefault
    {
        get => GetInt("CellType", "Default", 0);
        set => Set("CellType", "Default", value);
    }

    /// <summary>Looks up the cell type of a specific cell index; falls back to <see cref="CellTypeDefault"/>.</summary>
    public int GetCellType(int index) => GetInt("CellType", $"CellType{index}", CellTypeDefault);

    /// <summary>Sets the cell type of a specific cell index.</summary>
    public void SetCellType(int index, int value) => Set("CellType", $"CellType{index}", value);

    /// <summary>
    /// The height difference (in grid cells, scaled by <see cref="SizeMetersPerGrid"/> at use time)
    /// above which the terrain is treated as sloped rather than flat. Default 0.3.
    /// </summary>
    public float CellTypeGradeSloped
    {
        get => GetFloat("CellType", "GradeSloped", 0.3f);
        set => Set("CellType", "GradeSloped", value);
    }

    /// <summary>The height difference (in grid cells) above which the terrain is a cliff. Default 0.75.</summary>
    public float CellTypeGradeCliff
    {
        get => GetFloat("CellType", "GradeCliff", 0.75f);
        set => Set("CellType", "GradeCliff", value);
    }

    /// <summary>The lowest height (in meters) at which the terrain is considered a "box". Default 0.5.</summary>
    public float CellTypeGridBoxMinHeight
    {
        get => GetFloat("CellType", "GridBoxMinHeight", 0.5f);
        set => Set("CellType", "GridBoxMinHeight", value);
    }

    /// <summary>The highest height (in meters) at which the terrain is considered a "box". Default 16.0.</summary>
    public float CellTypeGridBoxMaxHeight
    {
        get => GetFloat("CellType", "GridBoxMaxHeight", 16.0f);
        set => Set("CellType", "GridBoxMaxHeight", value);
    }

    /// <summary>Extra padding (in meters) applied to the grid-box collision volume. Default 0.0.</summary>
    public float CellTypeGridBoxPadding
    {
        get => GetFloat("CellType", "GridBoxPadding", 0.0f);
        set => Set("CellType", "GridBoxPadding", value);
    }

    #endregion Core-game properties: [CellType]

    #region Core-game properties: [Texture]

    /// <summary>
    /// The name of the texture used to mark regions that must not be rendered (the engine CRCs the
    /// filename and uses 0 when absent). The default is the empty string, i.e. "no invisible texture".
    /// </summary>
    public string TextureInvisibleTexture
    {
        get => GetStringOr("Texture", "invisibletexture", "");
        set => Set("Texture", "invisibletexture", value);
    }

    #endregion Core-game properties: [Texture]

    #region Core-game properties: [Water]

    /// <summary>Reads a per-water-layer string value from <c>[Water]</c> (keys are 1-based, <c>{key}{layer+1}</c>).</summary>
    private string GetWaterLayerString(int layer, string key, string fallback)
    {
        if (layer < 0 || layer > MAX_WATERLAYERS_READABLE) throw new ArgumentOutOfRangeException(nameof(layer), $"Water layer must be 0..{MAX_WATERLAYERS_READABLE}.");
        return GetStringOr("Water", $"{key}{layer + 1}", fallback);
    }

    /// <summary>Writes a per-water-layer string value to <c>[Water]</c> (keys are 1-based).</summary>
    private void SetWaterLayerString(int layer, string key, string value)
    {
        if (layer < 0 || layer > MAX_WATERLAYERS_READABLE) throw new ArgumentOutOfRangeException(nameof(layer), $"Water layer must be 0..{MAX_WATERLAYERS_READABLE}.");
        Set("Water", $"{key}{layer + 1}", value);
    }

    /// <summary>The surface texture of water layer <paramref name="layer"/> (0-based). Default "".</summary>
    public string WaterTexture(int layer) => GetWaterLayerString(layer, "WaterTexture", "");

    /// <summary>Sets the surface texture of water layer <paramref name="layer"/> (0-based).</summary>
    public void SetWaterTexture(int layer, string value) => SetWaterLayerString(layer, "WaterTexture", value);

    /// <summary>The bump/normal texture of water layer <paramref name="layer"/> (0-based). Default "".</summary>
    public string BumpTexture(int layer) => GetWaterLayerString(layer, "BumpTexture", "");

    /// <summary>Sets the bump/normal texture of water layer <paramref name="layer"/> (0-based).</summary>
    public void SetBumpTexture(int layer, string value) => SetWaterLayerString(layer, "BumpTexture", value);

    /// <summary>The diffuse colour of water layer <paramref name="layer"/> (0-based). Default "1 1 1 1".</summary>
    public string WaterDiffuse(int layer) => GetWaterLayerString(layer, "WaterDiffuse", "1 1 1 1");

    /// <summary>Sets the diffuse colour of water layer <paramref name="layer"/> (0-based).</summary>
    public void SetWaterDiffuse(int layer, string value) => SetWaterLayerString(layer, "WaterDiffuse", value);

    /// <summary>The specular colour of water layer <paramref name="layer"/> (0-based). Default "1 1 1 1".</summary>
    public string WaterSpecular(int layer) => GetWaterLayerString(layer, "WaterSpecular", "1 1 1 1");

    /// <summary>Sets the specular colour of water layer <paramref name="layer"/> (0-based).</summary>
    public void SetWaterSpecular(int layer, string value) => SetWaterLayerString(layer, "WaterSpecular", value);

    /// <summary>The water name of layer <paramref name="layer"/> (0-based). Default "".</summary>
    public string WaterName(int layer) => GetWaterLayerString(layer, "WaterName", "");

    /// <summary>Sets the water name of layer <paramref name="layer"/> (0-based).</summary>
    public void SetWaterName(int layer, string value) => SetWaterLayerString(layer, "WaterName", value);

    /// <summary>Whether water layer <paramref name="layer"/> (0-based) is rendered when submerged. Default false.</summary>
    public bool WaterUnderground(int layer)
    {
        if (layer < 0 || layer > MAX_WATERLAYERS_READABLE) throw new ArgumentOutOfRangeException(nameof(layer), $"Water layer must be 0..{MAX_WATERLAYERS_READABLE}.");
        return GetBool("NormalView", $"WaterUnderground{layer + 1}", false);
    }

    /// <summary>Sets whether water layer <paramref name="layer"/> (0-based) is rendered when submerged.</summary>
    public void SetWaterUnderground(int layer, bool value)
    {
        if (layer < 0 || layer > MAX_WATERLAYERS_READABLE) throw new ArgumentOutOfRangeException(nameof(layer), $"Water layer must be 0..{MAX_WATERLAYERS_READABLE}.");
        Set("NormalView", $"WaterUnderground{layer + 1}", value);
    }

    /// <summary>Whether water layer <paramref name="layer"/> (0-based) uses its own height when submerged. Default false.</summary>
    public bool UseWaterHeightUnderground(int layer)
    {
        if (layer < 0 || layer > MAX_WATERLAYERS_READABLE) throw new ArgumentOutOfRangeException(nameof(layer), $"Water layer must be 0..{MAX_WATERLAYERS_READABLE}.");
        return GetBool("NormalView", $"UseWaterHeightUnderground{layer + 1}", false);
    }

    /// <summary>Sets whether water layer <paramref name="layer"/> (0-based) uses its own height when submerged.</summary>
    public void SetUseWaterHeightUnderground(int layer, bool value)
    {
        if (layer < 0 || layer > MAX_WATERLAYERS_READABLE) throw new ArgumentOutOfRangeException(nameof(layer), $"Water layer must be 0..{MAX_WATERLAYERS_READABLE}.");
        Set("NormalView", $"UseWaterHeightUnderground{layer + 1}", value);
    }

    #endregion Core-game properties: [Water]
}