# HANDOFF — DAP Debugger: TCP transport alongside the in-process backend

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop\HANDOFF-debugger-tcp.md`

This is the handoff for the remaining debugger work. The MVVM + Dock DAP debugger window is built,
committed, and working on an **in-process** backend. The remaining task is **P9-TCP**: add a TCP DAP
transport that runs **together with** the in-process infrastructure — **both at the same time**, not a
replacement.

> **Non-negotiable constraint (from the user):** the TCP DAP path must work *together with* the
> existing working in-process infrastructure — both operational simultaneously. Do **NOT** rip out or
> regress the in-process backend. They coexist.

---

## 1. Current state (committed, working — DO NOT REGRESS)

Commits on `master`: `b3f52f754` (MVVM foundation + debugger), `82555e0b1` (Layouts flyout).

The debugger is its own top-level window (`Debugger/Views/DebuggerWindow.axaml`), opened from
`MainWindow.OpenDebugger()` with `new DapDebuggerWindow(_host.Engine)`. Architecture:

```
DebuggerWindow(EmulationEngine)
  └─ DebuggerWindowViewModel(engine)
       ├─ DapSession(engine)            ← the backend (TODAY: in-process only)
       ├─ DebuggerDockFactory           ← dock layout (4 presets)
       └─ DispatcherTimer (150 ms)      ← calls DapSession.Refresh()
```

**`DapSession`** (`Debugger/Services/DapSession.cs`) is the single object every panel binds to. It
exposes observable state (registers, disassembly, stack, breakpoints, memory rows, CPU-trace, watches,
threads, status, run-state) + commands (Continue/Break/Step/ToggleBreakpoint/EnableTrace/…). TODAY it
fills that surface by reading the engine **in-process** under `engine.Invoke()`:

- registers: `cpu.CpuRegisters.GetRegisterInfo()`
- disassembly: `cpu.DebuggerDisassembler.Disassemble(pc, pc+96)`
- memory: `cpu.ReadByteForDebugger(addr)`
- call stack: `cpu.CallStack.GetFrames()`
- breakpoints: `engine.Debug.Session.Breakpoints` (the in-process `DapDebugSession`)
- CPU trace: `cpu.EnableTraceRingBuffer` / `cpu.GetTraceRingSnapshot`
- run/step: `engine.SetAutoRun`, `session.Continue/Pause`, `cpu.EnterStopMode` + `machine.Run(1)`
- gate: `engine.Debug.EnableForPanel()` on open, `DisableForPanel()` on `Shutdown()`

**The panels are transport-agnostic** — they only read `DapSession`'s observable surface. Swapping how
`DapSession` is *filled* does not touch any panel. This is the seam the whole task hinges on.

---

## 2. What "both at the same time" means (the target architecture)

There are **two** independent things, and both must be able to run concurrently:

### (a) External IDE over TCP ↔ the same in-process session — ALREADY POSSIBLE, just verify/expose
RetroCore's in-process `DapDebugSession` (server side) can already open a TCP listener
(`DapDebugSession.StartTcp(port)` / `DebugGate.EnableTcp(port)`), and the main shell already has a
**View ▸ Enable DAP Server (TCP)** toggle. So an external VS Code can attach over TCP to the **same**
session the embedded in-process debugger reads. **These already coexist via the shared
`DapDebugSession` behind `EmulationEngine.Debug`.**

- **Task:** confirm this works with the NEW debugger window open (embedded in-process UI + external
  VS Code attached over TCP at once), and surface the TCP enable/port in the debugger window's own
  chrome (File menu / a connection indicator), not just the main shell.

### (b) The debugger window itself as a DAP CLIENT over TCP — NEW, coexists with in-process
The reference debugger (`AVALONIA_PORT_SPEC.md`) is a socket DAP **client**. RetroCore has a client
already: `RetroCore.Debugger.Dap.Client/DapClient` (transport-agnostic, 25+ events).
The window should be able to **also** drive `DapSession` from a `DapClient` over TCP — e.g. to attach
to a *remote* `nd100x`/libdap server, or to the local in-process server's own TCP port — while the
in-process path remains available for the locally-running machine.

**Design: a backend abstraction behind `DapSession`.** Introduce an interface so `DapSession` can be
filled from either source, and make it switchable/coexisting:

```csharp
// Debugger/Services/IDebuggerBackend.cs
interface IDebuggerBackend
{
    // Pull a fresh snapshot into the supplied DapSession observable surface.
    void Refresh(DapSession session);
    void Continue(); void Break(); void StepOne();
    void ToggleBreakpoint(uint address);
    void EnableTrace(); void DisableTrace();
    byte[]? ReadMemory(uint start, int count);   // etc.
    void Shutdown();
}
```

- `InProcessBackend(EmulationEngine engine)` — the current logic, lifted out of `DapSession` verbatim.
- `TcpDapBackend(DapClient client)` — fills the same surface from DAP responses/events per
  `AVALONIA_PORT_SPEC.md` §3 (the request set §3.1–3.13, the events §3.15, and the **deferred refresh
  cascade** §3.14). Async read loop on a background task; marshal to UI thread via
  `Dispatcher.UIThread.Post`.

`DapSession` keeps its observable surface and delegates the *filling*/commands to its current backend.
`DapSession(EmulationEngine)` → InProcessBackend (default, unchanged behaviour). A new
`DapSession(DapClient)` (or a `Connect(host, port)` that builds one) → TcpDapBackend. **Both backends
can exist in parallel** (e.g. two `DapSession`s, or a backend selector), so the local in-process view
and a TCP-client view run at the same time.

> Minimum viable "both at once": keep the in-process `DapSession` exactly as is for the local machine,
> AND let the user enable the TCP **server** (so external clients attach concurrently). The TcpDap
> **client** mode is the fuller feature — implement it behind the abstraction so it does not disturb
> the in-process path.

---

## 3. Existing infrastructure to REUSE (do not re-port)

| Need | Use | Path |
|---|---|---|
| In-process debug session (server) | `DapDebugSession` (Attach/Detach/Continue/Pause/Breakpoints/`StartTcp`/`StopTransports`) | `src/Debugger/RetroCore.Debugger.Dap.Server/src/DapDebugSession.cs` |
| TCP listener already wired | `DebugGate.EnableTcp(port)` / `.DisableTcp()` / `.TcpPort` / `.Session` | `src/Hosting/RetroCore.Hosting/src/DebugGate.cs` |
| DAP client (transport-agnostic, events) | `DapClient` (`SendRequest`, `Open`, 25+ events: Stopped/Continued/Output/…) | `src/Debugger/RetroCore.Debugger.Dap.Client/src/DapClient.cs` |
| DAP wire types / protocol | `Debugger.Dap.Protocol` | `src/Debugger/RetroCore.Debugger.Dap.Protocol` |
| The window + panels (transport-agnostic) | `DapSession` observable surface + all `Debugger/ViewModels` + `Debugger/Views` | `src/Apps/RetroCore.Desktop/Debugger/` |
| Gate lifecycle (keeps session alive while UI open) | `engine.Debug.EnableForPanel()` / `DisableForPanel()` | `DebugGate.cs` |

---

## 4. The custom-request gap (ASSESS FIRST — this is the real risk)

The panels want data that the reference (nd100x/libdap) server provides via **custom** DAP requests.
RetroCore's `DapDebugSession` is a **different** server and may not implement all of them. Before
building the TcpDap backend, audit `DapDebugSession` (its `IDapRequestSink` dispatch + handlers under
`Debugger.Dap.Server/src/Handlers`) for each request the panels need:

- Standard: `initialize`, `threads`, `stackTrace`, `scopes`, `variables`, `setBreakpoints`,
  `setInstructionBreakpoints`, `setDataBreakpoints`, `disassemble`, `readMemory`, `writeMemory`,
  `evaluate`, `setVariable`, `continue`/`next`/`stepIn`/`stepOut`/`stepBack`/`pause`.
- Custom (RetroCore extensions per `AVALONIA_PORT_SPEC.md` §3.11–3.13): `symbolList`, `setCpuTracing`,
  `getCpuTraceRing`, `consoleEnable`, `consoleWrite`.
- Memory-space encoding (§3.9): `[prefix:]address[@pil]` (virtual/phys/ispace/dspace + PIL) — ND-100.

For each MISSING request: either (a) add the handler to `DapDebugSession` server-side (preferred — it
also benefits external IDEs), or (b) have the TcpDap backend degrade that panel gracefully (the panel
already has an honest "not available" mode). **Document which you chose per request.**

> Note the two response-shape conventions (`AVALONIA_PORT_SPEC.md` §3, top of §3): standard commands
> read from a nested `body`; custom commands read from the top level. Don't mix them.

---

## 5. Step-by-step plan

1. **Verify (a) coexistence today.** Open the new debugger window (in-process), then enable the DAP TCP
   server (main shell View ▸ Enable DAP Server), attach VS Code to `localhost:<port>`, confirm both the
   embedded UI and VS Code see the same session live. Capture the result. *(This may already work —
   confirm before building anything.)*
2. **Extract `IDebuggerBackend`.** Lift the current in-process logic out of `DapSession` into
   `InProcessBackend`, with `DapSession` delegating. Build + launch + screenshot to prove **zero
   behaviour change** (the in-process debugger must look/behave identically).
3. **Audit the server custom-request gap (§4).** Write down per-request: implemented / add / degrade.
4. **Implement `TcpDapBackend`** over `DapClient` per `AVALONIA_PORT_SPEC.md` §3 (transport, request
   set, events, deferred-refresh cascade §3.14). Background read loop → `Dispatcher.UIThread.Post`.
5. **Connect/Launch dialogs (P10).** Now meaningful: `ConnectDialog` (host/port/program → build a
   `DapClient`, `Connect & Launch` / `Attach & Inspect`), `LaunchDialog` (program/source/map/cwd/
   stopOnEntry). Wire to the debugger File menu.
6. **Coexistence UI.** A connection indicator + the ability to have the in-process view AND a TCP-client
   view at once (two sessions, or a backend selector). Keep the in-process default for the local machine.
7. **Verify end-to-end** against the acceptance criteria below; screenshot.

---

## 6. Acceptance criteria

- [ ] The in-process debugger is **unchanged** (registers/disasm/stack/breakpoints/memory/trace/watch
      live; run/break/step; themes; presets; layouts) — no regression. Verified by screenshot.
- [ ] **Both at the same time:** the embedded in-process debugger window AND an external DAP client
      (VS Code) attached over TCP both operate against the running machine concurrently.
- [ ] The debugger window can **also** act as a DAP client over TCP (Connect dialog → host/port →
      live panels driven by the wire), coexisting with the in-process path.
- [ ] The deferred-refresh cascade (§3.14) is preserved in the TCP path (no blocking queries while
      async responses are in flight).
- [ ] Each custom request is either implemented server-side or the panel degrades gracefully —
      documented.
- [ ] Builds 0 warnings / 0 errors; launches; cleaned-up test processes.

---

## 7. Other smaller remainders (separate, optional)

- **Full Dock-JSON named-layout serialization.** The Layouts flyout currently saves *preset + theme*
  (`Debugger/Services/LayoutService.cs`) — reliable but not arbitrary arrangements. Full Dock-tree
  serialization via `Dock.Serializer.SystemTextJson` (already a referenced package) needs every panel
  VM to be reconstructable on deserialize. The standard serializer (`new DockSerializer(typeof(
  ObservableCollection<>))`, `serializer.Save(stream, layout)` / `serializer.Load<IRootDock>(stream)`
  + `DockState.Save/Restore`) requires **parameterless-constructible** panel VMs; ours require a
  `DapSession`. Path: give panels a parameterless ctor that pulls an ambient session (a static
  `DebuggerContext.Session` set when the window opens), register all custom dockable types, then
  round-trip-test via the GUI (save → close → reopen → load). Guard load in try/catch.
- **Remaining "not available" panels:** Symbols (needs `ISymbolProvider` wiring), Modules (single-image
  machines — N/A), Terminal I/O (machine serial-console capture). These show honest notes today; wire
  real data when the backend exposes it (Symbols via the symbol provider; Terminal via the machine
  console / `consoleEnable`/`consoleWrite` over the wire).
- **Source panel real source** when a machine ever ships a source map (most don't → "use Disassembly").

---

## 8. Key reference docs

- UI / shell spec: `C:\Users\ronny\Downloads\DAP debugger Avalonia port\handoff\DAP_Debugger_Avalonia_UI_Spec.md` (+ 9 images).
- Behaviour + DAP wire contract (source of truth): `\\wsl.localhost\Ubuntu\home\ronny\repos\libdap\tools\dap-debugger\AVALONIA_PORT_SPEC.md` (603 lines; §3 is the wire contract, §3.14 the deferred-refresh cascade).
- This repo's plan + status: `src/Apps/RetroCore.Desktop/todo-debugger-window.md`.
- Memory: `project_retrocore_mvvm_dock_foundation` (full build history + gotchas).
