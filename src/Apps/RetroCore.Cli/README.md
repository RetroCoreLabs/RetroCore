# retrocore-cli

> See [`src/machine-run.md`](../../machine-run.md) for the full inventory of machine-launch entry points, and the `src/Makefile` for `make sdl2` / `make sdl2-<id>` shortcuts.

retrocore-cli is RetroCore without the desktop windows: the same machines, the same home and
settings folders and the same commands as the desktop app (`retrocore`), in one SDL3 window with
a command line that drops down over the picture (F12). It is built from the same shared code as
the desktop app (`RetroCore.Hosting.Machines`), so a machine starts the same way in both.

## Run it

From the repo root:

```
run-retrocore-cli.bat
run-retrocore-cli.bat --machine c64
```

The `.bat` builds the project and starts `retrocore-cli.exe` with the options you give it
(`retrocore-cli --help` lists them). The command line (`cli>`) is closed at start,
with or without `--machine`; F12 opens and closes it. With a machine running and the command
line closed, the machine's picture takes the keyboard.

## What to try once the window is open

- `help` — the commands as a menu; `help <command>` for one of them.
- `machine.list` — the machines retrocore-cli can run (the same list as the desktop app).
- `machine.start <id>` — start one; `machine.run` / `machine.pause` after that.
- `storage` — where the home, settings and machine folders are.
- `debug.commands` — table of every active command path.
- `exit` — closes the window.

Also:
- **Tab** completes command names and arguments.
- **↑ / ↓** walk the command history.
- **Esc** clears the current edit line.
- **Home / End / ← / →** navigate the caret.

## Operator panel lamps

A machine with an operator panel (the TDV 2200's L1-L4, LINE, CAR, WAIT and ERROR, the S/370's
lamps) shows its lamps in a row under the picture, lit as they are now. The window opens tall
enough for the picture at its whole-number scale plus the row. The machine's `toolbar-panel`
option decides it, as in the desktop app: `none` hides the row, `usual` always shows it, `auto`
(the default) shows it except when the drawn panel is the machine's main picture. The keys are
pressed with `panel.press <key>`; `panel.read` lists every lamp as text.

## Machine speed

Every machine starts at 100 %: its real clock. Change it live in the console, or at start-up:

| Console | Start flag | What it does |
|---|---|---|
| `machine.speed` | | Show the setting, the machine's rated clock and the clock it gives, in MHz |
| `machine.speed 150` (or `150%`) | `--speed 150` | Run at 150 % of the rated clock (10-1000) |
| `machine.speed normal` | | Back to 100 % |
| `machine.speed full` | `--full-speed` | As fast as the PC can; nothing holds the CPU back |

A machine whose own setting is full speed and real time (the S/360 and S/370, `instructions-per-second=full`)
runs as fast as the PC can at every setting here; a percentage makes its clocks run at that share of real time.
For it `machine.speed` shows how fast the CPU goes while busy and how much of the time that is, and the
present does not wait for the screen refresh (that wait took machine time).

Without `--speed` or `--full-speed` retrocore-cli starts with the speed choice saved for both
programs (`speed-percent` and `full-speed` in `<home>\Settings\preferences.txt`), the same as the
desktop app (`retrocore`). `settings.speed 150` / `full` / `normal` saves that choice here, as
Machine > Speed does in the desktop app; it does not change the running machine. To keep a speed
for one machine only, put the `machine.speed` line in that machine's `startup-<id>.cli` script.
Sound is not kept in time away from 100 %.

## Window or terminal: the machine decides (`--console`, `--window`)

retrocore-cli builds the machine first and only then decides whether to open a window. SDL (window,
sound device, desktop clipboard, game pads) is started only when a window is opened.

- **No flag:** the built machine is asked. A machine with a screen (a framebuffer, a fitted Sun
  screen, or a drawn operator panel as its main display, like the S/370) gets a window. A machine
  with only a console (CP/M) runs on this terminal.
- **`--console`:** never a window. A machine that can run without its screen (Sun-3) gets its
  screen and keyboard taken out before it boots, as a real one with neither plugged in, so its PROM
  puts the console on serial port A by itself. A machine with only a picture (ZX Spectrum, C64,
  Mac ...) is not started: the program says so and stops.
- **`--window`:** always a window, also for a machine with only a console.

On the terminal the console is the one the machine names as its primary console, never a list kept
in this program. Every key goes to the machine as a terminal sends it (Enter is CR, Ctrl+C is 0x03,
the arrows are VT100 sequences), and everything the machine writes comes out here as a terminal of
the port's line format shows it.

- **Line format (`console.format`):** each console port says what terminal its line expects. On a
  7-bit line with parity (7E1) the parity bit is dropped from what the machine writes and added to
  what is typed, here, in the window terminal and over TCP. The Sun-3's ttya and ttyb are 7E1: SunOS
  sends its login prompt with even parity, which an 8-bit terminal shows as accented letters
  (`itálù loçiî:` for `italy login:`). `console.format` lists the ports, `console.format ttya` shows
  one, and `console.format ttya 8N1` (a line in the startup script or `retrocore-cli.ini`) changes it.
  A link to a real serial port is not changed: the real terminal checks the parity itself.

- **F12** opens the `cli>` command line; F12 again or **Esc** goes back
  to the machine. While `cli>` is open the machine's output is held (up to 1 MB) and printed when
  you go back; anything past that is dropped and the number of dropped bytes is shown.
- **`exit`** at `cli>` stops the program.
- MCP and DAP work as with a window. `console.copy` / `console.paste` use a clipboard kept inside
  the program.
- Input from a pipe or a file works too: it is read as typed keys.

- **`--console-tcp <port>`:** the machine's primary console (the one the machine names) is also
  served on a TCP port for telnet, from any address. The script line is
  `console.attach primary tcp:server:<port>`.

```
retrocore-cli --console --machine sun3
retrocore-cli --machine cpm80
retrocore-cli --console --machine sun3 --console-tcp 2323
```

In Docker: one machine per container, the console on telnet, the data folder mounted from the
host. See `src/docs/RETROCORE-CLI-DOCKER.md` (the image recipe is in `docker/`).

## Script at start (`--script`, `-f`, `retrocore-cli.ini`)

`--script <path>` (short form `-f <path>`) runs a console script at start. Without it, a file named
`retrocore-cli.ini` beside the program is run the same way when there is one. With `-f` that file is
not run: `-f` wins. With `--machine` the script runs while the machine is still paused, after the
machine's own `startup-<id>.cli`.

## Start options (the same as the desktop app)

retrocore-cli and the desktop app read their start options with one shared piece of code
(`StartOptions` in `RetroCore.Hosting.Machines`), so every option exists in both and means the same.
`retrocore-cli --help` and `retrocore --help` print the same list, each with its own notes: an option
that does nothing in one program is accepted there and the help says so (`--demozoo-key`
here, `--font` in both).

A start option with a wrong or missing value (`--speed fast`, `--dap=47x1`, `--machine` with no id,
a `--script` or `--font` file that is not there, `--setup` without `--machine`, an unknown
`--mac-model`) stops the program with a message that names the option and what it takes. Nothing
starts with a value you did not ask for. Arguments that are not start options are not errors: the
`--machine` machine reads the switches it knows (`--column=80`, `--monitor=...`) and ignores the rest;
`--machine-args "<switches>"` is given to it last, so those win. Every option with a value can be
written `--option value` or `--option=value`.

The options are one table in the code: each is declared once with its kind of value, its help line,
its `.ini` line (the console command that does the same in a script) and the programs that use it.
The reader and `--help` both come from that table, so they cannot differ. The general reader is
`OptionTable` in `RetroCore.Abstractions.CommandLine`, with no RetroCore knowledge; a
machine package adds its own small table (the Mac IIci's `--mac-model`, `--mac-monitor` and
`--force-diagnostic` are `MacIIciStartOptions.Options`).

`--script <file>` runs at launch. With `--machine` it runs while the machine is still paused, after
the machine's own `startup-<id>.cli` script and before the first instruction, so media it mounts is in
before the boot; the desktop app does the same in the same order. Without `--machine` it runs once
start-up is done.

Without `--dap=<port>` the debugger port is the one saved for both programs (`dap-port` in
`preferences.txt`), else 4712. Without `--mcp=<port>` the command server port is
`RETROCORE_MCP_PORT` when that is set, else the saved one (`mcp-port`), else 46000. Without
`--log-to`, `--log-file`, `--nats-server` and `--nats-subject` the saved `log-to`, `log-file`,
`nats-server` and `nats-subject` are used. A saved `log-to` that is not a list of destinations is
reported and logging goes to the console.

## Settings shared with the desktop app

retrocore-cli reads and writes the desktop app's settings files in the home's `Settings` folder:
`config.json` (the machine used last, the favourites, the recent list; a machine started here is
recorded there as in the desktop app) and `preferences.txt` (the speed choice, the DAP and MCP ports,
the log choices, and when the machine takes the mouse: `mouse-capture=click`, `move` or `never`, chosen
in the desktop app under Settings, Machines; `mouse.capture` changes it for one run). Only the keys it uses are changed; everything else in the files is kept.

The same `settings` commands work in the desktop app's console. There they change the desktop app's
own settings in memory and save them at once, as its menus do, so its next save keeps the change.
`settings.speed` reads a percentage the same way as `--speed` and `machine.speed` (`150`, `150%`;
above 1000 is held to 1000).

| Console | What it does |
|---|---|
| `settings` | Show the machine used last, the favourites, the recent list, the saved speed and the two files |
| `settings.favourite c64` | Star a machine, or take its star off (the desktop app's gallery star) |
| `settings.speed 150` / `full` / `normal` | Save the speed choice for the next start of either program |

## Memory limit

The running machine is paused when this program uses 4 GB of memory, with a warning at 75 %.
Nothing is lost: `machine.run` carries on, and the machine is paused again only when the program
has grown by another 25 % of the limit.

| Console | Start flag | What it does |
|---|---|---|
| `memory.limit` | | Show the limit and what is in use |
| `memory.limit 8192` | `--memory-limit 8192` | Another limit, in megabytes, for this run |

To keep a limit for one machine, put the `memory.limit` line in its `startup-<id>.cli` script.

## Where files live

The same folders as the desktop app, from one shared class (RetroFrame `AppFolders`): the pointer
file `%USERPROFILE%\RetroCore\data-root.json` names the data folder, which holds everything
(`config.json`, Machines, Themes, Exports, Cache, Downloads, Screenshots). On a PC that had RetroCore
before 2026-12-04 the first start takes over the old `Documents\RetroCore` as the data folder and
nothing is copied. `%LOCALAPPDATA%\RetroCore` holds the logs and `crash.log`.

**`--home <folder>`** uses that folder as the data folder for this run only: the pointer file is not
read or changed, an existing data folder is used as it is, and its `Logs` folder holds the logs. A
folder that is not there is refused, never made (in Docker it is the folder mounted with `-v`).

**The environment variable `RETROCORE_HOME`**, when it is set and not empty, names the data folder
for the run in the same way (the pointer file is not read or changed), on Windows, WSL, Linux and
macOS, for the desktop app, retrocore-cli, `retrocore-roms` and the tests alike. `--home` wins over
it. The value must be a full path; a folder that is not there is refused, never made. The start line
and the `storage` command say when the variable is in force.

The order is: `--home`, then `RETROCORE_HOME`, then the folder the pointer file names, then
`%USERPROFILE%\RetroCore` (`~/RetroCore`) itself.

| Console | What it does |
|---|---|
| `storage` | List every folder (`storage sizes` adds the sizes) |
| `storage.move D:\RetroCore` | Move the whole home: free space checked, copied, checked, the old one kept |
| `storage.home retry` / `default` / `<folder>` | Choose the home when it is missing (a drive unplugged) |
| `machine.export-setup pcat486 "DOS 6.22" [file]` | Write one setup (its settings and only the disks and ROMs it uses) to one `.retrocore-setup` file, in `Exports` by default |
| `machine.export-setup all` | Write EVERY setup of every machine, one `.retrocore-setup` file each, into a new folder `Exports\All machines <date> <time>` |
| `machine.import-setup <file>` | Add such a file as a setup of its machine type; checked first, a taken name becomes `<name> (2)`, no disk image is overwritten |
| `machine.import-setup <files or folder> [new-name\|overwrite] [skip <names>]` | Import several files at once (a folder = every setup and machine file in it); `overwrite` gives a taken name to the imported one and keeps the old one as a dated copy; `skip` leaves out the names after it |
| `machine.export c64 [file]` | Back up the machine's whole folder (every setup, ROM and disk) to one `.retrocore-machine` file |
| `machine.import [replace\|new-name] <file>` | Restore such a backup; over a machine that is there only with `replace` (the old folder is kept as a copy) or `new-name` (its setups come in as new setups of that machine) |

When the home is missing at start, retrocore-cli asks on its console (1 = Try again, 2 = Pick the
folder, 3 = Use the default); without a console to ask on it does not start.
## MIDI out and microphone

A machine with a MIDI port or a sound input (the PC's Sound Blaster 2.0) can use this computer's
devices. Nothing is opened unless you choose a device:

| Console | What it does |
|---|---|
| `audio.midi.list` | List this computer's MIDI output devices (Windows only) |
| `audio.midi.out <device>` / `none` | Send the machine's MIDI OUT to that device |
| `audio.input.list` | List this computer's recording devices (microphones, line inputs) |
| `audio.input <device>` / `none` | Feed the machine's sound input from that device |
| `audio.stats on` / `off` | Print the sound-buffer figures every two seconds (default off; put `audio.stats on` in a startup script to have it at start) |

The choice lasts while the machine runs; to have it at every start, put the line in that
machine's `startup-<id>.cli` script. The desktop app (`retrocore`) has the same commands and
shows the choice in the machine's settings window (Ports page, Sound).

## Saved settings and setups

retrocore-cli starts a machine exactly as the desktop app does, through the same shared code
(`MachineStartSettings` in `RetroCore.Hosting.Machines`): the options, cards, printers,
controllers, port connections, cartridge and disks of the board's setup in use are put in place
before the CPU runs one instruction, and each setup keeps its own BIOS settings. The settings are
the ones the desktop app saves (`Machines/<folder>/Setups/<board>/<setup>/`).

| Console | Start flag | What it does |
|---|---|---|
| `machine.start pcat486 --setup="PC-DOS 3.30"` | `--machine pcat486 --setup "PC-DOS 3.30"` | Start the board with that setup |
| `machine.setup.list` | | The setups of the selected board; `*` marks the one in use |
| `machine.setup.show [name]` | | What a setup holds |
| `machine.setup.load NAME [--restart]` | | Put a setup in use; the machine gets it at the next build, at once with `--restart` |
| `machine.option [NAME] [VALUE] [--restart]` | | Show the machine's options, or change one; `machine.setup.save` keeps the change |
| `machine.setup.save` / `saveas NAME` / `rename OLD NEW` / `delete NAME` | | Keep and tidy setups |

A setup name is unique only within its board. An unknown name stops the start with an error
that names the board and lists its setups. A disk the setup names that is not on disk leaves the
drive empty and says so.

## Keyboard injection (`kb.*`)

Once a machine is attached you can drive its keyboard from the overlay:

- `kb.queue <text>` (alias `kb.type`) — type a text string (typewriter-style).
  Supports `\r` `\n` `\t` `\\` escapes, so multi-line BASIC types correctly.
- `kb.enter` (alias `kb.return`) — queue a single RETURN / ENTER.
- `kb.keys <combo>` (alias `kb.chord`) — press a **key chord** (several keys
  held together, then released). Use this for BIOS / firmware hot-keys that the
  host OS would otherwise swallow.
- `kb.paste` — paste the host clipboard into the machine keyboard.
- `kb.load <path>` — type a text file through the keyboard (binary files are refused).
- `machine.load <path>` — load a program, snapshot, tape or disk with the machine's own
  loader; nothing is typed, and a file the machine does not load is an error. Every machine also takes
  Motorola S-record and Intel HEX files, and with `--address` any file as plain bytes:
  `machine.load boot.bin --address 0x7C00 --start 0x7C00`.

### `kb.keys` — key chords (e.g. CTRL+ALT+ESC)

`kb.queue` types characters; `kb.keys` presses *physical keys at once*. This is
the way to send combos like the Award AT BIOS SETUP key, which Windows 11
intercepts before it can reach the emulated machine:

```
kb.keys CTRL|ALT|ESC      # Award 286 AT BIOS SETUP
kb.keys CTRL|ALT|DEL      # reboot (CTRL-ALT-DEL)
kb.keys CTRL+ALT+ESC      # '+' works as a separator too
kb.keys SHIFT F10         # spaces work as well
```

Separate keys with `|`, `+`, or spaces. The keys are pressed in order, then
released in reverse order. Names are case-insensitive:

- Modifiers: `CTRL` / `RCTRL`, `ALT` / `RALT` / `ALTGR`, `SHIFT` / `RSHIFT`, `WIN`.
- Named keys: `ESC`, `ENTER` / `RETURN`, `TAB`, `SPACE`, `DEL`, `INS`, `BKSP`,
  `HOME`, `END`, `PGUP`, `PGDN`, `UP` / `DOWN` / `LEFT` / `RIGHT`,
  `BREAK` / `PAUSE`, `CAPS`, `PRTSC`.
- Letters `A`-`Z`, digits `0`-`9`, function keys `F1`-`F24`, or any exact
  `HostKey` enum name.

A typo (unknown key name) is rejected *before* anything is pressed, so a bad
combo never leaves a key stuck down. `kb.keys` works on any machine that takes
key-position input; it is the most reliable on PC/AT-class keyboards.

## Getting help & tab completion

The CLI is self-documenting — you rarely need to leave the prompt:

- `help` typed at `cli>` — a menu: the groups of commands, the commands of a group, the text of a command.
  The arrow keys and Page Up / Page Down move, a line's number opens it, Enter opens, Esc goes back, F12
  leaves. Enter on a command's text puts the command on the command line, where you type the rest; nothing
  runs by itself.
- `help` from a script or over MCP — the same groups as a numbered list. `help 2` lists the commands of
  group 2, `help machine` those that start with "machine".
- `help <command.subcommand>` — full detail for one command (aliases, arguments,
  options, and long-form help). The command path **tab-completes**, e.g.
  `help machine.iec.` then **Tab**.
- `<command> ?` — inline help for that command *without* running it. `--help` and
  `-h` do the same, e.g. `machine.iec.attach ?`.

**Tab completion** works past the first word:

- Command names (prefix): `mach` **Tab** → `machine.`.
- Arguments, by kind: file/path arguments list files, enum arguments list their
  values (both filter as you type), and runtime arguments complete from live
  state — `machine.iec.attach 8 ` **Tab** lists the kinds the attached machine
  accepts, and `machine.start ` **Tab** lists catalogue ids.

## IEC devices (Commodore machines)

On a Commodore machine (C64 / C128) the serial bus is populated per address, then a
disk is mounted into the chosen drive:

```
machine.iec.list                       # catalogue + current bus occupants + valid ranges
machine.iec.attach 8 lle1571           # put a device kind at an address
machine.mount drive "C:\...\cpm.d64"   # mount a disk (unit 0 = device 8, 1 = 9, ...)
machine.iec.detach 8                   # take the device away; the number is then empty
```

Valid addresses: **drives 8-11**, the **CMD HD 8-30**, **printers 4-7** (the error message names
the range if you pick a bad one). `machine.iec.list` shows the kinds this machine takes. Attaching a kind does not insert
media — follow up with `machine.mount drive <path> --unit <n>`. A disk mounted at the command line goes
into the machine's settings, as in the window, and `machine.setup.save` keeps it; with `--keep false` it is in for this run only.

A CMD HD on device 9, with a new disk of its own:

```
machine.iec.attach 9 cmdhd
machine.newdisk drive "hd.dhd" --unit 1 --size HD-20
machine.mount drive "hd.dhd" --unit 1
machine.iec.press 9 install            # a button of the drive; without a name: lists them
```

Captured printer output is transport-neutral (`machine.print.*` works for IEC, serial,
or parallel printers alike):

```
machine.print.list            # index -> name, captured lines
machine.print.save 0 out.pdf  # .pdf -> PDF, any other extension -> plain text
machine.print.clear 0
```

## Full command reference

A complete, always-current Markdown reference of every command lives next to this
README at `src\Apps\RetroCore.Cli\CLI-COMMAND-REFERENCE.md`. It is **generated**, not
hand-written — regenerate it with:

```
help.export "<path to>\src\Apps\RetroCore.Cli\CLI-COMMAND-REFERENCE.md"
```

`help.export` writes whatever commands are **active at that moment**. For the fullest
reference, run it **with a capable machine attached** — the capability-gated modules
(`chip.*`, `video.*`, `sound.*`, `mmu.*`) only activate once a machine that has those
chips is attached. The checked-in reference is generated by `retrocore-cli` with a
Commodore 64 attached (309 commands; a PC/AT has no sound chip, so it leaves out `sound.*`):

```
retrocore-cli --machine c64 --script gen.ini
```

where `gen.ini` is the two lines `help.export "<path>"` then `exit`.

## MCP — let an LLM drive the CLI

retrocore-cli can expose its whole command surface to an LLM over MCP (Model
Context Protocol) via the `RetroCore.Commands.Mcp` server.

- Launch with `retrocore-cli --mcp` (default port **46000**) or `--mcp=PORT`.
- Or control it at runtime from the `cli>` prompt:
  - `mcp.status` — running? on what port?
  - `mcp.start [port]` — start the listener (default 46000).
  - `mcp.stop` — stop it and disconnect clients.
- Tools exposed: `cli_run` (run a command, capture output), `cli_commands`
  (discover commands + parameters; `details=true` for full signatures),
  `cli_output` (read recent scrollback), and `cpu_trace_on` / `cpu_trace_off` /
  `cpu_trace_filter` / `cpu_trace_dump` (CPU execution-trace ring), `console_wait` (wait for a
  prompt) and the `bus_*` tools (record and follow the machine's buses). All 25 are described in
  [`src/docs/MCP.md`](../../docs/MCP.md).

LLM-issued commands are marshalled onto the main loop thread, so they never
race the per-frame machine tick.

`host.*` commands let an MCP/CLI client drive the SDL host like a human —
`host.key` / `host.type` inject real keystrokes through the SDL event pump,
`host.overlay.show|hide|toggle|status` controls the CLI overlay, and
`host.screenshot <path>` captures the window to a PNG (serviced on the next
rendered frame). Run them via `cli_run`. Note `host.overlay.hide` is the
precondition for injected keystrokes to reach the machine.

The stdio↔TCP bridge answers `initialize` / `tools/list` locally (so the client
connects and lists tools even with this emulator down), connects lazily on the
first `tools/call`, auto-reconnects, and refreshes its tool list from the host on
each connect — so you can restart this emulator (or `mcp.stop`/`mcp.start`)
without restarting the connected LLM client.

**Connecting Claude Code:** it has no raw-TCP transport, so bridge the socket
to stdio with `src/Commands/RetroCore.Commands.Mcp/tools/mcp-stdio-bridge.py`. Full
steps (scopes, `.mcp.json`, `/mcp` verification) are in
[`src/Commands/RetroCore.Commands.Mcp/CONNECTING.md`](../../Commands/RetroCore.Commands.Mcp/CONNECTING.md).

## Font

The command line in the window is drawn with letters inside the program: the font of the Tandberg
TDV 2200 terminal, 8 x 16 dots (`Sdl2TextPainter` in `RetroCore.UI.Sdl2`). No font file and no
other library is needed. `--font` is still accepted, so old scripts work, and has no effect.

## What it takes from the computer

retrocore-cli is one file. A publish for a system (`dotnet publish -c Release -r linux-x64`) has the
.NET runtime and SDL3 (window, sound, keys, game pads) inside. These libraries are not inside; without one of them the program runs on:

| Library | Needed for | Without it |
|---|---|---|
| the X11 libraries (Linux: libX11, libXext; Debian and Ubuntu: `sudo apt install libx11-6 libxext6`) | the window | a message, and the program goes on in the terminal, as with `--console` |
| a sound library (Linux: ALSA; Debian: `sudo apt install libasound2t64`) | sound | a message, and the machine runs without sound |
| libpcap (Linux, macOS), Npcap (Windows) | `net=pcap`, the emulated network card on a real one | a message, and the machine runs without that network; `net=nat` needs nothing |

## How it is built

- `RetroCore.UI.Sdl2` draws the command line with SDL3 (the project keeps its old name) and the letters of `RetroCore.Chips.Terminal`; the Cli framework takes no
  other SDL binding.
- `Sdl2OverlayState` splits the keyboard: F12 toggles, printable input comes from
  `SDL_EVENT_TEXT_INPUT`, navigation keys from `SDL_EVENT_KEY_DOWN`.
- `Sdl2ScrollbackSink` routes `ICommandOutputSink` writes into a tagged `ScrollbackBuffer` so
  the text can be coloured by source (command output, user echo, error, trace).
- `CliIntegrationBootstrap.Create` wires the whole Cli stack (registry, dispatcher, session,
  catalogue, script host, built-ins) in one call; the desktop app uses the same call.

## Limitations

- No async command-output tagging — `[async]` prefix not yet applied to command-adjacent events.
- The command line's text is drawn into a new texture every frame; glyph textures are not cached.

## Controller ports

Game pads: read through SDL3 (`RetroCore.Hosting.Gamepads`) once per frame in the main loop, with no extra thread. Ctrl+Alt+J turns the keyboard joystick on or off. See `src/docs/architecture/controller-input-design.md`.

Virtual pads: the `controller.virtual.*` commands make pads that only commands move, on the console or through MCP (`cli_run`). See the design document for the list.
