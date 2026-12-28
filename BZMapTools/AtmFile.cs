using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Bz2AtmFile;

/// <summary>The engine's <c>Color</c>: four bytes in BGRA order (b, g, r, a), matching <c>D3DCOLOR</c>.</summary>
public readonly struct AtmColor
{
    /// <summary>The four raw bytes (b, g, r, a).</summary>
    public readonly byte B, G, R, A;
    public AtmColor(byte b, byte g, byte r, byte a) { B = b; G = g; R = r; A = a; }
    public override string ToString() => $"({B}, {G}, {R}, {A})";
}

/// <summary>
/// The legacy BZ2 <c>.ATM</c> atmosphere file: a raw dump of the engine's live atmosphere globals
/// (2720 bytes / 0xAA0 in the samples, version 0x00010002). The layout is
/// <c>8 (header) + 88 (rain) + 360 (3 x splash) + 448 (16 x local fog) + 8 (gap) + 1808 (dome state)</c>.
/// </summary>
/// <remarks>
/// The file is a memory dump, so it embeds runtime heap pointers and MSVC struct padding; every padding,
/// reserved and pointer field is modelled explicitly below so the in-memory layout matches the file byte for byte.
/// See <c>SKY_FORMAT.md</c>.
/// </remarks>
public sealed class AtmFileData
{
    /// <summary>The declared file size (int32 at offset 0; equals the file length in the samples).</summary>
    public int DeclaredSize { get; set; }
    /// <summary>The format version (int32 at offset 4; 0x00010002 in the samples).</summary>
    public int Version { get; set; }

    /// <summary>The engine's rain block (88 bytes).</summary>
    public AtmRainInfo Rain { get; set; } = new();
    /// <summary>The three splash blocks: water splats, ground splats and windshield drops (3 x 120 bytes).</summary>
    public IList<AtmSplashInfo> Splashes { get; } = new List<AtmSplashInfo> { new(), new(), new() };
    /// <summary>The sixteen ellipsoid local-fog volumes (16 x 28 bytes).</summary>
    public IList<AtmLocalFog> LocalFogs { get; } = Enumerable.Range(0, 16).Select(_ => new AtmLocalFog()).ToList();
    /// <summary>
    /// The 8-byte gap between <c>LocalFog[16]</c> and <c>DomeState</c> (file offsets 0x388..0x38F). The engine's
    /// save function advances 0x1C8 instead of 0x1C0 past the fog array and the buffer was never zeroed, so these
    /// bytes are uninitialised heap residue in some files (e.g. <c>"e_select"</c>); they are preserved verbatim.
    /// </summary>
    public byte[] Gap { get; set; } = new byte[8];
    /// <summary>The dome/cloud state block (1808 bytes): dome header + 4 dome lights + cloud state.</summary>
    public AtmDomeState Dome { get; set; } = new();

    /// <summary>Total size of the container in bytes (header + all blocks).</summary>
    public int TotalSize => 8 + AtmRainInfo.Size + AtmSplashInfo.Size * Splashes.Count + AtmLocalFog.Size * LocalFogs.Count + Gap.Length + AtmDomeState.Size;
}
/// <summary>The engine's rain block (88 bytes; the <c>RainInfoOld</c> struct in the engine source).</summary>
public sealed class AtmRainInfo
{
    /// <summary>The on-disk size of this block, in bytes.</summary>
    public const int Size = 88;

    /// <summary>Width of a rain block in metres (default 50).</summary>
    public float BlockSize { get; set; }
    /// <summary>N x N drop strings per block; the engine clamps to &lt;= 16.</summary>
    public int StringGrids { get; set; }
    /// <summary>Beads per string; the engine clamps to &lt;= 16.</summary>
    public int BeadCount { get; set; }
    /// <summary>Drop quad width (default 0.2).</summary>
    public float BeadWidth { get; set; }
    /// <summary>Drop quad height (default 8).</summary>
    public float BeadHeight { get; set; }
    /// <summary>Bead fall speed in m/s (default 25).</summary>
    public float BeadSpeed { get; set; }
    /// <summary>The bead colour (BGRA; default (15, 15, 15, 63)).</summary>
    public AtmColor BeadColor { get; set; }
    /// <summary>The bead texture name (NUL-terminated, fixed 32 bytes on disk; default "lightflare.tga").</summary>
    public byte[] TextureName { get; set; } = new byte[32];
    /// <summary>Blend mode: 0 =&gt; alpha blend (srcalpha/invsrcalpha), nonzero =&gt; additive (one/one). The engine's
    /// console prints "MODULATE" for nonzero, but the framebuffer is not multiplied.</summary>
    public bool Modulate { get; set; }
    /// <summary>MSVC struct padding (3 bytes) between the 1-byte <see cref="Modulate"/> flag and the next float.</summary>
    public byte[] Pad1 { get; set; } = new byte[3];
    /// <summary>Tilt angle from straight down, in degrees.</summary>
    public float StringAngle { get; set; }
    /// <summary>Legacy on-period; dead in the demo engine (rain timing moved to the TRN [Rain] section).</summary>
    public float OnPeriod { get; set; }
    /// <summary>Legacy off-period; dead in the demo engine.</summary>
    public float OffPeriod { get; set; }
    /// <summary>Minimum draw distance.</summary>
    public float MinDist { get; set; }
    /// <summary>Cut distance (default 2). No effect in the demo engine: only the console sets and prints it.</summary>
    public float CutDist { get; set; }
    /// <summary>Maximum draw distance. The demo engine ignores the stored value and sets it to
    /// <see cref="BlockSize"/> after every load.</summary>
    public float MaxDist { get; set; }
}

/// <summary>The engine's splash block (120 bytes; one of three in the ATM container).</summary>
public sealed class AtmSplashInfo
{
    /// <summary>The on-disk size of one block, in bytes.</summary>
    public const int Size = 120;

    /// <summary>Particle slots (at most 128; the loader does not check). The engine uses floor(sqrt(count))^2 of them.</summary>
    public int Count { get; set; }
    /// <summary>The splash colour (BGRA).</summary>
    public AtmColor Color { get; set; }
    /// <summary>Width at spawn.</summary>
    public float StartWidth { get; set; }
    /// <summary>Width at end of life.</summary>
    public float EndWidth { get; set; }
    /// <summary>Height at spawn.</summary>
    public float StartHeight { get; set; }
    /// <summary>Height at end of life.</summary>
    public float EndHeight { get; set; }
    /// <summary>Three unused int32s (zeroed by the engine constructor; zero in all samples).</summary>
    public int[] Unused0 { get; set; } = new int[3];
    /// <summary>The splash texture name (NUL-terminated, fixed 32 bytes on disk).</summary>
    public byte[] TextureName { get; set; } = new byte[32];
    /// <summary>Blend mode: 0 =&gt; alpha blend (srcalpha/invsrcalpha), nonzero =&gt; additive (srcalpha/one).</summary>
    public bool Modulate { get; set; }
    /// <summary>MSVC struct padding (3 bytes) after <see cref="Modulate"/>.</summary>
    public byte[] Pad1 { get; set; } = new byte[3];
    /// <summary>Base lifetime in seconds; each particle lives a random time from this up to twice this.</summary>
    public float LifeTime { get; set; }
    /// <summary>Runtime scratch: horizontal billboard axis of the ground splashes, (camFront.z, 0, -camFront.x),
    /// rewritten every frame.</summary>
    public float[] RightVec { get; set; } = new float[3];
    /// <summary>Runtime scratch: set to (0, 1, 0) for the ground splashes every frame, never read.</summary>
    public float[] UpVec { get; set; } = new float[3];
    /// <summary>Unknown flag. Only the engine constructor writes it (1, 0, 1 for water, ground, windshield) and
    /// nothing reads it; it is not an enable switch (the ground splash is drawn with 0 here).</summary>
    public bool Enabled { get; set; }
    /// <summary>MSVC struct padding (3 bytes) after <see cref="Enabled"/>.</summary>
    public byte[] Pad2 { get; set; } = new byte[3];
    /// <summary>Minimum view depth (default 1); not used by the windshield type.</summary>
    public float MinDist { get; set; }
    /// <summary>Maximum view depth (default 100); not used by the windshield type.</summary>
    public float MaxDist { get; set; }
    /// <summary>Splash type: 0 = ground billboard, 1 = water horizontal quad, 2 = windshield screen-space drop.</summary>
    public int Type { get; set; }
    /// <summary>Runtime heap pointer to the particle pool; the engine rebuilds it on load.</summary>
    public uint ParticlesPtr { get; set; }
}

/// <summary>One ellipsoid local-fog volume (28 bytes; 16 of them in the ATM container).</summary>
public sealed class AtmLocalFog
{
    /// <summary>The on-disk size of one volume, in bytes.</summary>
    public const int Size = 28;

    /// <summary>World centre X.</summary>
    public float X { get; set; }
    /// <summary>World centre Y.</summary>
    public float Y { get; set; }
    /// <summary>World centre Z.</summary>
    public float Z { get; set; }
    /// <summary>Horizontal semi-axis; the renderer uses it for both X and Z.</summary>
    public float RadiusX { get; set; }
    /// <summary>Semi-axis Y (height).</summary>
    public float RadiusY { get; set; }
    /// <summary>Intended semi-axis Z; ignored by the renderer.</summary>
    public float RadiusZ { get; set; }
    /// <summary>Fog density; a negative value (the engine's -1 sentinel) marks the slot unused, and only values
    /// above 0 are drawn.</summary>
    public float Density { get; set; }
}
/// <summary>
/// The dome/cloud state block (1808 bytes): an 80-byte dome header, four 324-byte dome lights and a
/// 432-byte cloud state (16-byte header + 8 x 52-byte puff-geometry descriptors).
/// </summary>
public sealed class AtmDomeState
{
    /// <summary>The on-disk size of the whole block, in bytes.</summary>
    public const int Size = 1808;

    /// <summary>The dome header (80 bytes).</summary>
    public AtmDomeHeader Header { get; set; } = new();
    /// <summary>The four dome lights (4 x 324 bytes).</summary>
    public IList<AtmDomeLight> Lights { get; } = Enumerable.Range(0, 4).Select(_ => new AtmDomeLight()).ToList();
    /// <summary>The cloud state (432 bytes).</summary>
    public AtmCloudState Clouds { get; set; } = new();
}

/// <summary>The dome header (80 bytes; TRN <c>[Dome]</c> section).</summary>
public sealed class AtmDomeHeader
{
    /// <summary>The on-disk size of the header, in bytes.</summary>
    public const int Size = 80;

    /// <summary>Runtime pointer to the dome geometry instance. The engine rebuilds it on load only when
    /// <see cref="Radius"/> &gt; 0 and the mesh is found, otherwise it uses the stored value: write 0.</summary>
    public uint GeomInstancePtr { get; set; }
    /// <summary>Runtime UV scroll accumulator (U).</summary>
    public float UOffset { get; set; }
    /// <summary>Runtime UV scroll accumulator (V).</summary>
    public float VOffset { get; set; }
    /// <summary>Dome radius (0 disables the dome mesh; TRN <c>DomeRadius</c>).</summary>
    public float Radius { get; set; }
    /// <summary>The dome mesh filename (NUL-terminated, fixed 32 bytes on disk; TRN <c>DomeGeom</c>).</summary>
    public byte[] Geom { get; set; } = new byte[32];
    /// <summary>0 = dome Y is camera Y + height; nonzero = absolute world Y (TRN <c>DomeType</c>).</summary>
    public int Type { get; set; }
    /// <summary>Dome height/offset (TRN <c>DomeHeight</c>).</summary>
    public float Height { get; set; }
    /// <summary>U scroll speed (TRN <c>DomeUVSpeed.x</c>).</summary>
    public float UvSpeedX { get; set; }
    /// <summary>V scroll speed (TRN <c>DomeUVSpeed.y</c>).</summary>
    public float UvSpeedY { get; set; }
    /// <summary>Unused Z scroll speed (TRN <c>DomeUVSpeed.z</c>).</summary>
    public float UvSpeedZ { get; set; }
    /// <summary>Normalised ambient RGB (3 floats; TRN <c>DomeAmbient</c>).</summary>
    public float[] Ambient { get; set; } = new float[3];
}

/// <summary>One dome light (324 bytes). The engine creates the light objects from <c>domelight0.odf</c>..
/// <c>domelight3.odf</c> (<c>[LightClass]</c> placeholders) and takes the values from this block.</summary>
public sealed class AtmDomeLight
{
    /// <summary>The on-disk size of one light, in bytes.</summary>
    public const int Size = 324;

    /// <summary>Runtime pointer to the engine <c>Light</c> object; always overwritten on load.</summary>
    public uint LightPtr { get; set; }
    /// <summary>Unused int32 (zero in all samples).</summary>
    public int Unused04 { get; set; }
    /// <summary>Azimuth, in radians.</summary>
    public float Azimuth { get; set; }
    /// <summary>Elevation, in radians.</summary>
    public float Elevation { get; set; }
    /// <summary>Distance from the dome centre.</summary>
    public float Distance { get; set; }
    /// <summary>Light range (&lt;= 0 skips the light).</summary>
    public float Range { get; set; }
    /// <summary>Linear light attenuation (<c>D3DLIGHT2.dvAttenuation1</c>, the ODF's <c>attenuateLinear</c>).</summary>
    public float Attenuation { get; set; }
    /// <summary>Normalised RGBA colour (components may exceed 1.0).</summary>
    public float[] Color { get; set; } = new float[4];
    /// <summary>Unused tail (280 bytes; unreferenced by the engine, zero in all samples).</summary>
    public byte[] UnusedTail { get; set; } = new byte[280];
}

/// <summary>The cloud state: a 16-byte header plus eight 52-byte puff-geometry descriptors. Its TRN keys live in
/// <c>[Dome]</c>; the TRN <c>[Clouds]</c> section feeds a separate textured-cloud system that is not in the ATM.</summary>
public sealed class AtmCloudState
{
    /// <summary>Number of loaded puff geometries (0..8).</summary>
    public int LoadedGeomCount { get; set; }
    /// <summary>Active cloud puff instances (0..32; the instance array itself is not stored in the ATM).</summary>
    public int PuffCount { get; set; }
    /// <summary>0 = puff height is relative to the camera Y, nonzero = absolute world Y.</summary>
    public int Type { get; set; }
    /// <summary>Default tile size (100.0).</summary>
    public float TileSize { get; set; }
    /// <summary>The eight puff-geometry descriptors (8 x 52 bytes).</summary>
    public IList<AtmCloudPuffGeom> Puffs { get; } = Enumerable.Range(0, 8).Select(_ => new AtmCloudPuffGeom()).ToList();
}

/// <summary>One cloud puff-geometry descriptor (52 bytes; TRN <c>Scale%d</c>/<c>Fade%d</c>/<c>UVSpeed%d</c>/<c>Height%d</c>).</summary>
public sealed class AtmCloudPuffGeom
{
    /// <summary>The on-disk size of one descriptor, in bytes.</summary>
    public const int Size = 52;

    /// <summary>Puff scale (default (1, 1, 1)).</summary>
    public float[] Scale { get; set; } = new float[3];
    /// <summary>Puff fade (default (0.25, 0.75, 1)).</summary>
    public float[] Fade { get; set; } = new float[3];
    /// <summary>UV scroll speed (default (0.25, 0.125, 0)).</summary>
    public float[] UvSpeed { get; set; } = new float[3];
    /// <summary>Runtime UV scroll accumulator.</summary>
    public float[] UvOffset { get; set; } = new float[2];
    /// <summary>Puff height (default 100).</summary>
    public float Height { get; set; }
    /// <summary>Runtime pointer to the geometry instance (TRN <c>Geom%d</c>); never rebuilt on load, so a file with
    /// puffs makes the engine use a stale pointer. Write 0 and keep the puff count at 0.</summary>
    public uint GeomInstancePtr { get; set; }
}
/// <summary>
/// Reads and writes the legacy Battlezone II <c>.ATM</c> atmosphere file — a raw dump of the engine's live
/// atmosphere globals (rain, splash, local fog, dome lights and clouds), not the chunked <c>.SKY</c>.
/// </summary>
/// <remarks>
/// The samples are all exactly 2720 bytes with version 0x00010002:
/// <c>8 (header) + 88 (rain) + 360 (3 x splash) + 448 (16 x local fog) + 8 (gap) + 1808 (dome state)</c>.
/// Because the file is a memory dump it embeds runtime heap pointers and MSVC struct padding; every such
/// field is modelled explicitly on the data classes so the layout matches the file byte for byte.
/// </remarks>
public static class AtmFile
{
    /// <summary>The format version the engine loader accepts (the samples all carry it).</summary>
    public const int CurrentVersion = 0x00010002;

    /// <summary>
    /// Detects the legacy ATM format. An <c>.ATM</c> is a raw memory dump whose first int32 is the declared
    /// file size and whose second int32 is a format version (the samples carry <c>0x00010002</c>) — never the
    /// chunked format's <c>'SKY_' = 0x5F594B53</c> magic. The decisive check is that the declared size (offset 0)
    /// is large enough to hold the full fixed layout and matches the source length, which a chunked <c>.SKY</c>
    /// file (whose offset 0 is a small chunk-type FourCC such as <c>'SKY_'</c> or <c>'RAIN'</c>) never satisfies.
    /// </summary>
    public static bool IsAtm(byte[] data)
    {
        if (data is null || data.Length < 8) return false;
        int declared = BitConverter.ToInt32(data, 0);
        if (declared < MinimumSize) return false;             // too small to be an atmosphere dump
        uint magic = BitConverter.ToUInt32(data, 4);
        if (magic == 0x5F594B53) return false;               // chunked 'SKY_' magic
        return declared == data.Length;                       // declared size matches the source length
    }

    /// <summary>The smallest byte length a valid legacy <c>.ATM</c> can have (header + rain + 3 splash + 16 fog + gap + dome).</summary>
    public const int MinimumSize = 8 + 88 + 3 * 120 + 16 * 28 + 8 + 1808;

    /// <summary>Reads an <c>.ATM</c> file from disk.</summary>
    public static AtmFileData Read(string path) => Parse(File.ReadAllBytes(path));

    /// <summary>Reads an <c>.ATM</c> file from a byte array.</summary>
    public static AtmFileData Read(byte[] data) => Parse(data);

    /// <summary>Parses the raw ATM bytes into a structure-first view. The header is validated
    /// (<see cref="AtmFileData.DeclaredSize"/> / <see cref="AtmFileData.Version"/>); a trailing/missing
    /// tail is tolerated where the layout allows.</summary>
    public static AtmFileData Parse(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (!IsAtm(data)) throw new InvalidDataException("Not a legacy BZ2 .ATM file.");

        var file = new AtmFileData
        {
            DeclaredSize = BitConverter.ToInt32(data, 0),
            Version = BitConverter.ToInt32(data, 4),
        };

        int pos = 8;
        file.Rain = ReadRainInfo(data, ref pos);
        for (int i = 0; i < file.Splashes.Count; i++) file.Splashes[i] = ReadSplashInfo(data, ref pos);
        for (int i = 0; i < file.LocalFogs.Count; i++) file.LocalFogs[i] = ReadLocalFog(data, ref pos);
        file.Gap = ReadBytes(data, ref pos, file.Gap.Length);
        file.Dome = ReadDomeState(data, ref pos);

        return file;
    }

    /// <summary>Serialises the file back to bytes (the declared size is recomputed from the layout).</summary>
    public static byte[] ToBytes(AtmFileData file)
    {
        if (file is null) throw new ArgumentNullException(nameof(file));
        using var ms = new MemoryStream(file.TotalSize);
        Write(ms, file);
        return ms.ToArray();
    }

    /// <summary>Writes the file to a stream (the stream is left open for the caller).</summary>
    public static void Write(Stream stream, AtmFileData file)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));
        if (file is null) throw new ArgumentNullException(nameof(file));
        using var w = new BinaryWriter(stream, Encoding.Default, leaveOpen: true);

        w.Write(file.TotalSize);             // declared size (offset 0)
        w.Write(file.Version);               // format version (offset 4)
        WriteRainInfo(w, file.Rain);
        foreach (var splash in file.Splashes) WriteSplashInfo(w, splash);
        foreach (var fog in file.LocalFogs) WriteLocalFog(w, fog);
        w.Write(file.Gap ?? Array.Empty<byte>());
        WriteDomeState(w, file.Dome);
    }
    private static AtmRainInfo ReadRainInfo(byte[] data, ref int pos)
    {
        var r = new AtmRainInfo();
        r.BlockSize = ReadSingle(data, ref pos);
        r.StringGrids = ReadInt32(data, ref pos);
        r.BeadCount = ReadInt32(data, ref pos);
        r.BeadWidth = ReadSingle(data, ref pos);
        r.BeadHeight = ReadSingle(data, ref pos);
        r.BeadSpeed = ReadSingle(data, ref pos);
        r.BeadColor = ReadColor(data, ref pos);
        r.TextureName = ReadBytes(data, ref pos, 32);
        r.Modulate = ReadBoolean(data, ref pos);
        r.Pad1 = ReadBytes(data, ref pos, 3);
        r.StringAngle = ReadSingle(data, ref pos);
        r.OnPeriod = ReadSingle(data, ref pos);
        r.OffPeriod = ReadSingle(data, ref pos);
        r.MinDist = ReadSingle(data, ref pos);
        r.CutDist = ReadSingle(data, ref pos);
        r.MaxDist = ReadSingle(data, ref pos);
        return r;
    }

    private static void WriteRainInfo(BinaryWriter w, AtmRainInfo r)
    {
        w.Write(r.BlockSize);
        w.Write(r.StringGrids);
        w.Write(r.BeadCount);
        w.Write(r.BeadWidth);
        w.Write(r.BeadHeight);
        w.Write(r.BeadSpeed);
        WriteColor(w, r.BeadColor);
        w.Write(r.TextureName ?? Array.Empty<byte>());
        w.Write(r.Modulate);
        w.Write(r.Pad1 ?? new byte[3]);
        w.Write(r.StringAngle);
        w.Write(r.OnPeriod);
        w.Write(r.OffPeriod);
        w.Write(r.MinDist);
        w.Write(r.CutDist);
        w.Write(r.MaxDist);
    }

    private static AtmSplashInfo ReadSplashInfo(byte[] data, ref int pos)
    {
        var s = new AtmSplashInfo();
        s.Count = ReadInt32(data, ref pos);
        s.Color = ReadColor(data, ref pos);
        s.StartWidth = ReadSingle(data, ref pos);
        s.EndWidth = ReadSingle(data, ref pos);
        s.StartHeight = ReadSingle(data, ref pos);
        s.EndHeight = ReadSingle(data, ref pos);
        s.Unused0 = ReadInt32Array(data, ref pos, 3);
        s.TextureName = ReadBytes(data, ref pos, 32);
        s.Modulate = ReadBoolean(data, ref pos);
        s.Pad1 = ReadBytes(data, ref pos, 3);
        s.LifeTime = ReadSingle(data, ref pos);
        s.RightVec = ReadSingleArray(data, ref pos, 3);
        s.UpVec = ReadSingleArray(data, ref pos, 3);
        s.Enabled = ReadBoolean(data, ref pos);
        s.Pad2 = ReadBytes(data, ref pos, 3);
        s.MinDist = ReadSingle(data, ref pos);
        s.MaxDist = ReadSingle(data, ref pos);
        s.Type = ReadInt32(data, ref pos);
        s.ParticlesPtr = ReadUInt32(data, ref pos);
        return s;
    }

    private static void WriteSplashInfo(BinaryWriter w, AtmSplashInfo s)
    {
        w.Write(s.Count);
        WriteColor(w, s.Color);
        w.Write(s.StartWidth);
        w.Write(s.EndWidth);
        w.Write(s.StartHeight);
        w.Write(s.EndHeight);
        WriteInt32s(w, s.Unused0 ?? new int[3]);
        w.Write(s.TextureName ?? Array.Empty<byte>());
        w.Write(s.Modulate);
        w.Write(s.Pad1 ?? new byte[3]);
        w.Write(s.LifeTime);
        WriteSingles(w, s.RightVec ?? new float[3]);
        WriteSingles(w, s.UpVec ?? new float[3]);
        w.Write(s.Enabled);
        w.Write(s.Pad2 ?? new byte[3]);
        w.Write(s.MinDist);
        w.Write(s.MaxDist);
        w.Write(s.Type);
        w.Write(s.ParticlesPtr);
    }
    private static AtmLocalFog ReadLocalFog(byte[] data, ref int pos)
    {
        var f = new AtmLocalFog();
        f.X = ReadSingle(data, ref pos);
        f.Y = ReadSingle(data, ref pos);
        f.Z = ReadSingle(data, ref pos);
        f.RadiusX = ReadSingle(data, ref pos);
        f.RadiusY = ReadSingle(data, ref pos);
        f.RadiusZ = ReadSingle(data, ref pos);
        f.Density = ReadSingle(data, ref pos);
        return f;
    }

    private static void WriteLocalFog(BinaryWriter w, AtmLocalFog f)
    {
        w.Write(f.X);
        w.Write(f.Y);
        w.Write(f.Z);
        w.Write(f.RadiusX);
        w.Write(f.RadiusY);
        w.Write(f.RadiusZ);
        w.Write(f.Density);
    }

    private static AtmDomeState ReadDomeState(byte[] data, ref int pos)
    {
        var state = new AtmDomeState();
        var h = state.Header;
        h.GeomInstancePtr = ReadUInt32(data, ref pos);
        h.UOffset = ReadSingle(data, ref pos);
        h.VOffset = ReadSingle(data, ref pos);
        h.Radius = ReadSingle(data, ref pos);
        h.Geom = ReadBytes(data, ref pos, 32);
        h.Type = ReadInt32(data, ref pos);
        h.Height = ReadSingle(data, ref pos);
        h.UvSpeedX = ReadSingle(data, ref pos);
        h.UvSpeedY = ReadSingle(data, ref pos);
        h.UvSpeedZ = ReadSingle(data, ref pos);
        h.Ambient = ReadSingleArray(data, ref pos, 3);

        foreach (var light in state.Lights)
        {
            light.LightPtr = ReadUInt32(data, ref pos);
            light.Unused04 = ReadInt32(data, ref pos);
            light.Azimuth = ReadSingle(data, ref pos);
            light.Elevation = ReadSingle(data, ref pos);
            light.Distance = ReadSingle(data, ref pos);
            light.Range = ReadSingle(data, ref pos);
            light.Attenuation = ReadSingle(data, ref pos);
            light.Color = ReadSingleArray(data, ref pos, 4);
            light.UnusedTail = ReadBytes(data, ref pos, 280);
        }

        var clouds = state.Clouds;
        clouds.LoadedGeomCount = ReadInt32(data, ref pos);
        clouds.PuffCount = ReadInt32(data, ref pos);
        clouds.Type = ReadInt32(data, ref pos);
        clouds.TileSize = ReadSingle(data, ref pos);
        foreach (var puff in clouds.Puffs)
        {
            puff.Scale = ReadSingleArray(data, ref pos, 3);
            puff.Fade = ReadSingleArray(data, ref pos, 3);
            puff.UvSpeed = ReadSingleArray(data, ref pos, 3);
            puff.UvOffset = ReadSingleArray(data, ref pos, 2);
            puff.Height = ReadSingle(data, ref pos);
            puff.GeomInstancePtr = ReadUInt32(data, ref pos);
        }

        return state;
    }

    private static void WriteDomeState(BinaryWriter w, AtmDomeState state)
    {
        var h = state.Header;
        w.Write(h.GeomInstancePtr);
        w.Write(h.UOffset);
        w.Write(h.VOffset);
        w.Write(h.Radius);
        w.Write(h.Geom ?? Array.Empty<byte>());
        w.Write(h.Type);
        w.Write(h.Height);
        w.Write(h.UvSpeedX);
        w.Write(h.UvSpeedY);
        w.Write(h.UvSpeedZ);
        WriteSingles(w, h.Ambient ?? new float[3]);

        foreach (var light in state.Lights)
        {
            w.Write(light.LightPtr);
            w.Write(light.Unused04);
            w.Write(light.Azimuth);
            w.Write(light.Elevation);
            w.Write(light.Distance);
            w.Write(light.Range);
            w.Write(light.Attenuation);
            WriteSingles(w, light.Color ?? new float[4]);
            w.Write(light.UnusedTail ?? Array.Empty<byte>());
        }

        var clouds = state.Clouds;
        w.Write(clouds.LoadedGeomCount);
        w.Write(clouds.PuffCount);
        w.Write(clouds.Type);
        w.Write(clouds.TileSize);
        foreach (var puff in clouds.Puffs)
        {
            WriteSingles(w, puff.Scale ?? new float[3]);
            WriteSingles(w, puff.Fade ?? new float[3]);
            WriteSingles(w, puff.UvSpeed ?? new float[3]);
            WriteSingles(w, puff.UvOffset ?? new float[2]);
            w.Write(puff.Height);
            w.Write(puff.GeomInstancePtr);
        }
    }

    private static int ReadInt32(byte[] data, ref int pos)
    {
        int v = BitConverter.ToInt32(data, pos);
        pos += 4;
        return v;
    }

    private static uint ReadUInt32(byte[] data, ref int pos)
    {
        uint v = BitConverter.ToUInt32(data, pos);
        pos += 4;
        return v;
    }

    private static float ReadSingle(byte[] data, ref int pos)
    {
        float v = BitConverter.ToSingle(data, pos);
        pos += 4;
        return v;
    }

    private static bool ReadBoolean(byte[] data, ref int pos) => data[pos++] != 0;

    private static byte[] ReadBytes(byte[] data, ref int pos, int count)
    {
        var b = new byte[count];
        Array.Copy(data, pos, b, 0, count);
        pos += count;
        return b;
    }

    private static int[] ReadInt32Array(byte[] data, ref int pos, int count)
    {
        var a = new int[count];
        for (int i = 0; i < count; i++) a[i] = ReadInt32(data, ref pos);
        return a;
    }

    private static float[] ReadSingleArray(byte[] data, ref int pos, int count)
    {
        var a = new float[count];
        for (int i = 0; i < count; i++) a[i] = ReadSingle(data, ref pos);
        return a;
    }

    private static AtmColor ReadColor(byte[] data, ref int pos)
    {
        var c = new AtmColor(data[pos], data[pos + 1], data[pos + 2], data[pos + 3]);
        pos += 4;
        return c;
    }

    private static void WriteColor(BinaryWriter w, AtmColor c)
    {
        w.Write(c.B);
        w.Write(c.G);
        w.Write(c.R);
        w.Write(c.A);
    }

    private static void WriteSingles(BinaryWriter w, float[]? values)
    {
        if (values is null) return;
        foreach (var v in values) w.Write(v);
    }

    private static void WriteInt32s(BinaryWriter w, int[]? values)
    {
        if (values is null) return;
        foreach (var v in values) w.Write(v);
    }
}