# Operator panel - shared keys and lamps for every machine

Decided by Ronny 2026-12-02. First user: the IBM System/360 and System/370 machines.

## What it is

A machine describes its operator panel as **data**. The hosts draw and run it; no host knows any
machine.

| Part | Where | What it does |
|---|---|---|
| `IOperatorPanelMachine` | `RetroCore.Abstractions` (`Machines/OperatorPanel/`) | The machine hands out a fixed list of panel elements. |
| `OperatorPanelElement` | same | Base of every element: `Name` (one word, used by commands), `Label` (text on the panel), `Help` (plain words), `Group` (panel section, optional). |
| `OperatorKey` | same | A push key. `Press(argument)` runs its `OperatorKeyAction` on the machine thread and returns one line saying what happened. Optional argument (`ArgumentName`, `ArgumentHelp`, `ArgumentDefault`). |
| `OperatorLamp` | same | A single lamp. `IsLit` reads one plain bool, so it is safe from the UI thread. |
| `OperatorPanels` | same | `Of(machine)` (empty list for a machine without a panel) and `FindKey(machine, name)`. |
| `panel.keys`, `panel.press <key> [argument]` | `RetroCore.Hosting.Machines` (`Panel/OperatorPanelCommandModule.cs`), registered by `CliIntegrationBootstrap` | The same commands in retrocore-cli, the window app's console, scripts and MCP. Both ask for the machine thread. |
| Operator panel strip | `RetroCore.Desktop` (`Controls/OperatorPanelStrip.cs`), at the end of the main window's toolbar | One button per key, one lamp per lamp; hidden when the machine has none, and when its drawn panel is its main display (S/360, S/370: the Display tab has every key and lamp; Ronny 2026-12-02). The `toolbar-panel` option of the machine decides: `auto` (that rule, the default), `none`, or `usual` (always shown). A click runs `panel.press` through `RetroCoreHost.RunCommand` inside `EmulationEngine.Invoke` (the machine lock), so a click does exactly what the command does. A key with an argument opens a small flyout with a text field filled from `ArgumentDefault`. Lamps are read on the status timer. |

Lamps are real lights: the strip draws them in a fixed lamp colour, never a theme colour (see the
retrocore-avalonia-ui skill, "What must NOT be themed"). Labels and the divider use ThemeManager
brushes through resource bindings, so they follow a theme change.

## Threads

A machine is one thread. A key press is always run on the machine thread:

- retrocore-cli runs commands on its single main loop, which also runs the CPU;
- the window app runs the strip's `panel.press` inside `EmulationEngine.Invoke`;
- MCP commands are drained on the emulation thread.

Known gap, not changed here: a command typed into the window app's console runs on the UI thread,
because the bootstrap context says `IsOnMachineThread => true` for every caller.

`OperatorLamp.IsLit` and `OperatorKeyArgumentDefault` are the only parts called from the UI
thread. They must read a single plain field or a setting and change nothing.

## IBM System/360 and System/370 (first user)

`RetroCore.Machines.S370/src/S370MachineBase.OperatorPanel.cs` describes a generic panel, the
System/360 Model 50 and the Model 65, with keys, lamps, lamp rows, rollers and switches:

- STOP: the CPU stops at the end of the current instruction, after the interruptions pending and
  enabled (GA22-7000-4 pages 31 and 247); in a wait with nothing to take, at once.
- RATE, INSN STEP: each START runs one unit of operation and stops (page 246).
- ADDRESS COMPARE STOP is refused with a message: the CPU has no address compare yet.

The old `s370.load`, `s370.start`, `s370.store-status`, `s370.interrupt`, `s370.restart` and
`s370.request` commands stay and press the same panel keys, so their answers come from one place.

Device keys use the same `OperatorKey` type, per device instead of per machine:
`S370MachineBase.DeviceKeys(address)` gives a card reader `ready`, `not-ready` and `eof`, a card
punch and a 1403/3211 printer `ready` and `not-ready`, and a console `request`. The command
`s370.button <address> [key]` lists (no key) or presses them. It replaced `s370.eof`, `s370.ready`
and `s370.not-ready` (Ronny 2026-12-02).

## The drawn panel

A machine that implements `IOperatorPanelLiveMachine` gives a layout (sections and positions, in C#
in its own package) and publishes lamp snapshots. The window app draws it
(`Controls/OperatorPanelView.cs` around `OperatorPanelControl.cs`); retrocore-cli prints it with
`panel.show`. Element kinds: `OperatorLampRow`, `OperatorRotary`, switches and switch rows, set with
`panel.set`. A host that does not know an element kind skips it.

- **Where it is.** `PanelIsMainDisplay` true (S/360, S/370): the Display tab shows the panel instead
  of a screen, and the machine's consoles are all terminal tabs (`ConsoleAutoAttach.PanelTakesMainDisplay`,
  set by the window app only; retrocore-cli keeps the console as its main display). The Display tab
  is an ordinary dockable: it can be dragged out, floated and docked back, and the panel stays live.
  A host notice (a fault, a missing ROM) takes the tab over until it is cleared.
- **View / Operator Panel, PANEL... and `panel.window`** bring that tab (docked or floated) to the front. They open the
  panel's own window (`OperatorPanelWindow`) only for a machine whose panel is not its main display.
- **No effect now.** `OperatorPanelElement.InactiveReason` says in plain words why an element does
  nothing right now, or null when it works. A machine sets `Inactive` (plain field reads only, it is
  read on the UI thread); a toggle whose other position is refused, and a rotary whose every other
  position is refused, say so by themselves. The drawing dims such an element (and a refused
  position's name), shows the reason as its tooltip, gives no hand cursor or outline, and a click
  asks for nothing; a click on a rotary turns past refused positions. `panel.keys` and `panel.read`
  give the reason too. The commands still answer with the machine's own message.
- **Console keys.** A machine that implements `IConsoleKeysMachine` says which `OperatorKey`s belong to
  a console (the IBM 3215's REQUEST, END, CANCEL, READY, NOT READY). The window app draws them
  (`Controls/ConsoleKeyBar.cs`) under that console's terminal tab and nowhere else. A click runs `console.key <port> <key>`, which
  both hosts have; a key with no effect now is disabled and its tooltip says why. A console without
  keys has no bar.
- **Watching.** The view counts as a watcher only while it is in a window; that turns the machine's
  lamp sampling on.
- **Lamp glow.** The machine samples the panel values every `panel-sample` instructions (setting,
  default 1000, 0 off); a lamp's brightness is the share of samples with its bit on. Sampling runs
  on the machine thread; the UI reads only the results.
- **Original panels.** `OperatorPanelLayout.IsOriginal` with `Shapes` (printed text, boxes, lines,
  strips, meters, keys and lamps that are only drawn) and `PlaceAt` / `Offsets` / `LeverOrder` /
  `FaceText` / `Angle` / `RollerLegends` on the elements draw a panel in the proportions of a figure.
  The Model 50 and 65 are drawn so (`S370MachineBase.OriginalPanels.cs`, which names the figure of
  every section); the sections and what is inferred are in `s370-operator-panels-research.md` 8.1.
- **Lamps from real state.** The running lamps of the S/360 panels are filled in
  `S370MachineBase.PanelLamps.cs`: storage address and data from the last bus reference of the
  instruction before a sample, the PSW, instruction address, D and E registers, the channels
  (`S370ChannelSubsystem.ActivityOf`), interruption requests, INSN STEP. Storage references are noted
  for that one instruction only, and only while a panel is watched. The bus's `MemoryStreamer` slot
  is given back when the run ends; whoever had it still gets every record. A lamp whose source is
  not emulated stays dark: the list is in `s370-operator-panels-research.md` 8.2.
- **Frame rate.** The status bar shows the panel's own pictures per second while it is shown.

Pictures: `RetroCore.Machines.S370/docs/images/`.

Cost of the lamp sampling, measured by `S370PanelSamplingPerfTests` (Release, branch loop, best of 7 rounds; recorded in
`RetroCore.Machines.S370/perf/perf-history.jsonl`):

| Case | Million instructions/s, four runs on 2026-12-02, then two after the running lamps (storage references, channels, PSW) |
|---|---|
| no panel visible | 21.3, 18.1, 20.3, 20.9; 29.6, 31.4 |
| panel visible, `panel-sample=0` | 20.7, 17.5, 21.2, 22.0; 27.6, 33.3 |
| panel visible, `panel-sample=1000` (default) | 19.3, 18.1, 19.9, 20.7; 26.5, 30.8 |
| panel visible, `panel-sample=100` | 19.1, 16.1, 19.3, 21.6; 26.6, 30.4 |

The default costs 0 to 10 % in these runs (two later runs: 10 and 2 %), and the same case varies by as much from run to run.

## Other machines that could move onto it (not migrated)

Found 2026-12-02; each could describe its keys as `OperatorKey`s later:

- Apple I: `AppleIMachine.PressResetButton()` (the RESET button).
- Commodore 64 / 128 and the Commodore LCD: the RESTORE key (NMI), today only on the keyboard.
- BBC Micro: the BREAK key (reset), today only on the keyboard.
- Sun-3 / Sun-4m: the L1-A abort, today only on the keyboard.
- Every machine: `machine.reset` (`MachineCommandModule`), `cpu.reset` (DAP) and the toolbar's
  Reset / Power Cycle buttons are host-wide resets, not panel keys; `generic8080.reset` is a
  machine-specific copy of the same.
- ND-100 / ND-500 front panels (legacy `Emulated.*` code, not yet in NuGet) are natural users of
  lamp rows and switches.

## Tests

- `RetroCore.Hosting.Machines/tests/OperatorPanelCommandModuleTests.cs` - the commands through the
  shared bootstrap, a machine without keys, arguments, a failing key, the machine-thread request.
- `RetroCore.Machines.S370/tests/S370OperatorPanelTests.cs` - the S/370 panel, keys pressed and the
  load lamp read through `CliIntegrationBootstrap`, and `s370.button`.
- `RetroCore.Machines.S370/tests/S370PanelLampTests.cs` - every lamp row driven while running follows
  its state, at `instructions-per-second=full` and at a number.
- `RetroCore.Hosting.Machines/tests/PanelMainDisplayTests.cs` - where the console goes in each host.
- `RetroCore.Desktop.Tests/Avalonia/S360UiTests.cs`, `S370UiTests.cs` (checks in
  `S370UiChecks.cs`) - the panel in the Display tab, its keys, the controls with no effect on every
  layout, floating and docking back, the console tab, no toolbar strip.
- `RetroCore.Desktop.Tests/Avalonia/OperatorPanelStripTests.cs` - no strip for an
  S/370 and View / Operator Panel in its place, a strip with keys, lamps and clicks for a machine
  with keys but no drawn Display panel, and no strip for a terminal.
