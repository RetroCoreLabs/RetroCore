//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    // Tells the shared stops which registers an instruction read and wrote (ND100RegisterUse).
    public partial class CpuND100
    {
        /// <summary>
        /// The bit of a register whose use this CPU reports: A, D, T, L, X and B.
        /// </summary>
        /// <param name="registerName">
        /// The register's name.
        /// </param>
        /// <returns>
        /// The bit, or 0 for another register.
        /// </returns>
        public override uint RegisterUseBit(string registerName) => ND100RegisterUse.BitOf(registerName);

        // The level is the one the instruction ran on. An instruction that is broken off by a page
        // fault does not get here; it is reported when it is done again.
        private void ExecuteAndReportRegisterUse(FetchedInstruction fi)
        {
            ND100RegisterUse.Of(fi, regs.PIL, regs.fppType == FPPType.FPP48, out uint read, out uint written);
            fi.instruction.Execute.Invoke();
            ReportRegisterUse(read, written);
        }
    }
}
