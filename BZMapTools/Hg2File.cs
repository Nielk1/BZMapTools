using System;
using System.IO;

namespace Bz2ZoneFile;

/// <summary>The BZ98R <c>ZoneFileHeader</c> that fronts an <c>.HG2</c> height file.</summary>
public sealed class Hg2Header
{
    /// <summary>The format of the HG2 file that was written (<c>ZONE_FILE_VERSION</c>, currently 1).</summary>
    public ushort StructureVersion { get; set; }

    /// <summary>Zone size in bits: each zone is <c>(1 &lt;&lt; ZoneBits)²</c> samples (7 = 128, 8 = 256).</summary>
    public ushort ZoneBits { get; set; }

    /// <summary>Number of zones east–west.</summary>
    public ushort MapWidth { get; set; }

    /// <summary>Number of zones north–south.</summary>
    public ushort MapDepth { get; set; }

    /// <summary>The map's edit revision number (<c>ZONE_MIN_REVISION</c> is 10).</summary>
    public uint MapVersion { get; set; }
}

/// <summary>
/// A BZ98R <c>.HG2</c> zoned-height file: a fixed 12-byte <see cref="Hg2Header"/> followed by a flat run
/// of <see cref="ushort"/> elevation samples, one zone per cell. The zone edge is <c>1 &lt;&lt; ZoneBits</c>.
/// </summary>
public sealed class Hg2File : ZoneFile<ushort>
{
    /// <summary>The file header.</summary>
    public Hg2Header Header { get; } = new Hg2Header();

    protected override int HeaderSize => ZoneFile<ushort>.Hg2HeaderSize;

    // On the read path the base hands this in as a hint before the header has been parsed, so it must
    // not throw when ZoneBits is still 0; the real edge is derived from the header inside Read/Write.
    protected override int SampleEdge => Header.ZoneBits > 0 ? 1 << Header.ZoneBits : 0;

    /// <summary>The zone edge length in samples (<c>1 &lt;&lt; Header.ZoneBits</c>), or 0 when the header is unset.</summary>
    public int ZoneEdge => Header.ZoneBits > 0 ? 1 << Header.ZoneBits : 0;

    /// <summary>The zone grid dimensions east-west and north-south (<c>Header.MapWidth</c>/<c>MapDepth</c>).</summary>
    public (int Cols, int Rows) ZoneGrid => (Header.MapWidth, Header.MapDepth);

    protected override ushort[,] Read(byte[] data, int headerSize, int edge)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (data.Length < headerSize)
            throw new InvalidDataException($"File is {data.Length} bytes; expected at least {headerSize} for an HG2 header.");

        Header.StructureVersion = (ushort)(data[0] | (data[1] << 8));
        Header.ZoneBits = (ushort)(data[2] | (data[3] << 8));
        Header.MapWidth = (ushort)(data[4] | (data[5] << 8));
        Header.MapDepth = (ushort)(data[6] | (data[7] << 8));
        Header.MapVersion = (uint)(data[8] | (data[9] << 8) | (data[10] << 16) | (data[11] << 24));

        if (Header.ZoneBits == 0 || Header.ZoneBits > 16)
            throw new InvalidDataException($"HG2 header has unsupported ZoneBits = {Header.ZoneBits}.");
        if (Header.MapWidth == 0 || Header.MapDepth == 0)
            throw new InvalidDataException($"HG2 header has empty zone grid ({Header.MapWidth}x{Header.MapDepth}).");

        // The sample region follows the header; validate its length before marshalling so a truncated
        // file is rejected even though the header bytes are present.
        int zoneEdge = 1 << Header.ZoneBits;
        long expectedBody = (long)(Header.MapWidth * zoneEdge) * (Header.MapDepth * zoneEdge) * 2;
        long bodyLength = data.Length - headerSize;
        if (bodyLength < expectedBody)
            throw new InvalidDataException($"HG2 sample region is {bodyLength} bytes; expected at least {expectedBody} for a {Header.MapWidth}x{Header.MapDepth} grid of {zoneEdge}x{zoneEdge} ushort zones.");

        // Marshal only the sample region (skip the header) so the header bytes are not read as samples.
        var body = new byte[bodyLength];
        Buffer.BlockCopy(data, headerSize, body, 0, (int)bodyLength);
        return ZoneFile<ushort>.ReadUShortZones(body, zoneEdge, Header.MapWidth, Header.MapDepth);
    }

    protected override byte[] Write(ushort[,] samples)
    {
        if (samples is null) throw new ArgumentNullException(nameof(samples));
        if (Header.ZoneBits == 0)
            throw new InvalidOperationException("Header.ZoneBits must be set before writing an HG2 file.");
        if (Header.MapWidth == 0 || Header.MapDepth == 0)
            throw new InvalidOperationException("Header.MapWidth and Header.MapDepth must be set before writing an HG2 file.");

        var body = ZoneFile<ushort>.WriteUShortZones(samples);
        var data = new byte[HeaderSize + body.Length];
        data[0] = (byte)(Header.StructureVersion & 0xFF);
        data[1] = (byte)((Header.StructureVersion >> 8) & 0xFF);
        data[2] = (byte)(Header.ZoneBits & 0xFF);
        data[3] = (byte)((Header.ZoneBits >> 8) & 0xFF);
        data[4] = (byte)(Header.MapWidth & 0xFF);
        data[5] = (byte)((Header.MapWidth >> 8) & 0xFF);
        data[6] = (byte)(Header.MapDepth & 0xFF);
        data[7] = (byte)((Header.MapDepth >> 8) & 0xFF);
        data[8] = (byte)(Header.MapVersion & 0xFF);
        data[9] = (byte)((Header.MapVersion >> 8) & 0xFF);
        data[10] = (byte)((Header.MapVersion >> 16) & 0xFF);
        data[11] = (byte)((Header.MapVersion >> 24) & 0xFF);
        Buffer.BlockCopy(body, 0, data, HeaderSize, body.Length);
        return data;
    }
}