//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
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
        /// Basic time units per second (50 = 20ms each)
        /// </summary>
        private const int BasicTimeUnitsPerSecond = 50;

        /// <summary>
        /// CLOCK
        /// Code 113 (octal) = 75 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the current system time and date.
        ///
        /// - The current system time is returned as basic time units, seconds,
        ///   minutes, hours, day, month, and year.
        /// - Basic time units = 50 per second (20ms each).
        ///
        /// Input Parameters:
        ///   None (only output buffer address)
        ///
        /// Output Parameters:
        ///   TimeBuffer - Array of 7 INTEGERs:
        ///     [0] Basic time units since midnight
        ///     [1] Seconds (0-59)
        ///     [2] Minutes (0-59)
        ///     [3] Hours (0-23)
        ///     [4] Day (1-31)
        ///     [5] Month (1-12)
        ///     [6] Year, full year e.g. 2026 (inferred - see the note at the write below)
        internal MonitorCallResult CLOCK(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 1 || argCount < 1)
            {
                Logger.Log($"MON 113B [CLOCK / GetCurrentTime]: argCount={argCount} -> Error: Missing parameters (need 1)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Get output buffer address
            uint bufferAddr = argAddresses[0];

            // Get current time (fixed instant when a DeterministicClock is configured,
            // otherwise the real host clock).
            DateTime now = EmulatedNow;

            // Calculate basic time units since midnight
            // = hours * 3600 * 50 + minutes * 60 * 50 + seconds * 50
            uint basicUnits = (uint)((now.Hour * 3600 + now.Minute * 60 + now.Second) * BasicTimeUnitsPerSecond);

            // Write 7 words to buffer (each word is 4 bytes on ND-500)
            // [0] Basic time units since midnight
            WriteMemory32(bufferAddr + 0, basicUnits);

            // [1] Seconds (0-59)
            WriteMemory32(bufferAddr + 4, (uint)now.Second);

            // [2] Minutes (0-59)
            WriteMemory32(bufferAddr + 8, (uint)now.Minute);

            // [3] Hours (0-23)
            WriteMemory32(bufferAddr + 12, (uint)now.Hour);

            // [4] Day (1-31)
            WriteMemory32(bufferAddr + 16, (uint)now.Day);

            // [5] Month (1-12)
            WriteMemory32(bufferAddr + 20, (uint)now.Month);

            // [6] Year, written as the FULL year (e.g. 2026). INFERRED, not proven - port of the
            // C's 2026-08-08 change (mon_113B_GetCurrentTime.c carries the full evidence note).
            // Short form: the manual ("%Year.") never states a width; the one datum is SINTRAN
            // RP-P2-ACCRT.NPL line 186 "A:=YEAR-3554/\77" right after MON 2CLOC - 3554 octal =
            // 1900, and subtracting 1900 only makes sense from a full year. The old "% 100" here
            // made the ND LINKER's date-to-daycount conversion (linker-b01.dom routine 0xB00403B8,
            // called from 0xB0021933) go NEGATIVE (year 26 < epoch), and its calendar loop at
            // 0xB0039Cxx then never terminated - the post-banner LINKER-B01 spin, fix part 4,
            // 2026-08-09. The C proves full-year completes the link (DOM md5 9ebe3f6e...).
            WriteMemory32(bufferAddr + 24, (uint)now.Year);

            Logger.Log($"MON 113B [CLOCK]: Time={now.Hour:D2}:{now.Minute:D2}:{now.Second:D2} Date={now.Day:D2}/{now.Month:D2}/{now.Year:D4} BasicUnits={basicUnits}", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
