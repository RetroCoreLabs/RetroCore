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
        /// DESCF - DisableEscape
        /// Code 71B (octal) = 57 decimal
        ///
        /// The ESCAPE key on the terminal normally terminates a program - this is called
        /// user break. This monitor call disables that function.
        ///
        /// Parameters:
        ///   [I] DeviceNumber (INTEGER) - Logical device number. Ignored for background
        ///       programs, where "own terminal" is selected; device 1 is own terminal.
        ///
        /// Returns:
        ///   K flag set on error, error code in W1.
        /// </summary>
        /// <remarks>
        /// Ported from nd500x ndmonlib mon_71B_DisableEscape.c. Sets the terminal datafield's
        /// 5IESC (inhibit-escape) bit - real per-device state, so a later ESCAPE will not
        /// user-break until MON 72B EESCF re-enables it.
        /// </remarks>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        internal MonitorCallResult DESCF(uint argCount, uint[] argAddresses)
        {
            // DeviceNumber is ignored for background programs; own terminal is selected.
            // Device 1 == "own terminal".
            uint deviceNo = (argCount >= 1 && argAddresses != null && argAddresses.Length >= 1)
                ? ReadMemory32(argAddresses[0])
                : 1;
            if (deviceNo == 0) deviceNo = 1;   // own terminal

            _terminalStateManager.SetEscapeEnabled(deviceNo, false);

            Logger.Log($"MON 71B [DESCF / DisableEscape]: ESCAPE disabled on device {System.Convert.ToString(deviceNo, 8)}B", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
