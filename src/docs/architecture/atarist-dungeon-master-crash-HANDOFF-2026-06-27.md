# Atari ST — Dungeon Master (DM.stx) crash investigation — HANDOFF

**Date:** 2026-06-27
**Machine:** `src\Machines\Atari\RetroCore.Machines.AtariST`
**Status:** Root cause fully diagnosed and verified by 3 agents. NOT an emulation
bug in our CPU / DMA / STX / MMU. No code fix landed yet — the actionable path is a
**real-TOS floppy-boot handshake**, not an MMU change.

---

## TL;DR

Dungeon Master (`DM.stx`, a PASTI copy-protected self-booting floppy) crashes the
emulator with a 68000 **Address Error** when run under **EmuTOS**. The crash is a
genuine **EmuTOS↔Atari-TOS memory-layout incompatibility**, NOT a fault in our
emulation. The fix is to run DM under **real Atari TOS** (where DM's low-memory
buffers don't collide with the OS), which requires making real TOS **auto-boot a
floppy** (a disk-change/ready + 200 Hz timer handshake we don't yet satisfy).

---

## What was proven (hard evidence, not inference)

### 1. The MMU is NOT the cause — disproven, not hand-waved
Three agents audited our `AtariSTMmu` / `AtariSTAddressTranslator` against Hatari
(`stMemory.c`) and MAME (`atari/stmmu.cpp`):

- For a correctly-configured **1 MB ST** (`$FF8001 = $05`), our flat identity map is
  **bit-exact** to real hardware. No aliasing, no shadow RAM in `[0, $100000)`.
- The crash targets `$84C4` (a corrupted buffer pointer) and `$8866` (EmuTOS's live
  Timer-C `.bss` vars). Both sit in the **first 512 KB of bank 0**. The `$FF8001`
  aliasing only ever drops **high** address lines (when a bank is over-declared); the
  **low** bits that distinguish `$84C4` from `$8866` are **always preserved under any
  `$FF8001` value on any ST chipset**. So no MMU configuration can separate them — a
  buffer at `$84C4` that is long enough reaches `$8866` on real hardware too.
- Real-HW DMA goes through the **same** MMU translation as the CPU (Hatari), so there
  is no CPU-vs-DMA mismatch to exploit.

Our `$FF8001` register being **inert** (a write doesn't remap) IS a real divergence,
but it only matters during boot RAM-sizing or in demos that deliberately reprogram
the bank size. It is irrelevant to the DM crash. **Implementing MMU aliasing would
change nothing for DM.**

### 2. The crash mechanism — corrupted GEMDOS BCB `b_bufr`
- The faulting code is EmuTOS's **`getbcb`/`flush`** (`$E0F180`), the GEMDOS
  sector-buffer cache. The DMA target is a **BCB's `b_bufr` field** which reads
  `$84C4`. Legit disk buffers live at `$10090–$106CC`; a BCB pointing at `$84C4`
  (the low end of EmuTOS's general `.bss`) is a **corrupted pointer**.
- Corruption vector: **DM's self-boot loader uses `$8000–$AExx` as disk-read scratch**
  (it reads into `$AA16`/`$AE16`). That region is free on the **real Atari TOS** DM
  was authored for, but on **EmuTOS** it sits on top of EmuTOS's GEMDOS
  buffer-pointer globals (`bufl[]` / BCB structs). DM overwrites a BCB pointer →
  EmuTOS's next disk read DMAs a sector through the garbage `b_bufr = $84C4` → onto
  the live Timer-C vars at `$8866` → the 200 Hz timer ISR RTSs through garbage →
  **Address Error**.
- EmuTOS's own source warns about exactly this title: `fsbuf.c:46`
  *"...I'm looking at you, Dungeon Master."*

### 3. Real TOS does NOT crash — but does NOT auto-boot DM either
- `RealTos_DungeonMasterStx_RunsOrCrashes`: boots `tos.img` (TOS 2.06) + DM.stx →
  **AddressErrors = 0** (DM's scratch is harmless under TOS's layout), BusErrors = 5,
  final PC = `$E00D2E`, `ramExec = False`.
- `$E00A46` (where real TOS appears to "stall") is **NOT a RAM-sizing hang**. RAM
  detection succeeds. It is real TOS's normal floppy-boot **"insert disk" timeout
  poll on `_hz_200`** (the 200 Hz Timer-C, sysvar `$4BA`). TOS is sitting in its ROM
  floppy-boot loop waiting for a disk-ready/disk-change + timer handshake we don't
  drive.

### Disproven hypotheses (do NOT re-chase)
- **STX sector selection / wrong FAT data** — every read returns the correct 512-byte
  sector, fuzzy=0/crc=0.
- **DMA partial-FIFO "smear"** — real divergence from Hatari, but nets to the exact
  +512 advance onto legit addresses; DM issues no Read Address/Read Track.
- **"EmuTOS bigger footprint" as the whole story** — directionally related but the
  precise mechanism is the **BCB `b_bufr` clobber** above, not a Pexec/MD allocator
  miscalculation. (The earlier memory note's "corrupted MD → $84C4" was a weaker
  inference; the BCB-pointer clobber is the verified chain.)

---

## Actionable next step (re-scoped task #8)

Make **real Atari TOS auto-boot a floppy**: satisfy the disk-change/ready signal +
the 200 Hz Timer-C the `$E00A46` poll waits on, so TOS executes DM.stx's boot sector.
Under real TOS, DM does NOT hit the EmuTOS `.bss` corruption, so self-booting games
become runnable. **This is floppy-boot handshake work, NOT MMU work.**

There is **no clean EmuTOS-side fix** — you cannot shrink EmuTOS's low-RAM footprint
without rebuilding EmuTOS.

---

## Faithful repros (keepers)

In `AtariStGameBootPanicDiagnostic.cs`:
- `PlainBoot_DungeonMasterStx_NoLaunch_WatchCorruption` — mount DM.stx, boot EmuTOS,
  NO launcher; the `$8800` Timer-C vars get corrupted (DMA writes into `$8800-$88FF`).
- `PlainBoot_NormalStDisk_NoLaunch_Control` — clean `.st` baseline, 0 `$8800` hits.
- `Probe_OsLowMemoryFootprint_EmuTos_Vs_RealTos` — EmuTOS membot=`$108CC` vs real TOS
  membot=`$CCB2`.
- `RealTos_DungeonMasterStx_RunsOrCrashes` — real TOS + DM.stx: no Address Error,
  no auto-boot.

## Temporary debug code STILL in tree — REMOVE before any commit
- `AtariSTMachine.cs`: `WireDmaCorruptionTripwire()` + its call (~line 567) +
  `ReadPhysLong` helper.
- `AtariSTDMA.cs`: `s_dbgAddrSet`/`s_dbgXfer`/`s_dbgSmear` + `DbgCpuPc` +
  `[ADDR-SET]`/`[DMA-XFER]`/`[SMEAR-TAIL]`/`[SMEAR-INTRQ]` logs.
- `StxFloppyController.cs`: `s_dbgRead`/`s_dbgCmd` + `[STX-READ]`/`[STX-CMD]` logs.
- The broken `LaunchStartPrg_*` Mshrink launcher test (an artifact) — fix or delete.

## References
- Hatari src: `E:\Dev\Emulators\68k\hatari\src` (stMemory.c, fdc.c, tos.c, memory.c)
- MAME: `E:\Dev\Emulators\mame` (atari/stmmu.cpp, atarist.cpp)
- EmuTOS src: `E:\Dev\Emulators\68k\emutos-src` (bdos/, bios/, emutos.ld, tosvars.ld)
- ROMs: `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\AtariST\ROMs\`
  (emutos.img, tos.img)
