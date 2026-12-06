# Battlezone `.ter` Terrain File Format

This document describes the on-disk structure of Battlezone terrain (`.ter`) files,
field by field, per version, and cross-references three things for every piece of
data:

1. **What the file contains** (bytes on disk, in order).
2. **What the engines do with it** (BZCC known behaviour; BZ2 suspected behaviour).
3. **What this library does with it** (reads / writes / ignores it).

> **Sources**
> - Game: the **BZCC (remaster)** engine's terrain load/save behaviour, reverse-engineered
>   from the on-disk layout and what the engine reads / skips / regenerates. Behaviour of
>   the original **BZ2** engine is only **suspected** where marked.
> - Library: `BZMapTools/TerFile.cs` (`ReadData`, `ReadCluster*`, `WriteData`,
>   `WriteClusterData`, `ReadClusterTruncateFlags`).
>
> BZCC **always writes v6** and **reads v0–v6**.
> The library supports **v0–v6** (it throws on anything higher).

---

## 1. Version overview

| Version | Family   | Cluster size | On load in BZCC …                           | In-memory result      |
|---------|----------|--------------|---------------------------------------------|-----------------------|
| 0       | BZ2      | 4×4          | reads, then **upsamples ×4** to 16×16       | 16×16 per cluster     |
| 1       | BZ2      | 4×4          | reads, then **upsamples ×4** to 16×16       | 16×16 per cluster     |
| 2       | BZ2      | 4×4          | reads, then **upsamples ×4** to 16×16       | 16×16 per cluster     |
| 3       | BZ2      | 4×4          | reads, then **upsamples ×4** to 16×16       | 16×16 per cluster     |
| 4       | BZCC     | 16×16        | reads directly (fixed block)                | 16×16 per cluster     |
| 5       | BZCC     | 16×16        | reads directly (per-value compressed)       | 16×16 per cluster     |
| 6       | BZCC     | 16×16        | reads directly (per-value compressed)       | 16×16 per cluster     |

**File-level overview** — a `.ter` file is a (header-less or headed) sequence of
fixed-layout clusters (byte offsets shown):

```mermaid
packet
    title: ".ter file (v1–v6) — byte offsets; v0 has no header, just the cluster data"
    0-3: "magic (u32) — 0x52524554 'TERR'"
    4-7: "version (u32) — bit 31: draft compression"
    8-9: "GridMinX (i16)"
    10-11: "GridMinZ (i16)"
    12-13: "GridMaxX (i16)"
    14-15: "GridMaxZ (i16)"
    16-255: "cluster data — variable length, row-major cluster stream (see §3)"
```

> Clusters are stored **row-major** — outer loop over the Z axis, inner loop over X
> (left → right across each row, then down the rows) — see `ReadData` / `WriteData`
> in `TerFile.cs`.

*BZ2* = the original **Battlezone 2**; *BZCC* = the remaster **Battlezone Combat
Commander** (the number was dropped and the subtitle brought into the main name, hence
the abbreviation). All load-behaviour statements in this document are **BZCC
observations** (that is the engine this library targets); where the original BZ2 engine
is believed to behave differently — notably the stored v0–v3 normals and cell bytes — it
is marked **suspected**.

BZ2 (v0–v3) is a **low-resolution** format: the on-disk cluster is 4×4 and is
**upsampled** to the engine's native 16×16 using a polyphase kernel when loaded
in BZCC.

BZCC (v4–v6) is the **native-resolution** format: the on-disk cluster is already
16×16, no upsampling.

There are **two more legacy families** that BZCC also loads but which are **not
part of this library** (no `TERR` header):

* **BZ1** – 128-grid HGT zones.
* **BZ98R / HG2** – zoned height data with its own zone file header.

Both are height-only legacy maps; they have no color/alpha/cell/layer info and are
out of scope for this library.

---

## 2. File header

| Version | Bytes (little-endian) |
|---------|-----------------------|
| **v0**  | *No header at all.* No magic, no version, no bounds. The map size is derived from the file length (each v0 cluster is exactly **254** bytes). |
| **v1–v6**| `UInt32 magic = 0x52524554` (file bytes read as `'T' 'E' 'R' 'R'`) · `UInt32 version` · `Int16 GridMinX` · `Int16 GridMinZ` · `Int16 GridMaxX` · `Int16 GridMaxZ` |

> The byte layout is shown in the §1 file-level packet diagram (20 bytes, little-endian).


> BZCC writes this magic as the C multi-char constant **`'RRET'`**, which equals
> the same `0x52524554` (first char is the most-significant byte); little-endian on
> disk the four bytes are "TERR". The library matches it with `ReadUInt32() == 0x52524554`.

* The **high bit of the version word** is a **draft compression flag**
  (`0x80000000`). When set, the cluster stream after the header is a self-describing
  compressed container rather than raw cluster bytes. **No codec is implemented yet**
  in either the library or this doc — reading such a file throws
  `NotSupportedException`.
* `Width = GridMaxX - GridMinX`, `Height = GridMaxZ - GridMinZ`. For v0–v3 these are
  multiples of 4 (cluster = 4); for v4–v6 multiples of 16 (cluster = 16).
* The BZ2 engine takes the actual map size from the **mission data**; the grid bounds
  in the header are what this library and the file agree on.

> ⚠️ v0 has **no** header, so the library cannot tell v0 apart from a corrupt file by
> magic. It derives the grid from `floor(sqrt(filesize / 254))`.

---

## 3. Per-cluster data layout (in file order)

Legend:  
**H** Height,  
**N** Normal,  
**C** Color,  
**A₀…A₃** Alpha (layers 1–3 are real, layer 0 is skipped legacy data),  
**T** legacy per-layer Tile bytes (v0–v2),  
**CL** Cell type,  
**BV** v2 "cluster build value",  
**I** Info word,  
**F** v5+ truncate flags,  
**LC** LayerConfig.

**How to read the packet diagrams** (one per version below): boxes are on-disk blocks
in file order; the range numbers are **byte offsets** within the cluster. A box with no
annotation is read and used by BZCC. Annotated boxes: "BZCC regenerates / BZ2 suspected"
= BZCC skips it and recomputes it from the heightfield, while the original BZ2 is
**suspected** to load and use it; "skipped, unused" = BZCC does not use it at all.

### v0 (BZ2, 4×4, expanded 5×5 blocks)

| # | Block | On-disk size | BZCC (load) | Library |
|---|-------|--------------|------|---------|
| 1 | H (4×4 + shared 5th row/col) | 5×5×`short` | **read** (4×4) | read |
| 2 | N | 5×5×`byte` | **skipped** (BZCC regenerates; BZ2 suspected loaded) | read |
| 3 | C (4×4 + shared) | 5×5×RGB | **read** (4×4) | read |
| 4 | A₀ (layer-0 alpha slot) | 5×5×`byte` | **skipped** (unused by BZCC) | skipped |
| 5 | A₁ | 5×5×`byte` | read | read |
| 6 | A₂ | 5×5×`byte` | read | read |
| 7 | A₃ | 5×5×`byte` | read | read |
| 8 | T (4 × `byte`) | 4 | **read low nybble only** (high nybble ignored) | read low nybble → `Info` |
| — | *no cell, no Info, no LC* | | | |

> v0 has **no cell data at all** (the cell block is only present from v1 onward).

```mermaid
packet
    title: "v0 cluster — 254 bytes"
    0-49: "H height — 5×5 s16 (50 B)"
    50-74: "N normal — 5×5 u8 · BZCC regenerates / BZ2 suspected"
    75-149: "C color — 5×5 RGB (75 B)"
    150-174: "A₀ alpha0 — 5×5 u8 · skipped, unused"
    175-199: "A₁ alpha — 5×5 u8 (25 B)"
    200-224: "A₂ alpha (25 B)"
    225-249: "A₃ alpha (25 B)"
    250-253: "T tile — 4 × u8 (low nybble → Info)"
```

> v0 cluster total: **254 B** — which is why a headerless v0 map's grid can be derived
> from `floor(sqrt(filesize / 254))`.

### v1 (BZ2, 4×4, expanded 5×5 blocks)

| # | Block | On-disk size | BZCC (load) | Library |
|---|-------|--------------|------|---------|
| 1 | H | 5×5×`short` | read (4×4) | read |
| 2 | N | 5×5×`byte` | **skipped** (BZCC regenerates; BZ2 suspected loaded) | read |
| 3 | C | 5×5×RGB | read (4×4) | read |
| 4 | A₀ | 5×5×`byte` | **skipped** (unused by BZCC) | skipped |
| 5 | A₁ | 5×5×`byte` | read | read |
| 6 | A₂ | 5×5×`byte` | read | read |
| 7 | A₃ | 5×5×`byte` | read | read |
| 8 | T (4 × `byte`) | 4 | **read low nybble only** | read → `Info` |
| 9 | CL (cell) | 5×5×`byte` | **skipped** (BZCC regenerates; BZ2 suspected loaded) | read (4×4) |

```mermaid
packet
    title: "v1 cluster — 279 bytes"
    0-49: "H height — 5×5 s16 (50 B)"
    50-74: "N normal — 5×5 u8 · BZCC regenerates / BZ2 suspected"
    75-149: "C color — 5×5 RGB (75 B)"
    150-174: "A₀ alpha0 — 5×5 u8 · skipped, unused"
    175-199: "A₁ alpha — 5×5 u8 (25 B)"
    200-224: "A₂ alpha (25 B)"
    225-249: "A₃ alpha (25 B)"
    250-253: "T tile — 4 × u8 (low nybble → Info)"
    254-278: "CL cell — 5×5 u8 · BZCC regenerates / BZ2 suspected"
```

> v1 cluster total: **279 B**.

### v2 (BZ2, 4×4, expanded 5×5 blocks)

| # | Block | On-disk size | BZCC (load) | Library |
|---|-------|--------------|------|---------|
| 1 | H | 5×5×`short` | read (4×4) | read |
| 2 | N | 5×5×`byte` | **skipped** (BZCC regenerates; BZ2 suspected loaded) | read |
| 3 | C | 5×5×RGB | read (4×4) | read |
| 4 | A₀ | 5×5×`byte` | **skipped** (unused by BZCC) | skipped |
| 5 | A₁ | 5×5×`byte` | read | read |
| 6 | A₂ | 5×5×`byte` | read | read |
| 7 | A₃ | 5×5×`byte` | read | read |
| 8 | T (4 × `byte`) | 4 | **read low nybble only** | read → `Info` |
| 9 | CL (cell) | 5×5×`byte` | **skipped** (BZCC regenerates; BZ2 suspected loaded) | read (4×4) |
| 10 | **BV** "cluster build value" | 1 | **skipped** (unused by BZCC) | writes `0` |

```mermaid
packet
    title: "v2 cluster — 280 bytes"
    0-49: "H height — 5×5 s16 (50 B)"
    50-74: "N normal — 5×5 u8 · BZCC regenerates / BZ2 suspected"
    75-149: "C color — 5×5 RGB (75 B)"
    150-174: "A₀ alpha0 — 5×5 u8 · skipped, unused"
    175-199: "A₁ alpha — 5×5 u8 (25 B)"
    200-224: "A₂ alpha (25 B)"
    225-249: "A₃ alpha (25 B)"
    250-253: "T tile — 4 × u8 (low nybble → Info)"
    254-278: "CL cell — 5×5 u8 · BZCC regenerates / BZ2 suspected"
    279: "BV build — u8 · skipped, vestigial"
```

> v2 cluster total: **280 B**.

### v3 (BZ2, 4×4, raw blocks)

| # | Block | On-disk size | BZCC (load) | Library |
|---|-------|--------------|------|---------|
| 1 | H | 4×4×`short` | read | read |
| 2 | N | 4×4×`byte` | **skipped** (BZCC regenerates; BZ2 suspected loaded) | read |
| 3 | C | 4×4×RGB | read | read |
| 4 | A₁ | 4×4×`byte` | read | read |
| 5 | A₂ | 4×4×`byte` | read | read |
| 6 | A₃ | 4×4×`byte` | read | read |
| 7 | CL (cell) | 4×4×`byte` | **skipped** (BZCC regenerates; BZ2 suspected loaded) | read |
| 8 | **I** Info word | 4 | **read** | read |

> v3 is the first version with an **Info word** (tile indices + visibility + owner +
> build type) and the first with **no** layer-0 alpha slot and **no** legacy Tile bytes.

```mermaid
packet
    title: "v3 cluster — 164 bytes"
    0-31: "H height — 4×4 s16 (32 B)"
    32-47: "N normal — 4×4 u8 · BZCC regenerates / BZ2 suspected"
    48-95: "C color — 4×4 RGB (48 B)"
    96-111: "A₁ alpha (16 B)"
    112-127: "A₂ alpha (16 B)"
    128-143: "A₃ alpha (16 B)"
    144-159: "CL cell — 4×4 u8 · BZCC regenerates / BZ2 suspected"
    160-163: "I info word (u32)"
```

> v3 cluster total: **164 B**.

### v4 (BZCC, 16×16, fixed blocks)

| # | Block | On-disk size | BZCC (load) | Library |
|---|-------|--------------|------|---------|
| 1 | H | 16×16×`float` | read | read |
| 2 | C | 16×16×RGB | read | read |
| 3 | A₁ | 16×16×`byte` | read | read |
| 4 | A₂ | 16×16×`byte` | read | read |
| 5 | A₃ | 16×16×`byte` | read | read |
| 6 | CL (cell) | 16×16×`byte` | **read** | read |
| 7 | **I** Info word | 4 | read | read |

> v4 has **no** truncate flags and **no** LayerConfig. Cell **is** read (not
> regenerated) from v4 onward.

```mermaid
packet
    title: "v4 cluster — 2816 bytes"
    0-1023: "H height — 16×16 f32 (1024 B)"
    1024-1791: "C color — 16×16 RGB (768 B)"
    1792-2047: "A₁ alpha (256 B)"
    2048-2303: "A₂ alpha (256 B)"
    2304-2559: "A₃ alpha (256 B)"
    2560-2815: "CL cell (256 B)"
    2816-2819: "I info word (u32)"
```

> v4 cluster total: **2 816 B**.

### v5 (BZCC, 16×16, per-value compressed)

| # | Block | On-disk size | BZCC (load) | Library |
|---|-------|--------------|------|---------|
| 1 | **F** truncate flags | 1 | read | read |
| 2 | H | 16×16×`float` **or** 1×`float` | read | read |
| 3 | C | 16×16×RGB **or** 3 | read | read |
| 4 | A₁ | 16×16×`byte` **or** 1 | read | read |
| 5 | A₂ | 16×16×`byte` **or** 1 | read | read |
| 6 | A₃ | 16×16×`byte` **or** 1 | read | read |
| 7 | CL | 16×16×`byte` **or** 1 | read | read |
| 8 | **I** Info word | 4 | read | read |

```mermaid
packet
    title: "v5 cluster — 16–2821 bytes (ranges below assume every block is full)"
    0: "F truncate flags (u8) — one bit per block: full or single value"
    1-1024: "H height — 16×16 f32 or 1×f32 (F bit 0)"
    1025-1792: "C color — 16×16 RGB or 1×RGB (F bit 1)"
    1793-2048: "A₁ alpha — 256×u8 or 1×u8 (F bit 2)"
    2049-2304: "A₂ alpha (F bit 3)"
    2305-2560: "A₃ alpha (F bit 4)"
    2561-2816: "CL cell — 256×u8 or 1×u8 (F bit 5)"
    2817-2820: "I info word (u32)"
```

> Each data block is either one uniform value or the full 16×16 grid — chosen per-block
> by `F` (decision flow in §4 "Truncate flags"). v5 cluster size: **16 B** (all uniform)
> to **2 821 B** (all full).

### v6 (BZCC, 16×16, per-value compressed) = v5 + LayerConfig

| # | Block | On-disk size | BZCC (load) | Library |
|---|-------|--------------|------|---------|
| 1 | **F** truncate flags | 1 | read | read |
| 2 | H | 16×16×`float` **or** 1×`float` | read | read |
| 3 | C | 16×16×RGB **or** 3 | read | read |
| 4 | A₁ | 16×16×`byte` **or** 1 | read | read |
| 5 | A₂ | 16×16×`byte` **or** 1 | read | read |
| 6 | A₃ | 16×16×`byte` **or** 1 | read | read |
| 7 | CL | 16×16×`byte` **or** 1 | read | read |
| 8 | **I** Info word | 4 | read | read |
| 9 | **LC** LayerConfig | 4 | read | read |

```mermaid
packet
    title: "v6 cluster — 20–2825 bytes (ranges below assume every block is full)"
    0: "F truncate flags (u8) — one bit per block: full or single value"
    1-1024: "H height — 16×16 f32 or 1×f32 (F bit 0)"
    1025-1792: "C color — 16×16 RGB or 1×RGB (F bit 1)"
    1793-2048: "A₁ alpha — 256×u8 or 1×u8 (F bit 2)"
    2049-2304: "A₂ alpha (F bit 3)"
    2305-2560: "A₃ alpha (F bit 4)"
    2561-2816: "CL cell — 256×u8 or 1×u8 (F bit 5)"
    2817-2820: "I info word (u32)"
    2821-2824: "LC layer config (4 × u8)"
```

> v6 cluster size: **20 B** (all blocks uniform) to **2 825 B** (all blocks full).

---

## 4. Field details

### Height
* v0–v3: `short` (16-bit), one per grid. v0–v2 store a **5×5** block (the 5th row &
  column are the first row/column of the *next* cluster, shared to avoid cracks); the
  BZCC reads the inner 4×4. v3 stores a raw 4×4.
  * **Write rule for the 5th row/column:** emit the *neighbouring* cluster's first
    row/column (global grid coord `x+4` / `y+4`). For the rightmost column of clusters
    there is no neighbour to the right, so the 5th **column** clamps to the cluster's
    own last valid column (col 3); likewise the 5th **row** clamps for the bottommost
    row of clusters. (i.e. edge clusters re-use their own last valid vertex.)
In the expanded 5×5 block the **5th column** is the first column of the cluster to
the *right*, and the **5th row** the first row of the cluster *below* — shared
vertices, so mesh seams don't crack. On the rightmost/bottommost clusters there is no
neighbour, so those clamp to the cluster's own last valid vertex (col 3 / row 3).

* v4–v6: `float`, 16×16. The **save** path quantizes to 0.001 precision
  (`floorf(h*1000+0.5)/1000`).
* Used to build the heightfield mesh. **Never regenerated** — it is the source of truth.

### Normal (stored byte normal) — **BZCC regenerates; BZ2 suspected loaded**
* Present on disk for v0–v3 (5×5 for v0–v2, 4×4 for v3).
* **BZCC (remaster) — known, observed:** always skips the stored byte normal on load and **regenerates normals from the heightfield**
  using a 6-neighbour triangle-normal average. It never reads the stored byte normal.
* **BZ2 (original) — suspected:** when BZ2 itself loads a BZ2-family TER it is believed
  to **load and use** the stored byte normal — *suspected loaded in BZ2, regenerated in
  BZCC*. No BZ2 code was reviewed to confirm.
* **This library does read and write it** (so a BZ2 file round-trips byte-for-byte).
* v4–v6 have **no** normal block at all.

### Color (RGB)
* One `byte` R, G, B per grid. v0–v2: 5×5 (inner 4×4 read); v3: 4×4; v4–v6: 16×16.
* Vertex diffuse color for the terrain mesh. **Read and used** by BZCC.

### Alpha (layers 1–3)
* There are **4 texture layers** (`TILE_LAYERS == 4`) but only **3 alpha maps**
  (`TILE_LAYERS - 1`); layer 0 is the opaque base and layers 1–3 are blended with
  their alpha.
* **v0–v2 only:** a *layer-0* alpha block (`A₀`) is present on disk and is
  **skipped/unused** by BZCC. The library seeks past it and does not expose it.
* v3+: only the 3 alpha blocks.

### Cell type (`CellType` flags)
* Per-grid byte. Defined in this library as:
  `Flat=0, Cliff=0x1, Water=0x2, Building=0x4, Lava=0x8, Sloped=0x10`.
* **Load behaviour (BZCC observed; BZ2 suspected):**
  * **v0** – not present in the file.
  * **v1–v3** – present on disk. **BZCC (observed):** skipped on load and **regenerated**
    from the heightfield. **BZ2 (original, suspected):** loaded and used as stored —
    *suspected loaded in BZ2, regenerated in BZCC*.
  * **v4–v6** – present **and read** by BZCC; not regenerated on a plain load.
* **Regeneration rule (the "slightest change" behaviour, observed in BZCC):** on a plain load of a
  **BZ2-family (v0–v3)** map BZCC recomputes the cell types from heights (so the stored cell bytes are
  effectively ignored); once any height (or build) is edited, BZCC recomputes the
  affected cluster's cell types again. For a
  **BZCC** (v4–v6) map the stored cell bytes are trusted on load and only recomputed
  when the data changes. (BZ2 is suspected to keep the stored bytes.)
* The library reads the stored cell bytes for v1–v6 and exposes them as `Cell`.

### Legacy Tile bytes (v0–v2)
* Four `byte`s, one per layer, each encoding a **4-bit tile index** in its low nybble.
* **High nybbles are flags** — see §6. BZCC keeps **only the low nybble** when it
  folds them into the Info word; the high nybbles are dropped. The library does the same.

### Info word (`Info`, v3+)
* One `UInt32` per cluster. See §5 for the exact bit layout. This is the **source of
  truth** for tile indices, layer visibility, owner team and build type.

### v2 "cluster build value" (`BV`)
* A single `byte` that exists only in v2. BZCC **skips** it — it is
  **vestigial**. The library writes `0` for it.

### Truncate flags (`F`, v5+)
* One `byte`. **A set bit means the full 16×16 block follows** (the value is *not*
  collapsed to a single value). Bits: `0` height, `1` color, `2..4` alpha₁..₃, `5` cell.
  This is BZCC's **uniform-block compression**:
  when a whole cluster has a constant height/color/alpha/cell, a single value is stored
  instead of 16×16. The library both reads and writes this.

**The v5/v6 parse flow** — for each data block, the flag bit decides between the full
16×16 block and a single uniform value:

```mermaid
flowchart TD
    F["F — 1 B truncate flags (a set bit ⇒ the full 16×16 block follows)"] --> D0{"bit 0 (height)?"}
    D0 -- "set" --> H1["H: 256 × f32 = 1024 B"]
    D0 -- "clear" --> H0["H: 1 × f32 (uniform) = 4 B"]
    H1 --> D1{"bit 1 (color)?"}
    H0 --> D1
    D1 -- "set" --> C1["C: 256 × RGB = 768 B"]
    D1 -- "clear" --> C0["C: 1 × RGB = 3 B"]
    C1 --> D2{"bit 2 (A₁)?"}
    C0 --> D2
    D2 -- "set" --> A1f["A₁: 256 × u8 = 256 B"]
    D2 -- "clear" --> A1u["A₁: 1 × u8 (uniform) = 1 B"]
    A1f --> D3{"bit 3 (A₂)?"}
    A1u --> D3
    D3 -- "set" --> A2f["A₂: 256 × u8 = 256 B"]
    D3 -- "clear" --> A2u["A₂: 1 × u8 (uniform) = 1 B"]
    A2f --> D4{"bit 4 (A₃)?"}
    A2u --> D4
    D4 -- "set" --> A3f["A₃: 256 × u8 = 256 B"]
    D4 -- "clear" --> A3u["A₃: 1 × u8 (uniform) = 1 B"]
    A3f --> D5{"bit 5 (cell)?"}
    A3u --> D5
    D5 -- "set" --> CLf["CL: 256 × u8 = 256 B"]
    D5 -- "clear" --> CLu["CL: 1 × u8 (uniform) = 1 B"]
    CLf --> I["I — info word (4 B)"]
    CLu --> I
    classDef data fill:#14351f,stroke:#3fb950,color:#fff
    classDef meta fill:#14263f,stroke:#58a6ff,color:#fff
    class H1,H0,C1,C0,A1f,A1u,A2f,A2u,A3f,A3u,CLf,CLu data
    class F,I meta
```


### LayerConfig (`LC`, v6+)
* Four `byte`s — one **per texture layer** (layers 0–3, in that order) — describing
  how that layer's texture is applied to this cluster: its UV-mapping mode, an
  orientation transform, and a tiling scale. Introduced in v6; BZCC zeroes it for
  v4/v5. The library reads and writes it (byte-for-byte round-trip).

**Per-byte layout** (`TTT RRR MM`, LSB → MSB):

| Bits  | Field | Meaning                                      |
|-------|-------|----------------------------------------------|
| 7–6   | MM    | UV mode (0–3)                                |
| 5–3   | RRR   | orientation transform: rotation + flip (0–7) |
| 2–0   | TTT   | tiling scale (0–7)                           |

```mermaid
packet
    title: "LayerConfig byte (u8, one per layer) — bit layout"
    0-2: "TTT — tiling scale (0–7)"
    3-5: "RRR — rotation / flip (0–7)"
    6-7: "MM — UV mode (0–3)"
```

**MM — UV mode (bits 7–6):** selects how this cluster generates the layer's texture
coordinates:

| Value | Mode        | Meaning                                                                    |
|-------|-------------|----------------------------------------------------------------------------|
| 0     | Planar      | *Default.* Straight planar tiling of the texture across the surface.       |
| 1     | Anti-Tiling | Breaks up the regular repeat so a tiled pattern is not obvious.            |
| 2     | Triplanar   | Projects the texture along all three axes; best for hills some cliffs.     |
| 3     | Wall-Lock   | Locks the mapping to the vertical axis; best for cliffs and walls.         |

Note that some modes, such as Anti-Tiling and Triplanar, are more expensive to render
as they must sample textures multiple times.

**RRR — rotation / flip (bits 5–3):** a per-cluster, per-layer orientation of the
layer's texture. Bits 3–4 hold a rotation in 90° steps (0–3); bit 5 is a mirror
flag. Together they give the full eight symmetries of a square:

| Value | Bits (flip, rot) | Orientation                                            |
|-------|------------------|--------------------------------------------------------|
| 0     | (0, 0)           | *Default* — no transform                               |
| 1     | (0, 1)           | rotated 90°                                            |
| 2     | (0, 2)           | rotated 180°                                           |
| 3     | (0, 3)           | rotated 270°                                           |
| 4     | (1, 0)           | mirrored                                               |
| 5     | (1, 1)           | mirrored + 90° (a diagonal mirror)                     |
| 6     | (1, 2)           | mirrored + 180° (equivalently, a pure vertical mirror) |
| 7     | (1, 3)           | mirrored + 270° (a diagonal mirror)                    |

The transform is **per cluster**, not per texture: neighbouring clusters may orient
the same texture differently, so tiling is not required to line up across cluster
boundaries.

**TTT — tiling scale (bits 2–0):** the texture tiling-scale index for this cluster:

| Value | Scale          |
|-------|----------------|
| 0     | *1.0×* (default) |
| 1     | 1.5×           |
| 2     | 2.0×           |
| 3     | 4.0×           |
| 4     | 8.0×           |
| 5     | 0.25×          |
| 6     | 0.5×           |
| 7     | 0.75×          |

Library accessors: raw `byte[4][,] LayerConfig` plus `GetTileUVMode`, `GetTileFlip`,
`GetTileRotation`, `GetTileScale` (`TerFile.cs`).

---

## 5. `Info` word bit layout (v3+)

Per-cluster `UInt32`. The bit layout is:

| Bits  | Field             | Meaning                                |
|-------|-------------------|----------------------------------------|
| 0–3   | Tile[0]           | texture index, layer 0                 |
| 4–7   | Tile[1]           | texture index, layer 1                 |
| 8–11  | Tile[2]           | texture index, layer 2                 |
| 12–15 | Tile[3]           | texture index, layer 3                 |
| 16–19 | Visibility[0–3]   | per-layer "has usable alpha / visible" |
| 20–23 | Owner team        | cluster owning team (0–15)             |
| 24–25 | Build type        | cluster build/support type (0–3)       |
| 26–31 | *(unused)*        | reserved / zero                        |

**The 32 bits, laid out** (LSB → MSB):

```mermaid
packet
    title: "Info word (u32, v3+) — bit layout"
    0-3: "Tile[0] — texture index, layer 0"
    4-7: "Tile[1] — layer 1"
    8-11: "Tile[2] — layer 2"
    12-15: "Tile[3] — layer 3"
    16-19: "Visibility[0–3] — per-layer hint (recomputable, not authoritative)"
    20-23: "Owner team (0–15)"
    24-25: "Build type (0–3)"
    26-31: "reserved / zero"
```


Library accessors: `GetTextureLayer`, `GetClusterVisibility`, `GetClusterOwnerTeam`,
`GetClusterBuildType`, `SetTextureLayer` (`TerFile.cs`).

---

## 6. Flags that exist but are **not used by BZCC**

This is the "data that is stored but ignored" list.

### 6.1 High nybbles of the v0–v2 Tile bytes (vestigial)
The low nybble of each v0–v2 Tile byte is the tile index (used). **The high nybble is
flag space that BZCC never reads** — it masks it off with `& 0xF`.

* By **direct observation of v0 files**, the high nybbles are almost always `0x0`, and
  where set they contain at least **bit `0x10` (bit 4) = "this cluster has ≥ 1 vertex
  with non-zero alpha"** — a per-cluster **alpha-present** hint.
* This is a **leftover optimisation flag**: an old renderer used it to decide whether a
  layer needed blending, but the modern engine recomputes everything it needs from the
  actual alpha maps and the Info visibility bits. **Treat these high nybbles as
  vestigial — neither read by BZCC nor relied upon.** On most files they are zero
  for every cluster.
* The library ignores them (it stores only the low nybbles into `Info`).

### 6.2 The v0–v2 layer-0 alpha block (`A₀`)
Present on disk (5×5) but **skipped by BZCC**. Unused; the library seeks
past it and does not expose it.

### 6.3 The v1–v3 stored cell bytes
Present on disk. **BZCC skips them on load** and regenerates cell types from the
heightfield (see §4 "Cell type"); the original **BZ2 is suspected to load and use them** — *suspected loaded in BZ2, regenerated in BZCC*. The library stores them for round-trip fidelity.

### 6.4 The v2 "cluster build value" byte
Present on disk but **skipped by BZCC**. Vestigial; the library writes `0`.

### 6.5 The stored byte normals (v0–v3)
Present on disk. **BZCC always skips them**; normals are regenerated from heights.
The original **BZ2 is suspected to load and use them** — *suspected loaded in BZ2, regenerated in BZCC*. The library stores them for round-trip fidelity (see §4 "Normal").

### 6.6 Modern versions (v5+ / v6) — the "optimization flags" and which are live
The v0–v2 *high-nybble* "has alpha" hint (§6.1) has a direct **modern counterpart**:
the **Info visibility bits (16–19)**, one per layer, meaning "this layer has usable
alpha / should be drawn". They are the same *kind* of optimization hint, but BZCC
treats them differently across versions:

* **Info visibility bits (16–19)** — one bit per layer. BZCC **does** read them and
  uses them as a **per-layer draw mask** (skip drawing fully-empty layers). *However*,
  they are a **recomputable cache**, not source-of-truth: the engine can derive the same
  mask from the actual alpha maps (it can compute "all opaque" / "all invisible" from
  alpha instead of reading the bits). So a stale or zero value degrades to "draw the
  layer" — it is a **hint**, much like the v0–v2 flag, and is **not authoritative** for
  whether a layer actually has alpha.
* **v5+ truncate flags** (`F`) — **are** read and honoured by the loader to decide
  full-block vs single-value. This is real file-layout data, **not** a render hint; the
  library must handle it to parse the stream correctly.
* **v6 LayerConfig** (`LC`) — **is** used by BZCC. Four bytes, one per texture
  layer: `MM` UV mode (bits 7–6), `RRR` rotation/flip (bits 5–3), `TTT` tiling
  scale (bits 2–0) — see the *LayerConfig* section in §3 for the full per-value
  meaning. Live data, **not** vestigial.
* **Owner team (bits 20–23)** and **build type (bits 24–25)** — live data, read and
  used (building / ownership logic).

> **Bottom line:** the *definitively dropped / never read* flag is the **v0–v2 tile
> high nybble** (§6.1). The **v3+ visibility bits** are its modern cousin: BZCC
> reads them as a *hint* but can recompute them from alpha, so they
> are **not authoritative** either. Everything else in v4–v6 (truncate flags,
> LayerConfig, owner, build type) is authoritative, live data the engine depends on.

> **§6 summary:** *definitively* BZCC-ignored data is the **v0–v2 tile high nybbles**,
> the **v0–v2 layer-0 alpha slot**, and the **v2 build value**. The **stored normals
> (v0–v3)** and **stored cell bytes (v1–v3)** are read by this library for round-trip
> fidelity but **regenerated** by BZCC (BZ2 is suspected to load them). The **v3+ Info visibility bits** are a
> recomputable *hint*. Everything else in **v4–v6** (truncate flags, LayerConfig,
> owner team, build type) is live, authoritative data.

---

## 7. Data **BZCC** **regenerates** (not read by BZCC on a plain load)

| Data | When BZCC regenerates it |
|------|------------------------------|
| **Normals** (v0–v3) | **BZCC:** always — recomputed from the heightfield every time a cluster is (re)built; stored byte normals are ignored. **BZ2:** suspected loaded (used). |
| **Cell types** (BZ2-family, v1–v3) | **BZCC:** on **every** load of a v1–v3 map (stored bytes skipped) and again after **any** height/build edit; v4–v6 trusted on load, recomputed on change. **BZ2:** suspected loaded (used). |
| **Build type / support** | BZCC: recomputed for a cluster when its terrain changes; the stored Info build bits (v3+) are the on-disk record. |
| **Mesh / index buffers / LOD** | Always rebuilt — never stored. |

**BZCC's load pipeline for one cluster**, drawn as decisions:

```mermaid
flowchart TD
    S["load cluster"] --> H["heights — always read (source of truth)"]
    H --> N["normals — BZCC: v0–v3 stored block skipped (regenerated) · v4–v6 no block; BZ2: v0–v3 suspected loaded"]
    N --> CO["color — read · v0–v2: skip the A₀ slot first"]
    CO --> TL{"tile source"}
    TL -- "v0–v2" --> T2["4 Tile bytes → low nybbles → Info"]
    TL -- "v3+" --> T3["Info word (v5+/v6: after F flags)"]
    T2 --> CL{"cell types"}
    T3 --> CL
    CL -- "v0" --> C0["absent"]
    CL -- "v1–v3 (BZ2-family)" --> C1["BZCC: stored bytes skipped → regenerated · BZ2: suspected loaded"]
    CL -- "v4–v6 (BZCC)" --> C2["stored bytes read (trusted)"]
    classDef live fill:#14351f,stroke:#3fb950,color:#fff
    classDef regen fill:#3d1512,stroke:#f85149,color:#fff
    classDef meta fill:#14263f,stroke:#58a6ff,color:#fff
    class H,CO,C2 live
    class N,C1 regen
    class T2,T3,C0 meta
```


**Key takeaway for round-tripping:** when editing a BZ2-family map, preserve the
**heights, colors, alpha, tile indices, owner team and build type**. **BZCC** recomputes
normals and cells from the heights (known). The original **BZ2** engine is **suspected
to load and use** the stored normals and cell bytes instead — preserve those too if BZ2
fidelity matters.

---

## 8. Library (BZMapTools) support matrix

| Field | v0 | v1 | v2 | v3 | v4 | v5 | v6 |
|-------|----|----|----|----|----|----|----|
| Header read/write | — (derived) | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |
| Height (read / write) | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ |
| Normal (read / write) | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | — | — | — |
| Color (read / write) | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ |
| Layer-0 alpha slot | seek | seek | seek | — | — | — | — |
| Alpha 1–3 (read / write) | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ |
| Legacy Tile → `Info` | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | — | — | — | — |
| Cell (read / write) | — / — | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ |
| v2 build value | — | — | writes `0` | — | — | — | — |
| Info word (read / write) | — | — | — | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ | ✓ / ✓ |
| Truncate flags (read / write) | — | — | — | — | — | ✓ / ✓ | ✓ / ✓ |
| LayerConfig (read / write) | — | — | — | — | — | — | ✓ / ✓ |

* **Readable:** every field BZCC reads is readable here. The library additionally
  **reads** the BZCC-ignored data (v0–v3 normals, v1–v3 cell, v2 build value; tile high
  nybbles are dropped) so that files **round-trip byte-for-byte**.
* **Writable:** every readable field is also writable, including the draft
  truncate-flag compression for v5+ and LayerConfig for v6. Writing a v0–v2 file
  re-creates the (ignored) layer-0 alpha slot, legacy tile bytes and v2 build byte so
  the output matches the original layout.
* **Not supported:** BZ1 / BZ98R (v−1 / v−2) height-only legacy maps, and the **draft
  compressed-container** format (version high-bit) — both throw.
* The shared math (upsample + normal generation) lives in `TerrainMath.cs`:
  `TerrainMath.UpsampleCluster` (polyphase kernel upsampling) and
  `TerrainMath.GenerateNormal` (six-neighbour triangle-normal average).

---

## 9. Quick numeric reference (per cluster)

| | v0 | v1 | v2 | v3 | v4 | v5 | v6 |
|---|----|----|----|----|----|----|----|
| grids/cluster | 4×4 | 4×4 | 4×4 | 4×4 | 16×16 | 16×16 | 16×16 |
| height block | 5×5 `s16` | 5×5 `s16` | 5×5 `s16` | 4×4 `s16` | 16×16 `f32` | 1 or 256 `f32` | 1 or 256 `f32` |
| normal block | 5×5 `u8` | 5×5 `u8` | 5×5 `u8` | 4×4 `u8` | — | — | — |
| color block | 5×5 RGB | 5×5 RGB | 5×5 RGB | 4×4 RGB | 16×16 RGB | 3 or 768 B | 3 or 768 B |
| alpha blocks | 4×(5×5) | 4×(5×5) | 4×(5×5) | 3×(4×4) | 3×(16×16) | 3×(1 or 256) | 3×(1 or 256) |
| legacy tile | 4 `u8` | 4 `u8` | 4 `u8` | — | — | — | — |
| cell block | — | 5×5 `u8` | 5×5 `u8` | 4×4 `u8` | 16×16 `u8` | 1 or 256 `u8` | 1 or 256 `u8` |
| build value | — | — | 1 `u8` | — | — | — | — |
| info word | — | — | — | 4 B | 4 B | 4 B | 4 B |
| truncate flags | — | — | — | — | — | 1 B | 1 B |
| layer config | — | — | — | — | — | — | 4 B |

> `5×5` "expanded" blocks for v0–v2 store the inner 4×4 plus the first row & column of
> the neighbouring cluster (shared vertices, so seams don't crack). The 5th row/column
> belong to the *next* cluster and are re-read when that cluster is loaded. For the
> rightmost/bottommost clusters there is no neighbour, so the 5th column/row clamp to
> that cluster's own last valid vertex (col 3 / row 3).