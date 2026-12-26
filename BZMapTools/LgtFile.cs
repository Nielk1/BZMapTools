namespace Bz2ZoneFile;

/// <summary>
/// A BZ1 <c>.LGT</c> light file: a header-less flat grid of single-byte light-luma samples. Unlike the
/// height/material zone files the sample type is <see cref="byte"/> and the grid dimensions are not fixed
/// by the format — both the column and row counts must be supplied by the caller.
/// </summary>
public sealed class LgtFile : ZoneFile<byte>
{
    /// <summary>The number of columns (samples east-west). Not stored in the file; set before reading.</summary>
    public int Cols { get; set; }

    /// <summary>The number of rows (samples north-south). Not stored in the file; set before reading.</summary>
    public int Rows { get; set; }

    protected override int HeaderSize => 0;
    protected override int SampleEdge => Cols;

    protected override byte[,] Read(byte[] data, int headerSize, int edge)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        return ZoneFile<byte>.ReadByteGrid(data, edge, Rows);
    }

    protected override byte[] Write(byte[,] samples) => ZoneFile<byte>.WriteByteGrid(samples);
}