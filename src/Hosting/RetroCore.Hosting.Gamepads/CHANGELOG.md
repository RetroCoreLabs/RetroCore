# Changelog — RetroCore.Hosting.Gamepads

## Unreleased

- The SDL3 game pad reader (`SdlGamepadReader`) and its background thread
  (`GamepadPollThread`), publishing into the shared `GamepadInbox`. They replace the window
  program's XInput poller and the console program's SDL2 joystick manager.
