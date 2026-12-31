# Get started

This page is about running RetroCore. Building it from the source code is at the end.

## Download

RetroCore for Windows (64-bit) is one file, `RetroCore.exe`. Take it from the
[latest release](https://github.com/RetroCoreLabs/RetroCore/releases/latest), put it in a folder
of your choice and start it. Nothing is installed, and .NET does not have to be on the PC.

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

## Build from the source code

The source is on [GitHub](https://github.com/RetroCoreLabs/RetroCore). It needs the .NET 11 SDK.
From the `src` folder:

```
dotnet build RetroCore.slnx -c Release
```

Some packages RetroCore uses (RetroIO and RetroFrame) are on GitHub Packages, which asks for a
login even to read: set the environment variables `RETROCORE_NUGET_USER` (a GitHub user name) and
`RETROCORE_NUGET_TOKEN` (a personal access token with the `read:packages` scope) before the first
build.
