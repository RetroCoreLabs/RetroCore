# Saved games and tapes

| File | What it is | What happens when it is opened |
|---|---|---|
| `.sna`, `.z80`, `.szx` | a saved game: the whole machine at one moment | the game goes on at once from where it was saved |
| `.tap`, `.tzx`, `.pzx`, `.csw` | a tape | the tape is put in the recorder and plays; the Spectrum must be told to load it |

Floppy disks (`.dsk`, `.trd`, `.scl`) do not work: this machine has no disk drive.

## Open a saved game

Drop the file on the window. In the console:

```
machine.load "game.z80"
```

No key is needed: the game runs at once. Some games were saved while they wait for a key; press the key the screen asks for.

A saved game is for one model:

- A file saved on a 128 loads only on the ZX Spectrum 128. The 48K machines refuse it and say so.
- A file saved on a 48K loads on all three machines. The 128 is a 48K machine afterwards, until "Power Off" and "Power On".
- A file that needs something this machine does not have (a disk drive, a Spectrum +2A or +3, a clone) is
  refused, and the message names what is missing. Nothing of the file is loaded then.
- A 48K file with values of an AY sound chip on a machine without the chip, and a file made with the ZX Interface 1
  plugged in, are loaded without them. The log says "Loaded without ..." and names what was left out.

## Load a tape

Put tape files in the folder <!--=folder:Media/Tapes-->`Machines/ZXSpectrum/Media/Tapes`<!--/--> of the RetroCore data folder.

**The tape does not start the game by itself.** First tell the Spectrum to load, then put the tape in, because the tape
plays from the moment it is in.

<!--only: zxspectrum, zxspectrumplus-->
1. Press J: `LOAD` is on the screen. Type `"` twice, not too fast: `LOAD ""` is on the screen. On the Spectrum keyboard
   `"` is SYMBOL SHIFT and P (right Shift and P on the PC).
2. Press Enter. The Spectrum now waits for the tape.
3. Put the tape in: drop the file on the window, or press "Disks", then "Mount..." in the tape row.
<!--end-->
<!--only: zxspectrum128-->
1. The menu is on the screen, with the bar on "Tape Loader". Press Enter.
2. Put the tape in: drop the file on the window, or press "Disks", then "Mount..." in the tape row.

A game for the 48K that does not work this way: choose "48 BASIC" in the menu (arrow down three times, Enter). Then press J,
type `"` twice, so `LOAD ""` is on the screen, press Enter, and put the tape in.
<!--end-->

The same in the console:

<!--only: zxspectrum, zxspectrumplus-->
```
kb.type j""\r
machine.load "game.tzx"
```

`kb.type` types the text on the Spectrum keyboard: `j` is the key J, so `LOAD` appears.
<!--end-->
<!--only: zxspectrum128-->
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
zxspectrum.tape rewind
```

### The tape row

The window "Disks" has a row under the tape with the tape counter:

| In the row | What it does |
|---|---|
| the rewind key (left) | winds the tape back to its start; it plays from there |
| the bar | shows where the tape is. Drag it to move the tape: the tape goes to the start of the block at that place and plays from there |
| the wind-to-end key (right) | winds the tape to its end, where it stops |
| the counter | the place and the length in bytes of the tape file, and as time |
| the box "byte offset" and "Set" | moves the tape to a place typed as a number |

- The row has no keys for play and stop: use `zxspectrum.tape play` and `zxspectrum.tape stop`. A tape that was stopped
  with `zxspectrum.tape stop` stays stopped when it is moved.
- The time of the whole tape is right. The time in between is only near: a block starts with some seconds of tone that
  count no bytes, so the time shown at the start of a block is too short, by about six seconds for each header before it.
- In a `.csw` file, which is one long recording, the bar moves to the very place.

The keys and the bar were not tried by hand in the window; the deck behind them is tested.

| Command | What it does |
|---|---|
| `zxspectrum.tape` | says which tape is in, which block it is at, and whether it plays |
| `zxspectrum.tape stop` | stops the tape |
| `zxspectrum.tape play` | plays on from where it stopped |
| `zxspectrum.tape rewind` | winds back and plays from the start |

### A tape with machine code only

Some tapes have no BASIC part. The label or the instructions then say `LOAD ""CODE`:

<!--only: zxspectrum, zxspectrumplus-->
1. Press J and type `"` twice.
2. Press left Shift and right Shift together, once: the cursor is an **E**.
3. Press I: `CODE` is on the screen. Press Enter, then put the tape in.
<!--end-->
<!--only: zxspectrum128-->
Choose "48 BASIC" in the menu first. Then:

1. Press J and type `"` twice.
2. Press left Shift and right Shift together, once: the cursor is an **E**.
3. Press I: `CODE` is on the screen. Press Enter, then put the tape in.
<!--end-->

### A game that loads more from the tape later

Some games load the next level from the tape. A `.tzx` or `.pzx` tape can stop by itself at the right place; start it again
with `zxspectrum.tape play` when the game asks for the tape. A `.tap` tape never stops: stop it with `zxspectrum.tape stop`
when the first part is loaded.

## After the game is loaded

Most games show a list of controls first. Press the number or the letter the screen shows. The joystick in the list must be
the one the option `joystick` has: "Kempston" is `kempston`, "Sinclair" or "Interface 2" is `sinclair`, "Cursor" is
`cursor`. [First start](start.md#joystick) has the table. "Keyboard" always works.

## Which machine for which file

- A file or a tape with "128" in its name or on its label: the ZX Spectrum 128.
- Everything else: the ZX Spectrum (48K). When a 48K game does not work on the 128, start the 48K machine.

## Save your own game

### The whole machine, at any moment

```
zxspectrum.save mygame.szx
```

The ending chooses the kind: `.szx`, `.z80` or `.sna`. A name without a folder goes to
<!--=folder:Media/Programs-->`Machines/ZXSpectrum/Media/Programs`<!--/-->. A file that is there already is never written
over: choose another name. Open the file later as every other saved game. Take `.szx` or `.z80`; a `.sna` of a 48K puts
two bytes on the game's stack, and the program refuses to write it when there is no room for them.

### With the game's own SAVE, on tape

When a game or BASIC saves to tape (`SAVE "name"`, then a key when the screen says "Start tape, then press any key"),
RetroCore records it. Nothing has to be started. The blocks go to a new file `saved-001.tap` in the tape folder, or the
next free number: one file for each run of the machine, and no file is ever written over. The log names the file. Load it
as every other tape.

Only a save at the normal speed of the Spectrum ROM is recorded. A game that saves with its own fast routine is not.

The console commands on this page were tried. The steps in the window were not tried by hand.
