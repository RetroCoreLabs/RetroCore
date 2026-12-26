# RetroCore.Machines.Base.Scheduler

Clock-based device scheduler for emulated hardware peripherals in the
RetroCoreLabs Emulation ecosystem.

## What it does

Peripherals (CIA timers, 6845 CRTC, SID, floppy step, HDLC framing, VSYNC
edges, etc.) have their own hardware frequencies that are independent of the
host CPU. The scheduler lets a chip say *"tick me at 50 Hz"* (or "tick me
every N CPU cycles") and the machine's `Run()` loop calls `ProcessTick()`
once per CPU cycle — the scheduler then fires each device that is due, in the
order the devices were registered.

**Which devices a tick looks at (2026-12-03).** The devices are kept sorted by the
tick they are next due on: a heap ordered by next tick and then by place in the
list, and beside it the devices due on the very next tick, in list order. A tick
on which something is due takes out only those devices and clocks them in list
order; a device woken by an earlier device in the same tick joins the pass in its
place. Before, every device was looked at on every due tick, so a machine with
one device due on every tick (a busy IBM 3705) looked at all ~50 devices on every
tick. The calls, their ticks, their order and their clock counts are the same as
before: `DeviceSchedulerOrderTests` holds a long recorded run of every kind of
scheduling, recorded with the old scan. `Time_eight_busy_devices_among_fifty`
([Explicit], Release, this PC) measured 99.7 to 82.9 ns per tick with 8 of 50
devices due on every tick, 60.6 to 18.1 with 1, 4.7 to 3.0 with none.

Two cases do not follow the old scan, both only when a device's own clock call
changes the scheduler: a device taken off (`UnregisterDevice`) from inside a pass
no longer makes the pass skip the next device in the list, and a device that
throws leaves the scheduler looking at every device again on the next tick
(before, no device was clocked again until something was registered).

**Running behind (2026-12-03).** A device with a processor of its own
(`IRunBehindDevice`, in the Abstractions package) may be allowed to run behind
the machine by up to `DeviceScheduler.RunBehindNanoseconds` (0 by default:
exact), never more than the device's own `MaximumRunBehindNanoseconds`. When it
says its next clock has work and `CanRunBehindNow` is true, it sleeps that long
instead; the call that ends the sleep stands for every clock skipped, so its own
timing stays exact, and a wake from the host side brings it up to date at once.
What can be seen differently: what the device starts by itself (a request, an
interruption, the moment a transfer or a line event shows) comes up to that time
late. Machines offer it as the `coprocessor-run-behind` setting in microseconds
(`MachineBase.CoprocessorRunBehindOption`, `ApplyCoprocessorRunBehind`); the
S/370 machine is the first, for its 3705s (at most 32 us).

Algorithm highlights (ported verbatim from
`Emulated.HW/Common/Scheduler/DeviceScheduler.cs`):

- Lazy device list: zero overhead until the first `RegisterDeviceByFrequency`.
- Pre-calculated nanoseconds-per-tick: no division in the hot path.
- Periodic resync every 1,000,000 ticks bounds accumulated floating-point drift.
- `UpdateCpuClockSpeed` rescales per-device intervals mid-run, preserving the
  declared device frequency in emulated time.

## Public surface

- `DeviceScheduler` — the scheduler itself.
- `ISchedulableDevice` — one-method interface: `Clock(in SchedulerTick)`.
- `IWakeableDevice`, `IRunBehindDevice` — a device that skips clocks with nothing
  to do, and one that may run behind the machine (both in the Abstractions package).
- `SchedulerTick` — per-tick payload (`EmulatedNanoseconds`, `CpuTick`).
  Replaces the legacy `InterruptInfo` bag — NuGet chips raise CPU interrupts
  directly via `CpuBase.RaiseInterrupt` / `RegistersBase.SetIrqFlag`.
- `EmuTime` — immutable nanosecond-precision time struct with zero-alloc
  arithmetic.
- `VideoTiming` — PAL constants (`RefreshRate`, `ScanLines`, `PixelClockFrequency`, `AudioSampleRate`).
- `VideoDeviceType` — convenience enum for `RegisterVideoDevice`.

## Wiring in a machine

The NuGet ecosystem deliberately does not route `ProcessTick` through a CPU
`OnClockOut` event (concrete machines own their hot Run loop, per the
PACKAGE-STANDARD.md §6.9 "no per-instruction virtual dispatch" rule). The
machine's `Run()` calls `ProcessTick` explicitly:

```csharp
public override long Run(int maxInstructions)
{
    EnterRunning();
    long executed = 0;
    while (executed < maxInstructions && !StopRequested)
    {
        int batch = Math.Min(1024, maxInstructions - (int)executed);
        for (int i = 0; i < batch; i++)
        {
            int cycles = _cpu.ExecuteOne();
            for (int c = 0; c < cycles; c++)
            {
                DeviceScheduler?.ProcessTick();
            }
        }
        _cpu.DelayClockSpeedTicks(batch); // host wall-clock pacing
        executed += batch;
    }
    EnterStopped();
    return executed;
}
```

`CpuBase.ClockSpeed` + `TurboMode` + `DelayClockSpeedTicks` handle the host
wall-clock pacing of the CPU; the scheduler handles the per-chip frequency
ratio to the CPU clock. Turbo just runs the whole emulated system faster
together — chip-to-CPU ratios stay correct.

## Depends on

- `RetroCore.Common` (Logger)

## License

MIT — see [LICENSE](../LICENSE)
