//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The chips of the C128 get their clocks inside an instruction of the Z80: a chip register is read in the
    /// T-state in which the Z80 reads it, not as the chip was when the instruction began.
    /// </summary>
    [TestFixture]
    public class C128Z80ClockTests
    {
        private const ushort Program = 0x2000;
        private const ushort FirstValue = 0x3000;
        private const ushort SecondValue = 0x3001;

        /// <summary>
        /// Timer A of CIA 1 counts the clocks of the chips, and the Z80 has two T-states in each. LD A,(HL) has
        /// 7 T-states and reads its data in the last memory cycle; LD A,(IX+d) has 19 and also reads in the last
        /// one, 12 T-states later in the instruction; LD (nn),A between them has 13 (Zilog UM0080, the timing of
        /// each instruction). So 13 + 12 + 7 = 32 T-states lie between the two reads of the timer: 16 clocks.
        /// With the chips clocked after each instruction it would be the 7 + 13 = 20 T-states of the first two
        /// instructions: 10 clocks.
        /// </summary>
        [Test]
        public void TimerReadByTwoZ80Instructions_ShowsTheClocksBetweenTheTwoReads()
        {
            byte[] program =
            {
                0x21, 0x04, 0xDC,           // LD HL,$DC04
                0xDD, 0x21, 0x04, 0xDC,     // LD IX,$DC04
                0x7E,                       // LD A,(HL)
                0x32, 0x00, 0x30,           // LD ($3000),A
                0xDD, 0x7E, 0x00,           // LD A,(IX+0)
                0x32, 0x01, 0x30,           // LD ($3001),A
                0x18, 0xFE,                 // JR to itself
            };
            using C128Machine c128 = new C128Machine(null, null, new byte[0x4000]);
            c128.Run(1);                          // takes the reset
            for (int i = 0; i < program.Length; i++)
            {
                c128.Poke((uint)(Program + i), program[i]);
            }
            c128.Poke(0xDC04, 0xFF);
            c128.Poke(0xDC05, 0xFF);
            c128.Poke(0xDC0E, 0x11);              // load the timer and start it
            c128.Poke(0xD505, 0x00);              // the Z80
            c128.Z80.Registers.State.PC = Program;
            c128.Z80.TurboMode = true;

            c128.Run(7);

            int first = c128.Peek(FirstValue);
            int second = c128.Peek(SecondValue);
            Assert.That((first - second) & 0xFF, Is.EqualTo(16));
        }
    }
}
