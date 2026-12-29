# Machine setups - design

Status: BUILT except step 8 of section 12 (the OS tests and documents on checked-in setups).
Written 2026-11-18, approved with the decisions at the end. Built together with the tabbed
settings window (General / Cards / Ports / Printers / Controllers / Media / Setups / .ini).

What is built, and where:

- the settings code moved to the shared `RetroCore.Hosting.Machines` library (commit f0150b11d);
- `MachineSetupStore`, the one-time conversion of `config-<model>.json` and the Setups tab
  (commit a4cf1471a);
- Load only fills the settings window, and tests never touch the user's settings folder
  (commit 166896219);
- the `machine.setup.*` commands, `--setup=` on `machine.start` / `create` / `switch` and on the
  retrocore-cli command line, one shared start path for both programs (`MachineStartSettings` in
  `Cli.Hosts`), the test helper `MachineSetupTestCopy`, and the fix that lets go of the disk image
  files when a machine is stopped (this work; see `git log` for the commit).

Still open: step 8 (the OS tests and documents on checked-in setups) and the `--setup=` line on
the .ini tab (end of section 10).

## 1. What a setup is

A **setup** is a saved, named version of one machine: which board and BIOS ROM it has, how much
memory, which card sits in which slot and how each card is set, what the serial and parallel ports
connect to, the printers, the game controllers, which disk and floppy images go in which drive,
its own BIOS settings (the battery-backed memory, "CMOS" on a PC) and its own network card
address. Picking a setup sets all of that in one go.

Each machine type (one model, for example `pcat486-cs4031`) has its own list of setups. Example
list for the 486 C&T board: "PC-DOS 3.30", "OS/2 Warp 3", "Slackware 3.3".

Decided by Ronny (binding, 2026-11-18):

- one folder per setup, `Machines/<machine folder>/Setups/<board id>/<setup name>/` (the board
  level was question Q1, answered "per board" in the decisions at the end);
- the setup holds only the NAMES/paths of disk and floppy images; the images stay in
  `Media/Disks` and `Media/HardDisks` and are never copied;
- each setup has its own BIOS settings file and its own network address;
- a "Setups" tab in the settings window: list, load, save current over an existing setup, save as
  a new setup;
- the old `config-<model>.json` files become a first setup;
- OS documents and OS tests use the same setups;
- commands for the command line, the startup script (.ini) and the AI tool connection (MCP) to
  list, load and save setups.

## 2. Before setups (as found 2026-11-18)

This section describes the program BEFORE setups were built. It is kept because the conversion
(section 7) reads these files. What is saved now:

- the settings of each setup in `Machines/<folder>/Setups/<board id>/<setup name>/setup.json`;
- its BIOS settings and network card address in `Setups/<board id>/<setup name>/Nvram/`. The running
  machine reads and writes these files itself (decision 10). Until 2026-12-28 it had a folder of its
  own, `Setups/<board id>/.in-use/Nvram/`, copied into the setup by "Save over"; section 7 says what
  happens to that folder;
- which setup is in use in `Machines/<folder>/setups-<board id>.json`;
- the code in `RetroCore.Hosting.Machines/src/Config/` (`MachineSetupStore`, `MachineConfigStore`,
  `MachineStartSettings`), used by the desktop app, retrocore-cli and the tests;
- an old `config-<model>.json` is converted once and renamed `config-<model>.json.converted`.

As found before setups:

| Thing | Where it is saved today | Code that does it |
|---|---|---|
| Options (memory, speed, BIOS choice by option, ...), ports, ISA cards, printers, controllers, keyboard joystick, mounted disks, cartridge | ONE file per model: `Machines/<folder>/config-<model>.json` | `MachineConfig` (the file's shape) and `RetroCoreConfigService` (load/save, a cache per model) in `RetroCore.Desktop/Hosting/Config/`; `MachineConfigKey` gives the file name |
| Pinned ROM files | `Machines/<folder>/roms.override.json`, one section per model | ROM manager in `Machines.Base`; ROM window writes it |
| BIOS settings (CMOS) | `Machines/<folder>/Nvram/cmos-<model>.bin` (128 bytes) | `MachineBase` "battery-backed memory" region: `RegisterNonVolatileMemory`, `LoadNonVolatileMemory`, `SaveNonVolatileMemory`, `NvramDirectoryOverride`; the PC/AT sets the name in `PcAtMachineBase` (`"cmos-" + model id`) |
| NE2000 network address | `Machines/<folder>/Nvram/ne2000-mac-<model>.bin` | `Ne2000StationAddresses` (same battery-backed mechanism) |
| Recently used images | `Machines/<folder>/RecentMedia.json` | media menu |
| Startup script | `Machines/<folder>/startup-<model>.cli` (what we call "the .ini") | `MachineStartupScript` in `Cli.Hosts` |

What the files on disk hold right now (PC/AT folder): the four `config-*.json` files only list the
mounted disks (for example `config-pcat486.json` = `pcdos330.img` in floppy A: and `hd10.img` on
the hard disk). `Nvram/` holds `cmos-pcat486.bin`, `cmos-pcat486-cs4031.bin` and the two
`ne2000-mac-*.bin` files.

Two facts that shape this design:

1. **Settings are saved the moment they change.** Mounting a disk calls `RecordMount`, which saves
   at once. Changing options in the settings window saves and then restarts the machine
   (`MainWindow.OnMachineOptionsSaved` -> `SwitchMachine`, which builds the machine again from
   nothing).
2. **The settings code lives in the Avalonia program only.** `RetroCoreConfigService` is in
   `RetroCore.Desktop`. The command-line program (`retrocore-cli`) and the unit tests
   cannot use it. Setups must work in all three, so the code has to move to a shared library
   (see section 4).

## 3. Folder and file layout

```
Machines/PCAT/                              (machine home, unchanged)
  Media/Disks/            pcdos330.img ...  (unchanged, images stay here)
  Media/HardDisks/        hd10.img ...      (unchanged, images stay here)
  ROMs/                                     (unchanged)
  roms.override.json                        (unchanged, the ROM window's pins - see 3.3)
  RecentMedia.json                          (unchanged)
  setups-pcat486-cs4031.json                (NEW: which setup is in use for this model)
  Setups/
    pcat486-cs4031/                         (one folder per model, because one machine
      PC-DOS 3.30/                           folder holds several models)
        setup.json                          (the settings - same shape as config-*.json today)
        Nvram/
          cmos-pcat486-cs4031.bin           (this setup's BIOS settings)
          ne2000-mac-pcat486-cs4031.bin     (this setup's network address)
      OS-2 Warp 3/
        setup.json
        Nvram/...
```

### 3.1 Why a model level under Setups

The PC/AT folder holds five models (286, 386, 486, 486 C&T, ...). The decision says "per machine
type a list", and a setup for the 286 board cannot be loaded on the 486 C&T board (other BIOS,
other CMOS layout). So the folder is `Setups/<model id>/<setup name>/`. This is a small change to
the decided `Setups/<name>/` and is listed as open question Q1.

### 3.2 Setup names

The name is what the user typed ("OS/2 Warp 3"). Characters a folder name cannot hold (`/ \ : * ?
" < > |`) become `-` in the folder name; the real name is kept inside `setup.json` (`"Name"`), so
the list shows "OS/2 Warp 3". Two names that give the same folder name are refused with a message.

### 3.3 `setup.json` - the same file shape as today, no second mechanism

`setup.json` IS a `MachineConfig` (the class that already is the shape of `config-*.json`), with
four fields added to that same class:

| New field | Meaning |
|---|---|
| `Name` | the setup's name as shown |
| `Model` | the model id it belongs to (`pcat486-cs4031`); refused on another model |
| `Roms` | the pinned ROM files for this setup: `{ "bios": "sweep_award286.rom" }` - a file name looked up in `ROMs/` (see Q3) |
| `Description` | optional one line ("PC-DOS 3.30 from floppy, 10 MB hard disk type 1") |

Everything else is the existing fields, written by the existing code: `Options` (memory, speed,
board options), `IsaSlots` + `IsaSlotsVersion` (cards per slot with their settings), `Ports`,
`Printers`, `Controllers` + `KeyboardJoystick`, `Storage.Disks` (mounted images), `Cartridge`,
`Econet`, `Input`. The serializer settings are the same (`JsonOptions` in the service).

**Image paths are written relative to the machine's media folder when the image is inside it**
(`HardDisks/hd10.img`, `Disks/pcdos330.img`), and as a full path only when the user mounted
something from elsewhere. Today's files hold full paths with the user's name in them; a relative
path makes a setup work on another PC and lets an OS document name its setup. Reading accepts
both. The program fills in the media folder from `RetroCorePaths.GetMachineMediaRoot`.

### 3.4 Which setup is in use

`Machines/<folder>/setups-<model>.json`:

```json
{ "Current": "PC-DOS 3.30" }
```

There is ALWAYS a current setup once setups exist (the first one is made by the conversion,
section 7). "The machine's settings" from then on means "the current setup's `setup.json`".
Every place that today saves into `config-<model>.json` (mounting a disk, Save in the settings
window, printers, controllers, cards) writes into the current setup's `setup.json` instead. That
is the "save the moment it changes" behaviour kept as it is - see Q2 for the other choice.

## 4. Code: what is reused, what moves

No second settings mechanism. The work is to point the existing one at a different file.

1. **Move** `MachineConfig`, `MachineConfigKey`, `StorageConfig`/`MountedImage` and the machine
   half of `RetroCoreConfigService` (load, save, cache, `Get/SetMachine*`, `RecordMount`,
   `UpsertMount`, `TakeOldCardSettings`) out of `RetroCore.Desktop` into a shared
   library both hosts and the tests already use (`RetroCore.Hosting.Machines`, which already holds
   `MachineStartupScript` and `PortBinding`). The global part (window size, theme, favourites)
   stays in the Avalonia program. Exact library: the builder confirms which one has no reference
   cycle; `Cli.Hosts` is the first candidate (not verified).
2. **Change one method:** `MachinePath(key)` today returns `config-<model>.json`. It returns the
   current setup's `setup.json` instead. All `Get/SetMachine*` callers keep working unchanged.
3. **Add** a small `MachineSetupStore` beside it: `List(model)`, `GetCurrent(model)`,
   `SaveAs(model, name)` (copy the current `setup.json` and `Nvram/` files into a new folder),
   `SaveOver(model, name)`, `Load(model, name)` (set `Current`, drop the cache entry),
   `Rename`, `Delete` (see Q6).
4. **BIOS settings and network address:** `MachineBase.NvramDirectoryOverride` already exists and
   already redirects every battery-backed file. The host sets it to
   `Setups/<model>/<name>/Nvram` before calling `LoadNonVolatileMemory()`. No new mechanism, no
   change in any chip or machine. The PC/AT machine today calls `LoadNonVolatileMemory()` in its
   constructor, before the host can set the folder; the builder must check this and, if so, make
   the host call it again after setting the folder (the framework already says hosts may do that).
5. **ROM choice:** the ROM manager already reads pins from `roms.override.json`. When a setup has
   `Roms`, the host gives those pins to the ROM manager for that start (the same path the
   `--rom:slot=PATH` start option uses). `roms.override.json` stays as the fallback when the setup
   names no ROM.

## 5. BIOS settings files: today and per setup

| | Today | With setups |
|---|---|---|
| Where | `Machines/PCAT/Nvram/cmos-<model>.bin` | `Machines/PCAT/Setups/<model>/<name>/Nvram/cmos-<model>.bin` |
| How many | one per model, shared by every OS you boot | one per setup |
| Network address | `Nvram/ne2000-mac-<model>.bin`, one per model | one per setup, made new (Novell prefix 00:00:1B + random) for a new empty setup, copied on "save as" (see Q4) |
| When saved | about once per emulated second while changed, and at stop | unchanged (same code) |

The old `Nvram/` folder in the machine home is left on disk and no longer used for models that
have setups. The conversion copies its files into the first setup (section 7). Machines that never
get setups (none, after conversion) are not a case.

Why it matters: today OS/2 on the C&T board and PC-DOS on the same board share one CMOS, so
changing the hard disk type for one breaks the other. That is the "DRIVE NOT READY" family of
problems from the queue.

## 6. What "load" does

Load never restarts the machine by itself (since commit 166896219).

**In the settings window**, Load on the Setups tab only fills every page of the window with the
setup's settings. Nothing is applied yet:

- **OK** puts the setup in use and builds the machine again, and only when something a new build
  picks up differs from what runs;
- **Cancel** leaves the running machine and the setup in use as they were.

**From a command** (command line, startup script, MCP), `machine.setup.load NAME` puts the setup
in use and leaves the machine as it is; the machine gets the setup when it is built again. To do
that at once, add `--restart`, or type `machine.poweroff` and then `machine.poweron`. The command
is refused while the setup in use has changes that are not saved, unless `--discard` is given
(decision 2). A change of BIOS settings is not such a change (decision 10).

A running machine cannot change board, BIOS, memory or cards while it runs, and swapping the CMOS
under a running BIOS is not what the hardware does, so a setup always reaches the machine through
a new build. What happens when the setup is put in use and the machine is built again:

1. `Current` is set to the new name. The running machine still belongs to its own setup: what it
   writes until it is let go goes into that setup's `Nvram/`, never into the new one's. The store
   remembers the setup of each machine it was asked for (`MachineSetupStore.NvramFolderOf`).
2. The running machine writes what it changed (`IMachineSavedSettings.SaveBatteryMemory`), and the
   next machine, when it is built, reads the `Nvram/` files of the setup that is current then.
3. The machine is built through the shared start path (`MachineStartSettings`, the same in the
   desktop app and retrocore-cli): options and cards, printers, controllers, port connections,
   cartridge and disks from `setup.json`, all before its CPU runs one instruction.
4. A disk named by the setup and not on disk leaves its drive empty, with a message (section 8).

Loading a setup when no machine runs only changes `Current`; the next start uses it.

## 7. Converting the old settings

Runs once per model, when the model's settings are first asked for and `setups-<model>.json` does
not exist, in the same place the existing one-time migration runs (`MachineConfigMigration`,
which already moved the shared `config.json` onto each model).

For each `config-<model>.json`:

1. make `Setups/<model>/Default/` (name: see Q5);
2. copy the file to `setup.json` and add `Name`, `Model`; write image paths inside the media
   folder as relative paths;
3. copy `Nvram/cmos-<model>.bin` and `Nvram/ne2000-mac-<model>.bin` (and any other
   `Nvram/*-<model>.bin`, for example Mac `pram`) into the setup's `Nvram/`;
4. copy the model's section of `roms.override.json` into `Roms`;
5. write `setups-<model>.json` with `Current` = that setup;
6. rename the old file to `config-<model>.json.converted` (kept, not deleted - "do not delete
   unless allowed"). The old `Nvram` files are left where they are.

**The folder `.in-use` (2026-12-28).** A program from before decision 10 left the running machine's
BIOS settings in `Setups/<model>/.in-use/Nvram/`. The first time the model's setups are asked for,
each file there that is newer than the choice of setup (`setups-<model>.json`) goes into the setup
in use: it is the machine's last memory. An older file may belong to another setup and is left out.
The folder is then renamed to `.in-use.converted` and kept.

**An older program started after that (2026-12-28).** It does not find `.in-use` and makes it again
from the files of the setup in use, so it starts with everything the newer program saved. Its own
changes go into `.in-use`, and into the setup only with its "Save over". The next newer program
converts the folder again:

- A file the older program changed is newer than the setup's own: it goes into the setup, and the
  setup's file it replaces is kept in `.in-use.converted/Replaced/`.
- A file the older program did not change is a copy with the time of its original. When a newer
  program saved the setup's file meanwhile, that one is newer and stays. (Until this was checked the
  copy replaced it: only the time of the choice of setup was looked at.)
- The folder of an earlier conversion is no longer deleted; the next ones are called
  `.in-use.converted-2`, `-3` and so on.

Tried with a real older `retrocore-cli` and a new one in turn on one data folder (PC/AT 286, five
starts): each start had the memory of the one before, and no file was lost.

Two things only the older program could do better. When both run at the same time, "Save over" in the
older one replaces all battery-backed memory of the setup with its own, also what the newer one saved
since. And an older program that loaded another setup and was closed before the machine was built
again can leave the first setup's memory in `.in-use` with a newer time than the choice; it then goes
into the other setup, whose own file is kept in `Replaced/`.

A model with no old file gets an empty "Default" setup the first time it starts (built from the
machine's defaults, a fresh network address).

The existing card conversion (`TakeOldCardSettings`, old `serial-ports=4` etc. turned into cards)
still runs, now on `setup.json`.

## 8. Missing images

A setup names an image that is not on disk (deleted, renamed, or the setup came from another PC):

- the machine still starts, with that drive empty (a real PC with no disk in the drive);
- the status bar and the Setups tab show, in plain words: "Setup 'OS/2 Warp 3': hard disk C:
  `os2-warp3-ami486.img` was not found in Media/HardDisks. The drive is empty.";
- the setup is NOT changed: the name stays in `setup.json`, so putting the file back fixes it.
  (This needs care: today an empty drive at start could be written back as "nothing mounted"
  through `RecordMount`. The builder must make sure a mount that failed at start is not saved as
  an eject.)
- the command `machine.setup.list` and the Setups tab mark such a setup with "image missing";
- in a test, a missing image is a FAILED test that names the file and folder (the same rule as
  the recent "BIOS missing" change, commit 6305f8f3d), never a skip.

## 9. Tests and OS documents

**Tests start a setup by name**, through the same store. The shared helper is built:
`MachineSetupTestCopy.Make(board, setupsFolder, setupName, mediaFolder, tempRoot)` in
`RetroCore.Hosting.Machines/src/Config/`. It gives a `MachineStartSettings` over the temporary
folder with the setup in use; the test then starts the board with `machine.start` and gets the
setup's settings and copied disks. What it does:

- finds the setup by its name in the setups folder it is given (the checked-in setups of step 8,
  or a folder the test made), so the test and the user's window use the same file shape;
- copies the whole setup folder, its `Nvram/` included, into the temporary folder the test gives
  (the test deletes it), so a test never changes the user's saved BIOS settings;
- copies each disk and cartridge image the setup names from the media folder it is given to the
  same place under the temporary folder, so the machine mounts the copy;
- fails, naming the board and the setup, when the setup is missing, and naming the file and the
  folder searched when an image is missing.

Setups used by tests and documents are **checked into the repository** as files under the machine
package (for example `Machines.PCAT/setups/OS-2 Warp 3/setup.json` + `Nvram/cmos-....bin`), with
image names only (relative), so a fresh clone has them. On first start the program copies any
checked-in setup that the user does not have into `Setups/<model>/` (never overwriting a user's
setup of the same name). See Q7.

**OS documents** (`Machines.PCAT/docs/<os>.md`) get one line at the top: "Setup: `OS/2 Warp 3`
on the 486 C&T board", and the "BIOS settings" table the queue already asks for describes what is
in that setup's CMOS file.

## 10. Commands (command line, startup script, MCP)

Built in `MachineSetupCommandModule` (`RetroCore.Hosting.Machines/src/Config/`), registered by the
shared start-up code whenever the host has saved settings, so `retrocore-cli`, the desktop app's
console, the startup script and the MCP tools all get them. Each has a help line and works as a
line in the startup script (RUNTIME OPTIONS rule). They work on the board of the selected
machine, running or powered off. A setup name is unique only within its board; an unknown name
gives an error that names the board searched and lists its setups.

| Command | What it does |
|---|---|
| `machine.setup.list` | lists the setups of the selected board; `*` marks the one in use, and a setup whose disk image is not on disk says so |
| `machine.setup.show [name]` | prints what a setup holds: description, BIOS ROM, options, disks (no name: the one in use) |
| `machine.setup.load <name> [--restart] [--discard]` | puts it in use; the machine gets it when it is built again, at once with `--restart` (section 6) |
| `machine.setup.save` | saves the running machine's settings into the current setup now (BIOS settings are there already) |
| `machine.setup.saveas <name>` | copies the current settings and BIOS settings into a new setup and makes it current |
| `machine.setup.rename <old> <new>` | renames |
| `machine.setup.delete <name>` | see Q6 |
| start option `--setup=<name>` on `machine.start`, `machine.create`, `machine.switch` | `machine.start pcat486-cs4031 --setup="OS/2 Warp 3"` starts with that setup; `retrocore-cli --machine pcat486-cs4031 --setup "OS/2 Warp 3"` does the same from the command line |

Not built yet: the .ini tab of the settings window showing `machine.start <model>
--setup="<name>"` as its first line. Today it shows the `machine.start <model> --args "..."` line
with the settings themselves, which also works in a startup script.

## 11. The Setups tab

A tab in the tabbed settings window, LAST before .ini (order: General, Cards, Ports, Printers,
Controllers, Media, Setups, .ini) - see Q8. It is one shared panel class like the other tabs
(`MachineSetupsPanel`), and it is shown for every machine.

```
+----------------------------------------------------------------+
| Setups for: 486 with C&T chipset (pcat486-cs4031)              |
|                                                                |
|  +----------------------------------------------+              |
|  | * PC-DOS 3.30            (in use)            |  [Load]      |
|  |   OS/2 Warp 3                                |  [Save as..] |
|  |   Slackware 3.3          image missing       |  [Save over] |
|  |   Default                                    |  [Rename..]  |
|  +----------------------------------------------+  [Delete]    |
|                                                                |
|  Selected: OS/2 Warp 3                                         |
|   Board / BIOS:  AMI 486 C&T (CHIPS_1.AMI)    Memory: 16 MB    |
|   Cards:  1 COM1  2 COM2  3 NE2000 300h/9  4 Printer 378h/7    |
|   Hard disk C:  os2-warp3-ami486.img                           |
|   Floppy A:     (empty)                                        |
|   Network address: 00:00:1B:4A:91:0C                           |
+----------------------------------------------------------------+
```

- **Load** - fills every page of the window with the selected setup; nothing restarts until OK,
  and then only when something differs; Cancel leaves the machine as it was (section 6).
- **Save as...** - asks for a name in a small box (a name is a plain name, so a text box is right
  here; the "no text boxes" rule is about settings with a syntax); copies settings + BIOS settings.
- **Save over** - saves what the other tabs show now into the selected setup (asks to confirm when
  it is not the one in use).
- **Rename...**, **Delete** - Delete is refused for the setup in use.
- The summary is read from `setup.json` only; it does not need the machine to run.
- Save on the other tabs saves into the setup in use, as today; the tab header shows its name:
  "Settings - PC-DOS 3.30".

## 12. Build order (each step: its tests, run targeted, then the next)

1. **Move the settings code to the shared library** (section 4.1), no change in behaviour.
   Tests: the existing config tests in `UI.RetroCore.Tests` (moved with the code) stay green;
   the settings-window tests stay green.
2. **Setup store + file shape** (`MachineSetupStore`, new fields, relative image paths).
   Tests: list/save-as/save-over/load/rename/delete on a temp root; name to folder name; a setup
   of another model is refused; relative and full image paths both read back.
3. **Conversion** of `config-*.json` + `Nvram` + ROM pins into a first setup.
   Tests: a temp root holding copies of the four real PC/AT files and two `cmos` files converts to
   four setups with identical contents; running twice changes nothing; old file renamed, not
   deleted.
4. **Per-setup BIOS settings and network address** through `NvramDirectoryOverride`.
   Tests (PC/AT): two setups, change CMOS in one, the other unchanged; a new setup gets a new
   Novell-prefix address; save-as copies the address (or not, per Q4); the constructor-order
   check from section 4.4.
5. **Load puts the setup in use, a new build applies it** in both hosts (section 6), ROM pins
   from the setup, missing-image handling.
   Tests: headless host test loads setup B while A runs and the machine has B's cards and disks;
   a missing image gives the message, an empty drive, and `setup.json` unchanged.
6. **Commands** `machine.setup.*` and `--setup=`, help lines.
   Tests: `MachineCommandModuleTests`-style tests per command; a startup script with
   `machine.start ... --setup=` starts the right setup.
7. **Setups tab** in the tabbed window (built with the tabs track).
   Tests: headless Avalonia tests - list shows names and "in use"; Save as makes a folder; Load
   fills the window and OK applies it; Delete refused for the setup in use; summary lines.
8. **Tests and documents on setups**: checked-in PC/AT setups for the OS tests that exist
   (PC-DOS 3.30, OS/2 Warp 3, MINIX 2.0.4, Slackware 3.3, ELKS, SCO Xenix 286/386, QNX), test
   helper `PcAtSetups.Start`, OS tests moved onto it one by one, each document names its setup.
   Tests: each moved OS test still passes on its setup (these are the long [Explicit] tests; run
   by name).
9. Other machine families with battery-backed memory (Mac, BBC Master, Commodore LCD, Sun) get
   their first setup automatically from step 3; their tests are checked when each family is next
   worked on.

## 13. Open questions for Ronny

Q1. **Folder level for models.** One machine folder (PCAT) holds five models. Should setups be
`Setups/<model>/<name>/` (the list in the window shows only setups for the board you run), or
`Setups/<name>/` with the model written inside (one list for the whole PC/AT folder, and loading
a setup may switch the board)?
- **(Recommended) Per model** - `Setups/pcat486-cs4031/OS-2 Warp 3/`. A 286 setup never shows on
  the 486 board. Cost: the same OS on two boards is two setups.
- One list per folder - loading "OS/2 Warp 3" also switches to the 486 C&T board. Cost: the list
  mixes boards; a setup carries a CMOS file that only one board can read.

Q2. **When are changes saved into a setup?**
- **(Recommended) At once, as today.** Mounting a disk or pressing Save on a tab writes into the
  setup in use. "Save as" makes a copy. Cost: no "undo my experiment" - make a copy first.
- Only when asked ("Save over"). Tab changes and mounts are kept for this run only and the window
  asks "save changes?" on load/exit. Cost: more code, and a forgotten save loses work.

Q3. **ROM choice inside a setup.**
- **(Recommended) The setup names the ROM file by name, looked up in the machine's ROMs folder;**
  when it names none, the machine's normal ROM choice is used. Cost: renaming a ROM file breaks
  the setup (it then shows the missing-ROM notice).
- Keep ROM pins only in the shared `roms.override.json`. Cost: two setups cannot use two BIOS
  versions of the same board.

Q4. **"Save as" and the network address.**
- **(Recommended) A copy gets a NEW random address** (same Novell prefix 00:00:1B), so two setups
  can be on the same network at once. Cost: an OS installed with a fixed address must be told
  again (rare for these OSes).
- A copy keeps the same address. Cost: two copies running together clash on the network.

Q5. **Name of the converted first setup.**
- **(Recommended) "Default".**
- Named after the first mounted image ("hd10"). Cost: odd names when nothing or many are mounted.

Q6. **Delete.**
- **(Recommended) Delete removes the setup folder** after a "Delete setup X? This cannot be
  undone." question; images are never touched (they are not in the folder).
- No delete in the program; the user removes the folder by hand.

Q7. **Setups used by tests and documents.**
- **(Recommended) Checked into the repository** under the machine package and copied to the
  user's `Setups` on first start when missing (never overwriting). A fresh clone runs the OS
  tests with the same BIOS settings the documents describe.
- Only in the user's Documents folder. Cost: tests depend on one PC's saved state, which is
  how the hd10 "drive not ready" CMOS got there unnoticed.

Q8. **Where the Setups tab sits.**
- **(Recommended) Second to last: General, Cards, Ports, Printers, Controllers, Media, Setups,
  .ini.**
- First, before General, because it picks everything the other tabs show.

## Decisions (Ronny, 2026-11-18)

These answer the open questions above and replace the recommendations where they differ.

1. Setups are listed per board: `Setups/<board>/<name>/`. A 286 setup never shows on the 486.
2. Changes are saved into a setup ONLY when "Save over" is pressed. Loading another setup or closing the program with unsaved changes asks "save changes?". (For battery-backed memory replaced by decision 10.)
3. A setup names its own BIOS ROM file (the file stays in the ROMs folder).
4. "Save as" keeps the same network card address. Separately, the network card's settings get a field to view and edit its address, and a button to make a new random one (keeping the card maker's prefix).
5. The converted first setup is called "Default".
6. The Setups tab has Delete, after a yes/no question; disk images are never touched.
7. Setups used by the OS documents and tests are kept in the repository and copied into the user's Setups folder when missing, never overwriting.
8. When the saved BIOS settings do not match a mounted disk (drive type, floppy size), the status line says so in plain words and says how to change it in BIOS setup. The settings are not changed for the user, as on a real board.

9. The Setups tab sits just before .ini (Ronny, 2026-11-18).
10. Battery-backed memory (NVRAM, CMOS, PRAM, EEPROM, clock settings) is always saved into the setup in use by itself, without a question and without "Save over", like the real battery (Ronny, 2026-12-28). This replaces decision 2 for battery-backed memory only: hardware, media and options still change only with "Save over", and still ask.

What decision 10 means in the program:

- The running machine reads and writes the `Nvram/` files of its setup. It writes them within about
  a second of the machine's time after a change, when it is paused, and when it stops or the program
  closes. Nothing is written when nothing changed.
- The Commodore LCD, whose whole RAM is battery-backed and changes all the time, compares its RAM
  once a second with what was saved, without the machine's own counters and the screen. A change is
  in the file in under two seconds, with at least five seconds between two writes. The image is made
  a piece at a time beside the running machine, so no picture is late for it.
- A file is replaced in one step (`WholeFile.Write`), so a program that is killed leaves the old
  file or the new one, never half of one.
- A change of battery-backed memory is no "unsaved change": closing the program does not ask,
  `machine.setup.load` and `--setup` are not refused because of it, and "Throw them away" leaves it
  as it is.
- "Save over" on another setup gives that setup the running machine's battery-backed memory, and
  "Save as" copies it into the new one. The machine saves into that setup from then on.
- Two programs running the same setup write the same files and do not see each other's changes:
  the last change written is what the next start reads. Two programs with different setups of one
  board do not touch each other's files.
- A program keeps the setup it started with, also when another program puts another one in use:
  "Save over", the mark in the list and "unsaved changes" mean that setup. The choice of the other
  program holds for the next start. When the ROM choice on disk is the other setup's, "Save over"
  keeps the ROMs the program's own setup had. A setup another program renamed or deleted is not
  written; "Save over" says that it is not there, and "Save as" makes a new one.
