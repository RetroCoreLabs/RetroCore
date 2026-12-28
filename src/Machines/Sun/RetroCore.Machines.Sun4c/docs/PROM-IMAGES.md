# Sun-4c PROM images

This package needs PROM byte arrays to boot any variant. Without a real
PROM, the machine constructs cleanly (every smoke test passes) but
nothing fetches at `0xF6000000` because the region is filled with the
`0xFF` placeholder allocated by `Sun4cMachine.BuildBundle()`.

## What we have on master

| File | Origin | Size | Real variant | Used by legacy as |
|---|---|---|---|---|
| `Emulated.Machines/Sun/Sun4/ROMChips/525-1108-05_1.3_ver_4.bin` | MAME ROM set `sun4_65` (OBP 1.3) | 128 KB | **SPARCstation 1+** | fallback for both SS1+ and SS2 |
| `ss2-29.rom` (media root `Machines/Sun4c/ROMs`, not in the repo) | an archive file `ss2_v2.9.zip` → `SS2-29.ROM` (which archive: the private store's Sun-4c PROM sources page); SHA1 `EF26AFAFA2800B8E2E5E994B3A76CA17CE1314B1` | 256 KB | **SPARCstation 2**, OBP 2.9 (image contains "SPARCstation 2" and "sun4c-micro-tlb") | first choice for SS2 |
| `ipx-29.rom` (media root, not in the repo) | the same archive, `ssipx_v2.9.zip` → `IPX-29.ROM`; SHA1 `7D8832FEA8E299B89E6EC7137FCDE497673C14F8` | 256 KB | **SPARCstation IPX**, OBP 2.9 (image contains "SPARCstation IPX") | not used by legacy; `ipx` configId loads it |
| `ss1v29.rom` (media root, not in the repo) | same archive, `ss1_v2.9.zip` → `SS1V29.ROM`; SHA1 `5E95835F1090EA94859BD005757F0E7B5E86181B` | 128 KB | SPARCstation 1, OBP 2.9 **per the archive README only** — no readable model string in the image, not yet checked by a boot | first choice for SS1 |
| `ipc.bin` (media root `Machines/Sun4c/ROMs`, not in the repo) | a collection of SPARC PROM images (which one: the private store's Sun-4c PROM sources page); SHA1 `277936D32D168B74816AE80639A02A1B635B0700` | 128 KB | **SPARCstation IPC** (Forthmacs OpenBoot, prints "SPARCstation IPC") | not used by legacy; `ipc` configId loads it |

The other images in that collection and in a second one like it are Sun-4m or 512 KB parts, not
Sun-4c. Neither has `ss2-29.rom`; the archive named above does. That archive also
has an IPC OBP 2.9 image (`4.40_v2.9.zip`, 256 KB, SHA1 `D86D9E958017B3FECDF510D728A3E46A0CE3281D`),
not saved because the IPC entry expects a 128 KB part.

The legacy `Emulated.Machines/Sun/Sun4/MachineSun4.cs` (lines 444-445)
declares the fallback chain:

```csharp
private static readonly string[] SS1_ROM_NAMES = { "ss1v29.rom", "525-1108-05_1.3_ver_4.bin" };
private static readonly string[] SS2_ROM_NAMES = { "ss2-29.rom", "525-1108-05_1.3_ver_4.bin" };
```

So the legacy emulator's claim that **SS2 reaches `post_main_init` at
`0xFFE819A8`** is actually **"SS2 hardware config + the SS1+ PROM image
reaches that VA"**. `0xFFE819A8` is an address in the SS1+ PROM itself, file
offset `0x019A8` (decoded from the file 2026-10-29): the reset vector jumps to
the cold path at `0xFFE90A7C`, which writes PSR and WIM and then makes the PROM's
only call to it, at `0xFFE90AC4`. No MMU register is written before that call,
and the machine is still in boot state, so the fetch goes to the EPROM. The SS2
PROM (`ss2-29.rom`) has no call to that address. Earlier text here said the
kernel's MMU translations made the address; that was wrong.

## SBus framebuffer card PROMs

A real SBus card carries its own FCode PROM at card offset 0. The boot PROM reads it to learn
what the card is and how to draw on it; without one it prints "Unknown device in Sbus slot#1" and
uses ttya. The machine's `display` option picks the card in slot 1 (`--display=cgsix`), and the
card PROM is looked for in the same `Machines/Sun4c/ROMs` folder as the boot PROM.

| File (media root `Machines/Sun4c/ROMs`, not in the repo) | Card | Where to find it | SHA1 | Size | State |
|---|---|---|---|---|---|
| `sunw,501-2253.bin` | TurboGX+ (cgsix family), Sun 501-2253, FCode "TurboGX 2.0" | a file `sun-tgx+.bin` (from where: the private store's Sun-4c PROM sources page; no licence stated there); the same SHA1 is the one MAME lists for `sunw,501-2253.bin` in its `sbus_turbogxp` set | `721FC378D4B952B5CBB271E16BD67BC02439EFDC` | 32 KB | in the media folder since 2026-10-29; used by the cgsix |
| `sunw,501-2325.bin` | TurboGX (cgsix family), Sun 501-2325 | not found as a single file; MAME lists it in its `sbus_turbogx` set, and The Machine Emulator's Ultra 1 set-up page names it | `E4A51D78E199CD57F2FCB9D45B25DFAE2BD537E4` | 32 KB | not on disk |
| `sunw,501-1415.bin` | cgthree, Sun 501-1415, FCode `@(#)cg3.fth 1.2 89/02/24` | MAME's `cgthree` ROM set (file `sunw,501-1415.bin` inside; from where: the private store's Sun-4c PROM sources page) | `9BEF98B2784B6E70167337BB27CD07952B348B5A` (checked on the downloaded file) | 2 KB | in the media folder since 2026-10-29; used by the cgthree since 2026-12-28 |
| bwtwo 525-1081-01 / 525-1124-01 | bwtwo | MAME's `sbus_bwtwo` set lists both as BIOS choices | (not noted) | | not on disk |

The checksums of the files that are not on disk come from MAME's ROM listings, read as a
catalogue of what exists. They are not checked against a file here.

What each boot PROM does with the TurboGX+ PROM (2026-10-29, `Sun4cDisplayCardTests`, run by name):

- SPARCstation 1+ (ROM Rev. 1.3): reads the card PROM, then stops with "Unimplemented FCode token
  before address ffd1c25d". The byte there is 0xCA (`external-token`, card offset 0x25C), which
  this OpenBoot does not have. This FCode needs a newer OpenBoot.
- SS1, SS2, IPX (OpenBoot 2.9): "Probing /sbus@1,f8000000 at 1,0 cgsix", then the FCode draws the
  probe lines, the Sun logo and the banner on the card. The pictures are in
  [`../screenshots/`](https://github.com/RetroCoreLabs/RetroCore/tree/main/src/Machines/Sun/RetroCore.Machines.Sun4c/screenshots), written by the boot tests when the frame passes.
- IPC (ROM Rev. 1.6) with slot 1 empty: the boot PROM carries the driver of the bwtwo on its board
  ("SUNW,bwtwo", "SUNW,501-1561", at 0x1C5C in the file) and draws the banner there.
- IPX with slot 1 empty: the GX on the board at slot 3 has no card PROM. The IPX boot PROM carries
  its driver (`@(#)cg6.fth 3.4 91/01/08`), probes "at 3,0 cgsix" and draws the banner there.

The card layout the cgsix uses (RAMDAC 0x200000, FHC/THC 0x300000, FBC/TEC 0x700000, frame
buffer 0x800000, PROM 0, 32 KB) is read from this FCode's own `map-slot` words. The IPX boot PROM
drives its on-board GX at the same offsets in slot 3 (THC at 0xFE301000).

The cgthree card's FCode (`s4video-map`, decoded from the bytes at 0xC0 to 0xE3) maps a
0x20-byte DAC and control window at 0x400000 and the frame buffer at 0x800000, and says
1152x900 (`hres` 0x480, `vres` 0x384).

With this PROM the SS1, SS1+ and SS2 draw their banner on the cgthree (2026-12-28).

The bwtwo driver in `ipc.bin` maps the same 0x20-byte window at 0x400000 and the frame buffer at
0x800000. It reads the monitor sense at register 0x11 and writes registers 0x10 and 0x14 to 0x1F.

## What's missing

| File | Real variant | Where to find it | Notes |
|---|---|---|---|
| ELC / SLC | per-model OBPs | MAME ROM sets `sun4_25`, `sun4_20` | Not found yet. (IPC, IPX, SS1, SS2: above.) |

## Regression-gate decision

The Sun-4c machine port briefing
(`src/docs/architecture/sun4c-machine-port-briefing.md`) declares **SS2** as
the regression target with `post_main_init = 0xFFE819A8`. That choice
followed the legacy emulator's default. But since the legacy is
actually running SS2 hardware with the SS1+ PROM image, the
regression-gate variant decision is now:

- **Primary regression: SPARCstation 1+** (`"ss1+"` configId). We
  have the genuine SPARCstation 1+ PROM. The boot-to-POST anchor
  address is the briefing's `0xFFE819A8`, which is the SS1+ PROM's own
  (see above); `Sun4cSS1PlusBootTests.SS1Plus_Boot_ReachesPostMainInit`
  checks the PC reaches it.
- **Secondary target: SS2 hardware + SS1+ PROM**. Mirrors the legacy
  emulator's current setup. Useful for cross-checking the legacy's
  reachable milestone, but not the cleanest gate.
- **Future: real SS2**. `ss2-29.rom` is now in the media folder
  (see above). Once the SS2 boots with it, decide
  whether the primary gate moves to SS2. The `0xFFE819A8` anchor does not
  apply to it.

## What still needs to be done

1. **`Sun4cMachine` PROM-loader constructor.** Today the machine
   allocates a `0xFF` placeholder. Needs an overload that accepts a
   `byte[]` PROM image and copies it into the placeholder before
   `Build()`. Skeleton:

   ```csharp
   public Sun4cMachine(string configId, byte[] promImage)
   {
       // ... construct via BuildBundle ...
       // After bundle.PromData is allocated, copy promImage into it
       // (length-clipped — short PROMs leave the tail at 0xFF for
       // address mirroring on real silicon).
   }
   ```

2. **Path-resolver lookup**. `[MediaDirectory(Firmware)]` on
   `Sun4cMachine` declares where host code looks for PROM files. The
   variant table (`Sun4cMachineConfig.ForVariant`) needs per-variant
   PROM filename hints (`ss1v29.rom`, `ss2-29.rom`, etc.) the
   resolver can probe with the legacy fallback chain.

3. **SS1+ `post_main_init` address**: found, `0xFFE819A8` (2026-10-29, above).
   `Sun4cSS1PlusBootTests.SS1Plus_Boot_ReachesPostMainInit` runs on `"ss1+"`
   and is no longer `[Ignore]`'d. The name `post_main_init` is only the legacy
   label; nothing in the PROM confirms it.

## Why this isn't blocking the rest of the Sun-4c port

Every device the briefing names is wired into `Sun4cMachine`
(`MmuChip`, `Nvram`, `InterruptRegister`, `SystemEnable`, `AuxIO`,
`CounterTimer`, `EspBoard`, `DisplayChip`, `SccConsole`, `SccKeyboard`).
The MMU's Translator hook toggles correctly with NOTBOOT. The
machine's 129-test suite passes. The boot test is the *only* gate that
needs the PROM bytes — everything else can advance.

When the SS1+ boot test lands and is green, the briefing's step 6 is
complete. When `ss2-29.rom` becomes available later, SS2 joins as a
second regression target without disturbing SS1+.
