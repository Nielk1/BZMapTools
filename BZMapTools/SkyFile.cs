using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Bz2SkyFile;

/// <summary>An engine <c>ColorValue</c>: four single-precision components (r, g, b, a).</summary>
public readonly struct ColorValue
{
    public readonly float R, G, B, A;
    public ColorValue(float r, float g, float b, float a) { R = r; G = g; B = b; A = a; }
    public override string ToString() => $"{R} {G} {B} {A}";
}

/// <summary>The engine's <c>SKY_INFO</c> record (chunk <c>'SKY1'</c>), as stored in a SKY file.</summary>
public sealed class SkyInfo
{
    public ColorValue FogColor { get; set; }
    public float FogStart { get; set; }
    public float FogEnd { get; set; }
    public float VisibilityRange { get; set; }
    public float SunPeriod { get; set; }
    public float SunAngle { get; set; }
    public float SunAngleR { get; set; }
    public float SunVelocR { get; set; }
    public ColorValue SunColor { get; set; }
    public ColorValue AmbientColor { get; set; }
    public int SkyType { get; set; }
    public float SkyHeight { get; set; }
    public byte[] SkyTextureName { get; set; } = Array.Empty<byte>();
    /// <summary>The engine's <c>Color</c> (four bytes: b, g, r, a).</summary>
    public byte[] SkyColor { get; set; } = new byte[4];
    public int SkyModulate { get; set; }
    public byte[] SunTextureName { get; set; } = Array.Empty<byte>();
    public float USpeed { get; set; }
    public float VSpeed { get; set; }
    public float TileSize { get; set; }
    public int SkyFlags { get; set; }
    public float PlanetDistance { get; set; }
    public float PlanetAzim { get; set; }
    public float FogBreak { get; set; }
    public float SunSize { get; set; }
    public float SunDistance { get; set; }
    public float FloatDummy { get; set; }
    public int[] IntDummy { get; set; } = new int[4];
}

/// <summary>
/// The engine's legacy <c>RainInfoOld</c> record (BZ2 <c>.ATM</c> atmosphere record). This is the
/// pre-<c>.SKY</c> rain block, stored as a naked fixed-size record inside the <c>.ATM</c> container.
/// </summary>
public sealed class RainInfoOld
{
    /// <summary>Width of a rain block in metres.</summary>
    public float BlockSize { get; set; }
    /// <summary>N x N strings in each block (in x and z direction).</summary>
    public int StringGrids { get; set; }
    /// <summary>This many beads on each string.</summary>
    public int BeadCount { get; set; }
    /// <summary>Bead width.</summary>
    public float BeadWidth { get; set; }
    /// <summary>Bead height.</summary>
    public float BeadHeight { get; set; }
    /// <summary>Bead fall speed.</summary>
    public float BeadSpeed { get; set; }
    /// <summary>The engine's <c>Color</c> (four bytes: b, g, r, a).</summary>
    public byte[] BeadColor { get; set; } = new byte[4];
    /// <summary>Bead texture name (NUL-terminated, fixed 32 bytes on disk).</summary>
    public byte[] TextureName { get; set; } = Array.Empty<byte>();
    /// <summary>MODULATE =&gt; multiply, BLEND =&gt; alpha blend.</summary>
    public bool Modulate { get; set; }
    /// <summary>Angle from down (in degrees) in the x-y plane.</summary>
    public float StringAngle { get; set; }
    /// <summary>If &gt; 0, rain stays on for that many seconds.</summary>
    public float OnPeriod { get; set; }
    /// <summary>If &gt; 0, rain restarts after being off for this long.</summary>
    public float OffPeriod { get; set; }
    /// <summary>No drops closer than this.</summary>
    public float MinDist { get; set; }
    /// <summary>Reduce size of drops closer than this.</summary>
    public float CutDist { get; set; }
    /// <summary>No drops further than this.</summary>
    public float MaxDist { get; set; }
}

/// <summary>
/// A SKY chunk that the parser recognises by tag but does not (yet) fully decode: its four-byte tag, the
/// decoded tag kind and the raw payload. Unknown and partially-known chunks are preserved verbatim so nothing
/// is lost and a future chunk neither corrupts the walk nor is silently dropped.
/// </summary>
public sealed class RawChunk
{
    /// <summary>The chunk's four-byte tag as a little-endian value.</summary>
    public uint Type { get; init; }
    /// <summary>The tag rendered as four ASCII characters (non-printable bytes shown as <c>'?'</c>).</summary>
    public string Tag { get; init; } = string.Empty;
    /// <summary>The recognised tag kind, or <see cref="SkyChunkTags.Unknown"/> when the tag is not yet known.</summary>
    public int TagKind { get; init; } = SkyChunkTags.Unknown;
    /// <summary>The raw payload bytes.</summary>
    public byte[] Data { get; init; } = Array.Empty<byte>();
}

/// <summary>The four-byte chunk tags recognised by <see cref="SkyFile"/> (values are small integer kinds).</summary>
public static class SkyChunkTags
{
    /// <summary>A tag the parser does not recognise.</summary>
    public const int Unknown = 0;
    /// <summary><c>'SKY_'</c> — the file-version marker.</summary>
    public const int SkyVersion = 1;
    /// <summary><c>'SKY1'</c> — the current <c>SKY_INFO</c> record.</summary>
    public const int SkyInfo = 2;
    /// <summary><c>'SKY '</c> — the legacy <c>SKY_INFO_OLD</c> record.</summary>
    public const int SkyInfoOld = 3;
    /// <summary><c>'FLAG'</c> — sky flags.</summary>
    public const int Flag = 4;
    /// <summary><c>'EMOD'</c> — the environment/dome module.</summary>
    public const int Emod = 5;
    /// <summary><c>'RAIN'</c> — the rain particle block.</summary>
    public const int Rain = 6;
    /// <summary><c>'SPLT'</c> — the splash particle block.</summary>
    public const int Splt = 7;
    /// <summary><c>'STAR'</c> — the starfield block.</summary>
    public const int Star = 8;
    /// <summary><c>'FOG '</c> — the fog block.</summary>
    public const int Fog = 9;
    /// <summary><c>'MIRR'</c> — the mirror block.</summary>
    public const int Mirror = 10;
    /// <summary><c>'WATR'</c> — the water block.</summary>
    public const int Water = 11;
    /// <summary><c>'BOLT'</c> — the lightning-bolt block.</summary>
    public const int Bolt = 12;
    /// <summary><c>'ENV_'</c> — the environment texture name.</summary>
    public const int Env = 13;
    /// <summary><c>'ENVC'</c> — the environment colour.</summary>
    public const int EnvColor = 14;
    /// <summary><c>'SPRT'</c> — the sprite/particle block (a list of particle-system descriptors).</summary>
    public const int Sprt = 15;
}

/// <summary>The engine's environment/dome module (chunk <c>'EMOD'</c>): the sky-dome mesh and its lighting.</summary>
public sealed class DomeInfo
{
    /// <summary>The four raw bytes of the leading <c>Color</c>-like field (b, g, r, a).</summary>
    public byte[] Color { get; set; } = new byte[4];
    /// <summary>The dome mesh name (e.g. <c>plutodome.xsi</c>), NUL-terminated.</summary>
    public string MeshName { get; set; } = string.Empty;
    /// <summary>The dome height.</summary>
    public float Height { get; set; }
    /// <summary>The raw payload bytes (so nothing is lost).</summary>
    public byte[] Raw { get; set; } = Array.Empty<byte>();
}

/// <summary>
/// A particle-system descriptor — the shared shape of the engine's rain/splash/star bead blocks
/// (<c>RainInfoOld</c>, the <c>'RAIN'</c>/<c>'SPLT'</c>/<c>'STAR'</c> chunks and the legacy ATM records).
/// </summary>
public sealed class ParticleSystem
{
    /// <summary>Width of a block in metres.</summary>
    public float BlockSize { get; set; }
    /// <summary>N x N strings in each block (in x and z direction).</summary>
    public int StringGrids { get; set; }
    /// <summary>This many beads on each string.</summary>
    public int BeadCount { get; set; }
    /// <summary>Bead width.</summary>
    public float BeadWidth { get; set; }
    /// <summary>Bead height.</summary>
    public float BeadHeight { get; set; }
    /// <summary>Bead fall speed.</summary>
    public float BeadSpeed { get; set; }
    /// <summary>The engine's <c>Color</c> (four bytes: b, g, r, a).</summary>
    public byte[] Color { get; set; } = new byte[4];
    /// <summary>Bead texture name (NUL-terminated, fixed 32 bytes on disk).</summary>
    public string TextureName { get; set; } = string.Empty;
    /// <summary>MODULATE =&gt; multiply, BLEND =&gt; alpha blend.</summary>
    public bool Modulate { get; set; }
    /// <summary>Angle from down (in degrees) in the x-y plane.</summary>
    public float StringAngle { get; set; }
    /// <summary>If &gt; 0, the effect stays on for that many seconds.</summary>
    public float OnPeriod { get; set; }
    /// <summary>If &gt; 0, the effect restarts after being off for this long.</summary>
    public float OffPeriod { get; set; }
    /// <summary>No beads closer than this.</summary>
    public float MinDist { get; set; }
    /// <summary>Cut distance.</summary>
    public float CutDist { get; set; }
    /// <summary>Max distance.</summary>
    public float MaxDist { get; set; }
}

/// <summary>The engine's fog block (chunk <c>'FOG '</c>): a fixed array of fog-density samples (surfaced raw).</summary>
public sealed class FogInfo
{
    /// <summary>The raw fog sample bytes.</summary>
    public byte[] Samples { get; set; } = Array.Empty<byte>();
}

/// <summary>The engine's mirror block (chunk <c>'MIRR'</c>): a single mirror factor.</summary>
public sealed class MirrorInfo
{
    /// <summary>The mirror factor (a float).</summary>
    public float Factor { get; set; }
}

/// <summary>The engine's water block (chunk <c>'WATR'</c>): the water colour and a few scale factors.</summary>
public sealed class WaterInfo
{
    /// <summary>The water colour (four raw bytes: b, g, r, a).</summary>
    public byte[] Color { get; set; } = new byte[4];
    /// <summary>The raw water block bytes.</summary>
    public byte[] Raw { get; set; } = Array.Empty<byte>();
}

/// <summary>The engine's lightning-bolt block (chunk <c>'BOLT'</c>).</summary>
public sealed class BoltInfo
{
    /// <summary>The raw bolt block bytes.</summary>
    public byte[] Raw { get; set; } = Array.Empty<byte>();
}

/// <summary>
/// The usable, structure-first view of an atmosphere file: a tree of sub-structures rather than a flat list of
/// blobs. Every recognised subsystem is decoded into its own record; unknown chunks are preserved in
/// <see cref="OtherChunks"/> so nothing is lost. This is the form the StrataView editor presents.
/// </summary>
public sealed class SkyData
{
    /// <summary>The file version (from the <c>'SKY_'</c> chunk); 0 when absent.</summary>
    public int Version { get; set; }
    /// <summary>The current <c>SKY_INFO</c> record (chunk <c>'SKY1'</c>), when present.</summary>
    public SkyInfo? Info { get; set; }
    /// <summary>The legacy <c>SKY_INFO_OLD</c> record (chunk <c>'SKY '</c>), when present.</summary>
    public SkyInfo? InfoOld { get; set; }
    /// <summary>The sky flags (chunk <c>'FLAG'</c>), when present.</summary>
    public int? Flags { get; set; }
    /// <summary>The environment/dome module (chunk <c>'EMOD'</c>), when present.</summary>
    public DomeInfo? Dome { get; set; }
    /// <summary>The rain particle block (chunk <c>'RAIN'</c>), when present.</summary>
    public ParticleSystem? Rain { get; set; }
    /// <summary>The splash particle block (chunk <c>'SPLT'</c>), when present.</summary>
    public ParticleSystem? Splash { get; set; }
    /// <summary>The starfield block (chunk <c>'STAR'</c>), when present.</summary>
    public ParticleSystem? Stars { get; set; }
    /// <summary>The fog block (chunk <c>'FOG '</c>), when present.</summary>
    public FogInfo? Fog { get; set; }
    /// <summary>The mirror block (chunk <c>'MIRR'</c>), when present.</summary>
    public MirrorInfo? Mirror { get; set; }
    /// <summary>The water block (chunk <c>'WATR'</c>), when present.</summary>
    public WaterInfo? Water { get; set; }
    /// <summary>The lightning-bolt block (chunk <c>'BOLT'</c>), when present.</summary>
    public BoltInfo? Bolt { get; set; }
    /// <summary>The environment texture name (chunk <c>'ENV_'</c>), when present.</summary>
    public string? EnvironmentTexture { get; set; }
    /// <summary>The environment colour (chunk <c>'ENVC'</c>), when present.</summary>
    public ColorValue? EnvironmentColor { get; set; }
    /// <summary>
    /// The sprite/particle block (chunk <c>'SPRT'</c>): a list of particle-system descriptors (each with a
    /// texture name), when present. The block holds many fixed-stride descriptors; the texture names are
    /// recovered by scanning.
    /// </summary>
    public IList<ParticleSystem> Sprites { get; } = new List<ParticleSystem>();
    /// <summary>Every chunk the parser did not recognise, preserved verbatim (tag + payload).</summary>
    public IList<RawChunk> OtherChunks { get; } = new List<RawChunk>();
}
public sealed class AtmRecord
{
    /// <summary>Zero-based record index within the container.</summary>
    public int Index { get; set; }
    /// <summary>Byte offset of this record within the file.</summary>
    public int Offset { get; set; }
    /// <summary>The raw record bytes.</summary>
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

/// <summary>A raw chunk read from a SKY/ATM file: a four-byte type tag, a length, and its payload.</summary>
public sealed class SkyChunk
{
    /// <summary>The chunk's four-byte type tag (e.g. <c>'SKY1'</c>), as a little-endian value.</summary>
    public uint Type { get; set; }

    /// <summary>The payload length in bytes (the engine's <c>SKY_CHUNK.len</c>, excluding the 8-byte header).</summary>
    public int Length { get; set; }

    /// <summary>The raw payload bytes.</summary>
    public byte[] Data { get; set; } = Array.Empty<byte>();

    /// <summary>The chunk tag rendered as four ASCII characters (non-printable bytes shown as <c>'?'</c>).</summary>
    public string TypeText
    {
        get
        {
            var chars = new char[4];
            for (int i = 0; i < 4; i++)
            {
                byte b = (byte)((Type >> (8 * i)) & 0xFF);
                chars[i] = b is >= 0x20 and <= 0x7E ? (char)b : '?';
            }
            return new string(chars);
        }
    }
}

/// <summary>
/// Reads and writes the Battlezone II / BZCC atmosphere file <c>&lt;name&gt;.SKY</c>.
///
/// <para>
/// The SKY file is a sequence of typed, length-prefixed chunks. It opens with a <c>'SKY_'</c> chunk whose
/// 4-byte payload is the file version (<c>0x00010000</c> for the current format); every following chunk is a
/// <c>SKY_CHUNK</c> header — a four-byte <c>type</c> tag and a four-byte <c>len</c> (payload size, excluding
/// the 8-byte header) — then <c>len</c> payload bytes. Known chunk tags include <c>'SKY '</c> (the legacy
/// <c>SKY_INFO_OLD</c> record), <c>'SKY1'</c> (the current <c>SKY_INFO</c> record), <c>'FLAG'</c> (sky flags),
/// <c>'DOME'</c>, <c>'RAIN'</c>, <c>'SPLT'</c>, <c>'SPBS'</c>, <c>'FOG '</c>, <c>'FOGD'</c>, <c>'MIRR'</c>,
/// <c>'STAR'</c>, <c>'SPRT'</c>, <c>'WATR'</c>, <c>'BOLT'</c>, <c>'BLTC'</c>, <c>'BLTE'</c>, <c>'ENV_'</c> and
/// <c>'ENVC'</c>. The legacy BZ2 <c>.ATM</c> file is the same chunked container with an earlier chunk set.
/// </para>
///
/// <para>
/// This parser is deliberately lenient: it records every chunk it can step over (using each chunk's declared
/// length) and surfaces the recognised ones as typed records, so an unknown or future chunk neither corrupts
/// the walk nor is silently dropped. See <see cref="SkyFile.Chunks"/>, <see cref="SkyInfo"/> and
/// <see cref="SkyFile.SkyFlags"/>.
/// </para>
/// </summary>
public sealed class SkyFile
{
    /// <summary>The chunk version value the current BZCC format writes (<c>SKY_FILE_VERSION</c>).</summary>
    public const int CurrentVersion = 0x00010000;

    private static uint FourC(char a, char b, char c, char d) =>
        (uint)a | ((uint)b << 8) | ((uint)c << 16) | ((uint)d << 24);

    /// <summary>
    /// Resolves a chunk's four-byte tag (stored little-endian on disk, so it may be read in either byte
    /// order) to a recognised <see cref="SkyChunkTags"/> kind. Matching is endian-agnostic: both <c>'SKY_'</c>
    /// and its byte-reversed form resolve to the same kind, so a chunk is recognised regardless of how its tag
    /// bytes were written.
    /// </summary>
    private static int ResolveTagKind(uint type)
    {
        // Compare against both byte orders of every known tag.
        static uint Rev(uint t) => (t >> 24) | ((t >> 8) & 0xFF00) | ((t << 8) & 0xFF0000) | (t << 24);
        uint forward = type, reversed = Rev(type);
        if (forward == FourC('S', 'K', 'Y', '_') || reversed == FourC('S', 'K', 'Y', '_')) return SkyChunkTags.SkyVersion;
        if (forward == FourC('S', 'K', 'Y', '1') || reversed == FourC('S', 'K', 'Y', '1')) return SkyChunkTags.SkyInfo;
        if (forward == FourC('S', 'K', 'Y', ' ') || reversed == FourC('S', 'K', 'Y', ' ')) return SkyChunkTags.SkyInfoOld;
        if (forward == FourC('F', 'L', 'A', 'G') || reversed == FourC('F', 'L', 'A', 'G')) return SkyChunkTags.Flag;
        if (forward == FourC('E', 'M', 'O', 'D') || reversed == FourC('E', 'M', 'O', 'D')) return SkyChunkTags.Emod;
        if (forward == FourC('R', 'A', 'I', 'N') || reversed == FourC('R', 'A', 'I', 'N')) return SkyChunkTags.Rain;
        if (forward == FourC('S', 'P', 'L', 'T') || reversed == FourC('S', 'P', 'L', 'T')) return SkyChunkTags.Splt;
        if (forward == FourC('S', 'T', 'A', 'R') || reversed == FourC('S', 'T', 'A', 'R')) return SkyChunkTags.Star;
        if (forward == FourC('F', 'O', 'G', ' ') || reversed == FourC('F', 'O', 'G', ' ')) return SkyChunkTags.Fog;
        if (forward == FourC('M', 'I', 'R', 'R') || reversed == FourC('M', 'I', 'R', 'R')) return SkyChunkTags.Mirror;
        if (forward == FourC('W', 'A', 'T', 'R') || reversed == FourC('W', 'A', 'T', 'R')) return SkyChunkTags.Water;
        if (forward == FourC('B', 'O', 'L', 'T') || reversed == FourC('B', 'O', 'L', 'T')) return SkyChunkTags.Bolt;
        if (forward == FourC('E', 'N', 'V', '_') || reversed == FourC('E', 'N', 'V', '_')) return SkyChunkTags.Env;
        if (forward == FourC('E', 'N', 'V', 'C') || reversed == FourC('E', 'N', 'V', 'C')) return SkyChunkTags.EnvColor;
        if (forward == FourC('S', 'P', 'R', 'T') || reversed == FourC('S', 'P', 'R', 'T')) return SkyChunkTags.Sprt;
        return SkyChunkTags.Unknown;
    }

    /// <summary>The file version read from the leading <c>'SKY_'</c> chunk (0 when absent).</summary>
    public int Version { get; private set; }

    /// <summary>Every chunk in file order, including unrecognised ones.</summary>
    public IList<SkyChunk> Chunks { get; } = new List<SkyChunk>();

    /// <summary>The parsed <c>SKY_INFO</c> record (chunk <c>'SKY1'</c>), or null when the file has none.</summary>
    public SkyInfo? Info { get; private set; }

    /// <summary>The sky flags (chunk <c>'FLAG'</c>), or null when the file has none.</summary>
    public int? SkyFlags { get; private set; }

    #region Legacy ATM (naked-record) support

    /// <summary>
    /// The fixed size of a legacy BZ2 <c>.ATM</c> record (the engine's <c>RainInfoOld</c> block).
    /// The samples are all exactly 8 + 6 * 452 = 2720 bytes.
    /// </summary>
    public const int AtmRecordSize = 452;

    /// <summary>True when this file is the legacy naked-record BZ2 <c>.ATM</c> format (not the chunked <c>.SKY</c>).</summary>
    public bool IsAtm { get; private set; }

    /// <summary>The legacy <c>.ATM</c> file version (the int32 at offset 4), or 0 when not an ATM file.</summary>
    public int AtmVersion { get; private set; }

    /// <summary>The declared file size (the int32 at offset 0 of an ATM file), or 0 when not an ATM file.</summary>
    public int AtmDeclaredSize { get; private set; }

    /// <summary>The parsed legacy <c>RainInfoOld</c> record (the first record, at offset 8), or null when not an ATM file.</summary>
    public RainInfoOld? AtmRain { get; private set; }

    /// <summary>Every fixed-size record in the legacy ATM container, in file order.</summary>
    public IList<AtmRecord> AtmRecords { get; } = new List<AtmRecord>();

    /// <summary>
    /// The structure-first, usable view of the atmosphere: a tree of decoded sub-structures (the form the
    /// StrataView editor presents). For a legacy <c>.ATM</c> this is synthesised from the naked records at
    /// load time (best effort), so an ATM and a SKY present the same shape downstream.
    /// </summary>
    public SkyData Data { get; private set; } = new SkyData();

    #endregion

    #region Reading

    /// <summary>Reads a SKY (or legacy ATM) file from disk.</summary>
    public static SkyFile Read(string path) => Read(File.ReadAllBytes(path));

    /// <summary>Reads a SKY (or legacy ATM) file from a byte array.</summary>
    public static SkyFile Read(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (IsLegacyAtm(data)) return ReadAtm(data);
        using var stream = new MemoryStream(data, writable: false);
        return Read(stream);
    }

    /// <summary>Reads a SKY (or legacy ATM) file from a stream (the stream is left open; the caller owns it).</summary>
    public static SkyFile Read(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        using var reader = new BinaryReader(stream, Encoding.Default, leaveOpen: true);

        var file = new SkyFile();
        long length = stream.CanSeek ? stream.Length : 0;

        while (stream.CanSeek && stream.Position < length)
        {
            long headerPos = stream.Position;
            if (length - headerPos < 8) break; // truncated header

            uint type = reader.ReadUInt32();
            uint len = reader.ReadUInt32();
            if (len > (uint)(length - stream.Position)) break; // truncated payload

            var payload = reader.ReadBytes(unchecked((int)len));
            var chunk = new SkyChunk { Type = type, Length = payload.Length, Data = payload };
            file.Chunks.Add(chunk);

            switch (ResolveTagKind(chunk.Type))
            {
                case SkyChunkTags.SkyVersion:
                    if (payload.Length >= 4) { file.Version = BitConverter.ToInt32(payload, 0); file.Data.Version = file.Version; }
                    break;
                case SkyChunkTags.SkyInfo:
                    if (payload.Length >= 4) { file.Info = ReadSkyInfo(payload); file.Data.Info = file.Info; }
                    break;
                case SkyChunkTags.Flag:
                    if (payload.Length >= 4) { file.SkyFlags = BitConverter.ToInt32(payload, 0); file.Data.Flags = file.SkyFlags; }
                    break;
                case SkyChunkTags.SkyInfoOld:
                    if (payload.Length >= 4) file.Data.InfoOld = ReadSkyInfo(payload);
                    break;
                case SkyChunkTags.Emod:
                    file.Data.Dome = ParseDomeInfo(payload);
                    break;
                case SkyChunkTags.Rain:
                    file.Data.Rain = ParseParticleSystem(payload, rainInfoOldLayout: true);
                    break;
                case SkyChunkTags.Splt:
                    file.Data.Splash = ParseParticleSystem(payload, rainInfoOldLayout: false);
                    break;
                case SkyChunkTags.Star:
                    file.Data.Stars = ParseStarfield(payload);
                    break;
                case SkyChunkTags.Fog:
                    file.Data.Fog = new FogInfo { Samples = payload };
                    break;
                case SkyChunkTags.Mirror:
                    file.Data.Mirror = new MirrorInfo { Factor = payload.Length >= 4 ? BitConverter.ToSingle(payload, 0) : 0f };
                    break;
                case SkyChunkTags.Water:
                    file.Data.Water = ParseWaterInfo(payload);
                    break;
                case SkyChunkTags.Bolt:
                    file.Data.Bolt = new BoltInfo { Raw = payload };
                    break;
                case SkyChunkTags.Env:
                    file.Data.EnvironmentTexture = ReadFixedString(payload, payload.Length);
                    break;
                case SkyChunkTags.EnvColor:
                    file.Data.EnvironmentColor = payload.Length >= 16 ? ReadColorValue(payload) : default;
                    break;
                case SkyChunkTags.Sprt:
                    ParseSprites(payload, file.Data.Sprites);
                    break;
                default:
                    // Preserve the unrecognised chunk verbatim so nothing is lost.
                    file.Data.OtherChunks.Add(new RawChunk { Type = type, Tag = chunk.TypeText, Data = payload });
                    break;
            }
        }

        return file;
    }

    /// <summary>
    /// Detects the legacy BZ2 <c>.ATM</c> format: a size-prefixed naked-record file whose first
    /// int32 is the file length and whose second int32 is a version (&lt; 0x10000000, unlike the
    /// chunked format which begins with the <c>'SKY_'</c> magic 0x5F594B53).
    /// </summary>
    private static bool IsLegacyAtm(byte[] data)
    {
        if (data is null || data.Length < 8) return false;
        int declared = BitConverter.ToInt32(data, 0);
        if (declared != data.Length) return false;          // first int32 must equal the file length
        if (declared < 0) return false;
        uint magic = BitConverter.ToUInt32(data, 4);
        return magic != 0x5F594B53;                          // not the chunked 'SKY_' marker
    }

    /// <summary>
    /// Parses the legacy BZ2 <c>.ATM</c> container: an 8-byte header (declared size + version)
    /// followed by a sequence of fixed-size <see cref="AtmRecordSize"/>-byte records. The first
    /// record is the engine's <c>RainInfoOld</c>; the remaining records hold the other atmosphere
    /// subsystems (sky/fog/bolt/dome/stars/water), whose exact layout is not recoverable from the
    /// samples alone and is therefore exposed as raw bytes.
    /// </summary>
    private static SkyFile ReadAtm(byte[] data)
    {
        var file = new SkyFile { IsAtm = true };
        using var ms = new MemoryStream(data, writable: false);
        using var r = new BinaryReader(ms, Encoding.Default, leaveOpen: true);

        file.AtmDeclaredSize = r.ReadInt32();   // declared file size (== data.Length)
        file.AtmVersion = r.ReadInt32();        // file version

        int recordCount = (data.Length - 8) / AtmRecordSize;
        for (int i = 0; i < recordCount; i++)
        {
            int offset = 8 + i * AtmRecordSize;
            var payload = r.ReadBytes(AtmRecordSize);
            var record = new AtmRecord { Index = i, Offset = offset, Data = payload };
            file.AtmRecords.Add(record);
            if (i == 0)
            {
                file.AtmRain = ParseRainInfoOld(payload);
                // Convert the legacy record 0 into the SKY data tree's rain particle system (best effort):
                // an ATM and a SKY then present the same structure downstream.
                file.Data.Rain = RainInfoOldToParticleSystem(file.AtmRain);
                file.Data.Version = file.AtmVersion;
            }
        }

        return file;
    }

    /// <summary>
    /// Converts a legacy <see cref="RainInfoOld"/> record into the structure-first <see cref="ParticleSystem"/>
    /// shape used by the SKY data tree, so an ATM converts into a SKY's storage at load time (best effort).
    /// </summary>
    private static ParticleSystem RainInfoOldToParticleSystem(RainInfoOld rain) => new ParticleSystem
    {
        BlockSize = rain.BlockSize,
        StringGrids = rain.StringGrids,
        BeadCount = rain.BeadCount,
        BeadWidth = rain.BeadWidth,
        BeadHeight = rain.BeadHeight,
        BeadSpeed = rain.BeadSpeed,
        Color = rain.BeadColor,
        TextureName = Encoding.ASCII.GetString(rain.TextureName).TrimEnd('\0'),
        Modulate = rain.Modulate,
        StringAngle = rain.StringAngle,
        OnPeriod = rain.OnPeriod,
        OffPeriod = rain.OffPeriod,
        MinDist = rain.MinDist,
        CutDist = rain.CutDist,
        MaxDist = rain.MaxDist,
    };

    /// <summary>
    /// Parses a <see cref="AtmRecordSize"/>-byte legacy <c>RainInfoOld</c> record. The field order
    /// matches the engine's <c>RainInfoOld</c> struct (see <c>LocalFog.h</c>): the leading floats and
    /// ints, the four-byte <c>Color</c>, the 32-byte texture name, the <c>modulate</c> flag, and the
    /// trailing float fields.
    /// </summary>
    private static RainInfoOld ParseRainInfoOld(byte[] payload)
    {
        using var ms = new MemoryStream(payload, writable: false);
        using var r = new BinaryReader(ms, Encoding.Default, leaveOpen: true);
        return new RainInfoOld
        {
            BlockSize = r.ReadSingle(),
            StringGrids = r.ReadInt32(),
            BeadCount = r.ReadInt32(),
            BeadWidth = r.ReadSingle(),
            BeadHeight = r.ReadSingle(),
            BeadSpeed = r.ReadSingle(),
            BeadColor = r.ReadBytes(4),
            TextureName = ReadFixedString(r, 32),
            Modulate = r.ReadBoolean(),
            StringAngle = r.ReadSingle(),
            OnPeriod = r.ReadSingle(),
            OffPeriod = r.ReadSingle(),
            MinDist = r.ReadSingle(),
            CutDist = r.ReadSingle(),
            MaxDist = r.ReadSingle(),
        };
    }

    /// <summary>
    /// Parses an environment/dome block (chunk <c>'EMOD'</c>). The leading four bytes are the engine's
    /// <c>Color</c>, followed by the NUL-terminated dome mesh name (e.g. <c>plutodome.xsi</c>); the trailing
    /// bytes are preserved verbatim because their layout is not fully recoverable from the samples.
    /// </summary>
    private static DomeInfo ParseDomeInfo(byte[] payload)
    {
        var info = new DomeInfo { Raw = payload };
        if (payload.Length >= 4) info.Color = new byte[] { payload[0], payload[1], payload[2], payload[3] };
        info.MeshName = FindTextureName(payload);
        return info;
    }

    /// <summary>
    /// Parses a particle-system block (chunks <c>'RAIN'</c>/<c>'SPLT'</c> and the legacy ATM records). These
    /// share the engine's bead-descriptor shape but not an identical field order. The <c>'RAIN'</c> block matches
    /// the engine's <c>RainInfoOld</c> layout exactly, so its numeric fields are decoded positionally; the
    /// <c>'SPLT'</c>/<c>'STAR'</c> blocks use a different order, so only their (reliably locatable) texture name
    /// is decoded and the raw payload is preserved. The texture name is located by scanning in every case.
    /// </summary>
    private static ParticleSystem ParseParticleSystem(byte[] payload, bool rainInfoOldLayout)
    {
        var ps = new ParticleSystem { TextureName = FindTextureName(payload) };
        if (payload.Length < 4) return ps;

        if (rainInfoOldLayout)
        {
            // The 'RAIN' block matches the engine's RainInfoOld: leading floats/ints, a four-byte colour, the
            // 32-byte texture name, the modulate flag and the trailing period/distance floats.
            using var ms = new MemoryStream(payload, writable: false);
            using var r = new BinaryReader(ms, Encoding.Default, leaveOpen: true);
            ps.BlockSize = r.ReadSingle();
            ps.StringGrids = r.ReadInt32();
            ps.BeadCount = r.ReadInt32();
            ps.BeadWidth = r.ReadSingle();
            ps.BeadHeight = r.ReadSingle();
            ps.BeadSpeed = r.ReadSingle();
            ps.Color = r.ReadBytes(4);
            int nameEnd = 4 + 4 + 4 + 4 + 4 + 4 + 4 + 32; // through the 32-byte texture name
            if (payload.Length > nameEnd)
            {
                ms.Position = nameEnd;
                ps.Modulate = r.ReadInt32() != 0;
                if (payload.Length >= nameEnd + 4) ps.StringAngle = r.ReadSingle();
                if (payload.Length >= nameEnd + 8) ps.OnPeriod = r.ReadSingle();
                if (payload.Length >= nameEnd + 12) ps.OffPeriod = r.ReadSingle();
                if (payload.Length >= nameEnd + 16) ps.MinDist = r.ReadSingle();
                if (payload.Length >= nameEnd + 20) ps.CutDist = r.ReadSingle();
                if (payload.Length >= nameEnd + 24) ps.MaxDist = r.ReadSingle();
            }
        }
        return ps;
    }

    /// <summary>
    /// Parses the starfield block (chunk <c>'STAR'</c>). Its field order differs from <c>RainInfoOld</c>, so only
    /// the reliably locatable texture name is decoded; the raw payload is preserved for callers that need the
    /// numeric fields.
    /// </summary>
    private static ParticleSystem ParseStarfield(byte[] payload)
    {
        var ps = new ParticleSystem { TextureName = FindTextureName(payload) };
        return ps;
    }

    /// <summary>Parses the water block (chunk <c>'WATR'</c>): a four-byte colour followed by scale floats.</summary>
    private static WaterInfo ParseWaterInfo(byte[] payload)
    {
        var water = new WaterInfo { Raw = payload };
        if (payload.Length >= 4) water.Color = new byte[] { payload[0], payload[1], payload[2], payload[3] };
        return water;
    }

    /// <summary>
    /// Parses the sprite/particle block (chunk <c>'SPRT'</c>): a sequence of fixed-stride particle-system
    /// descriptors, each carrying a NUL-terminated texture name. Every dotted, NUL-terminated name in the
    /// payload is recovered as one <see cref="ParticleSystem"/> (its texture name); the numeric fields live at
    /// descriptor-specific offsets and are left to callers that know the layout (the raw payload is preserved).
    /// </summary>
    private static void ParseSprites(byte[] payload, IList<ParticleSystem> sprites)
    {
        if (payload is null || payload.Length == 0) return;
        int i = 0;
        while (i < payload.Length)
        {
            if (payload[i] is >= 0x20 and <= 0x7E)
            {
                int start = i;
                bool hasDot = false;
                while (i < payload.Length && payload[i] is >= 0x20 and <= 0x7E)
                {
                    if (payload[i] == (byte)'.') hasDot = true;
                    i++;
                }
                bool endsAtNul = i >= payload.Length || payload[i] == 0;
                if (hasDot && endsAtNul && (i - start) >= 4)
                {
                    int trimmed = start;
                    while (trimmed < i && !(payload[trimmed] is >= (byte)'a' and <= (byte)'z')) trimmed++;
                    if (trimmed < i)
                        sprites.Add(new ParticleSystem { TextureName = Encoding.ASCII.GetString(payload, trimmed, i - trimmed) });
                }
            }
            else i++;
        }
    }

    /// <summary>Reads a <see cref="ColorValue"/> (four single-precision components) from a payload.</summary>
    private static ColorValue ReadColorValue(byte[] payload)
    {
        using var ms = new MemoryStream(payload, writable: false);
        using var r = new BinaryReader(ms, Encoding.Default, leaveOpen: true);
        return ReadColorValue(r);
    }

    /// <summary>Reads a NUL-terminated, fixed-width string from a payload (stops at the first NUL).</summary>
    private static string ReadFixedString(byte[] payload, int length)
    {
        if (payload is null || payload.Length == 0) return string.Empty;
        int end = 0;
        for (int i = 0; i < payload.Length; i++) { if (payload[i] == 0) break; end = i + 1; }
        return Encoding.ASCII.GetString(payload, 0, end);
    }

    /// <summary>
    /// Locates the engine's texture/mesh name inside a chunk payload by scanning for a run of printable ASCII
    /// that contains a file extension separator (<c>'.'</c>) and is NUL-terminated. Every genuine name in these
    /// formats carries an extension (<c>.tga</c>, <c>.xsi</c>, <c>.fbx</c>, <c>.pic</c>), so requiring a dot
    /// distinguishes a real name from a colour block like <c>'dddd'</c>. A name field is frequently preceded by a
    /// four-byte <c>Color</c> or float whose top byte happens to be printable (e.g. 0x3F = '?', 0x43 = 'C');
    /// because engine texture/mesh names begin with a lower-case letter, any leading bytes before the first
    /// lower-case letter are trimmed so the stray float byte is not folded into the name. The particle/dome
    /// blocks place their name at a block-specific offset, so scanning is more robust than a fixed position.
    /// Returns the empty string when no such name is present.
    /// </summary>
    private static string FindTextureName(byte[] payload)
    {
        if (payload is null || payload.Length == 0) return string.Empty;
        int i = 0;
        while (i < payload.Length)
        {
            if (payload[i] is >= 0x20 and <= 0x7E)
            {
                int start = i;
                bool hasDot = false;
                while (i < payload.Length && payload[i] is >= 0x20 and <= 0x7E)
                {
                    if (payload[i] == (byte)'.') hasDot = true;
                    i++;
                }
                // A name is a printable run that contains a dot and ends at a NUL (or the payload end).
                bool endsAtNul = i >= payload.Length || payload[i] == 0;
                if (hasDot && endsAtNul && (i - start) >= 4)
                {
                    // Trim leading bytes that precede the first lower-case letter (a stray float/colour byte).
                    int trimmed = start;
                    while (trimmed < i && !(payload[trimmed] is >= (byte)'a' and <= (byte)'z')) trimmed++;
                    if (trimmed < i)
                        return Encoding.ASCII.GetString(payload, trimmed, i - trimmed);
                    return Encoding.ASCII.GetString(payload, start, i - start);
                }
            }
            else i++;
        }
        return string.Empty;
    }

    private static SkyInfo ReadSkyInfo(byte[] payload)
    {
        using var ms = new MemoryStream(payload, writable: false);
        using var r = new BinaryReader(ms, Encoding.Default, leaveOpen: true);
        long total = ms.Length;
        bool Have(int n) => total - r.BaseStream.Position >= n;

        var info = new SkyInfo
        {
            FogColor = ReadColorValue(r),
            FogStart = r.ReadSingle(),
            FogEnd = r.ReadSingle(),
            VisibilityRange = r.ReadSingle(),
            SunPeriod = r.ReadSingle(),
            SunAngle = r.ReadSingle(),
            SunAngleR = r.ReadSingle(),
            SunVelocR = r.ReadSingle(),
            SunColor = ReadColorValue(r),
            AmbientColor = ReadColorValue(r),
        };
        // Tail fields are read only when the payload is large enough (older/shorter records stop early).
        if (Have(4)) info.SkyType = r.ReadInt32();
        if (Have(4)) info.SkyHeight = r.ReadSingle();
        if (Have(32)) info.SkyTextureName = ReadFixedString(r, 32);
        if (Have(4)) info.SkyColor = r.ReadBytes(4);
        if (Have(4)) info.SkyModulate = r.ReadInt32();
        if (Have(32)) info.SunTextureName = ReadFixedString(r, 32);
        if (Have(8)) { info.USpeed = r.ReadSingle(); info.VSpeed = r.ReadSingle(); }
        if (Have(4)) info.TileSize = r.ReadSingle();
        if (Have(4)) info.SkyFlags = r.ReadInt32();
        if (Have(8)) { info.PlanetDistance = r.ReadSingle(); info.PlanetAzim = r.ReadSingle(); }
        if (Have(4)) info.FogBreak = r.ReadSingle();
        if (Have(4)) info.SunSize = r.ReadSingle();
        if (Have(4)) info.SunDistance = r.ReadSingle();
        if (Have(4)) info.FloatDummy = r.ReadSingle();
        if (Have(16)) info.IntDummy = new[] { r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32() };
        return info;
    }

    private static ColorValue ReadColorValue(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static byte[] ReadFixedString(BinaryReader reader, int length)
    {
        var bytes = reader.ReadBytes(length);
        int end = bytes.Length;
        for (int i = 0; i < bytes.Length; i++) { if (bytes[i] == 0) { end = i; break; } }
        var trimmed = new byte[end];
        Array.Copy(bytes, trimmed, end);
        return trimmed;
    }

    #endregion Reading

    #region Writing

    /// <summary>Writes the SKY (or legacy ATM) file to disk.</summary>
    public void Write(string path)
    {
        using var stream = File.Create(path);
        Write(stream);
    }

    /// <summary>Writes the SKY (or legacy ATM) file to a byte array.</summary>
    public byte[] ToBytes()
    {
        using var stream = new MemoryStream();
        Write(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// Writes the file to a stream (the stream is left open for the caller). A chunked <c>.SKY</c> is
    /// serialised from <see cref="Chunks"/> (which always carries the leading <c>'SKY_'</c> version chunk
    /// read from the source file); the legacy naked-record <c>.ATM</c> format is serialised from
    /// <see cref="AtmVersion"/> / <see cref="AtmRecords"/>.
    /// </summary>
    public void Write(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        if (IsAtm) WriteAtm(stream);
        else WriteChunks(stream);
    }

    /// <summary>
    /// Writes the chunked <c>.SKY</c> container: every chunk in <see cref="Chunks"/> in order, each as a
    /// <c>SKY_CHUNK</c> header (four-byte type tag, four-byte payload length, then the payload bytes).
    /// </summary>
    public void WriteChunks(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        using var writer = new BinaryWriter(stream, Encoding.Default, leaveOpen: true);
        foreach (var chunk in Chunks) WriteChunk(writer, chunk);
    }

    /// <summary>Writes the legacy naked-record <c>.ATM</c> container.</summary>
    private void WriteAtm(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        using var writer = new BinaryWriter(stream, Encoding.Default, leaveOpen: true);

        int declared = AtmDeclaredSize;
        if (declared == 0) declared = 8 + AtmRecords.Count * AtmRecordSize;
        writer.Write(declared);                 // declared file size (offset 0)
        writer.Write(AtmVersion);               // file version (offset 4)
        foreach (var record in AtmRecords)
        {
            var data = record.Data ?? Array.Empty<byte>();
            writer.Write(data);
            int pad = AtmRecordSize - data.Length;
            for (int i = 0; i < pad; i++) writer.Write((byte)0);
        }
    }

    private static void WriteChunk(BinaryWriter writer, SkyChunk chunk)
    {
        writer.Write(chunk.Type);
        var data = chunk.Data ?? Array.Empty<byte>();
        writer.Write(data.Length);
        writer.Write(data);
    }

    private static void WriteColorValue(BinaryWriter writer, ColorValue c)
    {
        writer.Write(c.R); writer.Write(c.G); writer.Write(c.B); writer.Write(c.A);
    }

    private static void WriteFixedString(BinaryWriter writer, byte[] value, int length)
    {
        var v = value ?? Array.Empty<byte>();
        writer.Write(v);
        int pad = length - v.Length;
        for (int i = 0; i < pad; i++) writer.Write((byte)0);
    }

    #endregion Writing
}
