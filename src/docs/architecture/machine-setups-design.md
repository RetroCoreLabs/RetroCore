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

The rules:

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
| `machine.option [name] [value] [--restart]` | shows the options, or changes one in the running settings, as Configure does; `machine.setup.save` keeps it |
| `machine.setup.save` | saves the running machine's settings into the current setup now (BIOS settings are there already), with the options given at the start (`--args`, `--machine-args`) and the network it runs on; an argument no setup can hold is named |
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
