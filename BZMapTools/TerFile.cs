using System;
using System.IO;

namespace Bz2TerFile;

public record Color24(byte R, byte G, byte B);

[Flags]
public enum CellType : byte
{
    Flat = 0x0,
    Cliff = 0x1,
    Water = 0x2,
    Building = 0x4,
    Lava = 0x8,
    Sloped = 0x10
}

/// <summary>
/// Per-data-set toggles for the v5+ "optimal storage" scheme, where each cluster's
/// truncate-flag bit records whether its block collapsed to a single uniform value.
/// When a data set is <b>disabled</b> here, its compression is always bypassed:
/// the truncate bit is written as if the data could never be collapsed (a SET bit,
/// so the full 16x16 block is always written -- note bit 6 for the layer config is
/// inverted versus the others, so disabling it writes the bit as CLEAR and always
/// emits the 4 LayerConfig bytes), even when every value in the cluster happens to
/// be uniform. Use this to produce files that stay loadable by engines predating a
/// given optimization (for example, writing the LayerConfig block unconditionally
/// for v6 files that must run on a build without the <c>skipLayerConfig</c> fix).
/// </summary>
[Flags]
public enum TerCompressionDisable
{
    /// <summary>Allow the normal per-cluster optimization for every data set (the default).</summary>
    None = 0,
    /// <summary>Always write the full height block; never collapse it to a single value.</summary>
    Height = 1 << 0,
    /// <summary>Always write the full color block; never collapse it to a single color.</summary>
    Color = 1 << 1,
    /// <summary>Always write the full alpha block for layer 1; never collapse it.</summary>
    Alpha1 = 1 << 2,
    /// <summary>Always write the full alpha block for layer 2; never collapse it.</summary>
    Alpha2 = 1 << 3,
    /// <summary>Always write the full alpha block for layer 3; never collapse it.</summary>
    Alpha3 = 1 << 4,
    /// <summary>Always write the full cell block; never collapse it to a single cell type.</summary>
    Cell = 1 << 5,
    /// <summary>Always write the 4 LayerConfig bytes for v6; never set the skip bit.</summary>
    LayerConfig = 1 << 6,
    /// <summary>Disable the optimization for every data set above.</summary>
    All = Height | Color | Alpha1 | Alpha2 | Alpha3 | Cell | LayerConfig,
}

/// <summary>
/// Common base for Battlezone TER files (BZ2 v0-3 and BZCC v4+). Reading is stream-
/// based: any Stream may be supplied and the reader does not dispose it (the caller
/// owns its lifetime). The header (magic, version, grid bounds) is always plain
/// bytes when present (version 0 files have no header at all, so the grid is
/// derived from the file length); under the draft compression scheme the high bit of the version field
/// marks that the cluster stream which follows is a self-describing compressed
/// container rather than raw cluster bytes.
/// </summary>
public abstract class TerFileBase
{
    /// <summary>Number of tile/texture layers (0-3).</summary>
    public const int TILE_LAYERS = 4;

    /// <summary>
    /// Draft compression marker: the high bit of the version field. When set, the
    /// cluster data following the uncompressed header is a self-describing compressed
    /// container (with its own header) instead of raw cluster bytes. See
    /// <see cref="OpenClusterStream"/>.
    /// </summary>
    private const uint CompressionFlag = 0x80000000u;

    /// <summary>
    /// Opt-out mask supplied to the current <see cref="Write(Stream, TerCompressionDisable)"/>
    /// call; reset to <see cref="TerCompressionDisable.None"/> once writing finishes. A set
    /// bit forces the corresponding data set's truncate-flag bit to always behave as if
    /// the data were not uniform (see <see cref="TerCompressionDisable"/>).
    /// </summary>
    private TerCompressionDisable _disabledCompression = TerCompressionDisable.None;

    #region Properties
    public abstract int CLUSTER_SIZE { get; }
    public UInt32 Version { get; protected set; }
    public Int16 GridMinX { get; set; }
    public Int16 GridMinZ { get; set; }
    public Int16 GridMaxX { get; set; }
    public Int16 GridMaxZ { get; set; }
    public int Width { get { return GridMaxX - GridMinX; } }
    public int Height { get { return GridMaxZ - GridMinZ; } }
    public Color24[,] ColorMap { get; protected set; }
    public byte[][,] Alpha { get; protected set; }

    /// <summary>
    /// Per-grid cell types. BZCC reads these for v4-6, but skips (and regenerates)
    /// the stored v1-3 bytes on load; BZ2 (original) is suspected to load and use the
    /// stored bytes. v0 stores no cell data at all.
    /// </summary>
    public CellType[,] Cell { get; protected set; }

    /// <summary>
    /// Per-cluster info word (source of truth for the tile/texture data).
    /// Bits 0-3:   Tile index for layer 0.
    /// Bits 4-7:   Tile index for layer 1.
    /// Bits 8-11:  Tile index for layer 2.
    /// Bits 12-15: Tile index for layer 3.
    /// Bit 16:     Cluster Visibility for layer 0.
    /// Bit 17:     Cluster Visibility for layer 1.
    /// Bit 18:     Cluster Visibility for layer 2.
    /// Bit 19:     Cluster Visibility for layer 3.
    /// Bits 20-23: Cluster owner team.
    /// Bits 24-25: Cluster build type.
    ///
    /// The per-layer tile indices are stored here rather than in separate
    /// per-layer arrays: use <see cref="GetTextureLayer"/> /
    /// <see cref="GetTextureLayerMap"/> to read them, and
    /// <see cref="SetTextureLayer"/> to write them.
    /// </summary>
    public UInt32[,] Info { get; protected set; }

    /// <summary>
    /// TER v6+ per-layer tile transform settings (one byte per layer: UV mode, flip,
    /// rotation, scale). Populated for version 6 and above; zeroed otherwise.
    /// </summary>
    public byte[][,] LayerConfig { get; protected set; }

    #endregion Properties

    protected TerFileBase(UInt32 version, Int16 gridMinX, Int16 gridMinZ, Int16 gridMaxX, Int16 gridMaxZ)
    {
        this.Version = version;
        this.GridMinX = gridMinX;
        this.GridMinZ = gridMinZ;
        this.GridMaxX = gridMaxX;
        this.GridMaxZ = gridMaxZ;

        ColorMap = new Color24[Height, Width];
        // Color24 is a record (reference type), so the array starts full of nulls and
        // `default` would be null too. Fill it with a default black colour so that reading
        // or writing an uninitialised map (e.g. a freshly-constructed file, or the
        // uniform-colour compressed write path) does not hit a null reference.
        for (int z = 0; z < Height; z++)
            for (int x = 0; x < Width; x++)
                ColorMap[z, x] = new Color24(0, 0, 0);
        Alpha = new byte[3][,]
        {
            new byte[Height, Width],
            new byte[Height, Width],
            new byte[Height, Width]
        };
        Cell = new CellType[Height, Width];
        Info = new UInt32[Height / CLUSTER_SIZE, Width / CLUSTER_SIZE];
        LayerConfig = new byte[4][,]
        {
            new byte[Height / CLUSTER_SIZE, Width / CLUSTER_SIZE],
            new byte[Height / CLUSTER_SIZE, Width / CLUSTER_SIZE],
            new byte[Height / CLUSTER_SIZE, Width / CLUSTER_SIZE],
            new byte[Height / CLUSTER_SIZE, Width / CLUSTER_SIZE]
        };
    }

    #region Read Methods
    /// <summary>Reads a TER file from disk.</summary>
    public static TerFileBase Read(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Read(stream);
    }
    /// <summary>Reads a TER file from a byte array.</summary>
    public static TerFileBase Read(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        return Read(stream);
    }
    /// <summary>
    /// Reads a TER file from an arbitrary Stream. The stream is treated purely as a
    /// byte source and is NOT disposed by this method (the caller owns its lifetime).
    /// The header (magic, version, grid bounds) is plain bytes when present; version
    /// 0 files have no header, in which case the grid is derived from the file length.
    /// When the version's draft compression flag is set the cluster stream is expected
    /// to be a self-describing compressed container (see <see cref="OpenClusterStream"/>).
    /// </summary>
    public static TerFileBase Read(Stream stream)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        // The header (magic, version, grid bounds) is always uncompressed.
        UInt32 version;
        bool compressed;
        Int16 gridMinX, gridMinZ, gridMaxX, gridMaxZ;
        using (var headerReader = NewReader(stream))
        {
            if (headerReader.ReadUInt32() == 0x52524554u) // 'TERR'
            {
                UInt32 rawVersion = headerReader.ReadUInt32();
                compressed = (rawVersion & CompressionFlag) != 0;
                version = rawVersion & ~CompressionFlag;
                if (version > 6)
                    throw new NotSupportedException($"TER version {version} is not supported (supported: 0-6).");

                gridMinX = headerReader.ReadInt16();
                gridMinZ = headerReader.ReadInt16();
                gridMaxX = headerReader.ReadInt16();
                gridMaxZ = headerReader.ReadInt16();
            }
            else
            {
                // Version 0 TER files have no header at all: no magic, no version,
                // no grid bounds. The BZ2 engine treats a missing 'TERR' magic as
                // version 0 and takes the map size from the mission data, so here
                // the grid is derived from the file length instead: each v0
                // cluster is 254 bytes (5x5 heights [50] + 5x5 normals [25] +
                // 5x5 colors [75] + 4 x 5x5 alphas [100] + 4 tile bytes [4]).
                stream.Seek(0, SeekOrigin.Begin);
                const int v0ClusterBytes = 254;
                long clustersPerSide = (long)Math.Sqrt(stream.Length / v0ClusterBytes);
                if (clustersPerSide < 1)
                    throw new InvalidDataException(
                        "Unknown TER file format (missing 'TERR' magic number and the file is not a valid version 0 map).");
                Int16 grid = (Int16)(clustersPerSide * 4); // v0-3 use 4x4 clusters
                gridMinX = (Int16)(-grid / 2);
                gridMinZ = (Int16)(-grid / 2);
                gridMaxX = (Int16)(grid / 2);
                gridMaxZ = (Int16)(grid / 2);
                version = 0;
                compressed = false;
            }
        }

        // Everything after the header is the cluster stream. OpenClusterStream returns
        // the stream to read the clusters from (the raw stream, or a decompression
        // wrapper if the draft compression flag is set) and owns any wrapper created.
        using ClusterStreamSource cluster = OpenClusterStream(stream, compressed);
        using var bodyReader = NewReader(cluster.Body);

        TerFileBase ter = version < 4
            ? new BZ2TerFile(version, gridMinX, gridMinZ, gridMaxX, gridMaxZ)
            : new BZCCTerFile(version, gridMinX, gridMinZ, gridMaxX, gridMaxZ);

        ter.ReadData(bodyReader);
        return ter;
    }

    private static BinaryReader NewReader(Stream stream)
        => new(stream, System.Text.Encoding.UTF8, leaveOpen: true);

    /// <summary>
    /// Holds the stream that carries the cluster data together with any wrapper this
    /// reader created and therefore owns (and must dispose). For uncompressed files
    /// <see cref="Body"/> is the caller's stream and nothing is owned.
    /// </summary>
    private sealed class ClusterStreamSource : IDisposable
    {
        public ClusterStreamSource(Stream body, Stream? ownedWrapper)
        {
            Body = body;
            _owned = ownedWrapper;
        }
        public Stream Body { get; }
        private readonly Stream? _owned;
        public void Dispose() => _owned?.Dispose();
    }

    /// <summary>
    /// Returns the stream to read the cluster data from, positioned at the first
    /// cluster byte. Uncompressed files read straight from <paramref name="source"/>.
    /// Under the draft compression scheme (the version compression flag is set) the
    /// remaining bytes are a self-describing compressed container, so the matching
    /// decompression stream is wrapped here and selected from the container's header.
    /// </summary>
    private static ClusterStreamSource OpenClusterStream(Stream source, bool compressed)
    {
        if (!compressed)
            return new ClusterStreamSource(source, ownedWrapper: null);

        // DRAFT compression scheme -- not finalized, so no codec is implemented yet.
        // In practice this would sniff the container's leading bytes and wrap
        // `source` in the matching decompressor, e.g.:
        //   var gz = new System.IO.Compression.GZipStream(source, CompressionMode.Decompress);
        //   return new ClusterStreamSource(gz, gz);
        throw new NotSupportedException(
            "This TER uses the (draft) compressed cluster format (the version compression flag is set), " +
            "but no compression codec has been implemented yet. See OpenClusterStream().");
    }
    protected void ReadData(BinaryReader reader)
    {
        for (int y = 0; y < Height; y += CLUSTER_SIZE)
        {
            for (int x = 0; x < Width; x += CLUSTER_SIZE)
            {
                /* 0 1 2 3 4 5 6 */ // E - Extra, F - Extra Extra, X - Present, A/B - Alternates
                /*           X X */ ReadClusterTruncateFlags(reader, out bool haveHeight, out bool haveColor, out bool haveAlpha1, out bool haveAlpha2, out bool haveAlpha3, out bool haveCell, out bool haveLayerConfig);
                /* E E E A A B B */ ReadClusterHeights(reader, x, y, !haveHeight);
                /* E E E X X     */ ReadClusterNormals(reader, x, y);
                /* E E E X X X X */ ReadClusterColors(reader, x, y, !haveColor);
                /* E E E         */ ReadClusterAlpha(reader, x, y, 0, false);
                /* E E E X X X X */ ReadClusterAlpha(reader, x, y, 1, !haveAlpha1);
                /* E E E X X X X */ ReadClusterAlpha(reader, x, y, 2, !haveAlpha2);
                /* E E E X X X X */ ReadClusterAlpha(reader, x, y, 3, !haveAlpha3);
                /* X X X         */ ReadClusterTile(reader, x, y);
                /* E F F X X X X */ ReadClusterCell(reader, x, y, !haveCell);
                /*       X X X X */ ReadClusterInfo(reader, x, y);
                /*             X */ ReadClusterLayerConfig(reader, x, y, haveLayerConfig);
            }
        }
    }

    protected void ReadClusterTruncateFlags(BinaryReader reader, out bool haveHeight, out bool haveColor, out bool haveAlpha1, out bool haveAlpha2, out bool haveAlpha3, out bool haveCell, out bool haveLayerConfig)
    {
        haveHeight = true;
        haveColor  = true;
        haveAlpha1 = true;
        haveAlpha2 = true;
        haveAlpha3 = true;
        haveCell   = true;
        haveLayerConfig = true;
        if (Version >= 5)
        {
            byte CompressionData = reader.ReadByte();
            haveHeight = (CompressionData & (1 << 0)) != 0;
            haveColor  = (CompressionData & (1 << 1)) != 0;
            haveAlpha1 = (CompressionData & (1 << 2)) != 0;
            haveAlpha2 = (CompressionData & (1 << 3)) != 0;
            haveAlpha3 = (CompressionData & (1 << 4)) != 0;
            haveCell   = (CompressionData & (1 << 5)) != 0;
            // Bit 6 (v6+) is the "skip LayerConfig" flag. The polarity is inverted
            // versus the other truncate bits: a SET bit means the 4-byte LayerConfig
            // block is OMITTED, and a CLEAR bit means it is present. Existing v6
            // files leave it 0 (always include the LayerConfig), so this stays
            // backwards-compatible. See MapCluster::LoadV5.
            if (Version >= 6)
                haveLayerConfig = (CompressionData & (1 << 6)) == 0;
        }
    }
    protected abstract void ReadClusterHeights(BinaryReader reader, int x, int y, bool compressed);
    protected abstract void ReadClusterNormals(BinaryReader reader, int x, int y);
    protected void ReadClusterColors(BinaryReader reader, int x, int y, bool compressed)
    {
        if (compressed)
        {
            byte R = reader.ReadByte();
            byte G = reader.ReadByte();
            byte B = reader.ReadByte();
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            {
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    ColorMap[y + cy, x + cx] = new Color24(R, G, B);
                }
            }
        }
        else
        {
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            {
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    byte R = reader.ReadByte();
                    byte G = reader.ReadByte();
                    byte B = reader.ReadByte();

                    ColorMap[y + cy, x + cx] = new Color24(R, G, B);
                }
                if (Version < 3) reader.ReadBytes(3); // 5th vertex (from next cluster)
            }
            if (Version < 3) reader.ReadBytes(15); // 5th row of vertecies (from next cluster)
            // TODO figure out what to do with data outside the map bounds, if we can synthesize it
        }
    }
    protected void ReadClusterAlpha(BinaryReader reader, int x, int y, int layer, bool compressed)
    {
        if (layer == 0)
        {
            if (Version < 3)
                reader.BaseStream.Seek((CLUSTER_SIZE + 1) * (CLUSTER_SIZE + 1), SeekOrigin.Current); // skip all of layer 0 alphas
            return;
        }

        if (compressed)
        {
            byte value = reader.ReadByte();
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            {
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    Alpha[layer - 1][y + cy, x + cx] = value;
                }
            }
        }
        else
        {
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            {
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    byte value = reader.ReadByte();
                    Alpha[layer - 1][y + cy, x + cx] = value;
                }
                if (Version < 3) reader.BaseStream.Seek(1, SeekOrigin.Current); // 5th vertex (from next cluster)
            }
            if (Version < 3) reader.BaseStream.Seek(5, SeekOrigin.Current); // 5th row of vertecies (from next cluster)
            // TODO figure out what to do with data outside the map bounds, if we can synthesize it
        }
    }
    protected void ReadClusterTile(BinaryReader reader, int x, int y)
    {
        if (Version >= 3)
            return;

        // this is a legacy data block that was later stored in Info data
        byte t0 = reader.ReadByte();
        byte t1 = reader.ReadByte();
        byte t2 = reader.ReadByte();
        byte t3 = reader.ReadByte();
        Info[y / CLUSTER_SIZE, x / CLUSTER_SIZE] = (UInt32)( ((t0 & 0xF) <<  0)
                                                           | ((t1 & 0xF) <<  4)
                                                           | ((t2 & 0xF) <<  8)
                                                           | ((t3 & 0xF) << 12));
    }
    protected void ReadClusterCell(BinaryReader reader, int x, int y, bool compressed)
    {
        if (Version < 3)
        {
            // v0 has no cell data at all; v1/v2 store an expanded 5x5 cell block
            // (the 5th row/column are shared with the neighbouring cluster)
            if (Version > 0)
            {
                for (int cy = 0; cy < CLUSTER_SIZE; cy++)
                {
                    for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                        Cell[y + cy, x + cx] = (CellType)reader.ReadByte();
                    reader.BaseStream.Seek(1, SeekOrigin.Current); // 5th vertex (from next cluster)
                }
                reader.BaseStream.Seek(5, SeekOrigin.Current); // 5th row (from next cluster)
            }
            if (Version > 1)
                reader.BaseStream.Seek(1, SeekOrigin.Current); // Skip "cluster build value"
            return;
        }

        if (compressed)
        {
            byte value = reader.ReadByte();
            CellType cellType = (CellType)value;
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            {
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    Cell[y + cy, x + cx] = cellType;
                }
            }
        }
        else
        {
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            {
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    byte value = reader.ReadByte();
                    CellType cellType = (CellType)value;
                    Cell[y + cy, x + cx] = cellType;
                }
                if (Version < 3) reader.BaseStream.Seek(1, SeekOrigin.Current); // 5th vertex (from next cluster)
            }
            if (Version < 3) reader.BaseStream.Seek(5, SeekOrigin.Current); // 5th row of vertecies (from next cluster)
            // TODO figure out what to do with data outside the map bounds, if we can synthesize it
        }
    }
    protected void ReadClusterInfo(BinaryReader reader, int x, int y)
    {
        if (Version < 3)
            // cluster info is stored entirely differently in version 0-2 and is actually before the cell data
            return;

        UInt32 value = reader.ReadUInt32();
        Info[y / CLUSTER_SIZE, x / CLUSTER_SIZE] = value;
    }
    protected void ReadClusterLayerConfig(BinaryReader reader, int x, int y, bool haveLayerConfig)
    {
        if (Version < 6) return; // only present in TER v6+
        if (!haveLayerConfig)
        {
            // Bit 6 of the truncate flags asked us to skip the LayerConfig block;
            // zero-fill it, exactly as MapCluster::LoadV5 does.
            for (int layer = 0; layer < TILE_LAYERS; layer++)
                LayerConfig[layer][y / CLUSTER_SIZE, x / CLUSTER_SIZE] = 0;
            return;
        }
        for (int layer = 0; layer < TILE_LAYERS; layer++)
        {
            byte value = reader.ReadByte();
            LayerConfig[layer][y / CLUSTER_SIZE, x / CLUSTER_SIZE] = value;
        }
    }
    #endregion Read Methods

    #region Write Methods
    /// <summary>Writes this TER file to disk (creating or replacing the file).</summary>
    public void Write(string filePath)
    {
        using var stream = File.Create(filePath);
        Write(stream);
    }

    /// <summary>Writes this TER file to disk (creating or replacing the file), disabling the
    /// per-data-set optimal-storage optimizations named by <paramref name="disable"/>. See
    /// <see cref="TerCompressionDisable"/>. The flags only affect v5+ truncate-flag blocks.</summary>
    public void Write(string filePath, TerCompressionDisable disable)
    {
        using var stream = File.Create(filePath);
        Write(stream, disable);
    }

    /// <summary>Writes this TER file to a byte array and returns it.</summary>
    public byte[] WriteToBytes()
    {
        using var stream = new MemoryStream();
        Write(stream);
        return stream.ToArray();
    }

    /// <summary>Writes this TER file to a byte array and returns it, disabling the
    /// per-data-set optimal-storage optimizations named by <paramref name="disable"/>. See
    /// <see cref="TerCompressionDisable"/>. The flags only affect v5+ truncate-flag blocks.</summary>
    public byte[] WriteToBytes(TerCompressionDisable disable)
    {
        using var stream = new MemoryStream();
        Write(stream, disable);
        return stream.ToArray();
    }

    /// <summary>
    /// Writes this TER file to an arbitrary Stream. The stream is treated purely as a
    /// byte sink and is NOT disposed by this method (the caller owns its lifetime).
    /// The header (magic, version, grid bounds) is plain bytes when present; version
    /// 0 files have no header at all.
    /// </summary>
    public void Write(Stream stream) => Write(stream, TerCompressionDisable.None);

    /// <summary>
    /// Writes this TER file to an arbitrary Stream, disabling the per-data-set optimal-storage
    /// optimizations named by <paramref name="disable"/> (see <see cref="TerCompressionDisable"/>).
    /// The stream is treated purely as a byte sink and is NOT disposed by this method (the caller
    /// owns its lifetime). The flags only affect v5+ truncate-flag blocks.
    /// </summary>
    public void Write(Stream stream, TerCompressionDisable disable)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));

        _disabledCompression = disable;
        try
        {
            using var writer = NewWriter(stream);

            // Version 0 TER files have no header (no magic, version, or grid bounds).
            if (Version > 0)
            {
                writer.Write((UInt32)0x52524554u); // 'TERR'
                writer.Write(Version);
                writer.Write(GridMinX);
                writer.Write(GridMinZ);
                writer.Write(GridMaxX);
                writer.Write(GridMaxZ);
            }

            WriteData(writer);
        }
        finally
        {
            _disabledCompression = TerCompressionDisable.None;
        }
    }

    private static BinaryWriter NewWriter(Stream stream)
        => new(stream, System.Text.Encoding.UTF8, leaveOpen: true);

    protected void WriteData(BinaryWriter writer)
    {
        for (int y = 0; y < Height; y += CLUSTER_SIZE)
        {
            for (int x = 0; x < Width; x += CLUSTER_SIZE)
            {
                WriteCluster(writer, x, y);
            }
        }
    }

    /// <summary>
    /// Writes a single cluster. For v5+ files the truncate flags are emitted first
    /// (the inverse of <see cref="ReadClusterTruncateFlags"/>); the concrete block
    /// layout is handled by <see cref="WriteClusterData"/>.
    /// </summary>
    protected void WriteCluster(BinaryWriter writer, int x, int y)
    {
        bool uniformHeight;
        bool uniformColor = true;
        bool uniformAlpha1 = true;
        bool uniformAlpha2 = true;
        bool uniformAlpha3 = true;
        bool uniformCell = true;
        bool skipLayerConfig = false;

        if (Version >= 5)
        {
            uniformHeight = IsHeightUniform(x, y);

            Color24 c = ColorMap[y, x];
            for (int cy = 0; cy < CLUSTER_SIZE && uniformColor; cy++)
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                    if (ColorMap[y + cy, x + cx] != c) { uniformColor = false; break; }

            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    if (Alpha[0][y + cy, x + cx] != Alpha[0][y, x]) uniformAlpha1 = false;
                    if (Alpha[1][y + cy, x + cx] != Alpha[1][y, x]) uniformAlpha2 = false;
                    if (Alpha[2][y + cy, x + cx] != Alpha[2][y, x]) uniformAlpha3 = false;
                    if (Cell[y + cy, x + cx] != Cell[y, x]) uniformCell = false;
                }

            // v6+: the LayerConfig block can be omitted when every per-layer value for
            // this cluster is zero (the common case, since LayerConfig is usually left
            // defaulted). Bit 6 carries this "skip" flag with INVERTED polarity versus
            // the other truncate bits: a SET bit means the block is omitted. Existing
            // v6 files leave it 0 (always include the block), so this stays compatible.
            // See MapCluster::SaveV5 in the BZ2 source.
            if (Version >= 6)
            {
                skipLayerConfig = true;
                for (int layer = 0; layer < TILE_LAYERS && skipLayerConfig; layer++)
                    if (LayerConfig[layer][y / CLUSTER_SIZE, x / CLUSTER_SIZE] != 0) skipLayerConfig = false;
            }

            // Opt-out toggles (see TerCompressionDisable): a disabled data set always
            // behaves as if it could NOT be collapsed, regardless of its actual content
            // -- the truncate bit is written accordingly (SET for the others, CLEAR for
            // the inverted layer-config bit) and the full block is always emitted.
            if (_disabledCompression.HasFlag(TerCompressionDisable.Height)) uniformHeight = false;
            if (_disabledCompression.HasFlag(TerCompressionDisable.Color)) uniformColor = false;
            if (_disabledCompression.HasFlag(TerCompressionDisable.Alpha1)) uniformAlpha1 = false;
            if (_disabledCompression.HasFlag(TerCompressionDisable.Alpha2)) uniformAlpha2 = false;
            if (_disabledCompression.HasFlag(TerCompressionDisable.Alpha3)) uniformAlpha3 = false;
            if (_disabledCompression.HasFlag(TerCompressionDisable.Cell)) uniformCell = false;
            if (_disabledCompression.HasFlag(TerCompressionDisable.LayerConfig)) skipLayerConfig = false;

            // A set bit means the full block follows (i.e. the value is NOT collapsed to
            // a single entry) -- matching the reader's ReadClusterTruncateFlags.
            byte flags = 0;
            if (!uniformHeight) flags |= 0x01;
            if (!uniformColor) flags |= 0x02;
            if (!uniformAlpha1) flags |= 0x04;
            if (!uniformAlpha2) flags |= 0x08;
            if (!uniformAlpha3) flags |= 0x10;
            if (!uniformCell) flags |= 0x20;
            if (skipLayerConfig) flags |= 0x40;
            writer.Write(flags);
        }
        else
        {
            // Compression flags are used when writing data without double checking version
            // Ensure they are disabled when dealing with versions that can't compress
            uniformHeight = false;
            uniformColor = false;
            uniformAlpha1 = false;
            uniformAlpha2 = false;
            uniformAlpha3 = false;
            uniformCell = false;
            skipLayerConfig = false;
        }

        WriteClusterData(writer, x, y,
            uniformHeight, uniformColor,
            uniformAlpha1, uniformAlpha2, uniformAlpha3,
            uniformCell,
            skipLayerConfig);
    }

    /// <summary>Whether every height value in the cluster equals the cluster's origin value (enables v5+ single-value storage).</summary>
    protected abstract bool IsHeightUniform(int x, int y);

    protected void WriteClusterData(BinaryWriter writer, int x, int y,
        bool compressedHeight, bool compressedColor,
        bool compressedAlpha1, bool compressedAlpha2, bool compressedAlpha3, bool compressedCell,
        bool skipLayerConfig)
    {
        if (Version < 3)
        {
            /*           X X */ WriteClusterHeights(writer, x, y, false);
            /* E E E A A B B */ WriteClusterNormals(writer, x, y);
            /* E E E X X X X */ WriteClusterColors(writer, x, y, false);
            /* E E E         */ WriteClusterAlpha(writer, x, y, 0, false);
            /* E E E X X X X */ WriteClusterAlpha(writer, x, y, 1, false);
            /* E E E X X X X */ WriteClusterAlpha(writer, x, y, 2, false);
            /* E E E X X X X */ WriteClusterAlpha(writer, x, y, 3, false);
            /* X X X         */ WriteClusterTile(writer, x, y);
            /* E F F X X X X */ WriteClusterCell(writer, x, y, false);
            if (Version > 1) writer.Write((byte)0); // "cluster build value" -- v2 only
            return;
        }

        if (Version < 4)
        {
            /*           X X */ WriteClusterHeights(writer, x, y, false);
            /* E E E X X     */ WriteClusterNormals(writer, x, y);
            /* E E E X X X X */ WriteClusterColors(writer, x, y, false);
            /* E E E         */ WriteClusterAlpha(writer, x, y, 1, false);
            /* E E E X X X X */ WriteClusterAlpha(writer, x, y, 2, false);
            /* E E E X X X X */ WriteClusterAlpha(writer, x, y, 3, false);
            /*       X X X X */ WriteClusterCell(writer, x, y, false);
            /*       X X X X */ WriteClusterInfo(writer, x, y);
            return;
        }

        // BZCC v4+: fixed-size 16x16 blocks (v4) or per-value compressed (v5+).
        /*           X X */ WriteClusterHeights(writer, x, y, compressedHeight);
        /*             X */ WriteClusterNormals(writer, x, y); // no-op for BZCC
        /* E E E X X X X */ WriteClusterColors(writer, x, y, compressedColor);
        /* E E E X X X X */ WriteClusterAlpha(writer, x, y, 1, compressedAlpha1);
        /* E E E X X X X */ WriteClusterAlpha(writer, x, y, 2, compressedAlpha2);
        /* E E E X X X X */ WriteClusterAlpha(writer, x, y, 3, compressedAlpha3);
        /*       X X X X */ WriteClusterCell(writer, x, y, compressedCell);
        /*       X X X X */ WriteClusterInfo(writer, x, y);
        /*             X */ WriteClusterLayerConfig(writer, x, y, skipLayerConfig);
    }

    /// <summary>Writes the cluster's height block (type- and version-specific).</summary>
    protected abstract void WriteClusterHeights(BinaryWriter writer, int x, int y, bool compressed);
    /// <summary>Writes the cluster's normal block (a no-op for BZCC, whose v4+ format stores no normal block).</summary>
    protected abstract void WriteClusterNormals(BinaryWriter writer, int x, int y);

    protected void WriteClusterColors(BinaryWriter writer, int x, int y, bool compressed)
    {
        if (compressed)
        {
            Color24 c = ColorMap[y, x];
            writer.Write(c.R); writer.Write(c.G); writer.Write(c.B);
            return;
        }
        if (Version < 3)
            WriteExpandedRGB(writer, x, y, (gx, gy) => ColorMap[Math.Min(gy, Height - 1), Math.Min(gx, Width - 1)]);
        else if (Version < 4)
            WriteRawRGB(writer, (cx, cy) => ColorMap[y + cy, x + cx]);
        else
        {
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    Color24 cc = ColorMap[y + cy, x + cx];
                    writer.Write(cc.R); writer.Write(cc.G); writer.Write(cc.B);
                }
        }
    }

    protected void WriteClusterAlpha(BinaryWriter writer, int x, int y, int layer, bool compressed)
    {
        if (layer == 0)
        {
            if (Version < 3)
                for (int i = 0; i < (CLUSTER_SIZE + 1) * (CLUSTER_SIZE + 1); i++)
                    writer.Write((byte)0); // layer 0 slot: present in the file, unused by the engine
            return;
        }

        byte[,] map = Alpha[layer - 1];
        if (compressed)
        {
            writer.Write(map[y, x]);
            return;
        }
        if (Version < 3)
            WriteExpandedB(writer, x, y, (gx, gy) => map[Math.Min(gy, Height - 1), Math.Min(gx, Width - 1)]);
        else if (Version < 4)
            WriteRawB(writer, (cx, cy) => map[y + cy, x + cx]);
        else
        {
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                    writer.Write(map[y + cy, x + cx]);
        }
    }

    protected void WriteClusterTile(BinaryWriter writer, int x, int y)
    {
        if (Version >= 3)
            return; // this legacy data block was later stored in the Info data (see ReadClusterTile)
        uint v = Info[y / CLUSTER_SIZE, x / CLUSTER_SIZE];
        writer.Write((byte)(v & 0xF));
        writer.Write((byte)((v >> 4) & 0xF));
        writer.Write((byte)((v >> 8) & 0xF));
        writer.Write((byte)((v >> 12) & 0xF));
    }

    protected void WriteClusterCell(BinaryWriter writer, int x, int y, bool compressed)
    {
        if (Version < 3)
        {
            if (Version > 0)
                WriteExpandedB(writer, x, y, (gx, gy) => (byte)Cell[Math.Min(gy, Height - 1), Math.Min(gx, Width - 1)]);
            // v0 has no cell data at all
            return;
        }

        if (compressed)
        {
            writer.Write((byte)Cell[y, x]);
            return;
        }
        if (Version < 4)
            WriteRawB(writer, (cx, cy) => (byte)Cell[y + cy, x + cx]);
        else
        {
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                    writer.Write((byte)Cell[y + cy, x + cx]);
        }
    }

    protected void WriteClusterInfo(BinaryWriter writer, int x, int y)
    {
        if (Version < 3)
            return; // cluster info is stored entirely differently in v0-2 (before the cell data)
        writer.Write(Info[y / CLUSTER_SIZE, x / CLUSTER_SIZE]);
    }

    protected void WriteClusterLayerConfig(BinaryWriter writer, int x, int y, bool skipLayerConfig)
    {
        if (Version < 6) return; // only present in TER v6+
        if (skipLayerConfig) return; // bit 6 of the truncate flags asked us to omit the block
        for (int layer = 0; layer < TILE_LAYERS; layer++)
            writer.Write(LayerConfig[layer][y / CLUSTER_SIZE, x / CLUSTER_SIZE]);
    }

    // Block-writing helpers (instance methods so they use the concrete CLUSTER_SIZE).
    // The 5th row/column of a v0-2 cluster is the *first* row/column of the next
    // cluster (the shared boundary vertex). The getter is passed the GLOBAL grid
    // coordinate and is responsible for clamping to the map edge: the rightmost /
    // bottommost cluster has no neighbour, so it re-uses its own last valid vertex.
    protected void WriteExpanded(BinaryWriter w, int ox, int oy, Func<int, int, short> getter)
    { for (int cy = 0; cy < CLUSTER_SIZE + 1; cy++) for (int cx = 0; cx < CLUSTER_SIZE + 1; cx++) w.Write(getter(ox + cx, oy + cy)); }
    protected void WriteExpandedB(BinaryWriter w, int ox, int oy, Func<int, int, byte> getter)
    { for (int cy = 0; cy < CLUSTER_SIZE + 1; cy++) for (int cx = 0; cx < CLUSTER_SIZE + 1; cx++) w.Write(getter(ox + cx, oy + cy)); }
    protected void WriteExpandedRGB(BinaryWriter w, int ox, int oy, Func<int, int, Color24> getter)
    { for (int cy = 0; cy < CLUSTER_SIZE + 1; cy++) for (int cx = 0; cx < CLUSTER_SIZE + 1; cx++) { Color24 c = getter(ox + cx, oy + cy); w.Write(c.R); w.Write(c.G); w.Write(c.B); } }
    protected void WriteRaw(BinaryWriter w, Func<int, int, short> getter)
    { for (int cy = 0; cy < CLUSTER_SIZE; cy++) for (int cx = 0; cx < CLUSTER_SIZE; cx++) w.Write(getter(cx, cy)); }
    protected void WriteRawB(BinaryWriter w, Func<int, int, byte> getter)
    { for (int cy = 0; cy < CLUSTER_SIZE; cy++) for (int cx = 0; cx < CLUSTER_SIZE; cx++) w.Write(getter(cx, cy)); }
    protected void WriteRawRGB(BinaryWriter w, Func<int, int, Color24> getter)
    { for (int cy = 0; cy < CLUSTER_SIZE; cy++) for (int cx = 0; cx < CLUSTER_SIZE; cx++) { Color24 c = getter(cx, cy); w.Write(c.R); w.Write(c.G); w.Write(c.B); } }

    #endregion Write Methods

    #region Accessors
    // Per-cluster info word layout (as documented by BZ2TerrainEditor):
    //   bits  0- 3: tile index layer 0
    //   bits  4- 7: tile index layer 1
    //   bits  8-11: tile index layer 2
    //   bits 12-15: tile index layer 3
    //   bits 16-19: cluster visibility
    //   bits 20-23: cluster owner team
    //   bits 24-25: cluster build type
    //   bits 26-31: unused by game, likely vestigial data
    // x, y are vertex (grid) coordinates; the containing cluster is selected internally.

    /// <summary>Tile index (0-15) for the given layer.</summary>
    public byte GetTextureLayer(int layer, int x, int y) => (byte)((Info[y / CLUSTER_SIZE, x / CLUSTER_SIZE] >> (layer * 4)) & 0xF);
    /// <summary>Whether the cluster is visible for the given layer (info bits 16-19).</summary>
    public bool GetClusterVisibility(int layer, int x, int y) => (Info[y / CLUSTER_SIZE, x / CLUSTER_SIZE] & (1u << (16 + layer))) != 0;
    /// <summary>Cluster owner team (info bits 20-23).</summary>
    public byte GetClusterOwnerTeam(int x, int y) => (byte)((Info[y / CLUSTER_SIZE, x / CLUSTER_SIZE] >> 20) & 0xF);
    /// <summary>Cluster build type (info bits 24-25).</summary>
    public byte GetClusterBuildType(int x, int y) => (byte)((Info[y / CLUSTER_SIZE, x / CLUSTER_SIZE] >> 24) & 0x3);

    /// <summary>
    /// Unpacks the full per-cluster tile-index grid for <paramref name="layer"/> from
    /// <see cref="Info"/> into a fresh 2D array (indexed [row, col] in cluster space).
    /// This is the array-form view of the per-cell <see cref="GetTextureLayer"/> accessor,
    /// for callers that want to map the underlying layer as a grid rather than read cell
    /// by cell.
    /// </summary>
    public byte[,] GetTextureLayerMap(int layer)
    {
        int rows = Height / CLUSTER_SIZE;
        int cols = Width / CLUSTER_SIZE;
        byte[,] map = new byte[rows, cols];
        for (int cy = 0; cy < rows; cy++)
            for (int cx = 0; cx < cols; cx++)
                map[cy, cx] = GetTextureLayer(layer, cx * CLUSTER_SIZE, cy * CLUSTER_SIZE);
        return map;
    }
    /// <summary>Writes a tile index (0-15) for the given layer into the cluster's info word.</summary>
    public void SetTextureLayer(int layer, int x, int y, byte tile)
    {
        int cy = y / CLUSTER_SIZE, cx = x / CLUSTER_SIZE;
        uint word = Info[cy, cx];
        word &= ~(0xFu << (layer * 4));
        word |= ((uint)tile & 0xFu) << (layer * 4);
        Info[cy, cx] = word;
    }
    /// <summary>Sets or clears the cluster visibility flag for the given layer (info bits 16-19).</summary>
    public void SetClusterVisibility(int layer, int x, int y, bool visible)
    {
        int cy = y / CLUSTER_SIZE, cx = x / CLUSTER_SIZE;
        uint word = Info[cy, cx];
        uint mask = 1u << (16 + layer);
        word = visible ? (word | mask) : (word & ~mask);
        Info[cy, cx] = word;
    }
    /// <summary>Sets the cluster owner team (info bits 20-23).</summary>
    public void SetClusterOwnerTeam(int x, int y, byte team)
    {
        int cy = y / CLUSTER_SIZE, cx = x / CLUSTER_SIZE;
        uint word = Info[cy, cx];
        word &= ~(0xFu << 20);
        word |= ((uint)team & 0xFu) << 20;
        Info[cy, cx] = word;
    }
    /// <summary>Sets the cluster build type (info bits 24-25).</summary>
    public void SetClusterBuildType(int x, int y, byte type)
    {
        int cy = y / CLUSTER_SIZE, cx = x / CLUSTER_SIZE;
        uint word = Info[cy, cx];
        word &= ~(0x3u << 24);
        word |= ((uint)type & 0x3u) << 24;
        Info[cy, cx] = word;
    }

    // TER v6+ layer config byte layout: MMRRRTTT
    //   MM  (bits 7-6): UV mode (0-3)
    //   RRR (bits 5-3): transform -- bit 5 flip, bits 4-3 rotation (0-3 -> 0/90/180/270 deg)
    //   TTT (bits 2-0): scale / feature (0-7)

    /// <summary>UV mode (0-3) for the given layer (v6+).</summary>
    public int GetTileUVMode(int layer, int x, int y) => (LayerConfig[layer][y / CLUSTER_SIZE, x / CLUSTER_SIZE] >> 6) & 0x3;
    /// <summary>Flip flag (0/1) for the given layer (v6+).</summary>
    public int GetTileFlip(int layer, int x, int y) => (LayerConfig[layer][y / CLUSTER_SIZE, x / CLUSTER_SIZE] >> 5) & 0x1;
    /// <summary>Rotation in 90-degree steps (0-3) for the given layer (v6+).</summary>
    public int GetTileRotation(int layer, int x, int y) => (LayerConfig[layer][y / CLUSTER_SIZE, x / CLUSTER_SIZE] >> 3) & 0x3;
    /// <summary>Scale / feature (0-7) for the given layer (v6+).</summary>
    public int GetTileScale(int layer, int x, int y) => LayerConfig[layer][y / CLUSTER_SIZE, x / CLUSTER_SIZE] & 0x7;

    #endregion Accessors
}

public class BZ2TerFile : TerFileBase
{
    #region Properties
    public override int CLUSTER_SIZE => 4;
    public Int16[,] HeightMap { get; protected set; }

    /// <summary>
    /// Stored BZ2 byte normals (v0-3 only). BZCC skips these on load and regenerates
    /// normals from the heightfield; BZ2 (original) is suspected to load and use them.
    /// </summary>
    public byte[,] NormalMap { get; protected set; }
    #endregion Properties

    public BZ2TerFile(UInt32 version, Int16 gridMinX, Int16 gridMinZ, Int16 gridMaxX, Int16 gridMaxZ) : base(version, gridMinX, gridMinZ, gridMaxX, gridMaxZ)
    {
        HeightMap = new Int16[Height, Width];
        NormalMap = new byte[Height, Width];
    }

    protected override void ReadClusterHeights(BinaryReader reader, int x, int y, bool compressed)
    {
        for (int cy = 0; cy < CLUSTER_SIZE; cy++)
        {
            for (int cx = 0; cx < CLUSTER_SIZE; cx++)
            {
                short value = reader.ReadInt16();
                HeightMap[y + cy, x + cx] = value;
            }
            if (Version < 3) reader.ReadInt16(); // 5th vertex (from next cluster)
        }
        if (Version < 3) reader.ReadBytes(10); // 5th row of vertecies (from next cluster)
        // TODO figure out what to do with data outside the map bounds, if we can synthesize it
    }
    protected override void ReadClusterNormals(BinaryReader reader, int x, int y)
    {
        for (int cy = 0; cy < CLUSTER_SIZE; cy++)
        {
            for (int cx = 0; cx < CLUSTER_SIZE; cx++)
            {
                byte value = reader.ReadByte();
                NormalMap[y + cy, x + cx] = value;
            }
            if (Version < 3) reader.BaseStream.Seek(1, SeekOrigin.Current); // 5th vertex (from next cluster)
        }
        if (Version < 3) reader.BaseStream.Seek(5, SeekOrigin.Current); // 5th row of vertecies (from next cluster)
        // TODO figure out what to do with data outside the map bounds, if we can synthesize it
    }

    protected override bool IsHeightUniform(int x, int y)
    {
        short h = HeightMap[y, x];
        for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                if (HeightMap[y + cy, x + cx] != h) return false;
        return true;
    }
    protected override void WriteClusterHeights(BinaryWriter writer, int x, int y, bool compressed)
    {
        if (compressed) writer.Write(HeightMap[y, x]);
        else if (Version < 3) WriteExpanded(writer, x, y, (gx, gy) => HeightMap[Math.Min(gy, Height - 1), Math.Min(gx, Width - 1)]);
        else WriteRaw(writer, (cx, cy) => HeightMap[y + cy, x + cx]);
    }
    protected override void WriteClusterNormals(BinaryWriter writer, int x, int y)
    {
        if (Version < 3) WriteExpandedB(writer, x, y, (gx, gy) => NormalMap[Math.Min(gy, Height - 1), Math.Min(gx, Width - 1)]);
        else WriteRawB(writer, (cx, cy) => NormalMap[y + cy, x + cx]);
    }
}

public class BZCCTerFile : TerFileBase
{
    #region Properties
    public override int CLUSTER_SIZE => 16;
    public float[,] HeightMap { get; protected set; }
    #endregion Properties

    public BZCCTerFile(UInt32 version, Int16 gridMinX, Int16 gridMinZ, Int16 gridMaxX, Int16 gridMaxZ) : base(version, gridMinX, gridMinZ, gridMaxX, gridMaxZ)
    {
        HeightMap = new float[Height, Width];
    }

    protected override void ReadClusterHeights(BinaryReader reader, int x, int y, bool compressed)
    {
        if (compressed)
        {
            float value = reader.ReadSingle();
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            {
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    HeightMap[y + cy, x + cx] = value;
                }
            }
        }
        else
        {
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            {
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                {
                    float value = reader.ReadSingle();
                    HeightMap[y + cy, x + cx] = value;
                }
            }
        }
    }
    protected override void ReadClusterNormals(BinaryReader reader, int x, int y) { }

    protected override bool IsHeightUniform(int x, int y)
    {
        float h = HeightMap[y, x];
        for (int cy = 0; cy < CLUSTER_SIZE; cy++)
            for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                if (HeightMap[y + cy, x + cx] != h) return false;
        return true;
    }
    protected override void WriteClusterHeights(BinaryWriter writer, int x, int y, bool compressed)
    {
        if (compressed) writer.Write(HeightMap[y, x]);
        else
        {
            for (int cy = 0; cy < CLUSTER_SIZE; cy++)
                for (int cx = 0; cx < CLUSTER_SIZE; cx++)
                    writer.Write(HeightMap[y + cy, x + cx]);
        }
    }
    protected override void WriteClusterNormals(BinaryWriter writer, int x, int y) { }
}
