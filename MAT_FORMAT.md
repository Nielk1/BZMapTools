# Battlezone `.mat` Terrain Material Format (BZ1 / BZ98R)

A Battlezone Terrain Material file has **no header** and contains an array of zone material
blocks. The zone map controls the layout of these blocks in world space, but Battlezone uses
**row-major order starting at the southwest corner** of the map.

> **Sources**
> - Format reference: https://battlezone.videoventure.org/format_mat.html
> - Library: `BZMapTools/MatFile.cs` (and the shared `ZoneFile<T>` base in `ZoneFile.cs`).

## Zone material block

Each zone material block is a **64 by 64** array of material entries in row-major order
starting at the southwest corner of the zone.

## Material entry

Each material entry is a **16-bit little-endian bitfield** that determines the texture and
texture coordinates applied to the corresponding 2x2 terrain tile. Because the file is
little-endian, the byte containing Cap, Flip, Rotation, Mix and Variant comes first and the
byte containing Base and Next comes second.

```
15....12 11.....8   7   6    5..........4   3........2 1.........0
[ Base ] [ Next ] [ Cap Flip [ Rotation ] ] [ Unused ] [ Variant ]
                  [ ........ Mix ........ ]
```

| Bits | Field | Meaning |
|------|-------|---------|
| 0-1 | Variant | Texture variant (0-3). |
| 2-3 | (unused) | Unused. |
| 4-5 | Rotation | Rotation of the tile; each step rotates 90 degrees counterclockwise. Combined with Flip this determines texture coordinates. |
| 6 | Flip | Whether the tile is flipped. For a cap tile it flips left-to-right before rotation; for a diagonal tile it flips lower-left to upper-right before rotation. |
| 7 | Cap | Selects between cap (0) and diagonal (1) tiles. Flipped diagonal tiles use different texture coordinates from cap tiles. |
| 8-11 | Next | Secondary material index for the tile. |
| 12-15 | Base | Primary material index for the tile. |

If **Base == Next** the tile is solid; otherwise it is a cap or diagonal tile depending on
the Cap bit. Each solid tile for a given material, and each cap/diagonal tile for a given
pair of materials, can have up to four distinct textures selected by Variant.

### The Mix index

Cap, Flip and Rotation combine to form the **Mix index**, which the terrain system uses to
look up texture coordinates for vertices within a terrain tile. Cap tiles (Mix 0-7) and
diagonal tiles (Mix 8-15) yield different texture coordinates when flip is applied:

| Mix |    | +X | +Z | Description |
|-----|----|----|----|-------------|
|   0 | ⢀⯊ | +U | +V | Normal |
|   1 | ◖⡀ | -V | +U | Rotate +90 |
|   2 | ⯋⠁ | -U | -V | Rotate 180 |
|   3 | ⠈◗ | +V | -U | Rotate -90 |
|   4 | ⯊⡀ | -U | +V | Flip across z |
|   5 | ◖⠁ | -V | -U | Flip across -x,+z diagonal |
|   6 | ⠈⯋ | +U | -V | Flip across x |
|   7 | ⢀◗ | +V | +U | Flip across +x,+z diagonal |
|   8 | ⢀◢ | +U | +V | Normal |
|   9 | ◥⡀ | -V | +U | Rotate +90 |
|  10 | ◤⠁ | -U | -V | Rotate 180 |
|  11 | ⠈◣ | +V | -U | Rotate -90 |
|  12 | ◢⠁ | -V | -U | Flip across -x,+z diagonal |
|  13 | ⠈◥ | +U | -V | Flip across x |
|  14 | ⢀◤ | +V | +U | Flip across +x,+z diagonal |
|  15 | ◣⡀ | -U | +V | Flip across z |

## Library

`MatFile : ZoneFile<ushort>` reads/writes the header-less run of `ushort` samples. The zone
edge is fixed at 64 (`ZoneFile<ushort>.Bz1MaterialEdge`); the number of zones east-west and
north-south is **not stored** and must be supplied by the caller (`ZoneCols`/`ZoneRows`)
before reading. Samples are laid out `[rows, cols]`, row-major, starting at the southwest
corner.
