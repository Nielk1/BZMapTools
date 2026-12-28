# Battlezone II Legacy Atmosphere Format (`.atm`)

The legacy BZ2 atmosphere file `<name>.ATM` is the **predecessor** of the chunked
`.SKY` file described in [`SKY_FORMAT.md`](SKY_FORMAT.md). It is **not** a chunked
container: it is a raw dump of the engine's live atmosphere globals behind an 8-byte header.
The layout below comes from the loader (`0x004FC5F0`) and saver (`0x004FC7E0`) in the August 1999
Battlezone II demo's `bzone.exe`, and accounts for all 2720 bytes. (An earlier reading as six
452-byte records was a coincidence: 2712 is divisible by 6.)

> **Sources**
> - Library: `BZMapTools/AtmFile.cs` (`Bz2AtmFile` namespace), which parses and writes the file
>   on its own; the `.SKY` parser only detects and forwards legacy `.ATM` bytes to it.
> - The chunked `.SKY` successor is documented in [`SKY_FORMAT.md`](SKY_FORMAT.md); the BZ2/BZCC
>   TRN sections that overlap (`[Rain]`, `[Dome]`, `[Clouds]`, `[NormalView]`, `[World]`) are in
>   [`TRN_FORMAT.md`](TRN_FORMAT.md) Part II.

## File layout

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
  with `BlockSize` after every load. Rain timing comes from the TRN `[Rain]` section — see
  [`TRN_FORMAT.md`](TRN_FORMAT.md) Part II.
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

## Relationship to the `.SKY` chunks

The chunked `.SKY` file ([`SKY_FORMAT.md`](SKY_FORMAT.md)) carries the same engine structures in
its chunks, so the two formats overlap heavily. Checked on 510 distinct BZCC `.sky` files:

| `.SKY` chunk | Size | Contents |
|--------------|------|----------|
| `RAIN` | 116 | The 88-byte `AtmRainInfo` layout, then apparently the TRN `[Rain]` values: `float TranPeriod`, `float ScaleFactor`, `float Color[4]`, and an int32 that is 0 or 1. `MaxDist` equals `BlockSize` in every file. |
| `SPLT` | 360 | Three `AtmSplashInfo` blocks: water, ground, windshield. |
| `FOG ` | 488 | Sixteen `AtmLocalFog` blocks (448 bytes), then 40 bytes not decoded here. |
| `DOME` | 1808 | `AtmDomeState`: dome header, four lights, cloud state. |

The classes modelling those structures (`AtmRainInfo`, `AtmSplashInfo`, `AtmLocalFog`,
`AtmDomeState`, ...) live in `AtmFile.cs` and describe the `.ATM` layout; the `.SKY` parser decodes
the same engine data from its own chunk payloads, with the field order adapted per chunk. The two
parsers are independent: `SkyFile.Read` does **not** accept legacy `.ATM` bytes and `AtmFile.Read`
does not accept chunked `.SKY` bytes — the extensions are the discriminator.

## Library

`AtmFile` (`Bz2AtmFile` namespace) reads and writes the file independently of `SkyFile`:

* `AtmFile.IsAtm(data)` — detects the legacy format (an 8-byte header whose declared size is
  `0xAA0`); a chunked `.SKY` begins with the `'SKY_'` magic and is correctly reported as not-ATM.
* `AtmFile.Read(path)` / `AtmFile.Read(data)` / `AtmFile.Parse(data)` — parse into `AtmFileData`.
* `AtmFile.ToBytes(file)` / `AtmFile.Write(stream, file)` — serialize back out, byte for byte.

`AtmFileData` is the container: `DeclaredSize`, `Version`, `Rain` (`AtmRainInfo`),
`Splashes` (3 x `AtmSplashInfo`), `LocalFogs` (16 x `AtmLocalFog`), the 8-byte `Gap` and
`Dome` (`AtmDomeState`). `TotalSize` is the computed on-disk length.
