//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // Runs the microcode processor, when there is one, from the clock of the ND-100.
    public partial class OctobusND5000Station
    {
        /// <summary>
        /// Bounded number of microwords to execute per ND-100 clock, mirroring
        /// <c>NDBusOctobus.AccpInstructionsPerClock</c>. 0 = the microword CPU is NOT clock-driven
        /// (parked, or the legacy run-thread mode). Set &gt; 0 by the microword attach to run the real
        /// SAMSON microcode deterministically on the machine's single clock thread. Tunable: larger =
        /// the microcode makes more progress per ND-100 instruction (services the mailbox sooner) at the
        /// cost of proportionally fewer ND-100 instructions per wall-clock second; smaller = the reverse.
        /// The per-clock BOUND is what makes clock-driven execution both non-starving and deterministic
        /// without any thread, park or doorbell.
        /// </summary>
        public int MicrowordInstructionsPerClock { get; set; }

        // MEASUREMENT ONLY (task #55, 2026-08-22, RULE #0 measure-before-build): total microword ticks
        // this station executed, and how many of those ticks were spent sitting at the microcode IDLE
        // poll (Mpc == 0o24670 = 0x29B8) with no mailbox work. If IdleTickCount ~= TickCount across a
        // slow console command, the microword CPU is burning host cycles spinning its 128-bit IDLE
        // microcode - the microword analog of the ND-100 level-0 idle-skip - and a microword idle-skip
        // would recover that wall-clock. Read as a delta across a phase (see MicroStateLine in the boot
        // probe test). No behaviour change; pure counters.
        public long MicrowordTickCount;
        public long MicrowordIdleTickCount;
        /// <summary>
        /// Times the PLOCK slice extension hit its bound with the memory lock still held
        /// (see CpuState.MemoryLockHeld). Should stay 0; a count means a read under modus bit 12
        /// was not followed by a write within 32 microwords.
        /// </summary>
        public int MicrowordPlockOverruns;
        private const ushort MicrowordIdleMpc = 0x29B8; // octal 024670 - the microcode IDLE poll entry

        /// <summary>
        /// The microcode's instruction-FETCH entry (octal 000202, labelled <c>NOOP</c> in
        /// MICRO-5800-B30.LABE) - a lone <c>G,OOPS</c> word, which is the word that fetches and
        /// dispatches the macro instruction at <c>Regs.P</c>.
        /// </summary>
        /// <remarks>
        /// This is where a MON-call resume must put <c>Mpc</c>. Every macro-code runner in the
        /// CPU.ND5000 test suite enters here for the same reason, so the value is well precedented
        /// rather than chosen - see <c>InstructionFamilyTests.NoopEntry</c> and its siblings.
        /// </remarks>
        private const ushort MicrowordFetchMpc = 0x82;  // octal 000202 - NOOP, the G,OOPS fetch word

        // ── MICROWORD IDLE-SKIP (task #55, 2026-08-22) ──────────────────────────────────
        // MEASURED: a slow ND-500 monitor command (e.g. STATUS) spins the microcode's IDLE poll
        // ~16.9M times = ~694M microword ticks (~165s of the 191s command), while SINTRAN slowly
        // prepares each octobus frame on the ND-100 side. The microcode idle loop (pseudocode §3.1)
        // is: IDLE_1 (024702) { SCAN_ACCP(); if mem[head_cell]!=0 activate; } - it makes NO progress
        // until SINTRAN queues work. So when the microcode Mpc sits at an idle-poll ANCHOR we run the
        // poll only once every MicrowordIdlePollDivisor ND-100 clocks and skip the microword ticks on
        // the others. While skipping we tick 0, so Mpc stays frozen at the anchor and the next clock
        // skips again - a clean ~divisor× cut. The microcode re-reads the mailbox head + ACCP flags on
        // each real poll, so new work is noticed within at most MicrowordIdlePollDivisor ND-100
        // instructions (negligible vs a million-instruction SINTRAN command). This is the microword
        // analog of the ND-100 level-0 idle fast-forward. DEFAULT OFF (opt-in) = zero regression
        // surface; enabled together with the ND-100 idle-skip by ND100Machine.TryEnableDeterministicIdleSkip.
        public bool MicrowordIdleSkipEnabled;
        public int MicrowordIdlePollDivisor = 64;   // skip 63 of every 64 idle clocks; ≤64-instr re-poll delay
        private long _idleClockCounter;
        public long MicrowordIdleSkipClocks;        // measurement: how many clocks were skipped
        // Per-reason diagnostic tallies (task #55): why an anchor-clock did NOT skip, so a single run
        // pins the blocking condition instead of guessing across 5-minute boots.
        public long MicrowordAnchorHits;            // clocks where Mpc was at an idle anchor
        public long MicrowordNoSkipAflag;           //   ...but AFLAG != 0 (ACCP work)
        public long MicrowordNoSkipX5act;           //   ...but X5ACT == 0 (activation pending)

        // The idle-poll anchor ranges (OCTAL, from the status Mpc histogram + microcode LABE): the
        // SCAN_ACCP poll (016554-016564 = 0x1D6C-0x1D74) and the IDLE/IDLE_1 spin (024670-024720 =
        // 0x29B8-0x29D0). Both are idle-EXCLUSIVE - macrocode execution never sits here - so throttling
        // when Mpc is in either range can never slow a running process. (The 0o104/0o105 constant-pool
        // words the idle cycle also touches are SHARED with real code and are deliberately NOT anchors.)
        private static bool IsMicrowordIdleAnchor(ushort mpc)
            => (mpc >= 0x1D6C && mpc <= 0x1D74) || (mpc >= 0x29B8 && mpc <= 0x29D0);

        // The microcode's OWN idle condition (task #55, 2026-08-22): the ex-queue head X5BEX (2 words at
        // _extBlockBase) is EMPTY when it reads 0xFFFFFFFF (-1) or 0 - exactly WalkQueue's own empty test.
        // A valid address = a queued message (a mailbox activation, INCLUDING the 3RMICV watchdog, which
        // queues a message), so gating the idle-skip on this catches every activation with ZERO latency
        // and correctly reports idle. This REPLACES the earlier X5ACT proxy, which was wrong: X5ACT!=0
        // held during status idle (skip engaged) but X5ACT stuck at 0 through give-pages (skip blocked)
        // even though the queue was empty and the microcode was idle-looping the SAME spin - MEASURED.
        private bool MailboxQueueEmpty()
        {
            if (_extBlockBase == 0) return false;             // base unknown -> treat as work (never skip)
            uint bex = ((uint)ReadNd100Word(_extBlockBase) << 16) | ReadNd100Word(_extBlockBase + 2);
            return bex == 0xFFFFFFFF || bex == 0;             // -1 [V] empty; 0 = uninitialized guard
        }

        // MICROWORD Mpc HISTOGRAM (task #55, 2026-08-22): status was measured at 694M microword ticks
        // with uIdle(=Mpc 0x29B8)=54 - so the spin is NOT the 0x29B8 IDLE entry but SOME OTHER microcode
        // loop (the after-status Mpc was 0o16564, in the SCAN_ACCP poll region 0o16554). To NAME the exact
        // spin addresses we tally ticks per Mpc into a flat 16384-entry array (one array-increment per tick
        // when enabled; the store is the whole control store). Read the top-N after a slow command to see
        // which microwords burn the 694M ticks - the microword analog of the ND-100 PC histogram. Default
        // OFF (null) so a normal run pays nothing; the boot probe allocates + reads it around the phase.
        public long[] MicrowordMpcHist;

        // Last exception a clocked microword tick threw (an unimplemented microword etc.). Captured so a
        // fault on the machine clock thread leaves a breadcrumb and stops the CPU, instead of taking the
        // whole emulator process down (this runs on the ND-100's own thread now).
        private Exception _lastMicrocodeError;

        /// <summary>The last fault thrown by a clock-driven microword tick, or null.</summary>
        public Exception LastMicrocodeError => _lastMicrocodeError;

        /// <summary>The microcode Mpc at the moment <see cref="LastMicrocodeError"/> was thrown.</summary>
        public ushort LastMicrocodeErrorMpc { get; private set; }

        /// <summary>
        /// CLOCK-DRIVEN microword execution - called once per ND-100 clock from
        /// <c>NDBusOctobus.Clock()</c>. Advances the real SAMSON microcode by up to
        /// <see cref="MicrowordInstructionsPerClock"/> microwords ON THE SAME SINGLE THREAD as the
        /// ND-100 - no run thread, no doorbell, no park, no race. The microcode itself runs its IDLE
        /// poll, walks the mailbox and answers, so it REPLACES the C# servicer (<c>ServiceMailboxOnClock</c>
        /// stays false in this mode). Gated on <c>_microprogramRunning</c> so the CPU stays stopped through
        /// the CS-load window (STOPMIC -&gt; CMWWC -&gt; STARTMIC), exactly like real hardware where the
        /// microcode does not execute until STARTMIC.
        /// </summary>
        public void ServiceMicrocodeOnClock()
        {
            int budget = MicrowordInstructionsPerClock;
            if (budget <= 0 || _microcodeAdapter == null || !_microprogramRunning)
                return;

            RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC cpu = _microcodeAdapter.Cpu;

            // MICROWORD IDLE-SKIP (task #55): when the microcode is parked at its idle-poll anchor with
            // NOTHING pending, only actually run the poll every MicrowordIdlePollDivisor-th ND-100 clock -
            // skip the ticks on the others so a slow ND-500 command does not burn ~694M idle microword
            // ticks. "Nothing pending" must mirror EXACTLY the two cells the idle poll itself checks, or a
            // late answer trips SINTRAN's watchdog into a timeout/restart livelock (MEASURED: with only an
            // AFLAG guard, status hung >13min because the 3RMICV watchdog activates via X5ACT - NOT an
            // AFLAG bit - and got answered up to a divisor late). So gate on ALL of:
            //   * AFLAG == 0            - no ACCP work (AOBF/AIBF/ATRAP/OCB), the SCAN_ACCP path;
            //   * _activationPending==0 - no doorbell already signalled but undrained;
            //   * X5ACT (ext+0x0A) != 0 - no mailbox activation pending. X5ACT==0 is EXACTLY what SINTRAN
            //     writes to activate (incl. the 3RMICV watchdog); ServiceMailbox uses the same test. We
            //     read the cell DIRECTLY (not via the frozen microcode), so the clock AFTER SINTRAN writes
            //     0 the guard fails and the microcode ticks - ZERO added latency on every activation path.
            // Only when all three say idle do we throttle. Ticking 0 leaves Mpc frozen at the anchor, so
            // the next clock skips too until the divisor lets one keep-alive poll through. A running process
            // (Mpc outside the anchor ranges) is never throttled.
            // NOTE: _activationPending is deliberately NOT part of this guard. It is the C#-servicer-path
            // signal (drained by DrainPendingActivation, which never runs in clock-driven microword mode),
            // so it sticks at 1 after the first activation and would block the skip forever (MEASURED v3:
            // uSkip=0). The X5ACT cell read below is the authoritative, self-clearing gate the microcode
            // itself uses (it re-arms X5ACT to 1 after servicing), so it is what we mirror.
            if (MicrowordIdleSkipEnabled && cpu.State.Stopped == 0
                && MicrowordIdlePollDivisor > 1
                && IsMicrowordIdleAnchor(cpu.State.Mpc))
            {
                MicrowordAnchorHits++;
                bool aflagBusy = MicroReadAFlags() != 0;
                if (aflagBusy) MicrowordNoSkipAflag++;
                // The microcode's own idle test: the X5BEX ex-queue is empty (no queued message). A queued
                // message (incl. the 3RMICV watchdog) makes this false -> no skip -> serviced with zero delay.
                bool queueBusy = !MailboxQueueEmpty();
                if (queueBusy) MicrowordNoSkipX5act++;   // counter name kept; now = "queue not empty" blocks
                if (!aflagBusy && !queueBusy)
                {
                    if ((++_idleClockCounter % MicrowordIdlePollDivisor) != 0)
                    {
                        MicrowordIdleSkipClocks++;
                        return; // skip - the microcode is genuinely idle-polling with nothing pending
                    }
                    // else fall through and run one full keep-alive poll iteration this clock
                }
            }
            try
            {
                for (int i = 0; i < budget; i++)
                {
                    // A MON call / stop parks the CPU (State.Stopped != 0) until a restart clears it.
                    if (cpu.State.Stopped != 0)
                    {
                        // RESUME-AFTER-MON (2026-08-21): the servicer answered the swapper's MON and
                        // applied the restart through the bridge (FUNCV->X1, KFLIP->K, write-back done),
                        // signalling bridge.RestartPending. The resume contract (Nd5000MonServiceLoopTests
                        // 30-35, from the CALLG seg-31 seam) is: clear State.Stopped and keep ticking - the
                        // CPU re-fetches at Regs.P (=L, the return address the MON set). Consume the flag
                        // here (the servicer is bus-owned/READ-ONLY and only sets it). Without this the
                        // octobus lane leaves the swapper parked at its announce forever (the full-boot
                        // symptom: P frozen at 0x08008255, stopped=1, RestartPending=True).
                        if (_microcodeBridge != null && _microcodeBridge.RestartPending)
                        {
                            _microcodeBridge.RestartPending = false;
                            cpu.State.Stopped = 0;

                            // AND PUT Mpc BACK ON THE FETCH WORD (2026-09-07). Clearing Stopped
                            // alone does NOT make the CPU "re-fetch at Regs.P" as the comment
                            // above claimed: the MON call parks from INSIDE the segment-31 CALL's
                            // microcode (CpuND5000UC sets Regs.L/P and State.Stopped = 1 and returns
                            // mid-sequence), so Mpc is still somewhere in the CALL. Ticking from
                            // there resumes the CALL, which re-reads an operand specifier that the
                            // restart never restored, and the microcode rejects it.
                            //
                            // Measured route, on the real B30 store, in SwapperParkOpcodeTests:
                            //   CALL_1 (0o647) -> ILL_OP_SPEC (0o3136) -> DUMMY (0o103)
                            // which is precisely the live START-SWAPPER symptom this method's own
                            // comment describes - "P frozen at 0x08008255, stopped=1" with the
                            // engine parked at Mpc=0o103. With the fetch word restored, the same
                            // bed walks 60 instructions of the real swapper without parking.
                            //
                            // The sibling resume OnStartProcessND5000 (Nd5000CpuProcessBridge)
                            // already does the equivalent - it sets Mpc = IdleAddress alongside
                            // Stopped = 0. This path was the one that did not.
                            cpu.State.Mpc = MicrowordFetchMpc;
                            // fall through to Tick - the CPU now re-fetches at Regs.P
                        }
                        else
                        {
                            // GENUINELY PARKED - AND THIS IS WHY SINTRAN TIMES OUT (2026-09-07).
                            //
                            // Measured in run602 on a valid pack: the extension block ends the run
                            // with X5ACT=0000 and QUEUE NON-EMPTY on the CPU we drive, while the
                            // three idle CPUs still read FFFF. X5ACT is -1 at init, 0 means WORK
                            // PENDING, and the microcode IDLE loop polls it and RE-ARMS it to 1. A
                            // lingering 0 therefore means NOBODY POLLED. SINTRAN answers
                            // "ND-500(0) timeout" to place-domain, nothing is placed, RUN says
                            // NO WELL DEFINED PROGRAM IN MEMORY, and no 3START ever follows.
                            //
                            // The reason is this branch. On the real machine a monitor call does
                            // not leave the CPU stopped: it exits through CALL_END9 -> SET_IDLE ->
                            // the MSG_END answer tail, which jumps to IDLE at 017435/017452 and
                            // polls X5ACT. Our seam instead sets State.Stopped = 1, so the
                            // microcode is NOT in its idle loop - and the C# stand-in servicer is
                            // switched OFF for this lane (ND100Machine.ND5000.cs sets
                            // ServiceMailboxOnClock = false when the microcode runs, to avoid
                            // double-servicing). Both are therefore silent, and the doorbell is a
                            // write into a cell no one reads.
                            //
                            // DrainDoorbells is the hook this was designed for - its own summary
                            // says "one X5ACT idle-poll iteration runs regardless (the microcode
                            // IDLE loop shape) ... wire this as the CPU run thread's park hook".
                            // Calling it HERE is safe against the double-service race the attach
                            // code guards: we are inside the parked branch, so the microcode is by
                            // construction not walking the mailbox at the same time.
                            //
                            // This is a STAND-IN for the microcode's own idle poll, not for
                            // SINTRAN - it answers the mailbox the way the IDLE loop would. It
                            // does NOT answer monitor calls on SINTRAN's behalf.
                            //
                            // NOT the refuted run503 change: that one assigned Mpc = IDLE, which
                            // skips SET_IDLE and dies. Nothing here touches Mpc.
                            DrainDoorbells();
                            break;   // still parked - the CPU itself has nothing to run
                        }
                    }
                    // Measurement (task #55): tally total ticks and idle-poll ticks BEFORE the tick, so
                    // the Mpc read is the address the microcode is about to execute from. Cheap (two adds).
                    MicrowordTickCount++;
                    if (cpu.State.Mpc == MicrowordIdleMpc) MicrowordIdleTickCount++;
                    // Per-Mpc tally (task #55) when armed - names the exact spin addresses in a slow command.
                    var hist = MicrowordMpcHist;
                    if (hist != null) { ushort m = cpu.State.Mpc; if (m < hist.Length) hist[m]++; }
                    cpu.Tick();

                    // ND-500 P-WATCH (2026-09-08). This is the REAL tick loop for the run-thread
                    // config (MicrowordInstructionsPerClock>0, ServiceMailboxOnClock=false); the
                    // adapter's own RunThreadBody is NOT used here, so the watch must live here or it
                    // sees zero G,OOPS boundaries. Fire at the macro-instruction retirement boundary.
                    if ((_microcodeAdapter.MacroPcWatch != null
                         || _microcodeAdapter.MacroPcRangeHi > _microcodeAdapter.MacroPcRangeLo)
                        && cpu.Regs.GoopsFlag != 0)
                    {
                        _microcodeAdapter.MacroPcBoundariesSeen++;
                        uint pnow = cpu.Regs.P;
                        bool hit = _microcodeAdapter.MacroPcWatch != null && _microcodeAdapter.MacroPcWatch.Contains(pnow);
                        if (_microcodeAdapter.MacroPcRangeHi > _microcodeAdapter.MacroPcRangeLo
                            && pnow >= _microcodeAdapter.MacroPcRangeLo && pnow < _microcodeAdapter.MacroPcRangeHi)
                        {
                            _microcodeAdapter.MacroPcRangeHits++;
                            hit = true;
                        }
                        if (hit) _microcodeAdapter.MacroPcWatchHit?.Invoke(pnow);
                    }

                    // ROBUST IDLE-SKIP ENGAGEMENT (task #55, 2026-08-22): the batch-entry guard above only
                    // engages the skip if this clock STARTED at an idle anchor. MEASURED: give-pages spins
                    // the SAME idle loop as status (identical Mpc histogram) yet the skip fired ZERO times
                    // there, because its batch-entries never coincidentally landed on an anchor - so the
                    // microcode ran the full budget every clock, cycling THROUGH the anchors mid-batch and
                    // never freezing. FIX: the moment a tick lands the microcode at an idle anchor with
                    // NOTHING pending, stop the batch HERE. That parks Mpc on the anchor, so the NEXT clock's
                    // batch-entry guard sees it and the divisor skip engages reliably (independent of tick/
                    // clock alignment). The aflag/X5ACT reads run ONLY when at an anchor (≈once per idle
                    // iteration), and only when idle-skip is enabled - so real ACCP work (aflag!=0) never
                    // breaks early and is never fragmented.
                    if (MicrowordIdleSkipEnabled && MicrowordIdlePollDivisor > 1
                        && IsMicrowordIdleAnchor(cpu.State.Mpc)
                        && MicroReadAFlags() == 0
                        && MailboxQueueEmpty())
                    {
                        break; // park at the anchor; next clock's entry guard engages the skip
                    }
                }
                // PLOCK: the microprogram is inside a hardware test-and-set (a read under modus
                // bit 12 with its write still to come). The hardware locks the memory between
                // those two cycles; this host's equivalent is not to hand the clock back to the
                // ND-100 (whose SUNLOCK/TSET share the cell) until the write has landed. Bounded:
                // LOCK_COM1's read-to-write distance is 5 microwords. Without this, run663-665
                // (2026-09-08) lost SINTRAN's SUNLOCK under the microcode's stale write-back and
                // X5SEM stayed 0xFFFF with no owner.
                int plockGuard = 0;
                while (cpu.State.MemoryLockHeld && cpu.State.Stopped == 0 && plockGuard++ < 32)
                {
                    MicrowordTickCount++;
                    cpu.Tick();
                }
                if (cpu.State.MemoryLockHeld)
                {
                    MicrowordPlockOverruns++;
                    cpu.State.MemoryLockHeld = false;
                }
            }
            catch (Exception ex)
            {
                // An unimplemented microword throws. This runs on the machine clock thread, so letting
                // it escape would kill the whole emulator. Capture it (the Mpc names the faulting
                // microword) and stop the CPU so the clock keeps running and the fault is reportable.
                _lastMicrocodeError = ex;
                LastMicrocodeErrorMpc = cpu.State.Mpc;
                cpu.State.Stopped = 1;
                // THE STACK, NOT JUST THE MESSAGE. "IndexOutOfRangeException: Index was outside the
                // bounds of the array" at Mpc 0o15142 (B31, 2026-09-27) names no array; the log line
                // was the only record of the fault and it could not say which memory or table was
                // indexed. One fault per run, so the cost is nothing.
                Log($"MICROWORD FAULT @Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
        }
    }
}
