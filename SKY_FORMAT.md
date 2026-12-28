# Battlezone II / BZCC Atmosphere / Sky Format (`.sky`)

The atmosphere file `<name>.SKY` describes the sky, fog, sun and ambient lighting for a
sky, fog, sun and ambient lighting for a BZ2 / BZCC mission. It is a sequence of typed,
length-prefixed chunks rather than a single fixed record.

> **Sources**
> - Library: `BZMapTools/SkyFile.cs` (reverse-engineered from the BZCC `SKY_CHUNK` /
>   `SKY_INFO` structures).
> - The BZ1/BZ98R equivalent lives in the TRN `[Sky]`, `[LightningBolt]`, `[AnimatedSky]`
>   and `[Color]` sections — see `TRN_FORMAT.md` Part I.

## Legacy `.ATM` format (raw memory dump)

The older BZ2 atmosphere file `<name>.ATM` (the predecessor of `.SKY`) is **not** a chunked
container. It is a raw dump of the engine's live atmosphere globals behind an 8-byte header. The
layout below comes from the loader (`0x004FC5F0`) and saver (`0x004FC7E0`) in the August 1999
Battlezone II demo's `bzone.exe`, and accounts for all 2720 bytes. (An earlier reading as six
452-byte records was a coincidence: 2712 is divisible by 6.)

| Offset | Size | Contents | Class |
|--------|------|----------|-------|
| `0x000` | 4 | Declared file size; the loader requires `0xAA0` (2720) | `AtmFileData.DeclaredSize` |
| `0x004` | 4 | Version; the loader requires `0x00010002` | `AtmFileData.Version` |
| `0x008` | 88 | Rain | `AtmRainInfo` |
| `0x060` | 3 x 120 | Water, ground and windshield splashes | `AtmSplashInfo` |
| `0x1C8` | 16 x 28 | Local fog volumes | `AtmLocalFog` |
| `0x388` | 8 | Gap: skipped by loader and saver, may hold heap residue (`"e_select"`) | `AtmFileData.Gap` |
| `0x390` | 80 | Dome header | `AtmDomeHeader` |
| `0x3E0` | 4 x 324 | Dome lights | `AtmDomeLight` |
| `0x8F0` | 16 + 8 x 52 | Cloud header and puff geometries | `AtmCloudState`, `AtmCloudPuffGeom` |

The field-by-field layout is documented on the classes in `AtmFile.cs`. Points that are easy to
get wrong:

* `modulate` selects **additive** blending when nonzero (rain `one one`, splashes `srcalpha one`),
  otherwise `srcalpha invsrcalpha`. The engine's console calls it "MODULATE".
* In the demo `OnPeriod`, `OffPeriod` and `CutDist` have no effect, and `MaxDist` is overwritten
  with `BlockSize` after every load. Rain timing comes from the TRN `[Rain]` section.
* The splash byte at `+0x64` (`Enabled`) is written by the constructor and never read.
* Local fog uses `RadiusX` for both X and Z and ignores `RadiusZ`. Only the nearest volume in view
  is applied.
* A valid `.ATM` replaces everything the engine has read from the TRN `[Dome]` section, which holds
  the cloud-puff keys too (`Count`, `TileSize`, `Type`, `Geom%d`, ...). The TRN `[Clouds]` section
  belongs to a separate textured-cloud system that is not stored in the `.ATM`.
* The dome light objects come from `domelight0.odf` .. `domelight3.odf`. The demo's copies of
  these files say "Values are read from atm mission files".
* The file contains stale heap pointers. A writer should store 0 in them: the engine does not
  rebuild all of them.

> **Note:** the engine removed the `.ATM` reader when `.SKY` replaced it, so notes on engine
> behaviour describe the 1999 demo only.

### Structures shared with `.SKY`

The `.SKY` chunks below hold the same structures. Checked on 510 distinct BZCC `.sky` files:

| Chunk | Size | Contents |
|-------|------|----------|
| `RAIN` | 116 | The 88-byte `AtmRainInfo` layout, then apparently the TRN `[Rain]` values: `float TranPeriod`, `float ScaleFactor`, `float Color[4]`, and an int32 that is 0 or 1. `MaxDist` equals `BlockSize` in every file. |
| `SPLT` | 360 | Three `AtmSplashInfo` blocks: water, ground, windshield. |
| `FOG ` | 488 | Sixteen `AtmLocalFog` blocks (448 bytes), then 40 bytes not decoded here. |
| `DOME` | 1808 | `AtmDomeState`: dome header, four lights, cloud state. |

## Chunked `.SKY` container

The file is a sequence of chunks. It opens with a `'SKY_'` chunk whose 4-byte payload is
the file version (`0x00010000` for the current format). Every following chunk is a
`SKY_CHUNK` header:

```
SKY_CHUNK
    type   uint32   four-byte tag (e.g. 'SKY1', 'FLAG')
    len    uint32   payload size in bytes (excluding the 8-byte header)
    data   byte[len]
```

Known chunk tags:

| Tag | Payload | Meaning |
|-----|---------|---------|
| `SKY_` | int32 version | File version marker (first chunk). |
| `SKY1` | `SKY_INFO` record | The current atmosphere record (see below). |
| `SKY ` | `SKY_INFO_OLD` record | Legacy atmosphere record. |
| `FLAG` | int32 | Sky flags. |
| `DOME` | `AtmDomeState` | The sky dome, its four lights and the cloud state (1808 bytes). On disk the tag reads `EMOD`, just as `RAIN` reads `NIAR`. |
| `RAIN` | `AtmRainInfo` + 28 bytes | The rain particle block. |
| `SPLT` | 3 x `AtmSplashInfo` | The water, ground and windshield splash blocks. |
| `STAR` | particle block | The starfield block. |
| `SPRT` | particle descriptors | The sprite/particle block: a sequence of fixed-stride particle descriptors, each with a texture name. |
| `FOG ` | 16 x `AtmLocalFog` + 40 bytes | The local fog volumes. |
| `MIRR` | float | The mirror block (a single mirror factor). |
| `WATR` | colour + floats | The water block (water colour and scale factors). |
| `BOLT` | raw | The lightning-bolt block. |
| `ENV_` | fixed string | The environment texture name. |
| `ENVC` | 4 floats | The environment colour. |

Tag bytes are stored little-endian, so a tag such as `SKY_` appears on disk as the bytes
`5F 59 4B 53` (read back as the four ASCII characters `_YKS` in file order). The parser matches
tags **endian-agnostically** — both byte orders of every known tag resolve to the same kind — so a
chunk is recognised regardless of how its tag bytes were written.

Unknown tags are preserved as raw chunks (`SkyData.OtherChunks`) so callers can interpret them.

## The `SkyData` tree

`SkyFile.Read` also populates `SkyFile.Data`, a structure-first view of the file: a tree of decoded
sub-structures rather than a flat list of blobs. This is the usable form the StrataView editor presents:

* `Version`, `Info` (`SKY_INFO`), `InfoOld` (`SKY_INFO_OLD`), `Flags`
* `Dome` (`DomeInfo`: `MeshName`, `Color`, `Height`, `Raw`)
* `Rain`, `Splash`, `Stars` (`ParticleSystem`: `BlockSize`, `StringGrids`, `BeadCount`, `BeadWidth`, `BeadHeight`, `BeadSpeed`, `Color`, `TextureName`, `Modulate`, `StringAngle`, `OnPeriod`, `OffPeriod`, `MinDist`, `CutDist`, `MaxDist`)
* `Sprites` (a list of `ParticleSystem`, one per descriptor in the `SPRT` block)
* `Fog` (`FogInfo.Samples`), `Mirror` (`MirrorInfo.Factor`), `Water` (`WaterInfo`), `Bolt` (`BoltInfo`)
* `EnvironmentTexture` (`ENV_`), `EnvironmentColor` (`ENVC`)
* `OtherChunks` (every unrecognised chunk, verbatim)

For a legacy `.ATM` the rain block is also mirrored into `Data.Rain`; the full contents are in
`SkyFile.Atm`.

## SKY_INFO record (`'SKY1'`)

The atmosphere record. Fields, in order (the reader is lenient: tail fields are only read
when the payload is large enough, so older/shorter records stop early):

| Field | Type | Notes |
|-------|------|-------|
| `FogColor` | ColorValue (4 floats) | Fog colour. |
| `FogStart` | float | Fog start distance. |
| `FogEnd` | float | Fog end distance. |
| `VisibilityRange` | float | Maximum visibility range. |
| `SunPeriod` | float | Sun cycle period. |
| `SunAngle` | float | Sun angle. |
| `SunAngleR` | float | Sun angle rate. |
| `SunVelocR` | float | Sun velocity rate. |
| `SunColor` | ColorValue (4 floats) | Sun colour. |
| `AmbientColor` | ColorValue (4 floats) | Ambient light colour. |
| `SkyType` | int32 | Sky rendering type. |
| `SkyHeight` | float | Sky dome height. |
| `SkyTextureName` | 32-byte fixed string | NUL-terminated sky texture name. |
| `SkyColor` | 4 bytes | Engine `Color` (b, g, r, a). |
| `SkyModulate` | int32 | Sky modulation flag. |
| `SunTextureName` | 32-byte fixed string | NUL-terminated sun texture name. |
| `USpeed` / `VSpeed` | 2 floats | Sky texture scroll speeds. |
| `TileSize` | float | Sky texture tile size. |
| `SkyFlags` | int32 | Sky flags. |
| `PlanetDistance` / `PlanetAzim` | 2 floats | Planet backdrop placement. |
| `FogBreak` | float | Fog break height. |
| `SunSize` | float | Sun sprite size. |
| `SunDistance` | float | Sun distance. |
| `FloatDummy` | float | Padding. |
| `IntDummy` | 4 x int32 | Padding. |

`ColorValue` is four single-precision components (r, g, b, a). The engine's `Color`
field is four raw bytes stored as (b, g, r, a).

## Library

`SkyFile` (`Bz2SkyFile` namespace) reads and writes the file. `Chunks` preserves every
raw chunk; `Info` (the parsed `SKY_INFO`) and `SkyFlags` are populated when the recognised
tags are present. `WriteChunks(stream)` / `Write(path)` serialize; `SkyFile.Read(...)`
parses. The reader stops cleanly on a truncated chunk header or payload. `SkyFile.Read` also
detects the legacy `.ATM` format (see above): `IsAtm` is then true and `Atm` holds the
`AtmFileData` parsed by `AtmFile`.
