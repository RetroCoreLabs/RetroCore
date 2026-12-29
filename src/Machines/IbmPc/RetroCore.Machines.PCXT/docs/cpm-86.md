# CP/M-86 1.10 on the PC/XT

[Back to the package README](../README.md)

CP/M-86 1.1 is Digital Research's 8086 version of CP/M, sold by IBM for the PC in 1983. Two
builds are tested here, both on the PC/XT (machine `pcxt`) with its default IBM BIOS:

- **CP/M-86 for the IBM PC and IBM PC XT**, version 1.1: one 320 KB double-sided disk. Its boot
  sector loads a second loader from track 0, which finds `CPM.SYS` in the directory.
- **CP/M-86 for the IBM Personal Computer**, version 1.1: a 160 KB single-sided system disk
  (the release also has two GSX disks). Its one-stage boot sector expects `CPM.SYS` to be the
  first file on the disk.

## Status

| Disk | Result | Test |
|---|---|---|
| PC/XT build, 320 KB | green 2026-11-21 (56 s): boots to `A>`, `DIR`, `STAT` (124k free on A:), `PIP B:=A:STAT.CMD`, `DIR B:` lists it, `B:STAT` runs from B: | `XtCpm86Tests.Cpm86_PcXt320k_Boots_ListsTheDisk_AndCopiesToB` |
| PC build, 160 KB | green 2026-11-21 (33 s): boots to `A>`, `DIR`, `STAT` (0k free: the system disk is full) | `XtCpm86Tests.Cpm86_Pc160k_Boots_ListsTheDisk_AndShowsFreeSpace` |

Both tests are Explicit (an OS boot runs for minutes); run them by name. The run report of each
is written to `RetroCoreTestReports\PCXT\Reports\` in the computer's temporary folder, and its
pictures and `steps.gif` to `Screenshots\` beside it.

What the tests do, on the rendered screen:

1. Power on with the system disk in A: and wait for the `A>` prompt.
2. `DIR`: the PC/XT disk must list `PIP`, `STAT` and `SUBMIT`; the PC disk `PIP` and `STAT`.
3. `STAT`: shows `A: RW, Free Space:`.
4. PC/XT disk only: a blank 320 KB disk (every byte E5h, an empty CP/M directory) goes in B:;
   `PIP B:=A:STAT.CMD` copies STAT to it, `DIR B:` lists `STAT     CMD`, and `B:STAT` runs from B:
   and lists `B: RW, Free Space:`.

An all-E5h disk is not one CP/M formatted, and CP/M takes it as single-sided: `STAT B:DSK:`
shows a 156 KB drive (the 320 KB system disk shows 316 KB). To get a double-sided disk in B:,
format it with `DSKMAINT` (F7, "Format a Double Sided Diskette"); the test does not do that yet.

## Two faults these disks found

Both were fixed at their cause, each with a failing unit test first:

- **The early floppy sizes.** The floppy controller knew only 360 KB, 720 KB, 1.2 MB and
  1.44 MB images; a 160 KB, 180 KB or 320 KB image was taken as 80 cylinders on two sides, so
  every sector was read from the wrong place. The sizes are now known (160 KB = 40 x 1 x 8,
  180 KB = 40 x 1 x 9, 320 KB = 40 x 2 x 8, from Microsoft Knowledge Base article Q75131, and
  measured on these disks' ImageDisk copies). Tests: `UPD765FDCTests.Early_pc_format_reads_land_at_correct_offset`,
  `UPD765FDCTests.Cpm86_directory_sector_reads_from_the_measured_offset` (package `Chips.Nec`).
- **The boot mark.** CP/M's boot sectors do not end in 55h AAh. The XT's built-in hard-disk boot
  code tested the floppy for that mark and fell to ROM BASIC; IBM's fixed-disk BIOS (XT
  Technical Reference, April 1983, BOOT_STRAP) tests only the hard disk. Test:
  `XtFloppyBootSignatureTests.Floppy_without_the_55AA_mark_still_boots`. That boot code is a
  stand-in for IBM's real fixed-disk ROM.

## The hard-disk trap

These CP/M builds stop if a hard-disk controller is fitted (the release notes: "To run this
version you must use an IBM PC or XT compatible with NO hard drive controller installed"). The
default PC/XT has no hard-disk card, so it boots. Do not add the XT-IDE card or mount a hard
disk for CP/M-86. Neither build runs on an AT-class machine (the release notes), so there is no
PC/AT setup.

## Media

From WinWorld (https://winworldpc.com/product/cp-m-86), downloaded 2026-11-21 into
`Machines\PCXT\Downloads\winworld\` with a `SOURCE.txt` each. The raw images were copied into
`Machines\PCXT\Media\Disks\` under these names; the tests use the `unittest-` copies and copy
them again to a temp folder, so neither file is ever written.

| File | From | Size | SHA-256 |
|---|---|---|---|
| `cpm86-1.10-pcxt-320k.img` (and `unittest-cpm86-1.10-pcxt-320k.img`) | "CPM-86 1.10 [IBM PC-XT] (5.25-320k)", `Disk01.img` | 327 680 | `8a62a33727ff66866c86c8f4df4a29fbe70be9d9b6117266f486f9ce49da2862` |
| `cpm86-1.10-pc-160k.img` (and `unittest-cpm86-1.10-pc-160k.img`) | "CPM-86 1.10 [IBM PC] (5.25-160k)", `Images/Raw/CPM11D1.IMG` | 163 840 | `d8a9002865d1ed1f5ca97a9c06041446df6987c62bbbe911299f413643fed5f8` |

## Licence

WinWorld states no licence for these files. The licence that applies is the grant DRDOS, Inc.
made for CP/M, published at http://www.cpm.z80.de/license.html (Bryan Sparks, 7 July 2022):
"a right to use, distribute, modify, enhance, and otherwise make available in a nonexclusive
manner CP/M and its derivatives". The wording here is as recorded in the downloads'
`SOURCE.txt` files; the page itself could not be opened on 2026-11-21 (its certificate had
expired), so it was not checked again that day.

## BIOS settings

| Machine | Settings |
|---|---|
| `pcxt` (PC/XT) | none to make: the XT has no BIOS setup program and no battery-backed settings. Keep the default BIOS and the default cards (no hard-disk card). |

## Setups

| Setup | What it starts | Disks |
|---|---|---|
| CP-M-86 1.10 - PC-XT 320K | the PC/XT build from its 320 KB disk | A: `cpm86-1.10-pcxt-320k.img`, read-only |
| CP-M-86 1.10 - PC 160K | the PC build from its 160 KB disk | A: `cpm86-1.10-pc-160k.img`, read-only |

A setup name cannot hold a `/`, so the names spell CP/M as `CP-M`. Both are in this package's
`setups/pcxt/` folder; how to pick one is in the [README](../README.md#setups).

## Try it yourself

```
retrocore-cli --machine pcxt
machine.mount floppy cpm86-1.10-pcxt-320k.img
```

At `A>` type `DIR`, `STAT`, or `HELP`. To copy a file, put a blank 320 KB disk in B: and type
`PIP B:=A:STAT.CMD`.

## Pictures

PC/XT build, 320 KB:

![Boot to A>](images/cpm-86/cpm86-xt-01-boot.png)
![DIR](images/cpm-86/cpm86-xt-02-dir.png)
![STAT](images/cpm-86/cpm86-xt-03-stat.png)
![PIP to B:](images/cpm-86/cpm86-xt-04-pip.png)
![DIR B:](images/cpm-86/cpm86-xt-05-dir-b.png)
![B:STAT](images/cpm-86/cpm86-xt-06-b-stat.png)

PC build, 160 KB:

![Boot to A>](images/cpm-86/cpm86-pc-01-boot.png)
![DIR](images/cpm-86/cpm86-pc-02-dir.png)
![STAT](images/cpm-86/cpm86-pc-03-stat.png)
