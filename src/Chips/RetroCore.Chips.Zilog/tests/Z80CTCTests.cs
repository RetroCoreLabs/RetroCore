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
            ctc.WritePort(0x23, 1);      // TC = 1, Use4MHz path → cntOut = 1 * 16 * 1 = 16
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
        /// Channel 2 counts the zero counts of channel 0 when the machine connects them, as the Tiki-100 does. So a
        /// new time constant of channel 0 changes how fast channel 2 counts, not where it stands.
        /// </summary>
        [Test]
        public void ACounterChannel_CountsTheZeroCountsOfItsSource()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            ctc.ConnectOutput(from: 0, to: 2);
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
