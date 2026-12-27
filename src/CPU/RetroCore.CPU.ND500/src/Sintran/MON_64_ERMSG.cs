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
        /// ERMSG (WarningMessage)
        /// Code 64 (octal) = 52 decimal
        ///
        /// Outputs a file system error message. The error message is output to the
        /// terminal. In batch jobs, mode jobs, and RT programs it is output to the
        /// error device (normally the console).
        ///
        /// - Error code 0 is illegal.
        /// - The program continues after the message is output.
        ///
        /// Parameters:
        ///   [I] ErrCode (INTEGER): Error code number. See SINTRAN III appendix A.
        ///
        /// Note: On ND-500, INTEGER = 32-bit Word (W type).
        /// </summary>
        internal MonitorCallResult ERMSG(uint argCount, uint[] argAddresses)
        {
            int errorCode = 0;

            // Read the error code parameter as 32-bit word (ND-500 INTEGER = W)
            if (argCount >= 1 && argAddresses != null && argAddresses.Length >= 1)
            {
                errorCode = (int)ReadMemory32(argAddresses[0]);
            }

            // Error code 0 is illegal per the documentation, but it is the CALLER's mistake and it
            // does not stop this call: the C warns and carries on
            // ("Error code 0 (caller-side illegal; continuing)", mon_64B_WarningMessage.c).
            // Failing the call instead turned a bad argument into a monitor-call error the caller
            // then had to handle, which is not what a program printing a warning expects.
            if (errorCode == 0)
            {
                Logger.Log($"MON 64B [ERMSG / WarningMessage]: ErrCode=0 (caller-side illegal; continuing)", Logger.LogLevel.Warning);
            }

            // Output the error message to console. The code is OCTAL with a trailing B, as SINTRAN
            // writes it everywhere and as the C emits ("[SINTRAN ERROR %oB]").
            // TODO: Add actual SINTRAN III error message lookup table later
            Logger.Log($"[SINTRAN ERROR {System.Convert.ToString(errorCode, 8)}B]", Logger.LogLevel.Machine);

            // Log the call
            Logger.Log($"MON 64B [ERMSG / WarningMessage]: ErrCode={errorCode} -> Output to terminal", Logger.LogLevel.Machine);

            // Program continues - K=0 indicates success
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
