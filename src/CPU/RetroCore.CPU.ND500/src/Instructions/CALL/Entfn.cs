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
        /// ENTFN - Enter subroutine with fixed data area and maximum arguments
        /// 
        /// Format: ENTFN &lt;&lt;address of local data area/r/W&gt;&gt;, &lt;max no. of arg./r/W&gt;
        /// 
        /// Assembly:
        ///   ENTFN (enter fixed area with max args) Hex 0x00DE
        /// 
        /// Operation:
        ///   &lt;&lt;address of local data area&gt;&gt; → B
        ///   oldB → B.PREVB
        ///   return address → B.RETA → L
        ///   oldB.SP → B.SP
        ///   min(actual_args, max_args) → B.N
        ///   addresses of arguments[0..N-1] → B.ARG
        /// 
        /// Description:
        ///   Combines features of ENTF and ENTSN:
        ///   - Uses fixed (static) data area like ENTF
        ///   - Limits argument count like ENTSN
        ///   
        ///   The data area address is a direct operand.
        ///   Only the first &lt;max no. of arg.&gt; are transferred,
        ///   remaining arguments are ignored.
        ///   
        ///   Use ENTFN for:
        ///   - Library functions with static data and variable args
        ///   - Functions that accept optional parameters
        ///   - State machines with persistent data
        ///   
        ///   Example:
        ///     LOGGER_DATA: .SPACE 200H
        ///     
        ///     CALL LOG, 10, ...args...    ; Many arguments
        ///   LOG:
        ///     ENTFN LOGGER_DATA, 5        ; Accept max 5
        ///     ; B points to LOGGER_DATA (persistent)
        ///     ; B.N = 5 (not 10)
        ///     ; First 5 arguments in B.20+
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Instruction sequence error (ISE)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.10
        /// </summary>
        void Entfn()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: ENTFN expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands
            uint dataAreaAddr = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint maxArgs = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);

            // Stack frame offsets
            const uint OFFSET_PREVB = 0;
            const uint OFFSET_RETA = 4;
            const uint OFFSET_SP = 8;
            const uint OFFSET_AUX = 12;
            const uint OFFSET_N = 16;
            const uint OFFSET_ARG1 = 20;

            // Validate instruction sequence
            if (cpu.PendingCallReturnAddress == 0)
            {
                // DEBUG: Logger.Log($"ND-500: ENTFN instruction sequence error - not preceded by CALL", Logger.LogLevel.Machine);
                cpu.TrapInstructionSequenceError(regs.PC, "ENTFN must follow CALL");
                return;
            }

            uint oldB = regs.B;
            uint newB = dataAreaAddr;  // Fixed area (not stack)

            // Initialize stack frame header
            WriteMemory(newB + OFFSET_PREVB, oldB, 4);

            uint returnAddr = cpu.PendingCallReturnAddress;
            WriteMemory(newB + OFFSET_RETA, returnAddr, 4);

            // Inherit caller's SP (like ENTF)
            uint oldSP = ReadMemory(oldB + OFFSET_SP, 4);

            // A fault on that read leaves the value garbage; abort before it is used.
            if (cpu.InstructionAborted)
            {
                return;
            }
            WriteMemory(newB + OFFSET_SP, oldSP, 4);

            // B.AUX (offset 12) is NOT written - ENTFN initializes as ENTF (ND-05.009.4), whose list
            // has no AUX; the location belongs to the language runtime. See Ents.cs STEP 7 (B30).
            // This used to write 0 here.

            // Limit argument count to maximum (like ENTSN)
            uint actualArgCount = cpu.PendingCallArgCount;
            uint transferCount = (actualArgCount < maxArgs) ? actualArgCount : maxArgs;

            // Write the ACTUAL transferred count
            WriteMemory(newB + OFFSET_N, transferCount, 4);

            // Copy limited arguments
            for (uint i = 0; i < transferCount; i++)
            {
                uint argAddr = cpu.PendingCallArgAddresses[i];
                WriteMemory(newB + OFFSET_ARG1 + (i * 4), argAddr, 4);
            }

            // Update B register to fixed area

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

            // DEBUG: Logger.Log($"ND-500: ENTFN using fixed area at B=0x{newB:X8}, args={transferCount}/{actualArgCount} (max={maxArgs})", Logger.LogLevel.Machine);
        }
    }
}
