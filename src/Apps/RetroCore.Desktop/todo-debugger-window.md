# TODO — DAP Debugger Window (MVVM + Dock) implementation plan

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop\todo-debugger-window.md`

Replace the current monolithic `DebuggerWindow.cs` with the full **MVVM + Dock.Avalonia** DAP debugger
described in the handoff:

- **UI / shell spec:** `C:\Users\ronny\Downloads\DAP debugger Avalonia port\handoff\DAP_Debugger_Avalonia_UI_Spec.md` (+ 9 reference images = the visual contract).
- **Behaviour / DAP-wire spec (source of truth for data):** `\\wsl.localhost\Ubuntu\home\ronny\repos\libdap\tools\dap-debugger\AVALONIA_PORT_SPEC.md`.

> The `feedback_defer_debugger_window` gate is now **lifted** — this is the complete spec it was waiting for.

---

## 1. What we're building

The debugger is its **own top-level window** (per the MVVM/Dock architecture spec §9-P4 — separate from
the main shell, its own Dock layout), opened from `MainWindow.OpenDebugger()` in place of
`new DebuggerWindow(...)`. One `DockControl` bound to a `RootDock` from a `DebuggerDockFactory`, wrapped
by menu/toolbar/status-bar chrome. ~17 panels, 4 layout presets, 3 themes, user-savable layouts,
floating/multi-monitor tool windows, plus Connect/Launch/Register-Watch dialogs.

---

## 2. What RetroCore already gives us (REUSE — don't rebuild)

- **MVVM substrate (this session):** `ViewModelBase`, `ViewLocator` (convention `FooViewModel`→`FooView`),
  the `ViewModels/`+`Views/` folder convention, `DockFactory` pattern, `CommunityToolkit.Mvvm`,
  `Dock.Model.Mvvm`, `Dock.Avalonia` + **`DockFluentTheme`** (already wired in `App.axaml`), the
  RootDock pinned-dockables/`EnableWindowDrag` fix that makes float + re-dock work.
- **In-process debug infrastructure:** `DapDebugSession` (Attach/Detach/Continue/Pause/`Breakpoints`/
  `StartTcp`), `DapBreakpointTable`, `ICallStackTracker`, `IWatchpointManager`, register/memory/disasm
  via `CpuBase` (`CpuRegisters`/`GetRegisterInfo`, `DebuggerDisassembler`, `ReadByteForDebugger`), the
  **CPU trace ring** (`GetTraceRingSnapshot`), `ISymbolProvider`, `DebugGate` ref-counted lifecycle.
- **A TCP DAP client:** `RetroCore.Debugger.Dap.Client/DapClient` (transport-agnostic,
  25+ events) — relevant if we choose the socket backend (§4).

### Add
- **`Dock.Serializer.SystemTextJson` 12.1.0.9** (matches our Dock pin) — layout persistence (§8 of spec).

---

## 3. Placement

Build as a self-contained area inside `RetroCore.Desktop` (a future extract into a
`RetroCore.Desktop.Debugger` package is possible but not required now):

```
UI.RetroCore/
├─ Debugger/
│  ├─ DebuggerWindowNew.axaml(.cs)        # top-level Window: chrome rows + <DockControl>
│  ├─ DebuggerDockFactory.cs              # the 4 preset RootDocks
│  ├─ Services/{DapSession,LayoutService,ThemeService}.cs
│  ├─ ViewModels/                         # one Tool/Document VM per panel (§6 IDs)
│  ├─ Views/                              # one View per VM (resolved by the app ViewLocator)
│  └─ Themes/{DebugSemanticBrushes,AmberTheme}.axaml
```

Reuse the app's existing `ViewLocator` (it already maps `…ViewModels.Foo`→`…Views.Foo` and matches on
`ObservableObject`, covering Dock tool VMs). Keep panel **`Id`s stable** (§6 table) — the serializer
keys layouts on them.

---

## 4. Key decisions (recommend now, lock at the noted phase)

1. **Backend transport — `DapSession` real data source.** Spec build order says **mock first**, real
   backend last, so this does NOT block the shell. When we wire real (Phase 9), two options:
   - **(A) TCP DAP client (recommended):** `DapSession` wraps the existing `DapClient`, connecting to
     RetroCore's in-process `DapDebugSession` TCP server on localhost. Matches the spec's wire-centric
     model 1:1 (the whole `AVALONIA_PORT_SPEC.md` §3 becomes the API), reuses `DapClient`, decouples the
     debugger, and lets it later run standalone/against external nd100x. Loopback latency is negligible.
   - **(B) In-process:** `DapSession` reads `DapDebugSession`/engine objects directly under
     `engine.Invoke()` (like today's `DebuggerWindow`). No serialization, but bypasses the documented
     DAP contract and needs custom per-panel mapping.
   - **Gap risk either way:** RetroCore's server may not implement every custom request the panels want
     (`symbolList`, `setCpuTracing`/`getCpuTraceRing`, `consoleEnable`/`consoleWrite`, the `reg:` data-bp
     grammar, ND-100 PIL memory encoding). Those panels **degrade/defer** until the backend provides the
     data — a Phase-9 line item, not a Phase-0 blocker. **DECISION at Phase 9.**
2. **Themes.** App is Dark-only today. Build **Dark-first**, every color via semantic
   `{DynamicResource Debug.*}` brushes (spec §7) so Light/Amber drop in later. **Defer Light/Amber to Phase 5.**
3. **Multi-CPU.** The spec/images are ND-100-flavoured; RetroCore is multi-CPU. Panels must be
   **CPU-generic** (registers from `RegistersBase.GetRegisterInfo()` metadata, not hardcoded P/A/D/T).
   ND-100-only features (PIL memory spaces, terminal IOX addresses, register-watch bit grammar) are
   **gated/gracefully degraded** for other CPUs.
4. **Keep the old window until parity.** Don't delete `DebuggerWindow.cs` until the new window covers
   registers/disasm/memory/breakpoints/step; then swap `OpenDebugger()` and remove the old.

---

## 5. Phased plan — STATUS (updated)

Done: P0 ✅ · P1 ✅ (mock, now superseded by live) · P2 ✅ · P3 ✅ · P5 ✅ themes ·
P6 ✅ presets · P7 ✅ floating · P11 ✅ cutover (legacy deleted) · keyboard shortcuts ✅ ·
P8-lite ✅ (last preset+theme persisted) · P9 in-process live backend ✅ (interim).

Remaining to "done":
- **P4 rest** — Symbols, Threads, Modules, Location, Watch, Terminal, real Source panels (Disassembly/Memory/CPU-Trace/Debug-Status already real). ◀ DOING NOW
- **P8 full** — named-layout Dock-JSON serialization (Layouts flyout). Needs panel VMs reconstructable by the dockable locator (they require DapSession) — VM refactor.
- **P9 TCP** — swap the interim in-process backend for the real TCP DAP wire (§3 + deferred-refresh).
- **P10 dialogs** — Register-Watch visual builder + Connect/Launch.

Original phase list (for reference):

- [ ] **P0 — Packages + skeleton.** Add `Dock.Serializer.SystemTextJson`. New top-level
      `DebuggerWindowNew` with the four chrome rows (title/menu/toolbar/status) and an empty
      `<DockControl>`. Wire `MainWindow.OpenDebugger()` behind a feature flag to open it alongside the
      old one (so both exist during the build).
- [ ] **P1 — `DapSession` mock.** Observable state machine
      (`Disconnected/Connected/Initialized/Running/Stopped/Terminated`) + the gating booleans
      (`CanRun`/`IsRunning`/`IsStopped`/`SupportsStepBack`/`SupportsDataBreakpoints`) + mock data
      (registers, disasm, stack, scopes as in image 01) so the UI builds before the wire layer. Hook
      `StateChanged` → `CanExecuteChanged`.
- [ ] **P2 — `DebuggerDockFactory` default preset (image 01) + chrome commands.** RootDock tree from
      spec §4.1 (center DocumentDock = Source tabs; right column Variables/Stack groups; bottom strip
      Console/DAP log). Toolbar/menu `[RelayCommand]`s (Continue/Break/Step*/…), gated by §10.
      **Reuse the RootDock pinned-dockables init** from the main `DockFactory`.
- [ ] **P3 — Core panels (bound to mock).** Source (gutter BPs + current-line `Debug.CurrentLineBrush`),
      Variables (scopes tree, changed-value orange `*`), Stack (frame select), Breakpoints (Source/Instr
      tabs), Console (REPL+log), DAP Protocol Log. Match colors via semantic brushes.
- [ ] **P4 — Remaining panels.** Disassembly, Memory (inline) + Memory.Full (spaces/PIL), Symbols,
      Threads, Modules, Location, Watch, Debug Status, CPU Trace, Terminal I/O. (Several are ND-100
      gated — §4.3.)
- [ ] **P5 — Theming.** `DebugSemanticBrushes.axaml` (per-variant), `AmberTheme`, `ThemeService` live
      switch (Dark/Light/Amber), token map per spec §7.2 / image 09.
- [ ] **P6 — The other three presets** (images 02–04) + toolbar segmented Layout switch (rebuild preset
      RootDock on switch).
- [ ] **P7 — Floating windows.** `CanFloat=true` per tool; per-panel ⤢ pop-out/dock-back
      (`Factory.FloatDockable`/re-dock). Float + re-dock now works (pinned-dockables fix landed).
- [ ] **P8 — Layout persistence.** `LayoutService` (named layouts as JSON under app-data) + **Layouts ▾**
      flyout (image 08) + `Dock.Serializer.SystemTextJson` round-trip (incl. floating-window bounds,
      clamp off-screen). Restore last layout + theme on relaunch.
- [ ] **P9 — Real backend.** Replace the mock per `AVALONIA_PORT_SPEC.md` §3: transport, the request
      set §3.1–3.13, events §3.15, and the **deferred refresh cascade** §3.14. Lock decision A vs B (§4).
      Fill / defer the custom-request gap.
- [ ] **P10 — Dialogs + polish.** Register-Watch visual builder (modal, spec §2.4 / `AVALONIA_PORT_SPEC`
      §2.4 grammar), Connect/Launch dialogs, keyboard shortcuts (F5/F6/F9/F10/F11/Shift+F11, suppressed
      in text fields), gating polish + Step-Back tooltip.
- [ ] **P11 — Cutover.** Switch `MainWindow.OpenDebugger()` to the new window; delete `DebuggerWindow.cs`;
      remove the feature flag.

---

## 6. Panel inventory (stable IDs — keep constant; serializer keys on them)

`Source` (Document) · `Disassembly` · `Memory` · `Symbols` · `Location` · `Modules` (Document tabs) ·
`Variables` · `Watch` · `DebugStatus` · `Stack` · `Threads` · `Breakpoints` · `Console` · `DapLog` ·
`Memory.Full` · `CpuTrace` · `Terminal`. Behaviour per `AVALONIA_PORT_SPEC.md` §2; host type + match
image per UI-spec §6. `CpuTrace`/`Terminal` exist in the factory but only shown in presets B/C/D
(View menu otherwise).

---

## 7. Acceptance = UI-spec §12

Default matches image 01; all 4 presets reachable + match images 01–04 incl. running(blue)/exception(red)
status states; Dark/Light/Amber switch live with no hard-coded colors; any tool floats to its own window
+ second monitor + docks back; named layouts save/apply/delete + round-trip (incl. floats); last
layout+theme restored; all gating (§10) enforced; every panel conforms to `AVALONIA_PORT_SPEC.md` §2/§3.

---

## 8. Risks / open items

1. **Backend custom-request gap** (symbolList / CPU-trace / console / `reg:` grammar / PIL memory) —
   may require additions to `DapDebugSession` (server) or the panels degrade. Assess at P9.
2. **ND-100 specificity vs multi-CPU** — keep panels generic; gate ND-100-only features.
3. **Scale** — ~17 panels, 4 presets, 3 themes, persistence, floating, 3 dialogs. This is the largest
   single feature in the UI; the phasing above is the risk control. P0–P3 is a usable debugger; P4+ is
   incremental.
4. **Transport decision (A vs B)** is the one architectural fork — recommended A (TCP DAP client), locked
   at P9.

---

## 9. Decisions needed from you before P0

1. **Placement:** inside `UI.RetroCore/Debugger/` (recommended) vs a new `…RetroCore.Debugger` package?
2. **Backend (can defer to P9):** TCP DAP client (A, recommended) vs in-process (B)?
3. **Scope cut for a first usable drop:** is **P0–P3** (default layout + core panels on mock, then wire
   real backend for those panels) an acceptable first milestone, with P4+ following — or do you want a
   different first slice?
