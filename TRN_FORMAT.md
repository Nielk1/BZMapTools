# Battlezone `.trn` Mission / Terrain Configuration Format

This document describes the Battlezone mission/terrain configuration file `<name>.TRN`.
The TRN is a **plain-text, Microsoft-INI-style** file: `[Section]` headers followed by
`Key = Value` lines. Comments (`;` or `#`) and blank lines are ignored by the parser.

> **Sources**
> - Format reference: https://battlezone.videoventure.org/format_trn.html
> - Library: `BZMapTools/Trn2File.cs` (BZ2/BZCC) and `BZMapTools/Trn1File.cs` (BZ1/BZ98R).
>
> The two games use **different section and key sets** for the same INI container, so this
> library exposes two independent parser classes. They are deliberately not unified:
> sharing a core would couple the evolution of the two games' schemas.
>
> Related atmosphere documents: the BZ2/BZCC chunked sky is documented in `SKY_FORMAT.md`
> and the legacy BZ2 `.ATM` predecessor in `ATM_FORMAT.md`.

---

## Part I - BZ1 / BZ98R TRN (`Trn1File`)

The original Battlezone (and its BZ98R re-release) mission configuration. Values are
parsed with `atoi`/`atof`-style helpers, so any key is readable and an unknown key falls
back to its documented default.

### `[Sky]`

| Key | Type | Default | Meaning |
|-----|------|---------|---------|
| `SkyHeight` | int | 100 | Height of the sky plane in meters. |
| `SkyType` | int (0 or 1) | 0 | 0 = stationary non-tiled clouds, 1 = "wind-blown" tiled clouds. |
| `SkyTexture` | string | "" | Texture asset name applied to the sky cloud layer. |
| `SunTexture` | string | "" | Name of the sprite to use for the sun. |
| `BackdropTexture` | string | "" | Texture asset name for the textured sky backdrop; empty/nonexistent disables it. |
| `BackdropDistance` | int | 400 | Distance in meters to the sky backdrop. |
| `BackdropHeight` | int | 50 | Height in meters of the sky backdrop. |
| `BackdropBase` | int | 0 | Height in meters of the base of the sky backdrop. |
| `BackdropType` | int (0 or 1) | 0 | 0 = normal, 1 = 1/3 translucent. |

### `[LightningBolt]`

| Key | Type | Default | Meaning |
|-----|------|---------|---------|
| `Bolts` | int (0-16) | 0 | Number of lightning bolts to track at once; 0 disables the effect. |
| `Color` | int (0-255) | white | Colour palette index for lightning bolts (default searches the palette for the closest match to pure white). |
| `minDelay` | int | 5000 | Minimum time in milliseconds between lightning strikes on a "channel". |
| `maxDelay` | int | 10000 | Maximum time in milliseconds between lightning strikes on a "channel". |
| `Duration` | int | 200 | Duration in milliseconds of each lightning bolt. |
| `Distance` | int | 100 | Distance in meters from the camera to generate a lightning bolt. |
| `Sound` | string | "" | Sound asset name to play on generating a lightning bolt. |

### `[AnimatedScrounge]`

| Key | Type | Default | Meaning |
|-----|------|---------|---------|
| `Type0` ... `Type7` | string | "" | Texture asset name for animated scrounge 0 through 7; empty/nonexistent disables it. The last three characters of the name (before the extension) have special meaning (see below). |
| `Rate` | int | 100 | Time in milliseconds between animation frames (technically the animation *period*). |
| `Size` | int | 200 | Size in centimeters of each scrounge billboard sprite. |
| `Count` | int (1-64) | 32 | Maximum number of active scrounge objects. |
| `Diameter` | int | 200 | Diameter in meters of the axis-aligned square area around the camera in which to generate scrounge objects. |

> **Animated scrounge naming:** the last three characters of the name (before the
> extension) encode the animation - 1st char is a one-digit number (0-9) specifying the
> last animation; 2nd and 3rd chars are a two-digit number (00-99) specifying the last
> frame. Each frame is a separate texture asset. E.g. `foo103.map` gives 2 animations
> (0 and 1) with 4 frames (0-3).

### `[AnimatedSky]`

| Key | Type | Default | Meaning |
|-----|------|---------|---------|
| `Count` | int (1-32) | 32 | Number of animated sky sprites to draw. |
| `Diameter` | int | 400 | Diameter in meters of the axis-aligned square area around the camera in which to generate animated sky objects. Sky objects follow the camera at a height of 50 meters minus the sprite size. |
| `MinDelay` | int | 100 | Minimum starting delay in milliseconds. |
| `MaxDelay` | int | 500 | Maximum starting delay in milliseconds. |
| `Anim0` ... `Anim7` | string | "" | Texture asset name for animated sky type 0 through 7; empty/nonexistent disables it. |

### `[World]`

| Key | Type | Default | Meaning |
|-----|------|---------|---------|
| `MusicTrack` | int (-1 or 1-99) | -1 | CD track number to play; -1 disables music. With a CD in the drive the audio system plays the specified track, otherwise it tries an OGG file named after the track number (e.g. `1.ogg`). |
| `IntroMovie` | string | "" | Intro movie for the level (currently unsupported). |
| `OutroMovie` | string | "" | Outro movie for the level (currently unsupported). |

### `[Color]`

| Key | Type | Default | Meaning |
|-----|------|---------|---------|
| `Palette` | string | "" | Palette asset name (`.act`): a 256-entry array of 3-byte RGB triplets. |
| `Luma` | string | "" | Luma table asset name (`.lum`): a 256x256 array of colour indices indexed by fog level and illumination level. |
| `Translucency` | string | "" | Translucency table asset name (`.tbl`) for software rendering: a 256x256 array of colour indices indexed by source and destination colour index. |
| `Alpha` | string | "" | Alpha table asset name (`.alb`) for software rendering: a 256x256 array of colour indices indexed by source and destination colour index. |

### `[Layer0]` ... `[Layer7]`

MakeTRN uses these values to assign terrain materials procedurally. **The game currently
ignores them.**

| Key | Type | Default | Meaning |
|-----|------|---------|---------|
| `ElevationStart` | int (0-4095) | 4095 | Minimum elevation in decimeters for the layer. |
| `ElevationEnd` | int (0-4095) | 4095 | Maximum elevation in decimeters for the layer. |
| `SlopeStart` | int (0-90) | 90 | Minimum slope in degrees for the layer. |
| `SlopeEnd` | int (0-90) | 90 | Maximum slope in degrees for the layer. |
| `Material` | int (0-8) | 8 | Terrain material index to assign; 8 disables the layer. |

---

## Part II - BZ2 / BZCC TRN (`Trn2File`)

The Battlezone 2 / Combat Commander mission configuration. BZCC/BZ2 read it through
`ParameterDB`, which addresses keys by a 32-bit CRC of the section and key name and
parses values with `atoi`/`atof`/`sscanf` rather than a typed schema - so any key is
readable and an unknown key falls back to a default. The sections the engine actually
consumes are modelled as first-class properties on `Trn2File`.

### `[Size]`

| Key | Type | Meaning |
|-----|------|---------|
| `Width` | int | Grid width in cells. |
| `Depth` | int | Grid depth in cells. |
| `MinX` | int | Minimum X grid coordinate. |
| `MinZ` | int | Minimum Z grid coordinate. |
| `MetersPerGrid` | float | Meters per grid cell. |
| `HeightGranularity` | float | Height granularity (meters per height unit). |
| `Height` | float | Reference height. |
| `Color` | colour | Opaque white (255 255 255 255). |
| `Tile` | int | Tile/texture layer count (4). |
| `Alpha1`...`Alpha3` | int | Per-layer alpha. |

### `[NormalView]`

The view/atmosphere/sound block: `DiffuseColor`, `SpecularColor`, `SpecularPower`,
`EmissiveColor`, fog mode/density, sky-point rendering, dome lighting/fogging, audio max
distances, reverb indices, height/colour error limits, music track, and the
`WaterUnderground`/`UseWaterHeightUnderground` per-layer flags. See `Trn2File.cs` for the
full property list and defaults.

### `[World]`

`Gravity`, `AtmosphericDensity`, `AtmosphericDensityLPF`, `WaterDensity`, collision
`LinearDamping`/`AngularDamping`/`Friction`/`Restitution`, and `MusicTrack`.

### `[CellType]`

`Default`, `CellType<N>` (per-cell override), `GradeSloped` (0.3), `GradeCliff` (0.75),
`GridBoxMinHeight` (0.5), `GridBoxMaxHeight` (16.0), `GridBoxPadding` (0.0).

### `[Texture]`

`invisibletexture` and friends.

### `[Water]`

Per-water-layer keys (`WaterTexture<N>`, `BumpTexture<N>`, `WaterDiffuse<N>`,
`WaterSpecular<N>`, `WaterName<N>`) where `<N>` is 1-based. `MAX_WATERLAYERS` is 15; the
engine reads `MAX_WATERLAYERS - 1` (14) of them, so the accessible layer range is 0..13.

---

## How the terrain zone map is derived (BZ1/BZ98R)

Battlezone divides the world into 128x128 zones of 10x10 m grid cells, stored row-major
from the southwest corner. The game **procedurally generates the zone map** from the TRN
`[Size]` values:

```
width  = TRN[Size].Width / 1280
depth  = TRN[Size].Depth / 1280
minX   = TRN[Size].MinX   / 1280
minZ   = TRN[Size].MinZ   / 1280
```

(The divisor 1280 = 128 cells/zone x 10 m/cell.) The resulting zone map is a 2-D array of
zone indices in row-major order from the southwest corner; zones outside the populated
region are empty (flat). The HGT, MAT and LGT companion files are expected to contain
`numZones` zones worth of data - see `HGT_FORMAT.md`, `MAT_FORMAT.md` and `LGT_FORMAT.md`.
