# WASM Debugger Window — Spec (derived from the Avalonia DAP debugger)

**Status:** spec for task #9. Source of truth = the Avalonia desktop debugger at
`RetroCore.Desktop\Debugger\` (MVVM + Dock.Avalonia). This document distils that
implementation into what the **browser** debugger must do, and how it maps onto the existing
WASM pop-out scaffold (`wwwroot/debugger-popout.html` + `BroadcastChannel('retrocore-debugger')`
+ `Home.DebuggerStatus()`).

Extracted by three read-only agents over: `Debugger\DebuggerDockFactory.cs`,
`Debugger\ViewModels\*`, `Debugger\Views\*`, `Debugger\Services\DapSession.cs`,
`Debugger\Models\DebuggerItems.cs`, `Debugger\DebuggerState.cs`,
`RetroCore.Hosting\src\DebugGate.cs`, and
`RetroCore.Debugger.Dap.Server\` (`DapDebugSession`).

---

## 1. Architecture mapping (Avalonia → WASM)

| Concern | Avalonia (desktop) | WASM (browser) |
|---|---|---|
| Debug session | `DebugGate.Session` = one `DapDebugSession` attached to the machine | **Same** — main window owns the engine + `DebugGate`/`DapDebugSession`; nothing changes engine-side |
| UI ↔ engine | `DapSession` facade reads engine state **under `engine.Invoke()` lock**, every 150 ms timer | Main window reads the SAME state (single-threaded — no lock needed) and **relays it over `BroadcastChannel`** to the dumb debugger window |
| Window | Dock.Avalonia window, 17 dockable panels | Dumb `debugger-popout.html` (no WASM runtime); a flex/grid panel layout in plain HTML/JS |
| Commands | toolbar buttons → `DapSession.Continue/Break/StepXxx()` | debugger window posts `{type:'cmd', name}` → main window calls the same `DapSession`/engine methods |
| Refresh | 150 ms `DispatcherTimer` → `Refresh()` | debugger window polls (`{type:'poll'}`) OR main pushes on `stopped` event; main answers with a full snapshot |

**Key point:** the browser debugger is a *view*. All logic stays in the main window on the one
`DapDebugSession`. This also means the **external DAP tunnel** (task #10, gateway `0x30/0x31` →
`:4711`) is just a *second* client on that same session — define the multiplexing policy (one
active controller + mirrored events is the safe default).

The relay must carry a richer payload than today's status JSON. Extend `Home.DebuggerStatus()`
into a `DebuggerSnapshot()` that returns one JSON object with all panel data (below), and add
`DebuggerCommand(name, arg)` for the control surface.

---

## 2. Window layout (port the structure, trim the placeholders)

Avalonia uses 4 presets and 17 panels; **most are placeholders (P4+)**. For the WASM MVP, build
the panels that are *fully implemented* in Avalonia, in a simple 3-region layout:

```
┌──────────────────────────────────────────────────────────┐
│ toolbar: ▶Continue ⏸Break  StepOver StepIn StepOut  ⟳    │  (gated by run-state)
├───────────────────────────┬──────────────────────────────┤
│ Disassembly (current PC ▸, │ Registers (name|value|width, │
│ breakpoint ● gutter)       │   * = changed)               │
│                            ├──────────────────────────────┤
│                            │ Call Stack (frame|addr)      │
├───────────────────────────┼──────────────────────────────┤
│ Memory (addr | hex | ascii)│ Breakpoints (addr|status)    │
│  + goto-address field      │ Watch (expr|value, add/rm)   │
├───────────────────────────┴──────────────────────────────┤
│ CPU Trace (pc|opcode|mnemonic|text) — enable/disable/refr │
└──────────────────────────────────────────────────────────┘
```

Later (match Avalonia): Console REPL, DAP protocol log, Threads, Debug-status, Source/Symbols/
Modules/Location. Avalonia's preset switcher + saved layouts are a nice-to-have, not MVP.

---

## 3. Panels — data + source API (the snapshot contract)

Each panel's data comes from `CpuBase` / `DapDebugSession` via the `DapSession` facade. The WASM
`DebuggerSnapshot()` should assemble these into JSON. **Refresh = on every stop (step/break/bp)**;
Avalonia gates disasm/bp rebuilds on `PC`-changed / bp-count-changed to avoid churn — do the same.

| Panel | Model fields | Source API (under engine read) |
|---|---|---|
| **Registers** | name, value(hex), width(bits), `changed` | `cpu.CpuRegisters.GetRegisterInfo()` → `RegisterInfo.Registers` dict; width from `registerSize`; `changed` = diff vs previous snapshot; `IsPC`/`IsStringValue` flags |
| **Disassembly** | addr, text, `isCurrent`, `hasBreakpoint` | `cpu.DebuggerDisassembler.Disassemble(pc, pc+96)` → addr→mnemonic; `isCurrent = addr==PC`; `hasBreakpoint` from bp table |
| **Memory** | addrLabel, hex(16), ascii(16) | `cpu.ReadByteForDebugger(addr)` × 256 (16×16); base from a goto-address field |
| **Call Stack** | index, function, address | frame 0 = current PC; outer = `cpu.CallStack.GetFrames()` (caller PCs, reverse) |
| **Breakpoints** | id, location(addr), status(OK/Pend), verified | `session.Breakpoints.Snapshot()` (`DapBreakpointTable`) |
| **Watch** | expression, value | `EvaluateWatches`: register name → reg map; `*0xADDR` → `ReadByteForDebugger`; else `(?)` |
| **CPU Trace** | pc, opcode, mnemonic, text | `cpu.GetTraceRingSnapshot(200)` (only when trace enabled + stopped); enable via `cpu.EnableTraceRingBuffer(4096)` |
| **Debug status** | one formatted string | state / PC / process / bp count |

Per-machine register layout is automatic: every CPU's `RegistersBase` subclass declares registers
via `[Register(Name=…, BitWidth=…)]` → surfaced by `GetRegisterInfo()`. No per-machine UI code.

---

## 4. Execution control surface (commands)

All issued through `DapSession` (which calls `DapDebugSession` when attached, else
`engine.SetAutoRun`). Gate per the state machine.

| Command | Gating | Action |
|---|---|---|
| **Continue** (F5) | `CanRun` = Stopped\|Initialized | `DapDebugSession.Continue()` → `cpu.ClearStopMode()` → `continued` event |
| **Break/Pause** (F6) | `IsRunning` | `Pause()` → `cpu.EnterStopMode(PAUSED,"user pause")` → `stopped/pause` |
| **Step Over** (F10) | `IsStopped` | `StepOne()`: clear stop, remove bp@PC, `machine.Run(1)`, re-arm bp, re-pause. (⚠ step-over not yet distinct from step-in — both run 1 instr) |
| **Step In** (F11) | `IsStopped` | same `StepOne()` |
| **Step Out** (Shift+F11) | `IsStopped` | `cpu.CallStack.GetStepOutTarget()` → one-shot bp at return PC + continue; null target (minimal tracker) → synthetic `stopped/step` |
| **Restart** | — | `machine.Reset()` + clear bp table + clear call stack |
| **Step Back / reverse** | — | **rejected** (forward-only emulator); use the CPU Trace ring instead |

**State machine** (`DebuggerState`): Disconnected → Connected → Initialized → {Running ↔ Stopped}
→ Terminated. Re-evaluate command gating on session `PropertyChanged`. The browser learns of a
stop via the `stopped` event (push a `{type:'stopped', snapshot}` to the debugger window) — don't
rely only on polling.

---

## 5. Breakpoints

- **Instruction bp (primary):** `session.Breakpoints.Add(addr)` / `.Remove(id)` / `.Contains(addr)`
  (`DapBreakpointTable`, O(1)). Toggle from the disassembly gutter (`ToggleBreakpoint(addr)`).
  `setInstructionBreakpoints` replaces the whole set; emits `breakpoint` new/removed events.
- **Source-line bp:** stubbed (no symbol→PC map for most machines).
- **Function bp:** `cpu.SymbolProvider.TryResolveName(name)` → instruction bp at resolved addr.
- **Data bp / watchpoints:** memory (`IWatchpointManager.AddPhysical/Virtual`, access R/W/RW) and
  register watches (`reg:NAME`, grammar `== / != / & mask == / bit N -> 1 / changed`). Register-watch
  wire IDs are offset by `RegisterWatchWireIdBase = 0x40000000` — **decode hit IDs with that offset.**
- **Exception bp:** filter `"cpu"` (default on) → `stopped/exception` on CRASHED/HALT.

---

## 6. DAP session lifecycle + DebugGate (engine side — already exists)

- `DebugGate` (ref-counted) attaches a `DapDebugSession` only while in use (zero hot-path cost when
  idle). API: `EnableForPanel()/DisableForPanel()` (panel refs), `EnableTcp(port)/DisableTcp()`
  (TCP `:4711`), `SetMachine()`, `Session`, `TcpPort`, `IsEnabled`.
- **The WASM debugger window opening should `EnableForPanel()`** (so the session attaches), and
  `DisableForPanel()` on close — mirror Avalonia. The main window already has the engine; expose
  this through the host.
- `Attach(machine)` wires `cpu.StopModeChanged += OnCpuStopModeChanged` (the central `stopped`-event
  emitter), `cpu.Debugger`, `cpu.CallStack` (if `ICallStackTracker`), watchpoint hooks.
- One session, many transports (in-process facade + TCP broadcast) → **the external tunnel and the
  pop-out window see identical events.** This is exactly the multiplexing task #10 needs.

### Gotchas to carry over
1. `Attach()` overwrites `cpu.CallStack` with the session's tracker — attach the session first, or a
   machine that preserves a rich tracker, else Step Out has no return PCs.
2. Step Out one-shot bp can collide with a user bp at the same return address (address-keyed) — id-
   based add/remove is the fix (not yet done).
3. Register-watch wire-ID `0x40000000` offset (see §5).
4. Step-in vs step-over not yet distinguished (both `Run(1)`); true step-over needs CALL/JSR
   detection + one-shot bp at return.
5. Exception-filter-off suppresses the *event* but the CPU is still stopped — refresh on the timer
   tick regardless.

---

## 7. WASM build plan (phased)

- **P0 (done):** dumb window + channel + live status (machine/cpu/run/mhz/fps).
- **P1 — read-only inspection:** `DebuggerSnapshot()` returns Registers + Disassembly (PC-centred) +
  Memory + Call Stack + Breakpoints + Debug-status. Render the §2 layout. Push on `stopped` event +
  poll fallback. (No engine changes — pure read via existing CpuBase APIs.)
- **P2 — control:** Continue/Break/Step×3/Restart via `DebuggerCommand`; wire `DebugGate.EnableForPanel()`
  on open. Gate buttons on the state machine relayed in the snapshot.
- **P3 — breakpoints + watch + trace:** gutter-toggle instruction bps; Watch add/remove; CPU Trace
  enable/disable/refresh.
- **P4 — external tunnel multiplexing (joins task #10):** route gateway `0x30/0x31` as a 2nd client on
  the same `DapDebugSession`; define controller/mirror policy so the pop-out window and VS Code on
  `:4711` coexist.
- **P5 — parity polish:** Console REPL, DAP protocol log, Threads, presets/saved layouts, source/
  symbols panels (as the underlying DAP features fill in).

### Relay protocol additions (over `BroadcastChannel('retrocore-debugger')`)
- window→main: `{type:'poll'}`, `{type:'cmd', name, arg?}`, `{type:'bp-toggle', addr}`,
  `{type:'mem-goto', addr}`, `{type:'watch-add'|'watch-remove', expr}`, `{type:'trace', on}`.
- main→window: `{type:'snapshot', data:{regs,disasm,mem,stack,bps,watch,trace,status,state}}`,
  `{type:'stopped', data:…}` (push), `{type:'status', json}` (keep the P0 lightweight ping).

---

## 8. Key types (reference)

| Type | Assembly | Role |
|---|---|---|
| `DapDebugSession` | `…Debugger.Dap.Server` | core session; request/event surface |
| `DapBreakpointTable` | `…Dap.Server.Breakpoints` | O(1) instruction bps |
| `DebugGate` | `…Emulation.Hosting` | ref-counted attach/detach + TCP |
| `DapSession` | `UI.RetroCore.Debugger.Services` | Avalonia observable facade (the pattern to mirror) |
| `DebuggerDockFactory` | `UI.RetroCore.Debugger` | dock layout + presets |
| `CpuBase` | `…CPU.Base` | `CpuRegisters`, `DebuggerDisassembler`, `CallStack`, `ReadByteForDebugger`, trace ring |
| `RegistersBase` / `[Register]` | `…CPU.Base` | per-CPU register metadata |

**Note:** an MCP `dap-debugger` server (`debug_*` tools) and an MCP `retrocore` CLI server
(`cli_*`, `cpu_trace_*`) are available in this session — useful to drive/verify the same DAP
session end-to-end while building.
