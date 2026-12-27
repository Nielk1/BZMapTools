namespace Bz2ZoneFile;

/// <summary>
/// The decoded bitfields of a single BZ1/BZ98R <c>.MAT</c> material entry. The game stores each entry as a
/// 16-bit little-endian bitfield (<c>TERRAMAP.H</c>/<c>MakeTRN.c</c>): the base texture index, the bordering
/// ("next") texture index, a 2-bit texture variant, and the Cap/Flip/Rotation bits that select the texture
/// coordinates. The masks and shifts below are taken verbatim from the game source.
/// </summary>
/// <remarks>
/// Bit layout (LSB → MSB), matching <c>TERRAMAP.H</c>:
/// <list type="bullet">
/// <item>0-1  Variant  (<c>VAR_MASK 0x0003</c>, shift 0) — texture variant 0-3.</item>
/// <item>4-5  Rotation (<c>ROT_MASK 0x0030</c>, shift 4) — 90° rotation steps.</item>
/// <item>6    Flip     (<c>FLIP_MASK 0x0040</c>, shift 6).</item>
/// <item>7    Cap      (<c>CAP_MASK 0x0080</c>, shift 7) — 0 cap, 1 diagonal.</item>
/// <item>8-11 Next     (<c>NEXT_MASK 0x0F00</c>, shift 8) — bordering material index.</item>
/// <item>12-15 Base    (<c>BASE_MASK 0xF000</c>, shift 12) — this tile's texture index.</item>
/// </list>
/// Bits 2-3 are unused in the game format.
/// </remarks>
public readonly struct MatEntry
{
    public const ushort BaseMask = 0xF000;
    public const ushort NextMask = 0x0F00;
    public const ushort CapMask = 0x0080;
    public const ushort FlipMask = 0x0040;
    public const ushort RotMask = 0x0030;
    public const ushort VarMask = 0x0003;

    public const int BaseShift = 12;
    public const int NextShift = 8;
    public const int CapShift = 7;
    public const int FlipShift = 6;
    public const int RotShift = 4;
    public const int VarShift = 0;

    /// <summary>The primary texture index for this tile (Base, bits 12-15).</summary>
    public int Base { get; init; }
    /// <summary>The bordering ("next") texture index (Next, bits 8-11).</summary>
    public int Next { get; init; }
    /// <summary>The texture variant (Variant, bits 0-1; 0-3).</summary>
    public int Variant { get; init; }
    /// <summary>Whether this is a diagonal tile (Cap, bit 7) rather than a cap tile.</summary>
    public bool Cap { get; init; }
    /// <summary>Whether the tile is flipped (Flip, bit 6).</summary>
    public bool Flip { get; init; }
    /// <summary>The 90° rotation step (Rotation, bits 4-5; 0-3).</summary>
    public int Rotation { get; init; }

    /// <summary>Decodes a raw 16-bit material index into its bitfields.</summary>
    public static MatEntry Decode(ushort raw) => new()
    {
        Base = (raw & BaseMask) >> BaseShift,
        Next = (raw & NextMask) >> NextShift,
        Variant = (raw & VarMask) >> VarShift,
        Cap = (raw & CapMask) != 0,
        Flip = (raw & FlipMask) != 0,
        Rotation = (raw & RotMask) >> RotShift,
    };

    /// <summary>Re-encodes these bitfields back into a raw 16-bit material index.</summary>
    public ushort Encode() =>
        (ushort)(((Base << BaseShift) & BaseMask)
               | ((Next << NextShift) & NextMask)
               | ((Variant << VarShift) & VarMask)
               | (Cap ? (1 << CapShift) : 0)
               | (Flip ? (1 << FlipShift) : 0)
               | ((Rotation << RotShift) & RotMask));

    public override string ToString() =>
        $"Base={Base} Next={Next} Var={Variant} Cap={Cap} Flip={Flip} Rot={Rotation}";
}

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

    /// <summary>Decodes the whole sample grid into decoded <see cref="MatEntry"/> bitfields, row-major.</summary>
    public MatEntry[,] Entries => DecodeEntries(Samples);

    /// <summary>Decodes a raw sample grid into decoded <see cref="MatEntry"/> bitfields (same shape).</summary>
    public static MatEntry[,] DecodeEntries(ushort[,] samples)
    {
        if (samples is null) throw new ArgumentNullException(nameof(samples));
        int rows = samples.GetLength(0), cols = samples.GetLength(1);
        var result = new MatEntry[rows, cols];
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
                result[y, x] = MatEntry.Decode(samples[y, x]);
        return result;
    }
}