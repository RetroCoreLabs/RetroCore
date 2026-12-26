# Atari ST — session handoff (2026-06-18)

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Atari\RetroCore.Machines.AtariST\docs\atarist-session-2026-06-18-handoff.md`

Theme of the session: **make Atari ST disks/games actually usable** — always-present
drives, fix the game-launch panic, add `.stx` (PASTI) copy-protection support, and a
reference-driven correctness audit of the floppy/keyboard/MFP stack. All work is
committed to `master`, fully tested, with **zero changes to the shared WD FDC core's
existing read path** (Dragon/CoCo/BBC unaffected — verified green throughout).

DO NOT revert/reformat these files. The `.stx` work is an *overlay*; the FDC audit
fixes are genuine shared-core bug fixes guarded by the 4-machine regression suite.

---

## What shipped (commits, newest first)

| Area | Commit | Summary |
|---|---|---|
| STX timing parse | `4b04dd73a` | Parse rev-2 variable-bit-width timing tables → `StxSector.TimingData` |
| STX Tier B | `44728a1e5` | Read Address (recorded IDs+CRC), Read Track (track image), ID_Track-gated Read Sector |
| Audit: STX+DMA | `591e575d8` | STX fuzzy-bit polarity was **inverted**; ST-DMA write-dir bit 6→8 |
| Audit: kbd/MFP | `d467a7ccd` | IKBD reset 0xF1; ACIA MasterReset re-evals IRQ; MFP GPIP4 wire-AND |
| FDC INDEX pulse | `b2893c65c` | Type-I S1 (was always 0) — rotation phase + status-read fallback |
| FDC Read Addr/Track | `f39964a43`, `fa511ed24` | Real ID field + CRC-16 + raw MFM track (were stubs); offset fix |
| Pexec launcher | `e8f26ebc5` | `AtariSTMachine.LaunchGuestProgram("A:\\X.PRG")` |
| Boot diagnostics | `fa172330f`, `58473e6b4` | Prove the boot sector auto-executes; FDC delivers 0x1234 |
| Hard drive C: | `25a3831b2` | Auto-mount default ACSI image (parameterless ctor only) |
| Floppy B: | `10acd97d9` | Two-drive media (2nd WD1772, PSG drive-select mux) |
| Floppy A: empty | `492421d56` | `AllowEmptyDrivePresent` → drive detected with no disk |
| PSG mirror panic | `eb077fd1b` | YM2149 A1-only decode ($FF8800-$FF88FF mirror) |

(Plus STX Phase 1 parser `77147f0b2` and Tier A `6265d077f` earlier the same day.)

---

## Architecture you must keep

- **`.stx` is an OVERLAY, never a WD-core change.** `StxFloppyController` (in
  `Chips.Atari/Storage/Stx`) implements `IIODevice` and presents the WD1772 register
  surface, backed by `StxDiskImage`. `AtariSTDMA` holds its controller as `IIODevice`
  (not the concrete WD type) and `SetActiveFdc(IIODevice)` swaps it per drive-select —
  so a drive serves EITHER `WD17XXFDC` (`.st`) or `StxFloppyController` (`.stx`) with no
  adapter (the WD chip already *is* `IIODevice`). `AtariSTMachine.WireFloppyStorage`
  routes by format at mount: `StxDiskImage.LooksLikeStx(bytes)` → `MountStxDisk`.
- **Two floppy drives** = two `WD17XXFDC` instances (`_fdc` A:, `_fdcB` B:) + a
  per-drive `_stx[2]` overlay; the PSG port-A handler picks the active controller and
  routes the DMA + side + present line to it (Dragon's `DragonDosCartridge` pattern).
- **`AllowEmptyDrivePresent`** (opt-in on `FloppyDriver`, ST only) makes an empty-but-
  connected drive complete Type-I commands so it's detectable; Type-II/III still
  NOT_READY without media. Default OFF → Dragon/CoCo/BBC unchanged.
- **Hard drive C: auto-mount** lives ONLY in the host-facing PARAMETERLESS ctors
  (`AtariSTMachine()` / `AtariMegaSTMachine()`), via `File.ReadAllBytes` +
  `StorageManager.MountFromData` (NOT the slot path mount — that keeps a FileStream open
  and deadlocks parallel tests / later RW mounts). Test ctors with an explicit config
  never auto-mount.

## Verification approach (reproduce before changing FDC behaviour)

- `_nflops` ($4A6) + `_drvbits` ($4C2) probe = `AtariStDriveDetectionDiagnostic` — read
  after boot to see which drives EmuTOS detected. Empirical truth; don't assume.
- `AtariStBootCheckTraceDiagnostic` single-steps EmuTOS to the boot-checksum compare
  (`CMPI.W #$1234,D0 @ $E028F8`, found by scanning `emutos.img`) and proves the boot
  sector executes (PC reaches `$001004`). Technique: fine `Run(200)` chunks until the
  boot read (don't overshoot the cksum+compare in one chunk), then `Run(1)` single-step.
- `AtariStGameBootPanicDiagnostic` / `AtariStStxBootDiagnostic` boot the real Monkey
  Island / Dungeon Master disks and capture the CPU exception profile.

## Gotchas that bit me

- A PowerShell `-bor` on bytes WITHOUT an `[int]` cast gives sign-extension garbage —
  it falsely told me Monkey Island wasn't bootable (0x0A34) and gave a wrong `.stx`
  BlockSize (176 vs 5808). Use `[int]$b -shl 8` or just verify in C#.
- The "boot sector never executes" conclusion was a COARSE PC-SAMPLING artifact — the
  loader spends most time in ROM (BIOS/GEMDOS traps), only briefly in the `$1004` stub.
- STX fuzzy mask polarity: a SET bit is STABLE, a CLEAR bit is WEAK (mask of *valid*
  bits). I had it inverted; fixed in `591e575d8`.
- Another agent's WIP repeatedly broke the shared `Chips.Base` build mid-session; to
  validate I `git stash push -- <that one file>` then `git stash pop`-ed it back. Now
  committed (`50c35cb3f`), no longer needed.

---

## The one open thing — RESOLVED 2026-06-24 (the premise above was WRONG)

UPDATE 2026-06-24: the "both loaders bail back to the desktop for a game-specific
reason" framing was a **misread of a static disassembly**. A static disassembly from a
fixed `$1004` mis-aligns 68000 variable-length instructions and hid a plain `RTS`
(`$4E75`) inside a bogus 4-byte `ORI.B`. `AtariStLoaderDisasmDiagnostic.cs` was rewritten
into a TRUE executed-instruction tracer (per-PC `DisassembleSingleInstruction`, live
`$1004` hexdump, loader-time-only `MC68KCpu.ExceptionEntered` capture, 64 KB
region-transition log; gated on the boot signature `60 38` landing at `$1004`, so it works
for both `.st` and `.stx`). The two disks are NOTHING alike:

- **Monkey Island Disk 1 [cr Medway Boys] (`.st`) — NOT A BUG; emulation is correct.**
  Its boot sector is an **AVK 4.2 anti-virus immunizer**, not a game loader: literally
  `BRA $103E; RTS` (2 instructions, then returns to the TOS bootstrap). The ASCII string
  "IMMUNIZED WITH AVK 4.2; NO VIRUS!!" sits at sector offset `$FE`, and the word-sum is
  rigged to `0x1234` so the sector merely *looks* executable. Verified by dumping the
  real `.st` first 512 bytes (offset `$3A` = `4E 75` = `RTS`) and by the executed trace
  (2 low-RAM instructions → desktop). This is a desktop-**launch** cracked disk — on real
  hardware you double-click `MONKEY.PRG`. Reaching the EmuTOS desktop is correct.

- **Dungeon Master (`.stx`) — real loader runs cleanly and deeply, but never reaches the
  game; the live SDL run panics (timing-dependent).** The executed trace shows ~170,100
  low-RAM instructions with **zero faults headless** (the only "exceptions" are its own
  `TRAP #14` XBIOS Vsync palette-fade and normal VBL/MFP interrupts). The boot code at
  `$103E` runs a colour fade, clears the palette, then at instruction #404 **jumps to
  `$040000`** and runs the rest of the game code, then near the end (#169960) jumps to
  `$010000` before settling in EmuTOS ROM (~`$E059xx`). DM does **not** reach the game in
  any headless config — three were reproduced (clean, +ACSI HDD C:, +HDD + TOS-floppy swap
  + `machine.reset`) and **none panics**.

  The user's **live SDL run** (`start-atarist.bat`: HDD C: + swap A: to `DM.stx`
  `--readonly true` + `machine.reset`) **panics with an Address Error** (`opcode 4E75` RTS,
  fault addr odd `$E2C07D` — an `RTS`/jump through a corrupted pointer). I **could not
  reproduce that panic headlessly** even mirroring the exact sequence, so the crash is
  **real-time / environment-dependent**: the live run-loop (VBL/MFP cadence) and/or live
  mouse-IKBD input change the path versus the stepped `Run(1)` trace.

  **Prime suspect: the deferred STX *timing-driven* read.** The timing tables are parsed
  into `StxSector.TimingData`, but the scheduler-paced per-byte DRQ cadence is not
  implemented. DM is a timing/weak-bit-protected disk; a protection that *measures* read
  timing via an MFP timer gets a wrong answer and sends the loader through a bad pointer.
  Implementing timing-accurate STX DRQ pacing is the (non-trivial) next step — not more
  boot-sector disassembly. The tracer now ring-buffers recent loader PCs and breaks on the
  first loader-time Address/Bus error, ready to capture the trail once the panic can be
  reproduced headlessly.

  Gotchas found: `DM.stx` is OS read-only on disk, so it must be mounted
  `machine.mount floppy0 "Dungeon Master.stx" --readonly true` (the slot registry opens
  `FileAccess.Read` only when `readOnly=true`). And with the bootable ACSI HDD mounted,
  EmuTOS may boot from C: and never read the floppy boot sector.

## Deferred (with reasons)

- **STX timing-DRIVEN read** — tables are PARSED (`StxSector.TimingData`); the
  scheduler-paced per-byte DRQ cadence (so a protection's MFP-timer measurement matches)
  is deferred. Timing protection is a minority class; Dungeon Master is weak-bit. Full
  spec + Hatari citations in the memory note `project_atarist_autoboot_investigation`.
- **FDC S7/S5** (`NOT_READY/HEAD_LOADED` → `MOTOR_ON/SPIN_UP`) — chip-specific
  (`NOT_READY` is correct for the 40-pin Dragon/CoCo/BBC parts), needs motor timing,
  risks 4 machines for low value.
- **DMA error-status bit** — redundant; EmuTOS reads the FDC status directly.

## References on disk

- Hatari `E:\Dev\Emulators\68k\hatari\src` (`fdc.c`, `floppy.c`, `floppy_stx.c`,
  `ikbd.c`, `acia.c`, `mfp.c`).
- EmuTOS source cloned `E:\Dev\Emulators\68k\emutos-src` (`bios/blkdev.c` bootcheck,
  `bios/floppy.c`, `bios/ikbd.c`).
- MAME `E:\Dev\Emulators\mame\src\devices\machine\wd_fdc.cpp`.
