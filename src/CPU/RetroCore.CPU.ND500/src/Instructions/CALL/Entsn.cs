//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// ENTSN - Enter stack subroutine with maximum arguments
        /// 
        /// Format: ENTSN &lt;stack demand/r/W&gt;, &lt;max no. of arg./r/W&gt;
        /// 
        /// Assembly:
        ///   ENTSN (enter stack with max args) Hex 0x00BA
        /// 
        /// Operation:
        ///   B.SP → B
        ///   oldB → B.PREVB
        ///   return address → B.RETA → L
        ///   newB + &lt;stack demand&gt; → B.SP
        ///   min(actual_args, max_args) → B.N
        ///   addresses of arguments[0..N-1] → B.ARG
        /// 
        /// Description:
        ///   Similar to ENTS, but limits the number of arguments transferred
        ///   to the stack frame. If the caller provides more arguments than
        ///   &lt;max no. of arg.&gt;, only the first max arguments are copied.
        ///   The rest are ignored.
        ///   
        ///   This is useful for:
        ///   - Variable-argument functions (like printf)
        ///   - Functions that accept optional parameters
        ///   - Protecting stack from excessive argument counts
        ///   
        ///   B.N will contain the ACTUAL number transferred (not the caller's count).
        ///   
        ///   Example:
        ///     CALL PRINTF, 5, FMT, A1, A2, A3, A4    ; 5 args
        ///   PRINTF:
        ///     ENTSN 200H, 3                          ; Accept max 3
        ///     ; B.N = 3 (not 5!)
        ///     ; B.20, B.24, B.28 contain FMT, A1, A2
        ///     ; A3, A4 were ignored
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Stack overflow (STO)
        ///   - Instruction sequence error (ISE)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.10
        /// </summary>
        void Entsn()
        {
            var fi = regs.fetchedInstruction;

            // ENTSN can only execute immediately after CALL/CALLG. Check the instruction-
            // sequence condition FIRST -- before operands and the stack-overflow check -- to
            // match the C reference (Entsn.c), which raises ISE before STO. Otherwise a
            // no-call-context ENTSN whose (garbage) frame also overflows would wrongly report
            // StackOverflow instead of InstructionSequenceError.
            if (cpu.PendingCallReturnAddress == 0)
            {
                // DEBUG: Logger.Log($"ND-500: ENTSN instruction sequence error - not preceded by CALL", Logger.LogLevel.Machine);
                cpu.TrapInstructionSequenceError(regs.PC, "ENTSN must follow CALL");
                return;
            }

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: ENTSN expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands (stack demand is in BYTES per ND-05.009.4 Section 13.10)
            uint stackDemand = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint maxArgs = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);

            // Stack frame offsets (predefined by architecture)
            const uint OFFSET_PREVB = 0;
            const uint OFFSET_RETA = 4;
            const uint OFFSET_SP = 8;
            const uint OFFSET_AUX = 12;
            const uint OFFSET_N = 16;
            const uint OFFSET_ARG1 = 20;

            // Read old B.SP (this becomes new B)
            uint oldB = regs.B;
            uint newB = ReadMemory(oldB + OFFSET_SP, 4);

            // A fault on that read leaves the value garbage; abort before it is used.
            if (cpu.InstructionAborted)
            {
                return;
            }

            // Stack overflow. What ND-05.009.4 says: 13.10 ENTSN is "similar to ENTS", ENTS "There
            // will be a stack overflow trap condition if B + <stack demand> is greater than or
            // equal to TOS"; 6.5.3.1 "The STO status bit is set/reset for each ENTS, ENTSN, ..."; STO
            // is Ignorable (Table 10) and 6.1 "Ignorable trap conditions ... may be disabled and will
            // have no effect on program execution".
            // NOT DOCUMENTED (open, docs/CORPUS-FAILURES.md "Part 2", nd-lang docs/BUGS.md P7): the
            // unsigned compare, and that with STO enabled nothing is written (6.5.7 "During": enter
            // instructions may be partially executed). Taken from the control store, which is not
            // evidence (CONT-STORE-10611, ENTS entry 000324B; ENTSN joins the same words at 002416B):
            //     002420B  AM#34 := new B + stack demand
            //     002421B  AM#34 - TOS, condition = carry   (carry: AM#34 >= TOS, unsigned)
            //     002422B  S1 := S1 AND NOT bit 27 (STO)    no carry -> 002425B, build the frame
            //     002423B  TE AND bit 27, condition = zero
            //     002424B  S1 := S1 OR bit 27 (STO)         zero (not enabled) -> 002425B,
            //                                               enabled -> 000627B, the trap entry
            // So with STO enabled the instruction goes to the trap entry before it writes
            // anything (the program's STO handler can extend the stack and retry); with STO
            // NOT enabled the status bit is set and the frame is built past TOS (ND-05.009.4
            // 6.5.3: a disabled ignorable trap has no effect on program execution). This used
            // to return without a frame in both cases, leaving B the caller's, so a program
            // recursing past its stack looped for ever in the caller's frame (nd-lang tutorial
            // T1014 on nd500x). Mirrors nd500x src/cpu/instructions/CALL/Entsn.c (commit e3828d9).
            bool stackOverflowed = newB + stackDemand >= regs.TOS;
            if (stackOverflowed)
            {
                // DEBUG: Logger.Log($"ND-500: ENTSN stack overflow! newB=0x{newB:X8} + demand={stackDemand} >= TOS=0x{regs.TOS:X8}", Logger.LogLevel.Machine);
                bool stoEnabled = cpu.IsIgnorableTrapEnabled((ulong)CpuND500.TrapCondition.STO);
                regs.ST.STO = true;
                cpu.TrapStackOverflow(regs.PC, "ENTSN stack overflow");
                if (stoEnabled || cpu.InstructionAborted)
                {
                    return;
                }
            }

            // Initialize stack frame header
            WriteMemory(newB + OFFSET_PREVB, oldB, 4);

            uint returnAddr = cpu.PendingCallReturnAddress;
            WriteMemory(newB + OFFSET_RETA, returnAddr, 4);

            WriteMemory(newB + OFFSET_SP, newB + stackDemand, 4);
            // B.AUX (offset 12) is NOT written: it belongs to the language runtime and must survive
            // a re-entry of the same frame. ND-05.009.4 lists ENTSN's initializations as those of
            // ENTS, and that list has no AUX. Measured on CONVERT-DOM (B30) - see Ents.cs STEP 7.
            // This used to write 0 here.

            // Limit argument count to maximum
            uint actualArgCount = cpu.PendingCallArgCount;
            uint transferCount = (actualArgCount < maxArgs) ? actualArgCount : maxArgs;

            // Write the ACTUAL transferred count (not caller's count!)
            WriteMemory(newB + OFFSET_N, transferCount, 4);

            // Copy only the first maxArgs argument addresses
            for (uint i = 0; i < transferCount; i++)
            {
                uint argAddr = cpu.PendingCallArgAddresses[i];
                WriteMemory(newB + OFFSET_ARG1 + (i * 4), argAddr, 4);
            }

            // Update B register

            // A memory fault on any access above must abort BEFORE the commit below: the
            // real machine loads L and releases the CALL/ENT* sequence interlock only in
            // the TERMINAL microword (MICRO-5800-B30 ENTS_END @004206 loads L via
            // D,DAC,REG05; ENTSN_3 @004254 asserts C,SEQ / INVSEQ), both alongside the
            // final WRITE and the exit to the next instruction. Earlier frame writes are
            // separate microwords, so a fault there leaves L and the interlock untouched
            // and the retried entry instruction still sees its CALL. Without this the
            // retry raises a FALSE ISE - the defect that killed vi through ENTS.
            // Mirrors the matching nd500x C file - these must not diverge.
            if (cpu.InstructionAborted)
            {
                return;
            }

            regs.B = newB;

            // L is a terminal-microword effect - committed here, not at the RETA write.
            regs.L = returnAddr;

            // Clear pending call state
            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;

            // The STO status bit is set/RESET for each ENTS/ENTSN/ENTB/INIT/ENTM/GETB
            // instruction (ND-05.009.4, traps chapter, manual line 2192). 002422B clears it and
            // 002424B sets it again on the overflow path, so it is cleared here only when this
            // ENTSN did not overflow (the overflow path with STO not enabled reaches here too).
            // Mirrors the C reference Entsn.c.
            if (!stackOverflowed)
                regs.ST.STO = false;

            // DEBUG: Logger.Log($"ND-500: ENTSN created stack frame at B=0x{newB:X8}, demand={stackDemand}, args={transferCount}/{actualArgCount} (max={maxArgs})", Logger.LogLevel.Machine);
        }
    }
}
