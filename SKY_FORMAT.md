# Battlezone II / BZCC Atmosphere / Sky Format (`.sky`)

The atmosphere file `<name>.SKY` describes the sky, fog, sun and ambient lighting for a
sky, fog, sun and ambient lighting for a BZ2 / BZCC mission. It is a sequence of typed,
length-prefixed chunks rather than a single fixed record.

> **Sources**
> - Library: `BZMapTools/SkyFile.cs` (reverse-engineered from the BZCC `SKY_CHUNK` /
>   `SKY_INFO` structures).
> - The BZ1/BZ98R equivalent lives in the TRN `[Sky]`, `[LightningBolt]`, `[AnimatedSky]`
>   and `[Color]` sections — see `TRN_FORMAT.md` Part I.
> - The legacy `.ATM` predecessor of `.SKY` has its own document: [`ATM_FORMAT.md`](ATM_FORMAT.md),
>   parsed independently by `AtmFile.cs`. `SkyFile.Read` does not accept `.ATM` bytes.

## Legacy `.ATM` format (raw memory dump)

The older BZ2 atmosphere file `<name>.ATM` (the predecessor of `.SKY`) is documented in full in
[`ATM_FORMAT.md`](ATM_FORMAT.md): it is a raw dump of the engine's live atmosphere globals behind
an 8-byte header (2720 bytes / `0xAA0`, version `0x00010002`), parsed by `AtmFile.cs`
(`Bz2AtmFile` namespace). It is a separate container from the chunked `.SKY` described here and is
parsed by its own class; `SkyFile.Read` does not accept it.

The `.SKY` chunks below carry the same engine data the `.ATM` dumps (rain, splash, local fog, dome
state), in the same field order for the blocks that match the engine structs. See
[`ATM_FORMAT.md`](ATM_FORMAT.md) for the `.ATM` layout table and the engine-behaviour notes.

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
| `DOME` | `AtmDomeState` | The sky dome, its four lights and the cloud state (1808 bytes). On disk the tag reads `EMOD`, just as `RAIN` reads `NIAR`. These structures are shared with the legacy `.ATM` — see [`ATM_FORMAT.md`](ATM_FORMAT.md). |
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
detects the legacy `.ATM` format (see [`ATM_FORMAT.md`](ATM_FORMAT.md)): `IsAtm` is then true
and `Atm` holds the `AtmFileData` parsed by `AtmFile`.
