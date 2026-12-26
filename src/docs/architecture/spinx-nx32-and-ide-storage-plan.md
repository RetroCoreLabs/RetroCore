# Spinx NX32 + IDE/CF storage — shared-component plan (Dragon + CoCo)

Status: **PLAN / analysis only — no code written yet.**
Audience: porting agents (human + LLM) wiring mass storage and RAM expansion
onto the Dragon 32/64 and the Tandy CoCo 1/2/3 machines.

This document answers two questions the user asked:

1. The Spinx NX32 adds RAM **and** mass storage — how do we model it so it can be
   **reused across Dragon 32/64 and CoCo 1/2/3** rather than baked into the
   Dragon package?
2. Is the **CF/IDE** interface a **shared component** or Dragon-specific?

It also records a correction discovered during analysis: the NX32 mass storage is
an **SD card over SPI (65SPI)**, *not* CF/IDE. CF/IDE on these machines is a
**separate** cartridge (Glenside / SuperIDE), and it is fully shared, not
Dragon-specific.

### Authoritative sources & cross-references

The per-machine storage surface is documented (honestly, with status) in the two
machine READMEs — treat those as the source of truth for "what works today":

- `src\Machines\DragonData\RetroCore.Machines.Dragon\README.md` — "Spinx NX32" section.
- `src\Machines\Tandy\RetroCore.Machines.Coco\README.md` — "Storage support" section.

This document is the **shared-component design plan** that those READMEs point at.
Reconciliation notes:

- **CF/IDE** is tracked as **Phase 8 of the CoCo family port plan** (the CoCo
  README's "plan Phase 8"); the phase numbers in §5 below are *local to this
  storage plan*, not that roadmap. The reusable core is the same either way:
  `Chips.ATA` task-file device (the CoCo README also names a `Devices.IDE`
  wrapper — final package split TBD in Phase 3/4 here).
- **DriveWire / becker** is pinned to **`$FF41` (status) / `$FF42` (data)** on the
  CoCo becker port; the Dragon targets the same transport. Shared, deferred.
- **WD179x floppy + HALT-mode handshake** is now **implemented on the CoCo**
  (`CocoDiskController`: `HALT = !DRQ && DSKREG b7`, `NMI = INTRQ && DSKREG b5`),
  on top of the shared `Chips.WesternDigital` FD179X core — the same core that
  carries the deferred-/INTRQ + RNF-on-empty-drive fix.
- RetroCore is clean-room **MIT**; XRoar (`nx32`, `-cart-becker`) and MAME
  (`coco_dwsock.cpp`, `coco_fdc.cpp`, `ide.cpp`) are **hardware references only**.

---

## 1. Corrected hardware facts

Verified against the XRoar source (`E:\Dev\Emulators\Dragon\xroar\src`) and the
FUZIX `platform-dragon-nx32` README. Cite these, do not re-guess.

### 1.1 Spinx NX32 cartridge = 512 KB RAM + 65SPI SD

| Function | Address | Notes | Source |
|---|---|---|---|
| RAM bank map-enable + select | `$FFBF` / `$FFBE` | addr bit0 = map on/off; data low nibble = bank 0-15 | `nx32.c` |
| SAM TY strobe (snoop) | `$FFDE` / `$FFDF` | TY=1 (all-RAM) suppresses the window | `nx32.c` |
| RAM window | `$8000-$FEFF` | `extmem[bank*0x8000 + (addr & 0x7FFF)]`, 16 × 32 KB | `nx32.c` |
| 65SPI controller | `$FF6C-$FF6F` | data / control-status / clock-div / slave-select | `spi65.c` |

- The 65SPI talks to an **SD card in SPI mode**: 512-byte sectors, 32-bit LBA,
  CMD17 (read single block) / CMD24 (write block), `0xFE` start token + 2 dummy
  CRC bytes (`spi_sdcard.c`). LBA maps straight to `image_offset = lba * 512`.
- The **MOOH** cartridge uses the **same `$FF6C` 65SPI + SD** but a *different*
  RAM-banking scheme (64 × 8 KB) (`mooh.c`). → the 65SPI+SD model is reused; the
  RAM banker is not.
- Optional **becker / DriveWire** (DriveWire-over-TCP) is an alternate storage
  transport, addressed in the cartridge's P2 select window (`nx32.c`, `becker.c`).
- FUZIX `dragon-nx32` boots from the SD image (or DriveWire). Boot device =
  `2048 + drive` (drive 1 = 2049).

> Correction vs. the user's initial "CF/IDE" description: XRoar's `nx32` cart
> models **only 512 KB RAM + 65SPI SD** — there are **no IDE task-file registers
> in the NX32**. The user's later message confirms: "512K RAM/ROM and SD/SPI
> interface card." We plan against SD/SPI for the NX32.

### 1.2 CF/IDE = a SEPARATE, SHARED cartridge (Glenside IDE)

The CF/IDE interface is the **Glenside IDE** cartridge (`idecart.c` + `ide.c`),
**not** part of the NX32. It is a standard parallel-ATA task-file interface:

| Register | Offset from `$FF50` | Address |
|---|---|---|
| Data (8-bit latched / 16-bit) | 0 / 9 | `$FF50` / `$FF59` latch |
| Error (R) / Feature (W) | 1 | `$FF51` |
| Sector count | 2 | `$FF52` |
| LBA0 / sector | 3 | `$FF53` |
| LBA1 / cyl-low | 4 | `$FF54` |
| LBA2 / cyl-high | 5 | `$FF55` |
| Device/Head / LBA3 + LBA-mode | 6 | `$FF56` |
| Status (R) / Command (W) | 7 | `$FF57` |
| Alt-status (R) / Device-control (W) | 8 | `$FF58` |

- 512-byte sectors, 28-bit LBA or CHS, 8-bit (latched) or 16-bit data port
  (`ide.c`). XRoar's `-load-hd0` is backed by this IDE model, with a 2-sector
  header (magic + IDENTIFY) before user data.
- **Origin: CoCo/Dragon products** — the **Glenside IDE** and the **SuperIDE**
  carts are both ATA-1 task-file interfaces on the same `$FFxx` cartridge bus,
  identical on CoCo and Dragon. So the CF/IDE interface is **inherently
  machine-agnostic**.

**Answer to the user's question:** the CF/IDE is **shared, not Dragon-specific.**
Its reusable core is a generic **ATA-1 task-file device** (the state machine +
block I/O), useful to *any* machine — Dragon (Glenside), CoCo (SuperIDE /
HDB-DOS / NitrOS-9), and even a future x86 IDE. Only thin per-cartridge/per-machine
address wrappers differ. This matches the CoCo README's "reusable ATA-1 task-file
controller (`Chips.ATA` / `Devices.IDE`)" call-out.

---

## 2. What already exists in RetroCore (reuse map)

| Component | Location | Reusable? |
|---|---|---|
| NX32 512 KB RAM banking | `Machines.Dragon/src/Cartridge/Nx32Expansion.cs` (`IMemoryIntercept`) | ✅ logic is machine-agnostic; **promote to a shared package** |
| Pre-overlay banked-memory hook | `SystemBus/src/IMemoryIntercept.cs` + `SystemBus.SetMemoryIntercept` | ✅ as-is |
| Expansion-card abstraction | `Machines.Base` — `IExpansionPort`, `IExpansionCard`, `IExpansionHost`, `DefaultExpansionHost` | ✅ as-is (Dragon + CoCo) |
| Cartridge wiring pattern | `Machines.Dragon/src/Cartridge/DragonDosCartridge.cs` | ✅ template |
| Block-I/O storage callbacks | `Machines.Base` storage callbacks + `MachineBase.AddController` + `StorageManager` | ✅ as-is |
| Floppy controller storage pattern | `Chips.WesternDigital/src/Floppy/FD179X/WD17XXFDC.cs` | ✅ template (IIODevice/IMemoryDevice + IStorageCallbackReceiver) |
| MFM HDC | `Chips.WesternDigital/src/HardDrive/WD1010/WD1010HDC.cs` | ⚠️ ST-506/MFM, **not ATA** — not a CF/IDE substitute |
| **Generic ATA/CF device** | — | ❌ **does not exist; must be written** |
| **65SPI controller + SPI SD card** | — | ❌ **does not exist; must be written** |
| CoCo cartridge slot (CoCo 1/2) | `Machines.Coco/src/Coco12MachineBase.cs` | ❌ deferred ("Phase 2") — must be added before any CoCo cart |
| CoCo3 banked RAM (GIME) | `Machines.Coco/src/Gime/*` | RAM expansion N/A on CoCo3 (GIME already owns 512 KB) |

Net new code: (a) a **65SPI + SPI-SD** model, (b) a **generic ATA/CF** model,
(c) thin cartridge wrappers, (d) a CoCo cartridge-slot host.

---

## 3. Proposed architecture

Three independent, separately-shippable storage building blocks plus thin
per-machine cartridge wrappers. Nothing storage-related stays Dragon-specific.

```
Chips / device tier (shared, machine-agnostic)
├─ RetroCore.Chips.Spinx        (NEW)
│   ├─ Nx32RamExpansion      : IMemoryIntercept   (512 KB banker; promoted from Dragon)
│   ├─ Spi65Controller       : IMemoryDevice       ($FF6C 4-reg 65SPI engine)
│   └─ SpiSdCard             : IStorageCallbackReceiver (SD-in-SPI; block I/O to StorageManager)
│
├─ RetroCore.Chips.ATA          (NEW)   ← shared CF/IDE
│   ├─ AtaDevice             : IStorageCallbackReceiver (task-file state machine, LBA/CHS, IDENTIFY)
│   └─ AtaTaskFile (regs enum, [ChipRegisterMap])
│
Machine tier (thin wrappers; address + interrupt wiring per machine)
├─ Machines.Dragon/src/Cartridge/SpinxNx32Cartridge.cs   : IExpansionCard
├─ Machines.Dragon/src/Cartridge/GlensideIdeCartridge.cs : IExpansionCard  ($FF50 ATA)
├─ Machines.Coco/src/Cartridge/SpinxNx32Cartridge.cs     : IExpansionCard
└─ Machines.Coco/src/Cartridge/GlensideIdeCartridge.cs   : IExpansionCard
```

Design notes / decisions:

- **Generic ATA/CF lives in its own `Chips.ATA` package**, not in `Chips.Spinx`
  and not in any machine. The ATA task-file device is a universal interface
  (Glenside on Dragon/CoCo today; other machines later). The cartridge wrapper
  only maps the 8/9 task-file bytes into the machine's `$FFxx` page and routes any
  interrupt. This is the direct, structural answer to "make CF/IDE a shared
  component."
- **65SPI + SPI-SD lives in `Chips.Spinx`** alongside the NX32 RAM banker because
  they are the Spinx/MOOH family's parts. The 65SPI engine and the SD model are
  written as *separate* classes so MOOH (different RAM banker, same 65SPI+SD) can
  reuse them.
- **Promote `Nx32Expansion`** from `Machines.Dragon` into `Chips.Spinx`
  (`Nx32RamExpansion`). Dragon keeps a thin `SpinxNx32Cartridge` that installs it.
  Move the existing 12 `Nx32ExpansionTests` with it. `Chips.Spinx` will need a
  reference to `Emulation.SystemBus` for `IMemoryIntercept` (acceptable — it is a
  low-level package; mirrors how chips depend on `Abstractions`).
- **Storage** for both SD and ATA goes through the existing `StorageManager`
  block-I/O callbacks via `MachineBase.AddController(id, device)` — same path the
  WD17XX floppy uses. Controller IDs e.g. `sd0`, `ide0`. The 20 MB FUZIX
  `disk.img` mounts as the `sd0` SD image (512-byte LBA).
- **becker / DriveWire**: defer. It is an alternate transport; the SD path is
  enough to boot FUZIX and is fully local. Revisit only if a DriveWire-only image
  must run.
- **I/O attach style**: use `IMemoryDevice` (address-range) for both the 65SPI
  window and the ATA task-file window — consistent with `CocoDiskController` and
  the DragonDOS controller, which are memory-mapped in the `$FFxx` page (not
  port-mapped `IIODevice`).

---

## 4. CoCo-specific considerations

- **CoCo 1/2**: hardware-equivalent to the Dragon for the cartridge bus, SAM, and
  `$FFxx` I/O page — the same `SpinxNx32Cartridge` / `GlensideIdeCartridge` work,
  **but** `Coco12MachineBase` has **no cartridge-slot host yet** (deferred). A
  prerequisite is wiring a `DefaultExpansionHost` into the CoCo 1/2 machine
  (FIRQ/NMI routing mirrors the Dragon). Until then, CoCo carts cannot attach.
- **CoCo 3**: the GIME (TCC1014) already owns 512 KB as banked RAM, so the **NX32
  RAM banker is redundant/conflicting** on CoCo3 — do **not** install it there.
  The SD or IDE *storage* could still attach on CoCo3 if ever wanted, but FUZIX's
  CoCo3 target is a different platform and is out of scope here.
- Recommended reach: **Dragon 32/64 + CoCo 1/2** for the NX32 (RAM + SD). CF/IDE
  (Glenside) is independently attachable to Dragon + CoCo 1/2/3 (it does not touch
  RAM banking, so no GIME conflict).

---

## 5. Phased implementation plan

Each phase is independently testable; do not mark a phase done without green unit
tests.

**Phase 0 — Promote NX32 RAM (no behaviour change)**
- Create `Chips.Spinx`; move `Nx32Expansion` → `Nx32RamExpansion` and its tests.
- Dragon references `Chips.Spinx`; replace the inline field with a thin
  `SpinxNx32Cartridge` (or keep `SetMemoryIntercept` directly for now).
- Gate: all existing Dragon + NX32 tests still green.

**Phase 1 — 65SPI + SPI-SD core**
- `Spi65Controller` (`$FF6C` 4 regs) + `SpiSdCard` (CMD0/8/17/24, 512-byte LBA).
- Back the SD card with `StorageManager` block I/O (`AddController("sd0", …)`).
- Unit tests: register reads/writes, a CMD17 single-block read returning known
  bytes from a mounted image, CMD24 write round-trip.

**Phase 2 — Wire Spinx NX32 storage into the Dragon**
- `SpinxNx32Cartridge` installs RAM banker + `Spi65Controller` + `SpiSdCard`.
- `start-dragon64-nx32.bat` mounts `disk.img` as `sd0`.
- Goal: FUZIX `dragon-nx32` boots from the SD image (verify the SDBOOT / loader
  path and the boot-device 2048+drive numbering). **Booting is the acceptance
  test; do not claim "done" before a verified FUZIX banner / shell.**

**Phase 3 — Generic ATA/CF (`Chips.ATA`)**
- `AtaDevice` task-file state machine: IDENTIFY, READ/WRITE SECTOR(S), LBA28 +
  CHS, 8-bit latched and 16-bit data port; 2-sector image header to match the
  Glenside/XRoar image layout (or document divergence).
- Unit tests against an XRoar-made `disk.img` header + IDENTIFY.

**Phase 4 — Glenside IDE cartridge wrappers**
- `GlensideIdeCartridge` (`$FF50-$FF58`) for Dragon **and** CoCo (shared device,
  per-machine address/interrupt wiring).

**Phase 5 — CoCo cartridge-slot host**
- Add `DefaultExpansionHost` wiring to `Coco12MachineBase`; attach
  `SpinxNx32Cartridge` / `GlensideIdeCartridge` on CoCo 1/2.

---

## 6. Open questions / risks (flag, do not assume)

- **FUZIX loader path**: the SDBOOT loader (`exec 3584`) and DECB `fuzix.bin`
  staging into bank 0 must be reproduced or pre-staged. Unverified whether our
  ROM set + loader can reach the FUZIX entry without DriveWire. Verify before
  promising an SD-only boot.
- **SD vs becker**: the user's XRoar example used `-cart-becker`. If the only
  ready-made images target DriveWire, an SD-only boot may need a different image
  or a becker implementation after all.
- **ATA image header**: XRoar's IDE prepends magic + IDENTIFY (2 sectors). A raw
  CF image without that header needs either synthesis on mount or a header-less
  mode. Decide and document.
- **Sector size**: FUZIX `filesys.img` is described as 256-byte-block; the SD/ATA
  hardware is 512-byte. Confirm whether FUZIX does 256→512 in software (likely)
  vs. a hardware expectation.
- **`Chips.Spinx` → `SystemBus` dependency** for `IMemoryIntercept`: acceptable,
  but confirm it does not create a cycle with how other chip packages are layered.

---

## 7. TL;DR

- **NX32 = 512 KB RAM + 65SPI SD** (not CF/IDE). Model the RAM banker, a 65SPI
  engine, and an SPI SD card — the latter two are shared with MOOH.
- **CF/IDE is a SHARED component**, not Dragon-specific: it is the Glenside IDE
  cartridge, a generic ATA/CF task-file device that belongs in its own
  `Chips.ATA` package and attaches to Dragon **and** CoCo (and beyond).
- Put shared device logic in **`Chips.Spinx`** (RAM + 65SPI + SD) and
  **`Chips.ATA`** (generic CF/IDE); keep only thin `IExpansionCard` wrappers in
  the Dragon and CoCo machine packages. Nothing storage-related stays
  Dragon-specific.
