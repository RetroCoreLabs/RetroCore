# TODO — Extend the RetroCore Avalonia UI (legacy feature parity + pluggable model)

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop\todo-extend-avalonui.md`

This document inventories the functionality that exists in the **legacy** Avalonia app
(`E:\Dev\Repos\Ronny\RetroCore\Emulated.UI.Avalon\`, ~43 windows) and is **not yet implemented**
in the **new** NuGet-ecosystem app (`src\Apps\RetroCore.Desktop\`), and lays out how each
feature maps onto the new architecture: **full MVVM** (CommunityToolkit.Mvvm) + **Dock.Model.Mvvm**
dockable panels + **capability/config gating**.

> **How to read this.** Sections marked **[VERIFIED]** were read directly out of the legacy/new
> source. Sections marked **[ASSUMPTION]** or **[UNVERIFIED]** are my inference and must be checked
> before building. Backend APIs cited as `EmulationService.WithCpuAccess`, `cpu.CpuRegisters`,
> `IDebugChip`, `CodeAnalyzer`, etc. are **legacy** types; the "New-model mapping" line gives the
> NuGet equivalent (or flags that one does not exist yet).

---

## Table of contents

1. [Direction and architecture](#1-direction-and-architecture)
2. [The pluggable model](#2-the-pluggable-model)
   - 2.1 [Capability-gated features (machine supports it)](#21-capability-gated-features)
   - 2.2 [Config-enabled features (turned on in settings)](#22-config-enabled-features)
   - 2.3 [Seams that exist today vs. what must be built](#23-seams-today-vs-to-build)
3. [Conversion pattern: legacy window → dockable VM+View](#3-conversion-pattern)
4. [Feature gap inventory](#4-feature-gap-inventory)
   - 4.1 [Debugging and breakpoints](#41-debugging-and-breakpoints)
   - 4.2 [Memory and MMU / paging](#42-memory-and-mmu--paging)
   - 4.3 [Static code analysis and tracing](#43-static-code-analysis-and-tracing)
   - 4.4 [Devices, connections, chips, ROM, scripts](#44-devices-connections-chips-rom-scripts)
   - 4.5 [Audio, scope, display, about, shell](#45-audio-scope-display-about-shell)
5. [Capability-interface → feature gating matrix](#5-capability-gating-matrix)
6. [Config schema proposal](#6-config-schema-proposal)
7. [Phased roadmap (checklist)](#7-phased-roadmap)
8. [Open questions / unknowns](#8-open-questions)
9. [Reference file paths](#9-reference-file-paths)

---

## 1. Direction and architecture

RetroCore is committing to **full MVVM** across the Avalonia front end, converting controls and
windows to view-model + view pairs over time. The MVVM **foundation/template landed** (see memory
`project_retrocore_mvvm_dock_foundation`): `ViewModelBase`, `ViewLocator`, `MainWindowViewModel`,
`IShellInteraction`, `DisplayPanel`/`ConsolePanel` dockables, `DockFactory`.

Every legacy feature in this document becomes either:
- a **dockable panel** (`FooViewModel : Tool`/`Document` + `FooView`), or
- a **dialog/tool window** opened from a bound `[RelayCommand]`.

**Architectural boundary (unchanged rule):** MVVM applies to the panel / layout / command / gating
layer. Performance-sensitive rendering controls (display, framebuffer surfaces, LED bars, VU meters,
**and the analysis graph canvases below**) keep their imperative code-behind render internals; the
VM wraps them, it does not bind their hot path.

---

## 2. The pluggable model

Two independent gating axes. Both are first-class requirements.

### 2.1 Capability-gated features

A feature appears **only when the attached machine supports it** — e.g. the MMU / page-table / SINTRAN
windows appear only for machines with an MMU; the chip inspector only when chips exist; cartridge only
for cartridge machines.

**Existing seams (VERIFIED in the NuGet stack):**
- `IMachineAttachmentInfo` (in `Cli.Abstractions`) — published on attach. UI queries:
  - `GetChip<IMmuInspectable>() != null` → show MMU inspector.
  - `GetChips<IDisplayChip>().Count` → multi-display windows.
  - `SoundMixer != null` → audio mixer.
  - `GetChip<ICartridgeMachine>()`, `GetChip<IStorageMountable>()`, `GetChip<IVirtualKeyboardMachine>()`, `GetChip<ICallStackTracker>()` → respective panels.
- `CapabilityTokens` (`Cli.Hosts/src/Bootstrap`) — publishes `chip:TYPE`, `cpu:TYPE`, `family:NAME`
  string tokens into `ICommandContext.State` on every attach.
- `CommandRegistry.OnActiveCommandsChanged` event fires on attach/detach; `[CommandModule]` gating via
  `RequireContextType` / `RequireCapabilities` already filters command modules by machine — proven by
  `SoundCommandModule` (gated on `chip:ISoundChip`) and `MmuCommandModule`.

**MVVM realization:** `MainWindowViewModel` gets observable capability flags (`HasMmu`, `HasSound`,
`HasCartridge`, `SupportsCallStack`, …) set on attach from `IMachineAttachmentInfo`; menu items /
dock panels bind `IsVisible` / `IsEnabled` to them, and `[RelayCommand(CanExecute=…)]` gates the
commands. This is the **same pattern already wired for `IsMachineAttached`** in `MainWindowViewModel`
this session — the DAP capability flags (`SupportsStepBack`, `SupportsDataBreakpoints`) and these
machine-capability flags are the same shape.

### 2.2 Config-enabled features

A feature is **turned on in settings**, and turning it on **adds menus / panels** — the user's named
example: "enable static code analysis" → the whole Analysis menu + its windows appear.

**[VERIFIED]** Legacy gates almost nothing by config — only the Cartridge menu is capability-gated
(`IsVisible="{Binding SupportsCartridges}"`); everything else is always-on with checks pushed into
handlers. So the config-enable model is **new design**, built on:
- `RetroCoreConfigService` + `GlobalConfig` (`Hosting/Config`) — layered global + per-machine JSON,
  with `[JsonExtensionData] Extra` for forward-compatible flags.
- Proposed: a typed `FeaturesConfig` section (see §6) read at startup; `MainWindowViewModel` exposes
  `IsStaticAnalysisEnabled` etc. as observable flags; menus bind `IsVisible` to them, and the heavy
  services/command-modules are only registered when the flag is on.

### 2.3 Seams today vs. to build

| Seam | Status |
|---|---|
| Capability discovery (`IMachineAttachmentInfo`, `CapabilityTokens`) | **EXISTS** |
| Command-module gating (`RequireContextType`/`RequireCapabilities`) | **EXISTS** |
| `OnActiveCommandsChanged` event on attach/detach | **EXISTS** |
| Config load/save + per-machine layering + `[JsonExtensionData]` | **EXISTS** |
| MVVM substrate + dockable factory + `IShellInteraction` | **EXISTS (this session)** |
| `[CommandMenu]` attribute to auto-populate menus from active commands | **TO BUILD** (here, in `UI.RetroCore`) |
| `FeaturesConfig` section + `IsXxxEnabled` flags | **TO BUILD** |
| Capability flags on `MainWindowViewModel` (`HasMmu`, …) | **TO BUILD** (trivial; mirrors `IsMachineAttached`) |
| Backend analysis engine in NuGet (`CodeAnalyzer`, graph layout, exec stream) | **UNVERIFIED — likely TO PORT** (legacy lives in `Emulated.HW`/UI project) |

---

## 3. Conversion pattern

Each legacy window converts with the same recipe (the template the foundation established):

1. `FooViewModel : ViewModelBase` (dialog) or `: Tool` / `: Document` (dockable) in `ViewModels/`.
2. `FooView.axaml` in `Views/` (`ViewLocator` wires it by name).
3. Data the window reads → observable properties; buttons → `[RelayCommand]`.
4. Heavy/graph rendering (CFG canvas, memory heatmap, waveform) stays a **code-behind control** the
   VM wraps — do not bind the render loop.
5. Visibility gated by a capability flag (§2.1) and/or a config flag (§2.2).
6. While not yet converted, it stays a code-behind `Window` opened via an `IShellInteraction` method.

---

## 4. Feature gap inventory

Legend: **GAP** = not in new app · **PARTIAL** = partially covered · **COVERED** = already in new app.
"Legacy API" = what the legacy window calls; "New mapping" = NuGet equivalent (or gap).

### 4.1 Debugging and breakpoints

The new app already has a `DebuggerWindow` (registers + disassembly + memory hex + breakpoint table +
run/pause/step/over/out) and a DAP TCP toggle. Gaps are the surrounding panels.

| Window | Status | Purpose / UI | Legacy API → New mapping | Gating |
|---|---|---|---|---|
| DebuggerWindow | **COVERED** | registers/disasm/bp/step | `EmulationService.WithCpuAccess`, `IDapDebugger`, `BreakpointManager` → **new:** `DapDebugSession`, `EmulationEngine.Invoke`, register layout via `[Register]` attrs | needs CPU |
| CallStackWindow | **GAP** | DataGrid of frames (func, call-site, target, return, SP); jump-to / set-PC; auto-refresh | `cpu.CallStackTracker.CallStack` → **new:** `ICallStackTracker` (DapDebugSession implements it; `GetFrames()`/`GetStepOutTarget()`) | `GetChip<ICallStackTracker>()` |
| RegisterHistoryWindow | **GAP** | timeline of register changes (step/cycles/PC/old/new/instr) + CSV export + stats | reflection on `cpu.CpuRegisters` → **new:** register layout reflection + per-step hook (engine instruction callback) **[UNVERIFIED hook exists]** | needs CPU |
| WatchWindow | **GAP** | user expressions (registers/mem/symbols), live eval + edit | `systemBus.ReadMemory`, register reflection → **new:** `EmulationEngine.Invoke` + bus read; symbol provider | needs CPU |
| ImmediateWindow | **GAP** | CLI command console | `CommandParser.ParseCommand` → **new:** already have the embedded `ConsoleControl` + shared dispatcher — **this is largely redundant** with the console dockable | low priority |
| BreakpointWindow | **PARTIAL** | full BP list, hit counts, type filter, enable-all | `BreakpointService` → **new:** `DapBreakpointTable` on `DapDebugSession` | needs CPU |
| ConditionalBreakpointDialog | **GAP** | condition expr + hit-count + logpoint | `AdvancedBreakpoint` → **new:** DAP conditional/hit/log breakpoint fields | needs CPU |
| RegisterBreakpointDialog | **GAP** | read/write/access breakpoint on a register | `BreakpointType.Register*` → **new:** watchpoint manager (`IWatchpointManager` on DapDebugSession) | needs CPU + reg-bp support |
| RegisterEditDialog / RegisterBitEditDialog | **COVERED** | edit value / bit fields | uses chip register metadata → **new:** `[ChipRegisterMap]`/`[ChipRegisterBits]` | — |
| DapHistoryWindow | **GAP** | DAP message log (req/resp/event, timing, JSON), filter, export | `DapClient.GetHistory()` → **new:** DAP server activity log | needs DAP |
| DapMonitorWindow | **GAP** | DAP server start/stop, port, live activity, stats | `DapTcpServer` → **new:** `DapDebugSession.StartTcp/StopTcp` + activity | needs DAP |

> **Note (`feedback_defer_debugger_window`):** do NOT grow the debugger window piecemeal — the user
> will supply a complete all-DAP-features spec. The CallStack / Watch / RegisterHistory / DAP-monitor
> panels above belong to that spec; list them, don't start them until the spec lands.

### 4.2 Memory and MMU / paging

The **capability-gated exemplar**. Legacy uses hard `cpu is CpuND500`/`CpuND100` type checks with
early returns (the window opens then says "No ND-500 machine running") — the new model should gate
these so they only appear for machines that expose the capability.

| Window | Status | Purpose / UI | Legacy API → New mapping | Gating |
|---|---|---|---|---|
| MemoryWindow | **PARTIAL** | hex view, CPU-aware format/width, search, adjustable cols | `systemBus.ReadMemory`, `CpuDescriptionAttribute` → **new:** bus read via engine; CPU metadata | needs CPU |
| SimpleMemoryView | **COVERED** | embedded hex UserControl (in debugger) | — | — |
| MemoryActivityWindow → **Bus Activity** | **COVERED** (2026-10-31) | `BusActivityWindow.cs` + `Controls\BusActivityHeatmapControl.cs`, View → Bus Activity…: picker over every bus in `MachineBase.DebugBuses` (memory, IEC, SCSI, ATA, Econet), heat map coloured by dominant access kind and faded by recency, per-kind filters, hover with counts, recent-events list, pause/clear. **All logic is shared, none in the UI:** `BusActivityMap` / `BusActivityRing` / `IBusActivitySource` in `Emulation.Abstractions.Diagnostics`, one `*BusActivitySource` per bus package, `Emulation.Hosting.BusActivitySources` maps registry entries to sources. The memory source borrows the bus's `MemoryStreamer` slot and gives it back. | one or more buses registered |
| MemoryMapWindow | **COVERED** (2026-10-31) | `MemoryMapWindow.cs`, View → Memory Map…: Memory tab (RAM/ROM/overlay/device regions sorted, mirrored and disabled state, memory space), I/O ports (8- and 16-bit), Scheduled chips, Banking (overlays with live state + bank/page controller chips). Reads `ISystemBus.GetMemoryRegions()` — the real bus API added for this (`MemoryRegionInfo` in Abstractions, implemented by `SystemBus` with index-parallel name arrays so the hot-path struct stays reference-free). No reflection. | machine attached |
| MemorySearchWindow | **GAP** | hex/text search+replace across a range, context preview | bus read/write loop → **new:** could be a `mem.search` command + a panel | always |
| MMUViewerWindow (ND-500) | **GAP for the ND-500 specifics; the generic part is COVERED by `MmuInspectorWindow` (2026-10-31)** | capability table, PST, domain-call trace, address translate, PCB | `cpu is CpuND500` hard cast → **new:** `IMmuInspectable` (GetMmuStatus/GetMmuMappings/TryTranslateForDebug) for the generic view; ND-500-specific PCB/PST as an ND-500-only extension panel | `GetChip<IMmuInspectable>()`; ND-500 sub-panels gated on `cpu:CpuND500` |
| PageTablesWindow (ND-100) | **GAP** | 64 PIT entries, protection bits, ring, phys page | `cpu is CpuND100` hard cast → **new:** `IMmuInspectable.GetMmuMappings()` generically; ND-100 page-table decode as ND-100 extension | `cpu:CpuND100` |
| SegmentTableWindow (SINTRAN) | **GAP** | SINTRAN segment table via DPIT globals (SEGTB/SEGST) | `cpu is CpuND100` + hardcoded symbol addrs → **new:** ND-100-specific extension; gate on CPU **and** "SINTRAN globals readable" | `cpu:CpuND100` + runtime probe |

**Design:** ship a generic **MMU Inspector** dockable gated on `GetChip<IMmuInspectable>()` (renders
`GetMmuStatus()` + `GetMmuMappings()` + a translate box). Add machine-specific deep-dive panels
(ND-500 PCB browser, ND-100 page tables, SINTRAN segments) gated on the exact CPU token. **[UNVERIFIED]**
whether ND-100/ND-500 already implement `IMmuInspectable` in NuGet — check before building.

### 4.3 Static code analysis and tracing

The **config-enabled exemplar** and the **largest gap** — none of this exists in the new app. The
user's named example: a config flag turns on the whole **Analysis** menu.

| Window | Status | Purpose / UI | Backend | Render |
|---|---|---|---|---|
| CodeAnalysisWindow | **GAP** | configure static/hybrid analysis over an address range; "Use PC", symbol import | `CodeAnalysisService` → `Emulated.HW.Common.CPU.CodeAnalyzer` (reachability, basic blocks, CFG, xrefs, string detection; works for all CPUs via instruction metadata) | dialog |
| AnalysisResultsWindow | **GAP** | 5-tab results (summary/instructions/symbols/blocks/xrefs) + markdown export | `AnalysisResult` model | grids |
| CFGWindow + CFGInspectorPanel + CFGGraphCanvas | **GAP** | control-flow graph: node/edge canvas (Sugiyama layout), block inspector | `GraphViewModel.FromAnalysis` + `GraphLayoutService` | **code-behind Canvas** (keep imperative) |
| CallGraphWindow | **GAP** | live runtime call/jump graph, pan/zoom, 3 layout algos, JSON/DOT export, breakpoint integration | `ExecutionStreamService` + `MemoryStreamUIService` | **code-behind Canvas** |
| TraceLoggerWindow | **GAP** | per-instruction trace (cycles/PC/instr/regs), filters, export | instruction trace hook | grid (ring-buffered) |
| PerformanceProfilerWindow | **GAP** | sampling profiler: hotspots, instruction freq, function stats, cycle breakdown | sampling hook + cycle counter | grids + bars |
| LoadFromFileWindow | **GAP** | multi-format loader (BPUN/PROG/DOM/SEG/Binary), format metadata, auto-analyze | ND file loaders (`BPUN`/`PROG`/`DOMLoaders`) + `MachineMediaDirectory` | dialog |

**Backend reality [UNVERIFIED / likely TO PORT]:** `CodeAnalyzer`, `GraphLayoutService`,
`ExecutionStreamService`, `MemoryStreamUIService`, `MarkdownReportGenerator`, and the ND file loaders
live in the **legacy** `Emulated.HW` / `Emulated.UI.Avalon` projects. None of this is in the NuGet
ecosystem yet. Porting the **analysis engine** is the prerequisite and the bulk of the work — confirm
before estimating. The graph canvases stay imperative code-behind controls (no MVVM render binding).

**Config gating:** a `features.staticAnalysis` flag adds the Analysis menu + registers the analysis
services/command-modules. Sub-features that are heavy/continuous (call-graph recording, trace logger,
profiler) get their own sub-flags or stay opt-in per the user's "enable X adds menus" model.

### 4.4 Devices, connections, chips, ROM, scripts

The new app has storage / cartridge / ROM-config / gallery windows. Gaps:

| Window | Status | Purpose | Legacy API → New mapping | Gating |
|---|---|---|---|---|
| DeviceManagerWindow | **PARTIAL** (storage mount and SCSI drive models covered by the Storage window, 2026-10-31) | multi-tab: storage mount, CPU reconfig, SCSI device create, NDBus hardware devices | `StorageManager`, `machine.GetCpuConfig*`, `ISCSIHostAdapter`, `ND100Machine.GetHardwareDevices` → **new:** `IStorageMountable` (have it); CPU-reconfig + SCSI + NDBus are machine-specific | per-tab capability gating |
| ConnectionManagerWindow | **GAP** | serial/TCP terminal connections, TCP servers, live byte trace | `machine.ConnectionManager` → **new:** UNVERIFIED equivalent (Transports.Tcp/Modem exist; see `project_device_activity_led_and_serial`) | has-connections |
| ChipInspectorWindow | **COVERED** (2026-10-31) | `ChipInspectorWindow.cs`, View → Chip Inspector…. Chip list from the bus walk, registers with live peeked values, change highlighting, bit decode, bit editor (`ChipRegisterEditWindow.cs`), display-chip section, text/CSV export. Backend is the shared `ChipRegisterInspection` + `ChipDiscovery` in `Emulation.Abstractions`, which the Cli `chip.*` module now uses too | machine attached |
| CartridgeInfoWindow | **COVERED** (2026-10-31) | Folded into `CartridgeWindow.cs` (Cartridge button): inserted cartridge with its details, Eject, insert from file or built-in, and the slot facts. Backend is the shared `CartridgeInspection.Describe` in `Emulation.Machines.Base`; a card adds facts through `IDescribedExpansionCard`, a machine through `CartridgeInfo.Details`. BBC Micro decodes the sideways ROM header, C64 reports hardware type, banks and the EXROM/GAME mode, DragonDOS its ROM and controller. Layout pieces shared with the other windows live in `Controls/UiParts.cs` and `Controls/FilePickerFilters.cs` | `ICartridgeMachine` |
| ROMSelectionWindow | **PARTIAL** | pick ROM variants (regions, MD5) — already MVVM in legacy | new app has `RomConfigWindow` | multi-variant present |
| AddDeviceDialog | **GAP** | NDBus device factory (ND-100 only, 15 device types, proxy mode) | `ND100Machine.CreateAndRegisterDevice` | `cpu:CpuND100` |
| ScriptEditorWindow | **GAP** | edit/save startup `default.ini`, templates, command reference | `machine.Directories.GetStartupScriptPath` + file IO → **new:** script host + paths | always |
| ScriptMenuDialog | **GAP** | interactive MENUSTART/MENUCHOICE during script run | `Emulated.Debugger.Menu` → **new:** script engine menu hook | when script triggers |

### 4.5 Audio, scope, display, about, shell

| Window | Status | Purpose | Mapping | Gating |
|---|---|---|---|---|
| SoundMixerWindow | **COVERED** | master + per-chip volume/pan/mute + stats | new `AudioWindow` | `SoundMixer != null` |
| WaveformWindow / Oscilloscope | **COVERED** (2026-10-31, Ronny: "add the oscilloscope to the existing volume control window") | one trace per chip card in `AudioWindow`, refreshed with the statistics. Model is the shared `WaveformScope` in `Chips.Base` (live ring peek via the new `SoundMixer.PeekRecentSamples`, rising-edge trigger, fixed point count, peak / RMS / silence); the UI has only `Controls\WaveformControl.cs`, which draws the points. | `SoundMixer != null` |
| DisplayInsightWindow | **DROPPED** (Ronny, 2026-10-31) | not being ported | — | — |
| AboutWindow | **COVERED** | version/credits (resolved assembly version + runtime + copyright) | the About section of the Settings tab (`AboutFacts.cs`); Help → About opens it. The separate window was removed 2026-12-03 (Ronny) | always |
| MainWindow (RetroFrame frame: side panel machine list, bottom row, Settings tab) + menus + fullscreen | **COVERED (this session, MVVM)** | bound chrome + dock + bottom row | — | — |
| Power Off / Power On | **COVERED** | the machine stays selected, switched off (rebuilt, not run); its settings window works while off; Power On runs it with the settings it has then. Not the same as "no machine", which is the state at launch only (Ronny, 2026-11-18) | shared `machine.poweroff` / `machine.poweron` commands (retrocore-cli has the same); menu + ⏻ toolbar | `IsMachineAttached`, `IsPoweredOff` |

**[VERIFIED] Legacy menu-gating evidence (the seed for the pluggable model):** the ONLY
capability-gated menu in legacy is Cartridge (`IsVisible="{Binding SupportsCartridges}"` in
`MainWindow.axaml`, backed by `SupportsCartridges` in `MainWindowViewModel`, double-gated by command
`CanExecute`). The MMU/PageTables/SegmentTable items are **always visible but silently no-op** for
non-matching CPUs (`ShowMMUViewer()` checks `cpu is CpuND500` and returns) — a UX bug the new
capability-gated model fixes by hiding/disabling them. There is **no config-file gating** anywhere in
legacy. Windows are opened fresh each time with **no single-instance tracking** (the new app already
improved this — e.g. single-instance debugger/audio).

---

## 5. Capability-gating matrix

| Feature panel | Gate (capability) | Source |
|---|---|---|
| MMU inspector | `GetChip<IMmuInspectable>() != null` | `IMachineAttachmentInfo` |
| ND-500 PCB/PST/domain | `cpu:CpuND500` | `CapabilityTokens` |
| ND-100 page tables | `cpu:CpuND100` | `CapabilityTokens` |
| SINTRAN segments | `cpu:CpuND100` + runtime globals probe | token + probe |
| Call stack panel / Step-Out | `GetChip<ICallStackTracker>()` | `IMachineAttachmentInfo` |
| Audio mixer / waveform | `SoundMixer != null` / `GetChips<ISoundChip>()` | `IMachineAttachmentInfo` |
| Chip inspector | `AllChips` non-empty | `IMachineAttachmentInfo` |
| Cartridge panel | `GetChip<ICartridgeMachine>()` | `IMachineAttachmentInfo` |
| Storage panel | `GetChip<IStorageMountable>()` | `IMachineAttachmentInfo` |
| Virtual keyboard | `GetChip<IVirtualKeyboardMachine>()` | `IMachineAttachmentInfo` |
| Multi-display windows | `GetChips<IDisplayChip>().Count > 1` | `IMachineAttachmentInfo` |
| NDBus add-device | `cpu:CpuND100` (NDBus machine) | `CapabilityTokens` |

Realized as observable flags on `MainWindowViewModel`, set on attach (same pattern as
`IsMachineAttached` already wired this session), bound to `IsVisible`/`IsEnabled` + `[RelayCommand]
CanExecute`.

---

## 6. Config schema proposal

Add a typed `FeaturesConfig` to `GlobalConfig` (`Hosting/Config/ConfigSections.cs`), read at startup;
unknown keys still round-trip via `[JsonExtensionData]`.

```jsonc
// ROOT/config.json (global)
{
  "features": {
    "staticAnalysis": false,   // adds the Analysis menu + CFG/results/load-from-file
    "callGraph": false,        // live runtime call graph (heavy)
    "traceLogger": false,      // per-instruction trace (memory-hungry)
    "profiler": false,         // sampling profiler
    "displayInsight": false    // video-wiring debug panel
  }
}
```

`MainWindowViewModel` exposes `IsStaticAnalysisEnabled` etc. (observable, from
`RetroCoreConfigService.Global`); menus bind `IsVisible` to them; the heavy services / command modules
are **only registered when the flag is on**. Capability gating (§5) and config gating compose: a
config-enabled menu still hides items the current machine cannot support.

---

## 7. Phased roadmap

Ordered by value/effort; honors `feedback_defer_debugger_window` (debugger panels wait for the spec)
and `feedback_only_fix_new_nuget` (no legacy cleanup sweeps).

- [ ] **P0 — pluggable plumbing (small, unblocks everything).**
  - [x] Add capability flags to `MainWindowViewModel` set on attach. **DONE** for `HasStorage` /
    `HasCartridge` / `HasVirtualKeyboard` / `HasAudio` / `HasRoms` — sourced by **direct casting of
    `CurrentMachine`** (and `RomReport.Count > 0` for `HasRoms`) (NOT `IMachineAttachmentInfo`: that type lives in `Cli.Abstractions` and the UI
    must not take that dependency; direct `is`-casts are already idiomatic in `MainWindow`). Computed
    in `MainWindow.RefreshMachineCapabilities()` at every boot / switch / power-off; gates the
    cartridge / keyboard / audio / storage menu items + toolbar buttons via `IsVisible` + command
    `CanExecute`. **Gotcha locked in:** `HasStorage` uses `GetStorageSlots().Count > 0`, not
    `is IStorageMountable`, because `MachineBase` itself implements that interface (always true).
    `HasMmu` / `SupportsCallStack` deferred to the **P4 debugger cluster** (they gate debugger panels,
    which are blocked on the DAP spec).
  - [ ] Add `FeaturesConfig` section + `IsXxxEnabled` flags from `RetroCoreConfigService`.
  - [ ] Decide & build the `[CommandMenu]` attribute (auto-populate menus from active command modules) — lives here in `UI.RetroCore` (the never-built `Cli.Hosts.Avalonia` package that once held this TODO was removed; the Avalonia host is this project).
- [ ] **P1 — capability-gated MMU cluster (the capability exemplar).**
  - [x] **VERIFIED 2026-06-25:** `IMmuInspectable` IS implemented — by the **CoCo3 GIME chip**
    (`Machines.Coco/src/Gime/Gime.cs : Gime : ChipBase, IMmuInspectable`), with a working CLI consumer
    (`Cli.BuiltInCommands/.../MmuCommandModule.cs`) and reference tests (`Coco/tests/GimeMmuReferenceTests.cs`).
    The surface is clean + machine-agnostic: `MmuName`, `MmuEnabled`, `GetMmuStatus()`,
    `GetMmuMappings()`, `TryTranslateForDebug()` (all zero-alloc `readonly struct` payloads).
    **ND-100 / ND-500 machine packages EXIST but do NOT implement it yet** — so CoCo3 is the live
    exemplar; ND wiring is a separate CPU/chip task, NOT a prerequisite for the inspector.
  - [ ] **GOTCHA for the inspector + `HasMmu` gate:** the implementor is a **bus CHIP, not the
    machine/CPU** — `machine is IMmuInspectable` is **false** for CoCo3. The lookup must scan the
    machine's chips (`IMachineAttachmentInfo.GetChip<IMmuInspectable>()`), so the UI needs a
    chip-enumeration accessor on `MachineBase`/`EmulationEngine` (the UI deliberately avoids depending
    on `IMachineAttachmentInfo` — see P0). Build that accessor first, then `HasMmu`.
  - [x] Generic MMU Inspector (2026-10-31): `MmuInspectorWindow.cs`, View → MMU Inspector…, shown
    only when `HasMmu` (the shared `MmuInspection.HasAny(cpu, bus)` scan: CPU first, then bus
    chips). Status lines, mappings with changed rows highlighted, translate box. Model is the
    shared `MmuInspection` / `MmuSnapshot` in `Emulation.Abstractions\src\Cpu\`. Works today for
    the CoCo 3 GIME and RISC-V; ND machines appear the day their CPUs implement `IMmuInspectable`.
  - [ ] ND-500 PCB/PST + ND-100 page tables + SINTRAN segments as CPU-gated extension panels (needs
    `IMmuInspectable` implemented on the ND CPUs first).
- [ ] **P2 — config-gated static analysis (the config exemplar + biggest gap).**
  - [ ] **Port the analysis engine to NuGet** (`CodeAnalyzer`, graph layout, exec/memory stream). **[likely large]**
  - [ ] CodeAnalysis + Results + CFG (code-behind canvas) + LoadFromFile, behind `features.staticAnalysis`.
  - [ ] Call graph / trace logger / profiler behind their own sub-flags.
- [ ] **P3 — devices/chips.**
  - [x] **Memory panel features (2026-10-31):** search (hex/text, Prev/Next, continues from the
    last stop), go-to, rows, bytes per row, byte/word units in CPU byte order, hex/octal/decimal
    with Auto from the CPU description. In `DapSession` + `MemoryFullToolView.axaml`;
    `MemoryPanelTests` (7) green. **OPEN — needs Ronny:** `DebuggerListVirtualizationTests`
    counts every `ItemsControl` as a row list and fails on the panel's closed `ComboBox`es
    (0 realized containers). Either the test skips `ComboBox`, or the panel must not use
    dropdowns. Left red on purpose until decided.
  - [x] Memory Map window (2026-10-31) — see §4.2.
  - [x] **Serial Byte Trace window (2026-10-31)** — the legacy Connection Manager's trace tab
    (the attach/status part is the Serial Ports window). View menu, gated like Serial Ports. One
    hex-dump line per run, per-port tick boxes and live TX/RX totals, Pause/Follow/Clear/Save.
    Backend is `ConsoleByteTrace` + `ConsoleTraceFormatter` in `Emulation.Abstractions`, listening
    on the new `IConsoleOutputActivity.OnBytesEmitted` (implemented by both console classes in
    Machines.Base). `SerialTraceWindowTests` (4).
  - [x] **Script Editor (2026-10-31)** — File → Edit Startup Script… edits the machine's own
    `startup.cli` (home folder under the Machines root; `Cli.Hosts.Session.MachineStartupScript`
    says where and writes the template). The app runs that file after the saved options, ports and
    media are applied, on first boot and on every machine switch. Save / Reload / Insert template /
    Save and run / Ctrl+S. `ScriptEditorWindowTests` (4), `MachineStartupScriptTests` (3).
    The SDL host does not run `startup.cli` yet; the helper is ready for it.
  - [x] **SCSI drive models in the storage slot model (2026-10-31, Ronny: option 2).**
    `StorageDeviceType` lists drive models with a default (`StorageDriveModel`); the registry checks
    the chosen model and passes it to the typed mount handler; `MountedMediaInfo.DriveModel` and
    `IStorageMountable.DescribeUnit` report it. The Storage window has a drive model picker per
    SCSI unit that follows the device type picker, and a Details… popup for a mounted unit. The
    model is saved with the mount (`MountedImage.DriveModel`) and restored on the next launch.
    One shared `Devices.SCSI.ScsiStorageSlot` replaces the five machine copies (Sun-2, Sun-3,
    Sun-4c, Sun-4m, Sun-4m LX). CLI: `machine.mount --model`, models listed by `machine.slots`.
    ATA slots can reuse the model list with `AtaDiskConfig` later.
  - [ ] NDBus add-device (legacy Device Manager → Hardware → Add Device) waits for the ND-100
    machine package, which is deferred and not started.
- [ ] **P4 — debugger.** The new DAP debugger window already covers Breakpoints, Call Stack, Memory,
  Watch, Variables, Threads, CPU trace and the DAP log, and does more than the legacy windows did
  (Ronny, 2026-10-31). Remaining: register history, conditional / register breakpoints, DAP
  server monitor. Spec: `todo-debugger-window.md`.
- [x] Bus Activity window (2026-10-31) — see §4.2.
- [x] **P5 — oscilloscope** (2026-10-31): in the Sound Mixer window, one trace per chip. See §4.5.

**Rule for every item above (Ronny, 2026-10-31): the logic goes in reusable DLLs, never in the
UI project.** The UI owns windows, controls and brushes only. Chip inspection, memory map, memory
search and formatting, and bus activity all live in `Emulation.Abstractions` / the bus packages /
`Emulation.Hosting`, where the Cli and any other host can use them.

**Note on dependencies (2026-10-31):** §2.1/P0 said the UI must not reference `Cli.Abstractions`.
The project file already references `Cli.Abstractions`, `Cli.Core`, `Cli.BuiltInCommands` and
`Cli.Hosts`, so that constraint no longer holds. The chip inspector still reads the bus directly
through `ChipDiscovery` rather than `IMachineAttachmentInfo`, because the window must work off the
engine's current machine without going through the command stack.

---

## 8. Open questions

1. ~~**Does the NuGet engine expose a per-instruction trace/memory-access event stream?**~~
   **ANSWERED 2026-06-25 — YES, both, fully:**
    - **Per-instruction CPU trace** lives on `CpuBase` (reached via `MachineBase.Cpu` — a clean
      machine→CPU cast, NO chip scan): `EnableTraceRingBuffer(capacity)` / `DisableTraceRingBuffer()`
      allocate a circular buffer; `GetTraceRingSnapshot(maxEntries)` → `IReadOnlyList<ExecutionTrace>`
      is the read API for a TraceLogger / RegisterHistory panel; `EnableTraceFile(path)` logs to disk.
      The `Tracer` (`ICpuTracer`) + `TracingEnabled` + `TraceActive` gate drive it; `CpuTraceEvent` +
      `TraceInstruction(in evt, CpuTraceStage.Before/AfterExecution)` is the per-instruction payload.
      `CreateDisassemblyTracer()` → `GenericDisassemblyTracer` captures the registers a CPU marks
      `[Register(ShowInTrace=true)]`, so RegisterHistory data is already in each `ExecutionTrace`.
      (This is exactly what DAP `getCpuTraceRing` + the `cpu_trace_*` MCP tools consume.)
    - **Memory / IO access stream** lives on `SystemBus` (see the `bus-debug` skill): `MemoryAccessed`
      event + the high-rate ring-batched `IMemoryStreamer` + per-port `IOAccessed`.
    - **Unblocks:** TraceLogger (`EnableTraceRingBuffer` + `GetTraceRingSnapshot`), RegisterHistory
      (same ring), MemoryActivity heatmap (`IMemoryStreamer`), CallGraph (`CpuTraceEvent` +
      `ICallStackTracker`). None of these need a new engine event — the surface already exists.
2. ~~**Is `IMmuInspectable` implemented for ND-100 / ND-500 in NuGet?**~~ **ANSWERED 2026-06-25:**
   implemented by the **CoCo3 GIME chip** (not ND yet — ND-100/ND-500 packages exist but don't wire it).
   CoCo3 is the MMU-inspector exemplar; the lookup is a **chip scan**, not a machine/CPU cast. See P1.
3. **Where will the analysis engine live?** Port `CodeAnalyzer` et al. into a NuGet package
   (`RetroCore.Analysis`?) — confirm scope before P2.
4. **`[CommandMenu]` design** — auto-menu from command modules vs. hand-authored menus per panel.
5. **Connection manager** — does the NuGet console/transport stack (`Transports.Tcp`/`Transports.Modem`,
   `IMachineConsole`) already expose enough to rebuild the live trace? (see
   `project_device_activity_led_and_serial`).

---

## 9. Reference file paths

- Legacy app (analyse from here): `E:\Dev\Repos\Ronny\RetroCore\Emulated.UI.Avalon\` (Views/, ViewModels/, Services/, Models/).
- New app: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop\`.
- MVVM foundation: `ViewModels\`, `Views\`, `ViewLocator.cs`, `Docking\DockFactory.cs` (this session).
- Capability seams: `src\Hosting\RetroCore.Hosting.Machines\src\Bootstrap\{CapabilityTokens,MachineAttachmentInfo}.cs`; `Cli.Abstractions\src\Interfaces\IMachineAttachmentInfo.cs`.
- Command gating: `Cli.Abstractions\src\Attributes\CommandModuleAttribute.cs`; `Cli.Core\src\Registry\{CommandRegistry,ModuleEntry}.cs`.
- Config: `src\Apps\RetroCore.Desktop\Hosting\Config\{RetroCoreConfigService,GlobalConfig,ConfigSections}.cs`.
- Capability interfaces: `Emulation.Abstractions\src\Cpu\{IAddressTranslator,IMmuInspectable}.cs`; `Emulation.Abstractions\src\Chips\IDisplayChip.cs`; `Emulation.Machines.Base\src\I{Cartridge,Audio,Graphics,MultiDisplay,VirtualKeyboard}Machine.cs`; `Emulation.Debugger.Abstractions\src\ICallStackTracker.cs`.
- DAP: `Emulation.Debugger.Dap.Server\src\DapDebugSession.cs`.
- Related memory: `project_retrocore_mvvm_dock_foundation`, `project_retrocore_ui_host`, `feedback_defer_debugger_window`, `feedback_only_fix_new_nuget`, `nuget_cli_hosts_phase_progress`, `project_device_activity_led_and_serial`.

---

## 10. RetroTerm visual parity (requested 2026-09-01)

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Desktop\todo-extend-avalonui.md`

Reference app: `E:\Dev\Ronny\RetroTerm\src\RetroTerm.Desktop\`.

**Done and removed from this list:** the toolbar / status-bar theming, the
code-built tool windows, the debugger views and console panel, and
Settings → Terminal (presets + Custom foreground/background). A guard test
(`HardcodedChromeColourTests`) now fails on any literal colour used as paint in
AXAML, so that class of defect cannot come back silently.

### 10.1 Design-system alignment — **NOT NEEDED; the doc is stale, not our UI**

Recorded so nobody opens this again.

I raised this item assuming `E:\Dev\Ronny\RetroTerm\RETRO-FAMILY-UI-DESIGN-SYSTEM.md`
was the standard and that RetroCore had matched only its colours. **Verified 2026-09-02:
that assumption was wrong.** Our token block in `Debugger\Themes\FluentTheme.axaml` is
BYTE-IDENTICAL to RetroTerm's `Styles\FluentTheme.axaml` (diffed, no differences):

```
FluentFontFamily         Segoe UI, Inter, system-ui, sans-serif
FluentFontSize           12     FluentFontSizeSmall 10.5   FluentFontSizeLarge 13.5
FluentCornerRadius       4      FluentCornerRadiusSmall 3  FluentCornerRadiusLarge 6
FluentDropShadow         0 2 8 0 #1A000000
FluentTransitionDuration 150ms
```

The DOC specifies a different scale — 13px body, 24/18/15/13/11 headings, radii 4/6/8,
and a 4/8/12/16/24/32 spacing scale that NEITHER app implements as tokens. So the doc
disagrees with the shipping app, and RetroCore already matches the app.

**Applying the doc would make RetroCore diverge from RetroTerm**, which is the opposite
of what was asked. Do not do it unless Ronny decides to move the whole suite (RetroTerm,
RetroCommander, RetroServe) onto the doc's scale together.

Worth telling Ronny: his design-system doc is stale relative to his own apps.

### 10.2 The ColorStyle enum lies about its own colours — **OPEN, needs a decision**

`Chips.Terminal\Terminals\TerminalBase.cs:332` — `WhiteOnBlack` paints BLACK on
WHITE and `WhiteOnBlackReverse` paints white on black; `BlueOnBlack` paints
amber; `OrangeOnBlack` paints cyan. The enum's own doc comments admit the last
two.

This has already caused one live bug (the notice screen rendered as a full white
page) and is worked around in two places rather than fixed:
`Themes\TerminalColourChoice` names entries for what they actually render, and
`NoticeScreen` picks the counter-intuitive member with a comment explaining why.

Fixing it means renaming or re-pointing enum members that other code and saved
data may depend on — Ronny's call, not a change to slip in quietly.

---

## 11. Machines must work in BOTH hosts (goal set 2026-09-02)

**Goal:** Mac 128K, Mac 512K, Mac Plus, Mac SE, Mac IIci, Sun-2 and Sun-3 all
working in **retrocore-cli AND the Avalonia UI**. A machine that runs in one host
and not the other is not done.

### 11.1 Verified state through the AVALONIA HOST — 4 of 7 working

Measured by `AvaloniaHostMachineBootTests`, which drives each machine through
`RetroCoreHost` (the real Avalonia path) and requires a frame with real content.

| Machine | State |
|---|---|
| Mac Plus (`macclassic`) | **WORKS.** 58 368/175 104 lit (33.3%) in 0.9 s — the Finder desktop. Its own test `RealRom_MacPlus_BootsToFinderDesktop` passes in 9 s. Needs `SystemToolsPlus.img`, NOT the System 7 installer `default.ini` mounts. |
| Mac IIci (`macIIci`) | **WORKS.** 153 600/307 200 (50.0%) in 7.3 s — the grey desktop. Runs at only 1–7 % of real time during boot, so the SDL audio device STARVES and the startup chord becomes a buzz. Not a broken ASC; a speed problem. |
| Mac SE (`macse`) | **WORKS.** 145 920/175 104 (83.3%) in 2.1 s. |
| Sun-3 (`sun3`) | **WORKS.** 1 026 569/1 036 800 (99.0%) in 6.9 s — the PROM banner ("Selftest Completed / Sun Workstation, Model Sun-3/60M / ROM Rev 3.0.1 / Testing 24 Megabytes of Memory"). Drawn on the **bwtwo**, not ttya: its console history is empty after 20 s. |
| Mac 128K / 512K | **Blocked on a file.** No 64 KB ROM exists anywhere — repo, legacy embedded arrays, or disk. Legacy used the *Plus* ROM for these and its own port briefing records "No Finder boot" for them; reproducing legacy exactly (Plus ROM + SCSI forced on) still gave raw-RAM stripes. |
| Sun-2 (`sun2`) | **Progressing.** Was dying at instruction one (`PC=$FFFFFFFF`) because the discovery ctor probed a PROM filename the project does not ship. Fixed. FC=3 control space, IDPROM and system-enable now wired: POST reaches 213 distinct PCs instead of 71 and the diag register reads 0x00BF instead of 0x0000. Stalls at a precisely-identified spin loop — see `Machines.Sun2/TODO.md`. |

**Beware the screen-content check.** Two earlier versions of that gate were wrong in
opposite directions and each hid a real result: `lit > 0` passed four machines on a
solid WHITE screen, and a 2–98 % lit ratio then FAILED the Sun-3, whose PROM banner is
dark text on a white ground (only 1 % dark). It now requires at least 500 pixels of
EACH polarity — symmetric, and safe for machines that draw either way round.

### 11.2 The two host paths differ — that is the recurring trap

`retrocore-cli` has its **own run loop** and never uses `EmulationEngine`; its
blitter (`Sdl2FramebufferBlitter.Draw`) ignores `HasNewFrame` entirely. The
Avalonia UI goes through `EmulationEngine`. Every "works in one, not the other"
bug this session came from that split:

- the Mac IIci ROM was loaded only by a hand-written SDL attach handler
  (fixed: `IDeferredRomMachine` + `MachineSession`);
- MacClassic never published because the engine gated the buffer read on a latch
  a render-on-read chip only sets when read (fixed: `RendersOnBufferRead`).

**Rule that follows:** anything a machine needs to start belongs in the shared
layer, never in a host.

### 11.3 Open work

1. **Mac 128K/512K** — needs a real 64 KB `28BA61CE` ROM. Until then they cannot
   boot; the loader now says so with the size, model, directories and rejected
   candidates. Ronny believes the legacy disk/SCSI hack may be the missing piece
   — legacy used `DiskEmu` on the PV hook at `0xFC_0069` plus a RAM mirror
   enabled only for 128/512 (`MachineMac128Memory(mem, enableMirrorRam: true,
   scsi: true)`). Whether legacy's 128 config ever actually booted is UNVERIFIED.
2. **Mac IIci speed** — 1–7 % of real time makes audio starve and the display
   take ~16 s. Profile before optimising.
3. **Sun-2** — the `Sun2MMU` BootMode toggle. Legacy embeds the boot PROMs
   (`Emulated.Machines/Sun/Sun2/ROMChips/`).
4. **Sun-3** — confirm it still boots, in both hosts.
5. **Avalonia parity** — once each machine runs in SDL, verify the same machine
   in the Avalonia UI. They are different code paths.
