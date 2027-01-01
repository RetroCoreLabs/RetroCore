//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// PB7 of the 6522 driven by timer 1 (register 11 bit 7 = 1), clock by clock.
    /// </summary>
    /// <remarks>
    /// The write of register 5 takes the pin low from the next clock on. Each time-out that sets the
    /// flag turns it over in the same moment. One-shot: one low pulse of N + 1.5 clocks; free run: a
    /// low part of N + 1.5 clocks, then parts of N + 2. In whole clocks: low in clocks 1 to N+1, high
    /// from clock N+2. Sources: [R] Figures 15 and 16, [S] 3.2.4 and Figure 8, [D 6b], [T: via10 to
    /// via13, via_pb7]. The marks are explained at <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522TimerOutputTableTests
    {
        private const int OneShot = 0x80;
        private const int FreeRun = 0xC0;

        private static MOS6522VIA NewChip(int mode)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Auxiliary, mode);
            return via;
        }

        private static int Pin(MOS6522VIA via)
        {
            return via.PortBPin7 ? 1 : 0;
        }

        /// <summary>
        /// Level of the pin by the drawings: turned over at every time-out that gives a flag.
        /// </summary>
        private static int Level(int clock, int value, int latch, bool isFreeRun)
        {
            if (clock < value + 2)
            {
                return 0;
            }

            return isFreeRun ? (((clock - (value + 2)) / (latch + 2)) & 1) ^ 1 : 1;
        }

        /// <summary>
        /// Every clock of the first turns for all first values and latches from 0 to 20. In one-shot
        /// mode the counter passes zero again without moving the pin. [R] Figures 15 and 16, [S] Figure
        /// 8, [T: via10 to via13].
        /// </summary>
        [Test]
        public void ClockByClock([Values(OneShot, FreeRun)] int mode)
        {
            Comparison all = new Comparison();
            for (int first = 0; first <= 20; first++)
            {
                for (int latch = 0; latch <= 20; latch++)
                {
                    MOS6522VIA via = NewChip(mode);
                    all.Same("high before the start", 1, Pin(via));
                    ViaRig.StartTimer1(via, first);
                    for (int clock = 1; clock < 130; clock++)
                    {
                        via.Tick();
                        all.Same("first {0}, latch {1}, clock {2}", Level(clock, first, latch, mode == FreeRun), Pin(via), first, latch, clock);
                        if (clock == 1)
                        {
                            via.WriteByte(ViaRig.Timer1LatchLow, (byte)latch);
                        }
                    }
                }
            }

            all.AssertAllSame(21 * 21 * 129);
        }

        /// <summary>
        /// The same with large values. [S] 3.2.4.
        /// </summary>
        [Test]
        public void LargeValues([Values(0xFF, 0x100, 0x1234, 0xFFFF)] int value, [Values(OneShot, FreeRun)] int mode)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(mode);
            ViaRig.StartTimer1(via, value);
            for (int clock = 1; clock < (3 * (value + 2)) + 5; clock++)
            {
                via.Tick();
                all.Same("clock {0}", Level(clock, value, value, mode == FreeRun), Pin(via), clock);
            }

            all.AssertAllSame(value);
        }

        /// <summary>
        /// Bit 7 switched on while the timer counts: high at once, whatever the pin would have been,
        /// and turned over at the next time-out that gives a flag. [T: via_pb7].
        /// </summary>
        [Test]
        public void SwitchedOnInEachClock([Values] bool isFreeRun)
        {
            Comparison all = new Comparison();
            for (int value = 0; value <= 20; value++)
            {
                int turn = value + 2;
                for (int changedIn = 1; changedIn < 2 * turn; changedIn++)
                {
                    MOS6522VIA via = NewChip(isFreeRun ? 0x40 : 0x00);
                    ViaRig.StartTimer1(via, value);
                    ViaRig.Run(via, changedIn);
                    via.WriteByte(ViaRig.Auxiliary, (byte)(isFreeRun ? FreeRun : OneShot));
                    int level = 1;
                    for (int clock = changedIn + 1; clock < 80; clock++)
                    {
                        via.Tick();
                        if (clock % turn == 0 && (isFreeRun || clock == turn))
                        {
                            level ^= 1;
                        }

                        all.Same("N {0}, on in clock {1}, clock {2}", level, Pin(via), value, changedIn, clock);
                    }
                }
            }

            all.AssertAllSame(10000);
        }

        /// <summary>
        /// Bit 7 switched off and on again while the pin is low: the inner level rests high while the
        /// bit is 0. [T: via_pb7], [D 6b].
        /// </summary>
        [Test]
        public void SwitchedOffAndOn_IsHighAgain([Values(OneShot, FreeRun)] int mode)
        {
            MOS6522VIA via = NewChip(mode);
            ViaRig.StartTimer1(via, 0x1000);
            ViaRig.Run(via, 3);
            Assert.That(via.PortBPin7, Is.False, "low while it counts");

            ViaRig.Put(via, ViaRig.Auxiliary, mode & 0x40);
            ViaRig.Put(via, ViaRig.Auxiliary, mode);

            Assert.That(via.PortBPin7, Is.True);
        }

        /// <summary>
        /// Register 5 written in each clock takes the pin low, or keeps it low, and the new time
        /// starts there. [R] Figure 15, [T: via10].
        /// </summary>
        [Test]
        public void StartedAnewInEachClock([Values(OneShot, FreeRun)] int mode)
        {
            const int value = 6;
            Comparison all = new Comparison();
            for (int writtenIn = 1; writtenIn < 40; writtenIn++)
            {
                MOS6522VIA via = NewChip(mode);
                ViaRig.StartTimer1(via, value);
                ViaRig.Run(via, writtenIn);
                via.WriteByte(ViaRig.Timer1High, 0);
                for (int clock = 1; clock < 40; clock++)
                {
                    via.Tick();
                    all.Same("written in clock {0}, {1} clocks later", Level(clock, value, value, mode == FreeRun), Pin(via), writtenIn, clock);
                }
            }

            all.AssertAllSame(39 * 39);
        }

        /// <summary>
        /// Clearing the flag, by any of its ways but register 5, and writing the latches do not move
        /// the pin. [R] Figures 15 and 16: only the start and the time-out do.
        /// </summary>
        [Test]
        public void OtherAccessesInEachClock_DoNotMoveThePin([Values(4u, 6u, 7u, 8u, 9u, 10u, 13u)] uint register, [Values] bool isWrite)
        {
            const int value = 6;
            Comparison all = new Comparison();
            for (int accessIn = 1; accessIn < 30; accessIn++)
            {
                MOS6522VIA via = NewChip(FreeRun);
                ViaRig.StartTimer1(via, value);
                for (int clock = 1; clock < 40; clock++)
                {
                    via.Tick();
                    all.Same("access in clock {0}, clock {1}", Level(clock, value, value, true), Pin(via), accessIn, clock);
                    if (clock == accessIn && isWrite)
                    {
                        // The latch keeps its value, so only the access itself could move the pin.
                        via.WriteByte(register, register == ViaRig.Timer1Low || register == ViaRig.Timer1LatchLow ? (byte)value
                            : register == ViaRig.Flags ? (byte)0x7F : (byte)0);
                    }
                    else if (clock == accessIn)
                    {
                        via.ReadByte(register);
                    }
                }
            }

            all.AssertAllSame(29 * 39);
        }

        /// <summary>
        /// Port B read with the timer output on: bit 7 is the timer level with direction bit 7 both 0
        /// and 1, whatever is written to bit 7 or stands on the pin; bits 6-0 are as without it. The
        /// written bit comes back when the output is switched off. [T: via_pb7, via10 to via13],
        /// [D 6b].
        /// </summary>
        [Test]
        public void PortBRead_Bit7IsTheTimerLevel(
            [Values(0x00, 0x7F, 0x80, 0xFF, 0x2A, 0xD5)] int direction, [Values(0x00, 0xFF, 0x5A)] int output,
            [Values(0x00, 0xFF, 0x3C)] int pins, [Values] bool isLatching)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(FreeRun | (isLatching ? 0x02 : 0x00));
            ViaRig.Put(via, ViaRig.DirectionB, direction);
            ViaRig.Put(via, ViaRig.PortB, output);
            via.SetPortBInput((byte)pins);
            if (isLatching)
            {
                via.SetCb1(true);
                via.Tick();
                via.SetCb1(false); // the active edge: the pins are held
                via.Tick();
            }

            int others = ((direction & output) | (~direction & pins)) & 0x7F;
            ViaRig.StartTimer1(via, 5);
            for (int clock = 1; clock < 40; clock++)
            {
                via.Tick();
                int expected = others | (Level(clock, 5, 5, true) << 7);
                all.Same("look in clock {0}", expected, via.PeekByte(ViaRig.PortB), clock);
                if (!isLatching)
                {
                    all.Same("read in clock {0}", expected, via.ReadByte(ViaRig.PortB), clock);
                }
            }

            all.AssertAllSame(39);

            ViaRig.Put(via, ViaRig.Auxiliary, 0x40);
            Assert.That(ViaRig.Get(via, ViaRig.PortB), Is.EqualTo(((direction & output) | (~direction & pins)) & 0xFF),
                "timer output off: the port as it was written");
        }

        /// <summary>
        /// A reset makes PB7 an ordinary input again, in the middle of a low pulse. [R] Reset.
        /// </summary>
        [Test]
        public void Reset_GivesThePinBack([Values] bool pin)
        {
            MOS6522VIA via = NewChip(OneShot);
            ViaRig.StartTimer1(via, 100);
            ViaRig.Run(via, 5);
            Assert.That(via.PortBPin7, Is.False, "low before the reset");

            via.Reset();
            via.SetPortBInput(pin ? (byte)0xFF : (byte)0x7F);
            via.Tick();

            Assert.That(ViaRig.Get(via, ViaRig.PortB), Is.EqualTo(pin ? 0xFF : 0x7F));
        }
    }
}
