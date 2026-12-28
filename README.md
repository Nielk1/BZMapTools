# BZMapTools

File type handlers and format documentation for the map data files of the Battlezone game
series. Each format is parsed by a dedicated class and documented in its own Markdown file.

## Formats

| Format | Game(s) | Document | Parser |
|--------|---------|----------|--------|
| **TER** | BZ2 / BZCC | [TER_FORMAT.md](TER_FORMAT.md) | `TerFile.cs` |
| **TRN** | BZ1 / BZ98R | [TRN_FORMAT.md](TRN_FORMAT.md) (Part I) | `Trn1File.cs` |
| **TRN** | BZ2 / BZCC | [TRN_FORMAT.md](TRN_FORMAT.md) (Part II) | `Trn2File.cs` |
| **WAT** | BZ2 / BZCC | [WAT_FORMAT.md](WAT_FORMAT.md) | `WatFile.cs` |
| **SKY** | BZ2 / BZCC | [SKY_FORMAT.md](SKY_FORMAT.md) | `SkyFile.cs` |
| **ATM** | BZ2 (legacy) | [ATM_FORMAT.md](ATM_FORMAT.md) | `AtmFile.cs` |
| **HGT** | BZ1 / BZ98R | [HGT_FORMAT.md](HGT_FORMAT.md) | `HgtFile.cs` |
| **MAT** | BZ1 / BZ98R | [MAT_FORMAT.md](MAT_FORMAT.md) | `MatFile.cs` |
| **LGT** | BZ1 / BZ98R | [LGT_FORMAT.md](LGT_FORMAT.md) | `LgtFile.cs` |
| **HG2** | BZ98R | [HG2_FORMAT.md](HG2_FORMAT.md) | `Hg2File.cs` |

The zoned terrain companion files (HGT / MAT / LGT / HG2) share a common `ZoneFile<T>`
generic base (`ZoneFile.cs`).

> **BZN files are intentionally omitted.** The BZN Map format is handled by the far more
> complex [BZNTools](https://github.com/Nielk1/BZNTools), so this library does not duplicate
> its documentation or parsers.

## Namespaces

* `Bz2TerFile` — TER terrain (BZ2 / BZCC)
* `Bz1TrnFile` — BZ1 / BZ98R TRN mission configuration
* `Bz2TrnFile` — BZ2 / BZCC TRN mission configuration
* `Bz2WatFile` — WAT water layers
* `Bz2SkyFile` — SKY atmosphere
* `Bz2AtmFile` — legacy BZ2 ATM atmosphere (the predecessor of SKY)
* `Bz2ZoneFile` — zoned terrain companion files (HGT / MAT / LGT / HG2)
