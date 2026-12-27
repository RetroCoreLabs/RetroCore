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
        /// ND-110-RASK.uc: ENTR 001162, ENTRC 001174, ENTRB 001206, ELEAV 001213, LEAV 001224), and
        /// matching nd100x, whose stack instructions pass UseAPT=1 for the same accesses. The PTM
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
        /// INIT — Initialize stack (create first frame)
        ///
        /// Opcode: 140 134₈
        ///
        /// Inline parameters (7 words after the instruction):
        ///   +0  demand       Number of words for local variables
        ///   +1  stack_start  Base address of stack memory
        ///   +2  max_size     Maximum stack size in words
        ///   +3  flag         Bit 0: use alternative page table (must match STS.PTM)
        ///   +4  (unused)     Reserved
        ///   +5  error_return Address for stack overflow or flag mismatch
        ///   +6  normal_return Address for successful initialization
        ///
        /// Operations (from ND-100 Reference Manual):
        ///   LINK  ← L + 1
        ///   PREVB ← B
        ///   SMAX  ← stack_start + max_size
        ///   B     ← stack_start + 200₈
        ///   STP   ← B + demand - (200₈ - header_size)
        /// </summary>
        public void INIT()
        {
            // VERBATIM port of nd100x ndfunc_init (src/cpu/cpu_instr.c).
            // P already points at the first inline parameter (past the opcode),
            // matching the C code where gPC points at param+0.
            //
            //   demand  = MemoryRead(gPC + 0, 0);
            //   start   = MemoryRead(gPC + 1, 0);
            //   maxsize = MemoryRead(gPC + 2, 0);
            //   flag    = MemoryRead(gPC + 3, 0);
            //   if ((start + 128 + demand - 122) > (start + maxsize)) { gPC += 5; return; }
            //   if ((flag & 0x01) != (STS & 0x01))                    { gPC += 5; return; }
            //   MemoryWrite(gL + 1, start, 0, 2);              LINK
            //   MemoryWrite(gB, start + 1, 0, 2);              PREVB
            //   MemoryWrite(start + maxsize, start + 3, 0, 2); SMAX
            //   gB = start + 128;
            //   MemoryWrite(gB + demand - 122, start + 2, 0, 2); STP
            //   gPC += 6;
            //
            // NOTE: no try/catch — a page fault must propagate as an internal interrupt
            // exactly like any other instruction, NOT be converted into the error return.
            // All reads/writes use the NORMAL page table (C passes UseAPT=0).
            ushort pc0 = (ushort)regs.currentRegisters.P;

            ushort demand = (ushort)cpu.ReadVirtualMemory((uint)(pc0 + 0), PageTable.StandardPageTable);
            ushort stackStart = (ushort)cpu.ReadVirtualMemory((uint)(pc0 + 1), PageTable.StandardPageTable);
            ushort maxSize = (ushort)cpu.ReadVirtualMemory((uint)(pc0 + 2), PageTable.StandardPageTable);
            ushort flag = (ushort)cpu.ReadVirtualMemory((uint)(pc0 + 3), PageTable.StandardPageTable);

            Logger.Log($"INIT: start={Numeric.Num2Str(stackStart)} demand={Numeric.Num2Str(demand)} " +
                $"max={Numeric.Num2Str(maxSize)} flag={Numeric.Num2Str(flag)}", Logger.LogLevel.Debug);

            // Stack overflow check FIRST — INT arithmetic like C (no 16-bit wrap in the compare)
            if ((stackStart + SF_B_OFFSET + demand - (SF_B_OFFSET - SF_HEADER_SIZE)) > (stackStart + maxSize))
            {
                Logger.Log("INIT: overflow → error return", Logger.LogLevel.CPU);
                regs.currentRegisters.P = (ushort)(pc0 + 5); // error return
                return;
            }

            // Flag bit 0 must match STS bit 0 (PTM), else error return.
            // The flag only gates entry — the frame writes below always use the normal PT.
            if (((flag & 1) != 0) != regs.currentRegisters.STS.PTM)
            {
                Logger.Log("INIT: flag/PTM mismatch → error return", Logger.LogLevel.Debug);
                regs.currentRegisters.P = (ushort)(pc0 + 5); // error return
                return;
            }

            // Frame writes in the exact C order: LINK, PREVB, SMAX, (B updated), STP.
            // The frame is DATA: written via the PTM-selected page table (see StackFramePageTable).
            cpu.WriteVirtualMemory(stackStart, (ushort)(regs.currentRegisters.L + 1), StackFramePageTable);              // LINK   (start + 0)
            cpu.WriteVirtualMemory((uint)(stackStart + 1), regs.currentRegisters.B, StackFramePageTable);               // PREVB  (start + 1)
            cpu.WriteVirtualMemory((uint)(stackStart + 3), (ushort)(stackStart + maxSize), StackFramePageTable);        // SMAX   (start + 3)

            regs.currentRegisters.B = (ushort)(stackStart + SF_B_OFFSET);

            // STP = B + demand - 122 == stackStart + 6 + demand (first free word after locals)
            cpu.WriteVirtualMemory((uint)(stackStart + 2),
                (ushort)(regs.currentRegisters.B + demand - (SF_B_OFFSET - SF_HEADER_SIZE)), StackFramePageTable);      // STP    (start + 2)

            regs.currentRegisters.P = (ushort)(pc0 + 6); // normal return
        }

        #endregion INIT


        /// <summary>
        /// ENTR — Enter stack (push new frame for subroutine call)
        ///
        /// Opcode: 140 135₈
        ///
        /// Inline parameters (3 words after the instruction):
        ///   +0  demand        Number of words for local variables
        ///   +1  error_return  Address for stack overflow
        ///   +2  normal_return Address for successful entry
        ///
        /// Operations (from ND-100 Reference Manual):
        ///   PREVB ← B                       save current B
        ///   SMAX  ← SMAX                    copy from parent frame
        ///   LINK  ← L + 1                   save return address
        ///   B     ← STP + 200₈              new B = parent's STP + 0x80
        ///   STP   ← demand + B              new STP (next free address)
        ///
        /// The new frame starts at the parent frame's STP value.
        /// B is set 200₈ words into the new frame, matching the INIT convention.
        ///
        /// nd100x C emulator equivalent:
        ///   gB = stp + 128;
        ///   new_STP = gB + demand - 122;   (122 = 128 - 6 = SF_B_OFFSET - SF_HEADER_SIZE)
        /// </summary>
        public void ENTR()
        {
            // VERBATIM port of nd100x ndfunc_entr (src/cpu/cpu_instr.c):
            //
            //   demand = MemoryRead(gPC + 0, 0);
            //   smax   = MemoryRead(gB - 125, 0);                SMAX
            //   if ((gB + demand - 122) > smax) { gPC += 1; return; }   overflow uses CURRENT B
            //   stp  = MemoryRead(gB - 126, 0);                  STP
            //   oldB = gB;
            //   gB   = stp + 128;                                advance stack frame
            //   MemoryWrite(gL + 1, gB - 128, 0, 2);             LINK
            //   MemoryWrite(oldB, gB - 127, 0, 2);               PREVB
            //   MemoryWrite(smax, gB - 125, 0, 2);               SMAX
            //   MemoryWrite(gB + demand - 122, gB - 126, 0, 2);  STP
            //   gPC += 2;
            //
            // NOTE: no try/catch — page faults propagate as internal interrupts.
            // Overflow compare is INT arithmetic like C (no 16-bit wrap).
            // Checking newSTP > SMAX here instead of gB + demand - 122 made RetroCore
            // take the error return earlier than the real machine whenever the parent
            // frame had locals — see DOCS\BUG_SINTRAN_M_ErrorText_Garbled.md.
            ushort pc0 = (ushort)regs.currentRegisters.P;

            ushort demand = (ushort)cpu.ReadVirtualMemory(pc0, PageTable.StandardPageTable);
            // Frame reads are DATA accesses: PTM-selected page table (see StackFramePageTable).
            // Reading SMAX via the standard table under PTM=1 fetched code-page garbage and
            // produced spurious stack overflows (the SINTRAN L SCSI-boot write loop).
            ushort smax = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.B - SF_SMAX), StackFramePageTable);

            if ((regs.currentRegisters.B + demand - (SF_B_OFFSET - SF_HEADER_SIZE)) > smax)
            {
                Logger.Log($"ENTR: overflow B+demand-122 > SMAX={Numeric.Num2Str(smax)}", Logger.LogLevel.CPU);
                regs.currentRegisters.P = (ushort)(pc0 + 1); // error return
                return;
            }

            ushort stp = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.B - SF_STP), StackFramePageTable);
            ushort oldB = regs.currentRegisters.B;

            // New frame starts at parent's STP; B points 200₈ into it, like INIT.
            regs.currentRegisters.B = (ushort)(stp + SF_B_OFFSET);

            Logger.Log($"ENTR: demand={Numeric.Num2Str(demand)} B_old={Numeric.Num2Str(oldB)} " +
                $"B_new={Numeric.Num2Str(regs.currentRegisters.B)}", Logger.LogLevel.Debug);

            // Frame writes in the exact C order: LINK, PREVB, SMAX, STP (data -> PTM-selected PT)
            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - SF_LINK), (ushort)(regs.currentRegisters.L + 1), StackFramePageTable);   // LINK
            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - SF_PREVB), oldB, StackFramePageTable);                                   // PREVB
            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - SF_SMAX), smax, StackFramePageTable);                                    // SMAX
            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - SF_STP),
                (ushort)(regs.currentRegisters.B + demand - (SF_B_OFFSET - SF_HEADER_SIZE)), StackFramePageTable);                           // STP = B + demand - 122

            regs.currentRegisters.P = (ushort)(pc0 + 2); // normal return
        }


        /// <summary>
        /// LEAVE — Leave stack (return from subroutine)
        ///
        /// Opcode: 140 136₈
        ///
        /// Operations (from ND-100 Reference Manual):
        ///   P ← LINK   (B - 200₈)   jump to return address
        ///   B ← PREVB  (B - 177₈)   restore caller's frame pointer
        /// </summary>
        public void LEAVE()
        {
            // VERBATIM port of nd100x ndfunc_leave:
            //   gPC = MemoryRead(gB - 128, 0);   LINK
            //   gB  = MemoryRead(gB - 127, 0);   PREVB
            // Frame reads are DATA accesses: PTM-selected page table (see StackFramePageTable).
            ushort link = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.B - SF_LINK), StackFramePageTable);
            ushort prevB = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.B - SF_PREVB), StackFramePageTable);

            Logger.Log($"LEAVE: B={Numeric.Num2Str(regs.currentRegisters.B)} → P={Numeric.Num2Str(link)} B={Numeric.Num2Str(prevB)}", Logger.LogLevel.Debug);

            regs.currentRegisters.P = link;
            regs.currentRegisters.B = prevB;
        }


        /// <summary>
        /// ELEAV — Error leave stack (return with error code)
        ///
        /// Opcode: 140 137₈
        ///
        /// Operations (from ND-100 Reference Manual):
        ///   (B-200₈) ← (B-200₈) - 1      decrement LINK to point at error return address
        ///   (B-173₈) ← (A)               save error code to the LEAVING frame's ERRCODE
        ///   (P)      ← (B-200₈)          jump to error return
        ///   (B)      ← (B-177₈)          restore caller's frame pointer
        ///
        /// IMPORTANT — frame selection: ALL the manual's operations are relative to the
        /// ORIGINAL B, i.e. the ERRCODE write goes to the LEAVING frame (B - 173₈)
        /// BEFORE B is restored to PREVB. This matches the nd100x C reference
        /// (ndfunc_eleav in src/cpu/cpu_instr.c):
        ///   MemoryWrite(tmp, gB - 128, ...);  LINK ← LINK-1
        ///   MemoryWrite(gA, gB - 123, ...);   A ==> ERRCODE (still old gB!)
        ///   gPC = MemoryRead(gB - 128, ...);
        ///   gB  = MemoryRead(gB - 127, ...);
        ///
        /// A previous version wrote ERRCODE to the CALLER's frame (PREVB - 173₈); that
        /// diverged from nd100x and clobbered a live word in the caller's frame
        /// (see DOCS\BUG_SINTRAN_M_ErrorText_Garbled.md).
        /// </summary>
        public void ELEAV()
        {
            // VERBATIM port of nd100x ndfunc_eleav:
            //   tmp = MemoryRead(gB - 128, 0) - 1;
            //   MemoryWrite(tmp, gB - 128, 0, 2);   LINK ← LINK - 1
            //   MemoryWrite(gA, gB - 123, 0, 2);    A ==> ERRCODE (still the LEAVING frame's gB!)
            //   gPC = MemoryRead(gB - 128, 0);      P ← decremented LINK (re-read from memory)
            //   gB  = MemoryRead(gB - 127, 0);      B ← PREVB
            // Frame accesses are DATA: PTM-selected page table (see StackFramePageTable).
            ushort tmp = (ushort)(cpu.ReadVirtualMemory((uint)(regs.currentRegisters.B - SF_LINK), StackFramePageTable) - 1);
            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - SF_LINK), tmp, StackFramePageTable);                              // LINK ← LINK - 1
            cpu.WriteVirtualMemory((uint)(regs.currentRegisters.B - SF_ERRCODE), (ushort)regs.currentRegisters.A, StackFramePageTable); // ERRCODE ← A (leaving frame)

            Logger.Log($"ELEAV: B={Numeric.Num2Str(regs.currentRegisters.B)} A={Numeric.Num2Str(regs.currentRegisters.A)} " +
                $"→ P={Numeric.Num2Str(tmp)}", Logger.LogLevel.Debug);

            regs.currentRegisters.P = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.B - SF_LINK), StackFramePageTable);  // P ← LINK (decremented)
            regs.currentRegisters.B = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.B - SF_PREVB), StackFramePageTable); // B ← PREVB
        }

        #endregion Stack Handling Instructions
    }
}
