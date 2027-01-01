//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 CPU Execution Logic
    /// Handles instruction fetch and execution cycle
    /// </summary>
    public partial class CpuND500
    {
        /// <summary>
        /// The reason an opcode is listed in ND-05.009.4 but not built, or null.
        /// </summary>
        /// <remarks>
        /// nd-lang docs/BUGS.md P33, read 2026-12-10. PLANC-500 G (June 9, 1986, version G) writes
        /// all five with THREE operands, each a one-byte specifier and a four-byte displacement
        /// (its listing and object for nd-lang tests/oracle/pre/ASP51).
        /// W NCPLC FFFEH: ND-05.009.4 15.16, page 269, two operands; a third is not described.
        /// BY WHOLE FE9DH, BY RHOLE FE9EH: 16.26.2 page 302, 16.26.1 page 301, two operands; no
        /// third, and the NUCLEUS hole table (access, "is a message") is not described.
        /// FE9FH: TOSSP in the manual (16.30, page 313, one operand); the compiler's own table calls
        /// it MHOLE, one family with WHOLE and RHOLE, three operands. Which one runs is not known.
        /// FE77H: SSMOV, "reserved for future use" in the manual's code table; no operation given.
        /// W PLCCN FFFDH is decoded with the manual's two operands (Plccn.cs); its third operand is
        /// just as unknown. The same list is in nd500x src/cpu/cpu_instr.c not_built_reason.
        /// </remarks>
        /// <param name="opcode">The whole operation code, prefix byte included.</param>
        private static string NotBuiltReason(int opcode)
        {
            switch (opcode)
            {
                case 0xFFFE:
                    return "W NCPLC (FFFEH): ND-05.009.4 15.16 gives two operands, PLANC-500 G writes three; the third is not described";
                case 0xFE9D:
                    return "BY WHOLE (FE9DH): ND-05.009.4 16.26.2 gives two operands, PLANC-500 G writes three; the third and the NUCLEUS hole table are not described";
                case 0xFE9E:
                    return "BY RHOLE (FE9EH): ND-05.009.4 16.26.1 gives two operands, PLANC-500 G writes three; the third and the NUCLEUS hole table are not described";
                case 0xFE9F:
                    return "FE9FH: TOSSP with one operand in ND-05.009.4 16.30, MHOLE with three in PLANC-500 G; which one the machine runs is not known";
                case 0xFE77:
                    return "SSMOV (FE77H): reserved for future use in ND-05.009.4, no operation given";
                default:
                    return null;
            }
        }

        /// <summary>
        /// Stop the CPU with a reason that is ALWAYS logged.
        /// Use this instead of directly setting stopMode to ensure visibility.
        /// </summary>
        /// <param name="mode">The stop mode to set</param>
        /// <param name="reason">Human-readable reason for stopping</param>
        /// <param name="faultingPC">The actual PC where the fault occurred (before any increment)</param>
        private void StopCpuWithReason(StopMode mode, string reason, uint faultingPC)
        {
            // Stop mode, reason and faulting address are on the CPU class in this repository.
            // EnterStopMode leaves the faulting address alone when it is 0; the old line wrote
            // it always, so it is written here too.
            EnterStopMode(StopMode | mode, reason, faultingPC);
            LastFaultingPC = faultingPC;

            // Log at CPU level so it's captured in logs
            string modeStr = mode.ToString();
            Logger.Log($"[ND-500] CPU STOPPED ({modeStr}) @PC:{Numeric.Num2Str(faultingPC)} - {reason}", Logger.LogLevel.CPU);

            // Also print to console so user always sees it
            Console.WriteLine($"[ND-500] CPU STOPPED ({modeStr}) @PC:{Numeric.Num2Str(faultingPC)}");
            Console.WriteLine($"         Reason: {reason}");
        }

        /// <summary>
        /// Tick the CPU one clock cycle
        /// Will catch CPUException thrown from TickCpuUnsafe() and handle it
        /// </summary>
        private void TickCpu()
        {
            // Save PC before execution for error reporting
            uint pcBeforeExecution = regs.PC;

            try
            {
                if (_steps != null) BeginRecordedStep();
                TickCpuUnsafe();
                if (_steps != null) EndRecordedStep();
            }
            catch (CPUException cpuEx)
            {
                // Use the faulting PC from the exception (most accurate)
                uint faultingPC = cpuEx.VectorAddress;

                // ALWAYS report CPU exceptions - not conditional on log level
                string exceptionMsg = $"CPU Exception: {cpuEx.TrapCondition} ({cpuEx.TrapCategory}) - {cpuEx.Description} " +
                    $"@PC:{Numeric.Num2Str(faultingPC)} Data:{Numeric.Num2Str(cpuEx.MemoryAddress)}";

                // Fatal traps MUST halt execution - there's no recovering from these
                // Reference: ND-500 Reference Manual Chapter 6.2
                if (cpuEx.TrapCategory == TrapCategory.Fatal)
                {
                    StopCpuWithReason(StopMode.CRASHED, $"FATAL TRAP: {cpuEx.TrapCondition} - {cpuEx.Description}", faultingPC);
                    // Re-throw fatal exceptions so caller can detect the halt
                    throw;
                }

                // Non-ignorable traps should invoke handler or propagate to caller
                if (cpuEx.TrapCategory == TrapCategory.NonIgnorable)
                {
                    // Check if there's a trap handler address configured
                    if (regs.THA != 0)
                    {
                        // TODO: Invoke trap handler through THA (Trap Handler Address)
                        // Full implementation requires:
                        // 1. Save context to trap handler data field
                        // 2. Read handler address from THA + (trap_bit_number * 4)
                        // 3. Jump to handler
                        // For now, re-throw since handler invocation is not implemented
                        StopCpuWithReason(StopMode.CRASHED, $"NON-IGNORABLE TRAP (handler not implemented): {cpuEx.TrapCondition} - {cpuEx.Description}", faultingPC);
                        throw;
                    }
                    else
                    {
                        // No trap handler configured - set CPU to CRASHED and re-throw
                        StopCpuWithReason(StopMode.CRASHED, $"NON-IGNORABLE TRAP (no handler configured, THA=0): {cpuEx.TrapCondition} - {cpuEx.Description}", faultingPC);
                        throw;
                    }
                }

                // Ignorable traps: just set status bit and continue
                // (already done in RaiseTrap, so nothing to do here)
                // But log it so user knows what happened
                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                {
                    Logger.Log($"[ND-500] Ignorable trap: {exceptionMsg}", Logger.LogLevel.CPU);
                }
            }
            catch (System.Exception ex)
            {
                // Unexpected exception - ALWAYS report and halt
                // Use the saved PC from before execution started
                StopCpuWithReason(StopMode.CRASHED, $"Unexpected exception: {ex.GetType().Name} - {ex.Message}", pcBeforeExecution);
                throw;
            }
        }

        // ── Instruction trace ring (opt-in diagnostic) ──
        // A crash reports one PC. That is enough to see WHERE a process died and useless for
        // seeing HOW it got there - which instruction computed the bad operand, what the base
        // register held, whether the path even makes sense. This keeps the last N retired
        // instructions so a post-mortem can answer that.
        //
        // Fixed-size ring, allocated once when tracing is switched on and never after: no
        // per-instruction allocation, so an enabled trace does not change allocation behaviour
        // in the execution loop. OFF by default - it costs a branch per instruction and nothing
        // else when disabled.

        /// <summary>
        /// Start address of the instruction currently executing - the "trapping P". Distinct
        /// from regs.PC, which has already advanced to the next instruction by the time the
        /// current one runs.
        /// </summary>
        private uint _currentInstructionAddress;

        /// <summary>
        /// The address of the instruction that is running: what P was when it was fetched.
        /// </summary>
        internal uint CurrentInstructionAddress => _currentInstructionAddress;

        /// <summary>
        /// Says whether this machine has the instruction code.
        /// </summary>
        /// <param name="opcode">
        /// The instruction code.
        /// </param>
        /// <returns>
        /// False for CES=: (FE56) and CAS=: (FE57) on the ND-5000. Its microprogram has other routines for them (STORCES at 001146B
        /// and STORCAS at 001150B of MICRO-5800-A30) which have not been read to the end, so there the code is answered as an
        /// illegal instruction code, as before.
        /// </returns>
        internal bool IsInThisMachine(int opcode)
        {
            return Generation == Servicer.Nd500Generation.ND500 || (opcode != 0xFE56 && opcode != 0xFE57);
        }

        /// <summary>
        /// Number of instruction addresses kept in the history ring. A power of two so the index
        /// wraps with a mask instead of a modulo. 64 is enough to see the control transfer that
        /// led into a fault plus the routine it came from, and costs 256 bytes.
        /// </summary>
        private const int RECENT_INSTRUCTION_COUNT = 64;

        /// <summary>Mask matching <see cref="RECENT_INSTRUCTION_COUNT"/>.</summary>
        private const int RECENT_INSTRUCTION_MASK = RECENT_INSTRUCTION_COUNT - 1;

        /// <summary>
        /// Ring of the last <see cref="RECENT_INSTRUCTION_COUNT"/> instruction start addresses,
        /// oldest-to-newest once wrapped. Written unconditionally in the execute path - see the
        /// note there for why this is always on.
        /// </summary>
        private readonly uint[] _recentInstructionAddresses = new uint[RECENT_INSTRUCTION_COUNT];

        /// <summary>Write cursor into <see cref="_recentInstructionAddresses"/>.</summary>
        private int _recentInstructionIndex;

        /// <summary>
        /// The instruction addresses executed most recently, NEWEST FIRST. Entry 0 is the
        /// instruction that was executing when this was called (the same value as P1 during a
        /// trap), entry 1 the one before it, and so on.
        /// <para>
        /// This is the "how did we get here" that a trap report cannot give you. When a fatal
        /// trap blames an address, the interesting question is almost always which instruction
        /// transferred control to it - and that is entry 1 or 2 here.
        /// </para>
        /// </summary>
        /// <param name="count">
        /// How many entries to return. Clamped to <see cref="RECENT_INSTRUCTION_COUNT"/>.
        /// Addresses never executed are not included, so a freshly started CPU returns fewer.
        /// </param>
        public uint[] GetRecentInstructionAddresses(int count = RECENT_INSTRUCTION_COUNT)
        {
            if (count > RECENT_INSTRUCTION_COUNT) { count = RECENT_INSTRUCTION_COUNT; }
            if (count < 0) { count = 0; }

            // Walk backwards from the newest entry. _recentInstructionIndex points at the slot
            // that will be written NEXT, so the newest entry is the one before it.
            uint[] result = new uint[count];
            int produced = 0;
            for (int i = 0; i < count; i++)
            {
                int slot = (_recentInstructionIndex - 1 - i) & RECENT_INSTRUCTION_MASK;
                if (_recentInstructionAddresses[slot] == 0 && produced == 0 && i > 0)
                {
                    // Ring not full yet - stop rather than report zeroes as executed addresses.
                    break;
                }
                result[produced++] = _recentInstructionAddresses[slot];
            }

            if (produced == count) { return result; }

            uint[] trimmed = new uint[produced];
            Array.Copy(result, trimmed, produced);
            return trimmed;
        }

        /// <summary>
        /// Virtual addresses at which to dump the current stack frame, from env
        /// <c>ND500_FRAMEPROBE</c> (comma-separated, hex with 0x or plain decimal). Null - and
        /// therefore free - unless the variable is set.
        /// </summary>
        /// <remarks>
        /// Added 2026-08-03 for the 5SWAP investigation. The swapper routine at
        /// VA 0x0800111A (octal 1000010432) reaches its swap-in read with b.24 holding
        /// 0x08029074 - a full address where a 0-31 PHYSICAL SEGMENT NUMBER belongs - and b.30
        /// zero. Neither is written in the routine, so both arrive from the caller; the two
        /// call sites build a five-field record through b.10. What is NOT established is
        /// whether the caller's record field and the callee's b.24 are the same storage, i.e.
        /// whether the value is already wrong at the caller or is being mangled crossing the
        /// call. This probe prints both sides at once so that question is measured rather than
        /// assumed - guessing the parameter convention is how earlier passes went wrong.
        /// </remarks>
        private uint[] _frameProbeAddresses;

        private uint[] _traceAddr;      // instruction start address
        private ushort[] _traceOp;      // opcode

        // B-relative byte offsets whose words are captured on every RECORDED trace row, from
        // ND500_ITRACE_FRAMEWORDS (comma-separated hex, e.g. "1C,20"). Null - and therefore free -
        // unless the variable is set. See the capture site in TraceOpenEntry for why this exists
        // rather than a data watchpoint.
        private uint[] _traceFrameWordOffsets;
        private uint[][] _traceFrameWords;

        // True only between TraceOpenEntry actually opening a row and TraceSetOpcode filling it.
        // Without it a filtered-out instruction (P-window, arm, freeze, keep-first) writes its
        // opcode into the last row a RECORDED instruction owns - see TraceSetOpcode for the
        // measurement where that faked a CPU defect.
        private bool _traceEntryOpen;
        private uint[] _traceB;         // B register at retire (the usual null-base suspect)
        private uint[] _traceR;         // R register at retire
        private uint[] _traceI1;        // I1 = the disassembly's "w1" - the first call parameter
        // I2 = "w2". Added 2026-08-26 for NC-A06: its DIV4 at 0x0802BD1C divides by operand 2,
        // which the trap decode reports as mode=REGISTER reg=2 - and that register reads ZERO.
        // Recording only I1 meant the ring could show the instructions AROUND the divide but
        // not the value that made it trap, which is the single thing being asked.
        private uint[] _traceI2;        // I2 = the disassembly's "w2"

        /// <summary>
        /// When non-zero, recording STOPS permanently the first time this instruction address
        /// is reached, leaving the ring holding the instructions that led UP TO it.
        /// </summary>
        /// <remarks>
        /// A ring records the last N instructions, so it always ends at the crash - useless for
        /// a question about something that happened EARLY, like which value a startup routine
        /// was handed. The obvious fix is a bigger ring, but a large ring destabilised this
        /// harness (see the note where the depth is set). Freezing at a chosen address answers
        /// the same question at the proven depth: point it at the callee's entry and the ring
        /// keeps its caller's argument setup.
        /// </remarks>
        public uint TraceFreezeAtAddress { get; set; }

        /// <summary>Low bound of the instruction-trace P window (2026-09-02); only
        /// instructions with P in [<see cref="TraceWindowLow"/>, <see cref="TraceWindowHigh"/>]
        /// are recorded. Default Low &gt; High = window off, record everything.</summary>
        public uint TraceWindowLow { get; set; } = 0xFFFFFFFF;

        /// <summary>High bound of the instruction-trace P window (see <see cref="TraceWindowLow"/>).</summary>
        public uint TraceWindowHigh { get; set; }

        /// <summary>When true, the trace stops recording once the ring fills, keeping
        /// the FIRST N (windowed) instructions instead of the last N (2026-09-02).
        /// The divergence hunt needs the loader's FIRST instructions to find where
        /// two lanes split, and a long run's keep-last ring holds only its tail.</summary>
        public bool TraceKeepFirst { get; set; }

        /// <summary>
        /// ARM-AT-Nth (2026-09-10, rung-18 diff harness): when <see cref="TraceArmAtAddress"/> is
        /// non-zero the ring records NOTHING until that PC has been reached <see cref="TraceArmNth"/>
        /// times, then records from there. This lets the macro ring start at the SAME iteration as the
        /// microword trace (run703 armed at the 60th fn-0xA), so the two windows begin at a common
        /// point and the forward first-divergence diff aligns. Zero (default) = armed immediately.
        /// </summary>
        public uint TraceArmAtAddress { get; set; }

        /// <summary>Which hit of <see cref="TraceArmAtAddress"/> arms the ring (1 = the first). See it.</summary>
        public int TraceArmNth { get; set; } = 1;

        /// <summary>Hits of <see cref="TraceArmAtAddress"/> seen so far; the ring arms when this reaches <see cref="TraceArmNth"/>.</summary>
        private int _traceArmSeen;

        /// <summary>True once the arm condition is met (or immediately when <see cref="TraceArmAtAddress"/> is 0).</summary>
        private bool _traceArmed;

        /// <summary>
        /// Instruction addresses whose DECODED OPERANDS should be dumped, once each, into the
        /// watch log. Null (the default) means the probe never fires.
        /// </summary>
        /// <remarks>
        /// WHY: hand-decoding an ND-500 operand from the addressing-mode range table is NOT the
        /// same as running the decoder, and MEASURED 2026-08-26 it gets it wrong. I read
        /// `09 f5 16` at 0x0802BD19 as `w2 := [W1+0x16]` = 0x10002016, and a watchpoint on that
        /// cell recorded every access to it and showed that instruction NEVER touches it. This
        /// prints what the decoder ACTUALLY produced - mode, base, register, displacement,
        /// effective address - so the question is answered by the component instead of by me.
        /// </remarks>
        public uint[] OperandProbeAddresses { get; set; }
        private readonly System.Collections.Generic.HashSet<uint> _operandProbeFired = new System.Collections.Generic.HashSet<uint>();

        /// <summary>True once <see cref="TraceFreezeAtAddress"/> has been reached.</summary>
        public bool TraceFrozen { get; private set; }

        /// <summary>
        /// Freeze the trace ring immediately, from somewhere other than the
        /// address check - used by the data-value trigger (see
        /// <see cref="TraceFreezeOnDataValue"/>) so the ring ends ON the read
        /// that produced a wanted value rather than at an address chosen in
        /// advance. Harmless if tracing is off or already frozen.
        /// </summary>
        internal void FreezeTraceNow()
        {
            TraceFrozen = true;
        }
        private int _traceNext;         // next slot to write
        private int _traceCount;        // entries written, saturating at capacity

        /// <summary>
        /// Number of retired instructions to keep, or 0 to disable tracing (the default).
        /// Setting a positive value allocates the ring once and clears any previous contents.
        /// </summary>
        public int InstructionTraceDepth
        {
            get => _traceAddr == null ? 0 : _traceAddr.Length;
            set
            {
                if (value <= 0)
                {
                    _traceAddr = null; _traceOp = null; _traceB = null; _traceR = null;
                    _traceI1 = null;
                    _traceI2 = null;
                    _traceFrameWordOffsets = null; _traceFrameWords = null;
                    _traceNext = 0; _traceCount = 0;
                    return;
                }
                _traceAddr = new uint[value];
                _traceOp = new ushort[value];
                _traceB = new uint[value];
                _traceR = new uint[value];
                _traceI1 = new uint[value];
                _traceI2 = new uint[value];
                ConfigureTraceFrameWords(value);
                _traceNext = 0; _traceCount = 0;
            }
        }

        /// <summary>
        /// Parses <c>ND500_ITRACE_FRAMEWORDS</c> (comma-separated HEX byte offsets from B, e.g.
        /// "1C,20") and allocates one column per offset. Off - and free - when unset.
        /// </summary>
        /// <param name="depth">Ring capacity, so the columns match the other trace arrays.</param>
        private void ConfigureTraceFrameWords(int depth)
        {
            string raw = Environment.GetEnvironmentVariable("ND500_ITRACE_FRAMEWORDS");
            if (string.IsNullOrWhiteSpace(raw))
            {
                _traceFrameWordOffsets = null; _traceFrameWords = null;
                return;
            }
            string[] parts = raw.Split(',');
            int n = 0;
            uint[] offs = new uint[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t.Substring(2);
                if (t.Length == 0) continue;
                if (uint.TryParse(t, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out uint v))
                    offs[n++] = v;
            }
            if (n == 0)
            {
                _traceFrameWordOffsets = null; _traceFrameWords = null;
                return;
            }
            uint[] kept = new uint[n];
            Array.Copy(offs, kept, n);
            _traceFrameWordOffsets = kept;
            _traceFrameWords = new uint[n][];
            for (int i = 0; i < n; i++) _traceFrameWords[i] = new uint[depth];
        }

        /// <summary>
        /// Renders the trace ring oldest-first, or a note when tracing is off or nothing ran.
        /// </summary>
        public string DumpInstructionTrace()
        {
            if (_traceAddr == null)
                return "(instruction tracing is off - set InstructionTraceDepth)";
            if (_traceCount == 0)
                return "(instruction trace is empty - nothing retired)";

            int cap = _traceAddr.Length;
            int start = _traceCount < cap ? 0 : _traceNext;   // oldest entry
            var sb = new System.Text.StringBuilder();
            sb.Append($"last {_traceCount} retired instructions (oldest first)"
                    + (TraceFrozen ? $", FROZEN on reaching 0x{TraceFreezeAtAddress:X8}" : "")
                    + ":\n");
            for (int i = 0; i < _traceCount; i++)
            {
                int k = (start + i) % cap;
                sb.Append($"  #{i,-4} P=0x{_traceAddr[k]:X8} "
                        + (_traceOp[k] == 0xFFFF ? "op=<FAULTED IN FETCH/DECODE> " : $"op=0x{_traceOp[k]:X4} ")
                        + $"B=0x{_traceB[k]:X8} R=0x{_traceR[k]:X8} W1=0x{_traceI1[k]:X8} W2=0x{_traceI2[k]:X8}");
                if (_traceFrameWordOffsets != null)
                {
                    for (int f = 0; f < _traceFrameWordOffsets.Length; f++)
                    {
                        sb.Append($" b.0x{_traceFrameWordOffsets[f]:X}=0x{_traceFrameWords[f][k]:X8}");
                    }
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Opens a trace entry for the instruction about to be fetched, with its opcode marked
        /// unknown until <see cref="TraceSetOpcode"/> confirms the fetch decoded one.
        /// </summary>
        /// <remarks>
        /// An entry whose opcode stays 0xFFFF is an instruction that faulted during fetch or
        /// operand decode - which is a finding, not a gap.
        /// </remarks>
        /// <summary>
        /// Parse <c>ND500_FRAMEPROBE</c> once. Call before the run starts; a null result means
        /// the probe is off and <see cref="ProbeFrameIfRequested"/> is never reached.
        /// </summary>
        public void ConfigureFrameProbeFromEnvironment()
        {
            string raw = Environment.GetEnvironmentVariable("ND500_FRAMEPROBE");
            if (string.IsNullOrWhiteSpace(raw))
            {
                _frameProbeAddresses = null;
                return;
            }

            string[] parts = raw.Split(',');
            // Deliberately a plain array and a linear scan below: the probe list is one or two
            // entries, and a HashSet lookup per instruction would cost more than the compare.
            uint[] parsed = new uint[parts.Length];
            int n = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim();
                if (s.Length == 0) continue;
                bool hex = s.StartsWith("0x") || s.StartsWith("0X");
                if (uint.TryParse(hex ? s.Substring(2) : s,
                                  hex ? System.Globalization.NumberStyles.HexNumber
                                      : System.Globalization.NumberStyles.Integer,
                                  System.Globalization.CultureInfo.InvariantCulture, out uint v))
                {
                    parsed[n++] = v;
                }
            }
            if (n == 0) { _frameProbeAddresses = null; return; }
            uint[] result = new uint[n];
            Array.Copy(parsed, result, n);
            _frameProbeAddresses = result;
            Logger.Log($"[ND-500] FRAMEPROBE armed at {n} address(es) from ND500_FRAMEPROBE='{raw}'",
                Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Dump the current frame when execution reaches a probed address. Prints the ND-500
        /// registers that carry parameters, the frame words around B, and - because the swapper
        /// passes its arguments in a record reached through <c>b.10</c> - that record too.
        /// </summary>
        /// <remarks>
        /// Offsets are printed with the disassembly's own <c>b.NN</c> names, which are OCTAL byte
        /// offsets from B (proven by a measured operand: <c>b.24</c> with B=0x08024420 resolved to
        /// ea=0x08024434 = B + 0o24). Reads go through DumpVirtualWords, which never traps - a
        /// diagnostic must not perturb the fault it is diagnosing.
        /// </remarks>
        private void ProbeFrameIfRequested(uint instructionPC)
        {
            uint[] probes = _frameProbeAddresses;
            bool hit = false;
            for (int i = 0; i < probes.Length; i++)
            {
                if (probes[i] == instructionPC) { hit = true; break; }
            }
            if (!hit) return;

            var sb = new System.Text.StringBuilder(512);
            sb.Append($"[ND-500 FRAMEPROBE] PC=0x{instructionPC:X8} (octal {Convert.ToString(instructionPC, 8)}) ")
              .Append($"B=0x{regs.B:X8} R=0x{regs.R:X8} L=0x{regs.L:X8}\n")
              .Append($"  I1=0x{regs.I1:X8} I2=0x{regs.I2:X8} I3=0x{regs.I3:X8} I4=0x{regs.I4:X8}")
              .Append("   (RPHS/WPHS: I1=count I2=domain addr I3=segment offset I4=SEGMENT NUMBER)\n")
              .Append("  frame at B (b.0 .. b.134 octal):\n")
              // 24 words, not 16. The swapper's segment id lives in b.120 octal
              // (= byte 80 = word 20), so a 16-word dump stopped just short of the
              // one field that says WHICH segment a probed site was working on.
              .Append(DumpVirtualWords(regs.B, 24));

            // b.10 = B + 8 bytes. Both swapper call sites build their argument record through it,
            // so if it holds a pointer the record is what the caller actually passed.
            if (TryTranslateDataForInspection(regs.B + 8, out uint recPtrPa))
            {
                uint recPtr = ReadPhysical32(recPtrPa);
                sb.Append($"  b.10 = 0x{recPtr:X8}  -> record (r.0 .. r.54 octal):\n")
                  .Append(recPtr != 0 ? DumpVirtualWords(recPtr, 12) : "  (null - no record)\n");
            }
            else
            {
                sb.Append("  b.10 UNMAPPED\n");
            }

            Logger.Log(sb.ToString(), Logger.LogLevel.Machine);
            Console.WriteLine(sb.ToString());
        }

        private void TraceOpenEntry(uint instructionPC)
        {
            // Every path out of this method that does NOT open a slot must leave this false,
            // or TraceSetOpcode will write this instruction's opcode into somebody else's row.
            // See the field's own comment for the measurement that this cost.
            _traceEntryOpen = false;

            if (_traceAddr == null || TraceFrozen)
                return;

            // Freeze BEFORE recording, so the ring ends on the instruction before the target -
            // the caller's last act, which is what set up the argument.
            if (TraceFreezeAtAddress != 0 && instructionPC == TraceFreezeAtAddress)
            {
                TraceFrozen = true;
                return;
            }

            // ARM-AT-Nth: hold recording until TraceArmAtAddress is reached TraceArmNth times, so the
            // macro window starts at the same iteration as the microword's (rung-18 diff harness). The
            // arming instruction ITSELF is recorded (it is the common start point both engines share).
            if (TraceArmAtAddress != 0 && !_traceArmed)
            {
                if (instructionPC == TraceArmAtAddress && ++_traceArmSeen >= TraceArmNth)
                    _traceArmed = true;
                else
                    return;
            }

            // P-WINDOW (2026-09-02): when armed, record ONLY instructions whose P is inside
            // [TraceWindowLow, TraceWindowHigh]. Combined with a deep ring this keeps EVERY
            // visit to a code region across the whole run - the instrument for "which path
            // did this lane take through 0xB001D4xx", where an unwindowed ring holds only the
            // tail of a long run. Off (Low > High) records every instruction as before.
            if (TraceWindowLow <= TraceWindowHigh
                && (instructionPC < TraceWindowLow || instructionPC > TraceWindowHigh))
            {
                return;
            }

            // KEEP-FIRST (2026-09-02): freeze once the ring is full, so it holds the
            // FIRST N recorded instructions - the loader's start, where two lanes
            // still agree, is what the divergence hunt reads back.
            if (TraceKeepFirst && _traceCount >= _traceAddr.Length)
            {
                TraceFrozen = true;
                return;
            }

            int slot = _traceNext;
            _traceEntryOpen = true;    // this instruction owns the row TraceSetOpcode will fill
            _traceAddr[slot] = instructionPC;
            _traceOp[slot] = 0xFFFF;   // "did not survive fetch/decode" until proven otherwise
            _traceB[slot] = regs.B;
            _traceR[slot] = regs.R;
            // I1 is "w1" in the swapper disassembly and carries the first call parameter -
            // VERIFIED: at the SWPFATAL call I1 read 0x81, exactly the error code the caller
            // loaded with "w1 := b.54".
            _traceI1[slot] = regs.I1;
            _traceI2[slot] = regs.I2;
            // FRAME WORDS (ND500_ITRACE_FRAMEWORDS=1C,20): the locals a loop's bound check reads.
            // Captured HERE, once per RECORDED instruction, because the trace is usually
            // P-windowed to a few hundred rows - a data watchpoint on the same cell costs an entry
            // on EVERY access instead, and B-relative locals live on the stack, which every call
            // in the program touches. Measured 2026-09-20: watching one such cell (0xB0002218)
            // produced so much logging that LINKER never reached its banner and the run timed out,
            // so the measurement was void rather than merely noisy.
            // Reads go through the INSPECTION path, never the normal one: a probe that faults
            // would change the run it is trying to observe (probe-must-not-use-the-normal-path).
            if (_traceFrameWordOffsets != null)
            {
                for (int f = 0; f < _traceFrameWordOffsets.Length; f++)
                {
                    uint v = 0;
                    if (TryTranslateDataForInspection(regs.B + _traceFrameWordOffsets[f], out uint pa))
                        v = ReadPhysical32(pa);
                    _traceFrameWords[f][slot] = v;
                }
            }
            _traceNext = slot + 1 == _traceAddr.Length ? 0 : slot + 1;
            if (_traceCount < _traceAddr.Length)
                _traceCount++;
        }

        /// <summary>
        /// Fills in the opcode on the entry THIS instruction opened - and on nothing else.
        ///
        /// <para>The <c>_traceEntryOpen</c> guard is the whole point. TraceOpenEntry declines to
        /// open a row for an instruction the P-window (or the arm / freeze / keep-first gates)
        /// filters out, but this method used to write "the most recently opened slot"
        /// unconditionally. So the first instruction to run OUTSIDE the window stamped its
        /// opcode over the last row INSIDE it.</para>
        ///
        /// <para>MEASURED 2026-09-20, T1.8: a windowed trace of LINKER's scan loop reported
        /// op=0x00C3 (`call`) at 0xB00242E5 on the eleven page-faulting visits and op=0x000C
        /// (`:=`) on every other visit - the same address decoding two ways, which reads
        /// exactly like a fault-restart fetch defect and was written up as one. It was this
        /// instrument: when the load faulted, execution left the window, and the next
        /// instruction's opcode landed in the faulting row. The CPU was never wrong.</para>
        /// </summary>
        private void TraceSetOpcode(ushort opcode)
        {
            if (_traceAddr == null || TraceFrozen || !_traceEntryOpen)
                return;
            int slot = _traceNext == 0 ? _traceAddr.Length - 1 : _traceNext - 1;
            _traceOp[slot] = opcode;
        }

        /// <summary>
        /// Tick one clock cycle in the CPU - unsafe version that can throw CPUException
        /// </summary>
        private void TickCpuUnsafe()
        {
            // A process the bridge has just made active takes a trap that is already pending and
            // enabled BEFORE this instruction is fetched (ND-05.009.4, status register, PRT: "as
            // soon as it becomes active the trap will occur"). Must stay above the read of
            // regs.PC below: when a handler is entered, regs.PC is the handler's ENTT and that is
            // the instruction this step executes. See TakePendingTrapAtActivation in
            // CpuND500.Trap.cs. One volatile read per step when nothing is armed.
            if (System.Threading.Volatile.Read(ref _activationTrapCheckArmed) != 0
                && TakePendingTrapAtActivation())
            {
                return;
            }

            // DE, or an enabled BPT, DR, STO or STU, that is already on in the status is taken here, so that both addresses name an instruction
            // that has not run. The handler starts with the next step.
            if (TakePendingBeforeTrap())
            {
                return;
            }

            // Fetch instruction from current PC - save this BEFORE execution
            // This is the address that will be passed to trap handlers for retry
            uint instructionPC = regs.PC;

            // From a CALL to the end of its entry instruction is one instruction for the traps: the address is that of the CALL.
            bool waitsForEntry = PendingCallReturnAddress != 0;
            uint trappingP = InsideCall() ? PendingCallAnchor : instructionPC;
            _trapDelivered = false;
            try
            {
                StepInstruction(instructionPC, waitsForEntry, trappingP);
            }
            finally
            {
                _insideStep = false;
                _dataChecksOn = false;
            }
        }

        /// <summary>
        /// Fetches and carries out one instruction, and looks for the traps it gives at its end.
        /// </summary>
        /// <param name="instructionPC">
        /// Its address.
        /// </param>
        /// <param name="waitsForEntry">
        /// True when a CALL waits for its entry instruction, which this one is to be.
        /// </param>
        /// <param name="trappingP">
        /// The address that a trap at its end names.
        /// </param>
        private void StepInstruction(uint instructionPC, bool waitsForEntry, uint trappingP)
        {

            // Clear the sticky per-instruction abort flag before fetch/decode. It only reflects
            // the instruction we are ABOUT to run. Mirrors nd500x cpu.c:139 (cleared at the top of
            // the step, before fetch/decode). See CpuND500.Trap.cs InstructionAborted.
            ClearInstructionAborted();

            // Open the trace entry BEFORE the fetch. On the ND-500 the fetch also decodes the
            // instruction's operands, so a bad operand address faults HERE - before anything
            // downstream runs. Recording after the fetch would silently omit the one
            // instruction a post-mortem is looking for: the trace would end on its
            // predecessor and look as though execution simply stopped.
            // MEASURED 2026-07-27: the SINTRAN swapper's stop at P=0x0800913B was invisible
            // for exactly this reason. B and R are sampled here, as the operand computation
            // used them.
            TraceOpenEntry(instructionPC);

            // Remember where THIS instruction starts. ExecuteDecodedInstruction advances PC
            // before the instruction runs, so regs.PC is the NEXT instruction's address for
            // the whole of execution - including when a memory access traps. Reporting a trap
            // against regs.PC therefore blames the following instruction.
            // The architecture keeps the two apart deliberately: the context block has BOTH a
            // "Trapping P register" and a "Restart P register" (ND-05.017.01 Appendix A.1,
            // registers 0 and 1). This is the trapping P.
            _currentInstructionAddress = instructionPC;

            // INSTRUCTION HISTORY. One array store and one masked increment per instruction, no
            // allocation and no branch - cheap enough to leave on always.
            //
            // Why it exists: a fatal trap tells you WHERE the machine died but never HOW it got
            // there, and the fault that matters is usually a control transfer a few instructions
            // earlier. The 5SWAP hunt burned days on exactly that gap - the trap named an address
            // with no way to see what jumped to it. RecentInstructionAddresses closes it.
            _recentInstructionAddresses[_recentInstructionIndex] = instructionPC;
            _recentInstructionIndex = (_recentInstructionIndex + 1) & RECENT_INSTRUCTION_MASK;

            // FRAME PROBE - off unless ND500_FRAMEPROBE names addresses, and then it costs one
            // null check per instruction. See ProbeFrameIfRequested for what it prints and why.
            if (_frameProbeAddresses != null)
            {
                ProbeFrameIfRequested(instructionPC);
            }

            StartOfInstruction(waitsForEntry);
            regs.fetchedInstructionRef = FetchInstruction(regs.PC);
            FetchedInstruction fi = regs.fetchedInstruction;

            if (fi == null)
            {
                // ALWAYS report fetch failure
                string reason = $"Failed to fetch instruction at PC={Numeric.Num2Str(instructionPC)}";
                Console.WriteLine($"[ND-500] FETCH FAILED: {reason}");
                TrapIllegalInstruction(instructionPC, reason);
                return;
            }

            // The fetch above already succeeded, so fill in the opcode on the entry that was
            // opened before it. See TraceOpenEntry for why the entry is opened that early.
            TraceSetOpcode(fi.OpCode);

            // A fault raised during FETCH / operand-DECODE (the ND-500 fetch also decodes operand
            // effective addresses, which translate and can page-fault) has ALREADY vectored regs.PC
            // at the trap handler via InvokeTrapHandler. Executing the half-decoded instruction now
            // would re-advance PC (ExecuteDecodedInstruction does regs.PC += TotalLength) and DESTROY
            // that handler vector - the instruction silently resumes in the middle of a page it does
            // not have. Abort instead; the instruction re-executes after the kernel pages it in.
            // Mirrors nd500x cpu.c:484 (if (cpu->instr_aborted) return true;).
            if (InstructionAborted)
                return;

            NoteFetch(instructionPC, fi.TotalLength);

            // Execute the decoded instruction (this advances PC).
            //
            // THE ABORT UNWIND. A memory access that faults inside the handler throws, and the
            // instruction stops HERE - it does not run on and commit a result computed from the
            // zero a faulted read hands back. Same outcome as the post-fetch guard a few lines
            // above, extended from decode-time faults to execution-time ones.
            //
            // The real machine's behaviour, measured on CONT-STORE-10611
            // (DivideOnFaultedOperandTests): a DIV whose divisor read page-faults answers TRAPN
            // 46B, writes no quotient, and sets BOTH the trapping and restart P to the DIV itself,
            // so the instruction re-executes once the page is in. Continuing the instruction is
            // what produced our spurious DZ at 0xB001C78D.
            // ARMED ONLY HERE. The throw is scoped to instruction execution instead of being on
            // for every faulted access, because ReadVirtualMemory/WriteVirtualMemory have callers
            // that are NOT instructions and have no frame that could catch it: the instruction
            // FETCH above (its faults are handled by the post-fetch guard, not by unwinding),
            // Servicer/Nd500CpuProcessBridge (the ND-100 reading ND-500 memory), CpuND500.Loader,
            // MMUConfiguration, and the trap-vector fetches inside RaiseTrap. An exception
            // escaping into any of those would stop the whole machine rather than one instruction.
            _insideInstructionExecution = true;
            try
            {
                ExecuteDecodedInstruction(fi);
            }
            catch (Nd500InstructionAbortException)
            {
                // Return, exactly as the post-fetch guard does: regs.PC has already been vectored
                // at the handler (or left at the restart point), and CheckPendingTraps must NOT
                // run - delivering an end-of-instruction ignorable trap for an instruction that
                // never completed would report a fault the hardware never raises.
                return;
            }
            finally
            {
                // Runs on the normal path AND on the catch's return, so the flag can never be
                // left set and arm the throw for a later non-instruction access.
                _insideInstructionExecution = false;
            }

            _dataChecksOn = false;

            // An instruction that did not complete has no end: see the catch above.
            if (InstructionAborted)
            {
                return;
            }

            // DT: has this SOLO region outstayed its welcome? Checked BEFORE the
            // ignorable traps because a timeout is non-ignorable and outranks them -
            // and because CheckPendingTraps now returns immediately while PSD is set,
            // so nothing else would ever end a runaway region. Both are looked at in
            // EndOfInstruction, after the conditions the hardware finds by itself.
            // Pass the ORIGINAL instruction PC so RETT can retry the instruction
            EndOfInstruction(trappingP, instructionPC, waitsForEntry && PendingCallReturnAddress == 0);
        }

        /// <summary>
        /// Execute a decoded instruction
        /// </summary>
        /// <param name="fi">Fetched and decoded instruction</param>
        private void ExecuteDecodedInstruction(FetchedInstruction fi)
        {
            if (fi == null)
            {
                // This should not happen, but report it if it does
                StopCpuWithReason(StopMode.CRASHED, "ExecuteDecodedInstruction called with null instruction", regs.PC);
                return;
            }

            // Save the instruction start address BEFORE incrementing PC
            uint instructionAddress = fi.StartAddress;

            // OPERAND PROBE - dump what the DECODER built, once per address.
            if (OperandProbeAddresses != null && fi.Instruction != null)
            {
                for (int pi = 0; pi < OperandProbeAddresses.Length; pi++)
                {
                    if (OperandProbeAddresses[pi] != instructionAddress) continue;
                    if (!_operandProbeFired.Add(instructionAddress)) break;
                    var osb = new System.Text.StringBuilder(192);
                    osb.Append("OPERANDS @0x").Append(instructionAddress.ToString("X8"))
                       .Append(" op=0x").Append(fi.OpCode.ToString("X4"))
                       .Append(' ').Append(fi.Mnemonic)
                       .Append(" type=").Append(fi.DataType).Append('/').Append(fi.DataWidth)
                       .Append(" ops=").Append(fi.OperandCount);
                    if (fi.Operands != null)
                    {
                        for (int k = 0; k < fi.Operands.Length; k++)
                        {
                            var dop = fi.Operands[k];
                            if (dop == null) continue;
                            osb.Append(" | [").Append(k).Append("] mode=").Append(dop.Mode)
                               .Append(" base=").Append(dop.BaseReg)
                               .Append(" reg=").Append(dop.RegisterNumber)
                               .Append(" disp=").Append(dop.Displacement)
                               .Append(dop.NeedsMemoryRead ? " MEM" : " REG")
                               .Append(" ea=0x").Append(dop.EffectiveAddress.ToString("X8"));
                            if (dop.IsIndirect) osb.Append(" INDIRECT");
                        }
                    }
                    osb.Append("  regs: W1=0x").Append(regs.I1.ToString("X8"))
                       .Append(" W2=0x").Append(regs.I2.ToString("X8"))
                       .Append(" B=0x").Append(regs.B.ToString("X8"))
                       .Append(" R=0x").Append(regs.R.ToString("X8"));
                    WatchLog(osb.ToString());
                    break;
                }
            }

            // Increment PC to point after instruction (ND-500 uses byte addressing)
            regs.PC += fi.TotalLength;

            // Check if instruction was successfully decoded
            if (fi.Instruction == null)
            {
                // Opcodes the manual lists and PLANC-500 G writes, whose operation is not known
                // well enough to run (nd-lang docs/BUGS.md P33): stop by name, no IIC trap.
                string notBuilt = NotBuiltReason((int)fi.OpCode);
                if (notBuilt != null)
                {
                    StopCpuWithReason(StopMode.CRASHED, $"instruction not built: {notBuilt} (nd-lang BUGS.md P33)", instructionAddress);
                    return;
                }

                // ALWAYS report unknown opcode - this is a serious error
                string reason = $"Unknown/unimplemented opcode: 0x{fi.OpCode:X4} at address {Numeric.Num2Str(instructionAddress)}";
                Console.WriteLine($"[ND-500] ILLEGAL INSTRUCTION: {reason}");
                TrapIllegalInstruction(instructionAddress, reason);
                return;
            }

            // TODO: Check for privileged instructions (requires PIA status bit check)
            // if (fi.Instruction.Priv && !regs.ST.PIA)
            // {
            //     TrapIllegalInstruction(instructionAddress, $"Privileged instruction: {fi.Mnemonic}");
            //     return;
            // }

            // Execute the instruction
            if (fi.Instruction.Execute != null)
            {
                // The base class here takes a trace event and hands it to the attached tracer.
                bool trace = TraceActive;
                CpuTraceEvent traceEvent = default;
                if (trace)
                {
                    traceEvent = new CpuTraceEvent(instructionAddress, (uint)fi.OpCode, (byte)fi.TotalLength, fi.Instruction.Flags, this);
                    TraceInstruction(in traceEvent, CpuTraceStage.BeforeExecution);
                }
                ResetReplacedStatus(fi.Instruction.ReplacedStatus);
                try
                {
                    fi.Instruction.Execute.Invoke();
                    _replacedStatus = 0;
                }
                catch (CPUException)
                {
                    // Non-ignorable/fatal traps (ISE, IOS, XSE, PV, PGF, ...) abort the
                    // instruction mid-execution. Hardware leaves PC pointing at the
                    // faulting instruction (not the already-advanced PC) so a trap
                    // handler (or RETT) can retry it. Restore PC before propagating.
                    regs.PC = instructionAddress;
                    throw;
                }
                if (trace) TraceInstruction(in traceEvent, CpuTraceStage.AfterExecution);
            }
            else
            {
                // No execution handler - ALWAYS report this, it's a bug in the emulator
                string reason = $"Instruction '{fi.Mnemonic}' (opcode 0x{fi.OpCode:X4}) has no Execute handler";
                Console.WriteLine($"[ND-500] UNIMPLEMENTED INSTRUCTION @PC:{Numeric.Num2Str(instructionAddress)}");
                Console.WriteLine($"         {reason}");
                Console.WriteLine($"         The instruction is defined but not implemented.");

                // Also log it
                Logger.Log($"[ND-500] UNIMPLEMENTED: {reason} @PC:{Numeric.Num2Str(instructionAddress)}", Logger.LogLevel.Error);

                // Stop execution - can't continue with unimplemented instruction
                // Use the actual instruction address, not the incremented PC
                StopCpuWithReason(StopMode.CRASHED, reason, instructionAddress);
            }
        }
    }
}
