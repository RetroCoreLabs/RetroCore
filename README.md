<p align="center">
  <img src="src/Apps/RetroCore.Desktop/Assets/RetroCore.svg" alt="RetroCore" width="120">
</p>

# RetroCore

[![Docs](https://github.com/RetroCoreLabs/RetroCore/actions/workflows/docs.yml/badge.svg)](https://retrocorelabs.github.io/RetroCore/)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

<p align="center">
  <img src="src/docs/images/readme/top.gif" alt="A tour of RetroCore: Commodore 64, Amiga, Atari ST, BBC Micro, Macintosh, Windows 95, Duke Nukem 3D, SunOS, Debian on RISC-V, System/370, SINTRAN III and the debugger" width="960">
</p>

**More than 70 retro machines in one program, from the Apple I to a System/370 mainframe. Play on them, look inside them while they
run, and write new programs for them.**

- **Play.** Games on a Commodore 64 or an Amiga, Windows 95 on a 486, SunOS on a SPARCstation, MVS on a mainframe: with the screen,
  the sound, the disks and an on-screen keyboard drawn like the real one.
- **Look inside.** Open a chip and see its registers by name, what they hold right now and what their bits mean. Follow a LOAD or a
  disk read over the bus. Find out which memory bank is switched in. All while the machine runs.
- **Build and debug.** Press F5 in Visual Studio Code: your program is built, started in the machine and stopped at your line of source. An
  AI assistant can do the same through MCP.
- **Make it yours.** Memory, cards, drives and speed as you want them, setups you save and share as a file, scripts that run at start, and nine
  themes.

**[Take the tour](src/docs/Tour.md)** of the menus and windows.

It comes as a program with windows and menus, as a light command-line program that also runs in Docker, and as
a set of .NET packages (one per processor, chip, device and machine) for building emulators of your own.

[Get started](#get-started) · [What you can do](#what-you-can-do-with-it) · [Machines](#the-machines) · [Programs](#the-programs) · [Build](#build-from-the-source-code)

- **Documentation:** <https://retrocorelabs.github.io/RetroCore/>
- **History:** [how RetroCore was built, 2021 to 2026](src/docs/HISTORY.md), and [what came after the move to GitHub](src/docs/HISTORY-GITHUB.md)
- **The program:** there is no ready-made one to download at the moment; one command [builds it from the source code](#build-from-the-source-code)

## Get started

1. Build the program: there is no ready-made one to download at the moment. With the .NET 11 SDK and the
   [package login](#build-everything) in place, run `.\build.ps1` (Windows) or `./build.sh` (Linux, macOS) in the
   root of the repository. The result is one file, and the script prints where it is.
2. Start it. Open **Machine > Machine Gallery…**, choose a computer, then **Machine > Power On**.
3. Add the machine's ROM files (see below). A machine with a required ROM missing does not
   start; RetroCore shows a notice that names the file it looked for and the folders it looked
   in.

The [Get started](https://retrocorelabs.github.io/RetroCore/get-started.html) page of the
documentation goes through the same steps with more detail.

## What you can do with it

### Use the retro machines and their software

<p align="center">
  <img src="src/docs/images/readme/games.gif" alt="Games and demos on the Commodore 64, Amiga, Atari ST, BBC Micro, Dragon 32 and a 486 PC" width="960">
</p>

<p align="center">
  <img src="src/docs/images/readme/systems.gif" alt="Operating systems: System 6, GEOS, Windows 95, OS/2 Warp, SunOS, Debian, MVS 3.8 and SINTRAN III" width="960">
</p>

<p align="center">
  <img src="src/docs/images/readme/keyboards.gif" alt="On-screen keyboards of ten machines" width="960">
</p>

Choose a machine in the gallery, give it its ROM files and its disks, tapes or cartridges, and use it with its own
screen, sound, keyboard and joysticks. Some of what runs:

| Machine | Runs |
|---|---|
| Amiga 3000 | Workbench 3.1, and Commodore's Amiga Unix 2.1, installed from its floppies and tape |
| Amiga 4000/030 | Workbench 3.1, and Amiga Unix (System V Release 4) with its X desktop |
| Commodore 128 | GEOS 128 and CP/M 3.0, besides its own BASIC and the C64 mode |
| PC/AT 486 (CS4031 board) | PC-DOS, Windows 3.11, Windows 95, OS/2 Warp 3, Slackware Linux |
| Sun-3 | SunOS 4.1.1 |
| SPARCstation 2, IPX, 4, 5, 10, 20 and LX | SunOS 4.1.4 |
| System/370 | MVS 3.8J, used from a 3270 terminal |
| RISC-V | Debian 13, also with a desktop |

<p align="center">
  <img src="src/docs/images/readme/amiga-unix.gif" alt="Amiga Unix on the Amiga 4000/030: start, login, and the X desktop with a terminal, a clock, a calculator and a turning solid" width="640">
</p>

You keep several setups of one machine (its disks, cards and settings), and can export a setup or a whole machine
to one file.

### Look inside the machine while it runs

<p align="center">
  <img src="src/docs/images/readme/chips.gif" alt="The Chip Inspector: a timer of the Commodore 64's CIA counts, a control register is opened into its bits, then the MC6821 of a Dragon 32 and the VGA card of a PC/AT" width="960">
</p>

**View > Chip Inspector** lists the chips of the machine and shows the registers of the one you choose: the name, the value at
this moment, and the bits in plain words. You can change a value too.

<p align="center">
  <img src="src/docs/images/readme/bus.gif" alt="The Bus Activity window: a LOAD on a Commodore 64 that fails because the file is not there, one that works with its bytes, the signal lines of a directory, and a SPARCstation 5 that reads its SCSI disk" width="960">
</p>

**View > Bus Activity** draws the bus with the drives on it and tells what goes over it as a story: who asked for what, the steps,
the bytes, and why it went wrong. It knows the Commodore serial bus, SCSI, ATA, ISA, Econet and the memory.

### Build, load, step and debug your own code

<p align="center">
  <img src="src/docs/images/readme/debugger.gif" alt="The built-in debugger on a small Commodore 64 program: a breakpoint, steps with registers and memory changing, the call stack, watches, the last instructions, and a breakpoint with a condition" width="960">
</p>

RetroCore has a **built-in debugger**: disassembly, registers, memory, breakpoints, watches, call stack and a trace of
the last instructions, on every machine. Open it with **View > Debugger** ([what is in it](src/docs/Debugger_Window.md)).

The same debugger answers to other programs through **DAP** (Debug Adapter Protocol), the protocol Visual Studio Code
uses. An editor can then do the whole round: build, send the program into the running machine, stop at a breakpoint,
step, and read registers and memory. No disk image has to be made to try a change.

- **Loading:** every machine takes Motorola S-record and Intel HEX files, and plain bytes at an address you give.
  Several also take their own kinds, such as C64 `.prg`, ZX Spectrum `.sna`, `.z80` and `.tap`, RISC-V `.elf`, and
  ND-100 and ND-500 programs.
- **Stopping:** breakpoints with conditions and hit counts, and stops when a memory address, a register or an
  I/O port is read or written.
- **Source lines:** on the Commodore 64 (assembly and C, built with cc65), the ND-100 and the ND-500 you set breakpoints
  and step on lines of your own source, with your comments around them. On the other machines you debug the machine
  instructions, with names from a symbol list if you have one.

<p align="center">
  <img src="src/docs/images/readme/vscode.gif" alt="Visual Studio Code: a 6502 program is built, started in a Commodore 64 and debugged on its own source lines" width="960">
</p>

**Visual Studio Code plugins.** With [RetroCore for Visual Studio Code](https://github.com/RetroCoreLabs/vscode-retrocore)
F5 builds a Commodore 64 program, starts it in RetroCore and stops at your breakpoint. The same plugin joins any machine
that runs and shows its disassembly. [ND Development](https://github.com/RetroCoreLabs/vscode-nd-dev) is for the Norsk
Data ND-100, in assembly and C: syntax highlighting, code completion, help on each instruction, building and debugging.

How to set it up: [Debugging with Visual Studio Code](src/docs/Debugging_With_VS_Code.md). The debugger's
commands: [Debugger commands](src/docs/Debug_Commands_Guide.md).

### Let an AI assistant control the machine (MCP)

<p align="center">
  <img src="src/docs/images/readme/mcp.gif" alt="A Commodore 64 started, used and inspected through MCP" width="960">
</p>

Both programs have an MCP server inside. An assistant such as Claude Code connects to it and works on the same machine
you see on the screen. It can:

- **configure:** choose a machine, change its options, mount disks and save the setup;
- **use:** type, read the text on the screen, wait for a prompt, take a picture of the window;
- **debug:** load a program, set breakpoints, step, read registers and memory, trace the processor, and record what
  goes over the machine's buses.

The server is off until you turn it on, and listens on your own computer only. Everything it offers, with examples:
[Controlling RetroCore through MCP](src/docs/MCP.md).

### Run a machine in Docker

`retrocore-cli` runs in a container without a window: one machine per container, starting its operating system from a
folder you mount. The machine's serial console is on a network port, so you reach it with telnet:

```
docker run -d --name sun3 -v ~/retro:/data -p 2323:2323 -e MACHINE=sun3 -e SETUP=SunOS retrocore-cli
telnet localhost 2323
```

This is for machines with a text console, such as the Suns, CP/M, the ND-100 and RISC-V Linux. The container gives you
the console, not the machine's graphics screen. You build the image yourself:
[retrocore-cli in Docker](src/docs/RETROCORE-CLI-DOCKER.md).

## ROM files are not included

RetroCore emulates the hardware. It does not come with the ROM software those computers had in
their chips, and this repository holds none: you supply the ROM files yourself, from a machine
you own. [Adding ROM files](src/docs/Adding_ROM_Files.md) says where the files go, how a file is
recognised, and how to use a file that has another name or sits somewhere else.

## The machines

Each machine is a package of its own under [`src/Machines`](src/Machines). How far a machine
gets (which ROMs it runs, which operating systems start) differs from machine to machine, and
the README in its folder says so.

These are all the machines in the Machine Gallery and in the `machine.list` command:

| Maker | Machines |
|---|---|
| Acorn | BBC Micro Model A, Model B, Model B+ 64K and Model B+ 128K, BBC Master 128 |
| Apple, 8-bit | Apple I, Apple II (original), Apple II, Apple II Plus, Apple II J-Plus (Japan), Apple IIe, Enhanced Apple IIe, Apple II clone |
| Apple, Macintosh | Macintosh 128K, 512K, Plus, SE and IIci |
| Atari | Atari ST and Mega ST |
| Commodore | Commodore 64, Commodore 128, Commodore LCD, Amiga 500, Amiga 1200, Amiga 3000, Amiga 4000/030 |
| Dragon Data | Dragon 32 and Dragon 64 |
| IBM mainframe | System/360 and System/370 |
| IBM PC and compatibles | PC/XT, PC/AT with an 80286, 80386 or 80486, and a 486 board with the CS4031 chipset and AMI BIOS |
| Norsk Data | ND-100, which can have ND-500 and ND-5000 processors on its bus; ND-500 on its own; ACCP (Samson), the access processor of the ND-5000 |
| Sinclair | ZX Spectrum 16K, ZX Spectrum, ZX Spectrum+, ZX Spectrum 128 and ZX Spectrum +2 |
| Sun, 68000 family | Sun-2/120, Sun-2/50 (does not boot yet), Sun-3/60 |
| Sun SPARCstation (Sun-4c) | SPARCstation 1, 1+, 2, IPC and IPX |
| Sun SPARCstation (Sun-4m) | SPARCstation 4, 5, 10, 20 and LX; SPARCclassic (not finished); a Sun-4m board with OpenBIOS (not finished) |
| Tandberg | TDV 2200/9 S and TDV 2215 terminals |
| Tandy | TRS-80 Color Computer, Color Computer 2 and Color Computer 3 |
| Tiki Data | TIKI-100 |
| RISC-V, 32-bit | a bare board, and one with FreeRTOS |
| RISC-V, 64-bit | Linux, Linux with a screen, Debian, Debian with a desktop, NuttX and xv6 |
| Hobby and test boards | CP/M 2.2 on an 8080, Cpuville Z80 with CP/M, Tiny BASIC on a 68000 |

For building your own there are also packages with bare 6502, 6809, 68000, 8080 and Z80 boards.

The [history](src/docs/HISTORY.md) also names the VIC-20, the PDP-11 and the ARM1. They were in the first version of
RetroCore and are not in this one.

## The programs

Both run the same machines, with the same commands, settings and setups. Both have the debugger server (DAP) and the MCP
server inside.

| Program | What it is |
|---|---|
| `RetroCore.exe` ([`src/Apps/RetroCore.Desktop`](src/Apps/RetroCore.Desktop)) | The program with windows and menus: machine gallery, screen, disks, settings, debugger |
| `retrocore-cli` ([`src/Apps/RetroCore.Cli`](src/Apps/RetroCore.Cli)) | The light one: a plain window with a command line (F12), or only text in the terminal (`--console`), with scripts and in Docker; see its [user guide](src/docs/RetroCore.Cli.UserGuide.md) |

The release holds `RetroCore.exe`. `retrocore-cli` is built from the source, from the `src` folder:

```
dotnet run --project Apps/RetroCore.Cli -c Release -- --machine c64
```

## The packages

The code is split into packages, one per processor, chip, bus, device and machine, so a machine
is put together from parts and a part can be used alone.

| Folder | Holds |
|---|---|
| [`src/CPU`](src/CPU) | Processors: 6502, 6809, 68000 family, 8080, Z80, x86, SPARC, PowerPC, RISC-V, PDP-11, System/370, ND-100, ND-500 and more |
| [`src/Chips`](src/Chips) | Support chips: video, sound, timers, serial, disk and network controllers |
| [`src/Buses`](src/Buses) | Buses: SCSI, ATA, ISA, IEC, Econet, SPI, the System/370 channel, the ND-100 bus |
| [`src/Devices`](src/Devices) | Devices on those buses: disks, tapes, cards, terminals |
| [`src/Machines`](src/Machines) | The whole machines |
| [`src/Core`](src/Core) | What every package builds on: the system bus, clocks, memory, the machine builder |
| [`src/Debugger`](src/Debugger) | The debugger and its Debug Adapter Protocol server and client |
| [`src/Hosting`](src/Hosting), [`src/Commands`](src/Commands), [`src/UI`](src/UI), [`src/Media`](src/Media) | What the programs are made of: machine sessions, the command set, windows, the disk and tape catalogue |

Every package folder has a README. They are all on the documentation site under
[Packages and guides](https://retrocorelabs.github.io/RetroCore/packages/index.html), next
to the [API reference](https://retrocorelabs.github.io/RetroCore/api/index.html).

The packages are not on nuget.org. To use one, build it from this source.

## Build from the source code

You need the .NET 11 SDK.

### Build and install the RetroCore program (one file)

Two scripts in the root of the repository build the program as one file that needs no .NET on the
computer that runs it. Both take the same words.

| | Linux, macOS | Windows |
|---|---|---|
| Show the help | `./build.sh --help` | `.\build.ps1 --help` |
| Build | `./build.sh` | `.\build.ps1` |
| Build, and put it in the program menu | `./build.sh --install` | `.\build.ps1 --install` |
| The same, and pin it to the toolbar or Dock | `./build.sh --pin` | not possible from a script |
| Remove the installed program | `./build.sh --uninstall` | `.\build.ps1 --uninstall` |

Run `--install` again to update. Your machines, setups and disks are never touched.

- **Linux:** `--pin` works on GNOME. On other desktops, pin RetroCore from the program menu.
- **Windows:** if running scripts is disabled, use
  `powershell -ExecutionPolicy Bypass -File build.ps1 --install`. To pin the program, right-click
  RetroCore in the Start menu and choose "Pin to taskbar".
- **Tried:** Linux with GNOME. Installing on Windows and on macOS is not tested yet.

### Build everything

From the `src` folder:

```
dotnet build RetroCore.slnx -c Release
```

Some packages RetroCore uses (RetroIO and RetroFrame) are on GitHub Packages, which asks for a
login even to read: set the environment variables `RETROCORE_NUGET_USER` (a GitHub user name) and
`RETROCORE_NUGET_TOKEN` (a personal access token with the `read:packages` scope) before the first
build, or log in with `gh auth login --scopes read:packages`. This goes for the two scripts too.

Tests are NUnit projects beside each package (`tests` folder):

```
dotnet test <path to a .Tests.csproj> -c Release
```

Tests that need ROM files or disk images look for them in the RetroCore data folder, and say
which file is missing when it is not there.

## Repository layout

The root holds this README, the licence, the GitHub files and the two build scripts. Everything else is under `src`:
the solution `RetroCore.slnx`, the packages in the folders above, the programs in `src/Apps`,
guides in `src/docs`, the documentation site in `src/docfx`, and build files in `src/eng`.

## License

MIT. See [LICENSE](LICENSE). The 68000 family processor is based on a C# port of
[Musashi](https://github.com/kstenerud/Musashi), Copyright © 1998-2001 Karl Stenerud; see
[its notices](src/CPU/RetroCore.CPU.MC68K/THIRD-PARTY-NOTICES.txt). The SCSI bus and its devices, and several
chips, are ports of [MAME](https://github.com/mamedev/mame) code (BSD-3-Clause), and a few parts come from other
projects. Each package with such code has a `THIRD-PARTY-NOTICES.txt` with the names and the licences, and the programs
show them all with the `licences` command and in Help, Licences. The ROM software of the emulated computers belongs to its owners
and is not part of this repository.
