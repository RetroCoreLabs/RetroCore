# Sun-3 legacy vs new NuGet — systematic critical diff

Read-only investigation, 2026-05-17. Compares known-good legacy
`Emulated.Machines.Sun.Sun3.MachineSun3` / `MachineSun3Memory` /
`Emulated.HW.Sun.MMU.Sun3.Sun3MMU` against the new NuGet
`RetroCore.Machines.Sun3` + `Chips.Sun.Sun3MMU` after
this session's six fix layers landed. Goal: enumerate every remaining
behavioural divergence in a single pass so the next session can fix
them as a batch instead of chasing them one runtime trace at a time.

Sources read in full (or in the cited line ranges):

- `E:\Dev\Repos\Ronny\RetroCore\Emulated.Machines\Sun\Sun3\MachineSun3.cs` (610 LOC, full)
- `E:\Dev\Repos\Ronny\RetroCore\Emulated.Machines\Sun\Sun3\MachineSun3Memory.cs` (2799 LOC, all relevant sections)
- `E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\Sun\MMU\Sun3\Sun3MMU.cs` (394 LOC, full)
- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Sun3Machine.cs` (1119 LOC, full)
- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Mmu\*.cs` (8 chip wrappers + translator)
- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Devices\*.cs` (2 OBIO chips)
- `E:\Dev\Repos\Ronny\RetroCore\src\Chips\RetroCore.Chips.Sun\src\Sun3MMU.cs` (482 LOC, full)
- `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.MC68K\src\MC68KCpu.cs` (interrupt accept path only)

Constraint: legacy source NOT modified. No code changes anywhere this
session — this is investigation-only output.

---

## Pair 1 — Machine wiring (MachineSun3.cs ↔ Sun3Machine.cs)

### CRITICAL divergences (boot-blockers)

- [ ] **C1.1 — InterruptAck callback never wired.**
  Legacy `MachineSun3.cs:285` subscribes `_cpu680xx.OnInterruptAck += MachineSun3_OnInterruptAck`,
  which forwards to `MachineSun3Memory.InterruptAck` at
  `MachineSun3Memory.cs:2011-2061`. That method routes per-IPL acks:
  IPL 6 calls `_sccConsole.InterruptAck(0)` to clear the SCC IRQ line;
  IPL 2/5/7 set autovector type. **New `Sun3Machine.cs` has no
  equivalent wiring** — `MC68KCpu.PendingInterruptLevel` is the only
  channel. When the SCC raises IPL 6 it stays asserted because no
  chip-level `InterruptAck()` is called after the CPU takes the
  exception. Once the IRQ line drops on the chip side (e.g. RR3 read),
  the aggregator dispatches on the next edge — but if the PROM ISR
  doesn't issue the right register access, the IRQ stays stuck and
  causes either a repeated interrupt storm or a deadlock waiting for
  the next IRQ that can't fire because the previous one wasn't
  acknowledged. Impact: probable cause of the ~10 M instruction stall
  at `PC=0x0FEFAC34` after the SCC POST test begins issuing
  inter-byte settle delays.

- [ ] **C1.2 — Vector-table ROM overlay at PA 0..0xFFFF is missing.**
  Legacy `MachineSun3Memory.LoadRom` at `MachineSun3Memory.cs:1305`
  installs a second ROM device: `_romVector = new ROM(0, 0x0000FFFF, ..., bytes, "ROM-Vector")`
  that covers the entire low-memory region used by the 68020 exception
  vector table (VA 0..0x3FF = 256 longwords). Legacy `ReadPhysicalByte`
  at `MachineSun3Memory.cs:281-292` checks this overlay BEFORE RAM, and
  `FindMemoryBank` at line 2737 picks `_romVector` first. **New
  `Sun3Machine.BuildBundle` at `Sun3Machine.cs:976-977` only copies the
  first 8 bytes** (SSP + initial PC) into `ramData[0..7]`. Every other
  exception vector at PA 0x008..0x3FF reads zero from RAM. The
  `FC=6 + NOTBOOT=0` translator redirect catches supervisor
  instruction fetches at PA 0..0xFFFF and bounces them to PROM, but
  vector-table reads happen via `MemoryAccess.Read*` with FC=5
  (SupervisorData) or via direct CPU bus reads in `ExceptionHandling`
  — those bypass the FC=6 redirect. Result: any exception (bus error,
  privilege violation, trace) before the PROM's `LoadRom`-time vector
  setup reads PC=0 from RAM and the CPU vectors to PC=0 → double-fault
  halt. Impact: any exception during early POST is fatal.

- [ ] **C1.3 — FC=3 register type 0xF (UART Bypass) handler missing.**
  Legacy `ReadControlSpace` at `MachineSun3Memory.cs:2512-2513` and
  `WriteControlSpace` at `MachineSun3Memory.cs:2587-2591` route FC=3
  reg-type `0xF` directly into `_sccConsole.Read(OBIO_ZS0 | (address & 0xF))`
  / `Write(...)`. The PROM uses this "bypass" path to talk to zs0
  before the MMU is fully programmed (early POST output, serial
  console diagnostics). **New code has no chip wrapper claiming
  upper-nibble `0xF`** (the ControlSpace mapper has IDPROM, PGMAP,
  SEGMAP, CONTEXT, ENABLE, UDVMA, BUSERR, DIAG only). FC=3 reads at
  `0xF0000000+` fall to the `ReturnDefault 0xFF` policy, so any PROM
  serial output via the bypass path silently no-ops. Impact: serial
  POST progress messages never reach the SCC; PROM may also block on
  SCC TX-ready polls that never see the byte clear.

- [ ] **C1.4 — Enable.VIDEO bit write does not propagate to bwtwo.**
  Legacy `WriteControlSpace` at `MachineSun3Memory.cs:2540-2544`:
  ```csharp
  if ((oldEnable ^ _enableReg) != 0 && _displayAdapter != null)
      _displayAdapter.SetVideoEnabled((_enableReg & ENA_VIDEO) != 0);
  ```
  **New `Sun3EnableRegister.WriteByte` at
  `Sun3EnableRegister.cs:136-148`** updates `_reg` and fires only
  `OnNotBootChanged` — never touches the bwtwo. After PROM writes
  `Enable = 0xA8` (NOTBOOT|SDVMA|VIDEO), bwtwo stays disabled and
  draws nothing. Not boot-blocker by itself but invalidates display
  framebuffer test.

- [ ] **C1.5 — OBIO PROM mirror at PA 0x100000 not installed.**
  Legacy `ReadObioRegister` at `MachineSun3Memory.cs:2630-2641` aliases
  OBIO addresses in `0x100000..(0x100000+_promSize-1)` to PROM bytes,
  using `_lastTranslatedVA` to recover the original VA's page offset
  (TME convention — the VA, not the PA, indexes the PROM mirror).
  **New code has no chip in OBIO at 0x100000**. PROM software that
  re-reads itself through this mirror (POST checksum verification, IRQ
  vector reload after VBR change) sees the OBIO default `0xFF`
  instead of PROM bytes. Impact: any PROM ROM-checksum operation
  routed through the mirror returns garbage and fails verification.

### MINOR divergences (post-boot / optimisation / doc)

- [ ] **M1.1 — Clock-throttling cadence.** Legacy `Clock` at
  `MachineSun3Memory.cs:1216-1286` throttles SCC + display + LANCE to
  every 64th CPU tick (`_deviceTickCounter & 0x3F`), SCSI to every
  2nd tick (`_deviceTickCounter & 0x01`), RTC every tick. **New**
  `Sun3Machine.WireSchedulerAndInterrupts` registers everything at
  `cpuHz` so each chip's `Clock(in tick)` runs every CPU instruction.
  Each chip's internal divider absorbs the rate difference but
  perf-cost is ~32× larger per Tick call. Not a boot-blocker.

- [ ] **M1.2 — Sun3x PMMU + PROM patching not ported.**
  Legacy `LoadRom` at `MachineSun3Memory.cs:1311-1476` patches Sun-3x
  PROM bytes to skip the 500M-cycle checksum loop, parity tests, and
  memory-test inner loops. **New** `Sun3Machine` has no Sun-3x
  equivalent — `Sun3xMachine` class doesn't exist yet. Out of scope
  for Sun-3/60 boot.

- [ ] **M1.3 — Console TX capture / `_sccLine` text accumulator
  missing.** Legacy `SccConsole_OnTxData` at
  `MachineSun3Memory.cs:1981-2005` captures characters for the
  `ConsoleOutput` test API. New machine has no equivalent; tests can't
  observe banner text. Not boot-blocker.

- [ ] **M1.4 — Mouse / keyboard / `SunSerialMouse` not wired.**
  Legacy `MachineSun3Memory` constructs `SunSerialMouse(_sccKeyboard)`
  and forwards keyboard events to channel A. **New** machine has no
  mouse, no keyboard mapper. Doesn't matter for PROM boot but
  required for SunOS userspace.

- [ ] **M1.5 — Auto-abort L1-A injection on keyboard reset response
  missing.** Legacy `SccKeyboard_OnTxData` at
  `MachineSun3Memory.cs:1775-1820` answers PROM's `0x01` keyboard
  reset with `{0xFF,0x04,0x7F}` (reset-ack + Type-4 + idle) AND
  patches `0x0FFFE013` to `0x04` so the PROM sees keyboard type even
  if NMI never fires. **New** machine has no keyboard reset
  responder. PROM keyboard probe will eventually time out — happens
  AFTER `PC=0x0FEFAC34` so probably not the current blocker.

- [ ] **M1.6 — `PromFastScsiBusResetSkip` hook missing.** Legacy
  patches `0xFFFFE0BA = 1` at PROM offset 0x910E to skip a 30-second
  PROM SCSI bus-reset settle delay (`MachineSun3Memory.cs:395-400 +
  2069-2080`). Not a boot-to-banner blocker (banner prints before
  SCSI), but slows down full-boot tests.

### INTENTIONAL divergences (deliberate new design)

- [ ] **I1.1** — New uses canonical `SystemBus + MachineBuilder` +
  `IAddressTranslator` plugged into the CPU (`Sun3BootTranslator`
  wraps `Sun3MMU` + `Sun3EnableRegister`) per
  `retrocore-cpu-mmu` / `retrocore-machine-integration`. Legacy uses
  `SystemBusAdapter` + memory-as-ISystemBus. Per the briefing.

- [ ] **I1.2** — FC=3 dispatch lives in `Sun3BootTranslator` (rule 1)
  routed to a dedicated `ControlSpace` (=4) bucket holding the chip
  wrappers. Legacy dispatches at memory-class level. Per the
  briefing's "Option (a)".

- [ ] **I1.3** — `DeviceScheduler` instead of monolithic `Clock`. Per
  the canonical machine pattern.

- [ ] **I1.4** — Display, keyboard, mouse, network, SCSI device
  creation deferred to follow-up commits (see
  `Sun3Machine.cs:1075-1117` "Legacy preservation notes /
  known limitations").

---

## Pair 2 — Memory routing (MachineSun3Memory.cs ↔
Sun3Machine.cs + Sun3InterruptRegister.cs + Sun3BootTranslator.cs +
Sun3MemoryErrorRegister.cs)

Because the legacy file is 2799 LOC and the new dispatch is split
across the translator + the chip wrappers + the bus space mappers, the
diff is sub-sectioned per logical surface.

### Pair 2a — FC=6 boot-mode PROM redirect

- [ ] **C2a.1 (already fixed this session — kept for completeness).**
  Both legacy `ReadMemory` at line 2116 and new `Sun3BootTranslator.Translate`
  at line 136 gate on `FC == SupervisorProgram && NOTBOOT == 0`, with
  no read/write distinction (the legacy uses only FC, matching how
  silicon boot-mode silicon-gates the address bus before the MMU).
  Already verified in commit `1d902df20`.

### Pair 2b — FC=3 control-space dispatch

- [ ] **C2b.1 — UART Bypass (reg type 0xF) handler missing.** See
  C1.3 above. The omission lives in this dispatch surface.

- [ ] **C2b.2 — VAC Tags/Data/Flush + Block Copy (reg types
  0x8/0x9/0xA/0xB) explicit handlers missing.** Legacy
  `ReadControlSpace` at `MachineSun3Memory.cs:2506-2510` returns `0`
  for reads and `WriteControlSpace` at lines 2581-2585 silently
  accepts writes. **New** ControlSpace mapper has no chips claiming
  these upper-nibble windows; the default 0xFF policy returns
  `0xFF` (legacy returned `0`) and writes silently accept (same as
  legacy). The `0xFF` vs `0x00` return-value mismatch is probably
  benign for VAC accesses (PROM doesn't BTST against zero on cache
  ops the way it does for BUSERR), but flag for completeness.

- [ ] **C2b.3 — IDPROM byte indexing.** Legacy
  `ReadControlSpace` line 2480-2483 uses `address & 0x1F` — flat
  32-byte window. New `Sun3IdpromChip.ReadByte` at line 118 uses the
  same `address & 0x1F`. **OK — matches.** Briefing's
  `(address >> 2) & 0x1F` reference is a PROM call-site detail (the
  PROM accesses byte N at FC=3 address N*4), not a dispatch concern.

### Pair 2c — Sun3 MMU translation (Sun3MMU.cs ↔ Chips.Sun/Sun3MMU.cs)

Diffed in detail; the algorithm is preserved verbatim from legacy to
new. The translation walk, PTE format, protection check, ref/mod
update, and PgFrame extraction match line-for-line. Critical
checkpoint:

- [ ] **OK — both default `_segmapFlat[*]` to `255` (PMEG_count-1) on
  Reset** — legacy `MachineSun3Memory.cs:194-201` (in Sun3MMU.Reset),
  new `Chips.Sun/Sun3MMU.Reset` at line 263-275. PROM POST relies on
  the "invalid catch-all" PMEG initialisation.

- [ ] **OK — protection model identical** (SYSTEM + WRITE bits
  produce the same supervisor / user RW table, including the
  user-write-to-RO and user-access-to-system-page faults).

No divergences in pure MMU translation.

### Pair 2d — Interrupt aggregation + IPL push

- [ ] **C2d.1 — Re-arm after CPU services an IPL is not guaranteed.**
  Legacy `IplCheck` at `MachineSun3Memory.cs:1659-1666` drops the
  previous IPL then asserts the new one via
  `_cpu680xx.InterruptControllerSetInterrupt(level, true)`. The
  legacy Cpu680xx model holds the asserted IPL level until explicitly
  deasserted, so the CPU re-takes the interrupt on the next
  instruction if it's still high after IACK clears the previous one.
  **New** `Sun3InterruptRegister.RecomputeIpl` at line 400-446 fires
  `OnIplChanged` only on `ipl != _lastIplDriven`. The hookup in
  `Sun3Machine.WireSchedulerAndInterrupts` at line 483-487 writes
  `_cpu.PendingInterruptLevel = level`. The MC68KCpu auto-clears
  `PendingInterruptLevel` to 0 inside `ExecuteOne` after taking the
  interrupt (`MC68KCpu.cs:241`). On the next instruction the
  aggregator's `_lastIplDriven` still says e.g. 5 — it does NOT
  re-push the same level. If the underlying chip's IRQ line is still
  asserted (e.g. clock NMI fires every 10 ms and the PROM hasn't
  read the Intersil INT register yet to clear it), the CPU never
  takes the interrupt again. **Impact: every interrupt after the
  first one of a given priority gets dropped until the level
  changes.** This is almost certainly the boot blocker. Fix:
  aggregator should re-fire `OnIplChanged` after every IACK, OR the
  machine should drive `PendingInterruptLevel` from a polling check
  in `Run()` instead of edge-triggered, OR `_lastIplDriven` should
  reset to 0 when the CPU's pending level drops.

- [ ] **C2d.2 — Sun-3x NMI edge handling absent.** Out of scope for
  Sun-3/60 boot (Sun-3x is MC68030), flagged for completeness.

- [ ] **M2d.1 — `_intSignals` semantics differ.** Legacy
  `OnDeviceInterrupt` sets `_intSignals |= 1<<ipl` and OR-folds all
  hardware sources. New aggregator's `UpdateIntSignals` rebuilds
  from per-source booleans every call. Functionally equivalent; flag
  only because the new code's semantics are easier to extend (one
  source can drop its IRQ independently of others on the same IPL).

### Pair 2e — OBIO register dispatch

- [ ] **C2e.1 — Memory Error register VAddr write (offset 4..7) does
  NOT clear the parity interrupt.**
  Legacy `WriteObioRegister` at `MachineSun3Memory.cs:2663-2669`: any
  write to VADDR bytes `_memErrCSR &= ~(MEMERR_INT_ACTIVE | MEMERR_ERR_MASK); ... OnDeviceInterrupt(7, false);`.
  **New** `Sun3MemoryErrorRegister.WriteByte` at line 110-120
  silently ignores writes to +4..+7 ("Fault VA is read-only"). If a
  parity error ever fires (currently never, but PROM POST test 0xF0
  for parity may try), the IPL 7 line would stay asserted forever.
  Not a boot-blocker for the current state but a latent bug.

- [ ] **C2e.2 — RTC INT-register read auto-rearm (clock NMI inhibit
  release).** Legacy `ReadObioRegister` at
  `MachineSun3Memory.cs:2604-2611`: reading Intersil INT register at
  offset 0x10 sets `_clockInhibited = false` so the next clock tick
  can re-fire NMI. **New** Sun3InterruptRegister has no
  `_clockInhibited` field; relies on the Intersil7170 chip
  internally toggling `OnInterrupt(true→false→true)` on each
  100 Hz tick. If the chip ports faithfully model the INT-register
  auto-clear, this is handled. Worth verifying.

- [ ] **C2e.3 — Interrupt register write to `_interruptReg` followed
  by `IplCheck()`** — covered: new `Sun3InterruptRegister.WriteByte`
  calls `UpdateIntSignals()` + `RecomputeIpl()`. OK.

### Pair 2f — Per-space unmapped-access policies

- [ ] **OK (already fixed this session, commit `7cbe26c76`).** Legacy
  `MachineSun3Memory.cs:2292-2310` + 2426-2440 vs new
  `Sun3Machine.WireUnmappedAccessPolicies` — OBMEM →
  `BUSERR_TIMEOUT (0x20)` + bus error, VME_D16/D32 →
  `BUSERR_VMEBUSERR (0x10)` + bus error, OBIO/Control →
  `ReturnDefault 0xFF`. Verified line-for-line equivalent.

### Pair 2g — RAM + PROM physical placement

- [ ] **OK — RAM at PA 0..ramEnd, PROM at config.PromBase..promEnd in
  OBMEM space.** Both legacy and new install identically; new also
  installs on the flat-bus surface for `cpu.Reset()` reset-vector
  read.

- [ ] **C2g.1 — Vector-table ROM overlay (PA 0..0xFFFF).** Covered in
  C1.2 above.

### Pair 2h — DMA routing (SCSI / LANCE / DVMA)

- [ ] **C2h.1 (acknowledged in code comments, not a current
  boot-blocker but listed).** Legacy
  `MachineSun3Memory.ScsiDmaRead/Write` (lines 734-800),
  `LanceDmaRead/Write` (lines 808-857), and `LanceDvmaTranslate`
  (line 837) translate DVMA addresses through the MMU. **New**
  Sun3Machine wires neither DMA callback (lines 1115-1117). PROM boot
  doesn't issue SCSI DMA until after banner so not blocking
  `print_banner`, but blocks autoboot / disk read.

---

## Pair 3 — Sun3 MMU (Emulated.HW/Sun/MMU/Sun3/Sun3MMU.cs ↔
Nuget/Chips.Sun/Sun3MMU.cs)

### CRITICAL divergences

(none — the MMU translation algorithm is preserved verbatim)

### MINOR divergences

- [ ] **M3.1** — Legacy MMU's `Read` / `Write` at line 146-261 handle
  FC=3 cases 0x1/0x2/0x3 internally (PGMAP / SEGMAP / CONTEXT) and
  return 0 for cases 0x4/0x5/0x6/0x7. **New** MMU exposes
  `ReadSegmap` / `WriteSegmap` / `ReadPagemapByte` /
  `WritePagemapByte` / `Context` as public helpers, and dispatch is
  done by the dedicated chip wrappers. Cleaner separation; no
  functional divergence.

- [ ] **M3.2** — Legacy has `MemorySpace`, `PageFault`,
  `ProtectionError` properties. New uses `TranslationFault` enum out
  parameter on `Translate`. Intentional new-design decision; the
  fault enum carries more information than the legacy bool pair.

### INTENTIONAL divergences

- [ ] **I3.1** — New is sealed + `IAddressTranslator` (the
  cpu-mmu plug-in pattern) instead of `IOMemoryBase`.

- [ ] **I3.2** — Three translate entry-points (`Translate`,
  `TranslateAtContext`, `TestAddress`) with the `updateRefMod`
  parameter — side-effect-free debugger inspection.

---

## Pair 4 — Boot translator (NEW only — no direct legacy counterpart)

The legacy emulator does the FC=3 / FC=6+NOTBOOT=0 dispatch inline at
`MachineSun3Memory.cs:2111-2135`. The new emulator's
`Sun3BootTranslator` is a clean lift of that logic into an
`IAddressTranslator` wrapping `Sun3MMU` + `Sun3EnableRegister`. Diffed
the three rules:

- [ ] **OK** — Rule 1 (FC=3 → ControlSpace bucket) matches legacy
  intent: legacy returns directly via `ReadControlSpace` /
  `WriteControlSpace`; new dispatches into the `ControlSpace=4`
  memory mapper where chip wrappers live.

- [ ] **OK** — Rule 2 (FC=6 + NOTBOOT=0 → PROM in OBMEM) matches
  legacy line 2116-2135 verbatim including the
  `pa = PROM_BASE | (VA & (PROM_SIZE-1))` mask.

- [ ] **OK** — Rule 3 (delegate to Sun3MMU) matches legacy line 2222
  `_mmu.MapCpuAddress(address, fc, isRead: true)` plus subsequent
  dispatch.

No divergences in the translator itself. The divergence surfaces are
in WHAT the dispatch lands ON (chip wrappers vs full memory-class
dispatch), which is covered by Pair 1 + Pair 2.

---

## Prioritised CRITICAL-fix list (boot-progression order)

Ranked by likely impact on getting past `PC=0x0FEFAC34` to
`print_banner = 0x0FEF0C58`:

1. **[C2d.1] Aggregator re-arm after IACK.** Single biggest suspect.
   PROM POST SCC test sets up the SCC, lets the SCC fire IPL 6, takes
   the interrupt once, the aggregator's `_lastIplDriven` latches at 6
   forever. Next SCC IRQ never reaches CPU. PROM spins at
   `0x0FEFAC34 DBF` waiting for SCC ready that never asserts. Fix:
   either (a) re-fire `OnIplChanged` from the chip side after IACK,
   (b) reset `_lastIplDriven` in the aggregator when the CPU's
   `PendingInterruptLevel` returns to 0, or (c) machine-side polling
   that re-pushes the current `_lastIplDriven` every Tick.

2. **[C1.1] InterruptAck callback wiring.** Closely related to
   #1 — even if the aggregator re-arms, the SCC chip's IRQ line
   may stay high until something calls `_sccConsole.InterruptAck(0)`.
   Legacy did this from `MachineSun3.OnInterruptAck`. New machine
   doesn't wire `_cpu.OnInterruptAck` (or whatever the MC68K NuGet
   exposes for IACK callbacks). Combined with #1, this explains the
   stall.

3. **[C1.2] Vector-table ROM overlay at PA 0..0xFFFF.** Any
   exception during POST before the PROM has written the vector
   table reads PC=0 → double-fault halt. If the PROM is currently
   triggering ANY exception (page fault, privilege, trace) during the
   stuck region, this is fatal. The fact that the machine runs 10 M
   instructions without halt suggests exceptions aren't firing in
   the current pattern, but adding the overlay closes the latent hole
   and matches legacy behaviour.

4. **[C1.3] FC=3 reg-type 0xF UART Bypass.** PROM may use this to
   write POST-progress chars before the SCC IRQ system is up. Missing
   handler → silent data loss → PROM may block on a TX-ready poll if
   the bypass path is also expected to advance the SCC's empty
   counter.

5. **[C1.5] OBIO PROM mirror at PA 0x100000.** PROM may re-read
   itself via this alias during POST verification. Not a critical
   gate but checksum tests routed through the mirror would fail.

Other CRITICAL items (C1.4 / C2b.* / C2e.1 / C2e.2) are
post-`print_banner` concerns or latent bugs that don't block the
current stall point.

---

## Estimated number of additional fixes to reach `print_banner`

**2-4 fixes**, conservatively. #1 + #2 together are very likely
sufficient (they directly explain the observed stall). #3 is needed
for robustness regardless. #4 may be needed depending on whether
v3.0.1 PROM uses the UART Bypass at this stage — verify by checking
whether the PROM's POST output prefix appears via the SCC path before
the stall.

---

## What was NOT modified

- No legacy `Emulated.*` files modified — confirmed by reading-only
  Read tool calls. Pre-existing modified files
  (`Emulated.HW/Sun/SCSI/Sun3/Sun3SIBoard.cs`, `Program.cs`,
  `perf-history.jsonl`) are unrelated to this investigation.
- No NuGet code modified.
- No commits created.
- No `git push` issued.

Single artefact produced: this report at
`E:\Dev\Repos\Ronny\RetroCore\DOCS\Worklogs\2026-05-17_Sun3_Legacy_vs_New_Diff.md`.
