//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500.Servicer
{
    // The list of monitor calls with their answers and cost, for finding faults.
    public sealed partial class Nd500CpuProcessBridge
    {
        /// <summary>
        /// The MSG_CONMC_33/4/5 write-back loop [V]: plain 32-bit writes into
        /// process (virtual) memory at the mask-selected parameter addresses.
        /// Shared by the 24B and 26B restarts (which differ only in the copy
        /// that follows - in microcode order, see R2-7).
        /// </summary>
        /// <summary>
        /// D4 diagnostic trail of the swapper's monitor-call exchange with SINTRAN: what it asked
        /// (MON number, parameter addresses + values) and what SINTRAN wrote back. The swapper gets
        /// its RIOM source pointer this way, so a missing or zero write-back is directly visible.
        /// </summary>
        public readonly System.Collections.Generic.List<string> MonCallLog =
            new System.Collections.Generic.List<string>();

        // ─────────────────────────────────────────────────────────────────────
        // THE MON ROUND-TRIP COUNTERS - "did the call actually cross the bus?"
        //
        // THE PROJECT GOAL is real programs answered by REAL SINTRAN on the ND-100 over the
        // bus/octobus. Terminal output alone does NOT prove that: our C# SintranEmulation layer
        // produces output that looks identical (2026-08-24, CPU-STAT). These three counters are
        // the cheap programmatic discriminator a harness asserts on:
        //
        //   * a MON call the process made and we FORWARDED  -> MonitorCallStopsForwarded
        //   * SINTRAN's 24B 3MONCO answer that came BACK    -> MonitorCallRestarts
        //   * SINTRAN's 26B 3WMONCO answer that came BACK   -> WaitMonitorCallRestarts
        //
        // Console output present with RealSintranMonRoundTrips == 0 means the C# layer answered
        // (cross-check EmulatedMonPathMarker.Count, which counts that layer directly) - the run
        // does NOT count and the test must FAIL. Stops without restarts is the other real
        // outcome: SINTRAN was asked and never answered, which names a live blocker.
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>MON calls this bridge handed to the servicer (STOPR=1/MOCALL stop written and
        /// answered in place). One per segment-31 CALLG the process executed and we forwarded.</summary>
        public int MonitorCallStopsForwarded { get; private set; }

        /// <summary>24B 3MONCO restarts ACCEPTED from the ND-100 - i.e. real SINTRAN answered a
        /// forwarded MON call and this bridge applied the answer to the parked process.</summary>
        public int MonitorCallRestarts { get; private set; }

        /// <summary>26B 3WMONCO (wait-variant) restarts ACCEPTED from the ND-100.</summary>
        public int WaitMonitorCallRestarts { get; private set; }

        /// <summary>
        /// 26B answer copies whose write failed WITHOUT raising a trap. Each one left the process
        /// parked with no message back to SINTRAN; anything above zero is a defect.
        /// </summary>
        public int AnswerCopyFailuresWithoutTrap { get; private set; }

        // Set while OnWaitMonitorCallRestart runs the MSG_CONWR_1 copy, so OnUnhandledTrap can
        // tell a fault raised by the copy (restart at P, no instruction running) from one raised
        // by an instruction (restart at P1). _answerCopyTrapped says the copy's fault was posted.
        private bool _answerCopyInProgress;
        private bool _answerCopyTrapped;

        /// <summary>Total answers that came back over the bus from the ND-100. THIS is the number
        /// a real-SINTRAN harness asserts is greater than zero.</summary>
        public int RealSintranMonRoundTrips => MonitorCallRestarts + WaitMonitorCallRestarts;

        /// <summary>One-line summary for a transcript, so a capture always records which MON path
        /// produced it rather than leaving the reader to guess.</summary>
        public string MonPathReport()
        {
            return $"[MON PATH] forwarded={MonitorCallStopsForwarded} " +
                   $"3MONCO={MonitorCallRestarts} 3WMONCO={WaitMonitorCallRestarts} " +
                   $"realRoundTrips={RealSintranMonRoundTrips} " +
                   $"answeredByCsharpEmulation={Sintran.EmulatedMonPathMarker.Count}";
        }

        /// <summary>
        /// How many MON-call lines to keep. This is a RING, not a first-N cap, and the
        /// difference is the whole point: the cap this replaced was `MonCallLog.Count &lt; 64`,
        /// which filled during PLACE-DOMAIN and so held nothing at all from the RUN that
        /// actually failed. A write-back fault during RUN went unrecorded because the log had
        /// been full for thousands of messages - the same trap the message log already had to
        /// be converted away from. Keep the NEWEST lines; the failure is at the end.
        /// </summary>
        private const int MonCallLogMax = 400;

        /// <summary>
        /// Append one MON-call line, dropping the oldest when full. Every MonCallLog.Add in
        /// this file goes through here so no site can reintroduce a first-N cap.
        /// </summary>
        // FREEZE-AT-THE-EVENT. MonCallLog is a RING, so after a long run it holds the TAIL. That
        // is the wrong end for this question: MEASURED 2026-08-25, the run-phase dump opens with
        // the 0x437 cascade ALREADY under way, because the onset scrolled out thousands of
        // messages earlier. A ring cannot show an event it has already passed.
        //
        // With ND500_FREEZE_MONLOG_ON_ERR=1 the ring stops evicting a short while after the FIRST
        // "illegal monitor call number" answer, so the trail holds the RUN-UP to the first failure
        // instead of the aftermath of the hundredth. Off by default: the tail is what every other
        // diagnostic in here expects.
        private bool _monLogFrozen;
        private int _monLogFreezeCountdown = -1;   // -1 = not armed

        /// <summary>Arm the freeze on the first answer that reports 1013B (illegal MON number).</summary>
        private void ArmMonLogFreeze(uint funcv, bool kFlag)
        {
            if (_monLogFrozen || _monLogFreezeCountdown >= 0)
                return;                                  // already armed or already frozen
            if (!kFlag || funcv != 0x20B)
                return;                                  // 0x20B = 1013B, illegal monitor call number
            if (Environment.GetEnvironmentVariable("ND500_FREEZE_MONLOG_ON_ERR") != "1")
                return;
            // Keep recording a little past the event so the answer AND the next call are visible.
            _monLogFreezeCountdown = 24;
            MonCallLog.Add("  *** FREEZE ARMED: first 1013B answer seen - ring stops evicting ***");
        }

        // ── THE UNCAPPED MON TRAIL ─────────────────────────────────────────────
        // MonCallLog is a 400-entry RING. In a run that services a thousand page faults it
        // holds only the last fraction of a percent, so "the MON exchange" as printed at a
        // gate is a tail, not a record - the same first-N/last-N trap that has cost this
        // investigation repeatedly. When ND500_MONLOG names a path, EVERY line is also
        // streamed there with a sequence number, so the full call/answer history survives.
        // The ring stays as-is for the in-test dump; this is additive.
        private System.IO.StreamWriter _monLogFile;
        private long _monLogSeq;
        private int _monLogSinceFlush;

        /// <summary>Opens the uncapped MON trail if ND500_MONLOG names a path. Idempotent.</summary>
        /// <param name="suffix">
        /// Put in front of the file extension when not empty. Each ND-5000 CPU has a bridge of
        /// its own, and two bridges cannot write one file: a station passes its number, so
        /// "mon.log" becomes "mon.st56.log" for station 070B.
        /// </param>
        /// <remarks>
        /// ND500_MONLOG_AUTOFLUSH=1 writes every line through at once, for a run that is
        /// stopped from outside and would otherwise lose up to 511 lines.
        /// </remarks>
        public void OpenMonLogFromEnvironment(string suffix = "")
        {
            if (_monLogFile != null) return;
            string path = Environment.GetEnvironmentVariable("ND500_MONLOG");
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!string.IsNullOrEmpty(suffix))
                path = System.IO.Path.ChangeExtension(path, null) + "." + suffix + System.IO.Path.GetExtension(path);
            string autoFlush = Environment.GetEnvironmentVariable("ND500_MONLOG_AUTOFLUSH");
            try
            {
                _monLogFile = new System.IO.StreamWriter(path, false)
                {
                    AutoFlush = !string.IsNullOrEmpty(autoFlush) && autoFlush != "0"
                };
                _monLogFile.WriteLine("# ND-500 MON trail - every call and every answer, uncapped");
            }
            catch (System.IO.IOException) { _monLogFile = null; }
            catch (UnauthorizedAccessException) { _monLogFile = null; }
        }

        /// <summary>Flushes the uncapped MON trail. Safe when it was never opened.</summary>
        public void FlushMonLog()
        {
            if (_monLogFile == null) return;
            try { _monLogFile.Flush(); } catch (System.IO.IOException) { }
        }
        // A1 monitor-call cost accounting - see the COST stamp in the MON trail builder.
        // The clock starts with the bridge, so the first stop's baseline is bridge construction;
        // that is why the first line prints "(first stop - no baseline)" instead of a delta.
        private readonly System.Diagnostics.Stopwatch _monCostClock = System.Diagnostics.Stopwatch.StartNew();
        private ulong _monCostLastNd100Instrs;
        private long _monCostLastHostMs;
        private bool _monCostPrimed;

        // A1's VERIFY, which the per-stop stamp alone does not satisfy: "a printed table
        // call# / MON number / ND-100 instrs / host ms, plus a stated instructions-per-host-second
        // rate for the run". The stamps are scattered through a multi-megabyte trail, so reading
        // the distribution out of them means grepping and re-deriving by hand - which is exactly
        // how the run333 "cost halved" misread happened (the log was doubled and the raw counts
        // were read straight off it). A summary the harness prints ITSELF cannot be miscounted
        // that way, and it states the rate rather than leaving it to arithmetic afterwards.
        private readonly System.Collections.Generic.List<ushort> _monCostMon = new System.Collections.Generic.List<ushort>();
        private readonly System.Collections.Generic.List<ulong> _monCostInstrs = new System.Collections.Generic.List<ulong>();
        private readonly System.Collections.Generic.List<long> _monCostMs = new System.Collections.Generic.List<long>();

        /// <summary>
        /// Render the A1 cost table: one row per forwarded monitor-call stop, then totals and the
        /// run's instructions-per-host-second rate.
        /// </summary>
        /// <returns>
        /// A multi-line block, or a line saying no costed stops were recorded.
        /// </returns>
        /// <remarks>
        /// The first stop has no baseline (the clock starts with the bridge), so it is excluded
        /// from the table rather than reported as a delta from bridge construction.
        /// The MEDIAN is printed beside the mean because this distribution is not symmetric -
        /// measured on run332, 52 of 65 stops sat at ~16.243M while 11 sat at ~8.12M, and a mean
        /// alone hides that it is two clusters rather than a spread.
        /// </remarks>
        public string MonitorCallCostTable()
        {
            if (_monCostInstrs.Count == 0)
                return "  A1 cost table: no costed monitor-call stops recorded this run.";

            var sb = new System.Text.StringBuilder();
            sb.Append("  A1 MONITOR-CALL COST - one row per forwarded stop, cost is since the PREVIOUS stop")
              .Append(System.Environment.NewLine);
            sb.Append("    call#   MON      nd100Instrs      hostMs").Append(System.Environment.NewLine);

            ulong totInstr = 0;
            long totMs = 0;
            for (int i = 0; i < _monCostInstrs.Count; i++)
            {
                totInstr += _monCostInstrs[i];
                totMs += _monCostMs[i];
                sb.Append(string.Format("    {0,-6} {1,-7} {2,14} {3,11}",
                        i + 1,
                        System.Convert.ToString(_monCostMon[i], 8) + "B",
                        _monCostInstrs[i],
                        _monCostMs[i]))
                  .Append(System.Environment.NewLine);
            }

            var sorted = new System.Collections.Generic.List<ulong>(_monCostInstrs);
            sorted.Sort();
            ulong median = sorted[sorted.Count / 2];

            sb.Append(string.Format("    TOTAL  {0} stop(s)  {1} instrs  {2} ms",
                    _monCostInstrs.Count, totInstr, totMs))
              .Append(System.Environment.NewLine);
            sb.Append(string.Format("    mean {0} instrs/stop, median {1} instrs/stop, mean {2} ms/stop",
                    totInstr / (ulong)_monCostInstrs.Count,
                    median,
                    totMs / _monCostInstrs.Count))
              .Append(System.Environment.NewLine);
            sb.Append(totMs > 0
                    ? string.Format("    RATE {0} ND-100 instructions per host second",
                        (long)(totInstr / (ulong)System.Math.Max(1L, totMs) * 1000UL))
                    : "    RATE (no host time elapsed - cannot state a rate)");
            return sb.ToString();
        }

        private void NoteMonCall(string line)
        {
            // STREAM FIRST, and deliberately BEFORE the freeze/ring logic: the file is
            // meant to be the complete record, so neither the freeze latch nor the ring
            // eviction may censor it.
            if (_monLogFile != null)
            {
                try
                {
                    // TWO NUMBERS ON PURPOSE: #n is this trail's own count (stable across runs,
                    // easy to cite) and [n] is the SHARED sequence that orders this line against
                    // the MPM trace, the frame log and the trap records. Keeping both means the
                    // citations already written down do not stop meaning what they meant.
                    _monLogFile.WriteLine($"#{++_monLogSeq,-7} [{Nd500EventClock.Next()}] {line}");
                    if (++_monLogSinceFlush >= 512) { _monLogSinceFlush = 0; _monLogFile.Flush(); }
                }
                catch (System.IO.IOException) { }
            }
            if (_monLogFrozen)
                return;
            if (_monLogFreezeCountdown >= 0 && --_monLogFreezeCountdown < 0)
            {
                MonCallLog.Add("  *** FREEZE: trail held at the first failure ***");
                _monLogFrozen = true;
                return;
            }
            if (MonCallLog.Count >= MonCallLogMax)
                MonCallLog.RemoveAt(0);
            MonCallLog.Add(line);
            MonCallLogTotal++;
        }

        /// <summary>
        /// Lines ever added to <see cref="MonCallLog"/>, never decremented. The ring evicts from the
        /// front, so an index into it is not a position in time; a watcher that wants "every line
        /// since I last looked" keeps this count and reads the ring's last (Total - seen) entries.
        /// </summary>
        public long MonCallLogTotal { get; private set; }

        // ─────────────────────────────────────────────────────────────────────
        // THE SWAPPER'S WORK-ORDER CELLS
        //
        // SWAPPER-K01's dispatch function code arrives as the OUT result of its MON 377B
        // SUB-FUNCTION 1 call, lands in DSEG 0x240B0, and is then copied to 0x240B8 which is the
        // index the 29-entry jumpg dispatches on. PROVEN, swapper-k01-handlers.md sec 2.1:
        //
        //     1000101171  w1 := $1000440260      ; w1 := [0x240B0]  (sub-fn-1 result)
        //     1000101177  w1 =: $1000440270      ; [0x240B8] := w1  (dispatch index)
        //
        // Octal->hex check: 0o440260 = 4*32768 + 4*4096 + 128 + 48 = 147632 = 0x240B0, and
        // 0o440270 = 147640 = 0x240B8. PSEG/DSEG virtual base is 0x08000000, hence the constants.
        //
        // WHY BOTH: 0x240B0 is what SINTRAN writes; 0x240B8 is what the swapper actually
        // dispatches on. If they ever disagree, the copy at 1000101177 did not happen when we
        // assumed - and that difference is invisible if only one is logged.
        //
        // VALID RANGE is 0 <= fn <= 0o34 (28). Anything larger is not a function code at all.
        // Values already seen there are swapper-internal ERROR codes arriving via ifkret:
        //   0x437 = 0o2067 = worker "segment id out of range" [V swapper-k01-handlers.md sec 4]
        //   0x217 = 0o1027 = adjacent to idx-10's documented 0o1030/0o1031 bad-state codes [OPEN]
        private const uint SwapperFnCellVirtual = 0x080240B0;   // 0o440260, SINTRAN writes here
        private const uint SwapperDispatchCellVirtual = 0x080240B8; // 0o440270, jumpg indexes on this

        /// <summary>
        /// Append the swapper's work-order cells to a log line.
        /// <para>
        /// Uses the INSPECTION translate/read path, never <c>ReadVirtualMemory32</c>: a diagnostic
        /// must not be able to raise a page fault and change the run it is measuring. An operand
        /// that will not translate prints "unmapped" rather than throwing - and "unmapped" is
        /// itself information, because these cells only mean anything while the SWAPPER (process 0)
        /// is the mapped process. Read them while the domain is mapped and you are reading the
        /// DOMAIN's memory at that address, which is a different thing entirely.
        /// </para>
        /// </summary>
        /// <param name="msgByteAddress">The message these cells belong with, or 0 when not known.
        /// X5CPU comes from the MESSAGE, not from <c>regs.CED</c> - CED is the current execution
        /// DOMAIN and X5CPU is the PROCESS number, and conflating them would mislabel every line
        /// the moment the two diverge.</param>
        // ─────────────────────────────────────────────────────────────────────
        // TABLE A - the swapper's per-segment descriptor array.
        //
        // WHY. CPU-STAT faults at its entry, SINTRAN activates the swapper, the swapper dispatches
        // idx 10 (MSWPFAULT - seen as DISP@0x240B8 = 0x0A) and that worker returns 0o2067 and stops.
        // idx 10 does NO paging; the page-in lives in idx 8/9, which are therefore never invoked, so
        // PST entry 11 is never written and the domain never resumes. MEASURED 2026-08-25.
        //
        // CARVED (worker 1000042045, decoded instruction by instruction): 0o2067 at 1000042275
        // requires ALL THREE of
        //   (a) Table-A halfword at +0o14 == 0,
        //   (b) Table-A byte at +5 has bit 0o100 (0x40) SET,
        //   (c) the request record's halfword at +0o14 != 0o31.
        // (a)+(b) together mean "descriptor flagged in use, but its +0o14 word was never filled in"
        // - a half-built entry, which is the shape an unmapped segment would leave.
        //
        // NOT the 0o15/0o16 state field: those literals are OCTAL (13/14 decimal), they are the
        // REJECTED states rather than the expected ones, and that arm emits 0o1030, not 0o2067.
        // Also note 0o2067 has NINE emitters across the PSEG, so the value alone never identifies
        // this worker - DISP@0x240B8 = 0x0A is what attributes it.
        //
        // Base $1000700000 = 0x08038000; stride 0o144 = 100 DECIMAL bytes.
        // Reads go through the inspection path so this can never fault - it runs while a fault is
        // already being handled.
        private const uint TableABase = 0x08038000;
        private const uint TableAStride = 100;   // 0o144

        private void AppendTableAState(System.Text.StringBuilder sb)
        {
            // THE ID-RANGE BOUND. Seven of the nine 0o2067 emitters are the SAME guard: low $7,
            // high [$1000224124]. Octal->hex by the same mapping that gives $1000700000 = 0x08038000:
            //   0o1000224124 = 134217728 + 65536 + 8192 + 2048 + 64 + 16 + 4 = 134293588 = 0x08012854
            // Printing the bound turns "is the segment id in range" from a guess into a comparison.
            if (TryReadInspect(0x08012854, out uint bound))
                sb.Append($" | ID-BOUND[0x08012854]=0x{bound:X8}");
            else
                sb.Append(" | ID-BOUND=unmapped");
            sb.Append(" | TABLE-A id:+0o14/+5/+0o136/+0o142");
            bool any = false;
            // 2026-09-08: the fn-30B message's id is hw 8 of the RIOM record = 0x3B = 59 (both
            // rounds), so a 16-slot scan never showed the slot the worker actually tests. Scan 64.
            for (uint id = 0; id < 64; id++)
            {
                uint rec = TableABase + id * TableAStride;
                if (!TryReadInspect(rec + 12, out uint w12) || !TryReadInspect(rec + 4, out uint w4))
                    continue;
                // Big-endian: the halfword AT +0o14 is the HIGH half of the word at +12; the byte
                // AT +5 is the second byte of the word at +4.
                uint hw14 = (w12 >> 16) & 0xFFFF;
                uint by5 = (w4 >> 16) & 0xFF;
                bool inUse = (by5 & 0x40) != 0;
                if (hw14 == 0 && !inUse) continue;   // empty slot - say nothing about it
                any = true;
                // +0o136 (94) and +0o142 (98) are the ONLY non-range 0o2067 test in the reachable
                // set - site 1000006231 in idx 24. RE-CARVED 2026-09-08 (the earlier "== 0 AND"
                // reading was wrong):
                //   1000006213 h4 := r3.(136); w test r4; if >< go $11   -> +0o136 != 0 : 0o2067
                //   1000006222 h4 := r3.(142); w test r4; if =  go $7    -> +0o142 == 0 : continue
                //   1000006231 w1 := $2067                               -> +0o142 != 0 : 0o2067
                // so the slot must be EMPTY in both halfwords; either one set means "already in
                // use" and the worker refuses it. Both sit inside the 100-byte record.
                TryReadInspect(rec + 92, out uint w92);
                TryReadInspect(rec + 96, out uint w96);
                uint hw136 = (w92 >> 16) & 0xFFFF;   // halfword AT +0o136 = +94: high half of word at 92
                uint hw142 = w96 & 0xFFFF;           // halfword AT +0o142 = +98: low half of word at 96
                sb.Append($" {id}:{hw14:X4}/{by5:X2}/{hw136:X4}/{hw142:X4}");
                if (hw136 != 0 || hw142 != 0) sb.Append("(!SITE-B)");   // the 1000006231 condition: slot not empty
                if (hw14 == 0 && inUse) sb.Append("(!HALF-BUILT)");   // (a) and (b) both hold
            }
            if (!any) sb.Append(" (none readable)");
        }
    }
}
