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
        /// TIME
        /// Code 11 (octal) = 9 decimal
        /// </summary>
        ///
        /// Function:
        /// **Time**
        ///
        /// Gets the current internal time in basic time units.
        /// There are 50 basic time units per second.
        /// The internal time is set to 0 each time SINTRAN III is started.
        ///
        /// Parameters:
        ///   [O] BasicTime (LONGINT) - Internal time in basic time units
        ///
        /// Returns:
        ///   Result in W1 register (for ASSEMBLY-500)
        ///   Also written to OUTPUT param address if provided (for HLL)
        ///
        /// Implementation:
        ///   Uses CPU instruction counter divided by 40000 to approximate basic time units.
        ///   At ~2 MHz execution, 40000 instructions = 1/50th second = 1 basic time unit.
        ///
        /// Note: Result is returned in W1 register for ASSEMBLY-500 compatibility,
        /// and also written to memory if an output parameter address is provided
        /// (for high-level language compatibility).
        internal MonitorCallResult TIME(uint argCount, uint[] argAddresses)
        {
            // --- OUTPUT PARAMETERS ---
            uint basicTimeAddr = (argCount > 0 && argAddresses != null && argAddresses.Length > 0)
                ? argAddresses[0] : 0;

            // Use CPU instruction counter to calculate basic time units
            // 50 basic time units per second, ~2MHz = 40000 instructions per time unit
            uint currentTime = (uint)(_regs.TotalInstructionsExecuted / 40000);

            // Return result in W1 register (required for ASSEMBLY-500 callers)
            SetI1(currentTime);

            // Also write to memory if address provided (for high-level languages)
            if (basicTimeAddr != 0)
            {
                WriteMemory32(basicTimeAddr, currentTime);
            }

            Logger.Log($"MON 11B [TIME / GetBasicTime]: -> Time={currentTime} ({currentTime / 50.0:F2} sec)", Logger.LogLevel.Machine);

            // K=false indicates success
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
