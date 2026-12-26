# Session handoff — Status-bar metrics, device-activity LEDs, Tiki-100 serial (2026-06-18)

One multi-part feature stream across the RetroCore Avalonia UI, the hosting engine, and the
machine/console framework. Everything below is **implemented, building, and tested** unless marked
NEXT. Three living plan docs in `DOCS/Architecture/` carry the forward work.

## 1. Status-bar readout (DONE)
Main UI status bar shows **machine name | effective CPU MHz (% of rated) | measured FPS**.
- `EmulationEngine`: `MeasuredFps` (reuses the display chip's `FrameRateTracker.CurrentFPS` — no
  second counter), `MeasuredClockHz` (samples `Cpu.TotalCycles` over a 500 ms window in the run
  loop), `RatedClockHz` (from `DeviceScheduler.CpuClockSpeed`).
- `MainWindow`: `MetricsText` cell, refreshed off the existing 120 ms status timer.

## 2. Device-activity LED framework (Stage 1, DONE)
Event-driven (no polling), reusable, aggregated in the machine.
- **`Machines.Base/src/Activity/DeviceActivityHub.cs`** — central hub: `Register` / `Pulse`
  (momentary) / `SetActive` (held motor lamp) / `Decay` / `Snapshot`. Rule: a **held Level lamp does
  not fade while active** (motor stays lit). Categories: HardDisk/Floppy/Tape/SerialTransmit/
  SerialReceive/Network/Other; each indicator has a `Group` for the UI's vertical-bar sections.
- **`MachineBase`** owns `DeviceActivity`; ctor subscribes the block manager's events; attach calls
  `InitializeActivity()` which registers one indicator per declared storage bay + (Stage 2a) per
  serial port, and wires events. `StorageManager` gained `ReportActivity` (pulse for
  manager-bypassing devices) + `SetDriveActive`/`DriveActiveChanged` (held motor lamp).
- **UI `Controls/DeviceActivityLedBar.cs`** — grouped row, **2px** dividers between sections, order
  HDD→Floppy→Tape→Serial→…; **green** storage/RX, **amber** TX; dark when idle; **dim label** for an
  empty storage bay; tooltip from `GetMountInfo`. Fed from `engine.CurrentMachine.DeviceActivity`.
- **Apple II**: `DiskIICard.MotorChanged` (transition-only) → `AppleIIMachine` →
  `StorageManager.SetDriveActive("disk",0,on)` → steady "in use" lamp while loading, dark when idle.
- LED behaviour was corrected twice on user feedback: (a) the LED is **activity-only** — it must NOT
  light just because a disk is mounted; (b) the row is **fixed** — activity must never spawn a new
  LED. Mounted/empty is shown on the **label**, not the lamp.

## 3. Console/serial transports — discovery (DONE, no code needed)
The reusable network modules the user asked for **already exist** under a 4-layer console stack
(`Abstractions/src/docs/console-architecture.md`):
- `Transports.Tcp`: `TcpListenTransport` (telnet **server**), `TcpConnectTransport` (telnet
  **client**), `TelnetIacFilter`, `StdInOutTransport`, `NullTransport`.
- `Transports.Modem`: `HayesModemTransport` (the **"WiFi modem"** = Hayes AT), `HayesAtParser`.
- Layer 2 ports `IMachineConsole`/`ISerialPort`; `MachineConsole` impl; `IConsoleHost` machine
  surface; `Z8530ChannelConsole` the canonical chip→port adapter. **Do not re-port** the Tiki C
  `serial_net.c` or the legacy ND-100 `IModem` — this framework supersedes both.

## 4. Tiki-100 serial ports (Stage 2a, DONE)
- **`Adapters.Console.Zilog/src/Z80Sio2ChannelConsole.cs`** — new SIO/DART channel → `ISerialPort`
  adapter. Handles the SIO's shared `OnTransmitData(index,value)` (filters to its channel) and void
  `SetRXByte`. Implements the new non-breaking **`IConsoleInputActivity`** (host→machine RX event).
- **`Tiki100Machine : IConsoleHost`** — exposes the already-bus-wired `Z80SIO2` as `serial0`
  (ch A, primary) + `serial1` (ch B).
- **Serial LEDs now come from the console layer**: `IMachineConsole.OnByteOutput` = TX pulse, the new
  `IConsoleInputActivity.OnByteInput` = RX pulse; `MachineBase.InitializeActivity` wires per-port
  `…:tx`/`…:rx` indicators grouped per port. **`MachineCharacterDeviceManager` (Stage-1) was deleted**
  — superseded by `IConsoleHost`; one serial abstraction, not two.
- `IConsoleInputActivity` + `ConsoleByteInput` added to `Abstractions`; `MachineConsole` and
  `Z8530ChannelConsole` also implement it (so Sun/CPM serial LEDs work too).

## Tests (all green)
- Adapters.Console.Zilog **16** (9 new SIO adapter tests, drive the real chip).
- Machines.Base **116** (+ hub, MachineConsole RX event, MachineBase console→LED wiring).
- Machines.Tiki100 **30** (+ console-host: two ports, grouping, RX isolation).
- Regression: AppleII 94, Hosting 27 unchanged; UI / Sun3 / M68000 / Transports.* / Chips.Terminal
  build clean. `pwsh src/eng/scripts/sync-port-status.ps1` = in sync.

## NEXT — Stage 2b (not started)
1. Add `HayesModemTransport` to `RetroCore.Cli/ConsoleTransportRegistry.cs` (e.g. a `modem:` spec
   wrapping an inner transport) — it parses tcp:listen / tcp:connect / null / stdio today, not modem.
2. Move `ConsoleTransportRegistry` + `console.attach/detach/list` into a **shared CLI module**
   (`Cli.BuiltInCommands`) so the RetroCore Avalonia app gets `console.attach`, not just the SDL host.
3. Manual smoke: boot Tiki-100, `console.attach serial0 tcp:listen:2323`, connect a telnet client,
   confirm bytes both ways + COM1 TX/RX LEDs flash. Then `ATDT host:port` via the Hayes modem.
- Stage 2c: WiFi-modem AT extensions in `Transports.Modem`; wire `ISerialPort` DCD so the modem's
  CONNECT/NO CARRIER drives the guest's carrier-detect.

## Plan docs (forward work lives here)
- `DOCS/Architecture/device-activity-led-framework-plan.md` (Stage 1 impl + design)
- `DOCS/Architecture/tiki100-serial-network-transports-plan.md` (Stage 2a impl + 2b/2c plan)
- `DOCS/Architecture/c64-c128-hle-drive-activity-plan.md` (C64/C128 HLE-drive LED pulse — becomes a
  consumer of the framework: each HLE drive calls `StorageManager.ReportActivity`)
