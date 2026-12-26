using System;
using System.IO;
using System.Text;

namespace Bz2WatFile;

/// <summary>An engine <c>ColorValue</c>: four single-precision components (r, g, b, a).</summary>
public readonly struct ColorValue
{
    public readonly float R, G, B, A;
    public ColorValue(float r, float g, float b, float a) { R = r; G = g; B = b; A = a; }
    public override string ToString() => $"{R} {G} {B} {A}";
}

/// <summary>A single water layer descriptor (the engine's <c>WATER_LAYER_HEADER</c>).</summary>
public sealed class WaterLayerHeader
{
    public float LayerHeight { get; set; }
    public float LayerDamage { get; set; }
    public ColorValue DiffuseColor { get; set; }
    public ColorValue SpecularColor { get; set; }
    public float SpecularPower { get; set; }
    public ColorValue EmissiveColor { get; set; }
    public ColorValue ReflectionColor { get; set; }
    public float WaterVel { get; set; }
    /// <summary>The engine's <c>Color</c> (four bytes: b, g, r, a).</summary>
    public byte[] WaterColor { get; set; } = new byte[4];
    /// <summary>The water texture name (NUL-terminated, up to 32 bytes), without the terminator.</summary>
    public byte[] WaterTexture { get; set; } = Array.Empty<byte>();
    public float BumpVel { get; set; }
    public byte[] BumpColor { get; set; } = new byte[4];
    public byte[] BumpTexture { get; set; } = Array.Empty<byte>();
    public int WaterDir { get; set; }
    public int WaterRepeat { get; set; }
    public bool DoReflect { get; set; }
    public int BumpDir { get; set; }
    public int BumpRepeat { get; set; }
}

/// <summary>
/// Reads and writes the Battlezone II / BZCC water definition file <c>&lt;name&gt;.WAT</c>.
///
/// <para>
/// Layout (little-endian, from <c>WaterLayerClass::Load</c>/<c>Save</c> in the BZCC source):
/// a 16-byte <c>WATER_FILE_HEADER</c> — <c>fileId</c> (<c>'RTAW'</c>, or <c>'WAT\0'</c>), <c>fileVer</c>
/// (int32), then four int16 grid bounds (gridMinX/Z, gridMaxX/Z) — followed by
/// <see cref="WatFile.MaxWaterLayers"/> fixed-size <c>WATER_LAYER_HEADER</c> records, followed by a
/// <c>U8</c> per-cluster water-index grid (0 = no water, 1..N = <c>Layer[N-1]</c>).
/// </para>
///
/// <para>
/// Version 5 (the current format) stores a full material header per layer (diffuse/specular/emissive/
/// reflection colours, specular power, water &amp; bump animation). Older versions (1-4) store fewer
/// fields and scale the grid bounds by <c>CLUSTER_SIZE/OLD_CLUSTER_SIZE</c>; those are read leniently and
/// surfaced through <see cref="WatFile.Version"/> so callers can tell what they got.
/// </para>
/// </summary>
public sealed class WatFile
{
    /// <summary>Number of water layers the engine allocates (BZCC <c>MAX_WATERLAYERS</c>).</summary>
    public const int MaxWaterLayers = 15;

    /// <summary>The current water file version written by the BZCC engine (<c>WATER_FILE_VERSION</c>).</summary>
    public const int CurrentVersion = 5;

    /// <summary>The fixed size of a version-5 <c>WATER_LAYER_HEADER</c> record (bytes).</summary>
    public const int LayerHeaderSize = 96;

    private const uint MagicRtaw = 0x57415452u;   // 'RTAW' little-endian (0x52,0x54,0x41,0x57)
    private const uint MagicWatNul = 0x00544157u; // 'WAT\0' little-endian

    /// <summary>The file version the header declares (0 for header-less files).</summary>
    public int Version { get; private set; }

    /// <summary>The four-byte file identifier as stored (little-endian); 0 when the file had no header.</summary>
    public uint FileId { get; private set; }

    /// <summary>The water grid bounds in grid units, matching the terrain's crop rectangle.</summary>
    public short GridMinX { get; set; }
    public short GridMinZ { get; set; }
    public short GridMaxX { get; set; }
    public short GridMaxZ { get; set; }

    /// <summary>Grid width covered by the per-cluster index grid.</summary>
    public int Width => Math.Max(0, GridMaxX - GridMinX);

    /// <summary>Grid depth covered by the per-cluster index grid.</summary>
    public int Height => Math.Max(0, GridMaxZ - GridMinZ);

    /// <summary>The per-layer material/animation descriptors, indexed 0..<see cref="MaxWaterLayers"/>-1.</summary>
    public WaterLayerHeader[] Layers { get; } = new WaterLayerHeader[MaxWaterLayers];

    /// <summary>
    /// The per-cluster water layer index (0 = no water). Dimensions are <c>[Height, Width]</c>
    /// (row-major, <c>[z, x]</c>), matching the engine's <c>WaterIndex</c> table. Null when the file
    /// carried no bounds (header-less) — see <see cref="RawIndex"/> in that case.
    /// </summary>
    public byte[,]? WaterIndex { get; set; }

    /// <summary>Raw per-cluster index bytes, only populated for header-less files with no bounds.</summary>
    public byte[]? RawIndex { get; private set; }

    public WatFile()
    {
        Version = CurrentVersion;
        for (int i = 0; i < MaxWaterLayers; i++) Layers[i] = new WaterLayerHeader();
    }

    #region Reading

    /// <summary>Reads a WAT file from disk.</summary>
    public static WatFile Read(string path) => Read(File.ReadAllBytes(path));

    /// <summary>Reads a WAT file from a byte array.</summary>
    public static WatFile Read(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        using var stream = new MemoryStream(data, writable: false);
        return Read(stream);
    }

    /// <summary>Reads a WAT file from a stream (the stream is left open; the caller owns its lifetime).</summary>
    public static WatFile Read(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        using var reader = new BinaryReader(stream, Encoding.Default, leaveOpen: true);

        var file = new WatFile();
        long start = stream.CanSeek ? stream.Position : 0;
        long length = stream.CanSeek ? stream.Length : 0;

        // Optional header: a magic DWORD followed by version + four int16 bounds.
        bool hasHeader = false;
        if (stream.CanSeek && length - start >= 4)
        {
            uint magic = reader.ReadUInt32();
            if (magic == MagicRtaw || magic == MagicWatNul)
            {
                hasHeader = true;
                file.FileId = magic;
                file.Version = reader.ReadInt32();
                file.GridMinX = reader.ReadInt16();
                file.GridMinZ = reader.ReadInt16();
                file.GridMaxX = reader.ReadInt16();
                file.GridMaxZ = reader.ReadInt16();
            }
            else
            {
                stream.Position = start; // not a WAT header; treat the whole file as a raw grid
            }
        }

        // Layer records: MaxWaterLayers * LayerHeaderSize bytes when present.
        for (int i = 0; i < MaxWaterLayers; i++)
        {
            if (stream.CanSeek && stream.Position + LayerHeaderSize > length) break;
            file.Layers[i] = ReadLayerHeader(reader);
        }

        // Per-cluster water index grid: one U8 per cluster.
        int w = file.Width, h = file.Height;
        if (w > 0 && h > 0)
        {
            var grid = new byte[h, w];
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    grid[z, x] = reader.ReadByte();
            file.WaterIndex = grid;
        }
        else if (!hasHeader)
        {
            // Header-less file: no bounds to derive a grid from; expose the raw bytes.
            file.RawIndex = reader.ReadBytes(unchecked((int)Math.Max(0, length - stream.Position)));
        }

        return file;
    }

    private static WaterLayerHeader ReadLayerHeader(BinaryReader reader)
    {
        var h = new WaterLayerHeader
        {
            LayerHeight = reader.ReadSingle(),
            LayerDamage = reader.ReadSingle(),
            DiffuseColor = ReadColorValue(reader),
            SpecularColor = ReadColorValue(reader),
            SpecularPower = reader.ReadSingle(),
            EmissiveColor = ReadColorValue(reader),
            ReflectionColor = ReadColorValue(reader),
            WaterVel = reader.ReadSingle(),
            WaterColor = ReadColor(reader),
            WaterTexture = ReadFixedString(reader, 32),
            BumpVel = reader.ReadSingle(),
            BumpColor = ReadColor(reader),
            BumpTexture = ReadFixedString(reader, 32),
        };
        // Bitfield DWORD: waterDir:2, waterRepeat:5, doReflect:1, bumpDir:2, bumpRepeat:5, unused:1
        uint bits = reader.ReadUInt32();
        h.WaterDir = (int)(bits & 0x3u);
        h.WaterRepeat = (int)((bits >> 2) & 0x1Fu);
        h.DoReflect = ((bits >> 7) & 1u) != 0;
        h.BumpDir = (int)((bits >> 8) & 0x3u);
        h.BumpRepeat = (int)((bits >> 10) & 0x1Fu);
        return h;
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

    private static byte[] ReadColor(BinaryReader reader) => reader.ReadBytes(4);

    #endregion Reading

    #region Writing

    /// <summary>Writes the WAT file to disk.</summary>
    public void Write(string path)
    {
        using var stream = File.Create(path);
        Write(stream);
    }

    /// <summary>Writes the WAT file to a byte array.</summary>
    public byte[] ToBytes()
    {
        using var stream = new MemoryStream();
        Write(stream);
        return stream.ToArray();
    }

    /// <summary>Writes the WAT file to a stream (the stream is left open for the caller).</summary>
    public void Write(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        using var writer = new BinaryWriter(stream, Encoding.Default, leaveOpen: true);

        writer.Write(MagicRtaw);
        writer.Write(Version);
        writer.Write(GridMinX);
        writer.Write(GridMinZ);
        writer.Write(GridMaxX);
        writer.Write(GridMaxZ);

        foreach (var layer in Layers) WriteLayerHeader(writer, layer);

        var grid = WaterIndex;
        if (grid is not null)
        {
            for (int z = 0; z < grid.GetLength(0); z++)
                for (int x = 0; x < grid.GetLength(1); x++)
                    writer.Write(grid[z, x]);
        }
        else if (RawIndex is not null)
        {
            writer.Write(RawIndex);
        }
    }

    private static void WriteLayerHeader(BinaryWriter writer, WaterLayerHeader h)
    {
        writer.Write(h.LayerHeight);
        writer.Write(h.LayerDamage);
        WriteColorValue(writer, h.DiffuseColor);
        WriteColorValue(writer, h.SpecularColor);
        writer.Write(h.SpecularPower);
        WriteColorValue(writer, h.EmissiveColor);
        WriteColorValue(writer, h.ReflectionColor);
        writer.Write(h.WaterVel);
        WriteColor(writer, h.WaterColor);
        WriteFixedString(writer, h.WaterTexture, 32);
        writer.Write(h.BumpVel);
        WriteColor(writer, h.BumpColor);
        WriteFixedString(writer, h.BumpTexture, 32);

        uint bits = (uint)(h.WaterDir & 0x3)
                  | ((uint)(h.WaterRepeat & 0x1F) << 2)
                  | ((h.DoReflect ? 1u : 0u) << 7)
                  | ((uint)(h.BumpDir & 0x3) << 8)
                  | ((uint)(h.BumpRepeat & 0x1F) << 10);
        writer.Write(bits);
    }

    private static void WriteColorValue(BinaryWriter writer, ColorValue c)
    {
        writer.Write(c.R); writer.Write(c.G); writer.Write(c.B); writer.Write(c.A);
    }

    private static void WriteColor(BinaryWriter writer, byte[] color)
    {
        var c = color ?? Array.Empty<byte>();
        writer.Write(c.Length > 0 ? c[0] : (byte)0);
        writer.Write(c.Length > 1 ? c[1] : (byte)0);
        writer.Write(c.Length > 2 ? c[2] : (byte)0);
        writer.Write(c.Length > 3 ? c[3] : (byte)0);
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