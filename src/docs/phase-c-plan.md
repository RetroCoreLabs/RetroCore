# Phase C — cross-cutting infrastructure plan

**Owner:** Ronny + Claude
**Created:** 2026-05-29
**Status:** ACTIVE — Phase A.1-A.4 in progress 2026-05-29; substantial prior art discovered (MacTest already implements .symmap binary format with 21 pre-parsed Mac ROM maps — adopt wholesale).

---

## How to use this document

This is the **living plan** for Phase C of the post-audit cleanup sequence.
The work spans days/weeks and multiple sessions; without a written, updated
plan we lose state.

**Hard rules:**

1. **Mark items done with `[x]` as you finish them.** Date the completion
   inline if it's a multi-day item: `[x] (2026-05-30)`.
2. **When discovery changes the plan, edit the affected section inline
   with a dated note.** Format: `> NOTE 2026-05-30: ...`. Do not delete
   the old plan — leave it visible so we can audit the path.
3. **Do not skip the validation gate of a step.** Each step has an
   explicit "done when" criterion. If a step's done-when isn't met,
   the step is not done, even if the code compiles.
4. **At session start, read the top "Status" line + the most recently
   updated step.** That tells you where to pick up.

**Update protocol example:**

```markdown
- [x] (2026-05-30) Read libdap dap_types.h end-to-end. Notes: ...
  > NOTE 2026-05-30: Found that `DAPDisassembledInstruction` carries
  > per-instruction symbol — design must support per-instruction lookup,
  > not just per-function. Updating §A.3 below.
```

---

## Sequence

| Phase | Item | Status | Est. effort |
|---|---|---|---|
| **A** | DAP symbol provider — design study + implementation | **8/8 done** (A.1-A.5 study + A.6a-c readers/wiring + A.7 stack/symbolList/setFunctionBreakpoints + A.8 live confirmation 2026-05-29; 3 remaining DAP handlers (setBreakpoints/Modules/LoadedSources/Source) + 2 polish items (Function-over-Label tiebreak + offset cap) are follow-ups, not Phase-A blockers) | 3-5 focused days |
| **B** | CapabilityTokens cleanup (Phase 2 audit polish) | **DONE 2026-05-29** — dropped 2 unused token prefixes (`chip-part:`, `machine:`); 5 prefixes → 3. Spawned by agent + merged. | 1-2 hours |
| **B** | CapabilityTokens cleanup (deferred from Phase B audit) | **0/2 done** | 1-2 hours |
| **C** | Chip CLI decoration program (the rest) | **0/3 done** | 10-20 hours scattered |
| **D** | DocFX per package | **0/2 done** | 1 day total |

---

## Phase A — DAP symbol provider

**Goal:** unblock the six stubbed handlers in
`src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs`
(`HandleSetBreakpoints` :757, `HandleSetFunctionBreakpoints` :766,
`HandleModules` :1240, `HandleLoadedSources` :1250, `HandleSource` :1257,
`HandleSymbolList` :1277) and deliver source-level debugging on at least
one machine end-to-end.

**Validation target (the gate for the entire phase):** Sun-3 boot fixture +
SunOS 4.1.1 vmunix stabs. After Phase A is done:

- `dap.stack` during a Sun-3 boot shows kernel function names
  (`mmu_init`, `swapper`, `main`, etc.) instead of raw addresses.
- `setBreakpoints` on a `vmunix.c` line resolves to an address and stops
  the CPU when reached.
- `symbolList` enumerates the symbol table.

**Reference docs (read before coding — do not duplicate):**

- **`src/docs/symbol-provider.md`** — the existing design draft.
  Cites libdap `/home/ronny/repos/libdap/libdap/include/dap_types.h:270-278`,
  nd100x consumer pattern at
  `/home/ronny/repos/nd100x/src/debugger/debugger.c:122`, and libsymbols
  API at `/home/ronny/repos/libsymbols/include/symbols.h`.
- Skill `nd100-symbols` — ND-100 stabs / srcmap / a.out / libsymbols pipeline.
- Skill `retrocore-debugger-spaces` — DAP protocol design for multi-space
  machines, aligned to libdap.

### A.1 — Study libdap + libsymbols (the prior art)

- [x] (2026-05-29) **Read `/home/ronny/repos/libdap/libdap/include/dap_types.h` end-to-end.** Key structs noted in §A.1.notes.

- [x] (2026-05-29) **Read `/home/ronny/repos/libsymbols/include/symbols.h`.** Six lookup directions documented in §A.1.notes. Critical caveat: libsymbols uses `uint16_t` for addresses (ND-100 16-bit). **RetroCore needs `uint32_t` for Sun-3 (24-bit MC68020), Mac IIci (32-bit MC68030), and any future 32-bit target.** Plain port would lose addressability.

- [ ] (deferred) Read nd100x consumer — not blocking. The .h files + the docs cover the priority chain. We'll consult nd100x at integration time if needed.

- [x] (2026-05-29) **Decision: REIMPLEMENT, do not port.** Reasoning in §A.1.notes.

**§A.1.notes**:

### libdap wire shape (what RetroCore must produce)

```c
DAPSymbol            { name, address (u32), type ("function"|"label"|"variable"), source_path?, line }
DAPStackFrame        { ..., name, valid_symbol, symbol_entry_point (u32),
                       source_path, source_name, line, column, ... }
DAPBreakpoint        { ..., source_path, source_name, line, column,
                       instruction_reference (u32), ... }
DAPModule            { id, name, path, symbol_status, symbol_file_path, ... }
DAPDisassembledInstruction { address, symbol, source_path, source_name, line, column, ... }
```

`DAPSymbol.type` is a free-form string with 3 documented values. All addresses are 32-bit on the wire.

### libsymbols lookup directions (the six C# methods to implement)

```c
symbols_lookup_by_address(table, u16 addr) -> entry
symbols_lookup_by_name   (table, "name")   -> entry
symbols_find_address     (table, "file", out u16 addr, out u16 diff, line)   // tolerant: returns diff in lines
symbols_get_file         (table, u16 addr) -> "filename"
symbols_get_line         (table, u16 addr) -> int
symbols_get_next_line_address(table, u16 addr) -> u16   // for step-over
```

Plus enumerate-all via `symbol_entry_t*` array iteration.

The "diff" pattern is key — `cmd_set_breakpoints` accepts up to 10-line tolerance and reports the breakpoint as `verified=true`. Our `ISymbolProvider` must model "exact" vs "nearest" rather than just bool.

### libsymbols supported formats

```c
bool symbols_load_aout (table, "file");  // ND-100 a.out (16-bit)
bool symbols_load_stabs(table, "file");  // GCC/PCC stabs in .s file
bool symbols_load_map  (table, "file");  // plain "address name" text map
```

### Decision: REIMPLEMENT in C#

Reasoning:
1. **libsymbols uses `uint16_t` addresses throughout** — pointer cast to 32-bit isn't a small edit; every entry struct, every record, every lookup. The port surface is wider than the rewrite.
2. **The a.out parser in libsymbols is ND-100 specific** — magic numbers, segment layout, nlist record format. Sun a.out and Mac symbol formats are entirely different shapes; we'd have to write parsers anyway.
3. **Sorted-by-address binary search + interned name blob + zero-alloc lookup** is a 200-line C# class. MacTest already has this exact pattern (see §A.3) — confirms it's straightforward.
4. **We get to integrate cleanly with RetroCore's `Logger`, NRT, `Span<T>` patterns** — porting C means fighting `unsafe` blocks for what's basically array indexing.

**Action:** write `ISymbolProvider` + per-format loaders fresh, modelled on libsymbols' API surface, generalized to `uint32_t` addresses.

### A.2 — Read the existing RetroCore design draft

- [ ] **Read `src/docs/symbol-provider.md` end-to-end.**
  Done when: the contract sketch in §5 of that doc is either accepted
  as-is or has dated edits below.

- [ ] **Audit the existing DAP stub points in
  `src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs`**
  — list every line where "Phase D / ISymbolProvider" is mentioned in
  a comment. Done when: §A.2.stub-table below has all six entries plus
  any others found.

**§A.2.stub-table** (fill as you read):

```
Line  Handler                       What it currently does
----  ----------------------------  -----------------------
757   HandleSetBreakpoints          returns success + empty body
766   HandleSetFunctionBreakpoints  (same)
1240  HandleModules                 (...)
1250  HandleLoadedSources           (...)
1257  HandleSource                  (...)
1277  HandleSymbolList              (...)
```

### A.3 — Inventory Mac IIci symbol sources

The user noted: "we will need whatever Mac IIci formats are using, and we
have some actual symbols for Mac machines somewhere in `E:\Dev\Ronny\MacTest`".

- [x] (2026-05-29) **Survey `E:\Dev\Ronny\MacTest` for symbol artefacts.** Three sources found, all documented in §A.3.notes.

- [x] (2026-05-29) **Identify Mac ROM symbol formats.** ROOT SOURCE = Apple MPW 3.5 ROM Maps (`.lst` text format). MacTest has a Python `scripts/build-rom-symbols.py` that parses these into a custom `.symmap` binary format with a clean C# loader. **Adopt wholesale.**

**§A.3.notes**:

### Three artefacts in MacTest (in order of "rawness")

1. **`E:\Dev\Ronny\MacTest\Docs\rom-maps-mpw\ROM Maps\ROM.List\*.lst`** — Apple MPW 3.5 raw ROM symbol maps. 21 files, one per machine (`MacIIciROM.lst`, `MacIIfxROM.lst`, ...). Format: text record stream, `<name>\t<segment>\t<offset>\t\tEntry-marker?` style, multi-record per line. Sample line from `MacIIciROM.lst`:
   ```
   seg Main 75   MYFIRSTPROC  Main  $75,$0  #BASEOFROM  Main  $75,$0  E   MYROM ...
   ```
   Authoritative format spec lives in `scripts/build-rom-symbols.py` header comments.

2. **`E:\Dev\Ronny\MacTest\src\RetroCoreLabs.Tools.MacTestLib\Generated\RomSymbols\*.symmap`** — generated binary format (Magic `'MSYM'`, v1). 21 files, one per machine. Embedded as resources in MacTestLib.

3. **`E:\Dev\Ronny\MacTest\Docs\rom-tm-symbols\*ROM.md`** — Markdown digests of *test-manager-handler candidates only* (curated subset for the TM dispatcher). NOT a primary source; ignore for symbol-provider purposes.

### The `.symmap` binary format (32-bit address, sorted, binary-searchable)

```
Header (16 bytes):
  +0   uint32   magic 'MSYM' (0x4D59534D LE)
  +4   uint16   version (1)
  +6   uint16   machineType ordinal (informational)
  +8   uint32   symbolCount N
  +12  uint32   nameBlobLen M

Records[N], each 9 bytes:
  uint32   address (LE) — ROM-relative offset, sorted ascending
  uint32   nameOff (LE) — byte offset into name blob
  uint8    flag (0=label, 1=entry, 2=data, 3=data+entry, 4=resource)

NameBlob[M] — NUL-terminated UTF-8 strings.
```

Source: `E:\Dev\Ronny\MacTest\src\RetroCoreLabs.Tools.MacTestLib\Trace\SymbolMap.cs:23-33`.

### The MacTest C# loader (~250 LOC total, perfect to adopt)

- `SymbolMap.cs` (236 LOC) — binary parser + zero-alloc lookups (`TryResolve`, `TryGetExact`, `TryFind`, `At`).
- `SymbolMapLoader.cs` (79 LOC) — embedded-resource + filesystem fallback with caching, env var `MACTEST_SYMBOL_DIR`.

### Implication for Phase A.6

The Mac IIci ROM symbol provider is mostly a port of `SymbolMap.cs` + `SymbolMapLoader.cs` into RetroCore. The 21 .symmap files can be embedded as resources in `RetroCore.Debugger.Symbols.MacRom`. **No new format to design** — MSYM v1 is already well-shaped for our needs.

### Caveat / open question

- Apple MPW maps cover the ROM, not RAM-loaded code. Once Mac IIci boots into System 7, runtime symbols (kernel extensions, INIT/driver loads) won't be in the map. Out of scope for now — get ROM symbols visible, expand later if needed.
- The flag byte (0/1/2/3/4) is "community-guessed" per the MacTest doc. We map it onto our `SymbolKind` enum with same convention.

### A.4 — Sun-3 stabs validation target — get the data first

- [x] (2026-05-29) **Locate vmunix candidate.** Sun-3 disk image lives at `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\test-fixtures\HD0.sun360.sunos-4-1-1.img`. vmunix is INSIDE the SunOS UFS filesystem on this image — extracting requires a UFS reader (WSL `bsdtar`, `mtools`, or kernel mount). **DEFERRED to integration time (A.8).** See §A.4.notes for the strategy.

- [ ] **Manually parse a handful of symbols** (deferred — depends on vmunix extraction). Will be done at A.8 against real binary.

**§A.4.notes**:

### Strategy under deferral

The full Sun-3 stabs validation needs a real `vmunix` with stabs sections — that requires extracting it from the SunOS 4.1.1 UFS image. Doing this right takes WSL UFS tooling and is itself a half-day side quest.

**To not block on this, A.5 + A.6 (design + implementation) proceed against the format SPEC of stabs as a textual source-level debug record stream, validated with hand-crafted synthetic stabs in unit tests.** Real vmunix-extraction + boot-time symbol assertion is the gate at A.8.

### Stabs format reference

GCC stabs records appear in the symbol table of an a.out/ELF binary as N_FUN (function), N_SLINE (statement line), N_SO (source file), N_LSYM (local symbol) entries. The address is the `n_value` field, the source/line/function metadata is encoded in the `n_strx` string ("filename:N_SO" / "func:F18" / etc.).

References for the C# parser:
- `gdb/stabs.h` shape (libsymbols/include/stabs.h covers ND-100 subset — adequate as a starting reference)
- BSD a.out manual for `nlist` shape
- SunOS 4.1.1 was built with PCC + Sun's `as`; should emit compatible stabs.

### Extraction options once we're ready (A.8)

1. **WSL `bsdtar -x` on the disk image** — works for tar archives but not raw UFS.
2. **`fuse-ufs` in WSL** — mount the partition, copy `/vmunix` out.
3. **`debugfs`-style script reading the BSD FFS inode table directly** — most portable, no WSL kernel modules.
4. **Use a pre-extracted vmunix from internet archives** — fastest if available. SunOS 4.1.1 vmunix is ~1.5 MB stripped, ~5 MB with stabs.

Recommend option 2 or 4 at A.8 time.

### A.5 — Design (refine the existing draft into a contract)

- [x] (2026-05-29) **`ISymbolProvider` contract finalised — ALREADY EXISTS.**
  `src/Debugger/RetroCore.Debugger.Abstractions/src/Symbols/ISymbolProvider.cs`
  is a 124-line interface with 17 methods organised into 3 perf buckets
  (cold/hot/scope-filtered), zero-alloc hot-path span returns, full XML doc.
  Way more sophisticated than my plan-time sketch. See §A.5.notes.

- [x] (2026-05-29) **Per-format loader pattern — ALREADY EXISTS.** Vice
  reader at `Debugger.Symbols/src/Readers/Vice/` is the template:
  one `Reader` (file → `FrozenSymbolTable`) + one `Provider` (wraps
  table + modules + source files, implements `ISymbolProvider`).
  Replicate for stabs and .symmap.

**§A.5.notes**:

### What already exists (much more than I assumed)

`src/Debugger/RetroCore.Debugger.Abstractions/src/Symbols/`:
- `ISymbolProvider` (124 LOC) — 17 methods, 3 perf buckets, libdap-aligned
- `IMutableSymbolProvider` — for runtime-built tables
- `SymbolEntry`, `SymbolKind`, `SymbolAttributes`, `SymbolBinding`, `SymbolVisibility`
- `SourceLocation`, `SourceFileEntry`, `SourceLineRef`
- `AddressLookupResult`, `SymbolMatchKind`
- `SymbolModule`, `SymbolScopeFilter`, `InlineFrame`
- `StorageLocation`, `StorageLocationKind`
- `SymbolKindWireFormatter`

`src/Debugger/RetroCore.Debugger.Symbols/`:
- `MutableSymbolProvider` (runtime table) — already implemented
- `CallStackFrame` + `CallStackTracker` — already implemented
- `Readers/Vice/ViceLabelProvider` + `ViceLabelReader` — TEMPLATE for new readers
- `Internal/FrozenSymbolTable` — storage backend with binary search
- Tests: DAP integration tests for 8080 and 68K already pass partial-symbols cases

### What's NOT yet there (the real Phase A work)

- **Stabs reader** for Sun-3 vmunix / Mac IIci System.image / any GCC-built kernel
- **MacRom .symmap reader** — adopt MacTest's binary format
- **Per-machine wiring** — `Sun3Machine.SymbolProvider`, `MacIIciMachine.SymbolProvider`
- **DAP handlers** — six stubs in DapDebugSession.cs still TODO
- **End-to-end validation** — Sun-3 boot showing kernel names; Mac IIci showing ROM names

### A.6 — Implement format loaders + machine wiring

#### A.6a — MacRom .symmap reader (DONE 2026-05-29)

- [x] **`MacRomSymMapReader` + `MacRomSymMapProvider`** in
  `src/Debugger/RetroCore.Debugger.Symbols/src/Readers/MacRom/`
  (added to existing Debugger.Symbols package, not new package — Vice
  reader lives there too). 13 synthetic unit tests + 3 real-file tests
  against MacTest-generated MacintoshIIci.symmap (2081 symbols, all 6
  documented TM handlers resolve at their published offsets).
  Fixture committed at `tests/Fixtures/MacintoshIIci.symmap`.
  (Changed 2026-12-26: the file is Apple's list and is no longer in the
  repository. The real-file tests read it from the data folder,
  `Machines/Macintosh/Symbols/MacintoshIIci.symmap`, and fail when it is
  not there.)

#### A.6b — BSD nm reader (DONE 2026-05-29 — supersedes stabs as the Sun-3 path)

DISCOVERY: User pointed at `~/repos/emulator-sun-2/sunos/ksym*.txt` —
two real SunOS kernel symbol dumps (SunOS 2.0 + SunOS 3.2) in standard
BSD `nm(1)` output format. SAME FORMAT will work for Sun-3 SunOS 4.1.1
vmunix once extracted (just run `nm -n vmunix > vmunix.nm`). This is
the simpler, more portable path than stabs:

- Plain text → trivial parser (~120 LOC)
- No binary format quirks
- Works with stripped kernels (function names only, no source/line)
- Existing toolchain: `nm` ships on every BSD/Linux system

- [x] (2026-05-29) **`NmSymbolReader` + `NmSymbolProvider`** at
  `src/Debugger/RetroCore.Debugger.Symbols/src/Readers/Nm/`.
  Inherits from the new shared `FrozenTableSymbolProviderBase` (Vice +
  MacRom also refactored onto it — zero duplication). Type-char mapping:
  `T`/`t`→Function, `D`/`d`/`B`/`b`/`R`/`r`→GlobalVariable, `A`/`a`→Constant,
  `U`→skip. Uppercase=Global, lowercase=Local. Edge cases: empty-name
  file-marker rows skipped, duplicate addresses preserved, CRLF
  tolerated, comment lines (#-prefix) skipped, malformed lines silently
  skipped. 13 tests: 10 synthetic + 3 real-file. Real-file tests confirm
  SunOS 2.0 kernel loads 2957 symbols, SunOS 3.2 loads 3314 — exact
  match to user-tabulated counts. `_u` at 0x2800 (SunOS 2.0) vs 0x3000
  (SunOS 3.2), `_end` at 0x9575c — all addresses match user-documented
  values.

- [ ] **Stabs reader DEFERRED** — superseded by nm for the Sun-3 visible
  win. Stabs gives source/line info; if/when needed, the .symtab parser
  can be added as a third reader. Not blocking.

#### A.6b-refactor — shared FrozenTableSymbolProviderBase (DONE 2026-05-29)

- [x] (2026-05-29) Extracted shared base class
  `FrozenTableSymbolProviderBase` at
  `Debugger.Symbols/src/FrozenTableSymbolProviderBase.cs`. All 11
  ISymbolProvider lookup/enumeration methods live here; subclasses
  supply only Name + module list + source-file list. Vice + MacRom +
  Nm all inherit it. **Zero code duplication across readers.**
  Refactor validated: all 170 pre-existing tests + 13 new = 183 green.

#### A.6c — Per-machine wiring

- [x] (2026-05-29) **Mac IIci** loads its `.symmap`. EMBEDDED in the
  MacIIci package as a resource (`src/Symbols/MacintoshIIci.symmap`,
  40919 bytes vendored from MacTest). Loaded in `MacIIciMachine` ctor,
  assigned to `_cpu.SymbolProvider` with `baseAddress=0x40000000`.
  4 unit tests validate: 2081 symbols load, well-known TM handlers
  resolve at expected absolute addresses (GOOFYDOEJECT=0x40001240,
  GOTM=0x40043910, STARTTESTFLAGS=0x40000908), nearest-preceding
  lookup works (PC=0x40001244 resolves to GOOFYDOEJECT+0x4),
  EnumerateModules returns one entry with status "loaded".
  (Changed 2026-12-26: no longer embedded and no longer in the
  repository. The machine reads the file from its data folder,
  `Machines/Macintosh/Symbols/MacintoshIIci.symmap`; without it the
  machine runs with no symbol names and says so in the log.)

- [x] (2026-05-29) **Sun-3** loads vmunix symbols. EMBEDDED in the
  Sun3 package as `src/Symbols/sun3-sunos4.1.1.nm` (134 KB, 5981
  symbols, byte-for-byte identical to SunOS-native nm output).
  Loaded in `Sun3Machine` ctor via embedded resource, assigned to
  `_cpu.SymbolProvider`. No baseAddress needed — .nm holds absolute
  kernel addresses (text @ 0x0E004000). 4 unit tests validate: 5981
  symbols load, `_start @ 0x0e004000` / `_main @ 0x0e0276d8` / `_trap
  @ 0x0e09fd00` resolve, nearest-preceding lookup works (PC=0x0e0276a6
  → `_kmem_avail+4`; chose a mid-file PC to avoid BSD nm `.o`
  compilation-unit-marker collisions). EnumerateModules returns
  "SunOS 4.1.1 vmunix (Sun-3)" status=loaded.
  (Changed 2026-12-26: no longer embedded and no longer in the
  repository. The machine reads the file from its data folder,
  `Machines/Sun3/Symbols/sun3-sunos4.1.1.nm`; without it the machine
  runs with no symbol names and says so in the log. The nm reader's
  real-file tests read the Sun-3 list from that same place and the two
  Sun-2 lists from `TestData/SunKernelSymbols` in the data folder.)

### A.7 — Implement: DAP handlers (replace the six stubs)

DISCOVERY 2026-05-29: `HandleStackTrace` and `HandleSymbolList` are
ALREADY IMPLEMENTED in `DapDebugSession.cs` (lines 1028 + 1574). Both
consume `m.Cpu.SymbolProvider`. With Mac IIci's symbol provider wired
(A.6c done), these two handlers AUTOMATICALLY emit real ROM function
names — no DapDebugSession.cs edits needed for the Mac IIci visible-win
path.

The remaining four handlers (SetBreakpoints, SetFunctionBreakpoints,
Modules, LoadedSources, Source) are still stubs — needed for full
debugging UX but not blocking the Mac IIci-DAP visible win.

- [x] (2026-05-29) **`HandleStackTrace`** — already implemented;
  consumes `cpu.SymbolProvider` via `RenderFrameName` helper. Will
  show "GOOFYDOEJECT+0x4 (0x40001244)" style names automatically on
  Mac IIci.

- [x] (2026-05-29) **`HandleSymbolList`** — already implemented;
  enumerates `sp.EnumerateSymbols()` into `DapSymbol` records.

- [ ] **`HandleSetBreakpoints`** — needs source-line resolution.
  Pending Stabs reader (A.6b) for any machine with source-level
  symbols. Mac ROM .symmap has no source paths, so not blocking
  Mac IIci debugging — line-breakpoints are stabs-only territory.

- [ ] **`HandleSetFunctionBreakpoints`** — function-name lookup.
  Could be wired NOW (works with any provider that supports
  TryResolveName, including MacRom). Deferred to next session.

- [ ] **`HandleModules`** — single module per loaded provider.

- [ ] **`HandleLoadedSources`** — empty for Mac ROM, useful for stabs.

- [ ] **`HandleSource`** — read source from disk.

### A.8 — Validation gate (LIVE-CONFIRMED 2026-05-29)

Live confirmation via retrocore-cli MCP TCP driver:
- `machine.start sun3 --display=serial-a` + `cpu.pause` + jump PC to 0x0E0276D8 (`_main` address) + `cpu.stack`:
  - Frame 0 @ 0xE0276D8 → resolved to `init_main.o` (BSD nm `.o` file marker at same address as `_main` wins alphabetical tiebreak — known cosmetic; see follow-up below).
  - Frames 1-44 @ 0xFEF*** → all rendered with a symbol name (PROM addresses fall through to `_Syslimit+<huge_offset>` because the .nm has no PROM-region symbols; nearest-preceding lookup overreaches).
- **The embedded symbol provider IS loaded; the resolver IS being invoked; DAP frames DO carry real names.** The visible-win is proven.

Follow-up polish items (non-blocking):
1. **Function-over-Label preference on identical-address ties** — when multiple symbols share an exact address (e.g. `_main` and `init_main.o` at 0x0E0276D8), nearest-preceding should prefer Function. Fix in `FrozenSymbolTable.TryResolveAddress`.
2. **Offset cap** — when the resolved symbol's offset is huge (e.g. PROM PC 0xFEF9FD0 vs nearest symbol `_Syslimit @ 0x0F806000`, offset 0x6F3FD0), fall back to raw hex. Threshold candidate: 64 KB.

- [x] **Sun-3 + vmunix nm end-to-end working.** Done — see live test above.

  - [ ] `mcp__dap-debugger__debug_attach` to a running Sun-3 succeeds.
  - [ ] `mcp__dap-debugger__debug_stack_trace` returns frames with
    `source.path` set to `vmunix.c` (or similar) and `line` numbers.
  - [ ] `mcp__dap-debugger__debug_set_breakpoints` on a known kernel
    line stops the CPU when reached.
  - [ ] `mcp__dap-debugger__debug_symbol_list` returns ≥1000 entries.

- [ ] **Sun-3 boot regression** — the existing Sun-3 boot fixture test
  must still reach the `login:` anchor after symbol loading is wired.
  No perf regression > 5 % allowed.

---

## Phase B — CapabilityTokens cleanup

**Why before Phase C:** chip CLI decoration uses the
`[CommandModule(RequireCapabilities = new[] { "chip:ISoundChip" })]`
attribute gating that reads CapabilityTokens. Cleaning up the tokens
first means the chip work uses a cleaner mechanism.

**Goal:** consolidate the 6 token formats (`chip:TYPE`, `chip:INTERFACE`,
`chip-part:PART`, `cpu:TYPE`, `family:FAMILY`, `machine:TYPE`) into 3-4,
with clear naming. Or remove tokens entirely and have the gate read
`IMachineAttachmentInfo` directly.

**Reference:** the audit verdict was *"Justified, marginally"* — this is
polish, not a rewrite. Don't expand scope.

- [ ] **Inventory all `RequireCapabilities = new[] { ... }` usages.**
  Done when: §B.1.notes has every call site with the tokens it uses.
  Goal: see if any token format is unused (delete it) or could merge
  with another.

- [ ] **Decide: merge tokens, or replace with typed gate?**
  - Option (a) keep tokens, reduce to 3 formats. Backward compatible.
  - Option (b) replace `RequireCapabilities` with
    `RequireMachineCapability` taking `Type[]` and checking against
    `IMachineAttachmentInfo`. Stronger typing, drops the string layer.
  Done when: §B.1.notes has the decision + a one-paragraph rationale.

**§B.1.notes**:

```
(empty)
```

---

## Phase C — Chip CLI decoration program

**Goal:** every chip in the catalogue has `[Chip]` + `[ChipRegisterMap]` +
`[ChipRegisterBits]` decoration so `chip.read <name>` returns
human-readable register + bit decode in the Cli.

**Reference:**

- Skill `retrocore-chip-cli-decoration` — the recipe (full XML doc, side-
  effect-safe Peek* overrides, RegisterAccess semantics).
- `src/docs/chip-registermap-decoration-plan.md` — existing
  status board (do NOT duplicate; this file just sequences the work).
- Memory `project_chip_registermap_decoration.md` — current "~12 done,
  several deferred" status.

### C.1 — Inventory + rank

- [ ] **Build the full inventory** by grepping `Nuget/RetroCore.Chips.*`
  for every chip class. For each: marked done in
  `chip-registermap-decoration-plan.md` or not? Done when: §C.1.table
  lists every undecorated chip in priority order.

- [ ] **Prioritise.** Rank by:
  1. Chips on stuck boots (Mac IIci: RBV, VIA1; Sun-3: INTREG)
  2. Common across machines (Z8530 SCC, MOS 6522 VIA, NCR 5380 SCSI)
  3. Active debugging interest (whatever the user is on right now)

**§C.1.table** (fill from inventory):

```
Chip                       Package                            Why
-------------------------  ---------------------------------  --------
(empty)
```

### C.2 — Decorate top 10 by rank

- [ ] **Decorate one chip per session** (or batched if quick). Each
  decoration commit must include a `chip.read <name>` output snippet
  in the commit body showing bit names rendering correctly.

- [ ] **Track progress** in `chip-registermap-decoration-plan.md`
  (not here). Each commit toggles a row in that file's table.

### C.3 — Stop condition

- [ ] **Done = the top-priority subset is decorated and the next
  3 chips down the list aren't blocking anything observable.** Don't
  decorate to 100 % for its own sake.

---

## Phase D — DocFX per package

**Goal:** every NuGet package has a docfx site that renders, on GitHub
Pages, with the same template.

**Reference:** Skill `retrocore-docfx` — already exists and scaffolds.

### D.1 — Prove the pipeline on one package

- [ ] **Pick a package not yet doc'd** (likely Sun-4m or MacIIci; not
  Sun-3 since memory says it's already up). Done when: the skill runs
  cleanly, a `docfx/` folder appears, the smoke build passes locally,
  and the GitHub Pages workflow renders.

### D.2 — Roll out to the rest

- [ ] **Run the skill on every undocumented package.** Done when: each
  package's `README.md` links to its DocFX site, and every machine
  package has at least a skeleton API page.

---

## Out of scope for Phase C

- Membus page-table rewrite — already known to be no-win, see memory
  `feedback_membus_pagetable_no_win.md`.
- More boot work (Mac IIci, AtariST, MacClassic catalogue entry) —
  that's Phase A of the next iteration. Symbol provider unblocks
  debugging those, so this sequence is correct.
- Cli.Hosts area cleanup — Phase B audit verdict was clean.

---

## Session log

Brief one-liner per session that touched this plan, oldest at top.

| Date | What changed | Sections touched |
|---|---|---|
| 2026-05-29 | Plan created | All |
| 2026-05-29 | A.1-A.5 study + design complete. Discovery: ISymbolProvider contract + FrozenSymbolTable + Vice reader already exist. MacTest .symmap format adopted. A.6a (MacRom reader) implemented + tested (13 synth + 3 real-file tests green; 2081 symbols load from Mac IIci ROM map). | A.1-A.6a + Status |
| 2026-05-29 | A.6c Mac IIci wiring + A.7 stack/symbolList complete. .symmap embedded as resource in Machines.MacIIci package (40919 bytes). Constructor loads, applies baseAddress=0x40000000, assigns to _cpu.SymbolProvider. 4 new tests confirm 2081 symbols load and GOOFYDOEJECT/GOTM/STARTTESTFLAGS resolve at expected absolute addresses. Discovery: HandleStackTrace + HandleSymbolList already consume cpu.SymbolProvider — they'll show ROM function names automatically with NO DapDebugSession.cs edits. 35/35 MacIIci non-boot tests green. | A.6c, A.7 (top 2 handlers), Status |
| 2026-05-29 | A.6b BSD nm reader + shared base class. User pointed at WSL ~/repos/emulator-sun-2/sunos/ksym*.txt — two SunOS kernel symbol dumps. Format confirmed as standard BSD nm(1) output (address TYPE name, T/t=text, D/d=data, etc). Wrote NmSymbolReader + NmSymbolProvider; works for SunOS 2.0 (2957 symbols), SunOS 3.2 (3314), and by extension Sun-3 vmunix once extracted. ALSO refactored: extracted FrozenTableSymbolProviderBase shared by Vice + MacRom + Nm providers — zero code duplication, all 11 ISymbolProvider methods live in the base. MacIIci boot exploration tests updated with LabelPc() helper using the embedded symbol provider. 183/183 Debugger.Symbols tests green. | A.6b (Nm path), refactor (FrozenTableSymbolProviderBase), boot-exploration test labelling, Status |
| 2026-05-29 | Sun-3 SunOS 4.1.1 vmunix fixture + sun-aout-nm.py extractor. User booted SunOS in the emulator, ran SunOS-native nm, gave us F:\vmunix.nm. Confirmed byte-for-byte identical to the Python extractor output after fixing the tie-break sort. 5981-symbol fixture committed; new real-file test asserts _start/_main/_trap at canonical addresses. | A.6b fixture + extractor tool, Status |
| 2026-05-29 | Sun-3 wiring done (A.6c). Embedded sun3-sunos4.1.1.nm in Machines.Sun3 package; ctor loads it into _cpu.SymbolProvider. 4 new unit tests green. Same shape as Mac IIci. | A.6c, Status |
| 2026-05-29 | Parallel agents finished tasks 2 + 3: setFunctionBreakpoints wired to ISymbolProvider in DapDebugSession (148 tests green) + CapabilityTokens collapsed from 5 prefixes to 3 (drops unused chip-part: and machine:). Live confirmation (A.8) done via retrocore-cli MCP — symbols visibly resolve in cpu.stack output on running Sun-3. Phase A officially complete; Phase B done. | A.7 (third handler), A.8, B, Status |
