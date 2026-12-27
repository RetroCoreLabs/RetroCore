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
        // Session start time for TUSED - initialized on first call
        private static long _sessionStartTicks = 0;

        /// <summary>
        /// Reset the session time (called when a program is loaded or on first MON call)
        /// </summary>
        public static void ResetSessionTime()
        {
            _sessionStartTicks = System.Environment.TickCount64;
        }

        /// <summary>
        /// TUSED
        /// Code 114 (octal) = 76 decimal
        ///
        /// Gets the time you have used the CPU since you logged in.
        /// In batch jobs, you get the time since you entered the job.
        ///
        /// Output: TimeUsed in W1 (I1) - CPU time used in basic time units (50/second = 20ms each)
        /// </summary>
        internal MonitorCallResult TUSED(uint argCount, uint[] argAddresses)
        {
            uint basicTimeUnits;
            if (DeterministicClock.HasValue)
            {
                // Reproducible mode: the emulated clock does not advance, so no CPU time
                // has "elapsed". Returning a fixed 0 keeps the run bit-for-bit stable
                // (NC formats this elapsed compile time into its statistics, and any
                // wall-clock jitter here perturbs the instruction stream).
                basicTimeUnits = 0;
            }
            else
            {
                // Initialize session time if not set
                if (_sessionStartTicks == 0)
                {
                    _sessionStartTicks = System.Environment.TickCount64;
                }

                // Calculate elapsed time in basic time units (50 per second = 20ms each)
                long elapsedMs = System.Environment.TickCount64 - _sessionStartTicks;
                basicTimeUnits = (uint)(elapsedMs / 20);  // 20ms per basic time unit
            }

            // Return result in W1 (I1) register
            SetI1(basicTimeUnits);

            Logger.Log($"MON 114B [TUSED / GetTimeUsed]: -> TimeUsed={basicTimeUnits} ({basicTimeUnits / 50.0:F2} sec)", Logger.LogLevel.Machine);

            // K=0 indicates success
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
