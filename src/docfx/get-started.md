# Get started

This page is about getting RetroCore and running it.

## Get the program

There is no ready-made program to download at the moment. A script builds it from the source code as one
file:

1. Install the .NET 11 SDK and get the source from [GitHub](https://github.com/RetroCoreLabs/RetroCore).
2. Some packages RetroCore uses are on GitHub Packages, which asks for a login even to read.
   Set the environment variables `RETROCORE_NUGET_USER` (a GitHub user name) and `RETROCORE_NUGET_TOKEN` (a
   personal access token with the `read:packages` scope).
3. In the root of the repository run `.\build.ps1` on Windows, or `./build.sh` on Linux and macOS. It prints
   where the program is.

Start that file. The computer that runs it does not need .NET.

## Pick a machine

Open **Machine > Machine Gallery…** and choose one of the emulated computers. **Machine >
Power On** starts it.

## ROM files

RetroCore emulates the hardware of retro computers. It does not come with the ROM software those
computers had in their chips: you supply the ROM files yourself, from a machine you own. A
machine with a required ROM missing does not start; RetroCore shows a notice that names the file
it looked for and the folders it looked in.

Each machine has a `ROMs` folder of its own in the RetroCore data folder:

```
<data folder>/Machines/<machine>/ROMs/
```

**Machine > ROMs…** shows what the machine wants and what it found.
[Adding ROM files](../docs/Adding_ROM_Files.md) has the whole story: where the data folder is,
how a file is recognised, and how to use a file that has another name or sits somewhere else.

## Disks and tapes

**Machine > Storage / Disks…** puts a disk or tape image into a drive of the machine.

## Settings

**File > Settings** holds the program's settings, the data folder among them.

## Build everything

To build all packages, programs and tests, with the SDK and the package login from the first section, run this
from the `src` folder:

```
dotnet build RetroCore.slnx -c Release
```
