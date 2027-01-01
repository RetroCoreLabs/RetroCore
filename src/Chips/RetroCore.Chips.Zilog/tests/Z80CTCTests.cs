//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Zilog.Tests
{
    /// <summary>
    /// Functional tests for <see cref="Z80CTC"/> — port mapping, control / time-constant
    /// write sequence, channel tick-down, and vectored interrupt dispatch.
    /// </summary>
    [TestFixture]
    public class Z80CTCTests
    {
        [Test]
        public void Construct_StartsInKnownState()
        {
            Z80CTC ctc = new Z80CTC(startPort: 0x20, name: "CTC0");
            Assert.That(ctc.StartPort, Is.EqualTo(0x20u));
            Assert.That(ctc.EndPort, Is.EqualTo(0x23u));
            Assert.That(ctc.Name, Is.EqualTo("CTC0"));
            Assert.That(ctc.VectorBase, Is.EqualTo((byte)0x10));
        }

        [Test]
        public void IsMappedPort_CoversFourConsecutivePorts()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            Assert.That(ctc.IsMappedPort(0x20), Is.True);
            Assert.That(ctc.IsMappedPort(0x21), Is.True);
            Assert.That(ctc.IsMappedPort(0x22), Is.True);
            Assert.That(ctc.IsMappedPort(0x23), Is.True);
            Assert.That(ctc.IsMappedPort(0x24), Is.False);
            Assert.That(ctc.IsMappedPort(0x1F), Is.False);
        }

        [Test]
        public void Reset_ClearsAllChannels()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            // Program channel 0: timer, /16 prescaler, interrupt enabled, TC follows.
            ctc.WriteChannel(0, 0xA5);
            ctc.WriteChannel(0, 0x80);      // time constant 128
            ctc.Reset();
            // After reset, counter reads zero.
            Assert.That(ctc.ReadChannel(0), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void ControlWriteInterruptDisabled_NoFireEvenWhenRollingOver()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            bool fired = false;
            ctc.OnInterruptRaised += _ => fired = true;
            // Interrupt bit clear (bit7=0), bit0=1 control word. No TC follow → channel
            // enables immediately with TC=0 and rolls over every tick, but interrupts
            // are masked so no event should surface.
            ctc.WriteChannel(0, 0x01);
            ctc.Tick(1000);
            Assert.That(fired, Is.False, "Interrupt bit clear → no event even when rolling over.");
        }

        [Test]
        public void TimerChannel_RollsOverAndRaisesInterrupt()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            byte? raisedVector = null;
            ctc.OnInterruptRaised += vec => raisedVector = vec;

            // Channel 0: bit7=Interrupt on, bit6=0 (timer mode), bit5=0 (/16 prescale),
            // bit2=1 (TC follows), bit1=0 (running), bit0=1 (control word).
            ctc.WriteChannel(0, 0x85);
            ctc.WriteChannel(0, 2);      // TC = 2 → cntOut = 2 * 16 = 32

            ctc.Tick(32);
            Assert.That(raisedVector, Is.EqualTo((byte)0x10), "Channel 0 vector == VectorBase.");
        }

        [Test]
        public void TimerChannel_VectorMatchesChannelIndex()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            byte? raisedVector = null;
            ctc.OnInterruptRaised += vec => raisedVector = vec;

            // Channel 1 → vector should be VectorBase + 2.
            ctc.WriteChannel(1, 0x85);
            ctc.WriteChannel(1, 1);
            ctc.Tick(16);
            Assert.That(raisedVector, Is.EqualTo((byte)0x12));
        }

        [Test]
        public void InterruptDisabled_NoFire()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            int count = 0;
            ctc.OnInterruptRaised += _ => count++;

            // bit7=0 → interrupt disabled.
            ctc.WriteChannel(0, 0x05);
            ctc.WriteChannel(0, 1);
            ctc.Tick(64);
            Assert.That(count, Is.EqualTo(0));
        }

        /// <summary>
        /// A read gives "the number of counts-to-zero" of the down-counter (UM008101-0601 p. 6). A timer's
        /// down-counter goes down once in 16 clocks here.
        /// </summary>
        [Test]
        public void ReadChannel_GivesTheDownCounter()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.WriteChannel(0, 0x05);
            ctc.WriteChannel(0, 4);
            Assert.That(ctc.ReadChannel(0), Is.EqualTo((byte)4));
            ctc.Tick(16);
            Assert.That(ctc.ReadChannel(0), Is.EqualTo((byte)3));
        }

        [Test]
        public void WriteReadViaIO_DispatchesToChannelNumber()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            byte? raisedVector = null;
            ctc.OnInterruptRaised += vec => raisedVector = vec;

            // Use IIODevice port routing to program channel 3 (VectorBase + 6).
            // 0x85 = interrupt enabled, timer mode, /16 prescale, TC follows, running.
            ctc.WritePort(0x23, 0x85);
            ctc.WritePort(0x23, 1);      // TC = 1, prescaler 16 → 16 clocks
            ctc.Tick(16);
            Assert.That(raisedVector, Is.EqualTo((byte)0x16));
        }

        // Timer, prescaler 16, interrupt on, time constant follows.
        private const byte TimerWithInterrupt = 0x85;

        private static Z80CTC WithTimers(params byte[] constants)
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            for (byte channel = 0; channel < constants.Length; channel++)
            {
                if (constants[channel] == 0) continue;
                ctc.WriteChannel(channel, TimerWithInterrupt);
                ctc.WriteChannel(channel, constants[channel]);
            }

            return ctc;
        }

        /// <summary>
        /// Two channels that reach zero together: channel 0 first, and channel 3 waits until the program has ended
        /// the first with RETI (Zilog UM008101-0601 p. 7 and 30).
        /// </summary>
        [Test]
        public void TwoRequests_ComeOneAfterTheOther_ChannelZeroFirst()
        {
            Z80CTC ctc = WithTimers(4, 0, 0, 4);
            ctc.Tick(64);

            Assert.That(ctc.InterruptLine, Is.True, "both ask");
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0x10), "channel 0");
            Assert.That(ctc.InterruptLine, Is.False, "channel 3 must wait for channel 0");
            ctc.ReturnFromInterrupt();
            Assert.That(ctc.InterruptLine, Is.True, "RETI lets channel 3 ask");
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0x16), "channel 3");
            ctc.ReturnFromInterrupt();
            Assert.That(ctc.InterruptLine, Is.False);
        }

        /// <summary>
        /// The nested example of UM008101-0601 Figure 14: channel 1 interrupts the service of channel 2; the first
        /// RETI ends channel 1, the second channel 2.
        /// </summary>
        [Test]
        public void AHigherChannel_InterruptsALowerOne_AndEachRetiEndsTheHighest()
        {
            Z80CTC ctc = WithTimers(0, 3, 2);
            ctc.Tick(32);
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0x14), "channel 2");
            ctc.Tick(16);
            Assert.That(ctc.InterruptLine, Is.True, "channel 1 may interrupt channel 2");
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0x12), "channel 1");
            ctc.Tick(16);
            Assert.That(ctc.InterruptLine, Is.False, "channel 2 asks again, below channel 1");
            ctc.ReturnFromInterrupt();
            Assert.That(ctc.InterruptLine, Is.False, "channel 2 is still in service");
            ctc.ReturnFromInterrupt();
            Assert.That(ctc.InterruptLine, Is.True, "now channel 2 may ask again");
        }

        /// <summary>
        /// A reset drops the request; so does a control word that turns the channel's interrupts off, and turning
        /// them on again does not bring it back (UM008101-0601 p. 15 and 20).
        /// </summary>
        /// <param name="reset">
        /// True for the reset, false for the control words.
        /// </param>
        [TestCase(true)]
        [TestCase(false)]
        public void ARequest_IsDropped(bool reset)
        {
            Z80CTC ctc = WithTimers(4);
            ctc.Tick(64);
            Assert.That(ctc.InterruptLine, Is.True, "precondition");

            if (reset)
            {
                ctc.Reset();
            }
            else
            {
                ctc.WriteChannel(0, 0x01);
                Assert.That(ctc.InterruptLine, Is.False, "interrupts off");
                ctc.WriteChannel(0, 0x81);
            }

            Assert.That(ctc.InterruptLine, Is.False);
        }

        /// <summary>
        /// A byte with bit 0 clear, written to channel 0, is the vector for all channels: its five high bits
        /// (UM008101-0601 p. 8 and 22). It leaves the channel as it was.
        /// </summary>
        [Test]
        public void AVectorWrittenToChannelZero_IsUsedByAllChannels()
        {
            Z80CTC ctc = WithTimers(4, 0, 0, 4);
            ctc.WriteChannel(0, 0xE6);
            ctc.Tick(64);

            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0xE0));
            ctc.ReturnFromInterrupt();
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0xE6));
        }

        /// <summary>
        /// A channel does not run before it has a time constant (UM008101-0601 p. 21), so it does not ask either.
        /// </summary>
        [Test]
        public void AChannelWithoutATimeConstant_AsksForNothing()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.WriteChannel(0, 0x81);
            ctc.Tick(1000);

            Assert.That(ctc.InterruptLine, Is.False);
        }

        // Ticks until the channel's request comes, at most limit (else -1); the request is then taken and ended.
        private static int TicksToRequest(Z80CTC ctc, int limit)
        {
            for (int ticks = 1; ticks <= limit; ticks++)
            {
                ctc.Tick(1);
                if (!ctc.InterruptLine) continue;
                ctc.AcknowledgeInterrupt();
                ctc.ReturnFromInterrupt();
                return ticks;
            }

            return -1;
        }

        /// <summary>
        /// A channel that runs goes on with its count when an other channel is programmed: each channel has its own
        /// down-counter (UM008101-0601 Figure 2), and a write goes to the one channel the two select pins name (p. 4).
        /// </summary>
        [Test]
        public void AWriteToOneChannel_LeavesTheCountOfTheOthers()
        {
            Z80CTC ctc = WithTimers(4);
            ctc.Tick(40);
            ctc.WriteChannel(3, 0x05);
            ctc.WriteChannel(3, 200);

            Assert.That(TicksToRequest(ctc, 100), Is.EqualTo(24), "64 ticks in all, 40 of them gone");
        }

        /// <summary>
        /// A new time constant for a running channel: "the down-counter continues decrementing to zero before the
        /// new time constant is loaded" (UM008101-0601 p. 21 and 22).
        /// </summary>
        [Test]
        public void ANewTimeConstant_IsLoadedAfterTheCountThatRuns()
        {
            Z80CTC ctc = WithTimers(4);
            ctc.Tick(40);
            ctc.WriteChannel(0, TimerWithInterrupt);
            ctc.WriteChannel(0, 2);

            Assert.That(TicksToRequest(ctc, 100), Is.EqualTo(24), "the count that ran");
            Assert.That(TicksToRequest(ctc, 100), Is.EqualTo(32), "the new constant");
        }

        /// <summary>
        /// A control word without a time constant and without the reset bit leaves the count alone ("Channel
        /// continues current operation", UM008101-0601 p. 21).
        /// </summary>
        [Test]
        public void AControlWordAlone_LeavesTheCount()
        {
            Z80CTC ctc = WithTimers(4);
            ctc.Tick(40);
            ctc.WriteChannel(0, 0x81);

            Assert.That(TicksToRequest(ctc, 100), Is.EqualTo(24));
        }

        /// <summary>
        /// The reset bit ends the count; the channel starts again when a time constant is loaded and not before
        /// (UM008101-0601 p. 21).
        /// </summary>
        [Test]
        public void ASoftwareReset_StopsTheChannel_UntilATimeConstantIsLoaded()
        {
            Z80CTC ctc = WithTimers(4);
            ctc.Tick(40);
            ctc.WriteChannel(0, 0x83);
            ctc.WriteChannel(0, 0x81);
            Assert.That(TicksToRequest(ctc, 200), Is.EqualTo(-1), "stopped");

            ctc.WriteChannel(0, 0x87);
            Assert.That(TicksToRequest(ctc, 200), Is.EqualTo(-1), "waits for the time constant");
            ctc.WriteChannel(0, 4);
            Assert.That(TicksToRequest(ctc, 200), Is.EqualTo(64), "a full count");
        }

        /// <summary>
        /// Channel 2 counts the zero counts of channel 0 when the two are wired so. So a new time constant of
        /// channel 0 changes how fast channel 2 counts, not where it stands.
        /// </summary>
        [Test]
        public void ACounterChannel_CountsTheZeroCountsOfItsSource()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.ConnectZeroCount(0, 2);
            ctc.WriteChannel(2, 0xC5);  // counter, interrupt, time constant follows
            ctc.WriteChannel(2, 3);
            ctc.WriteChannel(0, 0x05);  // timer / 16
            ctc.WriteChannel(0, 2);     // a zero count each 32 ticks
            Assert.That(ctc.ReadChannel(2), Is.EqualTo((byte)3));
            ctc.Tick(40);
            Assert.That(ctc.ReadChannel(2), Is.EqualTo((byte)2), "one zero count seen");

            ctc.WriteChannel(0, 0x05);
            ctc.WriteChannel(0, 4);     // each 64 ticks, after the count that runs
            Assert.That(TicksToRequest(ctc, 500), Is.EqualTo(24 + 64));
            Assert.That(ctc.ReadChannel(2), Is.EqualTo((byte)3), "loaded again");
        }

        // Counter, interrupt on, time constant follows; the active edge is the falling one.
        private const byte CounterWithInterrupt = 0xC5;

        /// <summary>
        /// The prescaler is 16 or 256 by bit 5, and a time constant of 0 stands for 256 (UM008101-0601 p. 17, 21 and 22).
        /// </summary>
        /// <param name="control">
        /// Control word.
        /// </param>
        /// <param name="constant">
        /// Time constant.
        /// </param>
        /// <param name="clocks">
        /// Clocks between two zero counts.
        /// </param>
        [TestCase(0x85, 1, 16)]
        [TestCase(0x85, 0, 4096)]
        [TestCase(0xA5, 1, 256)]
        [TestCase(0xA5, 3, 768)]
        [TestCase(0xA5, 0, 65536)]
        public void ATimer_TakesConstantTimesPrescaler(int control, int constant, int clocks)
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.WriteChannel(1, (byte)control);
            ctc.WriteChannel(1, (byte)constant);

            Assert.That(ctc.ReadChannel(1), Is.EqualTo((byte)constant));
            Assert.That(TicksToRequest(ctc, clocks + 1), Is.EqualTo(clocks), "first");
            Assert.That(TicksToRequest(ctc, clocks + 1), Is.EqualTo(clocks), "loaded again without a gap");
            Assert.That(ctc.GetChannelCountOut(1), Is.EqualTo(clocks));
        }

        /// <summary>
        /// A counter takes pulses from its input and nothing from the system clock (UM008101-0601 p. 16 and 20).
        /// </summary>
        /// <param name="edge">
        /// Bit 4: a pulse has one edge of each kind, so it counts once with both.
        /// </param>
        [TestCase(0x00)]
        [TestCase(0x10)]
        public void ACounter_CountsPulsesOnly(int edge)
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.WriteChannel(3, (byte)(CounterWithInterrupt | edge));
            ctc.WriteChannel(3, 2);

            ctc.Tick(10_000);
            ctc.PulseTrigger(3);
            Assert.That(ctc.ReadChannel(3), Is.EqualTo((byte)1));
            Assert.That(ctc.InterruptLine, Is.False);
            ctc.PulseTrigger(3);
            Assert.That(ctc.ReadChannel(3), Is.EqualTo((byte)2), "loaded again");
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0x16));
        }

        /// <summary>
        /// A steady clock on the input: a pulse on every second system clock, the fastest the manual allows
        /// (UM008101-0601 p. 26). It runs on whether the chip is read or not.
        /// </summary>
        [Test]
        public void ACounterOnASteadyClock_CountsItsPulses()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.ConnectClock(0, 2);
            ctc.WriteChannel(0, CounterWithInterrupt);
            ctc.WriteChannel(0, 13);

            ctc.Tick(5);
            Assert.That(ctc.ReadChannel(0), Is.EqualTo((byte)11), "two pulses in five clocks");
            Assert.That(TicksToRequest(ctc, 100), Is.EqualTo(21));
            Assert.That(TicksToRequest(ctc, 100), Is.EqualTo(26));
            Assert.That(ctc.GetChannelCountOut(0), Is.EqualTo(26));
        }

        /// <summary>
        /// The steady clock runs whether the channel is programmed or not: a channel programmed between two pulses takes the
        /// next one (UM008101-0601 p. 16), as a count or as the trigger of a timer (p. 18).
        /// </summary>
        /// <param name="control">
        /// Control word.
        /// </param>
        /// <param name="clocks">
        /// Clocks to the first request, 2 clocks before the next pulse.
        /// </param>
        [TestCase(0xC5, 2 + 9, TestName = "ASteadyClock_ProgrammedBetweenPulses_Counter")]
        [TestCase(0x8D, 2 + 1 + (4 * 16), TestName = "ASteadyClock_ProgrammedBetweenPulses_TriggeredTimer")]
        public void ASteadyClock_ProgrammedBetweenPulses(int control, int clocks)
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.ConnectClock(1, 3);
            ctc.Tick(4);
            ctc.WriteChannel(1, (byte)control);
            ctc.WriteChannel(1, 4);

            Assert.That(TicksToRequest(ctc, 200), Is.EqualTo(clocks));
        }

        /// <summary>
        /// Bit 3: the timer waits for an edge on its input. Its prescaler starts two clocks after the edge, where a timer
        /// without a trigger starts on the next (UM008101-0601 p. 18 and 21). Once it runs, more edges change nothing
        /// (Product Specification 1980, Trigger Mode).
        /// </summary>
        [Test]
        public void ATimerWithATrigger_WaitsForIt()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.WriteChannel(0, 0x8D);
            ctc.WriteChannel(0, 2);
            Assert.That(TicksToRequest(ctc, 200), Is.EqualTo(-1), "no trigger yet");

            ctc.PulseTrigger(0);
            ctc.Tick(10);
            ctc.PulseTrigger(0);
            Assert.That(TicksToRequest(ctc, 200), Is.EqualTo(23), "32 clocks and one more after the first trigger");
            Assert.That(TicksToRequest(ctc, 200), Is.EqualTo(32), "goes on by itself");
        }

        /// <summary>
        /// A pulse on the input before the time constant came does not count (UM008101-0601 p. 18: the trigger edge
        /// "following the loading of the time constant").
        /// </summary>
        [Test]
        public void APulseBeforeTheTimeConstant_DoesNothing()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.WriteChannel(0, 0x8D);
            ctc.PulseTrigger(0);
            ctc.WriteChannel(0, 1);
            Assert.That(TicksToRequest(ctc, 100), Is.EqualTo(-1));
        }

        /// <summary>
        /// A control word that changes the edge "is equivalent to issuing an active edge": the counter counts, and the timer
        /// that waits for its trigger starts (Product Specification 1980, Trigger Slope).
        /// </summary>
        [Test]
        public void ChangingTheEdge_CountsAsAnEdge()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.WriteChannel(0, CounterWithInterrupt);
            ctc.WriteChannel(0, 5);
            ctc.WriteChannel(0, 0xD1);
            Assert.That(ctc.ReadChannel(0), Is.EqualTo((byte)4), "counter");
            ctc.WriteChannel(0, 0xD1);
            Assert.That(ctc.ReadChannel(0), Is.EqualTo((byte)4), "the same edge again");

            ctc.WriteChannel(1, 0x8D);
            ctc.WriteChannel(1, 1);
            ctc.WriteChannel(1, 0x99);
            Assert.That(TicksToRequest(ctc, 100), Is.EqualTo(17), "timer");
        }

        /// <summary>
        /// Two wires in a row, as in the Tiki-100: channel 0 to 2 and channel 2 to 3.
        /// </summary>
        [Test]
        public void AChainOfChannels_MultipliesTheConstants()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.ConnectZeroCount(0, 2);
            ctc.ConnectZeroCount(2, 3);
            ctc.WriteChannel(3, CounterWithInterrupt);
            ctc.WriteChannel(3, 3);
            ctc.WriteChannel(2, 0x45);
            ctc.WriteChannel(2, 5);
            ctc.WriteChannel(0, 0x05);
            ctc.WriteChannel(0, 2);

            Assert.That(ctc.GetChannelCountOut(3), Is.EqualTo(3 * 5 * 32));
            Assert.That(TicksToRequest(ctc, 1000), Is.EqualTo(3 * 5 * 32));
        }

        /// <summary>
        /// Channel 3 has no ZC/TO pin (UM008101-0601 p. 15), and a ring of wires would never come to rest.
        /// </summary>
        [Test]
        public void WiresThatCannotBe_AreRefused()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.ConnectZeroCount(0, 2);
            Assert.That(() => ctc.ConnectZeroCount(3, 0), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => ctc.ConnectZeroCount(1, 1), Throws.ArgumentException);
            Assert.That(() => ctc.ConnectZeroCount(2, 0), Throws.ArgumentException);
            Assert.That(() => ctc.ConnectClock(0, 1), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }

        /// <summary>
        /// One call for many clocks gives the same requests on the same clocks as a call for each clock.
        /// </summary>
        [Test]
        public void ManyClocksInOneCall_GiveTheSameAsSingleClocks()
        {
            int[] slices = { 1, 7, 3, 40, 128, 11, 513, 2, 64 };
            Z80CTC single = Busy();
            Z80CTC batch = Busy();
            string singleVectors = "";
            string batchVectors = "";
            single.OnInterruptRaised += vector => singleVectors += $"{vector:X2} ";
            batch.OnInterruptRaised += vector => batchVectors += $"{vector:X2} ";

            for (int i = 0; i < 400; i++)
            {
                int clocks = slices[i % slices.Length];
                batch.Tick(clocks);
                for (int n = 0; n < clocks; n++) single.Tick(1);
                for (byte channel = 0; channel < Z80CTC.MaxChannels; channel++)
                {
                    Assert.That(batch.ReadChannel(channel), Is.EqualTo(single.ReadChannel(channel)), $"slice {i} channel {channel}");
                }

                Assert.That(batch.InterruptLine, Is.EqualTo(single.InterruptLine));
                if (i % 5 != 0 || !single.InterruptLine) continue;
                Assert.That(batch.AcknowledgeInterrupt(), Is.EqualTo(single.AcknowledgeInterrupt()));
                single.ReturnFromInterrupt();
                batch.ReturnFromInterrupt();
            }

            Assert.That(batchVectors, Is.EqualTo(singleVectors));
            Assert.That(singleVectors, Does.Contain("10 ").And.Contain("12 ").And.Contain("14 ").And.Contain("16 "));
        }

        // All kinds of channel at once: a counter on a clock, a timer, a counter and a triggered timer on channel outputs.
        private static Z80CTC Busy()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.ConnectClock(0, 3);
            ctc.ConnectZeroCount(0, 2);
            ctc.ConnectZeroCount(1, 3);
            ctc.WriteChannel(0, CounterWithInterrupt);
            ctc.WriteChannel(0, 7);
            ctc.WriteChannel(1, TimerWithInterrupt);
            ctc.WriteChannel(1, 5);
            ctc.WriteChannel(2, CounterWithInterrupt);
            ctc.WriteChannel(2, 9);
            ctc.WriteChannel(3, 0x8D);
            ctc.WriteChannel(3, 4);
            return ctc;
        }

        /// <summary>
        /// The INT line is told once for each change, and an acknowledge nobody asked for gives no vector.
        /// </summary>
        [Test]
        public void TheInterruptLine_IsToldOnEachChange()
        {
            Z80CTC ctc = WithTimers(1);
            string changes = "";
            ctc.OnInterruptLineChanged += active => changes += active ? "1" : "0";

            ctc.Tick(16);
            ctc.Tick(16);
            ctc.AcknowledgeInterrupt();
            ctc.ReturnFromInterrupt();
            Assert.That(changes, Is.EqualTo("10"));
            Assert.That(ctc.AcknowledgeInterrupt(), Is.EqualTo((byte)0xFF));
        }

        /// <summary>
        /// A hardware reset stops the channels until they are programmed again, ends an interrupt in service, and leaves the
        /// wires of the board (UM008101-0601 p. 15).
        /// </summary>
        [Test]
        public void AReset_StopsAllChannels()
        {
            Z80CTC ctc = WithTimers(1, 1, 1, 1);
            ctc.ConnectClock(0, 2);
            ctc.Tick(16);
            ctc.AcknowledgeInterrupt();
            ctc.Reset();
            ctc.WriteChannel(1, 0x81);
            Assert.That(TicksToRequest(ctc, 1000), Is.EqualTo(-1), "no time constant");

            ctc.WriteChannel(3, TimerWithInterrupt);
            ctc.WriteChannel(3, 1);
            Assert.That(TicksToRequest(ctc, 1000), Is.EqualTo(16), "nothing in service holds channel 3 back");
            ctc.WriteChannel(0, CounterWithInterrupt);
            ctc.WriteChannel(0, 1);
            Assert.That(ctc.GetChannelCountOut(0), Is.EqualTo(2));
        }

        /// <summary>
        /// With the device log on, each write and each interrupt is written down.
        /// </summary>
        [Test]
        public void LogOn_WritesTheWritesAndTheInterrupts()
        {
            string[] expected =
            {
                "CTC0: Vector E0",
                "CTC0: Channel 1 control word 85",
                "CTC0: Channel 1 time constant 01",
                "CTC0: Channel 1 asks for an interrupt",
                "CTC0: Interrupt acknowledge, channel 1 vector E2",
            };
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            Assert.That(RetroCore.Testing.LogTextCheck.LinesWithLogOn(() =>
            {
                ctc.WriteChannel(0, 0xE0);
                ctc.WriteChannel(1, TimerWithInterrupt);
                ctc.WriteChannel(1, 1);
                ctc.Tick(16);
                ctc.AcknowledgeInterrupt();
            }), Is.EqualTo(expected));
        }

        [Test]
        public void CustomVectorBase_AppliedToDispatchedVector()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0", vectorBase: 0x40);
            byte? raisedVector = null;
            ctc.OnInterruptRaised += vec => raisedVector = vec;

            ctc.WriteChannel(0, 0x85);
            ctc.WriteChannel(0, 1);
            ctc.Tick(16);
            Assert.That(raisedVector, Is.EqualTo((byte)0x40));
        }
    }
}
