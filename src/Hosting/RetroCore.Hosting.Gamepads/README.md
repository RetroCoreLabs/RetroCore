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

Only SDL3's gamepad subsystem is started: no window, no video, no audio. The console program's
window, sound and keyboard stay on SDL2.

## What it does not do

The reader does not map pads onto a machine. That is the controller router in
`RetroCore.Abstractions.Controllers`, which reads the inbox once per frame on the
machine's thread and applies each port's settings.

## Not verified

Written and tested without a pad attached: the button table, the trigger threshold, the axis
signs and the hot-plug comparison are unit tested; reading a real pad is not.
