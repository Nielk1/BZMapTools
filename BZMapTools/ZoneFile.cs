using System;
using System.IO;

namespace Bz2ZoneFile;

/// <summary>
/// Abstract base for the Battlezone zoned terrain companion files. Each game stores the raw
/// height/material/light data in a container that differs only in framing — a header-less flat run
/// of samples (BZ1 <c>.HGT</c>/<c>.MAT</c>/<c>.LGT</c>) or a fixed header followed by the samples
/// (BZ98R <c>.HG2</c>). The sample storage type is the generic parameter <typeparamref name="T"/>:
/// <see cref="ushort"/> for the elevation/material zones and <see cref="byte"/> for the light grid.
///
/// <para>
/// Subclasses supply the framing (header read/write) in <see cref="Read(byte[], int, int)"/> and
/// <see cref="Write(T[,])"/>; the shared little-endian sample marshalling lives in the static helpers
/// below and is reused by every derived type.
/// </para>
/// </summary>
/// <typeparam name="T">The sample element type (typically <see cref="ushort"/> or <see cref="byte"/>).</typeparam>
public abstract class ZoneFile<T>
{
    /// <summary>BZ1 height zone edge length in samples (<c>1 &lt;&lt; ZONE_BITS</c>, ZONE_BITS = 7).</summary>
    public const int Bz1ZoneEdge = 128;

    /// <summary>BZ1 material zone edge length in samples (MZONE_BITS = 6).</summary>
    public const int Bz1MaterialEdge = 64;

    /// <summary>The fixed size of a BZ98R <c>ZoneFileHeader</c> (bytes).</summary>
    public const int Hg2HeaderSize = 12;

    /// <summary>The elevation samples laid out as <c>[rows, cols]</c>, row-major.</summary>
    public T[,] Samples { get; set; } = new T[0, 0];

    /// <summary>Reads the sample grid out of <paramref name="data"/>, given the leading header size and the sample edge length.</summary>
    /// <param name="data">The raw file bytes.</param>
    /// <param name="headerSize">Number of leading bytes to skip (0 for a header-less file).</param>
    /// <param name="edge">Samples per zone edge; used to derive the grid dimensions for the header-less formats.</param>
    protected abstract T[,] Read(byte[] data, int headerSize, int edge);

    /// <summary>Serializes <paramref name="samples"/> to the file's byte layout (including any header).</summary>
    protected abstract byte[] Write(T[,] samples);

    /// <summary>The number of leading bytes to skip before the samples (0 for header-less formats).</summary>
    protected abstract int HeaderSize { get; }

    /// <summary>Samples per zone edge; derived from the file header or a fixed constant.</summary>
    protected abstract int SampleEdge { get; }

    /// <summary>Reads the file from disk.</summary>
    public void ReadFrom(string path) => ReadFrom(File.ReadAllBytes(path));

    /// <summary>Reads the file from a byte array.</summary>
    public void ReadFrom(byte[] data)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        Samples = Read(data, HeaderSize, SampleEdge);
    }

    /// <summary>Writes the file to disk.</summary>
    public void WriteTo(string path) => File.WriteAllBytes(path, ToBytes());

    /// <summary>Writes the file to a byte array.</summary>
    public byte[] ToBytes() => Write(Samples);

    // ---- Shared sample marshalling (reused by every derived type) -----------------------------

    /// <summary>
    /// Reads a header-less zone file of <c>ushort</c> samples (BZ1 <c>.HGT</c>, BZ98R <c>.MAT</c>) and lays
    /// the samples out as a <c>[rows, cols]</c> array, row-major. <paramref name="zoneEdge"/> is the number of
    /// samples per zone edge; <paramref name="zoneCols"/> and <paramref name="zoneRows"/> are the zone grid size.
    /// </summary>
    public static ushort[,] ReadUShortZones(byte[] data, int zoneEdge, int zoneCols, int zoneRows)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (zoneEdge <= 0) throw new ArgumentOutOfRangeException(nameof(zoneEdge));
        if (zoneCols <= 0) throw new ArgumentOutOfRangeException(nameof(zoneCols));
        if (zoneRows <= 0) throw new ArgumentOutOfRangeException(nameof(zoneRows));

        int cols = zoneCols * zoneEdge;
        int rows = zoneRows * zoneEdge;
        long expected = (long)cols * rows * 2;
        if (data.Length < expected)
            throw new InvalidDataException($"Zone data is {data.Length} bytes; expected at least {expected} for a {zoneCols}x{zoneRows} grid of {zoneEdge}x{zoneEdge} ushort zones.");

        var result = new ushort[rows, cols];
        int offset = 0;
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                result[y, x] = (ushort)(data[offset] | (data[offset + 1] << 8));
                offset += 2;
            }
        return result;
    }

    /// <summary>Writes a <c>[rows, cols]</c> array of <c>ushort</c> samples as little-endian bytes.</summary>
    public static byte[] WriteUShortZones(ushort[,] samples)
    {
        if (samples is null) throw new ArgumentNullException(nameof(samples));
        int rows = samples.GetLength(0), cols = samples.GetLength(1);
        var data = new byte[rows * cols * 2];
        int offset = 0;
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                data[offset++] = (byte)(samples[y, x] & 0xFF);
                data[offset++] = (byte)((samples[y, x] >> 8) & 0xFF);
            }
        return data;
    }

    /// <summary>Reads a header-less grid of single-byte light-luma samples (BZ1 <c>.LGT</c>).</summary>
    public static byte[,] ReadByteGrid(byte[] data, int cols, int rows)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (cols <= 0) throw new ArgumentOutOfRangeException(nameof(cols));
        if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows));
        long expected = (long)cols * rows;
        if (data.Length < expected)
            throw new InvalidDataException($"Grid data is {data.Length} bytes; expected at least {expected} for a {cols}x{rows} byte grid.");

        var result = new byte[rows, cols];
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
                result[y, x] = data[y * cols + x];
        return result;
    }

    /// <summary>Writes a <c>[rows, cols]</c> array of single-byte samples as a flat byte sequence.</summary>
    public static byte[] WriteByteGrid(byte[,] samples)
    {
        if (samples is null) throw new ArgumentNullException(nameof(samples));
        int rows = samples.GetLength(0), cols = samples.GetLength(1);
        var data = new byte[rows * cols];
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
                data[y * cols + x] = samples[y, x];
        return data;
    }
}