# Windows 95

[Back to the index](README.md)

Microsoft Windows 95 (1995), the first Windows with the Start menu, a 32-bit system that still
starts from DOS. Microsoft's stated minimum is a 386DX with 4 MB of memory (not checked against
Microsoft's own documents here).

## Status

| Board | Status | Test |
|---|---|---|
| 286 | cannot run (needs a 386) | |
| 386 | not tried | |
| 486 plain | not tried (the board does not start today, see the index) | |
| 486 CS4031 | green: installed from its CD by hand; the installed disk starts to the desktop. Green: Add New Hardware finds the Sound Blaster and installs its driver from the CD, and after a restart the start sound plays through the card at 22 222 Hz | `PcAtInstalledDesktopBootTests.Windows95_InstalledDisk_OnAmi486Board_BootsToTheDesktop`, `PcAtWin95SoundBlasterTests.Windows95_AddNewHardwareInstallsTheSoundBlaster_AndPlaysTheStartSound` |
| 486 CS4031, network | green: the NE2000 and TCP/IP added in the Network control panel, and after the restart `ping` gets three replies from the test gateway | `PcAtNe2000OsTests.Windows95_InstalledDisk_Ne2000_PingsTheTestGateway_OnAmi486Board` |
| 486 CS4031, Cirrus GD5428 | green: Windows 95's own Cirrus driver installs from the CD through the Display settings and runs at 640 x 480, 800 x 600 and 1024 x 768 in 256 colours at 800 x 600 in High Color (16 bit) and at 640 x 480 in True Color (24 bit); pictures checked, the Recycle Bin's label measured the same in every size | `PcAtWin95CirrusTests.Windows95_InstallsTheCirrusDriver_AndRunsInBiggerModes` |
| 486 CS4031, Cirrus GD5428 with 2 MB | green: on the card with 2 MB (`memory=2M`) and BIOS 1.21 the driver offers sizes up to 1280 x 1024; it runs at 1024 x 768 in High Color (16 bit) and at 1280 x 1024 in 256 colours (passed 2026-11-20, 11 minutes) | `PcAtWin95CirrusTests.Windows95_TwoMegabyteCard_RunsInTheModesOverOneMegabyte` |

Run for these pictures: the desktop test on 2026-11-18, passed; the Sound Blaster test on
2026-11-19, passed (about 5 minutes, Release build). The network pictures: 
`Windows95_InstalledDisk_Ne2000_PingsTheTestGateway_OnAmi486Board`, passed 2026-11-18 (about 29 minutes).

## Media

Commercial software: product "Windows 95", an OEM CD. Which release it is (A, B, ...) was taken
from the file name only ("oem-a"), not checked on the CD. The CD is not
bootable, so a boot floppy with a DOS CD-ROM driver starts Setup. In `Media/`:

| File | Folder | Size | SHA-256 |
|---|---|---|---|
| `windows-95-oem-a-000-27722.iso` | `CD/` | 604 147 712 | `bb455467f3cd7d090a1cc4a5cff0e379846cf0a71389aefa6cb2fb44ebd07350` |
| `windows-95-oem-boot.img` | `Disks/` | 1 474 560 | `179b3a67b8efde363e6a903b1affc99f2dfac95ae7af837a69bf422eddaed617` |
| `windows-95-oem-boot-cdrom.img` | `Disks/` | 1 474 560 | `ff1d15be04fa5fafc2545f0e90f40298ebdcbd55329738edfc50e1ce2aa22697` |

`windows-95-oem-boot-cdrom.img` is the OEM boot floppy with the free UDVD2.SYS CD-ROM driver and
SHSUCDX added. Setup asks for a Product ID from a Certificate of Authenticity; the one accepted
for this OEM CD was `12396-OEM-0023405-45678` (Setup checks the digits: made-up numbers were
refused).

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat486-cs4031` | type 32: 1024 cylinders, 15 heads, 17 sectors (127.5 MB), for `windows-95-ami486.img` | 1.44 MB | C:, A: (the BIOS's default) | `--cdrom=true` to install from the CD |

## Setups

| Setup | Board | What differs |
|---|---|---|
| Windows 95 | `pcat486-cs4031` | the installed disk `windows-95-ami486.img` (type 32, 127.5 MB) and the Windows 95 CD; standard cards (VGA) |
| Windows 95 - Cirrus GD5428 1 MB | `pcat486-cs4031` | the same disk and CD; the Cirrus GD5428 (1 MB) in slot 5 in place of the VGA card, no network card |
| Windows 95 - Cirrus GD5428 2 MB | `pcat486-cs4031` | as above with 2 MB on the card |
| Windows 95 - Sound Blaster 2.0 | `pcat486-cs4031` | the same disk and CD; a Sound Blaster 2.0 in slot 3 in place of the printer port, no network card; Add New Hardware finds it |

The four setups share one disk: a driver installed in one is there in the others.

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

The installed disk is `windows-95-ami486.img` in `Media/HardDisks/` (133 693 440 bytes; SHA-256
`45fa360359d2240cf5581d43d12a58f4cac8dece9b265669e3e5ab0aeef0042f`). A read-only copy is in
`Media/Backups/` as `windows-95-ami486-desktop-2026-11-10.img`.

```
retrocore-cli --machine pcat486-cs4031
machine.mount hdd <a copy of windows-95-ami486.img>
```

Set the drives in the BIOS setup (see the index). The board has 16 MB and a serial mouse on COM1
by default.

## The hard disk

Installed by hand on 2026-11-10 in a visible window, on the CS4031 board with 16 MB and a blank
hard disk of 133 693 440 bytes, from the CD with `windows-95-oem-boot-cdrom.img` in A: and
`--cdrom=true`. Setup ran from the CD into its graphical part, took the Product ID above,
copied its files, restarted from the hard disk, ran "Setting up Hardware" and reached the
desktop with the Welcome window. The individual answers were not written down. A full install
test is in TODO.md.

## Drivers

**Cirrus Logic GD5428, green.** Cards: `--isa2=empty --isa5=gd5428 --cdrom=true` (the Cirrus card
with BIOS 1.41 is the screen). The steps, keyboard and mouse:

1. Start, Run, `control desk.cpl,,3` (the Display settings). Windows runs on the card as a
   plain VGA, 640 x 480 in 16 colours.
2. Change Display Type... (Alt+T). The Adapter Type's Change... button answers neither its
   letter nor Tab, so the test clicks it with the mouse.
3. Show all devices (Alt+A), maker "Cirrus Logic", model "Cirrus Logic" (the first in the list;
   it is the one for the 5420 to 5428; "Cirrus Logic 5429/30/34" is for later chips), OK. Windows
   copies CIRRUS.DRV and CIRRUS.VXD from the CD.
4. Close, Close, and Yes to restart. Windows comes up in the card's 640 x 480 256-colour mode.

   ![Windows 95 on the Cirrus card at 640 x 480 in 256 colours](images/windows-95/cirrus/05-cirrus-640x480x256.png)

5. The Display settings again. The Color palette list offers 16 Color, 256 Color, High Color
   (16 bit) and True Color (24 bit).

   ![The colour palettes the Cirrus driver offers](images/windows-95/cirrus/06-colour-palettes.png)

6. Desktop area: move the slider one step to 800 by 600 pixels, Enter. Windows asks about the
   monitor (No), says it will resize the desktop (OK), and asks whether to keep the setting: Yes
   (Alt+Y; the default button is No). No restart.

   ![800 x 600 in 256 colours](images/windows-95/cirrus/07-cirrus-800x600x256.png)

7. The same with the slider two steps to the right: 1024 by 768 pixels.

   ![1024 x 768 in 256 colours](images/windows-95/cirrus/08-cirrus-1024x768x256.png)

8. Color palette High Color (16 bit), Desktop area 800 by 600, OK. A new colour depth needs a
   restart: Yes. Windows comes back at 800 x 600 with 32 768 colours (the card's 5-5-5 mode).

   ![800 x 600 in High Color](images/windows-95/cirrus/09-cirrus-800x600x16bit.png)

9. Color palette True Color (24 bit), Desktop area 640 by 480, OK, and Yes to the restart.
   Windows comes back at 640 x 480 with 16.7 million colours (the card's 8-8-8 mode, three bytes a
   pixel, 921 600 bytes of the 1 MB); the Recycle Bin's label is the same as at 256 colours.

   ![640 x 480 in True Color](images/windows-95/cirrus/10-cirrus-640x480x24bit.png)

**The card with 2 MB, green.** Cards: `--isa2=empty --isa5=gd5428,memory=2M --cdrom=true
--rom:gd5428.bios=<the ROMs folder>/Cirrus-CL-GD5428-86Box-roms/5428.bin`. The card's default
BIOS, 1.41, stays the default with 2 MB too: it never looks for the second megabyte and tells
Windows the card has 1 MB. Pick BIOS 1.21 to get the 2 MB modes; it finds the second megabyte.
(OS/2 Warp 3 drops to plain VGA with BIOS 1.21, see the OS/2 page.) The driver is installed as in steps 1 to 4 above, then:

10. The Display settings: the Color palette list is the same (16 Color, 256 Color, High Color
    (16 bit), True Color (24 bit)), and the Desktop area slider now goes to 1280 by 1024 pixels.

    ![The colour palettes with 2 MB](images/windows-95/cirrus/11-2mb-colour-palettes.png)

    ![The largest desktop area with 2 MB](images/windows-95/cirrus/12-2mb-desktop-area-largest.png)

11. Desktop area 1024 by 768 first, then Color palette High Color (16 bit), OK. With a new size
    and a new colour depth together Windows first asks whether to specify a monitor (No), then
    to restart (Yes). Windows comes back at 1024 x 768 with 32 768 colours (5-5-5): 1 572 864
    bytes, only in 2 MB. The Welcome window opens after each restart and takes the keys, so
    close it first.

    ![1024 x 768 in High Color](images/windows-95/cirrus/13-2mb-1024x768x16bit.png)

12. The same with Desktop area 1280 by 1024 and 256 Color: Windows comes back at 1280 x 1024 in
    256 colours (1 310 720 bytes; interlaced on this chip, data book page 1).

    ![1280 x 1024 in 256 colours](images/windows-95/cirrus/14-2mb-1280x1024x256.png)

High Color on this driver is always 32 768 colours (5-5-5): it offers no 65 536-colour (5-6-5)
setting on either size of card. True Color stops at 640 x 480: the CL-GD5428 data book (page 1)
lists 640 x 480 as its only 16.7-million-colour mode, and the driver offers no larger one.

**Sound Blaster 2.0, green.** Cards: `--isa2=empty --isa3=sb20 --cdrom=true` (the test takes
the NE2000 out of slot 2 and puts the Sound Blaster in slot 3, 220h, IRQ 7, DMA 1). The test:

1. Start, Run, `control sysdm.cpl,Add New Hardware`.
2. The wizard: let Windows search for new hardware, past its warning.
3. Windows detects the card; Finish copies its driver (MSSBLST.DRV, MSSBLST.VXD) from the CD.
   A second "Copying Files" box comes and goes after the first, with Cancel as its default
   button, and the wizard then stays up with the hourglass for a long time: press nothing until
   it has closed.
4. The wizard closes by itself and does not ask to restart: the driver loads at once (it sends
   the card its 16-byte test block). Restart from the Start menu: Shut Down, "Restart the
   computer?", Yes.
5. After the restart the driver sends its test block again, and about a second later Windows
   plays its start sound ("The Microsoft Sound.wav", 8-bit mono at 22 050 Hz) through the card
   at time constant D3h, 22 222 Hz, the card's nearest rate. Measured 2026-11-19: 5.5 seconds of
   sound; the test saves it as `Recordings/win95-sb20-start.wav` in the PC/AT machine folder.

Before 2026-11-19 the test pressed Enter after the copy, expecting a restart question that
never comes. That Enter reached the wizard (or the second copy box's Cancel) instead, which is
the most likely reason those runs ended on File Manager with no taskbar; it was not checked
further. Those runs also stopped listening one second after the driver's test block, inside the
gap before the start sound, and so measured the test block's 4 739 Hz.

**Network (NE2000), green.** The installed disk has no network. The test, on the CS4031 board
with the default NE2000 (300h, IRQ 2, which is IRQ 9 on the AT), with the Windows 95 CD in the
drive (`--cdrom=true`), keyboard only:

1. Start, Run, `control netcpl.cpl` (the Network control panel; press Enter as its own key).
2. Add, Adapter, maker "Novell/Anthem", adapter "NE2000 Compatible", OK. Windows also adds
   Client for Microsoft Networks, Client for NetWare Networks, IPX/SPX and NetBEUI, but not
   TCP/IP.
3. Add, Protocol, maker "Microsoft", "TCP/IP", OK.
4. TCP/IP, Properties (Alt+P; Alt+R is Remove). IP Address: "Specify an IP address",
   10.0.2.15, mask 255.255.255.0. Gateway: 10.0.2.2, Add. OK.
5. NE2000 Compatible, Properties, Resources. Windows starts at IRQ 3 and 200h-21Fh, which is
   not the card. The arrow keys did not change these fields; typing does: `9` in the
   interrupt field (it shows 9/2) and `300 - 31F` in the I/O field. OK.
6. OK. Windows asks for a computer and workgroup name first: on the Identification page type
   a name (the test uses RETRO, WORKGROUP), OK. The drivers are copied from the CD; restart:
   Yes.
7. After the restart Windows asks for a network user name (any) and to confirm the empty
   password.
8. Start, Run, `command /k ping -n 3 10.0.2.2`: three replies. The test counts the replies
   the gateway sent (3).

The test gateway answers ARP and ping for 10.0.2.2 inside the test; with `retrocore-cli` you
need a host network instead.

## Known problems

- The "safe to turn off" screen is drawn twice, side by side (BUGS.md, "PC/AT VGA: the Windows
  95 "safe to turn off" screen is drawn twice, side by side").

## Pictures

![The desktop of the installed disk](images/windows-95/01-desktop-ami486.png)

Adding the Sound Blaster (the test saves a picture at each step and every few seconds while it
copies, waits for the wizard and restarts; all are in `images/windows-95/sound-blaster/`):

![Start, Run](images/windows-95/sound-blaster/03-run.png)
![The Add New Hardware wizard](images/windows-95/sound-blaster/04-wizard.png)
![Search for new hardware?](images/windows-95/sound-blaster/05-search-question.png)
![Detecting](images/windows-95/sound-blaster/07-detecting.png)
![Detected](images/windows-95/sound-blaster/08-detected.png)
![Copying the driver from the CD](images/windows-95/sound-blaster/09-copying.png)
![The wizard has closed by itself](images/windows-95/sound-blaster/16-wizard-done.png)
![Shut Down, Restart the computer?](images/windows-95/sound-blaster/17-shut-down-restart.png)
![The desktop after the restart and the start sound](images/windows-95/sound-blaster/18-restarted.png)

Adding the network card and TCP/IP (all pictures in `images/windows-95/network/`):

![The Network control panel](images/windows-95/network/02-network.png)
![NE2000 Compatible](images/windows-95/network/03-ne2000-compatible.png)
![The address](images/windows-95/network/07-ip-address.png)
![The gateway](images/windows-95/network/08-gateway.png)
![The card's interrupt and port](images/windows-95/network/09-resources.png)
![Copying from the CD](images/windows-95/network/12-copying.png)
![ping, after the restart](images/windows-95/network/17-ping.png)
