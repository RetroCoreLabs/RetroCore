# TODO: two screens on a Sun machine

**Next:** decide which machine gets two screens first: a VME Sun-3 (3/160 or 3/260) with a
bwtwo plus a cgtwo, or a later Sun-4 with two SBus cards.

The Sun-3/60 that RetroCore emulates shows one screen. The `display=both` setting, which put a
cgtwo next to the bwtwo, was removed on 2026-10-26 because the 3/60 cannot hold a cgtwo. This
file says what two screens need and which Sun machines can have them.

## Why the 3/60 cannot do bwtwo plus cgtwo

| Fact | Source |
|---|---|
| The 3/50 and 3/60 are the only Sun-3 machines without a VME bus | SunOS 4.1.3 `sys/sun3/mem.c`, line 62: "SUN3_50 & SUN3_60 are the only Sun-3 machines w/o VMEbus" |
| The cgtwo is a VME card: 24-bit addresses, 16-bit data, at `0x400000` | SunOS `conf.common/master`: `cgtwo0 at vme24d16 ? csr 0x400000 priority 4 vector cgtwointr 0xa8` |
| The kernel reaches `vme24d16` through page type VME_D16 at `0xFF000000` + the card address | SunOS `sys/sun3/autoconf.c`, lines 311 to 313 |
| The PROM monitor puts the colour card at `0xFF400000`, page type VME16 | SunOS PROM monitor source `stand/mon/sun3/cpu.map.h`, lines 180 to 181 (`VME_COLOR_PHYS`) |

So on a 3/60 no address exists where a cgtwo could answer. The old setting placed one on the
on-board memory bus instead, which no real 3/60 has.

## What the 3/60 does have

From `stand/mon/sun3/cpu.map.h` (the 3/60, called SUN3F there) and the SunOS `master` file:

- the on-board bwtwo at `0xFF000000` (`bwtwo0 at obmem 7 csr 0xff000000 priority 4`);
- the P4 connector, which takes one colour card. The CG4 colour map is at `0xFF200000`, the P4
  register at `0xFF300000`, the black-and-white overlay at `0xFF400000`, the overlay enable at
  `0xFF600000`, and the colour memory at `0xFF800000`. The `master` file lists
  `cgfour0 at obmem 7 csr 0xff300000 priority 4`, and `bwtwo1` at `0xff300000` for the overlay;
- a "3/60 plug-in" entry in `master` with a cgfour0 and bwtwo1 at `0xff400000`.

**Not verified:** whether a real 3/60 drives the on-board bwtwo and a P4 colour card at the
same time, on two monitors. The `master` file lists both devices, which shows the kernel can
know about both, not that the hardware has two video outputs working together. Before
building a "bwtwo plus CG4" mode on the 3/60, find this in the Sun-3/60 hardware manual or
the field engineer handbook. Without that source it stays out.

## Sun machines that can have two screens

| Machine | Bus for the second card | Status in RetroCore |
|---|---|---|
| Sun-3/75, 3/110, 3/140, 3/160, 3/260 | VME | Configurations exist in `Sun3MachineConfig.cs` with `hasVmeSlots: true`. **Not verified that any of them boots**: each needs its own boot PROM, and none has been tried. |
| Sun-3/50, 3/60 | none | One screen. See the section above. |
| Sun-4 (the VME SPARC machines, for example 4/110, 4/2xx, 4/3xx) | VME | Not emulated. Planned. |
| Sun-4c (SPARCstation 1, 2, IPC, IPX) | SBus | Package exists. **Not verified** how many framebuffers its SunOS takes or how SunView uses two. |
| Sun-4m (SPARCstation 10, 20) | SBus | Package exists, one cgthree today. Same open question. |

The Sun-4 and SBus rows are from general knowledge of the machines, **not checked against a
Sun manual yet**. Check each one before it is built.

## What the emulator needs, for any of these machines

1. A real second bus slot: the VME_D16 page space on a VME Sun-3 (it exists today, but it only
   raises a bus error for every address), or an SBus slot.
2. The card at the address the PROM and the kernel probe: the cgtwo at VME `0x400000` with
   vector `0xa8` at level 4, as `master` gives it.
3. The card's interrupt wired to the machine, the way the CG4 retrace interrupt was wired on
   2026-10-26 (BUGS.md, colour-card interrupts).
4. The machine declared as `IMultiDisplayMachine`, so the host shows each screen as a tab or a
   window of its own (the `screens` option). The C128 already works this way.
5. A boot test that proves both screens get pixels, the way
   `Sun3_60_SunosCgFourColormapTraceTests` proves the CG4 colours.

## How to pick the console screen

The PROM writes its console to one screen only. On a Sun-3 the EEPROM console byte chooses
it. The `display` option already patches that byte; a two-screen machine needs a value that
keeps both cards and says which one is the console.
