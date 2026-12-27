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
        /// ENTF - Enter subroutine with fixed data area
        /// 
        /// Format: ENTF &lt;&lt;address of local data area/r/W&gt;&gt;
        /// 
        /// Assembly:
        ///   ENTF (enter with fixed data area) Hex 0x00DD
        /// 
        /// Operation:
        ///   &lt;&lt;address of local data area&gt;&gt; → B
        ///   oldB → B.PREVB
        ///   return address → B.RETA → L
        ///   oldB.SP → B.SP
        ///   number of arguments → B.N
        ///   addresses of arguments → B.ARG
        /// 
        /// Description:
        ///   Enter subroutine with a fixed (static) data area.
        ///   Unlike ENTS (which allocates space on the stack), ENTF uses
        ///   a pre-allocated data area at a fixed address.
        ///   
        ///   The data area address is a direct operand (4 bytes).
        ///   Variables in this area keep their values between calls.
        ///   
        ///   Use ENTF for:
        ///   - Reentrant library functions with persistent state
        ///   - Functions that need static local variables
        ///   - Performance-critical functions (no allocation overhead)
        ///   
        ///   Example:
        ///     ; Allocate fixed data area
        ///     COUNTER_DATA: .SPACE 100H
        ///     
        ///     ; Call counter function
        ///     CALL INCREMENT_COUNTER, 0
        ///     
        ///   INCREMENT_COUNTER:
        ///     ENTF COUNTER_DATA          ; Use fixed area
        ///     W1 MOVE B.COUNT, I1        ; Access persistent variable
        ///     W1 ADD $1                  ; Increment
        ///     W1 MOVE B.COUNT            ; Store back
        ///     RET
        ///   
        ///   Note: B.SP is inherited from caller (oldB.SP), not modified.
        ///   This allows the subroutine to use caller's stack for temporaries.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Instruction sequence error (ISE)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.10
        /// </summary>
        void Entf()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: ENTF expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read fixed data area address (direct operand)
            uint dataAreaAddr = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // Stack frame offsets (predefined by architecture)
            const uint OFFSET_PREVB = 0;
            const uint OFFSET_RETA = 4;
            const uint OFFSET_SP = 8;
            const uint OFFSET_AUX = 12;
            const uint OFFSET_N = 16;
            const uint OFFSET_ARG1 = 20;

            // Validate instruction sequence
            if (cpu.PendingCallReturnAddress == 0)
            {
                // DEBUG: Logger.Log($"ND-500: ENTF instruction sequence error - not preceded by CALL", Logger.LogLevel.Machine);
                cpu.TrapInstructionSequenceError(regs.PC, "ENTF must follow CALL");
                return;
            }

            // Save old B
            uint oldB = regs.B;

            // STEP 1: Set B to fixed data area (NOT stack!)
            uint newB = dataAreaAddr;

            // STEP 2: Initialize stack frame header
            WriteMemory(newB + OFFSET_PREVB, oldB, 4);

            uint returnAddr = cpu.PendingCallReturnAddress;
            WriteMemory(newB + OFFSET_RETA, returnAddr, 4);

            // STEP 3: Copy SP from old frame (inherit caller's stack pointer)
            uint oldSP = ReadMemory(oldB + OFFSET_SP, 4);

            // A fault on that read leaves the value garbage; abort before it is used.
            if (cpu.InstructionAborted)
            {
                return;
            }
            WriteMemory(newB + OFFSET_SP, oldSP, 4);

            // STEP 4: B.AUX (offset 12) is NOT written. ND-05.009.4 "ENTF - enter subroutine",
            // initializations performed: address of local data area -> B, oldB -> B.PREVB, return
            // address -> B.RETA -> L, oldB.SP -> B.SP, number of arguments -> B.N, addresses of
            // arguments -> B.ARG. AUX is the language runtime's location and survives entry - the
            // ENTS case is measured (B30, see Ents.cs STEP 7). This used to write 0 here.

            // STEP 5: Write argument count
            uint argCount = cpu.PendingCallArgCount;
            WriteMemory(newB + OFFSET_N, argCount, 4);

            // STEP 6: Copy argument addresses
            for (uint i = 0; i < argCount && i < 256; i++)
            {
                uint argAddr = cpu.PendingCallArgAddresses[i];
                WriteMemory(newB + OFFSET_ARG1 + (i * 4), argAddr, 4);
            }

            // STEP 7: Update B register to fixed area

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

            // DEBUG: Logger.Log($"ND-500: ENTF using fixed data area at B=0x{newB:X8}, args={argCount}, ret=0x{returnAddr:X8}", Logger.LogLevel.Machine);
        }
    }
}
