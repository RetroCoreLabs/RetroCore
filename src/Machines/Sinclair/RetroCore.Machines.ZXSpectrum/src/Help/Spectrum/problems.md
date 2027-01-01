# Problems

## "REQUIRED ROM MISSING"

The screen names the file and the folder where it looked. Put the file there, then press "Power Off" and "Power On".

<!--only: zxspectrum128-->
## No menu at the start

`128-0.rom` or `128-1.rom` is missing: the machine started as a 48K machine.
<!--end-->

## The tape does nothing

The Spectrum was not told to load, or the tape was put in before that and has played past its start. Type `LOAD ""` and
Enter (on the 128: Enter on "Tape Loader"), then wind the tape back with `zxspectrum.tape rewind` in the console.
[Saved games and tapes](media.md) has the keys.

## "R Tape loading error"

The Spectrum lost its place on the tape. Type `LOAD ""` and Enter again, then `zxspectrum.tape rewind` in the console.

When it happens again at the same place:

- The game may be for the other model: try a 128 tape on the ZX Spectrum 128 and a 48K tape on the ZX Spectrum (48K).
- The file may be damaged: get another copy.

## The game asks for the tape again and nothing comes

The tape stopped, or it has run to its end. `zxspectrum.tape` says where it is; `zxspectrum.tape play` plays on.

## A file is refused

The message says why. The usual reasons:

- "The file is a saved game of a ZX Spectrum 128": start the ZX Spectrum 128 and open the file there.
- The file needs a machine or an add-on that is not built: a Spectrum +2A or +3, a disk drive, Interface 1, a clone.
- The file is cut off or is not the kind its name says: get another copy.

Saved games of the kinds `.sp`, `.zx`, `.snp`, `.slt` and others are not read: change them to `.z80` or `.szx` with a
program that can.

## "not written over"

`zxspectrum.save` never writes over a file. Choose a name that is not there.

## The joystick does nothing

The game waits for another interface. Change the option `joystick`; it works at once.
