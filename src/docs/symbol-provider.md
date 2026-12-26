# ISymbolProvider — Design Document

**Status:** Design draft. No code yet. Awaiting user review of §5 (contract) and §6 (open questions).

**Scope:** Unblock the four DAP requests currently stubbed in
`src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs`:
`setBreakpoints` (line 757), `setFunctionBreakpoints` (line 766), `source`
(line 1257), `loadedSources` / `modules` (lines 1240, 1250), and the
`symbolList` libdap extension (line 1277).

**Cross-references (do not duplicate):**
- `src\tools\Docs\DAP-MCP.md` — overall DAP server design and how the
  MCP bridge consumes DAP responses.
- `src\docs\storage.md` — `StorageSlotRegistry`; symbol files
  arrive through the same `machine.mount` plumbing.
- Skill `nd100-symbols` — ND-100 stabs / srcmap / a.out / libsymbols
  reference pipeline.
- Skill `nd100-debug` — how the nd100x DAP session is consumed today.

---

## 1. Prior art

Verified by reading the source. File:line citations.

### 1.1 libdap data model (C reference)

`/home/ronny/repos/libdap/libdap/include/dap_types.h:270-278`

```c
typedef struct {
    char *name;               /* Symbol name */
    uint32_t address;         /* Memory address */
    char *type;               /* "function", "label", or "variable" */
    char *source_path;        /* Optional source file path (may be NULL) */
    int line;                 /* Source line (0 if unknown) */
} DAPSymbol;
```

This is the **entire wire shape** libdap puts on the `symbolList` response.
No scope, no module, no length, no end-line, no type info. Three "kinds"
are defined as a free-form string. Every richer field (locals, params,
types) is held privately by the debugger callback and *not* exposed.

Adjacent shapes that touch symbols on the wire:

- `DAPStackFrame` (`dap_types.h:69-87`) — carries `name`, `valid_symbol`,
  `symbol_entry_point`, `source_path`, `source_name`, `line`, `column`.
  This is the data we feed every stack-frame response. The "function
  containing PC" lookup feeds `name` + `symbol_entry_point`; the
  "PC → file/line" lookup feeds `source_path` + `line`.
- `DAPDisassembledInstruction` (`dap_types.h:255-265`) — same idea: per
  instruction `symbol`, `source_path`, `source_name`, `line`, `column`.
- `DAPModule` (`dap_types.h:240-249`) — `id`, `name`, `path`,
  `symbol_status`, `symbol_file_path`. This is what populates the
  `modules` and `loadedSources` responses.
- `SymbolListContext` (`dap_server.h:577-583`) — host-side context the
  callback writes `symbols[]` + `symbol_count` into. Server then JSON-
  serialises and frees.

### 1.2 nd100x consumer (the only real production DAP debugger using libdap today)

Symbol storage is held in a process-global `SymbolTables symbol_tables`
(`/home/ronny/repos/nd100x/src/debugger/debugger.c:122`). Five sub-tables
are loaded eagerly at debugger init and consulted in priority order:

1. `symbol_table_stabs` — PCC-compiled C, line-level mapping
   (`debugger.c:429-431`, `802-803`, `866-867`, `899-900`).
2. `symbol_table_map` — linker-emitted name=addr map (`debugger.c:433-435`).
3. `symbol_table_aout` — function symbols from a.out
   (`debugger.c:437-439`).
4. `debug_info` — richer C structure with `symbol_function_t` /
   `symbol_variable_t` for locals (`debugger.c:1021-1023`).
5. The fallback chain is always: stabs → map → aout → debug_info.

All five tables are populated by `libsymbols`. Its API is in
`/home/ronny/repos/libsymbols/include/symbols.h`:

```c
symbol_table_t* symbols_create(void);
bool symbols_load_aout (symbol_table_t*, const char* filename);
bool symbols_load_stabs(symbol_table_t*, const char* filename);
bool symbols_load_map  (symbol_table_t*, const char* filename);

/* Lookup directions */
const symbol_entry_t* symbols_lookup_by_address(const symbol_table_t*, uint16_t);
const symbol_entry_t* symbols_lookup_by_name   (const symbol_table_t*, const char*);
bool                  symbols_find_address     (const symbol_table_t*, const char* filename,
                                                uint16_t* address, uint16_t* diff, int line);
const char*           symbols_get_file         (const symbol_table_t*, uint16_t);
int                   symbols_get_line         (const symbol_table_t*, uint16_t);
uint16_t              symbols_get_next_line_address(const symbol_table_t*, uint16_t);
```

So the supported lookup directions are:

| Direction | API | Used by |
|---|---|---|
| `name → addr` | `symbols_lookup_by_name` | `setFunctionBreakpoints` (`debugger.c:3834-3899`) |
| `addr → name` | `symbols_lookup_by_address` | stack frame name (`debugger.c:2365`) |
| `addr → file/line` | `symbols_get_file` / `symbols_get_line` | stack frame source loc (`debugger.c:428-439`) |
| `file+line → addr` (with tolerance) | `symbols_find_address` | `setBreakpoints` (`debugger.c:2831-2845`) |
| `next-line-addr` | `symbols_get_next_line_address` | `next` / step-over (`debugger.c:803, 815, 867, 870`) |
| enumerate-all | direct iteration of `symbol_table_t.entries[]` | `cmd_symbol_list` (`debugger.c:4374-4456`) |

Note on `symbols_find_address`: it returns the **nearest** address plus a
`diff` in lines. `cmd_set_breakpoints` accepts a diff up to 10 as
"verified" (`debugger.c:2868-2882`). This matters for the contract — we
need to model "found, exact" vs "found, nearby" rather than just bool.

How a symbol file flows from disk to wire:

1. nd100x reads launch args (`programPath`, `mapPath`) from libdap.
2. nd100x calls `symbols_load_stabs` / `_load_map` / `_load_aout` on the
   relevant files, building the five tables.
3. DAP requests arrive; libdap parses them and invokes the registered
   command callback (`dap_server_register_command_callback`).
4. The callback (e.g., `cmd_set_breakpoints`, `cmd_symbol_list`) reads
   from `symbol_tables` and writes results into the per-command context
   struct.
5. libdap serialises the context to JSON.

### 1.3 RetroCore today

The DAP server already exists and stubs the symbol surface:

- `DapDebugSession.HandleSetBreakpoints` (`DapDebugSession.cs:757`) —
  returns success + empty body, with a comment explicitly deferring this
  to "Phase D / ISymbolProvider".
- `HandleSetFunctionBreakpoints` (`:766`) — same.
- `HandleModules` (`:1240`), `HandleLoadedSources` (`:1250`),
  `HandleSource` (`:1257`), `HandleSymbolList` (`:1277`) — all stubs
  with the same `ISymbolProvider`-deferred comment.

The matching contract reference already exists in tests:
`PhaseAB\WaitForClientAndPhaseBTests.cs:363-364` — "Modules /
loadedSources / source — deferred to Phase D (ISymbolProvider)."

The existing breakpoint storage is `DapBreakpointTable` (PC-addressed,
`Breakpoints\DapBreakpointTable.cs:20, 89-104`). The `BreakpointEntry`
struct has no source-path/line fields today — adding them is part of
this work (see §5.4).

The disassembler-side override pattern that the user wants to mirror is
`CpuBase.DebuggerDisassembler` (`CPU.Base\src\CpuBase.cs:68`):

```csharp
public virtual DisassemblerBase? DebuggerDisassembler => null;
```

Concrete CPUs override; default null; cross-CPU tooling polls and
falls back when null.

---

## 2. What real DAP clients consume

### 2.1 Standard DAP requests

From the official DAP specification (Microsoft DAP, version pinned in
`src\Debugger\RetroCore.Debugger.Dap.Protocol`). I have not
re-read the spec for this doc; the field set below is what the existing
`Protocol.Requests` / `Protocol.Responses` classes already model
(grepping `SetBreakpointsRequest`, `SetBreakpointsResponseBody`, etc.).

- **`setBreakpoints`**: client sends `{ source: { path, name },
  breakpoints: [{ line, column?, condition?, hitCondition?, logMessage? }] }`.
  Server responds `{ breakpoints: [{ id?, verified, line?, message? }] }`.
  Verified=false + a `message` is the standard way to tell VS Code "we
  parsed your request but couldn't bind line X to a PC."
- **`setFunctionBreakpoints`**: `{ breakpoints: [{ name, condition?,
  hitCondition? }] }`. Response shape identical to `setBreakpoints`.
- **`source`**: `{ source: { path?, sourceReference? } }` → `{ content,
  mimeType? }`. libdap's reference implementation (`dap_server_cmds.c:
  3728-3850`) searches the file path directly, then falls back through
  `server->debugger_state.source_paths[]`. The `sourceReference` integer
  path (for synthetic / non-file sources) is currently unused in nd100x
  but is in the libdap parse path (`dap_server_cmds.c:3743`).
- **`loadedSources`**: `{ }` → `{ sources: [Source[]] }`. Source = `{
  name, path, sourceReference?, presentationHint? }`.
- **`modules`**: paged. `{ startModule?, moduleCount? }` → `{ modules:
  [Module[]], totalModules? }`. Module = `DAPModule` from §1.1.

### 2.2 libdap `symbolList` custom command

Documented inline in `dap_server_cmds.c:4312-4328`:

> Returns all symbols from the debug target. No server-side filtering;
> clients should cache the result and filter/page locally.

Wire shape (handler at `dap_server_cmds.c:4329-4430`):

```json
{
  "command": "symbolList",
  "arguments": {}
}
```

Response body:

```json
{
  "symbols": [
    { "name": "main",
      "address": 12288,
      "type": "function",
      "sourcePath": "main.c",
      "line": 17 }
  ],
  "totalSymbols": 1
}
```

`address` is a number, not a hex string. `type` is a free-form string;
nd100x uses `"function"`, `"label"`, `"variable"`. `sourcePath` and
`line` are optional.

### 2.3 VS Code client behaviour

`E:\Dev\Repos\Ronny\NDGen\extensions\nd100-dev\src\debugger.ts` only
shows configuration plumbing (`sourceFile`, `sourcePaths`, lines 54-163).
It does **not** call `symbolList` directly — that surface is consumed
through the MCP bridge described in `src\tools\Docs\DAP-MCP.md` and by
VS Code's standard request flow (`setBreakpoints` driven by gutter
clicks, `source` driven by `loadedSources` entries the user clicks on).

**Guessed, not verified**: the VS Code DAP client triggers `source`
**only** when a `Source` referenced by a stack frame has a non-zero
`sourceReference` and the path is not openable as a regular file. For
real files on disk it skips `source` entirely. Confirm before relying.

### 2.4 Minimum useful symbol surface

Distilling §2.1-2.3, the MUST-HAVE methods for a useful IDE experience:

1. `addr → (function name, function entry PC)` — needed for stack frame
   `name` / `symbol_entry_point` in **every** stack response.
2. `addr → (file path, line)` — needed for stack frame `source_path` /
   `line` in every stack response, and for the gutter highlight on stop.
3. `(file path, line) → addr` (with nearest-match tolerance) —
   `setBreakpoints`. Without this, source-line breakpoints simply don't
   work. The single highest-value method.
4. `name → addr` — `setFunctionBreakpoints` and `evaluate`.
5. enumerate-all-symbols (for `symbolList`) — needed by the MCP bridge
   and by the Cli `symbol` command (future).

NICE-TO-HAVE:

6. enumerate-source-files — `loadedSources`. Can be derived from #5 by
   distincting `sourcePath`, so an explicit method is optional.
7. get-source-content (`path → string`) — `source`. libdap already does
   file-system lookup with `source_paths[]` fallback (`:3776-3805`);
   the provider only needs this for synthetic sources (BASIC listings,
   ROM disassembly).
8. enumerate-modules — `modules`. Can be a thin wrapper over
   "what symbol files are loaded?"

DROPPABLE (without breaking IDE UX):
- Per-symbol scope info, type info, variable layout. `DAPSymbol` doesn't
  carry these and nd100x doesn't either.
- `next-line-addr` for step-over. nd100x uses it but it's an
  optimisation; "step until PC changes" is a valid fallback.

---

## 3. RetroCore machine inventory

Inventory was performed by:
- `Get-ChildItem` over `Nuget\RetroCore.Machines.*` for
  `*.LST`, `*.lst`, `*.sym`, `*.map`, `*.elf`, `*.aout`, `*.labels`,
  excluding `\obj\`, `\bin\`, `\docfx\`, `\_site\`.
- `grep -i` over every `Machines.*\TODO.md` for keywords (`symbol`,
  `stabs`, `listing`, `VICE`, `labels`, `source-line`).
- Cross-referencing `src\PORT-STATUS.md`.

**Result: zero symbol artefacts are committed to any machine package
today.** No `.LST`, `.SYM`, `.map`, `.elf`, `.aout`, or `.labels` files
in the tree (after filtering generated `*.js.map`). No TODO.md mentions
symbol loading or source-line debugging as a near-term task.

This is not surprising: the porting work is currently still at the
"reach POST / reach banner" stage for most machines (see PORT-STATUS.md
in-flight section). Source-level debugging is downstream of "machine
boots."

### Priority table

| Machine | Symbol formats present today | When source-level debug matters | Priority |
|---|---|---|---|
| ND-100 | none in tree; PCC stabs + linker srcmap + a.out via libsymbols available externally (`/home/ronny/repos/libsymbols`) | User actively writes & debugs C / asm on ND-100 (see `nd100-symbols` + `nd100-debug` skills) | **must-have** |
| ND-500 | none in nd500x emulator today (`/home/ronny/repos/nd500x/src/debugger/` exists but has no symbol pipeline yet) | User project; PCC pipeline mirrors ND-100, so a shared stabs+map+a.out reader covers both once nd500x grows symbol support | **must-have (later) — same readers as ND-100** |
| C64 | none; VICE `.labels` (`label = $C000`) is the de-facto format for assembled C64 code | Cross-dev assemblers (ACME / Kick / cc65) all emit VICE labels; high user demand for C64 source-level debug | **must-have** |
| Vic-20 / C128 | same as C64 (VICE labels) | same toolchain | must-have |
| BBC Micro | none; BBC asm sources use `BeebAsm` map files (similar key=value shape) | medium | nice-to-have |
| ZX Spectrum | none; sjasmplus / pasmo emit `.sym` or VICE-style labels | medium | nice-to-have |
| Apple I / II | none; Merlin / cc65 produce VICE-compatible labels | low | nice-to-have |
| Dragon | none; ASM6809 / lwasm produce map files | low | nice-to-have |
| Atari ST | ELF / DRI .O / a.out — produced by gcc-m68k for ATARI/TOS | low-medium | nice-to-have |
| MacClassic / MacIIci / M68000 | none committed; theoretically ELF for cross-builds | low | nice-to-have |
| Sun-2 / Sun-3 / Sun-4c / Sun-4m | none; SunOS kernel & userland in ELF (later Sun) or a.out (earlier Sun) | low (we run binaries, not debug them) | never (v1) |
| PDP-11 | none; macro-11 LST files | low | nice-to-have |
| CPM80 / CpmZ80 / Tiki100 | none; CP/M `.SYM` files from M80 / RMAC | medium | nice-to-have |
| Generic8080 / PC/XT / TDV2000 | none | low | nice-to-have |
| AppleII / AtariST / BBCMicro / ZXSpectrum | none committed (see above) | varies | nice-to-have |

**Conclusion**: v1 must ship readers for ND-100 (stabs/map/aout) and
VICE labels (covers C64/Vic20/C128/Apple/BBC/Speccy when their dev
toolchains are pointed at the emulator). Everything else is v2+.

---

## 4. Format readers needed

Derived from §3.

### 4.1 v1 — shippable in first cut

#### a) VICE labels (`name = $ADDR` / `name = 0xADDR`)

- Parses: line-oriented; one `label = address` per line, `;` comments.
  Common variants: `add_label $C000 .main` (VICE add_label) and `.label
  main = $C000` (Kick Assembler) — readers may need to handle both.
- Produces: function/label symbols only. No line info, no scopes, no
  source path. `type = "label"` for all entries.
- Lookups served: name→addr, addr→name. NOT file/line.
- Dependencies: none (pure text parse).
- Complexity: trivial — ~150 LoC.
- Bug risk: numeric base detection (`$` hex, `0x` hex, decimal,
  leading-zero ambiguity).

#### b) ND-100 `.LST` listings with embedded PCC stabs

- Parses: nd100-pcc emits stabs as `.stabs "name:type",N_FUN,...,addr`
  directives, then `nd100-as -ag` auto-promotes to a debug section in
  the `.LST` listing. See skill `nd100-symbols` for the canonical
  pipeline.
- Produces: functions, globals, statics, line numbers, source file
  references. Type info available but **discarded** in v1 (we don't
  surface types through `DAPSymbol`).
- Lookups served: all six directions including line table.
- Dependencies: port libsymbols' stabs parser to C# (or wrap libsymbols
  via P/Invoke — see §6 OQ-1).
- Complexity: medium — ~600 LoC if rewriting `libsymbols/src/stabs.c` in
  C#. Plus the linker `.srcmap` reader (companion file).
- Bug risk: stabs descriptor format is whitespace-sensitive; PCC
  variants exist.

#### c) ND-100 linker mapfile + a.out symbol table

- Parses: `nd100-ld` mapfile (key=value name→addr, similar shape to
  VICE) and a.out symbol table (`N_TEXT` / `N_DATA` entries from the
  a.out header).
- Produces: function/global symbols, no line info.
- Lookups served: name↔addr only.
- Dependencies: a.out reader needs the ND-100 a.out header layout —
  documented in libsymbols' `aout.h`.
- Complexity: low (~300 LoC).

### 4.2 v2 — aspirational

#### d) ELF DWARF (funcs + .debug_line only)

- Parses: ELF section table → `.debug_info` (compilation units, function
  DIEs) + `.debug_line` (line program VM).
- Produces: functions, globals, line numbers. No types, no expressions,
  no inlining.
- Lookups served: all six directions.
- Dependencies: a DWARF reader. Two realistic options:
  1. ELFSharp NuGet (no DWARF), plus a minimal `.debug_line` VM rolled
     by hand (~400 LoC).
  2. LibObjectFile (Reaverlabs) — has DWARF support, less mature.
  3. (Rejected.) System.Reflection.Metadata — Portable PDB, not DWARF.
- Complexity: high — `.debug_line` is a stack machine. ~1000 LoC for a
  conservative subset.
- Audience: future ND-500 PCC (DWARF mode), gcc-m68k for Atari/Mac,
  RV32I toolchain.

#### e) stabs from a.out (PCC output, not embedded in LST)

- Variant of (b) where stabs entries live in the a.out symbol table
  rather than the listing. The same parser core handles both — separate
  reader is really a wrapper.

#### f) CP/M `.SYM` files

- Parses: M80 / RMAC line-oriented symbol files. Format:
  `<addr-hex> <name>` per line, 4 columns wide. Same shape family as
  VICE labels.
- Trivially shipped on top of (a) with a different tokenizer.

### 4.3 What does NOT belong in v1

- C++ name demangling.
- Per-statement / column-level mapping.
- Macro expansion records.
- Inline-frame reconstruction.
- Type-info / struct-layout surface to the debugger.

None of these are reachable through `DAPSymbol` or `DAPStackFrame`
anyway, so adding them buys nothing.

---

## 5. Contract proposal

### 5.1 Tier graph

Two new packages:

1. **`RetroCore.Debugger.Abstractions`** (existing) gains
   the `ISymbolProvider` interface + the small immutable value types it
   returns (`SymbolEntry`, `SourceLocation`, `SymbolKind`,
   `LookupResult`). **Nothing else** — no readers, no file I/O. Keeps
   the Abstractions tier free of System.IO file format parsers.
2. **`RetroCore.Debugger.Symbols`** (new) holds the
   shared format readers (`VicLabelReader`, `Nd100StabsReader`,
   `Nd100MapReader`, `Nd100AoutReader`) + the `DefaultSymbolProvider`
   that auto-detects which reader to use.

Why two packages, not one:
- DapServer references Abstractions (no readers). It only needs the
  interface to invoke per-machine providers.
- Machine packages reference Abstractions if they roll their own
  provider, and Symbols if they want the shared default (or any one
  shared reader).
- Tools / Cli framework references Symbols to load symbol files
  outside a machine context (e.g., a future `symbol load <file>` Cli
  command).

This mirrors the `Debugger.Abstractions` vs runtime split that already
exists (e.g., `IDebuggerHost` in Abstractions, `DapBreakpointTable` in
the Dap.Server package).

### 5.2 Interface surface

#### 5.2.1 Two distinct enums — `SymbolFormat` vs `SymbolKind`

nd100x conflates two ideas that should stay separate in the C# port:

- **`SymbolFormat`** answers *"what file format did this symbol come from?"*
  Matches nd100x's uppercase `SymbolType` enum at
  `~/repos/nd100x/src/debugger/debugger.h:91-95` (`SYMBOL_TYPE_MAP /
  AOUT / STABS`). Per-provider, not per-symbol; used for diagnostics,
  the `SymbolModule.SymbolStatus` field, and reader-priority decisions
  (§OQ-7).
- **`SymbolKind`** answers *"what is this individual symbol?"* — function,
  parameter, local variable, line mapping, etc. Per-entry. Determines
  how `DapDebugSession` consumes the entry (line→PC mapping vs name
  lookup vs scope tracking).

Conflating them is what forces nd100x's libsymbols comment *"TODO:
Refactor to use STABS types"* at `external/libsymbols/include/symbols.h:13`.
We pay the design cost once, here, and avoid that TODO.

#### 5.2.2 Why `SymbolKind` is richer than libsymbols

libsymbols collapses every entry into one of five buckets (`UNKNOWN /
FUNCTION / VARIABLE / FILE / LINE`). This is **lossy** — and the loss
is visible in the codebase the user pointed me at: `nd100-ld`'s srcmap
format at `~/repos/nd100-tools/nd100-ld/docs/nd100-ld.md:530-560`
already preserves richer information from PCC stabs that libsymbols
discards:

| nd100-ld srcmap | PCC stabs | What libsymbols does with it |
|---|---|---|
| `FUNC:name -> addr` | N_FUN (0x24) | → SYMBOL_TYPE_FUNCTION ✓ |
| `PARAM:func:name:type -> offset` | N_PSYM (0xa0) | dropped (no PSYM in `map_stabs_type`) |
| `LOCAL:func:name:type -> offset` | N_LSYM (0x80) | → SYMBOL_TYPE_VARIABLE (loses param/local + offset + type) |
| `RBRAC:func -> addr` | N_RBRAC (0xe0) | dropped (no scope tracking) |
| (line table) | N_SLINE (0x44) | → SYMBOL_TYPE_LINE ✓ |
| (source file) | N_SO (0x64) | → SYMBOL_TYPE_FILE ✓ |
| (included file) | N_SOL (0x84) | dropped (folded into SO) |

Dropping these costs real DAP UX:

- No PARAM/LOCAL distinction → `variables` request can't separate the
  IDE's "Parameters" pseudo-scope from "Locals".
- No B-register offset → can't actually *read* a local's value; we
  could only show its name.
- No RBRAC → can't tell when a local goes out of scope; the IDE keeps
  showing stale entries past the function end.
- No SOL → C and inline-asm in the same compilation unit can't be
  distinguished in the source view.

The C# `SymbolKind` enum below carries this richer info. Wire mapping
in §5.2.5 flattens to libdap's small `type` string vocabulary on the
DAP wire — we don't pay any protocol cost for the extra granularity,
the IDE just gets a more useful `variables` / `scopes` response when
the provider has the data.

#### 5.2.3 `StorageLocation` — where the value lives

PARAM/LOCAL/Register entries point at *a place* (B+N, SP+N, register
name), not just a name. Without this, `variables` can only emit
names — it can't read the value. nd100-ld's srcmap already carries
the offsets; the C# surface must preserve them.

```text
public enum StorageLocationKind
{
    None,              // Not a runtime-locatable symbol (label, file, scope-marker).
    Absolute,          // Globals & functions — Address field is the location.
    BRegisterOffset,   // ND-100 / ND-500 stack frames (B-register relative).
    StackPointerOffset,// 6502 / 8080 / etc. SP-relative locals.
    FramePointerOffset,// Generic frame-pointer-relative.
    Register,          // Lives in a register — name in StorageRegister.
}

public readonly struct StorageLocation
{
    public StorageLocationKind Kind { get; }
    public int Offset { get; }                // signed; in machine words for ND-100, bytes elsewhere
    public string? StorageRegister { get; }   // non-null only when Kind=Register
}
```

#### 5.2.4 Full enum + struct definitions

```text
namespace RetroCore.Debugger.Symbols;

/// "Which loader produced these symbols" — provider-level, NOT
/// per-symbol. Matches nd100x SYMBOL_TYPE_MAP/AOUT/STABS.
public enum SymbolFormat
{
    Unknown,
    Stabs,         // PCC stabs (embedded in .LST or .s)
    Aout,          // a.out symbol table (nlist)
    LinkerMap,     // nd100-ld srcmap / similar
    ViceLabels,    // C64/VIC-20 dev toolchain key=value
    Dwarf,         // ELF DWARF (v2)
    CpmSym,        // M80 / RMAC .SYM (v2)
}

/// "What is this individual symbol" — per-entry. Vocabulary is drawn
/// from STABS first (so PCC pipelines round-trip losslessly), with
/// additional kinds for ELF/DWARF concepts that don't fit any STABS
/// bucket. Composable modifiers (Inlined, Indirect, ThreadLocal, ...)
/// live on the separate `[Flags] SymbolAttributes` enum below. Mapping
/// to DAP-wire `type` string is in §5.2.5. Full ELF/DWARF alignment
/// table is in §5.2.7.
public enum SymbolKind
{
    Unknown = 0,
    Function,        // STABS N_FUN, a.out N_TEXT, ELF STT_FUNC, DWARF DW_TAG_subprogram
                     //   + Attributes.Inlined  → DWARF DW_TAG_inlined_subroutine
                     //   + Attributes.Indirect → ELF STT_GNU_IFUNC
    GlobalVariable,  // STABS N_GSYM, a.out N_DATA/N_BSS with N_EXT, ELF STT_OBJECT (global), DWARF DW_TAG_variable (file-scope, external)
                     //   + Attributes.ThreadLocal → ELF STT_TLS
                     //   + Attributes.Common      → ELF STT_COMMON
    StaticVariable,  // STABS N_STSYM, ELF STT_OBJECT (local binding), DWARF DW_TAG_variable (file-scope, internal)
    LocalVariable,   // STABS N_LSYM, DWARF DW_TAG_variable (function-scope) — Storage has offset
    Parameter,       // STABS N_PSYM, DWARF DW_TAG_formal_parameter — Storage has offset
    Register,        // STABS N_RSYM, DWARF DW_TAG_variable with DW_AT_location using DW_OP_regN
    Constant,        // DWARF DW_TAG_constant — named compile-time constant (no storage)
    Label,           // ELF STT_NOTYPE, DWARF DW_TAG_label, asm equates, VICE labels, fallback
    SourceFile,      // STABS N_SO, ELF STT_FILE, DWARF DW_TAG_compile_unit
    IncludedFile,    // STABS N_SOL
    LineMapping,     // STABS N_SLINE, DWARF .debug_line — pc↔(file,line) entry for setBreakpoints
    ScopeBegin,      // STABS N_LBRAC, DWARF DW_TAG_lexical_block (low_pc)
    ScopeEnd,        // STABS N_RBRAC, DWARF DW_TAG_lexical_block (high_pc)
}

/// Composable modifiers — multiple may be set on a single SymbolEntry.
/// These are orthogonal to SymbolKind: a `Function | Inlined | Indirect`
/// or `GlobalVariable | ThreadLocal | Common` is legal and meaningful.
/// All zero (`None`) is the common case for VICE / stabs / a.out / map
/// readers; ELF and DWARF populate the relevant bits.
[Flags]
public enum SymbolAttributes : uint
{
    None        = 0,
    Inlined     = 1 << 0,  // DWARF DW_TAG_inlined_subroutine instance
    Indirect    = 1 << 1,  // ELF STT_GNU_IFUNC (resolver-dispatched function)
    ThreadLocal = 1 << 2,  // ELF STT_TLS — TLS-image-relative storage
    Common      = 1 << 3,  // ELF STT_COMMON — uninitialized common block
    Artificial  = 1 << 4,  // DWARF DW_AT_artificial — compiler-generated (e.g. C++ `this`, vtable ptr)
    Undefined   = 1 << 5,  // ELF st_shndx == SHN_UNDEF — unresolved reference
    Absolute    = 1 << 6,  // ELF st_shndx == SHN_ABS — fixed address, no relocation
    External    = 1 << 7,  // a.out N_EXT bit — externally visible (orthogonal to ELF STB_GLOBAL since a.out has no separate binding nibble)
}

/// ELF symbol binding (st_info high nibble). Single value — a symbol
/// has exactly one of Global / Local / Weak. NOT [Flags]. Defaults to
/// Global for formats without an explicit binding (stabs, VICE labels,
/// linker map).
public enum SymbolBinding
{
    Global,    // STB_GLOBAL — visible to all objects being combined (default)
    Local,     // STB_LOCAL — not visible outside the defining object file
    Weak,      // STB_WEAK — like Global but lower link-precedence
}

/// ELF symbol visibility (st_other low 2 bits). Single value. NOT [Flags].
/// Non-ELF readers always emit Default.
public enum SymbolVisibility
{
    Default,    // STV_DEFAULT
    Internal,   // STV_INTERNAL
    Hidden,     // STV_HIDDEN
    Protected,  // STV_PROTECTED
}

// LookupResult.MatchKind:
//   Exact   — name/addr/line matched exactly
//   Nearest — file+line matched the nearest line, diff > 0
//   None    — no match
public enum SymbolMatchKind { None, Exact, Nearest }

public readonly struct SymbolEntry
{
    public string Name { get; }
    public uint Address { get; }              // entry-point / global addr; 0 for scope-only entries
    public uint EndAddress { get; }           // exclusive upper bound for ScopeBegin/ScopeEnd, Function (DWARF high_pc); 0 when not applicable
    public SymbolKind Kind { get; }
    public SymbolAttributes Attributes { get; }// composable modifiers — Inlined / Indirect / ThreadLocal / Common / Artificial / Undefined / Absolute / External
    public SymbolBinding Binding { get; }     // Defaults to Global for non-ELF readers
    public SymbolVisibility Visibility { get; }// Defaults to Default for non-ELF readers
    public StorageLocation Storage { get; }   // None for non-locatable kinds
    public string? TypeString { get; }        // C type from stabs (`int`, `char *`); null when unknown
    public string? ScopeFunctionName { get; } // For Parameter/LocalVariable/ScopeBegin/ScopeEnd — owning function
    public string? SourcePath { get; }        // null if no source info
    public int Line { get; }                  // 0 if no line info
    public uint ModuleId { get; }             // 0 = ambient / no module
}

public readonly struct SourceLocation
{
    public string Path { get; }
    public int Line { get; }
    public int Column { get; }            // 0 if not known
}

public readonly struct AddressLookupResult
{
    public SymbolMatchKind MatchKind { get; }
    public uint Address { get; }
    public int ResolvedLine { get; }      // actual line where the BP landed — handler emits this directly as Breakpoint.line
    public int LineDiff { get; }          // ResolvedLine - requestedLine; nonzero only when MatchKind=Nearest
}

public readonly struct SymbolModule
{
    public uint Id { get; }
    public string Name { get; }
    public string? Path { get; }
    public string? SymbolFilePath { get; }
    public string SymbolStatus { get; }   // "loaded", "partial", "none"
}

/// One DAP Source record. Returned from EnumerateSourceFiles so handlers
/// can populate `loadedSources` responses without re-synthesising name /
/// path / sourceReference / origin.
public readonly struct SourceFileEntry
{
    public string Name { get; }
    public string? Path { get; }       // null = synthetic (use SourceReference)
    public int SourceReference { get; }// 0 if Path is set; > 0 for in-memory sources
    public string? Origin { get; }     // "stabs", "dwarf", "vice-labels", etc.
}

/// One (file, line) reference with no PC — used by GetExecutableLines
/// to feed DAP `breakpointLocations` responses. Multiple entries can
/// share a line when the line has multiple basic blocks.
public readonly struct SourceLineRef
{
    public int Line { get; }
    public int Column { get; }         // 0 if not known
    public int EndLine { get; }        // 0 if single-line
    public int EndColumn { get; }      // 0 if not known
}

/// One inlined frame in a stack-walk. PC may live inside zero or more
/// inlining sites; GetInlineFrames returns outer-to-inner. v1 readers
/// (no DWARF) return an empty list.
public readonly struct InlineFrame
{
    public string FunctionName { get; }
    public string? SourcePath { get; }
    public int Line { get; }
    public int Column { get; }
}

/// Bitmask selecting which symbol kinds to include in a scope-filtered
/// enumeration. Maps to DAP scopes: Locals / Arguments / Globals / Registers.
[Flags]
public enum SymbolScopeFilter
{
    None       = 0,
    Locals     = 1 << 0,   // SymbolKind.LocalVariable
    Parameters = 1 << 1,   // SymbolKind.Parameter
    Globals    = 1 << 2,   // SymbolKind.GlobalVariable + StaticVariable
    Registers  = 1 << 3,   // SymbolKind.Register
    All        = Locals | Parameters | Globals | Registers,
}

public interface ISymbolProvider
{
    // --- Identity & lifecycle ----------------------------------------
    /// Friendly name for logs / module list (e.g., "ND-100 stabs+srcmap").
    string Name { get; }

    /// True if any reader is currently loaded; false → provider is a
    /// valid no-op (Dap session calls everything, gets empty results).
    bool HasSymbols { get; }

    // --- Cold-path lookups (Bucket 3: stackTrace, evaluate, CLI) -----
    /// addr → containing function or nearest preceding label.
    /// Returns false when no symbol is in scope.
    bool TryResolveAddress(uint address, out SymbolEntry entry);

    /// addr → entry only when address == entry.Address (exact match,
    /// no nearest-preceding tolerance). Used by disassembler operand
    /// decoration and memory inspectors — where a "+0xNN" suffix would
    /// be misleading (you want `LD A, (cursor_x)`, not `LD A, (text_buf+0x3)`).
    bool TryResolveExactAddress(uint address, out SymbolEntry entry);

    /// name → address. First match wins across loaded readers.
    bool TryResolveName(string name, out SymbolEntry entry);

    /// addr → source file & line. Used for stack-frame source info
    /// and the IDE gutter highlight.
    bool TryGetSourceLocation(uint address, out SourceLocation loc);

    /// file+line → address, with nearest-match tolerance.
    /// LineDiff = 0 → exact. Caller decides the tolerance threshold
    /// (libdap convention: accept ≤ 10, reject > 10). For setBreakpoints
    /// (single result). For gotoTargets multi-result use FindAllAddresses.
    AddressLookupResult FindAddress(string sourcePath, int line);

    /// file+line → every PC associated with the line. A single source
    /// line can lower to multiple basic blocks (e.g. `for (i=0;i<n;i++)`).
    /// Returned addresses are sorted ascending. Empty list = no match.
    /// Feeds DAP `gotoTargets`.
    IReadOnlyList<uint> FindAllAddresses(string sourcePath, int line);

    // --- Hot-path lookups (Bucket 1: tracer, profiler, listing gen) --
    /// Allocation-free variant of TryResolveAddress for per-instruction
    /// hot paths. `name` is a span over the provider's owned string —
    /// caller MUST NOT store the span past the next provider mutation.
    /// `baseAddress` lets the caller render `name+0xNN` without a second
    /// lookup.
    bool TryResolveAddressName(uint address, out ReadOnlySpan<char> name, out uint baseAddress);

    /// Allocation-free variant of TryGetSourceLocation. Same span
    /// lifetime contract as TryResolveAddressName.
    bool TryGetSourceLine(uint address, out ReadOnlySpan<char> filePath, out int line);

    // --- Scope-filtered lookups (Bucket 2/3: scopes, variables) ------
    /// Every Local/Parameter/Global/Register entry visible at `pc`
    /// inside whatever function `pc` belongs to. Walks ScopeBegin/End
    /// brackets internally so callers don't reimplement scope nesting.
    /// Feeds DAP `scopes` + `variables`.
    IReadOnlyList<SymbolEntry> GetSymbolsInScope(uint pc, SymbolScopeFilter filter);

    /// Every executable line in [startLine, endLine] within `sourcePath`.
    /// Feeds DAP `breakpointLocations` (IDE gutter-dot rendering).
    IReadOnlyList<SourceLineRef> GetExecutableLines(string sourcePath, int startLine, int endLine);

    /// Inlining tree at `pc`, outer-to-inner. Empty when `pc` is not
    /// in any inlined region (always empty for v1 readers without
    /// DWARF). Feeds DAP `stackTrace` multi-level frame emission.
    IReadOnlyList<InlineFrame> GetInlineFrames(uint pc);

    // --- Cold-path enumeration ---------------------------------------
    /// All symbols, no filtering (libdap symbolList semantics:
    /// client filters / pages locally).
    IReadOnlyList<SymbolEntry> EnumerateSymbols();

    /// One entry per distinct source file referenced by any loaded
    /// symbol. Returned as DAP-Source-shaped records so HandleLoadedSources
    /// doesn't re-synthesise name/path/sourceReference/origin.
    IReadOnlyList<SourceFileEntry> EnumerateSourceFiles();

    /// One entry per loaded reader / file (drives DAP modules
    /// + loadedSources responses).
    IReadOnlyList<SymbolModule> EnumerateModules();

    // --- Source content (optional) -----------------------------------
    /// Synthetic source content — only used when the path is NOT on
    /// disk. File-system fallback stays in DapDebugSession.HandleSource.
    /// Return null → server falls through to file-system + sourcePaths
    /// search.
    string? TryGetSourceContent(string sourcePathOrReference);
}
```

#### 5.2.5 SymbolKind → DAP wire `type` string

The libdap `symbolList` response carries each symbol's `type` as a free
string (`~/repos/nd100x/src/debugger/debugger.c:4362-4371`). nd100x
only ever emits `"function"`, `"variable"`, or `"label"`. We keep
those three as the lowest common denominator and add finer-grained
strings the C# enum supports — VS Code / libdap-clients that don't
recognise them fall back to `"label"` rendering, lossless.

| `SymbolKind` (+ relevant `Attributes`) | DAP wire `type` | Notes |
|---|---|---|
| `Function` | `"function"` | libdap-compatible. `Attributes.Inlined` / `.Indirect` are invisible on wire; the C# entry's `EndAddress` and `ScopeFunctionName` (call site) carry inlining specifics |
| `GlobalVariable`, `StaticVariable` | `"variable"` | libdap-compatible. `Attributes.ThreadLocal` / `.Common` are invisible on wire — preserved in C# |
| `LocalVariable` | `"local"` | New; rendered with the wire-`type` fallback (`"label"`) on dumb clients |
| `Parameter` | `"parameter"` | New; same fallback |
| `Register` | `"register"` | New; same fallback |
| `Constant` | `"constant"` | New; same fallback |
| `Label` | `"label"` | libdap-compatible |
| `Unknown` | `"label"` | libdap parity (unknown → label) |
| `SourceFile`, `IncludedFile`, `LineMapping`, `ScopeBegin`, `ScopeEnd` | (filtered — not emitted to `symbolList`) | Consumed internally: SourceFile/IncludedFile drive `loadedSources`; LineMapping drives `setBreakpoints` line→PC; ScopeBegin/End drive `variables` scope filtering |
| any kind with `Attributes.Artificial` | (filtered by default) | IDE hides compiler-generated symbols; consumers opt in via filter |

The filtering on the last row mirrors libdap exactly
(`~/repos/nd100x/src/debugger/debugger.c:4444-4445` — *"Skip file and
line entries — not useful as symbols"*).

#### 5.2.6 Design notes on the surface

- All lookup methods use the `Try...` / `out` pattern, returning bool
  for the single-result path. `FindAddress` is the exception — it has
  three outcomes (None / Exact / Nearest) and the caller cares about
  the diff, so a struct return is clearer than two out params.
- `EnumerateSymbols` returns an `IReadOnlyList<SymbolEntry>`. This
  costs a list allocation per call. **Acceptable**: `symbolList` is
  cold-path (called once per session by the IDE, cached client-side
  per the libdap spec comment at `dap_server_cmds.c:4316`). If profile
  data later says otherwise, switch to a struct enumerator.
- `EnumerateModules` is in the interface so `loadedSources` /
  `modules` don't need a side channel. The default implementation can
  synthesise modules from the list of loaded readers.
- `TryGetSourceContent` only handles synthetic content (e.g., a BASIC
  program tokenised in memory). File-system source content stays in
  `DapDebugSession.HandleSource` — it already replicates the libdap
  fallback logic (`dap_server_cmds.c:3776-3805`) and shouldn't be
  duplicated per machine.
- No async. Per global rule (`feedback_no_async`) the whole codebase
  is sync; symbol loaders block.
- **C type strings ARE on the surface** (`SymbolEntry.TypeString`) —
  revising the earlier "over-design" call. nd100-ld already emits
  them (`PARAM:func:name:type -> offset` at
  `nd100-tools/nd100-ld/docs/nd100-ld.md:534`) so the parser cost is
  zero; downstream the `variables` request renders them in the IDE
  hover. Carrying the string opaquely (no parsing into C/Pascal type
  trees) keeps it cheap. Stabs `:t`/`:T` type-definition entries are
  still filtered at the reader.

#### 5.2.7 ELF / DWARF alignment

Modern ELF carries symbol-type info in two layers:

- **ELF symbol table** (`.symtab` / `.dynsym`): each entry's `st_info`
  field encodes a **binding** (high nibble: `STB_LOCAL` / `STB_GLOBAL` /
  `STB_WEAK`) and a **type** (low nibble: `STT_NOTYPE` / `STT_OBJECT` /
  `STT_FUNC` / `STT_SECTION` / `STT_FILE` / `STT_COMMON` / `STT_TLS` /
  `STT_GNU_IFUNC`). Plus a `st_other` field with **visibility**
  (`STV_DEFAULT` / `INTERNAL` / `HIDDEN` / `PROTECTED`). See the
  Linux Foundation gABI reference.
- **DWARF debug info** (`.debug_info`, `.debug_line`, ...): a tree of
  Debug Information Entries (DIEs), each tagged with a `DW_TAG_*` value.
  The tags relevant to source-level debug are `DW_TAG_compile_unit`,
  `DW_TAG_subprogram`, `DW_TAG_inlined_subroutine`,
  `DW_TAG_formal_parameter`, `DW_TAG_variable`, `DW_TAG_constant`,
  `DW_TAG_lexical_block`, and `DW_TAG_label`. Scope ranges come from
  `DW_AT_low_pc` / `DW_AT_high_pc` on subprograms and lexical blocks.

The two layers carry overlapping but not identical information:
`.symtab` is necessary-but-insufficient (it identifies functions and
globals but has no params / locals / line table); DWARF is the
source-level oracle. A complete ELF/DWARF reader merges both.

**Full alignment table (ELF/DWARF → C#):**

| Source | C# `Kind` | `Attributes` set | Other C# fields populated |
|---|---|---|---|
| `STT_FUNC` | `Function` | (none) | `Binding` from STB_*, `Visibility` from STV_*. `EndAddress` if `st_size > 0`. |
| `STT_GNU_IFUNC` | `Function` | `Indirect` | as above; resolver mechanism is invisible to the IDE |
| `STT_OBJECT` (file-scope, STB_GLOBAL/WEAK) | `GlobalVariable` | (none) | `Binding`, `Visibility`, `Storage=Absolute` |
| `STT_OBJECT` (file-scope, STB_LOCAL) | `StaticVariable` | (none) | as above; `Binding=Local` |
| `STT_COMMON` | `GlobalVariable` | `Common` | uninitialized common; same as global var on the wire |
| `STT_TLS` | `GlobalVariable` | `ThreadLocal` | `Storage.Kind=Absolute`; offset is in the TLS image, not absolute |
| `STT_NOTYPE` (named) | `Label` | (none) | |
| `STT_FILE` | `SourceFile` | (none) | `SourcePath` from `st_name` |
| `st_shndx == SHN_UNDEF` | (kind from STT_*) | + `Undefined` | unresolved reference |
| `st_shndx == SHN_ABS` | (kind from STT_*) | + `Absolute` | fixed address, no relocation |
| a.out `N_EXT` bit set | (kind from N_TEXT/DATA/BSS) | + `External` | external symbol |
| `STT_SECTION` | **filtered** (not user-visible) | — | linker-internal relocation anchor |
| `DW_TAG_compile_unit` | `SourceFile` | (none) | `SourcePath` from `DW_AT_name`+`DW_AT_comp_dir` |
| `DW_TAG_subprogram` | `Function` | (none) | `Address` from `DW_AT_low_pc`, `EndAddress` from `DW_AT_high_pc`, `SourcePath`+`Line` from `DW_AT_decl_file`+`DW_AT_decl_line` |
| `DW_TAG_inlined_subroutine` | `Function` | `Inlined` | as above; `Name` = inlinee (resolved via `DW_AT_abstract_origin`), one entry per call site |
| `DW_TAG_formal_parameter` | `Parameter` | (none) | `Storage` from `DW_AT_location` op (regN / fbreg N / breg N), `TypeString` from `DW_AT_type` resolved to a printable string, `ScopeFunctionName` = enclosing subprogram |
| `DW_TAG_variable` (function-scope) | `LocalVariable` | (none) | as Parameter; scoped by enclosing `DW_TAG_lexical_block` ranges |
| `DW_TAG_variable` (file-scope, external) | `GlobalVariable` | (none) | |
| `DW_TAG_variable` (file-scope, static) | `StaticVariable` | (none) | |
| `DW_TAG_variable` with `DW_OP_form_tls_address` | `GlobalVariable` | `ThreadLocal` | |
| `DW_TAG_variable` with `DW_OP_regN` location | `Register` | (none) | `Storage.Kind=Register`, `StorageRegister` from ABI name |
| `DW_TAG_variable` with `DW_AT_artificial` | (matching kind) | + `Artificial` | hidden by default in IDE |
| `DW_TAG_constant` | `Constant` | (none) | `TypeString` from `DW_AT_type`, value via `DW_AT_const_value` (we surface the literal in `Name` for now) |
| `DW_TAG_label` | `Label` | (none) | `Address` from `DW_AT_low_pc` |
| `DW_TAG_lexical_block` low_pc | `ScopeBegin` | (none) | `EndAddress` = block's `DW_AT_high_pc`, `ScopeFunctionName` = enclosing subprogram |
| `DW_TAG_lexical_block` high_pc | `ScopeEnd` | (none) | same |
| `.debug_line` row | `LineMapping` | (none) | `Address`, `SourcePath`, `Line` from the row |
| `DW_TAG_member` | **filtered** | — | accessed via type info (`variables` request resolves struct fields lazily), not flat symbols |
| `DW_TAG_typedef`, `DW_TAG_*_type` | **filtered** | — | type definitions are not symbols — referenced through `TypeString` |
| `DW_TAG_namespace` | **filtered** in v1 | — | C++ namespaces would prefix `Name` (`std::vector::push_back`); deferred to when we ship a C++ guest |
| `DW_TAG_try_block`, `DW_TAG_catch_block` | **filtered** in v1 | — | C++ exception scope; deferred |
| `DW_TAG_template_*_parameter` | **filtered** | — | template metadata; not user-visible symbols |

**Filtering rationale**: the filtered DWARF tags (`DW_TAG_member`,
type DIEs, namespaces, exceptions, templates) are *accessed via*
other symbols, not standalone. A `LocalVariable` entry references its
type via `TypeString`, and if the client wants to drill into struct
fields the `variables` request resolves them on-demand against the
DWARF tree. Including them in `EnumerateSymbols()` would balloon the
list (every `int` typedef appears once per compilation unit) without
helping the IDE.

**Binding/Visibility on the wire**: DAP's `symbolList` doesn't have
fields for these. They stay C#-side, available to host CLI commands
(`symbol.info <name>`) and to a hypothetical future `symbolList` v2
extension. The IDE shows the same symbol whether it's global, weak,
or hidden — that's fine.

**Reader-side cost**: the v2 ELF/DWARF reader (`§4.2 d`) must
populate `Binding` / `Visibility` from `st_info` / `st_other` —
trivial. It must walk `DW_AT_location` expressions to figure out
`StorageLocation` — that's the real work, but it's bounded (we only
need to recognise `DW_OP_regN`, `DW_OP_fbreg N`, `DW_OP_breg N`,
`DW_OP_addr`, and `DW_OP_form_tls_address`). v1 readers
(VICE/stabs/aout/map) default `Binding=Global`, `Visibility=Default`
and the new fields cost them nothing.

### 5.3 Where each piece lives

```text
RetroCore.Debugger.Abstractions/
├── ISymbolProvider.cs              (interface above + value types)
├── SymbolEntry.cs
├── SymbolModule.cs
├── SymbolKind.cs / SymbolMatchKind.cs / AddressLookupResult.cs
└── (nothing else — no I/O)

RetroCore.Debugger.Symbols/
├── DefaultSymbolProvider.cs        (auto-detect + dispatch)
├── Readers/
│   ├── ISymbolReader.cs            (internal — input file → SymbolEntry[])
│   ├── VicLabelReader.cs
│   ├── Nd100MapReader.cs
│   ├── Nd100StabsReader.cs
│   ├── Nd100AoutReader.cs
│   └── CompositeSymbolProvider.cs  (merges N readers with priority)
└── Detection/
    └── FormatSniffer.cs            (extension + magic bytes → reader id)
```

### 5.4 How machines register one

Mirror `CpuBase.DebuggerDisassembler` (`CpuBase.cs:68`). Add a virtual
on `MachineBase`:

```text
namespace RetroCore.Machines.Base;

public abstract class MachineBase
{
    /// Per-machine symbol provider. Default null — the DAP session
    /// treats null as "no symbols", every symbol-bearing response
    /// returns empty. Machines override to return a concrete provider;
    /// most can just return DefaultSymbolProvider.FromFile(path).
    public virtual ISymbolProvider? SymbolProvider => null;
}
```

For machines that don't want to override at all but want auto-detection
when the user mounts a symbol file: build the default provider lazily
in `MachineBase` itself by inspecting `StorageSlotRegistry` for slots
of category `"symbols"` (added by this work — see §5.7) and feed those
paths to `DefaultSymbolProvider`. Machines with weird formats override
only.

### 5.5 How `DapDebugSession` consumes it

Pseudocode — the four blocked requests:

```text
// setBreakpoints (DapDebugSession.cs:757)
ISymbolProvider? sp = _machine?.SymbolProvider;
foreach (Breakpoint bp in args.Breakpoints) {
    if (sp == null || !sp.HasSymbols) {
        results.Add(new Breakpoint { Verified = false,
                                     Message = "No symbol provider" });
        continue;
    }
    AddressLookupResult r = sp.FindAddress(args.Source.Path, bp.Line);
    if (r.MatchKind == SymbolMatchKind.None || r.LineDiff > 10) {
        results.Add(new Breakpoint { Verified = false,
                                     Message = $"Line {bp.Line} not in symbol map" });
        continue;
    }
    int id = _breakpoints.Add(r.Address, BpType.Source,
                              bp.Condition, bp.HitCondition, bp.LogMessage,
                              sourcePath: args.Source.Path, sourceLine: bp.Line);
    results.Add(new Breakpoint { Id = id, Verified = true,
                                 Line = bp.Line,
                                 Message = r.MatchKind == SymbolMatchKind.Nearest
                                           ? $"Mapped to nearest line (diff {r.LineDiff})"
                                           : null });
}

// setFunctionBreakpoints (:766)
foreach (FunctionBreakpoint bp in args.Breakpoints) {
    if (sp != null && sp.TryResolveName(bp.Name, out SymbolEntry e)
                   && e.Kind == SymbolKind.Function) {
        int id = _breakpoints.Add(e.Address, BpType.Function, ...);
        results.Add(new Breakpoint { Id = id, Verified = true });
    } else {
        results.Add(new Breakpoint { Verified = false,
                                     Message = "Function not found" });
    }
}

// symbolList (:1277)
if (sp != null && sp.HasSymbols) {
    IReadOnlyList<SymbolEntry> all = sp.EnumerateSymbols();
    body.Symbols = ProjectToWire(all);
    body.TotalSymbols = all.Count;
}

// source (:1257)
if (sp != null) {
    string? synthetic = sp.TryGetSourceContent(args.Source.Path);
    if (synthetic != null) {
        body.Content = synthetic;
        return;
    }
}
// fall through to file-system + sourcePaths lookup (port from
// dap_server_cmds.c:3776-3805).

// loadedSources (:1250) and modules (:1240)
foreach (SymbolModule m in sp?.EnumerateModules() ?? Empty) { ... }
foreach (SourceFileEntry e in sp?.EnumerateSourceFiles() ?? Empty) {
    body.Sources.Add(new Source {
        Name = e.Name, Path = e.Path,
        SourceReference = e.SourceReference, Origin = e.Origin });
}

// scopes + variables — NEW with GetSymbolsInScope
// HandleScopes (DapDebugSession.cs:814)
uint framePc = ResolveFramePc(args.FrameId);
IReadOnlyList<SymbolEntry> locals  = sp?.GetSymbolsInScope(framePc, SymbolScopeFilter.Locals)     ?? Empty;
IReadOnlyList<SymbolEntry> @params = sp?.GetSymbolsInScope(framePc, SymbolScopeFilter.Parameters) ?? Empty;
IReadOnlyList<SymbolEntry> globals = sp?.GetSymbolsInScope(framePc, SymbolScopeFilter.Globals)    ?? Empty;
body.Scopes = new[] {
    new Scope { Name = "Arguments", VariablesReference = MakeVarRef(@params), Expensive = false },
    new Scope { Name = "Locals",    VariablesReference = MakeVarRef(locals),  Expensive = false },
    new Scope { Name = "Registers", VariablesReference = 1, Expensive = false },
    new Scope { Name = "Globals",   VariablesReference = MakeVarRef(globals), Expensive = true  },
};

// HandleVariables (DapDebugSession.cs:834) for a Locals/Args/Globals scope
foreach (SymbolEntry e in symbolsForVarRef) {
    body.Variables.Add(new Variable {
        Name = e.Name,
        Value = ReadValueViaStorage(e.Storage, _machine.Bus),   // handler reads memory
        Type = e.TypeString ?? "",
        VariablesReference = e.TypeString != null ? AssignAggregateRef(e) : 0,
    });
}

// stackTrace — NEW: inlined frames via GetInlineFrames (DwAr v2 only)
// HandleStackTrace (DapDebugSession.cs:775)
foreach (uint framePc in callStack) {
    IReadOnlyList<InlineFrame> inlines = sp?.GetInlineFrames(framePc) ?? Empty;
    // Emit innermost first (DAP convention: frames[0] = top of stack)
    for (int i = inlines.Count - 1; i >= 0; i--) {
        InlineFrame f = inlines[i];
        body.StackFrames.Add(new StackFrame {
            Name = f.FunctionName,
            Source = f.SourcePath != null ? new Source { Path = f.SourcePath } : null,
            Line = f.Line, Column = f.Column,
            InstructionPointerReference = "0x" + framePc.ToString("X"),
            PresentationHint = "subtle",  // inlined frames render dim
        });
    }
    // Then the real (non-inlined) frame
    if (sp != null && sp.TryResolveAddress(framePc, out SymbolEntry func)) {
        sp.TryGetSourceLocation(framePc, out SourceLocation loc);
        body.StackFrames.Add(new StackFrame {
            Name = func.Name,
            Source = loc.Path != null ? new Source { Path = loc.Path } : null,
            Line = loc.Line, Column = loc.Column,
            InstructionPointerReference = "0x" + framePc.ToString("X"),
        });
    }
}

// breakpointLocations — NEW (DAP standard request, not implemented today)
// HandleBreakpointLocations
IReadOnlyList<SourceLineRef> lines = sp?.GetExecutableLines(
    args.Source.Path, args.Line, args.EndLine ?? args.Line) ?? Empty;
body.Breakpoints = lines.Select(l => new BreakpointLocation {
    Line = l.Line, Column = l.Column,
    EndLine = l.EndLine, EndColumn = l.EndColumn,
}).ToList();

// gotoTargets — NEW
// HandleGotoTargets
IReadOnlyList<uint> addrs = sp?.FindAllAddresses(args.Source.Path, args.Line) ?? Empty;
foreach (uint pc in addrs) {
    sp.TryResolveAddress(pc, out SymbolEntry e);
    body.Targets.Add(new GotoTarget {
        Id = NextGotoId(),
        Label = e.Name + (pc != e.Address ? "+0x" + (pc - e.Address).ToString("X") : ""),
        Line = args.Line,
        InstructionPointerReference = "0x" + pc.ToString("X"),
    });
}

// disassemble decoration — passes provider to disassembler (see §5.12)
foreach (uint pc in instructionPCs) {
    string mnemonic = cpu.DebuggerDisassembler.DisassembleSingleInstruction(pc, sp);
    sp?.TryResolveAddress(pc, out SymbolEntry e);
    sp?.TryGetSourceLocation(pc, out SourceLocation loc);
    body.Instructions.Add(new DisassembledInstruction {
        Address = "0x" + pc.ToString("X"),
        Instruction = mnemonic,
        Symbol = e.Name,
        Location = loc.Path != null ? new Source { Path = loc.Path } : null,
        Line = loc.Line,
    });
}
```

The existing `DapBreakpointTable.BreakpointEntry` struct
(`DapBreakpointTable.cs:89-104`) grows two nullable fields
(`SourcePath`, `SourceLine`) so source-bound BPs round-trip through the
`listInstructionBreakpoints` custom command. This is a tiny additive
change.

### 5.6 Default auto-detect implementation

`DefaultSymbolProvider.FromFile(string path)` strategy:

1. **Extension first** (cheap, no I/O):
   - `.LST` / `.lst` → Nd100StabsReader (with fallback to plain
     listing if no stabs section present).
   - `.map` → key=value reader (VICE shape) if no `.LST` sibling; else
     Nd100MapReader if the file is a peer of an `.LST`.
   - `.sym` → VICE / CP/M label reader.
   - `.labels` → VICE label reader.
   - `.elf` / no extension → DWARF reader (v2).
   - `.aout` → Nd100AoutReader.

2. **Magic bytes** (only if extension didn't decide):
   - ELF: `\x7fELF`.
   - a.out: leading 16-bit magic per format.
   - Otherwise read the first 4KB as text and sniff content
     ("` = $`", "`add_label`", "`.stabs `", "`addr name`").

3. **Multi-file**: `FromFile` accepts `*.LST` and looks for a sibling
   `*.srcmap` automatically (this is what nd100-pcc emits).

4. **Composite**: callers pass several paths via
   `DefaultSymbolProvider.FromFiles(IEnumerable<string>)` and the
   provider builds a `CompositeSymbolProvider` that consults readers in
   the same priority order as nd100x: stabs → map → aout → labels.

Machines opt in with one line in their constructor:

```text
public override ISymbolProvider? SymbolProvider => _symbolProvider;

// later, when storage mount fires:
_symbolProvider = DefaultSymbolProvider.FromFiles(_storage.PathsForCategory("symbols"));
```

### 5.7 Override seam — machines with unusual formats

Examples and seam surface:

- **ND-100** (special-case): supplies its own `Nd100SymbolProvider` that
  pre-loads multiple files (program a.out + linker mapfile + stabs LST)
  at machine-attach time with explicit ordering. Inherits from
  `CompositeSymbolProvider` and overrides only the load step.
- **C64 with VICE labels**: uses `DefaultSymbolProvider` unchanged.
- **A future machine emitting BASIC line numbers as "source"**:
  implements `ISymbolProvider` from scratch; `TryGetSourceContent`
  returns the de-tokenised BASIC listing on demand.

The seam is: the interface is small; subclassing `DefaultSymbolProvider`
is fine but not required; rolling a 50-line custom implementation that
just wraps a `Dictionary<string,uint>` is also fine. The `Readers/*`
classes in `Debugger.Symbols` are reusable building blocks but **not
required** — a machine free to ignore them.

### 5.8 Lifecycle

- **Built when?** Lazily on first `SymbolProvider` access. Built off the
  current `StorageSlotRegistry` state. Cached as a private field on the
  machine.
- **Hot-reload on `machine.mount`**: when a slot of category `"symbols"`
  changes (added / replaced / removed), `MachineBase` clears the cached
  provider and re-builds on next access. Wire this via an existing
  `StorageSlotRegistry` change event (verify it exists — see §6 OQ-3).
- **Storage category**: introduce `"symbols"` as a new slot category in
  `src\docs\storage.md`. Cli verb: `machine.mount symbols
  <path>`. Drag-drop of `.LST` / `.sym` / `.labels` files maps to this
  category automatically.
- **DAP `launch` arg**: extend `DapSessionOptions` to carry an optional
  `symbolFiles : List<string>`. On launch, the session calls
  `_machine.MountSymbolFiles(args.SymbolFiles)` before
  `configurationDone`. This matches nd100x's `mapPath` launch arg.

### 5.9 Thread safety

- Readers run **synchronously on the DAP I/O thread** that handles the
  triggering request (mount or first access). Parsing a few hundred KB
  of stabs blocks for milliseconds; that's fine.
- Once built, an `ISymbolProvider` instance is **immutable**. All
  lookups are pure reads of frozen `SymbolEntry[]` arrays. No locks
  needed inside the provider.
- The cache reference on `MachineBase` (the `_symbolProvider` field) is
  written behind a `lock(_symbolProviderGate)` only on
  build / invalidate. Reads use `Volatile.Read` of the reference;
  every `ISymbolProvider` instance is internally immutable, so a torn
  reference at most causes a single request to see an older snapshot
  — never a partially-constructed one.
- The CPU thread never touches the provider directly. It calls
  `_machine.SymbolProvider?.TryGetSourceLocation` only via the
  call-stack tracker (`DapCallStackTracker`), which is itself read
  from the DAP thread when building stack-frame responses, not from
  the CPU loop. Confirm during implementation that no CPU hot-path
  call site is added — except for the explicit hot-path methods
  in §5.11 (tracer, profiler), which are designed to be safe from
  the CPU thread.

### 5.10 DAP request → `ISymbolProvider` call map

Canonical reference: every DAP request that touches symbols, and the
single `ISymbolProvider` method that serves it. Use this table when
extending `DapDebugSession` — if a new DAP request needs a lookup
that isn't here, either reuse an existing method or open an issue
before adding a new one.

| DAP request | Primary call | Secondary calls |
|---|---|---|
| `setBreakpoints` | `FindAddress(path, line)` | — |
| `setFunctionBreakpoints` | `TryResolveName(name)` | — |
| `setInstructionBreakpoints` | (none — PC-based) | — |
| `stackTrace` | `TryResolveAddress(pc)` + `TryGetSourceLocation(pc)` | `GetInlineFrames(pc)` (v2 DWARF only) |
| `scopes` | `GetSymbolsInScope(pc, Locals \| Parameters \| Globals)` | — |
| `variables` (Locals/Args/Globals scope) | `GetSymbolsInScope` (already invoked for `scopes`) — uses cached result | — |
| `evaluate` (name lookup) | `TryResolveName(name)` | — |
| `disassemble` (with `resolveSymbols`) | `TryResolveAddress(pc)` + `TryGetSourceLocation(pc)` per instruction | passes provider to `cpu.DebuggerDisassembler.DisassembleSingleInstruction(pc, sp)` (see §5.12) |
| `breakpointLocations` | `GetExecutableLines(path, startLine, endLine)` | — |
| `gotoTargets` | `FindAllAddresses(path, line)` + `TryResolveAddress` per PC | — |
| `stepInTargets` | (deferred to DWARF v2) | — |
| `source` | `TryGetSourceContent(pathOrReference)` | — |
| `loadedSources` | `EnumerateSourceFiles()` | — |
| `modules` | `EnumerateModules()` | — |
| `exceptionInfo` | (none) | — |
| `symbolList` (libdap-ext) | `EnumerateSymbols()` | — |

The handler-side wiring for each is in §5.5.

### 5.11 Consumer inventory and lookup-pattern buckets

`ISymbolProvider` is not just a DAP-server adapter — it's the central
symbol oracle every cross-CPU debug consumer talks to. Knowing every
consumer up front lets us split the API into performance buckets and
size the hot-path overloads correctly.

#### 5.11.1 Consumers

| # | Consumer | Trigger | Pattern (see §5.11.2) | Frequency |
|---|---|---|---|---|
| 1 | DAP `setBreakpoints` | IDE gutter click | D | cold |
| 2 | DAP `setFunctionBreakpoints` | IDE dialog | C | cold |
| 3 | DAP `stackTrace` | IDE pause | A + B (+ inline walk) | cold |
| 4 | DAP `scopes` / `variables` | IDE expands Locals | G | cold |
| 5 | DAP `disassemble` | IDE scrolls disasm view | A + B | warm batch |
| 6 | DAP `source`/`loadedSources`/`modules` | session start / lazy | H | cold |
| 7 | DAP `breakpointLocations` | IDE gutter render | F | warm |
| 8 | DAP `gotoTargets` / `evaluate` / `symbolList` | user action | E / C / H | cold |
| **9** | **Concrete disassembler operand decoration** | every formatted instruction | A / I | **warm/hot** |
| **10** | **`DisassemblyTracer` per-instruction trace** | every retired instruction (when `Tracer != null`) | A + B | **VERY HOT** |
| 11 | `DapCallStackTracker` frame-name resolution | each `stackTrace` request | A | warm |
| 12 | Halt/error log formatting (`"CRASHED at 0x4180 (main+0x20)"`) | exception/halt | A | rare |
| 13 | Memory inspector annotation (`hex.dump`, future views) | per displayed cell | I | warm |
| 14 | CLI `symbol.list` / `symbol.info <name>` / `break <name>` | user CLI command | H / C / D | cold |
| 15 | CLI `print <varname>` / `locals` | user CLI command | C / G | cold |
| 16 | Listing generator (offline annotated disasm tool) | one-shot per ROM | A + B | throughput-bound |
| 17 | Unit tests asserting "PC is in function X" | per test | A / C | cold |
| 18 | Future profiler / sampler aggregating by function | every sample | A | **VERY HOT** |
| 19 | Future Avalonia / web UI source view | scrolling source pane | B + F | warm |

#### 5.11.2 Lookup patterns

| Pattern | Question answered | Provider method | Bucket |
|---|---|---|---|
| A | PC → containing function/label (nearest preceding) | `TryResolveAddress` (cold), `TryResolveAddressName` (hot) | 1 or 3 |
| B | PC → source location `(file, line, column)` | `TryGetSourceLocation` (cold), `TryGetSourceLine` (hot) | 1 or 3 |
| C | Name → address/entry | `TryResolveName` | 3 |
| D | (file, line) → single PC | `FindAddress` | 3 |
| E | (file, line) → all PCs | `FindAllAddresses` | 3 |
| F | (file, lineRange) → executable lines | `GetExecutableLines` | 2 |
| G | Scope-filtered enumeration at PC | `GetSymbolsInScope(pc, filter)` | 2/3 |
| H | Flat enumeration | `EnumerateSymbols` / `EnumerateSourceFiles` / `EnumerateModules` | 3 |
| I | Operand address → labelled name (exact match, no `+offset`) | `TryResolveExactAddress` | 2 |

#### 5.11.3 Performance buckets

- **Bucket 1 — VERY HOT** (tracer, profiler, listing-generator inner
  loop). Hit per instruction. Use `TryResolveAddressName` /
  `TryGetSourceLine` which return `ReadOnlySpan<char>` referencing
  provider-owned strings — zero per-call heap allocation. Provider
  uses sorted-array binary search (O(log N)) plus a small LRU cache
  internally.
- **Bucket 2 — WARM** (disassembler decoration in batches, gutter
  rendering, memory inspector). Hit per instruction but in batched
  calls. `TryResolveAddress` returning the full `SymbolEntry` is fine
  — the ~80-byte stack copy amortises across the batch.
- **Bucket 3 — COLD** (everything else). Once per user action.
  `IReadOnlyList<>` allocations are fine.

#### 5.11.4 Span-lifetime contract for hot-path methods

`TryResolveAddressName` and `TryGetSourceLine` return
`ReadOnlySpan<char>` over strings the provider owns. The contract:

- The span is valid as long as the provider is not rebuilt (i.e.,
  no `machine.mount` of a new symbols slot, no provider replacement).
- Callers MUST NOT store the span past the next instruction —
  certainly not across pause/continue boundaries.
- The tracer, profiler, and listing generator naturally satisfy this
  (use-and-discard per iteration). Anything that wants the value to
  outlive the next provider mutation must `ToString()` the span.

### 5.12 Disassembler integration

The concrete CPU disassemblers (`Cpu8080Disassembler`,
`MC6809Disassembler`, `CpuRiscVDisassembler`, ...) all inherit from
`RetroCore.CPU.Base.DisassemblerBase`. Today
`DisassemblerBase` has no symbol awareness; everything formats raw
addresses.

#### 5.12.1 The decoration touch points

Three places where the formatted output benefits from symbols:

1. **Operand address rendering** — branch targets and call targets
   (`JMP 0x4180` → `JMP main`). Use **Pattern A** (nearest
   preceding) so a jump into a function body renders as
   `main+0x20`.
2. **Data-reference rendering** — `LD A, ($2003)` →
   `LD A, (cursor_x)`. Use **Pattern I** (exact match) — a
   `+offset` suffix on a data reference is misleading (`cursor_x+0x3`
   is rarely what the source code meant; it's almost always a
   different unlabelled byte that happens to be inside an unrelated
   buffer).
3. **Per-instruction source-line prefix** — `[main.c:42]
   foo+0x20: JMP bar`. Use **Pattern B**. The tracer and listing
   generator want this; DAP's `disassemble` response carries it as
   `Location` + `Line` fields instead of inline.

#### 5.12.2 API shape — `DisassemblerBase` virtual overload

Add a single virtual overload taking an optional `ISymbolProvider`.
Default falls back to the symbol-less path so existing CPUs keep
building:

```csharp
public abstract class DisassemblerBase
{
    public abstract Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress);
    public abstract string DisassembleSingleInstruction(uint address);

    /// Symbol-aware variant. Default delegates to the no-symbol
    /// overload — CPUs that haven't yet grown symbol decoration just
    /// emit raw addresses, no churn. CPUs that override use the
    /// provider for branch-target names, data-ref labels, and
    /// per-instruction source-line prefixes per §5.12.1.
    public virtual string DisassembleSingleInstruction(uint address, ISymbolProvider? symbols)
        => DisassembleSingleInstruction(address);
}
```

Why a virtual overload, not a settable property:

- **Pure call signature** — disassembly stays a pure function. Two
  simultaneous consumers (DAP + a listing tool) can call concurrently
  with different providers; a `Disassembler.SymbolProvider` property
  would force them to coordinate.
- **Opt-in cost** — CPUs that haven't grown decoration logic don't
  even see the provider; their build is unaffected.
- **Discoverable** — overriding the overload is the obvious extension
  point. A property is invisible until you read the constructor.

#### 5.12.3 Per-consumer wiring

| Caller | Calls |
|---|---|
| DAP `disassemble` handler | `cpu.DebuggerDisassembler.DisassembleSingleInstruction(pc, _machine.SymbolProvider)` |
| `DisassemblyTracer.Trace` | direct hot-path calls to `TryResolveAddressName` + `TryGetSourceLine` (skips the full disassembler decoration when only a name + line prefix is needed) |
| Listing generator | `cpu.DebuggerDisassembler.DisassembleSingleInstruction(pc, provider)` in a tight loop; throughput-bound |
| CLI `disasm.range` | same as DAP `disassemble` |

The tracer is the only consumer that bypasses the disassembler
overload. Reason: tracer hot-path emits one line per instruction and
allocating a full mnemonic string when only a function-name annotation
is wanted is waste. Tracer uses `TryResolveAddressName` to prefix
each line with `name+offset:`, then calls the existing
`DisassembleSingleInstruction(pc)` (no-symbol overload) for the
mnemonic. Net: one string allocation per instruction (the line
itself), no symbol allocation.

#### 5.12.4 Per-CPU implementation cost

Adding symbol decoration to a CPU disassembler is a small targeted
change — the existing `DisassembleSingleInstruction` already
formats addresses, the override just intercepts those format sites
to look up names. Rough budget:

- 8080 / Z80 / MC6809 / MOS6502: ~50 LoC each (one branch-target
  formatter + one data-ref formatter, both call the provider with
  `TryResolveAddress` / `TryResolveExactAddress`).
- MC68K / Intel8086: ~80 LoC each (more addressing modes).
- RV32I: ~50 LoC.

Total Phase D-blocking work in the CPU packages: small. Can land
incrementally — DAP `disassemble` falls back to raw addresses for
CPUs that haven't migrated, no flag-day required.

### 5.13 Implementation performance requirements

All `ISymbolProvider` consumers — but especially Bucket 1 (tracer,
profiler, listing generator) and Bucket 2 (disassembler decoration,
gutter rendering) — are on hot enough paths that the implementation
must follow RetroCore's zero-alloc rules from
[`feedback_zero_alloc_hot_path`](../../../C:/Users/ronny/.claude/projects/E--Dev-Repos-Ronny-RetroCore/memory/feedback_zero_alloc_hot_path.md)
and the general C# standards
(`DOCS/CSharp_Coding_Standards.md`). Concrete rules for every
`ISymbolProvider` implementation (including `DefaultSymbolProvider`,
`PccStabsReader`, `ViceLabelReader`, and the composite):

**Data structures**

- **Sorted arrays + binary search**, not `Dictionary`, for PC-keyed
  lookups. `Array.BinarySearch` on a sorted `uint[]` of addresses
  beats `Dictionary<uint, SymbolEntry>` on cache locality, branch
  prediction, and GC pressure. Use parallel arrays
  (`uint[] addresses` + `SymbolEntry[] entries`) so the address
  search hits one cache line per probe.
- **`Dictionary<string, int>` is fine for name → index** (Pattern C
  is cold path, hash is O(1), one allocation at build time).
- Source-line lookup: sorted `(uint fileId, int line, uint pc)[]`
  triples per source file. Binary search by `(fileId, line)`. File
  paths intern to small `uint` IDs at load time.
- Scope walk for `GetSymbolsInScope`: sorted scope-bracket array per
  function with `(uint startPc, uint endPc, int firstVarIndex,
  int varCount)`. Binary search to find containing scope, then walk
  the local-variable slice.

**Hot-path rules (Bucket 1 — `TryResolveAddressName`, `TryGetSourceLine`)**

- Zero managed-heap allocations per call. No `new`, no boxing, no
  `string.Format`, no `Substring`, no LINQ, no `foreach` over
  `IEnumerable<T>`.
- Return values via `out` + `ReadOnlySpan<char>`. Spans point into
  the provider's owned `string` fields — no copy.
- No `Dictionary` lookups; the provider's address index is a sorted
  array with binary search (O(log N)).
- `[MethodImpl(MethodImplOptions.AggressiveInlining)]` on the entry
  points so the JIT inlines through to the binary-search call.
- No exception throw on miss — return `bool false`.

**Warm-path rules (Bucket 2 — `TryResolveAddress`, batch
disassemble decoration)**

- `SymbolEntry` is a `readonly struct` — `out` return is a stack
  copy, no allocation.
- No LINQ anywhere. Use `for (int i = ...)` over arrays / spans.
- No `foreach` on `IEnumerable<T>`; `foreach` on `T[]` and
  `List<T>` is allowed (the compiler emits indexed loops with no
  enumerator allocation).
- String comparison: `StringComparison.Ordinal` everywhere — never
  culture-sensitive. Name lookups use ordinal hash + ordinal equal.
- When a buffer is needed (e.g. building a `name+0xNN` rendering),
  use `stackalloc Span<char>` for ≤256 chars, fall through to
  `ArrayPool<char>.Shared.Rent` for longer. Never plain `new char[N]`.

**Cold-path rules (Bucket 3 — `EnumerateSymbols` etc.)**

- One allocation per call (the returned `IReadOnlyList<T>`) is fine.
- The returned list MUST be either the provider's frozen array
  wrapped in `Array.AsReadOnly` (no copy) or a pre-built immutable
  list. Never `.ToList()` from a generator.

**Build-time (one-shot)**

- Builders may allocate freely during parse — this happens once per
  symbol-file load, off the hot path.
- All build-time intermediate state is discarded before the provider
  is published; only the frozen sorted arrays survive.

**Forbidden across all buckets**

- `LINQ` (`Where`, `Select`, `OrderBy`, `ToList`, …).
- `foreach` over `IEnumerable<T>` (allowed over `T[]` / `List<T>`).
- `string.Format`, `$"..."`-interpolation in hot paths (use
  `Span<char>` + `Int32.TryFormat`).
- `Dictionary<,>` lookups in Bucket 1 / 2.
- `Func<>` / `Action<>` captures in hot paths (closures allocate).
- `async` / `Task` (project-wide rule).
- `ValueTuple` returns through interface methods (boxing risk on
  some paths).

**Verification**

- Smoke test in `Apps/DapSmokeRunner` or a dedicated benchmark
  loops a tracer scenario for 1M instructions and asserts
  `GC.GetTotalAllocatedBytes(precise: true)` stays under a budget
  (target: 0 bytes allocated after warm-up for the
  `TryResolveAddressName` + `TryGetSourceLine` pair).
- BenchmarkDotNet job for Bucket 1 methods, baselined in
  `perf-history.jsonl` alongside the CPU perf gates.

---

## 6. Resolved decisions

All 16 open questions resolved 2026-05-18. Implementation plan
captured in
[`RetroCoreLabs.Debugger.TODO.md`](../../RetroCoreLabs.Debugger.TODO.md)
(`Phase D` — nine waves: scaffold → core types → indices → VICE →
ND-100 PCC → machine integration → DAP wiring → disassembler
decoration → tracer integration).

| OQ | Decision |
|---|---|
| 1 | libsymbols is reference only; write C# format decoders against the format specs, using libsymbols to disambiguate edge cases (NOT a port) |
| 2 | `EnumerateSymbols` returns `IReadOnlyList<SymbolEntry>` (cold path; one list allocation acceptable) |
| 3 | Verify `StorageSlotRegistry` change event exists; add one if missing. Provider rebuild subscribes |
| 4 | Verify VS Code's `source` request triggering with a real DAP session in Wave D9 |
| 5 | `ModuleId` is `uint` C#-side; stringifies on wire for libdap parity |
| 6 | Two-package split: `Debugger.Abstractions` (interfaces + structs) + `Debugger.Symbols` (default provider + readers) |
| 7 | `CompositeSymbolProvider` priority: fixed default (stabs > map > aout), overridable per machine via constructor |
| 8 | v1 readers: ND-100 (stabs + map + a.out) AND VICE labels |
| 9 | Ship the full 14-value `SymbolKind` enum in v1 (forward-compatible) |
| 10 | Format-named readers: `PccStabs`, `PccAout`, `PccMap` (ND-500 plugs in unchanged because it shares the PCC pipeline) |
| 11 | Carry `Binding` + `Visibility` on `SymbolEntry` in v1 |
| 12 | DWARF deferred entirely. `GetInlineFrames` stays in the interface, returns empty for v1 |
| 13 | `EndAddress` on every `SymbolEntry` (uint32, 4 bytes per entry) |
| 14 | `symbolList` wire response carries extra fields (`kind`, `binding`, `endAddress`, `typeString`) as libdap-extension |
| 15 | Ship `breakpointLocations` + `gotoTargets` in v1 |
| 16 | Tracer allocation budget: ship one string per line; profile under real load (BenchmarkDotNet job in Wave D9); optimise only if GC pressure shows up |

### Historical context — open-questions text

Kept below for traceability — every block represents the original
question, the trade-off analysis I presented, and (in bold) the
decision taken. Future revisions should not delete this section
without reading the design conversation that produced it.

#### OQ-1 — Port libsymbols or P/Invoke it? (RESOLVED)

**OQ-1 — Port libsymbols or P/Invoke it?**
libsymbols (`/home/ronny/repos/libsymbols`) is mature, battle-tested C
code that nd100x already trusts. We could either (a) port the stabs /
mapfile / a.out parsers to C# (~1000 LoC), or (b) P/Invoke libsymbols
and keep its single source-of-truth. (b) is faster and reuses bug
fixes; (a) keeps RetroCore self-contained and avoids a native
build / linker dependency on Windows. Recommendation: **(a) port to
C#** to stay self-contained, but flagging in case the user prefers (b).

**OQ-2 — `EnumerateSymbols` return shape.**
`IReadOnlyList<SymbolEntry>` allocates a list per call. Acceptable
because `symbolList` is cold-path (libdap docs explicitly say
"clients cache locally"). Confirm or switch to a struct-enumerator
pattern.

**OQ-3 — `StorageSlotRegistry` change event.**
§5.8 assumes there's an event we can subscribe to for "a `symbols` slot
changed → rebuild provider." I didn't verify this exists in
`storage.md` — need to confirm and possibly add it.

**OQ-4 — VS Code `source` request triggering.**
§2.3 guesses VS Code only sends `source` when `sourceReference != 0`.
Did not verify. If wrong, our `HandleSource` fallback chain still
works, but the `TryGetSourceContent` interface design assumes
synthetic content is the rare path. Confirm before finalising.

**OQ-5 — Module IDs (`SymbolEntry.ModuleId` / `SymbolModule.Id`).**
Currently uint, with 0 = "ambient". libdap's `DAPModule.id` is a
string. We can map by stringifying the uint on the wire. Decide
whether the C# surface should also be string for parity.

**OQ-6 — Should `DefaultSymbolProvider` live in Abstractions or
Symbols?**
Argued for Symbols in §5.3. But this means tests / Cli tooling that
want a real default need to add the Symbols package reference. If
that's annoying we can promote `DefaultSymbolProvider` and the
readers into Abstractions and drop the Symbols package entirely.
Recommendation stays: keep them split.

**OQ-7 — Per-symbol-table priority (stabs > map > aout).**
nd100x hardcodes this order (`debugger.c:429-439`). Should the order
be a property of the provider, of the machine, or fixed in
`CompositeSymbolProvider`? Suggest: fixed default, overridable when a
machine constructs the composite explicitly.

**OQ-8 — Wave 1 readers: ND-100 only, or also VICE for C64 wave?**
v1 scope per §4.1 is three readers (VICE labels + Nd100Map +
Nd100Stabs+aout). If the user wants to ship even narrower (ND-100
first, VICE later), confirm — that's a one-week-vs-two-weeks tradeoff.

**OQ-9 — Richer `SymbolKind` enum: ship in v1 or trim?**
§5.2.4 defines 12 `SymbolKind` values (Function, Parameter,
LocalVariable, Register, ScopeBegin, ScopeEnd, LineMapping, etc.).
The richer set lets the IDE's `variables` request separate Parameters
from Locals and read their values from B-register offsets — the
nd100-ld srcmap already preserves this info today, so the parser cost
is paid. But every reader (VICE, ELF DWARF v2) must populate the kind
correctly, and `DapDebugSession.HandleVariables` has to grow logic to
walk ScopeBegin/End brackets. Two options: (a) ship the full enum in
v1, populate from ND-100 + leave VICE entries at `Label` (since VICE
has no scope info), wire `HandleVariables` to honour Parameter/Local
later — this is forward-compatible. (b) Trim to {Function, Variable,
Label, LineMapping, SourceFile} in v1, accept the lossy collapse, do
a v2 enum extension when ND-100 PARAM/LOCAL UX matters.
**Recommendation: (a) — the C# enum is free, the cost is
`HandleVariables` work which we can defer without forcing an enum
break later.**

**OQ-11 — Carry `Binding` and `Visibility` in v1?**
§5.2.7 adds `SymbolBinding` (Local/Global/Weak) and `SymbolVisibility`
(Default/Internal/Hidden/Protected) to `SymbolEntry`. Non-ELF v1
readers default both to neutral values — zero data-population cost.
The cost is two extra enum fields per entry (~2 bytes after packing)
and slightly noisier reader/test surface. ELF/DWARF (v2) populates
them properly. Recommendation: **ship both fields in v1 — the cost
is sub-noise and the v2 reader doesn't need a `SymbolEntry`
breaking change later.**

**OQ-12 — DWARF reader: roll our own or take a dependency?**
The v2 ELF/DWARF reader (§4.2 d) needs to walk `.debug_info` and
`.debug_line`. Options: (a) implement a minimal DWARF reader in C#
(funcs / params / locals / line table / lexical blocks — say
~1500 LoC), (b) take `LibObjectFile` / `ELFSharp` as a NuGet
dependency, (c) P/Invoke `libdwarf`. None of these affect the v1
contract — flag for when v2 work starts. Recommendation: **(a)
minimal C# reader**, matching the libsymbols-port-or-not call in
OQ-1.

**OQ-13 — `EndAddress` on `SymbolEntry`.**
§5.2.4 added `EndAddress` so DWARF `DW_AT_high_pc` and lexical-block
ranges can round-trip into the C# surface. Non-DWARF v1 readers
emit `EndAddress=0` (unknown), and consumers fall back to "until the
next symbol of the same kind." Confirm — or move `EndAddress` to a
parallel `SymbolRange` lookup so it doesn't bloat every entry.
Recommendation: **keep it on `SymbolEntry`** — uint32, costs 4 bytes,
much simpler than a parallel lookup.

**OQ-14 — Enriched `symbolList` response fields or stay libdap-strict?**
libdap's `DAPSymbol` wire shape has 5 fields (`name`, `address`,
`type`, `source_path`, `line`). Our `SymbolEntry` carries more
(`Kind`, `Attributes`, `Binding`, `Visibility`, `EndAddress`,
`TypeString`, `Storage`, `ScopeFunctionName`). Two options on the
wire: (a) emit only the 5 libdap fields — clients identical to
nd100x's IDE behaviour; (b) emit additional optional fields (DAP /
JSON ignores unknown fields, so clients that don't recognise them
behave like libdap). Recommendation: **(b)** — backwards-compatible
with libdap clients, richer clients (future RetroCore web/Avalonia
debugger) get the upgrade. Document the additional fields in
`src\tools\Docs\DAP-MCP.md` as a libdap-extension.

**OQ-15 — `breakpointLocations` + `gotoTargets` in v1 or defer?**
Both are standard DAP requests, both are unimplemented today
(DapDebugSession returns NotSupported). `breakpointLocations` is
called per gutter render — without it, VS Code falls back to
"every line is a valid BP target" and the gutter dots are
inaccurate. `gotoTargets` only fires on the user's right-click
"jump here" action — rarely. v1 cost: `GetExecutableLines` is a
straightforward sorted-line-table walk in the provider (small);
`FindAllAddresses` is the same lookup as `FindAddress` but returning
all results (trivial). Recommendation: **ship both in v1** — they
unlock real IDE UX wins for trivial provider-side cost.

**OQ-16 — Hot-path allocation budget for the tracer.**
`TryResolveAddressName` returns `ReadOnlySpan<char>` (zero alloc),
but the full tracer line `[main.c:42] foo+0x20: JMP bar` is still
one `string` allocation per instruction. Acceptable for a
tracer-on path? Alternative: a `Trace(Span<char> output)` shape
where the tracer writes into a caller-owned buffer that the host
flushes periodically. Recommendation: **start with one string per
line, profile under realistic tracing load (~50K instr/sec when
TracingEnabled), optimise only if it shows up in GC pressure.**
The tracer is opt-in via `cpu.TracingEnabled` and even with
allocations it remains faster than the I/O destination (terminal,
log file).

**OQ-10 — ND-500 reader alignment.**
ND-500 uses the same PCC pipeline as ND-100 (per the user's note) but
nd500x doesn't yet emit symbol output. Should the v1 readers be
named `Nd100Map` / `Nd100Stabs` / `Nd100Aout` (machine-specific) or
neutrally `PccStabs` / `PccMap` / `PccAout` so ND-500 plugs in
without a rename? **Recommendation: name them after the *format*
(PCC stabs, a.out, linker map) — the format doesn't change between
ND-100 and ND-500.** Note: ND-500 is 32-bit so `SymbolEntry.Address`
must already be `uint`, which it is.

---

**End of design — all 16 OQs resolved 2026-05-18. ~6800 words.**
**Implementation plan:** [`RetroCoreLabs.Debugger.TODO.md`](../../RetroCoreLabs.Debugger.TODO.md).
