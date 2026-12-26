namespace Bz2ZoneFile;

/// <summary>
/// A BZ1 <c>.MAT</c> zoned-material file: a header-less flat run of <see cref="ushort"/> material-zone
/// indices, one zone per cell. The zone edge is fixed at <see cref="ZoneFile{T}.Bz1MaterialEdge"/> (64);
/// the number of zones east-west and north-south is not stored and must be supplied by the caller.
/// </summary>
public sealed class MatFile : ZoneFile<ushort>
{
    /// <summary>The number of zones east-west. Not stored in the file; set before reading.</summary>
    public int ZoneCols { get; set; } = 1;

    /// <summary>The number of zones north-south. Not stored in the file; set before reading.</summary>
    public int ZoneRows { get; set; } = 1;

    protected override int HeaderSize => 0;
    protected override int SampleEdge => ZoneFile<ushort>.Bz1MaterialEdge;

    protected override ushort[,] Read(byte[] data, int headerSize, int edge)
    {
        if (data is null) throw new ArgumentNullException(nameof(data));
        return ZoneFile<ushort>.ReadUShortZones(data, edge, ZoneCols, ZoneRows);
    }

    protected override byte[] Write(ushort[,] samples) => ZoneFile<ushort>.WriteUShortZones(samples);
}