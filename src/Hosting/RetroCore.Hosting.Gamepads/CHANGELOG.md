# Changelog — RetroCore.Hosting.Gamepads

## Unreleased

- `SdlParts` starts and stops the parts of SDL3 under one lock; the sound uses it too.
- SDL3 for Linux and macOS is inside the programs, as it was for Windows (SDL3-CS.Linux and
  SDL3-CS.MacOS 3.4.20). macOS is not tried.
- Linux: SDL3 is found when only its library package is installed (`libSDL3.so.0`); before, game
  pads needed the package for programmers too.
- The SDL3 game pad reader (`SdlGamepadReader`) and its background thread
  (`GamepadPollThread`), publishing into the shared `GamepadInbox`. They replace the window
  program's XInput poller and the console program's SDL2 joystick manager.
- Linux: a pad plugged in while the program runs is found. The reader pumps SDL3's events, the
  only place where SDL3 on Linux looks for new pads.
