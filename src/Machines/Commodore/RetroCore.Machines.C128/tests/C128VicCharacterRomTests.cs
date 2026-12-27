//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using NUnit.Framework;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The C128 tells its VIC chip where the chip sees the character ROM, so the accesses
    /// that depend on it go to the right address.
    /// </summary>
    /// <remarks>
    /// The case used: the ECM bit of $D011 goes off in the middle of a text line. For one
    /// more graphics access the chip then still holds address lines 9 and 10 low, but only
    /// when the character comes from the character ROM, not when it is in RAM (the chip's own
    /// test <c>Vic2CycleTests.EcmOff_HoldsTheAddressLinesForOneMoreAccess</c> has the source).
    /// Until 2026-12-27 the C128 never told the chip (no call of
    /// <c>Vic2Base.SetBusCallbacks</c>), so the chip took every character for one in RAM.
    /// On the C128 the answer depends on the CHAREN line of the processor port: in native
    /// mode with CHAREN set the VIC sees RAM at $1000-$1FFF, with CHAREN clear the ROM
    /// (<c>C128Machine.IsCharGenWindow</c>).
    /// The processor is not run: the test writes memory and the chip's registers and clocks
    /// the machine's own VIC chip.
    /// </remarks>
    [TestFixture]
    public sealed class C128VicCharacterRomTests
    {
        // PAL: 63 clocks in a line, 312 lines in a frame.
        private const int CyclesPerLine = 63;
        private const int Lines = 312;

        // Line 95 is the fifth row of the fifth text row (first text line 51, eight lines a row).
        private const int TestLine = 95;
        private const int RowInCharacter = (TestLine - 51) % 8;

        // The VIC's addresses of that row of character $FF and of character $3F ($FF with
        // address lines 9 and 10 low: bits 6 and 7 of the screen code) with characters at $1000.
        private const ushort RowOfCharFF = 0x1000 | (0xFF << 3) | RowInCharacter;
        private const ushort RowOfChar3F = 0x1000 | (0x3F << 3) | RowInCharacter;

        /// <summary>
        /// ECM goes off in a text line of characters $FF. With the character ROM in view the
        /// first graphics access after it reads the row of character $3F, the second that of
        /// $FF. With RAM in view (CHAREN set) both read character $FF.
        /// </summary>
        /// <param name="charenSet">The CHAREN line of the processor port.</param>
        /// <param name="late">One more access with lines 9 and 10 low is expected.</param>
        [TestCase(false, true)]
        [TestCase(true, false)]
        public void EcmOff_InATextLine_HoldsTheAddressLinesOnlyForCharactersFromTheRom(bool charenSet, bool late)
        {
            using C128Machine c128 = C128TestSupport.BuildBootMachine();
            MOS6569 vic = (MOS6569)((IGraphicsMachine)c128).Display;

            // Processor port: all lines outputs; bit 2 is CHAREN.
            c128.Poke(0x0000, 0x2F);
            c128.Poke(0x0001, (byte)(charenSet ? 0x07 : 0x03));

            // RAM under the character window: other bytes than the ROM has, different for
            // the two characters, so every case reads something of its own.
            c128.Poke(RowOfCharFF, 0x5A);
            c128.Poke(RowOfChar3F, 0xA5);
            for (uint cell = 0; cell < 1000; cell++)
            {
                c128.Poke(0x0400 + cell, 0xFF);
            }

            byte seenAtFF = c128.ReadVideoMemory(RowOfCharFF);
            byte seenAt3F = c128.ReadVideoMemory(RowOfChar3F);
            if (charenSet)
            {
                Assert.That(seenAtFF, Is.EqualTo(0x5A), "CHAREN set: the VIC sees the RAM at $1000-$1FFF");
            }
            else
            {
                Assert.That(seenAtFF, Is.Not.EqualTo(0x5A), "CHAREN clear: the VIC sees the character ROM at $1000-$1FFF");
            }
            Assert.That(seenAt3F, Is.Not.EqualTo(seenAtFF), "the two characters' rows differ, or the test shows nothing");

            // Text screen at $0400, characters at $1000, ECM on.
            c128.Poke(0xD018, 0x14);
            c128.Poke(0xD016, 0x08);
            c128.Poke(0xD011, 0x5B);
            MoveTo(vic, c128, TestLine, 40);
            c128.Poke(0xD011, 0x1B);

            vic.Tick();
            Assert.That(vic.FirstHalfByte(), Is.EqualTo(late ? seenAt3F : seenAtFF), "first graphics access after ECM went off");
            vic.Tick();
            Assert.That(vic.FirstHalfByte(), Is.EqualTo(seenAtFF), "second graphics access after ECM went off");
        }

        // ── Private methods ──

        // Clocks the chip to a cycle of a line of the next frame, so everything set up before
        // is in effect. The line number changes in cycle 1.
        private static void MoveTo(MOS6569 vic, C128Machine c128, int line, int cycle)
        {
            for (int i = 0; i < CyclesPerLine * Lines; i++)
            {
                vic.Tick();
            }
            int before = RasterLine(c128);
            for (int i = 0; i <= CyclesPerLine * Lines; i++)
            {
                vic.Tick();
                int now = RasterLine(c128);
                if (now != before && now == line)
                {
                    for (int c = 0; c < cycle - 1; c++)
                    {
                        vic.Tick();
                    }
                    return;
                }
                before = now;
            }
            Assert.Fail("line " + line + " was not reached");
        }

        // The raster line the chip is on: $D012 and bit 7 of $D011.
        private static int RasterLine(C128Machine c128)
        {
            return c128.Peek(0xD012) | ((c128.Peek(0xD011) & 0x80) << 1);
        }
    }
}
