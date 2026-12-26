# Windows 3.11

[Back to the index](README.md)

Microsoft Windows 3.11 (1993), a graphical desktop that runs on top of DOS. It starts in standard mode (286 protected mode, `win /s`) or 386
enhanced mode (`win`). Here it is installed on MS-DOS 6.22.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | not tried | |
| 386 | Setup's standard-mode fault is fixed (a CPU fault in LAR); not tried further | `PcAtOtherOsBootTests.Diagnose_Win311_StandardModeFault_On386` |
| 486 plain | not tried (the board does not start today, see the index) | |
| 486 CS4031 | green: the installed disk reaches Program Manager in 386 enhanced mode; the Sound Blaster driver installs and the start sound plays; the LaserJet II and Epson FX-80 drivers install and print to the printer port; with the Cirrus Logic CL-GD5428 card, Cirrus's own driver installs and Windows runs at 800 x 600 and 1024 x 768 with 256 colours | `PcAtInstalledDesktopBootTests.Windows311_InstalledDisk_OnAmi486Board_EnhancedModeReachesProgramManager`, `PcAtWin311SoundBlasterTests.Windows311_InstallsTheSoundBlasterDriver_AndPlaysTheStartSound`, `PcAtWin311PrintCaptureTests.Windows311_InstallsPrinters_AndPrints_ToTheRawFile`, `PcAtWin311CirrusTests.Windows311_InstallsTheCirrusDriver_AndRunsIn256Colours` |

Run for these pictures on 2026-11-18: the four CS4031 tests above.

## Media

Commercial software: product "Microsoft Windows 3.11", retail, full version, six 1.44 MB disks.
Match your copies against these (each 1 474 560 bytes, in `Media/Disks/`):

| File | SHA-256 |
|---|---|
| `windows-3.11-disk1.img` | `bfe61ee42e61add2442bffa20b39996557835f54057b9efef19b05f92173a778` |
| `windows-3.11-disk2.img` | `56a2afc50ab3fc49825764af01c81bdd8d11411012e8553e18dc48f61c3590ff` |
| `windows-3.11-disk3.img` | `3ea9110e04337da2873f53e472243873b28256b34ec70dc217eb73975361b6f0` |
| `windows-3.11-disk4.img` | `13538166b2bfb988a76bb72657fcedf444a1ea5b22cc6444fa1130a01f8d2bba` |
| `windows-3.11-disk5.img` | `9d702c60162014bd50dd4875577f4783156b9949cbd072df58e93361028c8df7` |
| `windows-3.11-disk6.img` | `d6b9736df3962c2e0a052e207cf7074055a194effdafd7c0d71f998de3862477` |

MS-DOS 6.22 comes first: see [ms-dos-6.22.md](ms-dos-6.22.md).

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 36: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `msdos-6.22-windows-3.11-ami486.img` | 1.44 MB | C:, A: (the BIOS's default) | - |

The 386 board is not set out here: Windows 3.11 was not run on it past its Setup fault.

## Setups

| Setup | Board | What differs |
|---|---|---|
| Windows 3.11 | `pcat486-cs4031` | the installed disk `msdos-6.22-windows-3.11-ami486.img` (type 36, 68 MB); standard cards (VGA) |
| Windows 3.11 - Cirrus GD5428 | `pcat486-cs4031` | the same disk with the Cirrus GD5428 (1 MB) in slot 5 in place of the VGA card; install the Cirrus driver in Windows Setup |
| Windows 3.11 - Sound Blaster 2.0 | `pcat486-cs4031` | the same disk with a Sound Blaster 2.0 (220h, IRQ 7, DMA 1) in slot 3 in place of the printer port; Windows disk 4 (its driver) in A: |
| Windows for Workgroups 3.11 - starts the installer | `pcat486-cs4031` | the MS-DOS 6.22 disk (`msdos-6.22-ami486.img`) with WfW disk 1 in A: (type `A:SETUP`); the NE2000 in slot 2. WfW has no page of its own: it is under Network below |

The three Windows 3.11 setups share one disk: a driver installed in one is there in the others.

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

The installed disk is `msdos-6.22-windows-3.11-ami486.img` in `Media/HardDisks/` (71 303 168
bytes; SHA-256 `f319494dcaa1142756569aad50abda21a26fe8ebe79f5d41635ea84b4286a12b`).

```
retrocore-cli --machine pcat486-cs4031
machine.mount hdd <a copy of msdos-6.22-windows-3.11-ami486.img>
```

Set the drives in the BIOS setup (see the index). At `C:\>` type `win`. The CS4031 board has a
serial mouse on COM1 by default, which Windows uses.

## The hard disk

Installed by hand on 2026-11-09 and 2026-11-10 in a live session, on a copy of the MS-DOS 6.22
disk, from the six floppies; the steps were not written down. One step stopped on the way:
Setup's graphics part ran in standard mode and stopped with "Standard Mode: Fault outside of
MS-DOS Extender"; a CPU fault in LAR was fixed and Setup then finished. The disk Setup left at
that point is kept as `win311-stage2.img` (SHA-256
`e2d8021c73747b164ee56ddf5404cff962eb2192b0e44f5ef76ec2f9ce1b9ef8`) for the diagnostic tests. A
full install test is in TODO.md.

## Drivers

**Sound Blaster 2.0** (test `Windows311_InstallsTheSoundBlasterDriver_AndPlaysTheStartSound`).
The card goes in slot 3 in place of the printer port: `--isa3=sb20` (220h, IRQ 7, DMA 1). The
card's DSP program file (`sbv202.bin`) is needed; see the `RetroCore.Chips.Creative` README.

1. Disk 4 in A:. At `C:\>` type `win`.
2. File, Run, `control`. Settings, Drivers, Add.
3. In the list, "Creative Labs Sound Blaster 1.5". Enter; Windows reads disk 4, then asks for
   disk 5.
4. The driver's own set-up box: click port 220 and interrupt 7 (its buttons cannot be reached
   with Tab, so the test clicks them with the mouse). OK.
5. Restart Now. The start sound (CHIMES.WAV) plays through the card.

The test saves what the card played as `Recordings/win311-sb20-chimes.wav` in the PC/AT machine
folder.

**Printers** (test `Windows311_InstallsPrinters_AndPrints_ToTheRawFile`). Disk 6 in A:. Control
Panel, Printers, Add: "Epson FX-80" and "HP LaserJet Series II", both on LPT1, installed from
disk 6. The test prints from Write and Paintbrush on each; the printer port's raw-file output
keeps every byte. The default printer port card (slot 3) is used.

**Cirrus Logic CL-GD5428 video card** (test `PcAtWin311CirrusTests.Windows311_InstallsTheCirrusDriver_AndRunsIn256Colours`).
Windows 3.11 has no driver for this card in the box; Cirrus Logic's own "CL-GD5426/GD5428
Display Drivers, Version 1.43" is used. It is the file `CL_5426.zip` (1 013 422 bytes of
files, 62 entries; SHA-256 of the zip
`0b7eba4b3f0c18f1bb0dba85d72dea07f89bd780ec4115978f7f1f3d2317c5ea`), from the dosdays.co.uk
CL-GD5428 page; it is kept in the PC/AT machine folder under
`Drivers/Cirrus-CL-GD5426-5428-Win31-v1.43/`. The zip holds the files of the driver floppy as
they are on the floppy: most of them compressed (the names end in `_`). Do not expand them on
your own computer: Windows Setup expands them while it installs, as it does from the floppy.

The card goes in slot 5 in place of the VGA card: `--isa5=gd5428` (in the desktop app, pick
"Cirrus Logic CL-GD5428" for slot 5, display memory 1 MB, in the machine's settings). It needs the Cirrus video BIOS
`SVGA141.ROM` in the PC/AT ROM folder (see the machine README).

1. **Put the driver files on the hard disk.** Unzip `CL_5426.zip` on your computer into a
   folder of its own (keep its `SYSTEM`, `SETRES` and `512K` folders). Stop the PC/AT first:
   the `disk.*` commands refuse a disk image a running machine has mounted. Work on a copy of
   your Windows disk if you want to keep the one you have. Then copy the files onto the disk
   image into `C:\CIRRUS` with `disk.put`, typed in the desktop app's console (the same
   commands work in `retrocore-cli`). One file is one line; the lines for every file are
   below - save them as a text file, change the two paths in the `VAR` lines to yours, and
   run it with `script.run <that file>`. The test puts exactly these files there.

   ```
   VAR DISK=C:\Users\you\Documents\RetroCore\Machines\PCAT\Media\HardDisks\my-windows-3.11.img
   VAR SRC=C:\Users\you\Downloads\CL_5426
   disk.put "%DISK%" "%SRC%\OEMSETUP.INF" \CIRRUS\OEMSETUP.INF
   disk.put "%DISK%" "%SRC%\INSTALL.EXE" \CIRRUS\INSTALL.EXE
   disk.put "%DISK%" "%SRC%\INSTALL.INF" \CIRRUS\INSTALL.INF
   disk.put "%DISK%" "%SRC%\METER.DLL" \CIRRUS\METER.DLL
   disk.put "%DISK%" "%SRC%\DISK.ID" \CIRRUS\DISK.ID
   disk.put "%DISK%" "%SRC%\README.TXT" \CIRRUS\README.TXT
   disk.put "%DISK%" "%SRC%\AVGA.3G_" \CIRRUS\AVGA.3G_
   disk.put "%DISK%" "%SRC%\PM.EX_" \CIRRUS\PM.EX_
   disk.put "%DISK%" "%SRC%\PMSAVER.HL_" \CIRRUS\PMSAVER.HL_
   disk.put "%DISK%" "%SRC%\PMSAVER.SC_" \CIRRUS\PMSAVER.SC_
   disk.put "%DISK%" "%SRC%\SETRES.IN_" \CIRRUS\SETRES.IN_
   disk.put "%DISK%" "%SRC%\VDD542X.38_" \CIRRUS\VDD542X.38_
   disk.put "%DISK%" "%SRC%\VGACOLOR.2GR" \CIRRUS\VGACOLOR.2GR
   disk.put "%DISK%" "%SRC%\VGALOGO.LG_" \CIRRUS\VGALOGO.LG_
   disk.put "%DISK%" "%SRC%\VGALOGO.RL_" \CIRRUS\VGALOGO.RL_
   disk.put "%DISK%" "%SRC%\WIN.CN_" \CIRRUS\WIN.CN_
   disk.put "%DISK%" "%SRC%\512K\256_1280.DRV" \CIRRUS\512K\256_1280.DRV
   disk.put "%DISK%" "%SRC%\512K\README" \CIRRUS\512K\README
   disk.put "%DISK%" "%SRC%\SETRES\SETRES.EX_" \CIRRUS\SETRES\SETRES.EX_
   disk.put "%DISK%" "%SRC%\SETRES\SETRES.HL_" \CIRRUS\SETRES\SETRES.HL_
   disk.put "%DISK%" "%SRC%\SYSTEM\16M_640.DR_" \CIRRUS\SYSTEM\16M_640.DR_
   disk.put "%DISK%" "%SRC%\SYSTEM\16_1280.DR_" \CIRRUS\SYSTEM\16_1280.DR_
   disk.put "%DISK%" "%SRC%\SYSTEM\256_1280.DRV" \CIRRUS\SYSTEM\256_1280.DRV
   disk.put "%DISK%" "%SRC%\SYSTEM\64K_1024.DR_" \CIRRUS\SYSTEM\64K_1024.DR_
   disk.put "%DISK%" "%SRC%\SYSTEM\8514FIX.FO_" \CIRRUS\SYSTEM\8514FIX.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\8514OEM.FO_" \CIRRUS\SYSTEM\8514OEM.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\8514SYS.FO_" \CIRRUS\SYSTEM\8514SYS.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\AVGA.3G_" \CIRRUS\SYSTEM\AVGA.3G_
   disk.put "%DISK%" "%SRC%\SYSTEM\CGA40850.FO_" \CIRRUS\SYSTEM\CGA40850.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\CGA40WOA.FO_" \CIRRUS\SYSTEM\CGA40WOA.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\CGA80850.FO_" \CIRRUS\SYSTEM\CGA80850.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\CGA80WOA.FO_" \CIRRUS\SYSTEM\CGA80WOA.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\COURE.FO_" \CIRRUS\SYSTEM\COURE.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\COURF.FO_" \CIRRUS\SYSTEM\COURF.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\EGA40850.FO_" \CIRRUS\SYSTEM\EGA40850.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\EGA40WOA.FO_" \CIRRUS\SYSTEM\EGA40WOA.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\EGA80850.FO_" \CIRRUS\SYSTEM\EGA80850.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\EGA80WOA.FO_" \CIRRUS\SYSTEM\EGA80WOA.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\MODERN.FO_" \CIRRUS\SYSTEM\MODERN.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\OEM542X.INF" \CIRRUS\SYSTEM\OEM542X.INF
   disk.put "%DISK%" "%SRC%\SYSTEM\ROMAN.FO_" \CIRRUS\SYSTEM\ROMAN.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\SCRIPT.FO_" \CIRRUS\SYSTEM\SCRIPT.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\SERIFE.FO_" \CIRRUS\SYSTEM\SERIFE.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\SERIFF.FO_" \CIRRUS\SYSTEM\SERIFF.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\SMALLE.FO_" \CIRRUS\SYSTEM\SMALLE.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\SMALLF.FO_" \CIRRUS\SYSTEM\SMALLF.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\SSERIFE.FO_" \CIRRUS\SYSTEM\SSERIFE.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\SSERIFF.FO_" \CIRRUS\SYSTEM\SSERIFF.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\SYMBOLE.FO_" \CIRRUS\SYSTEM\SYMBOLE.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\SYMBOLF.FO_" \CIRRUS\SYSTEM\SYMBOLF.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\VDD542X.38_" \CIRRUS\SYSTEM\VDD542X.38_
   disk.put "%DISK%" "%SRC%\SYSTEM\VGA850.FO_" \CIRRUS\SYSTEM\VGA850.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\VGA860.FO_" \CIRRUS\SYSTEM\VGA860.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\VGA861.FO_" \CIRRUS\SYSTEM\VGA861.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\VGA863.FO_" \CIRRUS\SYSTEM\VGA863.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\VGA865.FO_" \CIRRUS\SYSTEM\VGA865.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\VGAFIX.FO_" \CIRRUS\SYSTEM\VGAFIX.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\VGAOEM.FO_" \CIRRUS\SYSTEM\VGAOEM.FO_
   disk.put "%DISK%" "%SRC%\SYSTEM\VGASYS.FO_" \CIRRUS\SYSTEM\VGASYS.FO_
   disk.dir "%DISK%" \CIRRUS
   ```

2. **Start the PC/AT** with the disk mounted, and at `C:\>` type `cd \windows` and `setup`.
   Windows Setup runs in DOS and shows the system settings. Move up to **Display** with the
   arrow keys (seven rows up from "Complete Changes") and press Enter.
3. In the list of displays go down to the last row, **Other (Requires disk provided by a
   hardware manufacturer)**, and press Enter.
4. Setup asks for the driver disk and shows `A:\`. Delete that, type `C:\CIRRUS\` and press
   Enter.
5. Setup lists the driver's modes from its `OEMSETUP.INF`. Pick **GD5426/28 v1.43,
   800x600x256** (or **1024x768x256 Smlfnt**) and press Enter.
6. Back in the settings, Display now names the Cirrus driver. Go down to **Complete Changes**
   and press Enter. Setup copies and expands the files; for the first file it asks for the
   "Cirrus Logic GD542x Windows 3.1 Driver Diskette" again: type `C:\CIRRUS\` once more. Setup
   ends at `C:\WINDOWS>`.
7. Type `win`. Windows starts in the new mode.

What Setup has written can be checked in DOS: `find "videomode" system.ini` shows
`videomode=92` for 800 x 600 and `videomode=96` for 1024 x 768 (the Cirrus BIOS modes 5Ch and
60h), and the driver file is `C:\WINDOWS\SYSTEM\256_1280.DRV`. The Cirrus BIOS sets 1024 x 768
interlaced on this card (CR1A bit 0 set, measured in the test run). The mouse pointer is drawn
by the card itself (its hardware cursor).

**Network**: plain Windows 3.11 has no network in the box. Windows for Workgroups 3.11 has, and
it pings over the NE2000 (test
`PcAtNe2000WfwTests.Wfw311_SetupAndTcpIp32_Ne2000_PingsTheTestGateway_OnAmi486Board`, about
16 minutes, measured 2026-11-19 on the CS4031 board):

- Media: the eight WfW 3.11 retail disks as `Media/Disks/wfw-3.11-disk1.img` .. `disk8.img`
  (Internet Archive item `microsoft-windows-workgroups-311-retail`; checksums in
  `wfw-3.11-SOURCE.txt` beside them) and Microsoft TCP/IP-32 3.11b in
  `Media/Network/ms-tcpip32-3.11b/` (Internet Archive item `MS_TCPIP32`, its `SOURCE.txt`). The
  test copies them into `C:\WFW` and `C:\TCPIP` on a copy of the MS-DOS 6.22 disk.
- Setup (`C:\WFW\SETUP`, Express Setup) finds the NE2000 at 300h by itself. Its interrupt list
  holds 2-5: pick 2 (the card's IRQ 2 is IRQ 9 on the AT) and answer No when it warns that IRQ 2
  may be in use. After its restart DOS runs `net start`.
- TCP/IP-32: in Windows, File, Run `winsetup /z` (Network Setup), Drivers, Add Protocol,
  "Unlisted or Updated Protocol", path `C:\TCPIP`. In its box: IP address 10.0.2.15; the mask
  fills itself in (255.0.0.0), and no gateway is needed for 10.0.2.2 inside that network. Network
  Setup restarts the machine.
- TCP/IP-32 is a Windows driver: `ping` at the DOS prompt before Windows says "Unable to contact
  IP driver". In an MS-DOS Prompt under Windows, `ping 10.0.2.2` gets four replies.

With the network running, Windows clears an 80x25 text page in the video memory above the
640x480 picture. Until 2026-11-19 our VGA put those bytes at half their address, on the picture,
as a band of red and green stripes on rows 256 to 408; the VGA now keeps the address as the real
card does, and the desktop is clean.

## Known problems

None known.

## Pictures

![The DOS prompt before Windows](images/windows-3.11/01-dos-prompt.png)
![Program Manager in 386 enhanced mode](images/windows-3.11/02-program-manager-ami486.png)
![WfW Network Setup with TCP/IP-32 added on the NE2000](images/windows-3.11/03-wfw-tcpip32-added.png)
![The TCP/IP-32 settings](images/windows-3.11/04-wfw-tcpip32-settings.png)
![ping 10.0.2.2 in an MS-DOS Prompt under WfW](images/windows-3.11/05-wfw-ne2000-ping.png)

Installing the Sound Blaster driver (all pictures of the run are in
`images/windows-3.11/sound-blaster/`):

![Control Panel, Drivers](images/windows-3.11/sound-blaster/04-drivers.png)
![Add](images/windows-3.11/sound-blaster/05-add.png)
![Install Driver](images/windows-3.11/sound-blaster/07-install-driver.png)
![Port 220](images/windows-3.11/sound-blaster/10-port-220.png)
![Interrupt 7](images/windows-3.11/sound-blaster/11-irq-7.png)
![Restart Now?](images/windows-3.11/sound-blaster/12-restart-question.png)
![After the restart, with the start sound](images/windows-3.11/sound-blaster/13-restarted.png)

Installing the Cirrus Logic driver at 800 x 600 with 256 colours (all pictures of the run are
in `images/windows-3.11/cirrus/`):

![Windows Setup in DOS: the system settings](images/windows-3.11/cirrus/01-setup.png)
![Display: Other, a disk from the maker](images/windows-3.11/cirrus/02-display-other.png)
![The path of the driver files](images/windows-3.11/cirrus/03-path.png)
![The driver's 800x600x256 mode](images/windows-3.11/cirrus/04-driver-mode.png)
![The settings with the Cirrus driver](images/windows-3.11/cirrus/05-system-information.png)
![Setup asks for the driver disk again](images/windows-3.11/cirrus/06-insert-driver-disk.png)
![What Setup wrote into SYSTEM.INI](images/windows-3.11/cirrus/07-system-ini.png)
![Program Manager at 800 x 600, 256 colours](images/windows-3.11/cirrus/08-program-manager.png)
![Program Manager at 1024 x 768, 256 colours](images/windows-3.11/cirrus/20-program-manager-1024x768.png)

Installing the printers and printing (the test saves a picture at every step; all are in
`images/windows-3.11/printer/`):

![Control Panel, Printers](images/windows-3.11/printer/05-printers.png)
![Add a printer](images/windows-3.11/printer/06-add.png)
![Epson FX-80 chosen](images/windows-3.11/printer/07-epson-selected.png)
![Epson FX-80 installed](images/windows-3.11/printer/08-epson-installed.png)
![HP LaserJet Series II installed](images/windows-3.11/printer/10-laserjet-installed.png)
![The test document in Write](images/windows-3.11/printer/24-write-page3.png)
![Print dialog for the LaserJet](images/windows-3.11/printer/25-laserjet2-write-print-dialog.png)
![Paintbrush printing to the LaserJet](images/windows-3.11/printer/30-laserjet2-paintbrush-print-dialog.png)
