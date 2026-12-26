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

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.Base.Scheduler/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.Base.Scheduler/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.Base.Scheduler/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
