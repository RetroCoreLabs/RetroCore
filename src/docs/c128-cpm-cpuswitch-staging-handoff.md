# C128 CP/M — CPU-switch / shared-RAM staging bug (handoff)

**Date:** 2026-07-08
**Status:** Keyboard FIXED + shipped. Two CP/M utility bugs remain OPEN, both root-caused to ONE
issue: the Z80's shared/low RAM is not correct at the moment of the CP/M CPU hand-off. Precisely
localized; NOT yet fixed. The blocker is driving a reference oracle (see §6).

---

## 1. TL;DR

The C128 runs two CPUs on one bus — the **8502** (`:u6` in MAME) and the **Z80** (`:u10`). In CP/M
the Z80 executes but constantly hands control to the 8502 (disk/keyboard/screen) and back. That
hand-off relies on **code + stack data in the Z80's low/shared RAM**. On our emulator that RAM holds
the **wrong bytes during the switch**, so a `RET` in the switch path pops a garbage address and the
Z80 derails. Two user-visible symptoms, same root:

- **`SCREEN40 ON`** (enable the 40-col VIC display) → `CP/M Error On P: Invalid Drive`, loops, reboots.
- **`C1571`** (or any transient `.COM`) → the *next* command makes that program re-execute (looks like
  its output "repeats"). It does NOT actually repeat — the Z80 wild-jumps into the still-resident
  program at `$0100`.

Neither is caused by the keyboard fix (independently audited correct vs VICE — see §5).

---

## 2. What IS fixed (shipped to master)

- **CP/M keyboard** — every key used to decode as `^D`. Fixed by a Z80-only colour-RAM overlay:
  the C128 Z80 sees the VIC colour RAM aliased at **`$1000-$13FF` when I/O is banked in** (MMU CR
  `$D500` bit 0 = 0). CP/M's console de-interleave writes scratch there; on hardware it's harmless
  colour RAM, but we were hitting main RAM and stomping the keyboard decode table at `$1290`.
  Commit `088979533`. Validated end-to-end (rendered VDC shows `A>abce` when typing). See memory
  `project_c128_cpm_keyboard_colorram.md`.
- **Chargen** — the ROM was a Norwegian variant (`[`=Æ `]`=Å); swapped to MAME's US `390059-01`
  (backup at `...\C128\ROMs\characters.norwegian.bin.bak`).
- **Build-fix** — HEAD didn't compile fresh (two half-landed commits). Commit `fb9d628e9` completes
  `SchedulerTick.CpuTick int→long` and `FloppyDriver.MinType1CompletionNs`.

Suite baseline: **C128 63 passed / 1 skipped** (incl. `Cpm_KeyboardTyping_EchoesOnRenderedVdc`).

---

## 3. The OPEN bug — precise findings (all measured)

### 3a. screen40 (full Z80 instruction trace on our machine)
`SCREEN40.COM` at `$0100` does: `LD SP,$0319` (its stack sits in `$0000-$0FFF`), `OUT ($D011)`
(enable 40-col), `JP $0000` (warm-boot) → CP/M CPU-switch BIOS `$F03F`→`$F311`→`$F377`. The switch
dispatches `$F323`→`$CB85`, runs a jump-table, then `RET`s at **`$F3AF`** through SCREEN40's `$0319`
stack. That `RET` pops **`$1A1A`** (garbage) → Z80 jumps into a NOP slide and derails (SP corrupts to
~`$031B`). The derailed Z80 wanders into BDOS and issues Search-First (fn 17) with FCB ptr = `$0002`;
BDOS reads the "drive byte" `[$0002]=$F0` (hi byte of the warm-boot `JP $F003` vector), `AND $1F`=`$10`,
`DEC`=15 → **drive 'P'** → "Invalid Drive P". **The drive error is downstream of a crashed Z80.**

### 3b. c1571 (traced on our machine)
NOT a VDC scroll bug (VDC block-copy scroll verified faithful vs VICE `vdc-mem.c` + MAME
`mos8563.cpp`; `dir` from a fresh boot renders perfectly). After a `.COM` runs, the next command
wild-jumps the Z80 into the resident program at `$0100`. Lead: CP/M's base page (Z80 zero/stack page
relocated to RAM **bank 1** via MMU P0H/P1H=`$01`) is corrupt during the command, so a low-memory
vector fetch jumps to `$0100`.

### Common root
The Z80's low/shared RAM (the CPU-switch stack + the bank-1 base page) does not hold what a real
C128 holds during the CP/M CPU hand-off.

---

## 4. RULED OUT — do NOT chase these (each refuted with evidence)

1. **`$CB85` is a "no-op RET / missing stub".** FALSE. MAME shows `$CB85 = $C9 (RET)` too — the
   `JP Z,$CB85` in the BIOS is a correct *conditional-return-to-a-RET* pattern. (MAME dump of
   `$CB80-$CBBF` and `$F320-$F3BF` is in scratchpad `mame_sw.txt`.)
2. **`$0319` reads the BIOS ROM.** FALSE. Z80 BIOS ROM at `$0319` = `$18,$3C` (not `$1A1A`). The
   `$1A1A` is RAM content, so it's a RAM-content/banking bug, not the read-only BIOS overlay.
3. **Fast-mode / `$D030` CLKRATE / Z80 ÷2 clock ratio.** FALSE. CP/M never sets `$D030` bit0 (always
   `$FC`), on ours AND MAME — CP/M already runs at 1 MHz. **The Z80 device-scheduler ÷2 in the Run
   loop MUST stay UNCONDITIONAL** — making it depend on `_fast` BREAKS the keyboard (the C128 Z80 is
   2 MHz while `_fast` is false during CP/M). This was tried and reverted; a comment in the Run loop
   documents it. Do not reintroduce.
4. **Base-page drive byte `$0004` / burst disk timing / badlines.** Clean: `$0004`=`$00` (drive A),
   FCBs clean, the 1571 delivers valid data, DEN (`$D011` bit4) unchanged.

---

## 5. The keyboard fix is NOT the cause (audited)
A dedicated agent audited the `$1000-$13FF` colour-RAM overlay against VICE `z80mem.c` line-by-line:
enable condition (CR bit0=0 = odd z80mem configs 1/3/5/7) is an EXACT match; Z80-only (the 8502 never
aliases colour RAM at `$1000`); coverage exact; no VIC/8502 side-effects. Only optional nit: our
alias writes the raw byte; VICE masks colour-RAM writes to 4 bits (`& 0x0F`) — harmless, low priority.

---

## 6. THE BLOCKER (what a successor must solve first)
To land the fix you must diff our CPU-switch, instruction-by-instruction, against a **real C128
running the identical command sequence** (`c1571`↵ then `dir`↵ ; or `screen40 on`↵). Every oracle
path fought both prior agents AND this session:
- **MAME 0.244** (`F:\Prog\Mame_0244\mame.exe`, verified c128+c1571 ROMs) boots CP/M and can Z80-tap
  (`:u10`), BUT: (a) typing a command into CP/M is unreliable — `natkeyboard:post` and
  `-autoboot_command "cmd\r"` do not reliably reach CP/M's own matrix scan; (b) reading the 80-col
  VDC console back is unreliable — the CPU-side register read (`$D600/$D601` reg 18/19 + reg 31) at
  `register_stop` returned garbage (base `$C9C9`). Attempt is in scratchpad `vdcread.lua`.
- **VICE 3.5** (`F:\Prog\GTK3VICE-3.5-win64\bin\x128.exe`) — memory reads work (remote monitor,
  bank-aware `bank ram00/ram01`) but it CANNOT step the Z80.

**Highest-value unlock:** get a reference to run a typed command in CP/M. Ideas not yet tried:
- Put the command in a CP/M-3 **`PROFILE.SUB`** (auto-runs at cold boot) or a `$$$.SUB` on a *copy*
  of the disk, so a reference runs it with no typing. (Requires writing a CP/M dir entry into the
  `.d64` — non-trivial but deterministic.)
- A MAME **positional keymap** that maps host keys to the C128 matrix positions CP/M scans.
- Inject the command into CP/M's console line buffer via the VICE monitor `>`/memory-write, then
  release the Z80.
Once you can drive it, tap the Z80 low/shared RAM (`$0000-$01FF`, `$0300-$0320`) and the MMU P0/P1
pointers on the reference at the switch, and compare to ours.

---

## 7. Where the fix must go (our code)
- `src\Machines\Commodore\RetroCore.Machines.C128\src\C128Machine.cs` — the CPU-select/switch path:
  `SwitchActiveCpu`, `CheckCpuSelect` (from MMU `$D505` bit 0), `UpdateZ80BiosOverlay` (the
  `$0000-$0FFF` read-only Z80 BIOS overlay, enabled when `_z80Active && (CR & 0xC0)==0`). The Z80's
  low RAM / shared-RAM staging during the hand-off is the suspect.
- `src\Chips\RetroCore.Chips.MOS\src\MMU\MOS8722\MOS8722.cs` — `ta_r`/page-pointer
  relocation of zero/stack page to bank 1 (P0/P1). The c1571 base-page corruption points here.
- A REAL divergence one agent found + fixed (partial, does NOT resolve either symptom, NOT merged):
  Z80 `IN/OUT (C)` to ports `$0000-$0FFF` in bank 0 must translate to the RAM UNDER the I/O block at
  `$D000|(port&$0FFF)` — VICE `z80mem.c` `z80_io_ram_bank0_read/store`; our handler wrote the port
  address directly (a low-memory-corruption class). Sits in worktree
  `E:\Dev\Repos\Ronny\RetroCore\.claude\worktrees\agent-abfb5292ec4b0b189` (suite-green). Worth
  merging on its own merits; re-verify it doesn't regress the keyboard.

---

## 8. Diagnostics available (in the C128 test project, all `[Explicit]`)
`src\Machines\Commodore\RetroCore.Machines.C128\tests\C128CpmHandbackTests.cs`:
- `Diag_Cpm_Screen40_Repro` — types SCREEN40 ON, timeline of CPU/config/PC, dumps VDC+VIC.
- `Diag_Cpm_C1571_Repeat` — C1571 then DIR then C1571; dumps VDC + TPA fingerprint + VDC block-op
  counters/ring.
- VDC debug (`MOS8563.cs`): `BlockCopyCount/BlockCopyBytes/BlockFillCount`, `RecentBlockOps[64]`.
- Keyboard regression (non-Explicit): `Cpm_KeyboardTyping_EchoesOnRenderedVdc` — MUST stay green.
Run: `dotnet test src\Machines\Commodore\RetroCore.Machines.C128\tests\...C128.Tests.csproj -c Release
--filter "FullyQualifiedName~Diag_Cpm_..."`. Reports land in `%TEMP%\c128-cpm-*.txt`.

MAME oracle harness (scratchpad `*.lua`): boot CP/M headless + Z80/8502 taps — the tool that cracked
the keyboard bug. See `reference_vice_mame_c64_c128_source.md`.

---

## 9. Constraints / gotchas
- Keyboard test + suite (63/1) MUST stay green. NEVER key the Z80 ÷2 off `_fast` (§4.3).
- Never leave a stuck emulator process (MAME self-exits via `-seconds_to_run`; VICE needs a clean
  `quit`); never `taskkill` without the user's explicit OK.
- Disks/emulators LOCK the `.d64` — always COPY `...\C128\Disks\cpm.system.622-3282252.d64` to a
  scratch dir first.
- No LINQ/foreach in production; keep comments; PowerShell/cmd on Windows.

## 10. Memory + reference index
- `project_c128_cpm_cpuswitch_staging.md` (this bug), `project_c128_cpm_keyboard_colorram.md`
  (keyboard fix), `project_c128_port.md` (overall), `reference_vice_mame_c64_c128_source.md`
  (VICE/MAME source paths + runnable MAME 0.244 / VICE 3.5 oracles + the MAME Lua-tap recipe).
