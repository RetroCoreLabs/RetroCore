//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.ND100.Lib
{
    #region Norsk Data NDDATE time structyre used inside SINTRAN operating system

    /// <summary>
    ///     Helper routines for converting Norsk Data (SINTRAN) 32‑bit date words to
    ///     <see cref="DateTime"/> instances.
    /// </summary>
    public static class DateHelper
    {
        /// <summary>
        /// Convert from ndtime (packed 32-bit datetime format) to DateTime
        /// 
        /// NDTime Format (32-bit packed integer):
        /// Bits 31-26 (6 bits): Year offset from 1950 (0-63, valid years: 1950-2013)
        /// Bits 25-22 (4 bits): Month (1-12)
        /// Bits 21-17 (5 bits): Day of month (1-31)
        /// Bits 16-12 (5 bits): Hour (0-23, note: 5 bits can store 0-31 but only 0-23 are valid)
        /// Bits 11-6  (6 bits): Minute (0-59)
        /// Bits 5-0   (6 bits): Second (0-59)
        /// 
        /// Valid date range: January 1, 1950 to December 31, 2013
        /// </summary>
        /// <param name="ndtime">Packed 32-bit datetime value</param>
        /// <returns>DateTime representation, or DateTime.MinValue if conversion fails</returns>
        public static DateTime FromNDDate(int ndtime)
        {
            // Fast‑path: 0 means "date not set" in SINTRAN directory entries.
            if (ndtime == 0)
                return new DateTime(1950, 1, 1, 0, 0, 0, DateTimeKind.Local);



            // Extract datetime components using bit shifting and masking
            int tm_year = ((ndtime >> 26) & 0x3F) + 1950;  // Bits 31-26: Year + 1950 base
            int tm_mon = (ndtime >> 22) & 0x0F;            // Bits 25-22: Month (4 bits, max 15)
            int tm_mday = (ndtime >> 17) & 0x1F;           // Bits 21-17: Day (5 bits, max 31)
            int tm_hour = (ndtime >> 12) & 0x1F;           // Bits 16-12: Hour (5 bits, max 31)
            int tm_min = (ndtime >> 6) & 0x3F;             // Bits 11-6:  Minute (6 bits, max 63)
            int tm_sec = ndtime & 0x3F;                    // Bits 5-0:   Second (6 bits, max 63)

            // Map SINTRAN hour 24‑31 directly to 0, per requirement (do not roll the day).
            if (tm_hour > 23)
                tm_hour = 0;

            // Validate extracted values are within acceptable ranges
            if (tm_year < 1950 || tm_year > 2013 ||
                tm_mon < 1 || tm_mon > 12 ||
                tm_mday < 1 || tm_mday > 31 ||
                tm_hour < 0 || tm_hour > 23 ||
                tm_min < 0 || tm_min > 59 ||
                tm_sec < 0 || tm_sec > 59)
            {
                // Invalid data detected, return MinValue
                return DateTime.MinValue;
            }


            DateTime dt = new DateTime(tm_year, tm_mon, tm_mday, tm_hour, tm_min, tm_sec, DateTimeKind.Local);
            return dt;
        }

        /// <summary>
        /// Convert DateTime to ndtime (packed 32-bit datetime format)
        /// 
        /// NDTime Format (32-bit packed integer):
        /// Bits 31-26 (6 bits): Year offset from 1950 (0-63, valid years: 1950-2013)
        /// Bits 25-22 (4 bits): Month (1-12)
        /// Bits 21-17 (5 bits): Day of month (1-31)
        /// Bits 16-12 (5 bits): Hour (0-23, note: 5 bits can store 0-31 but only 0-23 are valid)
        /// Bits 11-6  (6 bits): Minute (0-59)
        /// Bits 5-0   (6 bits): Second (0-59)
        /// 
        /// Valid date range: January 1, 1950 to December 31, 2013
        /// </summary>
        /// <param name="dt">DateTime to convert (must be between 1950-2013)</param>
        /// <returns>Packed 32-bit unsigned integer representing the datetime</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when DateTime is outside valid range (1950-2013)</exception>
        public static uint ToNDDate(DateTime dt)
        {
            // Validate year range - NDTime format only supports 1950-2013
            if (dt.Year < 1950 || dt.Year > 2013)
            {
                throw new ArgumentOutOfRangeException(nameof(dt),
                    $"Year {dt.Year} is outside valid range (1950-2013) for NDTime format");
            }

            // Extract datetime components
            int tm_year = dt.Year - 1950;    // Convert to offset from 1950 (0-63)
            int tm_mon = dt.Month;           // Month (1-12)
            int tm_mday = dt.Day;            // Day of month (1-31)
            int tm_hour = dt.Hour;           // Hour (0-23)
            int tm_min = dt.Minute;          // Minute (0-59)
            int tm_sec = dt.Second;          // Second (0-59)

            // Pack components into 32-bit integer using bitwise OR and left shift
            int nddate = 0;
            nddate |= tm_year << 26;    // Bits 31-26: Year offset (6 bits)
            nddate |= tm_mon << 22;     // Bits 25-22: Month (4 bits)
            nddate |= tm_mday << 17;    // Bits 21-17: Day (5 bits)
            nddate |= tm_hour << 12;    // Bits 16-12: Hour (5 bits)
            nddate |= tm_min << 6;      // Bits 11-6:  Minute (6 bits)
            nddate |= tm_sec;           // Bits 5-0:   Second (6 bits)

            return (uint)nddate;
        }

    }
    #endregion Norsk Data NDDATE time structyre used inside SINTRAN operating system
}
