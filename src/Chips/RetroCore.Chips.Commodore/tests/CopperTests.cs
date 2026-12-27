//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Tests
{
    /// <summary>
    /// Copper lists: Amiga Hardware Reference Manual, chapter 2. Each MOVE writes a colour, and the
    /// test notes the beam position of each write.
    /// </summary>
    [TestFixture]
    public class CopperTests
    {
        private const int CopperOn = 0x8280;

        private static List<string> Run(ChipSet set, params int[] list)
        {
            List<string> writes = new List<string>();
            set.Poke(0x1000, list);
            set.SetPointer(AmigaRegister.COP1LCH, 0x1000);
            set.Set(AmigaRegister.DMACON, CopperOn);
            set.RunTo(312, 226);
            int before = -1;
            do
            {
                set.Clock();
                int color = set.Denise.ColorRegister(0);
                if (color != before) writes.Add($"{set.Agnus.Beam.Line},{set.Agnus.Beam.Horizontal:X}:{color:X3}");
                before = color;
            }
            while (!(set.Agnus.Beam.Line == 311 && set.Agnus.Beam.Horizontal == 226));
            return writes;
        }

        [Test]
        public void Moves_ComeEveryFourClocks_AndWaitTakesEight()
        {
            // The list starts at line 0. Copper turns are the even counts: 2 restart, 4 and 6 the first
            // MOVE, 8 and A the second; the WAIT (line 0) C, E, then two turns, the next MOVE 14, 16.
            List<string> writes = Run(new ChipSet(),
                0x0180, 0x0111,
                0x0180, 0x0222,
                0x0001, 0xFFFE,
                0x0180, 0x0333,
                0xFFFF, 0xFFFE);
            Assert.That(writes, Is.EqualTo(new[] { "312,0:000", "0,6:111", "0,A:222", "0,16:333" }));
        }

        [Test]
        public void Wait_StopsUntilLineAndColumn()
        {
            List<string> writes = Run(new ChipSet(),
                0x6451, 0xFFFE,
                0x0180, 0x0444,
                0xFFFF, 0xFFFE);
            // Column $50 is met in turn $50, so the MOVE is fetched in $52 and $54.
            Assert.That(writes[^1], Is.EqualTo("100,54:444"));
        }

        [Test]
        public void WaitWithMaskedLine_ComesTrueOnTheColumnAlone()
        {
            List<string> writes = Run(new ChipSet(),
                0x0081, 0x80FE,
                0x0180, 0x0444,
                0xFFFF, 0xFFFE);
            Assert.That(writes[^1], Is.EqualTo("0,84:444"));
        }

        [Test]
        public void WaitForLine128_CannotMaskTheTopLineBit()
        {
            // The mask word has no bit for line bit 7, so it always counts (manual, chapter 2).
            List<string> writes = Run(new ChipSet(),
                0x8081, 0x80FE,
                0x0180, 0x0444,
                0xFFFF, 0xFFFE);
            Assert.That(writes[^1], Is.EqualTo("128,84:444"));
        }

        [TestCase(0x0001, false)]
        [TestCase(0x6401, true)]
        public void Skip_DropsTheNextMove_WhenThePositionIsPassed(int position, bool written)
        {
            List<string> writes = Run(new ChipSet(),
                0x0180, 0x0111,
                position, 0xFFFF,
                0x0180, 0x0555,
                0xFFFF, 0xFFFE);
            Assert.That(writes.Exists(w => w.EndsWith(":555")), Is.EqualTo(written));
        }

        [Test]
        public void MoveToARegisterBelow80_StopsTheCopper_WithoutTheDangerBit()
        {
            List<string> writes = Run(new ChipSet(),
                0x0040, 0x0000,
                0x0180, 0x0777,
                0xFFFF, 0xFFFE);
            Assert.That(writes.Exists(w => w.EndsWith(":777")), Is.False);

            ChipSet danger = new ChipSet();
            danger.Set(AmigaRegister.COPCON, 2);
            writes = Run(danger,
                0x0040, 0x0000,
                0x0180, 0x0777,
                0xFFFF, 0xFFFE);
            Assert.That(writes.Exists(w => w.EndsWith(":777")), Is.True);
        }

        [Test]
        public void MoveToTheStrobe_JumpsToTheOtherList()
        {
            ChipSet set = new ChipSet();
            set.Poke(0x2000, 0x0180, 0x0999, 0xFFFF, 0xFFFE);
            set.SetPointer(AmigaRegister.COP2LCH, 0x2000);
            List<string> writes = Run(set,
                0x008A, 0x0000,
                0x0180, 0x0777,
                0xFFFF, 0xFFFE);
            Assert.That(writes.Exists(w => w.EndsWith(":777")), Is.False);
            Assert.That(writes.Exists(w => w.EndsWith(":999")), Is.True);
        }
    }
}
