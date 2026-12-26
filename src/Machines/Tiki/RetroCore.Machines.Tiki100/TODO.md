# TODO — RetroCore.Machines.Tiki100

```status
package: RetroCore.Machines.Tiki100
phase: done
boots: yes
tests: see `dotnet test`
blocker: —
```

**Status:** Done — on master, regression gate met.
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-06-18

Tiki 100 machine port (Z80 + Norwegian-designed home/educational computer). Canonical SystemBus + MachineBuilder with `InstallOverlay` / `SetOverlayEnabled` for ROM/RAM banking (see legacy `Tiki100Machine.cs` lines 350-359 for the canonical overlay pattern referenced by other machine briefs).

## Follow-up work (if any)

- **STILL OPEN: the 16 KB HD monitor ROM.** The ROM region at 0x0000-0x1FFF is 8 KB. The HD
  monitor (Frank Fugledal's Monitor v2.00, ROM version `hd`) is 16 KB; only its first 8 KB is
  mapped, and it does not work in this emulator. How the real HD floppy board maps the second
  8 KB is not known here: find that out (the board's design files) before changing the mapping.
- **ROM files, not ROM bytes in the code.** The boot ROM and the 53LS140 PROM are files the user
  puts in `<data folder>/Machines/Tiki100/ROMs` (`kontiki.rom`, `53ls140.u4`); both ROM slots are
  required. See README.md, ROMs.

- **2026-09-04 — Hand-ticks removed; DeviceScheduler now owns all clocked chips (DONE).**
  `Run()` used to drive three chips by hand — `_ctc.Tick(cycles)`, a per-cycle
  `_display.Tick()` loop, and `_ay.Tick()` off a manual divide-by-2 accumulator — which
  breaks HARD RULE #0 of the `retrocore-machine-integration` skill. They are now registered
  in `RegisterScheduledDevices()` (CTC and display at 4 MHz, AY at 2 MHz) and `Run()`
  advances the scheduler with `DeviceScheduler?.ProcessTicks(cycles)`; one scheduler tick is
  one CPU cycle, so the rates are unchanged. Suite 38/38.
  **This needed a chip fix first:** `Z80CTC` declared only the batched `Tick(int)`, which is
  an OVERLOAD, not an override of `ChipBase.Tick()`. Since `ChipBase.Clock(in SchedulerTick)`
  forwards to that no-op `Tick()`, scheduling the CTC would have silently stopped the timer
  with no error at all. `Z80CTC.Clock` now steps one cycle. The same trap remains in
  `Chips.NorskData/OBCON/NDOBCON.cs` — check it before scheduling that chip.
  Analysis: `src/docs/architecture/machine-construction-and-clocking-uniformity.md`.
- **STILL OPEN for this machine:** the AY, CTC, display and SIO are added with raw
  `_bus.RegisterDevice()` (4 call sites), which only adds to the reset list — it gives no
  scheduling and no chip discovery. Moving them onto the MachineBuilder's `Device` / `Chip`
  would let the AY schedule itself from its own `[Chip(Frequency = 2_000_000)]` and drop the
  explicit registration here.

- **2026-06-18 — Serial ports exposed as console host (Stage 2a, DONE).** The Z80 SIO's two
  channels are now surfaced as `IMachineConsole`/`ISerialPort` ports `serial0` (ch A, primary) +
  `serial1` (ch B) via the new `Adapters.Console.Zilog.Z80Sio2ChannelConsole` adapter; the machine
  implements `IConsoleHost`. Serial TX/RX drives the device-activity LEDs through the console layer
  (no separate character manager). Tests: `Tiki100ConsoleHostTests`. Plan:
  `src/docs/architecture/tiki100-serial-network-transports-plan.md`.
- **NEXT — Stage 2b:** add `HayesModemTransport` to the transport registry and move
  `console.attach`/`console.list` into a shared CLI module so the RetroCore UI (not just SDL) can
  attach a telnet server / client / Hayes "WiFi modem" to `serial0`. Then a manual BBS/telnet smoke
  test. Stage 2c: WiFi-modem AT extensions + `ISerialPort` DCD/carrier wiring.
- Baud is not surfaced on the ports yet (CTC ch0/1 generate the bit clock; cosmetic for host
  transports).
