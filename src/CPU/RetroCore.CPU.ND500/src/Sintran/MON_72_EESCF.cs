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
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// EESCF - EnableEscape
        /// Code 72B (octal) = 58 decimal
        ///
        /// Enables the ESCAPE key on the terminal again after MON 71B DESCF disabled it.
        /// The escape function is also enabled when you log out.
        ///
        /// Parameters:
        ///   [I] DeviceNumber (INTEGER2) - Logical device number; 1 is own terminal.
        ///
        /// Returns:
        ///   K flag set on error, error code in W1.
        /// </summary>
        /// <remarks>
        /// Ported from nd500x ndmonlib mon_72B_EnableEscape.c. Clears the terminal datafield's
        /// 5IESC bit so ESCAPE resumes user-breaking - the exact inverse of MON 71B DESCF.
        /// </remarks>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        internal MonitorCallResult EESCF(uint argCount, uint[] argAddresses)
        {
            uint deviceNo = (argCount >= 1 && argAddresses != null && argAddresses.Length >= 1)
                ? ReadMemory32(argAddresses[0])
                : 1;
            if (deviceNo == 0) deviceNo = 1;   // own terminal

            _terminalStateManager.SetEscapeEnabled(deviceNo, true);

            Logger.Log($"MON 72B [EESCF / EnableEscape]: ESCAPE enabled on device {System.Convert.ToString(deviceNo, 8)}B", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
