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
        /// MSTTY
        /// Code 17 (octal) = 15 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the type of a terminal. The terminal type tells SINTRAN III how to handle a particular terminal
        ///
        /// Input Parameters:
        ///   deviceNumber - The logical device number of the terminal. Use 1 for your own terminal in background programs.
        ///   terminalType - The terminal type. See appendix H for terminal types.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        /// <remarks>
        /// This is SINTRAN's @SET-TERMINAL-TYPE mechanism at the MON level: MSTTY writes the
        /// per-terminal type and MON 16B MGTTY reads it back. It used to throw, so set-&gt;get did
        /// not round-trip and a program could not configure its own terminal - which matters
        /// because a program that reads type 0 ("not set") asks the user instead.
        /// Ported from nd500x ndmonlib mon_17B_SetTerminalType.c.
        /// </remarks>
        internal MonitorCallResult MSTTY(uint argCount, uint[] argAddresses)
        {
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 17B [MSTTY / SetTerminalType]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint deviceNumber = ReadMemory32(argAddresses[0]); // The logical device number of the terminal.
            uint terminalType = ReadMemory32(argAddresses[1]); // The terminal type.

            // Device 0 means "own terminal" for a background program; device 1 is the console.
            if (deviceNumber == 0) deviceNumber = 1;

            _terminalStateManager.SetTerminalType(deviceNumber, (int)terminalType);

            Logger.Log($"MON 17B [MSTTY / SetTerminalType]: deviceNumber={deviceNumber}, terminalType={terminalType}", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
