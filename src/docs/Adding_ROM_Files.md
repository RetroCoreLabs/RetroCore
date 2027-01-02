# Adding ROM files

RetroCore emulates the hardware of retro computers. It does not come with the ROM software
those computers had in their chips. To run a machine you supply its ROM files yourself, from
a machine you own.

A machine with a required ROM missing does not start. RetroCore shows a notice that names
the file it looked for and the folders it looked in.

## Where the files go

Each machine has its own folder in the RetroCore data folder, and a `ROMs` folder in it:

```
<data folder>/Machines/<machine>/ROMs/
```

The data folder is found the same way on Windows, Linux, macOS and BSD. The first of these
that applies wins:

1. The environment variable `RETROCORE_HOME`, when it is set: it names the data folder by its
   full path.
2. The folder `RetroCore` in your home folder (`%USERPROFILE%\RetroCore` on Windows,
   `~/RetroCore` elsewhere) holds a small file named `data-root.json` when the data folder was
   moved; that file names the data folder.
3. With no such file, the folder `RetroCore` in your home folder is the data folder.

The command `storage` in the command window shows which folder is in use, and the desktop
program shows it under Settings > Storage.

Put the ROM file into the machine's `ROMs` folder and start the machine again.

## How a file is recognised

Each machine declares its ROM slots: one slot per ROM it uses. A slot has a name (for example
`system` or `basic`), the file names it accepts, the sizes it accepts and, for many slots, the
checksums (MD5) it accepts. A file is taken for a slot when

1. its name is one of the slot's file names,
2. its size is one of the slot's sizes, and
3. its MD5 is one of the slot's checksums, when the slot lists any.

A file with the right name and the wrong size or checksum is not loaded. The notice and the
`machine.rom` command say which check it failed.

## Seeing what a machine wants and what it found

In the command window, with the machine attached:

```
machine.rom
```

This lists every ROM slot of the machine: whether it is required, the file that was loaded,
its MD5, and a line of detail. For a slot that is not filled the detail names the file names
that were looked for and the folders that were searched.

## Machines with a free ROM

Some machines start with a ROM that is free to use and that its makers give away. RetroCore does not
contain these files; it fetches them from the internet when you ask for it, and checks that each is the
file the machine was tested with.

| Machine | Free ROM | License |
|---|---|---|
| Atari ST, Mega ST | [EmuTOS](https://emutos.sourceforge.io/) | GNU GPL version 2 |
| Commodore 64 | [Open ROMs](https://github.com/MEGA65/open-roms) | GNU LGPL version 3 |
| Sun-4m | [OpenBIOS](https://github.com/openbios/openbios) | GNU GPL version 2 |
| PC/AT 486 | [Bochs BIOS and VGA BIOS](https://github.com/bochs-emu/Bochs) | GNU LGPL version 2 or later |

- **In the window program:** when such a machine misses its ROM, a Download button stands under the
  message on its screen. The same button is in the ROM window, beside each slot. The machine starts
  when the file is there.
- **In the command window:** `machine.rom.download`, then `machine.stop` and `machine.start <machine>`.

A file with the same name that you put in the folder yourself is never overwritten.

## Using a file that has another name or sits somewhere else

Three ways, the first one found wins:

1. **For this run.** Load a file into one slot of the attached machine:

   ```
   machine.rom <slot> <path to the file>
   ```

   The machine is reset with the new ROM. The same can be given when the machine is started,
   as the machine argument `--rom:<slot>=<path to the file>`.

2. **Every time.** A file named `roms.override.json` in the machine's folder
   (`<data folder>/Machines/<machine>/`), holding one line per slot:

   ```json
   {
     "system": "/full/path/to/the/file.rom"
   }
   ```

3. **The normal way.** A file with one of the slot's names in the machine's `ROMs` folder.

A file named by the first two ways is taken as it is; its size and checksum are reported but
do not stop it from loading, unless the machine cannot use a file of that size.

## Machines with several ROM versions

Some machines know more than one version of a ROM (other firmware releases, other countries'
character sets). Keep the files of all versions in the same `ROMs` folder. The machine has an
option that picks the version; it lists the versions that are present:

- the slot's usual file, always;
- every file whose checksum the machine knows as a version, whatever the file is called;
- every file named after the usual file with a name put in before the ending
  (`characters.swedish.bin` beside `characters.bin`), listed under that name.

Choosing a version that is not in the folder gives a message naming the file and the folders.

## Test data for people who build RetroCore

This part is for developers who run RetroCore's own tests. To use the emulator you do not
need it.

Some tests check a processor against recordings made on the real chip: for every instruction,
thousands of cases with the state before and the state after. These recordings are published
by the SingleStepTests project on GitHub. They are large, so they are not part of the source
code. They live in the same data folder as the ROM files, one folder per data set:

```
<data folder>/TestData/<data set>/
```

| Folder | What it holds | Size |
|---|---|---|
| `SingleStep8088` | Intel 8088, 323 `.json` files (unpacked) | about 8.2 GB |
| `Moo80286` | Intel 80286, `.MOO.gz` files | about 0.3 GB |
| `Moo80386` | Intel 80386, `.MOO` or `.MOO.gz` files | about 0.6 GB |
| `SingleStep68000` | Motorola 68000, `.json.gz` files | about 0.2 GB |
| `SingleStep6502` | MOS 6502, 256 `.json` files | about 1.1 GB |
| `SingleStep65C02` | WDC 65C02, 256 `.json` files | about 1.0 GB |
| `Klaus6502` | Klaus Dormann's two 6502 test programs | 128 KB |
| `Mcl68000` | the MCL68 68000 test program and its listing | under 1 MB |

All of it together is about 12 GB. If your data folder is in a place where that is unwelcome,
for example a folder that is copied to a cloud drive, keep the test data somewhere else: set
the environment variable `RETROCORE_TESTDATA` to the full path of a folder of your choice.
That folder then takes the place of `<data folder>/TestData`, so a data set is in
`<that folder>/<data set>/`. The tests, the download scripts and the `retrocore-roms` copy
program all follow it. Files that are already in `<data folder>/TestData` are not moved for
you: move the data set folders into the new folder yourself. With the variable not set, or
empty, the test data is in the data folder as described above. A value that is not a full
path is refused with a message that names the variable.

The tests that need these files are marked so that a plain `dotnet test` does not run them and
does not fetch anything. You run one by asking for it by name, for example:

```
dotnet test --filter "FullyQualifiedName~SingleStepTests.Test_NOP"
```

The 68000, 6502, 65C02 and MCL68 tests fetch a missing file themselves the first time they
run, into the folder above. The 80286, 80386 and Klaus Dormann files are fetched by the script
`download-testdata.ps1` in the `tests/SingleStep` folder of the processor's package. The 8088
files are not fetched by anything: get them from the SingleStepTests/8088 project, unpack them
and put them in `SingleStep8088`.

When a file a test asks for is not there and cannot be fetched, the test fails with a message
that names the folder and the file.
