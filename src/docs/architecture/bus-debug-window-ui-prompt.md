# Build prompt — "Bus Debug" window for the RetroCore Avalonia UI

> Hand this whole document to the Avalonia-UI LLM agent. It is a build brief, not finished code.

## Mission

Add a new **"Bus Debug"** surface to the RetroCore Avalonia app (`src/Apps/RetroCore.Desktop`)
that lets the user:
1. **See every active bus** on the current machine (memory, IEC, SCSI, ATA/IDE, and any future kind).
2. **Enable/disable monitoring** per bus, with a live activity log (raw low-level + decoded high-level)
   and optional **debug logging to file**.
3. **Filter** the activity (by bus, signal/register/phase/command, direction, address/port range, text).
4. Set **breakpoints on bus activity** — when a matching event occurs, pause the emulation and surface
   the matching row, exactly like a CPU breakpoint.

## Read first (do not skip)

- Invoke the **`bus-debug`** skill — it has the exact event/delegate names, signatures, polarity,
  framing and the per-bus consume snippets. Treat it as the API contract.
- Invoke the **`retrocore-csharp`** skill — coding standards (no LINQ/`foreach`/closures on hot paths,
  named delegates not `Action`/`EventArgs`, member ordering, `var` policy). The UI is MVVM
  (CommunityToolkit.Mvvm + Dock.Model.Mvvm); MVVM lives at the panel boundary, code-behind only for the
  render/virtualization path.
- Study these existing files and COPY their patterns (don't invent new ones):
  - `Debugger/ViewModels/DebuggerPanelBase.cs` — `DebuggerToolViewModel : Tool` base (shared `DapSession`).
  - `Debugger/ViewModels/CpuTraceToolViewModel.cs` — a live-updating trace tool (the closest analog).
  - `Debugger/ViewModels/BreakpointsToolViewModel.cs` — the existing breakpoint list UX to mirror.
  - `Debugger/DebuggerDockFactory.cs` — how tools are registered (`Panel(new XxxToolViewModel(_session))`).
  - `Debugger/Services/DapSession.cs` — wraps `EmulationEngine _engine`; use `_engine.Invoke(() => …)`
    for state-locked reads and `_engine.CurrentMachine` (a `MachineBase`). Observable collections are
    updated on the UI thread.

## Discovery — the one API you build on

`MachineBase.DebugBuses` (`Machines.Base/src/BusDebugRegistry.cs`) is the uniform discovery point:
```csharp
public BusDebugRegistry DebugBuses { get; }                 // on every machine
IReadOnlyList<DebugBusEntry> Buses { get; }                 // enumerate
public enum BusKind { Memory, Iec, Scsi, Ata }
public readonly struct DebugBusEntry { string Name; BusKind Kind; object Bus; }
```
Read it under the engine lock:
```csharp
_engine.Invoke(() => {
    MachineBase? m = _engine.CurrentMachine;
    if (m == null) return;
    for (int i = 0; i < m.DebugBuses.Buses.Count; i++) { var e = m.DebugBuses.Buses[i]; /* build row VM */ }
});
```
Re-enumerate on machine change (boot/switch) — the registry is rebuilt per machine. Memory bus is
always present; IEC is 0/1; SCSI and ATA are 0..N (names auto-suffixed "SCSI #1", "IDE #1", …).

## Per-bus attach (cast by `Kind` — full detail in the `bus-debug` skill)

On **enable**, attach that bus's own hooks; on **disable**, detach (set monitor to null / unsubscribe):
```csharp
switch (entry.Kind) {
  case BusKind.Memory: ((ISystemBus)entry.Bus).MemoryAccessed += OnMem;      // + IOAccessed for x86 port probing
  case BusKind.Iec:    var iec=(IECBus)entry.Bus; iec.OnBusActivity+=OnIecEdge; iec.AttachMonitor(new IecBusSniffer());
  case BusKind.Scsi:   var s=(SCSIBus)entry.Bus;  s.OnBusActivity+=OnScsiEdge; s.AttachMonitor(new ScsiBusSniffer());
  case BusKind.Ata:    var a=(AtaBus)entry.Bus;   a.OnBusActivity+=OnAtaEdge;  a.AttachMonitor(new AtaBusSniffer());
}
```
Two tiers per bus (offer both in the UI as a per-bus toggle "Raw / Decoded"):
- **Raw** = the low-level `OnBusActivity` (every edge/access) — lossless, for timing-exact work.
- **Decoded** = the high-level sniffer events (`OnCommand`/`OnData`/`OnPhase`/…) — human-readable.
- `IECBus`/`SCSIBus`/`AtaBus` allow **one monitor at a time** (`AttachMonitor` replaces) — the Bus Debug
  window owns it. If something else needs it too, write a fan-out monitor.

## CRITICAL — threading & performance

- **All bus events fire on the EMULATION thread**, not the UI thread. NEVER touch a control or an
  `ObservableCollection` from the event callback.
- The event callback must be **allocation-free and fast** (it's on the CPU/bus hot path): convert the
  event args into a small `readonly struct` trace record and push it into a **bounded ring buffer**
  (fixed capacity, overwrite-oldest). Do the record→struct mapping with no LINQ/`foreach`/boxing
  (bitwise tests, not `Enum.HasFlag`).
- Drain the ring to the UI on a timer (`DispatcherTimer`, ~30–60 Hz) via `Dispatcher.UIThread.Post`,
  batching N rows per tick into the virtualized log grid. Cap the visible log (e.g. 10–50k rows,
  overwrite-oldest) so a busy bus can't OOM the UI. Show a "dropped N events" counter when the ring
  overflows between drains.
- Use a **virtualized** list/grid for the log (Avalonia `ListBox`/`ItemsRepeater` with virtualization).
- Reads of machine/bus state go through `_engine.Invoke(...)` (the state lock), like `DapSession.Refresh`.

## Filtering

Per-bus, live, applied as records are mapped (so filtered-out events needn't reach the UI grid):
- **Common:** direction (in/out), text contains (on the formatted summary), enable/disable the whole bus.
- **Memory:** access type (Read/Write/Execute/IO), address or port **range**, optional value match,
  source-tag (`ram`/`overlay`/…). For x86, an "I/O ports only" mode + a PC I/O-map name column.
- **IEC:** line mask (ATN/CLK/DATA/SRQ edges), command class (LISTEN/TALK/OPEN/…), device/channel,
  data direction.
- **SCSI:** phase (DataIn/Out/Command/Status/Message), command opcode, control-bit edges (REQ/ACK/BSY/…).
- **ATA:** register (Data/Status/Command/LBA…), command opcode (IDENTIFY/READ/WRITE…), read vs write.
Filters are VM state ([ObservableProperty]); keep the predicate allocation-free.

## Breakpoints on bus activity

Mirror the CPU breakpoint UX (`BreakpointsToolViewModel`): a list of enableable conditions, add/remove/edit.
- A `BusBreakpoint` = { target bus (Name+Kind), a condition matching the filter vocabulary above,
  optional value/range, enabled }. Examples: "IEC: command TALK dev 8", "SCSI: phase = COMMAND &&
  opcode = 0x12 (INQUIRY)", "ATA: command = IDENTIFY", "Memory: write to $D000..$D3FF", "IO: port 0x1F7".
- **Evaluation runs in the bus event callback (emulation thread)** — iterate the small enabled-breakpoint
  array (no LINQ); on a match, request a pause. Because the callback runs synchronously inside the
  access, pausing the engine halts cleanly at the next instruction boundary.
- **Pause via the existing path** so the whole debugger reflects it: signal `DapSession`/`EmulationEngine`
  to stop (the same mechanism CPU breakpoints use — reuse it, do NOT invent a second pause path). Mark
  the triggering log row (e.g. red) and select it. Surface the reason ("Bus breakpoint: IEC TALK 8").
- Keep the hot-path check trivial; compile each breakpoint into a cached predicate/struct once when
  added/edited, not re-parsed per event.

## Where it lives (recommended)

- Add a dockable tool `BusDebugToolViewModel : DebuggerToolViewModel` (Dock `Tool`), registered in
  `DebuggerDockFactory.CreateLayout()` via `Panel(new BusDebugToolViewModel(_session))`. Give it a
  **stable `Id`** (the layout serializer keys on it). Mirror the other tools' `CanFloat/CanPin`.
- Layout inside the tool: left = bus list (name, kind, enable toggle, Raw/Decoded toggle, row count);
  right = the virtualized activity grid + a filter bar on top + a breakpoints sub-pane (or reuse the
  existing Breakpoints tool with a "bus" breakpoint category — your call, but don't duplicate its logic).
- View: `BusDebugToolView.axaml` (+ `.axaml.cs`), resolved by the existing `ViewLocator` naming
  convention (`…ViewModels.BusDebugToolViewModel` → `…Views.BusDebugToolView`). **DataGrid note:** if you
  use a `DataGrid`, it MUST have the Avalonia `DataGrid` `StyleInclude` in `App.axaml` (RetroCore gotcha).

## Constraints / standards

- CommunityToolkit.Mvvm `[ObservableProperty]` / `[RelayCommand]`; named delegates, never `Action`/`EventArgs`.
- No LINQ / `foreach` / closures in the event callback or the record-mapping hot path; index loops + structs.
- Detach all monitors/handlers on disable, on machine switch, and on panel/window dispose — no leaks.
- Disposing/disabling must be safe while the emulation thread is firing events (guard the ring + monitor swap).
- Don't modify the bus packages or `Machines.Base` — they already expose everything (discovery + hooks).
  If you find a genuine gap, flag it; don't fork.

## Phasing

- **P1:** discovery + per-bus enable + RAW activity log (memory + one of IEC/SCSI/ATA), ring + drain + virtualized grid + threading correct.
- **P2:** decoded sniffer view per bus + the full filter bar.
- **P3:** bus breakpoints (pause via the existing stop path) + "log to file".

## Acceptance criteria

- Boot C64 → Bus Debug lists **Memory** + **IEC**; boot a PC/AT → lists **Memory** + **IDE**; boot Sun3 → **Memory** + **SCSI**. Switching machines re-populates the list.
- Enabling IEC and doing a disk LOAD shows decoded `LISTEN/OPEN/…/TALK` + the bytes; enabling ATA and
  running the BIOS shows `IDENTIFY`/`READ SECTORS` + the data words; enabling Memory + "IO only" on x86
  shows the BIOS port-probe sequence.
- A bus breakpoint ("IEC TALK 8", or "ATA IDENTIFY", or "Memory write $D020") pauses the machine and
  selects the triggering row; the debugger shows stopped state.
- A busy bus does not freeze or OOM the UI (ring + virtualization + drop counter prove it).
- No cross-thread exceptions; monitors are detached cleanly on disable/switch/close.
- Unit tests where feasible: the VM's record-mapping + filter predicate + breakpoint-match logic are
  pure and testable without Avalonia — test them directly (NUnit, no FluentAssertions).

## Out of scope (for now)

- Editing/injecting bus traffic (read-only observer only).
- Exact IEC EOI timing (sniffer reports `eoi=false` — note it in the UI, don't try to fix it here).
- Persisting captured logs beyond the optional file sink.
