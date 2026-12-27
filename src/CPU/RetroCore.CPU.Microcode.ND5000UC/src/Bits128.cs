//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// Field extraction and insertion on a 128-bit microword stored as two 64-bit halves.
    /// </summary>
    /// <remarks>
    /// A microword is held as <c>hi</c> (bits 127-64) and <c>lo</c> (bits 63-0). Fields may
    /// span the 63/64 boundary (for example SEQ_FALSE at bits 64-61), so all three layouts
    /// are handled: entirely in <c>hi</c>, entirely in <c>lo</c>, and straddling. Decode runs
    /// once per control-store write (the decoded word is cached), so clarity wins over
    /// micro-optimisation here; insertion exists for round-trip validation and CS patching.
    /// </remarks>
    public static class Bits128
    {
        /// <summary>
        /// Extracts a bit field from a 128-bit word.
        /// </summary>
        /// <param name="hi">
        /// Bits 127-64 of the microword.
        /// </param>
        /// <param name="lo">
        /// Bits 63-0 of the microword.
        /// </param>
        /// <param name="highBit">
        /// The most significant bit of the field (0-127).
        /// </param>
        /// <param name="lowBit">
        /// The least significant bit of the field (0-127).
        /// </param>
        /// <returns>
        /// The field value, right-aligned.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Extract(ulong hi, ulong lo, int highBit, int lowBit)
        {
            int width = highBit - lowBit + 1;
            ulong mask = width >= 64 ? ulong.MaxValue : (1UL << width) - 1;

            if (lowBit >= 64)
            {
                return (hi >> (lowBit - 64)) & mask;
            }
            if (highBit < 64)
            {
                return (lo >> lowBit) & mask;
            }

            // Straddles the 63/64 boundary: low part from lo, high part from hi.
            int lowWidth = 64 - lowBit;
            ulong lowPart = lo >> lowBit;
            ulong highPart = hi << lowWidth;
            return (highPart | lowPart) & mask;
        }

        /// <summary>
        /// Extracts a bit field described by a <see cref="MicroField"/>.
        /// </summary>
        /// <param name="hi">
        /// Bits 127-64 of the microword.
        /// </param>
        /// <param name="lo">
        /// Bits 63-0 of the microword.
        /// </param>
        /// <param name="field">
        /// The field descriptor.
        /// </param>
        /// <returns>
        /// The field value, right-aligned.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Extract(ulong hi, ulong lo, in MicroField field)
        {
            return Extract(hi, lo, field.HighBit, field.LowBit);
        }

        /// <summary>
        /// Inserts a bit field value into a 128-bit word.
        /// </summary>
        /// <param name="hi">
        /// Bits 127-64 of the microword; updated in place.
        /// </param>
        /// <param name="lo">
        /// Bits 63-0 of the microword; updated in place.
        /// </param>
        /// <param name="highBit">
        /// The most significant bit of the field (0-127).
        /// </param>
        /// <param name="lowBit">
        /// The least significant bit of the field (0-127).
        /// </param>
        /// <param name="value">
        /// The field value, right-aligned; bits above the field width are ignored.
        /// </param>
        public static void Insert(ref ulong hi, ref ulong lo, int highBit, int lowBit, ulong value)
        {
            int width = highBit - lowBit + 1;
            ulong mask = width >= 64 ? ulong.MaxValue : (1UL << width) - 1;
            value &= mask;

            if (lowBit >= 64)
            {
                int shift = lowBit - 64;
                hi = (hi & ~(mask << shift)) | (value << shift);
                return;
            }
            if (highBit < 64)
            {
                lo = (lo & ~(mask << lowBit)) | (value << lowBit);
                return;
            }

            // Straddles the 63/64 boundary.
            int lowWidth = 64 - lowBit;
            ulong lowMask = (1UL << lowWidth) - 1;
            ulong highMask = mask >> lowWidth;
            lo = (lo & ~(lowMask << lowBit)) | ((value & lowMask) << lowBit);
            hi = (hi & ~highMask) | (value >> lowWidth);
        }
    }
}
