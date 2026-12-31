<p align="center">
  <img src="src/Apps/RetroCore.Desktop/Assets/RetroCore.svg" alt="RetroCore" width="120">
</p>

# RetroCore

[![Release](https://img.shields.io/github/v/release/RetroCoreLabs/RetroCore?include_prereleases)](https://github.com/RetroCoreLabs/RetroCore/releases/latest)
[![Docs](https://github.com/RetroCoreLabs/RetroCore/actions/workflows/docs.yml/badge.svg)](https://retrocorelabs.github.io/RetroCore/)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

RetroCore emulates old computers: their processors, chips, buses, disks and screens, put
together as whole machines you can start, use and look inside. It is one desktop program for
Windows, and a set of .NET packages (one per processor, chip, device and machine) for building
emulators of your own.

- **Documentation:** <https://retrocorelabs.github.io/RetroCore/>
- **History:** [how RetroCore was built, 2021 to 2026](src/docs/HISTORY.md), and [what came after the move to GitHub](src/docs/HISTORY-GITHUB.md)
- **Download:** [the latest release](https://github.com/RetroCoreLabs/RetroCore/releases/latest), `RetroCore.exe`, one file

## Get started

1. Download `RetroCore.exe` from the
   [latest release](https://github.com/RetroCoreLabs/RetroCore/releases/latest) and put it in a
   folder of your choice. It is for 64-bit Windows. Nothing is installed, and .NET does not have
   to be on the PC.
2. Start it. Open **Machine > Machine Gallery…**, choose a computer, then **Machine > Power On**.
3. Add the machine's ROM files (see below). A machine with a required ROM missing does not
   start; RetroCore shows a notice that names the file it looked for and the folders it looked
   in.

The [Get started](https://retrocorelabs.github.io/RetroCore/get-started.html) page of the
documentation goes through the same steps with more detail.

## ROM files are not included

RetroCore emulates the hardware. It does not come with the ROM software those computers had in
their chips, and this repository holds none: you supply the ROM files yourself, from a machine
you own. [Adding ROM files](src/docs/Adding_ROM_Files.md) says where the files go, how a file is
recognised, and how to use a file that has another name or sits somewhere else.

## The machines

Each machine is a package of its own under [`src/Machines`](src/Machines). How far a machine
gets (which ROMs it runs, which operating systems start) differs from machine to machine, and
the README in its folder says so.

| Family | Machines |
|---|---|
| Acorn | BBC Micro |
| Apple | Apple I, Apple II, Macintosh (classic models), Macintosh IIci |
| Atari | Atari ST |
| Commodore | C64, C128, Amiga, Commodore LCD |
| Dragon Data | Dragon 32 and 64 |
| IBM | System/360 and System/370 |
| IBM PC | PC/XT, PC/AT (286, 386, 486) |
| Norsk Data | ND-100, ND-500, and the Tandberg TDV 2200 and TDV 2215 terminals |
| Sinclair | ZX Spectrum |
| Sun | Sun-2, Sun-3, Sun-4c, Sun-4m |
| Tandy | Color Computer |
| Tiki Data | Tiki-100 |
| Generic boards | CP/M on 8080 and Z80, bare 6502, 6809, 68000, 8080 and Z80 boards, RISC-V |

## The programs

| Program | What it is |
|---|---|
| `RetroCore.exe` ([`src/Apps/RetroCore.Desktop`](src/Apps/RetroCore.Desktop)) | The desktop program: machine gallery, screen, disks, settings, debugger |
| `retrocore-cli` ([`src/Apps/RetroCore.Cli`](src/Apps/RetroCore.Cli)) | The same machines from a command line, with scripts; see its [user guide](src/docs/RetroCore.Cli.UserGuide.md) |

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
[its notices](src/CPU/RetroCore.CPU.MC68K/THIRD-PARTY-NOTICES.txt). The ROM software of the emulated computers belongs to its owners
and is not part of this repository.
