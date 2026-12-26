# Battlezone II / BZCC Water Definition Format (`.wat`)

The water definition file `<name>.WAT` describes the water layers used by a BZ2 / BZCC
mission: per-layer material and animation settings, plus a per-cluster grid that selects
which layer (if any) is present at each location.

> **Sources**
> - Library: `BZMapTools/WatFile.cs` (reverse-engineered from `WaterLayerClass::Load`/`Save`
>   in the BZCC source).
> - The BZ2 engine also reads TRN `[Water]` keys (`WaterTexture<N>`, `BumpTexture<N>`,
>   `WaterDiffuse<N>`, `WaterSpecular<N>`, `WaterName<N>`) — see `TRN_FORMAT.md` Part II.

## File layout (little-endian)

```
WATER_FILE_HEADER (16 bytes)
    fileId        uint32   'RTAW' (0x57415452) or 'WAT\0'
    fileVer       int32    format version (current = 5)
    gridMinX      int16
    gridMinZ      int16
    gridMaxX      int16
    gridMaxZ      int16
WATER_LAYER_HEADER x MaxWaterLayers (15)   -- fixed-size, 96 bytes each (v5)
WaterIndex        u8 per cluster            -- 0 = no water, 1..N = Layer[N-1]
```

`MaxWaterLayers` is 15 (the engine's `MAX_WATERLAYERS`). The grid bounds come from the
header; older versions (1-4) scale them by `CLUSTER_SIZE / OLD_CLUSTER_SIZE`.

## WATER_LAYER_HEADER (v5, 96 bytes)

One fixed-size record per water layer, in layer order. Fields, in order:

| Field | Type | Notes |
|-------|------|-------|
| `LayerHeight` | float | World-space height of the water plane. |
| `LayerDamage` | float | Damage applied per second while submerged. |
| `DiffuseColor` | ColorValue (4 floats) | Diffuse tint. |
| `SpecularColor` | ColorValue (4 floats) | Specular highlight colour. |
| `SpecularPower` | float | Specular exponent. |
| `EmissiveColor` | ColorValue (4 floats) | Emissive glow. |
| `ReflectionColor` | ColorValue (4 floats) | Reflection tint. |
| `WaterVel` | float | Water animation speed. |
| `WaterColor` | 4 bytes | Engine `Color` (b, g, r, a). |
| `WaterTexture` | 32-byte fixed string | NUL-terminated texture name. |
| `BumpVel` | float | Bump-map animation speed. |
| `BumpColor` | 4 bytes | Engine `Color` (b, g, r, a). |
| `BumpTexture` | 32-byte fixed string | NUL-terminated bump texture name. |
| flags | uint32 | Packed: `WaterDir` (bits 0-1), `WaterRepeat` (bits 2-6), `DoReflect` (bit 7), `BumpDir` (bits 8-9), `BumpRepeat` (bits 10-14). |

`ColorValue` is four single-precision components (r, g, b, a). The engine's `Color`
field is four raw bytes stored as (b, g, r, a).

## WaterIndex grid

After the layer headers is a `u8` per-cluster water-index grid, row-major from the
southwest corner: `0` means no water, `1..N` selects `Layer[N-1]`. The grid dimensions
are derived from the header grid bounds.

## Library

`WatFile` (`Bz2WatFile` namespace) reads and writes the file. `WaterLayerHeader` models
one layer; `WaterIndex` is a `byte[,]` indexed `[z, x]`. `ToBytes()` / `Write(stream)` /
`Write(path)` serialize; `WatFile.Read(...)` parses. Version 5 is the current format;
older versions are read leniently and surfaced through `WatFile.Version`.
