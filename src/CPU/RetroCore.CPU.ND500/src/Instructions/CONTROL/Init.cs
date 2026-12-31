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
        /// INIT - Initialize stack
        /// 
        /// Format: INIT &lt;&lt;bottom of stack/r/W&gt;&gt;, &lt;stack demand main/r/W&gt;, &lt;total stack demand/r/W&gt;
        /// 
        /// Assembly:
        ///   INIT (initialize stack) Hex 0x00DC
        /// 
        /// Operation:
        ///   &lt;&lt;bottom of stack&gt;&gt; → B
        ///   &lt;&lt;bottom of stack&gt;&gt; + &lt;total stack demand&gt; → TOS
        ///   &lt;&lt;bottom of stack&gt;&gt; + &lt;stack demand main&gt; → B.SP
        ///   0 → B.PREVB
        ///   0 → B.RETA → L
        ///   number of arguments → B.N
        ///   addresses of arguments → B.arg
        /// 
        /// Description:
        ///   Initialize a new stack for the main program or initial module.
        ///   This is typically the first instruction executed when a program starts.
        ///   
        ///   Similar to ENTM, but:
        ///   - PREVB and RETA are set to 0 (marks bottom of call chain)
        ///   - No old TOS to save (this IS the first stack)
        ///   - Usually called at program startup, not via CALL
        ///   
        ///   The zeros in PREVB and RETA serve as sentinels:
        ///   - RET with PREVB=0 triggers stack underflow trap
        ///   - Prevents returning past the bottom of the call stack
        ///   
        ///   Example:
        ///     ; Program startup
        ///     ORG 0x100
        ///   START:
        ///     INIT MAIN_STACK, 1000H, 8000H
        ///     ; B = MAIN_STACK
        ///     ; TOS = MAIN_STACK + 8000H
        ///     ; B.SP = MAIN_STACK + 1000H
        ///     ; B.PREVB = 0
        ///     ; B.RETA = 0
        ///     
        ///     ; Now can call subroutines
        ///     CALL SUB1, 0
        ///     ...
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Stack overflow (STO) if stack demand main >= total demand
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.9
        /// </summary>
        void Init()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: INIT expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands (all direct operands)
            // DEBUG: Debug.WriteLine($"INIT: Op[0] Mode={fi.Operands[0].Mode}, ConstantValue={fi.Operands[0].ConstantValue}");
            // DEBUG: Debug.WriteLine($"INIT: Op[1] Mode={fi.Operands[1].Mode}, ConstantValue={fi.Operands[1].ConstantValue}");
            // DEBUG: Debug.WriteLine($"INIT: Op[2] Mode={fi.Operands[2].Mode}, ConstantValue={fi.Operands[2].ConstantValue}");

            uint bottomOfStack = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint stackDemandMain = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);
            uint totalStackDemand = (uint)ReadOperandValue(fi.Operands[2], DataType.W, 4);

            // DEBUG: Debug.WriteLine($"INIT: bottomOfStack={bottomOfStack}, stackDemandMain={stackDemandMain}, totalStackDemand={totalStackDemand}");

            // ABORT GUARD - after the three operand reads, before the overflow test below.
            //
            // INIT had no abort check at all, while every other entry instruction in the family
            // carries one. A fault does not unwind: RaiseTrap sets the sticky flag,
            // CpuND500.Memory.cs:173 returns 0 for the remaining reads, writes become silent
            // no-ops, and execution runs to the end of this method
            // (contract: CpuND500.Trap.cs:430). Unguarded, INIT commits B (STEP 1), TOS (STEP 2)
            // and L (STEP 3) regardless.
            //
            // It has to sit ABOVE the overflow test, not just above those commits, because 0 is
            // load-bearing in that test: with both demands faulted to 0 the condition
            // "stackDemandMain >= totalStackDemand" is 0 >= 0, which is TRUE, so the page fault
            // would be reported as an INIT STACK OVERFLOW - a different architectural event, and
            // one that names the guest program as the culprit.
            //
            // Bailing here skips the STO clear at the end of the method, which is correct: that
            // clear is per-successful-INIT work (ND-05.009.4 traps chapter, manual line 2192) and
            // the retry performs it. Nothing in INIT is per-trap work that must happen exactly
            // once no matter how many times the instruction is attempted.
            if (cpu.InstructionAborted)
            {
                cpu.CountAbortGuard(AbortGuardSite.Init);
                return;
            }

            // Check for stack overflow in specification. On overflow, raise STO and RETURN
            // so the program's own STO trap handler can react; the old code set STO but fell
            // through and built the frame anyway (STO is an IGNORABLE trap, so
            // TrapStackOverflow does not throw - an explicit return is required). Mirrors the
            // C reference Init.c.
            //
            // What ND-05.009.4 says: 13.9 INIT "A value of <stack demand of main program> greater
            // than or equal to <total system stack demand> will cause a stack overflow trap
            // condition" (6.5.3.1: "greater than"); 6.5.3.1 "The STO status bit is set/reset for
            // each ... INIT ..."; STO is Ignorable (Table 10) and 6.1 "Ignorable trap conditions
            // ... may be disabled and will have no effect on program execution".
            // Kept by the owner's decision 2026-11-23: we believe the microcode carries corrections the
            // manual's text was never updated for (a belief, not a measurement).
            // NOT DOCUMENTED (open, docs/CORPUS-FAILURES.md "Part 2", nd-lang docs/BUGS.md P7):
            // comparing the two 32-bit SUMS instead of the demands (differs only when a sum passes
            // 2**32) and writing nothing when STO is enabled. Taken from the control store, which
            // is not evidence (CONT-STORE-10611, INIT entry 000321B, body 012604B-012614B):
            //     012605B  AM#32 := bottom + main demand
            //     012606B  AL#30 := bottom + total demand ; JSR 002362B
            //     002362B  AM#32 - AL#30, condition = carry  (carry: AM#32 >= AL#30, unsigned)
            //     002363B  S1 := S1 AND NOT bit 27 (STO)     no carry -> POPRET, build the stack
            //     002364B  TE AND bit 27, condition = zero
            //     002365B  S1 := S1 OR bit 27 (STO)          zero (not enabled) -> POPRET,
            //                                                enabled -> 000627B, the trap entry
            //     012607B-012614B  PREVB, L, SP, TOS, B, RETA written
            // So with STO enabled INIT goes to the trap entry before it writes anything; with
            // STO NOT enabled the status bit is set and B, TOS and the frame are built anyway
            // (ND-05.009.4 6.5.3: a disabled ignorable trap has no effect on program
            // execution). The test compares the two 32-bit SUMS, as the microcode does, not
            // the two demands. This used to return without building anything in both cases.
            // Same rule as ENTS/ENTSN (Ents.cs, Entsn.cs).
            bool stackOverflowed = bottomOfStack + stackDemandMain >= bottomOfStack + totalStackDemand;
            if (stackOverflowed)
            {
                // DEBUG: Logger.Log($"ND-500: INIT stack overflow - main demand {stackDemandMain} >= total {totalStackDemand}", Logger.LogLevel.Machine);
                bool stoEnabled = cpu.IsIgnorableTrapEnabled((ulong)CpuND500.TrapCondition.STO);
                regs.ST.STO = true;
                cpu.TrapStackOverflow(regs.PC, "INIT stack overflow specification");
                if (stoEnabled || cpu.InstructionAborted)
                {
                    return;
                }
            }

            // Stack frame offsets
            const uint OFFSET_PREVB = 0;
            const uint OFFSET_RETA = 4;
            const uint OFFSET_SP = 8;
            const uint OFFSET_N = 16;
            const uint OFFSET_ARG1 = 20;

            // STEP 1: Set B to bottom of stack
            regs.B = bottomOfStack;

            // STEP 2: Set TOS (top of stack limit)
            regs.TOS = bottomOfStack + totalStackDemand;

            // STEP 3: Initialize stack frame header with sentinel values
            WriteMemory(regs.B + OFFSET_PREVB, 0, 4);  // PREVB = 0 (bottom sentinel)
            WriteMemory(regs.B + OFFSET_RETA, 0, 4);   // RETA = 0 (bottom sentinel)
            regs.L = 0;  // L also cleared

            // STEP 4: Set initial SP
            WriteMemory(regs.B + OFFSET_SP, bottomOfStack + stackDemandMain, 4);

            // STEP 5: If called with arguments (unusual for INIT), copy them
            // Normally INIT is executed directly, not via CALL. Then the cell N is left as it was: 13.9
            // names only SP, PREVB and RETA, and the ND-500 writes no more (012607B to 012614B).
            uint argCount = cpu.PendingCallArgCount;
            if (argCount != 0)
            {
                WriteMemory(regs.B + OFFSET_N, argCount, 4);
            }

            for (uint i = 0; i < argCount && i < 256; i++)
            {
                uint argAddr = cpu.PendingCallArgAddresses[i];
                WriteMemory(regs.B + OFFSET_ARG1 + (i * 4), argAddr, 4);
            }

            // Clear pending call state
            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;

            // The STO status bit is set/RESET for each ENTS/ENTSN/ENTB/INIT/ENTM/GETB
            // instruction (ND-05.009.4, traps chapter, manual line 2192). Reaching here means
            // either the demands were valid (STO cleared) or they overflowed with STO not
            // enabled (STO stays set, the stack is built anyway).
            // 002363B clears STO before the test; 002365B sets it again on an overflow.
            regs.ST.STO = stackOverflowed;

            // DEBUG: Logger.Log($"ND-500: INIT stack at B=0x{regs.B:X8}, TOS=0x{regs.TOS:X8}, SP=0x{bottomOfStack + stackDemandMain:X8}", Logger.LogLevel.Machine);
        }
    }
}
