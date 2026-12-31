# Cards

The machine has slots for cards. Choose them on the tab "Cards" of the machine's settings, or in the console before the machine
starts:

```
machine.start appleiiplus --args "--slot4=mockingboard"
```

Slot 6 always holds the two floppy drives. A card goes in or out only when the power is switched on again.

## Mockingboard: music in stereo

Value `mockingboard`. Two sound chips of three voices each, one for the left and one for the right loudspeaker. Many games play
music on it. Most of them look for it in slot 4.

The card has no speech chip, so it does not talk. When a program stops in the middle of a tone and you press Reset, the tone goes on, as on the
real card. Power Off and On stops it.

## AppleMouse II

Value `mouse`, usually for slot 4. It needs its ROM, `342-0270-C.bin` (2,048 bytes, MD5
`22563ab338024dac7b03510371d49c57`), in the ROM folder.

```
machine.start appleiie-enhanced --args "--slot4=mouse"
```

Click in the picture and the mouse of your computer moves the one of the Apple. The left button is its button.

This program for BASIC without a disk shows the position and the button until you press a key. The third number is 1 while the button is held and 4
while it is up, and a minus sign stands in front of it after a key.

```
10 PR#4: PRINT CHR$(1): PR#0
20 IN#4: INPUT "";X,Y,S: IN#0
30 VTAB 10: PRINT X SPC(2) Y SPC(2) S SPC(5)
40 IF S > 0 THEN 20
```

Under ProDOS or DOS 3.3 write `PRINT CHR$(4) "PR#4"` for `PR#4`, and the same for `PR#0`, `IN#4` and `IN#0`.

The card has a small processor of its own, whose program has not been read. RetroCore's was written from the messages that the ROM
of the card exchanges with it and from Apple's manual. The commands of the ROM that are only for tests do nothing.

## TimeMaster II H.O.: the time

Value `clock`, for any slot. It needs its ROM, `TimeMaster II H.O. rev 5.bin` (4,096 bytes, MD5
`56cc526ebb3c33142c401a581afa622e`), in the ROM folder.

```
machine.start appleiie-enhanced --args "--slot4=clock"
```

The card has the time of your computer when the power goes on. A program cannot set it.

ProDOS finds the card by itself and gives each file that you save its date and time. The year is wrong. The card gives ProDOS no year, and ProDOS
takes one from an old list: ProDOS 2.4.1 writes 98 for 30 December 2026.

This program shows the time in BASIC under ProDOS or DOS 3.3, with the card in slot 4:

```
10 D$ = CHR$(4)
20 PRINT D$ "PR#4": PRINT D$ "IN#4"
30 INPUT ":";T$
40 PRINT D$ "PR#0": PRINT D$ "IN#0"
50 PRINT T$
```

## Super Serial Card: printer, terminal and modem

Value `ssc`, for slot 1 and slot 2. It needs its ROM, `3410065A.BIN` (2,048 bytes, MD5 `67c0d61ab0911183faf05270f881a97e`), in the
ROM folder. `serial1` says what the card in slot 1 is connected to, and `serial2` the one in slot 2:

| Choice | What it is |
|---|---|
| `printer` | a printer, for slot 1 the usual one: an Apple ImageWriter II. Its pages are in the printer window. |
| `terminal` | a terminal tab in the window, for slot 2 the usual one |
| `modem` | a modem that dials over the internet: `ATDT` and an address |
| `shared` | the serial server of the program: see `console.mux` |

```
machine.start appleiiplus --args "--slot1=ssc --serial1=printer"
```

In BASIC `PR#1` sends everything to the printer, and `PR#0` goes back to the screen. `PR#1`, `LIST`, `PR#0` prints a program.

The switches of the card are set for you as its manual says: 9600 baud for a printer, 1200 baud, 7 data bits and no parity for a
terminal or modem. A program can choose another speed by itself.

BASIC sends each character with an extra eighth bit, as the real computer does. The ImageWriter II drops it. The model "Plain text
printer" does not know such characters and prints nothing.

## Videoterm: 80 columns

Value `videoterm`, for slot 3 of the ][, the ][+ and the J-Plus. The //e has 80 columns of its own. The card needs these files in the
ROM folder:

| File | Size | What it is |
|---|---|---|
| `Videx Videoterm ROM 2.4.bin` | 1,024 | the program of the card |
| `Videx Videoterm Character ROM Normal.bin` | 2,048 | the characters |
| `Videx Videoterm Character ROM Inverse.bin` | 2,048 | black on white characters; the card works without it |

```
machine.start appleiiplus --args "--slot3=videoterm"
```

`PR#3` turns the 80 columns on. A reset (Ctrl with the reset key) goes back to the 40 columns. The window shows one of the two
pictures, as the Soft Video Switch of Videx did: the card's text, or the computer's own while a program shows graphics.

## SoftCard: CP/M

Value `softcard`, for any slot; Microsoft suggests slot 4. On a //e not slot 3. The card is a Z80 processor and needs no ROM.
While the Z80 runs, the 6502 of the computer stands still.

Download `049_Microsoft_Softcard_Original_Master.dsk`, CP/M 2.20B, from the
[Internet Archive](https://archive.org/details/riag_008_049_-_Microsoft_-_Softcard_-_Original_-_Master) into the floppy folder. Then:

```
machine.create appleiiplus --args "--slot4=softcard"
machine.mount disk "049_Microsoft_Softcard_Original_Master.dsk"
machine.run
```

CP/M starts from the floppy and shows `A>`. Type `DIR` for the list of files, `STAT` for the free space, and `MBASIC` for BASIC; `SYSTEM`
leaves it. The picture has 40 columns on the ][, the ][+ and the J-Plus, and 80 columns on a //e or with a Videoterm in slot 3.

Before you change the floppy, go to `A>`. After the change press Ctrl+C, or CP/M does not write on the new one.

## Apple II SCSI Card: hard disks

Value `scsi`, for slot 7. It needs its ROM, `341-0437-A.bin` (16,384 bytes, MD5 `d260e5ea815f73c8b15155fa2ffb97c3`), in the ROM
folder. The card adds seven hard disks to the list of drives, numbers 0 to 6.

```
machine.create appleiie-enhanced --args "--slot7=scsi"
machine.mount scsi "MyDisk.hdv"
machine.run
```

Another disk goes in with `--unit 1` behind its name.

A hard disk file holds the blocks of a ProDOS disk one after the other, 32 MB at most. Its name ends in `.hdv`, `.po`, `.img` or
`.hda`. What a program saves goes into the file. A `.2mg` file does not work: it has something in front of the first block.

With a disk in drive 0 the Apple IIe starts from it before it looks at the floppy drives. The Apple ][+ looks for floppy drives only: type
`PR#7` there.
