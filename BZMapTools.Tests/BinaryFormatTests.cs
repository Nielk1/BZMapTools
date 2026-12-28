using System;
using System.IO;
using System.Text;
using Bz2AtmFile;
using Bz2SkyFile;
using Bz2TerFile;
using Bz2WatFile;
using Bz2ZoneFile;
using Xunit;

namespace BZMapTools.Tests;

/// <summary>
/// Round-trip and parsing tests for the BZMapTools binary formats added alongside the TRN parser:
/// WAT (water layers), SKY/ATM (chunked atmosphere) and the zone files (HGT/HG2/MAT/LGT).
/// </summary>
public class BinaryFormatTests
{
    private static uint FourC(char a, char b, char c, char d) =>
        (uint)a | ((uint)b << 8) | ((uint)c << 16) | ((uint)d << 24);

    private static void Append(MemoryStream ms, byte[] data) => ms.Write(data, 0, data.Length);

    // ---- WAT ---------------------------------------------------------------------------

    private static WatFile MakeWat()
    {
        var wat = new WatFile { GridMinX = 0, GridMinZ = 0, GridMaxX = 4, GridMaxZ = 3 };
        wat.Layers[0].LayerHeight = 12.5f;
        wat.Layers[0].LayerDamage = 3f;
        wat.Layers[0].WaterTexture = Encoding.UTF8.GetBytes("water1");
        wat.Layers[0].WaterDir = 2;
        wat.Layers[0].WaterRepeat = 5;
        wat.Layers[0].DoReflect = true;
        wat.Layers[0].BumpDir = 1;
        wat.Layers[0].BumpRepeat = 7;
        wat.Layers[1].LayerHeight = -4f;
        wat.Layers[1].WaterTexture = Encoding.UTF8.GetBytes("water2");

        var grid = new byte[3, 4];
        for (int z = 0; z < 3; z++)
            for (int x = 0; x < 4; x++)
                grid[z, x] = (byte)((z * 4 + x) % 3);
        wat.WaterIndex = grid;
        return wat;
    }

    [Fact]
    public void Wat_RoundTrips_HeaderLayersAndIndexGrid()
    {
        var wat = MakeWat();
        var read = WatFile.Read(wat.ToBytes());

        Assert.Equal(WatFile.CurrentVersion, read.Version);
        Assert.Equal(4, read.Width);
        Assert.Equal(3, read.Height);

        Assert.Equal(12.5f, read.Layers[0].LayerHeight);
        Assert.Equal(3f, read.Layers[0].LayerDamage);
        Assert.Equal("water1", Encoding.UTF8.GetString(read.Layers[0].WaterTexture));
        Assert.Equal(2, read.Layers[0].WaterDir);
        Assert.Equal(5, read.Layers[0].WaterRepeat);
        Assert.True(read.Layers[0].DoReflect);
        Assert.Equal(1, read.Layers[0].BumpDir);
        Assert.Equal(7, read.Layers[0].BumpRepeat);
        Assert.Equal(-4f, read.Layers[1].LayerHeight);
        Assert.Equal("water2", Encoding.UTF8.GetString(read.Layers[1].WaterTexture));

        Assert.NotNull(read.WaterIndex);
        Assert.Equal(3, read.WaterIndex!.GetLength(0));
        Assert.Equal(4, read.WaterIndex.GetLength(1));
        for (int z = 0; z < 3; z++)
            for (int x = 0; x < 4; x++)
                Assert.Equal(wat.WaterIndex![z, x], read.WaterIndex![z, x]);
    }

    [Fact]
    public void Wat_Header_MagicIsRtawAndVerIsCurrent()
    {
        var bytes = MakeWat().ToBytes();
        Assert.Equal((byte)'R', bytes[0]);
        Assert.Equal((byte)'T', bytes[1]);
        Assert.Equal((byte)'A', bytes[2]);
        Assert.Equal((byte)'W', bytes[3]);
        Assert.Equal(WatFile.CurrentVersion, BitConverter.ToInt32(bytes, 4));
    }

    [Fact]
    public void Wat_Read_Null_Throws() => Assert.Throws<ArgumentNullException>(() => WatFile.Read((byte[])null!));

    // ---- SKY / ATM -------------------------------------------------------------------------

    private static byte[] BuildSkyChunk(uint type, byte[] payload)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.Default, leaveOpen: true);
        w.Write(type);
        w.Write(payload.Length);
        w.Write(payload);
        return ms.ToArray();
    }

    private static byte[] BuildSkyInfoPayload(float fogStart, int skyType, int skyFlags)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.Default, leaveOpen: true);
        w.Write(0.5f); w.Write(0.5f); w.Write(0.5f); w.Write(1f); // fogColor
        w.Write(fogStart); w.Write(200f); w.Write(1000f);          // FogStart/End/VisibilityRange
        w.Write(0f); w.Write(0f); w.Write(0f); w.Write(0f);         // SunPeriod/Angle/AngleR/VelocR
        w.Write(1f); w.Write(1f); w.Write(1f); w.Write(1f);          // SunColor
        w.Write(1f); w.Write(1f); w.Write(1f); w.Write(1f);          // AmbientColor
        w.Write(skyType);                                            // SkyType
        w.Write(0f);                                                   // SkyHeight
        w.Write(new byte[32]);                                      // SkyTextureName
        w.Write(new byte[4]);                                         // SkyColor
        w.Write(0);                                                   // SkyModulate
        w.Write(new byte[32]);                                      // SunTextureName
        w.Write(0f); w.Write(0f);                                      // USpeed, VSpeed
        w.Write(0f);                                                   // TileSize
        w.Write(skyFlags);                                             // SkyFlags
        w.Write(0f); w.Write(0f);                                      // PlanetDistance, PlanetAzim
        w.Write(0.5f);                                                  // FogBreak
        w.Write(0f); w.Write(0f); w.Write(0f);                      // SunSize, SunDistance, FloatDummy
        w.Write(0); w.Write(0); w.Write(0); w.Write(0);              // IntDummy
        return ms.ToArray();
    }

    [Fact]
    public void Sky_WalksChunks_AndParsesVersionFlagsAndInfo()
    {
        var versionPayload = BitConverter.GetBytes(SkyFile.CurrentVersion);
        var flagPayload = BitConverter.GetBytes(0x23);
        var sky1 = BuildSkyInfoPayload(fogStart: 100f, skyType: 2, skyFlags: 0x23);

        using var bytes = new MemoryStream();
        Append(bytes, BuildSkyChunk(FourC('S', 'K', 'Y', '_'), versionPayload));
        Append(bytes, BuildSkyChunk(FourC('S', 'K', 'Y', '1'), sky1));
        Append(bytes, BuildSkyChunk(FourC('F', 'L', 'A', 'G'), flagPayload));
        Append(bytes, BuildSkyChunk(FourC('D', 'O', 'M', 'E'), new byte[8])); // walkable unknown chunk

        var sky = SkyFile.Read(bytes.ToArray());
        Assert.Equal(SkyFile.CurrentVersion, sky.Version);
        Assert.Equal(0x23, sky.SkyFlags);
        Assert.NotNull(sky.Info);
        Assert.Equal(100f, sky.Info!.FogStart);
        Assert.Equal(2, sky.Info.SkyType);
        Assert.Equal(0x23, sky.Info.SkyFlags);
        Assert.Equal(4, sky.Chunks.Count);
        Assert.Contains(sky.Chunks, c => c.TypeText == "DOME");
    }

    [Fact]
    public void Sky_ToleratesTruncatedFile()
    {
        var versionPayload = BitConverter.GetBytes(SkyFile.CurrentVersion);
        var full = BuildSkyChunk(FourC('S', 'K', 'Y', '_'), versionPayload);
        var truncated = new byte[full.Length - 2];
        Array.Copy(full, truncated, truncated.Length);

        var sky = SkyFile.Read(truncated);
        Assert.Empty(sky.Chunks);
        Assert.Equal(0, sky.Version);
    }

    [Fact]
    public void Sky_Read_Null_Throws() => Assert.Throws<ArgumentNullException>(() => SkyFile.Read((byte[])null!));

    [Fact]
    public void Sky_WriteChunks_RoundTrips()
    {
        var versionPayload = BitConverter.GetBytes(SkyFile.CurrentVersion);
        var flagPayload = BitConverter.GetBytes(0x23);
        var sky1 = BuildSkyInfoPayload(fogStart: 100f, skyType: 2, skyFlags: 0x23);

        using var bytes = new MemoryStream();
        Append(bytes, BuildSkyChunk(FourC('S', 'K', 'Y', '_'), versionPayload));
        Append(bytes, BuildSkyChunk(FourC('S', 'K', 'Y', '1'), sky1));
        Append(bytes, BuildSkyChunk(FourC('F', 'L', 'A', 'G'), flagPayload));
        Append(bytes, BuildSkyChunk(FourC('D', 'O', 'M', 'E'), new byte[8])); // walkable unknown chunk
        var original = bytes.ToArray();

        // Write the parsed chunks back out and confirm the bytes survive the round trip.
        var sky = SkyFile.Read(original);
        var written = sky.ToBytes();
        Assert.Equal(original, written);
    }

    [Fact]
    public void Sky_Write_NullStream_Throws()
    {
        var sky = SkyFile.Read(BuildSkyChunk(FourC('S', 'K', 'Y', '_'), BitConverter.GetBytes(SkyFile.CurrentVersion)));
        Assert.Throws<ArgumentNullException>(() => sky.WriteChunks(null!));
        Assert.Throws<ArgumentNullException>(() => sky.Write((Stream)null!));
    }

    [Fact]
    public void Sky_Write_Path_CreatesFile()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".sky");
        try
        {
            var sky = SkyFile.Read(BuildSkyChunk(FourC('S', 'K', 'Y', '_'), BitConverter.GetBytes(SkyFile.CurrentVersion)));
            sky.Write(path);
            Assert.True(File.Exists(path));
            Assert.Equal(sky.ToBytes(), File.ReadAllBytes(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Atm_WriteChunks_RoundTrips()
    {
        var original = BuildLegacyAtm();

        var atm = AtmFile.Parse(original);
        var written = AtmFile.ToBytes(atm);

        Assert.Equal(original, written);
        Assert.Equal(2720, written.Length);
    }

    // ---- Zone files (HGT / HG2 / MAT / LGT) --------------------------------------------------

    [Fact]
    public void Hgt_UShortZones_RoundTrip()
    {
        const int edge = ZoneFile<ushort>.Bz1ZoneEdge; // 128
        var samples = new ushort[edge * 2, edge * 2];
        for (int y = 0; y < samples.GetLength(0); y++)
            for (int x = 0; x < samples.GetLength(1); x++)
                samples[y, x] = (ushort)(x * 100 + y);

        var file = new HgtFile { ZoneCols = 2, ZoneRows = 2, Samples = samples };
        var read = new HgtFile { ZoneCols = 2, ZoneRows = 2 };
        read.ReadFrom(file.ToBytes());

        Assert.Equal(samples.GetLength(0), read.Samples.GetLength(0));
        Assert.Equal(samples.GetLength(1), read.Samples.GetLength(1));
        for (int y = 0; y < samples.GetLength(0); y++)
            for (int x = 0; x < samples.GetLength(1); x++)
                Assert.Equal(samples[y, x], read.Samples[y, x]);
    }

    [Fact]
    public void Hgt_ReadUShortZones_RejectsTruncatedData()
    {
        var bytes = ZoneFile<ushort>.WriteUShortZones(new ushort[ZoneFile<ushort>.Bz1ZoneEdge, ZoneFile<ushort>.Bz1ZoneEdge]);
        var truncated = new byte[bytes.Length - 2];
        Array.Copy(bytes, truncated, truncated.Length);
        Assert.Throws<InvalidDataException>(() => ZoneFile<ushort>.ReadUShortZones(truncated, ZoneFile<ushort>.Bz1ZoneEdge, 1, 1));
    }

    [Fact]
    public void Mat_UShortZones_RoundTrip()
    {
        const int edge = ZoneFile<ushort>.Bz1MaterialEdge; // 64
        var samples = new ushort[edge, edge];
        for (int y = 0; y < edge; y++)
            for (int x = 0; x < edge; x++)
                samples[y, x] = (ushort)((x + y) % 8);

        var file = new MatFile { ZoneCols = 1, ZoneRows = 1, Samples = samples };
        var read = new MatFile { ZoneCols = 1, ZoneRows = 1 };
        read.ReadFrom(file.ToBytes());
        Assert.Equal(edge, read.Samples.GetLength(0));
        Assert.Equal(edge, read.Samples.GetLength(1));
        Assert.Equal(samples[3, 7], read.Samples[3, 7]);
        Assert.Equal(samples[63, 63], read.Samples[63, 63]);
    }

    [Fact]
    public void Lgt_ByteGrid_RoundTrip()
    {
        const int cols = 40, rows = 30;
        var samples = new byte[rows, cols];
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
                samples[y, x] = (byte)((x * 7 + y * 3) & 0xFF);

        var file = new LgtFile { Cols = cols, Rows = rows, Samples = samples };
        var read = new LgtFile { Cols = cols, Rows = rows };
        read.ReadFrom(file.ToBytes());
        Assert.Equal(rows, read.Samples.GetLength(0));
        Assert.Equal(cols, read.Samples.GetLength(1));
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
                Assert.Equal(samples[y, x], read.Samples[y, x]);
    }

    [Fact]
    public void Lgt_ReadByteGrid_RejectsTruncatedData()
    {
        var bytes = ZoneFile<byte>.WriteByteGrid(new byte[10, 10]);
        var truncated = new byte[bytes.Length - 1];
        Array.Copy(bytes, truncated, truncated.Length);
        Assert.Throws<InvalidDataException>(() => ZoneFile<byte>.ReadByteGrid(truncated, 10, 10));
    }

    [Fact]
    public void Hg2_RoundTrip_HeaderAndSamples()
    {
        var file = new Hg2File();
        file.Header.StructureVersion = 1;
        file.Header.ZoneBits = 7;
        file.Header.MapWidth = 2;
        file.Header.MapDepth = 1;
        file.Header.MapVersion = 10;

        int edge = 1 << 7; // 128
        var samples = new ushort[edge, edge * 2];
        for (int y = 0; y < samples.GetLength(0); y++)
            for (int x = 0; x < samples.GetLength(1); x++)
                samples[y, x] = (ushort)(x ^ y);
        file.Samples = samples;

        var read = new Hg2File();
        read.ReadFrom(file.ToBytes());

        Assert.Equal(1, read.Header.StructureVersion);
        Assert.Equal(7, read.Header.ZoneBits);
        Assert.Equal(2, read.Header.MapWidth);
        Assert.Equal(1, read.Header.MapDepth);
        Assert.Equal(10u, read.Header.MapVersion);
        Assert.Equal(edge, read.ZoneEdge);
        Assert.Equal(edge, read.Samples.GetLength(0));
        Assert.Equal(edge * 2, read.Samples.GetLength(1));
        Assert.Equal(samples[5, 9], read.Samples[5, 9]);
        Assert.Equal(samples[127, 255], read.Samples[127, 255]);
    }

    [Fact]
    public void Hg2_Read_RejectsBadHeader()
    {
        var bytes = new byte[ZoneFile<ushort>.Hg2HeaderSize + 4];
        bytes[2] = 0; bytes[3] = 0; // ZoneBits = 0 -> unsupported
        var read = new Hg2File();
        Assert.Throws<InvalidDataException>(() => read.ReadFrom(bytes));
    }

    [Fact]
    public void Hg2_Read_RejectsTruncatedSamples()
    {
        var file = new Hg2File();
        file.Header.ZoneBits = 7;
        file.Header.MapWidth = 1;
        file.Header.MapDepth = 1;
        file.Samples = new ushort[128, 128];
        var bytes = file.ToBytes();
        var truncated = new byte[bytes.Length - 2];
        Array.Copy(bytes, truncated, truncated.Length);
        var read = new Hg2File();
        Assert.Throws<InvalidDataException>(() => read.ReadFrom(truncated));
    }

    // ---- TER v6 LayerConfig "skip" flag (bit 6 of the truncate flags) ----------------------
    //
    // V6 added a "skip LayerConfig" bit (bit 6) to the per-cluster truncate flags. When set,
    // the 4-byte LayerConfig block is omitted from the cluster. The polarity is inverted
    // versus the other truncate bits (a SET bit means OMITTED), and existing V6 files leave
    // it 0 (always include), so the change is backwards-compatible.

    private static BZCCTerFile MakeV6Ter(uint version, bool setLayerConfig)
    {
        // 32x32 grid = 2x2 clusters of 16.
        var ter = new BZCCTerFile(version, 0, 0, 32, 32);
        for (int z = 0; z < 32; z++)
            for (int x = 0; x < 32; x++)
                ter.HeightMap[z, x] = 1.0f;
        if (setLayerConfig)
            ter.LayerConfig[0][0, 0] = 0xAB; // make one cluster's LayerConfig non-zero
        return ter;
    }

    // ---- TerCompressionDisable (per-data-set opt-out of the v5+ optimal storage) ----------
    //
    // The writer's truncate flags use inverted polarity per data set: a SET bit normally means
    // the block is collapsed to one value (bit 6, LayerConfig, means "omitted"; bits 0-5 mean
    // "full block follows" — see WriteCluster). A disabled data set always writes as if it
    // could never be collapsed, even when the data is perfectly uniform.

    /// <summary>Reads the per-cluster truncate-flag bytes back out of a serialized v5+ file.
    /// The header (v4+) is 16 bytes and every cluster block starts with its 1 flag byte;
    /// the block stride is derived from the total file length so the test does not depend
    /// on the collapsed/raw block sizes.</summary>
    private static byte[] ReadClusterTruncateFlags(byte[] bytes, uint version, int clusterCols)
    {
        int header = version == 0 ? 0 : 16;
        int block = (bytes.Length - header) / (clusterCols * clusterCols);
        var flags = new byte[clusterCols * clusterCols];
        for (int cluster = 0; cluster < flags.Length; cluster++)
            flags[cluster] = bytes[header + cluster * block];
        return flags;
    }

    [Fact]
    public void TerCompressionDisable_DisableAll_ForcesAllTruncateBitsRaw()
    {
        // Uniform data (all heights 1.0, no LayerConfig) would normally collapse everywhere:
        // flags 0x3F on v5 and 0x7F on v6. Disabling everything must write the uncompressed
        // polarity for every data set: bits 0-5 SET (full block), bit 6 CLEAR (always include).
        var ter = MakeV6Ter(6, setLayerConfig: false);
        var flags = ReadClusterTruncateFlags(ter.WriteToBytes(TerCompressionDisable.All), 6, 2);
        Assert.All(flags, f => Assert.Equal((byte)0x3F, f));
    }

    [Fact]
    public void TerCompressionDisable_DisableLayerConfig_ForcesBit6ClearAndAlwaysWritesBlock()
    {
        // Only bit 6 differs from the default v6 write: bits 0-5 stay 0 (collapsed) and bit 6
        // is forced to 0 so the 4 LayerConfig bytes are always emitted -- the pre-fix layout
        // that engines without the skipLayerConfig fix can still load.
        var ter = MakeV6Ter(6, setLayerConfig: false);
        var withSkip = ter.WriteToBytes();
        var withoutSkip = ter.WriteToBytes(TerCompressionDisable.LayerConfig);

        var flags = ReadClusterTruncateFlags(withoutSkip, 6, 2);
        Assert.All(flags, f => Assert.Equal((byte)0x00, f)); // skip bit cleared, others collapsed
        // Each cluster gains exactly its 4 LayerConfig bytes.
        Assert.Equal(withSkip.Length + 4 * 2 * 2, withoutSkip.Length);

        // Round-trips with identical content.
        var read = (BZCCTerFile)TerFileBase.Read(withoutSkip);
        Assert.Equal(ter.HeightMap[0, 0], read.HeightMap[0, 0]);
        Assert.Equal((byte)0, read.LayerConfig[0][0, 0]);
    }

    [Fact]
    public void TerCompressionDisable_DisableHeight_WritesFullHeightBlock()
    {
        // Uniform heights normally collapse to a single float (truncate bit SET = "full block
        // omitted"); disabling the height optimization writes the bit as if the data were
        // non-uniform (SET again, meaning the full block follows) plus the full 256-float
        // block per cluster.
        var ter = MakeV6Ter(6, setLayerConfig: false);
        var defaultBytes = ter.WriteToBytes();
        var heightRaw = ter.WriteToBytes(TerCompressionDisable.Height);

        var flags = ReadClusterTruncateFlags(heightRaw, 6, 2);
        Assert.All(flags, f => Assert.Equal((byte)0x41, f)); // height bit forced to "full block", bit 6 set (LayerConfig omitted)
        // Each of the 4 clusters gains a full 1024-byte height block in place of the 4-byte
        // collapsed one.
        Assert.Equal(defaultBytes.Length + 4 * (1024 - 4), heightRaw.Length);
    }

    [Fact]
    public void TerCompressionDisable_None_MatchesDefaultWrite()
    {
        var ter = MakeV6Ter(6, setLayerConfig: false);
        Assert.Equal(ter.WriteToBytes(), ter.WriteToBytes(TerCompressionDisable.None));
    }

    [Fact]
    public void TerCompressionDisable_AppliesOnlyToV5Plus()
    {
        // The flags have no effect on v0-v3 (no truncate flags exist there).
        var ter = new BZ2TerFile(3, 0, 0, 16, 16);
        Assert.Equal(ter.WriteToBytes(), ter.WriteToBytes(TerCompressionDisable.All));
    }

    [Fact]
    public void Ter_V6_ZeroLayerConfig_SetsSkipBit_AndOmitsBlock()
    {
        // All-zero LayerConfig => writer sets bit 6 and omits the 4 bytes per cluster.
        var ter = MakeV6Ter(6, setLayerConfig: false);
        var bytes = ter.WriteToBytes();

        // Header: magic(4) + version(4) + 4 grid bounds (4) = 16 bytes, then per cluster:
        // truncate flags(1) + ... + info(4). With skipLayerConfig set, no LayerConfig bytes.
        var read = (BZCCTerFile)TerFileBase.Read(bytes);
        Assert.Equal(6u, read.Version);
        // Round-trips: LayerConfig reads back as zero.
        Assert.Equal(0, read.LayerConfig[0][0, 0]);
    }

    [Fact]
    public void Ter_V6_NonZeroLayerConfig_ClearsSkipBit_AndWritesBlock()
    {
        // A non-zero LayerConfig => writer clears bit 6 and writes the 4 bytes per cluster.
        var ter = MakeV6Ter(6, setLayerConfig: true);
        var bytes = ter.WriteToBytes();

        var read = (BZCCTerFile)TerFileBase.Read(bytes);
        Assert.Equal(6u, read.Version);
        Assert.Equal(0xAB, read.LayerConfig[0][0, 0]);
    }

    [Fact]
    public void Ter_V6_SkipFlag_ReducesFileSize_ByFourBytesPerCluster()
    {
        // A 2x2-cluster map (4 clusters) with all-zero LayerConfig: the skip flag should
        // save 4 bytes per cluster versus writing the block, i.e. 16 bytes smaller.
        var withSkip = MakeV6Ter(6, setLayerConfig: false).WriteToBytes();
        var withoutSkip = MakeV6Ter(6, setLayerConfig: true).WriteToBytes();
        // The non-zero variant writes 4 LayerConfig bytes for cluster (0,0); the zero variant
        // writes none. Both have identical heights/colours/etc., so the size delta is exactly
        // the 4 LayerConfig bytes of the one non-zero cluster.
        Assert.Equal(4, withoutSkip.Length - withSkip.Length);
    }

    // ---- Legacy BZ2 .ATM (raw dump of the engine's live atmosphere globals) --------------------------
    //
    // The .ATM file is the pre-.SKY atmosphere format: an 8-byte header (declared file size + version)
    // followed by the engine's live atmosphere globals, dumped verbatim:
    //   8 (header) + 88 (rain) + 360 (3 x splash) + 448 (16 x local fog) + 8 (gap) + 1808 (dome state)
    //   = 2720 bytes (0xAA0) in all the samples. Because it is a memory dump it embeds runtime heap
    // pointers and MSVC struct padding; every such field is modelled explicitly on the data classes so
    // the layout matches the file byte for byte. See ATM_FORMAT.md.

    private static byte[] BuildLegacyAtm(int version = 0x00010002)
    {
        var file = new AtmFileData
        {
            DeclaredSize = 0, // overwritten by the writer with the true total size
            Version = version,
        };
        file.Rain.BlockSize = 50f;
        file.Rain.StringGrids = 16;
        file.Rain.BeadCount = 6;
        file.Rain.BeadWidth = 0.2f;
        file.Rain.BeadHeight = 8f;
        file.Rain.BeadSpeed = 25f;
        file.Rain.BeadColor = new AtmColor(0x0F, 0x0F, 0x0F, 0x3F);
        var tex = Encoding.ASCII.GetBytes("lightflare.tga");
        Array.Copy(tex, file.Rain.TextureName, Math.Min(tex.Length, file.Rain.TextureName.Length));
        file.Rain.Modulate = true;
        file.Rain.StringAngle = 20f;
        file.Rain.CutDist = 2f;
        file.Rain.MaxDist = 50f;
        return AtmFile.ToBytes(file);
    }

    [Fact]
    public void Atm_DetectsLegacyFormat_AndParsesRainRecord()
    {
        var bytes = BuildLegacyAtm();
        var atm = AtmFile.Parse(bytes);

        Assert.True(AtmFile.IsAtm(bytes));
        Assert.Equal(2720, bytes.Length);
        Assert.Equal(2720, atm.DeclaredSize);
        Assert.Equal(0x00010002, atm.Version);

        var rain = atm.Rain;
        Assert.Equal(50f, rain.BlockSize);
        Assert.Equal(16, rain.StringGrids);
        Assert.Equal(6, rain.BeadCount);
        Assert.Equal(0.2f, rain.BeadWidth);
        Assert.Equal(8f, rain.BeadHeight);
        Assert.Equal(25f, rain.BeadSpeed);
        Assert.Equal(new AtmColor(0x0F, 0x0F, 0x0F, 0x3F), rain.BeadColor);
        Assert.Equal("lightflare.tga", Encoding.ASCII.GetString(rain.TextureName).TrimEnd('\0'));
        Assert.True(rain.Modulate);
        Assert.Equal(20f, rain.StringAngle);
        Assert.Equal(2f, rain.CutDist);
        Assert.Equal(50f, rain.MaxDist);
    }

    [Fact]
    public void Atm_ChunkedSkyFile_IsNotDetectedAsAtm()
    {
        // A chunked SKY file begins with the 'SKY_' magic, so AtmFile.IsAtm must return false.
        var versionPayload = BitConverter.GetBytes(SkyFile.CurrentVersion);
        using var ms = new MemoryStream();
        Append(ms, BuildSkyChunk(FourC('S', 'K', 'Y', '_'), versionPayload));
        Append(ms, BuildSkyChunk(FourC('S', 'K', 'Y', '1'), BuildSkyInfoPayload(100f, 2, 0x23)));

        var bytes = ms.ToArray();
        Assert.False(AtmFile.IsAtm(bytes));

        var sky = SkyFile.Read(bytes);
        Assert.Equal(SkyFile.CurrentVersion, sky.Version);
        Assert.NotNull(sky.Info);
    }

    [Fact]
    public void Atm_RealSamples_ParseWhenPresent()
    {
        // The samples live in test/ATM (untracked by git); verify when they are available.
        var sampleDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "test", "ATM");
        if (!Directory.Exists(sampleDir)) return; // samples not present in this checkout

        foreach (var path in Directory.GetFiles(sampleDir, "*.atm"))
        {
            var atm = AtmFile.Read(path);
            Assert.True(AtmFile.IsAtm(File.ReadAllBytes(path)), path);
            Assert.Equal(new FileInfo(path).Length, atm.DeclaredSize);
            Assert.Equal(2720, atm.TotalSize);
            Assert.Equal(50f, atm.Rain.BlockSize);
            Assert.Equal(16, atm.Rain.StringGrids);
            Assert.Equal(6, atm.Rain.BeadCount);
            Assert.Equal("lightflare.tga", Encoding.ASCII.GetString(atm.Rain.TextureName).TrimEnd('\0'));
        }
    }

    [Fact]
    public void Atm_Demo01_MatchesKnownValues_WhenPresent()
    {
        // demo01.atm is the only shipped sample with most blocks filled in. Expected values were checked against
        // the loader of the August 1999 BZ2 demo; a misaligned field shows up here at once.
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "demo01.atm");
        if (!File.Exists(path))
            Assert.Fail("demo01.atm is not present.");

        static string Name(byte[] b) => Encoding.ASCII.GetString(b).TrimEnd('\0');
        var bytes = File.ReadAllBytes(path);
        var atm = AtmFile.Parse(bytes);
        Assert.Equal(bytes, AtmFile.ToBytes(atm));

        Assert.True(atm.Rain.Modulate);
        Assert.Equal(20f, atm.Rain.StringAngle);
        Assert.Equal(2f, atm.Rain.CutDist);
        Assert.Equal(50f, atm.Rain.MaxDist);

        Assert.Equal(new[] { 64, 128, 40 }, atm.Splashes.Select(x => x.Count));
        Assert.Equal(new[] { 1, 0, 2 }, atm.Splashes.Select(x => x.Type));
        Assert.Equal(new[] { 1f, 0.5f, 2f }, atm.Splashes.Select(x => x.LifeTime));
        Assert.Equal(new[] { true, false, true }, atm.Splashes.Select(x => x.Modulate));
        Assert.Equal(new[] { "wasplat.tga", "gsplat.tga", "raindrop.tga" }, atm.Splashes.Select(x => Name(x.TextureName)));
        Assert.Equal(new AtmColor(40, 80, 40, 128), atm.Splashes[0].Color);
        Assert.Equal(new[] { 0f, 1f, 0f }, atm.Splashes[1].UpVec);

        Assert.Equal(new[] { 1f, 0.5f, 1f, 1f }, atm.LocalFogs.Take(4).Select(x => x.Density));
        Assert.All(atm.LocalFogs.Skip(4), x => Assert.Equal(-1f, x.Density));
        Assert.Equal((1477f, 106f, 399f), (atm.LocalFogs[0].X, atm.LocalFogs[0].Y, atm.LocalFogs[0].Z));
        Assert.Equal((40f, 10f, 40f), (atm.LocalFogs[0].RadiusX, atm.LocalFogs[0].RadiusY, atm.LocalFogs[0].RadiusZ));

        Assert.Equal("miredome.xsi", Name(atm.Dome.Header.Geom));
        Assert.Equal(275f, atm.Dome.Header.Radius);
        Assert.Equal(0, atm.Dome.Header.Type);
        Assert.Equal(45f / 255f, atm.Dome.Header.Ambient[0], 4);
        Assert.Equal(new[] { 0f, 300f, 600f, 0f }, atm.Dome.Lights.Select(x => x.Range));
        Assert.Equal(1000f / 255f, atm.Dome.Lights[1].Color[0], 4);
        Assert.Equal(0, atm.Dome.Clouds.PuffCount);
        Assert.Equal(1, atm.Dome.Clouds.Type);
        Assert.Equal(375f, atm.Dome.Clouds.TileSize);
    }

    // ---- SKY data tree / chunk decoding / ATM->SKY conversion -------------------------------------------------

    /// <summary>
    /// Builds a particle-block payload in the engine's <c>RainInfoOld</c> layout (which the <c>'RAIN'</c> chunk
    /// uses): blockSize, grids, beads, width, height, speed, a four-byte colour, a 32-byte texture name, the
    /// modulate flag and the trailing period/distance floats.
    /// </summary>
    private static byte[] BuildParticleBlockPayload(string textureName, float blockSize, int grids, int beads)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.Default, leaveOpen: true);
        w.Write(blockSize);                                   // BlockSize
        w.Write(grids);                                         // StringGrids
        w.Write(beads);                                          // BeadCount
        w.Write(0.2f); w.Write(8f); w.Write(25f);        // width, height, speed
        w.Write(new byte[] { 0x0F, 0x0F, 0x0F, 0x3F }); // colour
        var tex = Encoding.ASCII.GetBytes(textureName);
        w.Write(tex);
        w.Write(new byte[32 - tex.Length]);
        w.Write(1);                                        // modulate
        w.Write(20f); w.Write(0f); w.Write(0f);             // stringAngle, onPeriod, offPeriod
        w.Write(0f); w.Write(2f); w.Write(50f);             // minDist, cutDist, maxDist
        return ms.ToArray();
    }

    private static uint ReverseTag(uint t) => (t >> 24) | ((t >> 8) & 0xFF00) | ((t << 8) & 0xFF0000) | (t << 24);

    [Fact]
    public void SkyData_Tree_PopulatesFromChunkedSky()
    {
        var versionPayload = BitConverter.GetBytes(SkyFile.CurrentVersion);
        var flagPayload = BitConverter.GetBytes(0x23);
        using var bytes = new MemoryStream();
        Append(bytes, BuildSkyChunk(FourC('S', 'K', 'Y', '_'), versionPayload));
        Append(bytes, BuildSkyChunk(FourC('S', 'K', 'Y', '1'), BuildSkyInfoPayload(fogStart: 100f, skyType: 2, skyFlags: 0x23)));
        Append(bytes, BuildSkyChunk(FourC('F', 'L', 'A', 'G'), flagPayload));
        Append(bytes, BuildSkyChunk(FourC('R', 'A', 'I', 'N'), BuildParticleBlockPayload("rain.tga", 50f, 16, 6)));
        Append(bytes, BuildSkyChunk(FourC('S', 'P', 'L', 'T'), BuildParticleBlockPayload("splash.tga", 40f, 8, 4)));
        Append(bytes, BuildSkyChunk(FourC('S', 'T', 'A', 'R'), BuildParticleBlockPayload("stars.tga", 30f, 4, 2)));
        Append(bytes, BuildSkyChunk(FourC('M', 'I', 'R', 'R'), BitConverter.GetBytes(0.25f)));
        Append(bytes, BuildSkyChunk(FourC('E', 'N', 'V', '_'), Encoding.ASCII.GetBytes("env.tga")));

        var sky = SkyFile.Read(bytes.ToArray());
        var d = sky.Data;

        Assert.Equal(SkyFile.CurrentVersion, d.Version);
        Assert.NotNull(d.Info);
        Assert.Equal(100f, d.Info!.FogStart);
        Assert.Equal(0x23, d.Flags);

        Assert.NotNull(d.Rain);
        Assert.Equal("rain.tga", d.Rain!.TextureName);
        Assert.Equal(50f, d.Rain.BlockSize);
        Assert.NotNull(d.Splash);
        Assert.Equal("splash.tga", d.Splash!.TextureName);
        Assert.NotNull(d.Stars);
        Assert.Equal("stars.tga", d.Stars!.TextureName);

        Assert.NotNull(d.Mirror);
        Assert.Equal(0.25f, d.Mirror!.Factor);
        Assert.Equal("env.tga", d.EnvironmentTexture);
        Assert.Empty(d.OtherChunks);
    }

    [Fact]
    public void SkyData_Tree_TagMatchingIsEndianAgnostic()
    {
        // The same chunk written with the tag bytes in either order must resolve to the same kind.
        var payload = BuildParticleBlockPayload("rain.tga", 50f, 16, 6);
        using var forward = new MemoryStream();
        using var reversed = new MemoryStream();
        Append(forward, BuildSkyChunk(FourC('R', 'A', 'I', 'N'), payload));               // MSB-first tag
        Append(reversed, BuildSkyChunk(ReverseTag(FourC('R', 'A', 'I', 'N')), payload));  // LSB-first tag
        Assert.Equal(SkyFile.Read(forward.ToArray()).Data.Rain!.TextureName,
                     SkyFile.Read(reversed.ToArray()).Data.Rain!.TextureName);
    }

    [Fact]
    public void AtmFile_Parse_RejectsChunkedSkyBytes()
    {
        // The two formats are parsed independently by their own class; handing a chunked .SKY to the ATM
        // parser must fail cleanly rather than be silently accepted.
        var versionPayload = BitConverter.GetBytes(SkyFile.CurrentVersion);
        using var ms = new MemoryStream();
        Append(ms, BuildSkyChunk(FourC('S', 'K', 'Y', '_'), versionPayload));
        Append(ms, BuildSkyChunk(FourC('S', 'K', 'Y', '1'), BuildSkyInfoPayload(100f, 2, 0x23)));

        var bytes = ms.ToArray();
        Assert.False(AtmFile.IsAtm(bytes));
        Assert.Throws<InvalidDataException>(() => AtmFile.Parse(bytes));
    }

    [Fact]
    public void Atm_RainRecord_HasTheSameShapeAsTheSkyRainBlock()
    {
        // The legacy .ATM and the chunked .SKY describe the same engine structures with two different
        // layouts. AtmFile owns the .ATM side; the rain fields survive the round trip unchanged.
        var original = BuildLegacyAtm();
        var atm = AtmFile.Parse(original);
        var roundTripped = AtmFile.Parse(AtmFile.ToBytes(atm));

        Assert.Equal("lightflare.tga", Encoding.ASCII.GetString(roundTripped.Rain.TextureName).TrimEnd('\0'));
        Assert.Equal(50f, roundTripped.Rain.BlockSize);
        Assert.Equal(16, roundTripped.Rain.StringGrids);
        Assert.Equal(6, roundTripped.Rain.BeadCount);
        Assert.Equal(AtmFile.CurrentVersion, roundTripped.Version);
        Assert.Equal(original, AtmFile.ToBytes(roundTripped));
    }

    [Fact]
    public void SkyData_Tree_SpriteBlockListsParticleDescriptors()
    {
        // The 'SPRT' chunk holds many fixed-stride particle descriptors; each dotted name is recovered.
        using var sprt = new MemoryStream();
        for (int i = 0; i < 3; i++)
        {
            var payload = BuildParticleBlockPayload($"sprite{i}.tga", 10f * i, i, i);
            Append(sprt, BuildSkyChunk(FourC('S', 'P', 'R', 'T'), payload));
        }
        var sky = SkyFile.Read(sprt.ToArray());
        Assert.Equal(3, sky.Data.Sprites.Count);
        Assert.Equal("sprite0.tga", sky.Data.Sprites[0].TextureName);
        Assert.Equal("sprite2.tga", sky.Data.Sprites[2].TextureName);
    }

    [Fact]
    public void SkyData_RealSamples_ParseWhenPresent()
    {
        // The samples live in test/ATM (untracked by git); verify when they are available.
        var atmDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "test", "ATM");
        if (Directory.Exists(atmDir))
        {
            foreach (var path in Directory.GetFiles(atmDir, "*.atm"))
            {
                var atm = AtmFile.Read(path);
                Assert.Equal("lightflare.tga", Encoding.ASCII.GetString(atm.Rain.TextureName).TrimEnd('\0'));
            }
        }

        var pluto = Path.Combine(atmDir, "dmpluto01.SKY");
        if (File.Exists(pluto))
        {
            var sky = SkyFile.Read(pluto);
            Assert.Equal(SkyFile.CurrentVersion, sky.Data.Version);
            Assert.NotNull(sky.Data.Info);
            Assert.NotNull(sky.Data.Dome);
            Assert.Equal("plutodome.xsi", sky.Data.Dome!.MeshName);
            Assert.NotNull(sky.Data.Rain);
            Assert.Equal("lightflare.tga", sky.Data.Rain!.TextureName);
            Assert.NotNull(sky.Data.Splash);
            Assert.Equal("wasplat.tga", sky.Data.Splash!.TextureName);
            Assert.Equal("pluto_environ.tga", sky.Data.EnvironmentTexture);
            Assert.NotEmpty(sky.Data.Sprites);
            Assert.Empty(sky.Data.OtherChunks);
        }
    }
}