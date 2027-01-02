# Saved games and tapes

| File | What it is | What happens when it is opened |
|---|---|---|
| `.sna`, `.z80`, `.szx` | a saved game: the whole machine at one moment | the game goes on at once from where it was saved |
| `.tap`, `.tzx`, `.pzx`, `.csw` | a tape | the tape is put in the recorder and plays; the Spectrum must be told to load it |

<!--only: zxspectrum, zxspectrumplus, zxspectrum16k, zxspectrum128, zxspectrumplus2, zxspectrumplus2a-->
Floppy disks (`.dsk`, `.trd`, `.scl`) do not work: this machine has no disk drive.
<!--end-->
<!--only: zxspectrumplus3-->
A floppy disk of the +3 is a `.dsk` file: see [Disks](#disks). Disks of add-on drives (`.trd`, `.scl`) do not work.

## Disks

The +3 has a disk drive for 3 inch disks in its case: drive A:. A disk is a `.dsk` file, of the kind that starts with the
text "MV - CPC" or with "EXTENDED CPC DSK". Put disk files in the folder
<!--=folder:Media/Disks-->`Machines/ZXSpectrum/Media/Disks`<!--/--> of the RetroCore data folder.

### Start a game from a disk

1. Put the disk in: drop the `.dsk` file on the window, or press "Disks", then "Mount..." in the row of drive A:.
2. The menu is on the screen, with the bar on "Loader". Press Enter.

In the console:

```
machine.mount disk "game.dsk"
kb.enter
```

"Loader" starts a disk that was made to start by itself. With any other disk it goes on to the tape. Then choose
"+3 BASIC" in the menu (arrow down, Enter) and type:

```
cat
load "name"
```

`cat` lists the files on the disk, and `load "name"` loads one of them. Press Enter after each. The first key after a
message such as `0 OK` only takes the message away.

The drive turns at the speed of the real one, so a game takes as long to load as on the +3.

### Save on a disk

In +3 BASIC `save "name"` saves the program on the disk in drive A:. What the +3 writes goes into the `.dsk` file at once.
Keep a copy of a disk you care about.

To keep a file as it is, put the disk in write-protected:

```
machine.mount disk "game.dsk" --readonly true
```

The +3 then finds the disk write-protected: `save` ends with "Disk is write protected", and nothing is written.

`format "a:"` in +3 BASIC makes an empty disk of the one in the drive, and everything on it is gone.

### A new, empty disk

RetroCore makes a new `.dsk` file of one side with 40 tracks, the disk +3 BASIC formats. There are two kinds:

| Kind | Id for the command | What it is |
|---|---|---|
| Spectrum +3 disk, formatted | `formatted` | an empty disk, ready for `save`. `cat` says "No files found" and "173K free" |
| Spectrum +3 disk, unformatted | `unformatted` | a disk as it comes from the shop. Format it first: `format "a:"` |

In the window: press "Disks", then "New disk…" in the row of the drive, and pick the kind. Give the file a name. The
new disk is put in the drive at once.

In the console the disk is made and then put in:

```
machine.newdisk disk "mydisk.dsk" --kind formatted
machine.mount disk "mydisk.dsk"
```

`machine.newdisk disk` alone lists the kinds. For drive B: add `--unit 1` to both commands. A file that is there already
is never written over: choose another name. A name without a folder goes to the folder for disks named above; this was
tried with the whole path of the file, not with a bare name.

A disk that was never formatted gives "missing address mark - Retry, Ignore or Cancel?" when it is read: press C, then
format it.

Take the disk out with "Eject" in the "Disks" window, or:

```
machine.unmount disk
```

### The second drive

Drive B: is an extra drive that is plugged into the socket at the back of the +3. A +3 out of its box has none. Switch
the setting "drive-b" on in the settings of the machine, or start the machine with it:

```
machine.start zxspectrumplus3 --args "--drive-b=true"
```

The +3 looks for the second drive when it is switched on, so the setting needs a new start. The line under the menu then
says "Drives A:, B: and M: available.", and the "Disks" window has a row for drive B:. A disk can be put in at any time:

```
machine.mount disk "data.dsk" --unit 1
```

In +3 BASIC: `cat "b:"`, `load "b:name"`, `save "b:name"`.

Without the setting the +3 uses its one drive for B: as well: `cat "b:"` gives "Please put the disk for B: into the
drive then press any key". Put the other disk into drive A: and press a key.

### What does not work

- A disk with a copy protection that needs a sector to read differently each time: such a sector reads the same every
  time here. The game may refuse to start.
- The other side of a disk. A real 3 inch disk is turned over for its second side; of a `.dsk` file with two sides the +3
  reaches the first side only.
- Formatting a track the file has no room for: a `.dsk` file does not grow. This happens with a track the file marks as
  never formatted, and with a format that puts more on a track than the file holds for it. The +3 reports an error.
- A saved game (`.z80`, `.szx`) does not hold the disk. Opening a saved game leaves the disks in the drives as they are.

Read errors that the `.dsk` file records for a sector (a checksum error, a deleted sector, a track that was never
formatted) are given to the program as the real disk gives them.
<!--end-->

## Open a saved game

Drop the file on the window. In the console:

```
machine.load "game.z80"
```

No key is needed: the game runs at once. Some games were saved while they wait for a key; press the key the screen asks for.

A saved game is for one model:

- A file saved on a 128 or on a +2 loads on the ZX Spectrum 128 and on the ZX Spectrum +2. The 16K and the 48K machines
  refuse it and say so. It also loads on the +2A and the +3, with the 48 BASIC ROM where the game expects it; a game
  that calls the menu ROM of the 128 does not work there.
- A file saved on a +2A or on a +3 loads on the ZX Spectrum +2A and on the ZX Spectrum +3. Every other machine refuses it
  and says so.
- A file saved on a 48K loads on every machine but the 16K, which has no memory for it. The 128, the +2, the +2A and the
  +3 are 48K machines afterwards, until "Power Off" and "Power On".
- A file saved on a 16K loads on every machine.
- A file that needs something this machine does not have (an add-on with a disk drive, a clone) is
  refused, and the message names what is missing. Nothing of the file is loaded then.
- A 48K file with values of an AY sound chip on a machine without the chip, and a file made with the ZX Interface 1
  plugged in, are loaded without them. The log says "Loaded without ..." and names what was left out.

## Load a tape

Put tape files in the folder <!--=folder:Media/Tapes-->`Machines/ZXSpectrum/Media/Tapes`<!--/--> of the RetroCore data folder.

**The tape does not start the game by itself.** First tell the Spectrum to load, then put the tape in, because the tape
plays from the moment it is in.

<!--only: zxspectrum, zxspectrumplus, zxspectrum16k-->
1. Press J: `LOAD` is on the screen. Type `"` twice, not too fast: `LOAD ""` is on the screen. On the Spectrum keyboard
   `"` is SYMBOL SHIFT and P (right Shift and P on the PC).
2. Press Enter. The Spectrum now waits for the tape.
3. Put the tape in: drop the file on the window, or press "Disks", then "Mount..." in the tape row.
<!--end-->
<!--only: zxspectrum128, zxspectrumplus2-->
1. The menu is on the screen, with the bar on "Tape Loader". Press Enter.
2. Put the tape in: drop the file on the window, or press "Disks", then "Mount..." in the tape row.

A game for the 48K that does not work this way: choose "48 BASIC" in the menu (arrow down three times, Enter). Then press J,
type `"` twice, so `LOAD ""` is on the screen, press Enter, and put the tape in.
<!--end-->
<!--only: zxspectrumplus2-->

The real +2 has its cassette recorder in the case. Here the tape row of the window "Disks" is that recorder.
<!--end-->
<!--only: zxspectrumplus3-->
With a disk in drive A: that starts by itself, "Loader" starts the disk and not the tape: take the disk out first.

<!--end-->
<!--only: zxspectrumplus2a, zxspectrumplus3-->
1. The menu is on the screen, with the bar on "Loader". Press Enter.
2. Put the tape in: drop the file on the window, or press "Disks", then "Mount..." in the tape row.

A game for the 48K that does not work this way: choose "48 BASIC" in the menu (arrow down three times, Enter). Then press J,
type `"` twice, so `LOAD ""` is on the screen, press Enter, and put the tape in.
<!--end-->
<!--only: zxspectrumplus2a-->

The real +2A has its cassette recorder in the case. Here the tape row of the window "Disks" is that recorder.
<!--end-->

The same in the console:

<!--only: zxspectrum, zxspectrumplus, zxspectrum16k-->
```
kb.type j""\r
machine.load "game.tzx"
```

`kb.type` types the text on the Spectrum keyboard: `j` is the key J, so `LOAD` appears.
<!--end-->
<!--only: zxspectrum128, zxspectrumplus2, zxspectrumplus2a, zxspectrumplus3-->
```
kb.enter
machine.load "game.tzx"
```

`kb.enter` presses Enter on the Spectrum keyboard. Not tested; Enter pressed in the window is.
<!--end-->

The border shows stripes while the tape loads. The tape runs at the speed of the real one: a game of 48 KB takes about five
minutes. Most games start by themselves when they are loaded. When the screen says `0 OK` and nothing more happens, press
R and Enter (`RUN`).

### The tape was in too early

A tape that was put in before `LOAD ""` has played past its start. Wind it back: it then plays from the start again.
Press "Disks" and then the rewind key in the row under the tape, or in the console:

```
tape.rewind
```

### The keys of the recorder

The window "Disks" has a row under the tape with the keys of a cassette recorder. Each key is also a command for the
console.

| In the row | Command | What it does |
|---|---|---|
| rewind | `tape.rewind` | winds the tape back to its start; it plays from there |
| play | `tape.play` | plays on from where the tape stands |
| stop | `tape.stop` | stops the tape. It stays stopped when it is moved, until play |
| wind to the end | `tape.end` | winds the tape to its end, where it stops |
| the bar | `tape.seek 1:30` | shows where the tape is, in time. Drag it to move the tape: the tape goes to the start of the block at that time and plays from there |
| the box "go to" | `tape.seek MANIC` | type a time (`90` or `1:30`) or the name of a program and press Enter |
| the list of programs | `tape.seek --place 2` | the named parts of the tape with the time each starts at; pick one to go to it |

- Under the bar: the time and the length of the tape, what the recorder is doing (playing, stopped, at the end), and the
  name of the program the tape is at. `tape.status` says the same in the console, and lists the named parts.
- The time is the real playing time, with the tones and the pauses.
- The named parts are the programs (the name in each header) and, in a `.tzx` or `.pzx` file, the names the file gives its
  parts.
- There is no record key: `SAVE` is recorded by itself, into a new file. The row says which file.
- In a `.csw` file, which is one long recording, the bar moves to the very place.

The keys and the bar were not tried by hand in the window; the recorder behind them and the row are tested.

### A tape with machine code only

Some tapes have no BASIC part. The label or the instructions then say `LOAD ""CODE`:

<!--only: zxspectrum, zxspectrumplus, zxspectrum16k-->
1. Press J and type `"` twice.
2. Press left Shift and right Shift together, once: the cursor is an **E**.
3. Press I: `CODE` is on the screen. Press Enter, then put the tape in.
<!--end-->
<!--only: zxspectrum128, zxspectrumplus2, zxspectrumplus2a, zxspectrumplus3-->
Choose "48 BASIC" in the menu first. Then:

1. Press J and type `"` twice.
2. Press left Shift and right Shift together, once: the cursor is an **E**.
3. Press I: `CODE` is on the screen. Press Enter, then put the tape in.
<!--end-->

### A game that loads more from the tape later

Some games load the next level from the tape. A `.tzx` or `.pzx` tape can stop by itself at the right place; start it again
with the play key (`tape.play`) when the game asks for the tape. A `.tap` tape never stops: stop it with the stop key
(`tape.stop`) when the first part is loaded.

## After the game is loaded

Most games show a list of controls first. Press the number or the letter the screen shows. The joystick in the list must be
the one the option `joystick` has: "Kempston" is `kempston`, "Sinclair" or "Interface 2" is `sinclair`, "Cursor" is
`cursor`. [First start](start.md#joystick) has the table. "Keyboard" always works.

## Which machine for which file

- A file or a tape with "128" in its name or on its label: the ZX Spectrum 128 or the ZX Spectrum +2.
- A file or a tape with "+3" or "+2A" in its name or on its label: the ZX Spectrum +3 or the ZX Spectrum +2A.
- Everything else: the ZX Spectrum (48K). When a 48K game does not work on a bigger machine, start the 48K machine.
- The ZX Spectrum 16K runs only what fits in 16 KB of memory.

## Save your own game

### The whole machine, at any moment

```
zxspectrum.save mygame.szx
```

The ending chooses the kind: `.szx`, `.z80` or `.sna`. A name without a folder goes to
<!--=folder:Media/Programs-->`Machines/ZXSpectrum/Media/Programs`<!--/-->. A file that is there already is never written
over: choose another name. Open the file later as every other saved game. Take `.szx` or `.z80`; a `.sna` of a 48K puts
two bytes on the game's stack, and the program refuses to write it when there is no room for them.

A `.szx` and a `.z80` say which machine they come from: 16K, 48K, 128, +2, +2A or +3. A `.sna` cannot: one saved on the +2
is a file of a 128, and the 16K, the +2A and the +3 do not write a `.sna` at all.

### With the game's own SAVE, on tape

When a game or BASIC saves to tape (`SAVE "name"`, then a key when the screen says "Start tape, then press any key"),
RetroCore records it. Nothing has to be started. The blocks go to a new file `saved-001.tap` in the tape folder, or the
next free number: one file for each run of the machine, and no file is ever written over. The log names the file. Load it
as every other tape.

Only a save at the normal speed of the Spectrum ROM is recorded. A game that saves with its own fast routine is not.

The console commands on this page were tried. The steps in the window were not tried by hand.
