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
        /// ENTM - Enter module (initialize new stack)
        /// 
        /// Format: ENTM &lt;&lt;bottom of stack/r/W&gt;&gt;, &lt;stack demand main/r/W&gt;, &lt;total stack demand/r/W&gt;
        /// 
        /// Assembly:
        ///   ENTM (enter module) Hex 0x00DF
        /// 
        /// Operation (same domain):
        ///   &lt;&lt;bottom of stack&gt;&gt; → B
        ///   oldB → B.PREVB
        ///   TOS → IND(oldB.SP)
        ///   &lt;&lt;bottom of stack&gt;&gt; + &lt;total stack demand&gt; → TOS
        ///   return address → B.RETA → L
        ///   &lt;&lt;bottom of stack&gt;&gt; + &lt;stack demand main&gt; → B.SP
        ///   number of arguments → B.N
        ///   addresses of arguments → B.arg
        /// 
        /// Operation (domain change):
        ///   0 → B.PREVB
        ///   0 → B.RETA
        ///   TOS, LL, HL, THA → old domain information table
        ///   TOS, LL, HL, THA from new DIT → TOS, LL, HL, THA
        /// 
        /// Description:
        ///   ENTM is used for module initialization - starting a new stack.
        ///   It's the only entry point that can be called cross-domain.
        ///   
        ///   A module is a major program component (like a segment or library)
        ///   that needs its own independent stack space.
        ///   
        ///   When called within the same domain:
        ///   - Saves old TOS on the old stack
        ///   - Initializes a completely new stack at &lt;&lt;bottom of stack&gt;&gt;
        ///   - Updates TOS register for new stack limit
        ///   
        ///   When called cross-domain:
        ///   - Saves TOS, LL, HL, THA in domain information table
        ///   - Marks domain boundary (PREVB=0, RETA=0)
        ///   - Switches to new domain's stack
        ///   
        ///   Example (same domain):
        ///     CALL MODULE_INIT, 0
        ///   MODULE_INIT:
        ///     ENTM MODULE_STACK, 1000H, 8000H
        ///     ; New independent stack at MODULE_STACK
        ///     ; Can grow up to 8000H bytes
        ///   
        ///   Warning: Executing the same ENTM twice will overwrite
        ///   the old stack, potentially destroying return addresses!
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Stack overflow (STO) if bottom + main demand >= bottom + total demand (32-bit
        ///     sums, unsigned); STO is always set, the trap is taken only when enabled,
        ///     otherwise the frame is still built. ND-05.009.4 13.10 compares the two demands
        ///     ("greater than or equal"; 6.5.3.1 says "greater than"); the sums, and writing
        ///     nothing when STO is enabled, are not documented (taken from CONT-STORE-10611
        ///     002362B-002365B, not evidence; open in docs/CORPUS-FAILURES.md "Part 2")
        ///   - Instruction sequence error (ISE)
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.10, Chapter 3.2
        /// </summary>
        void Entm()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: ENTM expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Validate instruction sequence FIRST -- before reading operands or checking
            // stack overflow -- to match the C reference (Entm.c), which raises ISE before
            // STO. A no-call-context ENTM must report InstructionSequenceError, not
            // StackOverflow.
            if (cpu.PendingCallReturnAddress == 0)
            {
                // DEBUG: Logger.Log($"ND-500: ENTM instruction sequence error - not preceded by CALL", Logger.LogLevel.Machine);
                cpu.TrapInstructionSequenceError(regs.PC, "ENTM must follow CALL");
                return;
            }

            // Read operands: operand 0 is DIRECT, operands 1 and 2 use standard addressing
            uint bottomOfStack = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint stackDemandMain = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);
            uint totalStackDemand = (uint)ReadOperandValue(fi.Operands[2], DataType.W, 4);

            // Stack overflow. What ND-05.009.4 says: 13.10 ENTM "A value of <stack demand of main
            // program> greater than or equal to <total system stack demand> will cause a stack
            // overflow trap condition" (6.5.3.1: "greater than"); 6.5.3.1 "The STO status bit is
            // set/reset for each ... ENTM ..."; STO is Ignorable (Table 10) and 6.1 "Ignorable trap
            // conditions ... may be disabled and will have no effect on program execution".
            // Kept by the owner's decision 2026-11-23: we believe the microcode carries corrections the
            // manual's text was never updated for (a belief, not a measurement).
            // NOT DOCUMENTED (open, docs/CORPUS-FAILURES.md "Part 2", nd-lang docs/BUGS.md P7):
            // comparing the two 32-bit SUMS instead of the demands (differs only when a sum passes
            // 2**32), the check coming before the old-TOS save, and writing nothing when STO is
            // enabled (6.5.7 "During": enter instructions may be partially executed). Taken from
            // the control store, which is not evidence (CONT-STORE-10611, ENTM entry 000322B, body
            // 002367B-002402B):
            //     002371B  AM#32 := bottom + main demand   (32-bit, wraps)
            //     002372B  AL#30 := bottom + total demand  (32-bit, wraps) ; JSR 002362B
            //     002362B  AM#32 - AL#30, condition = carry  (carry: AM#32 >= AL#30, unsigned)
            //     002363B  S1 := S1 AND NOT bit 27 (STO)     no carry -> POPRET to 002373B
            //     002364B  TE AND bit 27, condition = zero
            //     002365B  S1 := S1 OR bit 27 (STO)          zero (not enabled) -> POPRET,
            //                                                enabled -> 000627B, the trap entry
            // The check runs before the old-TOS save (002373B-002376B), so with STO enabled
            // nothing is written; with STO NOT enabled the status bit is set and the new stack
            // and frame are built anyway (ND-05.009.4 6.5.3: a disabled ignorable trap has no
            // effect on program execution). The test compares the two 32-bit SUMS, not the two
            // demands. This used to return without building anything in both cases. Same check
            // as INIT (Init.cs); same rule as ENTS/ENTSN. Mirrors nd500x Entm.c.
            bool stackOverflowed = bottomOfStack + stackDemandMain >= bottomOfStack + totalStackDemand;
            if (stackOverflowed)
            {
                // DEBUG: Logger.Log($"ND-500: ENTM stack overflow - bottom+main {bottomOfStack + stackDemandMain:X8} >= bottom+total {bottomOfStack + totalStackDemand:X8}", Logger.LogLevel.Machine);
                bool stoEnabled = cpu.IsIgnorableTrapEnabled((ulong)CpuND500.TrapCondition.STO);
                regs.ST.STO = true;
                cpu.TrapStackOverflow(regs.PC, "ENTM stack overflow specification");
                if (stoEnabled || cpu.InstructionAborted)
                {
                    return;
                }
            }

            // Stack frame offsets
            const uint OFFSET_PREVB = 0;
            const uint OFFSET_RETA = 4;
            const uint OFFSET_SP = 8;
            const uint OFFSET_AUX = 12;
            const uint OFFSET_N = 16;
            const uint OFFSET_ARG1 = 20;

            uint oldB = regs.B;
            uint newB = bottomOfStack;

            // Domain change handling is not implemented - ND-500 domain switching
            // requires full domain information table (DIT) infrastructure.
            // This implementation handles same-domain ENTM only.

            // Same-domain ENTM: Save old TOS on old stack
            uint oldTOS = regs.TOS;
            uint oldSP = ReadMemory(oldB + OFFSET_SP, 4);

            // A fault on that read leaves the value garbage; abort before it is used.
            if (cpu.InstructionAborted)
            {
                cpu.CountAbortGuard(AbortGuardSite.Entm);
                return;
            }
            WriteMemory(oldSP, oldTOS, 4);  // Save TOS at old SP

            // Initialize new stack frame
            WriteMemory(newB + OFFSET_PREVB, oldB, 4);

            uint returnAddr = cpu.PendingCallReturnAddress;
            WriteMemory(newB + OFFSET_RETA, returnAddr, 4);

            WriteMemory(newB + OFFSET_SP, bottomOfStack + stackDemandMain, 4);
            // B.AUX (offset 12) is NOT written. ND-05.009.4 "ENTM" initializations performed:
            // bottom of stack -> B, oldB -> B.PREVB, TOS -> IND(oldB.SP), new TOS, return address
            // -> B.RETA -> L, B.SP, B.N, B.arg - no AUX. It is the language runtime's location and
            // survives entry (measured for ENTS, B30 - see Ents.cs STEP 7). This used to write 0.

            // ABORT GUARD - this one closes a hole between the two guards that were already here.
            //
            // The four WriteMemory calls above (old-TOS save, PREVB, RETA, SP) can each take
            // an addressing trap. A fault does not unwind: it sets InstructionAborted, later writes
            // become silent no-ops, and execution runs on to the end of the method
            // (CpuND500.Trap.cs:430). The guard at the top covers the oldSP READ and the guard
            // further down covers B and L - but regs.TOS sat BETWEEN them, so a fault on any of
            // those writes still committed a new TOS over a stack frame that was never built.
            // The frame is then half-written and TOS says it is whole.
            //
            // Guarding rather than relocating the commit is deliberate. Moving it down beside B
            // and L would assert that TOS is a terminal-microword effect the way L demonstrably is
            // (ENTS_END @004206), and that is not carved - so it stays where it is and the guard
            // does the work. Ordering never fixes this class anyway; only the check does.
            if (cpu.InstructionAborted)
            {
                cpu.CountAbortGuard(AbortGuardSite.Entm);
                return;
            }

            // Set new TOS for this stack
            regs.TOS = bottomOfStack + totalStackDemand;

            // Copy arguments
            uint argCount = cpu.PendingCallArgCount;
            WriteMemory(newB + OFFSET_N, argCount, 4);

            for (uint i = 0; i < argCount && i < 256; i++)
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
                cpu.CountAbortGuard(AbortGuardSite.Entm);
                return;
            }

            regs.B = newB;

            // L is a terminal-microword effect - committed here, not at the RETA write.
            regs.L = returnAddr;

            // Clear pending call state
            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;

            // The STO status bit is set/RESET for each ENTS/ENTSN/ENTB/INIT/ENTM/GETB
            // instruction (ND-05.009.4, traps chapter, manual line 2192). Reaching here means
            // either the demands were valid (STO cleared) or they overflowed with STO not
            // enabled (STO stays set, the stack is built anyway).
            // 002363B clears STO before the test; 002365B sets it again on an overflow.
            regs.ST.STO = stackOverflowed;

            // DEBUG: Logger.Log($"ND-500: ENTM initialized new stack at B=0x{newB:X8}, TOS=0x{regs.TOS:X8}, args={argCount}", Logger.LogLevel.Machine);

            // Cross-domain ENTM would mark PREVB=0, RETA=0 and save state to DIT.
            // Not implemented as domain switching requires full system infrastructure.
        }
    }
}
