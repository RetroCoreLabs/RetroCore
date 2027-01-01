//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// RETT - Return from Trap Handler
        ///
        /// Opcode: 0x0083 (hex) / 000203 (octal) / 131 (decimal)
        /// Class: CALL
        /// Prefixes: NONE
        /// Variant: 0 of 1
        ///
        /// Format: RETT
        ///
        /// Operands: None (zero-operand instruction)
        ///
        /// Assembly:
        ///   RETT
        ///
        /// Operation: Restore from trap handler local data field and return
        ///
        /// Description:
        ///   The RETT instruction restores the processor state from the trap handler's
        ///   local data field (at B, which was set to THA+256 by ENTT) and returns
        ///   control to the interrupted program.
        ///
        ///   Per ND-500 Reference Manual Section 13.11, RETT performs:
        ///   Step 1: Load register block from B.arg2 through B.arg40
        ///           Note: arg1 (Trapping P) is NOT restored - it's informational only
        ///   Step 2: Load OTE, TEMM from DIT (for now, use saved values from PCB)
        ///   Step 3: Merge status register (ignorable bits from saved, non-ignorable from DIT)
        ///   Step 5: Restore B register (loaded last to avoid changing frame pointer early)
        ///   Step 6: Clear inside trap handler flag
        ///   Step 7: Resume execution at P (arg2)
        ///
        /// Register Block Layout in Trap Frame (set by ENTT):
        ///   B+20   arg1     Trapping P (NOT restored by RETT)
        ///   B+24   arg2     P register (return PC)
        ///   B+28   arg3     L register
        ///   B+32   arg4     B register (pre-trap value)
        ///   B+36   arg5     R register
        ///   B+40   arg6     I1
        ///   ... (see ENTT for full layout)
        ///   B+140  arg31    OTE1
        ///   B+144  arg32    OTE2
        ///
        /// Trap conditions: none of its own. It does not ask whether a handler is active; there is no such test in either microprogram
        /// (ND-500 011737B to 012024B, ND-5000 014347B to 014516B).
        ///
        /// Data status bits: Restored from saved register block
        ///
        /// Reference: ND-500 Reference Manual, Chapter 6.4 and Section 13.11
        /// </summary>
        void Rett()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 0)
            {
                // DEBUG: Logger.Log($"ND-500: RETT expects 0 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                cpu.TrapIllegalOperand(regs.PC, "RETT requires 0 operands");
                return;
            }

            // The domain's trap state
            byte currentDomain = (byte)regs.CAD;
            var pcb = cpu.GetPCB(currentDomain);

            // Without a handler the registers are loaded from B all the same. It gave an instruction sequence error here until 2027-01-01.
            bool wasInHandler = pcb.InsideTrapHandler;
            if (!wasInHandler)
            {
                cpu.TrapReturnsOutsideHandlerCount++;   // counted, not just logged - see DumpTrapReturns
            }

            // B currently points to trap frame (THA + 256, set by ENTT)
            uint trapFrameBase = regs.B;
            int trapNumber = pcb.PendingTrapNumber;

            // DEBUG: Logger.Log($"ND-500: RETT Trap {trapNumber}: Restoring from trap frame at 0x{trapFrameBase:X8}", Logger.LogLevel.Machine);

            // Step 1: Read saved register values from trap frame
            // Note: arg1 (Trapping P at B+20) is NOT restored per documentation
            uint savedPC = ReadMemory(trapFrameBase + 24, 4);   // arg2: return PC
            // Record the base and BOTH candidate slots: +24 (what we use) and +20 (slot 1 by the
            // carved microcode table). If a return resumed at NEITHER, the frame is not one we
            // built and the BASE is what to doubt, not the offset. [diag 2026-08-29]
            cpu.NoteTrapReturn(trapFrameBase, ReadMemory(trapFrameBase + 20, 4), savedPC, trapNumber);
            uint savedL = ReadMemory(trapFrameBase + 28, 4);    // arg3: L
            uint savedB = ReadMemory(trapFrameBase + 32, 4);    // arg4: B
            uint savedR = ReadMemory(trapFrameBase + 36, 4);    // arg5: R

            // I1-I4
            uint savedI1 = ReadMemory(trapFrameBase + 40, 4);
            uint savedI2 = ReadMemory(trapFrameBase + 44, 4);
            uint savedI3 = ReadMemory(trapFrameBase + 48, 4);
            uint savedI4 = ReadMemory(trapFrameBase + 52, 4);

            // A1-A4
            uint savedA1 = ReadMemory(trapFrameBase + 56, 4);
            uint savedA2 = ReadMemory(trapFrameBase + 60, 4);
            uint savedA3 = ReadMemory(trapFrameBase + 64, 4);
            uint savedA4 = ReadMemory(trapFrameBase + 68, 4);

            // E1-E4
            uint savedE1 = ReadMemory(trapFrameBase + 72, 4);
            uint savedE2 = ReadMemory(trapFrameBase + 76, 4);
            uint savedE3 = ReadMemory(trapFrameBase + 80, 4);
            uint savedE4 = ReadMemory(trapFrameBase + 84, 4);

            // ST1. ST2 in the frame is for the handler to read only, see step 3.
            uint savedST1 = ReadMemory(trapFrameBase + 88, 4);

            // PS
            uint savedPS = ReadMemory(trapFrameBase + 96, 4);

            // TOS, LL, HL
            uint savedTOS = ReadMemory(trapFrameBase + 100, 4);
            uint savedLL = ReadMemory(trapFrameBase + 104, 4);
            uint savedHL = ReadMemory(trapFrameBase + 108, 4);

            // CED, CAD
            uint savedCED = ReadMemory(trapFrameBase + 116, 4);
            uint savedCAD = ReadMemory(trapFrameBase + 120, 4);

            // CTE1, CTE2, MTE1, MTE2
            uint savedCTE1 = ReadMemory(trapFrameBase + 148, 4);
            uint savedCTE2 = ReadMemory(trapFrameBase + 152, 4);
            uint savedMTE1 = ReadMemory(trapFrameBase + 156, 4);
            uint savedMTE2 = ReadMemory(trapFrameBase + 160, 4);

            // TEMM1, TEMM2
            uint savedTEMM1 = ReadMemory(trapFrameBase + 164, 4);
            uint savedTEMM2 = ReadMemory(trapFrameBase + 168, 4);

            // ABORT GUARD - every read above is done, nothing has been committed yet.
            //
            // A fault in this engine does NOT unwind. RaiseTrap sets the sticky InstructionAborted
            // flag, CpuND500.Memory.cs:173 then returns 0 for every remaining read, and execution
            // runs on to the end of this method. Without this check a fault part-way through the
            // block above would restore ZEROS into L, R, I1-I4, A1-A4, E1-E4, ST1/ST2, PS, TOS,
            // LL, HL, CED, CAD and B - and then jump to PC=0. The contract is stated in our own
            // tree at CpuND500.Trap.cs:430: "Every mid-instruction memory-access commit must check
            // InstructionAborted and bail before storing."
            //
            // This is not hypothetical for RETT specifically: the matching ENTT is MEASURED to
            // fault while writing this very frame (TRAP 46B at trapFrameBase + 216, the 220-byte
            // trap data field straddling a page boundary), so the frame RETT reads back is exactly
            // the memory known to page out.
            //
            // WHY IT IS SAFE TO BAIL HERE, in the terms ND-05.009.4 6.4 sets. Everything below is
            // per-ATTEMPT work that the retry redoes, not per-TRAP work that must happen exactly
            // once. In particular pcb.InsideTrapHandler must STAY set and cpu.TrapSeqPop must NOT
            // run: the page fault is serviced and this same RETT is re-executed, and the retry
            // needs both still in place, or the trap enables and the call in progress are lost.
            // Contrast ENTT, where clearing the causing status bit
            // IS per-trap work and therefore has to be hoisted to entry rather than sitting after
            // a guard - a guard placed without asking that question creates a new defect instead
            // of fixing one.
            if (cpu.InstructionAborted)
            {
                cpu.CountAbortGuard(AbortGuardSite.Rett);
                return;
            }

            // DEBUG: Logger.Log($"ND-500:   Restoring: B=0x{savedB:X8} L=0x{savedL:X8} TOS=0x{savedTOS:X8} PC=0x{savedPC:X8}", Logger.LogLevel.Machine);

            // Step 2: Get OTE from saved values (per documentation, should come from DIT,
            // but for now use the values saved by InvokeTrapHandler before ENTT cleared them)
            uint savedOTE1 = wasInHandler ? pcb.SavedOTE1 : regs.OTE1;
            uint savedOTE2 = wasInHandler ? pcb.SavedOTE2 : regs.OTE2;

            // Step 3: which status bits a handler may change. ND-500 (011770B, constant 07773777740B): bits 5-19 and 21-29. ND-5000 (014425B,
            // constant 07776777740B): bits 5-17 and 19-29. The others, PIA, PSD, DT and DE among them, and the whole of ST2 come from the copy that
            // ENTT kept outside the frame, so a handler cannot give its program privilege.
            //
            // The bit of the trap is not cleared here. ENTT cleared it in the frame, and a handler that sets it there gets the trap again: "Setting
            // a trap bit will cause a new trap immediately on return" (6.4). It was cleared a second time here until 2027-01-01.
            uint fromFrame = cpu.Generation == Servicer.Nd500Generation.ND500 ? 0x3FEFFFE0u : 0x3FFBFFE0u;
            cpu.ReadKeptTrapStatus(pcb, out uint keptST1, out uint keptST2);
            savedST1 = (savedST1 & fromFrame) | (keptST1 & ~fromFrame);
            uint savedST2 = keptST2;

            // The frame RETT reads is regs.B, NOT recomputed from THA. If the handler
            // left B anywhere other than where ENTT put it, every value below comes from
            // the wrong place, so print the base alongside what it yielded.
            LogHeapNote($"RETT trap={trapNumber} frame=0x{trapFrameBase:X8} -> TOS=0x{savedTOS:X8} B=0x{savedB:X8} PC=0x{savedPC:X8}");

            // Restore all registers
            // Core registers
            regs.L = savedL;
            regs.R = savedR;

            // Integer registers
            regs.I1 = savedI1;
            regs.I2 = savedI2;
            regs.I3 = savedI3;
            regs.I4 = savedI4;

            // Float registers
            regs.A1 = savedA1;
            regs.A2 = savedA2;
            regs.A3 = savedA3;
            regs.A4 = savedA4;

            // Extension registers
            regs.E1 = savedE1;
            regs.E2 = savedE2;
            regs.E3 = savedE3;
            regs.E4 = savedE4;

            // Status registers, as put together in step 3
            // A SOLO region that was open is open again, and its time starts again.
            const uint PsdBit = 1u << 4;
            if ((savedST1 & PsdBit) != 0 && !regs.ST.PSD)
            {
                cpu.ProcessSwitchTimeoutCounter = 0;
            }

            // A programmed trap that was given to the process while it was in the handler stays on (ND-5000 014432B to 014467B).
            regs.ST.ST1 = savedST1 | (regs.ST.ST1 & (uint)CpuND500.TrapCondition.PRT);
            regs.ST.ST2 = savedST2;

            // Process segment
            regs.PS = savedPS;

            // Stack registers
            regs.TOS = savedTOS;
            regs.LL = savedLL;
            regs.HL = savedHL;

            // The handler is ended in ITS domain, before the change to the trapping one (ND-5000 014435B, 014436B; the domain changes at 014462B).
            cpu.WriteDomainInsideTrapHandler(false);

            // Domain registers
            uint handlerDomain = regs.CED;
            regs.CED = savedCED;
            regs.CAD = savedCAD;
            if (regs.CED != handlerDomain)
            {
                cpu.TakeStateOfDomain();
            }

            // Trap enable registers (from saved values, not trap frame)
            regs.OTE1 = savedOTE1;
            regs.OTE2 = savedOTE2;
            regs.CTE1 = savedCTE1;
            regs.CTE2 = savedCTE2;
            regs.MTE1 = savedMTE1;
            regs.MTE2 = savedMTE2;
            regs.TEMM1 = savedTEMM1;
            regs.TEMM2 = savedTEMM2;

            // BPT, DR, STO and STU that are enabled do not trap again: the instruction that finds them sets them (ND-500 012001B to 012024B,
            // constant 3204000000B). The trace conditions do not come for this instruction either.
            regs.ST.ST1 &= ~((regs.OTE1 | regs.MTE1) & 0x1A100000u);
            cpu.SkipTraceOnce();

            // Step 5: Restore B register (last, since we were using it to access trap frame).
            //
            // *** DO NOT DELETE THIS ON THE STRENGTH OF "RETT HAS NO B WRITE PORT". ***
            // That statement is TRUE, and it is NOT SUFFICIENT. It was carved twice, independently,
            // on both microcode generations on 2026-08-31, and acting on it broke twelve tests:
            //
            //   B30 MICRO-5800-B30: B has exactly ONE write port, destination 228 D,DAC,REG04
            //     (see OperandRouter.cs - D,DAC,B and D,DAC,SUMB are never used). EIGHT microwords
            //     drive it: LOADB, 000772, 004366, 004407, 004452, LOADCT_B 011135,
            //     LOADRB_B 011540, 014755. RETT spans 014347 (RETT1) to 014514 (RETT_END) and
            //     none of the eight is inside it.
            //   Classic CONT-STORE-10611: TWELVE D,B writers; RETT's body 011737-011775 read word
            //     by word contains none of them (the nearest, 011730, is seven words earlier and
            //     belongs to another routine).
            //
            // WHY THE HARDWARE STILL ENDS UP WITH B RESTORED. The real trap handler does NOT
            // return through RETT alone. machine/locore.c trapex ends every NDIX kernel trap
            // handler with `lregbl $CNTXMASK,r3` - an explicit register-block load - and THAT is
            // what restores B. It has a write port: LOADRB_B @011540, reached from the LREGBL
            // chain at 011425. On the classic image the same job is a computed-index register
            // write table entered by JMPREL (010424 D,L / 010425 D,B / 010426 D,R / ...).
            //
            // So the division on real hardware is:
            //     RETT    restores P, L, status and the trap flag - and NOT B.
            //     LREGBL  restores the register block, B included.
            //
            // OUR TRAP-RETURN PATH DOES NOT MODEL THE HANDLER'S LREGBL. Until it does, this
            // assignment stands in for it. Removing it took RetroCore.CPU.ND500.Tests from
            // 2264 passed / 0 failed to 2252 / 12, and the twelve are not RETT-semantics tests -
            // they are spread over FIVE files and are mostly REAL PROGRAM EXECUTION: the NC-A06 C
            // compiler prompt and help, CPU-STAT, CAT-500, the byte-exact compile and link against
            // the C emulator, and the CALL/ENT* interlock surviving a page-fault trap. Those break
            // because after a trap return B is wrong and the retried ENTS builds the wrong frame.
            //
            // THE CORRECT REPAIR is to model the handler's register-block load, and only then
            // remove this. Deleting it first is a faithful-to-the-microcode change that stops real
            // programs running. Standoff sections 144, 145, 147, 148.
            regs.B = savedB;

            // Step 6: Clear trap handler flag
            pcb.InsideTrapHandler = false;

            // Step 6b: Restore the pending CALL/ENT* sequence-interlock state that the matching
            // ENTT saved. Without this, a page fault during a callee's entry instruction
            // (ENTS/ENTM/...) would resume with the interlock cleared by the kernel handler's
            // own CALL/ENT* pairs, and the retried entry instruction would raise a FALSE
            // Instruction-Sequence-Error. The interlock is genuine hardware state carried in
            // the trap-saved IDU status (MICRO-5800-B30, C,SEQ via ENTT1 @014042). Keyed on the
            // trap frame address, not the resume PC - the kernel rewrites that.
            cpu.TrapSeqPop(trapFrameBase);

            // Step 7: Return to saved PC (retry the trapping instruction)
            regs.PC = savedPC;

            // DEBUG: Logger.Log($"ND-500: RETT Trap {trapNumber} handler complete, returning to PC=0x{regs.PC:X8}", Logger.LogLevel.Machine);
        }
    }
}
