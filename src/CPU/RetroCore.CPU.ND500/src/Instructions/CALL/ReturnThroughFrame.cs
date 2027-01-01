//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// The end of RET, RETK, IF K RET, RETB and RETBK, when the old base register and the return address have been read.
        /// </summary>
        /// <remarks>
        /// ND-05.009.4, 3.3: "Control reverts to the calling domain when either the return address, the old base register, or both is zero
        /// when a return instruction is executed", but only if there is a domain to return to. If there is none it is a stack underflow.
        /// A stack underflow is ignorable. When it is enabled, the handler gets the old B. When it is not, the bit is set and the return is
        /// done all the same, also to address 0 (002543B-002557B, 012615B-012622B; ND-5000: 004410B-004430B). A good return resets the bit.
        /// </remarks>
        /// <param name="previousBase">
        /// B.PREVB.
        /// </param>
        /// <param name="returnAddress">
        /// B.RETA.
        /// </param>
        /// <param name="name">
        /// The name of the instruction, for the log.
        /// </param>
        private void ReturnThroughFrame(uint previousBase, uint returnAddress, string name)
        {
            regs.ST.STU = false;

            // CHECK FOR DOMAIN BOUNDARY
            // From ND-500 Reference Manual Page 50:
            // "Control reverts to the calling domain when either the return address,
            //  the old base register, or both is zero when a return instruction is executed."
            if (previousBase == 0 || returnAddress == 0)
            {
                if (HasDomainToReturnTo())
                {
                    // DOMAIN BOUNDARY DETECTED - Perform cross-domain return
                    // PerformDomainReturn handles:
                    // 1. Load caller context from PCB.pcb_call structure
                    // 2. Save current domain state to DIT
                    // 3. Restore calling domain state from DIT
                    // 4. Update CAD and CED to calling domain
                    // 5. Restore B and P from saved context
                    // If there is no calling domain it raises the stack underflow trap itself.
                    cpu.PerformDomainReturn();
                    return;
                }

                if (previousBase != 0)
                {
                    regs.L = returnAddress;     // read before the test (002544B)
                }
                if (StackUnderflowGoesToHandler(name))
                {
                    return;
                }
            }

            // Restore previous stack frame
            regs.P = returnAddress;     // Jump to return address (B.RETA -> P)
            cpu.NoteJump();
            regs.L = returnAddress;     // Set L to return address (B.RETA -> L)
            regs.B = previousBase;      // Restore previous B register (B.PREVB -> B)
        }

        /// <summary>
        /// Tells if a return at the bottom of the stack goes back to another domain.
        /// </summary>
        /// <returns>
        /// True when CAD is not 0 and not CED.
        /// </returns>
        private bool HasDomainToReturnTo()
        {
            return regs.CAD != regs.CED && regs.CAD != 0;
        }

        /// <summary>
        /// Sets the stack underflow bit.
        /// </summary>
        /// <param name="name">
        /// The name of the instruction, for the log.
        /// </param>
        /// <returns>
        /// True when the trap is enabled, so that the instruction must leave B and P as they are.
        /// </returns>
        private bool StackUnderflowGoesToHandler(string name)
        {
            bool enabled = cpu.IsIgnorableTrapEnabled((ulong)CpuND500.TrapCondition.STU);
            cpu.TrapStackUnderflow(regs.PC, name + " stack underflow");
            return enabled;
        }
    }
}
