## Two kinds of drive

| Kind | In the window | What it does |
|---|---|---|
| `1541`, `1571`, `1581` | "(HLE)" | loads and saves files, at once. It cannot run code that a program sends to the drive |
| `lle1541`, `lle1571`, `lle1581` | "(genuine ROM / LLE)" | runs the ROM of the drive, at the speed of the real drive. For GEOS, fast loaders and copy protection |

A new machine has one drive of the first kind, on device 8.

The second kind needs a ROM file in the RetroCore data folder:

| Drive | File | Bytes | MD5 of the tested file |
|---|---|---|---|
| 1541 | `Drives/1541/ROMs/1541-II.251968-03.bin` | 16,384 | `ada295382a1f2df772a7e5c5c6f34215` |
| 1571 | `Drives/1571/ROMs/1571-rom.310654-05.bin` | 32,768 | `dae964d64b7843ff86c008d396dda208` |
| 1581 | `Drives/1581/ROMs/1581-rom.318045-02.bin` | 32,768 | `6a82f92aea2a3afa190fe32d565f39e7` |

## Attach a drive and put a disk in

In the window: menu Machine, "IEC Devices...". Choose the kind and the device number, press "Attach", then "Mount...".

In the console. Unit 0 is device 8, unit 1 is device 9:

```
machine.iec.list
machine.iec.attach 8 lle1541
machine.mount drive "disk.d64" --unit 0
```

Take a drive away:

```
machine.iec.detach 9
```

- Attach only the drives you need. Some fast loaders wait for ever when a second drive answers.
- A `.d64` disk is for the 1541 and 1571, `.d71` for the 1571, `.d81` for the 1581.
- A folder of this computer can be a disk: "Folder..." in the "Disks" window. Its files are listed by `LOAD"$",8`.

## BASIC commands for disks

| Command | What it does |
|---|---|
| `LOAD"$",8` then `LIST` | list the disk |
| `LOAD"NAME",8` then `RUN` | load and start a BASIC program |
| `LOAD"*",8,1` | load the first program to its own address |
| `SAVE"NAME",8` | save the BASIC program |

`LOAD"$",8,1` fills the screen with garbage, as on the real machine.
