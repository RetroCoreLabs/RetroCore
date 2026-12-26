# RetroCore.Chips.Mostek

Mostek timekeeper / NVRAM chip family — BCD real-time clock combined
with battery-backed NVRAM in a single DIP package. These parts appeared
in Sun-3 / Sun-4c / Sun-4m workstations, early SGI, DEC, and a wide
range of other 1980s-90s systems where a board needed both an RTC and
a few kilobytes of persistent configuration storage.

## Chips

- **MK48T02** — 2 KB NVRAM + RTC. Used in Sun-3 and early Sun-4c
  boards.
- **MK48T08** — 8 KB NVRAM + RTC, register-compatible superset of the
  MK48T02. Used in Sun-4c (SS1+/IPC/IPX/SLC/ELC) and Sun-4m
  (SS5/SS10/SS20/LX/Classic) workstations.

Both chips share the same RTC register layout in the top eight bytes
(seconds, minutes, hours, day-of-week, date, month, year, control).
BCD encoding, write/read-latch semantics via control register bits,
and the leap-year quirk match the Mostek datasheet exactly.

## IDPROM helper

The package also ships the Sun IDPROM blob format helper — the
32-byte identity record that lives at the top of every Sun NVRAM
(host ID, MAC address, machine type, manufacturing date, checksum).
This lets consuming machine packages mint a correct IDPROM at boot
without duplicating the layout.

## Consumers

- `RetroCore.Machines.Sun3` — MK48T02 on the Sun-3
  P4 / VME variants.
- `RetroCore.Machines.Sun4c` — MK48T08 on every Sun-4c
  configuration.
- `RetroCore.Machines.Sun4m` — MK48T08 with the QEMU
  CHRP environment-variable layout overlaid on top of the IDPROM.

## Get started

```csharp
using RetroCore.Chips.Mostek;

// Construct an MK48T08 (8 KB NVRAM + RTC).
Mostek48T08 nvram = new Mostek48T08();

// The chip implements IMemoryDevice — install it onto a bus window
// the same way as any other memory-mapped chip.
bus.InstallMemory(physBase, nvram);
```

See the [API reference](api/index.md) for the full surface area.

## References

- Mostek MK48T02 / MK48T08 datasheet (SGS-Thomson, later ST).
- QEMU `hw/timer/m48t59.c` — cross-reference for register semantics
  and the Sun NVRAM environment-variable layout.
- Sun NVRAM / IDPROM format — `sys/sun/idprom.h` in SunOS / NetBSD.
