//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The TD720 graphics board's light pen, driven by host mouse clicks: what the pen hardware
    /// latches when the pen sees the beam at a dot.
    /// </summary>
    /// <remarks>
    /// <para><b>What the firmware reads, READ in U61</b></para>
    /// Inputs:
    ///  - Port 20 bit 2: the pen's tip switch, low while pressed. While it is low the cross-hair
    ///    command (ESC SUB, 1EB1) blinks control latch bit 6 (1F31-1F7D).
    ///  - Port 20 bit 3: a pen hit is latched. Then 0DB0 reads display chip registers 16/17 (the
    ///    light pen address) and port 60, and 1F93 turns them into a dot. The command reads twice
    ///    and reports when both readings agree (1EC6-1EF4), with the report routine at 0741.
    ///  - Port 20 bit 4 must be low for the command to start (0D99).
    /// <para><b>RECONSTRUCTED, not known from hardware (BUGS.md)</b></para>
    /// No schematic shows the circuit behind port 60. From 1F93's arithmetic it carries: bits 1-4 a
    /// 4-bit position inside the character, looked up in the table at 0DD3; bit 0 a check bit that
    /// must match the address's bit 0 when bit 4 (also the top bit of the position) is set and
    /// differ from it when bit 4 is clear; bits 5-6 the scan line inside the row;
    /// bit 7 which side of a row boundary. Ronny chose (2026-12-05) to fill it by working that
    /// arithmetic backwards: <see cref="Encode"/> searches latch values until the firmware's own
    /// sums give the clicked dot. The firmware then runs unchanged on those values. The sums below
    /// are only that search; they are never used as the reported answer.
    /// </remarks>
    public static class Td720LightPen
    {
        /// <summary>
        /// The firmware's table at 0DD3, indexed by port 60 AND 1Eh.
        /// </summary>
        private static readonly byte[] s_fineTable =
        {
            0x05, 0x04, 0x07, 0x06, 0x09, 0x08, 0x03, 0x02, 0x0D, 0x0C, 0x0F, 0x0E, 0x01, 0x00, 0x0B, 0x0A,
            0x15, 0x14, 0x17, 0x16, 0x19, 0x18, 0x13, 0x12, 0x1D, 0x1C, 0x1F, 0x1E, 0x11, 0x10, 0x1B, 0x1A,
        };

        /// <summary>
        /// Highest refresh address searched: 85 rows of 24 characters, plus one row.
        /// </summary>
        public const int MaxAddress = 86 * 24;

        /// <summary>
        /// Finds the display chip address and port 60 byte for which the firmware computes the
        /// given dot, or the nearest dot it can compute.
        /// </summary>
        /// <param name="dotX">
        /// Graphics dot across, 0-719.
        /// </param>
        /// <param name="dotLine">
        /// Graphics dot line from the top, 0-335.
        /// </param>
        /// <param name="columnOffset">
        /// The sideways offset the firmware uses (F2BB), from the display chip's sync position.
        /// </param>
        /// <param name="address">
        /// The refresh address for registers 16/17.
        /// </param>
        /// <param name="port60">
        /// The byte port 60 reads.
        /// </param>
        /// <returns>
        /// How far, in dots, the firmware's result will be from the clicked dot (0 when exact).
        /// </returns>
        public static int Encode(int dotX, int dotLine, int columnOffset, out int address, out byte port60)
        {
            int wantX = Math.Clamp(dotX, 0, 719);
            int wantY = 335 - Math.Clamp(dotLine, 0, 335);
            int best = int.MaxValue;
            address = 0;
            port60 = 0;
            for (int a = 0; a <= MaxAddress && best > 0; a++)
            {
                // Bits 1-4 index the table (bit 4 included). The firmware accepts a reading when bit 4
                // is set and the check bit (bit 0) equals the address's bit 0, or when bit 4 is clear
                // and they differ (1F9C-1FDD).
                for (int index = 0; index < 16 && best > 0; index++)
                {
                    byte check = (byte)((index & 8) != 0 ? (a & 1) : ((a & 1) ^ 1));
                    for (int scan = 0; scan < 4 && best > 0; scan++)
                    {
                        for (int side = 0; side < 2 && best > 0; side++)
                        {
                            byte p = (byte)((index << 1) | check | (scan << 5) | (side << 7));
                            FirmwareSums(a, p, columnOffset, out int x, out int y);
                            int distance = Math.Abs(x - wantX) + Math.Abs(y - wantY);
                            if (distance < best)
                            {
                                best = distance;
                                address = a;
                                port60 = p;
                            }
                        }
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// The firmware's sums at 1FE0-20D9 (decompiled in the Ghidra project, routine
        /// lightpen_address_to_xy), with F2BD = 0 (never written).
        /// </summary>
        /// <param name="rawAddress">
        /// Registers 16/17.
        /// </param>
        /// <param name="p">
        /// Port 60.
        /// </param>
        /// <param name="offset">
        /// F2BB.
        /// </param>
        /// <param name="x">
        /// The X the firmware stores in F005.
        /// </param>
        /// <param name="y">
        /// The Y the firmware stores in F007 (from the bottom).
        /// </param>
        private static void FirmwareSums(int rawAddress, byte p, int offset, out int x, out int y)
        {
            byte v = s_fineTable[p & 0x1E];
            int a = rawAddress - ((v & 0x10) != 0 ? 3 : 2);
            int fine = v + 11;
            if (fine > 0x1F)
            {
                fine = v - 0x14;
                a++;
            }
            int r = a % 24;
            if (r == 0 && (p & 0x80) == 0)
            {
                r = 24;
            }
            x = Math.Clamp((r * 32) + fine - offset - 24, 0, 719);
            int yy = 335 - ((a / 24) * 4) + (3 - ((p >> 5) & 3)) - 2;
            y = yy > -10 ? Math.Clamp(yy, 0, 335) : 335;
        }
    }
}
