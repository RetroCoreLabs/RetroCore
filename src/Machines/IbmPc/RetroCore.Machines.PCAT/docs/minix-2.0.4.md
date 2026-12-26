# MINIX 2.0.4

[Back to the index](README.md)

MINIX 2 is Andrew Tanenbaum's teaching Unix, the system of the book "Operating Systems: Design
and Implementation" (second edition). 2.0.4 is its last release (2003). It is free software
(BSD licence). It runs in 16-bit protected mode on a 286 and in 32-bit mode on a 386 and later.

## Status

| Board | Status | Test |
|---|---|---|
| 286 | green: `login:` from the floppy and from the hard disk | `PcAtMinixBootTests.Minix_BootsFromTheFloppy_ToLogin_On286`, `PcAtMinixBootTests.Minix_BootsFromTheHardDisk_ToLogin_On286` |
| 386 | green: floppy, hard disk, a login on a serial terminal, and `ping` through the NE2000 | `PcAtMinixBootTests.Minix_BootsFromTheFloppy_ToLogin`, `PcAtMinixBootTests.Minix_BootsFromTheHardDisk_ToLogin`, `PcAtMinixBootTests.Minix_HardDisk_GetsALoginPromptOnASerialTerminal`, `PcAtNe2000OsTests.Minix204_HardDisk_Ne2000_PingsTheTestGateway_On386` |
| 486 plain | red: the Bochs BIOS does not start (see the index) | `PcAtMinixBootTests.Minix_BootsFromTheFloppy_ToLogin_On486`, `PcAtMinixBootTests.Minix_BootsFromTheHardDisk_ToLogin_On486` |
| 486 CS4031 | green: from the floppy and from the hard disk | `PcAtCs4031BoardTests.AmiBios_BootsMinixFromThe144Floppy_ToLogin`, `PcAtMinixBootTests.Minix_BootsFromTheHardDisk_ToLogin_OnAmi486Board` |

Run for these pictures on 2026-11-18: `Minix_BootsFromTheFloppy_ToLogin`,
`Minix_BootsFromTheHardDisk_ToLogin`, `Minix204_HardDisk_Ne2000_PingsTheTestGateway_On386`, all
passed.

## Media

Free software. Official download: the release v1 of David Given's MINIX 2 repository,
<https://github.com/davidgiven/minix2/releases/tag/v1> (checked 2026-11-18: the release lists
`combo-1440kB.img.gz` and `hd-64MB.img.gz`). Unpack both (gzip) and rename them:

| File | Folder | From | Size | SHA-256 |
|---|---|---|---|---|
| `minix-2.0.4-1440kB.img` | `Media/Disks/` | `combo-1440kB.img.gz`, unpacked | 1 474 560 | `1fe04d26593954eb7b71b084029b35bd937b57641d63cff419c157f8384e8780` |
| `minix-2.0.4-64MB.img` | `Media/HardDisks/` | `hd-64MB.img.gz`, unpacked | 71 303 168 | `35ca2201d76f17d949538a667b7d1e0f8b0729ed71408ecb246f10fbfc4c8179` |

The RetroCore online media list offers Internet Archive item `minix-2.0-combo-1440kB`. Its
description there says MINIX 2.0, an older release than 2.0.4; it was not compared with the
file above and was not tried.

## BIOS settings

What to set in each board's BIOS setup for the disks on this page. Once a board has saved its
BIOS settings it keeps them when another disk is mounted, as a real board does, so they must
match the disk (the desktop app's status line says when they do not). How to open each
board's setup, and where the settings are kept, is in the [index](README.md#bios-settings-and-the-setup-programs).

| Board | Hard disk C: | Floppy drive A: | Boot order | Other |
|---|---|---|---|---|
| `pcat286` | type 29: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `minix-2.0.4-64MB.img` | 1.44 MB | A: then C: (this BIOS has no setting for it) | - |
| `pcat386` | type 28: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `minix-2.0.4-64MB.img` | 1.44 MB | A: then C: (this BIOS has no setting for it) | - |
| `pcat486-cs4031` | type 36: 1024 cylinders, 8 heads, 17 sectors (68 MB), for `minix-2.0.4-64MB.img`; Not Installed to start from the floppy only | 1.44 MB | C:, A: (the BIOS's default); A:, C: to start from the floppy while the hard disk is in C: | - |

The plain 486 (`pcat486`) starts no OS today (see the index); its BIOS has no setup program.

## Setups

| Setup | Board | What differs |
|---|---|---|
| MINIX 2.0.4 - floppy | `pcat286`, `pcat386`, `pcat486-cs4031` | the 1.44 MB floppy `minix-2.0.4-1440kB.img`, read-only; one setup per board, the same disk in each |
| MINIX 2.0.4 - hard disk | `pcat286`, `pcat386`, `pcat486-cs4031` | the installed disk `minix-2.0.4-64MB.img`; the same 68 MB disk is type 29 on the 286, type 28 on the 386 and type 36 on the CS4031 board (each BIOS has its own type list) |

How to pick a setup, how to reset its hard disk, and the list of all of them: [Setups](README.md#setups-every-one-by-board).

## Try it yourself

On the 386 board, from the floppy:

```
retrocore-cli --machine pcat386
machine.mount floppy minix-2.0.4-1440kB.img
```

The boot monitor waits at its menu; press `=` to start MINIX. Log in as `root` (no password).
The floppy runs from a RAM disk of 1440 KB, so the board needs at least that much memory
above 1 MB (the 386 has 4 MB by default).

From the hard disk: `machine.mount hdd <a copy of minix-2.0.4-64MB.img>` and no floppy. This
disk's monitor starts MINIX by itself.

On the 286 the same lines work with `--machine pcat286`. On the CS4031 board set the drives in
the BIOS setup first (see the index).

A login on a serial terminal: MINIX's hard disk runs a login on the first serial line;
`Minix_HardDisk_GetsALoginPromptOnASerialTerminal` attaches a terminal to COM1 and sees
`login:`. In the app, `console.attach` connects a serial port to a terminal (`console.list`
lists the ports).

## The hard disk

The hard disk is the ready-made `hd-64MB.img` of the same release, not built here. Installing
MINIX from the floppy onto a blank disk has not been tried (TODO.md).

## Drivers

Network (NE2000, default card in slot 2 at 300h, IRQ 9 on the AT). The test, on the hard disk:

1. Log in as root and write `/etc/inet.conf`: `echo 'eth0 DP8390 0 { default; };' > /etc/inet.conf`
2. `shutdown -h now` back to the boot monitor.
3. At the monitor: `DPETH0=300:9:0`, then `boot`.
4. Log in as root, start the TCP/IP server by hand: `inet &`
5. `ifconfig -h 10.0.2.15 -n 255.255.255.0; add_route -g 10.0.2.2; ping 10.0.2.2` prints
   "10.0.2.2 is alive".

In the test, 10.0.2.2 is a small answering program inside the test. With the app you need a
host network setting for the card, which was not tried with MINIX.

## Known problems

- The plain 486 does not start (BUGS.md, "PC/AT 486 with the Bochs BIOS does not boot").
- On a 286 with only 1 MB above the first megabyte, the floppy's RAM disk does not fit: the
  kernel starts and then runs out of memory (`PcAtMinixBootTests.Minix_Floppy_On286_StartsTheKernel_ThenRunsOutOfMemoryForTheRamDisk`, which expects exactly that).

## Pictures

![The boot monitor menu, from the floppy](images/minix-2.0.4/01-boot-monitor-floppy.png)
![login:, from the floppy](images/minix-2.0.4/02-login-floppy.png)
![login:, from the hard disk](images/minix-2.0.4/04-login-hard-disk.png)
![ping through the NE2000](images/minix-2.0.4/05-ne2000-ping.png)

The hard disk starts MINIX without showing the monitor menu, so there is no picture 03.
