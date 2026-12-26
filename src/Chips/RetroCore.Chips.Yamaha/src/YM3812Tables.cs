//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Yamaha
{
    /// <summary>
    /// The fixed tables inside the YM3812: the two ROMs of the operator and the tables the
    /// Application Manual prints.
    /// </summary>
    /// <remarks>
    /// <para><b>The two ROMs</b></para>
    /// The operator works in the log domain. It looks the phase up in a log-sine ROM, adds the
    /// envelope as an attenuation, and turns the sum back into a linear value with an
    /// exponent ROM. Yamaha's manual does not print either ROM. Their contents were read off
    /// the die by Olli Niemitalo and Matthew Gambrell ("OPLx decapsulated", 2015), who give
    /// the formula each ROM follows:
    ///  - log-sine, 256 words of 12 bits: round(-log2(sin((x + 0.5) * pi / 512)) * 256), a
    ///    quarter of a sine wave as an attenuation in steps of 1/256 of a factor of two.
    ///  - exponent, 256 words of 10 bits: round((2 ^ (x / 256) - 1) * 1024), the fraction part
    ///    of 2 ^ (x / 256); the leading 1 (1024) is not stored.
    /// The tables are built from those formulas when the class loads. The tests check words
    /// the report prints (log-sine 0 = 0x859, exponent 255 = 0x3FA).
    /// <para><b>Units</b></para>
    /// One log-sine step is 6.02 dB / 256 = 0.0235 dB. One envelope step is 0.1875 dB (manual
    /// p.21), which is 8 log-sine steps, so the operator adds the envelope shifted left 3.
    /// </remarks>
    internal static class YM3812Tables
    {
        /// <summary>
        /// The log-sine ROM: attenuation of a quarter sine, 256 entries of 12 bits.
        /// </summary>
        internal static readonly ushort[] LogSin = BuildLogSin();

        /// <summary>
        /// The exponent ROM: the fraction of 2 ^ (x / 256) in 10 bits, without the leading 1.
        /// </summary>
        internal static readonly ushort[] Exponent = BuildExponent();

        /// <summary>
        /// MULTI (registers 20-35, D3-D0) as twice the multiple, so 1/2 is a whole number.
        /// </summary>
        /// <remarks>
        /// Manual p.12, Table 3-1: 0 = 1/2, 1..9 = 1..9, A = 10, B = 10, C = 12, D = 12,
        /// E = 15, F = 15.
        /// </remarks>
        internal static readonly byte[] MultipleTimesTwo =
        {
            1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30,
        };

        /// <summary>
        /// Key scale level at block 7, at 6 dB per octave, in envelope steps of 0.1875 dB, by
        /// the top four bits of the F-number.
        /// </summary>
        /// <remarks>
        /// Manual p.14, Table 3-5 prints the 3 dB per octave values; its block 7 row is
        /// 0, 9.000, 12.000, 13.875, 15.000, 16.125, 16.875, 17.625, 18.000, 18.750, 19.125,
        /// 19.500, 19.875, 20.250, 20.625, 21.000 dB. This table is that row doubled ("6dB is
        /// twice above") and divided by 0.1875 dB. Each block below 7 is 3 dB less at
        /// 3 dB per octave, which is 32 steps here; the result does not go below 0 (the
        /// table's zeros). 3 dB per octave is this value halved and 1.5 dB per octave quartered.
        /// </remarks>
        internal static readonly byte[] KeyScaleLevelBlock7 =
        {
            0, 96, 128, 148, 160, 172, 180, 188, 192, 200, 204, 208, 212, 216, 220, 224,
        };

        /// <summary>
        /// The slot (0-17) each register offset 00-1F of the operator registers selects, or -1
        /// where the manual's map has no slot.
        /// </summary>
        /// <remarks>
        /// Manual p.7, Table 2-3: offsets 00-05, 08-0D and 10-15 are slots 1-18; 06, 07, 0E,
        /// 0F and 16-1F are not used.
        /// </remarks>
        internal static readonly sbyte[] OffsetToSlot =
        {
            0, 1, 2, 3, 4, 5, -1, -1, 6, 7, 8, 9, 10, 11, -1, -1,
            12, 13, 14, 15, 16, 17, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
        };

        /// <summary>
        /// The channel (0-8) each slot belongs to (manual p.7, Table 2-3).
        /// </summary>
        internal static readonly byte[] SlotToChannel =
        {
            0, 1, 2, 0, 1, 2, 3, 4, 5, 3, 4, 5, 6, 7, 8, 6, 7, 8,
        };

        /// <summary>
        /// The first slot (the modulator) of each channel; the second slot (the carrier) is
        /// three higher (manual p.7: "the first slot is always the modulating wave").
        /// </summary>
        internal static readonly byte[] ChannelFirstSlot =
        {
            0, 1, 2, 6, 7, 8, 12, 13, 14,
        };

        private static ushort[] BuildLogSin()
        {
            var table = new ushort[256];
            for (int x = 0; x < 256; x++)
            {
                double s = Math.Sin((x + 0.5) * Math.PI / 512.0);
                table[x] = (ushort)Math.Round(-Math.Log2(s) * 256.0);
            }
            return table;
        }

        private static ushort[] BuildExponent()
        {
            var table = new ushort[256];
            for (int x = 0; x < 256; x++)
            {
                table[x] = (ushort)Math.Round((Math.Pow(2.0, x / 256.0) - 1.0) * 1024.0);
            }
            return table;
        }
    }
}
