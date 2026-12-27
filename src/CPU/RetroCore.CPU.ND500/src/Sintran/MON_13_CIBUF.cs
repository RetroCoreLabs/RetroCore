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
        /// CIBUF
        /// Code 13 (octal) = 11 decimal
        /// </summary>
        ///
        /// Function:
        /// Clears a device input buffer. Input from character devices, e.g. terminals, are temporarily stored i
        ///
        /// Input Parameters:
        ///   deviceNumber - Logical device number. See appendix B.
        ///   errCode - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        /// <remarks>
        /// CIBUF discards any UNREAD, type-ahead input pending in a character device's buffer.
        /// The emulator has no separate hardware type-ahead buffer to flush, and the queued-console
        /// input models the program's OWN scripted command stream - clearing that would drop
        /// commands the program still intends to read. So this is a success no-op: there is no
        /// pending device-buffer state to clear. Matches nd500x ndmonlib mon_13B_ClearInBuffer.c.
        /// </remarks>
        internal MonitorCallResult CIBUF(uint argCount, uint[] argAddresses)
        {
            if (argCount < 1 || argAddresses == null || argAddresses.Length < 1)
            {
                Logger.Log($"MON 13B [CIBUF / ClearInBuffer]: Missing parameters (need 1, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint deviceNumber = ReadMemory32(argAddresses[0]); // Logical device number. See appendix B.

            Logger.Log($"MON 13B [CIBUF / ClearInBuffer]: deviceNumber={deviceNumber} -> no device-buffer state to clear (success no-op)", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
