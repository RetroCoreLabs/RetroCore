# Task: Port the Device Scheduler from legacy `Emulated.HW` into the NuGet `RetroCore.*` ecosystem

You are porting a battle-tested subsystem into a newer package family. **PORT, don't reinvent.** Keep field names, algorithm, comments. If something won't translate cleanly, STOP and ask — don't rewrite.

---

## 1. Background — why this port exists

RetroCore has two generations of code living side-by-side:

- **Legacy** — `Emulated.HW/*`, `Emulated.UI.SDL2/*`, `Emulated.Machines/*`. Six years of development, battle-tested.
- **NuGet ecosystem** — `Nuget/RetroCoreLabs.*`. Newer, cleaner packaging. Functionality is being ported over machine-by-machine.

Throttling (`CpuBase.ClockSpeed` + `DelayClockSpeedTicks`) has already been ported from legacy `CpuBase` into NuGet `CpuBase` in commits ~`3d6b0ba31` / `0ff22f52b`. That handles *host→emulated* wall-clock pacing for the CPU itself.

What's still missing: the **Device Scheduler** — the mechanism that makes peripheral chips (CIA timers, 6845 CRTC, SID, floppy step, HDLC framing, VSYNC edges) tick at their own hardware frequencies regardless of the CPU's instruction-per-cycle ratio.

**Why it matters.** Without a scheduler, each concrete NuGet machine hand-rolls its own cycle-accumulator loops in `Run()` — ad-hoc, drift-prone, and it bakes a peripheral's timing into a single machine's Run method so the chip isn't reusable across machines. With a scheduler, a chip says "tick me at 50 Hz" and the scheduler makes it happen.

---

## 2. What the legacy code does

All files under `E:/Dev/Repos/Ronny/RetroCore/Emulated.HW/Common/Scheduler/`:

| File | Lines | Role |
|---|---|---|
| `DeviceScheduler.cs` | 414 | Core dispatcher. Per-CPU-tick loop walks a list of `TickScheduledDevice` and fires those due. Drift-resync every 1 M ticks. `RegisterDeviceByFrequency(Hz)` and `RegisterDeviceByInterval(ticks)` entry points. `UpdateCpuClockSpeed` rescales intervals when CPU speed changes mid-run. |
| `EmuTime.cs` | 277 | Immutable `readonly struct` representing emulated time in nanoseconds. `NanosecondsPerTick(cpuHz)` helper. Zero-alloc arithmetic. |
| `ISchedulableDevice.cs` | 24 | One-method interface: `void Clock(InterruptInfo ii);` |
| `TickScheduledDevice.cs` | 49 | Internal wrapper. `Device`, `TickInterval`, `NextTick`, `SourceFrequency`, `Name`. |
| `ChipWrapper.cs` | 66 | Wraps an `IChip` that wants scheduling. Bridges the `Chip` abstraction to `ISchedulableDevice`. |
| `VideoStandard.cs` | 36 | PAL / NTSC video-timing constants (`RefreshRate = 50`, `ScanLines = 312`, `PixelClockFrequency`, `AudioSampleRate`). Used by `RegisterVideoDevice(VideoDeviceType)`. |
| `ThrottleManager.cs` | 256 | Per-chip turbo / speed multipliers. Called from the scheduler. Probably NOT needed in the NuGet port — ask the user before porting this one; throttle is already on `CpuBase`. |

Key integration points in legacy `MachineBase` (`Emulated.HW/Common/Machine/MachineBase.cs`):

- Line ~2130: `protected DeviceScheduler? deviceScheduler = null;`
- Line ~2163: `EnableDeviceScheduler(cpuFrequencyHz)` — constructs it.
- Line ~2221: `ChipRegistry` auto-registers chips that implement `ISchedulableDevice` with their declared `Frequency`.
- Line ~2291: `deviceScheduler.ProcessTick(ii)` — called from `Cpu_OnClockOut` (fires every CPU tick).
- Line ~2298: `GetSchedulerInfo()` — returns `List<string>` for debug dump.

Legacy drives the scheduler from `cpu.OnClockOut += Cpu_OnClockOut` (a per-tick event). NuGet `CpuBase` does NOT have an `OnClockOut` event today. **This is a core decision point — see §5.**

---

## 3. What to produce

### 3.1 New package

Create a new NuGet package:

```
src/Core/RetroCore.Machines.Base.Scheduler/
  src/
    RetroCore.Machines.Base.Scheduler.csproj
    DeviceScheduler.cs
    EmuTime.cs
    ISchedulableDevice.cs
    TickScheduledDevice.cs
    VideoStandard.cs
  tests/
    RetroCore.Machines.Base.Scheduler.Tests.csproj
    DeviceSchedulerTests.cs
    EmuTimeTests.cs
  docs/
    README.md
```

**DO NOT** create `ChipWrapper` or `ThrottleManager` yet. `ChipWrapper` depends on the legacy `IChip` interface which may not have a direct NuGet equivalent; `ThrottleManager` probably duplicates `CpuBase.TurboMode` that's already in place. Ask the user before porting either.

### 3.2 Port rules

1. Copy the algorithm VERBATIM. Same field names (`_scheduledDevices`, `_currentCpuTick`, `_currentTime`, `_nanosecondsPerTick`, `_ticksSinceResync`), same constant (`RESYNC_INTERVAL = 1_000_000`), same method bodies.
2. Replace `Emulated.Lib.Logger` calls with `RetroCore.Common.Logger`. Keep log levels.
3. Replace the legacy `InterruptInfo` parameter on `ISchedulableDevice.Clock(ii)` and `DeviceScheduler.ProcessTick(ii)` with a NuGet-friendly type. Two options — present both to the user and let them pick:
   - **(A)** Define a new `SchedulerTick` struct in this package: `public readonly struct SchedulerTick { public long EmulatedNanoseconds; public int CpuTick; }` — no `Emulated.HW` dependency.
   - **(B)** Port `InterruptInfo` from `Emulated.HW/Memory/InteruptInfo.cs` (28 lines) alongside. Heavier but keeps signature parity with devices you'd also port.
4. Preserve every XML doc comment. The algorithm discussion in the header is load-bearing — a future reader uses it.
5. `readonly struct EmuTime` stays `readonly struct`. `TickScheduledDevice` stays `internal`.
6. No LINQ, no `foreach` — project convention (see `CSharp_Coding_Standards.md` §4). Use indexed `for`.
7. Named delegates only — not a concern here, but don't introduce `Action<T>`.

### 3.3 Hook-up in `RetroCore.Machines.Base`

Add the same integration points legacy `MachineBase` has, but only where they have a clean home:

- Add `public DeviceScheduler? DeviceScheduler { get; protected set; }` to NuGet `MachineBase`.
- Add `protected void EnableDeviceScheduler(double cpuHz)` — same body as legacy.
- Add `public void RegisterDeviceByFrequency(ISchedulableDevice, double, string?)` and `RegisterDeviceByInterval(...)` forwarders.
- Add `public virtual List<string> GetSchedulerInfo()`.
- Add `ResetDeviceScheduler()` that concrete machines call from their own `Reset()`.

**DO NOT** auto-wire `cpu.OnClockOut += ...` from MachineBase. NuGet `CpuBase` doesn't expose an `OnClockOut` event. Decision: either
- (a) **port `OnClockOut`** from legacy `CpuBase` onto NuGet `CpuBase` as a named delegate `CpuClockTickHandler(bool stepping)` — fires in the concrete CPU's `ExecuteOne`, OR
- (b) leave it to each concrete machine's `Run()` loop to call `DeviceScheduler.ProcessTick(...)` explicitly once per cycle (matches the existing "machine owns its Run loop" pattern).

**Ask the user** before picking. Don't silently do one or the other.

---

## 4. Files you'll touch / create

### Create
- `src/Core/RetroCore.Machines.Base.Scheduler/src/DeviceScheduler.cs`
- `src/Core/RetroCore.Machines.Base.Scheduler/src/EmuTime.cs`
- `src/Core/RetroCore.Machines.Base.Scheduler/src/ISchedulableDevice.cs`
- `src/Core/RetroCore.Machines.Base.Scheduler/src/TickScheduledDevice.cs`
- `src/Core/RetroCore.Machines.Base.Scheduler/src/VideoStandard.cs`
- `.csproj` + `docs/README.md` for the new package
- Unit test project: `tests/*.csproj` + `DeviceSchedulerTests.cs` + `EmuTimeTests.cs`

### Modify
- `src/Core/RetroCore.Machines.Base/src/MachineBase.cs` — add the scheduler property + forwarders.
- `src/Core/RetroCore.Machines.Base/src/RetroCore.Machines.Base.csproj` — add `ProjectReference` to the new scheduler package.
- (Optionally, if user picks option 4a above) `src/Core/RetroCore.CPU.Base/src/CpuBase.cs` — add `OnClockOut` delegate.

### Read-only reference (do not modify)
- `Emulated.HW/Common/Scheduler/*.cs` — the source of truth you're porting from.
- `Emulated.HW/Common/Machine/MachineBase.cs` lines 2130–2305 — how it wires up.
- `Emulated.HW/Memory/InteruptInfo.cs` — if user picks option 3(B).

---

## 5. Ambiguities — ASK before choosing

Four decisions. Present all four to the user as a numbered list in your FIRST message and wait for answers:

1. **Scheduler tick parameter type** — option 3(A) `SchedulerTick` struct (NuGet-clean) or 3(B) port `InterruptInfo` (legacy-parity)?
2. **Clock-out wiring** — port `OnClockOut` to NuGet `CpuBase` (§3.3(a)), or leave it to each machine's Run loop (§3.3(b))?
3. **Include `ChipWrapper`?** — it depends on legacy `IChip`. If the user wants NuGet chips to auto-register via `ChipRegistry`, we need this; otherwise skip.
4. **Include `ThrottleManager`?** — it overlaps `CpuBase.ClockSpeed` which is already in place. User may have killed it off in recent legacy work.

---

## 6. Outcome — what "done" looks like

1. New package builds clean. `dotnet build src/Core/RetroCore.Machines.Base.Scheduler/src/*.csproj -c Release` succeeds with 0 errors and no new warnings.
2. `RetroCore.Machines.Base` builds against the new package dependency.
3. All existing tests still pass: `src/Machines/Tiki/RetroCore.Machines.Tiki100`, `.Machines.Dragon`, `.Machines.AppleII` test projects run green.
4. New unit tests pass (see §7).
5. No concrete NuGet machine is REQUIRED to adopt the scheduler in this pass — just make it available. The NuGet Tiki-100 machine MAY be migrated to use it as a proof-of-concept if time permits, but that's a separate follow-up task.
6. Commit with a message: "Port DeviceScheduler + EmuTime from legacy Emulated.HW/Common/Scheduler into new RetroCore.Machines.Base.Scheduler package".

---

## 7. Validation — how to prove it's right

### Unit tests (new, in this package)

`EmuTimeTests.cs`:
- `NanosecondsPerTick_At_1MHz_Equals_1000` — feed 1_000_000 Hz, expect 1000 ns/tick.
- `NanosecondsPerTick_At_890kHz_Legacy_DragonClock` — expect ≈1123 ns/tick.
- `Equality_And_Comparison` — two EmuTimes with same `Nanoseconds` compare equal, ordering works.
- `Zero_And_MaxValue` — static fields have correct values.

`DeviceSchedulerTests.cs`:
- `NoDevicesRegistered_ProcessTickIsZeroCost` — call `ProcessTick` 10_000 times on an empty scheduler, assert `DebugProcessTickCallCount` increments (or measure it doesn't throw).
- `Device50Hz_At_1MHz_FiresEvery20000Ticks` — register a test device at 50 Hz with CPU=1 MHz, call `ProcessTick` 1_000_000 times, assert device's Clock count is 50.
- `Device_RegisteredByInterval_FiresAtExactInterval` — register at `tickInterval=100`, call `ProcessTick` 1000 times, assert count = 10.
- `TwoDevices_DifferentFrequencies_FireIndependently` — 50 Hz and 100 Hz device, verify independent counts.
- `ResetScheduling_ZeroesTick_And_ReschedulesAllDevices` — after reset, `_currentCpuTick = 0` and `NextTick` = `TickInterval` for every device.
- `UpdateCpuClockSpeed_RecalculatesIntervals` — change CPU speed mid-run, verify the device frequency is preserved.
- `UnregisterDevice_RemovesFromList_ReturnsTrue_SecondCallReturnsFalse` — lifecycle.

### Sanity / integration smoke

- Tiki-100 unit tests (22 tests) still pass with only the MachineBase reference added — no use of the scheduler yet.
- Dragon tests (69) still pass.
- Demo app (`retrocore-cli`) launches, attaches Tiki, attaches Dragon, attaches Apple II. No new exceptions in the overlay output.

### Behaviour check

Manually sanity-check one number: at CPU = 890_000 Hz with a device registered at 50 Hz, the scheduler should compute `tickInterval = round(890000 / 50) = 17800`. Assert that in a test — matches legacy exactly.

---

## 8. What to return

1. Commit SHA for the port.
2. A summary showing:
   - Files added (list).
   - Files modified (list).
   - Line counts per new file (to show fidelity to legacy).
   - Test results: "Scheduler 15/15, MachineBase parity tests 22/22, Dragon 69/69, Tiki 22/22, AppleII 15/15".
3. Any divergence from legacy, with its rationale. If zero, say so.
4. The four ambiguity answers you chose (user's answers to §5).

---

## 9. Hard rules — failing any voids the PR

- **PORT — don't reinvent.** If you find yourself writing an algorithm that isn't in the legacy, STOP and ask.
- If the legacy code has a comment, keep it — translate only if the class name changed.
- If a NuGet ecosystem piece is missing (like `OnClockOut`), surface it in §5 and wait for the user to answer. Do not silently route around it.
- No `Microsoft.Extensions.Logging` — use `RetroCore.Common.Logger`.
- No LINQ, no `foreach`, no `async`/`await`, no `Silk.NET`.
- One public type per file, filename matches type.
- All new code passes `dotnet format`.
- Tests must be real — no `Assert.IsTrue(true)` / `Assert.Pass()` filler.

Begin by reading the legacy files listed in §2, then post your answers to §5 before writing any code.
