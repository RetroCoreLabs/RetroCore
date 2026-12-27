//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.CPU.ND500.Sintran.FileSystem;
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
        /// ECHOM (SetEcho)
        /// Code 3 (octal) = 3 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the echo mode for a terminal. Echo controls whether characters
        /// typed are displayed back to the user during input operations.
        ///
        /// Echo Strategy Values:
        ///   less than 0: No echo - characters not displayed
        ///    0: Echo all characters
        ///    1: Echo except control characters (0-31)
        ///    2: MAC echo strategy - echo printable + CR/LF
        ///  3-6: System-defined tables
        ///    7: User-defined 128-bit table (Table parameter)
        ///       IMPORTANT: bit=0 means echo (inverted from break table!)
        ///
        /// Monitor call format:
        ///   CALLG SetEcho, 3, DeviceNumber, EchoStrategy, Table
        ///
        /// Input Parameters:
        ///   DeviceNumber - Logical device number
        ///   EchoStrategy - Echo strategy (see above)
        ///   Table - User-defined echo table (128 bits = 4 words, strategy 7 only)
        ///
        /// Output Parameters:
        ///   None (K flag set on error)
        ///
        /// Notes:
        ///   - If 8-bit I/O is set (TerminalFunction 112), you will get echo
        ///     always if bit 7 in the echo table is set.
        ///
        /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
        internal MonitorCallResult ECHOM(uint argCount, uint[] argAddresses)
        {
            // Need at least DeviceNumber and EchoStrategy
            if (argAddresses == null || argAddresses.Length < 2 || argCount < 2)
            {
                Logger.Log($"MON 3B [ECHOM / SetEcho]: argCount={argCount} -> Error: Missing parameters (need at least 2)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read parameters
            uint deviceNo = ReadMemory32(argAddresses[0]);
            int strategy = (int)ReadMemory32(argAddresses[1]);

            // Read user table if strategy is 7 (user-defined)
            uint[] userTable = null;
            if (strategy == EchoStrategy.User && argCount >= 3)
            {
                // Table is passed as array address - read 4 words (128 bits)
                uint tableAddr = argAddresses[2];
                userTable = new uint[4];
                for (int i = 0; i < 4; i++)
                {
                    userTable[i] = ReadMemory32(tableAddr + (uint)(i * 4));
                }

                Logger.Log($"MON 3B [ECHOM]:     UserTable=[{userTable[0]:X8} {userTable[1]:X8} {userTable[2]:X8} {userTable[3]:X8}]", Logger.LogLevel.Debug);
            }

            Logger.Log($"MON 3B [ECHOM / SetEcho]: IN: DeviceNo={deviceNo} ({System.Convert.ToString(deviceNo, 8)}o), Strategy={strategy}", Logger.LogLevel.Debug);

            // Apply the strategy
            int result = _terminalStateManager.SetEchoStrategy(deviceNo, strategy, userTable);

            if (result < 0)
            {
                _regs.I1 = (uint)(-result);
                return new MonitorCallResult(success: false, kFlag: true);
            }

            Logger.Log($"MON 3B [ECHOM]: OUT: Device {deviceNo} echo strategy set to {strategy}", Logger.LogLevel.Information);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
