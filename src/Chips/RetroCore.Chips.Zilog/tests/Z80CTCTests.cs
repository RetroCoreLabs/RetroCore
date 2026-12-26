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

        [Test]
        public void ReadChannel_ReturnsCurrentCountDividedByDivisor()
        {
            Z80CTC ctc = new Z80CTC(0x20, "CTC0");
            // Program channel 0 with prescaler /16, TC 4 → cntOut = 64.
            ctc.WriteChannel(0, 0x05);   // timer, /16, TC follows, enable
            ctc.WriteChannel(0, 4);
            // When Use4MHz is true CntIn is 0 after RecalculateCascade except for cascade channels.
            // For primary channel 0 the divisor is effectively "1" (Use4MHz path uses TimeConst*Scale*1).
            // ReadChannel divides by CntIn which is 0 for channel 0 → returns 0 guard.
            byte value = ctc.ReadChannel(0);
            Assert.That(value, Is.EqualTo((byte)0));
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
