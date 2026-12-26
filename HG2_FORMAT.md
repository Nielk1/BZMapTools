# Battlezone 98 Rally `.hg2` Zoned Height Format

A BZ98R (Battlezone: 98 Rally / BZ98R re-release) zoned height file `<name>.HG2`. It is
the header-framed sibling of the header-less BZ1 `.HGT` file: a fixed **12-byte header**
followed by a flat run of 16-bit elevation samples, one zone per cell.

> **Sources**
> - Library: `BZMapTools/Hg2File.cs` (and the shared `ZoneFile<T>` base in `ZoneFile.cs`).
> - The header-less BZ1 equivalent is documented in `HGT_FORMAT.md`.

## File layout (little-endian)

```
ZoneFileHeader (12 bytes)
    StructureVersion  uint16   format version (ZONE_FILE_VERSION, currently 1)
    ZoneBits          uint16   zone size in bits: each zone is (1 << ZoneBits)^2 samples
                               (7 = 128x128, 8 = 256x256)
    MapWidth          uint16   number of zones east-west
    MapDepth          uint16   number of zones north-south
    MapVersion        uint32   the map's edit revision number (ZONE_MIN_REVISION = 10)
Sample region
    ushort[MapDepth * ZoneEdge, MapWidth * ZoneEdge]   -- row-major from the southwest corner
```

The **zone edge** is `1 << ZoneBits` samples per side. The sample region is a flat run of
16-bit little-endian elevation values laid out `[rows, cols]` row-major, starting at the
southwest corner (successive entries in a row are at increasing X / west-to-east; successive
rows at increasing Z / south-to-north).

## Validation

On read the library validates:
- `ZoneBits` is in `1..16` (otherwise `InvalidDataException`).
- `MapWidth` and `MapDepth` are non-zero.
- The sample region is at least `MapWidth * ZoneEdge * MapDepth * ZoneEdge * 2` bytes, so a
  truncated file is rejected even though the header bytes are present.

## Library

`Hg2File : ZoneFile<ushort>` (`Bz2ZoneFile` namespace) reads and writes the file. Unlike
the header-less BZ1 zone files, the zone grid dimensions **are stored** in the header
(`Header.MapWidth` / `Header.MapDepth`), so they need not be supplied by the caller. The
sample edge is derived from `Header.ZoneBits` (`ZoneEdge` / `ZoneGrid` expose them). Samples
are laid out `[rows, cols]`, row-major, starting at the southwest corner.

> **Note:** the BZ1 `.HGT` height file (header-less, fixed 128 edge) and the BZ98R `.HG2`
> file (12-byte header, variable edge) are distinct formats; see `HGT_FORMAT.md` and
> `TRN_FORMAT.md` for how the BZ1 zone map is derived from the TRN `[Size]` block.

## Producing an HG2 from a legacy BZ1 HGT

A BZ98R `.HG2` can be generated from a legacy BZ1 `.HGT` by the B98R `MakeTRN` upscale
(2x spatial resample + 3x3 box blur). That algorithm is ported to C# as
`TerrainMath.UpscaleHgtToHg2` (see `TerrainMath.cs` and the "Upscaling to BZ98R HG2" section
of `HGT_FORMAT.md`). It is unique to B98R and distinct from the BZCC `TerrainMath.UpsampleCluster`
polyphase-kernel convolution.
