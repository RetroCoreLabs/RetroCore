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
        private const int Constant = 3;

        private static Z80CTC New() => new Z80CTC(0x18, "CTC");

        private static void Program(Z80CTC ctc, int channel, int control, int constant)
        {
            ctc.WriteChannel((byte)channel, (byte)control);
            if ((control & 0x04) != 0) ctc.WriteChannel((byte)channel, (byte)constant);
        }

        // Clocks until the next zero count of a channel, or -1.
        private static int ClocksToZero(Z80CTC ctc, int channel, int limit)
        {
            int pulses = 0;
            void Count(int which) => pulses += which == channel ? 1 : 0;
            ctc.OnZeroCount += Count;
            int clocks = 0;
            while (pulses == 0 && clocks < limit)
            {
                ctc.Tick(1);
                clocks++;
            }

            ctc.OnZeroCount -= Count;
            return pulses == 0 ? -1 : clocks;
        }

        /// <summary>
        /// Every control word on every channel, with a time constant when the word asks for one (the manual, Table 5
        /// and the text to its bits).
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        [Test]
        public void EveryControlWord([Range(0, 3)] int channel)
        {
            for (int control = 1; control < 256; control += 2)
            {
                Z80CTC ctc = New();
                int interrupts = 0;
                ctc.OnInterruptRaised += vector =>
                {
                    interrupts++;
                    Assert.That(vector, Is.EqualTo((byte)(0x10 + (channel * 2))));
                };
                Program(ctc, channel, control, Constant);
                string text = $"control {control:X2}";
                int prescaler = (control & 0x20) != 0 ? 256 : 16;
                int turn = Constant * prescaler;
                bool rising = (control & 0x10) != 0;
                bool counter = (control & 0x40) != 0;

                // The channel "will not operate without" a time constant.
                if ((control & 0x04) == 0)
                {
                    ctc.Tick(2000);
                    for (int i = 0; i < 8; i++) ctc.SetTrigger(channel, (i & 1) == 0);
                    ctc.Tick(2000);
                    Assert.That(interrupts, Is.Zero, text);
                    Assert.That(ctc.GetChannelCountOut((byte)channel), Is.Zero, text);
                    continue;
                }

                Assert.That(ctc.ReadChannel((byte)channel), Is.EqualTo((byte)Constant), text);
                if (counter)
                {
                    // Bit 4 chooses the edge; the clock and the prescaler do not count.
                    int count = Constant, zeros = 0;
                    for (int i = 0; i < 14; i++)
                    {
                        bool up = (i & 1) == 0;
                        ctc.SetTrigger(channel, up);
                        ctc.SetTrigger(channel, up);
                        ctc.Tick(300);
                        if (up == rising && --count == 0)
                        {
                            count = Constant;
                            zeros++;
                        }

                        Assert.That(ctc.ReadChannel((byte)channel), Is.EqualTo((byte)count), $"{text}, edge {i}");
                    }

                    Assert.That(zeros, Is.EqualTo(2));
                    Assert.That(interrupts, Is.EqualTo((control & 0x80) != 0 ? zeros : 0), text);
                    continue;
                }

                int start = 0;
                if ((control & 0x08) != 0)
                {
                    // Bit 3: the timer waits for the edge of bit 4 and starts "on the second succeeding rising edge" of
                    // the clock.
                    ctc.Tick(1000);
                    ctc.SetTrigger(channel, true);
                    if (!rising)
                    {
                        ctc.Tick(1000);
                        Assert.That(ctc.ReadChannel((byte)channel), Is.EqualTo((byte)Constant), text + ": the other edge");
                        ctc.SetTrigger(channel, false);
                    }

                    start = 1;
                    Assert.That(ctc.ReadChannel((byte)channel), Is.EqualTo((byte)Constant), text + ": triggered, not started yet");
                }

                for (int i = 0; i < 2; i++)
                {
                    ctc.Tick(start + prescaler - 1);
                    Assert.That(ctc.ReadChannel((byte)channel), Is.EqualTo((byte)Constant), text);
                    ctc.Tick(1);
                    Assert.That(ctc.ReadChannel((byte)channel), Is.EqualTo((byte)(Constant - 1)), text);
                    ctc.Tick(turn - prescaler - 1);
                    Assert.That(ctc.ReadChannel((byte)channel), Is.EqualTo((byte)1), text);
                    Assert.That(interrupts, Is.EqualTo((control & 0x80) != 0 ? i : 0), text);
                    ctc.Tick(1);
                    Assert.That(ctc.ReadChannel((byte)channel), Is.EqualTo((byte)Constant), text + ": loaded again");
                    Assert.That(interrupts, Is.EqualTo((control & 0x80) != 0 ? i + 1 : 0), text);
                    start = 0;

                    // An edge does nothing to a timer that runs.
                    ctc.SetTrigger(channel, false);
                    ctc.SetTrigger(channel, true);
                }

                Assert.That(ctc.GetChannelCountOut((byte)channel), Is.EqualTo(turn), text);
            }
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
                int pulses = 0;
                ctc.OnZeroCount += _ => pulses++;
                Program(ctc, 1, prescaler == 256 ? 0x25 : 0x05, constant);
                int turn = (constant == 0 ? 256 : constant) * prescaler;
                Assert.That(ctc.GetChannelCountOut(1), Is.EqualTo(turn));
                ctc.Tick(turn - 1);
                Assert.That(pulses, Is.Zero, $"constant {constant}");
                ctc.Tick(1);
                Assert.That(pulses, Is.EqualTo(1), $"constant {constant}");
                ctc.Tick(turn * 5);
                Assert.That(pulses, Is.EqualTo(6), $"constant {constant}: all pulses of one long call");
            }
        }

        /// <summary>
        /// Channel 3 has no ZC/TO pin (the manual, The Down-Counter).
        /// </summary>
        [Test]
        public void Channel3_HasNoOutput()
        {
            Z80CTC ctc = New();
            Program(ctc, 3, 0x05, 1);
            Assert.That(ClocksToZero(ctc, 3, 100), Is.EqualTo(-1));
            Assert.That(() => ctc.ConnectOutput(from: 3, to: 0), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }

        /// <summary>
        /// Another slope in the control word "during operation is equivalent to issuing an active edge": a counter
        /// counts and a waiting timer starts. A timer that runs goes on, and so does a stopped channel (the
        /// specification, Trigger Slope).
        /// </summary>
        [Test]
        public void ChangingTheSlope_IsAnEdge()
        {
            Z80CTC ctc = New();
            Program(ctc, 0, 0x45, 9);
            ctc.WriteChannel(0, 0x51);
            Assert.That(ctc.ReadChannel(0), Is.EqualTo((byte)8));
            ctc.WriteChannel(0, 0x51);
            Assert.That(ctc.ReadChannel(0), Is.EqualTo((byte)8), "the same slope again");

            Program(ctc, 1, 0x0D, 1);
            Assert.That(ClocksToZero(ctc, 1, 100), Is.EqualTo(-1), "waits");
            ctc.WriteChannel(1, 0x19);
            Assert.That(ClocksToZero(ctc, 1, 100), Is.EqualTo(17));
            ctc.Tick(5);
            ctc.WriteChannel(1, 0x09);
            Assert.That(ClocksToZero(ctc, 1, 100), Is.EqualTo(11), "it runs already");

            ctc.WriteChannel(0, 0x43);
            Assert.That(ctc.ReadChannel(0), Is.EqualTo((byte)8), "the reset bit stops the channel");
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
            ctc.SetTrigger(channel, true);
            ctc.SetTrigger(channel, false);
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
                Assert.That(ctc.PeekIndirectRegister(channel, (int)Z80CtcRegister.ControlWord), Is.EqualTo((byte)0x02));
            }

            Program(ctc, 2, 0x85, 2);
            ctc.Tick(32);
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0x14), "nothing is left in service, and no constant awaited");
        }

        /// <summary>
        /// A clock on the input counts like its edges set one by one, for both slopes and as the trigger of a timer.
        /// </summary>
        /// <param name="control">
        /// The control word.
        /// </param>
        /// <param name="period">
        /// The clocks from one rising edge to the next.
        /// </param>
        [Test]
        public void AClockOnTheInput_IsItsEdges([Values(0x45, 0x55, 0x0D, 0x1D, 0x2D)] int control, [Values(2, 3, 7, 40)] int period)
        {
            Z80CTC wired = New(), byHand = New();
            wired.ConnectClock(0, period);
            Assert.That(() => wired.SetTrigger(0, true), Throws.InvalidOperationException);
            byHand.SetTrigger(0, true);
            for (int clock = 1; clock < 3000; clock++)
            {
                if (clock == 11)
                {
                    Program(wired, 0, control, 5);
                    Program(byHand, 0, control, 5);
                }

                wired.Tick(1);
                byHand.Tick(1);
                if (clock % period == period / 2) byHand.SetTrigger(0, false);
                if (clock % period == 0) byHand.SetTrigger(0, true);
                if (wired.ReadChannel(0) != byHand.ReadChannel(0)) Assert.Fail($"clock {clock}: {wired.ReadChannel(0)}, by hand {byHand.ReadChannel(0)}");
            }
        }

        /// <summary>
        /// "For counts greater than 256, more than one counter can be cascaded" (the specification): three channels in
        /// a row, by the connection in the chip object and by the machine's own wire on the outputs.
        /// </summary>
        [Test]
        public void ChannelsInARow([Values] bool byTheMachine, [Values(0x45, 0x55)] int control)
        {
            Z80CTC ctc = New();
            if (byTheMachine)
            {
                ctc.OnZeroCount += channel => { if (channel == 0) Pulse(ctc, 2); };
                ctc.OnZeroCount += channel => { if (channel == 2) Pulse(ctc, 3); };
            }
            else
            {
                ctc.ConnectOutput(0, 2);
                ctc.ConnectOutput(2, 3);
                Assert.That(() => ctc.ConnectOutput(2, 0), Throws.ArgumentException, "a ring");
            }

            int interrupts = 0;
            ctc.OnInterruptRaised += _ => interrupts++;
            Program(ctc, 3, control | 0x80, 4);
            Program(ctc, 2, control, 3);
            Program(ctc, 0, 0x05, 2);
            if (!byTheMachine) Assert.That(ctc.GetChannelCountOut(3), Is.EqualTo(2 * 16 * 3 * 4));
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
                        one.SetTrigger(1, value > 127);
                        many.SetTrigger(1, value > 127);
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

        private static void Listen(Z80CTC ctc, Action<string> note)
        {
            ctc.ConnectClock(0, 2);
            ctc.ConnectOutput(0, 2);
            ctc.ConnectOutput(2, 3);
            ctc.OnZeroCount += channel => note("Z" + channel);
            ctc.OnInterruptRaised += vector => note("V" + vector.ToString("X2"));
            ctc.OnInterruptLineChanged += active => note(active ? "+" : "-");
        }
    }
}
