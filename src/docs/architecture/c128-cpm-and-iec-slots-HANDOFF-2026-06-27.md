# HANDOFF — C128 CP/M boot + IEC device-slots design (2026-06-27)

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\c128-cpm-and-iec-slots-HANDOFF-2026-06-27.md`

This is the single entry point for the next LLM. There are **two interleaved threads**:

- **Thread A — C128 CP/M boot** over the genuine-ROM 1571 + burst (fast-serial). A major
  validated milestone landed; one bug remains before the `A>` prompt.
- **Thread B — IEC device-slots design** (a standard, persistent way to populate the Commodore
  serial bus). Direction is decided; implementation not started. This is the prerequisite that
  turns Thread A's test-only wiring into something the real host/CLI can drive.

Companion docs (read these too):
- `c128-lle1571-HANDOFF.md` — the detailed round-by-round burst log (rounds 7a–7y).
- `iec-device-slots-design.md` — the **v2** design (chosen direction, full detail). **Authoritative.**

Standing constraints (CLAUDE.md + memory — non-negotiable): **NO LINQ, NO `foreach`**; Windows
PowerShell/cmd (Bash tool exists but `cd E:\…` needs PowerShell); **never mention Claude/AI in git
commits**; **never mention MAME/VICE in shipped code/commits** (clean-room — cite behaviourally);
keep/add comments generously; **always validate, never assume/guess**; align with reference
(in-repo + RetroDocs + VICE/MAME read-only); never create a git branch (commit to master); after
changes under `Machines.*` run `pwsh src\eng\scripts\sync-port-status.ps1`; give full paths for .md
files; use named delegates (no `EventArgs`, no `event Action`).

---

## THREAD A — C128 CP/M boot

### Where it is (VALIDATED, not assumed)
CP/M Plus **fully signs on** over the genuine 1571 ROM + burst path. The **VDC 80-column screen**
(not the VIC `$0400` 40-col — that still shows the residual BASIC banner) renders the complete
cold-boot sign-on:
```
          BOOTING CP/M PLUS
            DATA TABLES / COMMON CODE / BANKED CODE
 BNKBIOS3 SPR F000 0C00 / BNKBIOS3 SPR C800 1800
 RESBDOS3 SPR EA00 0600 / BNKBDOS3 SPR 9A00 2E00
 58K TPA
```
`58K TPA` is the last thing CP/M Plus prints **before** handing to the CCP `A>`. So the entire OS
loads correctly over burst.

### The remaining bug (the only thing between us and `A>`)
After `58K TPA`, the **8502 disk-server sticks in a KERNAL-ROM burst loop and never hands back to
the Z80** to start the CCP. Evidence (from `lle1571-c128-cpm-autoboot.txt` / `…-pcflow.txt`):
- 8502 loops `$E3E6→$E3F3→$E3FA→$E557→$E55F→$E3FD→$E545→$E54D→$E400→$E410→$E3E6` (C128 KERNAL,
  `kernal.bin` 16 KB = `$C000-$FFFF`, so `$E3xx` = file offset `$23xx`), driven from RAM code at
  `$315x` (CP/M's 8502-side disk helper). Z80 is parked at `$FFED` (the switch stub), inactive.
- The drive keeps reading: `driveBurstBytes` grows linearly; head **sweeps the whole disk**
  (tracks 18↔1 repeatedly). IDs match (`expectedID 36 35 == lastHdrID`), sync found
  (`caught=3783, timeout=0`), so reads succeed — it's not a read failure, it's a
  **terminate/hand-back** failure: CP/M re-reads instead of starting the CCP.
- `$D600` (VDC status) Z80 reads now return `$80/$A0` (ready) — the earlier "poll spins forever"
  bug is fixed (see fixes below).

### Hypotheses — now RESOLVED (2026-07-03, evidence in the diag report)
The two 06-27 hypotheses were (a) a sector CONTENT / logical→physical mapping is off, or (b) a
burst "transfer complete / hand-back" condition isn't recognized by the 8502 server loop.
**Verified via the instrumented `Diag_C128_CpmAutoBoot_RealDisk` (commits 87689bc87 + this one):**

- The stuck KERNAL primitive at `$E3E6` was disassembled — it is a FAITHFUL bit-banged CIA2
  `$DD00` CLK/DATA transfer counting down `$A5` bytes. It terminates on its own; it only "loops
  forever" because `$A5` is reloaded from outside (CP/M's `$315x` helper re-requests).
- The host sends VARIED, SUCCEEDING `U0` burst reads (`55 30 00 TT SS`): 87 reads, only 31
  distinct, **first repeat = track 1 / sector 0 at cmd #32** → CP/M RE-READS the same ~31 system
  sectors in a loop (not stuck on one request, and not progressing).
- **The drive is EXONERATED.** Correlating each `U0` command with the drive→host burst payload and
  comparing to the real `.d64`: ALL 16 sampled blocks match byte-for-byte (`contentMatch=found@1`),
  framed as `[01 status][256 data][trailer]`. The `01` status is what the GENUINE 1571 ROM emits
  (authentic burst "OK"). So the drive delivers correct data with a correct status.

**CONCLUSION (proven, not guessed): hypothesis (a) is REFUTED — content and mapping are correct.
The bug is HOST-SIDE.** The drive delivers correct data + OK status; the failure is in the C128 /
CP/M host code after `58K TPA`.

**Refinement (2026-07-03, Z80 per-instruction histogram — CORRECTS an earlier over-read):** the Z80
is NOT "parked at `$FFED`". A per-instruction Z80 PC histogram shows it runs across the WHOLE map
(`maxPC=$FFEE`, `tpaEntries(PC>=$1000)=61162`, `cpuSwitches=181`) — CP/M is actively executing. The
VDC is frozen at `58K TPA` and the Z80 spins in a tight BIOS loop that keeps deblocking disk records
and scrolling the screen but never reaches the `A>` prompt. The `z80bios.bin` hot spots
(all in the `$0000-$0FFF` C128 Z80 BIOS) decode as:
 - `$0C2D` (≈410k) — `LDIR` in the `$0C2A-$0C36` loop copying 40-byte blocks (skip-alternate-40):
   the 80-column screen scroll/copy (heavy VDC output).
 - `$0199` (≈159k) — `LDIR`: a banked memory move (CP/M 3 bank operations).
 - `$0360` (≈69k) — `LDIR BC=$0080`: a 128-byte logical-record copy off the `$3C00` disk buffer =
   CP/M deblocking.
 - `$0945-$0952` (≈10k each) — the VDC wait-ready-then-write routine.

So the loop is a CP/M-side read+deblock+scroll cycle that re-requests the same ~31 system sectors and
never terminates into the CCP start. The 8502 side is just servicing those reads.

**REBOOT MECHANISM PINNED (2026-07-03, live 40-column path).** With the C128 ROMs finally in the media
root, the shipping app boots CP/M all the way to the real 40-column console sign-on
(`CP/M 3.0 On the Commodore 128  28 MAY 87` / `40 column display`), then a lower-right counter ticks
`06 05 → 06 00` and the WHOLE 128 reboots and loops. Diagnostic `Diag_C128_Cpm40Col_RebootTrigger`
(`Lle1571IecTests.cs`, commit `c9c4deeb6`) reproduces it byte-identically (`resetCount=2`).
 - **40-column entry:** the 40/80 DISPLAY key is `$D505` bit 7 (`MOS8722._column4080Key`, default
   released = 40-col). NOTHING calls `SetColumn4080Key`, so CP/M always picks the VIC-IIe 40-col console.
   (The earlier "58K TPA in 80 columns" was just the CPMLDR loader printing to the VDC unconditionally;
   the console CP/M actually selects is the 40-col VIC.) This is the lever for 80-column CP/M.
 - **Reboot trigger (exact PC flow):** 8502 CP/M helper `$2600` → `$FFD6` switch stub (`STA $D505=$B0`,
   bit0=0 → hand to Z80) → Z80 hands back → `$1100` (`LDA #0/STA $FF00/JMP ($FFFC)`) → `$FF3D` KERNAL
   → `JMP $E000` = a REAL C128 cold reset (clean, SP=$FF — not a crash). The helper has a second reset
   exit at `$262E` (`JSR $2A05 / JMP ($FFFC)`). So CP/M's OWN 8502-helper reboots the machine because the
   Z80 never transitions into the CCP after the sign-on.
 - **Root cause = the Z80 never enters the CCP; it keeps handing back to the 8502 helper, which reaches
   its reset stub.** Same Thread-A hand-back bug, now pinned to its terminal mechanism.
 - **Lead (a) RULED OUT (2026-07-03): NOT a Z80↔8502 mailbox coherence problem.** `_z80 = new CpuZ80(_bus)`
   — both cores share the identical `SystemBus` + MMU banking; only the `$0000-$0FFF` Z80 BIOS overlay
   differs. So `$FD00-$FD08` / `$2600` / `$FF05+` are byte-coherent across the `$D505` switch. The bug is
   NOT memory banking; it is the Z80 BIOS's DECISION to write `$D505` (hand back) instead of `JMP`-ing to
   the CCP — driven by a status/flag it reads that our hardware model presents wrongly.
 - **Remaining leads:** (1) trace the Z80 BIOS console/WBOOT path right after the 40-col sign-on to find
   the branch that writes `$D505` instead of entering the CCP, and what it read to decide that (bank-aware
   Z80 disassembly at the executing PC). (2) `$DF01` (REU-style DMA) writes appear near the reset (`$2820`
   does `STX $DF01`); if CP/M expects a block move our un-mapped `$DF00` no-ops, a needed copy never
   happens — UNCERTAIN (some `$DFxx` writes are also `$E000` clearing I/O). Do NOT mask the reset stub —
   it is CP/M correctly reacting to an upstream failure. Report: `%TEMP%\lle1571-c128-cpm-40col-reboot.txt`.

**BREAKTHROUGH (2026-07-03, VDC CONOUT capture) — the loop is the COLD BOOT re-running:** capturing
the VDC register-31 (VRAM data) writes reconstructs exactly what CP/M PRINTS. It is re-printing the
ENTIRE cold-boot banner on a cycle: `BOOTING CP/M PLUS` → the module load map (`BNKBIOS3 SPR F000
0C00 …`, `RESBDOS3 SPR EA00 0600`, `BNKBDOS3 SPR 9A00 2E00`) → `58K TPA` → `DATA TABLES / COMMON CODE
/ BANKED CODE` → … and then it starts over. The screen-RAM write addresses ADVANCE correctly
(`$0412,$0413,…$0428,$0460,…`; attribute `$83` to the parallel `$0Cxx` bank), so the VDC output path
is fine — the text just gets re-emitted every pass.

**So the failure is precise: the CP/M-3 cold-boot LOADER finishes (prints `58K TPA`) and then RESTARTS
the whole cold boot instead of jumping to the CCP.** That is exactly the ~31-distinct-sector re-read
cycling back to track 1/sector 0 (re-loading the system image each pass) + the banner re-print. It is
NOT a drive, data, burst-handshake, CPU-hand-off, or VDC problem — all of those are verified working.

The macro-cycle (one disk-sector service, ~394 branch targets between `$FFE0` switch-returns) ends at
`$045C` → `$FFE0` (switch to the 8502 to read the next sector) → resumes `$FFE0 $045F …`. The loader's
main loop lives around `$045C/$045F` in `z80bios.bin`.

**RUNTIME STATE (2026-07-03) — CP/M is one step from `A>`, and Z80 BANKING matters:** dumping the
Z80's CURRENT-bank memory at the stall shows `$0450` holds the ASCII/screen-code text
`"   (C)1986 COMMODORE ELECTRONICS,"` — the CP/M copyright sign-on that prints IMMEDIATELY BEFORE the
`A>` prompt. So CP/M has loaded and staged the final sign-on; it is stuck at essentially the last step.
Loader state `$FD00-$FD08` = `F0 20 A8 24 F6 30 0D 24 D7`; the `$3C00` buffer holds a sector-list/skew
sequence (`…02 03 04 05 06 07 08 09 0A…`).

CAVEAT (important for the fix): `host.Z80.ReadByteForDebugger($0450)` returns the CURRENTLY-BANKED view,
which at the stall is this sign-on TEXT — NOT the loader code. So the loader code that executes at
`$045C` lives in a DIFFERENT bank; the `z80bios.bin` disassembly above is one bank's view and may not be
the running loader. Any fix work MUST read the Z80 code BANK-AWARE (select the loader bank, or read via
the executing PC's bank) before trusting a disassembly.

**BANK-AWARE DISASSEMBLY (2026-07-03) — running loader confirmed + inner routines decoded.** A hook
that reads bytes at execution time (`Z80PcHist.Code`, bank-correct) reconstructed the running loader;
`$0440-$0480` MATCH `z80bios.bin` byte-for-byte, so z80bios.bin IS the executing loader and its
disassembly is valid. Decoded so far:
 - Sector-read subroutine `$044F-$046A`: `LD A,$01/LD($FD01)`, `CALL $058C` (setup from `$FD03` track),
   `CALL $FFE0` (switch to 8502, read one sector), `LD A,($FD06)/OR A/JR NZ $049C`. Bank-correct capture
   AT `$0464`: `$FD06 == 0` on ALL 86 decisions (every read OK, `JR NZ` never taken); `$FD03` (track)
   climbs `01 → 05`. The sub is correct.
 - `$0533` = a `$`-terminated print-string routine (`LD D,(HL)/INC HL … CP $24 ($=terminator)/RET Z`;
   handles `$0A` LF / `$0D` CR) — this prints the banner text.
 - `$0324/$0327/$0344` = the 128-byte record deblock loop over buffer pointers `$3C04`/`$3C07`
   (`ADD HL,DE` with `DE=$FF80` = −128 per record).
So read + deblock + print are all correct; the loader legitimately reads system tracks 1-5 and prints
the map, then the TOP-LEVEL boot loop restarts at track 1 (re-reading the boot sector) instead of
jumping to CP/M. Diagnostics add: `…-z80code.bin` (bank-correct running image), the `$0464` `$FDxx`
snapshots, and the rare-branch analysis of `…-z80flow.txt`.

Next step (the actual fix): find the TOP-LEVEL boot entry (where `BOOTING CP/M PLUS` print starts) and
its post-load final transfer — the JP that should hand to the CCP but instead re-enters the boot.
Cross-check the C128 CP/M cold-boot descriptor (`$FD00-$FD08` control block) and the loader's
end-of-system detection against VICE. Original framing follows:

With bank-aware reads, disassemble the RUNNING loader main loop (the code
executing at `$045C`/`$045F`) and the post-`58K-TPA` completion path to find the branch that should
transfer to the CCP / print the copyright + `A>` but instead loops back to reload. Determine what
load-count / EOF / "boot complete" condition it evaluates and why our model never satisfies it (disk
data is correct, so it is a count / status / vector our hardware model presents wrongly at the
completion check). Cross-check the C128 CP/M cold-boot loader termination against VICE. Diagnostics:
`lle1571-c128-cpm-autoboot.txt` (VDC CONOUT + `$FDxx`/`$3Cxx` state), `…-z80flow.txt` (branch ring). It
is NOT a drive/data problem.

### Three host-side fixes already LANDED (each validated before/after)
1. **Cooperative CPU resume** — `SwitchActiveCpu` no longer resets the Z80 on every `$D505`
   hand-off (reset only at power-on). Before: re-read boot sector forever → BASIC.
   `C128Machine.cs:1263` `SwitchActiveCpu`, comment block ~1280-1292.
2. **Z80 I/O → chips directly** — Z80 `IN/OUT` to `$D000-$DFFF` routes to
   `C128IoBlock.ReadIoDirect/WriteIoDirect` (banking-independent), not banking-aware `ReadMemory`.
   Before: `$D600` returned RAM `$00` (39.9M times) → VDC poll spun. `C128Machine.cs:453-463`,
   `C128IoBlock.ReadIoDirect/WriteIoDirect`.
3. **Milestone lock** — the test asserts `sawCpmPlusBoot` (VDC contains "CP/M PLUS").

### The CP/M test harness (this is where the ONLY working CP/M wiring lives)
`RetroCore.Devices.IEC/tests/Lle1571IecTests.cs` →
`Diag_C128_CpmAutoBoot_RealDisk`. It manually: removes the HLE drive 8, creates
`new Lle1571Drive(driveRom, 8)`, `MountD64`, `AddDevice`, sets `KernalTrapEnabled=false`, enables
burst (`lle.BurstWiringEnabled/BurstReceiveWholeByte`, `host.BurstFastSerialInputsEnabled/
BurstReceiveWholeByte`), cross-wires `host.Cia1.OnSdrWrite → lle.Cia.DeliverFastSerialByte` (when
`host.FsDir`) and `lle.Cia.OnSdrWrite → host.Cia1.DeliverFastSerialByte`, sets
`host.Z80FirstBoot=true`, then `host.Reset()`. **This wiring is NOT in the shippable machine** —
see Thread B.

Diagnostics written to `%TEMP%`: `lle1571-c128-cpm-autoboot.txt` (rich state dump),
`…-vdcscreen.txt` (the 80-col sign-on), `…-pcflow.txt` (4000-PC boot tail), `…-stream.bin`.

### Known secondary issue
On **long runs** (≥~60k of the `host.Run(2000)` iterations) the testhost crashes
(StackOverflow/AccessViolation). The current committed test runs 8000 iters and passes (~35 s).
The crash is real emulation (not the dump code) but UNDIAGNOSED — likely tied to the post-TPA
continuous-I/O loop. To investigate: bump iters + `--blame-crash-dump-type full`, read the stack.

### Key paths / artifacts (Thread A)
- 1571 ROM: `C:\Users\ronny\OneDrive\Documents\RetroCore\Drives\1571\ROMs\1571-rom.310654-05.bin`
  ($8000-$FFFF, 32 KB).
- z80bios: `E:\Dev\Repos\Ronny\RetroCore\Emulated.Machines\ROMS\C128Roms\z80bios.bin` (4 KB,
  $0000-$0FFF). VDC wait-ready-then-write routine at `$0945-$0952`.
- C128 KERNAL: `…\C128Roms\kernal.bin` (16 KB, $C000-$FFFF). The stuck loop = `$E3E6-$E55F`
  (offset `$23E6-$2560`). **Disassemble this region to see exactly what flag the 8502 polls** —
  that is the single most informative next artifact.
- CP/M disk: `C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\C128\Disks\cpm.system.622-3282252.d64`
  (174848 bytes, 35-track SS, disk ID `36 35`).
- VICE reference (read-only, clean-room): `E:\Dev\Emulators\C64\vice-emu-code\vice`
  (`c128/z80mem.c`, `c128mmu.c`, `c128fastiec.c`). MAME: `E:\Dev\Emulators\mame`.

### Thread A — next steps (in order)
1. **Disassemble `$E3E6-$E560` of `kernal.bin`** (and dump the live `$315x` RAM caller) to identify
   the exact polled condition. (User suggested cross-checking a running MAME c128 at the VDC poll /
   disk-read command — same goal: compare the post-TPA disk-read SEQUENCE to find why it re-scans.)
2. Compare that condition to our CIA1 burst / VDC / drive-CIA state at the stall and fix the
   wrapper divergence (the ROM code is faithful; the bug is in our hardware model around it).
3. Separately, get a crash dump from a ≥60k-iter run to fix the long-run crash.

---

## THREAD B — IEC device-slots design (decided, NOT yet implemented)

### Goal (user's words)
"A standard way to add IEC devices via `machine.slots` for C64, C128 and Commodore LCD — different
floppy devices (1541, 1571, directory floppy, printers)", with:
1. Choose the device *kind* per IEC address (= **Option B**: factory + `machine.iec` CLI).
2. **Persistence integrated into `MachineBase`** (per-machine), which auto-delivers the declarative
   config (**Option C**).
3. **One** disk attach/eject path across all machines, for **both** CLI and Avalonia UI.

### Decided architecture — see `iec-device-slots-design.md` (v2) for full detail
The re-analysis found **most machinery already exists**; reuse it, don't fork:
- **Unified mount/eject already exists**: `IStorageMountable.MountFile()/Unmount()` is the single
  path the Avalonia `StorageWindow` (`StorageWindow.cs:259/349`) and CLI `machine.mount/unmount`
  (`MachineCommandModule.cs`) both call.
- **Runtime slot/controller registration already exists**: `MachineBase.Storage`
  (`StorageSlotRegistry.RegisterSlot/UnregisterSlot`) + `MachineBase.AddController/RemoveController`.
  The `IExpansionCard`/`IExpansionHost` install→register→re-query flow is the precedent to copy.
- **Persistence already exists**: `RetroCoreConfigService` (Hosting, not UI-only), per-machine
  `ROOT/Machines/<FolderName>/config.json`, `MachineConfig{ Storage(auto-restored), Options,
  [JsonExtensionData] Extra }`, folder from `[Machine(FolderName=…)]`.

**The only 3 genuinely-missing pieces:**
1. **`IecDeviceFactory` + `IecDeviceKindInfo`** (catalogue: `1541,1571,1581,lle1571,dir,
   printer-mps803`). Factory in `Devices.IEC`; POCO descriptor in `Abstractions`. Device classes
   already exist: `IECDiskDrive(deviceNumber, DriveModel.{Vic1541|Vic1571|Vic1581})`,
   `Lle1571Drive(rom, deviceNumber)`, `FolderDiskImage(path)`, `IECPrinter(deviceNumber)`.
2. **Generic persisted-state hook on `MachineBase`**: `WritePersistentState`/`ReadPersistentState`
   + `PersistentStateDirty` event; host bridges it into `config.json`. Makes Option C fall out.
3. **`StorageChanged` notification** (`IStorageChangeNotifier`) — today NO event fires when slots/
   mounts change; dynamic attach needs it so open views refresh. Also improves the existing UI.

Plus a **behaviour-preserving migration** of C64/C128 off their hand-rolled `IStorageMountable`
(C64Machine.cs:789-840, C128Machine.cs:1580-1618) onto `MachineBase.Storage`, via a per-machine
`IecBusManager` (the IEC analogue of `IExpansionHost`). Default device map = four `1541`s → the 45
C128 tests + C64 tests stay green and guard the migration. The C128 `lle1571` attach carries the
Thread-A burst + `Z80FirstBoot` wiring, active only when that kind is attached → this is what makes
`start-c128cpm.bat` real.

### Delivery sequence (from design §5)
1. `IStorageChangeNotifier` + raise from `StorageSlotRegistry`; `StorageWindow` auto-refresh.
2. `MachineBase` persisted-state hook + host bridge in the `RetroCoreConfigService` consumer.
3. `Devices.IEC` factory + `Abstractions` `IecDeviceKindInfo`.
4. `IecBusManager`; migrate C64+C128 drive slot onto `MachineBase.Storage`; implement
   `IIecBusMachine`; default = four 1541s. C128 `lle1571` attach = burst wiring.
5. `machine.iec list/attach/detach` CLI group (disk I/O stays `machine.mount`).
6. `start-c128cpm.bat` → `machine.create c128` → `machine.iec attach 8 lle1571` →
   `machine.mount drive <cpm.d64>` → `machine.run`.
7. Commodore LCD (separate): bridge VIA0 PB(3-5) ↔ a new `IECBus` (lines exist at
   `CommodoreLcdMachine.cs:334`; confirm a DATA-in read path first), then same catalogue applies.

### Open questions (design §7)
- C64/C128 slot migration must be behaviour-preserving (tests are the guard).
- CLCD external IEC needs the VIA0 PB DATA-in read path confirmed.
- `lle1571` on a C64 (non-burst standard serial) — in scope, or restrict the kind per machine?
- Persisted IEC map: typed `Iec` section (preferred) vs `MachineConfig.Extra`.

---

## Deliverables already on disk this session
- `iec-device-slots-design.md` (**v2**, authoritative design).
- This handoff.
- `E:\Dev\Repos\Ronny\RetroCore\src\UI\RetroCore.UI.Sdl2\start-128.bat` — plain C128
  boot, four HLE drives, live `machine.mount drive <path>`. **Works today.** (HLE path does NOT
  boot CP/M.)
- `start-c128cpm.bat` — **intentionally NOT created**; it cannot reach `A>` until Thread B step 4-6
  makes the LLE 1571 attachable in production. Create it at step 6.

Nothing is committed yet (no commit was requested). `pwsh src\eng\scripts\sync-port-status.ps1`
reported in-sync (run again before reporting any `Machines.*` change complete).
