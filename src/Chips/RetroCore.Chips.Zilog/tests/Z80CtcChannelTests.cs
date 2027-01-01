//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Zilog.Tests
{
    /// <summary>
    /// The four channels of the CTC against the Zilog user manual UM008101-0601 ("the manual") and the Z-80 CTC
    /// product specification of February 1980 ("the specification").
    /// </summary>
    [TestFixture]
    public sealed class Z80CtcChannelTests
    {
        private delegate void NoteTaker(string text);

        private const int Constant = 3;

        private static Z80CTC New() => new Z80CTC(0x18, "CTC");

        private static void Program(Z80CTC ctc, int channel, int control, int constant)
        {
            ctc.WriteChannel((byte)channel, (byte)control);
            if ((control & 0x04) != 0) ctc.WriteChannel((byte)channel, (byte)constant);
        }

        /// <summary>
        /// Every time constant in timer mode: the pulses come each P x TC clocks, and 0 is 256 (the manual, CTC TIMER
        /// Mode and Table 6).
        /// </summary>
        [Test]
        public void EveryTimeConstant([Values(16, 256)] int prescaler)
        {
            for (int constant = 0; constant < 256; constant++)
            {
                Z80CTC ctc = New();
                Program(ctc, 1, prescaler == 256 ? 0x25 : 0x05, constant);
                int turn = (constant == 0 ? 256 : constant) * prescaler;
                Assert.That(ctc.GetChannelCountOut(1), Is.EqualTo(turn));
                ctc.Tick(turn - 1);
                Assert.That(ctc.ReadChannel(1), Is.EqualTo((byte)1), $"constant {constant}: the last count");
                ctc.Tick(1);
                Assert.That(ctc.ReadChannel(1), Is.EqualTo((byte)constant), $"constant {constant}: loaded again");
                ctc.Tick((turn * 5) + prescaler);
                Assert.That(ctc.ReadChannel(1), Is.EqualTo((byte)(constant - (constant == 1 ? 0 : 1))), $"constant {constant}: five turns and one count in one call");
            }
        }

        /// <summary>
        /// Interrupts turned on later are "not retroactive to a preceding zero-count condition" (the manual, bit 7).
        /// </summary>
        [Test]
        public void InterruptsTurnedOn_AreForTheNextZeroCount()
        {
            Z80CTC ctc = New();
            Program(ctc, 0, 0x05, 1);
            ctc.Tick(20);
            ctc.WriteChannel(0, 0x81);
            Assert.That(ctc.InterruptLine, Is.False);
            ctc.Tick(12);
            Assert.That(ctc.InterruptLine, Is.True);
        }

        /// <summary>
        /// The priority of the channels, for each pair: a lower channel waits for the RETI of a higher one, a higher
        /// one interrupts a lower one, and each vector names its channel (the manual, Table 7 and Daisy-Chain
        /// Interrupt Servicing).
        /// </summary>
        /// <param name="first">
        /// The channel that is served when the other one asks.
        /// </param>
        /// <param name="second">
        /// The other channel.
        /// </param>
        [Test]
        public void Priorities([Range(0, 3)] int first, [Range(0, 3)] int second)
        {
            Z80CTC ctc = New();
            ctc.WriteChannel(0, 0xE0);
            Program(ctc, first, 0xC5, 1);
            if (second != first) Program(ctc, second, 0xC5, 1);
            Pulse(ctc, first);
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)(0xE0 + (first * 2))));
            Assert.That(ctc.InterruptLine, Is.False);
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0xFF), "none asks: the empty bus");

            Pulse(ctc, second);
            Assert.That(ctc.InterruptLine, Is.EqualTo(second < first));
            if (second >= first) ctc.ReturnFromInterrupt();
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)(0xE0 + (second * 2))));
            ctc.ReturnFromInterrupt();
            if (second < first)
            {
                Pulse(ctc, first);
                Assert.That(ctc.InterruptLine, Is.False, "the first one is still in service");
                ctc.ReturnFromInterrupt();
                Assert.That(ctc.InterruptLine, Is.True);
            }
        }

        private static void Pulse(Z80CTC ctc, int channel)
        {
            ctc.PulseTrigger((byte)channel);
        }

        /// <summary>
        /// RESET "stops all channels from counting and resets interrupt enable bits"; INT goes inactive (the manual,
        /// RESET). All channels must be programmed again.
        /// </summary>
        [Test]
        public void Reset_StopsAll()
        {
            Z80CTC ctc = New();
            bool line = false;
            ctc.OnInterruptLineChanged += active => line = active;
            for (int channel = 0; channel < 4; channel++) Program(ctc, channel, 0x85, 1);
            ctc.Tick(16);
            ctc.AcknowledgeInterrupt();
            ctc.ReturnFromInterrupt();
            Assert.That(line, Is.True);
            ctc.WriteChannel(2, 0x05);

            ctc.Reset();
            Assert.That(line, Is.False);
            ctc.Tick(1000);
            Assert.That(ctc.InterruptLine, Is.False);
            for (int channel = 0; channel < 4; channel++)
            {
                Assert.That(ctc.PeekIndirectRegister(channel, (int)Z80CtcRegister.ControlWord), Is.EqualTo((byte)0x03));
            }

            Program(ctc, 2, 0x85, 2);
            ctc.Tick(32);
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0x14), "nothing is left in service, and no constant awaited");
        }

        /// <summary>
        /// "For counts greater than 256, more than one counter can be cascaded" (the specification): three channels in
        /// a row, by the connection in the chip object and by the machine's own wire on the outputs.
        /// </summary>
        [Test]
        public void ChannelsInARow([Values(0x45, 0x55)] int control)
        {
            Z80CTC ctc = New();
            ctc.ConnectZeroCount(0, 2);
            ctc.ConnectZeroCount(2, 3);
            Assert.That(() => ctc.ConnectZeroCount(2, 0), Throws.ArgumentException, "a ring");
            Assert.That(() => ctc.ConnectZeroCount(3, 0), Throws.InstanceOf<ArgumentOutOfRangeException>(), "channel 3 has no output");

            int interrupts = 0;
            ctc.OnInterruptRaised += _ => interrupts++;
            Program(ctc, 3, control | 0x80, 4);
            Program(ctc, 2, control, 3);
            Program(ctc, 0, 0x05, 2);
            Assert.That(ctc.GetChannelCountOut(3), Is.EqualTo(2 * 16 * 3 * 4));
            ctc.Tick((2 * 16 * 3 * 4) - 1);
            Assert.That(interrupts, Is.Zero);
            Assert.That(ctc.ReadChannel(3), Is.EqualTo((byte)1));
            ctc.Tick(1);
            Assert.That(interrupts, Is.EqualTo(1));
            Assert.That(ctc.ReadChannel(3), Is.EqualTo((byte)4));
        }

        /// <summary>
        /// Many clocks in one call do the same as one by one, whatever the program writes between them.
        /// </summary>
        /// <param name="seed">
        /// The seed of the random writes.
        /// </param>
        [Test]
        public void ManyClocksAtOnce_AreTheSameAsOneByOne([Range(1, 20)] int seed)
        {
            Random random = new Random(seed);
            Z80CTC one = New(), many = New();
            string oneSaw = string.Empty, manySaw = string.Empty;
            Listen(one, text => oneSaw += text);
            Listen(many, text => manySaw += text);
            for (int step = 0; step < 3000; step++)
            {
                int channel = random.Next(4), value = random.Next(256);
                switch (random.Next(8))
                {
                    case 0:
                    case 1:
                    case 2:
                        one.WriteChannel((byte)channel, (byte)value);
                        many.WriteChannel((byte)channel, (byte)value);
                        break;
                    case 3:
                        one.AcknowledgeInterrupt();
                        many.AcknowledgeInterrupt();
                        break;
                    case 4:
                        one.ReturnFromInterrupt();
                        many.ReturnFromInterrupt();
                        break;
                    case 5 when channel == 1:
                        one.PulseTrigger(1);
                        many.PulseTrigger(1);
                        break;
                    default:
                        int clocks = random.Next(3) == 0 ? random.Next(9000) : random.Next(60);
                        many.Tick(clocks);
                        for (int i = 0; i < clocks; i++) one.Tick(1);
                        break;
                }

                for (byte i = 0; i < 4; i++)
                {
                    if (one.ReadChannel(i) != many.ReadChannel(i)) Assert.Fail($"step {step}, channel {i}: {one.ReadChannel(i)} and {many.ReadChannel(i)}");
                }

                if (oneSaw != manySaw) Assert.Fail($"step {step}: '{oneSaw}' and '{manySaw}'");
                oneSaw = manySaw = string.Empty;
            }
        }

        private static void Listen(Z80CTC ctc, NoteTaker note)
        {
            ctc.ConnectClock(0, 2);
            ctc.ConnectZeroCount(0, 2);
            ctc.ConnectZeroCount(2, 3);
            ctc.OnInterruptRaised += vector => note("V" + vector.ToString("X2"));
            ctc.OnInterruptLineChanged += active => note(active ? "+" : "-");
        }
    }
}
