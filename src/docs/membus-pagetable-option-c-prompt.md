# Implementation Briefing — Membus Page-Table Rewrite (Option C)

**Audience:** a fresh LLM agent picking this up with a clean context window.
**Status:** approved direction. This is an architecture rewrite of the
`SystemBus` memory-resolution core, not a feature bolt-on.

---

## 0. Read these first (in order)

1. **Source design doc** — `C:\Users\ronny\Downloads\retrocore-membus.md`
   (~84 KB, comprehensive, with C64 / NES / Game Boy / 68000 worked
   examples). This is the authoritative design. Everything below is the
   *integration contract* with the existing RetroCore code; the source doc
   is the *mechanism*.
2. **Project coding standards** — `E:\Dev\Repos\Ronny\RetroCore\DOCS\CSharp_Coding_Standards.md`
   and `E:\Dev\Repos\Ronny\RetroCore\DOCS\CpuEmulation_CodingStandards.md`.
   Skill `retrocore-csharp` restates the hot-path rules. **Non-negotiable.**
3. **Project CLAUDE.md** — `E:\Dev\Repos\Ronny\RetroCore\CLAUDE.md`
   and the user global `C:\Users\ronny\.claude\CLAUDE.md`.

---

## 1. Why we are doing this

The current `SystemBus` resolves every memory access by **linear scan**.
I verified the exact paths (anchors are current as of 2026-05-27):

- **Flat fast path** — `SystemBus.ReadMemory` /
  `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.SystemBus\src\SystemBus.cs:220`:
  overlay loop, then a linear scan over `FastMemoryRange[]`
  (`_fastRanges`, `:239`), then `_memoryMapper.Read`.
- **Per-space fast path** — `SystemBus.ReadPhysical(addr, space)` `:798`:
  indexes `_spaceFastRanges[space]` (O(1) on space — the **space index is
  passed in by the MMU, never searched**), then a linear scan of that
  space's `FastMemoryRange[]`, then `ReadPhysicalSlowPath`.
- **Slow path** — `MemoryMapper.TryRead` /
  `E:\Dev\Repos\Ronny\RetroCore\src\Core\RetroCore.SystemBus\src\MemoryMapper.cs:86`:
  linear scan of a `List<IMemoryDevice>` calling a **virtual
  `IsMappedAddress(addr)` on every candidate** until one claims it, then a
  virtual `ReadByte`.

**The dominant tax is the slow-path virtual scan.** Verified concrete
case: the Sun-3 installs *all* its control/OBIO/OBMEM chips through
`GetSpaceMapper(...).InstallDevice(...)`
(`...Machines.Sun3\src\Sun3Machine.cs:462, 1253, 1359, 1421`), i.e. the
slow path. So every Sun-3 chip-register access walks a `List` doing N
virtual `IsMappedAddress` calls. The page table replaces this with a
single array index → one branch → direct backing-array load or one direct
device call. No loop, no per-device virtual dispatch.

Secondary tax: `_memoryStreamer?.RecordMemoryAccess(...)` fires a
field-load + null-check on **every** access in every read/write method
(`SystemBus.cs` throughout). The JIT cannot elide it. Fold it behind a
single bool so it is branch-predicted-away when no streamer is attached.

---

## 2. The hard constraint the source doc only half-solves: 32-bit spaces

The source doc's flat 256-entry page table assumes 64 KB address spaces
(8-bit micros). RetroCore's hot machines are **32-bit**: MC68K
(Sun-3, Mac IIci), SPARC (Sun-4). A flat 256-byte-page table over 4 GB =
2^24 entries × 24 bytes ≈ 384 MB. **Impossible.** The membus implementation
plan explicitly flags this as unsolved
(`membus_implementation_plan.md`, Phase 1 Risks: "32-bit address spaces …
too large. Keep per-space approach for these.").

**You must design the two-level (directory + page) variant for 32-bit
spaces.** Standard shape:

- Top-level **directory** indexed by high address bits (e.g. `addr >> 20`
  → 4096 entries for 1 MB granularity ≈ 64 KB/space, fits L2).
- Each directory entry is one of: a **large direct backing** (bulk RAM/ROM
  region — index straight into the byte[] with offset+mask, no second
  level), a **second-level page table** (for sub-granularity MMIO
  clusters), or **unmapped**.
- Second-level pages (smaller, e.g. 256-byte or 4 KB) carry the device
  refs / sub-page dispatcher for clustered chip registers.

8-bit / 16-bit machines (C64, Tiki-100, Apple II, CP/M) can use the flat
single-level table from the source doc directly — but implement it as the
**degenerate case of the two-level structure** (directory granularity =
whole space), so there is ONE code path, not two. No duplicated logic
(project rule: no parallel subsystems).

---

## 3. Space must become a first-class object (this is also a feature ask)

Today the bus tracks spaces as parallel arrays
(`_spaceFastRanges[][]`, `_spaceFastRangeCounts[]`, `_spaceMappers[]`,
`_spaceUnmappedHandlers[]`, `_spaceUnmappedDefaults[]`, `SystemBus.cs:62-67`).
Device→space mapping exists only implicitly ("a device is in space S iff
it lives in `_spaceMappers[S]`"), and there is **no public enumeration of
spaces**, which is why `chip.list` cannot show a Space column.

**Refactor these parallel arrays into a single `MemorySpace` object**, held
in `_spaces[]`, indexed directly by the integer the MMU already passes.
Each `MemorySpace` owns:

- its **page directory** (the two-level structure from §2) — replaces both
  the fast-range scan AND the device virtual-scan for that space;
- its **Name** (today space names are computed in
  `MachineBuilder.InstallMemorySpaces` and then only *logged*, never reach
  the bus — wire them through);
- its **installed-device list** (cold metadata).

The `chip.list` **Space column** then falls out for free: expose
`bus.GetDeviceSpace(device)` / enumerable spaces, and update the discovery
code in
`E:\Dev\Repos\Ronny\RetroCore\src\Hosting\RetroCore.Hosting.Machines\src\Bootstrap\MachineAttachmentInfo.cs`
(`Refresh(machine)`) to walk all spaces instead of only the default
`GetMemoryDevices()`. **This Space column is the originating user request —
do not lose it.** It must be a cold-path by-product of the page-table bake,
never a hot-path lookup.

---

## 4. Coding standards you WILL be held to (hot path)

From `retrocore-csharp` / the standards docs. These are enforced:

- **NO LINQ. NO `foreach`.** Index-based `for` only.
- **NO `Action`/`Func`** for events/delegates — named delegate types only.
  **No `EventArgs`.**
- **Zero managed allocation per access.** The page table is built once at
  `Build()` time; the hot path allocates nothing.
- Hot-path structs: **`MemoryPageHot`** must be a tight struct (source doc:
  Kind + LocalMask8 + BackingOffset + BackingArray + Device = 24 bytes).
  Keep management data in a separate **`MemoryPageCold`** so it never
  pollutes L1.
- `[MethodImpl(MethodImplOptions.AggressiveInlining)]` on the read/write
  entry points; avoid virtual dispatch on the RAM/ROM path entirely (only
  IO pages call into a device).
- **NEVER subclass `ISystemBus`** and **never** add a parallel bus type.
  This is an internal rewrite of the canonical `SystemBus` — keep the
  public `ISystemBus` API stable (Option A from the membus plan: "replace
  internals, keep API, evolve incrementally").
- `var` only when the RHS is `new T(...)`. Explicit types otherwise.
- Member ordering per the standard (fields, consts, delegates, events,
  ctors, properties, methods, nested types).
- Thorough XML doc comments on every type/member; rich inline comments on
  non-obvious lines (this codebase overrides the "default to no comments"
  rule). **Plain English in comments — no HTML entities, no `&lt;`/`&gt;`.**

---

## 5. What to KEEP (do not rip out — from membus_architecture_plan)

- `IOPortMapper` + `LambdaIOHandler` port-mapped I/O (the source doc does
  not cover port I/O — Z80/8080/x86 `IN`/`OUT`).
- Auto I/O port mask detection from CPU type (`SetIOPortMask`).
- Chip discovery (`RegisterChip` / `GetScheduledChips`) and the
  `DeviceScheduler`.
- `SoundMixer` / `ISoundChip` pipeline.
- The per-space **unmapped-access handler** mechanism
  (`SetSpaceUnmappedAccessHandler`, `ReadPhysicalSlowPath`, `SystemBus.cs:818`)
  — MC68K bus-error generation depends on it. The page table's "unmapped"
  directory entry must route to this same handler. **Do not regress
  bus-error semantics** (Sun-3 / Mac IIci POST relies on them).
- Big-endian handling (`_endian`) and the fused 16/32-bit
  `ReadPhysical16/32` paths.

## What gets REPLACED

- `FastMemoryRange[]` linear scan → page-table index.
- `MemoryMapper` per-device virtual `IsMappedAddress` scan → page-table
  index → direct device ref (or sub-page dispatcher).
- Tier-0 overlays (`_overlays`, `SetOverlayEnabled`) → page-table region
  enable/disable that rewrites affected directory/page entries (membus plan
  Phase 2). Tiki-100 ROM/GFX overlay and CP/M ROM-at-0x0000 toggle are the
  regression tests for this.
- Parallel `_space*` arrays → `MemorySpace[] _spaces` (§3).

---

## 6. Suggested phasing (refine against the source doc's own phases)

The source doc + `membus_implementation_plan.md` give phases for 8-bit.
Adapt to land 32-bit safely:

1. **Two-level page structure + `MemorySpace` object.** Build the directory
   from existing `InstallSpaceFastMemory` / `GetSpaceMapper().InstallDevice`
   registrations at `Build()` time. Keep the old scan behind a feature flag
   or in parallel for A/B verification ONLY during development — remove
   before commit (no dual-path shims in the final product).
2. **Route `ReadPhysical*` / `WritePhysical*` through the directory.**
3. **Route flat `ReadMemory` / `WriteMemory`** (8/16-bit machines) through
   the same structure as the degenerate single-directory case.
4. **Overlays → region enable/disable** on the page table.
5. **Sub-page `PageDispatcher`** for multiple devices sharing one page.
6. **Space metadata surfacing** + `chip.list` Space column (§3).
7. (Deferred) Baked map selector + signals + cartridge two-level bus — only
   when C64/NES migration needs them. Do NOT pull this forward.

---

## 7. Verification gates (must pass before declaring any phase done)

- `dotnet build` clean, **`dotnet test` run automatically** (never ask the
  user to run them). Existing tests must stay green — **never modify a unit
  test to match the code; if a test fails, the code is wrong.**
- Per-CPU / per-machine perf gate (machine-local median from committed
  JSONL history — see `nuget_perf_tracking_requirement`). The whole point is
  a *win*; capture a before/after benchmark. **Add a per-space access /
  scan-depth counter, boot Sun-3, and show the virtual `IsMappedAddress`
  call count dropping** — that is the concrete evidence the user asked for
  ("fewer CPU instructions on the hot path"). Do not claim a win without it.
- Manual boot checks called out in `membus_implementation_plan.md`:
  Tiki-100 (overlay switching), Apple II, plus **Sun-3 multi-user boot**
  (the 32-bit regression — see memory `sun3x_boot_status` /
  `feedback_always_refresh_sun3_disk_before_test`: copy a fresh disk image
  from the `\org\` master to BOTH working copies before any Sun-3 boot
  test).
- Run `pwsh src\eng\scripts\sync-port-status.ps1` if any `Machines.*` file
  changes; update the package TODO.md + root status block in the SAME
  commit as the code (`feedback_todo_in_same_commit`).

---

## 8. Non-negotiable repo rules (will get the work rejected if violated)

- **Never mention Claude / AI in git commits.** Commits are the user's work.
- Commit with `git commit -m … -- <paths>` (pathspec), NOT `git add` then
  commit — parallel agents race the index in this repo
  (`feedback_commit_with_pathspec`).
- **No hacks, no boot patches, no error-swallowing, no silent fallbacks**
  (`feedback_no_rom_bypass_hacks`). Fix the producer, never paper over the
  consumer.
- **Never run blanket `dotnet format`** — it rewrites unrelated lines and
  destroys git blame/tracking. Use it only on the specific files you
  touched, if whitespace genuinely drifts.
- Use the purpose-built `Logger.Log` — never `Console.WriteLine`, never
  `Microsoft.Extensions.Logging`.
- **No async/await/Task** anywhere (`feedback_no_async`).
- Give the user **full absolute paths** for every file created or modified,
  including markdown.
- When in doubt, **ASK — do not assume.**

---

## 9. Open questions to resolve WITH THE USER before coding

1. **Directory granularity** for 32-bit spaces — 1 MB (4096 entries,
   ~64 KB/space) vs finer. Drives memory footprint vs sub-page-dispatch
   frequency. Propose a number backed by the actual Sun-3 / Mac IIci /
   Sun-4 address maps, then confirm.
2. **Page-table rebuild cost** on overlay toggle / banking — acceptable to
   rewrite a directory slice on every `SetOverlayEnabled`, or do we need the
   baked-map selector sooner? (C64 needs baked maps; 68k machines toggle
   rarely.)
3. Whether to keep the flat `ReadMemory` path literally identical for 8-bit
   machines or unify everything through `MemorySpace` space 0 from day one.

Confirm 1–3 before writing the hot path. Measure before claiming a win.

---

## 10. Concrete code map (verified 2026-05-27 — confirm line numbers, they drift)

Everything in this section was read directly from the current tree. Use it
so you don't re-discover. **Re-check line numbers before editing** — files
move.

### 10.1 The hot path is concrete-typed ON PURPOSE — do not regress this

There are **two** dispatch families and they live in different places:

- **Flat path** (8/16-bit machines, no MMU) — declared on the **`ISystemBus`
  interface** (`...Abstractions\src\ISystemBus.cs`): `ReadMemory` /
  `WriteMemory` / `ReadMemory16/32` / `WriteMemory16/32` (+ `MemoryAccessType`
  and `ReadFlags` overloads). These MUST stay on the interface and keep their
  signatures.
- **Per-space path** (MMU machines: MC68K, SPARC, RV32I, x86) — **NOT on
  `ISystemBus`.** `ReadPhysical(addr, space)` / `WritePhysical` /
  `ReadPhysical16/32` / `WritePhysical16/32`, plus `ConfigureMemorySpaces`,
  `GetSpaceMapper`, `InstallSpaceFastMemory`, `HasMemorySpaces`,
  `IsAddressMapped`, `SetSpaceUnmappedAccessHandler` /
  `GetSpaceUnmappedAccessHandler` / `GetSpaceUnmappedDefaultByte` are **public
  methods on the concrete `SystemBus` class** (`...SystemBus\src\SystemBus.cs:705`
  onward).

**Why it matters:** `CpuState.PhysicalBus` is typed as the concrete
`RetroCore.SystemBus.SystemBus`, **not** `ISystemBus`, and the
comment there says exactly why
(`...CPU.MC68K\src\CpuState.cs:148-152`):

```
// PhysicalBus: concrete-typed SystemBus reference for post-translation
// dispatch ... Kept as the concrete type (not ISystemBus) so
// SystemBus.ReadPhysical* — which is AggressiveInlined — folds into the
// hot path as a direct call.
```

The MMU path is `cpu.PhysicalBus!.ReadPhysical16(pa, space)` etc.
(`...CPU.MC68K\src\MemoryAccess.cs:81,112,141,176,211,240,276,312`; same
pattern in SPARC / RV32I / Intelx86 `MemoryAccess.cs`).

**Hard requirement for the rewrite:** the page-table hot path must remain a
**concrete-typed, `AggressiveInlining`, non-virtual** call that folds in.
`_spaces[space]` must be a direct array index; the page lookup must be a
direct array index + struct field reads. **Do NOT** introduce an interface
call, a virtual method, or a `MemorySpace.Read` that can't be inlined on the
RAM/ROM path. Only genuine MMIO pages may end in a (single, direct) device
call. If you make `MemorySpace` a class with a virtual `Read`, you have
regressed the very thing this rewrite is supposed to improve.

### 10.2 Structures you replace

- **`FastMemoryRange`** (`...SystemBus\src\FastMemoryRange.cs`) — `readonly
  struct`: `StartAddress`, `EndAddress`, `byte[] Data`, `AddressMask`,
  `IsReadOnly`, `MemoryType`; inlined `Read`/`Write` apply
  `(address - StartAddress) & AddressMask` (this is the ROM-mirroring mask —
  your page entries must preserve mirroring). The page entry's RAM/ROM case is
  essentially this struct minus the range compare.
- **Parallel per-space arrays** (`SystemBus.cs:62-67`):
  `_spaceFastRanges[][]`, `_spaceFastRangeCounts[]`, `_spaceMappers[]`,
  `_spaceUnmappedHandlers[]`, `_spaceUnmappedDefaults[]`. These five collapse
  into `MemorySpace[] _spaces` (§3) — each `MemorySpace` carrying its page
  directory + unmapped handler/default + name + device list.
- **`MemoryMapper`** slow path (`...SystemBus\src\MemoryMapper.cs:86`
  `TryRead`) — the `List<IMemoryDevice>` + virtual `IsMappedAddress` scan.
  This is the cost you are killing.

### 10.3 The device contract the bake reads

`IMemoryDevice` (`...Abstractions\src\Chips\IMemoryDevice.cs`):
`StartAddress` / `EndAddress` (inclusive) / `Size` / `IsMappedAddress(addr)` /
`ReadByte` / `PeekByte` (debug-only, default forwards) / `WriteByte` /
`MemoryType`. The page-table bake places a device into the pages spanning
`StartAddress..EndAddress`. **Keep using `ReadByte`/`WriteByte` for the live
path and `PeekByte` for debug** — the chip-decoration program depends on
`PeekByte` never being hit on the execution path.

### 10.4 Space NAME plumbing (needed for the chip.list Space column)

The fluent API already carries names — `SpaceMemoryBuilder`
(`...SystemBus\src\SpaceMemoryBuilder.cs`): `.Space(id, name)`, `.Ram`,
`.Rom`, `.Device`, `.Chip`. But the name is **dropped on the floor**:
`MachineBuilder.InstallMemorySpaces` (`...SystemBus\src\MachineBuilder.cs:427`)
computes `namedKeys`/`namedValues` (`:430-433`) and then only **logs** them
(`:454-457`); `ConfigureMemorySpaces(spaceCount)` (`:451`) takes a **count
only** — no names reach the bus. Fix: give `ConfigureMemorySpaces` (or a new
`SetSpaceName(id, name)`) the names and store them on the `MemorySpace`. RAM
goes through `InstallSpaceFastMemory` (`:466`); devices through
`GetSpaceMapper(spaceId).InstallDevice(dev, devName)` (`:470-481`). Sun-3 also
installs DIRECTLY via `bus.GetSpaceMapper(SpaceControl).InstallDevice(...)`
(`Sun3Machine.cs:462,1253,1359,1421`), bypassing the builder — so the page
bake must happen at/after these installs (e.g. a `bus.FinalizeMemoryMap()`
the machine calls after wiring, or lazy bake on first access), not only
inside the builder.

### 10.5 chip.list Space column wiring point

`...Cli.Hosts\src\Bootstrap\MachineAttachmentInfo.cs`, `Refresh(machine)`
aggregates chips from `GetRegisteredDevices` / `GetMemoryDevices` /
`GetIODevices` / `GetIODevices16` / `GetScheduledChips`. It only sees the
DEFAULT space today. Once `MemorySpace` exists, expose enumerable spaces +
`GetDeviceSpace(device)` (or a space name per device) on `SystemBus` and have
`Refresh` populate a Space field per chip. The `chip.list` rendering lives in
`...Cli.BuiltInCommands\src\Modules\ChipBrowserCommandModule.cs` (the `Map?`
column work is the template to follow for adding a `Space` column).

### 10.6 Blast radius (callers of the per-space path)

CPU `MemoryAccess.cs` for MC68K / SPARC / RV32I / Intelx86; machines Sun2 /
Sun3 / Sun4c / Sun4m; chips `Sun3SIBoard` / `Sun2SCSIBoard` /
`Sun3ObioPromMirror`; and the Sun-3 + SystemBus + SPARC test suites
(`UnmappedAccessPolicyTests`, `BankingTests`, `Sun3Machine*Tests`,
`MmuPluginRoutingTests`, etc.). Keep the public `ReadPhysical*` /
`ConfigureMemorySpaces` / `GetSpaceMapper` signatures stable, or update every
caller in the SAME change. The unmapped-handler tests are your safety net for
not regressing MC68K bus-error semantics — run them.
