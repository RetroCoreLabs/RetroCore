//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {
        #region Stack Handling Instructions

        /*
		 * ND-100 Stack Frame Layout
		 * =========================
		 *
		 * References:
		 *   ND-06.014.02 ND-100 Reference Manual (Jan 1982) | Chapter 3.4.2.1, page 3-85
		 *   ND-06029-1-EN ND-110 Instruction Set            | Page 108
		 *
		 * The B register always points into a "stack frame". Frame header fields
		 * are at fixed negative offsets from B:
		 *
		 *   Address        Octal    Field       Description
		 *   ─────────────  ───────  ──────────  ──────────────────────────────────
		 *   B - 0x80       -200₈    LINK        Return address (set to L+1 by ENTR/INIT)
		 *   B - 0x7F       -177₈    PREVB       Previous stack frame's B value
		 *   B - 0x7E       -176₈    STP         Start address of next stack frame
		 *   B - 0x7D       -175₈    SMAX        Top of stack (overflow limit)
		 *   B - 0x7C       -174₈    (reserved)  Reserved for system use
		 *   B - 0x7B       -173₈    ERRCODE     Error code saved by ELEAV
		 *
		 * Stack memory layout for a single frame:
		 *
		 *   low addr   ┌─────────────────┐  ← frame_start = B - 0x80
		 *              │ LINK            │  frame_start + 0
		 *              │ PREVB           │  frame_start + 1
		 *              │ STP             │  frame_start + 2
		 *              │ SMAX            │  frame_start + 3
		 *              │ (reserved)      │  frame_start + 4
		 *              │ ERRCODE         │  frame_start + 5
		 *              ├─────────────────┤  ← frame_start + 6 (first local variable)
		 *              │ local vars      │  accessed via negative B offsets
		 *              │ ...             │  e.g. LDA -0x73,B
		 *              │                 │
		 *   high addr  └─────────────────┘  ← B register points here (frame_start + 0x80)
		 *
		 * INIT creates the first frame:  B = stack_start + 0x80
		 * ENTR chains a new frame:       B = current_STP + 0x80
		 * LEAVE/ELEAV pops a frame:      B = PREVB
		 *
		 * The stack-handling instructions are page-fault tolerant on the ND-110.
		 */

        // Frame header field offsets (subtracted from B to get the memory address)
        private const int SF_LINK = 0x80;       // 200₈
        private const int SF_PREVB = 0x7F;      // 177₈
        private const int SF_STP = 0x7E;        // 176₈
        private const int SF_SMAX = 0x7D;       // 175₈
        private const int SF_RESERVED = 0x7C;   // 174₈
        private const int SF_ERRCODE = 0x7B;    // 173₈

        // Number of words in the frame header (LINK through ERRCODE)
        private const int SF_HEADER_SIZE = 6;

        // Distance from frame start to B register (200₈ = 128₁₀)
        private const int SF_B_OFFSET = 0x80;

        /// <summary>
        /// Page table for stack FRAME accesses (LINK/PREVB/STP/SMAX/ERRCODE and the
        /// INIT frame construction). The frame is DATA: with PTM set (split I/D space)
        /// it lives in the alternative page table's view, NOT the instruction table's.
        ///
        /// This ALWAYS names <see cref="PageTable.AlternativePageTable"/>, matching the ND-110 RASK
        /// microcode, which issues every frame access as COMM,RDRQ/WRRQ,APT (verified in
        /// ND-110-RASK.uc: ENTR 001162, ENTRC 001174, ENTRB 001206, ELEAV 001213, LEAV 001224). The PTM
        /// gate lives in one place - mapVirtualToPhysical does
        /// "if (STS.PTM &amp;&amp; pt == AlternativePageTable)" (CpuND100.MMS.cs) - so naming APT here means
        /// "alternative table when PTM is set, standard table otherwise", exactly like the hardware.
        /// Do NOT re-test PTM here; that would gate the selection twice.
        ///
        /// Reading the frame via StandardPageTable under PTM=1 fetched CODE-page words
        /// as SMAX (live-proven on SINTRAN L: dspace SMAX=0xB706 vs ispace garbage
        /// 0x5986), making every ENTR of a background program take the error return -->
        /// endless "STACK OVERFLOW AT" --> session abort --> LOGOUT/RELEASE-USER -->
        /// the infinite user-file write loop on SCSI boot.
        ///
        /// Inline PARAMETERS (demand/start/maxsize/flag) are part of the instruction
        /// stream and stay on the standard page table (microcode reads them COMM,RDRQ,PT).
        /// </summary>
        private const PageTable StackFramePageTable = PageTable.AlternativePageTable;

        /// <summary>
        /// Zero-allocation accessor for stack frame header fields.
        /// All fields are at negative offsets from the B register.
        /// </summary>
        private ref struct StackFrame
        {
            private readonly CpuND100 _cpu;
            private readonly ushort _b;
            private readonly PageTable _pt;

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
            public StackFrame(CpuND100 cpu, ushort b, PageTable pt)
            {
                _cpu = cpu;
                _b = b;
                _pt = pt;
            }

            // Read frame fields
            public ushort LINK => (ushort)_cpu.ReadVirtualMemory((uint)(_b - SF_LINK), _pt);
            public ushort PREVB => (ushort)_cpu.ReadVirtualMemory((uint)(_b - SF_PREVB), _pt);
            public ushort STP => (ushort)_cpu.ReadVirtualMemory((uint)(_b - SF_STP), _pt);
            public ushort SMAX => (ushort)_cpu.ReadVirtualMemory((uint)(_b - SF_SMAX), _pt);
            public ushort ERRCODE => (ushort)_cpu.ReadVirtualMemory((uint)(_b - SF_ERRCODE), _pt);

            // Write frame fields
            public void SetLINK(ushort v) => _cpu.WriteVirtualMemory((uint)(_b - SF_LINK), v, _pt);
            public void SetPREVB(ushort v) => _cpu.WriteVirtualMemory((uint)(_b - SF_PREVB), v, _pt);
            public void SetSTP(ushort v) => _cpu.WriteVirtualMemory((uint)(_b - SF_STP), v, _pt);
            public void SetSMAX(ushort v) => _cpu.WriteVirtualMemory((uint)(_b - SF_SMAX), v, _pt);
            public void SetERRCODE(ushort v) => _cpu.WriteVirtualMemory((uint)(_b - SF_ERRCODE), v, _pt);
        }


        #region INIT

        #region INIT-ND-110 microcode
        /*
		 * ND-110 microcode reference for INIT (from microcode listing):
		 *
		 * 5INIT:
		 *   R1 = P+1                    (save P+1 for inline parameter reads)
		 *   Read mem[R6-176₈] via PT    (read STP from current frame)
		 *   R2 = B                      (save current B)
		 *   Q = mem read result         (Q = STP)
		 *   → ENTRC                     (jump to common enter code)
		 *   R1 = R1+1                   (advance past inline params)
		 *   Read mem[R5-172₈] via PT    (read inline parameter)
		 *   D+Q → B via DBR             (new B = STP + offset)
		 *   → ENTRB                     (jump to frame write code)
		 *   Q = STS                     (save status for flag check)
		 *   R1 = R1+1
		 *   Read via PT                 (read flag word)
		 *   XOR D,Q → Q                (compare flags)
		 *   AND 0,Q test F=0            (check bit 0 match)
		 *   P = R1+1, → TSTAC          (advance P, check stack)
		 *   P = P+1, → BCHNG pop       (skip to normal return)
		 */
        #endregion INIT-ND-110 microcode

        /// <summary>
        /// INIT - Initialize stack
        /// Code: 140 134
        /// Format: INIT
        ///
        ///   Next address: Stack demand (words)
        ///   Next address: Address of stack start
        ///   Next address: Maximum stack size (words)
        ///   Next address: Flag
        ///   Next address: Not used by the microprogram
        ///   Next address: Error return (stack overflow or flag error)
        ///   Next address: Normal return
        ///
        ///   Stack start + 200 =&gt; new B
        ///   (L) + 1 =&gt; new B - 200 (LINK)
        ///   Old B =&gt; new B - 177 (PREVB)
        ///   Stack start + maximum stack size =&gt; new B - 175 (SMAX)
        ///   Stack demand - 172 + new B =&gt; new B - 176 (STP)
        ///
        /// A flag error is bit 0 of the flag different from bit 0 (PTM) of the status register. The flag is read last,
        /// when the frame is written. The frame is made and B points to it also on the error return.
        ///
        /// B and P are loaded after the last memory access. A page fault leaves them as they were, and the restarted
        /// instruction writes the same words again.
        ///
        /// ND-06.014 chapter 3.4.2 and ND-06.029.1 page 110. Microcode: ND-110 001144 - 001161 (5INIT), 001171 (TSTAC).
        ///
        /// Affected: (P), (B), the new frame
        /// </summary>
        public void INIT()
        {
            GeneralRegisters r = regs.currentRegisters;
            ushort parameters = r.P;

            ushort start = (ushort)cpu.ReadVirtualMemory((ushort)(parameters + 1), PageTable.StandardPageTable);
            ushort newB = (ushort)(start + SF_B_OFFSET);
            ushort demand = EnterFrame(newB);

            ushort maximumSize = (ushort)cpu.ReadVirtualMemory((ushort)(parameters + 2), PageTable.StandardPageTable);
            ushort smax = (ushort)(start + maximumSize);
            ushort stp = CloseFrame(newB, demand, smax);

            ushort flag = (ushort)cpu.ReadVirtualMemory((ushort)(parameters + 3), PageTable.StandardPageTable);
            bool flagError = ((flag & 1) != 0) != r.STS.PTM;

            r.P = (ushort)(parameters + (!flagError && smax >= stp ? 6 : 5));
            r.B = newB;
        }

        #endregion INIT


        /// <summary>
        /// ENTR - Enter stack
        /// Code: 140 135
        /// Format: ENTR
        ///
        ///   Next address: Stack demand (words)
        ///   Next address: Error return (stack overflow)
        ///   Next address: Normal return
        ///
        ///   (B - 176) + 200 =&gt; new B
        ///   (L) + 1 =&gt; new B - 200 (LINK)
        ///   Old B =&gt; new B - 177 (PREVB)
        ///   (Old B - 175) =&gt; new B - 175 (SMAX)
        ///   Stack demand - 172 + new B =&gt; new B - 176 (STP)
        ///
        /// Stack overflow is the new STP above SMAX, both as unsigned numbers. The new frame is made and B points
        /// to it also on the error return.
        ///
        /// B and P are loaded after the last memory access. A page fault leaves them as they were, and the restarted
        /// instruction writes the same words again.
        ///
        /// ND-06.014 chapter 3.4.2 and ND-06.029.1 page 109. Microcode: ND-110 001162 - 001212 (ENTR, TSTAC, ENTRC, ENTRB).
        ///
        /// Affected: (P), (B), the new frame
        /// </summary>
        public void ENTR()
        {
            GeneralRegisters r = regs.currentRegisters;
            StackFrame oldFrame = new StackFrame(cpu, r.B, StackFramePageTable);

            ushort newB = (ushort)(oldFrame.STP + SF_B_OFFSET);
            ushort demand = EnterFrame(newB);
            ushort smax = oldFrame.SMAX;
            ushort stp = CloseFrame(newB, demand, smax);

            r.P += (ushort)(smax >= stp ? 2 : 1);
            r.B = newB;
        }

        /// <summary>
        /// First part of a new stack frame, common to INIT and ENTR: writes LINK, reads the stack demand from the
        /// word after the instruction, and writes PREVB. Microcode: ND-110 001174 (ENTRC).
        /// </summary>
        /// <param name="newB">The B register value of the new frame.</param>
        /// <returns>The stack demand in words.</returns>
        private ushort EnterFrame(ushort newB)
        {
            GeneralRegisters r = regs.currentRegisters;
            StackFrame frame = new StackFrame(cpu, newB, StackFramePageTable);

            frame.SetLINK((ushort)(r.L + 1));
            ushort demand = (ushort)cpu.ReadVirtualMemory(r.P, PageTable.StandardPageTable);
            frame.SetPREVB(r.B);
            return demand;
        }

        /// <summary>
        /// Second part of a new stack frame, common to INIT and ENTR: writes SMAX and STP.
        /// Microcode: ND-110 001206 (ENTRB).
        /// </summary>
        /// <param name="newB">The B register value of the new frame.</param>
        /// <param name="demand">The stack demand in words.</param>
        /// <param name="smax">The top of the stack.</param>
        /// <returns>The start address of the next stack frame (STP).</returns>
        private ushort CloseFrame(ushort newB, ushort demand, ushort smax)
        {
            StackFrame frame = new StackFrame(cpu, newB, StackFramePageTable);
            ushort stp = (ushort)(newB + demand - (SF_B_OFFSET - SF_HEADER_SIZE));

            frame.SetSMAX(smax);
            frame.SetSTP(stp);
            return stp;
        }


        /// <summary>
        /// LEAVE - Leave stack
        /// Code: 140 136
        /// Format: LEAVE
        ///
        ///   (B - 177) =&gt; B (PREVB)
        ///   (B - 200) =&gt; P (LINK)
        ///
        /// PREVB is read before LINK, and B and P are loaded after both reads. A page fault in either read leaves B
        /// and P as they were, and the instruction can be started again.
        ///
        /// ND-06.014 chapter 3.4.2 and ND-06.029.1 page 109. Microcode: ND-110 001224 - 001233 (LEAV, BCHNG).
        ///
        /// Affected: (P), (B)
        /// </summary>
        public void LEAVE()
        {
            GeneralRegisters r = regs.currentRegisters;
            StackFrame frame = new StackFrame(cpu, r.B, StackFramePageTable);

            ushort previousB = frame.PREVB;
            r.P = frame.LINK;
            r.B = previousB;
        }


        /// <summary>
        /// ELEAV - Error leave stack
        /// Code: 140 137
        /// Format: ELEAV
        ///
        ///   (B - 200) - 1 =&gt; B - 200 (LINK)
        ///   (A) =&gt; B - 173 (ERRCODE)
        ///   (B - 177) =&gt; B (PREVB)
        ///   (B - 200) =&gt; P (LINK)
        ///
        /// The new LINK is written back to the frame, so P gets the address of the error return.
        /// After the two writes the instruction goes on as LEAVE, which reads LINK from the frame again.
        ///
        /// If the write of ERRCODE gives a page fault, LINK is already written. The microprogram does not undo it, and
        /// the restarted instruction subtracts one more. That can only happen when the frame header crosses a page.
        /// The ND-120 writes ERRCODE first, so there it does not happen.
        ///
        /// ND-06.014 chapter 3.4.2 and ND-06.029.1 page 109. Microcode: ND-110 001213 - 001233 (ELEAV, LEAV, BCHNG),
        /// ND-120 001243.
        ///
        /// Affected: (P), (B), LINK and ERRCODE in the frame
        /// </summary>
        public void ELEAV()
        {
            GeneralRegisters r = regs.currentRegisters;
            StackFrame frame = new StackFrame(cpu, r.B, StackFramePageTable);

            bool errorCodeFirst = regs.cpuType == CpuType.ND120CX;
            if (errorCodeFirst) frame.SetERRCODE(r.A);
            frame.SetLINK((ushort)(frame.LINK - 1));
            if (!errorCodeFirst) frame.SetERRCODE(r.A);

            LEAVE();
        }

        #endregion Stack Handling Instructions
    }
}
