# RetroCore.Machines.Base.Scheduler

Clock-based device scheduler for emulated hardware peripherals. See
[docs/README.md](docs/README.md) for the API surface, algorithm summary,
and wiring guidance.

Ported verbatim from `Emulated.HW/Common/Scheduler/` in the legacy
RetroCore monorepo.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Base.Scheduler
```

## Usage

```csharp
using RetroCore.Machines.Base.Scheduler;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## Waking a sleeping device from a host thread

A device that sleeps (`IWakeableDevice`) and takes work from a host thread (a socket, a key, a card
deck) gets a host wake from the scheduler (`IWakeableDevice.AttachHostWake`). The host thread puts the
work in the device's own thread-safe queue and calls the host wake. That call never touches the
scheduler: it notes the device and rings the scheduler's wake bell (`DeviceScheduler.Bell`, a
`HostWakeBell`). The next `ProcessTick` or `ProcessTicks` on the machine thread wakes the device at
that tick, the same as a wake from the CPU, and the device takes the work in its clock. So a device
needs no regular look for host work and can sleep until woken.

A machine whose thread sleeps in an idle wait sleeps on the bell
(`HostSleep.Microseconds(microseconds, bell.Handle)` in Machines.Base) and wakes at once when it
rings. `MachineBase.Stop` and `MachineBase.WakeMachineThread` ring it too; the emulation engine rings
it before it waits for a slice (a command for the machine, a pause).

## License

MIT License — see [LICENSE](LICENSE).

<!-- END nuget-template-sections -->
