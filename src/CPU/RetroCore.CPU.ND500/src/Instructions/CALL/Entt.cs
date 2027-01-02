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
        /// ENTT - Enter Trap Handler
        ///
        /// Opcode: 0x00BC (hex) / 000274 (octal) / 188 (decimal)
        /// Class: CALL
        /// Prefixes: NONE
        /// Variant: 0 of 1
        ///
        /// Format: ENTT operand1, operand2
        ///
        /// Operands:
        ///   operand1: Main program stack demand (determines B.SP)
        ///   operand2: Total trap handler stack demand (determines TOS)
        ///
        /// Assembly:
        ///   ENTT operand1, operand2
        ///
        /// Example:
        ///   ENTT #220, #768
        ///
        /// Operation: Set up trap handler local data field at THA + 256
        ///
        /// Description:
        ///   The ENTT instruction sets up the local data field for a trap handler routine.
        ///   It MUST be the FIRST instruction in every trap handler.
        ///
        ///   Per ND-500 Reference Manual Section 13.10, ENTT performs:
        ///   Step 1: B := THA + 256 bytes (trap handler local data field)
        ///   Step 2: Initialize header: PREVB=0, RETA=0, SP=B+op1, AUX, N=50
        ///   Step 3: Save register block to B.arg1 through B.arg40
        ///   Step 4: Copy 10 words of program memory to arg41-50 (diagnostic)
        ///   Step 5: TOS := B + operand2 (total stack demand)
        ///   Step 6: L := B.RETA = 0
        ///   Step 7: OTE := 0 (prevent recursive traps)
        ///   Step 8: DIT[273B] := 1 (inside trap handler flag)
        ///   Step 9: Clear the specific trap status bit
        ///
        /// Trap Handler Data Field Layout (at THA + 256):
        ///   B+0    PREVB    Previous base (0 for trap frame)
        ///   B+4    RETA     Return address (0 for trap frame)
        ///   B+8    SP       Stack pointer (B + operand1)
        ///   B+12   AUX      Auxiliary (protect violation info)
        ///   B+16   N        Argument count = 50
        ///   B+20   arg1     Trapping P (PC of trapped instruction)
        ///   B+24   arg2     P register (return PC)
        ///   B+28   arg3     L register
        ///   B+32   arg4     B register (pre-trap value)
        ///   B+36   arg5     R register
        ///   B+40   arg6     I1
        ///   ... (see documentation for full layout)
        ///   B+140  arg31    OTE1
        ///   B+144  arg32    OTE2
        ///   ... etc
        ///
        /// Trap conditions: ISE if not in trap handler context
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 6.4 and Section 13.10
        /// </summary>
        void Entt()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: ENTT expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                cpu.TrapIllegalOperand(regs.PC, "ENTT requires 2 operands");
                return;
            }

            // Verify we're in trap handler context (set by InvokeTrapHandler)
            byte currentDomain = (byte)regs.CAD;
            var pcb = cpu.GetPCB(currentDomain);

            if (!pcb.InsideTrapHandler)
            {
                // DEBUG: Logger.Log($"ND-500: ENTT ERROR - Not in trap handler context at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                cpu.TrapInstructionSequenceError(regs.PC, "ENTT outside trap handler context");
                return;
            }

            // Read operands per documentation:
            // Operand 1: Main program stack demand (local_data_size) -> used for B.SP
            // Operand 2: Total trap handler stack demand (stack_demand) -> used for TOS
            uint localDataSize = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint stackDemand = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);

            // Save pre-trap register values before we modify B
            // Get trap information from PCB
            int trapNumber = pcb.PendingTrapNumber;

            // ENTT MUST BE RESTARTABLE. It writes ~220 bytes into the trap data field at
            // THA+256, which is ordinary data memory and routinely NOT resident - measured:
            // the ENTT at 0x0800415A in CPU-STAT faults before completing. A page fault is a
            // During-class trap, so the instruction re-executes from the top. That is only
            // safe while these three registers still hold their PRE-trap values on the retry,
            // which is why B/TOS/L are all committed at the END of this method, AFTER the last
            // faultable write. Do not hoist any of those assignments back up here.
            //
            // Measured signature of getting it wrong (heap trail, GETB STO trap 27):
            //   attempt 1  savedTOS=0x08000C94  savedB=0x000001A4   <- the real pre-trap state
            //   attempt 2  savedTOS=0x08001A28  savedB=0x08001728   <- frame+demand, frame base
            // 0x08001728 + 0x300 = 0x08001A28 exactly: ENTT re-snapshotting its own Step 5.
            uint savedB = regs.B;
            uint savedL = regs.L;
            uint savedTOS = regs.TOS;
            uint trappingPC = pcb.TrappingPC;
            // arg2 is NOT always arg1: After-class traps (Table 10) completed the instruction, so
            // RETT must resume at the NEXT one. Computed when the trap was dispatched.
            uint resumePC = pcb.ResumePC;

            // DEBUG: Logger.Log($"ND-500: ENTT Trap {trapNumber}: Setting up trap frame at THA+256=0x{regs.THA + 256:X8}", Logger.LogLevel.Machine);
            // DEBUG: Logger.Log($"ND-500:   Pre-trap: B=0x{savedB:X8} L=0x{savedL:X8} TOS=0x{savedTOS:X8}", Logger.LogLevel.Machine);
            // DEBUG: Logger.Log($"ND-500:   Return to: 0x{trappingPC:X8}", Logger.LogLevel.Machine);

            // Step 1: B := THA + 256 bytes (local data field follows 64-word vector table)
            uint trapFrameBase = regs.THA + 256;

            // CLEAR THE TRAP BIT UP HERE, BEFORE ANYTHING CAN FAULT. ND-05.009.4 section 6.4:
            // "Before the trap handler is entered, the status bit causing the trap is cleared."
            // That is a once-per-dispatch action, so it must survive an aborted ENTT. It used to
            // sit at the very end, which was harmless only while ENTT ran to completion no matter
            // what. With the InstructionAborted guard below, a frame-write fault returns early -
            // and leaving STO set made the CPU re-raise the SAME trap when the page-in resumed
            // the process at the ENTT. That re-dispatch overwrote pcb.TrappingPC with the ENTT's
            // own address, so RETT returned to the ENTT instead of the trapping instruction, and
            // re-entering ENTT outside a trap is an ISE by section 13.10 - MEASURED as
            // "TRAP 43B pc=0x08004161" ending the run.
            ulong trapBit = 1UL << trapNumber;
            ulong st = regs.ST.ReadBits();
            st &= ~trapBit;

            // Other pending bits go off with it, in the status that the frame gets: see ChooseClearedStatus.
            st &= ~(ulong)cpu.TrapClearedStatus;
            regs.ST.WriteBits(st);

            // The TOS snapshot is the whole question for the buddy heap: a GETB runs with
            // TOS pointed at the heap descriptor, and if that value does not survive the
            // trap the retry allocates against the wrong descriptor forever.
            LogHeapNote($"ENTT trap={trapNumber} THA=0x{regs.THA:X8} frame=0x{trapFrameBase:X8} savedTOS=0x{savedTOS:X8} savedB=0x{savedB:X8} trappingPC=0x{trappingPC:X8} resumePC=0x{resumePC:X8} local=0x{localDataSize:X} demand=0x{stackDemand:X}");

            // Save the pending CALL/ENT* sequence-interlock state under this frame's address and
            // clear the live fields, so the handler starts with a clean interlock and the trapped
            // code resumes with its own. The matching RETT pops using the same key.
            cpu.TrapSeqPush(trapFrameBase);

            // regs.B is NOT set here. Every frame write below addresses trapFrameBase
            // directly, never regs.B, so the assignment is not needed until the commit at the
            // end - and setting it here made the retry after a mid-write page fault save the
            // frame base as "pre-trap B". Committed with TOS and L below.

            // Step 2: Initialize stack frame header (5 words at B+0..B+19)
            // B+0: PREVB = 0 (marks bottom of trap handler stack)
            WriteMemory(trapFrameBase + 0, 0, 4);
            // B+4: RETA = 0 (no return address for trap frame)
            WriteMemory(trapFrameBase + 4, 0, 4);
            // B+8: SP = B + operand1 (stack pointer for handler's local data)
            WriteMemory(trapFrameBase + 8, trapFrameBase + localDataSize, 4);
            // B+12: AUX - auxiliary / fault information.
            //
            // A demand-paging kernel needs the MMU fault-location word here: NDIX reads
            // it as cx_info and machine/trap.c:510 tests (info & MMWHERE) != PFZ2 to tell
            // a demand-paging fault from a real access error. SINTRAN does NOT want it -
            // NC's code generator prints "[SINTRAN ERROR 132B]" and hangs if it finds
            // fault information in this slot - so delivery is opt-in and defaults to
            // zero, preserving existing behaviour. Mirrors nd500x Entt.c, which gates the
            // same write behind ND500X_MMU_GUEST_TABLES ("ndix_regime").
            WriteMemory(trapFrameBase + 12, cpu.DeliverTrapFaultInfo ? cpu.TrapSavedInfo : 0, 4);
            // B+16: N = 50 (argument count - matches register block layout)
            WriteMemory(trapFrameBase + 16, 50, 4);

            // Step 3: Save register block (args 1-40 at B+20..B+179)
            // arg1 (B+20): Trapping P - PC of instruction that caused trap
            WriteMemory(trapFrameBase + 20, trappingPC, 4);
            // arg2 (B+24): P register - the address RETT returns to. Equals arg1 for Before/During
            // traps (instruction is retried); for After-class traps the instruction COMPLETED and
            // this is the NEXT instruction. See CpuND500.Trap.cs AfterTrapMask.
            WriteMemory(trapFrameBase + 24, resumePC, 4);
            cpu.TrapEntersCount++;   // the denominator RETT is balanced against
            // Keep what we WROTE, so a difference at RETT proves a third party changed it rather
            // than ENTT having written the wrong value. [diag 2026-08-29]
            cpu.LastEnterFrameBase = trapFrameBase;
            cpu.LastEnterWroteAt20 = trappingPC;
            cpu.LastEnterWroteAt24 = resumePC;
            // Arm the recording watchpoint on THIS frame's arg2 slot, so anything that
            // stores over the resume address between here and RETT is caught with its PC.
            // Armed on the live frame base, never a constant - see CpuND500.Trap.cs.
            if (cpu.ArmTrapArg2Watch) cpu.WatchRecordAddress = trapFrameBase + 24;
            // arg3 (B+28): L register
            WriteMemory(trapFrameBase + 28, savedL, 4);
            // arg4 (B+32): B register (pre-trap base)
            WriteMemory(trapFrameBase + 32, savedB, 4);
            // arg5 (B+36): R register
            WriteMemory(trapFrameBase + 36, regs.R, 4);
            // arg6-9 (B+40..B+52): I1-I4
            WriteMemory(trapFrameBase + 40, regs.I1, 4);
            WriteMemory(trapFrameBase + 44, regs.I2, 4);
            WriteMemory(trapFrameBase + 48, regs.I3, 4);
            WriteMemory(trapFrameBase + 52, regs.I4, 4);
            // arg10-13 (B+56..B+68): A1-A4
            WriteMemory(trapFrameBase + 56, regs.A1, 4);
            WriteMemory(trapFrameBase + 60, regs.A2, 4);
            WriteMemory(trapFrameBase + 64, regs.A3, 4);
            WriteMemory(trapFrameBase + 68, regs.A4, 4);
            // arg14-17 (B+72..B+84): E1-E4
            WriteMemory(trapFrameBase + 72, regs.E1, 4);
            WriteMemory(trapFrameBase + 76, regs.E2, 4);
            WriteMemory(trapFrameBase + 80, regs.E3, 4);
            WriteMemory(trapFrameBase + 84, regs.E4, 4);
            // arg18-19 (B+88..B+92): ST1, ST2
            // PSD is off in the frame (ND-500 011620B, 011621B; ND-5000 013131B to 013133B).
            WriteMemory(trapFrameBase + 88, regs.ST.ST1 & ~0x10u, 4);
            WriteMemory(trapFrameBase + 92, regs.ST.ST2, 4);
            // arg20 (B+96): PS
            WriteMemory(trapFrameBase + 96, regs.PS, 4);
            // arg21-23 (B+100..B+108): TOS, LL, HL
            WriteMemory(trapFrameBase + 100, savedTOS, 4);
            WriteMemory(trapFrameBase + 104, regs.LL, 4);
            WriteMemory(trapFrameBase + 108, regs.HL, 4);
            // arg24 (B+112): THA
            WriteMemory(trapFrameBase + 112, regs.THA, 4);
            // arg25-26 (B+116..B+120): CED, CAD of the program that trapped, which is where RETT goes back to. The mother executes when she handles it.
            WriteMemory(trapFrameBase + 116, pcb.TrappedDomain, 4);
            WriteMemory(trapFrameBase + 120, pcb.TrapAlternativeDomain, 4);
            // arg27-30 (B+124..B+136): mic scratch - set to 0
            WriteMemory(trapFrameBase + 124, 0, 4);
            WriteMemory(trapFrameBase + 128, 0, 4);
            WriteMemory(trapFrameBase + 132, 0, 4);
            WriteMemory(trapFrameBase + 136, 0, 4);
            // arg31-32 (B+140..B+144): OTE1, OTE2 (saved values)
            WriteMemory(trapFrameBase + 140, pcb.SavedOTE1, 4);
            WriteMemory(trapFrameBase + 144, pcb.SavedOTE2, 4);


            // B11 PROBE (2026-09-06): dump the frame this ENTT just built, so the value a
            // program's handler PRINTS as its trap number can be matched to a slot instead of
            // guessed. PLANC prints "ND 500 TRAP NO. 7634B" for what we raise as STU (34B), and
            // ND-05.009.4 Table 5 shows the frame carries NO trap-number word at all (arg18=ST1,
            // arg19=ST2), so the printed value must come from a slot - which one is the question.
            // Same gate as the rest of this trail (ND500_HEAPLOG).
            {
                var fb = new System.Text.StringBuilder();
                fb.Append($"ENTT-FRAME trap={trapNumber} base=0x{trapFrameBase:X8} hdr:");
                for (int q = 0; q < 5; q++) fb.Append($" [{q * 4}]=0x{ReadMemory((uint)(trapFrameBase + q * 4), 4):X8}");
                fb.Append(" args:");
                for (int q = 1; q <= 24; q++) fb.Append($" a{q}=0x{ReadMemory((uint)(trapFrameBase + 20 + (q - 1) * 4), 4):X8}");
                LogHeapNote(fb.ToString());
            }            // arg33-34 (B+148..B+152): CTE1, CTE2
            WriteMemory(trapFrameBase + 148, regs.CTE1, 4);
            WriteMemory(trapFrameBase + 152, regs.CTE2, 4);
            // arg35-36 (B+156..B+160): MTE1, MTE2
            WriteMemory(trapFrameBase + 156, regs.MTE1, 4);
            WriteMemory(trapFrameBase + 160, regs.MTE2, 4);
            // arg37-38 (B+164..B+168): TEMM1, TEMM2
            WriteMemory(trapFrameBase + 164, regs.TEMM1, 4);
            WriteMemory(trapFrameBase + 168, regs.TEMM2, 4);
            // arg39-40 (B+172..B+176): mic scratch - set to 0
            WriteMemory(trapFrameBase + 172, 0, 4);
            WriteMemory(trapFrameBase + 176, 0, 4);

            // Step 4: Program memory copy (arg41-50) - skip for safety, just zero
            for (int i = 0; i < 10; i++)
            {
                WriteMemory(trapFrameBase + 180 + (uint)(i * 4), 0, 4);
            }

            // Step 5: TOS := B + operand2 (total trap handler stack demand)
            // A FAULT DOES NOT UNWIND - IT SETS A FLAG. Our memory layer signals a page fault
            // by setting InstructionAborted and turning every later access into a no-op (see
            // CpuND500.Trap.cs), so without this guard ENTT runs on past a faulted frame write
            // and commits B/TOS/L anyway. The trap data field at THA+256 is 220 bytes and
            // straddles a page boundary - MEASURED: the write at trapFrameBase+216 = 0x08001800
            // faults, ENTT falls through, and the re-executed instruction then snapshots its
            // OWN frame values as "pre-trap":
            //   attempt 1  savedTOS=0x08000C94  savedB=0x000001A4   <- the real pre-trap state
            //   attempt 2  savedTOS=0x08001A28  savedB=0x08001728   <- frame+demand, frame base
            // RETT then restores the corruption and CPU-STAT retries GETB against a
            // non-descriptor forever. Ordering alone CANNOT fix this; the commit must not
            // happen at all. Same guard as Call/Callg/Entb/Entf - ENTT was the one missing it.
            if (cpu.InstructionAborted)
            {
                return;
            }

            // Step 5: commit B/TOS/L together, after the last faultable write.
            regs.B = trapFrameBase;
            regs.TOS = trapFrameBase + stackDemand;
            pcb.PendingTrapBit = 0;

            // Step 6: L := B.RETA, which is 0 (figure 41 in 13.10; microprogram 011703B, ND-5000 014053B). It is not B.SP.
            regs.L = 0;

            // DEBUG: Logger.Log($"ND-500:   New trap frame: B=0x{regs.B:X8} L=0x{regs.L:X8} TOS=0x{regs.TOS:X8}", Logger.LogLevel.Machine);

            // Step 7: OTE := 0 (already done by InvokeTrapHandler, but ensure it)
            regs.OTE1 = 0;
            regs.OTE2 = 0;


            // The status as it is in the frame, kept once more where the handler cannot change it (ND-500 011711B to 011714B).
            // Only the ND-5000 keeps PSD there (013143B), so the SOLO region is open again after RETT.
            if (cpu.Generation == Servicer.Nd500Generation.ND500)
            {
                regs.ST.PSD = false;
            }

            cpu.KeepTrapStatus(pcb);

            // The handler runs without the process switch bits: DT, DE and PSD are off in it (ND-500 011700B,
            // 011736B; ND-5000 014134B, 014135B).
            regs.ST.DT = false;
            regs.ST.DE = false;
            regs.ST.PSD = false;

            // The ND-500 switches the address limits off for the handler; the frame has the old ones (012540B to 012543B, 011652B).
            if (cpu.Generation == Servicer.Nd500Generation.ND500)
            {
                regs.HL = regs.LL;
            }

            // DEBUG: Logger.Log($"ND-500:   Cleared trap bit {trapNumber} in ST register", Logger.LogLevel.Machine);

            // Data status bits are unaffected
            // PC continues to next instruction (trap handler body)
        }
    }
}
