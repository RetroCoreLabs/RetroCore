# RetroCore.Hosting

UI-framework-neutral hosting layer that runs a `MachineBase` on a dedicated
background thread and hands its display, audio, input, and debug surfaces to
**any** front end — Avalonia desktop (`RetroCore.Desktop`), a future
Blazor web host, or the SDL2 runner — without leaking a UI toolkit into the
emulation core.

## Why this package exists

A front end must never run the CPU on its UI thread (it would stall rendering),
and it must never read the framebuffer while the emulation thread is writing it
(tearing / races). This package owns that threading contract once, so every
front end gets the same correct, lock-light plumbing instead of re-inventing it.

## What's in here (v0.1.0)

- `EmulationEngine` — owns the attached `MachineBase`, runs it on one dedicated
  `Thread`, paces each `Run(budget)` slice to the machine's CPU clock, and exposes
  the thread-safe surfaces below. Honours a cooperative pause/run flag so a
  debugger can park the loop without cross-thread CPU mutation.
- Speed: `EmulationEngine.SpeedPercent` (10-1000, default 100) scales the cycles each
  frame gets; `FullSpeed` stops waiting altogether. The engine alone holds the speed of an attached
  machine: `MachineBase.SetHostPaces` switches the machine's own CPU limit off until it is detached.
  `FramePacer` adds the frames' time up, so a late wait is made up by the next frame; while a sound
  device pulls, it makes the frames up to half a percent longer or shorter to keep the sound buffer
  filled. On a computer that is too slow for the machine, `SoundStretch` plays the sound slower by
  the same part as the machine, so it is lower but whole. `RatedClockHz`, `TargetClockHz` and
  `MeasuredClockHz` give the real machine's clock, the clock the setting asks for, and the clock
  actually reached.
- `PictureFollower` lets a frame end where a picture of the machine's screen ends
  (`IDisplayChip.PictureDone`), so a 50 Hz machine gives 50 whole pictures a second at even times. A
  screen without that signal gets frames of `1 / TargetFps`.
- `EmulationEngine.PauseWithNotice` — pauses like any pause and shows why until the user carries
  on; the memory limit uses it.
- `FrameBufferExchange` — triple-buffered `uint[]` ARGB hand-off. The emulation
  thread publishes the latest frame with an `Interlocked` index swap; the UI
  thread always reads the newest complete frame, never a half-written one. No
  per-frame allocation.
- `InputEventQueue` — single-producer/single-consumer ring of value-type host
  input events (key / text / pointer-delta+buttons / keyboard joystick key). UI thread
  enqueues; the emulation thread drains at the top of each tick.
- `AudioPump` + `IAudioOutput` — the engine forwards the machine's
  `ISoundMixer.Render` through a pull pump; the concrete audio backend (PortAudio,
  WebAudio, SDL) is injected by the front end.
- `DebugGate` — lazily attaches a `DapDebugSession` only when a debugger is
  opened (zero hot-path cost otherwise); optional TCP listener for external
  VS Code on the same in-process session.
- `StorageActivityHub` — aggregates `MachineStorageManager.BlockActivity` into
  per-controller/unit pulse+decay state that drives front-end disk LEDs.

## Depends on

- `RetroCore.Abstractions` (display / input / sound contracts)
- `RetroCore.Machines.Base` (MachineBase + capability interfaces)
- `RetroCore.Debugger.Dap.Server` (DapDebugSession)

No Avalonia, no SDL, no CLI dependency — that is the whole point.

## License

MIT — see [LICENSE](https://github.com/RetroCoreLabs/RetroCore/blob/main/LICENSE)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Hosting
```

## Usage

```csharp
using RetroCore.Hosting;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->

## Controller ports

`EmulationEngine` owns the pad inbox (`Gamepads`) and the controller router (`Controllers`): the machine is attached to the router with the rest, keyboard joystick keys come through the input queue as `ControllerKeyDown` / `ControllerKeyUp`, and the router maps everything onto the machine once per drain. See `src/docs/architecture/controller-input-design.md`.
