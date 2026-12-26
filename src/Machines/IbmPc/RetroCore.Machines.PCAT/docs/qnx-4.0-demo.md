# QNX 4.0 demo floppy

[Back to the index](README.md)

QNX is a small real-time Unix-like system from QNX Software Systems. Their 1.44 MB demo floppy
(kernel "Version: 424.G Aug 25 1997") starts QNX 4 with the Photon desktop, a small web server
and a web browser, all from one floppy. It needs a 386 or later.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (needs a 386) | |
| 386 | green: Photon desktop and the demo browser at 640x480 in 16 colours; a serial mouse moves the pointer and clicks a link | `PcAtOtherOsBootTests.Qnx4Demo_On386_ShowsTheDemoBrowser`, `PcAtOtherOsBootTests.Qnx4Demo_SerialMouse_MovesThePointerAndClicksALink` |
| 486 plain | red: the Bochs BIOS does not start (see the index) | `PcAtOtherOsBootTests.Qnx4Demo_On486_ShowsTheDemoBrowser` |
| 486 CS4031 | green: Photon desktop and the demo browser; the board has a serial mouse on COM1 by default, so QNX skips its "Unable to detect a mouse" screen and the test passes that step over (passed 2026-11-18) | `PcAtOtherOsBootTests.Qnx4Demo_OnAmi486Board_ShowsTheDemoBrowser` |

Run for these pictures on 2026-11-18: `Qnx4Demo_On386_ShowsTheDemoBrowser`,
`Qnx4Demo_SerialMouse_MovesThePointerAndClicksALink` and `Qnx4Demo_OnAmi486Board_ShowsTheDemoBrowser`.
The CS4031 one failed (see Known problems); its picture 07 is from its last green run, 2026-11-09.

## Media

Commercial software, given away as a demo. The RetroCore online media list offers it: Internet
Archive item `qnx-v4.0-demo-disc` (a raw 1.44 MB floppy image).

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `qnx-4.0-demo.img` | `Media/Disks/` | 1 474 560 | `c4daa0559b83eb2a0281ac512e659d6a1b23cbf3945e972da3735c2cf0f53570` |

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat386` | none | 1.44 MB | A: then C: (this BIOS has no setting for it) | `--ext-ram=15232` (the demo needs about 8 MB), `--tty0=mouse` for the mouse |
| `pcat486-cs4031` | Not Installed | 1.44 MB | C:, A: (the BIOS's default); with no hard disk the BIOS starts from A: | - |

The plain 486 (`pcat486`) starts no OS today (see the index); its BIOS has no setup program.

## Setups

| Setup | Board | What differs |
|---|---|---|
| QNX 4.0 demo | `pcat386` | the demo floppy; 16 MB (`--ext-ram=15232`, the demo needs about 8 MB) and a serial mouse on COM1 (`--tty0=mouse`) |
| QNX 4.0 demo | `pcat486-cs4031` | the demo floppy; the board's own 16 MB and its standard cards; BIOS settings saved for it |

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

QNX needs at least 8000 KB above 1 MB; the tests give 15 232 KB. With the serial mouse on COM1:

```
retrocore-cli --machine pcat386 --machine-args "--ext-ram=15232 --tty0=mouse"
machine.mount floppy qnx-4.0-demo.img
```

The keys the test presses:

1. Space at the welcome screen.
2. F1 at "Please select a keyboard" (US). The rest of the floppy loads (about 1.2 billion
   instructions, the "Progress Indicator").
3. Space past the mouse screen (it comes only when no mouse answers), space past "continue without a modem".
4. Photon starts: Enter on "I Accept" in the Legal Notice.
5. F2 to finish the Photon display set-up. The demo's browser opens.

Without `--tty0=mouse` QNX says "Unable to detect a mouse", which is true, and the demo is
driven by keys only.

## The hard disk

The demo floppy does not install. There is no QNX hard disk here.

## Drivers

The serial mouse (`--tty0=mouse`, a Microsoft serial mouse on COM1) is found by the demo's
hardware detection.

Graphics: the floppy has one Photon graphics driver, `Pg.vga4flat`, so the demo runs at
640x480 in 16 colours on every card, and no higher resolution is possible with this floppy.
Looked at 2026-11-22:
- QNX's prefix table in the machine's memory at the browser page (from
  `PcAtOtherOsBootTests.Diagnose_Qnx4Demo_SavesItsMemoryAtTheBrowser`) maps both
  `/xip/Pg.vga4` and `/xip/Pg.flat` to `/xip/Pg.vga4flat`. No other `Pg.` driver name is in
  that memory.
- With the Cirrus Logic CL-GD5428 card and its VESA BIOS in slot 5 (`--isa5=gd5428`),
  Photon's display set-up offers the driver families "vga4" and "all". "all" lists only
  640x480, 4-bit 16 colour, driver vga4 (pictures 10 and 11;
  `PcAtQnx4CirrusTests.Explore_Qnx4Demo_WithTheCirrusCard_DisplaySetup`).

A higher resolution needs a full QNX 4 with Photon's SVGA or VESA driver.

Network: none on the demo. A search of the floppy's bytes (2026-11-18) found no QNX network
driver name (Net.ether...) at all; a full QNX 4 is needed for an NE2000 test (TODO.md, item 5).
Not verified whether the demo keeps compressed files that a byte search cannot see.

## Known problems

- No shell has been found on the demo yet (BUGS.md, "PC/AT 386, QNX 4.0 demo floppy").
- The plain 486 does not start (BUGS.md, "PC/AT 486 with the Bochs BIOS does not boot").

## Pictures

![Welcome screen](images/qnx-4.0-demo/01-welcome.png)
![Keyboard choice](images/qnx-4.0-demo/02-keyboard.png)
![Photon's Legal Notice](images/qnx-4.0-demo/03-legal-notice.png)
![Photon display set-up](images/qnx-4.0-demo/04-display-setup.png)
![The demo browser on the 386](images/qnx-4.0-demo/05-demo-browser.png)
![The demo browser on the CS4031 486 board](images/qnx-4.0-demo/07-demo-browser-ami486.png)
![The mouse pointer on a link](images/qnx-4.0-demo/08-mouse-on-a-link.png)
![After the click](images/qnx-4.0-demo/09-mouse-after-the-click.png)
![The Driver Family list with the Cirrus card](images/qnx-4.0-demo/10-cirrus-driver-family-list.png)
![Every mode the floppy offers with the Cirrus card: 640x480 in 16 colours](images/qnx-4.0-demo/11-cirrus-all-modes.png)

Picture 06 is the plain 486, which does not start today.
