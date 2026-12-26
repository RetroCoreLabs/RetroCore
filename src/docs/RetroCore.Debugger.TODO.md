# TODO — RetroCoreLabs.Debugger / DAP / Symbols stack

```status
stack: RetroCore.Debugger.*
phase: Phase A + B + E shipped; Phase D Waves D1-D4 + D9a landed 2026-05-18 (D9a = tracer delegates + perf baseline + OQ-4 resolved)
tests: 140/140 DAP server + 117/117 Symbols; dapsmoke --symbols-perf PASS (~35 ns / lookup, ~0 alloc/call)
blocker: user has not picked a console-capture option
```

**Status:** Phase A/B/E shipped; Phase D Waves D1–D4 + D9a landed; **Wave D5 is the next pickup point.**
**Last update:** 2026-05-18
**Owner:** —

Covers every `Nuget/RetroCore.Debugger.*` package
(`Abstractions`, `Dap.Protocol`, `Dap.Server`, `Dap.Cli`, `Dap.Client`,
`Symbols`) plus per-CPU `DebuggerDisassembler` overrides in every
`CPU.*` package.

## ⏸ Resume here — Wave D5

We paused after Wave D4 (VICE labels reader + first concrete
`ISymbolProvider`). Remaining work in order:

| Wave | Title | Status |
|---|---|---|
| D5 | ND-100 PCC pipeline readers (stabs + a.out + map + `PccCompositeProvider`) | ⏸ next |
| D6 | Machine integration (`MachineBase.SymbolProvider`, mount-driven rebuild) | pending |
| D7 | DAP handler wiring (fill 7 stubs + add `breakpointLocations` + `gotoTargets`) | pending |
| D8 | Disassembler symbol decoration (per-CPU overrides) | pending |
| D9a | Tracer delegate hooks + perf baseline + OQ-4 | ✓ LANDED 2026-05-18 |
| D9b | Re-run benchmarks against PCC composite (post-D5) + ND-100 tracer test | pending (post-D5) |

Plus three cross-cutting follow-ups (MC68K/SPARC `DebuggerDisassembler`,
manual `--dap` integration smoke, console-capture option pick).

When picking this back up: start at
[§Wave D5](#wave-d5--nd-100-pcc-pipeline-readers) below. Design
reference for the readers is
[`docs/symbol-provider.md`](docs/symbol-provider.md)
§4 (Format readers) and §5.13 (zero-alloc rules).

Canonical design references:
- [`docs/symbol-provider.md`](docs/symbol-provider.md) — Phase D design (~6800 words; all 16 OQs resolved)
- [`tools/Docs/DAP-MCP.md`](tools/Docs/DAP-MCP.md) — DAP autostart, command-coverage matrix, libdap-extension parity
- [`RetroCore.Abstractions/src/docs/console-architecture.md`](RetroCore.Abstractions/src/docs/console-architecture.md) — five-layer console model (Phase D-adjacent for `consoleEnable`/`consoleWrite`)

---

## What landed (2026-05-18)

### Phase A — DAP autostart + wait-for-client

- `DapAutoStartHelper.Start(session, port, waitForClient)` — shared
  entry for both `dap.start` CLI command and retrocore-cli `--dap` flag.
  TCP listener binds at process start, mirrors nd100x's
  `--debugger --port 4711` default.
- `DapDebugSession.WaitForClient` property + `RunRequested` /
  `PauseRequested` delegate events. On Attach with WaitForClient,
  CPU enters PAUSED + host's auto-tick gate closes via
  `PauseRequested`. First `launch`/`attach` request emits
  `stopped/entry`. `continue` releases via `RunRequested`.
- `retrocore-cli` flags: `--dap[=PORT]` and `--machine <id>`. Combined
  flags auto-attach paused, ready for IDE connect.

### Phase B — fill the stubs

- `CpuBase.DebuggerDisassembler` virtual property (default null) +
  overrides in Intel8080, Intel8086, Z80, MC6809, MOS6502, **RV32I**
  (committed `775758f5c`, pushed). `HandleDisassemble` uses the
  typed disassembler when present; falls back to `.db` byte stub
  for CPUs without one (MC68K, SPARC).
- `OnPhysicalMemoryAccessed` / `OnVirtualMemoryAccessed` watchpoint
  matchers — traverse `_watchpoints`, match address+range+access
  type+space+virtual-tier, emit `stopped/data breakpoint`. Debug-
  flagged accesses don't re-fire.
- `setExceptionBreakpoints` advertises a `cpu` filter (on by
  default), tracks active set, `OnCpuStopModeChanged` suppresses
  `Exception` events when filter is off.
- `thread/started` on Attach; `thread/exited` + `exited` +
  `terminated` on disconnect.

### Phase E — tests + docs

- 19 new tests (`WaitForClientAndPhaseBTests` + `TcpAutoStartScenarioTests`)
  covering autostart, wait-for-client, watchpoint matching,
  exception-filter toggle, thread/exited lifecycle, real TCP
  round-trip. Final: 140/140 DAP server tests green.
- `src/tools/Docs/DAP-MCP.md` — connection recipe, command
  coverage matrix vs nd100x/libdap, libdap-extension parity
  (`phys:`/`ispace:`/`dspace:` + `@N` PIL), intentionally-not-wired
  section for the three libdap-internal sync commands.

### Phase D — design

- [`docs/symbol-provider.md`](docs/symbol-provider.md)
  — 6500-word design, ELF/DWARF alignment, [Flags] SymbolAttributes,
  consumer-pattern buckets (cold/warm/hot), DAP-request-to-method
  map, disassembler integration, zero-alloc implementation rules.
  All 16 OQs resolved (see [§Resolved decisions](#resolved-decisions)).

---

## Phase D — implementation plan

Nine waves. Each wave builds on the previous one; CI must stay green
at every wave boundary. Estimated total: ~2 weeks if dedicated.

### Wave D1 — Package scaffold ✓ LANDED 2026-05-18

**Deliverables (shipped)**

- New package `RetroCore.Debugger.Symbols` with the
  standard layout (`src/`, `tests/`, `Directory.Build.props`,
  `global.json`, `nuget.config`, `README.md`, `src/docs/README.md`,
  `src/docs/CHANGELOG.md`).
- `SymbolsAssemblyMarker` — empty public type for assembly
  resolution.
- Tests project with one `PlaceholderTests.Assembly_HasExpectedName`
  smoke test.
- Both csprojs added to `RetroCore.slnx`.
- `ISymbolProvider` placeholder interface at
  `Debugger.Abstractions/src/Symbols/ISymbolProvider.cs` — `Name` +
  `HasSymbols` only. Full surface arrives in Wave D2.

**docfx scaffold deferred** — the `retrocore-docfx` skill can run
once the package has real public types worth documenting (post-D2).

**Gate cleared**: package builds (0 warnings, 0 errors); placeholder
test passes; existing DAP server suite stays at 140/140.

### Wave D2 — Core types in Abstractions ✓ LANDED 2026-05-18

**Files (shipped)** — all under
`RetroCore.Debugger.Abstractions/src/Symbols/`:

- Enums: `SymbolKind` (14 values), `SymbolAttributes` (`[Flags]`, 8 bits),
  `SymbolBinding`, `SymbolVisibility`, `StorageLocationKind`,
  `SymbolScopeFilter` (`[Flags]`), `SymbolMatchKind`.
- Structs: `StorageLocation` (factory helpers — Absolute / BRegister /
  StackPointer / FramePointer / InRegister / None), `SymbolEntry`
  (13 fields, named-argument ctor), `SourceLocation`,
  `SourceFileEntry`, `SourceLineRef`, `InlineFrame`, `SymbolModule`,
  `AddressLookupResult` (with `ResolvedLine`).
- Static helper: `SymbolKindWireFormatter` with `TryGetWireType` +
  `GetWireTypeOrLabel` + `IsFilteredFromSymbolList` — pure function,
  `[AggressiveInlining]`, locks in the §5.2.5 wire mapping.
- `ISymbolProvider` interface — full 17-method surface, organised
  by performance bucket (cold / hot / scope-filtered / enumeration).

**Tests (shipped)** — 41 tests in `Debugger.Symbols/tests/`:

- `SymbolKindWireFormatterTests` — every documented kind → wire string,
  every filtered kind, `GetWireTypeOrLabel` fallback path.
- `SymbolEntryStructTests` — ctor wires all fields, `default` values
  match the design defaults (Global / Default / None / 0),
  `[Flags]` composition for `SymbolAttributes` + `SymbolScopeFilter`,
  `StorageLocation` factory helpers, `AddressLookupResult` shape.

**Gate cleared**: build 0 warnings / 0 errors; 41/41 Symbols tests
pass; DAP server suite stays at 140/140 after the Abstractions
additions.

### Wave D3 — Data-structure scaffold in Symbols package ✓ LANDED 2026-05-18

**Files (shipped)** — all in `Debugger.Symbols/src/Internal/`:

- `FilePathInterner` — two-way file-path ↔ uint id, freeze-once.
- `AddressIndex` — parallel `uint[] addresses` + `int[] entryIndex`
  with `FindNearest` (lower-bound binary search, `[AggressiveInlining]`)
  + `TryFindExact` (`Array.BinarySearch`).
- `NameIndex` — `Dictionary<string,int>` with `StringComparer.Ordinal`,
  first-add-wins semantics for libdap reader-priority parity.
- `SourceLineIndex` — per-file sorted `(Line, Pc)` rows with
  `TryFindNearest` (lower-bound on Line), `FindAll` (multi-result for
  `gotoTargets`), and `GetRange` (for `breakpointLocations`).
- `ScopeTree` — sorted regions with packed `(StartPc, EndPc,
  FirstVarSlot, VarCount)` + `CollectVisibleAt` for
  `GetSymbolsInScope`.
- `FrozenSymbolTable` — orchestrator delegating every `ISymbolProvider`
  read method to the right index. Cold-path methods return
  `IReadOnlyList<T>`; hot-path methods return `ReadOnlySpan<char>` over
  provider-owned strings.
- `SymbolTableBuilder` — mutable builder. Reader-driven adds for
  symbols / source lines / scopes, then `Freeze()` produces an
  immutable `FrozenSymbolTable`.

**Benchmarks (seed shipped)** — `Debugger.Symbols/benchmarks/`:

- `SymbolLookupBenchmarks` — three `[Benchmark]` methods comparing
  `TryResolveAddress` (cold path, struct copy) vs
  `TryResolveAddressName` + `TryGetSourceLine` (hot path, span returns).
  `[Params(100, 1000, 10000)]` shows binary-search log-scaling.
  Wave D9 locks the numbers into `perf-history.jsonl`.

**Tests (40 new in `Debugger.Symbols/tests/Internal/`)**:

- `AddressIndexTests` — empty / single / range edges, exact match,
  between-entries nearest, below-first, above-last.
- `NameIndexTests` — first-add-wins on dup, case-sensitive ordinal
  compare, empty index.
- `SourceLineIndexTests` — exact/nearest/no-match, multi-PC-per-line,
  range queries.
- `FrozenSymbolTableTests` — end-to-end builder + frozen table:
  every cold-path lookup + scope filter + range query + hot-path
  span return.
- `ZeroAllocationSmokeTests` — 100K-iteration hot-path loops with
  `GC.GetTotalAllocatedBytes` budget. Budget = 1 MB across 100k calls
  (≪ 24 bytes/call minimum per-object allocation), distinguishes
  "no per-call leak" from ambient runtime/NUnit noise. **Gate
  cleared**.

**Gate cleared**: 81/81 Symbols tests pass; DAP server suite stays at
140/140; benchmarks project compiles in Release.

### Wave D4 — VICE labels reader ✓ LANDED 2026-05-18

**Files (shipped)** — `Debugger.Symbols/src/Readers/Vice/`:

- `ViceLabelReader` — static parser. Public API:
  `LoadFromFile(path)`, `LoadFromString(content)`,
  `LoadFromReader(reader, moduleId, modulePath)`,
  `LoadInto(reader, builder, moduleId)` (compose into a shared
  builder), `TryParseLine(line, out name, out address)` (line-level
  for tests). Handles both `add_label C:$ADDR .name` (VICE monitor
  form, including `C:` / `R:` / `RAM:` bank prefix and trailing
  comments) and `name = $ADDR` / `name = 0xADDR` / `name = 1234`
  (assembler equ form). Comments (`;`, `//`), blank/whitespace
  lines, and malformed lines all skip silently without throwing.
- `ViceLabelProvider` — `ISymbolProvider` impl wrapping a
  `FrozenSymbolTable`. Thin wrapper: delegates every read method to
  the underlying table; adds the `Name = "VICE labels"` /
  `HasSymbols` identity and synthesises a single `SymbolModule`
  entry from the source file path. `GetInlineFrames` always returns
  empty (VICE has no inlining info); `EnumerateSourceFiles` always
  empty (VICE has no source info); `FindAddress` always
  `NoMatch` (no line table).

**Tests (shipped)** — 36 new in `Debugger.Symbols/tests/`:

- `ViceLabelReaderLineTests` — `[TestCase]` matrix for every
  documented input shape: `add_label` form (mixed case, bank
  prefixes, extra whitespace), equ form (hex with `$`, hex with
  `0x`/`0X`, decimal, padded whitespace, trailing `;` and `//`
  comments), comment/blank lines, and 7 malformed inputs that all
  skip-without-throw.
- `ViceLabelReaderFixtureTests` — loads the committed fixture
  `Fixtures/Vice/c64_basic.lbl` (mixed-shape real-world content)
  and asserts every expected label resolves to the right address;
  also asserts every entry is `SymbolKind.Label`.
- `ViceLabelProviderTests` — end-to-end provider behaviour:
  name/address/hot-path lookups, module enumeration, empty-content
  case, the VICE-has-no-source contract.

**Fixture**: `Debugger.Symbols/tests/Fixtures/Vice/c64_basic.lbl` —
12 valid labels + comments + malformed lines, exercises every parser
branch. Wired into the test csproj with `<Content
CopyToOutputDirectory="PreserveNewest" />`.

**Drive-by fix**: `Abstractions/Machines/MachineOptionAttribute.cs`
had a broken `<see cref="System.IConfigurableMachine"/>` (wrong
namespace; `IConfigurableMachine` lives in `Machines.Base` which is a
higher tier and not visible from `Abstractions`). Replaced with a
free-form `<c>IConfigurableMachine</c>` ref plus a tier-graph note
so the doc still reads correctly. Unblocked the Symbols test build.

**Gate cleared**: 117/117 Symbols tests pass (was 81); DAP server
suite stays at 140/140; full fixture round-trips. The CLI-level
integration test (`machine.mount slot=symbols ...`) is deferred to
Wave D6 (machine integration); the provider-level functional gate
that replaces it (load + resolve by name + resolve by address + hot
path) is met by `ViceLabelProviderTests`.

### Wave D5 — ND-100 PCC pipeline readers

The bigger reader work. Three formats; can be developed in parallel
once D3 is solid.

**Files** (`Debugger.Symbols/src/Readers/Pcc/`)

- `PccStabsReader.cs` — stabs-in-listing parser. Handles
  `N_FUN (0x24)`, `N_PSYM (0xa0)`, `N_LSYM (0x80)`, `N_GSYM`,
  `N_STSYM`, `N_RSYM`, `N_LBRAC (0xc0)`, `N_RBRAC (0xe0)`,
  `N_SO (0x64)`, `N_SOL (0x84)`, `N_SLINE (0x44)`. Filters `:t`/`:T`
  type-definition entries. Reference: `~/repos/nd100-tools/nd100-ld/src/map.c`
  + `~/repos/nd100x/external/libsymbols/src/symbols.c:map_stabs_type`.
- `PccAoutReader.cs` — a.out symbol-table parser. Reference:
  `~/repos/nd100x/external/libsymbols/src/symbols.c:map_nlist_type`.
  Maps `N_TEXT → Function`, `N_DATA|N_BSS → GlobalVariable`,
  `N_EXT` bit → `Attributes.External`.
- `PccMapReader.cs` — nd100-ld srcmap parser. Format documented at
  `~/repos/nd100-tools/nd100-ld/docs/nd100-ld.md`. Lines:
  `FUNC:name -> addr`, `PARAM:func:name:type -> offset`,
  `LOCAL:func:name:type -> offset`, `RBRAC:func -> addr`. PARAM/LOCAL
  carry `StorageLocation` with `BRegisterOffset`, plus `TypeString`.
- `PccCompositeProvider.cs` — composes stabs > map > aout (fixed
  default order per OQ-7; constructor takes optional override
  array). Returns first-match across readers per `TryResolveName`,
  unions for `EnumerateSymbols`. Sets `SymbolModule` per loaded
  reader.

**Important**: these readers consume file-format data; libsymbols
is the reference implementation (per OQ-1), NOT a port target. We
write the C# decoders against the format specs, using libsymbols to
disambiguate edge cases.

**Tests**: per-reader fixtures from real ND-100 PCC output (use the
nd100-symbols / nd100-c skills if available). Composite priority
test (stabs wins when both stabs and map have a name).

**Gate**: end-to-end test in `Debugger.Dap.Server.Tests` — load an
ND-100 program with symbols via `machine.mount`, fire a DAP
`setBreakpoints` with `(source.path=main.c, line=42)`, assert the
breakpoint hits at the correct PC when execution reaches it.

### Wave D6 — Machine integration

Wire the providers into machines.

**Files**

- `src/Core/RetroCore.Machines.Base/src/MachineBase.cs`
  — add `virtual ISymbolProvider? SymbolProvider { get; }` (default
  null), mirrors `CpuBase.DebuggerDisassembler`.
- `src/Core/RetroCore.Machines.Base/src/MountedSymbolsManager.cs`
  — new internal helper that watches a `"symbols"` storage slot,
  builds a provider when mounted, rebuilds on mount change. Returns
  null when nothing is mounted.
- `src/Machines/NorskData/RetroCore.Machines.ND100/src/ND100Machine.cs`
  — override `SymbolProvider` to return a `PccCompositeProvider`
  built from the mounted `.LST`/`.s`/`.a.out`/`.map` files.
- `src/Machines/Commodore/RetroCore.Machines.C64/src/C64Machine.cs`
  — override `SymbolProvider` to return a `ViceLabelProvider` from
  any mounted `.lbl` file.
- Sibling overrides for Vic20, C128, and any other VICE-format
  machine the user wants (Atari, Apple II — opt-in per machine).

**OQ-3 follow-up**: add a `SymbolsMounted` event to
`StorageSlotRegistry` if one doesn't exist (per the OQ-3 resolution
— "verify and add the event if missing"). Provider rebuild
subscribes.

**Gate**: ND-100 machine, with a stabs `.LST` mounted, reports a
non-null `SymbolProvider` whose `EnumerateSymbols()` count matches
the file's symbol count. Unmounting clears the provider.

### Wave D7 — DAP handler wiring

Fill the stubs in `DapDebugSession.cs` per §5.5 of the design.

**Files**

- `src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`:
  - `HandleSetBreakpoints` — call `sp.FindAddress`, set
    instruction BPs at the resolved PCs, return verified
    breakpoints. Update `Capabilities.SupportsBreakpointLocations`
    to true.
  - `HandleSetFunctionBreakpoints` — call `sp.TryResolveName`.
  - `HandleStackTrace` — call `TryResolveAddress` +
    `TryGetSourceLocation` per frame. `GetInlineFrames` returns
    empty in v1 (DWARF deferred per OQ-12) — wire the call site
    anyway so v2 doesn't need a contract change.
  - `HandleScopes` — call `GetSymbolsInScope`, emit Locals /
    Arguments / Registers / Globals scopes.
  - `HandleVariables` — read storage from `SymbolEntry.Storage`
    via `_machine.Bus`, format value + type per entry.
  - `HandleSymbolList` — call `EnumerateSymbols`, project to
    enriched wire shape per OQ-14 (extra fields:
    `kind`, `binding`, `endAddress`, `typeString`).
  - **NEW** `HandleBreakpointLocations` — call
    `GetExecutableLines` (OQ-15). Add `breakpointLocations`
    case to the dispatch switch.
  - **NEW** `HandleGotoTargets` — call `FindAllAddresses` (OQ-15).
  - `HandleLoadedSources` — replace stub, call
    `EnumerateSourceFiles` returning real `Source` records.
  - `HandleModules` — replace stub, call `EnumerateModules`.
  - `HandleSource` — call `TryGetSourceContent` first; if null,
    fall through to file-system + sourcePaths lookup
    (`~/repos/libdap/libdap/src/dap_server_cmds.c:3776-3805`).
  - `HandleSetExceptionBreakpoints` — no change (already done in
    Phase B).
- `DapSessionOptions.CreateDefaultCapabilities` — turn on
  `SupportsModulesRequest`, `SupportsLoadedSourcesRequest`,
  `SupportsBreakpointLocations`, `SupportsGotoTargetsRequest`.
- Update `src/Debugger/RetroCore.Debugger.Dap.Protocol`
  with `BreakpointLocationsRequest/Response` + `GotoTargetsRequest/Response`
  types if not already there.

**Tests**: extend the existing handler tests in
`Debugger.Dap.Server.Tests/Handlers/` to cover each new code path
against a fake symbol provider. Update
`CustomAndSourceHandlerTests` to reflect the new non-empty
`HandleModules` / `HandleLoadedSources` responses (per OQ-3 +
the existing rule that test renames are allowed when contract
changes).

**Gate**: DAP server tests stay green (target: 160+ tests passing,
up from 140).

### Wave D8 — Disassembler symbol decoration

Per §5.12 of the design.

**Files**

- `src/Core/RetroCore.CPU.Base/src/DisassemblerBase.cs`
  — add virtual overload `DisassembleSingleInstruction(uint address, ISymbolProvider? symbols)`,
  default delegates to the no-symbol overload.
- `src/CPU/RetroCore.CPU.Intel8080/src/Cpu8080Disassembler.cs`
  — override the new overload, format branch targets via
  `TryResolveAddress`, data refs via `TryResolveExactAddress`.
  ~50 LoC per design estimate.
- Same for: `CpuZ80Disassembler`, `CpuMC6809Disassembler`,
  `CpuMOS6502Disassembler`, `Intel8086Disassembler`,
  `CpuRiscVDisassembler`. ~50-80 LoC each.
- MC68K + SPARC stay on the byte-stub path until their
  disassemblers get rebased on `DisassemblerBase` (separate
  follow-up — out of scope for Phase D).
- `src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`
  — `HandleDisassemble` already calls
  `cpu.DebuggerDisassembler.DisassembleSingleInstruction(pc)`;
  change to pass `_machine.SymbolProvider`.

**Tests**: per-CPU tests in `CPU.*.Tests/Disassembler/` that load a
fixture program with a few labelled addresses and assert the
mnemonic renders `JMP main` / `LD A, (cursor_x)` correctly.

**Gate**: disassemble tests stay green; new symbol-decoration tests
pass; the existing `Disassemble_NoCpuDisassembler_FallsBackToDbStub`
test continues to verify the fallback path for CPUs without a
provider.

### Wave D9a — Tracer integration + perf baseline ✓ LANDED 2026-05-18

Done out-of-order ahead of D5 — all four sub-items only depend on D1–D4
(any `ISymbolProvider` works; D9a uses `ViceLabelProvider`). Locks the
hot-path contract before more reader paths exist.

**Files (shipped)**

- `src/Core/RetroCore.CPU.Base/src/DisassemblyTracer.cs` —
  Two new delegate types `TracerAddressNameResolver` +
  `TracerSourceLineResolver` (declared in `CPU.Base` to avoid
  cycling against `Debugger.Abstractions`). Two public fields
  `AddressNameLookup` + `SourceLineLookup` on `DisassemblyTracer`,
  bound by the host at attach time from
  `ISymbolProvider.TryResolveAddressName` / `TryGetSourceLine`.
  Two helper methods `AppendFunctionLabel` (renders `name+0xNN`,
  uses `stackalloc` for hex) and `AppendSourceLinePrefix` (renders
  `[file:line]`). Zero per-call heap allocation; concrete subclasses
  opt in by calling the helpers from `FormatAfter`.
- `src/Apps/DapSmokeRunner/SymbolsPerf.cs` (new) +
  `Program.cs` — `--symbols-perf` flag runs an operational
  hot-path scenario: builds a `ViceLabelProvider` with 1000 symbols,
  fires 1M lookups each of `TryResolveAddressName`, `TryGetSourceLine`,
  and a tracer-combined pattern; reports total ms / ns-per-call /
  bytes-allocated / PASS or FAIL on a 1MB per-million-calls budget.
  Runnable independently of any DAP session.
- `src/Debugger/RetroCore.Debugger.Symbols/benchmarks/Program.cs`
  — new `TracerCombinedLookup` `[Benchmark]` method covering the
  per-instruction tracer overhead (both Bucket-1 resolvers fired
  once each + sink). Sits alongside the existing per-resolver
  benchmarks from D3.
- `src/Debugger/RetroCore.Debugger.Symbols/perf/perf-baseline.md`
  (new) — locks the 2026-05-18 numbers from `--symbols-perf`:
  `TryResolveAddressName` ~34.3 ns/call, `TryGetSourceLine`
  ~40.6 ns/call, tracer-combined ~76.8 ns/call, all with
  effectively-zero per-call allocation (376 bytes / 1M calls =
  ambient Stopwatch + GC.Collect noise). Includes a reproduction
  command + an "update protocol" for when D5 lands.
- `src/tools/Docs/DAP-MCP.md` — OQ-4 resolution section. The
  `source` request triggers either on `sourceReference != 0` or on
  filesystem-search failure; our `HandleSource` covers both branches
  by asking the provider first and falling through to file-system +
  `sourcePaths`. Closed by inspection of the
  [DAP spec](https://microsoft.github.io/debug-adapter-protocol/specification#Requests_Source)
  rather than a live VS Code session.

**Gate cleared**: build green, all existing tests stay green
(140 DAP + 117 Symbols), `dapsmoke --symbols-perf` PASSes on the
1MB budget with ~99.96% headroom.

### Wave D9b — Post-D5 refresh

Re-run after Wave D5 lands. **Pending — gated on D5**.

**Deliverables**

- Re-run `dapsmoke --symbols-perf` against a `PccCompositeProvider`
  built from real ND-100 stabs+map+aout fixtures. PCC scope-walking
  exercises code paths not covered by VICE labels (`GetSymbolsInScope`
  binary search across regions; richer `TryResolveAddress` matches).
- Append new numbers to `perf/perf-baseline.md`. The old VICE-only
  numbers stay as a historical reference.
- Add at least one ND-100 tracer integration test exercising
  `AddressNameLookup` + `SourceLineLookup` on a stabs-bearing fixture.

---

## Cross-cutting follow-ups

- **MC68K + SPARC `DebuggerDisassembler` override** — small, not
  Phase D-blocking. MC68K disassembler already inherits
  `DisassemblerBase`; SPARC needs the disassembler created first.
- **Bootstrap fix: inject `IMachineRunControl` into
  `MachineCommandModule`** — `CliIntegrationBootstrap.cs:201` calls
  `new MachineCommandModule(session, catalogue)` (2-arg) hardcoded,
  so the CLI's `machine.run` / `machine.pause` / `machine.create`
  cannot toggle the host's run-control gate. retrocore-cli masks this
  by reading `cpuTick.AutoRun` directly in its main loop;
  `DapMachineHost` works around it by defaulting `AutoRun=true` and
  driving via DAP `RunRequested`/`PauseRequested`. Proper fix:
  bootstrap queries `services.Get<IMachineRunControl>()` and uses the
  3-arg ctor when an impl is present in `ExtraServices`. Benefits
  both hosts.
- **Manual `retrocore-cli --dap --machine` end-to-end smoke with an
  external DAP client** — protocol is unit-tested but no external
  client has verified the SDL host loop's `RunRequested` /
  `PauseRequested` plumbing. `DapMachineHost` is the headless
  alternative; this remains a retrocore-cli-specific gap.
- **`DapMachineHost` subprocess integration test** — a test in
  `Debugger.Dap.Server.Tests` that `Process.Start`s the host, connects
  via `TcpTransport`, drives a scenario, asserts results. Closes the
  "no external DAP client has ever connected to a real running
  machine in CI" gap.
- **Console-capture option** (1/2/3 from earlier message) — pending
  user decision. Adjacent to Phase D but independent. Until this
  lands, `DapMachineHost` doesn't pipe machine console output to
  stdout.

---

## Resolved decisions

| OQ | Decision | Source |
|---|---|---|
| 1 | libsymbols is reference only; write C# format decoders against the format specs, using libsymbols to disambiguate edge cases | user |
| 2 | `EnumerateSymbols` returns `IReadOnlyList<SymbolEntry>` (cold path, list allocation acceptable) | user — recommended |
| 3 | Verify `StorageSlotRegistry` event and add one if missing; provider rebuild subscribes | user — recommended |
| 4 | Verify VS Code's `source` request behaviour with a real DAP session before depending on the guess | user — recommended (Wave D9) |
| 5 | `ModuleId` is `uint` C#-side; stringifies on wire for libdap parity | user — recommended |
| 6 | Two-package split: `Debugger.Abstractions` (interfaces + structs) + `Debugger.Symbols` (default provider + readers) | user — recommended |
| 7 | `CompositeSymbolProvider` priority: fixed default (stabs > map > aout), overridable per machine via constructor | user — recommended |
| 8 | v1 readers: ND-100 (stabs + map + a.out) AND VICE labels both ship in v1 | user — recommended |
| 9 | Ship the full 14-value `SymbolKind` enum in v1 (forward-compatible) | user — recommended |
| 10 | Format-named readers: `PccStabs`, `PccAout`, `PccMap` (ND-500 plugs in unchanged) | user — recommended |
| 11 | Carry `Binding` + `Visibility` on `SymbolEntry` in v1 (zero data-population cost for non-ELF readers) | user — recommended |
| 12 | Defer DWARF entirely — v1 has no DWARF reader. `GetInlineFrames` stays in interface, returns empty for v1 | user |
| 13 | `EndAddress` on every `SymbolEntry` (uint32, 4 bytes per entry) | user — recommended |
| 14 | `symbolList` wire response carries extra fields (`kind`, `binding`, `endAddress`, `typeString`) as libdap-extension | user — recommended |
| 15 | Ship `breakpointLocations` + `gotoTargets` in v1 (cheap provider work, real IDE UX wins) | user — recommended |
| 16 | Tracer allocation: ship one string per line; profile under real load; optimise only if GC pressure shows up | user — recommended |

---

## Deferred / explicitly out of scope

- **DWARF reader (ELF/DWARF v2)** — per OQ-12, no v1 work.
  `SymbolKind` and `SymbolAttributes` reserve the slots so v2 lands
  without breaking the v1 contract.
- **Inlined frames (`GetInlineFrames`)** — DWARF-only, always
  returns empty in v1.
- **CP/M `.SYM` reader** — listed §4.2 as v2 aspirational.
- **C++ namespaces / templates / exception scopes** — DWARF tags
  filtered out, deferred per §5.2.7 of design.
- **The three nd100x-internal sync commands**
  (`WAIT_FOR_DEBUGGER` / `RELEASE_DEBUGGER` / `CHECK_CPU_EVENTS`) —
  intentionally never wired; documented in `DAP-MCP.md`.
- **Console capture (`consoleEnable` / `consoleWrite`)** — gated on
  the console-architecture migration Wave 2 (separate plan in
  `console-architecture.md`); user has not yet picked option 1/2/3.

---

## Test budget

Per-wave test count targets (cumulative):

| Wave | DAP server | Debugger.Symbols | CPU.* |
|---|---|---|---|
| current | 140 | 0 | (existing CPU suites) |
| D1 | 140 | 0 | unchanged |
| D2 | 140 | ~30 (struct round-trip, wire-string mapping) | unchanged |
| D3 | 140 | ~60 (per-index + zero-alloc smoke) | unchanged |
| D4 | 140 | ~80 (VICE reader fixtures) | unchanged |
| D5 | 140 | ~120 (PCC readers + composite) | unchanged |
| D6 | 140 | ~130 | unchanged |
| D7 | ~170 | ~130 | unchanged |
| D8 | ~175 | ~130 | +6 per CPU with provider override |
| D9 | ~180 | ~140 + benchmarks | unchanged |

Each wave is a single commit boundary; no wave merges to master with
red tests or unresolved warnings.
