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
        /// TERMO
        /// Code 52 (octal) = 42 decimal
        /// </summary>
        ///
        /// Function:
        /// Selects various terminal functions. You may stop output on full page. Input may be converted to uppe
        ///
        /// Input Parameters:
        ///   deviceNumber - The logical device number of the terminal. See appendix B. Use 1 for your own te
        ///   mode - The terminal mode. The numbers below are used.
        ///
        /// Mode bits:
        ///   bit 0 - convert input to upper case
        ///   bit 1 - delay after carriage return
        ///   bit 2 - stop output on full page
        ///   bit 3 - automatic logout when the line to the terminal breaks
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        ///
        /// <remarks>
        /// Aligned with nd500x (ndmonlib mon_set_terminal_mode, 2026-07-29): the mode bits are
        /// STORED PER DEVICE and the call returns success. The emulated console applies none of
        /// them - upper-casing, CR delay, page stop and auto-logout are all real-terminal
        /// behaviour we do not model - but recording them is what matters: LED calls TERMO(1,0)
        /// during startup and previously DIED here on the unimplemented stub.
        /// </remarks>
        internal MonitorCallResult TERMO(uint argCount, uint[] argAddresses)
        {
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 52B [TERMO / TerminalMode]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint deviceNumber = ReadMemory32(argAddresses[0]); // The logical device number of the terminal. See appendix B. Use 1 for your own te
            uint mode = ReadMemory32(argAddresses[1]); // The terminal mode. The numbers below are used.

            // Device 0 means "own terminal" for a background program; device 1 is the console.
            if (deviceNumber == 0) deviceNumber = 1;

            _terminalStateManager.SetTerminalMode(deviceNumber, mode);

            Logger.Log($"MON 52B [TERMO / TerminalMode]: DeviceNumber={deviceNumber}, Mode={mode} (upperCase={(mode & 1) != 0}, crDelay={(mode & 2) != 0}, pageStop={(mode & 4) != 0}, autoLogout={(mode & 8) != 0}) -> stored, not applied", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
