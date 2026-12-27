//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// GETXM
        /// Code 334 (octal) = 220 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets a SINTRAN III error message text. Appendix A shows the messages connected to each error number.
        ///
        /// Input Parameters:
        ///   errornumberofthemessagetobeprintedUseoctalnumbers - 
        ///   errormessagetext - 
        ///   standardErrorCodeSeeappendixA - 
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult GETXM(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint errornumberofthemessagetobeprintedUseoctalnumbers = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; //
            uint errormessagetext = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; //
            uint standardErrorCodeSeeappendixA = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; //

            Logger.Log($"MON 334B [GETXM / GetErrorMessage]: ErrorNo={errornumberofthemessagetobeprintedUseoctalnumbers}, TextAddr={errormessagetext}, StdErrorCode={standardErrorCodeSeeappendixA} -> NotImplemented", Logger.LogLevel.Machine);

            // TODO: Implement GETXM logic
            // Gets a SINTRAN III error message text. Appendix A shows the messages connected to each error number.

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(220, "GETXM", argCount, argAddresses);
        }
    }
}

#endif
