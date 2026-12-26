# Register Watchpoints — Implementation Handoff / TODO

**Status:** IMPLEMENTED (2026-06-10) — Phases 1–6 done; all C# tests green; libdap CLI, SDL/ImGui
GUI, and MCP server build clean. Only the interactive cross-process manual e2e (§4 Phase 6,
GUI/CLI ↔ a live RetroCore machine on TCP 4711) is left for the user to click through; the
in-process server path is fully covered by the automated DAP integration tests below.

**Implemented summary:**
- **Phase 1 (C# engine):** `RegisterWatch.cs` (enums + `RegisterReadAccessor` named delegate +
  struct) and the armed-state machinery + non-inlined `EvaluateRegisterWatches` on `CpuBase`,
  plus `RegistersBase.TryBuildLiveAccessor` (cached, zero-boxing compiled accessor).
  **DESIGN CORRECTION vs this handoff:** the struct lives in **`CPU.Base`, NOT
  `Debugger.Abstractions`** — `CPU.Base` *depends on* `Debugger.Abstractions` (see
  `CpuBase.cs` using-list), and the watch holds a `RegisterReadAccessor(RegistersBase)`, so
  putting it in Abstractions would be a circular reference. `Dap.Server` references `CPU.Base`,
  so it can still produce/consume the type. (The §4 Phase-1 instruction to use
  `Func<RegistersBase,ulong>` was also changed to a named delegate per the no-bare-Func rule.)
- **Phase 2 (DAP server):** `DapDebugSession.RegisterWatch.cs` partial — `reg:NAME` resolution
  in `dataBreakpointInfo`, arming + `TryParseRegisterCondition` in `setDataBreakpoints`,
  register-watch branch in `OnCpuStopModeChanged`, listing in `HandleListDataBreakpoints`.
  Register-watch wire ids are offset by `0x40000000` to avoid colliding with memory-watch ids.
  `TryParseNumericLiteral` (uint) now delegates to the new `TryParseNumericLiteralU64` (no dup).
- **Phase 3 (tests):** `Cpu68KDapRegisterWatchTests` (6) + `Cpu8080DapRegisterWatchTests` (2),
  all green. Dap.Server 154/154, MC68K DapIntegration 44/44, 8080 DapIntegration 39/39, both
  perf suites green (hot path unchanged).
- **Phase 4 (libdap CLI):** `handle_watch_command` gained a `reg:` branch; extracted a shared
  `submit_data_breakpoint` helper (no dup) that also **fixes the condition-drop bug** — and the
  deeper root cause was fixed in `dap_client.c` (the client cache now persists the request's
  `condition`, which the server response does not echo). `info watchpoints` already printed it.
- **Phase 5 (GUI):** `add_data_breakpoint` skips `strtoul` for `reg:` dataIds and recovers the
  condition the server response drops; Watchpoints tab got a Condition input + column + dash for
  register addresses; the registers panel context menu got Break on change / when value… / on bit…
- **Phase 6 (MCP + docs):** `debug_set_data_breakpoints` now forwards `conditions[]`; docs in
  `CPU.MC68K/DAP.md` §7.1, `docs/dap-cpu-template.md` §7.1, both package CHANGELOGs, and
  the libdap root README. (No GUI-specific README exists — none invented.)

**Author of this handoff:** prior planning session (2026-06-09).
**Audience:** a fresh LLM/engineer picking this up cold. Everything needed to start is here;
you should not need to re-explore. Where something was inferred rather than verified, it is
marked **[ASSUMPTION]**.

---

## 0. What the user actually asked for

> "Is it possible to set watchpoints on registers? Like for the Motorola 68020/68030,
> break when USP becomes 0x50000204."

Refined through follow-ups into these hard requirements:

1. Watch a CPU **register** and break when it:
   - **changes at all** (any-change), OR
   - **matches a value** (`== 0x50000204`, also `!=, <, >, <=, >=`, optional `& mask`), OR
   - **a specific bit changes**, e.g. **"USP bit 27 → 1"** (the 0→1 edge), also `bit N -> 0`,
     `bit N changed`.
2. **Hot-path safe.** Evaluation happens per-instruction. When *no register watch is armed*
   it must add ~zero overhead.
3. **Base classes only — NO per-CPU code duplication.** Logic lives in `CpuBase` /
   `RegistersBase`, not copied into each concrete CPU.
4. **Reuse the existing DAP evaluation code** for parsing conditions / resolving register
   names — do not write a parallel evaluator.
5. Support must reach **three** codebases:
   - the **C# emulator** (the DAP *server*) — `E:\Dev\Repos\Ronny\RetroCore\Nuget`
   - the **libdap** C library + CLI text debugger — WSL `~/repos/libdap`
   - the **SDL2/ImGui GUI** client ("dap2") — WSL `~/repos/libdap/tools/dap-debugger`

---

## 1. Core design decision (why it is cheap, and bit-watch is free)

### 1a. The hot-path seam
Every concrete CPU's `ExecuteOne` already calls **one shared base method** once per
instruction: `CpuBase.CheckBreakpointAndHaltIfHit()`.
- Verified call sites (one per CPU, all do `if (CheckBreakpointAndHaltIfHit()) return 0;`):
  `MC68KCpu.cs:291`, and the equivalent in `Cpu8080.cs`, `CpuZ80.cs`, `CpuMOS6502.cs`,
  `CpuMC6809.cs`, `Cpu8086.cs`, `SPARCCpu.cs`, `PowerPCCpu.cs`, `CpuRiscV.cs`.
- The method's **first line** is `if (Debugger == null) return false;`
  (`CpuBase.cs:346-356`). It is `[AggressiveInlining]`.

Consequence: when **no debugger is attached, that is the real hot path and it is untouched**
(zero new cost). Register watches always require a debugger, so the only added cost lands
while debugging. We fold the register check **into this single shared method** → **no edits
to any concrete CPU loop** (satisfies "base classes, no duplication"). Keep
`CheckBreakpointAndHaltIfHit` tiny: gate on one `bool`, and only when armed call a separate
**non-inlined** evaluator.

### 1b. Trigger semantics
Sampled at the instruction boundary (pre-fetch, same as the existing breakpoint check). A
watch fires at the boundary **after** the instruction that changed the register; the reported
PC is the **next** instruction. This matches the existing PC-breakpoint behaviour and is the
standard "stop after the write" model. Document this so it isn't reported as a bug.

### 1c. Bit watch is just a masked value-match (NO new mechanism)
- `USP bit 27 → 1` ≡ ValueMatch with `Mask = 1u<<27`, `Op = Eq`, `Target = 1u<<27`,
  fired on the **edge** into the matching state.
- `USP bit 27 → 0` ≡ same with `Target = 0`.
- `USP bit 27 changed` ≡ AnyChange restricted to `Mask = 1u<<27`.
So every watch carries a `Mask` (default all-ones). Plain value-match and any-change are the
mask=all special cases. One comparison path covers value, masked-value, and bit watches.

---

## 2. Codebase reconnaissance (verified facts + exact locations)

### 2A. C# emulator — `E:\Dev\Repos\Ronny\RetroCore\Nuget`

**Registers model**
- `RetroCore.CPU.Base\src\RegistersBase.cs` — abstract base. Registers are
  `[Register]`-decorated **virtual properties** (dual-surface: property getter reads the
  hot-path struct field, e.g. `_cpu.State.USP`). Reflection over `[Register]` is **cached**
  per concrete type in `_layoutSchemaCache` / `BuildLayoutSchema` (RegistersBase.cs:237-411).
  `GetRegisterInfo()` (lines 140-235) returns a `RegisterInfo`.
- `RetroCore.CPU.Base\src\Registers\RegisterInfo.cs` — `GetRegisterByName(name)`
  (lines 27-36), `Dictionary<string,RegisterDetail> Registers`, GDB-index helpers.
- `RetroCore.CPU.Base\src\Registers\RegisterDetail.cs` — `registerValue` (uint),
  `registerBits`. NOTE: `registerValue` is a **snapshot** populated when `GetRegisterInfo()`
  runs; it is NOT a live read. For per-instruction reads we must build a live accessor (below).
- `RetroCore.CPU.MC68K\src\MC68KRegisters.cs:111-112` — USP example:
  `[Register("USP", ... BitWidth = 32, ...)] public uint USP { get => _cpu.State.USP; set => _cpu.State.USP = value; }`

**CPU base + hooks**
- `RetroCore.CPU.Base\src\CpuBase.cs`
  - `public IDebuggerHost? Debugger { get; set; }` (line 73)
  - `public bool CheckBreakpointAndHaltIfHit()` (lines 346-356) — THE seam (see §1a).
  - `EnterStopMode(StopMode, reason, faultingPc=0)` (lines 364-377) raises
    `StopModeChanged?.Invoke(old,new,reason)`.
- `RetroCore.CPU.Base\src\IDebuggerHost.cs` — `bool ShouldBreak(uint pc)` +
  `void OnInstructionExecuted(uint pc, InstructionFlags flags)`. NOTE: `OnInstructionExecuted`
  is currently a **no-op** in the DAP session and **[ASSUMPTION]** not called by concrete CPUs
  in the hot loop (call-stack tracking is done via CALL/RET handlers). We are NOT relying on it;
  we use `CheckBreakpointAndHaltIfHit` instead. **Verify** before relying either way.

**Existing memory-watchpoint infra (the pattern to mirror)**
- `RetroCore.Debugger.Abstractions\src\IWatchpointManager.cs` — AddPhysical/
  AddVirtual + `OnPhysicalMemoryAccessed`/`OnVirtualMemoryAccessed`. Implemented by the DAP
  session; wired to the bus `MemoryAccessed` event in
  `RetroCore.Machines.Base\src\MachineBase.cs` `AttachDebugger` (lines 711-743).
- `RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs` — implements
  `IWatchpointManager`, `IDebuggerHost`, `IDapRequestSink`. Key spots:
  - `HandleSetDataBreakpoints` (lines 1064-1134) — parses `DataBreakpoint[]`, calls
    `TryParseMemoryReference(bp.DataId, ...)`, dispatches AddPhysical/AddVirtual. Rejects
    unparseable dataIds.
  - `HandleDataBreakpointInfo` (lines 1146-1168) — currently just echoes `args.Name` as the
    dataId. Ignores `VariablesReference`.
  - `HandleEvaluate` (lines 1469-1510) — minimal evaluator: resolves a register by name via
    `regs.GetRegisterInfo().GetRegisterByName(args.Expression)` (lines 1483-1484) and numeric
    literals via `TryParseNumericLiteral`. **Reuse this register-lookup + literal parse.**
  - `TryParseNumericLiteral(string, out uint)` (lines 1458-1467) — handles `0x..` hex and
    decimal. **Reuse for every numeric in the condition grammar.**
  - `OnCpuStopModeChanged(old,new,reason)` (lines 2185-2259) — subscribed to
    `cpu.StopModeChanged` (subscribed in `Attach`, line 142). Emits the `stopped` event. Note
    the guard `if (reason == "data breakpoint") return;` (line 2194) — memory data-BPs emit
    their own event in `MatchAndFire`. We add an analogous branch for `"register watch"`.
  - `MatchAndFire` (lines 2394-2431) — the memory data-BP fire path: `EnterStopMode(PAUSED,
    "data breakpoint")` then emits `stopped` with `Reason=DapStopReason.DataBreakpoint` +
    `HitBreakpointIds` + calls `PauseRequested?.Invoke()`. Mirror this shape.
  - `VariablesRefRegisters` constant + `EmitRegisterVariables` (≈ lines 1321-1343) — the
    "Registers" scope; registers ARE DAP variables, which is why `dataBreakpointInfo` on a
    register variable is the spec-correct entry point.
  - `HandleListDataBreakpoints` (line 1811) — list surface.
- DAP protocol type: `RetroCore.Debugger.Dap.Protocol\src\Types\DataBreakpoint.cs`
  — already has `DataId`, `AccessType`, **`Condition`** (string, currently unused),
  `HitCondition`, `AddressSpace`, `Pil`. So the wire already carries `Condition`.
- Existing tests to copy from:
  `RetroCore.CPU.MC68K\tests\DapIntegration\Cpu68KDapDataBreakpointTests.cs`
  and `...\Cpu68KDapScopesVariablesTests.cs`.

### 2B. libdap C library + CLI — WSL `~/repos/libdap`

**Headline: the wire/struct already support `condition` end-to-end. Only the CLI command needs work.**
- `~/repos/libdap/libdap/include/dap_types.h` — `DAPDataBreakpoint` (≈ lines 476-485) already
  has `char* data_id;`, `access_type`, `address_space`, `uint32_t address;`, **`char* condition;`**,
  `char* hit_condition;`. NOTE: `address_space` is NOT serialized as JSON (it is encoded into
  the `data_id` prefix by the CLI); irrelevant for `reg:` dataIds.
- `~/repos/libdap/libdap/include/dap_client.h:474` —
  `int dap_client_set_data_breakpoints(DAPClient*, const DAPDataBreakpoint*, int count, DAPSetDataBreakpointsResult*);`
- `~/repos/libdap/libdap/src/dap_client.c:2737+` — serializer already emits `"dataId"`,
  `"accessType"`, and **`"condition"` (lines ~2767-2768)** and `"hitCondition"`. Lifecycle free
  of `condition` at line ~2515. **No library change required for the condition itself.**
- `~/repos/libdap/libdap/src/dap_protocol.c` — only maps command name strings
  (`"dataBreakpointInfo"`, `"setDataBreakpoints"`). No per-field work here.
- **There is NO client-side `dataBreakpointInfo` request function** (server-only). We do not
  need it (dataId is fabricated client-side); only add it if you decide to validate register
  names against the server first — default: skip.
- CLI command registry: `~/repos/libdap/src/dap_debugger/dap_debugger.c` — `watch` command
  (lines 380-396, aliases `watchpoint`/`w`), handler `handle_watch_command`.
- `~/repos/libdap/src/dap_debugger/dap_debugger_commands.c`:
  - `handle_watch_command` (lines 1310-1441). Current syntax: `watch <addr> [read|write|readwrite]`
    plus space prefixes `phys|ispace|dspace`. Builds dataId as octal `"%c:%06o"` (lines 1366-1369).
    **`condition` is never set.** **BUG to fix:** the existing-BP copy loop (lines 1387-1393)
    copies data_id/access/space/address but **drops `condition`**, so re-issuing `watch` wipes
    conditions on previously-set watchpoints.
  - `handle_info_command` (lines 1443-1525) — `info watchpoints` lists via
    `dap_client_get_data_breakpoints` (line 1490) but does not print `condition`.
  - No dedicated `registers` command; register names come from `scopes`/`variables`
    (`handle_variables_command` at line 521) or `eval`.
- **No client-side capability gate** blocks data breakpoints (`supportsDataBreakpoints` is only
  cosmetic in the CLI display at line 1204). Nothing to unblock.

### 2C. SDL2/ImGui GUI ("dap2") — WSL `~/repos/libdap/tools/dap-debugger`

**Headline: full data-breakpoint pipeline already exists; `condition` is already plumbed but never populated; dataId path assumes numeric.** Ignore everything under `build/` (generated deps).
- Build/sources: `~/repos/libdap/tools/dap-debugger/CMakeLists.txt` (`GUI_SOURCES` lines 93-111).
  NOTE: despite the "SDL2" name the build actually fetches **SDL3** + ImGui docking branch
  (CMakeLists lines 18-53).
- App core: `src/main.cpp`, `src/app.cpp`/`src/app.h` (class `App`; `App::run` at app.cpp:97
  calls `client.poll()` then `ui.render(...)`).
- UI shell: `src/ui/ui_main.cpp`/`.h` (class `UIMain`, panels declared ui_main.h:68-199).
- Register display: `src/ui/panel_registers.cpp` — `PanelRegisters::render`. Window titled
  "Variables" (`Begin("Variables")`, line 8). Iterates `client.scopes()` (line 19). **Already
  has a per-register right-click context menu** (lines 92-107: "Copy value", "Add to watches"
  [an expression watch, NOT a data BP], "Edit value..."). This is the home for new
  "Break on change / Break when value… / Break on bit…" items.
- Breakpoints UI: `src/ui/panel_breakpoints.cpp` — `PanelBreakpoints::render`. TabBar (line 25):
  Source / Instruction / **Watchpoints**. The **Watchpoints tab already exists** (lines 162-230,
  gated on `client.has_capability("supportsDataBreakpoints")` line 164): an "Address/ID"
  `InputText` (`data_id_buf` line 169), Access combo (lines 172-173), Add →
  `client.add_data_breakpoint(data_id_buf, access_type)` (line 177), Clear All (line 182),
  results table (lines 190-227) with delete. **No condition box**, and the Address column renders
  `0x%04X` numeric (line 206) — assumes addresses, not `reg:NAME`.
- Client wrapper: `src/debugger_client.cpp` / `.h` (class `DebuggerClient`, the only layer over
  libdap):
  - `DebuggerClient::add_data_breakpoint(data_id, access_type, condition="")` at
    debugger_client.cpp:822. **`condition` param already exists** (debugger_client.h:178-179)
    and is written into `DAPDataBreakpoint.condition` (line 843) then sent via
    `dap_client_set_data_breakpoints` (line 848). **No caller passes condition today.**
    PROBLEM: line 833 does `address = strtoul(data_id...)` assuming numeric — must skip for
    `reg:` dataIds.
  - `DataBreakpointInfo` struct (debugger_client.h:57-65) already has a `condition` field (unused).
  - `refresh_scopes(int frame_id)` (debugger_client.cpp:580) fills `scopes_`.
  - `handle_stopped_event` (debugger_client.cpp:1594) reads reason/threadId/description/
    `hitBreakpointIds`; `reason=="dataBreakpoint"` flows through generically. Surfaced in status
    bar (ui_main.cpp:407-410), server-info panel (panel_server_info.cpp:34), and hit-id → table
    row mapping.

### 2D. MCP server (external) — WSL `~/repos/libdap/mcp-dap-server`
The `dap-debugger` MCP tools (`debug_set_data_breakpoints`, etc.) live here. **[ASSUMPTION]**
they forward dataId/accessType; **verify they forward `condition`**. If not, add it so an LLM
can set `reg:USP == 0x50000204` / `reg:USP bit 27 -> 1`. Any-change works regardless via dataId.

---

## 3. Condition grammar (single source of truth = the C# server)

The C# server owns ALL condition parsing. The CLI and GUI build the string and pass it
through verbatim. Grammar (parse with a new helper `TryParseRegisterCondition`, reusing
`TryParseNumericLiteral` for every numeric):

| Condition string            | Mode       | Op  | Mask        | Target      |
|-----------------------------|------------|-----|-------------|-------------|
| `` (empty)                  | AnyChange  | —   | all-ones    | —           |
| `== 0x50000204`             | ValueMatch | Eq  | all-ones    | 0x50000204  |
| `!= 5` / `< N` / `>= N` …   | ValueMatch | …   | all-ones    | N           |
| `& 0xFF == 0x42`            | ValueMatch | Eq  | 0xFF        | 0x42        |
| `bit 27 -> 1` / `bit 27 =1` / `bit 27 set`   | ValueMatch | Eq | 1<<27 | 1<<27 |
| `bit 27 -> 0` / `bit 27 clear`               | ValueMatch | Eq | 1<<27 | 0     |
| `bit 27 changed` / `bit 27` | AnyChange  | —   | 1<<27       | —           |

ValueMatch fires on the **edge** into the matching state (track `WasMatched` so it fires once
per entry, not every instruction while it stays matched). AnyChange fires when
`(value & Mask) != (LastValue & Mask)`. First evaluation primes `LastValue` without firing.

---

## 4. Phased TODO (check off / annotate as you go)

### Phase 1 — C# engine: armed state + fast eval (base classes only)
Files: new `src/Debugger/RetroCore.Debugger.Abstractions/src/RegisterWatch.cs`;
`src/Core/RetroCore.CPU.Base/src/RegistersBase.cs`;
`src/Core/RetroCore.CPU.Base/src/CpuBase.cs`.
- [ ] Abstractions: `enum RegisterWatchMode { AnyChange, ValueMatch }`,
      `enum RegisterWatchOp { Eq, Ne, Lt, Gt, Le, Ge }`, mutable `struct RegisterWatch`
      { `int Id; Func<RegistersBase,ulong> Read; RegisterWatchMode Mode; RegisterWatchOp Op;
      ulong Target; ulong Mask; ulong LastValue; bool Primed; bool WasMatched; }`.
      (Abstractions per `feedback_capability_contracts_in_abstractions`.)
- [ ] `RegistersBase.TryBuildLiveAccessor(string name, out Func<RegistersBase,ulong> read, out int bitWidth)`:
      resolve the `[Register]` property via the **existing cached** layout schema (no new scan);
      compile getter once into `Func<RegistersBase,ulong>` (`r => (ulong)((Concrete)r).Prop`) —
      zero boxing, zero per-call alloc; cache per (type, register). Return false for unknown names.
- [ ] `CpuBase` fields: `RegisterWatch[] _registerWatches; int _registerWatchCount;
      bool _registerWatchArmed; IReadOnlyList<int> LastRegisterWatchHits;`
- [ ] `CpuBase` API: `int ArmRegisterWatch(in RegisterWatch w)`, `bool RemoveRegisterWatch(int id)`,
      `void ClearRegisterWatches()` (each recomputes `_registerWatchArmed`).
- [ ] `CpuBase.CheckBreakpointAndHaltIfHit()` (line 346): after the existing PC-BP check add
      `if (_registerWatchArmed) return EvaluateRegisterWatches();`
- [ ] `CpuBase` `private bool EvaluateRegisterWatches()` — **NOT inlined**, index `for` loop
      (no LINQ/foreach), apply `Mask` to current+last; AnyChange = masked delta; ValueMatch =
      masked `Op Target` edge via `WasMatched`; first eval primes `LastValue`. On hit: fill
      `LastRegisterWatchHits`, `EnterStopMode(StopMode.PAUSED, "register watch")`, return true.
- [ ] Build CPU.Base clean.

### Phase 2 — C# DAP server (translate + emit)
File: `src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs`.
- [ ] `HandleDataBreakpointInfo` (1146): when `VariablesReference == VariablesRefRegisters` or
      `Name` resolves via `GetRegisterInfo().GetRegisterByName(Name)`, return `DataId="reg:"+Name`,
      `Description="Register "+Name`, AccessTypes Write/ReadWrite.
- [ ] `HandleSetDataBreakpoints` (1064): branch on `dataId` startswith `"reg:"` BEFORE
      `TryParseMemoryReference`. Add `TryParseRegisterCondition(bp.Condition, ...)` per the §3
      grammar (reuse `TryParseNumericLiteral`). Build accessor via `TryBuildLiveAccessor`; call
      `Cpu.ArmRegisterWatch(...)`. Also call `Cpu.ClearRegisterWatches()` at the top next to the
      existing `wm.Clear()` (full re-arm each call). Return verified Breakpoint with the arm id.
- [ ] `OnCpuStopModeChanged` (2185): add `if (reason == "register watch")` branch → emit
      `stopped` with `Reason=DapStopReason.DataBreakpoint`, `HitBreakpointIds=Cpu.LastRegisterWatchHits`.
- [ ] `HandleListDataBreakpoints` (1811): include armed register watches.
- [ ] Build Dap.Server clean.

### Phase 3 — C# tests (MUST run them; do not assume)
- [ ] New `src/CPU/RetroCore.CPU.MC68K/tests/DapIntegration/Cpu68KDapRegisterWatchTests.cs`
      (copy structure from `Cpu68KDapDataBreakpointTests.cs`): (a) `reg:USP == 0x50000204`
      stops with `Reason=DataBreakpoint` + correct id; (b) any-change stops on change;
      (c) non-matching value runs to completion; (d) `reg:USP bit 27 -> 1` stops only on the
      0→1 edge of bit 27 and NOT when other bits move; (e) `bit 27 changed` fires on either edge
      of bit 27 only.
- [ ] Mirror a minimal bit + value test on canonical Intel 8080
      (`CPU.Intel8080/tests/DapIntegration`) per the DAP-validation skill.
- [ ] Confirm existing 1M-instruction perf tests (`Cpu8080PerfTests.cs`, `MC68KPerfTests.cs`)
      still pass the machine-adaptive gate (they run with NO debugger → unchanged hot path).
- [ ] Run `dotnet test` for CPU.Base, CPU.MC68K, CPU.Intel8080, Dap.Server. Report real results.

### Phase 4 — libdap CLI (WSL `~/repos/libdap`)
- [ ] `handle_watch_command` (dap_debugger_commands.c:1310): accept `watch reg:NAME [condition…]`.
      When target startswith `reg:`, set `data_id="reg:NAME"` (skip octal encoding) and set
      `bp.condition` to the remainder of the line verbatim (server parses it). Forms to document:
      `watch reg:USP`, `watch reg:USP == 0x50000204`, `watch reg:USP bit 27 -> 1`,
      `watch reg:USP bit 27 changed`.
- [ ] Fix existing-BP copy loop (lines 1387-1393) to also copy `condition` (latent bug).
- [ ] `handle_info_command` (1443): print `condition` in the watchpoint list.
- [ ] Update `watch` help/usage block (lines 1314-1322).
- [ ] (Optional, default skip) add a `dataBreakpointInfo` client helper.
- [ ] Build libdap + CLI (`cd ~/repos/libdap && make`, or the CMake build). Report results.

### Phase 5 — SDL2/ImGui GUI (WSL `~/repos/libdap/tools/dap-debugger`, ignore build/)
- [ ] `DebuggerClient::add_data_breakpoint` (debugger_client.cpp:822): do NOT `strtoul` the
      dataId when it startswith `"reg:"` (line 833); keep the string dataId, address=0 sentinel.
- [ ] Watchpoints tab (panel_breakpoints.cpp:162-230): add a **condition** `InputText`; pass it
      as the 3rd arg to `add_data_breakpoint`; add a Condition column; render dataId as text (not
      `0x%04X` at line 206) so `reg:USP` shows.
- [ ] Registers panel context menu (panel_registers.cpp:92-107): add **"Break on change"** →
      `add_data_breakpoint("reg:"+v.name, Write, "")`; **"Break when value…"** → popup builds a
      value condition; **"Break on bit…"** → popup with bit-index (0..bitwidth-1) + radio
      (→1 / →0 / changed) builds `"bit N -> 1"` etc. (All strings; server parses.)
- [ ] Verify register-watch hit-id maps back to a Watchpoints table row; show the register name.
- [ ] Build the GUI (CMake under `tools/dap-debugger`). Report results.

### Phase 6 — docs + end-to-end verification
- [ ] Docs: register-watch syntax in one CPU `DAP.md` (e.g. `CPU.MC68K/DAP.md`) +
      `docs/dap-cpu-template.md`; update C# `CHANGELOG.md`(s), libdap `README.md`, GUI
      README. (Per `feedback_todo_in_same_commit`, doc + status updates ride the code commit.)
- [ ] Verify MCP `debug_set_data_breakpoints` forwards `condition` (§2D); fix if not.
- [ ] Manual e2e: RetroCore MC68K + DAP server (port 4711) → SDL2 GUI: right-click `USP` →
      "Break when value… == 0x50000204" AND "Break on bit… 27 → 1"; run; confirm stop + hit
      shown. Repeat in CLI: `watch reg:USP == 0x50000204`, `watch reg:USP bit 27 -> 1`.
- [ ] Self-test via dap-debugger MCP tools: `debug_connect` → `debug_set_data_breakpoints`
      (dataId `reg:USP`, condition `bit 27 -> 1`) → `debug_continue` → `debug_status`.

---

## 5. Project rules the implementer MUST follow (from CLAUDE.md / memory)
- **No LINQ, no `foreach`** in code (hot path especially); index `for` loops; zero-alloc hot path.
- **No `async`/`Task`** anywhere.
- **Keep/maximize comments** — cite every address/datasheet/gotcha; never delete a comment for
  style. Thorough XML doc comments on every type/member.
- **Never modify existing unit tests to make them pass** — failing test ⇒ the code is wrong.
- **Always actually RUN the tests** and report real results — never assume/claim green.
- **Commits:** never mention Claude/AI; commit with pathspec (`git commit -m … -- <paths>`).
- **Full absolute paths** when referring to any file.
- Windows host: use PowerShell for .NET builds; use `wsl bash -lc "…"` for the libdap/GUI C/C++
  builds. Cannot `cd /d` in bash.
- Member ordering: fields, consts, delegates, events, ctors, properties, public→private methods,
  nested types.

## 6. Pointers
- Old working plan (this handoff supersedes it): `C:\Users\ronny\.claude\plans\i-wonder-if-its-happy-trinket.md`
- Memory index: `C:\Users\ronny\.claude\projects\E--Dev-Repos-Ronny-RetroCore\memory\MEMORY.md`
  (see the DAP / debugger entries: `nuget_debugger_architecture.md`, the
  `retrocore-debugger-spaces` / `retrocore-dap-mcp` skills).
- Reconnaissance above was verified by reading the named files; line numbers are from the state
  on 2026-06-09 and may drift — search by symbol if a line number is stale.
