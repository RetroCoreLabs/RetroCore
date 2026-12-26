# HANDOFF — C128 + LLE 1571 drive (for the next LLM)

Date: 2026-06-18. Read this first, then the two plan docs:
`c128-machine-port-briefing.md`, `lle-1571-drive-plan.md`, and the C64 loading
master `c64-loading-cartridge-iec-plan.md`.

## TL;DR of current state (all committed to master, all green)

**Commodore 128** (`src\Machines\Commodore\RetroCore.Machines.C128`) is a real, usable
machine — 36 tests:
- Native mode **boots + types BASIC 7.0** (40-col VIC-IIe + 80-col VDC both render).
- **GO64** → boots "COMMODORE 64 BASIC V2".
- **2 MHz turbo** ($D030), **keyboard** (standard 8x8 + extended $D02F K-lines),
  **disk LOAD/SAVE + IEC** (reuses the C64 stack), **dual-CPU framework** (8502↔Z80
  swap on MMU $D505 bit 0; Z80 runs its BIOS).
- MMU banking + page relocation is expressed through the **MachineBuilder fluent
  model** (`BankedRegion`/`RelocatableRegion`/`GatedIoRegion`/`AlwaysVisibleIo`,
  `MOS8722 : IBankController/IPageTranslator/IIoVisibilityController`), with an
  **O(1) per-page dispatch table** hot path in `PagedMemoryMapper` (rebuilt on
  banking change).
- Registered in **retrocore-cli** (`machine.start c128`) and the **Avalonia UI** gallery.

**Commodore 64**: SAVE, `.d81`, all `.crt` mappers (Ocean/MagicDesk/C64GS/Dinamic/
EasyFlash), per-machine config persistence. 87 tests.

**LLE 1571 drive** (`src\Devices\RetroCore.Devices.IEC\src\Lle\`) — the CP/M
enabler — **PHASE 3 COMPLETE (2026-06-24): a genuine C64 KERNAL `LOAD"…",8,1` completes
end-to-end over the bit-level IEC bus through the real 1571 ROM** — the regression test
`Lle1571IecTests.LoadOverBus_RealKernal_ThroughGenuine1571Rom` is a hard PASS (sentinel
PRG bytes land in C64 RAM). Three independent bugs were fixed to get there: (1) the
unmapped 6526 CIA at $4000 (floating ICR hijacked the ROM IRQ dispatcher → serial
deadlock); (2) the head was parked on the wrong track at mount (the ROM trusts its cached
current-track = directory track 18 and does not bump, so the head must start on 18); and
(3) `GcrDisk.StepHalfTracks` truncated single half-steps to zero (`±1/2 == 0`), so a seek
issued as single half-steps never moved the head. NONE of this was the "two-CPU bit
timing" the older notes assumed. NEXT = P4 burst fast-serial. See the CORRECTED
DIAGNOSIS section below.

## CORRECTED DIAGNOSIS (2026-06-24) — the timing hypothesis below was WRONG

The earlier hypothesis ("byte-level CLK/DATA handshake doesn't converge because the
two CPUs are in averaged 1:1 lockstep, not bit-cell-exact") was **disproved by
instrumentation** (`Lle1571IecTests.Diag_LoadOverBus_TraceStall`, [Explicit]). The
LOAD was a HARD, STATIC deadlock — only **2 bus transitions in 12M instructions**,
not a slow-but-progressing handshake. A timing skew would oscillate; this froze.

**The real Phase-3 blocker (FIXED 2026-06-24):** the 1571's **6526 CIA at $4000 was
left UNMAPPED** (Phase-4 deferral). The genuine ROM's IRQ dispatcher reads the CIA's
ICR at `$400D` FIRST (`LDA $400D / AND #$08 / BEQ <serial>`) to decide whether the
CIA is the interrupt source. With $4000 unmapped, `$400D` floated to `$FF`, bit 3 read
as set on EVERY IRQ, and the dispatcher was permanently hijacked into phantom-CIA
handling — it never cleared the VIA1 ATN/serial IRQ, so the byte handshake deadlocked
(host polling `$DD00` at $EEAC, drive re-entering its IRQ at $9DDE forever).

**The fix** (commit on master): map a quiescent `MOS6526` at `$4000-$7FFF` on the
drive bus (reusing the existing Chips.MOS 6526), ticked by the drive scheduler, IRQ
wired into the drive's wired-OR /IRQ. A reset 6526 returns ICR `$00`, so the dispatcher
correctly falls through to the VIA serial service. Regression test:
`Lle1571IecTests.Cia4000_IsMapped_AndIcrReadsZeroWhenIdle` (ROM-independent). All
17 LLE + 73 Devices.IEC + 14 Buses.IEC + 87 C64 tests green. (Note: this also changed
the drive's idle behaviour — it now services its periodic VIA2 Timer-1 controller IRQ,
so `RealRom_BootsToStableIdleLoop` was updated: the idle PC band is no longer required
to be tight, only confined to the mapped address space. The old tight $EBFF-$EC9B band
was the pre-CIA stuck state.)

**Result:** with the CIA mapped the bit-level serial handshake WORKS — the C64↔drive
command/filename phase now exchanges bytes over the real bus (≈179 transitions). The
"two-CPU timing" co-clocking work is NOT needed for this; do not pursue it.

## PHASE 3 COMPLETE (2026-06-24) — the GCR disk-READ now works end-to-end

After the CIA fix the LOAD stalled one stage later, in the **disk-READ job** (drive
queues a READ of directory track 18, then spins its job-wait loop `$9FB8: LDA $00,X /
BMI`; the head never seeked, job code ZP $04 stayed $80). Instrumentation
(`Diag_LoadOverBus_TraceStall`) verified the head + controller + serial were all fine —
the head rotated and produced valid SYNC + GCR bytes, the controller read & decoded
headers, and ran its $F2B0 pass via both the VIA2 Timer-1 IRQ and the 1541 BRK-forced
path — so the fault was isolated to the **head not following the ROM's seeks**. Two
bugs, both now FIXED:

1. **Head parked on the wrong track at mount.** The genuine 1571 ROM initialises its
   cached current-track variable (ZP $22) to the directory track **18** at power-on and
   TRUSTS it — it does not bump/recalibrate before a read. `Lle1571Drive.MountDisk`
   seeded the head at track 1, so the very first directory read targeted track 18's
   sector header on physical track 1 and never matched. Fix: park the head on track 18
   at mount (matching the ROM's belief). Regression: `MountDisk_ParksDirectoryTrack_EjectClears`.

2. **The half-track stepper never moved on single half-steps.** `GcrDisk.StepHalfTracks`
   computed `_currentTrack + halfTracks / 2` fresh per call, so a single half-step (±1)
   truncated to `±1/2 == 0` and the head never moved no matter how many single half-steps
   the ROM issued — a 17-track seek (34 single half-steps) left the head where it started.
   Fix: accumulate half-steps in a half-track position and derive the full track from it
   (two half-steps cross one full track). Regression:
   `GcrTrackTests.StepHalfTracks_SingleHalfStepsAccumulate_AcrossFullTracks`.

With both fixed, **`Lle1571IecTests.LoadOverBus_RealKernal_ThroughGenuine1571Rom` is a
hard PASS**: the head seeks 18→file-track, the file streams back, and the sentinel PRG
bytes land in C64 RAM. The diagnostic confirms `loaded=True`, head seek range 1..18.
Green: 75 Devices.IEC + 14 Buses.IEC (C64 individual tests pass; the full C64 suite has a
PRE-EXISTING flaky native test-host crash in `LoadFromBasic_RealKernal_LoadsFileToOwnAddress`
that passes in isolation and is unrelated — C64 never references the GcrDisk/Lle1571Drive
code that changed).

## LATEST (2026-06-25) — bus-sniffer decode + a REFUTED hypothesis

New tooling + a decisive negative result, after the crash-recovery re-run:

- **New no-keyboard repro:** `Lle1571IecTests.Diag_C128_BootProbe_SnifferDecode` ([Explicit]). The
  C128's reset-time auto-boot probe of device 8 drives the LISTEN/OPEN/TALK command phase by itself,
  so it hits the SAME no-turnaround stall before READY — no keyboard typing needed. It attaches the
  passive `IecBusSniffer` (`IECBus.AttachMonitor`) and decodes the slow ATN command/data bytes
  straight off the wire.
- **CORRECTION — the wire bytes are NOT corruption.** The sniffer decodes `LISTEN device 8 ($28)`
  then phantom-looking bytes (`$FF`=OPEN 15, `$50`=TALK 16, `$90`, `$6F`…). These are sniffer
  turnaround/EOI FRAMING ARTIFACTS, not corruption — they appear IDENTICALLY in the WORKING slow trace
  below (which boots to READY). Do not chase them. The decisive signal is `reachedReady` + the drive
  fast-arm counters, not the sniffer byte values.
- **REFUTED hypothesis 1 (host fast DATA corrupts the slow command):** per-byte FSDIR + host fast-DATA
  correlation (`C128Machine.FastSerialContribution`). `withHostFastDATA=0`, `withHostFastSRQ=0` across
  265 ATN edges; FSDIR set 1/265. The host FSDIR gate correctly keeps CIA1 fast DATA off under ATN.
- **REFUTED hypothesis 2 (drive fast output / SRQ toggling corrupts it):** drive-side correlation
  (`Lle1571Drive.FastSerialContribution`/`SerDir`) + raw bus counters. `DRIVE withSERDIR=0 fastDATA=0
  fastSRQ=0` and `BUS under ATN: SRQ=0` — NO fast line (host or drive) drives DATA/SRQ during the
  command phase, and SRQ never even toggles on the wire. The "concurrent SRQ disturbs slow sampling"
  theory in the older notes/commits is WRONG.
- **PROVEN MECHANISM (burst on/off control case — `Diag_C128_BootProbe_SnifferDecode(bool burst)`):**
  - **burst=FALSE → the C128 BOOTS TO READY** (`reachedReady=True`, ~3M instr) and conducts a full
    291-event slow IEC dialogue with the 1571 (data flows, drive responds). Drive fast NEVER arms
    (`$37=$00`, `$9D94=0`, `$9DDE=0`). **So a working slow C128↔1571 path EXISTS** — this CONTRADICTS
    the older "burst is mandatory / no slow fallback" claim below; re-baseline on it.
  - **burst=TRUE → hangs at `$E4F5`** (`reachedReady=False`, 10 events). The drive ARMS fast serial
    (`$37=$40`, `$9D94=1`) and then SPINS the armed handler (`$9DDE×3694`).
  - Since no fast line drives DATA under ATN, burst breaks the slow path PURELY via the drive's CIA
    **SP-INPUT clocking**: the input presentation clocks the 1571's 6526 shift register during the
    boot/command phase, fires a spurious SP IRQ, the 1571 IRQ dispatcher arms fast serial and then
    spins in the armed handler instead of running the normal (working) slow ATN service → derail.
- **MAME GROUND TRUTH (2026-06-25) — "don't arm" was the WRONG fix direction.** Ran MAME `c128 -iec8
  c1571` headless with a drive-CPU trace (`mame\rc_cia_trace.txt` → `rc_drive_cia.tr`). Findings that
  overturn the plan above:
  - **MAME's 1571 ALSO arms fast serial during boot.** Its IRQ dispatcher reaches `$9D8D: lda $400d /
    and #$08` → the **SP flag IS set** (MAME's drive received the host's boot fast bytes too) → `$9D92`
    branch NOT taken → `$9D94: bit $02af / $9D97: bmi` falls through → arms: `$9D99 $180f|=$20`, installs
    the armed vector `$02A9/$02AA=$9DDE`, programs VIA2 T1 `$1C05/$1C07=$40`, then `$9DEA: lda $37 / ora
    #$40 / sta $37` (bit6 = ARMED) → `RTI` and **boots normally**.
  - So BOTH emulators arm; **arming is NOT the bug**. Confirmed alignment is already complete: host
    `c128.cpp update_iec` (1473-1498) and drive `c1571.cpp update_iec` (892-910) are byte-for-byte
    identical to ours (`C128Machine.UpdateFastSerialOut` / `Lle1571Drive` `PresentCiaFastInputs` +
    `CombineAndSetOutput`), and our 6526 IRQ mask gate (`(icr & imr)` MOS6526.cs:593) == MAME
    (`mos6526.cpp` update_interrupt). Shift-on-CNT-rising and SP-flag-set-after-8-bits also match.
  - **The real divergence is POST-ARM.** MAME runs the armed handler `$9DDE` ~137× during the 3 s boot
    and the machine PROGRESSES (host reaches READY; per earlier traces the host passes `$E4F5` only
    twice). RetroCore arms identically but then SPINS `$9DDE` (×3694) and the C128 hangs at `$E4F5`
    (drive never asserts CLK to turn around). The armed handler `$9DDE` integrates fast (CIA SP `$400D`)
    + slow (VIA1 IFR `$180D` CA1/ATN) and, when armed, the VIA2 Timer-1 is the fast pacing source
    (`$1C05/$1C07=$40`).
- **REFINED (2026-06-25) — the drive is idle-HEALTHY post-arm; the bug is armed-state ATN command
  reception.** MAME's drive hottest boot PCs are its normal idle loop `$EBFF-$EC3C` (~1990× each) and
  it reaches disk-job/GCR code (4592 hits) — healthy. OUR drive in the burst hang ends at `drivePC=
  $EC2B` — the SAME idle loop — so the `$9DDE×3694` is NOT a pathological spin, just the normal armed
  IRQ rate while idling. The drive is fine. The residual fault is that, once ARMED, the drive's IRQ
  vector is `$9DDE` (the armed handler), and the slow ATN command-byte reception THROUGH that armed path
  is unreliable: `$A7B3 service=7, $80CE atn-reset=7, $813B LT-decode=3, $8132 set-addr=1` and final
  `$79=$7A=$7c=$00` — the drive is addressed only 1 of 7 ATN services, never latches LISTEN/TALK, never
  becomes talker, never asserts CLK → the host hangs at `$E4F5` waiting for the TALK turnaround. MAME
  (also armed) decodes the same ATN commands reliably and the host passes `$E4F5`.
- **CO-TRACE DONE (2026-06-25) — PROVEN our bug; ROM/KERNAL eliminated; bug localized.**
  - **Our C128 KERNAL is a Norwegian variant**, NOT MAME stock: our `kernal.bin` SHA
    `ff57f6e26cb8…` ≠ MAME `318020-03` (`e80ffbaf…`) / `318020-05` (`ceb6e1a1…`). The burst handshake is
    KERNAL-driven, so a stock-KERNAL MAME trace is NOT a valid reference. Built a MAME romset running
    OUR EXACT ROMs (our basic-lo/hi + Norwegian kernal + chargen, keeping MAME's stock 8721 PLA +
    251913 C64-part): written to `mame\roms\c128.zip` (stock saved as
    `mame\roms\c128_stock_backup.zip` — restore it to get stock back). MAME only WARNS on the checksum.
    REBUILD RECIPE (the `%TEMP%\c128rc` staging dir is ephemeral — this is the authoritative mapping;
    source ROMs in `Emulated.Machines\ROMS\C128Roms\`):
      - `basic-4000-lo-part.bin` → `318018-02.u33` AND `318018-04.u33`
      - `basic-8000-hi-part.bin` → `318019-02.u34` AND `318019-04.u34`
      - `kernal.bin`             → `318020-03.u35` AND `318020-05.u35`  (the Norwegian KERNAL)
      - `characters.bin`         → `390059-01.u18`
      - KEEP stock from `c128_stock_backup.zip`: `251913-01.u32` (C64-part) + `8721r3.u11` (PLA, required)
    Then zip those into `mame\roms\c128.zip` (PowerShell `Compress-Archive -Path <files> -DestinationPath
    c128.zip`). `c1571.zip` already holds our `310654-05` 1571 ROM. Current `c128.zip` ALREADY = our ROMs.
  - **DECISIVE: MAME with our EXACT ROMs BOOTS CLEAN to READY** (host idle in editor `$CDCx`, NEVER
    touches `$E4F5`; drive addressed once `$8132=1`, arms once `$9D94=1`, `$9DDE=88`). RetroCore with the
    SAME ROMs hangs at `$E4F5`. **So the bug is 100% in our chip/machine emulation, not the ROMs/KERNAL.**
  - **Localized:** after the boot probe, MAME's armed drive stays in the FAST-SERIAL-aware path
    (ends in `$9A71-$9A7F`) and answers so the host proceeds; OUR armed drive falls back to the SLOW
    main idle (`$EC2B`) and never asserts CLK as talker (`$7a=0`), so our host waits forever at `$E4F5`
    (wait-for-CLK; bus = DATA asserted, CLK released). The host serial code runs identically in MAME
    (`$E400-$E41D`, `$E4D7` release-DATA, RTS) — it just never reaches the `$E4F5` spin because MAME's
    drive responds.
  - RULED OUT this round on top of the earlier list: ROM identity, KERNAL version, IRQ cadence
    (VIA2 T1=`$4000`/16384 cyc, matches MAME), drive health (idle-healthy).
- **NEXT (the actual fix):** cycle-exact diff of the armed drive's serial-RESPONSE path. Re-trace MAME
  (our-ROM `c128.zip`) + drive `:iec8:c1571:u1` AND build the matching RetroCore drive PC ring, and find
  where our armed drive diverges into the slow `$ECxx` main loop instead of staying in the `$9Axx`
  fast-serial-aware responder that asserts CLK. Suspect: our VIA2/`$9DDE` armed path doesn't keep the
  drive in the fast responder (a flag/branch in the `$99xx/$9Axx/$9DEx` integration). Gate:
  `reachedReady=True` in BOTH `Diag_C128_BootProbe_SnifferDecode(true/false)`. Harness: the our-ROM MAME
  `c128.zip` + `mame\rc_boot_trace.txt` (host+drive boot trace, no autoboot).
- **CO-TRACE ROUND 2 (2026-06-25) — DECISIVE REFRAME: the host bug is a FAST-SERIAL DETECTION TIMEOUT,
  not a "drive turnaround" failure.** Re-ran the boot-probe diagnostic (`Diag_C128_BootProbe_SnifferDecode`)
  + diffed the MAME host trace `rc_host_boot.tr` (`:u6`) and drive trace `rc_drive_boot.tr`
  (`:iec8:c1571:u1`). New facts:
  - **MAME's host NEVER reaches `$E4F5`** (the slow wait-for-CLK turnaround). `rc_host_boot.tr` shows
    ZERO hits at `$E4F5/$E4F8/$E4FB/$E4FE`. Instead it runs the command-send loop `$E400-$E421` (×8) and
    the **fast byte-send** routine `$E4D2` (via `$F0E6: jsr $E4D2`), then `$E4D7` release-DATA + RTS.
    OUR host (burst) hangs at `$E4F5`.
  - **The branch is the per-device FAST-SERIAL flag `$0A1C` bit7** (also `$0A3A`/`$0A37` gate the 2 MHz
    clock in `$E573`). KERNAL disasm (`kernal.bin` maps `$C000`, offset = addr-`$C000`):
      - `$E4D2` = FAST send: `sta $95 / jsr $E37C / lda $DD00 / and #$F7 / sta $DD00 / rts` (release DATA, no wait).
      - `$E4E0` = SLOW send+turnaround: `… jsr $E573 / jsr $E560 / jsr $E4D7 / jsr $E545 / $E4F5: lda $DD00 /
        cmp $DD00 / bne $E4F5 / asl / bmi $E4F5` — spins until the drive pulls CLK (the hang).
  - **THE DETECTION LOOP (`$E414-$E421`) is where it is decided.** After sending the ATN command the host
    does: `ldx #$22 / $E416: jsr $E569 (read $DD00 debounced, asl→carry=drive line response) / bcs $E420
    (no response → keep polling) / $E41B: pla,tax / $E41D: jmp $E59F (EARLY EXIT = drive responded →
    device kept FAST)`; loop exhausts → `$E423 … and $0A1C,#$7F / sta $0A1C` (**clears the fast bit →
    device marked SLOW**). MAME host: `$E416×6, $E41D early-exit×4` → drive answered in time → FAST. Ours:
    the loop times out → `$0A1C` bit7 cleared → host uses the SLOW `$E4F5` turnaround **while the drive is
    armed-fast and won't do the slow turnaround → deadlock.**
  - **Drive-side histogram diff (our `Diag` burst vs MAME `rc_drive_boot.tr`):** both ARM (`$37=$40`;
    bytesIn=8 fast bytes clocked in during boot/idle, bitsUnderATN=0). MAME drive: `$80CE(atn-reset)=2,
    $8132(set-addr)=1, $9DDE(armed-hdlr)=88` then turns around (`$C038`/`$1C00`=assert CLK, ×8) and runs
    disk jobs (`$9FB8`). OUR drive: `$80CE=7, $8132=1, $9DDE=3694, $79=$7A=$00` — atn-reset runs 7× and
    keeps clearing the just-latched address; never asserts CLK. The slow (working, burst=OFF) run NEVER
    arms (`$37=$00`, bytesIn=0) so the host stays fully slow and both sides agree.
  - **SNIFFER ARTIFACT WARNING (confirmed):** the decoded "CMD TALK device 16 ($50) / OPEN $FF / ?? $7E /
    ?? $90" lines appear IDENTICALLY in the WORKING slow trace — they are the sniffer mis-framing the
    turnaround/EOI, NOT corruption. Do NOT chase them.
  - **REFRAMED NEXT (the real fix):** make our ARMED drive answer the host's `$E414` detection pulse
    within the `$22`-try window — i.e. stay in / re-enter the `$9Axx` fast responder and toggle the IEC
    line so the host's `$E569` read returns "responded" (early-exit `$E41D`) and KEEPS `$0A1C` bit7 set.
    Then the host uses `$E4D2` fast send (MAME-correct) and never spins at `$E4F5`. Suspect our `$9DDE`
    armed handler / VIA2-T1 path keeps falling to the slow `$EC2B` idle and re-running `$80CE` atn-reset
    (clearing the address) instead of holding the responder. Gate: `reachedReady=True` in BOTH
    `Diag_C128_BootProbe_SnifferDecode(true/false)`. Files: our histogram dumps at
    `%TEMP%\lle1571-c128-bootprobe-sniffer-{burst,slow}.txt`; MAME `rc_host_boot.tr` + `rc_drive_boot.tr`.
- **CO-TRACE ROUND 3 (2026-06-25) — the drive's 6526 output path WORKS; it sends exactly ONE burst byte
  then never continues. Bug is now "burst stream doesn't continue", not detection/gating.** Added drive
  burst-RESPONSE counters to `Diag_C128_BootProbe_SnifferDecode` (`OnCntOutput`/`OnSpOutput`/`OnSerialOutput`
  on `lle.Cia`). Burst-run result:
  - `DRIVE burst RESPONSE: bytesOut=1 cntOutEdges=16 spOutEdges=8` — the drive's 6526 DOES enter
    output mode and shifts out one full fast byte (8 bits × 2 Timer-A underflows = 16 CNT edges).
  - `first byte-out: value=$00 serDir=True hostPC=$E3B6 | cntOut talking(driven)=16 listening(gated-off)=0`
    — the response went out with **SER DIR=1 and ALL 16 CNT edges driven onto the bus** (gating is
    CORRECT, the byte physically reached the wire), and the host was at **`$E3B6`** (the CP/M/KERNAL
    **burst data-RECEIVE** loop `$E3AE-$E3C3`, `LDA $DC0D / AND #$08` polling CIA1 SP), NOT the `$E414`
    detection loop.
  - So our 6526 output shift + the c1571 `update_iec` gating are both verified faithful to MAME
    (`mos6526.cpp serial_output` MSB-first, 2 underflows/bit, CNT toggle; `c1571.cpp update_iec`
    `data &= sp_out` only when `ser_dir`). The drive sends its first data byte fine.
  - **THE REMAINING BUG: the drive sends ONLY 1 byte in the entire 17M-instr run, then both deadlock**
    (drive stuck `$EC2B` armed-idle + `$9DDE`×3694; host falls from `$E3B6` to the slow `$E4F5`). MAME's
    drive streams a byte per Timer-A cadence. So after the first byte's SP-IRQ (`ICR_SP`, our
    `pendingIrq`/`OnByteSent`), our drive's ROM does NOT reload SDR + continue the burst send. Candidate
    causes to check NEXT (in order): (1) the drive CIA SP interrupt after byte-send isn't reaching the
    6502 (ICR mask / `OnInterruptChanged` not firing for the SEND-complete IRQ) so the ROM's send loop
    never re-arms; (2) the drive's CIA Timer A is one-shot, underflowing 16× for one byte then stopping,
    instead of continuous; (3) the ROM is waiting on an inter-byte handshake (host releasing DATA = "ready
    for next byte") that our bus/host doesn't present. Measure with: count drive Timer-A underflows after
    the first byte + whether the drive CIA raises `OnInterruptChanged` on the SP send-complete IRQ.
    Files: `%TEMP%\lle1571-c128-bootprobe-sniffer-burst.txt`.
- **CO-TRACE ROUND 4 / STEP 1 (2026-06-25) — CORRECTION: detection WORKS; the bug is the burst
  data-STREAM (drive sends only 1 byte).** Added a `BurstDetectProbe : IDebuggerHost` on the 8502 that
  counts the detection + turnaround anchors and times the race. Burst-run result:
  ```
  host detect: $E414(loop)=11 entries=11  $E41D(early-exit=FAST)=10  $E423(timeout=SLOW)=1
             | turnaround $E4D2(fast)=3  $E4F5(slow-wait)=4264372  $E3B6(burst-recv)=35
  race: firstDetect@driveInstr=560111 firstResponse@560924 LATENCY=813
  burst bit-rate (driveInstr deltas, 16 CNT edges): 2 2 2 2 … (all 2)
  ```
  - **The fast-serial DETECTION SUCCEEDS** — the host early-exits `$E41D` (FAST) **10 of 11** times and
    uses the fast send `$E4D2` 3×. So Round-2's "detection timeout" reframe was WRONG; Steps 2–3 of the
    plan (detection latency / Timer-A-for-detection) are MOOT. The burst bit-rate is clean (2 drive-instr
    per half-bit, exactly 16 CNT edges = one perfect byte), so Timer-A pacing is fine.
  - **THE ACTUAL BUG: the drive→host burst DATA STREAM stops after ONE byte.** The host enters the burst
    data-receive loop `$E3B6` (`LDA $DC0D / AND #$08`, poll CIA1 SP) **35 times** expecting a stream, but
    the drive's 6526 completes only `bytesOut=1`, then the drive returns to idle (`$EC2B`). Starved of
    byte 2 the host eventually falls to the slow `$E4F5` and spins 4.26M× (the hang).
  - **REDIRECTED NEXT:** find why the drive sends only 1 burst byte. Candidates (measure in order):
    (1) the drive's CIA SP send-complete IRQ (ICR bit3, our `_m6526_update_irq` sets it) isn't re-arming
    the ROM's send loop; (2) the ROM's burst-send routine (`$83xx` — post-byte PCs showed
    `$8342/$8346/$834D…$836E`) sends 1 byte per call and waits on an inter-byte handshake on the slow
    CLK/DATA lines that our host/bus interaction doesn't complete; (3) the ROM only ever queued 1 byte
    (SDR written once) because it thinks the transfer is done. DECISIVE measurement: count drive CIA SDR
    writes vs `bytesOut`, and disassemble the 1571 ROM `$8340-$8370` burst-send loop to read the actual
    per-byte protocol (the ROM IS the spec). The drive→host stream + its handshake is the last gap before
    CP/M sign-on. Files: `%TEMP%\lle1571-c128-bootprobe-sniffer-burst.txt`.
- **CO-TRACE ROUND 5 / ROM-LEVEL (2026-06-25) — disassembled the 1571 burst routines; root cause is the
  LISTEN/TALK latch being wiped; ICR-clear ruled out.** Disassembled `1571-rom.310654-05.bin`
  (`<Docs>/RetroCore/Drives/1571/ROMs`, maps `$8000`):
  - **`$81CE`** turnaround setup: `lda $180F / ora #$02 / sta $180F` (SER DIR/talk) + `lda $400E / ora #$40`
    (CIA SP→OUTPUT) + `sta $400D #$08` (enable SP IRQ). **`$81A6`**: `lda #$00 / sta $400C` — sends ONE
    `$00` handshake byte, waits `bit $400D / beq` (SP flag), switches SP back to input. **This `$00` IS
    our `bytesOut=1`** — it is the fast turnaround handshake, NOT a data byte.
  - **`$D107`** is a COMMAND-TABLE LOOKUP (`lda $83 / cmp #$13 / … lda $022B,x / … sec/clc rts`), and the
    **`$8342` loop** (`jsr $D107 / bcs … / lda $84 / and #$F0 / cmp #$F0 / beq cont / jmp $8366`) is a
    command dispatch that **exits to idle** (`$8366: sta $37=0 disarm / jmp $EBE7`) when `$84 & $F0 != $F0`.
    So the drive does the turnaround then finds NO channel work and idles — it never streams data.
  - **`$80CE` (atn-reset) = the latch killer:** `sei / lda #$00 / sta $7C / sta $79 / sta $7A / ldx #$45 /
    txs / …` — clears the LISTEN(`$79`)/TALK(`$7A`) latch AND resets the stack. **`$8126`/`$8132` SET the
    latch** (`lda #$01 / sta $7A` talk; `sta $79` listen). Our run: set-addr once, but `$80CE` ran 7× and
    wiped it → final `$79=$7A=$00` → drive has no talk channel → sends only the `$00` handshake → idles →
    host (polling `$E3B6` 35×) starves → falls to `$E4F5`.
  - **`$9DDE` armed handler** (`pha…/ lda $400D / and #$08` SP flag → if set re-arm `$37|=$40` + RTI; else
    `lda $180D / and #$02` VIA1 CA1/ATN edge → `bit $1801` clears it → ATN service `$80CE`). The 3694 count
    is just the healthy VIA2-T1 idle rate over the 17M-instr hung run, NOT a spin (`$9DDE` SP-path on idle).
  - **RULED OUT:** the CIA ICR-read-doesn't-clear hypothesis — `_m6526_read_icr` (MOS6526.cs:434-435) sets
    `data=icr; icr=0`, so `$400D` reads clear the SP flag correctly (and this is burst-only anyway: the
    slow path never sets the SP flag).
  - **THE UNRESOLVED FORK (cause vs symptom):** is `$80CE`×7 a SPURIOUS re-service (our VIA1 CA1 edge/flag
    re-latches while ATN is held, wiping the latch mid-command) — OR the HOST RETRYING a failed first
    turnaround (7 fresh ATN assertions)? Distinguishing needs a cycle-aligned first-turnaround diff: capture
    our drive PC ring from the FIRST `$80CE` for ~2-3k instr and diff against MAME `rc_drive_boot.tr` at its
    first `$80CE`. That pinpoints the single first divergence. (Pragmatic alternative on file: VICE-style
    whole-byte CIA-to-CIA burst delivery, sidestepping the bit-level race entirely.)
- **CO-TRACE ROUND 6 / FIRST-$80CE (2026-06-25) — the first divergence is an IEC ATN-handshake stall in
  the drive's command-receive wait.** Captured our drive PC stream from the FIRST `$80CE` atn-reset. After
  the reset the drive runs the ack setup and then SPINS:
  ```
  $80CE…$80DA (clear $79/$7A, reset stack) → $81B2-$81CD → $80DD-$80E3 → $E9B7(release CLK?) →
  $80E6 jsr $E9A5 (lda $1800/ora #$02 = assert DATA-ack/PB1) → $80EC ora #$10 (set ATNA/PB4) →
  $80F1: lda $1800 / $80F4 bpl $815A (exit if ATN released) / $80F6 and #$04 (CLK-IN/PB2) /
  $80F8 bne $80F1   ← SPINS while ATN held AND CLK-IN asserted
  ```
  - So at the first ATN command the drive asserts DATA (acknowledge) + ATNA, then **waits for the host to
    RELEASE CLK** (`$80F8 bne` loops while PB2/CLK-IN = asserted) before it will clock in the command byte
    (`$80FA jsr $82CA`). It exits only when CLK drops or ATN releases. It stays stuck → ATN-handshake
    deadlock: the drive waits for the host to drop CLK; the host (slow ATN-command send) waits on the
    drive's side of the RFD handshake. (This first stall is likely transient — broken when the host finally
    drops ATN — but it is the FIRST point our drive and MAME's diverge, and it cascades into the
    latch-wipe/retry storm: `$80CE`×7.)
  - **THIS is the cycle-exact fork to chase:** the slow ATN handshake (CLK/DATA RFD) interacts with the
    burst arming. With burst OFF the SAME `$80F1` wait resolves fine (the slow path boots+LOADs); with
    burst ON the drive's CIA fast-serial state perturbs the CLK/DATA timing so this first handshake stalls.
    NEXT: a cycle-aligned DUAL co-trace (host `:u6` + drive `:iec8:c1571:u1` interleaved) across the first
    `$80CE`, with loop-collapsing, to see exactly which side fails to advance the CLK/DATA RFD handshake —
    compare our host+drive against MAME's. The single-side PC ring (now in the diagnostic,
    `STEP1 first-$80CE drive PCs`) shows the stall but not which side stalls first. Pragmatic alternative
    still on file: VICE-style whole-byte CIA-to-CIA burst delivery (bypasses the bit-level CLK/DATA race).
- **DECISION (2026-06-25, user):** implement the **VICE-style whole-byte CIA-to-CIA burst delivery FIRST**
  (validate CP/M sign-on), then ALSO implement the cycle-exact bit-level fix LATER. So: ROUND-7 work =
  whole-byte path gated behind `BurstWiringEnabled` (slow path untouched); a later round revisits the
  bit-level CLK/DATA timing for full hardware faithfulness.
- **ROUND 7 / WHOLE-BYTE (#1) — infrastructure landed; deadlock MOVED off `$E4F5` (partial win).**
  Implemented the VICE-style whole-byte CIA-to-CIA burst path (MIT clean-room, modeled on VICE
  `c128fastiec.c` / `ciacore_set_sdr`):
  - **MOS6526 additions (production, additive — 318 Chips.MOS tests still green):** `OnSdrWrite` event
    (fires on every SDR `$0C` write), `SerialInputMode` property (CRA bit6=0 = listener), and
    `DeliverFastSerialByte(b)` (the `ciacore_set_sdr` shortcut — writes SDR + raises SP IRQ, but ONLY
    if the chip is a listener; returns false otherwise).
  - **Validation test `Diag_C128_BootProbe_WholeByteFastSerial`** (`[Explicit]`): bit-level fast wiring
    OFF (`BurstWiringEnabled=false`, `BurstFastSerialInputsEnabled=false`) so the IEC wires carry only
    the slow ATN/command/detection; whole-byte cross-wire = `host.Cia1.OnSdrWrite → (FSDIR) →
    lle.Cia.DeliverFastSerialByte` and `lle.Cia.OnSdrWrite → host.Cia1.DeliverFastSerialByte`.
  - **RESULT: `host->drive=1, drive->host=1` (channel works), and the host moved off `$E4F5` to `$E56F`**
    (a slow `$E569` read loop) — **the burst-turnaround deadlock is GONE**. But only ONE byte flows each
    way then it stalls; the boot doesn't reach READY yet. So the approach is sound (VICE-proven) and the
    plumbing works; what remains is the STREAM CONTINUATION (after the first whole-byte each way the
    transfer doesn't proceed).
  - **ROUND 7b — diagnosed the stall: pure whole-byte breaks the slow-DATA capability DETECTION.**
    Instrumented attempts vs accepted: `SDR writes host=1 drive=1, drops=0`; final `hostFSDIR=False,
    hostCia1inputMode=True, driveSerDir=False, driveCiaInputMode=True`. So both sides do exactly ONE
    handshake byte then STOP writing SDR, and the host falls to the slow `$E569` read loop (`$E56F`). The
    reason: the C128 capability detection **reads the physical slow DATA line** (`$E569: lda $DD00 / cmp /
    asl`), but pure whole-byte BYPASSES the IEC wires — so detection never sees a fast response and the
    host concludes SLOW (it then expects a slow turnaround the armed drive won't do).
  - **REFINED DESIGN (this is the HANDOFF's original "whole-byte for the RECEIVE side", now proven):**
    keep the **bit-level SEND** (talker drives bus DATA/SRQ — so the capability detection on the slow DATA
    line still works) but make the **RECEIVE side whole-byte** (the listener does NOT clock its CIA from
    the bus bit-by-bit — that bit-level receive is the proven collision per the old bisect — instead it
    takes the whole byte via `DeliverFastSerialByte` on the peer's SDR write). NOT pure whole-byte (which
    kills detection) and NOT pure bit-level (which collides on receive). Implementation: split the
    send/receive gating that is today one flag each — in `C128Machine` (`UpdateFastSerialOut` = SEND keep;
    `UpdateIecInputMask` fast-input presentation = RECEIVE drop, replace with whole-byte) and in
    `Lle1571Drive` (`CombineAndSetOutput` = SEND keep; `PresentCiaFastInputs` = RECEIVE drop, replace with
    whole-byte). Avoid double-delivery: when whole-byte receive is on, the bit-level CIA input clocking
    must be disabled so the listener doesn't also build the byte from the bus. Files:
    `%TEMP%\lle1571-c128-wholebyte.txt`.
- **ROUND 7c — HYBRID (bit-level SEND + whole-byte RECEIVE) implemented; #1 is NECESSARY but NOT
  SUFFICIENT — the drive-TALK turnaround is a separate blocker for #2.** Added gated knobs
  `BurstReceiveWholeByte` to both `C128Machine` and `Lle1571Drive` (default OFF): keep the bit-level SEND
  (talker drives bus DATA/SRQ → detection works) but the listener no longer clocks its CIA from the bus
  (`PresentCiaFastInputs` / `UpdateIecInputMask` hold SP/CNT released); the byte arrives via
  `DeliverFastSerialByte`. Validation (`Diag_C128_BootProbe_WholeByteFastSerial`, knobs ON):
  - `SDR writes host=8 drive=1, drops h2d=0 d2h=0` — **the host now streams 8 fast bytes to the drive
    with ZERO collisions/drops, and the capability detection works (bit-level send restored)**. So the
    whole-byte RECEIVE cleanly fixes the bit-level receive collision — #1 does its job.
  - BUT the **drive still sends only ONE byte back (`d2h=1`) then idles (`$EC2B`)**; the host waits at
    `$E4F8`. So the drive never latches TALK / never streams data back — the SAME `$80CE` atn-reset
    latch-wipe from rounds 5–6, INDEPENDENT of bit-level-vs-whole-byte.
  - **CONCLUSION: #1 (whole-byte receive) is the correct, necessary fix for the receive collision and is
    now in (gated). It is NOT sufficient — the drive-TALK turnaround (drive must latch TALK and stream)
    is a distinct blocker that needs #2 (the cycle-exact first-`$80CE` diff: why our armed drive runs
    atn-reset 7× and loses the address vs MAME's 2×).** Slow-LOAD + C128 boot regressions green; knobs
    default OFF so production is untouched. NEXT = #2 on the drive-talk turnaround. Files:
    `%TEMP%\lle1571-c128-wholebyte.txt`.
  - **ROUND 7d — SHARP #2 TARGET: the drive is NEVER addressed as a TALKER.** With whole-byte receive ON,
    the drive command-phase counters are: `$80CE(atn-reset)=7` (UNCHANGED from bit-level — so the
    atn-reset storm is driven by the SLOW ATN line, not the fast receive), `$8126(set-TALK)=0`,
    `$8132(set-LISTEN)=1`, final `$79=$7A=$00`. **The drive decodes exactly ONE LISTEN and ZERO TALK
    commands** — so it never becomes a talker and never streams file data; the host (having sent 8 fast
    bytes) waits forever at `$E4F8`. So #2 is precisely: the drive's SLOW ATN command decode in the armed
    state is unreliable — 7 ATN services yield only 1 successful address latch (a LISTEN) and never a
    TALK. The cycle-exact diff must find why our armed drive re-services ATN 7× and misses the TALK that
    MAME decodes. This is independent of the fast-serial path (whole-byte didn't change it).
- **ROUND 7e — #2 PINNED to the byte: the drive's slow ATN receive is CORRUPTED in the armed state.**
  Captured the actual command bytes the drive receives under ATN (read `Cpu.Registers.State.A` at `$80FD`,
  right after `jsr $82CA`): **`$28 $3F $94 $3F $90 $3F $A0`**.
  - `$28` = LISTEN 8 (CLEAN, decoded → set-LISTEN=1); `$3F` = UNLISTEN (clean). But every byte AFTER an
    UNLISTEN is GARBLED: `$94`, `$90`, `$A0`. Decisive: **`$90` = `$48` (TALK 8) shifted LEFT by exactly
    one bit** (`0100 1000` → `1001 0000`). So the TALK command is mis-received → `$90 & $60 = 0` → not a
    command → the drive never latches TALK (`$8126=0`) → never streams. THAT is why CP/M starves.
  - **It is NOT the host fast bus-out:** added a gate releasing the host's `_iecFast` DATA/SRQ while ATN is
    asserted (whole-byte mode) — the received bytes were UNCHANGED. So the corruption is the DRIVE's slow
    bit-bang receive itself being disrupted in the armed state (the VIA2-T1 free-run / `$9DDE` IRQ + the
    post-UNLISTEN turnaround leave the next byte's bit-sampling off by one). A clean, deterministic 1-bit
    left-shift = the receive catches one spurious leading CLK/DATA edge at the turnaround.
  - **This is squarely the #2 cycle-exact task.** The fix needs the dual host+drive cycle-aligned co-trace
    across the UNLISTEN→TALK turnaround to find the spurious edge / off-by-one in the armed slow receive
    (`$82CA` + the `$80F1` wait), compared to MAME. Harness ready (`Diag_C128_BootProbe_WholeByteFastSerial`
    now prints the received command bytes; MAME `rc_drive_boot.tr`). Whole-byte (#1) is in + correct; the
    armed slow-receive bit-alignment (#2) is the last blocker. Slow-LOAD + boot regressions green; all new
    code gated (default OFF).
- **ROUND 7f — the cycle-exact TENSION proven BOTH ways (this is the crux of #2).** Made the drive
  whole-byte SEND too (`CombineAndSetOutput` skips the fast SP/CNT bus contribution when
  `BurstReceiveWholeByte`), so the drive never drives fast on the shared bus:
  - **Drive fast-send OFF (whole-byte both ways):** `$80CE` atn-reset **7→1**, received byte `$28` clean,
    and **the LISTEN latch SURVIVES (`$79=$01`)** — the slow-receive corruption is GONE. BUT `host=1`
    SDR write, host parks at `$E56F` (slow): the capability **detection concludes SLOW**, because it keys
    off the drive's FAST response on the bus, which is now absent.
  - **Drive fast-send ON (round 7c hybrid):** detection works (host writes 8 SDR, commits fast), but the
    drive's own fast SEND overlaps its slow receive → `$48` TALK → `$90` (latch wiped, `$79=$00`).
  - **CONCLUSION — the irreducible cycle-exact problem:** the C128 capability detection REQUIRES the
    drive's fast response on the bus, and that same fast response (driven bit-level) OVERLAPS and corrupts
    the drive's concurrent slow ATN-command receive on the shared DATA line. On real HW / MAME the fast
    capability byte and the slow command bits are SEPARATED in cycle-time so they never collide; our
    emulation overlaps them. So #2 is definitively a TIMING-SEPARATION problem, not a wiring one — it
    needs the drive's fast response to fall in the correct cycle window relative to the slow receive.
    Fixing it requires the cycle-aligned dual co-trace (host `:u6` + drive `:iec8:c1571:u1`) across the
    UNLISTEN→TALK turnaround vs MAME to place the fast byte in the right window — OR modelling the C128's
    capability detection to read the WHOLE-BYTE channel state (so pure whole-byte both ways works and the
    bus is never touched by fast, exactly as VICE does — VICE does not simulate the bus-level detection).
    The latter (VICE-style: make detection succeed off the whole-byte path, drop bit-level fast entirely)
    is likely the cleaner finish for #1, with the cycle-exact bit-level left to #2. All gated (default
    OFF); slow-LOAD + boot regressions green. Files: `%TEMP%\lle1571-c128-wholebyte.txt`.
- **ROUND 7g — #1 detection-bridge attempt → DEFINITIVE: #1 and #2 are NOT separable; both need the
  armed-state cycle-exact flow.** Added a VICE-style "assume fast" bridge (`ForceFastDetect` IDebuggerHost:
  re-set `$0A1C` bit7 after the KERNAL's detection-timeout clear at `$E430`) on top of the clean
  whole-byte config (drive fast-send OFF). Result: `forcedFast=0` — **the host never even reaches the
  detection** (`$E433` never hit); it parks at `$E56F` (the slow `$E569` wait) after sending LISTEN. The
  drive receives `$28` LISTEN cleanly and latches it (`$79=$01`), but then — armed — it returns to its
  idle loop (`$EC31`) instead of continuing the slow protocol (releasing DATA = ready-for-data so the
  host can send the secondary/next byte). So the host waits forever for a handshake step the armed drive
  never performs.
  - **CONCLUSION (definitive, after rounds 7a–7g): the remaining blocker is the ARMED 1571's protocol
    FLOW, and it is the same problem whether bytes move bit-level or whole-byte.** The whole-byte channel
    (#1) correctly DELIVERS bytes (proven: h2d/d2h with zero drops, clean slow receive when drive
    fast-send is off), but completing a LOAD/CP/M transaction requires the armed drive to (a) receive each
    slow ATN command without the fast send corrupting it, (b) continue the slow handshake between bytes,
    and (c) latch TALK and stream — all of which depend on cycle-exact timing of the armed state
    (VIA2-T1 IRQ cadence + the fast/slow interleave). #1 cannot be validated end-to-end without that. So
    **#1 (whole-byte) is the correct DELIVERY mechanism and stays in (gated); the CP/M sign-on gate is now
    entirely #2: make the armed 1571's command-receive + handshake-continuation + TALK-latch cycle-exact
    vs MAME.** The exhaustive characterization above (the exact corrupt byte, the latch-survival when
    fast-send is off, the idle-after-LISTEN) is the spec for #2.
  - **#2 starting point:** with drive fast-send OFF the slow receive is CLEAN and the LISTEN latch
    survives — so begin #2 from THAT config (clean receive) and fix the armed drive's
    "continue-after-LISTEN" flow (why it idles at `$EC31` instead of looping for the secondary), then the
    TALK latch + stream. Co-trace the armed drive `:iec8:c1571:u1` post-LISTEN vs MAME `rc_drive_boot.tr`.
- **ROUND 7h — #2 traced to the ATN/secondary timing: ATN releases before the drive captures the
  secondary.** Full ROM flow of the armed LISTEN path (clean whole-byte config):
  - `$80FA jsr $82CA` (recv byte) → decode → `$8155: bit $1800 / bmi $80FA` = loop back for the next
    command byte WHILE ATN asserted. On ATN release → `$815A` → LISTEN → `$816E jsr $8199` (armed) →
    wait CLK → `$81CE/$81A6` send the `$00` capability ack → `$8171 jsr $8342` (dispatch).
  - Instrumented counts: `$8155=1, $80FA=2, $815A=1, $816E=1, $8171=1`. ATN edge log:
    `↓@$EAB7 ↑@$EABA` (brief reset blip) then `↓@$EC4B ↑@$8317`. So in the real command: drive gets
    LISTEN (`$28`), `$8155` sees ATN still asserted → loops to `$80FA` for the **secondary** (recv-next=2),
    **but ATN releases while the drive is mid-receive of that 2nd byte (drive PC `$8317`, inside `$82CA`)**
    → secondary LOST → drive takes the ATN-released path, sends `$00`, dispatches on a stale channel
    (`$83/$84` never set) → idles (`$EC31`). Host waits forever at `$E569`.
  - **So #2's root: a host↔drive ATN/command TIMING disagreement** — ATN drops after LISTEN before the
    drive latches the secondary/open-channel byte. (Drive received only `$28`; `$8132` set-LISTEN=1,
    `$79=$01` survives — the receive itself is clean now, it's the ATN window that's wrong.)
  - **NEXT (the actual #2 fix, needs the DUAL co-trace):** correlate the HOST side — does the C128 KERNAL
    send the secondary/open under ATN at all in burst, and exactly when does it drop ATN relative to the
    bytes? Capture host `:u6` command-send (`$E5xx`/CIA2 ATN) + drive `:iec8:c1571:u1` cycle-aligned, vs
    MAME. Either the host drops ATN too early in our model (CIA2 ATN-out timing) or the drive's `$82CA`
    2nd-byte receive is too slow to catch the secondary before ATN drops. The harness now prints the
    drive cmd-loop counts + ATN edge log (`Diag_C128_BootProbe_WholeByteFastSerial`); add the host-side
    ATN/command trace next. This is the last gate before CP/M sign-on.
- **ROUND 7i — #2 is a protocol-FLOW stall (not corruption, not oscillation); the armed drive owes the
  host a slow handshake it never performs.** Host PC at ATN edges: ATN asserted `@hostPC=$E37C`, released
  `@hostPC=$E4DF` (the RTS of the fast-send routine `$E4D2`). So the host sends LISTEN, releases ATN, and
  sits in the `$E569`/`$E56F` area waiting on `$DD00` (slow CLK/DATA in). Whole-run bus edges = **CLK=40,
  DATA=20** → the bus is STABLE (NOT oscillating; the round-7e `OnBusChanged→UpdateFastSerialOut` change is
  clean). So the host is in an outer loop waiting for the drive to TOGGLE a slow line, and the armed drive
  — having received LISTEN, sent the `$00` fast ack, and dispatched to idle (`$EC31`) — never performs
  that slow "ready" handshake. **It is a flow/handshake misalignment, not a data corruption.**
  - **State of #2 after 8 rounds (7a–7i): fully characterized, needs the dual co-trace to fix.** The
    armed 1571 ↔ C128 burst command/handshake sequence is misaligned: the host sends LISTEN (fast,
    releases ATN at `$E4DF`) then waits for the drive's slow ready-signal; the drive acks fast then idles.
    Resolving WHICH side owes the next edge (and when) requires cycle-aligned host+drive tracing with bus
    line states, compared to MAME — incremental single-side instrumentation has reached its limit (it has
    pinned every symptom: clean receive, `$48→$90` only when drive drives fast, latch survival, LISTEN
    received, ATN-release-before-secondary, stable-bus idle-stall).
  - **THE concrete next build:** a cycle-aligned dual trace. MAME side: `mame c128 -iec8 c1571 -debug
    -debugscript` tracing BOTH `:u6` (host) and `:iec8:c1571:u1` (drive) with the IEC line state, across
    the first LISTEN→data exchange. Our side: a combined host+drive PC+bus-line ring (the
    `Diag_C128_BootProbe_WholeByteFastSerial` harness already logs drive cmd-loop PCs + ATN edges with
    both PCs + bus-edge counts — extend it to a full interleaved ring). Diff to find the first handshake
    edge our drive/host fails to produce. Whole-byte (#1) is in + correct (clean delivery); this flow
    alignment is the last gate before CP/M sign-on.
- **★★★ ROUND 7j — BREAKTHROUGH: the 1571 CPU must run at 2 MHz during C128 burst. C128 now BOOTS TO
  READY over the LLE-1571 burst path. ★★★** (User's insight: "maybe the drive CPU needs to run at a
  different speed than the CPU in the Commodore.") Exactly right — the real 1571 switches its 6502 (and
  VIAs + CIA) to **2 MHz** during C128 burst fast-serial (and 1571-native MFM); our drive was hardwired
  to 1 MHz, so every handshake response fell outside the C128's burst windows.
  - **Control = VIA1 Port A `$1801` bit 5** (MAME `c1571.cpp`: `BIT(data,5)` → 16 MHz/8 = 2 MHz vs /16 =
    1 MHz, also rescales the CIA + both VIAs; VICE `via1d1541.c` → `drivesync_set_1571` →
    `clock_frequency = 2`). 1 = 2 MHz, 0 = 1 MHz. This is the SAME Port A we already read for SER DIR (PA1).
  - **Implemented (production):** `Lle1571Drive.ClockMultiplier` (default 1); `OnVia1PortAOutput` now sets
    it from PA5 (`(data & 0x20) ? 2 : 1`); `Tick` budgets `ClockMultiplier` drive-cycles per host φ2 and
    drains via a while-loop; `AdvanceReadHead` divides bits-per-cycle by `ClockMultiplier` so the GCR disk
    read stays real-time-constant at either speed (VICE does this via `rotation_init` on the 1↔2 MHz flip).
  - **RESULT: `reachedReady=True`** (was False) — the C128 boots to READY with the genuine-ROM 1571 on the
    burst path. The drive now latches **TALK** (`$8126=1`, was 0), receives the full command protocol
    (`$28 $FF $3F $28 $FD $3F $28 $6F $3F $48 $6D $5F …` — real LISTEN/secondary/TALK/UNTALK), and a
    **261-byte drive→host stream flows** (was 1). Config: whole-byte (#1) + ROM-driven 2 MHz.
  - **Regressions green:** slow-LOAD (LLE 1571), Chips.MOS 318, Devices.IEC 78 — the `AdvanceReadHead`
    compensation keeps GCR reads correct; default (PA5=0) is unchanged.
  - **STILL OPEN:** the synthetic `LOAD"TEST",8,1` sentinel doesn't land yet (`loaded=False`) — chase
    next (likely the burst data-receive tail or the 2 MHz during the GCR read of the file). And re-test
    whether the BIT-LEVEL path also works now with 2 MHz (the 2 MHz may be the true root cause and
    whole-byte #1 may be optional). Then run the REAL CP/M autoboot (`Diag_C128_CpmAutoBoot_RealDisk`).
- **ROUND 7k — with 2 MHz the BIT-LEVEL burst also boots (whole-byte #1 is OPTIONAL); CP/M boots BASIC
  over burst but the boot-sector DATA read is the next layer.**
  - **Re-ran the bit-level burst boot-probe (`Diag_C128_BootProbe_SnifferDecode(true)`) — now `reachedReady
    =True`, `bytesOut=261`, `$8132 set-addr=6`.** So the 2 MHz fix makes the EXISTING bit-level burst path
    work end-to-end; the whole-byte (#1) machinery is NOT required (it stays in, gated, as a clean
    alternative, but 2 MHz alone unblocks the handshake). Production fix = just the PA5→2 MHz control + the
    existing bit-level burst flags.
  - **CP/M autoboot (`Diag_C128_CpmAutoBoot_RealDisk`, burst ON):** the C128 now reaches BASIC READY over
    the burst path (was stalling at `$E4F5`), BUT the auto-boot's boot-sector read fails — `$0B00` buffer
    = `03 00…` not `CBM`, `ranBootCode=False`, drive seeked to track 35. With burst OFF the boot-sector
    read WORKED (got the boot code). So the burst COMMAND handshake is fixed, but the burst DATA payload
    read (sector/file bytes) returns wrong data — same signature as the boot-probe `loaded=False` (LOAD
    sentinel not landing, in BOTH bit-level and whole-byte).
  - **NEXT (narrowed): the burst DATA-transfer / GCR-read-at-2 MHz.** The handshake + command phase work;
    the file/sector data doesn't land. Two suspects: (a) the drive's GCR disk read is corrupted while PA5
    holds 2 MHz during the read (check whether `ClockMultiplier` is 2 during the motor-on read and whether
    `AdvanceReadHead`'s `/ClockMultiplier` is bit-exact over a 256-byte sector); (b) the burst data-byte
    framing/tail (EOI/count) on the drive→host stream. Both bit-level and whole-byte show it, so it is the
    data path, not the bit timing. This is the last layer before CP/M sign-on — the core handshake blocker
    (the whole point of rounds 1–7i) is SOLVED by the 2 MHz fix.
- **★ ROUND 7l — CP/M now boots all the way to the LOADER (boot sector read + Z80 start) with the 2 MHz
  fix and burst WIRING OFF. ★** Two changes + a decisive A/B:
  - **Precise `AdvanceReadHead` 2 MHz compensation (production):** divide by `ClockMultiplier` at the
    OUTPUT (`denom = 1024·mult`, carry full remainder) instead of truncating the per-instruction product —
    the old truncation drifted GCR alignment over a sector. (No-op at 1 MHz; regressions green.)
  - **A/B on the real CP/M autoboot (`Diag_C128_CpmAutoBoot_RealDisk`):**
    - **burst WIRING OFF + 2 MHz (BEST):** boot buffer = **`CBM`**, `sawBootCode/ioinitReturned/
      reachedJMP_FFD0/reachedFFD0 = True`, **`z80Started=True`**, then the 8502 runs the CP/M LOADER
      ($CDxx/$CExx/$F7xx + the `$02A8/$02AB` fast-serial vectors) with the drive reading ($F9CD, motor on,
      track 1). Drive mostly 1 MHz (0.3M steps@2MHz). FURTHEST CP/M has ever booted.
    - **burst WIRING ON + 2 MHz:** boot sector read FAILS (`$0B00`=`03 00`, track-35 seek); the wiring keeps
      the drive ARMED at 2 MHz during the GCR sector read (7.4M steps@2MHz) and corrupts it.
  - **CONCLUSION: keep the bit-level burst WIRING OFF for CP/M.** The 2 MHz fix is ROM-driven (applies
    regardless of the wiring flag) and is what unblocks the boot; the bit-level wiring is counterproductive
    (over-arms → 2 MHz GCR read → corrupt sectors). The handshake that needed burst is satisfied by 2 MHz +
    the slow path.
  - **REMAINING (the actual last piece): complete the CPM+.SYS fast-serial data load.** The 8502 loader is
    running (the `$02Axx`/`$F7xx` fast-serial-vector load loop) and the drive is reading sectors, but the
    Z80 hasn't taken over for good (parks at `$FFED`) — the CPM+.SYS payload transfer hasn't completed. The
    open question: how the loader's fast-serial data bytes move with the wiring off (does it need a narrow,
    read-safe burst path that does NOT reprogram VIA2-T1 during the GCR read, i.e. the read and the transfer
    must not both claim VIA2 Timer-1). This is the genuine last gate. Files:
    `%TEMP%\lle1571-c128-cpm-autoboot.txt`.
- **ROUND 7m — VICE/MAME reference dive (2 critical agents) → the 2 MHz GCR-read mechanism is the last
  piece.** Studied VICE `rotation.c`/`drivesync.c`/`c128fastiec.c` + MAME `c1571.cpp`/`64h156.cpp`:
  - **GCR read at 2 MHz is REAL on the 1571, but byte-ready is gated by "accl" (acceleration) mode.** MAME
    `64h156.cpp:342` `if (!byte || !cur_live.accl)` — the GA HOLDS byte-ready OFF while accl(=2 MHz) is set;
    and `64h156.cpp:478-492` the disk-VIA Port-A access FORCES byte-ready even in 2 MHz mode. So at 2 MHz the
    CPU paces the read by READING THE DISK DATA PORT (our VIA2 PA `$1C01`), which forces each byte through;
    the automatic SO/byte-ready is suppressed. GCR rotation stays real-time (MAME `m_period` from the device
    clock; VICE scales `ref_cycles` by the clock so the head's real-time rate is constant).
  - **Read and transfer are SEQUENTIAL phases** (Agent B): the 1571 reads the whole sector into RAM, THEN
    switches to 2 MHz and burst-sends it. **VICE moves the burst DATA via the whole-byte CIA-to-CIA shortcut**
    (`c128fastiec.c`/`ciacore_set_sdr`), not bit-level on the bus.
  - **IMPLEMENTED (production, regression-safe):** (1) precise `AdvanceReadHead` 2 MHz divide (carry full
    remainder); (2) byte-ready DELIVERY suppressed while `ClockMultiplier==2` (the MAME accl half). At 1 MHz
    both are no-ops. CP/M-burst-OFF still reaches the loader (CBM, Z80 starts); slow-LOAD + Devices.IEC 78 green.
  - **THE REMAINING PIECE (the other half of MAME's mechanism): force byte-ready on a VIA2 Port-A (`$1C01`)
    READ while at 2 MHz.** Today we only SUPPRESS at 2 MHz, so a 2 MHz GCR read yields NO bytes → with the
    burst data path enabled (which over-arms the drive so the ROM holds 2 MHz through the CPM+.SYS read), the
    read fails (boot buffer `03 00`, track-35 seek). Implement: hook the drive's VIA2 PA read; when
    `ClockMultiplier==2`, present the current head byte + pulse SO (force byte-ready) on that read. Then the
    2 MHz GCR read works, and with the whole-byte data path the CPM+.SYS load should complete → CP/M signs on.
  - **Status:** burst WIRING stays OFF in the CP/M test (best state = reaches loader); the win is the 2 MHz
    fix (handshake solved); the last gate is the 2 MHz GCR-read force-on-port-read + whole-byte data.
- **ROUND 7n — implemented the 2 MHz GCR-read force-on-port-read; not yet sufficient for CP/M.** Added a
  `Mos6522PortReadNotify` `OnPortARead` event to the 6522 (fires on a real RA/RA_ALT read), and the LLE
  drive's `OnVia2PortARead` forces byte-ready (SO + CA1) when `ClockMultiplier==2`; `AdvanceReadHead` now
  presents the head byte on VIA2 PA at ANY clock (data port always current) while the automatic SO/CA1 stays
  suppressed at 2 MHz. RESULT: CP/M with the burst data path ON still fails the boot-sector read
  (`$0B00`=`03 00`, track-35 seek) — the drive's 2 MHz read loop needs more than the simple force-on-read
  model. Change is the correct hardware direction + regression-safe (Chips.MOS 327, Devices.IEC 78 green;
  no-op at 1 MHz); the CP/M test stays burst-OFF (best state = reaches the loader). NEXT: disassemble the
  1571 ROM 2 MHz GCR read loop (the `$F9xx` code run while armed) for the exact port-read/SO/sync sequence,
  OR drive the burst data via the whole-byte channel while forcing sector reads at 1 MHz (drop PA5 around reads).
- **★ ROUND 7o — the 2 MHz GCR read is FIXED: byte-ready is VIA1 Port A bit 7, polled. ★** Disassembled
  the 1571 ROM's 2 MHz burst read loop at `$9613`:
  ```
  $9613: bit $180F     ; read VIA1 ($1800) Port A
  $9616: bmi $9613     ; wait while PA7 = 1 (active-LOW byte-ready: 0 = a byte is waiting)
  $9618: lda $1C01     ; read the GCR byte from VIA2 ($1C00) Port A → clears the FF
  ```
  So the 2 MHz read polls **VIA1 PA7** for byte-ready (NOT the SO pin), and reading the data port `$1C01`
  clears the flip-flop. Our model never drove VIA1 PA7, so the loop failed. FIX: `AdvanceReadHead` drops
  VIA1 PA7 LOW on each GCR byte-ready (any clock); `OnVia2PortARead` raises it HIGH when `$1C01` is read.
  The SO/CA1 path stays the parallel 1 MHz signal.
  - **RESULT: the 2 MHz read works** — with the burst path on the drive now seeks SANELY (track 18/1, the
    wild track-35 seek is GONE) and reads sectors at 2 MHz (34.8M steps@2MHz). Regression-safe: slow-LOAD
    + Devices.IEC 78 green (the slow path ignores PA7).
  - **STILL OPEN: the burst DATA TRANSFER of the sector.** Even with the 2 MHz read fixed, the boot-sector
    burst transfer garbles (`$0B00`=`03 00`) and the C128 falls to BASIC — so the drive→host burst transfer
    of the read sector is the next (and now last-isolated) layer. burst-OFF still reaches the loader, so the
    CP/M test stays burst-OFF. NEXT: trace the burst SEND of the read sector (the `$9618`-area loop that
    reads $1C01, GCR-decodes via `$A00D,x`/`$9F0D,x` tables, and ships the byte) vs the host receive.
- **ROUND 7p — the burst TRANSFER is PERFECT; the residual is the 2 MHz GCR DATA-block decode.** Traced the
  drive's burst SEND (`$8255`: `lda $023E,x / sta $400C / wait SP flag`) vs the host receive. Captured
  drive-SENT == host-GOT **byte-for-byte** (`00 00 00 03 00 …`) → the whole-byte transfer + handshake are
  correct. BUT the drive ships a STATUS (`00 00 00 03 …`) not the sector (`CBM`=`43 42 4D`): the `03` is an
  error code — the drive seeks to the right track (header decode works at 2 MHz) but the 2 MHz GCR
  **data-block** read fails its checksum, so it returns the error instead of the 256-byte sector. So,
  isolated: transfer ✓, handshake ✓, 2 MHz read framing ✓ (headers), but the 2 MHz GCR DATA-block decode
  is still slightly off. NEXT: the 2 MHz GCR data read precision — the rate/alignment at which
  `AdvanceReadHead` delivers data-block bytes via the VIA1-PA7 FF vs what the ROM's data-read loop expects
  (likely needs cycle-exact byte cadence, or a check of the data-block read loop separate from the header
  loop). The CP/M test stays burst-OFF (reaches the loader).
- **★★ ROUND 7q — BREAKTHROUGH: the 2 MHz byte-ready must be CLOCK-INDEPENDENT (the suppression was a
  MAME-ism the reference does NOT do). CP/M now reads the boot sector OVER BURST + loads CPM+.SYS. ★★**
  (User: "this has been written before in the reference — analyse the difference." Two agents diffed the
  reference GCR read vs ours: the decode/sync-realign/rate all matched, EXCEPT we SUPPRESSED byte-ready at
  2 MHz; the reference keeps byte-ready clock-independent — set on the 8-bit boundary, cleared on a
  data-port read, at any clock.) FIX: removed the `ClockMultiplier==1` gate — `AdvanceReadHead` now drives
  byte-ready (SO + CA1 + VIA1 PA7) at ALL clocks. RESULT with burst ON:
  - boot buffer `$0B00 = 43 42 4D` (**CBM**) — the 2 MHz GCR data-block read now decodes correctly over
    burst; `sawBootCode/ioinitReturned/reachedJMP_FFD0/reachedFFD0 = True`, **`z80Started=True`**,
    `reachedSwitch@$FFD2`, and the 8502 is in the **CPM+.SYS burst-load loop** `$E3AE-$E3C4` (polling CIA1
    SP), drive transferring. So the burst boot-sector read + the CPM+.SYS burst load are both running.
  - Regression-safe: slow-LOAD + Devices.IEC 78 + Chips.MOS 327 green (1 MHz behaviour unchanged — it
    already delivered byte-ready; the fix only adds it at 2 MHz).
  - NEXT: let the CPM+.SYS load complete and confirm the Z80 takes over → CP/M sign-on (banner). The
    CP/M test now runs burst ON.
- **ROUND 7r — extended run: boot sector + Z80 switch work over burst, but the full CPM+.SYS load aborts
  to BASIC.** With the clock-independent byte-ready (7q) and burst ON, a longer run shows: boot buffer =
  `CBM`, `sawBootCode/ioinitReturned/reachedJMP_FFD0/reachedFFD0 = True`, **`z80Started=True`** (the Z80
  briefly runs the CP/M switch), `reachedSwitch@$FFD2` — but then control returns to the 8502 and the C128
  ends up in **BASIC V7.0** (screen banner). `z80ActiveBatches=0` in the long loop (the Z80 ran only early).
  So the single-sector burst read is solid (CBM), the `$FFD0` Z80 hand-off fires, but the **multi-sector
  CPM+.SYS burst load does not complete** → the auto-boot aborts to BASIC. NEXT: trace the CPM+.SYS load
  (the 8502 `$E3AE-$E3C4` burst-receive loop + the Z80/8502 `$D505` bounce that drives each sector) and find
  where the multi-sector load fails (sector-2-onward read/transfer, or the Z80 BIOS init). HUGE arc this
  session: from "stalls at `$E4F5`" → boots BASIC over burst → reads the CP/M boot sector over burst +
  starts the Z80; the last gap is the multi-sector CPM+.SYS load.
- **ROUND 7s — the multi-sector burst TRANSFER works (85 sectors!); the load doesn't CONVERGE (track
  sweep → abort to BASIC).** Instrumented the CPM+.SYS load: `driveBurstBytes=21840` (≈85 sectors shipped
  over burst) — so the multi-sector burst data path is fully working. BUT the tracks visited sweep
  CONTINUOUSLY and linearly: `18 17 16 … 2 1 2 3 … 18 17 … 1 …` (back-and-forth across the whole disk),
  not a file-chain access pattern. The Z80 runs only early (`z80ActiveBatches=0` in the long loop) and the
  C128 ends in BASIC V7.0. So: burst boot-sector read ✓, burst multi-sector transfer ✓ (85 sectors), but
  the drive keeps sweeping/re-seeking and the auto-boot aborts to BASIC — the load never lands on the right
  sector to converge. SUSPECT: the **stepper / head-position tracking at 2 MHz** (the ROM pulses the stepper
  faster at 2 MHz; if our half-track step timing double-steps or drifts, the head lands on the wrong track,
  the sector header mismatches, the drive re-seeks → the linear sweep), OR the CP/M load re-reads on a
  per-sector mismatch. NEXT: trace the stepper writes (VIA2 PB0-1 phase) + the head track vs the requested
  track at 2 MHz; confirm the head lands where the ROM expects. This is now the last gap — the burst stack
  (handshake, 2 MHz read, data transfer) is all working.
- **ROUND 7t — the CP/M load orchestration WORKS (Z80 CPMLDR + 8502 burst I/O, 11 bounces, 85 sectors);
  CPMLDR aborts to BASIC at the end.** Finer sampling: `cpuSwitches=11`, `z80ActiveBatches=5`, Z80 PCs
  `$004D $005C $0085 $0084 $0073` (the CPMLDR running in low RAM), bouncing with the 8502 via `$D505`. So
  the full chain runs: Z80 loader orchestrates, 8502 does the burst disk I/O, 85 sectors (21840 B) transfer.
  The track sweep 1↔18 is consistent with the CONTIGUOUS CP/M file read (CP/M allocates blocks sequentially)
  — likely NOT an error. But after the load CPMLDR returns control and the C128 ends in BASIC V7.0 (8502 at
  `$F8A2`) — i.e. the loader ABORTS rather than running CP/M. So the residual is the C128 CP/M boot-flow
  completion: CPMLDR loads CPM+.SYS but gives up (a residual per-sector burst-status error — recall the
  `03` status seen in round 7p — or a checksum/sign-on the loader verifies). NEXT: trace CPMLDR's abort
  (the Z80 `$004D-$0085` path + the burst status bytes the 8502 returns per sector) to find why it bails.
  THE BURST STACK IS COMPLETE (handshake, 2 MHz read, multi-sector transfer, Z80/8502 orchestration); the
  last gap is the loader's accept/complete logic.
- **ROUND 7u/7v — THE BUG IS HOST-SIDE, NOT THE DRIVE. The C128 keeps re-requesting the boot sector
  (track 1 / sector 0) and never advances to CPM+.SYS.** Decisive multi-layer drive trace, all from the
  `Diag_C128_CpmAutoBoot_RealDisk` instrumentation:
  - The drive→host burst stream is 84 blocks of **260 bytes, every block byte-identical** = the SAME
    boot sector (track 1 sector 0: `00 00 00` + `CBM`+bootcode + trailing `00`) shipped 84 times.
  - Per-block head track: block #0 at track 18, blocks #1-83 at track 1 — drive seeks but ships the
    same buffer.
  - At track 18 the read job consumed **66,153 GCR bytes** of valid, well-formed GCR: sync `FF`,
    headers starting `52` (= GCR for header-ID `$08`), constant tail `72 9B E7 65`. A decoded header =
    `08 00 11 12 35 36` → ID `$08`, **checksum `$00` (verifies)**, **sector 17, track 18 (`$12`)**,
    disk ID `$35 $36`. So the 2 MHz GCR read delivers correct, decodable headers.
  - The drive's `$9758` sync-wait loop (`BIT $1C00 / BPL / DEY/DEX timeout → LDA #$03`) **caught sync
    12,773× and timed out (error 03) ZERO times.** Motor on the whole time (`motorOff=0`),
    `maxBitsPerCall=1` (no batch-skip), `syncPresentedCalls=2.45M`. So sync detection & the 2 MHz read
    are NOT failing. (My earlier "~50% time out" guess was WRONG — refuted by `timeout=0`.)
  - Disk IDs match: drive ZP `$12/$13` (expected) = `$16/$17` (last header) = `36 35`; BAM ID = `36 35`.
  - **HOST→DRIVE burst command stream (captured via `host.Cia1.OnSdrWrite` when `FsDir`):**
    `I`, `#`, then **`U1:13 0 01 0`** (block-read channel 13, drive 0, **track 01, sector 0**) —
    REPEATED IDENTICALLY every cycle. The host asks for the boot sector over and over; the drive
    correctly returns it each time.
  - The Z80 bounces in (`cpuSwitches=11`, PCs `$004D-$0085`), fails to progress, hands back to the
    8502, which re-boots → a boot-RETRY loop. End state: 8502 `$F8A2` (BASIC).
  - **CONCLUSION: the LLE-1571 drive + 2 MHz GCR read + burst transfer are CORRECT. The remaining bug
    is the C128 CP/M boot / Z80-BIOS sector-advance: it never computes/requests the next (track,sector)
    of CPM+.SYS — it re-issues `U1` track 1 sector 0. NEXT: trace the 8502↔Z80 burst-disk parameter
    handoff (who fills the U1 track/sector; why it stays 1/0) — the Z80 CP/M BIOS at `$004D-$0085` and
    the 8502 burst-disk routine, NOT the drive.** Drive-side diagnostics added (gated, null-cost):
    `OnHeadByteRead`, `Diag*` counters in `Lle1571Drive`. Regressions green (slow-LOAD 9s, etc.).
- **ROUND 7w — FIX (validated): the Z80<->8502 hand-off was RESETTING the Z80 every switch; made it
  cooperative-resume. This BROKE the boot-retry loop.** Root cause found by aligning with the reference
  (the C128 CPU switch is a cooperative yield — each core resumes at the instruction after its $D505
  write; the Z80 is reset to PC=$0000 only at power-on). Our `C128Machine.SwitchActiveCpu(toZ80)` called
  `_z80.Reset()` on EVERY hand to the Z80 → it restarted its BIOS cold each time → re-issued the FIRST
  disk read (boot sector track1/sector0) forever. FIX: removed the per-switch `_z80.Reset()` (the Z80 is
  already reset once in `Reset()`); on later switches it now RESUMES. VALIDATED by before/after on
  `Diag_C128_CpmAutoBoot_RealDisk`: cpuSwitches 11→2; z80ActiveBatches 5→59998; Z80 PCs $004D-$0085
  (always restarting) → $0949-$094C/$0199/$01D3 (progressed into CP/M); driveBurstBytes 21840 (boot
  sector ×84) → 261 (×1); tracks one sweep not repeated; end state 8502 $F8A2 BASIC → IsZ80Active=True
  (Z80 runs CP/M, no fall-back to BASIC). Regressions green: C128 45/1-skip (native boot + GO64 +
  Z80-first hand-off reachedReady=True), slow-LOAD 6s.
  **STILL OPEN (new stall, not a regression):** CP/M does not sign on yet — the Z80 now spins in a tight
  loop at $0949-$094C in its BIOS having read only 1 sector (CPM+.SYS not loaded). cpuSwitches=2 means
  the Z80 no longer bounces to the 8502; it appears to wait at $0949 for something (likely the next
  burst disk read driven from the Z80 side). NEXT: trace the Z80 BIOS $0949 loop — what it polls (a CIA
  fast-serial flag? a status byte the 8502/drive should provide?) and why the CPM+.SYS multi-sector load
  doesn't proceed from the Z80. (CP/M output is on the VDC 80-col, not the VIC $0400 — the $0400 garbage
  is not the CP/M console.)
- **ROUND 7x — FIX (validated): Z80 I/O cycles to $D000-$DFFF must hit the chips DIRECTLY (banking-
  independent). This unblocked the CP/M cold-start and the CPM+.SYS load.** After 7w the Z80 spun at
  $0949 = `IN A,($D600) / RLA / JR NC` (VDC ready-poll, bit 7) inside the VDC-register-write routine
  $0945, called from CP/M VDC init ($01D7 CALL $0945). VALIDATED the cause directly: captured every
  read of port $D600 via `host.Bus.IOAccessed` → **39,991,291 reads, ALL = $00** (bit 7 clear → spin).
  Root cause: the C128's Z80 I/O handler routed `IN/OUT (C)` through `_bus.ReadMemory(port)` which is
  banking-aware; while the Z80 is active the memory map banks RAM at $Dxxx, so $D600 returned RAM ($00),
  never the VDC. The reference routes Z80 I/O CYCLES straight to the chips regardless of memory banking
  (parallel io tables: $D6 page → vdc, $DC → cia1, …). FIX: added `C128IoBlock.ReadIoDirect/WriteIoDirect`
  (always I/O-decode, ignore `Mode`) and routed the C128 Z80 I/O LambdaIOHandler $D000-$DFFF to them
  (other ports still mirror memory). VALIDATED before/after on `Diag_C128_CpmAutoBoot_RealDisk`:
  $D600 reads 39.99M×$00 → 89,990 with **$80/$A0 (bit7 set, ready)**; Z80 distinct PCs 5 → 64 (full
  BIOS running); cpuSwitches 2 → 1318 (Z80↔8502 burst-disk bounce now happening); driveBurstBytes 261
  (1 sector) → 545,540 (~2131 sectors — CPM+.SYS actually loading). Regressions green: C128 45/1-skip,
  slow-LOAD. **STILL OPEN:** not yet confirmed CP/M SIGNS ON — the $0400 VIC screen is garbage but CP/M
  uses the VDC 80-col, so the sign-on (if any) is in VDC VRAM, not $0400; and ~2131 sectors with tracks
  still sweeping 1↔18 may mean it is still looping rather than completing. NEXT: dump the VDC 80-col
  screen (VDC VRAM) to see if a CP/M banner rendered; if still looping, trace the new Z80 loop. (User
  suggested cross-checking against a running MAME c128 with breakpoints at the same VDC poll / disk read.)
- **ROUND 7y — MILESTONE: CP/M PLUS BOOTS over the genuine 1571 ROM + burst path (loader renders on
  the VDC). Locked as a passing assertion.** With the 7w (cooperative-resume) + 7x (Z80-I/O-direct)
  fixes, the VDC 80-col screen renders the genuine CP/M Plus cold-boot loader:
  ```
            BOOTING CP/M PLUS
              DATA TABLES
              COMMON CODE
              BANKED CODE
   BNKBIOS3 SPR  F000  0C00
  ```
  (CP/M uses the VDC 80-col, NOT the $0400 VIC screen — that is why earlier $0400 dumps looked like
  garbage.) `Diag_C128_CpmAutoBoot_RealDisk` now scans VDC VRAM during the run and ASSERTS
  `sawCpmPlusBoot` (+ `z80Started`) — a real regression lock (8000 iters, ~35s, passes). Added
  `C128Machine.Vdc` accessor + a VDC-screen dump (→ lle1571-c128-cpm-vdcscreen.txt).
  **STILL OPEN (two items):**
  1. CP/M does not reach the CCP `A>` prompt: after rendering the loader it CLEARS the VDC screen and
     enters CONTINUOUS disk I/O (driveBurstBytes grows linearly with run length: ~191 sec @5k iters,
     532 @15k, 1065 @30k, 2131 @60k; tracks sweep 1↔18 repeatedly) without signing on. Looks like a
     load/scan loop rather than completion.
  2. EMULATOR CRASH (StackOverflow/AccessViolation — testhost dies, no catchable exception) on a LONG
     run: passes at ≤30000 iters, crashes by 60000. Likely related to the continuous-I/O loop (something
     accumulates). NEEDS a crash dump from a ≥60000 run (--blame-crash-dump-type full) OR bisect 30k–60k.
  NEXT: user suggested cross-checking against a running MAME c128 (breakpoints at the VDC poll / the
  disk-read command) to compare our disk-read SEQUENCE after the loader vs the real one — that should
  show why CP/M re-scans instead of reaching A>. Regressions green: C128 45/1-skip, slow-LOAD.
- **CLEAN-ROOM NOTE (2026-06-26, user):** code comments must NOT name MAME or VICE. All comments added/
  touched in this burst+CP/M work are rephrased to "clean-room reference" wording. (Pre-existing MMU/Z80
  clean-room citations elsewhere in `C128Machine.cs` and other ported files remain from earlier sessions —
  a codebase-wide scrub is a separate task.)
- **IEC decode metadata (new, reusable):** `[Description]` is now on `IECLine` / `IECCommand` /
  `IecByteDirection`, and `IecDecode` (Buses.IEC) renders commands, lines, and traffic bytes from that
  metadata (mirrors the chip register-map decoration). Use it for the CLI bus trace, the Avalonia
  bus-debug UI, and these diagnostics instead of hand-rolled strings. 5 tests in `IecDecodeTests`.

## THE NEXT TASK: P4 burst fast-serial — DESIGN (2026-06-24)

P3 is done. **P4 = C128 burst fast-serial.**

**Burst on the IEC cable is BIT-LEVEL.** The physical lines are ATN, CLK, DATA, SRQ, GND —
there is no parallel path, so a byte cannot cross at once. **SRQ is the fast clock:** the
talker shifts one bit per SRQ edge on the DATA line; 8 edges = one byte. On the CIA this is
the serial port — **SP pin = DATA, CNT pin = SRQ**: the talking CIA is in SP-output mode and
clocks bits out on SP driven by CNT (from Timer A); the listening CIA is in SP-input mode and
samples SP on CNT edges, raising the SP interrupt (ICR bit 3) after the 8th bit.

**CORRECTION (earlier note in this doc was WRONG):** an earlier revision claimed burst is
"byte-level, not bit-level." That is false and conflated the protocol with a VICE EMULATOR
SHORTCUT. VICE `c128/c128fastiec.c` skips the SRQ/CNT wiggle and hands the whole byte from
one emulated CIA's SDR to the other's (`ciacore_set_sdr`) — valid for VICE only because both
endpoints are emulated CIAs, but it is NOT how the cable works and NOT the faithful LLE
approach. RetroCore models the bit-level reality, exactly as the slow serial does (real ROMs
bit-banging the wired-OR bus).

**The 6526 already supports bit-level burst** — `SetCntInput`/`SetSpInput` (clock a bit in on
a CNT edge sampling SP), `OnCntOutput`/`OnSpOutput` (drive CNT/SP out in output mode), SP IRQ
after 8 bits — all locked by `MOS6526SerialTests` (output shift, MSB-first, CNT-edge input).
So there is NOTHING to add to the 6526 itself; the work is WIRING the pins to the bus.

**BASELINE ESTABLISHED (2026-06-24)** via `Lle1571IecTests.Diag_C128_LoadOverBus_TraceBurst`
([Explicit]): a genuine C128 (native mode, boots to READY in ~2 s) with the LLE 1571 seated
on its bus and the LOAD trap disabled types `LOAD"TEST",8,1` and runs it over the real bus.
Result: **428 slow-IEC bus transitions then a stall** (`loaded=False`; host stalls in the
C128 KERNAL ~`$E3BA`, drive in its job-wait ~`$9FBA`, drive motor on, head on track 1), and
**SRQ NEVER touches the wire** (`srqEverAsserted=False`, 0 transitions) — because no CIA
CNT/SP pin is wired to the bus yet. So the negotiation runs over slow IEC, the drive reads,
but the transfer cannot complete without the SRQ fast-clock path. This is the harness + the
exact starting point for the wiring.

**PIN MAPPING — grounded, but VERIFY the direction/gating before wiring.** From the C128
schematic label (`C128-CIA1-SRQIN-CNT.png`: serial SRQ-IN → CIA1 CNT) + the public
fast-serial docs: **CIA1 SP ↔ serial DATA, CIA1 CNT ↔ serial SRQ** (the 1571's $4000 6526
the same against the bus). The mechanism (CIA serial shift register, SP-output talker /
SP-input listener clocked by CNT) is solid; the open-collector/direction-gate details (the
C128 has a 74LS fast-serial direction gate) are the subtle part. The PNG in RetroDocs is too
low-res to read pin-level here — get a readable schematic/service-manual, OR observe it
empirically (extend the diagnostic to log the drive 6526's CRA SP-mode + SDR writes +
OnCntOutput/OnSpOutput during the burst attempt, and the C128 CIA1 likewise) before wiring,
so the mapping is verified rather than assumed.

**PROGRESS (2026-06-24) — the CIA fast-serial pins are now WIRED bit-level (both sides):**
 - Drive ($4000 6526) and host (C128 CIA1) both wire SP↔DATA and CNT↔SRQ onto the wired-OR
   bus. The host's CIA1 fast contribution is a SECOND `IecController` on the bus (`_iecFast`)
   so the bus naturally ORs the fast DATA with the slow CIA2 DATA; `C128Machine.Cia1` is now
   exposed. Drive side: `Lle1571Drive` folds the CIA SP/CNT into its wired-OR output
   (`CombineAndSetOutput`) and presents bus DATA/SRQ onto the CIA SP/CNT/FLAG inputs.
 - **POLARITY (empirically corrected):** the fast-serial pins are open-collector DIRECT — a
   chip pin LOW pulls the bus line low (asserted), the idle HIGH releases it. (My first cut used
   the VIA1 "high = assert" convention; the harness showed SRQ/DATA stuck asserted at idle,
   freezing the bus — flipping to pin-low-asserts fixed the idle state.)
 - Deterministic regression `Cia_SerialOutput_DrivesBurstClockAndDataOntoBus` (drive CIA
   shift-out toggles bus SRQ+DATA) is green; 76 Devices.IEC + C128 deterministic tests green.

**GATED OPT-IN (2026-06-24) — no regression.** Enabling the burst wiring on a C128 with the
LLE 1571 seated stops the C128 reaching the BASIC READY prompt (`Diag_C128_LoadOverBus_TraceBurst`:
`reachedReadyBeforeTyping=False` after 12M instr, typed LOAD never runs, 0 bus transitions) —
even though the standalone `C128NativeBootTests` reaches READY in ~2M and the C128 keyboard
tests pass. To avoid shipping that regression, the burst wiring is now OPT-IN, default OFF:
`Lle1571Drive.BurstWiringEnabled` (gates the CIA→bus contribution + the CIA input presentation)
and `C128Machine.BurstFastSerialInputsEnabled` (gates the CIA1 fast contribution + inputs). With
both OFF the slow path is byte-for-byte the pre-wiring behaviour (76 Devices.IEC + 32 C128
deterministic green, incl. the C64 over-the-bus LOAD). The burst harness/test set them true.

**BREAKTHROUGH + ROOT CAUSE (2026-06-24).** Decisive bisect with the opt-in flags:
 - **Drive wiring OFF, host wiring ON → the C128 BOOTS, types LOAD, and ENGAGES BURST:**
   `reachedReady=True`, `typed-LOAD-visible=True`, SRQ asserted with 70 transitions, and the
   host CIA1 burst port is actively driven (`byteOut=5, cntEdges=80, spEdges=40`). So the
   **host-side burst wiring is correct and works**; it stalls only because the drive (wiring
   off) can't talk back.
 - **Drive contribution OFF but drive INPUTS ON → boot still breaks.** So the culprit is the
   **drive-side CIA INPUT presentation**, not the contribution.
 - ROOT CAUSE: the host CIA1 toggles SRQ during the C128 boot/burst-init; the drive's
   `SetCntInput(!srqAsserted)` turns each SRQ edge into a RISING CNT edge that clocks the 1571
   CIA's input shift register. After 8 spurious bits ICR bit 3 (SP) sets, and the 1571's IRQ
   dispatcher — the SAME one from the P3 CIA fix (`LDA $400D / AND #$08 / BEQ <serial>`) — sees
   bit 3 and is hijacked into phantom-CIA handling, so the 1571 derails and (via its VIA1) holds
   the bus in a way that stalls the C128 boot. With drive inputs off there is no spurious
   clocking, so it boots.

**BOOT FIXED (2026-06-24) — SUPERSEDED, see the 2026-06-25 reconciliation below.** This entry
claimed: removed the drive-side CIA INPUT clocking, so the drive is the TALKER only (drives
CNT/SP out, never listens), and with it removed the C128 BOOTS with the LLE drive seated + burst
on (`reachedReady=True`), types LOAD, and engages burst. **That "removed input clocking" approach
is NOT what is in the committed code** — the later `ser_dir`-gating work (MAME `update_iec`)
replaced it: `Lle1571Drive.PresentCiaFastInputs` (Lle1571Drive.cs ~1017) clocks the drive CIA
input from the bus while LISTENing (`ser_dir=0`) and forces the pins high only while TALKing
(`ser_dir=1`). So the drive DOES listen on its CIA during the command phase. Keep this paragraph
only as history.

**RECONCILIATION (2026-06-25, after a Windows-crash recovery re-run of
`Diag_C128_LoadOverBus_TraceBurst` against committed HEAD `7e7157a6a`):** the "reachedReady=True"
claim above is STALE. With burst wiring ON (`BurstWiringEnabled` + `BurstFastSerialInputsEnabled`)
and the LLE 1571 seated, the C128 **does NOT reach the BASIC READY prompt within 20M instructions
— it hard-hangs at `$E4F5`** (tight 5-PC band `$E4F5/F8/FB/FD/FE` = genuinely stuck, not
progressing), so the harness never even types LOAD (`keyboardQueueRemaining=15`, all 8 host fast
bytes are BOOT-phase). The drive is addressed ONCE (`$8132 set-addr=1`, MAME=5), ATN detect is
correct (`$9DF9=7`, =MAME), host→drive fast bytes arrive intact (drive shifts in `…01001001…` =
`$49`), and the drive ARMS fast serial (`$37=$40`, vector `$DE9D`) — but it never latches
LISTEN/TALK (`$79=$7A=$7c=$00`) and never turns the bus around. So the boot-time serial probe and
the would-be LOAD command phase hit the SAME failure (no LISTEN/TALK turnaround). This makes the
boot-to-READY hang a CLEANER, FASTER repro of the same bug than a full LOAD — pursue it first.
Burst remains OPT-IN (default OFF); shipped behaviour (slow path) is unaffected.

**KEY FINDING (2026-06-24):** the C128 KERNAL drives CIA1 fast serial DURING BOOT — the
boot-phase probe shows host CIA1 `byteOut=11, cntEdges=176, spEdges=88` before any LOAD is
typed (it writes CIA1 SDR 11 times during boot). So the host continuously toggles SRQ/DATA at
the fast-serial rate from power-on. On real hardware the 1571's CIA sees these too; a real
burst-capable 1571 must receive them WITHOUT derailing. Ours derails: when the drive CIA input
is enabled, those host bytes clock the drive shift register, set ICR bit 3, and the 1571 IRQ
dispatcher mis-handles it (the P3 dispatcher). This is the real tension — the drive NEEDS its
CIA input to receive the command/filename phase (the host sends it fast), but it must handle the
boot-time fast-serial traffic cleanly first. THE crux for completing burst.
CONFIRMED REAL (not a wiring artifact): with burst wiring OFF the host CIA1 still shifts
(`byteOut=16`, boot `byteOut=11`) — the C128 KERNAL drives CIA1 fast serial from power-on
independent of our wiring. So a real 1571 genuinely receives this; ours mis-handles it. The
next work is a 1571-ROM/CIA fidelity question: why does feeding the C128's fast-serial bytes
into the drive CIA derail the 1571 (does the real 1571 mask the SP IRQ until it wants burst, or
is our presentation polarity/timing wrong, or does the dispatcher need to gate on the ICR IR
bit)? Resolve that, re-enable the drive CIA input, and the burst-detect handshake + transfer
should follow.

## MAME cycle-compare (chosen approach) — setup state + BLOCKER (2026-06-24)

Plan: diff our SRQ/DATA/CIA timing against MAME running the SAME C128 + 1571 ROMs to find the
cycle where the bit-level fast-serial handshake diverges. Progress + the one blocker:

- MAME binary: `E:\Dev\Emulators\mame\mame.exe` (c128 + c1571 drivers present).
- ROM identity verified (SHA-1): our `basic-4000-lo-part.bin`/`basic-8000-hi-part.bin` == MAME
  `318018-04`/`318019-04`; our `1571-rom.310654-05.bin` == MAME `310654-05.u2`. KERNAL/chargen/
  C64-part are a Norwegian variant (wrong-checksum vs MAME stock — MAME only WARNS on those, not fatal).
- Romsets assembled into `E:\Dev\Emulators\mame\roms\c128.zip` + `c1571.zip` (our dumps under MAME
  filenames).
- **BLOCKER RESOLVED (2026-06-25):** the 8721 PLA came from the MAME `C128p` romset
  (`https://wiki.mamedev.org/images/1/1b/C128p.7z`) — `8721r3.u11` SHA-1 `ccadcdb1…` (matches MAME
  stock). Full stock c128 romset assembled into `E:\Dev\Emulators\mame\roms\c128.zip` (+ `c1571.zip`
  with our `310654-05`). **MAME now boots c128+1571** (only warning = the BAD_DUMP PLA "needs redump").
- **Device tags:** host 8502 = `:u6`; host CIAs = `:u1` (CIA1) / `:u4` (CIA2); Z80 = `:u10`;
  1571 6502 = `:iec8:c1571:u1`; 1571 CIA = `:iec8:c1571:u20`.
- **Trace capture (works):** `mame c128 -iec8 c1571 -debug -debugscript rc_trace.txt
  -autoboot_delay 2 -autoboot_command 'load"$",8`n' -seconds_to_run 6 -nothrottle -window`, where
  `rc_trace.txt` = `trace rc_d1571.tr,":iec8:c1571:u1"` + `trace rc_host.tr,":u6"` + `go`.
  Produces both CPU PC+disasm traces in `E:\Dev\Emulators\mame\`.
- **REFERENCE RESULT — confirms the bug is OURS:** in MAME the host passes through `$E4F5` only
  TWICE (clean TALK turnaround) and the LOAD proceeds; in RetroCore the host loops `$E4F5` forever.
  Both use the same 1571 routines ($92xx/$9Dxx/$9E1x), so MAME takes a command-phase branch we don't.
  NEXT: re-trace with REGISTER values on `:iec8:c1571:u1` (and watchpoints on its CIA `$400D`/VIA)
  across the LOAD command phase, find the first branch where MAME's drive diverges from RetroCore's
  loop (likely the command byte it decodes / the CIA SP-flag read), then fix our CIA/bus timing there.

- **NARROWED to DATA bit-alignment (2026-06-25):** the working path needs the drive to take the
  fast-serial dispatcher branch `$9D94` (only reached when CIA ICR bit3 / SP flag is set), which arms
  fast serial (`$37 |= $40`, installs the `$9DDE` vector, programs the VIA2 timer `$1C05/$1C07=$40`).
  In MAME that branch is taken exactly ONCE; in RetroCore the dispatcher always takes the VIA/idle
  branch `$9DBA`. Added a `MOS6526.OnSerialInput` event (fires when the SP shift completes a received
  byte — mirrors `OnSerialOutput`) and probed the harness: **the drive CIA DOES receive 8 bytes, but
  they are `$FF` garbage** (host receives `$00`). So the input CLOCKING works (CNT/SRQ edges shift the
  register) but the real fast-serial DATA bits are NOT present at the sample edges — the drive samples
  DATA released (=1) → `$FF`. The host's CIA1 sent 8 bytes (`byteOut=8`) that never arrive intact.
  → The bug is the **bit alignment of DATA vs the SRQ clock** along host CIA1 SP-out → bus DATA →
  drive CIA SP-in (the C128 places the data bit and pulses SRQ; we sample DATA at the wrong phase).
  NEXT: bit-level trace the DATA line vs SRQ edges (host SP-out level + bus DATA + drive SP-in at each
  SRQ edge) to find the half-bit/phase offset, and compare the received byte value against MAME.

- **DRIVE STALLS PARTWAY THROUGH THE COMMAND SEQUENCE (2026-06-25).** Counting the ATN-service path
  (MAME `$EC04→$A7B3→$80CE` reset → `$813B` LISTEN/TALK decode → `$8132/$8136` set-addr): RetroCore vs
  MAME = service `$A7B3` 7 vs 12, reset `$80CE` 7 vs 12, decode `$813B` 3 vs 6, set-addr `$8132` **1 vs
  5**. So the drive DOES get addressed — but only ONCE vs MAME's five. It processes the first command
  then stalls; the rest of the multi-byte LOAD sequence (secondary/OPEN, filename, UNLISTEN, TALK,
  turnaround) never completes, so the drive never becomes talker and the host spins at `$E4F5`.
  Conclusion: the **slow command-BYTE reception under ATN is intermittently corrupted** — the C128
  sends the command byte on CLK/DATA while simultaneously toggling SRQ (which the fast CIA samples);
  the drive's VIA1 (CLK-sampled) read of DATA mostly mis-decodes (matches its device only 1 of several
  times) because the SRQ-paced fast activity / SP-IRQs disturb the slow bit-bang timing on the shared
  DATA line. This is the cycle-timing frontier: the fast-serial bit transfer is correct (verified),
  but the SLOW command read concurrent with the fast SRQ toggling is not cycle-faithful. NEXT: trace
  the slow command byte the drive's VIA1 receives per command vs MAME's LISTEN 8/OPEN/TALK 8, and make
  the slow CLK/DATA sampling robust against the concurrent SRQ toggling (or the SP-IRQ timing).

- **DRIVE SEES ATN (matches MAME) BUT IS NEVER ADDRESSED (2026-06-25).** Added `Lle1571Drive.OnDriveStep`
  (per-instruction PC, null/zero-cost) and counted the dispatcher decision points: `$9DF9` (the
  ATN-seen path that sets `$7c`) is reached **7 times — exactly MAME's count**. So the drive's ATN
  detection is correct. BUT `$79/$7A` (listen/talk addressing) stay `$00` and `$7c`=`$00` at the hang
  — the drive sees ATN yet never latches LISTEN 8 / TALK 8, so it never becomes listener/talker and
  never turns the bus around → host spins at `$E4F5`. (`$9DDE` armed-handler fires 8425× vs MAME 272×,
  but that's inflated by the drive spinning during the post-hang window, so not directly comparable.)
  So the open bug is the **slow command-BYTE decode under ATN**: the drive receives the ATN edges but
  does not correctly receive/decode the device-address command byte (LISTEN/TALK) that follows. The
  slow byte is bit-banged on CLK/DATA while the C128 also toggles SRQ (which the fast CIA samples as
  `$49`) — the prime suspect is the fast-serial SP IRQ storm preempting the drive's slow-serial
  bit-bang timing, or the shared-DATA sampling. NEXT: trace the slow command byte the drive actually
  receives under ATN (the 1571 ROM's received-byte ZP var) vs MAME's "TALK 8"/"LISTEN 8"; if it's
  corrupted, confirm whether suppressing the spurious SP activity during the ATN command fixes it.

- **BOTH FAST-SERIAL DIRECTIONS TRANSFER; REMAINING BUG = the CLK turnaround (2026-06-25).** Drive→host
  also transfers correctly (drive sends `$00`, host shifts in `00000000`). BUT the MAME reference shows
  the drive sends ZERO fast bytes here (`sta $400c` count = 0) — so RetroCore's extra `$00` fast send
  is SPURIOUS (the drive's CIA briefly enters SP-output and sends `$00`; MAME never writes the SDR).
  And MAME's host passes `$E4F5` after just 2 polls because the MAME drive quickly asserts **CLK**
  (the slow TALK turnaround). RetroCore's drive instead goes idle (`$EC31`) and never asserts CLK, so
  the host spins at `$E4F5` forever. The MAME armed handler `$9DDE` checks BOTH the CIA SP flag
  (`$400D`/`#$08`) AND the VIA1 IFR (`$180D`/`#$02`) — it integrates the fast detect with the normal
  (slow) ATN/turnaround. So with fast-serial bit transfer now correct, the open problem is: after the
  fast probe arms the drive, the drive must still decode the slow command and turn the bus around
  (assert CLK as talker) — RetroCore doesn't. Likely the spurious SP-output send and/or the
  fast-IRQ still disrupting the concurrent slow ATN-command/turnaround. NEXT: stop the drive's
  spurious fast send (match MAME's zero), and trace the drive's slow ATN/turnaround path ($9DDE →
  VIA1) to find why it idles instead of asserting CLK; compare to MAME's $9DDE flow.

- **HOST→DRIVE FAST SERIAL NOW WORKS + DRIVE ARMS (2026-06-25):** per-bit instrumentation
  (`MOS6526.OnSerialBitInput`) shows the drive shifts in `11111111 01001001 …` — the second byte is
  exactly `$49`. The drive receives `FF 49 FF …` matching the host. And it ARMS fast serial:
  `$37 = $40` (bit6 set) with the `$02A9/$02AA = $DE9D` vector installed — identical to MAME's `$9D94`
  arming. The earlier "drive gets $FF" was a mis-read (only the LAST of 8 bytes was logged). Two
  ordering fixes got here: SP-before-CNT on the DRIVE input (commit 902a46de5) and **DATA-before-SRQ
  on the HOST output** (`C128Machine.UpdateFastSerialOut` — each `_iecFast` setter settles the bus
  immediately, so DATA must be on the wire before the SRQ clock edge or the drive clocks stale data).
  REMAINING: the C128 still hangs at `$E4F5` — so the bug is now the POST-ARMING phase (the drive→host
  response / CLK turnaround). host received only 1 byte (`$00`); next: verify the drive→host fast
  TRANSMIT (drive CIA SP-out → bus DATA → host CIA1 SP-in) and the slow CLK turnaround that releases
  `$E4F5`, using the same per-bit/edge instrumentation in the reverse direction + the MAME trace.

- **SMOKING GUN (2026-06-25):** logged the host's SENT fast bytes — `FF 49 FF FF FF FF FF FF`. The
  host DOES send a real byte `$49` (= `01001001`, among idle `$FF`s), but the drive receives ALL
  `$FF` — it missed the `$49`. The `$FF` bytes "transfer" trivially (both ends idle-high, no DATA
  assertion needed); the real byte's **0-bits (DATA asserted) never reach the drive's SP input at the
  SRQ-clock sample edge**. So the drive samples DATA released (=1) for every bit of `$49`. The bug is
  a precise bit/phase mis-alignment on the host CIA1 SP-out → bus DATA → drive SP-in path: the host's
  per-bit DATA assertion is not present (or already released) at the SRQ rising/sample edge for the
  0-bits. NEXT: capture, per bus edge during the `$49` send, (bus DATA, bus SRQ, host fsdir, drive
  serDir) — at each SRQ sample edge read bus DATA and reconstruct the byte — to pinpoint whether the
  DATA assertion is gated off (fsdir), released too early (ordering), or overwritten by another
  contributor (the drive's listener DATA-ack / the slow CIA2 DATA).

- **LOCALIZED (2026-06-25):** the MAME 1571 trace's ROM-region histogram shows it PROGRESSES into the
  disk-job / GCR / talker code after the command — heavy time in `$D1/$D3/$D6/$DF` (disk controller +
  GCR), `$F2/$F9`, `$81-$83`, `$E9/$EA` — i.e. it received the LOAD command, turned the bus around,
  and started the job (then idles at `$EBFF`, error since no disk inserted). RetroCore's 1571 NEVER
  reaches any of those — it loops only in the serial-wait subset ($9Dxx/$99xx/$9Axx/$92xx). So the
  bug is firmly in OUR **command-phase serial handling** (the drive fails to decode the command /
  complete the turnaround), NOT in the disk path. The register-level diff above will pinpoint the
  exact branch. (MAME host ends spinning at `$C25E` lda $d0/ora $d1 — the no-disk LOAD error wait;
  irrelevant — the point is it got PAST the `$E4F5` turnaround, which RetroCore never does.)

- (former) **BLOCKER: MAME's `c128` is `required_device<pla_device> m_pla` (the 8721 PLA, `8721r3.u11`,
  3208 bytes) — it loads the real PLA dump for memory decode and will NOT synthesize it. Without it:
  "Required files are missing, the machine cannot be run." The dump is NOT in the repo (RetroCore
  codes the C128 decode via the 8722 path, no PLA dump), NOT in the VICE tree, NOT anywhere on the
  system, and is copyrighted (do not download). → SUPPLY `8721r3.u11` into `mame\roms\c128.zip` to
  unblock.**
- Once unblocked, launch: `mame c128 -iec8 c1571 -flop8 <cpm-or-test.d64> -debug -debugscript t.txt`
  (1571 = IEC device 8). Trace plan: in `t.txt`, `trace c128.tr,:m8502` (host) and
  `trace d1571.tr,":iec8:c1571:m6502"` (drive) around the fast-serial code; watchpoint the CIA
  SP/CNT/SDR + the 1571 VIA so the SRQ/DATA edge order is logged; then build the matching RetroCore
  edge trace (the burst harness already rings bus edges with PCs) and diff at the first divergent edge.

## CP/M-boot — CORRECTED PLAN (2026-06-25): the boot disk is GCR, NOT MFM

The 2026-06-24 validation below is SUPERSEDED. Two corrections, both verified:

**(1) The CP/M boot disk is GCR, so P5/WD1770/MFM is NOT the CP/M-boot enabler.**
`cpm.system.622-3282252.d64` (174848 bytes) is a standard 35-track 1541 GCR `.d64`; `cpm.622-5002336.d81`
is a 1581 (3.5") image for a different drive. C128 CP/M Plus boots from the GCR `.d64`: reset auto-boot
reads the boot sector over slow IEC (which now WORKS — `LoadOverBus_C128_RealKernal_…_SlowSerial`
passes), the boot loader loads `CPM+.SYS`, then switches the active CPU to the Z80 ($D505 bit0) which
runs the CP/M BIOS. The WD1770/MFM side is only used by the RUNNING CP/M BIOS to read FOREIGN MFM disks
(MS-DOS / Kaypro / Osborne); it is NOT on the sign-on path. **So P5 is deferred as a foreign-disk
feature, not a CP/M blocker.**

**(2) C128↔1571 GCR sector read WORKS over slow IEC** (burst not required) — see the
`LoadOverBus_C128_RealKernal_ThroughGenuine1571Rom_SlowSerial` regression. The old "sector read is
non-functional / burst mandatory" claim was wrong.

**CP/M auto-boot — empirical step 1 (2026-06-25), `Diag_C128_CpmAutoBoot_RealDisk` ([Explicit]):**
mount the REAL `cpm.system.d64` on the genuine-ROM LLE 1571, run the real C128 KERNAL from reset (burst
OFF, KernalTrap OFF). Result:
- The C128 **does NOT go to BASIC READY** — it auto-boots (the CP/M disk's boot sector triggers it).
- It **reads the disk over GCR/IEC** (drive head seeks to the directory track 18 then back to 1).
- It ends **running** (not a tight spin) in a BASIC/KERNAL loop (`$C25E/$C260/$C262/$A863/$F645`) with a
  **BLANK 40-col screen**, and **the Z80 never engages** (`IsZ80Active=False`).
- `TryBuildC128` now loads the **Z80 BIOS** (`z80bios.bin`, `Z80BiosAvailable=True`) — was missing; CP/M
  needs it. Loading it did not (yet) change the flow.

So the auto-boot starts (reads the boot sector + directory) but the boot-sector → `CPM+.SYS` load →
`$D505` Z80 hand-off does NOT complete (screen cleared, no banner, no Z80).

**CP/M step 2 (2026-06-25) — the boot CODE never executes; the KERNAL boot routine doesn't JMP to it.**
- The disk IS bootable: track 1 sector 0 (file offset 0) = `"CBM"` + inline 8502 boot code. Decoded:
  `SEI / JSR $FF84 (IOINIT) / LDA #$3E STA $FF00 (MMU cfg) / LDA #$C3 STA $FFEE / LDA #$08 STA $FFEF /
  LDA #$00 STA $FFF0 / JMP $FFD0`. The three stores write `C3 08 00` = a **Z80 `JP $0008`** trampoline
  at `$FFEE`; the `JMP $FFD0` enters the 8502→Z80 hand-off. (No boot message, no filename → the KERNAL
  should copy the sector to `$0B00` and JMP to the inline code at ~`$0B09`; CP/M load happens after the
  Z80 takes over.)
- Instrumented `Diag_C128_CpmAutoBoot_RealDisk` (fine PC poll): **`ranBootCode($0B00-$0BFF)=False`** —
  the 8502 NEVER executes the boot code. (`reachedSwitch@$FFD2` is a FALSE positive — `$FFD2` is CHROUT
  in the KERNAL jump table, not a switch.) The 8502 ends in a TIGHT 3-instruction spin at
  `$C25E: LDA $D0 / ORA $D1 / BEQ $C25E` — that is the **editor input-wait loop** (`$D0/$D1` =
  keyboard-buffer count), i.e. the machine auto-booted to a BLANK-screen input wait, NOT a crash, but
  WITHOUT running the boot code and WITHOUT the Z80.
**CP/M step 3 (2026-06-25) — TRACED TO THE EXACT BLOCKER via an 8502 control-flow tracer.** Attached a
minimal `IDebuggerHost` to `C128Machine.ActiveCpu` (the 6502 calls `ShouldBreak(pc)` per instruction —
`OnInstructionExecuted` is NOT called, so capture in `ShouldBreak`) and flagged boot milestones. The
earlier "boot code never runs" was a polling artifact — the boot runs LATE (~23M instr; the slow-IEC
boot-sector + directory reads take that long), so coarse polling missed it. Per-instruction milestones:
- `sawBootCode=True`, **`ioinitReturned($0B0D)=True`**, **`reachedJMP_FFD0($0B21)=True`**,
  **`reachedFFD0=True`** — the inline boot code runs FULLY: `SEI / JSR $FF84` (IOINIT completes after
  ~6k instrs in its raster-sync polls `$E142`/`$E147` = `LDA $D011/$D012` PAL timing — slow but passes)
  → returns → `LDA #$3E STA $FF00` (+ the `C3 08 00` Z80 `JP $0008` trampoline at `$FFEE`) → `JMP $FFD0`.
- BUT the captured flow FROM `$FFD0` is `FFD0 → FF17…FF2D → B003/B009 → FF7D → FA17…FA35 → FFD2 →
  EF79… → C00C/C72D (EDITOR)` — i.e. it does NOT select the Z80; it falls back to the editor input loop.
  `IsZ80Active` stays false, Z80 PC `$0000`.

**CP/M step 4 (2026-06-25) — the MMU `$3E` mapping is CORRECT; the blocker is the top-RAM CONTENT
(Z80-first power-on staging is missing).** Isolation tests (`C128Mmu3EMappingTests`, both PASS, 92ms):
after `STA $FF00=$3E`, a write+read at `$FFD0` AND `$E000` both hit RAM — so `$FF00=$3E` (mode-config
bits 4-5 = 11) DOES map RAM across `$C000-$FFFF` in our `MOS8722`/`PagedMemoryMapper`. The step-3 guess
("`$3E` keeps KERNAL ROM at the top") was WRONG: `$FFD0` is RAM; the step-3 flow (`$FFD0→$FF17…`) was
RAM execution of LEFTOVER/garbage bytes, not ROM.
- So the real blocker: the boot's `JMP $FFD0` lands in RAM that is NOT staged with the 8502→Z80 switch
  code. The boot only writes `$FFEE`=`C3 08 00` (the Z80 `JP $0008` first-fetch). `$FFD0-$FFED` must
  already contain 8502 code that writes `$D505` (Z80 select). On a REAL C128 the **Z80 runs FIRST at
  power-on** (separate memory map — VICE `z80mem.c` has its own `mem_read_tab`, BIOS at `$0000`; the
  CPU switch is `c128mmu.c mmu_switch_cpu` → `z80_trigger_dma`), and that Z80 power-on BIOS stages the
  shared top-RAM switch stubs and parks the Z80 in a resume-wait. OUR C128 deliberately starts at the
  8502 (models the state AFTER the hand-off) and NEVER runs the Z80 power-on, so the top-RAM stub is
  never staged and the Z80 isn't in its resume-wait → `JMP $FFD0` runs garbage and falls to the editor.
- **NEXT (architectural — the real CP/M enabler):** implement the C128 Z80-FIRST power-on. Run the Z80
  BIOS from reset with the Z80's own memory view (BIOS at `$0000`), let it stage the top-RAM CPU-switch
  stubs + hand off to the 8502 (the existing `$D505` framework does the swap), so that a later 8502
  `STA $D505` correctly resumes the Z80 into CP/M. Cross-ref VICE `z80mem.c`/`c128mmu.c`/`z80.c` for the
  Z80 memory map + switch, and MAME `c128.cpp` (`m_z80`). This is the dual-CPU work the framework was
  built for (`SwapActiveCpu`, `IsZ80Active`, `_z80Bios`). After sign-on: P5 (WD1770 MFM, foreign disks)
  + P6 (write/SAVE/format). Regression anchors: `C128Mmu3EMappingTests` (MMU), `Diag_C128_CpmAutoBoot_RealDisk`
  (milestones — currently `reachedFFD0=True`, target `z80Started=True`).

**CP/M step 5 (2026-06-25) — Z80-FIRST POWER-ON BOOT IMPLEMENTED + WORKING; CP/M now LOADS; final
blocker = burst.** Two fixes landed (commit cf852a89b):
1. **Z80 port I/O → memory.** The C128 Z80 reaches the VIC/CIA/SID/MMU via `IN/OUT (C)` where BC is the
   chip's FULL 16-bit address (the Z80 BIOS scans CIA1 with BC=`$DC00/$DC01`). The `MachineBuilder`
   defaulted the bus to an 8-bit port mask (truncating BC→`$00`), so the BIOS hung at `$04ED`. Fix:
   `_bus.SetIOPortMask(16)` + a catch-all `LambdaIOHandler($0000-$FFFF)` forwarding port↔memory (the
   8502 never issues port I/O, so this is Z80-only). Mirrors VICE `z80mem.c` `z80_io_*`.
2. **`C128Machine.Z80FirstBoot`** (opt-in): the Z80 is the RESET CPU (starts at BIOS `$0000`), runs the
   BIOS, then writes `$D505` to hand off to the 8502. `Reset()` leaves MMU bit0=0 (Z80) and makes the
   Z80 active. **Result: Z80-first boots BASIC to READY in ~2 s and parks the Z80 at `$FFED`** (the
   resume-wait the CP/M switch needs) — locked by `C128Z80FirstBootTests`.
- With Z80-first the CP/M auto-boot now STAGES the top-RAM stub (so `$FFD0` works), reads the boot
  sector, runs the boot code (`sawBootCode/ioinitReturned/reachedJMP_FFD0/reachedFFD0` all True), and
  **loads `CPM+.SYS` partway** — the 8502 enters the KERNAL serial-load loop `$E3AE-$E3C3` and the drive
  seeks to the file track (17). That loop is `LDA $DD00…BNE` (slow DATA) **+ `LDA $DC0D / AND #$08`**
  (CIA1 SP = BURST byte) — i.e. **the CP/M load uses burst fast-serial.** burst OFF → it waits at
  `$E3BA` for a fast byte that never comes; burst ON → it hits the known burst command-phase turnaround
  stall at `$E4F5` (drive never latches TALK / asserts CLK).
- **So CP/M sign-on now reduces to ONE remaining bug: the burst armed-drive turnaround** (already
  localized — MAME's armed 1571 stays in the `$9Axx` fast-serial responder + asserts CLK; ours falls to
  the slow `$EC2B` idle and never turns around). Fix that and CP/M should sign on. The Z80-first boot,
  `$FFD0` staging, MMU, GCR read, and the CPM+.SYS load path are all DONE.

**MAME bit-level model implemented, both sides (2026-06-24).** MAME `c1571.cpp` + `c128.cpp` +
`mos8722.cpp` ARE a bit-level reference (VICE only has the byte shortcut). The direction-gating
they model is the piece we were missing and is now implemented:
 - Drive "SER DIR" = VIA1 ($1800) Port A bit 1 (MAME c1571 VIA0 PA1). `Lle1571Drive` reads it
   (`OnPortAOutput`) and gates the CIA fast-serial: in TALK (1) the CIA SP/CNT INPUT pins are
   forced high (bus can't clock the shift register) and the CIA SP/CNT OUTPUTS drive SRQ/DATA;
   in LISTEN (0) inputs follow the bus, outputs idle. Formula matches MAME `update_iec()`
   exactly: `cnt = ser_dir || srq`, `sp = ser_dir || data`; pull SRQ when `ser_dir && !cnt_out`.
 - Host "FSDIR" = MMU MCR bit 3 (MAME mos8722 `MCR_FSDIR`). `C128Machine` reads it
   (`FsDir` = `_mmu.ModeConfigurationRegister() & 0x08`) and gates CIA1 the same way; re-applied
   on every MMU config change.
This fixed the spurious-clock derail (the boot-time fast chatter no longer clocks the drive CIA
when it isn't talking). All OPT-IN (default OFF): 76 Devices.IEC + 41 C128 deterministic green.

**REMAINING HANG — slow TALK-turnaround at $E4F5 (the fast/slow command-phase interaction).**
With burst on, the C128 now boots further but hangs in a SLOW-serial loop at KERNAL $E4F5:
`LDA $DD00 / CMP $DD00 / BNE / ASL A / BMI $E4F5` — it has told the drive to TALK and is waiting
for the drive to assert CLK (PA6), but the drive sits idle ($EC34, motor off) and never does. So
the C128 fast-serial capability handshake that happens DURING the LISTEN/TALK command (per
a1bert: "the computer sends one fast byte when commanding the drive to listen or talk and the
drive sends a fast serial byte back") is leaving the drive not completing the slow TALK
turnaround. NEXT: trace the command phase byte-by-byte — the C128 sends LISTEN/TALK on slow IEC
WHILE exchanging one fast byte on SRQ/DATA; verify our drive both (a) decodes the slow command
correctly despite the simultaneous fast byte and (b) sends its fast ack byte back, then asserts
CLK as talker. The likely gap is the timing/ordering of that one fast capability byte vs the slow
ATN command on the shared DATA line.

EXACT MECHANISM (2026-06-24): the fast capability byte corrupts the slow command on the shared
DATA line. The boot-phase bus-transition trace shows the slow ATN LISTEN/TALK command completes
(host bit-bangs at $E54D/$E40E/$E568, drive receives at $83xx), ATN releases, then the drive goes
IDLE ($EC2B) instead of turning around to talker — so the host hangs at $E4F5 waiting for CLK.
Bisect proof: drive CIA INPUT disabled → C128 boots (slow command uncorrupted) but the drive does
slow (no burst, it never got the fast probe); drive CIA INPUT enabled → C128 hangs (the fast byte
clocked into the drive CIA during the command corrupts the drive's slow command reception, so it
does not recognise TALK and idles). So: the drive NEEDS the fast probe to know to burst-talk, but
receiving it (bit-level, clocked from the shared DATA line) corrupts the simultaneous slow command.
On real HW + MAME the fast byte's DATA pulses and the slow command's DATA sample points don't
collide; ours do — a cycle-timing/phase problem in how the fast byte (CIA Timer-A paced) interleaves
with the slow command (CPU bit-banged) on the wired-OR DATA line. NEXT: either get that interleave
cycle-exact (compare against MAME running the same ROMs cycle-by-cycle), OR adopt the VICE-style
whole-byte CIA-to-CIA delivery for the RECEIVE side gated by direction (delivers the framed byte
without the bit-level DATA collision) — VICE 3.5 + vice-emu-code both do exactly this and it works.

BOTH ENDS CHARACTERIZED (2026-06-24): the structural model is right; it is a cycle-timing gap.
Drive-side PC band during the hang shows the drive IS handling the command — it cycles through
its IRQ dispatcher ($9DDE), the serial routines ($92xx / $99xx / $9Axx / $9DEx / $9E0x) and the
idle loop ($EBFF) — and the fast capability exchange DOES happen (drive clocks ~1 byte in and
sends 1 byte out, `byteOut=1`). But it never completes the slow TALK turnaround (it does not
assert CLK as talker), so the host spins at $E4F5. So the drive receives + acks the fast byte but
then does not proceed to the slow turnaround — i.e. the one fast byte is being exchanged at the
wrong point in (or with the wrong timing relative to) the slow LISTEN/TALK sequence, leaving the
1571 serial state machine not advancing to "I am the talker, assert CLK". The remaining work is to
get that fast/slow interleave cycle-correct: step the drive serial routine ($99xx/$9Axx) byte by
byte across the command phase, watching when ser_dir flips, when the CIA SP IRQ fires, and when the
drive should (but doesn't) pull CLK; cross-check the exact order against MAME running the same ROMs.

**(historical) HANDSHAKE ENGAGES AT BOOT BUT DOESN'T CONVERGE (2026-06-24).** Modelled the hardware gating
— clock the drive CIA input only when the 1571 has ARMED its SP interrupt (`MOS6526.SerialInterruptEnabled`)
— but it does NOT cure the boot stall, because the boot-phase probe shows the 1571 ARMS its CIA
SP interrupt during boot and the two ROMs actually EXCHANGE fast-serial bytes at boot (host CIA1
`byteOut=10`, drive CIA `byteOut=3`, ~160/48 CNT edges). So the C128↔1571 fast-serial handshake
is genuinely engaging from power-on but not converging, and that hangs the C128 boot. Two deep
issues remain, both needing cycle-accurate fast-serial fidelity (which VICE does NOT model — it
uses a byte-level CIA-SDR shortcut, so there is no bit-level reference emulator):
 1. The boot-time fast-serial handshake must converge (or time out / fall back) like real
    hardware instead of hanging the boot. Trace the C128 KERNAL fast-serial detect + the 1571
    fast-serial response, byte-by-byte, and compare the expected vs delivered values/timing.
 2. REFRAMED: there is NO slow-only C128+1571 LOAD to fix "first". With burst wiring OFF the
    host C128 CIA1 STILL drives fast serial (`byteOut=16`), so the C128 KERNAL uses fast serial
    UNCONDITIONALLY with a (fast-capable) 1571 — there is no slow fallback when both ends are
    fast-capable. The drive reaches the file-read job (ZP `$01`=$80, track 1 — the same point the
    C64 P3 path passes through) but stalls because the host expects the bytes FAST while the drive
    (wiring off) sends slow. So burst is MANDATORY for C128+1571 LOAD; the only path to a working
    C128 LOAD is to make the bit-level burst handshake converge.

Everything stays OPT-IN (default OFF): 76 Devices.IEC + C128 deterministic green, no regression.
`MOS6526.SerialInterruptEnabled` added for the gating model.

**NEXT (protocol-level):** the drive does NOT yet enter burst-SEND — its CIA stays input-mode
(`byteOut=0`, CRA=$01) and it sits in the slow disk-job wait (`$9FBA`) doing a slow read, while
the host has gone to burst. So the C128↔1571 burst NEGOTIATION isn't converging: the 1571 isn't
being told (or isn't recognising) "send this file via burst", so it never sets its CIA to
SP-output and shifts the file out on SRQ/DATA. Investigate how the C128 KERNAL requests a burst
read from a 1571 (the burst command bytes under ATN over slow IEC; the 1571 fast-serial enable),
trace the 1571 ROM after the filename is received to see why it stays on the slow talk path, and
get it to enter burst-send. Then the host (already burst-listening) should receive the bytes;
assert byte-identical payload + fewer host instructions than the slow path.

**Implementation plan (original) — faithful bit-level, like slow serial:**
1. Make SRQ a real wired-OR line carried by the bus (the `IECBus` already ORs `IECLine.Srq`;
   `IecController.SetSrq`/`SrqIn` exist). Wire each CIA's CNT pin to SRQ and SP pin to DATA:
   - host C128 CIA1: `OnCntOutput`→pull/release bus SRQ, `OnSpOutput`→drive bus DATA; bus
     SRQ edge→`Cia1.SetCntInput`, bus DATA level→`Cia1.SetSpInput`.
   - drive 1571 6526 ($4000, already exposed via `Lle1571Drive.Cia`): same against the bus.
   (Confirm the exact CIA-pin↔bus-line mapping against the C128 schematic
   `C128-CIA1-SRQIN-CNT.png` in RetroDocs + VICE's c128/1571 CIA pin setup before wiring —
   do NOT assume; the SP=DATA / CNT=SRQ mapping above is the expected one but verify.)
2. The C128 must expose CIA1 (it does not yet) so the bit-level pins can be wired; the drive
   already exposes its CIA.
3. The C128 KERNAL in C128 mode auto-negotiates burst over slow IEC first; the genuine 1571
   ROM (1571 mode) answers and clocks the bits on SRQ. Once the pins are wired, the real ROMs
   drive it bit-for-bit — same philosophy as the slow path. Validate with a C128 + LLE-1571
   `LOAD` test (mirror `Lle1571IecTests.LoadOverBus_RealKernal_ThroughGenuine1571Rom` on a
   C128 host), asserting byte-identical payload AND fewer host instructions than the slow path.

**PREREQUISITE RISK:** a C128-mode LOAD with a real 1571 will ATTEMPT burst (both ROMs
support it), so without SRQ wired it would hang rather than fall back — i.e. SRQ wiring is
required even to get a C128 over-the-bus LOAD working at all. ALSO: the C128 native-mode
boot-to-BASIC-input-loop is NOT yet a verified gate (`C128NativeBootTests` is `[Explicit]`;
`C128DiskLoadTests.LoadFromBasic_RealKernal…` self-ignores if the editor never reaches its
input loop). A reliable C128-mode `LOAD`-typing harness is needed for the burst test, and
may need to be established first.

After P4: **P5** wire the WD1770 MFM side + the C128 BOOT/boot-sector
path → **CP/M 3.0 signs on** (the Z80 takes over via the dual-CPU framework — that
half is done); **P6** write/SAVE/format.

CP/M test disks are downloaded at `<Documents>\RetroCore\Machines\C128\Disks\`
(`cpm.system.622-3282252.d64`, `cpm.622-5002336.d81`). 1571 ROMs at
`<Documents>\RetroCore\Drives\1571\ROMs\` (310654-05, 1571cr). Sources documented in
the C128 README + `lle-1571-drive-plan.md`.

## GOTCHAS — read before committing anything

1. **Shared working tree, multiple agents.** Stage files EXPLICITLY by path; never
   `git add -A`; check `git diff --cached`. These files are ANOTHER session's WIP —
   DO NOT commit or revert them: `CPU.MOS6502/src/MOS6502Instructionset*.cs`,
   `CpuMOS6502Disassembler.cs`, `Chips.MOS/src/VIA/MOS6522/MOS6522VIA.cs`,
   `SystemBus/src/UnmappedAccessCallback.cs`, `SystemBus/tests/UnmappedAccessPolicyTests.cs`,
   `Abstractions/src/Cpu/IMmuInspectable.cs`.
2. **Parked stash.** `git stash@{0}` ("WIP on master …") holds unvalidated,
   mixed-provenance LLE edits (a half-rewritten `Lle1571IecTests.cs` + partial
   `GcrDisk`/`Lle1571Drive` changes) left by interrupted/rate-limited agent runs.
   The committed P3 (`567b9b4ca`) builds + passes 16 LLE tests WITHOUT it.
   **Recommendation: DISCARD the stash and redo P3-finish cleanly** — don't trust it.
3. Do NOT `git stash --include-untracked` (removes untracked-but-referenced files).
4. Never mention AI/Claude in commits.

## How to build / test

- C128: `dotnet test src\Machines\Commodore\RetroCore.Machines.C128\tests\...csproj`
  (the native-boot probe + CP/M probe are `[Explicit]`; perf test `[Explicit]`).
- LLE drive: `dotnet test src\Devices\RetroCore.Devices.IEC\tests\...csproj`
  (`--filter FullyQualifiedName~Lle1571`).
- Regression set when touching shared code: Devices.IEC, Buses.IEC, Machines.C64,
  CPU.MOS6502 (391), Machines.Dragon (113, shares the paging path).
- After any `Machines.*` change: `pwsh src\eng\scripts\sync-port-status.ps1`.

## Memory pointers (auto-loaded)
`[[project_c128_port]]`, `[[project_lle_1571_drive]]`,
`[[project_c64_loading_iec_cartridge_plan]]`, `[[reference_vice_mame_c64_c128_source]]`
(VICE `E:\Dev\Emulators\C64\vice-emu-code\vice`, MAME `E:\Dev\Emulators\mame` —
clean-room: cite, never copy/name in shipped artifacts).
