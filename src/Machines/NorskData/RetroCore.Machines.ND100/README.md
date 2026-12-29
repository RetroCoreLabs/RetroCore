# RetroCore.Machines.ND100

Norsk Data ND-100 minicomputer, alone or with the ND-500 and ND-5000 processors that can share its bus.
The parts are packages of their own: `RetroCore.CPU.ND100` (ND-100, ND-100/CE, ND-100/CX, ND-110 and
ND-120 types), `RetroCore.CPU.ND500`, and `RetroCore.Buses.NDBus` with the cards. An ND-500 that runs
programs without an ND-100 is `RetroCore.Machines.ND500`.

The machine starts as an ND-100/CX with 2 MB of memory. It has no screen of its own: the operator's
console is a serial port, and the host program shows it in a terminal window.

## Start SINTRAN III

In `retrocore-cli`, with a disk image of your own:

```
machine.create nd100
device.add FX 0
device.add SMD 0
device.attach BD0 sintran.img
device.boot BD0
```

`device.types` lists the cards, `device.list` the ones that are in the machine. `device.boot` works
while the ND-100 is not running, and needs the card and the file to be in place.

| Drive | Card | How it starts |
|---|---|---|
| `BD0` | SMD disk | the disk card reads the start block, as on the real machine |
| `HD0` | Winchester disk | the disk card reads the start block, as on the real machine |
| `BD1` to `BD3`, `HD1` and up, `SI0` and up | the other drives, SCSI disks | the start block is read straight from the image |
| `FD0` | floppy | the floppy card reads the start program and hands it to the ND-100, as on the real machine |

## The console

The operator's console is shown as text, in the window or in the command line itself (`--console`).
It can also be shown on a complete emulated Tandberg terminal, with its own firmware, screen and
keyboard:

```
console.terminal tdv2200
```

This needs the ROM files of the TDV 2200 in that machine's `ROMs` folder. `console.show` brings the text
screen back in front, `console.terminal text` takes the terminal away. The setting `console-terminal`
does the same each time the machine starts. `console.serve 9001` puts the console on a TCP port as well.
Ctrl-E on that line stops the machine; what is typed there then is taken as RetroCore commands, until
`cont` runs the machine again.

## Disk images and programs

No Norsk Data software is in the package. SINTRAN III, the test programs and the floppies are the
user's own files.

## Debug a program

`dap.start 4711` opens a port for a debugger that speaks the Debug Adapter Protocol, such as Visual Studio
Code. Its `launch` loads a program straight into memory, and so does the command `machine.load`:

| File | Loaded as |
|---|---|
| a.out of the linker `nd100-ld`, code and data in one space or apart | the program with its names |
| BPUN, Norsk Data's boot format | the program, started where its own loader starts it |
| a name that ends in PROG | a SINTRAN program file |
| Motorola S-record, Intel HEX | the program; its data addresses count bytes, its start address counts words |
| anything else | memory content from address 0 |

Break points on a source line need the program linked with `nd100-ld -m` and its C files compiled with
`-g`. The linker then writes a file with the ending `.srcmap`; keep it beside the program.

## The date

SINTRAN III without corrections does not take years from 2000 on, so the clock of the operator's
panel runs 28 years behind. The weekdays are right.

## License

The package code is MIT. See the
[repository](https://github.com/RetroCoreLabs/RetroCore/blob/main/LICENSE).
