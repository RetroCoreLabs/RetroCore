# RetroCore.Hosting.Gamepads

The host's game pad reader for the RetroCore emulation framework. Both front ends use it: the
window program on a background thread, the console program once per frame in its own loop.

The design is `src/docs/architecture/controller-input-design.md`.

## Ships

- `SdlGamepadReader`: reads every game pad through SDL3 and publishes each pad's state into the
  shared `GamepadInbox` (in `RetroCore.Abstractions.Controllers`). `Start`,
  `Poll`, `Stop`, all on one thread. Hot-plug by SDL3 instance id, any number of pads; the inbox
  gives each pad the lowest free number (pad 1, pad 2, ...).
- `GamepadPollThread`: runs a reader on a background thread every 8 ms.
- `SdlParts`: starts and stops a part of SDL3 (game pads, sound) under one lock, because the pads
  and the sound start on different threads.

The reader starts only SDL3's gamepad subsystem: no window, no video, no audio. The sound part is
started by `RetroCore.UI.Sdl2`, the window and keyboard by the console program.

The project brings the SDL3 library for Windows, Linux and macOS (the packages SDL3-CS.Windows,
.Linux and .MacOS), so nothing has to be installed. The licence texts of SDL3 and SDL3-CS (both zlib)
are in `licenses`. macOS is not tried.

## What it does not do

The reader does not map pads onto a machine. That is the controller router in
`RetroCore.Abstractions.Controllers`, which reads the inbox once per frame on the
machine's thread and applies each port's settings.

## Not verified

Written and tested without a pad attached: the button table, the trigger threshold, the axis
signs and the hot-plug comparison are unit tested; reading a real pad is not.
