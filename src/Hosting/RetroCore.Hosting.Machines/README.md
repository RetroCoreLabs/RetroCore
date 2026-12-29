# RetroCore.Hosting.Machines

Runtime implementations of the host-integration contracts defined in
`RetroCore.Hosting.Abstractions`. Glue code shared by the console,
SDL2, and Avalonia runners — everything that doesn't need UI-framework
specifics but is too concrete to live in a zero-dep abstractions package.

## What's in here

- `MachineCatalogue` — five-path discovery scanner that reads `[Machine]`
  attributes off every `MachineBase`-derived class in every scanned DLL,
  producing `MachineCatalogueEntry` records.
- `MachineSession` — single-slot machine owner with atomic
  attach / detach / switch under an internal lock.
- `NullDisplaySurface` — `IsAvailable = false` fallback for hosts without
  graphics.
- `RunnerServiceCollection` — dictionary-backed minimal DI container
  implementing `IRunnerServiceCollection`.
- `CliIntegrationBootstrap` — the shared wiring helper every runner
  calls (steps 2–7 and step 9 of the startup flow).
- `Config/MachineSetupStore`, `Config/MachineConfigStore` — saved machine
  settings as named setups per board (`Setups/<board>/<setup>/`), each with
  its own BIOS settings, which the running machine reads and writes there itself.
- `Config/MachineStartSettings` — the one start path both programs use: a
  machine that `machine.start` / `create` / `switch` / `poweroff` attaches gets
  its setup's options, cards, printers, controllers, port connections,
  cartridge and disks before its CPU runs.
- `Config/MachineSetupCommandModule` — the `machine.setup.*` commands (list,
  show, load, save, saveas, rename, delete).
- `Console/ConsoleCommandModule` — the `console.*` commands, among them the
  machine's shared serial server: `console.mux <port> [telnet|ssh] [local|all]`,
  `console.mux status`, `console.mux stop`, `console.mux.key ctrl-<char>`,
  `console.mux.banner <text>` and the SSH login `console.mux.ssh.user <name>`,
  `console.mux.ssh.password <text>`, `console.mux.ssh.keys <file>`; the SSH host key is made
  once in `ssh-host-key.pem` in the machine's folder (design
  `docs/architecture/serial-port-shared-server-design.md`). The server
  stops with the machine, so a machine that should always have it carries the
  lines in its startup script: `console.mux.save` writes them there.
  3270 terminals share the same telnet port (2026-12-02): `console.mux.3270 auto|on|off`,
  `.extended on|off`, `.wait <ms>`, `.model <2-5>`, `.assign first-free|named`,
  `.grouped-to-any on|off`, `.busy-text <text>`; `console.mux.3270` with no value lists them
  all with their help and value now, and `console.mux status` lists the machine's 3270
  display stations (address, model, group, free or busy and who holds it). The rules for
  each line live in `SharedSerialServerOptions` (Transports.Tcp); the commands only call it.
- **Console keys.** `console.key <port> [key]` lists or presses the operator keys of a console
  (REQUEST, END, CANCEL of an IBM 3215), from `IConsoleKeysMachine`, every machine, both hosts.
- `Console/ConsoleAutoReplyCommandModule` — `console.auto-reply`: type a reply into a machine
  console when it prints a text, as an operator would (unattended boots and logins, every
  machine, both hosts). `console.auto-reply add <console> "<text to wait for>" "<reply>"
  [once|always] [delay=<ms>] [eol=cr|lf|crlf|none]`, `console.auto-reply list`,
  `console.auto-reply remove <number>`, `console.auto-reply clear`. `<console>` is a name from
  `console.list`; `""` is an empty reply (only the Enter key, CR by default); `once` is the
  default; `delay` is machine time and needs a machine with a machine clock. Nothing is set
  until a rule is added, and the rules end with the machine, so a machine that should always
  answer carries the lines in its startup script. The rules live on the machine
  (`MachineBase.AutoReplies`, `ConsoleAutoReply` in Machines.Base) and are typed on the machine
  thread. Design: `docs/architecture/console-auto-reply-design.md`.
- `Session/MemoryLimitGuard`, `Session/MemoryLimitCommandModule` — the memory limit of both
  hosts and the `memory.limit [megabytes]` command: a warning at 75 %, the running machine paused
  at the limit (default 4096 MB). Off until the host calls `Start`. The rule:
  `docs/architecture/memory-limit.md`.
- `Audio/HostAudioPorts`, `Audio/AudioCommandModule` — the `audio.*` commands
  (`audio.midi.list`, `audio.midi.out <device>|none`, `audio.input.list`,
  `audio.input <device>|none`): the running machine's first MIDI port
  (`IMidiPort`) goes to a host MIDI output device, and a host recording device
  feeds its first sound input (`IAudioInputPort`). Nothing is opened until a
  device is chosen; the choice is forgotten when the machine stops.
  `Audio/MidiMessageAssembler` puts the guest's MIDI bytes together into whole
  messages (MIDI 1.0 rules); `Audio/WinMmMidiOutputs` sends them through the
  Windows MIDI service (winmm; other systems have none); `Audio/AudioInputRing`
  carries the recorded samples from the device's thread to the machine's; each
  host supplies its recording devices (`IHostAudioInputs`: PortAudio in the
  desktop app, SDL in retrocore-cli). `Audio/HostAudioScript` reads and writes
  the `audio.midi.out` / `audio.input` lines of a machine's startup script.
- `Console/SharedSerialServerScript` — the shared serial server's settings as the
  `console.mux` lines of a machine's startup script: read, checked, and written
  back in place of the old lines. Used by `console.mux.save` and by the desktop
  app's settings window (Ports page), the `console.mux.3270...` lines included.
- `Panel/OperatorPanelCommandModule` — the `panel.*` commands: `panel.keys` lists the
  attached machine's operator panel keys and lamps, `panel.press <key> [argument]` presses a
  key (`IOperatorPanelMachine` in Emulation.Abstractions), `panel.window` brings the drawn panel to
  the front in the window app. The desktop app's Operator panel
  strip runs `panel.press` for every click. Design: `docs/architecture/operator-panel.md`.
- `Shell/MachineList`, `Shell/UiCommandModule` — the machine list (Favourites, Recent, All machines;
  by CPU, brand or A-Z) and the `ui.*` commands on a host's window (`IShellWindow`).
- `Session/DispatcherHostCommandRunner` — a guest that asks the host to run one of its commands
  (`IHostCommandMachine` in Emulation.Abstractions; the S/370's DIAGNOSE 8 is the first). The
  bootstrap gives each such machine a runner on the host's own dispatcher when it is attached and
  takes it away when it is detached, so both programs do it the same way. The command runs inline
  on the machine thread, inside the guest's instruction, and its output is captured and handed
  back. A command that stops or replaces the machine must not be on a guest's allow-list.
- `Config/MachineSetupTestCopy` — for tests: starts a setup by name from
  copies of its BIOS settings and disk images in a temporary folder.
- `Config/RetroCoreHome`, `Config/StorageCommandModule` — where RetroCore keeps its files, for
  both hosts (RetroFrame `AppFolders`: the pointer file `%USERPROFILE%\RetroCore\data-root.json`
  names the data root, which holds everything in RetroCore's own layout; the hidden folder holds
  the logs), and the `storage`, `storage.move`, `storage.home` commands. The first start takes over
  the old `Documents\RetroCore` (its marker and the pointer file are written; nothing is copied).
- `Config/MachineArchive`, `Config/MachineArchiveCommandModule` — one named setup as one
  `.retrocore-setup` file (its own folder plus only the disk images, cartridge and ROMs it uses;
  imported as a NEW setup, a taken name becomes `<name> (2)`, a disk image is never overwritten: the
  same file is used, a different one gets a new name) and a whole machine folder as one
  `.retrocore-machine` backup (restored over an existing folder only with "replace", the old folder
  kept as a copy). A manifest with the kind, sizes and SHA-256, checked before import; free space
  checked; cancellable with progress. Commands `machine.export-setup` / `machine.import-setup` and
  `machine.export` / `machine.import [replace|new-name]`. The window app's File menu uses the same class.
  `ExportAll` (`machine.export-setup all`) writes one setup file per setup per machine into a dated
  folder in Exports; an import whose name is taken takes a `MachineArchiveNameChoice` (Replace keeps
  the old one as a dated copy, NewName gives "Name (2)" or, for a whole machine, new setups);
  `Inspect` + `ImportMany` import several files with a choice per file (`machine.import-setup <files
  or folder> [new-name|overwrite] [skip <names>]`), and cancel takes back the whole list.
  `MachineArchive.ForThisProcess()` is the one place that says where the folders are.

## Tier

Tier 1 in the host layering — depends on:

- `RetroCore.Hosting.Abstractions` (Tier 0 host contracts)
- `RetroCore.Commands.Abstractions` (command contracts)
- `RetroCore.Commands` (registry + dispatcher runtime)
- `RetroCore.Commands.Scripting` (script host, for bootstrap wiring)
- `RetroCore.Abstractions` (reading `[Machine]` attributes)

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Hosting.Machines
```

## Usage

```csharp
using RetroCore.Hosting.Machines;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Hosting.Machines/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Hosting.Machines/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Hosting.Machines/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
