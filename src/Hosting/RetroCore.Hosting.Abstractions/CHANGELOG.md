# Changelog

All notable changes to `RetroCore.Hosting.Abstractions` are documented
here. Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/);
versions follow [SemVer](https://semver.org/).

## [Unreleased]

### Added - arguments given beside the saved settings (2026-12-29)
- **`IMachineSavedSettings.RememberGivenArguments(machine, args)`**: what `machine.start --args` gave a machine, so
  that a save of the setup can keep it. Implementers must add it.

### Added - a disk from the command line in the settings
- **`IMachineSavedSettings.KeepDisk`** (2026-12-29) notes the disk in one drive in the running settings.
  Implementers must add it.

### Added - speed percentage
- **`IMachineSpeedControl` has a speed setting**: `SpeedPercent`, `SetSpeedPercent(percent)` and
  `RatedClockHz`, next to full speed. Implementers must add the three members.

### Changed — log levels are the emulator logger's own
- **`LogLevel` has the emulator logger's ten levels**, in its order: Opcodes, CPU, Device,
  Machine, Trace, Debug, Information, Warning, Error, Fatal. It had five (Trace, Debug, Info,
  Warning, Error), which folded four detailed levels into Trace and Fatal into Error, so a log
  window could not show or filter what the code logged. `Info` is now `Information`.

### Added

- Initial release — `IDisplaySurface`, `IMachineSession`, `IMachineCatalogue`,
  `MachineCatalogueEntry`, `ILogBridge`, `IRunnerServiceCollection`, and
  named delegates in `Delegates.cs`.
