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
        /// RET - Return from subroutine (clear flag)
        ///
        /// Assembly:
        ///   RET (clear flag return from subroutine) Hex 0x80
        ///
        /// Operation:
        ///   0 → STATUS.K
        ///   B.RETA → P → L
        ///   B.PREVB → B
        ///
        /// Description:
        ///   Return from a subroutine entered through ENTS, ENTSN, ENTF, or ENTFN.
        ///   Restores the previous stack frame by loading B from B.PREVB,
        ///   jumps to the return address stored in B.RETA, and clears the K flag.
        ///
        ///   DOMAIN SWITCHING:
        ///   If PREVB=0 and RETA=0, this indicates a domain boundary (cross-domain call).
        ///   RET will check if CAD != CED to determine if domain return is needed.
        ///   If so, it calls PerformDomainReturn() to switch back to calling domain.
        ///
        ///   Stack frame layout (B register points to):
        ///     B.0  (PREVB) - Previous B register value (0 = domain boundary)
        ///     B.4  (RETA)  - Return address (0 = domain boundary)
        ///     B.8  (SP)    - Stack pointer
        ///     B.12 (AUX)   - Auxiliary location
        ///     B.16 (N)     - Number of arguments
        ///     B.20+        - Argument addresses and local variables
        ///
        /// Trap conditions:
        ///   - Address trap fetch (ATF)
        ///   - Stack underflow (STU)
        ///
        /// Data status bits: Unaffected (except K cleared)
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.11, Page 49-50
        /// Reference: NDIX_ENTM_DOMAIN_SWITCH_PROOF.md
        /// </summary>
        void Ret()
        {
            // Clear K flag
            regs.ST.K = false;

            // Read PREVB and RETA from stack frame
            uint prevB = ReadMemory(regs.B + 0, 4);  // B.PREVB at offset 0
            uint retAddr = ReadMemory(regs.B + 4, 4); // B.RETA at offset 4

            // ABORT if either read page-faulted. Both come from the caller's frame, which
            // lives on the pageable USER STACK. The fault has already installed the trap
            // handler PC (regs.P := handler), so continuing would overwrite it - along with
            // B and L - using garbage read from an unmapped page, sending the CPU to a
            // wild address in KERNEL context. RET is on one of the hottest paths in the
            // machine, so this is the most likely of the family to bite in practice.
            //
            // Restart-safe: RET re-reads the frame after the handler RETTs, and nothing has
            // been committed at this point - the only earlier side effect is clearing the K
            // flag, which RET does unconditionally on every execution anyway.
            //
            // Mirrors nd500x CALL/Ret.c (commit c77a8fd), same bug class as Jumpg/Jumps and
            // the LOOP family. See CpuND500.Trap.cs InstructionAborted.
            if (cpu.InstructionAborted)
                return;

            // DEBUG: Logger.Log($"ND-500: RET from B=0x{regs.B:X8}, PREVB=0x{prevB:X8}, RETA=0x{retAddr:X8}", Logger.LogLevel.Machine);

            // Ordered frame log, same text as nd500x Ret.c line 79, so the two runs diff.
            if (FrameLogEnabled)
            {
                // fi.StartAddress, not regs.PC - PC is already past the instruction here, and
                // the C prints fi->address. Off-by-one-instruction ruins the diff.
                FrameLog($"[RET ] PC=0x{regs.fetchedInstruction.StartAddress:X8} B=0x{regs.B:X8} read[B+0]=prevb=0x{prevB:X8} read[B+4]=reta=0x{retAddr:X8}");
            }

            // CHECK FOR DOMAIN BOUNDARY
            // From ND-500 Reference Manual Page 50:
            // "Control reverts to the calling domain when either the return address,
            //  the old base register, or both is zero when a return instruction is executed."
            //
            // "A return instruction with 0 in PREVB or RETA will only change domains
            //  if there is a domain to return to. If CAD is unequal to CED and non-zero,
            //  return is to the domain saved in the domain information table."

            if ((prevB == 0 || retAddr == 0) && regs.CAD != regs.CED && regs.CAD != 0)
            {
                // DOMAIN BOUNDARY DETECTED - Perform cross-domain return
                // DEBUG: Logger.Log($"ND-500: RET detected domain boundary, switching from domain {regs.CED} back to domain {regs.CAD}", Logger.LogLevel.Machine);

                // PerformDomainReturn handles:
                // 1. Load caller context from PCB.pcb_call structure
                // 2. Save current domain state to DIT
                // 3. Restore calling domain state from DIT
                // 4. Update CAD and CED to calling domain
                // 5. Restore B and P from saved context
                bool success = cpu.PerformDomainReturn();

                if (!success)
                {
                    // PerformDomainReturn already triggered stack underflow trap
                    return;
                }

                // Domain return sets P and B registers
                // No need to set them here
                // DEBUG: Logger.Log($"ND-500: RET domain return complete, now in domain {regs.CED}, P=0x{regs.P:X8}", Logger.LogLevel.Machine);
            }
            else
            {
                // NORMAL RETURN - Same domain, no domain switching

                // Check for stack underflow (PREVB == 0 without domain return)
                if (prevB == 0)
                {
                    // DEBUG: Logger.Log("ND-500: RET stack underflow detected (PREVB=0, no domain to return to)", Logger.LogLevel.Machine);
                    cpu.TrapStackUnderflow(regs.PC, "RET stack underflow");
                    return;
                }

                // Restore previous stack frame
                regs.P = retAddr;     // Jump to return address (B.RETA → P)
                regs.L = retAddr;     // Set L to return address (B.RETA → L)
                regs.B = prevB;       // Restore previous B register (B.PREVB → B)

                // DEBUG: Logger.Log($"ND-500: RET normal return to P=0x{regs.P:X8}, B=0x{regs.B:X8}", Logger.LogLevel.Machine);
            }
        }
    }
}
