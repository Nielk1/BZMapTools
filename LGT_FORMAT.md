# Battlezone `.lgt` Terrain Lighting Format (BZ1 / BZ98R)

A Battlezone Terrain Lighting file has **no header** and contains an array of zone lighting
blocks. The zone map controls the layout of these blocks in world space, but Battlezone uses
**row-major order starting at the southwest corner** of the map.

> **Sources**
> - Format reference: https://battlezone.videoventure.org/format_lgt.html
> - Library: `BZMapTools/LgtFile.cs` (and the shared `ZoneFile<T>` base in `ZoneFile.cs`).

## Zone lighting block

Each zone height block is a **128 by 128** array of lighting entries in row-major order
starting at the southwest corner of the zone. Successive entries in a row are at increasing
X positions (west to east); successive rows are at increasing Z positions (south to north).

## Lighting entry

Each lighting entry is an **unsigned 8-bit value** representing the light level at that
location:

- **0** = minimum lighting (25% brightness due to ambient light).
- **255** = maximum lighting (100% brightness).

When terrain is loaded without a LGT file, the game computes new terrain lighting based on
the sun direction, terrain vertex normals and terrain occlusion. External tools can modify
the LGT file to improve quality and the game will use the modified version.

## Library

`LgtFile : ZoneFile<byte>` reads/writes the header-less run of `byte` samples. Unlike the
height/material zone files the sample type is `byte` and the grid dimensions are **not fixed
by the format** - both the column and row counts must be supplied by the caller (`Cols`/`Rows`)
before reading. Samples are laid out `[rows, cols]`, row-major, starting at the southwest
corner.
