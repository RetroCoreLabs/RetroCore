//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using static RetroCore.CPU.Microcode.ND500UC.BusSelect;

namespace RetroCore.CPU.Microcode.ND500UC
{
    // What a developer can look at while the microcode runs: trails, counters, watches and the load log.
    // None of this is hardware, and nothing here may change what the CPU does.
    public sealed partial class CpuND500UC
    {
        /// <summary>Capacity of the walker branch ring (see the hook before the
        /// sequencer). Sized to hold several complete walks.</summary>
        private const int WalkTrailSize = 64;

        /// <summary>The walker branch ring; null disables the hook entirely so it
        /// costs one null test per microword when it is not wanted.</summary>
        private readonly string[]? _walkTrail =
            Environment.GetEnvironmentVariable("ND500UC_WALKTRAIL") != null ? new string[WalkTrailSize] : null;

        /// <summary>Unwrapped write cursor for <see cref="WalkTrail"/>.</summary>
        private long _walkTrailNext;

        // ── MACRO-INSTRUCTION TRACE (ND500UC_ITRACE_*) ────────────────────────────────────────
        //
        // WHY THIS EXISTS (2026-09-26, plan item T2.2a). The FUNCTIONAL lane has
        // ND500_ITRACE_WINDOW + ND500_ITRACE_FRAMEWORDS and this lane had nothing equivalent, so
        // lane comparison at instruction level only ever worked in one direction. That gap blocked
        // the NC-A06 chain hunt twice: an address watch CANNOT follow a frame slot, because the
        // slot lives on the stack and its physical address is reused by every frame reaching the
        // same depth (measured: a watch on it caught 19 writes from all over the program and none
        // from the routine under study).
        //
        // WHERE IT SAMPLES, AND WHY THAT EXACT POINT. At `jmpmapFamily && w.Prf == PrfEop` - the
        // condition this file ALREADY uses, a few lines below, to mean "instruction boundary"
        // ("the completed instruction has advanced P"). So the registers on a row are the state
        // AFTER the instruction that just completed. That matches the functional lane's rows,
        // which is the point: its row #11 shows P=0x080251BA with W1=0x000000F0 and row #12 shows
        // P=0x080251BD with W1=0x10003A10, the value the 0x251BA load produced. Sampling one
        // boundary either side would shift every row by one instruction and make a lane diff
        // meaningless while still looking plausible.
        //
        // ── TWO LIMITATIONS, BOTH MEASURED 2026-09-27. READ THESE BEFORE TRUSTING A ROW. ──
        //
        // (1) **P IS THE HARDWARE P, NOT ALWAYS THE NEXT INSTRUCTION'S ADDRESS.** On this machine P
        // is not moved by operand consumption - only `AD,PC` moves it - so at a boundary P can
        // TRAIL the next instruction's start by the operand bytes not yet consumed. Measured
        // against a verified disassembly:
        //     instruction at 0x08000616 (3 bytes)  -> row P=0x08000619   exact
        //     instruction at 0x08000619 (3 bytes)  -> row P=0x0800061B   trails by 1
        //     instruction at 0x08000624 (6 bytes)  -> row P=0x08000627   trails by 3
        // The lag equals the un-consumed operand size. Rows are still ordered and their register
        // values are still right; but do NOT read a row's P as an instruction address, and do not
        // conclude a boundary exists where a row says one does. Where instructions are short and
        // carry no trailing operand (the 0x080251BA/BD pair) P comes out exact.
        //
        // (2) **A P WINDOW CANNOT TELL PROCESSES APART.** Logical addresses repeat across
        // processes: NC's code and the SWAPPER's both live at 0x0800xxxx in their own segments, so
        // a window there catches both. Measured: a window on 0x08000610-0x08000640 returned 5082
        // rows and EVERY ONE had B in segment 1 (0x08024774, 0x080243D0, 0x080243F0) - the other
        // process - while NC's own frame (B=0x144) never appeared. A window that looks like it is
        // watching one routine can be watching a different program entirely. **Use B, or L, to
        // tell them apart**, which is why L is on every row: at a routine's entry L is the return
        // address, so it names the actual CALLER instead of leaving it to a static guess.

        /// <summary>Ring capacity for the macro-instruction trace.</summary>
        private const int ITraceSize = 4096;

        /// <summary>
        /// The macro-instruction trace ring; null disables the hook, so it costs one null test per
        /// microword when unarmed.
        /// </summary>
        private readonly string[]? _iTrace =
            Environment.GetEnvironmentVariable("ND500UC_ITRACE_WINDOW") != null ? new string[ITraceSize] : null;

        /// <summary>Unwrapped write cursor for <see cref="ITrace"/>.</summary>
        private long _iTraceNext;

        /// <summary>Low bound of the P window, inclusive.</summary>
        private readonly uint _iTraceLow = ParseITraceBound(0);

        /// <summary>High bound of the P window, inclusive.</summary>
        private readonly uint _iTraceHigh = ParseITraceBound(1);

        /// <summary>
        /// Byte offsets from B whose words are captured on each row, or null for none.
        /// </summary>
        private readonly uint[]? _iTraceFrameWords = ParseITraceFrameWords();

        /// <summary>
        /// Parses one end of <c>ND500UC_ITRACE_WINDOW</c>, given as <c>lo-hi</c> in hex.
        /// </summary>
        /// <param name="which">
        /// 0 for the low bound, 1 for the high bound.
        /// </param>
        /// <returns>
        /// The bound, or 0 for the low end and <c>uint.MaxValue</c> for the high end when the value
        /// is missing or unparsable - an unusable window traces everything rather than nothing,
        /// because a silently empty trace reads as "the code never ran".
        /// </returns>
        private static uint ParseITraceBound(int which)
        {
            string? raw = Environment.GetEnvironmentVariable("ND500UC_ITRACE_WINDOW");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                int dash = raw.IndexOf('-');
                if (dash > 0)
                {
                    string part = (which == 0 ? raw.Substring(0, dash) : raw.Substring(dash + 1)).Trim();
                    if (part.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    {
                        part = part.Substring(2);
                    }
                    if (uint.TryParse(part, System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out uint v))
                    {
                        return v;
                    }
                }
            }
            return which == 0 ? 0u : uint.MaxValue;
        }

        /// <summary>
        /// Parses <c>ND500UC_ITRACE_FRAMEWORDS</c>, a comma-separated list of hex byte offsets from
        /// B, matching the functional lane's knob of the same name.
        /// </summary>
        /// <returns>
        /// The offsets, or null when none are given.
        /// </returns>
        private static uint[]? ParseITraceFrameWords()
        {
            string? raw = Environment.GetEnvironmentVariable("ND500UC_ITRACE_FRAMEWORDS");
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }
            string[] parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var list = new System.Collections.Generic.List<uint>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    p = p.Substring(2);
                }
                if (uint.TryParse(p, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out uint v))
                {
                    list.Add(v);
                }
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        /// <summary>
        /// Trigger PC for <c>ND500UC_ITRACE_ARM</c>, or 0 when recording starts immediately.
        /// </summary>
        private readonly uint _iTraceArmPc = ParseArmSpec(0);

        /// <summary>
        /// Hit count at which the trigger arms recording.
        /// </summary>
        private readonly long _iTraceArmCount = ParseArmSpec(1);

        /// <summary>Times the trigger PC has been seen so far.</summary>
        private long _iTraceArmSeen;

        /// <summary>
        /// True when the ring should hold the EARLIEST rows and stop, rather than the latest.
        /// </summary>
        private readonly bool _iTraceKeepFirst =
            Environment.GetEnvironmentVariable("ND500UC_ITRACE_KEEPFIRST") == "1";

        /// <summary>True once the trigger has fired (or when there is no trigger).</summary>
        private bool _iTraceArmed;

        /// <summary>
        /// Parses <c>ND500UC_ITRACE_ARM</c>, given as <c>hexPc:decimalCount</c>.
        /// </summary>
        /// <param name="which">
        /// 0 for the PC, 1 for the count.
        /// </param>
        /// <returns>
        /// The PC (0 when unset) or the count (0 when unset).
        /// </returns>
        /// <remarks>
        /// WHY THIS EXISTS (2026-09-27). The NC-A06 divergence is at the 58th allocation of 848: the
        /// two lanes agree exactly up to there and fork immediately after. A last-N ring cannot hold
        /// it, because millions of instructions follow; a keep-first ring cannot either, because it
        /// fills with startup long before. Arming on the 57th hit of the allocator's entry puts the
        /// ring exactly where the decision is. An UNPARSABLE value records from the start rather than
        /// never, so a typo cannot masquerade as "the trigger never fired".
        /// </remarks>
        private static uint ParseArmSpec(int which)
        {
            string? raw = Environment.GetEnvironmentVariable("ND500UC_ITRACE_ARM");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                int colon = raw.IndexOf(':');
                if (colon > 0)
                {
                    string pcPart = raw.Substring(0, colon).Trim();
                    if (pcPart.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    {
                        pcPart = pcPart.Substring(2);
                    }
                    if (uint.TryParse(pcPart, System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out uint pc)
                        && uint.TryParse(raw.Substring(colon + 1).Trim(), out uint n))
                    {
                        return which == 0 ? pc : n;
                    }
                }
            }
            return 0;
        }

        /// <summary>
        /// Records one row of the macro-instruction trace, if P is inside the window.
        /// </summary>
        /// <remarks>
        /// Field names and order deliberately mirror the functional lane's rows (P, B, R, W1..W4,
        /// then the frame words) so the two can be diffed line for line rather than by eye. A frame
        /// word that cannot be translated prints dashes, never a zero, because zero is a real value
        /// in the structures this was built to inspect.
        /// </remarks>
        private void RecordITrace()
        {
            uint p = Regs.P;

            // ── THE ARM TRIGGER (ND500UC_ITRACE_ARM=hexPc:count). Counted BEFORE the window test, so
            // the trigger PC does not have to be inside the window being recorded - the point is to
            // arm on one address and then watch a DIFFERENT range.
            if (_iTraceArmPc != 0 && !_iTraceArmed)
            {
                if (p == _iTraceArmPc)
                {
                    _iTraceArmSeen++;
                    if (_iTraceArmSeen >= _iTraceArmCount)
                    {
                        _iTraceArmed = true;
                    }
                }
                if (!_iTraceArmed)
                {
                    return;
                }
            }

            // KEEP-FIRST (ND500UC_ITRACE_KEEPFIRST=1): stop once the ring is full, so it holds the
            // EARLIEST rows after arming instead of the latest. With ND500UC_ITRACE_ARM this is the
            // combination that reaches a divergence: armed at the last agreeing event, the interesting
            // instructions are the NEXT few hundred, and a last-N ring throws exactly those away -
            // measured, 23935 rows recorded and the first 19839 discarded.
            if (_iTraceKeepFirst && _iTraceNext >= ITraceSize)
            {
                return;
            }

            if (p < _iTraceLow || p > _iTraceHigh)
            {
                return;
            }

            var sb = new System.Text.StringBuilder(160);
            sb.Append("P=0x").Append(p.ToString("X8"))
              .Append(" L=0x").Append(Regs.L.ToString("X8"))
              .Append(" B=0x").Append(Regs.B.ToString("X8"))
              .Append(" R=0x").Append(Regs.R.ToString("X8"));
            for (int i = 0; i < 4; i++)
            {
                sb.Append(" W").Append(i + 1).Append("=0x").Append(Regs.X[i].ToString("X8"));
            }

            // D1 and D2 as {high,low} pairs. ADDED 2026-09-27 because a two-word DESCRIPTOR travels
            // in a double register here - NC-A06 stores its chain head with `d1 =: b.0x48`, so the
            // value that eventually faults passes through D1 and was invisible on a W-only row.
            // Printed as AM#n/AL#n (high/low) rather than as a float, since the program is moving
            // eight bytes of pointer-and-length, not arithmetic.
            sb.Append(" D1=").Append(Regs.Am[0].ToString("X8")).Append(':').Append(Regs.Al[0].ToString("X8"));
            sb.Append(" D2=").Append(Regs.Am[1].ToString("X8")).Append(':').Append(Regs.Al[1].ToString("X8"));

            if (_iTraceFrameWords != null && Memory != null)
            {
                for (int i = 0; i < _iTraceFrameWords.Length; i++)
                {
                    uint la = Regs.B + _iTraceFrameWords[i];
                    sb.Append(" b.0x").Append(_iTraceFrameWords[i].ToString("X")).Append('=');
                    MmsResult mr = Regs.Dmm.TranslateForInspection(la, false, out uint phys);
                    if (mr != MmsResult.Hit && mr != MmsResult.Bypass)
                    {
                        sb.Append("----").Append(mr.ToString());
                        continue;
                    }
                    try
                    {
                        sb.Append("0x").Append(Memory.Read(phys, 4).ToString("X8"));
                    }
                    catch (Exception)
                    {
                        sb.Append("--------");
                    }
                }
            }

            _iTrace![(int)(_iTraceNext % ITraceSize)] = sb.ToString();
            _iTraceNext++;
        }

        /// <summary>
        /// The macro-instruction trace, oldest first. Empty unless
        /// <c>ND500UC_ITRACE_WINDOW</c> is set.
        /// </summary>
        /// <remarks>
        /// The total recorded count is <see cref="ITraceCount"/>; when it exceeds the ring size the
        /// earliest rows are gone, and the caller is expected to say so rather than presenting a
        /// wrapped ring as a complete trace.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<string> ITrace
        {
            get
            {
                var list = new System.Collections.Generic.List<string>(ITraceSize);
                if (_iTrace == null)
                {
                    return list;
                }
                long start = _iTraceNext > ITraceSize ? _iTraceNext - ITraceSize : 0;
                for (long n = start; n < _iTraceNext; n++)
                {
                    string? row = _iTrace[(int)(n % ITraceSize)];
                    if (row != null)
                    {
                        list.Add(row);
                    }
                }
                return list;
            }
        }

        /// <summary>
        /// Total rows recorded, which keeps counting past the ring size.
        /// </summary>
        public long ITraceCount => _iTraceNext;

        /// <summary>
        /// The walker's branch decisions, oldest first: for each decision word,
        /// both ALU operands, the resolved condition, both candidate successors
        /// and the selected one. Empty unless ND500UC_WALKTRAIL is set.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<string> WalkTrail
        {
            get
            {
                var list = new System.Collections.Generic.List<string>(WalkTrailSize);
                if (_walkTrail == null)
                {
                    return list;
                }
                long count = _walkTrailNext < WalkTrailSize ? _walkTrailNext : WalkTrailSize;
                for (long i = _walkTrailNext - count; i < _walkTrailNext; i++)
                {
                    string? s = _walkTrail[(int)(i % WalkTrailSize)];
                    if (s != null)
                    {
                        list.Add(s);
                    }
                }
                return list;
            }
        }

        // ── The CS RING: the last 512 microword addresses executed
        // (diagnostic, 2026-08-19). The fault trail says WHERE a fault
        // happened; when two faults sit at the same microword for the same
        // macro instruction, only the path BETWEEN them says which one issued
        // the second - the trap force, the walker, a restart, or the word
        // itself re-running. Same tool the OracleRunner has had all along,
        // which is how a mis-dispatch is normally spotted in one glance.
        private readonly ushort[] _csRing = new ushort[512];
        private readonly uint[] _csRingP = new uint[512];
        private int _csRingCount;

        /// <summary>The last executed microword addresses, oldest first (at
        /// most 512). Diagnostic only - nothing in the engine reads it.</summary>
        public ushort[] CsRing()
        {
            int n = _csRingCount < _csRing.Length ? _csRingCount : _csRing.Length;
            ushort[] outp = new ushort[n];
            int start = _csRingCount - n;
            for (int i = 0; i < n; i++)
            {
                outp[i] = _csRing[(start + i) % _csRing.Length];
            }
            return outp;
        }

        // ══ THE AM#37 CALL-TRANSFER INTERLOCK INSTRUMENT (2026-08-24) ══════════
        //
        // WHAT AM#37 IS. Carved by scanning ALL 8192 RAW words of
        // CONT-STORE-10611 for DSEL (bits 115-106) == 0637B = D,AM#37; the
        // immediates come from the raw CS0/SARG part too, so none of this rests
        // on the rendered .md listing. EXACTLY EIGHT words write it:
        //
        //   002346B  ALU,FZRO  D,AM#37                       AM#37 :=  0
        //            the CALL transfer word, one after 002345B `A,P D,L
        //            SET COND,ENTER PRF,START`. The only word that writes an
        //            UNCONDITIONAL zero (002414B below can produce one, but only
        //            if the value it copies happens to be zero).
        //   002414B  ALU,BDIR AD,PC B,AL#37 D,AM#37
        //            JMPMAP PRF,EOP                          AM#37 := AL#37
        //            the 002412B-002414B return: PC and the interlock are both
        //            RESTORED from AL#37, so its value is data, not a constant.
        //   002450B  ALU,FONE  D,AM#37  JMPMAP PRF,EOP       AM#37 := -1
        //   002453B  SARG=177777 D,AM#37                     AM#37 := -1
        //            the ENTER/ENTS completion words - the call transfer is over.
        //   010542B  SARG=177777 D,AM#37                     AM#37 := -1
        //   011370B  SARG=177777 D,AM#37 SET COND,TRAP
        //            JSR 011340 PRF,CLEAR                    AM#37 := -1
        //            the page-fault walk tail's NO-CALL-IN-FLIGHT arm (reached
        //            from 010200B/010202B/010301B/012336B/012340B).
        //   011734B  SARG=177777 D,AM#37                     AM#37 := -1
        //   011624B  SARG=000001 D,AM#37 MEM,RD4             AM#37 := +1
        //            the THA trap-vector handler read (011622B-011626B) - the
        //            "a trap handler is now being entered" mark that 011617B
        //            (`A-1 A,AM#37 COND,MZRO`) reads as the double-trap test.
        //
        // Readers agree on the tri-state 0 / +1 / -1: 002356B and 002474B and
        // 012416B/012425B test ==0, 011617B/012357B/000330B test ==1, 012312B
        // tests the SIGN. The walk tail spells the meaning out:
        //   012335B  A,AM#37 ... (latch AM#37 == 0)
        //   012336B  C,SEQ T,NEXT F,JMP 011370B
        //            AM#37 == 0 -> 012337B `A,AM#36 D,DP` = resume the CALL at
        //                          its saved anchor
        //            AM#37 != 0 -> 011370B, P kept as it stands
        // So AM#37 == 0 means EXACTLY "a CALL transfer is in flight and AM#36
        // holds its restart anchor". Nothing else ever writes the zero.
        //
        // WHY THE GATE EXISTS. The instruction-MMU capability walk ends at
        // 012251B-012253B: `AM#34 := capability halfword`, and if bit 15
        // (indirect - a monitor call / another domain) is set it jumps to
        // 002354B. There 002356B `A,AM#37 SET COND,MZRO` + 002357B
        // `C,SEQ T,NEXT F,JMP 002353B` demand AM#37 == 0, i.e. the indirect
        // capability is only legal as the target of a CALL; anything else falls
        // into 002353B `S2 |= BM#3` = instruction sequence error. The ISE traps,
        // the THA-VEC lookup runs, and a zero handler prints TRAP HANDLER
        // MISSING. So the ISE arm is the microcode CORRECTLY refusing an entry
        // into segment 31 that did not come through a CALL - it is a detector,
        // not a defect, and zeroing AM#37 to make it pass would only hide
        // whatever put P into segment 31 outside a CALL.
        //
        // MEASURED over a whole cpu-stat boot: 88 gate visits whose last AM#37
        // writer was 002346B PASSED; the 2 whose last writer was 011370B /
        // 011624B took the ISE arm, and that is the whole TRAP HANDLER MISSING
        // failure. What is NOT yet pinned is which upstream path put P into
        // segment 31 on those 2 - the candidates are the MM-failure rollback
        // below (which can still fall back on a cross-process
        // Prefetch.InstructionStart) and 011626B's PRF,START at the trap
        // handler. This instrument records, at every gate visit, the microword
        // that last wrote AM#37 plus P and the tick, so ONE boot names it
        // instead of another round of inference.

        /// <summary>Control-store address of 002356B - the monitor-call
        /// capability gate (<c>A,AM#37 SET COND,MZRO</c>).</summary>
        public const int MonCapGateCs = 0x4EE;

        /// <summary>Control-store address of 002353B - the instruction-sequence
        /// error arm (<c>S2 |= BM#3</c>) the gate falls into.</summary>
        public const int IseArmCs = 0x4EB;

        /// <summary>DSEL code for <c>D,AM#37</c> (0637B) - the interlock register.</summary>
        internal const int DselAm37 = DselAmBase + 31;

        /// <summary>
        /// Sentinel for <see cref="Am37LastWriterCs"/> meaning the ENGINE wrote AM#37, not a
        /// microword.
        /// </summary>
        /// <remarks>
        /// The D6 P-resume workaround writes <c>Regs.Am[31]</c> directly at a frame-push boundary,
        /// outside any microword. Until 2026-09-28 it bypassed this instrument completely, so
        /// <see cref="Am37LastWriterCs"/> went on naming the last MICROWORD and the gate diagnostic
        /// attributed the value to a microword when this C# line had actually written it - the
        /// instrument built to identify the last writer was being lied to by the one writer it could
        /// not see. Negative so it can never collide with a control-store address, and distinct from
        /// the -1 that means "nothing has written it".
        /// </remarks>
        public const int Am37EngineWriterCs = -2;

        /// <summary>Control-store address of the microword that most recently
        /// wrote AM#37, <see cref="Am37EngineWriterCs"/> when the engine wrote it
        /// outside any microword, or -1 when none has. This is the single fact the
        /// two failing gate visits needed and did not have.</summary>
        public int Am37LastWriterCs = -1;

        /// <summary>The value that writer put into AM#37.</summary>
        public uint Am37LastWriterValue;

        /// <summary>The tick at which AM#37 was last written.</summary>
        public long Am37LastWriterTick;

        /// <summary>P at the moment AM#37 was last written.</summary>
        public uint Am37LastWriterP;

        /// <summary>One recorded visit to 002356B / 002353B.</summary>
        public struct Am37GateVisit
        {
            /// <summary>The visited control-store address (002356B or 002353B).</summary>
            public ushort Cs;

            /// <summary>The microword that last wrote AM#37 before this visit, or -1.</summary>
            public int WriterCs;

            /// <summary>AM#37 as the gate sees it.</summary>
            public uint Am37;

            /// <summary>AM#34 - the capability halfword 012251B fetched.</summary>
            public uint Cap;

            /// <summary>P at the visit.</summary>
            public uint P;

            /// <summary>The engine tick.</summary>
            public long Tick;
        }

        // A RING, not a first-N cap: a boot reaches the gate ~90 times and the
        // interesting ones are the LAST few, exactly the lesson the 2026-08-23
        // handoff records ("a first-N cap is not a ring").
        private readonly Am37GateVisit[] _am37Gates = new Am37GateVisit[64];
        private int _am37GateCount;

        /// <summary>
        /// How many times the engine's D6 P-resume workaround has written AM#37 outside a microword.
        /// </summary>
        /// <remarks>
        /// Zero means the island never fired in this run, which is worth knowing before anyone
        /// reasons about what AM#37 held. See the write site for why it is not simply deleted.
        /// </remarks>
        public int Am37EngineWriteCount => _am37EngineWrites;

        private int _am37EngineWrites;

        /// <summary>
        /// How many times <c>D,SETLIM</c> executed while limit checking is not modelled.
        /// </summary>
        /// <remarks>
        /// Non-zero means the microcode asked for LL/HL limit conditions to be set and the engine
        /// did nothing, so a bounds check downstream branched on whatever the conditions already
        /// held. Zero means the mechanism is never reached on the paths exercised, which is what
        /// makes turning this into a loud refusal safe. Plan item 1.3.
        /// </remarks>
        public int SetLimWriteCount => _setLimWrites;

        /// <summary>
        /// How many times the SP (saved-P) latch fired at the context-load <c>AD,PC</c> word.
        /// </summary>
        /// <remarks>
        /// Plan item 1.2. The latch is keyed on a control-store ADDRESS, so zero firings in a run
        /// that performed a context switch means the address match has stopped matching - the
        /// silent half of the failure. See also <see cref="CtxLoadWordWasPatched"/>.
        /// </remarks>
        public int SpLatchLoadCount => _spLatchLoads;

        /// <summary>
        /// Whether the word at the context-load <c>AD,PC</c> address differs from the image loaded
        /// at construction.
        /// </summary>
        /// <remarks>
        /// True means a control-store patch has changed the word the SP latch is keyed on, so the
        /// address match is a claim about a word nobody reasoned about. Evaluated the first time the
        /// latch fires; false before that and when no patch has happened.
        /// </remarks>
        public bool CtxLoadWordWasPatched => _ctxLoadWordPatched;

        internal int _spLatchLoads;

        internal readonly ulong _ctxLoadWordHiAtLoad;

        internal readonly ulong _ctxLoadWordMidAtLoad;

        internal readonly ushort _ctxLoadWordArgAtLoad;

        internal bool _ctxLoadWordChecked;

        internal bool _ctxLoadWordPatched;

        /// <summary>Control-store address of the first <c>D,SETLIM</c>, or -1.</summary>
        public int SetLimFirstCs => _setLimFirstCs;

        internal int _setLimWrites;

        internal int _setLimFirstCs = -1;

        /// <summary>
        /// How many times <c>UNLOCK</c> executed while the 3022 interface lock is not modelled.
        /// </summary>
        /// <remarks>
        /// Plan item 3D.2. Non-zero means the microcode asked to drop 5ILOCK and nothing happened,
        /// which is why the production card clears the lock on TAG 5 instead and why the two 3022
        /// models disagree. Two microwords carry it, <c>007775</c> and <c>011404</c>.
        /// </remarks>
        public int UnlockWriteCount => _unlockWrites;

        /// <summary>Control-store address of the first <c>UNLOCK</c>, or -1.</summary>
        public int UnlockFirstCs => _unlockFirstCs;

        internal int _unlockWrites;

        internal int _unlockFirstCs = -1;

        /// <summary>Number of times 002356B / 002353B have been reached.</summary>
        public int Am37GateVisitCount => _am37GateCount;

        /// <summary>Gate visits recorded so far, oldest first (at most 64).</summary>
        public Am37GateVisit[] Am37Gates()
        {
            int n = _am37GateCount < _am37Gates.Length ? _am37GateCount : _am37Gates.Length;
            Am37GateVisit[] outp = new Am37GateVisit[n];
            int start = _am37GateCount - n;
            for (int i = 0; i < n; i++)
            {
                outp[i] = _am37Gates[(start + i) % _am37Gates.Length];
            }
            return outp;
        }

        /// <summary>
        /// Names an AM#37 writer for a report.
        /// </summary>
        /// <remarks>
        /// An engine write must never render as an octal control-store address, because that is
        /// exactly the confusion this instrument exists to prevent.
        /// </remarks>
        /// <param name="writerCs">
        /// A control-store address, <see cref="Am37EngineWriterCs"/>, or -1 for none.
        /// </param>
        /// <returns>
        /// A human-readable description of the writer.
        /// </returns>
        private static string DescribeAm37Writer(int writerCs)
        {
            if (writerCs == Am37EngineWriterCs)
            {
                return "THE ENGINE (C# frame-push workaround, NOT a microword - plan item 1.1)";
            }
            if (writerCs < 0)
            {
                return "none";
            }
            return "CS " + Convert.ToString(writerCs, 8) + "B";
        }

        /// <summary>The most recent gate visit formatted for a report, or a
        /// "never reached" line. Built only when something asks.</summary>
        public string Am37GateReport()
        {
            if (_am37GateCount == 0)
            {
                return "AM#37 gate (002356B/002353B): never reached";
            }
            Am37GateVisit v = _am37Gates[(_am37GateCount - 1) % _am37Gates.Length];
            return $"AM#37 gate at CS {Convert.ToString(v.Cs, 8)}B: AM#37=0x{v.Am37:X8} "
                + $"written by {DescribeAm37Writer(v.WriterCs)} "
                + $"cap(AM#34)=0x{v.Cap:X8} P=0x{v.P:X8} t={v.Tick} "
                + $"({(v.Am37 == 0 ? "PASS arm" : "ISE arm")}), {_am37GateCount} visits total";
        }

        // ── FABRICATED A-BUS SOURCES: per-source attribution (plan item 0.2, 2026-09-28) ──
        // These A,XD,* sources do not read a modelled register. Some answer a constant 0
        // (INDXC#0-3, IZPA/DZPA, the AD,* routes), one is a latch that is read but never
        // written (PSTAT), and one is SYNTHESISED with a value the manuals do not document
        // (MISTAT bit 15, whose own comment says "EXPERIMENT, NOT A PINNED FACT").
        //
        // Regs.ExternalSourceReads already counted some of them, but it is ONE number shared
        // across real and fabricated sources, so it cannot answer "did anything consult a
        // value we invented, and where". PSTAT was not counted at all, and neither were the
        // AD,* routes whose comment asserts "no word on the carved paths consumes their ALU
        // result" - an assumption that deserves an instrument rather than a sentence.
        //
        // Counting is not gating. A consultation is not automatically wrong; it is the thing
        // you must be able to SEE before deciding.
        internal const int FabPstat = 0;
        internal const int FabIndxc0 = 1;
        private const int FabIndxc1 = 2;
        private const int FabIndxc2 = 3;
        private const int FabIndxc3 = 4;
        internal const int FabIzpa = 5;
        internal const int FabDzpa = 6;
        internal const int FabMistat = 7;
        internal const int FabAdNpc = 8;
        internal const int FabAdPc = 9;
        internal const int FabAdIlc = 10;
        private const int FabCount = 11;

        /// <summary>Names of the fabricated A-bus sources, indexed by the <c>Fab*</c> constants.</summary>
        private static readonly string[] FabNames =
        {
            "PSTAT", "INDXC#0", "INDXC#1", "INDXC#2", "INDXC#3",
            "IZPA", "DZPA", "MISTAT", "AD,NPC", "AD,PC", "AD,ILC",
        };

        private readonly int[] _fabReadCount = new int[FabCount];
        private readonly ushort[] _fabFirstCs = new ushort[FabCount];
        private readonly ushort[] _fabLastCs = new ushort[FabCount];

        /// <summary>
        /// Records that a microword consulted a fabricated A-bus source.
        /// </summary>
        /// <param name="which">
        /// One of the <c>Fab*</c> constants naming the source.
        /// </param>
        /// <param name="csAddress">
        /// The control-store address of the consulting microword.
        /// </param>
        internal void NoteFabricatedRead(int which, int csAddress)
        {
            if (_fabReadCount[which] == 0)
            {
                _fabFirstCs[which] = (ushort)csAddress;
            }
            _fabReadCount[which]++;
            _fabLastCs[which] = (ushort)csAddress;
        }

        /// <summary>
        /// One line per fabricated A-bus source that was actually consulted in this run.
        /// </summary>
        /// <remarks>
        /// Empty means nothing read an invented value, which is the answer worth having. Each
        /// line gives the count and the first and last consulting control-store address, so a
        /// single stray consultation can be told apart from a hot path.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<string> FabricatedReadReport
        {
            get
            {
                var lines = new System.Collections.Generic.List<string>();
                for (int i = 0; i < FabCount; i++)
                {
                    if (_fabReadCount[i] == 0)
                    {
                        continue;
                    }
                    lines.Add(
                        $"{FabNames[i]} count={_fabReadCount[i]} "
                        + $"firstCS={Convert.ToString(_fabFirstCs[i], 8)}B "
                        + $"lastCS={Convert.ToString(_fabLastCs[i], 8)}B");
                }
                return lines;
            }
        }

        /// <summary>The last <paramref name="count"/> executed microword
        /// addresses as an octal string, oldest first - the path INTO a
        /// fault.</summary>
        internal string CsTail(int count)
        {
            ushort[] ring = CsRing();
            int from = ring.Length > count ? ring.Length - count : 0;
            var sb = new System.Text.StringBuilder();
            for (int i = from; i < ring.Length; i++)
            {
                if (sb.Length != 0)
                {
                    sb.Append(' ');
                }
                sb.Append(Convert.ToString(ring[i], 8));
            }
            return sb.ToString();
        }

        /// <summary>The last executed microwords paired with the P register as
        /// it stood at each - diagnostic only. Answers "which word moved P".</summary>
        public string CsPTail(int count)
        {
            int n = _csRingCount < _csRing.Length ? _csRingCount : _csRing.Length;
            int start = _csRingCount - n;
            int from = n > count ? n - count : 0;
            var sb = new System.Text.StringBuilder();
            for (int i = from; i < n; i++)
            {
                int slot = (start + i) % _csRing.Length;
                sb.Append(Convert.ToString(_csRing[slot], 8)).Append('/')
                  .Append(_csRingP[slot].ToString("X8")).Append(' ');
            }
            return sb.ToString();
        }

        private readonly System.Collections.Generic.List<string> _faultTrail = new System.Collections.Generic.List<string>();

        /// <summary>The recorded MM faults (see RaiseMmFault) - diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> FaultTrail => _faultTrail;

        internal readonly System.Collections.Generic.List<string> _trapTrail = new System.Collections.Generic.List<string>();

        internal readonly System.Collections.Generic.List<string> _pTrail = new System.Collections.Generic.List<string>();

        private uint _lastSampledP;
        private readonly System.Collections.Generic.List<string> _pChanges = new System.Collections.Generic.List<string>();

        /// <summary>Every change of the P register with the microword in flight
        /// when it was observed - diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> PChanges => _pChanges;

        private readonly System.Collections.Generic.List<string> _ctxPTrail = new System.Collections.Generic.List<string>();

        /// <summary>Every context save/load of the P slot (010330B/010363B save,
        /// 010337B/010423B load) and every visit to the two restart selectors
        /// that feed it (011074B `A,SP`, 011076B the AM#37 chooser) -
        /// diagnostic only. Answers "which save wrote the P that a later START
        /// handed back", which the fault path alone cannot say.</summary>
        public System.Collections.Generic.IReadOnlyList<string> CtxPTrail => _ctxPTrail;

        // ── CAPABILITY-ADDRESS TRAIL (diagnostic only, 2026-08-21) ────────────────────
        // Answers the ONE equality the cpu-stat PROTECT VIOLATION now hangs on.
        //
        // SINTRAN's ND-500 System Monitor writes a segment capability with SETCA
        // (030 S3SM5, 0o63273) and reads it back with GETCA (0o63353). Both compute the
        // same address:            target = B[54] * 256 + 2 * segment
        // and post it as a MICFU 30B/31B block copy, target in message words 0o7/0o10.
        //
        // The microcode's 31B body does NOT write that address raw. 011455B derives a walk
        // root from it (`EXFUNC=12 EX,SHL` literal 177770 = -8, so AM#32 := AM#23 >> 8) and
        // 011461B calls 012026B, the SAME two-level walk the capability lookup uses, then
        // 011464B forms the final target as walk-result + (address AND 0o377). So:
        //
        //   MICFU 31B WRITE resolves to   walk(B[54]) + 2*segment
        //   capability READ resolves to   walk(DOMR)  + 2*segment      (012101B, 012106B)
        //
        // The offsets are identical by construction, so the two touch the same cell IF AND
        // ONLY IF B[54] == DOMR. DOMR is measured as 0. B[54] is NOT measured - there is no
        // `STA ,B 54` anywhere in the 48-page segment, so its writer is behind an index
        // alias and hunting it statically is open-ended.
        //
        // This trail sidesteps that entirely: AM#23 >> 8 IS B[54], read straight out of the
        // message by the microcode. Watching it here needs no ND-100 disassembly at all.
        //
        // WHY ON THIS SIDE. The first attempt watched the ND-100 at 063334B and was VOID:
        // DiagPcWatch matches the 16-bit PC only, and 030 S3SM5 is a SWAPPABLE segment
        // running in the shadow ND-100 program's context while resident SINTRAN code on
        // levels 1 and 14 occupies the same 16-bit addresses. Microword addresses cannot
        // alias, so this trail has no such failure mode.
        //
        // The four words, and what is in the registers BEFORE each one runs:
        //   011454B (0x132C) `AM#23 := AM#20`      AM#20 = the 32-bit target from the message
        //   011456B (0x132E) `AM#22 := AM#20`      AM#32 = target >> 8  = B[54]
        //   011465B (0x1335) `DP := AM#31 - 1`     AM#31 = the resolved WRITE address,
        //                                          AM#35 = the walk result it was built from
        //
        // 012106B (0x1446, the READ side) WAS watched here and has been REMOVED. Two
        // reasons, both measured 2026-08-21:
        //   1. IT ALREADY ANSWERED. Across a whole boot it reported exactly ONE distinct
        //      walk result, `AM#35 = 0x0006F000`, with `DDOMR = 0x00`. The capability READ
        //      address is therefore `0x6F000 + 2*segment`. Nothing is gained by logging it
        //      again. (Note this corrects the older shorthand that the walk "reads at
        //      ND-500 physical 0" - physical 0 is the walk's INPUT; 0x6F000 is its RESULT.)
        //   2. IT IS FAR TOO HOT. 012106B fired 400 times and consumed the entire cap
        //      before the 31B words ran even once, and with the eager file write below that
        //      meant 400 open/close cycles inside the CPU loop. That run - and the one
        //      before it - ended in "ND-500(0) timeout" instead of the reference PROTECT
        //      VIOLATION. THE INSTRUMENTATION IS THE PRIME SUSPECT for that divergence.
        //
        // So only the three 31B words are watched, and a boot hits them a couple of times.
        // Written EAGERLY to a file when ND500UC_CAPTRAIL_FILE is set, because the boot
        // fixture routes every diagnostic through TestContext.Out, which NUnit buffers until
        // the test completes - a host crash during the 4-minute boot destroyed a whole
        // run's evidence once already. At two hits per boot the open/close cost is nothing;
        // at 400 it was fatal. If this list is ever widened to a hot word again, buffer the
        // writes instead of appending per hit.
        private static readonly string? _capTrailFile =
            Environment.GetEnvironmentVariable("ND500UC_CAPTRAIL_FILE");

        private readonly System.Collections.Generic.List<string> _capTrail = new System.Collections.Generic.List<string>();

        /// <summary>Every visit to the MICFU 31B address-forming words and to the
        /// capability read at 012106B - the pair that decides whether SINTRAN's
        /// capability write and the ND-500's capability read address the same
        /// cell. Diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> CapTrail => _capTrail;

        private readonly System.Collections.Generic.List<string> _callRestartTrail = new System.Collections.Generic.List<string>();

        /// <summary>Every visit to the TSB walk's CALL-restart decision
        /// (012334B-012337B, 011370B) and to the CALL's own AM#37 := 0 word
        /// (002346B), with the registers that decide which arm is taken -
        /// diagnostic only. Answers "did the mid-instruction anchor restore
        /// ever happen, or did AM#37 arrive non-zero", which the 24-word fault
        /// path cannot distinguish because it only shows the LAST walk.</summary>
        public System.Collections.Generic.IReadOnlyList<string> CallRestartTrail => _callRestartTrail;

        /// <summary>Every dispatch of the ILLEGAL entry 000453B, with the
        /// registers that decide a CALL restart and the prefetch's re-parse
        /// state. Rare (twice a boot), so nothing is dropped.</summary>
        private readonly System.Collections.Generic.List<string> _illegalTrail = new System.Collections.Generic.List<string>();

        /// <summary>
        /// Set at the FIRST illegal-entry dispatch: stop appending to the windowed
        /// diagnostic trails so they stay pinned on the failure instead of rolling
        /// past it while the program's trap handler runs on to its LEAVE.
        /// </summary>
        private bool _trailsFrozen;

        /// <summary>See <see cref="_illegalTrail"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<string> IllegalTrail => _illegalTrail;

        /// <summary>
        /// Every visit to 012252B, the microcode's SEGMENT-31 MON gate: the address the
        /// I-walk formed for the capability, the capability value it read, and whether
        /// bit 15 (the indirect / monitor-call bit) is set. Answers "why does segment 31
        /// not have bit 15" with the two numbers that decide it, instead of inference.
        /// Capped at 64 - see the filtering note at the recording site.
        /// </summary>
        private readonly System.Collections.Generic.List<string> _capGateTrail = new System.Collections.Generic.List<string>();

        /// <summary>See <see cref="_capGateTrail"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<string> CapGateTrail => _capGateTrail;

        // ── THE LOAD LOG (2026-08-23) ────────────────────────────────────────
        // A COMPLETE, UNCAPPED transcript of what the engine does across a chosen
        // window - built to answer "what exactly happens when ND-500-MON loads a
        // program into a segment", so the sequence can be REPLAYED on the
        // functional (macro) CPU.
        //
        // Design constraints, each one learned the hard way in this project:
        //  * FILE-BACKED, not TestContext.Out. NUnit buffers test output until the
        //    test completes, and a host crash during a 4-minute boot destroyed a
        //    whole run's evidence once already (see the capability-trail note).
        //  * NO CAP. Every microword and every memory access inside the window is
        //    written. The window itself is the scope - armed and disarmed by the
        //    harness around the command of interest - not a truncation.
        //  * Buffered with periodic flush, NOT AppendAllText per line: the window
        //    is hundreds of thousands of ticks and per-line file opens would take
        //    longer than the boot.
        //  * Diagnostics must never break the run - every file operation is
        //    swallowed.
        private System.IO.StreamWriter? _loadLog;
        private int _loadLogLines;

        // Paths this process has already opened a load log on. Used by StartLoadLog to detect the
        // "two writers, one path" silent-clobber bug: two arming sites (the LOADLOG_EARLY arm and
        // the PLACE-DOMAIN arm) default to the SAME ND500UC_LOADLOG path, and the second open with
        // append:false truncated the first capture with no trace. A whole session's earlier
        // evidence came back byte-identical to the late one because of this. See memory
        // one-log-path-two-writers. We keep the set static (per process) because the two arming
        // sites can live on different CPU instances across a re-arm.
        private static readonly System.Collections.Generic.HashSet<string> _loadLogPathsOpened
            = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        private static readonly object _loadLogPathsLock = new object();

        /// <summary>
        /// The path the previous capture was moved aside to when a StartLoadLog call collided with
        /// a path already used this process, or null if the last StartLoadLog did not collide.
        /// Exposed so a test (and a curious operator) can find the preserved earlier capture.
        /// </summary>
        public string? LastLoadLogPreservedPath { get; private set; }

        /// <summary>True while the load log is armed (see the field remarks).</summary>
        public bool LoadLogActive => _loadLog != null;

        /// <summary>Number of lines written to the load log so far.</summary>
        public int LoadLogLines => _loadLogLines;

        /// <summary>
        /// Arm the uncapped load log, writing to <paramref name="path"/>. Call around the
        /// window of interest (e.g. the ND-500-MON place-domain command). Re-arming closes
        /// the previous file first.
        /// </summary>
        public void StartLoadLog(string path)
        {
            StopLoadLog();
            LastLoadLogPreservedPath = null;
            try
            {
                // Kill the two-writers-one-path silent clobber: if THIS PROCESS already opened a
                // load log on this same path and a file is sitting there, do NOT truncate it -
                // rename it aside to the first free "<name>.NN<ext>" so the earlier capture
                // survives. The REQUESTED path is still the one we open fresh, so the harness that
                // reads back ND500UC_LOADLOG after the run still finds the LATEST capture there.
                bool collided;
                lock (_loadLogPathsLock)
                {
                    collided = _loadLogPathsOpened.Contains(path);
                    _loadLogPathsOpened.Add(path);
                }
                if (collided && System.IO.File.Exists(path))
                {
                    LastLoadLogPreservedPath = PreserveExistingLoadLog(path);
                }

                _loadLog = new System.IO.StreamWriter(path, append: false) { AutoFlush = false };
                _loadLogLines = 0;
                if (LastLoadLogPreservedPath != null)
                {
                    // First line names where the earlier capture went, so it is never a mystery.
                    _loadLog.WriteLine($"# NOTE: an earlier load log on this path was preserved as {LastLoadLogPreservedPath}");
                }
                _loadLog.WriteLine($"# ND-500 microword LOAD LOG - uncapped. tick={TickCount} Mpc={Convert.ToString(State.Mpc, 8)}B");
                _loadLog.WriteLine("# W = microword: CS, P, DP, and the registers the capability walk uses");
                _loadLog.WriteLine("# R/Wr = memory access: channel, logical, physical, width, value");
            }
            catch
            {
                _loadLog = null;
            }
        }

        /// <summary>
        /// Move an existing load-log file aside to the first free "&lt;name&gt;.NN&lt;ext&gt;" so a
        /// re-arm on the same path does not truncate it. Returns the path it was moved to, or null
        /// if it could not be moved (in which case the caller still opens the requested path - a
        /// diagnostic must never break the run). The counter starts at 2 because the file at the
        /// bare path is conceptually capture #1.
        /// </summary>
        private static string? PreserveExistingLoadLog(string path)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(path) ?? ".";
                string stem = System.IO.Path.GetFileNameWithoutExtension(path);
                string ext = System.IO.Path.GetExtension(path); // includes the dot, or "" if none
                // Find the first free suffix so repeated collisions do not overwrite each other.
                for (int n = 2; n < 10000; n++)
                {
                    string candidate = System.IO.Path.Combine(dir, $"{stem}.{n}{ext}");
                    if (!System.IO.File.Exists(candidate))
                    {
                        System.IO.File.Move(path, candidate);
                        return candidate;
                    }
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Disarm the load log and flush it to disk.</summary>
        /// <summary>
        /// Writes the machine's STATE - not its behaviour - into the load log:
        /// the whole loaded control store, the registers, and the memory
        /// regions the MMU walk uses.
        /// <para>WHY THIS EXISTS (2026-08-23, Ronny): the log recorded every
        /// microword and every memory access but no STATE, so answering
        /// "what is in control-store word 007771B?" or "what does the PST hold?"
        /// meant another four-minute boot. Five boots were spent that way in one
        /// session. State belongs in the log ONCE so every later question is a
        /// lookup in a file, not a re-run.</para>
        /// <para>Uncapped and file-backed for the same reason the rest of this
        /// log is: NUnit buffers TestContext.Out until the test ends, and a
        /// crash mid-boot has destroyed a whole run's evidence before.</para>
        /// </summary>
        public void DumpMachineState(string label)
        {
            if (_loadLog == null)
            {
                return;
            }

            LoadLogWrite($"##### STATE DUMP [{label}] tick={TickCount} #####");

            // ── Registers. AM#<octal> is Am[<octal read as decimal>], so the
            // octal name is printed alongside to keep the log readable against
            // the microcode listing. ──
            for (int i = 0; i < Regs.Am.Length; i++)
            {
                LoadLogWrite($"REG AM#{Convert.ToString(i, 8)} = {Regs.Am[i]:X8}   "
                    + $"AL#{Convert.ToString(i, 8)} = {Regs.Al[i]:X8}");
            }
            LoadLogWrite($"REG P={Regs.P:X8} DP={Regs.Dp:X8} S1={Regs.S1:X8} S2={Regs.S2:X8} "
                + $"THA(AL#7)={Regs.Al[7]:X8} TrapOnOff={Regs.TrapOnOff}");

            // The AM#37 island (plan item 1.1): how often the engine wrote a machine
            // register outside any microword in this run. Zero is the good answer, and
            // either way it belongs beside the registers rather than in someone's head.
            LoadLogWrite(
                $"FAB AM#37 engine writes (C# frame-push workaround): {Am37EngineWriteCount}"
                + (Am37EngineWriteCount == 0 ? "   (island did not fire)" : "   <-- ISLAND FIRED"));

            // D,SETLIM asks for LL/HL limit conditions and the engine sets none, so bounds
            // protection is absent rather than approximate. Plan item 1.3.
            // Three writers share the MemData latch (plan item 1.5). This is the only way the
            // sharing can change behaviour: a value overwritten before anything read it.
            // The SP latch is keyed on a control-store address (plan item 1.2). Both failure
            // directions are reported: a patched word, and zero firings after a context switch.
            LoadLogWrite(
                $"FAB SP latch loads at the context-load AD,PC word: {SpLatchLoadCount}"
                + (CtxLoadWordWasPatched
                    ? "   <-- THAT WORD HAS BEEN PATCHED; the address match is no longer about the word we reasoned about"
                    : "   (word unchanged since load)"));

            LoadLogWrite(
                $"FAB MemData values lost to the shared latch: {Regs.MemDataLostWrites}"
                + (Regs.MemDataLostWrites == 0
                    ? "   (nothing lost - the aliasing is harmless on this path)"
                    : "   <-- the shared latch IS losing values"));

            LoadLogWrite(
                $"FAB D,SETLIM executions (limit checking NOT modelled): {SetLimWriteCount}"
                + (SetLimWriteCount == 0
                    ? "   (never reached)"
                    : $"   <-- first at CS {Convert.ToString(SetLimFirstCs, 8)}B; LL/HL are never compared"));

            // ── Which invented values this run actually consulted (plan item 0.2). A
            // dump that lists registers but not this cannot answer "is any of the state
            // above downstream of something we made up". "none" is the good answer. ──
            System.Collections.Generic.IReadOnlyList<string> fab = FabricatedReadReport;
            if (fab.Count == 0)
            {
                LoadLogWrite("FAB ----- no fabricated A-bus source was consulted in this run -----");
            }
            else
            {
                LoadLogWrite($"FAB ----- {fab.Count} fabricated A-bus source(s) consulted -----");
                for (int i = 0; i < fab.Count; i++)
                {
                    LoadLogWrite($"FAB {fab[i]}");
                }
            }

            // ── The whole loaded control store, with the LARG literal decoded.
            // LARG is the field SINTRAN patches with machine-configuration
            // constants before micro-start (the PST base is the open question
            // this dump was added for), so it gets its own column rather than
            // being buried in the raw 144 bits. ──
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                ulong hi = Cs.Hi[a];
                ulong mid = Cs.Mid[a];
                ushort arg = Cs.Arg[a];
                if (hi == 0 && mid == 0 && arg == 0)
                {
                    continue;                       // unwritten word - skip the noise
                }
                Microword w = new Microword(hi, mid, arg);
                LoadLogWrite($"CS {Convert.ToString(a, 8).PadLeft(6, '0')} "
                    + $"hi={hi:X16} mid={mid:X16} arg={arg:X4} "
                    + $"larg={w.Larg:X8} ({Convert.ToString(w.Larg, 8)}B)");
            }

            // ── Memory regions the MMU walk and the mailbox use. Physical, so
            // they read the same whether paging is on or off. Every region is
            // dumped whole; a region that is all zeros still gets its header so
            // "absent" and "not dumped" cannot be confused. ──
            DumpStateRegion("PST (physical segment table, halfword entries)", 0x00035000, 0x100);
            DumpStateRegion("context blocks (X5CPU+1)*400B", 0x00025000, 0x400);
            DumpStateRegion("capability table A", 0x0006F000, 0x100);
            DumpStateRegion("capability table B", 0x000B6000, 0x100);
            DumpStateRegion("mailbox window", 0x00000C00, 0x600);

            LoadLogWrite($"##### END STATE DUMP [{label}] #####");
        }

        /// <summary>Dumps one physical memory region into the load log, 8 words
        /// per line. Used only by <see cref="DumpMachineState"/>.</summary>
        private void DumpStateRegion(string name, uint physBase, int byteCount)
        {
            LoadLogWrite($"MEM ----- {name} @ phys 0x{physBase:X8} ({byteCount} bytes) -----");
            for (int off = 0; off < byteCount; off += 32)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder(128);
                sb.Append($"MEM 0x{physBase + (uint)off:X8}:");
                // An unreadable cell prints as dashes, never as 00000000 - zero is a
                // real value here, so a swallowed fault used to read as data. The
                // reason is named once per line, after the eight cells.
                string? lineReason = null;
                for (int k = 0; k < 32; k += 4)
                {
                    sb.Append(' ');
                    if (TryReadPhysicalForStateDump(physBase + (uint)(off + k), out uint v, out string? why))
                    {
                        sb.Append(v.ToString("X8"));
                    }
                    else
                    {
                        sb.Append("--------");
                        lineReason ??= why;
                    }
                }
                if (lineReason != null)
                {
                    sb.Append("   ---- ").Append(lineReason);
                }
                LoadLogWrite(sb.ToString());
            }
        }

        /// <summary>
        /// Physical 32-bit read for the state dump.
        /// </summary>
        /// <remarks>
        /// Never faults and never disturbs the MMS - it goes straight at the memory the way the
        /// microcode's own paging-off table reads do.
        /// <para><b>Why this reports failure instead of returning zero</b></para>
        /// It used to answer <c>0</c> both for "no memory attached" and for "the read threw", so a
        /// dump could not tell an unreadable cell from a cell that really holds zero - and zero is a
        /// real value on this machine. That is the opposite of the rule this same file applies when it
        /// prints <c>----</c> followed by a reason rather than a number. Plan item 0.3.
        /// </remarks>
        /// <param name="physicalAddress">
        /// Physical byte address to read.
        /// </param>
        /// <param name="value">
        /// The 32-bit value read, or <c>0</c> when the read did not succeed.
        /// </param>
        /// <param name="reason">
        /// Why the read did not succeed, or <c>null</c> when it did.
        /// </param>
        /// <returns>
        /// True when <paramref name="value"/> holds a value actually read from memory.
        /// </returns>
        private bool TryReadPhysicalForStateDump(uint physicalAddress, out uint value, out string? reason)
        {
            if (Memory == null)
            {
                value = 0u;
                reason = "no memory";
                return false;
            }
            try
            {
                value = Memory.Read(physicalAddress, 4);
                reason = null;
                return true;
            }
            catch (Exception ex)
            {
                value = 0u;
                reason = ex.GetType().Name;
                return false;
            }
        }

        /// <summary>
        /// T4.4 - write ONE state dump to its OWN file, with no behaviour log.
        ///
        /// <para><see cref="DumpMachineState"/> returns immediately unless a load log is open,
        /// so until now the only way to read the machine's state was to arm the full behaviour
        /// capture - which runs to hundreds of megabytes. That is a steep price for "what is in
        /// control-store word 007771B?", and it is why state questions kept costing a fresh boot
        /// instead of a grep.</para>
        ///
        /// <para>This points the same writer at a file of its own, so the dump logic is REUSED
        /// rather than copied - a second implementation would drift from the first, and the one
        /// that drifts is always the one nobody runs.</para>
        ///
        /// <para>Safe on every path: an existing load log is preserved and restored, and any
        /// failure is swallowed, because a diagnostic must never break a run.</para>
        /// </summary>
        public void DumpMachineStateToFile(string path, string label)
        {
            System.IO.StreamWriter? saved = _loadLog;
            System.IO.StreamWriter? own = null;
            try
            {
                own = new System.IO.StreamWriter(path, false);
                _loadLog = own;
                DumpMachineState(label);
                own.Flush();
            }
            catch
            {
                // diagnostics must never break the run
            }
            finally
            {
                _loadLog = saved;                 // restore BEFORE disposing, so a throw in
                own?.Dispose();                   // Dispose cannot leave the log pointing at it
            }
        }

        /// <summary>
        /// Closes the load log, writing a final <see cref="DumpMachineState"/>
        /// first so the file ends with the machine's state as well as its
        /// behaviour. Safe to call when no log is open.
        /// </summary>
        public void StopLoadLog()
        {
            if (_loadLog == null)
            {
                return;
            }
            try
            {
                DumpMachineState("final");
                _loadLog.WriteLine($"# END tick={TickCount} lines={_loadLogLines}");
                _loadLog.Flush();
                _loadLog.Dispose();
            }
            catch
            {
                // diagnostics must never break the run
            }
            _loadLog = null;
        }

        /// <summary>
        /// One memory access into the load log: which channel (I or D), the logical
        /// address, the physical address it translated to, width, and the VALUE. The
        /// value is the point - a capability write into segment 31's slot is only
        /// recognisable if the number written is recorded beside the address.
        /// </summary>
        internal void LoadLogMem(string kind, MmsChannel channel, uint la, uint phys, int width, uint value, string note)
        {
            if (_loadLog == null)
            {
                return;
            }
            string side = ReferenceEquals(channel, Regs.Imm) ? "I" : "D";
            LoadLogWrite(
                $"{kind} {side} la={la:X8} ph={phys:X8} w={width} val={value:X8}"
                + (note.Length != 0 ? $" [{note}]" : "")
                + $" CS={Convert.ToString(State.Mpc, 8)} t={TickCount}");
        }

        /// <summary>
        /// Write an arbitrary event into the load log (no-op when it is not armed).
        /// Used by the 3022 adapter to record the ND-100 -&gt; ND-500 MAILBOX traffic -
        /// the activates, the MICFU messages and the TAG-OUT dataway - in the SAME
        /// ordered stream as the microwords. Domain loading, process start and
        /// scheduling all arrive as messages, so a transcript that shows only what
        /// the engine executed cannot be replayed on the functional CPU: it also has
        /// to show what the engine was ASKED to do, interleaved.
        /// </summary>
        public void LoadLogEvent(string line)
        {
            if (_loadLog == null)
            {
                return;
            }
            LoadLogWrite($"EV {line} t={TickCount}");
        }

        private void LoadLogWrite(string line)
        {
            if (_loadLog == null)
            {
                return;
            }
            try
            {
                _loadLog.WriteLine(line);
                _loadLogLines++;
                // Periodic flush: keeps the tail recoverable after a crash without
                // paying an open/close per line.
                if ((_loadLogLines & 0x3FFF) == 0)
                {
                    _loadLog.Flush();
                }
            }
            catch
            {
                // diagnostics must never break the run
            }
        }

        /// <summary>
        /// DIAGNOSTIC: read <paramref name="count"/> raw PROGRAM bytes at a LOGICAL
        /// address through the instruction MMU channel, formatted as hex, or a reason
        /// string when the address cannot be translated or read (2026-08-23).
        ///
        /// WHY IT EXISTS. An illegal-instruction stop names an address, and the only
        /// way to tell "the engine lacks this opcode" from "control branched into
        /// data" is to LOOK AT THE BYTES THERE. Reading them after the run is useless
        /// because the failing process's mapping is gone by then, so this is called
        /// from inside the engine at the moment of the stop, while PROCC and the page
        /// tables still belong to the process that died.
        ///
        /// It uses <see cref="MmsChannel.TranslateForInspection"/>, a read-only
        /// lookup that bumps no counter and latches no fault - a diagnostic must not
        /// perturb the state it is reporting on. An earlier version called the live
        /// Translate, which incremented TsbMisses and latched a fault on every
        /// unmapped byte, so a dump that reached past the resident pages corrupted
        /// the MMU miss statistics. An unresident or paging-off byte yields a reason
        /// string rather than invented data.
        /// </summary>
        public string DumpProgramBytes(uint logicalAddress, int count)
        {
            if (Memory == null)
            {
                return "(no memory attached)";
            }
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++)
            {
                uint la = logicalAddress + (uint)i;
                // Inspection-only: the ordinary Translate would bump TsbMisses and
                // latch a fault on any unmapped byte, so a dump that reached past
                // the resident pages (e.g. the "@pre-24" window below the program)
                // silently corrupted the MMU miss statistics the tests measure.
                MmsResult r = Regs.Imm.TranslateForInspection(la, false, out uint phys);
                // Bypass = paging off (physical == logical), Hit = a real translation.
                // Fault and Presented mean no address was produced - say so rather
                // than reading whatever the out parameter happened to hold.
                if (r != MmsResult.Hit && r != MmsResult.Bypass)
                {
                    sb.Append('<').Append(r).Append('>');
                    break;
                }
                // The physical address can still be outside the backing store -
                // paging-off (Bypass) hands back the logical address unchanged, and
                // an illegal-instruction dump window (e.g. "@pre-24") can point below
                // 0 or past the memory. IMicroMemory exposes no size, so read
                // defensively: a diagnostic must never throw and take the run down
                // with it - report the edge and stop, like the fault case above.
                uint b;
                try
                {
                    b = Memory.Read(phys, 1);
                }
                catch (System.Exception e) when (e is System.IndexOutOfRangeException or System.InvalidOperationException)
                {
                    // ArrayMicroMemory names the address in an InvalidOperationException.
                    sb.Append("<oob>");
                    break;
                }
                sb.Append(b.ToString("X2"));
                sb.Append(' ');
            }
            return sb.ToString();
        }

        /// <summary>Every CALL return-address write (002345B) taken with P still
        /// on the re-parse anchor - i.e. the count operand was never consumed and
        /// L is one byte short. Rare by construction.</summary>
        private readonly System.Collections.Generic.List<string> _retAddrTrail = new System.Collections.Generic.List<string>();

        /// <summary>See <see cref="_retAddrTrail"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<string> RetAddrTrail => _retAddrTrail;

        /// <summary>Every microword that WRITES P with the live re-parse anchor -
        /// the failure precondition, whatever path produces it.</summary>
        private readonly System.Collections.Generic.List<string> _pAnchorTrail = new System.Collections.Generic.List<string>();

        /// <summary>See <see cref="_pAnchorTrail"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<string> PAnchorTrail => _pAnchorTrail;

        /// <summary>Every AD,PC transfer of the NPC latch into P, with the
        /// microword that did it - diagnostic only. The context load and the
        /// CALL path both drive P this way, so a process starting at the wrong
        /// address shows up here.</summary>
        public System.Collections.Generic.IReadOnlyList<string> PTrail => _pTrail;

        /// <summary>The recorded MICROCODE-raised traps (S2 forcing bits 1/2)
        /// with the microword path into each - diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> TrapTrail => _trapTrail;

        /// <summary>
        /// A translated channel WRITE (milestone 6) - the write twin of
        /// <see cref="MemorySystem.ChannelRead"/>. Returns false on fault/presentation
        /// (memory untouched).
        /// </summary>
        /// <summary>Diagnostic data watch: lowest logical address to log writes
        /// for. Defaults ABOVE <see cref="WatchHigh"/> so the watch is off.</summary>
        public uint WatchLow = 0xFFFFFFFF;

        /// <summary>Diagnostic data watch: highest logical address to log.</summary>
        public uint WatchHigh;

        private readonly System.Collections.Generic.List<string> _watchLog = new System.Collections.Generic.List<string>();
        private const int WatchLogMax = 256;
        private int _watchHits;

        /// <summary>The recorded data-watch hits (see <see cref="WatchLow"/>). Capped at
        /// <see cref="WatchLogMax"/> rows; use <see cref="WatchHits"/> for the TOTAL.</summary>
        public System.Collections.Generic.IReadOnlyList<string> WatchLog => _watchLog;

        /// <summary>TOTAL number of writes that hit the watched range, counted even after the row
        /// cap is reached - the denominator. Mirrors the ND-100 lane's DiagMemWatchHits: a first-N
        /// row cap with no total silently drops later hits and reads as "that is all of them", which
        /// is exactly how the write that matters gets missed on a busy region. See memory
        /// record-all-not-the-last / diagnostic-rings-not-first-N-caps.</summary>
        public int WatchHits => _watchHits;

        // ── PHYSICAL WRITE WATCH (2026-09-22) ───────────────────────────────────────────────
        // The watch above triggers on the LOGICAL address, which is the right question when you
        // know the segment and offset. It is the WRONG question when what you have is a physical
        // byte - "who writes byte 0o24 of this descriptor" - because the writer may reach it
        // through any logical address, or with paging off and no logical address at all.
        // The functional lane has had RETROCORE_ND500_PHYSWATCH_ADDRS for that since 2026-09-12;
        // the microword lane had nothing, which is why the SINTRAN byte 0o24 question was parked
        // rather than answered. This is the missing half.
        //
        // ChannelWrite stores through THREE separate paths - paging-off (where `la` already IS
        // the physical address), translated, and the page-crossing byte loop - so the watch is a
        // helper called from all three rather than one test at the top. A watch wired into only
        // the common path prints a convincing silence for exactly the writes that are unusual,
        // which are the ones worth watching (see memory instruments-with-no-caller).

        /// <summary>Physical byte addresses to watch, from ND500UC_PHYSWATCH. Empty = off.</summary>
        public static readonly System.Collections.Generic.List<uint> PhysWatchAddrs = ParsePhysWatch();

        /// <summary>Bytes either side of each watched address that still count as a hit
        /// (ND500UC_PHYSWATCH_SPAN, decimal; default 0 = the exact byte).</summary>
        public static uint PhysWatchSpan = ParsePhysWatchSpan();

        private readonly System.Collections.Generic.List<string> _physWatchLog = new System.Collections.Generic.List<string>();
        private const int PhysWatchLogMax = 512;
        private int _physWatchHits;

        /// <summary>The recorded physical-write hits. Capped at <see cref="PhysWatchLogMax"/>
        /// rows; <see cref="PhysWatchHits"/> is the TOTAL.</summary>
        public System.Collections.Generic.IReadOnlyList<string> PhysWatchLog => _physWatchLog;

        /// <summary>TOTAL physical writes that hit a watched address, counted past the row cap.</summary>
        public int PhysWatchHits => _physWatchHits;

        /// <summary>ND500UC_PHYSWATCH: comma/space/semicolon-separated HEX physical byte
        /// addresses. Hex with no prefix needed, "0x" accepted.</summary>
        private static System.Collections.Generic.List<uint> ParsePhysWatch()
        {
            var list = new System.Collections.Generic.List<uint>();
            string? e = Environment.GetEnvironmentVariable("ND500UC_PHYSWATCH");
            if (string.IsNullOrWhiteSpace(e))
            {
                return list;
            }
            string[] toks = e.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < toks.Length; i++)
            {
                string t = toks[i].Trim();
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    t = t.Substring(2);
                }
                if (uint.TryParse(t, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out uint a))
                {
                    list.Add(a);
                }
            }
            return list;
        }

        private static uint ParsePhysWatchSpan()
        {
            string? e = Environment.GetEnvironmentVariable("ND500UC_PHYSWATCH_SPAN");
            return !string.IsNullOrWhiteSpace(e) && uint.TryParse(e, out uint s) ? s : 0u;
        }

        /// <summary>
        /// Record a physical write if it lands on a watched address. <paramref name="how"/> names
        /// which of ChannelWrite's three store paths it came through, because "the address was
        /// never translated" and "it translated here" are different answers to the same question.
        /// </summary>
        internal void NotePhysWrite(uint phys, int width, uint value, string how, uint la)
        {
            var list = PhysWatchAddrs;
            if (list.Count == 0)
            {
                return;
            }
            bool hit = false;
            for (int i = 0; i < list.Count && !hit; i++)
            {
                uint w = list[i];
                uint lo = w >= PhysWatchSpan ? w - PhysWatchSpan : 0;
                // A write of `width` bytes at `phys` COVERS phys..phys+width-1, so a watched byte
                // inside a wider store is a hit. Testing only the start address misses exactly the
                // case where a byte is written as part of a word, which is how most of them are.
                hit = phys + (uint)width - 1 >= lo && phys <= w + PhysWatchSpan;
            }
            if (!hit)
            {
                return;
            }
            _physWatchHits++;

            // A RING, NOT A FIRST-N CAP (changed 2026-09-22, first run it was used on).
            // The first run of this watch armed it over a swapper page and came back with 957
            // hits but 513 rows that were ALL one zero-fill loop at CS 10050B - the fill happens
            // early, fills the cap, and every later write is counted and thrown away. The writes
            // worth seeing are almost always the LATE ones, because the early ones are somebody
            // clearing the region. Keeping the last N instead costs nothing and is the
            // difference between a diagnostic and a log of the boot. See memory
            // diagnostic-rings-not-first-N-caps.
            if (_physWatchLog.Count == PhysWatchLogMax)
            {
                _physWatchLog.RemoveAt(0);
            }
            // THE LOGICAL ADDRESS IS ON THE ROW, not just the physical one (added 2026-09-22 on
            // this watch's second run). Without it a physical hit cannot be tied back to the
            // structure it belongs to, and the first run nearly produced a wrong answer because
            // of exactly that: a stride-100 table was found at phys 0x5A000 and taken for the
            // swapper descriptors at logical 0x08038000, on an address inference. It was only
            // refuted by noticing that the LOGICAL watch covering that same range recorded zero
            // hits in the same run. One extra field on the row answers it outright.
            _physWatchLog.Add(
                $"PHYS=0x{phys:X8} LA=0x{la:X8} w={width} val=0x{value:X8} [{how}] "
                + $"instr=0x{Prefetch.InstructionStart:X8} P=0x{Regs.P:X8} "
                + $"opcode={Convert.ToString(Prefetch.Opcode, 8)}B "
                + $"CS={Convert.ToString(State.Mpc, 8)}B");
        }

        /// <summary>Records a refused memory access in <see cref="FaultTrail"/>.</summary>
        /// <param name="channel">The memory management side that refused it.</param>
        internal void NoteMmFault(MmsChannel channel)
        {
            // ── FAULT TRAIL (diagnostic, always on - a few dozen strings at
            // most). SINTRAN prints its own decode of the trap record, but that
            // record is written BY THIS ENGINE, so it can only ever repeat what
            // the engine already believed. The trail records what the engine
            // was DOING when it faulted: the microword, the macro instruction,
            // and the logical address the channel refused - which is what tells
            // a genuine SINTRAN capability check apart from the engine reading
            // somewhere it should not. ──
            // A RING, not a prefix: the fault that STOPS the machine is the
            // last one, and a boot produces hundreds of ordinary demand-paging
            // faults before it (the swapper's own TSB walk maps every page it
            // touches). Keeping the first 64 hid exactly the one worth seeing.
            if (_faultTrail.Count >= 64)
            {
                _faultTrail.RemoveAt(0);
            }
            {
                _faultTrail.Add(
                    $"{(channel.IsInstructionSide ? "IMM" : "DMM")} LADDR=0x{channel.LAddr:X8} "
                    + $"CSEG=0x{channel.Cseg:X} DOMR=0x{channel.Domr:X} ADOM=0x{channel.Adom:X} "
                    + $"PROCC=0x{channel.Procc:X} STS=0x{channel.Sts:X} "
                    + $"CS={Convert.ToString(State.Mpc, 8)}B P=0x{Prefetch.InstructionStart:X8} "
                    + $"opcode={Convert.ToString(Prefetch.Opcode, 8)}B B=0x{Regs.B:X8}"
                    + $" path=[{CsTail(24)}]");
            }
        }

        /// <summary>Records a write inside the watched range in <see cref="WatchLog"/>.</summary>
        internal void NoteLogicalWrite(uint la, int width, uint value)
        {
            // ── DATA WATCH (diagnostic, off unless armed). A return to a
            // garbage address is a broken frame cell, and the only question
            // that matters is WHICH INSTRUCTION WROTE IT - the trail says where
            // the machine went, not who moved the ground under it. Records the
            // macro instruction address, the microword address and the value
            // for every write that touches the watched range. Never on in
            // normal operation: WatchLow stays above WatchHigh until armed. ──
            if (la >= WatchLow && la <= WatchHigh)
            {
                // Count EVERY hit (the denominator) before the row cap, so a busy region does not
                // read as "256 writes, done" when it was really thousands.
                _watchHits++;
                if (_watchLog.Count < WatchLogMax)
                {
                    // NOTE the two different addresses: INSTR is the macro
                    // instruction being executed (Prefetch.InstructionStart) and P
                    // is the live P register. They are NOT the same thing, and
                    // labelling the first one "P" made a context-save write look
                    // like it came from a different address than it did.
                    _watchLog.Add($"LA=0x{la:X8} w={width} val=0x{value:X8} "
                        + $"instr=0x{Prefetch.InstructionStart:X8} P=0x{Regs.P:X8} "
                        + $"opcode={Convert.ToString(Prefetch.Opcode, 8)}B "
                        + $"CS={Convert.ToString(State.Mpc, 8)}B");
                    // The last stored row names how many more were dropped, so the cap is never a
                    // silent edge (see memory a-window-edge-is-not-the-runs-end).
                    if (_watchLog.Count == WatchLogMax)
                    {
                        _watchLog.Add($"# WATCH ROW CAP {WatchLogMax} REACHED - see WatchHits for the total; rows past here are counted but not stored");
                    }
                }
            }
        }

        /// <summary>
        /// Trails written before the trap conditions are looked at.
        /// </summary>
        private void NoteStep()
        {
            _csRing[_csRingCount % _csRing.Length] = (ushort)State.Mpc;
            _csRingP[_csRingCount % _csRing.Length] = Regs.P;
            _csRingCount++;
            // Every CHANGE of P, with the microword that was running when it
            // happened - a ring, so the last changes survive a whole boot.
            if (Regs.P != _lastSampledP)
            {
                if (_pChanges.Count >= 400)
                {
                    _pChanges.RemoveAt(0);
                }
                _pChanges.Add($"P 0x{_lastSampledP:X8} -> 0x{Regs.P:X8} (seen entering CS {Convert.ToString(State.Mpc, 8)}B)");
                // Same change, interleaved into the traced process's own trail
                // (off unless Prefetch.UserTrailProcess is set). cpu-stat's
                // `entd` at 0x0800453A lands back in the CALLER instead of
                // falling through to 0x0800453B, and only the microword that
                // moved P can say which of the two PRF,PCONT paths did it.
                Prefetch.UserNote(
                    $"      P 0x{_lastSampledP:X8} -> 0x{Regs.P:X8} at CS {Convert.ToString(State.Mpc, 8)}B");
                _lastSampledP = Regs.P;
            }

            // ── MON-CALL PARAMETER TRAIL (diagnostic, rides the user trail so
            // it is off unless Prefetch.UserTrailProcess is set). A MON call
            // passes its arguments as (address, value) pairs through the
            // message and the answer comes back the same way:
            //   OUT  010514B-010521B / 010522B-010526B - the argument walk.
            //        010515B/010523B `A,XD,DLADDR D,AM#20 MEM,RD1 ... AA,EA1`
            //        take the operand's ADDRESS and read its VALUE; 010516B/
            //        010520B ship them out (AL#20 is the message cursor).
            //   BACK 010303B reads an ADDRESS, 010304B `DP := AM#20`,
            //        010305B reads the VALUE, 010306B stores it at [DP].
            // Measured 2026-08-20: for MON 422B GSWSP the copy-back writes the
            // right cell (0x08000E04) with a ZERO value, so the returned
            // logical segment number never arrives and the runtime's
            // `b:= $0x8000E2C` builds B in segment 0. This names the cursor and
            // the words at every step so the OUT side and the BACK side can be
            // lined up against each other.
            int monWord = State.Mpc;
            if (monWord == 0x114C || monWord == 0x114D || monWord == 0x114E
                || monWord == 0x1150 || monWord == 0x1152 || monWord == 0x1153
                || monWord == 0x1156
                || monWord == 0x10C3 || monWord == 0x10C4 || monWord == 0x10C5
                || monWord == 0x10C6)
            {
                Prefetch.UserNote(
                    $"      MONPARM CS {Convert.ToString(monWord, 8)}B "
                    + $"AL#20=0x{Regs.Al[16]:X8} AM#20=0x{Regs.Am[16]:X8} "
                    + $"DP=0x{Regs.Dp:X8} DP2=0x{Regs.Dp2:X8} AM#12=0x{Regs.Am[10]:X8}");
            }
        }

        /// <summary>
        /// Records the state at the two words that decide on a monitor call.
        /// </summary>
        private void NoteCapabilityGate(int address)
        {
            // ── AM#37 GATE RECORD (see the block above Tick). Two integer
            // compares per tick, and the ring write only fires on the ~90 gate
            // visits a whole boot makes. Recorded BEFORE the word runs, because
            // 002356B's own ALU result IS the AM#37 the gate tests. ──
            if (address == MonCapGateCs || address == IseArmCs)
            {
                ref Am37GateVisit slot = ref _am37Gates[_am37GateCount % _am37Gates.Length];
                slot.Cs = (ushort)address;
                slot.WriterCs = Am37LastWriterCs;
                slot.Am37 = Regs.Am[31];
                slot.Cap = Regs.Am[28];         // AM#34 - the capability 012251B fetched
                slot.P = Regs.P;
                slot.Tick = TickCount;
                _am37GateCount++;
            }
        }

        /// <summary>
        /// Trails written before a microword runs.
        /// </summary>
        private void NoteWord(int address)
        {
            // ── CALL-RESTART TRAIL (diagnostic only, 2026-08-20). The walk tail
            // decides whether a faulted CALL resumes at its mid-instruction
            // anchor or just keeps P:
            //   012334B `ALU,AND A,AL#10 B,BM#1 COND,MZRO NEXT SET`  (select)
            //   012335B `ALU,ADIR A,AM#37 C,SEQ NEXT F,JMP 12363,0`  (latch AM#37==0)
            //   012336B `C,SEQ NEXT F,JMP 11370,0`
            //       AM#37 == 0 -> NEXT -> 012337B `A,AM#36 D,DP JMPNS 10460` (P := AM#36)
            //       AM#37 != 0 -> JMP 011370B, P kept as it stands
            // and 011370B itself then sets AM#37 := -1, so a SECOND fault inside
            // the same CALL legitimately skips the restore. A full boot's 24-word
            // fault path only shows the LAST walk, which cannot tell "the restore
            // never happened" apart from "it happened on an earlier walk". Record
            // every visit with the registers that decide it, so the boot can say
            // which. Reads registers BEFORE the word runs - that is what the
            // condition chain already latched. A RING: a boot walks the TSB
            // thousands of times.
            // ── CONTEXT P TRAIL (diagnostic only, 2026-08-20). The boot dies
            // with the context block handing P back as 0x08000009 on a process
            // START (010200B in the fault path, B = 0). The walk and the CALL
            // restart are both proven innocent, so the question is which SAVE
            // wrote that P and which LOAD read it:
            //   010330B save entry / 010363B `ALU,ADIR A,P D,AM#20`  (P -> ctx)
            //   010337B load entry / 010423B `A,AM#20 D,DP`          (ctx -> P)
            //   011074B `A,SP D,DP`   -> the hardware saved-P restart selector
            //   011076B `A,P B,AM#36 D,DP C,ALU` -> the AM#37 selector: DP
            //            becomes AM#36 when AM#37 == 0, else P. For a mid-CALL
            //            fault this hands the SWAPPER the mid-instruction
            //            anchor - which is why a stale anchor can reach the
            //            context block at all.
            // Records the registers BEFORE the word runs. A RING - a boot
            // switches context constantly.
            // 010365B (0x10F5) `A,B D,AM#20` = the B SAVE slot and 010425B
            // (0x1115) `A,AM#20 D,B` = the B LOAD slot of the same 29-entry
            // context table. cpu-stat stores into its own frame at its THIRD
            // instruction (`w1 =: b.0xC` at 0x08000010) without ever executing
            // an ENTD of its own, so the B it uses can only come from the
            // context block SINTRAN built. Measured 2026-08-20: B is 0 for the
            // whole process and that store faults. These two entries say
            // whether the block holds a zero or whether the load never ran.
            if (address == 0x10D8 || address == 0x10F3 || address == 0x10DF
                || address == 0x1113 || address == 0x123C || address == 0x123E
                || address == 0x10F5 || address == 0x1115 || address == 0x10E4
                || address == 0x1364 || address == 0x1362)
            {
                // 011542B (0x1362) `AM#23 := (AM#22 << 8) + base` and 011544B
                // (0x1364) the 32-bit store itself are the WRITE side of the
                // context block - the path MICFU 21B (3WREG, register block)
                // and MICFU 17B (3DEPR, single deposit) both end in. AM#25 is
                // the byte offset (register number * 4) and AM#20 the value,
                // so these two say WHICH register number SINTRAN seeds with
                // WHICH value - the only way to line the write side up against
                // the 29-entry LOAD table that drives B from slot 2.
                // 010344B (0x10E4) `ALU,ADIR A,DATA D,AM#20 JMPNS 10420` is the
                // per-slot READ of the context LOAD loop: AM#20 holds the word
                // just fetched out of the block and AL#23 is the slot counter,
                // so logging it dumps the WHOLE 29-slot block as SINTRAN wrote
                // it - which is the only way to tell a zero in memory apart
                // from a load that never applied it.
                if (_ctxPTrail.Count >= 1200)
                {
                    _ctxPTrail.RemoveAt(0);
                }
                _ctxPTrail.Add(
                    $"CS {Convert.ToString(address, 8)}B: P=0x{Regs.P:X8} B=0x{Regs.B:X8} SP=0x{Regs.Sp:X8} "
                    + $"AM#36=0x{Regs.Am[30]:X8} AM#37=0x{Regs.Am[31]:X8} "
                    + $"AM#20=0x{Regs.Am[16]:X8} AM#22=0x{Regs.Am[18]:X8} "
                    + $"AL#23={Regs.Al[19]} AM#23=0x{Regs.Am[19]:X8} AM#25=0x{Regs.Am[21]:X8} "
                    + $"instr=0x{Prefetch.InstructionStart:X8} tick={TickCount}"
                    // The SAVE entry gets its path too: 010330B is reached both
                    // from the ND-100 command handlers and from the process-switch
                    // compare (011473B/011474B, AM#10 vs AM#22). Which one commands
                    // the save that captures a mid-instruction P decides whether
                    // the engine is being preempted somewhere the real machine
                    // would not be.
                    + (address == 0x10D8 ? $" path=[{CsTail(40)}]" : ""));
            }

            // ── CAPABILITY-ADDRESS TRAIL (see the _capTrail declaration for the full
            // reasoning). 011454B / 011456B / 011465B are the MICFU 31B address-forming
            // words; 012106B is the capability READ. AM#<octal> maps to Am[<octal read as
            // decimal>], the same convention the context trail above uses (AM#20 -> Am[16]).
            // 012106B (0x1446) IS DELIBERATELY NOT WATCHED HERE - see the note below.
            if (address == 0x132C || address == 0x132E || address == 0x1335)
            {
                if (_capTrail.Count < 400)
                {
                    // AM#23 >> 8 is B[54]; AM#32 is that same value once 011455B has run.
                    // DOMR is printed beside it so the decisive equality can be read off a
                    // single line rather than reconstructed across two.
                    string capLine =
                        $"CS {Convert.ToString(address, 8)}B: "
                        + $"AM#20=0x{Regs.Am[16]:X8} AM#23=0x{Regs.Am[19]:X8} "
                        + $"AM#31=0x{Regs.Am[25]:X8} AM#32=0x{Regs.Am[26]:X8} "
                        + $"AM#34=0x{Regs.Am[28]:X8} AM#35=0x{Regs.Am[29]:X8} "
                        + $"DDOMR=0x{Regs.Dmm.Domr:X2} IDOMR=0x{Regs.Imm.Domr:X2} "
                        + $"tick={TickCount}";
                    _capTrail.Add(capLine);
                    if (_capTrailFile != null)
                    {
                        // Eager append: a host crash mid-boot must not lose this.
                        try { System.IO.File.AppendAllText(_capTrailFile, capLine + "\n"); }
                        catch { /* diagnostics must never break the run */ }
                    }
                }
            }

            // ── THE SEGMENT-31 MON GATE (2026-08-23) ─────────────────────────
            // cpu-stat now reaches a MON call and SINTRAN answers "TRAP HANDLER
            // MISSING at program address: 37 377B" (P = 0xF80000FF = the
            // segment-31 trampoline for MON 377B). The microcode gate is exact:
            //   012250  A,XD,ILADDR D,AM#31 MEM,RD2      form + fetch the capability
            //   012251  A,DATA D,AM#34 TYP,HW SET COND,MZRO   AM#34 := capability
            //   012252  ALU,AND A,AM#34 B,BM#17 ...            test BIT 15
            //   012253  ... T,NEXT F,JMP ADDR=002354           bit15 SET -> MOCALL arm
            // So a CALL into segment 31 reaches the monitor path ONLY when the
            // capability has bit 15. We take the normal arm, so either the entry
            // is zero (SINTRAN never wrote one for this domain) or we are reading
            // a DIFFERENT address than SINTRAN wrote - open question, task #68.
            // Both are visible here: AM#31 is the address the walk formed, AM#34
            // is the value it got.
            //
            // FILTERED HARD on purpose. The note below records that a capability
            // probe at 012106B PERTURBED the run and became the prime suspect for
            // a divergence, so this watches ONE word (012252B = 0x14AA), reads
            // registers only, and caps at 64 entries.
            // A RING, not a first-64 cap. MEASURED: a first-64 cap filled by tick
            // ~509000 - all of them IDOMR=0 swapper lookups, including the one that
            // PROVES segment 31 works (capAddr=0xF80000FF cap=0xC000 bit15=SET at
            // tick 168198) - and never reached cpu-stat's MON call at ~4.2M ticks.
            // The interesting lookup is the LAST one, so keep the tail.
            if (address == 0x14AA)
            {
                if (_capGateTrail.Count >= 64)
                {
                    _capGateTrail.RemoveAt(0);
                }
                _capGateTrail.Add(
                    $"CS 012252B: capAddr(AM#31)=0x{Regs.Am[25]:X8} cap(AM#34)=0x{Regs.Am[28]:X4} "
                    + $"bit15={((Regs.Am[28] & 0x8000) != 0 ? "SET" : "clear")} "
                    + $"capBase(AM#35)=0x{Regs.Am[29]:X8} ilc=0x{Regs.IlcLatch:X8} "
                    + $"IDOMR=0x{Regs.Imm.Domr:X2} P=0x{Regs.P:X8} tick={TickCount}");
            }
        }

        /// <summary>
        /// Trails written before a microword runs, after the fetch state of a process has been exchanged.
        /// </summary>
        private void NoteWordAfterSwitch(int address)
        {
            // 012334B=0x14DC 012335B=0x14DD 012336B=0x14DE 012337B=0x14DF
            // 011370B=0x12F8 002346B=0x04E6 (the AM#37 := 0 word inside CALL).
            if (!_trailsFrozen
                && (address == 0x14DC || address == 0x14DD || address == 0x14DE
                    || address == 0x14DF || address == 0x12F8 || address == 0x04E6))
            {
                if (_callRestartTrail.Count >= 64)
                {
                    _callRestartTrail.RemoveAt(0);
                }
                // AM#37 is octal 37 = index 31; AM#36 is octal 36 = index 30.
                _callRestartTrail.Add(
                    $"CS {Convert.ToString(address, 8)}B: AM#37=0x{Regs.Am[31]:X8} "
                    + $"AM#36=0x{Regs.Am[30]:X8} P=0x{Regs.P:X8} "
                    + $"instr=0x{Prefetch.InstructionStart:X8} tick={TickCount}");
            }

            // ── 002345B = 0x4E5 `ALU,ADIR A,P D,L COND,ENTER NEXT SET PRF,START`
            // - the CALL's RETURN-ADDRESS write (2026-08-22).
            //
            // The microcode's own sequence says what P must be here:
            //   002341B `A,P D,AM#36 ; PRF,PCONT`  - AM#36 := P (the count
            //            operand's address = the anchor), and the SAME word's
            //            PCONT then advances P PAST the count operand
            //   002343B `D,LC ORB TYP,BY`          - LC := the count
            //   002345B `A,P D,L`                  - L := P = the RETURN address
            // So by 002345B, P must be argsStart (one past the count byte). If it
            // is still the ANCHOR, L is one byte short, RET lands on the count
            // operand, and the next instruction-side walk restarts there and
            // decodes it as an opcode - which is exactly the measured failure
            // (retire correct at P in the callee, then P back on the anchor).
            //
            // The suspected mechanism is PcontStep's _freshStart guard: a PCONT
            // paired with a fresh PRF,START consumes NO operand, so 002341B's
            // PCONT would not advance P.
            //
            // Filtered on the FAILURE PREDICATE (P == anchor at this word), not on
            // the category "reaches 002345B" - that category runs constantly and
            // has flooded three previous logs.
            // FILTER WIDENED 2026-08-23. The old predicate (P == anchor) recorded
            // NOTHING on the run that dies, because the failing route is the MON /
            // CALLG one, not the I-walk restart it was written for. MEASURED: the
            // MON return sets P = 0x08000017, the argument-count byte of the CALL at
            // 0x08000012 whose count is 0 - so the correct resume is 0x08000018 and
            // L is ONE BYTE SHORT. That is the same defect the predicate was looking
            // for, arriving by a path it could not see. Record EVERY capture with
            // the anchor and argsStart beside it so "short by one" is visible
            // directly instead of inferred; the trail is frozen at the first illegal
            // dispatch and capped, so it cannot flood.
            // A RING, not a first-64 cap: MEASURED, a first-64 cap filled during the
            // swapper's own boot at tick ~194000 and never reached cpu-stat's failure
            // at ~4241000. Keeping the LAST 64 before the freeze puts the window
            // exactly on the failing call.
            if (!_trailsFrozen && address == 0x4E5)
            {
                if (_retAddrTrail.Count >= 64)
                {
                    _retAddrTrail.RemoveAt(0);
                }
                bool shortByOne = Regs.P == Prefetch.ReparseAnchorForDiag;
                _retAddrTrail.Add(
                    $"L:=P at 002345B: P=0x{Regs.P:X8} anchor=0x{Prefetch.ReparseAnchorForDiag:X8} "
                    + (shortByOne ? "SHORT-BY-ONE " : "ok ")
                    + $"[{Prefetch.ReparseDiag}] tick={TickCount}");
            }

            // ── THE ILLEGAL ENTRY, 000453B = 0x12B (2026-08-22). Every undefined
            // opcode routes here (the ~69 `JMP 453` stubs in the entry region),
            // and it is what raises S2 bit 1.
            //
            // A DEDICATED ring, because the CALL-restart ring above cannot answer
            // this: its words fire thousands of times per boot and its 64-entry
            // window had already flushed the two hits that matter by the time the
            // run ended. Landing here is RARE - twice in a whole boot - so every
            // hit is kept.
            //
            // WHAT IT DECIDES. cpu-stat dies because two restarts land on a
            // MID-INSTRUCTION address: 0x08000017 is the argument-count byte of
            // the CALL at 0x08000012, i.e. exactly the re-parse anchor 002341B
            // stores into AM#36. The re-parse itself is healthy (32 good entries
            // in the same run) and its state is saved per process, so the fault
            // is upstream at 012334B-012337B, which restart at AM#36 when
            // AM#37 == 0. That arm runs 566 times and nearly all are correct.
            //
            // So the open question is why the AM#37 == 0 guard is true for a CALL
            // that already retired - either AM#37 is not re-armed to -1 on some
            // completion path, or AM#36 is being read from a process whose CALL
            // is no longer live. AM#37/AM#36 plus the prefetch's own re-parse
            // state (pending flag and anchor) separate those two outright.
            if (address == 0x12B && _illegalTrail.Count < 64)
            {
                _illegalTrail.Add(
                    $"ILLEGAL 453B: P=0x{Regs.P:X8} DP=0x{Regs.Dp:X8} "
                    + $"AM#37=0x{Regs.Am[31]:X8} AM#36=0x{Regs.Am[30]:X8} "
                    + $"instr=0x{Prefetch.InstructionStart:X8} opcode={Convert.ToString(Prefetch.Opcode, 8)}B "
                    + $"procc=0x{Regs.Dmm.Procc:X2} [{Prefetch.ReparseDiag}] tick={TickCount}");
                // THE BYTES (2026-08-23). Read while the dying process's mapping is
                // still installed - after the run it is gone. "prev" is the
                // instruction that branched here, which is the one worth reading:
                // cpu-stat's trail ended 0x4533 -> 0x0, so 0x0 holds no instruction
                // at all and 0x4533 holds whatever sent it there.
                _illegalTrail.Add(
                    $"    bytes @P     0x{Prefetch.InstructionStart:X8}: {DumpProgramBytes(Prefetch.InstructionStart, 16)}");
                _illegalTrail.Add(
                    $"    bytes @prev  0x{Prefetch.PreviousInstructionStart:X8}: {DumpProgramBytes(Prefetch.PreviousInstructionStart, 16)}");
                // 24 bytes BEFORE the previous instruction. Deciding whether the
                // previous address is a REAL instruction boundary needs the bytes
                // leading into it - if the decode desynced earlier, "prev" is just
                // another byte in the middle of something.
                _illegalTrail.Add(
                    $"    bytes @pre-24 0x{Prefetch.PreviousInstructionStart - 24:X8}: {DumpProgramBytes(Prefetch.PreviousInstructionStart - 24, 24)}");
                // THE RUN-UP, captured HERE rather than after the run. The trail is a
                // 256-entry ring and cpu-stat keeps executing after the trap (its
                // handler prints, then calls MON 0 LEAVE), so by the end of the run
                // the window has rolled past the failure entirely. MEASURED: the
                // post-run trail ended on the LEAVE, showing nothing of the fault.
                // 64 entries, not 24: the failing CALL and its whole argument walk
                // must both be inside the window. With 24 the CALL itself (five
                // bytes earlier plus its callee) fell off the front, which left the
                // stride of the walk ambiguous.
                uint[] tr = Prefetch.MacroTrail();
                var trb = new System.Text.StringBuilder("    run-up: ");
                for (int t = tr.Length >= 64 ? tr.Length - 64 : 0; t < tr.Length; t++)
                {
                    trb.Append("0x").Append(tr[t].ToString("X8")).Append(' ');
                }
                _illegalTrail.Add(trb.ToString());
                // FREEZE every other trail here. cpu-stat keeps executing after the
                // trap (its handler prints, then MON 0 LEAVE), and the CALL-restart
                // trail is a 64-entry window - MEASURED, it had rolled completely
                // past the failure by the end of the run, showing only ticks
                // 4303xxx for a fault at 4299780. Freezing aligns every trail on the
                // moment that matters.
                _trailsFrozen = true;
                // WHO MOVED THE PENDING FLAG. The failure reads "pending=False", and
                // two guesses at why have already been wrong, so print the actual
                // transitions rather than reasoning about them.
                Prefetch.PendingTrailFrozen = true;
                var pt = Prefetch.PendingTrail;
                for (int q = 0; q < pt.Count; q++)
                {
                    _illegalTrail.Add("    pending " + pt[q]);
                }
            }

            // THE LOAD LOG - one line per microword, uncapped, while armed. The
            // register set is the one the capability walk and the domain/segment
            // machinery actually use, so the transcript is replayable: AM#15 is the
            // current-domain register, AM#14 the alternative-domain register, AM#35
            // the capability-table base the walker produces, AM#31/AM#33/AM#34 the
            // address-formation and value registers of 012245B-012253B.
            if (_loadLog != null)
            {
                LoadLogWrite(
                    $"W {Convert.ToString(address, 8),-6} P={Regs.P:X8} DP={Regs.Dp:X8} "
                    + $"AM#14={Regs.Am[12]:X8} AM#15={Regs.Am[13]:X8} "
                    + $"AM#31={Regs.Am[25]:X8} AM#33={Regs.Am[27]:X8} "
                    + $"AM#34={Regs.Am[28]:X8} AM#35={Regs.Am[29]:X8} "
                    + $"AL#17={Regs.Al[15]:X8} AL#20={Regs.Al[16]:X8} "
                    + $"THA={Regs.Al[7]:X8} AM#21={Regs.Am[17]:X8} "
                    + $"IDOMR={Regs.Imm.Domr:X2} DDOMR={Regs.Dmm.Domr:X2} "
                    + $"LC={Regs.Lc:X4} t={TickCount}");

                // ── THE THA TRAP-VECTOR SEQUENCE, called out by name ─────────
                // THA is AL#7 (the microcode writes it as `D,AL#7/D,THA`). The
                // vector is 64 x 32-bit entries and the handler for trap N lives
                // at THA + 4*N (ND-05.017.01 p.152). The microcode:
                //   011622  AM#33 := trapNumber * 4        (shift of AM#21)
                //   011623  DP := THA + AM#33              the vector CELL address
                //   011624  MEM,RD4 at DP                  read the handler address
                //   011625  DP := DATA, SET COND,MZRO      IS THE HANDLER ZERO?
                //   011626  SET COND,ENTER ... PRF,START   does the target hold ENTT?
                // 011625B is the "trap handler missing" decision the manual
                // describes, and 011626B is the ENTT half of it. 010451B is the
                // only word that WRITES THA, 010411B reads it back.
                // Octal -> hex: 011622=0x1392 011623=0x1393 011624=0x1394
                //               011625=0x1395 011626=0x1396 011640=0x13A0
                //               010451=0x1129 010411=0x1109
                switch (address)
                {
                    case 0x1129:
                        LoadLogWrite($"THA-WRITE  THA := AM#20 = {Regs.Am[16]:X8} (old THA={Regs.Al[7]:X8}) t={TickCount}");
                        break;
                    // ── THE MONITOR-CALL CAPABILITY GATE (2026-08-23) ──
                    // 012253B routes an INDIRECT capability (0xC000) to
                    // 002354B; 002356B sets the condition from AM#37 and
                    // 002357B consumes it: AM#37 == 0 (a CALL ran 002346B
                    // `FZRO D,AM#37`) continues to 002360B, anything else
                    // falls into 002353B `S2 |= BM#3` = instruction sequence
                    // error. MEASURED over a whole boot: 88 gates preceded by
                    // 002346B passed, the 2 preceded by 011370B/011624B took
                    // the ISE arm - which is the whole TRAP HANDLER MISSING
                    // failure. Logging AM#37 at the gate makes that visible
                    // without re-deriving it from the microword stream.
                    // The WRITER is the fact the two failing visits needed: the
                    // gate's verdict is decided entirely by which of AM#37's
                    // seven writers ran last (002346B = a CALL is in flight =
                    // pass; anything else = ISE). Kept as O(1) engine state so
                    // the line costs nothing to produce - see the AM#37
                    // instrument block above Tick.
                    case 0x4EE:     // 002356B - AM#37 -> COND
                        LoadLogWrite($"MONGATE    002356B AM#37={Regs.Am[31]:X8} P={Regs.P:X8} "
                            + $"AM#34(cap)={Regs.Am[28]:X8} "
                            + $"writtenBy={DescribeAm37Writer(Am37LastWriterCs)} "
                            + $"writerVal={Am37LastWriterValue:X8} writerP={Am37LastWriterP:X8} "
                            + $"writerT={Am37LastWriterTick} "
                            + $"arm={(Regs.Am[31] == 0 ? "PASS" : "ISE")} t={TickCount}");
                        break;
                    case 0x4EB:     // 002353B - S2 |= BM#3 (ISE)
                        LoadLogWrite($"ISE-ARM    002353B S2|=bit3  P={Regs.P:X8} AM#31={Regs.Am[25]:X8} "
                            + $"AM#37={Regs.Am[31]:X8} "
                            + $"writtenBy={DescribeAm37Writer(Am37LastWriterCs)} "
                            + $"writerP={Am37LastWriterP:X8} writerT={Am37LastWriterTick} t={TickCount}");
                        break;
                    case 0x1109:
                        LoadLogWrite($"THA-READ   THA = {Regs.Al[7]:X8} t={TickCount}");
                        break;
                    case 0x1392:
                        LoadLogWrite($"THA-VEC    trapNo(AM#21)={Regs.Am[17]:X8} -> index calc, THA={Regs.Al[7]:X8} t={TickCount}");
                        break;
                    case 0x1393:
                        LoadLogWrite($"THA-VEC    cell = THA({Regs.Al[7]:X8}) + AM#33({Regs.Am[27]:X8}) = {Regs.Al[7] + Regs.Am[27]:X8} t={TickCount}");
                        break;
                    case 0x1394:
                        LoadLogWrite($"THA-VEC    reading handler at DP={Regs.Dp:X8} t={TickCount}");
                        break;
                    case 0x1395:
                        LoadLogWrite($"THA-VEC    handler value(DATA)={Regs.MemData:X8} <- ZERO here means TRAP HANDLER MISSING t={TickCount}");
                        break;
                    case 0x1396:
                        LoadLogWrite($"THA-VEC    ENTT test at DP={Regs.Dp:X8} t={TickCount}");
                        break;
                    case 0x13A0:
                        LoadLogWrite($"THA-VEC    011640 THA({Regs.Al[7]:X8}) + BM#10 -> AM#33 t={TickCount}");
                        break;
                }
            }
        }

        /// <summary>
        /// Records the branches of the page table walk in <see cref="WalkTrail"/>.
        /// </summary>
        private void NoteWalk(ref readonly Microword w, uint a, uint b, bool seqCondition, int address)
        {
            // ══════════════════════════════════════════════════════════════════
            // WALKER BRANCH TRAIL (diagnostic, 2026-08-22).
            //
            // The data TSB walker's arm selection cannot be reconciled with the
            // listing by reading alone - two static predictions came out BACKWARDS
            // against the measured execution counts:
            //
            //   012147B `AL#33 AND BM#6`  (DMSTS bit 6 TSEF, measured SET)
            //   012150B `C,SEQ JMP F,NEXT 12402` -> predicted the jump; 12402B = 0
            //
            //   012152B `AL#33 AND BM#15` (DMSTS bit 13 FAS2A, measured SET)
            //   012153B `C,SEQ NEXT F,JMP 12164` -> predicted no jump; taken 43528x
            //
            // (BM#n is OCTAL-indexed onto bit n decimal - BM#15 = bit 13,
            // BM#17 = bit 15 - confirmed by Registers.cs "BM#10 (octal = bit 8
            // decimal)". So the constants are not the discrepancy.)
            //
            // When reading predicts the opposite of what ran, the model of the
            // condition/branch encoding is what is wrong - so MEASURE the encoding
            // instead of arguing about it. This records, for each decision word of
            // the walk, both ALU operands, the resolved condition, both candidate
            // successors and the one actually taken. That pins polarity, operand
            // source and condition selection together, in one boot.
            //
            // Why it mattered: 012165B is the branch to 012170B, the SEQUENTIAL-TSB
            // write. Before the MISTAT bit-15 model (commit 647ed65fd) it NEVER
            // fired, so two logical addresses that collide in the hashed section
            // evicted each other forever - the entire `ND-500(0) timeout`. With
            // that model it now fires on a collision and the refill goes to the
            // sequential section; this trail stays as the instrument that pinned
            // the branch polarity. A RING, so the window is the LAST walks.
            if (_walkTrail != null
                && (address == 0x1466 || address == 0x1467 || address == 0x1468     // 012146/47/50
                    || address == 0x146A || address == 0x146B                        // 012152/53
                    || address == 0x1474 || address == 0x1475))                      // 012164/65
            {
                _walkTrail[(int)(_walkTrailNext % WalkTrailSize)] =
                    $"CS {Convert.ToString(address, 8)}B a=0x{a:X8} b=0x{b:X8} "
                    + $"cond={seqCondition} sel={State.CondSelected} set={w.Set} cnd={w.Cond} "
                    + $"seqT={w.SeqTrue} seqF={w.SeqFalse} csa={Convert.ToString(w.CsaAddress, 8)}B "
                    + $"DMSTS=0x{Regs.Dmm.Sts:X4} DPROCC=0x{Regs.Dmm.Procc:X2}";
                _walkTrailNext++;
            }
        }

        /// <summary>
        /// Records in <see cref="PAnchorTrail"/> when P is set to the resume point of a CALL.
        /// </summary>
        private void NoteAnchor(uint _pBeforeWord, int address)
        {
            // The other half of the P-becomes-the-anchor probe. Filtered on the
            // failure precondition itself, so it is rare by construction: P must
            // CHANGE, and the new value must equal the live re-parse anchor.
            if (Regs.P != _pBeforeWord && Regs.P == Prefetch.ReparseAnchorForDiag
                && _pAnchorTrail.Count < 64)
            {
                _pAnchorTrail.Add(
                    $"P:=ANCHOR at CS {Convert.ToString(address, 8)}B: 0x{_pBeforeWord:X8} -> 0x{Regs.P:X8} "
                    + $"[{Prefetch.ReparseDiag}] tick={TickCount}");
            }
        }
    }
}
