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
        /// ENTS - Enter stack subroutine
        ///
        /// Format: ENTS &lt;stack demand/r/W&gt;
        ///
        /// Assembly:
        ///   ENTS (enter stack subroutine) Hex 0x00B8
        ///
        /// Operation:
        ///   B.SP → B
        ///   oldB → B.PREVB
        ///   return address → B.RETA → L
        ///   newB + &lt;stack demand&gt; → B.SP
        ///   number of arguments → B.N
        ///   addresses of arguments → B.ARG
        ///
        /// Description:
        ///   Creates a new stack frame for a subroutine call.
        ///   The &lt;stack demand&gt; is the total number of bytes needed for the local
        ///   data field, including the predefined locations (PREVB, RETA, SP, AUX, N)
        ///   which occupy the first 20 bytes.
        ///
        ///   Stack frame layout created at new B:
        ///     B+0  (PREVB) - Previous B register value
        ///     B+4  (RETA)  - Return address (also stored in L)
        ///     B+8  (SP)    - Stack pointer (B + stack demand)
        ///     B+12 (AUX)   - Auxiliary location for language processors
        ///     B+16 (N)     - Number of arguments from calling instruction
        ///     B+20+        - Argument addresses (copied from CALL instruction)
        ///     B+20+N*4+    - Local variables (uninitialized)
        ///
        ///   This instruction must be the first instruction of a subroutine
        ///   entered through CALL or CALLG. The argument count and addresses
        ///   are automatically transferred from the calling instruction.
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Stack overflow (STO) if B + stack demand >= TOS
        ///   - Instruction sequence error (ISE) if not called properly
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.10
        /// </summary>
        void Ents()
        {
            var fi = regs.fetchedInstruction;

            // STEP 1: Validate this is called from CALL/CALLG (instruction sequence check).
            // In real hardware, ENTS can only execute immediately after CALL/CALLG.
            // This MUST be checked FIRST -- before reading operands or the stack-overflow
            // check -- to match the C reference (Ents.c), which raises ISE before STO.
            // Otherwise a no-call-context ENTS whose (garbage) frame also overflows would
            // wrongly report StackOverflow instead of InstructionSequenceError.
            if (cpu.PendingCallReturnAddress == 0)
            {
                // DEBUG: Logger.Log($"ND-500: ENTS instruction sequence error - not preceded by CALL", Logger.LogLevel.Machine);
                cpu.TrapInstructionSequenceError(regs.PC, "ENTS must follow CALL/CALLG");
                return;
            }

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: ENTS expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read stack demand operand (already in BYTES per ND-05.009.4 Section 13.10)
            uint stackDemand = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);

            // Stack frame offsets (predefined by architecture)
            const uint OFFSET_PREVB = 0;
            const uint OFFSET_RETA = 4;
            const uint OFFSET_SP = 8;
            const uint OFFSET_AUX = 12;
            const uint OFFSET_N = 16;
            const uint OFFSET_ARG1 = 20;

            // STEP 2: Read old B.SP (this becomes new B)
            uint oldB = regs.B;
            uint newB = ReadMemory(oldB + OFFSET_SP, 4);

            // A fault on that read leaves newB garbage; abort before it is used.
            if (cpu.InstructionAborted)
            {
                return;
            }

            // Ordered frame log, same text as nd500x Ents.c line 89, so the two runs diff.
            if (FrameLogEnabled)
            {
                // fi.StartAddress, not regs.PC: PC is already advanced past the instruction by
                // the time a handler runs, and the C prints fi->address. Same value, or the
                // diff is off by an instruction length on every single line.
                FrameLog($"[ENTS] PC=0x{fi.StartAddress:X8} old_b=0x{oldB:X8} read[old_b+8=0x{oldB + OFFSET_SP:X8}]=new_b=0x{newB:X8} L=0x{regs.L:X8}");
            }

            // STEP 3: the stack-overflow check. It SETS A STATUS BIT AND CARRIES ON.
            //
            // THE INSTRUCTION STILL COMPLETES. Carved from the B30 [standoff 272]: both paths to
            // ENTS_STO arrive by T,PUSH (004175 pushes 004176, 004211 pushes 004212), and
            // ENTS_STO ends
            //     004214  ALU,AND A,MIC,TE B,SC6 D,SC5      the trap enable AND the STO mask
            //     004215  C,SEQ T,RETURN F,JMP COND,MZRO ADDR=TRAP
            // so with the enable clear it RETURNS - to 004176 (ENTS_N1) and to 004212, and BOTH
            // are the frame-building path. The overflow raises a trap only when enabled; the
            // frame is written either way.
            //
            // Aborting instead is what derailed the swapper: PREVB, the return address, B.SP and
            // L were never written, the caller resumed on a frame that did not exist, and the
            // run ended in a CALLG with MON number 0 from an address in nobody's code. Measured
            // in the same trace as the overflow itself.
            //
            // What ND-05.009.4 says: 13.10 ENTS "There will be a stack overflow trap condition
            // if B + <stack demand> is greater than or equal to TOS"; 6.5.3.1 STO "The STO status
            // bit is set/reset for each ENTS, ENTSN, ENTB, INIT, ENTM and GETB instruction"; STO
            // is an Ignorable trap with timing D (Table 10, 6.5.7) and 6.1 "Ignorable trap
            // conditions ... may be disabled and will have no effect on program execution", so
            // with STO not enabled the frame is built.
            // NOT DOCUMENTED (open, RetroCore.CPU.ND500.Tests/docs/CORPUS-FAILURES.md "Part 2" and
            // nd-lang docs/BUGS.md P7): that the compare is unsigned, and that with STO enabled
            // NOTHING is written before the trap - 6.5.7 "During" says enter instructions may be
            // "partially executed before the trap occurs". Those two were taken from the control
            // store, which is not evidence (no working microcode CPU confirms the reading):
            // CONT-STORE-10611, ENTS entry 000324B; ENTSN joins the same words at 002416B:
            //     002420B  AM#34 := new B + stack demand
            //     002421B  AM#34 - TOS, condition = carry   (carry: AM#34 >= TOS, unsigned)
            //     002422B  S1 := S1 AND NOT bit 27 (STO)    no carry -> 002425B, build the frame
            //     002423B  TE AND bit 27, condition = zero
            //     002424B  S1 := S1 OR bit 27 (STO)         zero (not enabled) -> 002425B,
            //                                               enabled -> 000627B, the trap entry
            // So with STO enabled the instruction goes to the trap entry BEFORE it writes
            // anything; with STO not enabled the status bit is set and the frame is built past
            // TOS (ND-05.009.4 6.5.3: a disabled ignorable trap has no effect on program
            // execution). The enable is the same OTE-or-MTE test CheckPendingTraps uses
            // (IsIgnorableTrapEnabled), so the two cannot disagree. This used to build the frame
            // even with STO enabled, so the handler ran on top of a frame already written.
            // Mirrors nd500x src/cpu/instructions/CALL/Ents.c (commit e3828d9).
            bool stackOverflowed = newB + stackDemand >= regs.TOS;
            if (stackOverflowed)
            {
                bool stoEnabled = cpu.IsIgnorableTrapEnabled((ulong)CpuND500.TrapCondition.STO);
                // DEBUG: Logger.Log($"ND-500: ENTS stack overflow! newB=0x{newB:X8} + demand={stackDemand} >= TOS=0x{regs.TOS:X8}", Logger.LogLevel.Machine);
                regs.ST.STO = true;
                // CARRY THE NUMBERS, NOT JUST THE VERDICT. "ENTS stack overflow" names the
                // instruction and nothing else, and the same words are printed whether TOS was
                // never loaded, was loaded on the wrong basis, or the frame really is too big.
                // Measured 2026-09-02: with TOS=0x00000400 delivered correctly from the domain's
                // own table, a newB in segment 1 (0x08xxxxxx) overflows it on any frame at all -
                // which says the two sides are not in the same basis, and no verdict string can
                // say that. [standoff 271b]
                cpu.TrapStackOverflow(regs.PC,
                    $"ENTS stack overflow: newB=0x{newB:X8} + demand={stackDemand} "
                    + $">= TOS=0x{regs.TOS:X8} (oldB=0x{oldB:X8} LL=0x{regs.LL:X8} HL=0x{regs.HL:X8}"
                    // PS NAMES THE PROCESS. Seven distinct PCs overflow in one octobus run and the
                    // log could not say which belonged to the swapper and which to the user
                    // domain - PS=3 is the swapper's process segment, PS=10 the domain's, so one
                    // field settles an attribution that oldB alone only hints at. Getting this
                    // wrong once already cost a whole framing (271b vs 271c).
                    + $" PS={regs.PS} CED={regs.CED})");
                // 002424B: enabled -> 000627B, nothing written. Not enabled -> 002425B, the
                // frame build continues below.
                if (stoEnabled || cpu.InstructionAborted)
                {
                    return;
                }
            }

            // STEP 4: Write old B to new frame's PREVB
            WriteMemory(newB + OFFSET_PREVB, oldB, 4);

            // STEP 5: Write return address to new frame's RETA and to L register
            // Return address comes from CPU-internal state set by CALL
            // NOTE: L is NOT loaded here. On the real machine the L load lives in the
            // TERMINAL microword (MICRO-5800-B30 ENTS_END @004206: D,DAC,REG05 ... WRITE
            // ... ADDR=GET_NEXT), so a fault on any earlier frame write must leave L
            // untouched. It is committed at the end of this method instead.
            uint returnAddr = cpu.PendingCallReturnAddress;
            WriteMemory(newB + OFFSET_RETA, returnAddr, 4);

            // STEP 6: Set new B.SP = newB + stackDemand
            WriteMemory(newB + OFFSET_SP, newB + stackDemand, 4);

            // STEP 7: B.AUX (offset 12) IS NOT WRITTEN BY ENTS. [V]
            //
            // ND-05.009.4 "ENTS - enter stack subroutine", initializations performed: B.SP -> B,
            // oldB -> B.PREVB, return address -> B.RETA -> L, newB + stack demand -> B.SP,
            // number of arguments -> B.N, addresses of arguments -> B.ARG. AUX is absent from
            // that list (as it is from ENTF's and INIT's) because it is "the auxiliary location for
            // language processors or buddy subroutines" (Figure 3, local data area layout) - the
            // language runtime owns it, and it must SURVIVE a re-entry of the same frame.
            //
            // MEASURED 2026-09-26 (B30, CONVERT-DOM-A03 on the classic 500 lane, functional vs
            // CONT-STORE-10611 microword): PLANC's ROUTINEERROR chain stores the SINTRAN error
            // code into main's B.AUX from a nested ENTD handler (0x08001266 `w1 =: b.0xC`), main
            // RETKs to the runtime, and the runtime CALLS MAIN AGAIN at the same B (0x0800166E ->
            // ENTS at 0x08000004). Main then hands B.AUX to GETXM (MON 334B) for the message text.
            // With this line writing 0 the functional lane printed "Sintran Error: ." while the
            // real microcode printed "Directory not entered." - the code survived its ENTS.
            //
            // This used to write 0 here with the comment "standard practice"; nd500x
            // (src/cpu/instructions/CALL/Ents.c, ported from this file) carries the same defect.

            // STEP 8: Write argument count to B.N
            uint argCount = cpu.PendingCallArgCount;
            WriteMemory(newB + OFFSET_N, argCount, 4);

            // STEP 9: Copy argument addresses to B.20+
            for (uint i = 0; i < argCount && i < 256; i++)
            {
                uint argAddr = cpu.PendingCallArgAddresses[i];
                WriteMemory(newB + OFFSET_ARG1 + (i * 4), argAddr, 4);
            }

            // A memory fault on ANY of the frame writes above must abort the instruction
            // BEFORE the commit below - it must not load L and must not release the
            // CALL/ENT* sequence interlock.
            //
            // MICRO-5800-B30 puts both of those in the TERMINAL microword, together with
            // the final WRITE and the exit to the next instruction:
            //   ENTS_END  @004206  ... D,DAC,REG05 ... WRITE ... ADDR=GET_NEXT
            //   ENTSN_3   @004254  ... C,SEQ ... F,RETURN INVSEQ ... WRITE ...
            // The earlier frame writes are separate microwords (ENTS_N1 @004176,
            // ENTS_3 @004216), so a fault on one of those traps out before the machine
            // ever loads L or asserts INVSEQ, and the retried ENTS still sees its CALL.
            //
            // Running on regardless is what killed vi on the C emulator: the ENTS at
            // 0x0000FC15 faulted on a frame write, fell through to set L = 0x0000F9EE and
            // clear the interlock, and the retry after pagein raised a false ISE.
            // Mirrors nd500x src/cpu/instructions/CALL/Ents.c - these must not diverge.
            if (cpu.InstructionAborted)
            {
                return;
            }

            // STEP 10: Update B register to point to new frame
            regs.B = newB;

            // STEP 10b: Load L with the return address (terminal-microword effect)
            regs.L = returnAddr;

            // STEP 11: Clear pending call state (consumed by ENTS)
            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;

            // The STO status bit is set/RESET for each ENTS/ENTSN/ENTB/INIT/ENTM/GETB
            // instruction (ND-05.009.4, traps chapter, manual line 2192). The bit must say
            // what THIS instruction did, so a successful ENTS clears the stale one. The
            // overflow path above no longer returns - the B30 builds the frame either way,
            // see STEP 3 - so clearing it unconditionally wiped the STO this same ENTS had
            // just set, and the overflow became invisible to every reader of the bit, the
            // trap dispatcher included.
            if (!stackOverflowed)
                regs.ST.STO = false;

            // DEBUG: Logger.Log($"ND-500: ENTS created stack frame at B=0x{newB:X8}, demand={stackDemand}, args={argCount}, ret=0x{returnAddr:X8}", Logger.LogLevel.Machine);

            // Domain change handling is not implemented - would require
            // full domain information table (DIT) infrastructure.
        }
    }
}
