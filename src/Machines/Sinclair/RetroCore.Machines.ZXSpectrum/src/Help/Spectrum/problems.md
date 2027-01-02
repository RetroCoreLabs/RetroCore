# Problems

## "REQUIRED ROM MISSING"

The screen names the file and the folder where it looked. Put the file there, then press "Power Off" and "Power On".

<!--only: zxspectrum128-->
## No menu at the start

`128-0.rom` or `128-1.rom` is missing: the machine started as a 48K machine.
<!--end-->
<!--only: zxspectrumplus2-->
## No menu at the start

`plus2-0.rom` or `plus2-1.rom` is missing: the machine started as a 48K machine. The +2 needs its own two files; the files
of the ZX Spectrum 128 are not used for it.
<!--end-->
<!--only: zxspectrumplus2a, zxspectrumplus3-->
## No menu at the start

One of the four ROM files is missing, or the four are not of one version. The machine needs `plus3-41-0.rom` to
`plus3-41-3.rom`, or `plus3-40-0.rom` to `plus3-40-3.rom`.
<!--end-->

## The tape does nothing

The Spectrum was not told to load, or the tape was put in before that and has played past its start. Type `LOAD ""` and
Enter (on the 128 and the +2: Enter on "Tape Loader"; on the +2A and the +3: Enter on "Loader"), then wind the tape back: press "Disks" and the rewind key in the row under
the tape, or type `tape.rewind` in the console.
[Saved games and tapes](media.md) has the keys.

## "R Tape loading error"

The Spectrum lost its place on the tape. Type `LOAD ""` and Enter again, then wind the tape back: the rewind key in the
tape row of the window "Disks", or `tape.rewind` in the console. To load only the block that failed, drag the
bar in the tape row back a little: the tape goes to the start of the block at that place.

When it happens again at the same place:

- The game may be for the other model: try a 128 tape on the ZX Spectrum 128 and a 48K tape on the ZX Spectrum (48K).
- On the ZX Spectrum 16K: the game may need 48 KB of memory. Try it on the ZX Spectrum (48K).
- The file may be damaged: get another copy.

## The game asks for the tape again and nothing comes

The tape stopped, or it has run to its end. The tape row of the window "Disks" says which, and `tape.status` in the
console; the play key (`tape.play`) plays on. Dragging the bar back from the end starts the tape again.

## A file is refused

The message says why. The usual reasons:

- "The file is a saved game of a ZX Spectrum 128", "of a ZX Spectrum +2", "of a ZX Spectrum +2A" or "of a ZX Spectrum
  +3": start that machine and open the file there.
- A `.z80` file of a +2A or a +3 that "does not hold the value of port $1FFD": the program that made it left out how the
  memory was set up. Save the game again as `.szx`, with the program it came from.
- "The file is a saved game of a ZX Spectrum 48K, and this machine is a ZX Spectrum 16K": the 16K has too little memory
  for it. Start the ZX Spectrum (48K) and open the file there.
- The file needs a machine or an add-on that is not built: a clone, an add-on with a disk drive, or an add-on
  whose ROM was switched in when the file was saved.
- The file is cut off or is not the kind its name says: get another copy.

Saved games of the kinds `.sp`, `.zx`, `.snp`, `.slt` and others are not read: change them to `.z80` or `.szx` with a
program that can.

<!--only: zxspectrumplus3-->
## A disk does not start

- "Loader" waits for a tape: the disk has no program that starts by itself. Choose "+3 BASIC" in the menu, type `cat`
  and Enter to see the files, then `load "name"` and Enter.
- The file is refused when it is put in: it is not a `.dsk` file of the +3. Many machines use the ending `.dsk` for
  their own kind of disk file; the one of the +3 starts with the text "MV - CPC" or "EXTENDED CPC DSK".
- The game starts to load and then stops or starts again: it may have a copy protection that is not built. See
  [what does not work](media.md#what-does-not-work).
- The line under the menu does not name drive B: the setting "drive-b" is off. Switch it on and start the machine
  again. See [the second drive](media.md#the-second-drive).

<!--end-->
## "Loaded without ..."

The saved game is loaded, but it was made on a machine with something this machine does not have. The log says what was
left out:

- "the values of the AY sound chip": a 48K game with an AY sound chip added. It runs, without that sound. Open the file
  on the ZX Spectrum 128, +2, +2A or +3 to hear it.
- "the ZX Interface 1": the game runs until it uses the interface (Microdrive, network, serial port); that part does not
  work.

## "not written over"

`zxspectrum.save` never writes over a file. Choose a name that is not there.

## The joystick does nothing

The game waits for another interface. Change the option `joystick`; it works at once.
