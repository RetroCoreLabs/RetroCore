//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.CPU.ND500.Configuration;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 Trap System Implementation
    /// Based on ND-500 Reference Manual Chapter 6 - THE TRAP SYSTEM
    ///
    /// Trap categories:
    /// - Ignorable: May be disabled, no effect on program execution (IVO, DZ, FU, FO, BO, tracing, addressing)
    /// - Non-ignorable: Require handling, propagated to mother domain if not handled (XSE, IIC, IOS, ISE, PV)
    /// - Fatal: Make execution impossible, reported to I/O processor (THM, PGF, PWF, PRF, HF)
    /// </summary>
    public partial class CpuND500 : CpuBase
    {
        /// <summary>
        /// Trap conditions enumeration matching ND-500 status register bit positions
        /// Reference: ND-500 Reference Manual, Chapter 6.5
        /// </summary>
        [Flags]
        public enum TrapCondition : ulong
        {
            None = 0,

            // === DATA STATUS BITS (Ignorable traps) ===
            /// <summary>Integer Overflow (Bit 9) - Ignorable</summary>
            /// <remarks>
            /// Distinct from IVO. ND-05.009.4 6.5.3.1 reserves IVO for operand
            /// values outside the legal range (bit field, call subroutine);
            /// arithmetic overflow is this bit. NDIX arms bit 11 and not bit 9,
            /// so reporting overflow as IVO delivered a trap the guest expects
            /// to ignore.
            /// </remarks>
            O = 1ul << 9,
            /// <summary>Invalid Operation (Bit 11) - Ignorable</summary>
            IVO = 1ul << 11,
            /// <summary>Divide by Zero (Bit 12) - Ignorable</summary>
            DZ = 1ul << 12,
            /// <summary>Floating Underflow (Bit 13) - Ignorable</summary>
            FU = 1ul << 13,
            /// <summary>Floating Overflow (Bit 14) - Ignorable</summary>
            FO = 1ul << 14,
            /// <summary>BCD Overflow (Bit 15) - Ignorable</summary>
            BO = 1ul << 15,

            // === TRACING STATUS BITS (Ignorable traps) ===
            /// <summary>Illegal Operand Value (Bit 16) - Ignorable</summary>
            IOV = 1ul << 16,
            /// <summary>Single Instruction Trap (Bit 17) - Ignorable</summary>
            SIT = 1ul << 17,
            /// <summary>Branch Trap (Bit 18) - Ignorable</summary>
            BT = 1ul << 18,
            /// <summary>Call Trap (Bit 19) - Ignorable</summary>
            CT = 1ul << 19,
            /// <summary>Breakpoint Instruction Trap (Bit 20) - Ignorable</summary>
            BPT = 1ul << 20,

            // === INSTRUCTION/OPERAND REFERENCE (Ignorable traps) ===
            /// <summary>Address Trap Fetch (Bit 21) - Ignorable</summary>
            ATF = 1ul << 21,
            /// <summary>Address Trap Read (Bit 22) - Ignorable</summary>
            ATR = 1ul << 22,
            /// <summary>Address Trap Write (Bit 23) - Ignorable</summary>
            ATW = 1ul << 23,
            /// <summary>Address Zero Access (Bit 24) - Ignorable</summary>
            AZ = 1ul << 24,
            /// <summary>Descriptor Range (Bit 25) - Ignorable</summary>
            DR = 1ul << 25,
            /// <summary>Illegal Index (Bit 26) - Ignorable</summary>
            IX = 1ul << 26,
            /// <summary>Stack Overflow (Bit 27) - Ignorable</summary>
            STO = 1ul << 27,
            /// <summary>Stack Underflow (Bit 28) - Ignorable</summary>
            STU = 1ul << 28,

            // === MISCELLANEOUS ===
            /// <summary>Programmed Trap (Bit 29) - Ignorable</summary>
            PRT = 1ul << 29,
            /// <summary>Disable Process Switch Timeout (Bit 30) - NON-IGNORABLE</summary>
            DT = 1ul << 30,
            /// <summary>Disable Process Switch Error (Bit 31) - NON-IGNORABLE</summary>
            DE = 1ul << 31,

            // === NON-IGNORABLE TRAPS ===
            /// <summary>Index Scaling Error (Bit 32) - NON-IGNORABLE</summary>
            XSE = 1ul << 32,
            /// <summary>Illegal Instruction Code (Bit 33) - NON-IGNORABLE</summary>
            IIC = 1ul << 33,
            /// <summary>Illegal Operand Specifier (Bit 34) - NON-IGNORABLE</summary>
            IOS = 1ul << 34,
            /// <summary>Instruction Sequence Error (Bit 35) - NON-IGNORABLE</summary>
            ISE = 1ul << 35,
            /// <summary>Protect Violation (Bit 36) - NON-IGNORABLE</summary>
            PV = 1ul << 36,

            // === FATAL TRAPS ===
            /// <summary>Trap Handler Missing (Bit 37) - FATAL</summary>
            THM = 1ul << 37,
            /// <summary>Page Fault (Bit 38) - FATAL</summary>
            PGF = 1ul << 38,
            /// <summary>Power Failure (Bit 39) - FATAL</summary>
            PWF = 1ul << 39,
            /// <summary>Processor Fault (Bit 40) - FATAL</summary>
            PRF = 1ul << 40,
            /// <summary>Hardware Fault (Bit 41) - FATAL</summary>
            HF = 1ul << 41
        }

        /// <summary>
        /// Trap category for classification
        /// </summary>
        public enum TrapCategory
        {
            /// <summary>May be disabled, no effect if not enabled</summary>
            Ignorable,
            /// <summary>Requires handling, propagated to mother domain</summary>
            NonIgnorable,
            /// <summary>Makes execution impossible, reported to I/O processor</summary>
            Fatal
        }

        /// <summary>
        /// Mask for all ignorable trap conditions
        /// </summary>
        private const ulong IgnorableTrapMask =
            (ulong)(TrapCondition.O | TrapCondition.IVO | TrapCondition.DZ | TrapCondition.FU | TrapCondition.FO | TrapCondition.BO |
            TrapCondition.IOV | TrapCondition.SIT | TrapCondition.BT | TrapCondition.CT | TrapCondition.BPT |
            TrapCondition.ATF | TrapCondition.ATR | TrapCondition.ATW | TrapCondition.AZ | TrapCondition.DR |
            TrapCondition.IX | TrapCondition.STO | TrapCondition.STU | TrapCondition.PRT);

        /// <summary>
        /// Mask for all non-ignorable trap conditions
        /// </summary>
        /// <remarks>
        /// DT and DE belong here (ND-05.009.4, 6.1: bits 30 to 36), but they do not stop an instruction: DT is found at the end of one, DE before one.
        /// </remarks>
        private const ulong NonIgnorableTrapMask =
            (ulong)(TrapCondition.DT | TrapCondition.DE | TrapCondition.XSE | TrapCondition.IIC | TrapCondition.IOS |
            TrapCondition.ISE | TrapCondition.PV);

        /// <summary>
        /// The traps that interrupt the microprogram within an instruction, bits 32 to 41: the instruction has no end.
        /// </summary>
        private const ulong InterruptTrapMask =
            (ulong)(TrapCondition.XSE | TrapCondition.IIC | TrapCondition.IOS |
            TrapCondition.ISE | TrapCondition.PV) | FatalTrapMask;

        /// <summary>
        /// Mask for all fatal trap conditions
        /// </summary>
        private const ulong FatalTrapMask =
            (ulong)(TrapCondition.THM | TrapCondition.PGF | TrapCondition.PWF |
            TrapCondition.PRF | TrapCondition.HF);

        /// <summary>
        /// Mask of the traps handled AFTER the instruction (ND-05.009.4 Table 10, "Status bits
        /// survey", page 80; the timing rule itself is on page 79), as the microprograms have them.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Every trap is classified Before (B), During (D) or After (A). For an AFTER-class trap
        /// the instruction runs to completion - its results ARE stored - and the saved P register
        /// in the trap frame (arg2 at B+24, what RETT returns to) points to the NEXT instruction.
        /// The Trapping P (arg1 at B+20) still names the instruction that trapped.
        /// For Before/During traps the instruction is retried, so arg1 == arg2.
        /// </para>
        /// <para>
        /// After: O(9), IVO(11), DZ(12), FU(13), FO(14), BO(15), IOV(16), SIT(17), BT(18),
        /// CT(19), ATF(21), ATR(22), ATW(23), AZ(24), IX(26), PRT(29), DT(30), PWF(39).
        /// Before: BPT(20), DR(25), STO(27), STU(28), DE(31), XSE(32), IIC(33), IOS(34), ISE(35), PV(36),
        /// THM(37), PGF(38), PRF(40), HWF(41).
        /// </para>
        /// <para>
        /// The table of the manual has IX as "during", PRT as "before" and DE as "after". The microprograms do not: the group after an
        /// instruction is the constant 14573775000B, 65EFFA00H (ND-500 011052B, ND-5000 012620B), and the group before one is 23204000000B
        /// (011062B). Before and during make no difference to the handler: both addresses are the instruction.
        /// </para>
        /// <para>
        /// MEASURED 2026-07-29 (nd500x, ported here): LED hung forever re-entering its own IOV
        /// handler because arg2 was written as the trapping P, so RETT went straight back into
        /// the CHAIN that trapped. Same fix on the C side: TRAP_AFTER_MASK = 0x80C1EFFA00.
        /// </para>
        /// </remarks>
        private const ulong AfterTrapMask =
            (1ul << 9) | (1ul << 11) | (1ul << 12) | (1ul << 13) | (1ul << 14) | (1ul << 15) |
            (1ul << 16) | (1ul << 17) | (1ul << 18) | (1ul << 19) | (1ul << 21) | (1ul << 22) |
            (1ul << 23) | (1ul << 24) | (1ul << 26) | (1ul << 29) | (1ul << 30) | (1ul << 39);

        /// <summary>
        /// The address RETT must return to for a trap raised at <paramref name="trappingP"/>.
        /// After-class traps resume at the NEXT instruction (the trapping one completed);
        /// Before/During traps retry the trapping instruction.
        /// </summary>
        /// <param name="trapBit">Trap bit (1 &lt;&lt; trap number).</param>
        /// <param name="trappingP">Address of the instruction that trapped.</param>
        /// <returns>Trap frame arg2 (resume P).</returns>
        /// <remarks>
        /// regs.PC is already advanced past the trapping instruction here - ExecuteDecodedInstruction
        /// advances it before the instruction body runs (see TickCpuUnsafe), and CheckPendingTraps
        /// runs after the instruction has finished. So regs.PC IS the next instruction's address.
        /// </remarks>
        private uint ComputeResumePC(ulong trapBit, uint trappingP)
        {
            bool after = (trapBit & AfterTrapMask) != 0;
            uint resume = after ? regs.PC : trappingP;

            // RECORD THE DECISION, NOT ITS CONSEQUENCE. [diag 2026-08-29]
            //
            // MEASURED: on the LINKAGE-LOADER a `rett` resumed at 0xB0013E7B - the THIRD BYTE of the
            // four-byte `sha` at 0x13E79. Execution then decoded a byte of that instruction as an
            // opcode and manufactured an address the swapper refused as an illegal physical segment.
            // Entt's contract says this value is trappingP for Before/During traps and the NEXT
            // instruction for After, so for that sha it must be 0x13E79 or 0x13E7D. 0x13E7B is
            // start+2 - the PC after the two opcode bytes were consumed, i.e. MID-DECODE.
            //
            // BOTH INPUTS ARE KEPT, not just the answer. Recording only `resume` would leave "which
            // of the two was wrong" unanswerable, and the whole point is to separate a bad trappingP
            // from a regs.PC that is not yet the next instruction. RaiseTrap's own comment asserts
            // regs.PC "is the NEXT instruction's address for the whole of execution"; this ring is
            // what tests that assertion instead of trusting it.
            //
            // A RING, and it counts EVERY call including the ones it cannot store, because a
            // truncated ring that does not say so turns "not in the list" into a claim about the
            // machine rather than about the ring. Same failure the ND-5000 session hit three times
            // tonight: an instrument honest about what it measured and silent about what it missed.
            _resumeDecisions++;
            int slot = _resumeRingNext % _resumeRing.Length;
            _resumeRing[slot].Seq = _resumeDecisions;
            _resumeRing[slot].TrapBit = trapBit;
            _resumeRing[slot].After = after;
            _resumeRing[slot].TrappingP = trappingP;
            _resumeRing[slot].RegsPC = regs.PC;
            _resumeRing[slot].Resume = resume;
            _resumeRingNext++;

            return resume;
        }

        /// <summary>One ComputeResumePC decision, with BOTH inputs and the answer.</summary>
        private struct ResumeDecision
        {
            /// <summary>1-based call order; matches the total below so a gap is visible.</summary>
            public int Seq;
            /// <summary>The trap bit being raised.</summary>
            public ulong TrapBit;
            /// <summary>True when the After-class arm was taken (resume = regs.PC).</summary>
            public bool After;
            /// <summary>The trapping P input (instruction start, per Execute.cs).</summary>
            public uint TrappingP;
            /// <summary>regs.PC at the moment of the decision.</summary>
            public uint RegsPC;
            /// <summary>What ENTT will write into the frame.</summary>
            public uint Resume;
        }

        private readonly ResumeDecision[] _resumeRing = new ResumeDecision[64];
        private int _resumeRingNext;

        /// <summary>Total ComputeResumePC calls - the denominator the ring is checked against.</summary>
        private int _resumeDecisions;

        // ── ENTT / RETT BALANCE AND WHAT RETT ACTUALLY READ ──────────────────────────────────
        //
        // WHY (measured 2026-08-29): a `rett` at 0x1D29A resumed at 0xB0013E7B, mid-instruction,
        // yet ComputeResumePC ran only TWICE all run and produced 0xB0013D81 and 0xB0013E63 -
        // NEITHER of them that address. So RETT read a frame this path never wrote. The two ways
        // that happens are a frame base that is not one we built, and an ENTT/RETT imbalance where
        // RETT pops a frame nobody pushed.
        //
        // COUNT THE ATTEMPT, NOT JUST THE OUTCOME. Separate counters for entered, returned and
        // REFUSED, because a success-only counter cannot tell "never happened" from "happened and
        // was rejected" - and an imbalance is exactly the failure being looked for.

        /// <summary>ENTT frames built.</summary>
        public int TrapEntersCount;

        /// <summary>Frame base of the most recent ENTT.</summary>
        public uint LastEnterFrameBase;

        /// <summary>What ENTT WROTE at +20 and +24 - to compare against what RETT later READS.</summary>
        /// <remarks>
        /// ENTT ran twice and ComputeResumePC decided twice, and slot 1 (+20) matches those
        /// decisions exactly - so ENTT must also have written 0xB0013E63 at +24 for the second
        /// frame. RETT then read 0xB0013E7B there. Something changes that word between the two, and
        /// recording the WRITE as well as the READ is what turns that deduction into a measurement.
        /// </remarks>
        public uint LastEnterWroteAt20, LastEnterWroteAt24;

        /// <summary>
        /// Opt-in: ENTT arms the recording watchpoint on the arg2 slot (B+24) of the frame it
        /// has just built, so every later access to that exact word is recorded with its PC.
        /// </summary>
        /// <remarks>
        /// MEASURED 2026-08-29: ENTT wrote 0xB0013E63 at B+24 and RETT read 0xB0013E7B there, so
        /// a third party stores to that word while the handler runs. Arming it here rather than
        /// at a hardcoded address is deliberate - the frame base is whatever this run produced,
        /// and a watch fixed at last run's base would report ZERO hits and read as "nothing
        /// wrote it" instead of "the watch was pointed somewhere else".
        /// </remarks>
        public bool ArmTrapArg2Watch;

        /// <summary>RETT returns that ran to completion.</summary>
        public int TrapReturnsCount;

        /// <summary>RETT returns that ran while the domain was not inside a trap handler.</summary>
        public int TrapReturnsOutsideHandlerCount;

        /// <summary>One RETT, with the base it used and the raw word it found there.</summary>
        private struct TrapReturnRecord
        {
            /// <summary>1-based order among completed RETTs.</summary>
            public int Seq;
            /// <summary>regs.B at RETT - the frame base it trusted.</summary>
            public uint FrameBase;
            /// <summary>Raw 4 bytes at FrameBase+24, which our RETT treats as the resume PC.</summary>
            public uint ReadAtPlus24;
            /// <summary>Raw 4 bytes at FrameBase+20 - slot 1 by the carved microcode table.</summary>
            public uint ReadAtPlus20;
            /// <summary>Trap number the PCB believed it was returning from.</summary>
            public int TrapNumber;
        }

        private readonly TrapReturnRecord[] _trapReturnRing = new TrapReturnRecord[64];
        private int _trapReturnRingNext;

        /// <summary>Record one completed RETT. Called from the instruction, which has the reads.</summary>
        public void NoteTrapReturn(uint frameBase, uint atPlus20, uint atPlus24, int trapNumber)
        {
            TrapReturnsCount++;
            int slot = _trapReturnRingNext % _trapReturnRing.Length;
            _trapReturnRing[slot].Seq = TrapReturnsCount;
            _trapReturnRing[slot].FrameBase = frameBase;
            _trapReturnRing[slot].ReadAtPlus20 = atPlus20;
            _trapReturnRing[slot].ReadAtPlus24 = atPlus24;
            _trapReturnRing[slot].TrapNumber = trapNumber;
            _trapReturnRingNext++;
        }

        /// <summary>
        /// Renders ENTT/RETT balance and what each RETT read, newest last.
        /// </summary>
        /// <remarks>
        /// Prints BOTH candidate slots per return: +24, which our RETT uses, and +20, which the
        /// carved microcode table says is slot 1 (the PC). If a return resumed at neither, the
        /// frame is not one we built and the base is the thing to doubt.
        /// </remarks>
        public string DumpTrapReturns()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append("lastENTT wrote: B=0x").Append(LastEnterFrameBase.ToString("X8"))
              .Append(" +20=0x").Append(LastEnterWroteAt20.ToString("X8"))
              .Append(" +24=0x").Append(LastEnterWroteAt24.ToString("X8"))
              .Append(System.Environment.NewLine);
            sb.Append("ENTT=").Append(TrapEntersCount)
              .Append(" RETT=").Append(TrapReturnsCount)
              .Append(" RETT-outside-handler=").Append(TrapReturnsOutsideHandlerCount);
            if (TrapEntersCount != TrapReturnsCount)
                sb.Append("  <- IMBALANCE: a RETT with no matching ENTT pops a frame nobody built");
            sb.Append(System.Environment.NewLine);
            if (TrapReturnsCount == 0) { sb.Append("  (no RETT completed)"); return sb.ToString(); }

            bool wrapped = TrapReturnsCount > _trapReturnRing.Length;
            int shown = wrapped ? _trapReturnRing.Length : TrapReturnsCount;
            if (wrapped)
                sb.Append("  WRAPPED - first ").Append(TrapReturnsCount - _trapReturnRing.Length)
                  .Append(" dropped").Append(System.Environment.NewLine);
            int start = wrapped ? _trapReturnRingNext % _trapReturnRing.Length : 0;
            for (int i = 0; i < shown; i++)
            {
                TrapReturnRecord r = _trapReturnRing[(start + i) % _trapReturnRing.Length];
                sb.Append("  #").Append(r.Seq)
                  .Append(" trap=").Append(r.TrapNumber)
                  .Append(" B=0x").Append(r.FrameBase.ToString("X8"))
                  .Append("  +20(slot1)=0x").Append(r.ReadAtPlus20.ToString("X8"))
                  .Append("  +24(ours)=0x").Append(r.ReadAtPlus24.ToString("X8"))
                  .Append(System.Environment.NewLine);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Renders the resume-PC decisions, newest last, with the count it could not store.
        /// </summary>
        public string DumpResumeDecisions()
        {
            if (_resumeDecisions == 0) return "resume decisions: NONE - ComputeResumePC was never called.";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            bool wrapped = _resumeDecisions > _resumeRing.Length;
            int shown = wrapped ? _resumeRing.Length : _resumeDecisions;
            sb.Append("resume decisions: ").Append(shown).Append(" of ").Append(_resumeDecisions).Append(" shown");
            if (wrapped)
                sb.Append(" - WRAPPED, the first ").Append(_resumeDecisions - _resumeRing.Length)
                  .Append(" are GONE and absence from this list says nothing about them");
            sb.Append(System.Environment.NewLine);
            int start = wrapped ? _resumeRingNext % _resumeRing.Length : 0;
            for (int i = 0; i < shown; i++)
            {
                ResumeDecision d = _resumeRing[(start + i) % _resumeRing.Length];
                sb.Append("  #").Append(d.Seq)
                  .Append(d.After ? " AFTER  resume=regs.PC" : " BEFORE resume=trappingP")
                  .Append("  trappingP=0x").Append(d.TrappingP.ToString("X8"))
                  .Append("  regs.PC=0x").Append(d.RegsPC.ToString("X8"))
                  .Append("  -> resume=0x").Append(d.Resume.ToString("X8"))
                  .Append("  trapBit=0x").Append(d.TrapBit.ToString("X"))
                  .Append(System.Environment.NewLine);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Whether non-ignorable/fatal traps are DISPATCHED to the program's THA handler
        /// (true) instead of always halting the machine (false). Mirrors the nd500x
        /// ND500X_NO_TRAP_DISPATCH env switch: dispatch is ON unless the env var is set to a
        /// non-empty value that does not start with '0'. Cached once at type load.
        /// </summary>
        /// <remarks>
        /// WAS <c>static readonly</c> - frozen at type initialisation and therefore unsettable once
        /// anything had touched this type, and per-process where it is really per-CPU state. Now an
        /// instance field, settable through the <c>trap_dispatch</c> configuration key (see
        /// CpuND500.Config.cs). The ND500X_NO_TRAP_DISPATCH environment variable still works as a
        /// deprecated fallback with its original polarity.
        /// </remarks>
        private bool TrapDispatchEnabled = ResolveTrapDispatch();

        private static bool ResolveTrapDispatch()
        {
            // Enabled by default; ND500X_NO_TRAP_DISPATCH=1 (or any non-"0" value) restores the
            // legacy always-halt behavior. Matches nd500x cpu.c raise_trap.
            string e = LegacyEnvFallback.Get("ND500X_NO_TRAP_DISPATCH", "trap_dispatch");
            return string.IsNullOrEmpty(e) || e[0] == '0';
        }

        /// <summary>
        /// Whether a trap is dispatched to the guest's own handler instead of halting the machine.
        /// Set from the <c>trap_dispatch</c> configuration key.
        /// </summary>
        public bool TrapDispatch
        {
            get => TrapDispatchEnabled;
            set => TrapDispatchEnabled = value;
        }

        /// <summary>
        /// Get the category of a trap condition
        /// </summary>
        private TrapCategory GetTrapCategory(ulong trapBit)
        {
            if ((trapBit & FatalTrapMask) != 0)
                return TrapCategory.Fatal;
            if ((trapBit & NonIgnorableTrapMask) != 0)
                return TrapCategory.NonIgnorable;
            return TrapCategory.Ignorable;
        }

        /// <summary>
        /// Nesting depth of trap dispatch. Non-zero means we are already handling a trap, so a
        /// further trap is a DOUBLE FAULT and must not re-enter the dispatch path.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this exists</b></para>
        /// Dispatching a trap reads its handler address out of the Start Address Vector -
        /// GetTrapHandlerAddress does ReadVirtualMemory32(THA + trapNumber*4) - and that read is
        /// TRANSLATED. If the vector itself is unmapped, the read faults, which dispatches a
        /// trap, which reads the vector, which faults... Unbounded recursion, ending in a stack
        /// overflow that kills the process outright: no managed exception, so no catch block and
        /// no unhandled-exception handler runs, and every buffered diagnostic is lost.
        /// <para>
        /// MEASURED 2026-07-27: this is exactly how the octobus swapper run died once the process
        /// was started with a real context block. It was previously unreachable only because an
        /// unmapped physical-segment-table entry silently resolved to physical page 0 and
        /// returned data, so the vector read never faulted. Making a zero PST entry fault (which
        /// ND-05.009.4 section 4.3 requires) exposed it.
        /// </para>
        /// <para>
        /// A fault while taking a fault is a distinct fatal condition on real hardware, not a
        /// recursion. Modelled here as a hard stop carrying both trap descriptions, so the run
        /// ends with a diagnosis instead of a dead process.
        /// </para>
        /// </remarks>
        private int _trapDispatchDepth;

        /// <summary>
        /// Trap number whose THA vector fetch is currently in flight, or -1 when no vector fetch
        /// is open. Read only by the double-fault message.
        /// </summary>
        /// <remarks>
        /// WITHOUT THIS THE DOUBLE-FAULT MESSAGE NAMES THE WRONG TRAP. It reports the trap being
        /// RAISED (the inner one - almost always PGF, because the vector cell sits on an unmapped
        /// page), and that is not the trap the machine was trying to deliver. Two different traps,
        /// one message, and the interesting one was the one it did not print.
        /// </remarks>
        private int _vectorFetchTrapNumber = -1;

        /// <summary>
        /// True while <see cref="InvokeTrapHandler"/> fetches the handler's first instruction.
        /// </summary>
        /// <remarks>
        /// A page fault on that fetch is reported, never dispatched to a local handler from inside
        /// the dispatch that is already running (PGF is fatal, "always reported directly to the
        /// I/O processor", ND-05.009.4 p.65). Mirrors nd500x <c>trap_dispatch_pending</c> during
        /// its handler fetch (nd500x 96850d2).
        /// </remarks>
        private bool _handlerFetchInFlight;

        /// <summary>
        /// Description of the double fault that stopped the CPU, or null. Survives the stop so a
        /// harness can report WHY the run ended.
        /// </summary>
        public string LastDoubleFault { get; private set; }

        /// <summary>
        /// The most recent trap, with the CALLER'S OWN REASON TEXT. Set on every RaiseTrap,
        /// ignorable ones included. Read it next to the trap number: the number says which
        /// CLASS of fault, this says which check inside that class actually refused - the
        /// difference between "trap 43B somewhere" and a named instruction plus the operand
        /// rule it broke. Dozens of call sites can produce any one trap number.
        ///
        /// Never cleared. Like LastPageFault it is a LAST value, so pair it with the trap you
        /// are actually looking at rather than assuming it describes the current one - that
        /// exact mistake (a stale record read as evidence about a different trap) has been made
        /// twice on this lane already.
        /// </summary>
        public string LastTrapReason { get; private set; } = "(no trap yet)";

        /// <summary>Number of per-condition slots. TrapCondition is a bit enum; 64 covers it.</summary>
        /// <summary>
        /// DIAGNOSTIC: one line per <c>RaiseTrap</c> entry - condition, raw bits, computed slot
        /// index and whether the per-condition census will take it.
        /// </summary>
        /// <remarks>
        /// Exists because the census and the servicer's post counter disagreed and no amount of
        /// reading could reconcile them. Recorded at the TOP of the method so no later branch can
        /// make a raise invisible. [standoff 265]
        /// </remarks>
        public static readonly System.Collections.Generic.List<string> RaiseTrapEntryLog
            = new System.Collections.Generic.List<string>();

        private const int TrapConditionSlots = 64;
        private readonly string[] _trapReasonByCondition = new string[TrapConditionSlots];
        private readonly int[] _trapCountByCondition = new int[TrapConditionSlots];
        // FIRST/LAST EVENT STAMP PER CONDITION. Counts plus a "last" string cannot ORDER
        // two different traps, and order is what separates cause from coincidence: NC-A06
        // raises BOTH STO ("GETB: no heap blocks available") and DZ (divide by zero). If the
        // heap failure comes FIRST the divide is plausibly its consequence; if it comes after,
        // they are unrelated and chasing the heap would be a detour. Nd500EventClock is the
        // only clock that also orders these against the MON trail and the MPM trace.
        private readonly long[] _trapFirstSeqByCondition = new long[TrapConditionSlots];
        private readonly long[] _trapLastSeqByCondition = new long[TrapConditionSlots];

        /// <summary>
        /// When set, the instruction ring freezes the FIRST time this trap condition fires,
        /// so the ring ends ON the failing execution.
        /// </summary>
        /// <remarks>
        /// WHY AN EVENT AND NOT AN ADDRESS. TraceFreezeAtAddress stops recording the FIRST
        /// time an address is reached. MEASURED 2026-08-26 on NC-A06: freezing at the DIV4
        /// address 0x0802BD1C caught a pass where W2 held 0x10002000 - a perfectly good heap
        /// pointer - because that instruction runs many times and only ONE execution divides
        /// by zero. The ring answered honestly about the WRONG execution, which is worse than
        /// not answering: it looked like a contradiction in the machine rather than a
        /// mis-aimed instrument. Freeze on the CONDITION and the ring ends on the pass that
        /// actually failed.
        /// </remarks>
        public TrapCondition FreezeTraceOnTrap { get; set; }

        /// <summary>Bit index of a single-bit TrapCondition value, or -1 if it is not one bit.</summary>
        private static int TrapConditionBitIndex(ulong bit)
            => bit != 0 && (bit & (bit - 1)) == 0
                ? System.Numerics.BitOperations.TrailingZeroCount(bit)
                : -1;

        /// <summary>
        /// Every trap condition that fired at least once this run, with its count and the
        /// reason text from its LAST occurrence.
        /// </summary>
        /// <remarks>
        /// Read this instead of <see cref="LastTrapReason"/> when the condition of interest is
        /// RARE. On a demand-paged machine page faults swamp a single last-value slot, so a
        /// once-per-run divide-by-zero or protect violation is invisible there and present here.
        /// </remarks>
        public string TrapConditionReport()
        {
            var sb = new System.Text.StringBuilder(256);
            // "SO FAR", NOT "whole run". The old heading said (whole run) and that was the
            // false statement standoff 265/266 spent five rounds looking for in the COUNTER.
            // This report is emitted wherever its caller chooses; on the octobus harness that
            // was once, straight after `place-domain`, before the domain had executed an
            // instruction. It then printed "none" - true of the instant it was taken, and
            // flatly untrue of the words beside it. A counter cannot know when it is read, so
            // the heading must not claim to. [T5]
            sb.Append("TRAPS BY CONDITION (raised so far, at the moment this was read):");
            bool any = false;
            for (int i = 0; i < TrapConditionSlots; i++)
            {
                if (_trapCountByCondition[i] == 0) continue;
                any = true;
                sb.Append(nlSep).Append("    ").Append((TrapCondition)(1ul << i));
                sb.Append(" x").Append(_trapCountByCondition[i]);
                sb.Append(" first@[").Append(_trapFirstSeqByCondition[i])
                  .Append("] last@[").Append(_trapLastSeqByCondition[i]).Append(']');
                sb.Append("  last: ").Append(_trapReasonByCondition[i]);
            }
            // RAW SLOT 36 (PV) AND THE ARRAY IDENTITY, ALWAYS.
            //
            // Standoff 265/266: RaiseTrap logs cond=PV bit=36 willCount=True on the SAME object
            // hash this report is read from, there is no return or throw between that log line
            // and the increment, and the report still says "none". One of those statements is
            // false and a summary cannot say which. Printing the raw cell and the array's own
            // identity turns "none" from a verdict into data. [standoff 266]
            sb.Append("  [rawPV=").Append(_trapCountByCondition[36])
              .Append(" arr#").Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_trapCountByCondition))
              .Append(" self#").Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this))
              .Append(']');
            if (!any) sb.Append(" none");
            return sb.ToString();
        }

        // Report separator: one condition per line. Environment.NewLine rather than an
        // escaped literal, so no build-step quoting can break it again.
        private static readonly string nlSep = System.Environment.NewLine;

        /// <summary>
        /// Sticky per-instruction ABORT flag. Set by <see cref="RaiseTrap"/> whenever a
        /// NON-IGNORABLE or FATAL trap fires MID-instruction; cleared at the start of every
        /// macro-instruction (TickCpuUnsafe, before fetch/decode).
        /// </summary>
        /// <remarks>
        /// <para>
        /// On the ND-500 a memory access can page-fault at any point inside an instruction. The
        /// fault is dispatched SYNCHRONOUSLY from inside the access helper: InvokeTrapHandler
        /// installs the handler PC (regs.PC := handler), marks the domain InsideTrapHandler, clears
        /// OTE, and RETURNS. Control then flows back into the MIDDLE of the instruction body, which
        /// would otherwise carry on with the garbage read and COMMIT its result - including, fatally,
        /// overwriting the freshly installed handler PC (the JUMPG self-hosting bug).
        /// </para>
        /// <para>
        /// A plain "did a trap occur" test is INSUFFICIENT because the dispatch already cleared the
        /// live trap state - that is precisely why a sticky flag is needed. Instruction
        /// implementations MUST check this flag after any operand/memory access that can fault and
        /// ABORT before committing a destination, PC/P, L, or any register/memory result: the trap
        /// RESTARTS the instruction (page-in then re-execute), so any partial commit corrupts restart
        /// state.
        /// </para>
        /// <para>
        /// Mirrors nd500x <c>cpu->instr_aborted</c> exactly (cpu_protos.h:145-163;
        /// cpu.c:139 clear, cpu.c:484 post-fetch guard, cpu.c:1011 set for the
        /// TRAP_INTERRUPT_MASK = non-ignorable/fatal class only). IGNORABLE (arithmetic-class)
        /// traps are post-completion and do NOT set this flag - the instruction finishes its
        /// stores and the handler runs afterwards (see the ignorable branch of RaiseTrap).
        /// </para>
        /// </remarks>
        public bool InstructionAborted { get; private set; }

        /// <summary>
        /// Clears the sticky per-instruction abort flag. Called once at the start of each
        /// macro-instruction, immediately before fetch/decode. See <see cref="InstructionAborted"/>.
        /// </summary>
        internal void ClearInstructionAborted()
        {
            InstructionAborted = false;
        }

        /// <summary>
        /// MMU fault-information word (MMWHERE nibble, plus MMINST for an I-channel
        /// access) captured for the trap currently being dispatched. ENTT delivers it to
        /// the handler in the trap frame's AUX slot when <see cref="DeliverTrapFaultInfo"/>
        /// is set. See the MMWHERE/MMINST block in CpuND500.MMU.cs.
        /// </summary>
        internal uint TrapSavedInfo;

        /// <summary>
        /// Deliver the MMU fault-information word to the trap handler (trap frame AUX,
        /// B+12). OFF by default, and that default is load-bearing.
        ///
        /// Only a demand-paging kernel that reads cx_info wants this - NDIX does, and
        /// cannot service a page fault without it. SINTRAN does NOT: its trap frame
        /// expects the ND500 argument-count heading in that slot, and NC's code
        /// generator prints "[SINTRAN ERROR 132B]" and hangs if it finds fault
        /// information there. nd500x hit exactly that and gates the same write behind
        /// ND500X_MMU_GUEST_TABLES (see Entt.c, "ndix_regime"); RetroCore has no
        /// equivalent regime flag, so the gate is an explicit opt-in property.
        ///
        /// Leaving it false keeps SINTRAN/DOM behaviour byte-identical.
        /// </summary>
        public bool DeliverTrapFaultInfo { get; set; }

        /// <summary>
        /// Raise a trap condition in the ND-500 CPU
        /// This sets the status bit and checks if the trap is enabled
        /// For non-ignorable and fatal traps, throws CPUException immediately
        /// Reference: ND-500 Reference Manual, Chapter 6
        /// </summary>
        /// <param name="trap">The trap condition to raise</param>
        /// <param name="trapAddress">Address where trap occurred (usually PC)</param>
        /// <param name="dataAddress">Optional data address related to trap</param>
        /// <param name="description">Human-readable description of trap</param>
        /// <exception cref="CPUException">Thrown for non-ignorable and fatal traps</exception>
        public void RaiseTrap(TrapCondition trap, uint trapAddress = 0, uint dataAddress = 0, string description = "")
        {
            // The access that gave the trap may have been one to the alternative domain. The trap entry is not.
            _useAlternativeDomain = false;

            if (_trapDispatchDepth > 0)
            {
                // DOUBLE FAULT - a trap raised while dispatching a trap. Stop rather than recurse.
                // NAME BOTH TRAPS AND THE GATE THAT OPENED THE VECTOR READ.
                //
                // The old message named only the trap being RAISED, which is the inner one, and
                // then guessed at the cause in prose ("usually the trap vector itself is
                // unmapped"). Both halves were unhelpful in the one capture that mattered: the
                // inner trap is PGF every time (that IS what an unmapped vector cell produces),
                // and "usually" is not a measurement.
                //
                // What decides whether the vector is read AT ALL is the local-trap-enable gate a
                // few hundred lines below - microcode 011034-011037: (OTE | MTE), bits 31/30
                // forced on, bits 8..0 forced off, ANDed with the pending trap bit. If that gate
                // says no, the trap is REPORTED to the ND-100 instead and no vector is touched.
                // So the enable mask is the input that decides between "SINTRAN gets asked for
                // the page" and "we crash reading a vector SINTRAN never installed", and until it
                // is printed the transcript cannot tell those apart.
                //
                // OTE/MTE ARE PRINTED RAW, NOT AS A VERDICT. StartProcessFromContextBlock does
                // not load them (it reads ctx 0x00-0x60 and there is no trap-enable slot in it),
                // and the classic store's own context save/load chain at 010363-010457 has no TE
                // slot either - so whatever is in these registers at a double fault was left
                // there by something earlier. Printing the number lets a reader see that;
                // printing a conclusion would hide it.
                ulong enableMask = ((ulong)regs.OTE2 << 32) | regs.OTE1;
                enableMask |= ((ulong)regs.MTE2 << 32) | regs.MTE1;
                string vectorFor = _vectorFetchTrapNumber >= 0
                    ? $"trap {_vectorFetchTrapNumber} (0o{Convert.ToString(_vectorFetchTrapNumber, 8)})"
                    : "(no vector fetch open - the nesting came from somewhere else)";
                LastDoubleFault =
                    $"DOUBLE FAULT: {trap} at PC=0x{trapAddress:X8} addr=0x{dataAddress:X8} "
                    + $"({description}) raised while fetching the THA vector for {vectorFor}. "
                    + $"THA=0x{regs.THA:X8}, "
                    + $"OTE=0x{regs.OTE2:X8}{regs.OTE1:X8} MTE=0x{regs.MTE2:X8}{regs.MTE1:X8} "
                    + $"(local-trap-enable mask 0x{enableMask:X16}), "
                    + $"CAD={regs.CAD} CED={regs.CED}, "
                    + $"last page fault = {LastPageFault ?? "(none)"}";
                Logger.Log($"ND-500: {LastDoubleFault}", Logger.LogLevel.Error);
                // STOP THE SAME WAY EVERY OTHER STOP PATH DOES.
                //
                // This arm used to do a bare `regs.stopMode |= StopMode.CRASHED; return;`, which
                // made the double fault the ONE stop class that never says why it stopped -
                // everywhere, not just in one harness. StopCpuWithReason records LastStopReason
                // and LastFaultingPC and emits the "[ND-500] CPU STOPPED ... Reason:" pair; the
                // bare assignment emitted nothing, and the only account of the failure went to
                // Logger at Error level.
                //
                // NOTHING FROM Logger REACHES THE TEST HARNESSES OR RetroCore's stdout - Error is
                // NOT special, proven by presence test. So a double fault presented as a CPU that
                // had crashed for no stated reason, which is also exactly what a concurrent-build
                // collision looks like from outside (no managed exception, no dump, no reason).
                // Two independent producers of one signature, and this one was self-inflicted.
                //
                // MEASURED 2026-08-28: LINKAGE-LOAD-H02 ends stopMode=CRASHED with 32 page-fault
                // attempts against 31 posted records - the 32nd raised while the 31st was still
                // dispatching - and NO stop reason appeared anywhere in a 1.1 MB capture.
                //
                // stopMode is unchanged by this: StopCpuWithReason ORs the same flag.
                StopCpuWithReason(StopMode.CRASHED, LastDoubleFault, trapAddress);
                return;
            }

            // THE ADDRESS THE TRAP NAMES. Every trap that stops its instruction names that instruction, or the CALL when the instruction is
            // the entry instruction of one, whatever the caller gives: the callers have regs.PC, which is the next instruction already.
            // A trap that is raised while no instruction runs keeps the address it is given.
            bool stopsInstruction = ((ulong)trap & (InterruptTrapMask | BeforeIgnorableMask)) != 0;
            bool insideCall = stopsInstruction && InsideCall();
            if (stopsInstruction && _insideStep)
            {
                trapAddress = insideCall ? PendingCallAnchor : _currentInstructionAddress;
            }

            // KEEP THE REASON. Every RaiseTrap caller passes a description saying WHICH check
            // refused - "ADD2 expects 2 operands", "AXI requires floating-point register" and
            // so on - and until now it was used only in the double-fault message and then
            // thrown away. So a real program dying on trap 43B (instruction sequence error)
            // gave us a PC and nothing else, while dozens of call sites could have produced it.
            //
            // MEASURED 2026-08-26: CONVERT-DOM-A03 stopped with "INSTRUCTION SEQUENCE ERROR at
            // program address 1 116456B" and our own trap line said "TRAP 43B pc=0x08009D2E" -
            // the same address in octal and hex, agreeing, and neither of them saying what was
            // wrong with the instruction. The information existed at the moment of the trap and
            // was discarded one line later.
            ulong trapBitForIndex = (ulong)trap;

            // EVERY RaiseTrap ENTRY, unconditionally. [standoff 264/265]
            //
            // The per-condition census reports "none" for a whole run in which the servicer
            // posted a 44B (=PV, bit 36) trap - and 44B is produced by GetTrapNumber(trap) a few
            // hundred lines BELOW this point, inside this same method. Every explanation
            // reachable by reading has been eliminated: same CPU instance (hashes printed and
            // identical), PV's bit is in range of the 64 slots, no caller passes a combined
            // condition, nothing clears the array, the report is emitted after the post, and the
            // double-fault early return skips the sink as well as the census.
            //
            // So the remaining question is empirical: does RaiseTrap actually run, with what
            // condition, and is the count taken. This records that at the top of the method,
            // before any branch can skip it.
            // CAP HIGH ENOUGH THAT ABSENCE MEANS ABSENCE.
            //
            // At 64 this log filled with ignorable STO entries in the first seconds of an octobus
            // run and then recorded nothing, so "there is no page fault at 0x0800823F" was a fact
            // about the cap and not about the machine - and the entry that would settle where a
            // context save got its restart address is at the END of the run, which a
            // keep-the-first cap is guaranteed to lose. Same shape as the control-store trace that
            // stopped before the load it existed to observe.
            // The log is static and every ND-5000 CPU has a thread of its own: an unguarded
            // List.Add from two of them at once corrupts the list or throws in a CPU thread.
            lock (RaiseTrapEntryLog)
            if (RaiseTrapEntryLog.Count < 4096)
            {
                int dbgBit = TrapConditionBitIndex(trapBitForIndex);
                RaiseTrapEntryLog.Add(
                    // THE IDENTITY OF THE CPU THAT ACTUALLY RAISED IT.
                    //
                    // This log is STATIC; the census array is PER-INSTANCE. Section 264 "proved"
                    // one instance by printing cpu# and servicerCpu# - but BOTH were computed
                    // from the same _att.Cpu reference, so the comparison was vacuous and tested
                    // nothing. Captured here, at the raise, it is the real thing. [standoff 265]
                    $"RaiseTrap onCpu#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this)}"
                    + $" cond={trap} raw=0x{trapBitForIndex:X16} bit={dbgBit}"
                    + $" willCount={((uint)dbgBit < (uint)TrapConditionSlots)}"
                    + $" pc=0x{trapAddress:X8} addr=0x{dataAddress:X8}"
                    // THE DESCRIPTION IS THE ONLY THING THAT NAMES THE INSTRUCTION. Eight
                    // different sites raise STO - ENTS, ENTSN, ENTM, ENTB, GETB (twice), INIT -
                    // and the condition, the PC and the address are identical for all of them.
                    // Measured in run270: an STO at 0x08008E0F could not be attributed at all,
                    // and the choice between "stack limits never loaded" and "heap exhausted"
                    // is the whole diagnosis. LastTrapReason carries it and is immediately
                    // overwritten by the next page fault; this log does not. [standoff 270]
                    + (string.IsNullOrEmpty(description) ? "" : $" : {description}"));
            }

            LastTrapReason = "TRAP " + trap + " pc=0x" + trapAddress.ToString("X8")
                + " addr=0x" + dataAddress.ToString("X8")
                + (string.IsNullOrEmpty(description) ? "" : " : " + description);

            // AND KEEP IT PER CONDITION, because a single LAST value is not enough.
            //
            // MEASURED 2026-08-26, the first time LastTrapReason was read on a real run: both
            // CAT-CAT5-B06 and PLANC-500-G00 reported a PAGE FAULT as the last trap, while the
            // thing being investigated was a DIVIDE BY ZERO that had happened earlier and been
            // overwritten. A demand-paged machine takes page faults constantly, so ANY
            // single-slot "last trap" is a page fault almost all of the time and the rare
            // condition you actually want is always the one that got clobbered.
            //
            // Per-condition slots cost one array and answer the question that matters: DID
            // this condition ever fire, and what did it say the LAST time. Same discipline as
            // the per-site abort-guard counters - an aggregate that cannot name WHICH is worse
            // than no aggregate, because it answers confidently.
            {
                int bit = TrapConditionBitIndex(trapBitForIndex);
                if ((uint)bit < (uint)TrapConditionSlots)
                {
                    _trapReasonByCondition[bit] = LastTrapReason;
                    if (_trapCountByCondition[bit] == 0)
                        _trapFirstSeqByCondition[bit] = Nd500EventClock.Peek();
                    _trapLastSeqByCondition[bit] = Nd500EventClock.Peek();
                    if (_trapCountByCondition[bit] < int.MaxValue) _trapCountByCondition[bit]++;
                    // freeze the ring ON the failing execution, not at an address chosen in advance
                    if (FreezeTraceOnTrap != 0 && (trapBitForIndex & (ulong)FreezeTraceOnTrap) != 0)
                        FreezeTraceNow();
                }
            }

            ulong trapBit = (ulong)trap;

            // Latch P1 = the TRAPPING P: the instruction that actually failed.
            //
            // Callers pass regs.PC as trapAddress, but the fetch advances PC (and decodes the
            // operands) before the instruction runs, so regs.PC is the NEXT instruction's address
            // for the whole of execution - including when a memory access traps. Reporting a trap
            // against regs.PC therefore blames the following instruction.
            // _currentInstructionAddress is the start of the instruction being executed
            // (CpuND500.Execute.cs), which is precisely what the hardware calls the trapping P.
            //
            // Real machines expose both: ND-05.017.01 ch.6 STEP 2 has the engineer read P and P1,
            // annotating P1 as "<Failing instruction>"; the context block carries them as
            // "Trapping P register" and "Restart P register" (Appendix A.1, registers 0 and 1).
            // Set on EVERY trap, including ignorable ones, so a handler that inspects P1 sees the
            // instruction it was entered for rather than a stale value from an earlier trap.
            regs.P1 = _currentInstructionAddress;

            // A FAULT TAKEN INSIDE A CALL IS REPORTED AGAINST THE CALL, NOT THE INSTRUCTION.
            //
            // This is the microcode's rule, not a convenience: the fault collector at
            // 011211B/011212B falls into 011075B/011076B, which compute
            //     DP := (AM#37 == 0) ? AM#36 : P
            // and 011243B writes that P into the trap record. AM#37 zero means "in a call"
            // (002346B) and AM#36 is the anchor. Neither register is in the context save/load
            // tables (010362B-010457B), so neither survives a process switch - baking the
            // anchor into the RECORD is how the hardware makes a restart work at all.
            //
            // For every trap that stops the instruction, not only for a page fault: the same words
            // serve them all, and a stack overflow found by the ENTS is the one a program meets
            // (ND-500 012425B, ND-5000 012643B to 012651B). AbandonInstruction puts L back and
            // forgets the call, so that the CALL can be done again from the start.
            //
            // MEASURED (CONVERT-DOM-A03, 2026-08-26): the ENTM at 0x08009D21 faulted on its own
            // operand, the swapper ran in between and cleared our shared interlock, and the
            // retried ENTM raised "ENTM must follow CALL". Full account on PendingCallAnchor.
            if (insideCall)
            {
                regs.P1 = PendingCallAnchor;
            }

            // Set the status bit for this trap condition
            ulong currentStatus = regs.ST.ReadBits();
            currentStatus |= trapBit;
            regs.ST.WriteBits(currentStatus);

            // Determine trap category
            TrapCategory category = GetTrapCategory(trapBit);

            // DE: a non-ignorable or fatal trap taken while the process switch is
            // disabled sets Disable-process-switch ERROR alongside it. Ch.6.5.4: "if a
            // trap condition occurs when the process switch is disabled ... a disable
            // process switch error trap condition"; ch.16.1 says the same of SOLO.
            //
            // ALONGSIDE, not instead of: the status bit records that the fault happened
            // where the machine could not afford to switch, and a kernel enabling DE is
            // asking to be told that a solo region - a context switch, an interrupt
            // entry - touched an unmapped page. The ND-5000 control store does exactly
            // this at DEL_TRAP 012540-012542: test bit 4 (PSD), and when set OR in bit
            // 31 (DE) before delivering.
            //
            // Guarded against re-entry: DE is itself non-ignorable, so raising it from
            // here without the check would recurse. Mirrors nd500x cpu.c:1266.
            if ((category == TrapCategory.NonIgnorable || category == TrapCategory.Fatal)
                && trap != TrapCondition.DE
                && trap != TrapCondition.DT
                && regs.ST.PSD)
            {
                regs.ST.DE = true;
                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                {
                    Logger.Log($"[ND-500] DE: non-ignorable trap {trap} at PC=0x{trapAddress:X8} "
                               + "while process switch disabled", Logger.LogLevel.CPU);
                }
            }

            // Log the trap
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Trap {trap} ({category}): {description} @PC:{Numeric.Num2Str(trapAddress)} Data:{Numeric.Num2Str(dataAddress)}",
                    Logger.LogLevel.CPU);
            }

            // Non-ignorable and fatal traps are DELIVERED TO THE PROGRAM via its THA vector.
            // They interrupt the microprogram within a machine instruction (similar to ND-100's
            // MPV, PF, II), but on the ND-500 a program installs handlers precisely to receive
            // them - NC sets THA[36]=PV handler 0x0802D817, and handlers for the whole 32-41
            // range.
            //
            // CORRECTED 2026-08-24: this used to end "OTE (Own Trap Enable) only gates
            // IGNORABLE traps; non-ignorable traps are always delivered when a handler
            // exists." The control store refutes that - trap entry ANDs the pending bits
            // with the LOCAL TRAP ENABLE REG at 011034-011037 and branches on the result at
            // 011064, for every class alike. See the gate below for the word-by-word read.
            if (category == TrapCategory.NonIgnorable || category == TrapCategory.Fatal)
            {
                // ABORT the current instruction. Mirrors nd500x cpu.c:1011
                // (if (trapBit & TRAP_INTERRUPT_MASK) cpu->instr_aborted = 1) - set for the
                // non-ignorable/fatal class whether the trap is DISPATCHED to a handler (control
                // returns into the middle of the instruction) or HALTS. Every mid-instruction
                // memory-access commit must check InstructionAborted and bail before storing.
                // See the InstructionAborted remarks.
                // Not for DT, which is found at the end of an instruction that is done, nor for
                // DE, which is found before one has started.
                if ((trapBit & InterruptTrapMask) != 0)
                {
                    AbandonInstruction();
                }

                _trapDelivered = true;
                ChooseClearedStatus(trapBit);

                // Ported 2026-07-14 from nd500x cpu.c raise_trap: dispatch the trap to the
                // program's handler when one is installed (THA != 0 and the THA[trap] slot is
                // non-zero) and we are NOT already inside a handler. The machine only HALTS when
                // there is NO handler (Trap Handler Missing) or when a fault occurs while ALREADY
                // inside a handler (a double fault - our single-level saved-trap state cannot
                // nest, and a nested non-ignorable trap is a genuine hard error).
                // Set env ND500X_NO_TRAP_DISPATCH=1 to restore the old always-halt behavior.
                byte currentDomain = (byte)regs.CAD;
                ProcessControlBlock pcb = GetPCB(currentDomain);

                // THE LOCAL-TRAP-ENABLE GATE (microcode 011034-011037 + 011064).
                //
                // The comment above claims "OTE only gates IGNORABLE traps; non-ignorable
                // traps are always delivered when a handler exists". The control store says
                // otherwise, and it is the authority. Trap entry builds an effective enable
                // mask BEFORE any vector is touched:
                //
                //   011034  AL#21 := TE                   ('D,TE = LOCAL TRAP ENABLE REG)
                //   011035  AL#21 |= 0xC0000000           bits 31,30 forced always-enabled
                //   011036  AL#21 &= 0xFFFFFE00           bits 8..0 forced NEVER local
                //   011037  AL#21 &= S1                   AND with the PENDING trap bits
                //   011064  COND,MZRO on AL#21: zero -> NEXT (011065), non-zero -> JMP 011122
                //
                // The ZERO leg (011065-011070) tests S2 and lands on 007570 / 007576, which
                // write 'D,TAG and 'D,IODOUT - the doorbell that REPORTS the trap to the
                // ND-100 - or on 007744, which is `JMP 7744` (park on itself). The NON-ZERO
                // leg (011122 -> 011232) does 'D,TRAPCLR and only there reaches the vector
                // read at 011622-011626 (DP := AL#7 + 4*trapnum ; MEM,RD1 ; PRF,START).
                //
                // So the machine reads THA ONLY for a locally-enabled trap. We read it for
                // every non-ignorable/fatal trap whenever THA != 0, and that is the bug:
                // SINTRAN installs no page-fault handler (it does demand paging itself), so
                // the vector cell sits on an unmapped page. Translating it faults, re-enters
                // RaiseTrap at depth 1, and becomes a DOUBLE FAULT - measured exactly that:
                //   "PGF at PC=0x08000004 addr=0x080016C0 raised while already dispatching
                //    a trap. THA=0x08001628"   and 0x08001628 + 4*46B == 0x080016C0.
                //
                // TE is our OTE (own) plus the MTE the DIT delegates - the same pair the
                // ignorable path already combines below.
                // REGISTERS ONLY - no DIT read here. 011034 takes TE from a REGISTER
                // ('A,XD,TE), and this gate runs BEFORE the _trapDispatchDepth guard below,
                // so a memory read placed here can itself fault and re-enter RaiseTrap
                // unguarded. Adding ReadDIT_MTE here did exactly that and swallowed the
                // trap (measured: the ENTS/RETT test stopped reaching its handler, PC=0).
                ulong localTrapEnable = ((ulong)regs.OTE2 << 32) | regs.OTE1;
                bool enabledByProgram;
                if (TrapEnablesAreInProcessBlock)
                {
                    // The ND-500 then looks at the own enable alone, also for 30 and 31 (011606B to 011622B):
                    // a trap that only the mother has enabled is reported with its own number.
                    enabledByProgram = (localTrapEnable & trapBit) != 0;
                }
                else
                {
                    localTrapEnable |= ((ulong)regs.MTE2 << 32) | regs.MTE1;
                    enabledByProgram = (localTrapEnable & trapBit) != 0;
                    localTrapEnable |= 0xC0000000ul;    // 011035: bits 31,30 always enabled
                }

                localTrapEnable &= ~0x1FFul;        // 011036: bits 8..0 never local
                bool locallyEnabled = (localTrapEnable & trapBit) != 0;

                // The trap may belong to the mother, and then it is her table and her handler. The flag of the handler is that of the domain that is
                // to handle it. When no domain up the chain does, it is reported.
                if (locallyEnabled && !_handlerFetchInFlight)
                {
                    locallyEnabled = SwitchToTrapHandlerDomain(trapBit);
                    currentDomain = (byte)regs.CAD;
                    pcb = GetPCB(currentDomain);
                }

                if (TrapDispatchEnabled && locallyEnabled && regs.THA != 0 && !pcb.InsideTrapHandler
                    && !_handlerFetchInFlight)
                {
                    int trapNumber = GetTrapNumber(trap);
                    // Guarded: fetching the vector TRANSLATES, so it can fault. _trapDispatchDepth
                    // turns a fault-while-faulting into a double fault instead of unbounded recursion.
                    uint handlerAddress;
                    _vectorFetchTrapNumber = trapNumber;
                    _trapDispatchDepth++;
                    try
                    {
                        handlerAddress = GetTrapHandlerAddress(currentDomain, trapNumber);
                    }
                    finally
                    {
                        _trapDispatchDepth--;
                        _vectorFetchTrapNumber = -1;
                    }
                    if (handlerAddress != 0)
                    {
                        // A handler is installed for this trap: deliver it and continue execution
                        // there. InvokeTrapHandler jumps to the ENTT handler at handlerAddress
                        // (and saves trapAddress so RETT can return to the trapping instruction).
                        if (InvokeTrapHandler(trapBit, trapAddress) == HandlerEntry.Missing)
                        {
                            ReportMissingHandler(trapBit, trapAddress);
                        }

                        StopInstructionHere(trap, dataAddress);
                        return;
                    }

                    // A place in the table that is zero, for a trap the program has enabled, is number 37. A
                    // trap that is always looked at but not enabled is reported with its own number below.
                    if (enabledByProgram)
                    {
                        ReportMissingHandler(trapBit, trapAddress);
                        StopInstructionHere(trap, dataAddress);
                        return;
                    }
                }

                LeaveHandlingDomain();
                ReportTrap(trap, trapAddress, ComputeResumePC(trapBit, trapAddress), dataAddress, description);
                StopInstructionHere(trap, dataAddress);
                return;
            }

            // An ignorable trap that is handled after the instruction only sets its status bit. The trap handler is called at the end of the instruction
            // if it is enabled. BPT, DR, STO and STU stop the instruction before it has written anything, when they are enabled.
            if ((trapBit & BeforeIgnorableMask) != 0 && IsIgnorableTrapEnabled(trapBit))
            {
                AbandonInstruction();
                DeliverIgnorableTrap(trapBit, trapAddress, dataAddress, description);
                StopInstructionHere(trap, dataAddress);
            }
        }

        /// <summary>
        /// Ends the instruction that is being carried out, after a trap that stops it has been given to a handler or reported.
        /// </summary>
        /// <param name="trap">
        /// The trap.
        /// </param>
        /// <param name="dataAddress">
        /// The data address that belongs to it.
        /// </param>
        /// <remarks>
        /// Without this the body of the instruction would go on: it would write its results and, for a jump or a call, put its own address over that of
        /// the handler. A memory access that fails does the same by itself, see <see cref="NoteUncaughtProtectionFault"/>, once it has noted the access.
        /// </remarks>
        private void StopInstructionHere(TrapCondition trap, uint dataAddress)
        {
            if (trap != TrapCondition.PGF && trap != TrapCondition.PV
                && UnwindOnAbortedAccess && _insideInstructionExecution && InstructionAborted && _trapDispatchDepth == 0)
            {
                throw new Nd500InstructionAbortException(dataAddress, false);
            }
        }

        /// <summary>
        /// Reports a trap that no handler of the program takes: to the ND-100 when there is one, otherwise the processor stops with an exception.
        /// </summary>
        /// <param name="trap">
        /// The trap.
        /// </param>
        /// <param name="trapAddress">
        /// The address it names.
        /// </param>
        /// <param name="restartP">
        /// The address where the process goes on.
        /// </param>
        /// <param name="dataAddress">
        /// The data address that belongs to it.
        /// </param>
        /// <param name="description">
        /// What happened.
        /// </param>
        /// <exception cref="CPUException">
        /// Thrown when no ND-100 takes the trap.
        /// </exception>
        private void ReportTrap(TrapCondition trap, uint trapAddress, uint restartP, uint dataAddress, string description)
        {
            {

                // T1 (architecture §3.1/§6): no local THA handler consumed the
                // trap. With a TrapSink attached, the trap becomes a STOP-TO-
                // ND-100 - the microcode's TRAP_GENx path: the sink writes the
                // trap stop record into the process's activation message and
                // answers it (N5STA:=3); the CPU parks awaiting a 25B 3TRACO
                // continue. The ST bit number IS the TRAPN vocabulary (PGF =
                // bit 38 = 46B, the page-fault number SINTRAN routes to the
                // swapper) - no mapping table needed.
                if (TrapSink != null)
                {
                    // PARK BEFORE THE SINK ANSWERS (bus R2-2, same reasoning as
                    // the MON hook): the answer + interrupt precede the park
                    // otherwise, and a fast 3TRACO could race the WAIT bit.
                    BeginStop();   // and the 3TRACO waits until this instruction has ended
                    SetStopMode(StopMode | StopMode.WAIT);
                    // The sink writes the trap stop record into the process's activation
                    // message (AnswerTrapStop -> WriteVirtualMemory). That write TRANSLATES,
                    // so if the message page is itself write-protected for the running process
                    // it faults, re-enters RaiseTrap, and the stack overflows (measured: a PV on
                    // a message write recursed until the host crashed). Guard the whole sink call
                    // with _trapDispatchDepth exactly like the handler-vector fetch above, so a
                    // fault-while-delivering-a-trap becomes a DOUBLE FAULT (stop) instead of
                    // unbounded recursion - the same architecture rule the halt path already
                    // states ("a fault occurs while ALREADY inside a handler is a double fault").
                    bool sinkTook;
                    _trapDispatchDepth++;
                    try
                    {
                        ReportedRestartP = restartP;
                        sinkTook = TrapSink.OnUnhandledTrap((ushort)GetTrapNumber(trap), trapAddress, dataAddress);
                    }
                    finally
                    {
                        ReportedRestartP = null;
                        _trapDispatchDepth--;
                        // The sink (bridge) reads the MMU fault latch (MmuFaultWhere/
                        // IsWrite/Psn) DURING the call to build the trap record's MMS
                        // status word - clear it here so it cannot leak into the NEXT
                        // trap's record (mirror of the handler path's consume+clear).
                        MmuFaultWhere = 0;
                        MmuFaultIsWrite = false;
                        MmuFaultPsn = 0;
                    }
                    if (sinkTook)
                    {
                        // WHO UN-PARKS US? The domain's first fetch page-faults (correct - demand
                        // paging), we park and report, and then a SECOND identical fault arrives
                        // with no SINTRAN message in between. The run loop honours StopMode.WAIT,
                        // so something cleared it. Log the mode right after the sink took the
                        // trap: still WAIT here means the clear happens later (a start/restart
                        // path re-arming the CPU), NONE here means the sink call itself did it.
                        Logger.Log($"[ND-500] trap sink took: stopMode={StopMode} P=0x{regs.P:X8}", Logger.LogLevel.CPU);
                        // P1 goes in the line too: this is the path a live SINTRAN trap takes, so
                        // it is the line an engineer reads when the machine stops. See the P/P1
                        // note in the halt path below.
                        Logger.Log($"[ND-500] Trap {trap} (TRAPN {Convert.ToString(GetTrapNumber(trap), 8)}B) P=0x{trapAddress:X8} P1=0x{regs.P1:X8} -> ND-100 via mailbox; CPU parks awaiting 3TRACO", Logger.LogLevel.CPU);
                        return;
                    }
                    SetStopMode(StopMode & ~StopMode.WAIT); // not taken - undo, keep the legacy throw
                }

                // Halt: no handler installed, a nested (double) fault, or dispatch disabled.
                // Throwing CPUException is the C# equivalent of the C "stop the machine" path.
                // The description carries BOTH program registers, in the same order and with the
                // same names ND's own procedure uses (ND-05.017.01 ch.6 STEP 2:
                // "P : XXXXXXXXXX / P1 : XXXXXXXXXX:<Failing instruction>"). P1 is the address to
                // disassemble; trapAddress/P is the restart address and normally runs AHEAD of it.
                // Spelling both out here is the whole point of latching P1 - a post-mortem that only
                // ever sees the halt message must not have to reconstruct the faulting instruction
                // by hand, which is exactly what cost days on the 5SWAP trap.
                string trapDescription = description.Length > 0 ? description : trap.ToString();

                // The instruction history goes in the halt message too. P1 names the instruction
                // that died; it never says which instruction JUMPED there, and for a control
                // transfer into unmapped memory that is the only question that matters. Newest
                // first, so entry [1] is the instruction that transferred control.
                System.Text.StringBuilder history = new System.Text.StringBuilder(160);
                uint[] recent = GetRecentInstructionAddresses(12);
                for (int i = 0; i < recent.Length; i++)
                {
                    if (i > 0) { history.Append(" <- "); }
                    history.Append("0x").Append(recent[i].ToString("X8"));
                }

                throw new CPUException(
                    trapCondition: trap,
                    category: GetTrapCategory((ulong)trap),
                    description: $"{trapDescription} [P=0x{trapAddress:X8} P1=0x{regs.P1:X8} <- failing instruction]"
                                 + $" [came from (newest first): {history}]",
                    vectorAddress: trapAddress,
                    memoryAddress: dataAddress,
                    source: $"ND-500 {trap} trap"
                );
            }
        }

        /// <summary>
        /// Check if a trap is enabled in the current domain
        /// Uses OTE (Own Trap Enable) register
        /// Reference: ND-500 Reference Manual, Chapter 6.3
        /// </summary>
        /// <param name="trapBit">The trap bit to check</param>
        /// <returns>True if trap is enabled</returns>
        public bool IsTrapEnabled(ulong trapBit)
        {
            // Combine OTE1 and OTE2 into 64-bit value
            ulong ote = ((ulong)regs.OTE2 << 32) | regs.OTE1;

            // Check if the trap bit is enabled in OTE
            return (ote & trapBit) != 0;
        }

        /// <summary>
        /// The enable mask for IGNORABLE traps: the own-domain mask (OTE) OR the mother-domain
        /// mask (MTE, the live registers OR the current domain's DIT entry). A raised ignorable
        /// trap dispatches a handler only when its bit is in this mask; otherwise it only sets
        /// its status bit. See the rationale at the call in <see cref="CheckPendingTraps"/>.
        /// Mirrors nd500x nd500_ignorable_trap_enabled (cpu.c, commit e3828d9).
        /// </summary>
        internal ulong IgnorableTrapEnableMask()
        {
            ulong ote = ((ulong)regs.OTE2 << 32) | regs.OTE1;
            ulong mte = ((ulong)regs.MTE2 << 32) | regs.MTE1;
            mte |= ReadDIT_MTE((byte)regs.CED);
            return ote | mte;
        }

        /// <summary>
        /// Is this IGNORABLE trap enabled, so that raising it dispatches a handler rather than
        /// only setting its status bit? Same answer as <see cref="CheckPendingTraps"/> gives, so
        /// an instruction whose microcode tests the enable before it commits (ENTS/ENTSN on stack
        /// overflow, CONT-STORE-10611 002423B-002424B) cannot disagree with the dispatcher.
        /// </summary>
        /// <param name="trapBit">The trap bit (one of the ignorable range, bits 11-29).</param>
        /// <returns>True if the trap is ignorable and enabled by OTE or MTE.</returns>
        internal bool IsIgnorableTrapEnabled(ulong trapBit)
        {
            if ((trapBit & IgnorableTrapMask) == 0)
                return false;
            return (trapBit & IgnorableTrapEnableMask()) != 0;
        }

        /// <summary>
        /// Macroinstruction limit on an unprivileged SOLO region, ch.16.1: "Unprivileged
        /// users are not allowed to run in SOLO for more than 256 cycles."
        /// </summary>
        /// <remarks>
        /// The +2 the manual mentions for the SOLO instruction itself is inside the 256
        /// and is not modelled separately - at instruction granularity it rounds away,
        /// and erring long cannot produce a false timeout.
        /// </remarks>
        private const int SoloMaxCycles = 256;

        /// <summary>
        /// Raise DT if an unprivileged SOLO region has run past its 256-cycle limit.
        /// Call once per executed instruction, BEFORE the ignorable-trap check - a
        /// timeout is non-ignorable and outranks them. Mirrors nd500x
        /// check_solo_timeout() (cpu.c) and its call site at cpu.c:768.
        /// </summary>
        private void CheckSoloTimeout(uint trappingPC)
        {
            if (!regs.ST.PSD) return;          // not inside a SOLO region
            if (regs.ST.PIA) return;           // privileged: no limit

            // The limit is armed for unprivileged code only, and that is not a
            // convenience: a kernel sits in SOLO across context switches and interrupt
            // entry for far longer than 256 instructions, and would trap on every
            // switch if privilege were ignored.
            if (++ProcessSwitchTimeoutCounter <= SoloMaxCycles)
                return;

            // PSD stays on: the entry to the trap handler clears it (ND-500 011736B, ND-5000
            // 014134B), and the saved status has it, so the region is open again after RETT.
            // The count starts again, as it does in the machine when the bit has been off.
            ProcessSwitchTimeoutCounter = 0;

            RaiseTrap(TrapCondition.DT, trappingPC, 0, "SOLO region exceeded 256 cycles");
        }

        /// <summary>
        /// Non-zero from the moment the process bridge makes a process active until the first
        /// instruction step after it. Written by the thread that handles the ND-100's start or
        /// restart message, read and cleared by the thread that executes instructions.
        /// </summary>
        private int _activationTrapCheckArmed;

        /// <summary>
        /// Called by Servicer/Nd500CpuProcessBridge every time it makes a process active (3START,
        /// 3TRACO, 3MONCO, 3WMONCO - context load and resume in place alike), BEFORE it clears the
        /// park and wakes the run thread. The next instruction step then runs
        /// <see cref="TakePendingTrapAtActivation"/> before it fetches anything.
        /// </summary>
        /// <remarks>
        /// Only the bridge calls this. A CPU that runs without real SINTRAN on an ND-100 (the
        /// emulated monitor-call layer) never arms the check and behaves exactly as before.
        /// </remarks>
        internal void ArmActivationTrapCheck()
        {
            System.Threading.Volatile.Write(ref _activationTrapCheckArmed, 1);
        }

        /// <summary>
        /// A TRAP THAT IS PENDING AND ENABLED WHEN THE PROCESS BECOMES ACTIVE IS TAKEN BEFORE ITS
        /// NEXT INSTRUCTION RUNS.
        /// </summary>
        /// <remarks>
        /// <para>
        /// ND-500 Reference Manual ND-05.009.4, status register, PRT: "If the PRT trap is enabled,
        /// the trapped process will immediately be interrupted and its trap handler invoked. If the
        /// process is not in the active state, as soon as it becomes active the trap will occur."
        /// </para>
        /// <para>
        /// That is how SINTRAN tells a process its page fault could not be served. ND-500 Loader
        /// Monitor ND-60.136.04A, MON 505B GERRCOD: "When the swapper process detects a fatal error
        /// (e.g., outside segment), it will cause a Programmed Trap (PRT) in the user process.
        /// GERRCOD may be used within the trap handler to obtain the error code from the swapper."
        /// </para>
        /// <para>
        /// MEASURED on the C emulators (nd100x src/machine/mfbus_bridge.c, activation_trap_check,
        /// with nd500x src/cpu/cpu.c check_pending_traps) running LINKER-B01 under real SINTRAN.
        /// The linker reads a never-written page of its output file at P=0xB00242E5 (address
        /// 0x08602800). SINTRAN restarts it with status bit 29 set, and the linker has bit 29
        /// enabled in OTE1. Without this check the faulting instruction ran again first and
        /// faulted again - an instruction aborted by a fault returns from TickCpuUnsafe before the
        /// end-of-instruction CheckPendingTraps - so the pending trap was never taken, the swapper
        /// counted ten faults at one address and SINTRAN printed NO SUCH PAGE. With the check the
        /// linker's own handler runs first, calls MON 505B, write-faults the page in and returns
        /// to the read.
        /// </para>
        /// <para>
        /// The trapping P is the instruction about to run, so the handler's RETT comes back to it.
        /// For every trap class ComputeResumePC gives that same address here, because regs.PC has
        /// not been advanced. CheckPendingTraps does nothing unless an ignorable trap is both
        /// pending in the status and enabled, and nothing inside a SOLO region.
        /// </para>
        /// <para>
        /// Runs on the thread that executes instructions, at the top of TickCpuUnsafe, so it
        /// never touches the registers while the bridge is still loading them.
        /// </para>
        /// </remarks>
        /// <returns>
        /// True when the step must end without fetching an instruction: the check stopped the CPU
        /// or raised a fault while reading the handler vector. False in every other case, including
        /// when a handler was entered - the step then goes on and executes the handler's ENTT.
        /// </returns>
        private bool TakePendingTrapAtActivation()
        {
            if (System.Threading.Interlocked.Exchange(ref _activationTrapCheckArmed, 0) == 0)
                return false;

            // The abort flag still describes the last instruction that ran before the park, and a
            // page-faulted instruction leaves it set. FetchVirtualMemory returns 0 while it is set,
            // so clear it the way the top of every instruction step does.
            ClearInstructionAborted();

            // A fault raised while the handler vector is read belongs to the instruction about to
            // run, not to whichever instruction ran before the park.
            _currentInstructionAddress = regs.PC;

            // P1 NAMES THE SAME INSTRUCTION, for a trap that is reported from here.
            regs.P1 = regs.PC;

            StopMode stopModeBefore = StopMode;
            uint programCounterBefore = regs.PC;
            CheckPendingTraps(regs.PC);

            return InstructionAborted || (StopMode != stopModeBefore && regs.PC == programCounterBefore);
        }

        /// <summary>
        /// Check for pending ignorable traps at end of instruction
        /// If enabled, invokes trap handler
        /// Reference: ND-500 Reference Manual, Chapter 6
        /// </summary>
        /// <param name="trappingPC">The PC of the instruction that caused the trap (BEFORE PC was advanced)</param>
        private void CheckPendingTraps(uint trappingPC)
        {
            // Ignorable traps are suppressed inside a SOLO region. Ch.6.5.4, immediately
            // after the timeout paragraph: "Ignorable trap conditions are ignored in
            // SOLO-TUTTI sequences regardless of enabling of these traps." The status
            // bits still accumulate - the instructions themselves set them - they simply
            // do not DISPATCH until TUTTI, because a handler call is exactly the process
            // switch SOLO exists to prevent. Mirrors nd500x cpu.c:1462.
            if (regs.ST.PSD)
                return;

            ulong status = regs.ST.ReadBits();

            // Fast path: nothing pending in the ignorable range, so do not touch the
            // DIT. This runs after EVERY instruction and the DIT read below is guest
            // memory traffic.
            ulong statusIgnorable = status & IgnorableTrapMask;
            if (statusIgnorable == 0)
                return;

            // A trap is enabled by EITHER the own-domain mask (OTE) or the
            // mother-domain mask (MTE). Consulting OTE alone makes every MTE-only trap
            // invisible - and the LIVE OTE/MTE registers are not necessarily loaded at
            // all: measured on nd500x running NDIX, OTE1 and MTE1 read 0 for an entire
            // boot, so nothing in the ignorable range could ever fire. The real
            // per-domain enables live in the DIT.
            //
            // PRT (bit 29) is the one that matters: it is how NDIX delivers ALL pending
            // signals, profiling ticks and rescheduling (machine/trap.c:718-731 sets the
            // PRT bit in the SAVED context status so returning to the user domain traps
            // immediately, and the handler at trap.c:246 falls through to psig()). With
            // PRT invisible, a process that should die from SIGSEGV only ever had the
            // signal QUEUED, then refaulted forever.
            //
            // Mirrors nd500x check_pending_traps (commit f5f900e).
            // Find pending ignorable traps that are enabled
            // The group handled after the instruction goes first, and in it the highest number (ND-500 011052B, 011246B to 011266B). The others,
            // BPT, DR, STO and STU, are taken before the next instruction starts: TakePendingBeforeTrap.
            ulong pendingTraps = statusIgnorable & ~BeforeIgnorableMask & IgnorableTrapEnableMask();
            if (pendingTraps != 0)
            {
                // Only one trap at a time: the others stay on in the status, and trap when the handler returns
                regs.P1 = trappingPC;
                DeliverIgnorableTrap(HighestTrap(pendingTraps), trappingPC, 0, "at the end of the instruction");
            }
        }

        /// <summary>
        /// What came of an attempt to enter a trap handler.
        /// </summary>
        private enum HandlerEntry
        {
            /// <summary>P is at the ENTT of the handler.</summary>
            Entered,
            /// <summary>The handler table has a zero, or the handler does not begin with ENTT.</summary>
            Missing,
            /// <summary>The page of the handler is not in memory. That is reported, and the trap comes again.</summary>
            Faulted
        }

        /// <summary>
        /// Invoke the trap handler for a specific trap
        ///
        /// NOTE: This method only finds the handler address and jumps to it.
        /// The actual context saving and OTE clearing is performed by the ENTT instruction,
        /// which should be the first instruction in the trap handler routine.
        ///
        /// This design follows the ND-500 architecture where:
        /// 1. InvokeTrapHandler() determines which handler to call and jumps to it
        /// 2. ENTT (first instruction in handler) saves context and clears OTE
        /// 3. Handler body executes
        /// 4. RETT restores context and returns
        ///
        /// Reference: ND-500 Reference Manual, Chapter 6.4
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 1 &amp; Feature 4
        /// </summary>
        /// <param name="trapBit">The trap bit that triggered</param>
        /// <param name="trappingP">Address of instruction that caused trap</param>
        /// <returns>
        /// Whether the handler was entered.
        /// </returns>
        private HandlerEntry InvokeTrapHandler(ulong trapBit, uint trappingP)
        {
            // STEP 1: Calculate trap number (bit position)
            int trapNumber = 0;
            for (int i = 0; i < 64; i++)
            {
                if (((1ul << i) & trapBit) != 0)
                {
                    trapNumber = i;
                    break;
                }
            }

            // STEP 2: Get handler address from THA vector (Start Address Vector in PCB)
            byte currentDomain = (byte)regs.CAD;
            // Guarded: fetching the vector TRANSLATES, so it can fault. _trapDispatchDepth
            // turns a fault-while-faulting into a double fault instead of unbounded recursion.
            uint handlerAddress;
            _vectorFetchTrapNumber = trapNumber;
            _trapDispatchDepth++;
            try
            {
                handlerAddress = GetTrapHandlerAddress(currentDomain, trapNumber);
            }
            finally
            {
                _trapDispatchDepth--;
                _vectorFetchTrapNumber = -1;
            }

            // STEP 3: Check if handler is defined in current domain. A zero is trap handler missing, and the
            // program does not go on (ND-05.009.4 6.5.3.2; ND-500 011633B, 011162B): the caller reports it.
            // This used to clear the trap bit and let the program go on, as nd500x did before 12d5a3b.
            if (handlerAddress == 0)
            {
                return HandlerEntry.Missing;
            }

            // STEP 3.5: Verify ENTT instruction at handler address (opcode 0xBC)
            // Reference: C implementation cpu.c lines 332-345
            //
            // PRF,CLEAR BEFORE THIS FETCH. FetchVirtualMemory returns 0 immediately when
            // InstructionAborted is set (CpuND500.Memory.cs), and RaiseTrap sets that flag
            // for the whole non-ignorable/fatal class BEFORE it dispatches. Fetching the
            // handler's first byte through that guard therefore always read 0, never matched
            // 0xBC, and made this function clear the trap bit and return with PC untouched -
            // silently disabling trap dispatch for every fatal trap. Measured as the ENTS/
            // RETT test ending at PC=0 instead of its handler.
            //
            // The abort flag exists to stop the FAULTED instruction's own fetch stream from
            // continuing. The handler is a NEW stream, and the real machine starts it by
            // throwing the prefetch away: trap entry issues 'PRF,CLEAR at 011024 and again
            // at 011034 before it reads anything. Do the same here.
            //
            // Restored if the handler turns out to be invalid: on that path we return without
            // entering the handler, so the faulted instruction must stay aborted.
            //
            // A HANDLER PAGE THAT IS NOT IN MEMORY (nd-lang BUGS.md P13, nd500x 96850d2).
            // The fetch below is an ordinary instruction fetch, so an absent page is an
            // ordinary instruction-fetch page fault: ND-05.009.4 p.75 (6.5.3.3) "Page fault is
            // also caused if a memory management table lookup gives zero as result", and p.76
            // (IR) tells an instruction reference from a data one. TriggerPageFault and
            // RaiseTrap report it with this page's own record. What must NOT happen next:
            //  - Reading the aborted fetch's 0 as "No ENTT" and clearing the trap bit. The
            //    handler was not entered, and p.68 clears the status bit only "before the trap
            //    handler is entered"; OTE is cleared "at the ENTT instruction" (p.51). PRT must
            //    stay set so the trap is taken "as soon as it becomes active" (p.76) after the
            //    page-in. Before this, a PRT whose handler page was absent was lost.
            //  - Charging the fault to the wrong P. TriggerPageFault charges a fault to
            //    _currentInstructionAddress; after a completed instruction (CheckPendingTraps
            //    from the end of the step) that is the instruction that just ran, and restarting
            //    there runs it twice. The P the process restarts at is the resume P (p.67).
            //  - Dispatching the fault locally from inside this dispatch: PGF is fatal, "always
            //    reported directly to the I/O processor" (p.65). _handlerFetchInFlight closes
            //    RaiseTrap's local-handler gate for the length of the fetch.
            uint resumeP = ComputeResumePC(trapBit, trappingP);
            bool abortedOnEntry = InstructionAborted;
            uint currentInstructionOnEntry = _currentInstructionAddress;
            InstructionAborted = false;
            _currentInstructionAddress = resumeP;
            _handlerFetchInFlight = true;
            byte firstByte;
            try
            {
                firstByte = (byte)FetchVirtualMemory(handlerAddress);
            }
            finally
            {
                _handlerFetchInFlight = false;
                _currentInstructionAddress = currentInstructionOnEntry;
            }
            if (InstructionAborted)
            {
                // The fetch faulted and was reported. Nothing is saved and nothing is cleared:
                // the trap comes again when the process restarts.
                InstructionAborted = abortedOnEntry;
                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                {
                    Logger.Log($"[ND-500] Trap {trapNumber} handler 0x{handlerAddress:X8}: its fetch faulted - reported as a page fault, resume P 0x{resumeP:X8}, trap bit kept",
                        Logger.LogLevel.CPU);
                }
                return HandlerEntry.Faulted;
            }
            if (firstByte != 0xBC)
            {
                InstructionAborted = abortedOnEntry;
                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                {
                    Logger.Log($"[ND-500] No ENTT instruction at trap handler 0x{handlerAddress:X8} (found 0x{firstByte:X2}, expected 0xBC)",
                        Logger.LogLevel.CPU);
                }
                // A handler that does not begin with ENTT is trap handler missing too (6.5.3.2).
                return HandlerEntry.Missing;
            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Jumping to trap handler for trap {trapNumber} @PC:{Numeric.Num2Str(regs.PC)} -> handler at {Numeric.Num2Str(handlerAddress)}",
                    Logger.LogLevel.CPU);
                Logger.Log($"[ND-500]   Note: ENTT instruction (first in handler) will save context and clear OTE",
                    Logger.LogLevel.CPU);
            }

            // STEP 4: Save trap information in PCB so ENTT can access it
            ProcessControlBlock pcb = GetPCB(currentDomain);
            pcb.PendingTrapNumber = trapNumber;
            pcb.PendingTrapBit = trapBit;
            pcb.TrappingPC = trappingP;
            // Timing class decides where RETT resumes - see ComputeResumePC / AfterTrapMask.
            // Computed once, before the handler fetch above.
            pcb.ResumePC = resumeP;
            // Capture the MMU fault-location code for ENTT, then clear it so it cannot
            // leak into the next trap. A page fault with nothing recorded defaults to
            // PFZ2, the common second-level miss - same default nd500x uses.
            if ((trapBit & (ulong)TrapCondition.PGF) != 0)
                TrapSavedInfo = MmuFaultWhere != 0 ? MmuFaultWhere : 0xFu /* PFZ2 */;
            else if ((trapBit & (ulong)TrapCondition.PV) != 0)
                // A protect violation carries a fault-location code too. The NDIX
                // kernel gates both its protect-violation handlers on
                // (info & MMWHERE) == PVWVIOL with MMINST clear before calling
                // pagein() (machine/trap.c:314 and :360), so leaving this at 0
                // turns the one recoverable violation - a write to a
                // write-protected page - into a panic or SIGSEGV. The walk records
                // which check refused the access; 0 when the violation came from
                // outside the walk. Matches nd500x src/cpu/cpu.c raise_trap.
                TrapSavedInfo = MmuFaultWhere;
            else
                TrapSavedInfo = 0;
            MmuFaultWhere = 0;

            // STEP 5: Save OTE state before clearing (for RETT to restore)
            pcb.SavedOTE1 = regs.OTE1;
            pcb.SavedOTE2 = regs.OTE2;

            // STEP 5b: the pending CALL/ENT* sequence interlock is saved and cleared by the
            // handler's ENTT, not here - ENTT is the handler's first instruction, so nothing
            // executes in between, and ENTT is where the trap frame address that keys the save
            // is computed (THA+256). See TrapSeqPush.

            // STEP 6: Mark inside trap handler (MUST be set before ENTT checks it)
            pcb.InsideTrapHandler = true;
            WriteDomainInsideTrapHandler(true);

            // The domain that trapped, for the frame: the executing one is the handling one now.
            pcb.TrappedDomain = (byte)(_handlingDomainChanged ? _domainBeforeTrap : regs.CED);
            pcb.TrapAlternativeDomain = (byte)(_handlingDomainChanged ? _alternativeDomainBeforeTrap : regs.CAD);
            _handlingDomainChanged = false;

            // STEP 7: Clear OTE to prevent recursive traps during handler execution
            regs.OTE1 = 0;
            regs.OTE2 = 0;

            // STEP 8: Jump to handler
            // The handler should start with ENTT instruction which will:
            // - Save full CPU context to trap frame at THA+256
            // - Set up L, B, TOS for handler
            regs.PC = handlerAddress;

            // An instruction that was stopped stays stopped, also when the trap came while its operands were worked out: the step must not go on
            // and add the length of that instruction to the address of the handler. The next step starts with the flag off.
            InstructionAborted = abortedOnEntry;

            // NOTE: The trap bit is NOT cleared here
            // It will be cleared by RETT instruction when handler completes
            // This allows handler to examine trap bits to determine cause
            return HandlerEntry.Entered;
        }

        /// <summary>
        /// Save complete domain context for propagation
        /// Reference: ND-500 Reference Manual Chapter 6
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 2
        /// </summary>
        /// <param name="domain">Domain to save</param>
        /// <param name="trap">Trap being handled</param>
        /// <param name="trapPC">PC where trap occurred</param>
        /// <param name="dataAddr">Related memory address</param>
        /// <returns>Saved context</returns>
        private DomainContext SaveDomainContext(byte domain, TrapCondition trap, uint trapPC, uint dataAddr)
        {
            var context = new DomainContext
            {
                DomainNumber = domain,
                TrapCondition = trap,
                TrappingPC = trapPC,
                DataAddress = dataAddr,

                // Save main registers
                PC = regs.P,            // Program counter (P register)
                B = regs.B,             // Base register
                                        // Note: D, T, X are placeholders in DomainContext - actual ND-500 has L, R
                                        // Using B for now as primary register

                // Save integer registers (I1-I4)
                I1 = regs.I1,
                I2 = regs.I2,
                I3 = regs.I3,
                I4 = regs.I4,

                // Save floating-point registers (A1-A4 as singles)
                // Note: DomainContext stores doubles, actual ND-500 uses 32-bit floats
                F1 = regs.A1,
                F2 = regs.A2,
                F3 = regs.A3,
                F4 = regs.A4,

                // Save status register
                ST = regs.ST.ReadBits(),

                // Save trap enable registers
                OTE1 = regs.OTE1,
                OTE2 = regs.OTE2,
                MTE1 = regs.MTE1,
                MTE2 = regs.MTE2,

                // Initialize propagation info
                HandlerDomain = domain,  // Will be updated during propagation
                PropagationDepth = 0     // Will be incremented during propagation
            };

            // Get mother domain from PCB
            ProcessControlBlock pcb = GetPCB(domain);
            context.MotherDomain = pcb.MotherDomain;

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Saved domain context: Domain {domain}, PC={Numeric.Num2Str(trapPC)}, Trap={trap}",
                    Logger.LogLevel.CPU);
            }

            return context;
        }

        /// <summary>
        /// Check if a trap can be propagated to mother domain
        /// Uses MTE (Mother Trap Enable) register
        /// Reference: ND-500 Reference Manual Chapter 6.3
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 2
        /// </summary>
        /// <param name="trapBit">The trap bit to check</param>
        /// <returns>True if trap can be propagated to mother domain</returns>
        private bool CanPropagateTrap(ulong trapBit)
        {
            // Combine MTE1 and MTE2 into 64-bit value
            ulong mte = ((ulong)regs.MTE2 << 32) | regs.MTE1;

            // Check if the trap bit is enabled in MTE
            bool canPropagate = (mte & trapBit) != 0;

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] CanPropagateTrap: trapBit={trapBit:X16}, MTE={mte:X16}, result={canPropagate}",
                    Logger.LogLevel.CPU);
            }

            return canPropagate;
        }

        /// <summary>
        /// Check if mother domain accepts trap from child domain
        /// Uses CTE (Child Trap Enable) register in mother domain
        /// Reference: ND-500 Reference Manual Chapter 6.3
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 3
        /// </summary>
        /// <param name="trapBit">The trap bit to check</param>
        /// <returns>True if mother domain accepts this trap from children</returns>
        private bool MotherAcceptsTrap(ulong trapBit)
        {
            // Combine CTE1 and CTE2 into 64-bit value
            // CTE is checked in the mother domain (which is the current domain when this is called)
            ulong cte = ((ulong)regs.CTE2 << 32) | regs.CTE1;

            // Check if the trap bit is enabled in CTE
            bool accepts = (cte & trapBit) != 0;

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] MotherAcceptsTrap: trapBit={trapBit:X16}, CTE={cte:X16}, result={accepts}",
                    Logger.LogLevel.CPU);
            }

            return accepts;
        }

        /// <summary>
        /// Propagate trap to mother domain when current domain cannot handle it
        /// Implements the complete domain hierarchy traversal algorithm
        /// Reference: ND-500 Reference Manual Chapter 6.3
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 2
        /// </summary>
        /// <param name="context">Saved context of originating domain</param>
        /// <param name="trapBit">The trap bit that needs handling</param>
        private void PropagateToMotherDomain(DomainContext context, ulong trapBit)
        {
            byte currentDomain = (byte)regs.CAD;
            int maxIterations = 256; // Prevent infinite loops
            int iterations = 0;

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Starting trap propagation from domain {context.DomainNumber} for trap bit {trapBit:X16}",
                    Logger.LogLevel.CPU);
            }

            // Iterate through domain hierarchy until we find a handler
            while (iterations < maxIterations)
            {
                iterations++;

                // STEP 1: Check if current domain can handle this trap (OTE check)
                ulong ote = ((ulong)regs.OTE2 << 32) | regs.OTE1;
                bool currentDomainCanHandle = (ote & trapBit) != 0;

                if (currentDomainCanHandle)
                {
                    // Found a domain that can handle the trap
                    // Calculate trap number and get handler address
                    int trapNumber = 0;
                    for (int i = 0; i < 64; i++)
                    {
                        if (((1ul << i) & trapBit) != 0)
                        {
                            trapNumber = i;
                            break;
                        }
                    }

                    // Guarded: fetching the vector TRANSLATES, so it can fault. _trapDispatchDepth
                    // turns a fault-while-faulting into a double fault instead of unbounded recursion.
                    uint handlerAddress;
                    _vectorFetchTrapNumber = trapNumber;
                    _trapDispatchDepth++;
                    try
                    {
                        handlerAddress = GetTrapHandlerAddress(currentDomain, trapNumber);
                    }
                    finally
                    {
                        _trapDispatchDepth--;
                        _vectorFetchTrapNumber = -1;
                    }

                    if (handlerAddress != 0)
                    {
                        // SUCCESS: Found handler in this domain
                        if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        {
                            Logger.Log($"[ND-500] Propagation succeeded: Domain {currentDomain} can handle trap {trapNumber} (iterations={iterations})",
                                Logger.LogLevel.CPU);
                        }

                        // Update context with final handler domain
                        context.HandlerDomain = currentDomain;
                        context.PropagationDepth = iterations - 1;

                        // Invoke handler in this domain
                        InvokeHandlerAfterPropagation(context, trapBit, handlerAddress);
                        return;
                    }

                    // Current domain has OTE enabled but no handler defined
                    // This is an error - should propagate or fail
                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    {
                        Logger.Log($"[ND-500] Domain {currentDomain} has OTE enabled for trap {trapNumber} but no handler defined",
                            Logger.LogLevel.CPU);
                    }
                }

                // STEP 2: Current domain cannot handle (or has no handler)
                // Check if we can propagate to mother domain (MTE check)
                bool canPropagate = CanPropagateTrap(trapBit);

                if (!canPropagate)
                {
                    // Cannot propagate - this is FATAL
                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    {
                        Logger.Log($"[ND-500] Propagation FAILED: Domain {currentDomain} cannot propagate (MTE not set)",
                            Logger.LogLevel.CPU);
                    }
                    FatalTrapError(context, "Cannot propagate to mother domain (MTE not enabled)");
                    return;
                }

                // STEP 3: Get mother domain from current domain's PCB
                ProcessControlBlock pcb = GetPCB(currentDomain);
                byte motherDomain = pcb.MotherDomain;

                // Check if at top of hierarchy (mother == self or mother == 0xFF)
                if (motherDomain == currentDomain || motherDomain == 0xFF)
                {
                    // Top of hierarchy reached and no handler found - FATAL
                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    {
                        Logger.Log($"[ND-500] Propagation FAILED: Reached top of domain hierarchy (domain {currentDomain})",
                            Logger.LogLevel.CPU);
                    }
                    FatalTrapError(context, "Reached top of domain hierarchy without finding handler");
                    return;
                }

                // STEP 4: Switch to mother domain
                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                {
                    Logger.Log($"[ND-500] Propagating from domain {currentDomain} to mother domain {motherDomain}",
                        Logger.LogLevel.CPU);
                }

                // Switch to mother domain (simplified - full context switch would be more complex)
                regs.CAD = motherDomain;
                currentDomain = motherDomain;

                // Load mother domain's OTE/MTE registers from its PCB
                ProcessControlBlock motherPCB = GetPCB(motherDomain);
                // Note: In real ND-500, OTE/MTE would be loaded from mother's PCB
                // For now we assume they're already in registers
                // TODO: Implement full domain register switching when needed

                // STEP 5: Check if mother accepts this trap from child (CTE check)
                // Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 3
                if (!MotherAcceptsTrap(trapBit))
                {
                    // Mother REJECTS this trap from child - this is FATAL
                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    {
                        Logger.Log($"[ND-500] Propagation FAILED: Domain {motherDomain} rejected trap from child (CTE not set)",
                            Logger.LogLevel.CPU);
                    }
                    FatalTrapError(context, $"Mother domain {motherDomain} rejected trap from child");
                    return;
                }

                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                {
                    Logger.Log($"[ND-500] Mother domain {motherDomain} accepts trap from child",
                        Logger.LogLevel.CPU);
                }

                // Loop continues to check mother domain's OTE
            }

            // STEP 5: Max iterations reached - something is wrong
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Propagation FAILED: Max iterations ({maxIterations}) reached",
                    Logger.LogLevel.CPU);
            }
            FatalTrapError(context, $"Max propagation iterations ({maxIterations}) exceeded - possible circular domain hierarchy");
        }

        /// <summary>
        /// Invoke trap handler after successful propagation to mother domain
        ///
        /// NOTE: This method only finds the handler address and jumps to it.
        /// The actual context saving and OTE clearing is performed by the ENTT instruction,
        /// which should be the first instruction in the trap handler routine.
        ///
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 2
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 4
        /// </summary>
        /// <param name="context">Saved context from originating domain</param>
        /// <param name="trapBit">The trap bit being handled</param>
        /// <param name="handlerAddress">Address of handler in current domain</param>
        private void InvokeHandlerAfterPropagation(DomainContext context, ulong trapBit, uint handlerAddress)
        {
            byte handlerDomain = (byte)regs.CAD;

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Invoking handler @{Numeric.Num2Str(handlerAddress)} in domain {handlerDomain} (originated from domain {context.DomainNumber})",
                    Logger.LogLevel.CPU);
            }

            // Verify ENTT instruction at handler address (opcode 0xBC)
            // Reference: C implementation cpu.c lines 332-345
            byte firstByte = (byte)FetchVirtualMemory(handlerAddress);
            if (firstByte != 0xBC)
            {
                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                {
                    Logger.Log($"[ND-500] No ENTT instruction at trap handler 0x{handlerAddress:X8} (found 0x{firstByte:X2}, expected 0xBC)",
                        Logger.LogLevel.CPU);
                }
                // ND-05.009.4, trap 37: "The location pointed to by the trap handler vector does not contain an ENTT instruction".
                FatalTrapError(context, "No ENTT at the handler address in the mother domain");
                return;
            }

            ProcessControlBlock pcb = GetPCB(handlerDomain);

            // Calculate trap number from trapBit
            int trapNumber = 0;
            for (int i = 0; i < 64; i++)
            {
                if (((1ul << i) & trapBit) != 0)
                {
                    trapNumber = i;
                    break;
                }
            }

            // Save pending trap information in PCB for ENTT
            pcb.PendingTrapNumber = trapNumber;
            pcb.PendingTrapBit = trapBit;
            pcb.TrappingPC = context.TrappingPC;
            // Same timing-class rule as InvokeTrapHandler (After-class resumes at the next instruction).
            pcb.ResumePC = ComputeResumePC(trapBit, context.TrappingPC);

            // Store the saved context from propagation
            pcb.SavedContext = context;
            pcb.HandlingDomain = handlerDomain;
            pcb.OriginalDomain = context.DomainNumber;

            // Save OTE state before clearing (for RETT to restore)
            pcb.SavedOTE1 = regs.OTE1;
            pcb.SavedOTE2 = regs.OTE2;

            // The pending CALL/ENT* sequence interlock is saved and cleared by the handler's
            // ENTT (see TrapSeqPush), keyed on the trap frame address it computes.

            // Mark inside trap handler (MUST be set before ENTT checks it)
            pcb.InsideTrapHandler = true;

            // Clear OTE to prevent recursive traps during handler execution
            regs.OTE1 = 0;
            regs.OTE2 = 0;

            // Jump to handler (ENTT should be first instruction)
            regs.PC = handlerAddress;

            // NOTE: Trap bit is NOT cleared - RETT will clear it
            // This allows handler to examine which trap occurred
        }

        /// <summary>
        /// Handle fatal error during trap propagation
        /// Raises THM (Trap Handler Missing) fatal trap
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 2
        /// </summary>
        /// <param name="context">Context of failed propagation</param>
        /// <param name="reason">Human-readable reason for failure</param>
        private void FatalTrapError(DomainContext context, string reason)
        {
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] FATAL: Trap propagation failed - {reason}",
                    Logger.LogLevel.CPU);
            }

            // Raise THM (Trap Handler Missing) fatal trap
            TrapHandlerMissing(context.TrappingPC, GetTrapNumber(context.TrapCondition));
        }

        // <summary>
        // Save the pending CALL/ENT* sequence-interlock state into the trap context on
        // dispatch, then clear the live global so the handler starts with a clean interlock.
        // </summary>
        // <param name="pcb">Process control block that owns the trap context being built.</param>
        // <remarks>
        // This is the C# side of the microcode-adjudicated fix (MICRO-5800-B30): the sequence
        // state lives in the trap-saved IDU status (C,SEQ carried by ENTT1 @014042), so it must
        // be saved-and-restored across trap-and-restart rather than left as a naked global that
        // the kernel handler's own CALL/ENT* pairs would trample - which produced a FALSE ISE
        // on the resumed ENT* after a page fault during the callee's entry instruction.
        // </remarks>
        private const int TrapSeqRing = 16;
        private const int TrapSeqMaxArg = 256;

        private struct TrapSeqEntry
        {
            public uint FrameBase;      // key: trap frame address (THA+256) ENTT built
            public uint ReturnAddress;
            public uint Anchor;         // the CALL this interlock belongs to
            public uint Domain;         // the domain it ran in
            public uint OldL;           // L before it
            public uint ArgCount;
            public uint[] ArgAddresses;
        }

        private readonly TrapSeqEntry[] _trapSeq = CreateTrapSeqRing();
        private uint _trapSeqHead;      // index one past the newest entry, mod TrapSeqRing
        private uint _trapSeqCount;     // live entries, <= TrapSeqRing

        private static TrapSeqEntry[] CreateTrapSeqRing()
        {
            var ring = new TrapSeqEntry[TrapSeqRing];
            for (int i = 0; i < TrapSeqRing; i++)
            {
                ring[i].ArgAddresses = new uint[TrapSeqMaxArg];
            }
            return ring;
        }

        /// <summary>
        /// Save the pending CALL/ENT* sequence-interlock state under this trap frame's address
        /// and clear the live fields, so the handler starts with a clean interlock. Called by
        /// ENTT; the matching RETT pops with the same key.
        /// </summary>
        /// <param name="frameBase">Trap frame address (THA + 256) that ENTT just computed.</param>
        public void TrapSeqPush(uint frameBase)
        {
            uint slot = _trapSeqHead;
            _trapSeq[slot].FrameBase = frameBase;
            _trapSeq[slot].ReturnAddress = PendingCallReturnAddress;
            _trapSeq[slot].Anchor = PendingCallAnchor;
            _trapSeq[slot].Domain = PendingCallDomain;
            _trapSeq[slot].OldL = PendingCallOldL;
            uint n = PendingCallArgCount;
            if (n > TrapSeqMaxArg) n = TrapSeqMaxArg;
            _trapSeq[slot].ArgCount = n;
            for (uint i = 0; i < n; i++)
            {
                _trapSeq[slot].ArgAddresses[i] = PendingCallArgAddresses[i];
            }

            _trapSeqHead = (slot + 1u) % TrapSeqRing;
            if (_trapSeqCount < TrapSeqRing)
            {
                _trapSeqCount++;
            }
            // else: the oldest entry has just been overwritten. Nesting that deep means the
            // guest is not unwinding, so the oldest is the least likely to be wanted.

            PendingCallReturnAddress = 0;
            PendingCallArgCount = 0;
        }

        /// <summary>
        /// Restore the interlock belonging to the trap frame at <paramref name="frameBase"/>.
        /// Searches newest-first, so properly nested traps match their own dispatch. On a hit,
        /// everything pushed after it is discarded - those are frames the guest abandoned (a
        /// process killed by SIGSEGV never runs its RETT). No match restores a cleared
        /// interlock, which is the old single-slot behaviour and the safe direction.
        /// </summary>
        /// <param name="frameBase">Trap frame address this RETT is restoring from.</param>
        /// <remarks>
        /// The key must NOT be the resume PC (frame arg2): the kernel legitimately rewrites it -
        /// machine/trap.c:430 and :472 set ap-&gt;cx_p = &amp;fuerror when pagein() fails - so a
        /// PC-keyed lookup misses and the interlock is thrown away. That is how vi died on a
        /// false ISE after a page fault on its ENTS.
        /// </remarks>
        public void TrapSeqPop(uint frameBase)
        {
            for (uint back = 1; back <= _trapSeqCount; back++)
            {
                uint slot = (_trapSeqHead + TrapSeqRing - back) % TrapSeqRing;
                if (_trapSeq[slot].FrameBase != frameBase)
                {
                    continue;
                }

                PendingCallReturnAddress = _trapSeq[slot].ReturnAddress;
                // AFTER the return address, never before: its setter zeroes the anchor.
                PendingCallAnchor = _trapSeq[slot].Anchor;
                PendingCallDomain = _trapSeq[slot].Domain;
                PendingCallOldL = _trapSeq[slot].OldL;
                PendingCallArgCount = _trapSeq[slot].ArgCount;
                for (uint i = 0; i < _trapSeq[slot].ArgCount; i++)
                {
                    PendingCallArgAddresses[i] = _trapSeq[slot].ArgAddresses[i];
                }

                _trapSeqHead = slot;            // drop this entry and any above it
                _trapSeqCount -= back;
                return;
            }

            PendingCallReturnAddress = 0;
            PendingCallArgCount = 0;
        }

        /// <summary>
        /// Restore the interlock from the NEWEST entry, whatever frame it belongs to.
        /// </summary>
        /// <remarks>
        /// NDIX does not return from a kernel trap with RETT: machine/locore.c trapex ends the
        /// handler with <c>lregbl $CNTXMASK,r3</c>, reloading P/ST1/CED/CAD straight out of the
        /// saved context block. So the frame-keyed <see cref="TrapSeqPop"/> never runs under
        /// NDIX - measured 132 pushes and 0 pops across one boot on the C emulator, which left
        /// the ring saturated and every interlock lost. An lregbl trap-return carries no frame
        /// address to key on, but handler entry/exit is strictly nested, so the newest entry is
        /// by definition the one this return belongs to.
        /// </remarks>
        public void TrapSeqPopTop()
        {
            if (_trapSeqCount == 0)
            {
                PendingCallReturnAddress = 0;
                PendingCallArgCount = 0;
                return;
            }

            uint slot = (_trapSeqHead + TrapSeqRing - 1u) % TrapSeqRing;
            TrapSeqPop(_trapSeq[slot].FrameBase);
        }


        /// <summary>
        /// Get trap number (bit position) from trap condition
        /// Helper method for trap handling
        /// </summary>
        /// <param name="trap">Trap condition</param>
        /// <returns>Trap number (0-63)</returns>
        private int GetTrapNumber(TrapCondition trap)
        {
            ulong trapBit = (ulong)trap;
            for (int i = 0; i < 64; i++)
            {
                if (((1ul << i) & trapBit) != 0)
                {
                    return i;
                }
            }
            return -1; // Invalid trap
        }

        /// <summary>
        /// Get TrapCondition enum from trap bit
        /// Converts bit pattern (1 &lt;&lt; N) back to TrapCondition enum value
        /// Helper method for trap propagation
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 2
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 4 (accessed by ENTT)
        /// </summary>
        /// <param name="trapBit">Trap bit (e.g., 1 &lt;&lt; 38 for PGF)</param>
        /// <returns>TrapCondition enum value</returns>
        public TrapCondition GetTrapConditionFromBit(ulong trapBit)
        {
            // Direct cast - the trap bit IS the enum value
            return (TrapCondition)trapBit;
        }

        // ═══════════════════════════════════════════════════════
        // TRAP RAISING HELPER METHODS
        // ═══════════════════════════════════════════════════════
        // These methods should be called from instructions and CPU logic

        /// <summary>Raise Illegal Instruction Code trap (NON-IGNORABLE)</summary>
        public void TrapIllegalInstruction(uint pc, string description = "Illegal instruction code")
        {
            RaiseTrap(TrapCondition.IIC, pc, 0, description);
        }

        /// <summary>Raise Illegal Operand Specifier trap (NON-IGNORABLE)</summary>
        public void TrapIllegalOperand(uint pc, string description = "Illegal operand specifier")
        {
            // An instruction that is stopped does nothing more, so a second illegal operand of it gives no second trap (INIT with two D constants in
            // Norsk Data's test program, TRAP-N-4).
            if (InstructionAborted)
            {
                return;
            }

            RaiseTrap(TrapCondition.IOS, pc, 0, description);
        }

        /// <summary>
        /// Raise Illegal Operand VALUE trap, ST bit 16 (IGNORABLE, After-class).
        /// </summary>
        /// <param name="pc">Address of the instruction that trapped.</param>
        /// <param name="description">Human-readable cause.</param>
        /// <remarks>
        /// Distinct from <see cref="TrapIllegalOperand"/> (IOS, bit 34, non-ignorable, During-class),
        /// which is about an illegal operand SPECIFIER. IOV is about a legal specifier carrying an
        /// illegal VALUE - e.g. CHAIN hitting a zero link or a negative level count
        /// (ND-05.009.4 section 15.7). Being ignorable, IOV runs no handler at all unless the
        /// program enabled OTE bit 16; execution simply continues with the results committed.
        /// </remarks>
        public void TrapIllegalOperandValue(uint pc, string description = "Illegal operand value")
        {
            RaiseTrap(TrapCondition.IOV, pc, 0, description);
        }

        /// <summary>Raise Instruction Sequence Error trap (NON-IGNORABLE)</summary>
        public void TrapInstructionSequenceError(uint pc, string description = "Instruction sequence error")
        {
            RaiseTrap(TrapCondition.ISE, pc, 0, description);
        }

        /// <summary>Raise Protect Violation trap (NON-IGNORABLE)</summary>
        public void TrapProtectViolation(uint pc, uint address, string description = "Protect violation")
        {
            RaiseTrap(TrapCondition.PV, pc, address, description);
        }

        /// <summary>Raise Page Fault trap (FATAL)</summary>
        public void TrapPageFault(uint pc, uint address, string description = "Page fault")
        {
            RaiseTrap(TrapCondition.PGF, pc, address, description);
        }

        /// <summary>
        /// Raise trap when trying to access a linked segment that is not loaded.
        /// This is a FATAL error - the external SEG file must be loaded first.
        /// </summary>
        /// <param name="pc">Program counter where access occurred</param>
        /// <param name="segmentNumber">The linked segment number</param>
        /// <param name="segmentName">Name of the external SEG file</param>
        public void TrapLinkedSegmentNotLoaded(uint pc, uint segmentNumber, string segmentName)
        {
            string segNameDisplay = string.IsNullOrEmpty(segmentName) ? "<UNNAMED>" : segmentName;
            string description = $"SEGMENT NOT LOADED: Segment {segmentNumber} (octal {Convert.ToString((int)segmentNumber, 8)}) requires external SEG file '{segNameDisplay}.seg'";

            Logger.Dbg($"═══════════════════════════════════════════════════════════════", Logger.LogLevel.Error);
            Logger.Dbg($"PAGE FAULT (PGF): SEGMENT NOT LOADED", Logger.LogLevel.Error);
            Logger.Dbg($"  PC at access: 0x{pc:X8}", Logger.LogLevel.Error);
            Logger.Dbg($"  Segment number: {segmentNumber} (octal {Convert.ToString((int)segmentNumber, 8)})", Logger.LogLevel.Error);
            Logger.Dbg($"  Required file: {segNameDisplay}.seg", Logger.LogLevel.Error);
            Logger.Dbg($"  TRAP: PGF (38) - Page Fault will be raised", Logger.LogLevel.Error);
            Logger.Dbg($"═══════════════════════════════════════════════════════════════", Logger.LogLevel.Error);

            // Use Page Fault trap condition - this is hardware-accurate
            // The ND-500 hardware triggers PGF when PST entry is 0 (segment not mapped)
            // The OS trap handler then generates error #16 "Segment not loaded" (SEGNL)
            // RaiseTrap will throw CPUException for fatal traps, which stops execution
            RaiseTrap(TrapCondition.PGF, pc, (segmentNumber << 27), description);

            // NOTE: RaiseTrap throws CPUException for PGF (fatal trap), so we never reach here
            // If trap handling is disabled or misconfigured, we fall through - but this shouldn't happen
        }

        /// <summary>Raise Divide by Zero trap (Ignorable)</summary>
        public void TrapDivideByZero(uint pc, string description = "Divide by zero")
        {
            RaiseTrap(TrapCondition.DZ, pc, 0, description);
        }

        /// <summary>Raise Floating Overflow trap (Ignorable)</summary>
        public void TrapFloatingOverflow(uint pc, string description = "Floating overflow")
        {
            RaiseTrap(TrapCondition.FO, pc, 0, description);
        }

        /// <summary>Raise Floating Underflow trap (Ignorable)</summary>
        public void TrapFloatingUnderflow(uint pc, string description = "Floating underflow")
        {
            RaiseTrap(TrapCondition.FU, pc, 0, description);
        }

        /// <summary>Raise Stack Overflow trap (Ignorable)</summary>
        public void TrapStackOverflow(uint pc, string description = "Stack overflow")
        {
            RaiseTrap(TrapCondition.STO, pc, 0, description);
        }

        /// <summary>Raise Stack Underflow trap (Ignorable)</summary>
        public void TrapStackUnderflow(uint pc, string description = "Stack underflow")
        {
            RaiseTrap(TrapCondition.STU, pc, 0, description);
        }

        /// <summary>Raise Single Instruction Trap (Ignorable, for debugging)</summary>
        public void TrapSingleInstruction(uint pc)
        {
            RaiseTrap(TrapCondition.SIT, pc, 0, "Single instruction trap");
        }

        /// <summary>Raise Branch Trap (Ignorable, for debugging)</summary>
        public void TrapBranch(uint pc)
        {
            RaiseTrap(TrapCondition.BT, pc, 0, "Branch trap");
        }

        /// <summary>Raise Call Trap (Ignorable, for debugging)</summary>
        public void TrapCall(uint pc)
        {
            RaiseTrap(TrapCondition.CT, pc, 0, "Call trap");
        }

        /// <summary>Raise Breakpoint Trap (Ignorable, for debugging)</summary>
        public void TrapBreakpoint(uint pc)
        {
            RaiseTrap(TrapCondition.BPT, pc, 0, "Breakpoint trap");
        }

        /// <summary>
        /// BCD overflow, bit 15: a decimal result whose significant digits do not fit its
        /// destination (manual chapter 17). Ignorable, like the other arithmetic conditions.
        /// </summary>
        public void TrapBcdOverflow(uint pc, string description = "BCD overflow")
        {
            RaiseTrap(TrapCondition.BO, pc, 0, description);
        }

        /// <summary>Raise Invalid Operation trap (Ignorable)</summary>
        public void TrapInvalidOperation(uint pc, string description = "Invalid operation")
        {
            RaiseTrap(TrapCondition.IVO, pc, 0, description);
        }

        /// <summary>
        /// Raise Integer Overflow (O, bit 9).
        /// </summary>
        /// <remarks>
        /// NOT the same as <see cref="TrapInvalidOperation"/>. Arithmetic and
        /// narrowing-conversion overflow is bit 9; IVO (bit 11) is a different
        /// condition. See the O member of TrapCondition for why the difference
        /// is guest-visible.
        /// </remarks>
        /// <param name="pc">Address of the instruction that overflowed.</param>
        /// <param name="description">Diagnostic text.</param>
        public void TrapIntegerOverflow(uint pc, string description = "Integer overflow")
        {
            RaiseTrap(TrapCondition.O, pc, 0, description);
        }

        /// <summary>
        /// Raise Trap Handler Missing (THM) fatal trap
        /// Called when no handler is defined for a trap
        /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 1
        /// </summary>
        /// <param name="pc">Address where original trap occurred</param>
        /// <param name="originalTrapNumber">The trap number that had no handler</param>
        private void TrapHandlerMissing(uint pc, int originalTrapNumber)
        {
            string description = $"No handler defined for trap {originalTrapNumber}";
            RaiseTrap(TrapCondition.THM, pc, 0, description);
        }
    }

    /// <summary>
    /// Saved domain context during trap propagation
    /// Used to restore original domain after RETT
    /// Reference: ND-500 Reference Manual Chapter 6
    /// Reference: COMPLETE_TRAP_SYSTEM_IMPLEMENTATION_ROADMAP.md Feature 2
    /// </summary>
    public class DomainContext
    {
        // Domain information
        public byte DomainNumber;           // Which domain is saved
        public byte MotherDomain;           // Mother of saved domain

        // Trap information
        public CpuND500.TrapCondition TrapCondition;  // Which trap occurred
        public uint TrappingPC;             // PC where trap occurred
        public uint DataAddress;            // Related memory address

        // Saved CPU state (minimal for now, expand later)
        public uint PC;                     // Program counter
        public uint B;                      // B register
        public uint D;                      // D register
        public uint T;                      // T register (stack pointer)
        public uint X;                      // X register

        // Saved integer registers
        public uint I1, I2, I3, I4;

        // Saved floating-point registers
        public double F1, F2, F3, F4;

        // Saved status
        public ulong ST;                    // Status register
        public uint OTE1, OTE2;            // Trap enables (to restore)
        public uint MTE1, MTE2;            // Mother trap enables

        // Propagation information
        public byte HandlerDomain;          // Which domain is handling
        public int PropagationDepth;        // How many levels propagated

        public DomainContext()
        {
            DomainNumber = 0;
            MotherDomain = 0;
            TrappingPC = 0;
            DataAddress = 0;
            PC = 0;
            B = 0;
            D = 0;
            T = 0;
            X = 0;
            I1 = I2 = I3 = I4 = 0;
            F1 = F2 = F3 = F4 = 0.0;
            ST = 0;
            OTE1 = OTE2 = 0;
            MTE1 = MTE2 = 0;
            HandlerDomain = 0;
            PropagationDepth = 0;
        }
    }

    /// <summary>
    /// CPU Exception for ND-500
    /// Thrown when non-ignorable or fatal trap conditions occur
    /// Based on ND-100 CPUException pattern
    /// </summary>
    public class CPUException : Exception
    {
        /// <summary>The specific trap condition that caused this exception</summary>
        public CpuND500.TrapCondition TrapCondition { get; set; }

        /// <summary>The category of trap (Ignorable, NonIgnorable, Fatal)</summary>
        public CpuND500.TrapCategory TrapCategory { get; set; }

        /// <summary>Human-readable description of the exception</summary>
        public string Description { get; set; }

        /// <summary>Address where the trap occurred (usually PC)</summary>
        public uint VectorAddress { get; set; }

        /// <summary>Memory address related to the trap (if applicable)</summary>
        public uint MemoryAddress { get; set; }

        /// <summary>Additional source information</summary>
        public string SourceDescription { get; set; }

        public CPUException(
            CpuND500.TrapCondition trapCondition,
            CpuND500.TrapCategory category,
            string description,
            uint vectorAddress,
            uint memoryAddress,
            string source = "")
        {
            TrapCondition = trapCondition;
            TrapCategory = category;
            Description = description;
            VectorAddress = vectorAddress;
            MemoryAddress = memoryAddress;
            SourceDescription = source;
        }
    }

    /// <summary>
    /// Exception thrown when code tries to access a linked segment that has not been loaded.
    /// Linked segments reference external SEG files that must be loaded before execution.
    /// </summary>
    public class UnloadedLinkedSegmentException : Exception
    {
        /// <summary>The segment number that was accessed</summary>
        public uint SegmentNumber { get; }

        /// <summary>The name of the external SEG file</summary>
        public string SegmentFileName { get; }

        /// <summary>The program counter where the access occurred</summary>
        public uint PC { get; }

        public UnloadedLinkedSegmentException(uint segmentNumber, string segmentFileName, uint pc)
            : base($"UNLOADED LINKED SEGMENT: Segment {segmentNumber} (octal {Convert.ToString((int)segmentNumber, 8)}) requires '{(string.IsNullOrEmpty(segmentFileName) ? "<UNNAMED>" : segmentFileName)}.seg' which is not loaded. PC=0x{pc:X8}")
        {
            SegmentNumber = segmentNumber;
            SegmentFileName = segmentFileName;
            PC = pc;
        }
    }
}
