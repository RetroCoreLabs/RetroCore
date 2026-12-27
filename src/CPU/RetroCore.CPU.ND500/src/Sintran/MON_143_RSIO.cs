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
        /// RSIO (ExecutionInfo)
        /// Code 143 (octal) = 99 decimal
        ///
        /// Gets information about the execution of the calling program.
        /// Returns execution mode, terminal numbers, and user/directory index.
        ///
        /// Output Parameters (all INTEGER - 32-bit Word on ND-500):
        ///   [0] ExecutionMode: 0=interactive, 1=batch, 2=mode, 3=RT
        ///   [1] InputDev: Logical device number for command input
        ///   [2] OutputDev: Logical device number for command output
        ///   [3] UserIndex: Directory index (bits 8-15) + User index (bits 0-7)
        ///
        /// Note: On ND-500, INTEGER = 32-bit Word (W type).
        ///       On ND-100, INTEGER = 16-bit Halfword (H type).
        /// </summary>
        internal MonitorCallResult RSIO(uint argCount, uint[] argAddresses)
        {
            // Default execution environment - must match C implementation exactly
            // Reference: nd500x/src/libmon/handlers/mon_143B_ExecutionInfo.c
            const uint EXEC_MODE_INTERACTIVE = 0;
            const uint EXEC_MODE_RT = 3;           // RT (Real-Time) mode
            // 1 = the terminal, matching the C's #define DEFAULT_INPUT_DEV 1
            // (mon_143B_ExecutionInfo.c:54, "Terminal (interactive command input)").
            //
            // This was 0, with a comment claiming the C used 0 as well. It does not. The C has a
            // STALE inline comment further down that says "Input device 0" while the #define right
            // above it says 1 - reading the comment instead of the value is how the wrong number
            // got here. A program asking which device its commands come from was told 0.
            const uint DEFAULT_INPUT_DEV = 1;
            const uint DEFAULT_OUTPUT_DEV = 1;     // C: DEFAULT_OUTPUT_DEV = 1
            const uint DEFAULT_DIRECTORY_INDEX = 1;
            const uint DEFAULT_USER_INDEX = 1;

            uint execMode = EXEC_MODE_INTERACTIVE; // Interactive mode (default)
            uint inputDev = DEFAULT_INPUT_DEV;     // Uses 0
            uint outputDev = DEFAULT_OUTPUT_DEV;   // Uses 1
            uint userIndex = (DEFAULT_DIRECTORY_INDEX << 8) | DEFAULT_USER_INDEX;

            // Write output parameters as 32-bit words (ND-500 INTEGER = W)
            if (argCount >= 1 && argAddresses.Length >= 1)
            {
                WriteMemory32(argAddresses[0], execMode);
            }
            if (argCount >= 2 && argAddresses.Length >= 2)
            {
                WriteMemory32(argAddresses[1], inputDev);
            }
            if (argCount >= 3 && argAddresses.Length >= 3)
            {
                WriteMemory32(argAddresses[2], outputDev);
            }
            if (argCount >= 4 && argAddresses.Length >= 4)
            {
                WriteMemory32(argAddresses[3], userIndex);
            }

            Logger.Log($"MON 143B [RSIO / ExecutionInfo]: -> Mode={execMode}, InputDev={inputDev}, OutputDev={outputDev}, UserIdx=0x{userIndex:X4}", Logger.LogLevel.Machine);

            // K=0 indicates success
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
