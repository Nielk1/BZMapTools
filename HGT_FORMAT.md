# Battlezone `.hgt` Terrain Height Format (BZ1 / BZ98R)

A Battlezone Terrain Height file has **no header** and contains an array of zone height
blocks. The zone map controls the layout of these blocks in world space, but Battlezone
uses **row-major order starting at the southwest corner** of the map.

> **Sources**
> - Format reference: https://battlezone.videoventure.org/format_hgt.html
> - Library: `BZMapTools/HgtFile.cs` (and the shared `ZoneFile<T>` base in `ZoneFile.cs`).

## World / zone layout

Battlezone uses a left-handed coordinate system: +X east, +Y up, +Z north. Terrain is
divided into **128x128 zones of 10x10 m grid cells**, stored row-major from the southwest
corner (successive entries in a row are at increasing X / west-to-east; successive rows at
increasing Z / south-to-north). The number of zones is derived procedurally from the TRN
`[Size]` block (see `TRN_FORMAT.md`); the HGT file is expected to contain `numZones` zones
worth of data.

## Zone height block

Each zone height block is a **128 by 128** array of height entries in row-major order
starting at the southwest corner of the zone.

## Height entry

Each height entry is a **16-bit little-endian** bitfield:

```
15 14 13 12 11               0
[C T] [ U ] [---- Height ----]
```

| Bits | Field | Meaning |
|------|-------|---------|
| 0-11 | Height | Height of the southwest corner of the grid square, in units of height granularity (0.1 m). |
| 12-13 | (unused) | Unused. |
| 14 | Coplanar Squares | Whether the two triangles in the grid square are exactly coplanar with the two triangles in the next grid square to the east (within the same texture tile). If set, rendering can combine the two squares into a single polygon (mostly flat, level ground). |
| 15 | Coplanar Triangles | Whether the two triangles in the grid square are approximately coplanar (dot product of plane normals > 0.995). If set, rendering can combine them into a single square; otherwise it must draw them separately. |

Because the file is little-endian, the byte containing the low 8 bits of the height comes
first and the byte containing the high 4 bits of the height plus the coplanar flags comes
second.

## Library

`HgtFile : ZoneFile<ushort>` reads/writes the header-less run of `ushort` samples. The zone
edge is fixed at 128 (`ZoneFile<ushort>.Bz1ZoneEdge`); the number of zones east-west and
north-south is **not stored** and must be supplied by the caller (`ZoneCols`/`ZoneRows`)
before reading. Samples are laid out `[rows, cols]`, row-major, starting at the southwest
corner.

## Upscaling to BZ98R HG2

The B98R `MakeTRN` converter upgrades a legacy BZ1 `.HGT` grid (128x128 samples per zone,
10 m/grid) into a BZ98R `.HG2` grid (256x256 samples per zone, 5 m/grid) — a 2x linear upscale
in each axis. That algorithm is ported to C# as
`TerrainMath.UpscaleHgtToHg2` (see `TerrainMath.cs`). It is **unique to B98R** and is *not*
the same as the BZCC `TerrainMath.UpsampleCluster` polyphase-kernel convolution:

1. **Spatial 2x resample** — each destination cell plane-interpolates the legacy height field at
   the half-integer legacy coordinate `(globalX / 2, globalZ / 2)` (the C `TerrainLegacy_GetHeight`
   builds the surface normal of the diagonal-split triangle and evaluates it).
2. **3x3 box-blur smoothing** — `hgt_to_hg2_smooth_map` averages each cell over its in-range 3x3
   neighbourhood with the weight `value = (2*sum + count) / (2*count)` (softness 1).

The legacy samples carry a 12-bit `ELEVATION_MASK` (4095); MakeTRN masks the non-elevation bits
off before resampling. Apply `TerrainMath.HgtToHg2.ElevationMask` to the source samples beforehand
if they still carry the coplanar/unused flag bits. The conversion uses `float` (not `double`)
intermediate precision to stay bit-faithful to the C original.
