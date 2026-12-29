# Install SunOS 4.1.4 on a SPARCstation

The steps are in the help of the machines. The same text is in the program: the ? button, or `machine.help sun4m-lx` in
the console.

1. [First start](Help/Sparcstation/start.md): the ROM file, and the setting that makes the machine start from the disk
2. [Disks and the CD](Help/Sparcstation/media.md): a new disk and the SunOS CD
3. [Install SunOS](Help/Sparcstation/install.md), with the first questions of the new system
4. [Log in](Help/Sparcstation/login.md): SunView, OpenWindows, and `halt`
5. [Network](NETWORK.md)
6. [Problems](Help/Sparcstation/problems.md)

## The machines

| Machine in the list | `--machine` | Family folder | Boot ROM | Where the text shows | What is different |
|---|---|---|---|---|---|
| Sun SPARCstation LX | `sun4m-lx` | `Sun4m` | `lx.bin` | Display | - |
| Sun SPARCstation 5 | `sun4m-ss5` | `Sun4m` | `ss5.bin` | Display, with the card ROM `sunw,501-2253.bin`; without it Terminal 1 (ttya) | - |
| Sun SPARCstation 4 | `sun4m-ss4` | `Sun4m` | `ss4.bin` | Display | - |
| Sun SPARCstation 10 | `sun4m-ss10` | `Sun4m` | `ss10_v2.25_rom` | Display, with the card ROM `sunw,501-2253.bin`; without it Terminal 1 (ttya) | - |
| Sun SPARCstation 20 | `sun4m-ss20` | `Sun4m` | `ss20_v2.25_rom` | Display, with the card ROM `sunw,501-2253.bin`; without it Terminal 1 (ttya) | - |
| Sun SPARCstation 2 | `sun4c` | `Sun4c` | `ss2-29.rom` | Display, with the card ROM `sunw,501-1415.bin` | first `n` at the `>` prompt |
| Sun SPARCstation IPX | `sun4c-ipx` | `Sun4c` | `ipx-29.rom` | Display | first `n` at the `>` prompt |
| Sun SPARCstation 1 | `sun4c-ss1` | `Sun4c` | `ss1v29.rom` | Display, with the card ROM `sunw,501-1415.bin` | not tried yet |
| Sun SPARCstation 1+ | `sun4c-ss1p` | `Sun4c` | `525-1108-05_1.3_ver_4.bin` | Display, with the card ROM `sunw,501-1415.bin` | not tried yet; its ROM is older (1.3) |
| Sun SPARCstation IPC | `sun4c-ipc` | `Sun4c` | `ipc.bin` | Display | not tried yet |

The sizes and MD5 sums of the ROM files: `machine.help <machine> start`, for example `machine.help sun4m-lx start`.

## Pictures

The Disks window with the new disk on target 3 and the CD on target 6:

![The Disks window](RetroCore.Machines.Sun4m/screenshots/guide-disks.png)

The Setups page after "Save over":

![The Setups page](RetroCore.Machines.Sun4m/screenshots/guide-setups.png)

The second start, up to the login:

![The second start](RetroCore.Machines.Sun4m/screenshots/guide-second-start.png)

## What was tried

SunOS 4.1.4, on Linux.

- **SPARCstation LX:** every step of the chapters in the program, with Full_install, SunView and OpenWindows.
- **SPARCstation 5 and 4:** login, `halt` and a second start, from a disk of the Sun-4m family that was
  installed before. The installation on them: not tried. SunView and OpenWindows: not tried.
- **SPARCstation 10 and 20:** the same, and SunView with the mouse. The installation, OpenWindows and the network:
  not tried.
- **SPARCstation 2:** installation, login, `halt` and a second start.
- **SPARCstation IPX:** login, `halt` and a second start, from the disk of the SPARCstation 2.
- **SPARCstation 1, 1+ and IPC, SPARCclassic, ELC, SLC:** not tried.
- **Windows and macOS:** not tried.
