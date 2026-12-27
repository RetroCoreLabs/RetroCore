# Getting Started — RetroCoreLabs Cli + Sdl2 Demo

Hands-on walk-through of the CLI framework via `retrocore-cli` — the
runnable demonstration of `RetroCore.UI.Sdl2`. Opens an
SDL2 window, renders the attached machine's framebuffer, and hosts
an F12 dropdown CLI overlay that can load machines, type at them,
load files via drag-and-drop, and attach a DAP debugger.

Today's machine roster (all automatic — shown by `machine.list`):

- **Dragon 32 / Dragon 64** — Welsh 6809 home computer, Extended BASIC, matrix keyboard.
- **Apple I** — Steve Wozniak's 1976 6502 machine, embedded Integer BASIC + WozMon + Krusader, ASCII-latch keyboard.
- **Apple II** — 6502, Applesoft BASIC, matrix + latch keyboard. Needs a ROM in `<RetroCore home>\Machines\AppleII\ROMs\` (the home is `%USERPROFILE%\RetroCore`, or `Documents\RetroCore` on a PC that had RetroCore before 2026-12-04; `storage` prints it) or via `--args "--rom=C:\..."`.
- **Tiki-100** — Norwegian Z80 machine, KONTIKI, 12×8 matrix keyboard with Nordic layout.

All paths in this document are repository-relative. Run commands
from the repo root (e.g. `E:\Dev\Repos\Ronny\RetroCore` on Windows).

## Table of contents

- [Build and run](#build-and-run)
- [First look](#first-look)
- [Core CLI commands](#core-cli-commands)
- [Attaching a machine](#attaching-a-machine)
- [Talking to the machine](#talking-to-the-machine)
- [Loading files — drag-drop, machine.load, kb.load](#loading-files--drag-drop-machineload-kbload)
- [Background display control](#background-display-control)
- [DAP debugger](#dap-debugger)
- [Keyboard & mouse cheat sheet](#keyboard--mouse-cheat-sheet)
- [Customising](#customising)
- [Troubleshooting](#troubleshooting)
- [Where to go next](#where-to-go-next)

---

## Build and run

RetroIO's and RetroFrame's packages are not on nuget.org yet; the build takes them from
GitHub Packages. GitHub Packages asks for a login even to read a public package: set the environment variables `RETROCORE_NUGET_USER` (a GitHub user name) and `RETROCORE_NUGET_TOKEN` (a personal access token with the `read:packages` scope) before the first restore.
Without them the restore fails with a 401 from `nuget.pkg.github.com`.

From the repo root:

```
run-retrocore-cli.bat
```

The batch file builds the project in Release then launches the exe:

```
src\Apps\RetroCore.Cli\bin\Release\net9.0\retrocore-cli.exe
```

If the build succeeds, an SDL2 window opens titled
`retrocore-cli — press F12 to toggle CLI`. The CLI overlay is **closed on
startup**: the window shows `Press F12 to open the CLI.` until a machine
draws its screen. Press **F12** to open the overlay; a short usage hint is
in its scrollback.

---

## First look

What you should see in the overlay after pressing F12 on first launch:

```
RetroCoreLabs retrocore-cli — press F12 to toggle the CLI.
Font: E:\Dev\Repos\Ronny\RetroCore\fonts\FiraMono-Regular.ttf
Try: help, version, machine.list, machine.start {dragon32|applei|appleii|tiki100}, dap.status, exit.
Apple II needs a ROM — drop apple.rom / APPLE2E.ROM into
  <RetroCore home>\Machines\AppleII\ROMs\  or pass
  machine.start appleii --args "--rom=C:\path\to\apple.rom".
Clipboard: Ctrl+V paste (overlay), Ctrl+C copy, click-drag select, right-click copy.
Overlay closed + right-click pastes the clipboard into the machine (drip-fed).
↑/↓ walk history, mouse wheel scrolls the scrollback.
input.mode text|matrix toggles layout-correct chars vs physical-key-only (for games).
kb.type <text> / kb.paste / kb.load <path> type text, the clipboard or a text file; machine.load <path> loads a program, snapshot, tape or disk.
Drag a file onto the window: machine-specific loader (cart/tape) or typed through keyboard.
End (overlay open) toggles the machine display behind the overlay (half-visible / hidden).
Attached machines auto-run; their framebuffer renders underneath the overlay.

cli> _
```

The `Font:` line confirms which TTF the resolver picked — Fira Mono
from `fonts/` if present, otherwise Consolas / Lucida Console from
`C:\Windows\Fonts\`.

Press **F12** to close the overlay (the window stays up and the
machine's framebuffer fills the view). **F12** again re-opens the
overlay on top of the framebuffer (half-dimmed so you can still see
the machine underneath).

---

## Core CLI commands

Type these at the `cli>` prompt.

| Command | What it does |
|---|---|
| `help` | Browse all active commands (opens a category picker in rich terminals; plain list elsewhere). |
| `help <path>` | Detailed help for one command. |
| `version` | Print the framework identifier. |
| `echo <text>` | Echo text to the output. |
| `clear` | Clear the scrollback. |
| `exit` | Quit the demo (host's `ExitRequested` callback fires). |
| `debug.commands` | Table of every currently-active command. |
| `debug.modules` | Table of every registered module + active state. |
| `script.run <path>` | Run a `.ini` script through the DSL interpreter. |
| `script.vars` / `script.set name value` / `script.unset name` | Script variable inspection / mutation. |

---

## Attaching a machine

Four machines are referenced in the demo and discovered at startup.

### Browse the catalogue

```
cli> machine.list
```

Expected (columns auto-align to the widest cell):

```
Id        Display name  Family  Vendor           Files  Tags
--------  ------------  ------  ---------------  -----  ---------------------------------------
applei    Apple I       6502    Apple Computer   ok     micro, 6502, vintage, 1976
appleii   Apple II      6502    Apple Computer   ok     micro, 6502, 1977, diskii
dragon32  Dragon 32     MC6809  Dragon Data      ok     micro, 6809, dragon, home-computer, 1982
dragon64  Dragon 64     MC6809  Dragon Data      ok     micro, 6809, dragon, home-computer, 1983
tiki100   TIKI 100      Z80     Tiki Data        ok     micro, z80, tiki, norwegian
```

`machine.info <id>` gives the full record for one entry — assembly
path, type name, file presence, startup script, etc.

### Start, stop, switch

```
cli> machine.start dragon32        # attach + reset; CPU starts running
cli> machine.current               # show the attached entry
cli> machine.stop                  # detach; CPU stops
cli> machine.switch appleii        # atomic detach + attach a different one
```

Once attached, the machine's framebuffer fills the window (Dragon's
VDG, Apple's text + hires, Tiki's video chip). The CPU ticks each
frame at roughly its real clock. Press **F12** to summon the CLI
overlay on top (half-dimmed so the machine stays visible behind),
then F12 again to hide the overlay.

### Pass args to the machine

Machines implementing `IConfigurableMachine` accept an opaque arg
string via `--args`. Most common: giving Apple II a ROM path.

```
cli> machine.start appleii --args "--rom=C:\path\to\apple.rom"
```

Dragon / Apple I don't need args (Dragon's BASIC is a ProjectReference
asset, Apple I has its ROM embedded).

---

## Talking to the machine

Once a machine is attached and the overlay is closed (F12), key
presses reach the machine. There are two modes, controlled by the
`input.*` commands:

```
cli> input.mode text        # default — Nordic / AltGr-correct characters reach the machine
cli> input.mode matrix      # physical key positions only (for games bound to key positions)
cli> input.status
```

**Text mode (default).** Typing `"`, `@`, `å` etc. on any keyboard
layout types the char your keycap says — the demo routes
`SDL_TEXTINPUT` through the matrix's char-to-cell map (including
Shift-synthesis for shifted symbols) or the machine's ASCII-latch
override for Apple I/II.

**Matrix mode.** `SDL_TEXTINPUT` is suppressed; only physical
`SDL_KEYDOWN` / `SDL_KEYUP` reach the machine. Each PC key maps to
its position on the machine's matrix (Lode Runner-style games want
this regardless of the host keyboard layout).

### Injecting text from the CLI overlay

Don't want to leave the overlay? Inject text straight into the
attached machine:

```
cli> kb.type "PRINT 2+2"                          # single line (no RETURN)
cli> kb.type "10 PRINT \"HELLO\"\r20 GOTO 10\rRUN\r"   # multi-line BASIC with \r for RETURN
cli> kb.paste                                     # paste clipboard contents
```

`kb.type` decodes `\r`, `\n`, `\t`, `\"`, `\\`, `\0` escapes (the
CLI parser already handles `\"` inside its own quoted strings). Both
matrix machines (Dragon, Tiki) and latch machines (Apple I/II) are
paced correctly — no lost characters.

Right-click with the **overlay closed** does the same paste as
`kb.paste`.

---

## Loading files — drag-drop, machine.load, kb.load

Two commands, one for each way a file goes into a machine:

- `machine.load <path>` hands the file to the attached machine's own
  loader, `MachineBase.TryLoadFile(path)`, which picks the format from
  the file: a RISC-V ELF program into RAM, a ZX Spectrum snapshot or
  `.tap` tape, an Apple II `.dsk` / `.do` / `.po` disk or `.wav`
  cassette, a PC `.img` / `.ima` / `.dsk` floppy. Nothing is typed. A
  file the machine does not load is an error, and so is a file the
  loader cannot use (an RV64 program on an RV32 machine), with the
  reason.
- `kb.load <path>` types a text file through the machine's keyboard
  path (scan-paced matrix queue or wall-clock drip-feed to the ASCII
  latch), newlines normalised to CR. It never asks the machine's
  loader. A file that looks binary (NUL byte or >10% non-text bytes in
  the first 4 KB) is refused.

Dropping a file onto the SDL2 window does both in turn: the machine's
loader first, and when it declines, the file is typed if it is text.

---

## Background display control

While the overlay is open, the machine's framebuffer renders
half-visible behind it so the CLI text stays readable but you can
still see what the machine is drawing. Two ways to hide the
background entirely:

```
cli> bg.off         # hide; overlay renders on plain dark
cli> bg.on          # show half-visible (default)
cli> bg.toggle
cli> bg.status
```

**Keyboard shortcut:** press **End** with the overlay open to
toggle the background on/off. End has no effect when the overlay is
closed — the machine display always renders fully in that mode.

---

## DAP debugger

The demo references `RetroCore.Debugger.Dap.Cli`, so
the `dap.*` commands are available in the REPL. The DAP session
auto-follows the attached machine via `IMachineSession.OnAttached` —
no manual wiring.

### Start the DAP server

```
cli> machine.start dragon32
Attached: Dragon 32 (dragon32).
cli> dap.start --port 0
DAP TCP listener started on port 54321.
```

`--port 0` lets the OS assign a free port; read the number from the
output. Use `--port 4711` (or any specific port) if you want a
stable one.

### Inspect state

```
cli> dap.status
┌─────────────┬────────────────────┐
│ Property    │ Value              │
├─────────────┼────────────────────┤
│ attached    │ yes                │
│ machine     │ Dragon32Machine    │
│ listening   │ yes                │
│ tcp-port    │ 54321              │
└─────────────┴────────────────────┘
```

### Connect from a DAP client

Point any DAP-speaking editor/debugger (VS Code with a DAP
extension, a custom DAP client) at `127.0.0.1:<port>` using the
`initialize` + `launch`/`attach` handshake. The session routes
through to `DapDebugSession.SendRequest`; breakpoints land via
`setInstructionBreakpoints`; continue/pause/step work against the
MC6809E.

### Detach behaviour

`machine.stop` detaches the DAP session from the machine but
**keeps the TCP listener open** so a fresh `machine.start` re-binds
automatically. Call `dap.stop` explicitly to tear the listener
down.

---

## Keyboard & mouse cheat sheet

### Keyboard (overlay OPEN)

| Keys | Effect |
|---|---|
| **F12** | Toggle overlay open / closed. Configurable via `overlay.ToggleKey`. |
| **↑ / ↓** | Walk command history backward / forward. Down past the newest entry clears the line. |
| **Tab** | Prefix-only completion. Single match → inserted inline. Multiple matches → extend to longest common prefix, then show candidate list on a second Tab. |
| **Enter / Numpad Enter** | Submit line. History appends; view snaps to the tail. |
| **Backspace / Delete** | Edit. |
| **← / →** | Caret navigation on the editor line. (Home still works; End is taken — see below.) |
| **Home** | Caret to start of line. |
| **End** | **Toggle machine-display behind overlay** (half-visible / hidden). *Does not* move caret to end of line in this demo. |
| **Esc** | Clear the editor line. |
| **Ctrl+V** | Paste clipboard into the editor (newlines squashed to spaces). |
| **Ctrl+C** | Copy — selected scrollback text if any, otherwise the editor line. |

### Keyboard (overlay CLOSED — typing into the machine)

| Keys | Effect |
|---|---|
| **F12** | Re-open the overlay. |
| **Any printable key** | In `input.mode text` (default): routed through SDL_TEXTINPUT for layout-correct chars. In `input.mode matrix`: physical HostKey position only. |
| **Ctrl / Alt modifiers** | Forwarded to the machine (Apple II maps Left/Right Alt to Open/Solid Apple; Apple II Ctrl-letter breaks BASIC, etc.). |
| **Backspace** | On Dragon: aliased to Left-arrow (Dragon BASIC's delete-left). Apple I/II: ASCII 0x08. |
| **Arrows / Return / Escape / F-keys** | Forwarded as HostKey to the machine. |

### Mouse

| Action | Effect |
|---|---|
| **Left-click + drag** in scrollback | Character-level selection. Highlight rect follows the drag. |
| **Mouse-up** | Selection persists until right-click or a new drag. Zero-length selections (click without drag) are treated as "no selection". |
| **Right-click** with a selection | Copy the selection to clipboard, clear the highlight. |
| **Right-click** with no selection | Paste clipboard into the editor. |
| **Mouse wheel** | Scroll the scrollback up / down (3 lines per notch). Enter / new output snaps back to the tail. |

---

## Customising

### Font

Drop any `.ttf` file into the repo-local `fonts/` directory
(alphabetical first match wins) or pass `--font`:

```
run-retrocore-cli.bat --font "C:\path\to\YourFont.ttf"
```

See [`fonts/README.md`](../fonts/README.md) for suggested Google
Fonts downloads.

### Adding more machines

Add a `<ProjectReference>` to the demo's csproj:

```xml
<ProjectReference Include="..\..\RetroCore.Machines.YourMachine\src\RetroCore.Machines.YourMachine.csproj" />
```

Rebuild (`run-retrocore-cli.bat` does it for you). The catalogue
picks the machine up at startup — `machine.list` shows it, and
`machine.start <id>` attaches it. See
[`RetroCore.Cli.UserGuide.md`](RetroCore.Cli.UserGuide.md)
for the pattern to follow when decorating your own `MachineBase`
class with `[Machine]`.

### Adding more command modules

Any `[CommandModule]` in a DLL that lands alongside the exe is
auto-discovered. The `CliIntegrationBootstrap` pre-loads every DLL
in the output directory before running reflection discovery, so a
`<ProjectReference>` is all it takes.

---

## Troubleshooting

| Symptom | Likely cause / fix |
|---|---|
| `machine.list` is empty | A machine package with a `[Machine]` class isn't referenced by the demo or isn't alongside the exe. Check `src/Apps/RetroCore.Cli/bin/Release/net9.0/` for the DLL. Adding a `<ProjectReference>` is the normal path. |
| `dap.start` says `already bound to port N` | A previous `dap.start` already bound the listener. Call `dap.stop` first, or use a different port. |
| Can't rebuild — "file is locked by retrocore-cli (pid)" | The running demo window has the DLLs open. Close it (click the X or type `exit` in the overlay) then retry. |
| Window appears but the overlay looks wrong (no text, garbled glyphs) | The resolved TTF didn't load. Check the `Font:` line in the initial scrollback and verify the path exists. Pass `--font` explicitly if needed. |
| Build fails with "No TTF font found" | No `.ttf` in `fonts/` and the demo couldn't find `consola.ttf` / `lucon.ttf` / `DejaVuSansMono.ttf` / `Menlo.ttc`. Either drop a `.ttf` in `fonts/` or pass `--font`. |
| `h` + Tab shows too many candidates | Pre-fix was reported and fixed — ensure you're on the latest build. Prefix-only completion means only `help` should appear for `h`. |
| Nordic `;` / `:` types wrong chars on Dragon/Tiki | Make sure you're in `input.mode text` (default). In `input.mode matrix` the physical key position is sent, which on a Nordic layout presses the wrong cell. |
| Pasted text loses characters on Dragon/Tiki | The matrix's `OwnColumnObservationsRequired` + `IdleScansBetweenPresses` should be correctly tuned (Dragon = 5/8). Raise those values in the concrete keyboard class if your BASIC rom scans slower than expected. |
| Dropped `.rom`/`.ccc`/`.cas` file says "looks binary — refusing" | Correct — no machine has implemented `MachineBase.TryLoadFile` yet. See the low-priority section below for the pending work. |

---

## Where to go next

- **Full CLI user guide** —
  [`RetroCore.Cli.UserGuide.md`](RetroCore.Cli.UserGuide.md)
  covers every built-in command, the scripting DSL, authoring new
  machines and command modules, and the automated test suite.
- **Architecture** —
  [`RetroCore.Hosting.Machines.Architecture.md`](RetroCore.Hosting.Machines.Architecture.md)
  documents the runner topology, package tiers, and phased rollout.
- **Stack README** —
  [`../src/docs/RetroCore.Cli.README.md`](../src/docs/RetroCore.Cli.README.md)
  has per-package breakdowns + dependency graph.
- **Demo README** —
  [`../src/Apps/RetroCore.Cli/README.md`](../src/Apps/RetroCore.Cli/README.md)
  is the demo's own reference.

## Outstanding work — low priority

These don't block daily use of the demo; logged here so the next
Claude session can pick them up.

1. **Concrete `TryLoadFile` overrides.** Dragon 32/64, Apple I/II,
   Tiki-100 all have `StorageManager` mount-slots already — wiring
   them into the virtual `MachineBase.TryLoadFile` would let drag-
   drop of `.ccc` / `.rom` / `.cas` / `.dsk` actually boot carts and
   mount tapes/disks. Current behaviour: binary files dropped on a
   machine with no override are refused with a clear message.

2. **Unit tests for the retrocore-cli input layer.** `MachineInputHelper`
   (Live / Batch dispatch), `KeyboardCommandModule.FileLooksBinary`
   heuristic, and the `kb.type` escape decoder have no unit tests
   yet. The matrix-queue tests in `Chips.Base` already cover the
   shift / ctrl / observation-gate machinery.

3. **Declarative shifted chars on more matrix machines.** Tiki-100
   now has `AddUppercaseLetterAsShifted` + `SetShiftKey`. Dragon has
   the full shifted-punctuation table. Other matrix machines (future
   C64, Spectrum, BBC Micro, etc.) will want the same when they
   land.
