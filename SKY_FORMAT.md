# Battlezone II / BZCC Atmosphere / Sky Format (`.sky`)

The atmosphere file `<name>.SKY` describes the sky, fog, sun and ambient lighting for a
sky, fog, sun and ambient lighting for a BZ2 / BZCC mission. It is a sequence of typed,
length-prefixed chunks rather than a single fixed record.

> **Sources**
> - Library: `BZMapTools/SkyFile.cs` (reverse-engineered from the BZCC `SKY_CHUNK` /
>   `SKY_INFO` structures).
> - The BZ1/BZ98R equivalent lives in the TRN `[Sky]`, `[LightningBolt]`, `[AnimatedSky]`
>   and `[Color]` sections — see `TRN_FORMAT.md` Part I.

## Legacy `.ATM` format (naked fixed-size records)

The older BZ2 atmosphere file `<name>.ATM` (the predecessor of `.SKY`, referenced in the
engine as the "previous version ATM file") is **not** a chunked container. It is a naked,
fixed-size binary block:

```
offset  size  meaning
0       4     declared file size (int32; equals the total file length)
4       4     file version (int32; 0x00010002 in the samples)
8       452   record 0 — the engine's RainInfoOld (rain block)
460     452   record 1 — (sky/fog subsystem; layout not fully recoverable)
912     452   record 2 — (dome/stars subsystem; layout not fully recoverable)
...           further 452-byte records (6 total in the samples => 8 + 6*452 = 2720 bytes)
```

The sample `.ATM` files are all exactly **2720 bytes** = 8 (header) + 6 × 452 (records).
The 452-byte record size equals `sizeof(RainInfoOld)`. `SkyFile.Read` detects this format
automatically (first int32 == file length and the magic at offset 4 is not `'SKY_'`) and
exposes:

* `IsAtm` — true for the legacy naked-record format.
* `AtmDeclaredSize` / `AtmVersion` — the 8-byte header.
* `AtmRain` — the parsed `RainInfoOld` (record 0), with fields `BlockSize`, `StringGrids`,
  `BeadCount`, `BeadWidth`, `BeadHeight`, `BeadSpeed`, `BeadColor`, `TextureName`,
  `Modulate`, `StringAngle`, `OnPeriod`, `OffPeriod`, `MinDist`, `CutDist`, `MaxDist`.
* `AtmRecords` — every 452-byte record as raw bytes (the remaining records hold the other
  atmosphere subsystems — sky/fog/bolt/dome/stars/water — whose exact layout is not
  recoverable from the samples alone, so they are surfaced verbatim).

> **Note:** the engine removed the `.ATM` reader when `.SKY` replaced it (see the
> `SKY_INFO_OLD` / `RainInfoOld` / `BOLT_INFO_OLD` structs in `LocalFog.h`, marked
> "REMOVE THIS STRUCTURE WHEN ALL THE ATM FILES ARE KILLED"). The record layout above was
> reverse-engineered from the sample files; only record 0 (`RainInfoOld`) is fully decoded.

### Record 0 is a composite of four particle-system descriptors

Cross-referencing `dmpluto01.atm` against its same-named `dmpluto01.SKY` pair shows that
record 0 (the 452-byte "rain" record) is **not a single `RainInfoOld`** but a composite of
**four** particle-system descriptors, each carrying a 32-byte texture name. The four texture
names appear at record offsets 28, 124, 244 and 364:

| Offset | Texture name | Meaning (inferred) |
|--------|--------------|--------------------|
| 28 | `lightflare.tga` | rain beads (the `RainInfoOld` head) |
| 124 | `wasplat.tga` | water-splash particles |
| 244 | `gsplat.tga` | ground-splash particles |
| 364 | `raindrop.tga` | raindrop sprite (a 4th splash variant) |

Every sample `.ATM` (`demo01`, `dmpluto01`, `strattest`, `test`) has this identical leading
pattern (`00 00 48 42 10 00 00 00 06 00 00 00 cd cc 4c 3e` = blockSize 50, stringGrids 16,
beadCount 6, beadWidth 0.2) and the same four texture names in the same positions — the only
variation is the 4th name (`strattest.atm` uses `wsplat.tga` where the others use
`raindrop.tga`). The leading 80 bytes of record 0 match the leading 80 bytes of the SKY file's
`RAIN` chunk byte-for-byte, confirming record 0's head is the old `RainInfoOld` and the SKY
`RAIN` chunk is the new `RainInfo` (a shorter 116-byte struct whose trailing fields differ).

### Records 1–5 are zeroed placeholders

In `dmpluto01.atm`, records 1–5 contain almost no non-zero bytes (record 1 holds a repeating
`-1.0f` pattern and the string `e_select`; records 2–5 are essentially empty). They are
placeholder slots for atmosphere subsystems this map does not use. The meaningful atmosphere
content of the pair lives in record 0 (particles) and, in the `.SKY`, in the separate
`DOME` / `RAIN` / `SPLT` / `FOG ` / `MIRR` / `STAR` / `SPRT` / `WATR` / `BOLT` / `ENV_`
chunks.

> **Note:** the engine removed the `.ATM` reader when `.SKY` replaced it (see the
> `SKY_INFO_OLD` / `RainInfoOld` / `BOLT_INFO_OLD` structs in `LocalFog.h`, marked
> "REMOVE THIS STRUCTURE WHEN ALL THE ATM FILES ARE KILLED"). The record layout above was
> reverse-engineered from the sample files; only record 0 (`RainInfoOld`) is fully decoded.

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
| `EMOD` | dome module | The environment/dome module: a four-byte colour, the dome mesh name (e.g. `plutodome.xsi`) and trailing lighting fields. |
| `RAIN` | particle block | The rain particle block (matches the engine's `RainInfoOld` layout). |
| `SPLT` | particle block | The splash particle block. |
| `STAR` | particle block | The starfield block. |
| `SPRT` | particle descriptors | The sprite/particle block: a sequence of fixed-stride particle descriptors, each with a texture name. |
| `FOG ` | float array | The fog block (fog-density samples). |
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

The legacy `.ATM` format converts into the same `SkyData` tree at load time (best effort): record 0
(`RainInfoOld`) becomes `Data.Rain`, so an ATM and a SKY present the same shape downstream.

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
detects the legacy naked-record `.ATM` format (see above) and populates `IsAtm`,
`AtmDeclaredSize`, `AtmVersion`, `AtmRain` and `AtmRecords`.
