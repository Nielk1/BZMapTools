# Battlezone `.ter` Terrain File Format

This document describes the on-disk structure of Battlezone terrain (`.ter`) files,
field by field, per version, and cross-references three things for every piece of
data:

1. **What the file contains** (bytes on disk, in order).
2. **What the game does with it** (reads / skips / regenerates it).
3. **What this library does with it** (reads / writes / ignores it).

> **Sources**
> - Game: the Battlezone II engine's terrain load/save behaviour, reverse-engineered from
>   the on-disk layout and what the engine reads / skips / regenerates.
> - Library: `BZMapTools/TerFile.cs` (`ReadData`, `ReadCluster*`, `WriteData`,
>   `WriteClusterData`, `ReadClusterTruncateFlags`).
>
> The game **always writes v6** and **reads v0–v6**.
> The library supports **v0–v6** (it throws on anything higher).

---

## 1. Version overview

| Version | Family   | Cluster size | On load the game …                          | In-memory result      |
|---------|----------|--------------|---------------------------------------------|-----------------------|
| 0       | BZ2      | 4×4          | reads, then **upsamples ×4** to 16×16       | 16×16 per cluster     |
| 1       | BZ2      | 4×4          | reads, then **upsamples ×4** to 16×16       | 16×16 per cluster     |
| 2       | BZ2      | 4×4          | reads, then **upsamples ×4** to 16×16       | 16×16 per cluster     |
| 3       | BZ2      | 4×4          | reads, then **upsamples ×4** to 16×16       | 16×16 per cluster     |
| 4       | BZCC     | 16×16        | reads directly (fixed block)                | 16×16 per cluster     |
| 5       | BZCC     | 16×16        | reads directly (per-value compressed)       | 16×16 per cluster     |
| 6       | BZCC     | 16×16        | reads directly (per-value compressed)       | 16×16 per cluster     |

BZ2 (v0–v3) is a **low-resolution** format: the on-disk cluster is 4×4 and is
**upsampled** to the engine's native 16×16 using a polyphase kernel when loaded
in BZCC. **upsampled** to the engine's native 16×16 using a polyphase kernel.
BZCC (v4–v6) is the **native-resolution** format: the on-disk cluster is already
16×16, no upsampling.

There are **two more legacy families** that the game also loads but which are **not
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

> The game writes this magic as the C multi-char constant **`'RRET'`**, which equals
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

### v0 (BZ2, 4×4, expanded 5×5 blocks)

| # | Block | On-disk size | Game | Library |
|---|-------|--------------|------|---------|
| 1 | H (4×4 + shared 5th row/col) | 5×5×`short` | **read** (4×4) | read |
| 2 | N | 5×5×`byte` | **skipped** (regenerated) | read |
| 3 | C (4×4 + shared) | 5×5×RGB | **read** (4×4) | read |
| 4 | A₀ (layer-0 alpha slot) | 5×5×`byte` | **skipped** (unused) | skipped |
| 5 | A₁ | 5×5×`byte` | read | read |
| 6 | A₂ | 5×5×`byte` | read | read |
| 7 | A₃ | 5×5×`byte` | read | read |
| 8 | T (4 × `byte`) | 4 | **read low nybble only** (high nybble ignored) | read low nybble → `Info` |
| — | *no cell, no Info, no LC* | | | |

> v0 has **no cell data at all** (the cell block is only present from v1 onward).

### v1 (BZ2, 4×4, expanded 5×5 blocks)

| # | Block | On-disk size | Game | Library |
|---|-------|--------------|------|---------|
| 1 | H | 5×5×`short` | read (4×4) | read |
| 2 | N | 5×5×`byte` | **skipped** | read |
| 3 | C | 5×5×RGB | read (4×4) | read |
| 4 | A₀ | 5×5×`byte` | **skipped** | skipped |
| 5 | A₁ | 5×5×`byte` | read | read |
| 6 | A₂ | 5×5×`byte` | read | read |
| 7 | A₃ | 5×5×`byte` | read | read |
| 8 | T (4 × `byte`) | 4 | **read low nybble only** | read → `Info` |
| 9 | CL (cell) | 5×5×`byte` | **skipped** (regenerated) | read (4×4) |

### v2 (BZ2, 4×4, expanded 5×5 blocks)

| # | Block | On-disk size | Game | Library |
|---|-------|--------------|------|---------|
| 1 | H | 5×5×`short` | read (4×4) | read |
| 2 | N | 5×5×`byte` | **skipped** | read |
| 3 | C | 5×5×RGB | read (4×4) | read |
| 4 | A₀ | 5×5×`byte` | **skipped** | skipped |
| 5 | A₁ | 5×5×`byte` | read | read |
| 6 | A₂ | 5×5×`byte` | read | read |
| 7 | A₃ | 5×5×`byte` | read | read |
| 8 | T (4 × `byte`) | 4 | **read low nybble only** | read → `Info` |
| 9 | CL (cell) | 5×5×`byte` | **skipped** (regenerated) | read (4×4) |
| 10 | **BV** "cluster build value" | 1 | **skipped** (unused) | writes `0` |

### v3 (BZ2, 4×4, raw blocks)

| # | Block | On-disk size | Game | Library |
|---|-------|--------------|------|---------|
| 1 | H | 4×4×`short` | read | read |
| 2 | N | 4×4×`byte` | **skipped** (regenerated) | read |
| 3 | C | 4×4×RGB | read | read |
| 4 | A₁ | 4×4×`byte` | read | read |
| 5 | A₂ | 4×4×`byte` | read | read |
| 6 | A₃ | 4×4×`byte` | read | read |
| 7 | CL (cell) | 4×4×`byte` | **skipped** (regenerated) | read |
| 8 | **I** Info word | 4 | **read** | read |

> v3 is the first version with an **Info word** (tile indices + visibility + owner +
> build type) and the first with **no** layer-0 alpha slot and **no** legacy Tile bytes.

### v4 (BZCC, 16×16, fixed blocks)

| # | Block | On-disk size | Game | Library |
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

### v5 (BZCC, 16×16, per-value compressed)

| # | Block | On-disk size | Game | Library |
|---|-------|--------------|------|---------|
| 1 | **F** truncate flags | 1 | read | read |
| 2 | H | 16×16×`float` **or** 1×`float` | read | read |
| 3 | C | 16×16×RGB **or** 3 | read | read |
| 4 | A₁ | 16×16×`byte` **or** 1 | read | read |
| 5 | A₂ | 16×16×`byte` **or** 1 | read | read |
| 6 | A₃ | 16×16×`byte` **or** 1 | read | read |
| 7 | CL | 16×16×`byte` **or** 1 | read | read |
| 8 | **I** Info word | 4 | read | read |

### v6 (BZCC, 16×16, per-value compressed) = v5 + LayerConfig

| # | Block | On-disk size | Game | Library |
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

---

## 4. Field details

### Height
* v0–v3: `short` (16-bit), one per grid. v0–v2 store a **5×5** block (the 5th row &
  column are the first row/column of the *next* cluster, shared to avoid cracks); the
  game reads the inner 4×4. v3 stores a raw 4×4.
  * **Write rule for the 5th row/column:** emit the *neighbouring* cluster's first
    row/column (global grid coord `x+4` / `y+4`). For the rightmost column of clusters
    there is no neighbour to the right, so the 5th **column** clamps to the cluster's
    own last valid column (col 3); likewise the 5th **row** clamps for the bottommost
    row of clusters. (i.e. edge clusters re-use their own last valid vertex.)
* v4–v6: `float`, 16×16. The **save** path quantizes to 0.001 precision
  (`floorf(h*1000+0.5)/1000`).
* Used to build the heightfield mesh. **Never regenerated** — it is the source of truth.

### Normal (stored byte normal) — **never used by the game**
* Present on disk for v0–v3 (5×5 for v0–v2, 4×4 for v3).
* The game **always skips it** on load and **regenerates normals from the heightfield**
  using a 6-neighbour triangle-normal average. It never reads the stored byte normal.
* **This library does read and write it** (so a BZ2 file round-trips byte-for-byte),
  but the value is only meaningful for tooling; the engine ignores it.
* v4–v6 have **no** normal block at all.

### Color (RGB)
* One `byte` R, G, B per grid. v0–v2: 5×5 (inner 4×4 read); v3: 4×4; v4–v6: 16×16.
* Vertex diffuse color for the terrain mesh. **Read and used** by the game.

### Alpha (layers 1–3)
* There are **4 texture layers** (`TILE_LAYERS == 4`) but only **3 alpha maps**
  (`TILE_LAYERS - 1`); layer 0 is the opaque base and layers 1–3 are blended with
  their alpha.
* **v0–v2 only:** a *layer-0* alpha block (`A₀`) is present on disk and is
  **skipped/unused** by the game. The library seeks past it and does not expose it.
* v3+: only the 3 alpha blocks.

### Cell type (`CellType` flags)
* Per-grid byte. Defined in this library as:
  `Flat=0, Cliff=0x1, Water=0x2, Building=0x4, Lava=0x8, Sloped=0x10`.
* **Game behaviour:**
  * **v0** – not present in the file.
  * **v1–v3** – present on disk but **skipped** on load; the game **regenerates** it
    from the heightfield.
  * **v4–v6** – present **and read**; not regenerated on a plain load.
* **Regeneration rule (the "slightest change" behaviour):** on a plain load of a
  **BZ2** map the cell types are recomputed from heights (so the stored cell bytes are
  effectively ignored); once any height (or build) is edited, the game recomputes the
  affected cluster's cell types again. For a
  **BZCC** (v4–v6) map the stored cell bytes are trusted on load and only recomputed
  when the data changes.
* The library reads the stored cell bytes for v1–v6 and exposes them as `Cell`.

### Legacy Tile bytes (v0–v2)
* Four `byte`s, one per layer, each encoding a **4-bit tile index** in its low nybble.
* **High nybbles are flags** — see §6. The game keeps **only the low nybble** when it
  folds them into the Info word; the high nybbles are dropped. The library does the same.

### Info word (`Info`, v3+)
* One `UInt32` per cluster. See §5 for the exact bit layout. This is the **source of
  truth** for tile indices, layer visibility, owner team and build type.

### v2 "cluster build value" (`BV`)
* A single `byte` that exists only in v2. The game **skips** it — it is
  **vestigial**. The library writes `0` for it.

### Truncate flags (`F`, v5+)
* One `byte`. **A set bit means the full 16×16 block follows** (the value is *not*
  collapsed to a single value). Bits: `0` height, `1` color, `2..4` alpha₁..₃, `5` cell.
  This is the game's **uniform-block compression**:
  when a whole cluster has a constant height/color/alpha/cell, a single value is stored
  instead of 16×16. The library both reads and writes this.

### LayerConfig (`LC`, v6+)
* Four `byte`s (one per layer). See §6 for the layout. Introduced in v6; the game
  zeroes it for v4/v5.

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

Library accessors: `GetTextureLayer`, `GetClusterVisibility`, `GetClusterOwnerTeam`,
`GetClusterBuildType`, `SetTextureLayer` (`TerFile.cs`).

---

## 6. Flags that exist but are **not used by the game**

This is the "data that is stored but ignored" list.

### 6.1 High nybbles of the v0–v2 Tile bytes (vestigial)
The low nybble of each v0–v2 Tile byte is the tile index (used). **The high nybble is
flag space that the game never reads** — it masks it off with `& 0xF`.

* By **direct observation of v0 files**, the high nybbles are almost always `0x0`, and
  where set they contain at least **bit `0x10` (bit 4) = "this cluster has ≥ 1 vertex
  with non-zero alpha"** — a per-cluster **alpha-present** hint.
* This is a **leftover optimisation flag**: an old renderer used it to decide whether a
  layer needed blending, but the modern engine recomputes everything it needs from the
  actual alpha maps and the Info visibility bits. **Treat these high nybbles as
  vestigial — neither read by the game nor relied upon.** On most files they are zero
  for every cluster.
* The library ignores them (it stores only the low nybbles into `Info`).

### 6.2 The v0–v2 layer-0 alpha block (`A₀`)
Present on disk (5×5) but **skipped by the game**. Unused; the library seeks
past it and does not expose it.

### 6.3 The v1–v3 stored cell bytes
Present on disk but **skipped by the game** on load (see §4 "Cell type") — the engine
regenerates cell types from the heightfield. Stored only for round-trip fidelity.

### 6.4 The v2 "cluster build value" byte
Present on disk but **skipped by the game**. Vestigial; the library writes `0`.

### 6.5 The stored byte normals (v0–v3)
Present on disk but **always skipped** by the game; normals are regenerated from
heights. Stored only for round-trip fidelity (see §4 "Normal").

### 6.6 Modern versions (v5+ / v6) — the "optimization flags" and which are live
The v0–v2 *high-nybble* "has alpha" hint (§6.1) has a direct **modern counterpart**:
the **Info visibility bits (16–19)**, one per layer, meaning "this layer has usable
alpha / should be drawn". They are the same *kind* of optimization hint, but the game
treats them differently across versions:

* **Info visibility bits (16–19)** — one bit per layer. The game **does** read them and
  uses them as a **per-layer draw mask** (skip drawing fully-empty layers). *However*,
  they are a **recomputable cache**, not source-of-truth: the engine can derive the same
  mask from the actual alpha maps (it can compute "all opaque" / "all invisible" from
  alpha instead of reading the bits). So a stale or zero value degrades to "draw the
  layer" — it is a **hint**, much like the v0–v2 flag, and is **not authoritative** for
  whether a layer actually has alpha.
* **v5+ truncate flags** (`F`) — **are** read and honoured by the loader to decide
  full-block vs single-value. This is real file-layout data, **not** a render hint; the
  library must handle it to parse the stream correctly.
* **v6 LayerConfig** (`LC`) — **is** used by the game. Each layer byte is
  `MM RRR TTT` (`MM` UV mode bits 7–6, `RRR` rotation/flip transform bits 5–3,
  `TTT` tiling scale bits 2–0). In the optimized mesh path the four bytes are applied
  directly: layer0→vertex alpha, layer1→diffuse alpha, layer2→`uv.u` offset ×2,
  layer3→`uv.v` offset ×2. Live data, **not** vestigial.
* **Owner team (bits 20–23)** and **build type (bits 24–25)** — live data, read and
  used (building / ownership logic).

> **Bottom line:** the *definitively dropped / never read* flag is the **v0–v2 tile
> high nybble** (§6.1). The **v3+ visibility bits** are its modern cousin: the game
> reads them as a *hint* but can recompute them from alpha, so they
> are **not authoritative** either. Everything else in v4–v6 (truncate flags,
> LayerConfig, owner, build type) is authoritative, live data the engine depends on.

> **§6 summary:** *definitively* game-ignored data is the **v0–v2 tile high nybbles**,
> the **v0–v2 layer-0 alpha slot**, and the **v2 build value**. The **stored normals
> (v0–v3)** and **stored cell bytes (v1–v3)** are read by this library for round-trip
> fidelity but **regenerated** by the game. The **v3+ Info visibility bits** are a
> recomputable *hint*. Everything else in **v4–v6** (truncate flags, LayerConfig,
> owner team, build type) is live, authoritative data.

---

## 7. Data the game **regenerates** (not read on a plain load)

| Data | When the game regenerates it |
|------|------------------------------|
| **Normals** (all versions) | Always — recomputed from the heightfield every time a cluster is (re)built; stored byte normals (v0–v3) are ignored. |
| **Cell types** (BZ2, v1–v3) | On **every** BZ2 load (stored bytes skipped) and again after **any** height/build edit. For BZCC (v4–v6) they are trusted on load and only recomputed on change. |
| **Build type / support** | Recomputed for a cluster when its terrain changes; the stored Info build bits (v3+) are the on-disk record. |
| **Mesh / index buffers / LOD** | Always rebuilt — never stored. |

**Key takeaway for round-tripping:** when editing a BZ2 map, do not trust or preserve
the stored normals or cell bytes as authoritative — the engine will recompute them.
Preserve the **heights, colors, alpha, tile indices, owner team and build type**, and
let the game regenerate normals + cells.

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

* **Readable:** every field the game reads is readable here. The library additionally
  **reads** the game-ignored data (v0–v3 normals, v1–v3 cell, v2 build value; tile high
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