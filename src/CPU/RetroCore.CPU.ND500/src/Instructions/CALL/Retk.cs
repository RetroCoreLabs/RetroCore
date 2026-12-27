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
        /// RETK - Return from subroutine (set flag)
        /// 
        /// Assembly:
        ///   RETK (set flag return from subroutine) Hex 0x0081
        /// 
        /// Operation:
        ///   1 → STATUS.K
        ///   B.RETA → P → L
        ///   B.PREVB → B
        /// 
        /// Description:
        ///   Return from a subroutine entered through ENTS, ENTSN, ENTF, or ENTFN.
        ///   Identical to RET except it sets the K flag instead of clearing it.
        ///   This allows the called subroutine to signal a condition to the caller.
        ///   
        ///   The K flag can be used for:
        ///   - Error indication (e.g., function failed)
        ///   - Boolean result (e.g., found/not found)
        ///   - Special condition signaling
        ///   
        ///   Caller can test with "IF K GO" or similar conditional branches.
        /// 
        /// Trap conditions:
        ///   - Address trap fetch (ATF)
        ///   - Stack underflow (STU)
        /// 
        /// Data status bits: Unaffected (except K set)
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 13.11
        /// </summary>
        void Retk()
        {
            // Set K flag (only difference from RET)
            regs.ST.K = true;

            // Read PREVB and RETA from stack frame
            uint prevB = ReadMemory(regs.B + 0, 4);  // B.PREVB at offset 0
            uint retAddr = ReadMemory(regs.B + 4, 4); // B.RETA at offset 4

            // ABORT GUARD - must sit HERE, before the PREVB/RETA zero tests below.
            //
            // Identical to the guard in Ret.cs:75 (added with nd500x CALL/Ret.c commit c77a8fd,
            // "same bug class as Jumpg/Jumps and the LOOP family"). RETK is RET with the K flag
            // set instead of cleared - same two reads, same three commits - and simply never got
            // the same fix. A fault does not unwind here: CpuND500.Memory.cs:173 returns 0 for an
            // aborted read and execution runs to the end of the method (CpuND500.Trap.cs:430).
            //
            // The reason this cannot be moved further down, and the reason it is worse than a
            // plain garbage commit: 0 is a RESERVED SENTINEL in both slots, so an aborted read is
            // indistinguishable from a real value and gets consumed by a branch that means
            // something else entirely.
            //   - prevB reads back 0     -> the test below calls TrapStackUnderflow. A page fault
            //                               is silently reclassified as a stack underflow.
            //   - retAddr reads back 0
            //     while prevB survived   -> no test covers it, so P and L are both committed as 0
            //                               and control jumps to address zero.
            // Guarding only "before the commits" would still let the first of those fire. The rule
            // is: guard before the first branch that reads a faultable value, not merely before
            // the stores.
            //
            // Setting regs.ST.K above is deliberately left outside the guard - RETK sets K
            // unconditionally on every execution, exactly as RET clears it unconditionally, so it
            // is not a commit that the retry can observe as having happened twice.
            if (cpu.InstructionAborted)
            {
                cpu.CountAbortGuard(AbortGuardSite.Retk);
                return;
            }

            // DEBUG: Logger.Log($"ND-500: RETK from B=0x{regs.B:X8}, PREVB=0x{prevB:X8}, RETA=0x{retAddr:X8}, K=1", Logger.LogLevel.Machine);

            // CHECK FOR DOMAIN BOUNDARY
            // From ND-500 Reference Manual Page 50:
            // "Control reverts to the calling domain when either the return address,
            //  the old base register, or both is zero when a return instruction is executed."
            // "A return instruction with 0 in PREVB or RETA will only change domains
            //  if there is a domain to return to. If CAD is unequal to CED and non-zero,
            //  return is to the domain saved in the domain information table."
            if ((prevB == 0 || retAddr == 0) && regs.CAD != regs.CED && regs.CAD != 0)
            {
                // DOMAIN BOUNDARY DETECTED - Perform cross-domain return
                // DEBUG: Logger.Log($"ND-500: RETK detected domain boundary, switching from domain {regs.CED} back to domain {regs.CAD}", Logger.LogLevel.Machine);

                bool success = cpu.PerformDomainReturn();
                if (!success)
                {
                    // PerformDomainReturn already triggered stack underflow trap
                    return;
                }

                // DEBUG: Logger.Log($"ND-500: RETK domain return complete, now in domain {regs.CED}, P=0x{regs.P:X8}", Logger.LogLevel.Machine);
            }
            else
            {
                // NORMAL RETURN - Same domain, no domain switching

                // Stack underflow if PREVB == 0 (check BEFORE updating registers)
                // Note: RETK only checks prev_b, unlike RETB/RETBK which check both
                if (prevB == 0)
                {
                    // DEBUG: Logger.Log("ND-500: RETK stack underflow (PREVB=0, no domain to return to)", Logger.LogLevel.Machine);
                    cpu.TrapStackUnderflow(regs.PC, "RETK stack underflow");
                    return;
                }

                // Restore previous stack frame
                regs.P = retAddr;     // Jump to return address (B.RETA → P)
                regs.L = retAddr;     // Set L to return address (B.RETA → L)
                regs.B = prevB;       // Restore previous B register (B.PREVB → B)

                // DEBUG: Logger.Log($"ND-500: RETK normal return to P=0x{regs.P:X8}, B=0x{regs.B:X8}", Logger.LogLevel.Machine);
            }
        }
    }
}
