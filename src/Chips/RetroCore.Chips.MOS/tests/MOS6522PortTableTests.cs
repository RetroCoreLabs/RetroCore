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
    /// What a read of the two ports of the 6522 gives: direction, output, pins and latching, with the
    /// difference between port A (always the pin) and port B (the output register for output bits).
    /// </summary>
    /// <remarks>
    /// Sources: [R] Port A and Port B Operation, Figures 5, 6 and 12; [M] p.4; [S] p.1-2, Figure 2;
    /// [W] 2.1, Table 2-2; [D 5, 6a]. The marks are explained at <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522PortTableTests
    {
        private static readonly byte[] s_outputs = { 0x00, 0xFF, 0x5A, 0x33 };

        private static uint PortOf(bool isPortB)
        {
            return isPortB ? ViaRig.PortB : ViaRig.PortA;
        }

        private static void Pins(MOS6522VIA via, bool isPortB, int level)
        {
            if (isPortB)
            {
                via.SetPortBInput((byte)level);
            }
            else
            {
                via.SetPortAInput((byte)level);
            }
        }

        private static void Line1(MOS6522VIA via, bool isPortB, bool level)
        {
            if (isPortB)
            {
                via.SetCb1(level);
            }
            else
            {
                via.SetCa1(level);
            }
        }

        /// <summary>
        /// A chip with latching on, all pins inputs and the line at its rest level: the next call of
        /// <see cref="ActiveEdge"/> is the first active edge.
        /// </summary>
        private static MOS6522VIA NewLatching(bool isPortB, bool isRising, bool isLatchOn = true)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Peripheral, isRising ? 0x11 : 0x00);
            Line1(via, isPortB, !isRising);
            via.Tick();
            ViaRig.Put(via, ViaRig.Flags, 0x7F);
            ViaRig.Put(via, ViaRig.Auxiliary, isLatchOn ? (isPortB ? 0x02 : 0x01) : 0x00);
            return via;
        }

        private static void ActiveEdge(MOS6522VIA via, bool isPortB, bool isRising)
        {
            Line1(via, isPortB, isRising);
            via.Tick();
        }

        private static void EdgeBack(MOS6522VIA via, bool isPortB, bool isRising)
        {
            Line1(via, isPortB, !isRising);
            via.Tick();
        }

        // ---- Not latched -------------------------------------------------------------------

        /// <summary>
        /// Port B without latching, every direction with every pin value: input bits give the pin,
        /// output bits the output register, whatever the pin does. [R] Figure 5, [W] Table 2-2, [D 6a].
        /// </summary>
        [Test]
        public void PortB_EveryDirection_EveryPinValue([Range(0, 3)] int outputNumber)
        {
            Comparison all = new Comparison();
            int output = s_outputs[outputNumber];
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.PortB, output);
            for (int direction = 0; direction < 256; direction++)
            {
                ViaRig.Put(via, ViaRig.DirectionB, direction);
                for (int pins = 0; pins < 256; pins++)
                {
                    via.SetPortBInput((byte)pins);
                    int expected = (direction & output) | (~direction & pins & 0xFF);
                    all.Same("direction {0}, pins {1}", expected, ViaRig.Get(via, ViaRig.PortB), direction, pins);
                }
            }

            all.AssertAllSame(65536);
        }

        /// <summary>
        /// Port A without latching, every direction with every pin value, at registers 1 and 15. The
        /// outside leaves output pins alone (gives them as high), so a pin that is an output has the
        /// level the chip drives. [R] Figure 6, [M] p.4, [W] 2.1, [D 5].
        /// </summary>
        [Test]
        public void PortA_EveryDirection_EveryPinValue([Range(0, 3)] int outputNumber)
        {
            Comparison all = new Comparison();
            int output = s_outputs[outputNumber];
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.PortAPlain, output);
            for (int direction = 0; direction < 256; direction++)
            {
                ViaRig.Put(via, ViaRig.DirectionA, direction);
                for (int pins = 0; pins < 256; pins++)
                {
                    via.SetPortAInput((byte)(pins | direction));
                    int expected = (direction & output) | (~direction & pins & 0xFF);
                    all.Same("direction {0}, pins {1}, register 1", expected, ViaRig.Get(via, ViaRig.PortA), direction, pins);
                    all.Same("direction {0}, pins {1}, register 15", expected, ViaRig.Get(via, ViaRig.PortAPlain), direction, pins);
                }
            }

            all.AssertAllSame(2 * 65536);
        }

        /// <summary>
        /// Port A gives the level on the pin also when something outside pulls an output that is high
        /// down to low. Every direction with every pin value; the output register is $FF. [R] Port A and
        /// Port B Operation and Figure 6, [M] p.4, [W] 2.1, [D 5].
        /// </summary>
        [Test]
        public void PortA_OutputPulledLowFromOutside_ReadsLow([Values(ViaRig.PortA, ViaRig.PortAPlain)] uint register)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.PortAPlain, 0xFF);
            for (int direction = 0; direction < 256; direction++)
            {
                ViaRig.Put(via, ViaRig.DirectionA, direction);
                for (int pins = 0; pins < 256; pins++)
                {
                    via.SetPortAInput((byte)pins);
                    all.Same("direction {0}, pins {1}", pins, ViaRig.Get(via, register), direction, pins);
                }
            }

            all.AssertAllSame(65536);
        }

        /// <summary>
        /// Pins that nothing outside drives read high after a reset. [R] Peripheral Port A (pull-ups);
        /// port B: [D 6a].
        /// </summary>
        [Test]
        public void UnconnectedPins_ReadHigh([Values] bool isPortB)
        {
            MOS6522VIA via = ViaRig.NewChip();

            Assert.That(ViaRig.Get(via, PortOf(isPortB)), Is.EqualTo(0xFF));
        }

        // ---- Latched -----------------------------------------------------------------------

        /// <summary>
        /// Input pins held at the active edge, every pin value, with either edge as the active one: the
        /// read that clears the flag still gives the held value, the next one the pins of now. [S]
        /// p.1-2, [W] 2.1, [D 5, 6a].
        /// </summary>
        [Test]
        public void Held_UntilTheReadThatClearsTheFlag([Values] bool isPortB, [Values] bool isRising)
        {
            Comparison all = new Comparison();
            uint port = PortOf(isPortB);
            MOS6522VIA via = NewLatching(isPortB, isRising);
            for (int pins = 0; pins < 256; pins++)
            {
                Pins(via, isPortB, pins);
                all.Same("pins {0}, before the edge", pins, via.PeekByte(port), pins);
                ActiveEdge(via, isPortB, isRising);
                for (int other = 0; other < 4; other++)
                {
                    Pins(via, isPortB, pins ^ (0x5B * (other + 1)));
                    all.Same("pins {0}, held, change {1}", pins, via.PeekByte(port), pins, other);
                }

                EdgeBack(via, isPortB, isRising);
                all.Same("pins {0}, after the edge back", pins, via.PeekByte(port), pins);
                Pins(via, isPortB, ~pins);
                all.Same("pins {0}, the read that clears the flag", pins, ViaRig.Get(via, port), pins);
                all.Same("pins {0}, the next read", ~pins & 0xFF, ViaRig.Get(via, port), pins);
            }

            all.AssertAllSame(256 * 8);
        }

        /// <summary>
        /// The latch is open while the flag is clear: with latching on and no edge yet, every read gives
        /// the pins of now, also after an edge that is not the active one. [M] p.4, [S] Figure 2,
        /// [W] 2.1.
        /// </summary>
        [Test]
        public void OpenUntilTheActiveEdge([Values] bool isPortB, [Values] bool isRising)
        {
            Comparison all = new Comparison();
            uint port = PortOf(isPortB);
            MOS6522VIA via = NewLatching(isPortB, isRising);
            for (int pins = 0; pins < 256; pins++)
            {
                Pins(via, isPortB, pins);
                all.Same("pins {0}", pins, ViaRig.Get(via, port), pins);
            }

            Pins(via, isPortB, 0x12);
            ActiveEdge(via, isPortB, isRising);
            ViaRig.Get(via, port);
            EdgeBack(via, isPortB, isRising);
            Pins(via, isPortB, 0x34);
            all.Same("after the edge back", 0x34, ViaRig.Get(via, port));
            all.AssertAllSame(257);
        }

        /// <summary>
        /// A second active edge while the flag is still set does not take the pins again: the first
        /// value stays. [M] p.4 (held "until the interrupt flag is cleared"), [D 5, 6a].
        /// </summary>
        [Test]
        public void SecondEdgeWhileHeld_KeepsTheFirstValue([Values] bool isPortB, [Values] bool isRising)
        {
            uint port = PortOf(isPortB);
            MOS6522VIA via = NewLatching(isPortB, isRising);
            Pins(via, isPortB, 0xC6);
            ActiveEdge(via, isPortB, isRising);
            EdgeBack(via, isPortB, isRising);
            Pins(via, isPortB, 0x39);
            ActiveEdge(via, isPortB, isRising);

            Assert.That(ViaRig.Get(via, port), Is.EqualTo(0xC6), "the first value");
            Assert.That(ViaRig.Get(via, port), Is.EqualTo(0x39), "then the pins of now");
        }

        /// <summary>
        /// Register 15 gives the held value, clears nothing, and the value stays held. [R] Figure 6,
        /// [D 5].
        /// </summary>
        [Test]
        public void Register15_LeavesThePortHeld([Values] bool isRising)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewLatching(false, isRising);
            Pins(via, false, 0xC6);
            ActiveEdge(via, false, isRising);
            Pins(via, false, 0x39);
            for (int i = 0; i < 5; i++)
            {
                all.Same("read {0}", 0xC6, ViaRig.Get(via, ViaRig.PortAPlain), i);
                all.Same("flag after read {0}", 1, ViaRig.Flag(via, ViaRig.FlagCa1), i);
            }

            ViaRig.Put(via, ViaRig.PortAPlain, 0x77);
            all.Same("after a write of register 15", 0xC6, ViaRig.Get(via, ViaRig.PortAPlain));
            all.Same("register 1", 0xC6, ViaRig.Get(via, ViaRig.PortA));
            all.Same("register 15 after it", 0x39, ViaRig.Get(via, ViaRig.PortAPlain));
            all.AssertAllSame(13);
        }

        /// <summary>
        /// The latch opens when the flag is cleared by register 13 or by a write of the port, and when
        /// the latch bit goes to 0. It stays closed when another flag is cleared. [M] p.4, [D 5]; the
        /// latch bit: [R] Figure 12.
        /// </summary>
        /// <param name="isPortB">
        /// Port B or port A.
        /// </param>
        /// <param name="way">
        /// 0: a one to the flag in register 13; 1: a write of the port; 2: latch bit 0; 3: ones to all
        /// other flags; 4: the other port read and written.
        /// </param>
        [Test]
        public void WhatOpensTheLatch([Values] bool isPortB, [Range(0, 4)] int way)
        {
            uint port = PortOf(isPortB);
            int flag = isPortB ? ViaRig.FlagCb1 : ViaRig.FlagCa1;
            MOS6522VIA via = NewLatching(isPortB, false);
            Pins(via, isPortB, 0xC6);
            ActiveEdge(via, isPortB, false);
            Pins(via, isPortB, 0x39);
            Assert.That(via.PeekByte(port), Is.EqualTo((byte)0xC6), "held");

            switch (way)
            {
                case 0:
                    ViaRig.Put(via, ViaRig.Flags, flag);
                    break;
                case 1:
                    ViaRig.Put(via, port, 0x00);
                    break;
                case 2:
                    ViaRig.Put(via, ViaRig.Auxiliary, 0x00);
                    break;
                case 3:
                    ViaRig.Put(via, ViaRig.Flags, 0xFF & ~flag);
                    break;
                default:
                    ViaRig.Get(via, PortOf(!isPortB));
                    ViaRig.Put(via, PortOf(!isPortB), 0xFF);
                    break;
            }

            Assert.That(via.PeekByte(port), Is.EqualTo(way <= 2 ? (byte)0x39 : (byte)0xC6));
        }

        /// <summary>
        /// Latch bit and flag together close the latch, in any order: with the flag set already, the
        /// pins of the moment in which the latch bit goes to 1 are held. [D 5, 6a].
        /// </summary>
        [Test]
        public void LatchBitSetWhileTheFlagIsSet_HoldsThePinsOfThatMoment([Values] bool isPortB, [Values] bool isRising)
        {
            uint port = PortOf(isPortB);
            MOS6522VIA via = NewLatching(isPortB, isRising, false);
            Pins(via, isPortB, 0xC6);
            ActiveEdge(via, isPortB, isRising);
            Pins(via, isPortB, 0x39);
            Assert.That(via.PeekByte(port), Is.EqualTo((byte)0x39), "latching off");

            ViaRig.Put(via, ViaRig.Auxiliary, 0x03);
            Pins(via, isPortB, 0x81);

            Assert.That(ViaRig.Get(via, port), Is.EqualTo(0x39), "the pins when the latch bit was set");
            Assert.That(ViaRig.Get(via, port), Is.EqualTo(0x81), "then the pins of now");
        }

        /// <summary>
        /// Each port has its own latch bit and its own line: bit 0 with CA1 holds port A only, bit 1
        /// with CB1 port B only. [R] Figure 12.
        /// </summary>
        [Test]
        public void EachPortHasItsOwnLatch([Range(0, 3)] int latchBits, [Values] bool isCa1Edge, [Values] bool isCb1Edge)
        {
            MOS6522VIA via = NewLatching(false, false);
            via.SetCb1(true);
            via.Tick();
            ViaRig.Put(via, ViaRig.Auxiliary, latchBits);
            via.SetPortAInput(0x11);
            via.SetPortBInput(0x22);
            via.Tick();
            if (isCa1Edge)
            {
                via.SetCa1(false);
            }

            if (isCb1Edge)
            {
                via.SetCb1(false);
            }

            via.Tick();
            via.SetPortAInput(0x33);
            via.SetPortBInput(0x44);

            Assert.That(ViaRig.Get(via, ViaRig.PortA), Is.EqualTo((latchBits & 1) != 0 && isCa1Edge ? 0x11 : 0x33), "port A");
            Assert.That(ViaRig.Get(via, ViaRig.PortB), Is.EqualTo((latchBits & 2) != 0 && isCb1Edge ? 0x22 : 0x44), "port B");
        }

        /// <summary>
        /// Latching in each mode of CA2 or CB2: only the flag of CA1 (CB1) closes and opens the latch.
        /// An edge of the second line holds nothing, and its flag, which stays set in the "independent"
        /// modes, does not keep the latch closed. [R] Port A and Port B Operation, [M] p.4.
        /// </summary>
        [Test]
        public void Latching_InEachModeOfTheSecondLine([Values] bool isPortB, [Range(0, 7)] int mode, [Values] bool isRising)
        {
            uint port = PortOf(isPortB);
            MOS6522VIA via = NewLatching(isPortB, isRising);
            ViaRig.Put(via, ViaRig.Peripheral, isPortB ? (mode << 5) | (isRising ? 0x10 : 0) : (mode << 1) | (isRising ? 0x01 : 0));
            for (int i = 0; i < 2; i++)
            {
                Pins(via, isPortB, 0x0F);
                if (isPortB)
                {
                    via.SetCb2Input(i == 0);
                }
                else
                {
                    via.SetCa2Input(i == 0);
                }

                via.Tick();
                Pins(via, isPortB, 0xF0);
                Assert.That(via.PeekByte(port), Is.EqualTo((byte)0xF0), "an edge of the second line holds nothing");
            }

            Pins(via, isPortB, 0xC6);
            ActiveEdge(via, isPortB, isRising);
            Pins(via, isPortB, 0x39);
            Assert.That(ViaRig.Get(via, port), Is.EqualTo(0xC6), "held by the first line");
            Assert.That(ViaRig.Get(via, port), Is.EqualTo(0x39), "open after the read");
        }

        /// <summary>
        /// Port B held, every direction with every held value: the input bits are the pins of the edge,
        /// the output bits the output register. [R] Figure 5, [W] Table 2-2, [D 6a].
        /// </summary>
        [Test]
        public void PortB_Held_EveryDirection([Range(0, 3)] int outputNumber)
        {
            Comparison all = new Comparison();
            int output = s_outputs[outputNumber];
            MOS6522VIA via = NewLatching(true, false);
            ViaRig.Put(via, ViaRig.PortB, output);
            for (int direction = 0; direction < 256; direction++)
            {
                ViaRig.Put(via, ViaRig.DirectionB, direction);
                for (int step = 0; step < 32; step++)
                {
                    int pins = ((step * 73) + direction) & 0xFF;
                    via.SetPortBInput((byte)pins);
                    ActiveEdge(via, true, false);
                    via.SetPortBInput((byte)~pins);
                    EdgeBack(via, true, false);
                    all.Same("direction {0}, pins {1}, held", (direction & output) | (~direction & pins & 0xFF), ViaRig.Get(via, ViaRig.PortB), direction, pins);
                    all.Same("direction {0}, pins {1}, open", (direction & output) | (~direction & ~pins & 0xFF), ViaRig.Get(via, ViaRig.PortB), direction, pins);
                }
            }

            all.AssertAllSame(256 * 64);
        }

        /// <summary>
        /// Bits made outputs while port B is held show the output register at once, not the held pins.
        /// Every direction. [R] Figure 5, [W] Table 2-2, [D 6a].
        /// </summary>
        [Test]
        public void PortB_BitsMadeOutputsWhileHeld_ShowTheOutputRegister([Range(0, 3)] int outputNumber)
        {
            Comparison all = new Comparison();
            int output = s_outputs[outputNumber];
            MOS6522VIA via = NewLatching(true, false);
            ViaRig.Put(via, ViaRig.PortB, output);
            via.SetPortBInput((byte)~output);
            ActiveEdge(via, true, false);
            for (int direction = 0; direction < 256; direction++)
            {
                ViaRig.Put(via, ViaRig.DirectionB, direction);
                int expected = (direction & output) | (~direction & ~output & 0xFF);
                all.Same("direction {0}", expected, via.PeekByte(ViaRig.PortB), direction);
            }

            Assert.That(ViaRig.Flag(via, ViaRig.FlagCb1), Is.EqualTo(1), "still held");
            all.AssertAllSame(256);
        }

        /// <summary>
        /// Port A held, every direction: all eight bits are the levels on the pins at the edge, output
        /// bits too, whatever is written to the output register afterwards. [R] Figure 6.
        /// </summary>
        [Test]
        public void PortA_Held_EveryDirection_OutputBitsToo()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewLatching(false, false);
            for (int direction = 0; direction < 256; direction++)
            {
                ViaRig.Put(via, ViaRig.DirectionA, direction);
                for (int step = 0; step < 16; step++)
                {
                    int pins = ((step * 73) + direction) & 0xFF;
                    int output = (step * 41) & 0xFF;
                    ViaRig.Put(via, ViaRig.PortAPlain, output);
                    via.SetPortAInput((byte)(pins | direction));
                    ActiveEdge(via, false, false);
                    int held = (direction & output) | (~direction & pins & 0xFF);
                    ViaRig.Put(via, ViaRig.PortAPlain, ~output & 0xFF);
                    via.SetPortAInput((byte)(~pins | direction));
                    EdgeBack(via, false, false);
                    all.Same("direction {0}, pins {1}, output {2}, held", held, ViaRig.Get(via, ViaRig.PortA), direction, pins, output);
                    all.Same("direction {0}, pins {1}, output {2}, open", ~held & 0xFF, ViaRig.Get(via, ViaRig.PortA), direction, pins, output);
                }
            }

            all.AssertAllSame(256 * 32);
        }

        /// <summary>
        /// A write of register 15 sets the output register exactly like register 1, every value, and
        /// touches neither a flag nor CA2 in any mode. [R] Figure 6.
        /// </summary>
        [Test]
        public void Register15_WritesTheSameOutputRegister([Range(0, 7)] int ca2Mode)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.DirectionA, 0xFF);
            via.SetCa1(true);
            via.Tick();
            via.SetCa1(false);
            via.Tick();
            ViaRig.Put(via, ViaRig.Peripheral, ca2Mode << 1);
            int moves = 0;
            via.OnCa2Output += level => moves++;
            for (int value = 0; value < 256; value++)
            {
                ViaRig.Put(via, ViaRig.PortAPlain, value);
                all.Same("value {0}, output register", value, via.PortAOutputRegister, value);
                all.Same("value {0}, read at register 15", value, ViaRig.Get(via, ViaRig.PortAPlain), value);
                all.Same("value {0}, flag", 1, ViaRig.Flag(via, ViaRig.FlagCa1), value);
            }

            all.Same("moves of CA2", 0, moves);
            all.AssertAllSame(769);
        }
    }
}
