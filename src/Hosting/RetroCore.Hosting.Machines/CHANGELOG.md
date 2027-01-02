# Changelog

All notable changes to `RetroCore.Hosting.Machines` will be documented in
this file. Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added - the ROM window and free ROMs as commands (2027-01-02)

- `ui.roms.open` opens the ROM window of the window program, and `machine.rom.download` is registered for every host.

### Added - the keys of the cassette deck as commands (2027-01-02)

- The shared start-up registers the `tape.*` commands (play, stop, record, rewind, wind to the end, move, status), so the
  console, a script and the MCP server can work the cassette deck of any machine as the storage window does.

### Fixed - a computer that cannot run generated code (2026-12-31)

- A machine that asks for generated code there starts and runs without it, and one line says so: in the notes of the
  start, at `machine.option` and in the red strip of the window.

### Fixed - the number base of the machine before (2026-12-29)

- After an ND-100, which sets octal, the next machine also read and showed numbers in octal. The base a machine
  brings now goes with it; one chosen with `radix` stays.

### Added - help for each machine (2026-12-28)

- `ui.help.open`, `ui.help.close` and `ui.help.atstart`, with `IShellWindow.OpenHelp`, `CloseHelp` and `SetHelpAtStart`.
- `MachineHelpAtStart`: the rule for showing help by itself at a machine's first start, for both programs, and
  `AppSettings.TakeHelpLine` for the line of retrocore-cli.

### Changed — the machine takes the mouse on a click (2026-12-29)

- `PointerCapture.Take` (`MouseTake`: Click, Move, Never) says when the mouse is captured; Click is the
  default, where moving into the picture captured before. While a click is waited for
  (`WaitsForClick`) nothing of the mouse goes to the machine, and neither does the click that
  captures: the host reports it with `ButtonPressed`, `ButtonReleased` and `ClickInPicture`.
- The choice is saved in preferences.txt as `mouse-capture=click|move|never`
  (`AppSettings.SavedMouseTake`). `mouse.capture` takes the three words for one run, next to on and off
  for the running machine; the mouse is captured only when both allow it.

### Added - machine.option (2026-12-29)

- `machine.option [NAME] [VALUE] [--restart]` shows the options of the selected machine or changes one, from the
  command line, a startup script or MCP.

### Added

- `MachineStartSettings.KeepDisk` (2026-12-29), for `machine.mount`, `machine.unmount` and `media.mount`.

### Fixed

- `machine.setup.save` and `saveas` also save the options given with `machine.start --args` or on the command line
  (`MachineStartSettings.RememberGivenArguments`), and name the arguments a setup cannot hold.
- "Save over" (`MachineConfigStore.SaveSetup`) writes into the setup this program uses, not into the one
  another program has put in use since; `MachineSetupStore.GetCurrentName` reads the choice on disk
  once per program (2026-12-28).
- Battery-backed memory left by an older program does not replace newer memory in the setup, and
  nothing of an earlier conversion is deleted.
- `FolderMove` takes error 5 for a held file on Windows only. On Linux 5 is a disk fault, and it was
  tried again for two seconds.

### Added — the RETROCORE_HOME variable names the data folder (2026-12-26)

- `RetroCoreHome.OpenForThisProcess` reads the environment variable `RETROCORE_HOME`: when it is set
  and not empty, the folder it names is the data root for the run, opened as `--home` is (the
  user's pointer file is neither read nor written). `--home` wins over it. New
  `OpenFromVariableForThisProcess(value)`, `IsFromVariable`, `IsGivenForRun` and `GivenBy`.
- `Describe`, `DescribePointer` and `MissingMessage` say when the variable (or `--home`) is in force.
  `MoveHome`, `PickHome` and `storage.home default` say in words that such a data root cannot be
  moved or changed from inside the program, where RetroFrame's refusal was an exception before.
- `MachineConfigStore.RefuseIfUserFolder` also refuses the folder `RETROCORE_HOME` names.

### Added — a recorder for a slow window loop (2026-12-10)

- `LoopStallRecorder` (Session): the window loop names the step it is in, and a thread of its own
  writes a `[window]` line when one step lasts 1 s, when it lasts 5 s, when it ends, and when the
  whole program stood still. retrocore-cli uses it for its picture window.

### Added — console output on a thread of its own (2026-12-10)
- `ConsoleOutputQueue` (`Console/ConsoleOutputQueue.cs`): `InstallOnConsole()` puts standard output
  and standard error behind one queue with one writer thread, so `Console.Write`, the log and the
  text console return at once on every thread. A Windows console holds every write while text is
  selected in its window (one mouse click starts a selection with QuickEdit on); before, the thread
  that wrote stood still for that time: the main loop of a run with no window (measured), and the
  machine thread when the log writes to the console. Text waits in memory up to 4 million
  characters; more is dropped, counted and said on the console. retrocore-cli installs it as its
  first statement.

### Changed — the pointer file names the data root (house UI guide section 17, settled 2026-12-04)
- RetroFrame.Storage `0.1.0-local.20261204112703` (RetroFrame commit 4f05956). `RetroCoreHome` now
  follows its rules: `%USERPROFILE%\RetroCore\data-root.json` (`{"dataRoot": "..."}`) names the data
  root (`AppFolders.Home`), which holds everything RetroCore keeps in its own layout (`config.json` and
  `preferences.txt` at the top, `Machines`, `Themes`, `Exports`, `Cache`, `Downloads`, `Screenshots`).
  The hidden folder `%LOCALAPPDATA%\RetroCore` holds the logs and `crash.log` only. No `Settings`
  folder: `MachineConfigStore.ResolveSettingsRoot` and `AppSettings` read and write config.json at the
  top of the data root, where it always was.
- First start with no pointer: the existing `Documents\RetroCore` (asked from Windows with
  `SpecialFolder.MyDocuments`, `RetroCoreHome.DocumentsFolder`) is taken over with
  `AppFolders.UseHome(folder, takeOver: true)`, which writes only its marker `retro-home.json` and the
  pointer; nothing else is touched. A fixed folder that already holds the marker is left as the data root.
- `RetroCoreHome.PointerPath` and `DescribePointer` replace `NotePath`; `storage` lists the data root,
  the folders and the pointer file; `storage.move` moves the data root as a whole (`AppFolders.MoveHome`)
  and the pointer names the new place. While the data root is missing the hidden folder is still given
  to `RetroCorePaths`, so the logs keep their place.
- `MachineArchive.ForThisProcess` takes `AppFolders.Machines` and `AppFolders.Exports` when a home is in use.
- The `RETROCORE_ROOT` environment variable is not read any more: `RetroCoreHome.OpenForThisProcess`
  no longer checks it, and returns the home a test already gave (`UseForThisProcess`) without reading
  or writing the user's folders. `MachineConfigStore.ResolveRoot` uses the folders given to
  `RetroCorePaths` in its place. Tests give their own folders in code
  (`RetroCorePaths.UseFoldersUntilDisposed`, or a `RetroCoreHome` over `new AppFolders(...)` with
  temporary roots).

### Added — export all machines, a choice when the name is taken, import several files (2026-12-04)
- **`MachineArchive.ExportAll`** and **`machine.export-setup all`**: every named setup of every
  machine, ONE `.retrocore-setup` file per setup (never one large file), into a new folder
  `Exports\All machines <date> <time>` as `<machine type> - <setup>.retrocore-setup`. The same code as
  one setup's export; the free space for the whole set is checked first; progress over the whole set;
  cancel removes the folder. A setup that cannot be exported (an image not on disk) is named and left out.
- **The name is taken** on import: `MachineArchiveNameChoice` Ask / NewName / Replace.
  `ImportSetup(..., Replace)` gives the imported setup the name and keeps the old one as
  `<name> (old copy <date> <time>)`; NewName gives `<name> (2)`; Ask stops before anything is unpacked
  (`NeedsReplace`). A whole-machine backup with NewName brings every setup in it in as a NEW setup of
  that machine (through the setup export and import code), with the disk images and ROMs it uses;
  `machine.import new-name <file>`.
- **Several files at once**: `MachineArchive.Inspect` (one `MachineArchiveImportItem` per file: kind,
  machine, setup, size, name taken, problem; checked, New name by default) and `ImportMany` (each row's
  choice; a refused file is named and the rest go in; cancel takes back everything the list did).
  **`machine.import-setup <files or folders> [new-name|overwrite] [skip <names>]`**; a folder means every
  setup and machine file in it. With no word a taken setup name still becomes `<name> (2)`.

### Added — export and import a setup, and whole-machine backups (2026-12-04)
- **`MachineArchive`** and the commands **`machine.export-setup <machine> <setup> [file]`** and
  **`machine.import-setup <file>`**: one named setup as one `.retrocore-setup` file: its own folder and
  only the disk images, cartridge and ROMs it uses. Import adds a NEW setup to its machine type (a
  taken name becomes `<name> (2)`), never touches other setups, and never overwrites a disk image or
  ROM (the same file by SHA-256 is used as it is; a different file of the same name gets a new name
  and the setup points to it).
- **`machine.export <machine> [file]`** and **`machine.import [replace] <file>`**: the whole machine
  folder as one `.retrocore-machine` backup. Restoring over a machine folder that is there needs
  `replace`; the old folder is kept as `<folder> (old copy <date> <time>)`. Never a `(2)` machine folder.
- Both kinds carry the manifest `retrocore-machine.json` (kind, machine, models, description, app
  version, date, every file with size and SHA-256). Import checks the manifest, every file and the
  free space first and refuses a wrong or damaged file with nothing left behind. Export checks the
  free space on the target drive first. Progress and cancel for big disks.

### Fixed — `ui.dialog.press` takes the whole words (2026-12-04)
- The words take the rest of the line, quotes optional: `ui.dialog.press Don't save` presses
  "Don't save". Before, only the first word reached the window.

### Changed — start options as one table; settings commands in both programs (2026-12-04)
- **`StartOptions`** is now RetroCore's option table (`StartOptions.Specs`, one `OptionSpec` per option)
  on the general reader `OptionTable` (Emulation.Abstractions). No hand-written parsing loop is left.
  `Parse(args, extra)` and `HelpText(host, extra)` take a machine package's own table; the Mac IIci
  options moved to `MacIIciStartOptions.Options`. `Result` gives every option read. `StartOptionInfo`
  and `StartOptions.All` (added earlier the same day) are replaced by `OptionSpec` and `Specs`.
- **`--script`** text: with `--machine` it runs while the machine is paused, after the machine's own
  `startup-<id>.cli`, in both programs.
- **`IAppSettingsStore`**: the `settings` commands work over any store. `AppSettings` is retrocore-cli's
  (the files); the desktop app gives its in-memory settings. `settings.speed` reads a percentage with
  `OptionValues.TryPercent`, the same reader as `--speed`.
- **`AppSettings`**: `SavedDapPort`, `SavedMcpPort` (read with `OptionValues.TryPort`) and `SavedText`
  for the log keys (`log-to`, `log-file`, `nats-server`, `nats-subject`); retrocore-cli uses them unless
  a start option gives its own. `SavedSpeedPercent` reads with `OptionValues.TryPercent`.

### Added — one set of start options for both programs (2026-12-04)
- **`StartOptions`**: reads the start options of the desktop app and retrocore-cli with one piece of
  code, with one help text (`HelpText(StartHost)`) carrying each program's notes. A wrong or missing
  value is a problem naming the option and what it takes; both programs stop on it.
  `MachineCreateCommand` and `MachineSwitches` give both the same machine start.
- **`AppSettings`** and the `settings` commands (`AppSettingsCommandModule`, registered by
  retrocore-cli): the machine used last, the favourites, the recent list (`config.json`) and the speed
  choice (`preferences.txt`), read and written with the desktop app's rules, keeping the rest of each
  file.

### Changed — the default home is %USERPROFILE%\RetroCore (2026-12-04)
- RetroFrame.Storage and RetroFrame.Avalonia pinned to 0.1.0-local.20261204094016 (RetroFrame
  e6c712e), whose default home has no "RetroCore Labs" folder.

### Changed — folders without Avalonia (2026-12-04)
- AppFolders now comes from the `RetroFrame.Storage` package (namespace `RetroFrame.Storage`), which
  holds RetroFrame's folder code and no Avalonia. The `RetroFrame.Avalonia` reference is gone, so
  retrocore-cli no longer pulls in a window toolkit through this library (`NoWindowToolkitTests`
  checks it). The desktop app keeps `RetroFrame.Avalonia`, which depends on `RetroFrame.Storage`.

### Added — where files live (2026-12-04)
- **`RetroCoreHome`**: where RetroCore keeps its files, for both hosts, over RetroFrame's
  `AppFolders.For("RetroCore")` (new dependency: at first the `RetroFrame.Avalonia` package, now `RetroFrame.Storage`). The first start
  with no `home.json` keeps the old `Documents\RetroCore` as the home and copies nothing; a missing
  home is reported and never made empty (`TryAgain`, `PickHome`, `UseDefaultHome`); `MoveHome`
  moves the whole home (free space checked, copied, checked, the old one kept).
- **`storage`**, **`storage.move <folder>`**, **`storage.home retry|default|<folder>`**
  (`StorageCommandModule`), registered by the shared bootstrap for both hosts and MCP.
- **`MachineConfigStore.ResolveSettingsRoot`**: the `Settings` folder of the settings root, where
  config.json lives. A test run also refuses the user's home and its `Settings` folder (`RefuseIfUserFolder`).

### Added — the window's commands and the machine list
- **`MachineList`**: the machine list every host shows alike: Favourites, Recent, All machines,
  the last grouped by CPU, brand or A-Z. A machine that states no brand or CPU goes under "Other".
- **`ui.*`**: `ui.sidepanel.set`/`cycle`, `ui.machines.group`/`list`/`select`/`start`,
  `ui.settings.open`, `ui.theme.set`, `ui.icons.coloured`, `ui.state`, through `IShellWindow` that
  a window host puts in `ShellWindowSource`. A host without a window says so; `ui.machines.list`
  works in every host.
- **`ui.settings.save`, `ui.settings.cancel`**: the Settings tab's Save and Cancel buttons (nothing in
  Settings is stored before Save). **`ui.machines.favourite <id> on|off`**: the machine row menu's
  star. **`ui.dialog.list`, `ui.dialog.press <words>`**: read and answer an open question window (for
  example "Stop the machine and close?") as a person would. New `IShellWindow` members for them.
- **`MachineKind` and `MachineKinds.Of`**: a machine's family (home computer, personal computer, Mac,
  workstation, minicomputer, mainframe, terminal, games console, other machine) from its own tags and
  maker, never from its id; the window app gives each machine row that family's icon.
  **`ui.machines.kinds`** prints it for every machine, in every host.

### Added — console keys
- **`console.key <port> [key]`** lists or presses the operator keys of a console (REQUEST, END,
  CANCEL, READY, NOT READY of an IBM 3215), from `IConsoleKeysMachine`.
- **`ConsoleTerminals.Matches`**: a host can see that a machine's ports changed after it attached.

### Added — memory limit
- **`MemoryLimitGuard` and `memory.limit`**: both hosts warn at 75 % of the memory limit and pause
  the running machine at the limit (`docs/architecture/memory-limit.md`).

### Changed — a detached machine is released
- **`MachineSession`'s default shutdown disposes a machine that is `IDisposable`** (it used to do
  nothing). A PC/AT with a modem holds a listening TCP port; before this the port stayed taken
  after its machine was gone, so the next machine could not take calls on it.

### Changed — log bridge
- **`LoggerLogBridge` maps every level one to one** (no folding), and asks the logger for any
  level a subscriber wants, Opcodes included. The source level follows the subscribers down and
  back up: giving up Opcodes turns per-instruction logging off again, never below the level the
  process had before the first subscribe.
- **The bridge adds the event channel instead of replacing the destination**: console, file and
  NATS keep running while a log window is open, and closing it takes only the event channel away.

### Changed — online media
- **The bootstrap hands the machine catalogue to `media.*`**, so `media.pack` can build the indexes
  of every machine the host knows.

### Changed — machine startup script is one per machine
- **`Session.MachineStartupScript` names the script after the machine id**: `startup-<id>.cli`
  (`startup-mac512.cli`, `startup-macIIci.cli`) in the machine's home folder, one per machine,
  no shared file and no fallback. The folder-name form takes the id as well. A shared script
  mounted a System 7 floppy into a Macintosh 512K, whose ROM cannot read it: a Sad Mac at every
  start.

### Added — machine startup script
- **`Session.MachineStartupScript`** says where a machine's own startup script lives
  (in the machine's home folder under the Machines root), resolves it only when the
  file exists, and writes the all-comments template a new one starts with. A host runs it through
  its `ScriptHost` after the machine's saved options, ports and media are applied; the desktop app
  does, and its Script Editor edits the same file.

### Added — online media
- **`media.*` is registered at bootstrap** with the machine session (`MediaCommandModule`),
  and skipped by the reflection scan, the same way as `mouse.*`.

### Changed
- **`MachineAttachmentInfo.Refresh` walks the bus through the shared
  `ChipDiscovery.Collect`** (`Emulation.Abstractions`) instead of its own copy of the
  device-list walk. Same chips, same space names, same scheduler frequencies; one walk for
  the Cli and the Avalonia chip inspector.

### Added
- **`MachineAttachmentInfo`** — internal `IMachineAttachmentInfo`
  implementation registered by `CliIntegrationBootstrap` into the runner
  service container. Refreshed on every `session.OnAttached` /
  `OnDetached` so the gate evaluator and chip-browser commands always see
  a current snapshot of the attached machine's chips, CPU type, and
  `[Machine].Family`.
- Bootstrap subscribes to `session.OnAttached` / `OnDetached` and calls
  `MachineAttachmentInfo.Refresh(machine)` so the snapshot stays current.
  Chip / CPU / family activation gates re-evaluate via the existing
  `HostChanged` event chain (no new wiring needed in the registry).
- `MachineCatalogue` — reflection-scans configured paths for
  `[Machine]`-decorated DLLs.
- `MachineSession` — owns exactly one machine; atomic
  attach / detach / switch.
- `NullDisplaySurface` — fallback `IDisplaySurface` for non-graphical
  runners.
- `RunnerServiceCollection` — minimal DI shim implementing
  `IRunnerServiceCollection`.
- `CliIntegrationBootstrap` — one-call wiring of registry, session,
  dispatcher, scripting, and built-in modules.
