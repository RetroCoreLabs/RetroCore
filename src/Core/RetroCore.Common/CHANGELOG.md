# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added - a D at the end makes a number ten-based (2027-01-02)
- **`NumberText`** reads `124D` as well as `D124`, as it reads `1234B` for eight-based. In a sixteen-based
  number (`0x1D`, or at a prompt set to hex) D is still a digit.

### Added - the licences of the work of others
- `ThirdPartyNotices.FindAll()` finds the notices embedded in the RetroCore DLLs of the running program.

### Added - one description of a program for all file formats (2026-12-29)
- **`ProgramImage`** says what goes where in memory and where the program starts. **`ProgramFileReader`**
  makes one from a file and tells by the content whether the file is of its format. Readers: Motorola
  S-record, Intel HEX and ELF.
- `ProgramImage.EntrySegment` is the code segment an Intel HEX file for the 8086 names for its start.
- An Intel HEX file whose start address record has the wrong length is now refused.

### Added - system libraries by their Linux package name (2026-12-29)
- **`SystemLibrary.AlsoTry`** lets native bindings find a library that is installed only under its
  name with the version (`libSDL3.so.0`), as Debian and Ubuntu do.

### Added - files that are always whole (2026-12-28)
- **`WholeFile.Write`** replaces a file in one step: a program killed while it writes leaves the old
  file or the new one, never half of one. On Windows it also replaces a file that
  another program has open and lets others delete, and waits up to two seconds for one that is held
  (a virus scanner).

### Changed — the default log file is in the hidden folder (2026-12-04)
- **`Logger`**: with no log file set, the file destination writes `file-trace.txt` in RetroCore's
  hidden folder's `Logs` (`RetroCorePaths.GetLogsRoot`, `%LOCALAPPDATA%\RetroCore\Logs`), not
  `%LOCALAPPDATA%\trace`.
### Added — memory limit
- **`MemoryLimitMonitor` / `ProcessMemory`** check the private bytes of the process once a second
  on a thread of their own and raise a warning at 75 % and the limit at 100 % (default 4 GB).

### Changed — the log goes to several places at once
- **`Logger.LogDestination` is a set of flags**: console, trace, event (a log window), file and
  NATS can be on together. `SetDestination` still replaces the set; new `EnableDestination`,
  `DisableDestination` and `IsDestinationEnabled` change one place without touching the others.
  Before, opening a log window switched file logging off.
- **`SetLogFile` / `GetLogFile`** choose the file the File destination writes to (default
  file-trace.txt in the local app data trace folder, as before). File writes are now locked, since
  the emulation thread and the UI thread both log.
- **The Nats destination sends again**, through a receiver the host sets with `SetNatsSink`
  (`Logger.ILogLineSink`); the NATS client itself lives in `RetroCore.Logging.Nats`, so this
  package keeps no NATS dependency. Lines keep the legacy shape: `level; message`.
- **`TryParseDestinations` / `FormatDestinations`** read and write a list such as
  `console,file,nats`, for command-line flags, settings files and console commands.

### Changed
- `ElfReader` reads ELF64 as well as ELF32, and returns the `SHT_SYMTAB` symbol table
  (`ElfInfo.Symbols`, `ElfInfo.TryGetSymbol`). Addresses and sizes are now `ulong`.
  Every offset and size is checked against the file, and a `PT_LOAD` segment whose
  `p_filesz` is larger than `p_memsz` is rejected (gABI chapter 5). Tested against
  `rv32ui-p-simple` and `rv64ui-p-simple` with values taken from `readelf`.

### Added
- Initial package skeleton carved out of the RetroCore monorepo.
- `Logger` purpose-built static API for hardware / CPU / device debug output (Console / Trace / Event / File / Disabled destinations), ported from `Emulated.Lib\Logger.cs` with all comments preserved.
- `Numeric` (parse + format) ported from `Emulated.Lib\Numeric.cs`.

### Removed vs Emulated.Lib
- NATS destination wiring (the `LogDestination.Nats` enum value is preserved for API compatibility but routes to no-op; a NATS-transport package will be added separately if needed).

### Intentionally NOT in this package
- **No `Microsoft.Extensions.Logging` integration.** Hardware debug logging has different requirements (address context, partial-line writes, hardware-specific level categories, branch-predictable hot-path filter). Bridging to ILogger adds cost with no benefit for an emulation workload.
