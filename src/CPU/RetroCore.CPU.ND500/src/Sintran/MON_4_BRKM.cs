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
        /// BRKM (SetBreak)
        /// Code 4 (octal) = 4 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the break characters for a terminal. Break characters terminate
        /// input operations in DVINST (MON 503B) and similar calls.
        ///
        /// Break Strategy Values:
        ///   less than 0: No break - input continues until max chars or EOF
        ///    0: All characters break - every character terminates input
        ///    1: Control characters (0-31) break
        ///    2: MAC (machine code) - CR, LF, ESC, EOF, 0x27
        ///  3-6: System-defined tables (placeholder - use MAC fallback)
        ///    7: User-defined 128-bit table (Table parameter)
        ///    8: Last user-defined table (don't resend - uses same table as 7)
        ///    9: Max chars only - break only when NoOfChar reached
        ///
        /// Monitor call format:
        ///   CALLG SetBreak, 4, DeviceNo, BreakStrategy, Table, NoOfChar
        ///
        /// Input Parameters:
        ///   DeviceNo - Logical device number
        ///   BreakStrategy - Break strategy (0-9)
        ///   Table - User-defined break table (128 bits = 4 words, strategy 7 only)
        ///   NoOfChar - Maximum number of characters before auto-break
        ///
        /// Output Parameters:
        ///   None (K flag set on error)
        ///
        /// Notes:
        ///   - If 8-bit I/O is set (TerminalFunction 112), you will get break
        ///     always if bit 7 in the break table is set.
        ///
        /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
        internal MonitorCallResult BRKM(uint argCount, uint[] argAddresses)
        {
            // Need at least DeviceNo and BreakStrategy
            if (argAddresses == null || argAddresses.Length < 2 || argCount < 2)
            {
                Logger.Log($"MON 4B [BRKM / SetBreak]: argCount={argCount} -> Error: Missing parameters (need at least 2)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read parameters
            uint deviceNo = ReadMemory32(argAddresses[0]);
            int strategy = (int)ReadMemory32(argAddresses[1]);

            // Read user table if strategy is 7 (user-defined)
            uint[] userTable = null;
            if (strategy == BreakStrategy.User && argCount >= 3)
            {
                // Table is passed as array address - read 4 words (128 bits)
                uint tableAddr = argAddresses[2];
                userTable = new uint[4];
                for (int i = 0; i < 4; i++)
                {
                    userTable[i] = ReadMemory32(tableAddr + (uint)(i * 4));
                }

                Logger.Log($"MON 4B [BRKM]:     UserTable=[{userTable[0]:X8} {userTable[1]:X8} {userTable[2]:X8} {userTable[3]:X8}]", Logger.LogLevel.Debug);
            }

            // Read max chars parameter
            uint maxChars = 0;
            if (argCount >= 4)
            {
                maxChars = ReadMemory32(argAddresses[3]);
            }

            Logger.Log($"MON 4B [BRKM / SetBreak]: IN: DeviceNo={deviceNo} ({System.Convert.ToString(deviceNo, 8)}o), Strategy={strategy}, MaxChars={maxChars}", Logger.LogLevel.Debug);

            // Apply the strategy
            int result = _terminalStateManager.SetBreakStrategy(deviceNo, strategy, userTable, maxChars);

            if (result < 0)
            {
                _regs.I1 = (uint)(-result);
                return new MonitorCallResult(success: false, kFlag: true);
            }

            Logger.Log($"MON 4B [BRKM]: OUT: Device {deviceNo} break strategy set to {strategy}", Logger.LogLevel.Information);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
