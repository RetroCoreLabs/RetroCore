# OS/2 Warp 3

[Back to the index](README.md)

IBM's OS/2 Warp 3 (1994), a 32-bit system for the 386 and later with the Workplace Shell
desktop. It also runs DOS and Windows 3.x programs. This is the "Blue Spine" CD edition, release
8.200, English.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (needs a 386) | |
| 386 | not tried | |
| 486 plain | not tried (the board does not start today, see the index) | |
| 486 CS4031 | green: installed from its CD by hand; the installed disk starts to the Workplace Shell desktop; Ctrl+Alt+Del restarts it; the CD drivers talk to the CD drive; Selective Install adds multimedia with the Sound Blaster driver and after the restart a sound comes out of the card (passed 2026-11-18) | `PcAtInstalledDesktopBootTests.Os2Warp3_InstalledDisk_OnAmi486Board_BootsToTheDesktop`, `PcAtOs2ShutdownDiagnosticTests.Os2Warp3_Desktop_CtrlAltDelRestartsTheMachine`, `PcAtOtherOsBootTests.Os2Warp3_Cd_OnAmi486Board_TheCdDriversTalkToTheDrive`, `PcAtOs2SoundBlasterTests.Os2Warp3_SelectiveInstallAddsTheSoundBlaster_AndPlaysASystemSound` |
| 486 CS4031, Cirrus GD5428 | green: Selective Install finds the Cirrus chip, installs its display driver from the CD, and after the restart the desktop runs in the card's 640 x 480 256-colour mode; picked in the System settings, 800 x 600 and 1024 x 768 in 256 colours after a restart each (passed 2026-11-19); 640 x 480 and 800 x 600 in 65536 colours (passed 2026-11-20, 20 minutes) | `PcAtOs2CirrusTests.Os2Warp3_SelectiveInstallAddsTheCirrusDriver_AndRunsInACirrusMode` |
| 486 CS4031, Cirrus GD5428 with 2 MB | red: with BIOS 1.21, the only BIOS that finds the second megabyte, OS/2 installs the Cirrus driver but runs the desktop as a plain VGA (640 x 480 in 16 colours) after the restart, on a 1 MB card as well; with BIOS 1.41 it sees 1 MB and offers nothing over it. So 1024 x 768 in 65536 colours cannot be reached (BUGS.md, row "OS/2 Warp 3 drops to VGA with BIOS 1.21") | `PcAtOs2CirrusTests.Os2Warp3_TwoMegabyteCard_RunsInTheModesOverOneMegabyte` |
| 486 CS4031, Cirrus GD5428 with 2 MB, IBM driver v0.41 | green: with BIOS 1.21 and IBM's later Cirrus driver (v0.41, 1996) the desktop runs on the Cirrus driver at 640 x 480 in 256 colours, then at 1024 x 768 in 65536 colours picked in the System settings (passed 2026-11-20, 13 minutes) | `PcAtOs2CirrusTests.Os2Warp3_TwoMegabyteCard_IbmDriver041_RunsIn1024x768x65536` |

Run for these pictures on 2026-11-18: `Os2Warp3_InstalledDisk_OnAmi486Board_BootsToTheDesktop`
and `Os2Warp3_SelectiveInstallAddsTheSoundBlaster_AndPlaysASystemSound` (about 19 minutes), both
passed.

## Media

Commercial software: product "OS/2 Warp 3", Blue Spine, release 8.200, English, CD edition. It
needs no product key. The floppy edition of the same release was not used: its disks 2 to 15
are 1.84 MB XDF disks, a format the floppy model cannot present. In `Media/`:

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `os2-warp3-blue-8200-en.iso` | `CD/` | 427 890 688 | `1f68ee6d93a639ec46d59a102d5c6ab77e17f8466140457444e4df75a5310bcc` |
| `os2-warp3-cd-boot-disk0.img` | `Disks/` | 1 474 560 | `36bba955b8c5028d139497c80244a09578fc7f7fdd9b34b694b1a3279e0f3301` |
| `os2-warp3-cd-boot-disk1.img` | `Disks/` | 1 474 560 | `4df6b875612be0368aec1d7b1c92e961acd8aaa45e5183ef3a0d518935304529` |

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 32: 1024 cylinders, 15 heads, 17 sectors (127.5 MB), for `os2-warp3.img` | 1.44 MB | C:, A: (the BIOS's default) | `--cdrom=true` to install from the CD |

## Setups

| Setup | Board | What differs |
|---|---|---|
| OS/2 Warp 3 | `pcat486-cs4031` | the installed disk `os2-warp3.img` (type 32, 127.5 MB) and the Warp 3 CD; standard cards (VGA) |
| OS/2 Warp 3 - Cirrus 1 MB (BIOS 1.41) | `pcat486-cs4031` | the same disk and CD; the Cirrus GD5428 (1 MB) in slot 5 in place of the VGA card and no network card; Selective Install adds the driver from the CD |
| OS/2 Warp 3 - Cirrus 2 MB (BIOS 1.21) | `pcat486-cs4031` | as above with 2 MB on the card and the Cirrus BIOS 1.21 ROM file; the driver from the CD drops to VGA (the red row in Status) |
| OS/2 Warp 3 - Cirrus 2 MB (BIOS 1.21, IBM driver 0.41) | `pcat486-cs4031` | the same card as above, no CD; install IBM's driver 0.41 (folder `CL_54xx_041` in the PC/AT `Downloads` folder) for 1024 x 768 in 65 536 colours |
| OS/2 Warp 3 - Sound Blaster 2.0 | `pcat486-cs4031` | the same disk and CD; a Sound Blaster 2.0 (IRQ 5) in slot 3 in place of the printer port, no network card; Selective Install adds multimedia from the CD |
| OS/2 Warp 3 - starts the installer | `pcat486-cs4031` | boot disk 0 in A: (disk 1 when asked) and the Warp 3 CD; no hard disk: add a blank one of type 32 first |
| OS/2 Warp Connect - starts the installer | `pcat486-cs4031` | the Warp Connect CD only (`os2-warp-connect-3.iso`); its boot disks are in the PC/AT `Downloads` folder; add a blank hard disk first. Warp Connect has no page of its own: what was tried with it is under Network below |

The six Warp 3 setups that hold a hard disk share the one disk `os2-warp3.img`: a driver installed in one is there in the others.

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

The installed disk is `os2-warp3.img` in `Media/HardDisks/` (133 693 440 bytes; SHA-256
`c90c6f8fe2cb43ff9abb23d3fd66cc38c6b2e559798e2ec0eb87686a528609de`).

```
retrocore-cli --machine pcat486-cs4031
machine.mount hdd <a copy of os2-warp3.img>
```

Set the drives in the BIOS setup (see the index). The board has 16 MB and a serial mouse on
COM1 by default.

## The hard disk

Installed by hand on 2026-11-10 and 2026-11-11 in a visible window, on the CS4031 board with
16 MB and `--cdrom=true`: boot disk 0 in A:, then disk 1 when asked ("Insert the OS/2 Diskette
1"), the CD in the drive. The installer started, showed its welcome screen (Enter goes on, test
`PcAtOtherOsBootTests.Os2Warp3_Cd_OnAmi486Board_EnterOnTheWelcomeScreenStartsTheInstall`), set
up the partition and copied the system. The individual answers were not written down. A full
install test is in TODO.md.

Two faults in the emulator stopped the install on the way and were fixed on 2026-11-10: a far
CALL through a call gate to a segment marked not present raised the wrong fault (OS/2 showed
"SYS0318 ... message 3175"), and the keyboard controller left the keyboard switched off after
OS/2's "keyboard off" command, so no key reached the install screens.

## Drivers

**CD-ROM**: the disk the install left says "CD-ROM Device Support: None"; its CONFIG.SYS loads
CDFS.IFS and OS2CDROM.DMD but not the ATAPI filter IBMIDECD.FLT, which is on the disk. Add the
line `BASEDEV=IBMIDECD.FLT` after `BASEDEV=IBM1S506.ADD` in CONFIG.SYS to see the CD drive (the
Sound Blaster test adds exactly that line).

**Sound Blaster 2.0**. Cards: `--isa2=empty --isa3=sb20,irq=5 --cdrom=true` (no NE2000, the
Sound Blaster in slot 3 at 220h, IRQ 5). The test, on a copy of the installed disk with the
`IBMIDECD.FLT` line added:

1. Selective Install (System Setup folder; the test starts `C:\OS2\INSTALL\INSTALL.EXE` from a
   STARTUP.CMD).
2. F3 closes the "Using OS/2" tutorial; a click on Selective Install's title bar, then Enter.
3. In OS/2 Setup and Installation tick "Multimedia Software Support", then Install. The source
   directory offered is the CD (`D:\OS2IMAGE`): Enter.
4. "OS/2 Setup and Installation is complete": OK. Shut down from the LaunchPad, confirm, and OK
   on "The installation process is not complete".
5. Restart (as Ctrl+Alt+Del would). The test waits for sound from the card during the start,
   and on 2026-11-18 it came. The test saves the sound as `Recordings/os2-sb20-start.wav` in
   the PC/AT machine folder. Which sound OS/2 plays, and at what rate, is not checked yet.
   Which driver the multimedia install chose for the card is not
   shown by the test (not verified).

**Cirrus Logic GD5428**. Cards: `--isa2=empty --isa5=gd5428 --cdrom=true` (the Cirrus card with
BIOS 1.41 is the screen). Before the driver OS/2 runs on the card as a plain VGA, 640 x 480 in
16 colours. The test, on a copy of the installed disk with the `IBMIDECD.FLT` line added:

1. Selective Install, F3 and a click on its title bar, as for the Sound Blaster.
2. In System Configuration, click the Primary Display icon. Display Driver Install has found the
   chip and highlights "Cirrus Logic 5426, 5428, 5430, 5434": OK. Back in System
   Configuration click OK (the keyboard stays on the icon, so Enter would open it again).

   ![OS/2 finds the Cirrus chip](images/os2-warp3/cirrus/01-display-driver-install.png)

3. OS/2 Setup and Installation: Install. Source Directory offers the CD (`D:\OS2IMAGE`): Enter.
4. Monitor Configuration/Selection Utility: keep "Install Using Defaults for Monitor Type" and
   click OK. The window does not answer at first; the test waits about 400 million
   instructions before the click.
5. "OS/2 Setup and Installation is complete": OK (in the runs of 2026-11-19 evening the first
   click left the box up, why is not known; the test clicks again while it is still up). Shut down from the LaunchPad, OK to "Are you
   sure", OK to "The installation process is not complete".
6. Restart. The desktop comes up through the Cirrus driver at 640 x 480 in 256 colours.

   ![The desktop on the Cirrus driver, 640 x 480 in 256 colours](images/os2-warp3/cirrus/02-desktop-640x480x256.png)

7. Bigger sizes: open System Setup, then System. Its Screen page lists 640 x 480, 800 x 600 and
   1024 x 768 in 256 colours, 640 x 480 and 800 x 600 in 65536 colours, and 640 x 480 in
   16 777 216 colours.

   ![The Screen page of the System settings](images/os2-warp3/cirrus/03-screen-resolutions.png)

8. Pick 800 x 600 x 256, close the notebook (Alt+F4), shut down and restart: the desktop is
   800 x 600 in 256 colours. Again with 1024 x 768 x 256 (one line down in the list): the desktop
   is 1024 x 768.

   ![800 x 600 in 256 colours](images/os2-warp3/cirrus/04-desktop-800x600x256.png)

   ![1024 x 768 in 256 colours](images/os2-warp3/cirrus/05-desktop-1024x768x256.png)

9. Again with 640 x 480 x 65536 (one more line down): pick it, close the notebook, shut down
   and restart.

   ![640 x 480 x 65536 picked on the Screen page](images/os2-warp3/cirrus/06-picked-640x480x65536.png)

   After the restart the desktop is 640 x 480 in 65536 colours (5-6-5).

   ![640 x 480 in 65536 colours](images/os2-warp3/cirrus/07-desktop-640x480x65536.png)

   On the way up OS/2's Cirrus driver starts a BitBLT colour expansion from a display-memory
   source that is not on a four-byte boundary (974DAh). Cirrus's Application Alert 5 (CL-GD543X
   Applications and Errata Book, April 1994) lists the four-byte rule as new on the CL-GD5434, so
   the CL-GD5428 reads the source from that byte, and the model does so.

10. Again with 800 x 600 x 65536 (one more line down): after the restart the desktop is 800 x 600
    in 65536 colours (5-6-5), 960 000 bytes of the 1 MB. Measured 2026-11-20; the run saves its
    pictures in the PC/AT Screenshots folder (`os2-warp3-cirrus`).

**The card with 2 MB, red.** BIOS 1.41 stays the card's default with 2 MB too; nothing switches
by itself. With `--isa5=gd5428,memory=2M` and BIOS 1.41 OS/2 sees 1 MB (that
BIOS never looks for the second megabyte). With BIOS 1.21, which finds it, OS/2 falls back to
plain VGA after the driver install, also on a 1 MB card. What was measured and what is still
open is in BUGS.md (Nuget folder), row "OS/2 Warp 3 drops to VGA with BIOS 1.21".

**The card with 2 MB and IBM's driver v0.41, green.** IBM's later driver "Cirrus Logic 5426, 5428,
5430, 5434 (IBM BBS)", version 0.41 of 1996 (`CL_54xx_041.zip` from the Hobbes OS/2 archive), works
with BIOS 1.21 where the driver on the Warp 3 CD drops to VGA. Cards:
`--isa2=empty --isa5=gd5428,memory=2M` and BIOS 1.21 (`--rom:gd5428.bios=<path of 5428.bin>`).
The test, on a copy of the installed disk:

1. The zip's files are copied into `C:\CIR041` (the package is meant for a diskette labelled
   "CIRRUS 1"; on a diskette in A: OS/2 answered "The A: device is not ready", see BUGS.md row
   "OS/2 Warp 3 cannot read a diskette in A:").
2. A STARTUP.CMD runs the README's unattended install once: `C:\CIR041\SETUP.CMD C:\CIR041 C: CID`,
   then `C:\OS2\INSTALL\DSPINSTL.EXE /pd:C:\OS2\INSTALL\CL54XBB.DSC /S:C:\CIR041 /T:C: /res:640x480x256 /u`.
3. Shut down and restart: the desktop runs on the Cirrus driver at 640 x 480 in 256 colours.

   ![IBM's v0.41 driver, 640 x 480 in 256 colours](images/os2-warp3/cirrus/20-ibm041-desktop-640x480x256.png)

4. System Setup, System, Screen page. The list has seven lines: 640 x 480, 800 x 600 and
   1024 x 768 in 256 colours, the same three in 65536 colours, and 640 x 480 in 16 777 216
   colours. There is no 1280 x 1024 line, though the README lists 1280 x 1024 x 256 for 2 MB.

   ![The Screen page with 2 MB, top](images/os2-warp3/cirrus/22-2mb-screen-resolutions.png)

   ![The Screen page with 2 MB, end](images/os2-warp3/cirrus/23-2mb-screen-resolutions-end.png)

5. Pick 1024 x 768 x 65536 (the sixth line), close the notebook, shut down and restart: the
   desktop is 1024 x 768 in 65536 colours (5-6-5), 1 572 864 bytes of the 2 MB.

   ![1024 x 768 x 65536 picked](images/os2-warp3/cirrus/24-2mb-picked-1024x768x65536.png)

   ![1024 x 768 in 65536 colours](images/os2-warp3/cirrus/25-2mb-desktop-1024x768x65536.png)

   A run that picked the seventh line by mistake (2026-11-20) restarted in 640 x 480 in
   16 777 216 colours; that mode is not checked by a test.

**Network**: OS/2 Warp 3 itself has no network card support (dial-up only). Warp Connect has it:
the explicit test `PcAtNe2000Os2Tests` installs MPTS and TCP/IP from the Warp Connect CD onto a
copy of this disk, with the NE2000 at port 300h and IRQ 9. The driver prints "NE2000 NDIS Driver
initialization successful", but TCP/IP gets no `lan0` interface and ping says "Network is
unreachable". This is open (BUGS.md in the Nuget folder, row "OS/2 Warp Connect NE2000: TCP/IP
has no lan0").

## Known problems

- After the start-up screen 8 text characters are damaged ("snow"), because the LGPL VGA BIOS
  answers an empty alternate-font table (BUGS.md, "OS/2 Warp 3 damages 8 text characters after
  its start-up screen ("snow") on the 486 CS4031 board"; test
  `PcAtOtherOsBootTests.Os2Warp3_HardDisk_OnAmi486Board_TheTextFontSurvivesTheBootScreen`, red on
  purpose). The CS4031 board loads IBM's VGA BIOS (`IBM-VGA.rom`) first when that file is in
  its ROMs folder (see the package README); the installed disk was seen reaching the desktop
  with it.
- OK in the last box of the install beeps once and the machine does not restart (BUGS.md,
  "OS/2 Warp 3 install: OK in the last box ...").

## Pictures

![The Workplace Shell desktop of the installed disk](images/os2-warp3/01-desktop-ami486.png)

Adding the Sound Blaster (the test also saves a picture every few seconds while it installs,
shuts down and restarts; all are in `images/os2-warp3/sound-blaster/`):

![Selective Install](images/os2-warp3/sound-blaster/02-selective-install.png)
![Setup and installation](images/os2-warp3/sound-blaster/04-setup-and-installation.png)
![Multimedia ticked](images/os2-warp3/sound-blaster/05-multimedia-ticked.png)
![Source directory](images/os2-warp3/sound-blaster/06-source-directory.png)
![Install complete](images/os2-warp3/sound-blaster/15-install-complete-ok.png)
![Shutdown question](images/os2-warp3/sound-blaster/16-shutdown-question.png)
![After the restart](images/os2-warp3/sound-blaster/41-restarted-800.png)
