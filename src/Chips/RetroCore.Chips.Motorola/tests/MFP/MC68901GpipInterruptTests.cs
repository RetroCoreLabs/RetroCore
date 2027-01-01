//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Motorola.MFP.MC68901;

namespace RetroCore.Chips.Motorola.Tests.MFP
{
    /// <summary>
    /// The eight general purpose pins of the MC68901 as interrupt inputs: which edge sets which
    /// pending bit, what the active edge, direction, enable, mask, pending and in-service registers
    /// do to it, and in which order the pins are served.
    /// </summary>
    /// <remarks>
    /// Source: Motorola MC68HC901 User's Manual, sections 4.1 to 4.4 (interrupt structure) and 5.1
    /// (general purpose port). The section is named at each test.
    /// </remarks>
    [TestFixture]
    public class MC68901GpipInterruptTests
    {
        private const uint BaseAddress = 0xFFFA00;
        private const uint Gpdr = BaseAddress + 0x01;
        private const uint Aer = BaseAddress + 0x03;
        private const uint Ddr = BaseAddress + 0x05;
        private const uint Iera = BaseAddress + 0x07;
        private const uint Ierb = BaseAddress + 0x09;
        private const uint Ipra = BaseAddress + 0x0B;
        private const uint Iprb = BaseAddress + 0x0D;
        private const uint Isra = BaseAddress + 0x0F;
        private const uint Isrb = BaseAddress + 0x11;
        private const uint Imra = BaseAddress + 0x13;
        private const uint Imrb = BaseAddress + 0x15;
        private const uint Vr = BaseAddress + 0x17;

        /// <summary>
        /// The interrupt channel of each pin, 0 to 7 (manual table in section 4.1.1).
        /// </summary>
        private static readonly int[] ChannelOfPin = { 0, 1, 2, 3, 6, 7, 14, 15 };

        /// <summary>
        /// The pins from the highest channel to the lowest.
        /// </summary>
        private static readonly int[] PinsByPriority = { 7, 6, 5, 4, 3, 2, 1, 0 };

        private MC68901MFP _mfp = null!;
        private bool _irq;

        [SetUp]
        public void SetUp()
        {
            _mfp = new MC68901MFP(BaseAddress, 0x40, "TestMFP");
            _irq = false;
            _mfp.OnIRQ += (bool active) => _irq = active;
        }

        private static int ChannelsOfPins(int pins)
        {
            int channels = 0;
            for (int pin = 0; pin < 8; pin++)
            {
                if ((pins & (1 << pin)) != 0)
                {
                    channels |= 1 << ChannelOfPin[pin];
                }
            }

            return channels;
        }

        /// <summary>
        /// Writes a register pair: A holds channels 15 to 8, B channels 7 to 0.
        /// </summary>
        private void WritePair(uint registerA, uint registerB, int channels)
        {
            _mfp.WriteByte(registerA, (byte)(channels >> 8));
            _mfp.WriteByte(registerB, (byte)channels);
        }

        private int ReadPair(uint registerA, uint registerB)
        {
            return (_mfp.ReadByte(registerA) << 8) | _mfp.ReadByte(registerB);
        }

        private int Pending()
        {
            return ReadPair(Ipra, Iprb);
        }

        private void ClearPending()
        {
            WritePair(Ipra, Iprb, 0);
        }

        private void SetPins(int pins)
        {
            for (int pin = 0; pin < 8; pin++)
            {
                _mfp.SetPortLineInput(pin, (pins & (1 << pin)) != 0);
            }
        }

        /// <summary>
        /// Enables and unmasks the channels of the given pins; everything else is off.
        /// </summary>
        private void Allow(int pins)
        {
            WritePair(Iera, Ierb, ChannelsOfPins(pins));
            WritePair(Imra, Imrb, ChannelsOfPins(pins));
        }

        // ---- Edges -------------------------------------------------------------------------

        /// <summary>
        /// Section 5.1.2: a zero in the active edge register makes the pin interrupt on its one-to-zero
        /// transition, a one on its zero-to-one transition. The other edge and a level that stays do
        /// nothing, and the edge bits of the other pins do not matter.
        /// </summary>
        [Test]
        public void Pin_InterruptsOnItsActiveEdgeOnly([Range(0, 7)] int pin, [Values] bool isRising, [Values] bool areOthersRising)
        {
            int own = 1 << pin;
            _mfp.WriteByte(Aer, (byte)((isRising ? own : 0) | (areOthersRising ? 0xFF & ~own : 0)));
            _mfp.SetPortLineInput(pin, !isRising);
            Allow(0xFF);
            ClearPending();
            Assert.That(_irq, Is.False, "before the edge");

            _mfp.SetPortLineInput(pin, isRising);
            Assert.That(Pending(), Is.EqualTo(1 << ChannelOfPin[pin]), "pending after the active edge");
            Assert.That(_irq, Is.True, "interrupt request after the active edge");

            ClearPending();
            Assert.That(_irq, Is.False, "request gone with the pending bit");
            _mfp.SetPortLineInput(pin, isRising);
            Assert.That(Pending(), Is.EqualTo(0), "the level stays");

            _mfp.SetPortLineInput(pin, !isRising);
            Assert.That(Pending(), Is.EqualTo(0), "the other edge");
            Assert.That(_irq, Is.False, "no request from the other edge");

            _mfp.SetPortLineInput(pin, isRising);
            Assert.That(Pending(), Is.EqualTo(1 << ChannelOfPin[pin]), "the active edge again");
        }

        /// <summary>
        /// All 256 values of the active edge register with all eight pins going up and down: the
        /// pending bits are the pins with a one on the way up and those with a zero on the way down.
        /// </summary>
        [Test]
        public void AllPins_AllActiveEdgeValues()
        {
            Allow(0xFF);
            for (int edges = 0; edges < 256; edges++)
            {
                SetPins(0x00);
                _mfp.WriteByte(Aer, (byte)edges);
                ClearPending();

                SetPins(0xFF);
                Assert.That(Pending(), Is.EqualTo(ChannelsOfPins(edges)), "all pins up, active edges $" + edges.ToString("X2"));

                ClearPending();
                SetPins(0x00);
                Assert.That(Pending(), Is.EqualTo(ChannelsOfPins(~edges & 0xFF)), "all pins down, active edges $" + edges.ToString("X2"));
            }
        }

        /// <summary>
        /// A write of the active edge register can itself cause an interrupt. Section 5.1.2, note:
        /// the transition detector takes the exclusive-or of the edge bit and the input buffer, so a
        /// change of the edge bit looks like a change of the pin. The interrupt comes when the edge
        /// bit becomes equal to the pin (that is what an active edge ends in), not when it becomes
        /// different.
        /// </summary>
        [Test]
        public void ActiveEdgeWrite_InterruptsWhenTheEdgeBitBecomesEqualToThePin()
        {
            Allow(0xFF);
            for (int pinsStep = 0; pinsStep < 16; pinsStep++)
            {
                int pins = (pinsStep * 0x57) & 0xFF;
                SetPins(pins);
                for (int before = 0; before < 256; before += 5)
                {
                    for (int after = 0; after < 256; after += 3)
                    {
                        _mfp.WriteByte(Aer, (byte)before);
                        ClearPending();

                        _mfp.WriteByte(Aer, (byte)after);

                        int changed = before ^ after;
                        int equalNow = ~(pins ^ after) & 0xFF;
                        if (Pending() != ChannelsOfPins(changed & equalNow))
                        {
                            Assert.Fail("pins $" + pins.ToString("X2") + ", edges $" + before.ToString("X2") + " to $" + after.ToString("X2")
                                + ": pending must be $" + ChannelsOfPins(changed & equalNow).ToString("X4") + ", is $" + Pending().ToString("X4"));
                        }
                    }
                }
            }

            Assert.That(_mfp.ReadByte(Aer), Is.EqualTo((byte)255), "the last value reads back");
        }

        /// <summary>
        /// One pin at a time: a write of its edge bit raises the request line, and a write of the same
        /// value again does nothing.
        /// </summary>
        [Test]
        public void ActiveEdgeWrite_RaisesTheRequest([Range(0, 7)] int pin, [Values] bool isPinHigh)
        {
            int own = 1 << pin;
            _mfp.SetPortLineInput(pin, isPinHigh);
            _mfp.WriteByte(Aer, (byte)(isPinHigh ? 0 : own));
            Allow(own);
            ClearPending();

            _mfp.WriteByte(Aer, (byte)(isPinHigh ? own : 0));
            Assert.That(Pending(), Is.EqualTo(1 << ChannelOfPin[pin]), "pending");
            Assert.That(_irq, Is.True, "request");

            ClearPending();
            _mfp.WriteByte(Aer, (byte)(isPinHigh ? own : 0));
            Assert.That(Pending(), Is.EqualTo(0), "the same value again");
        }

        // ---- Data and direction register ---------------------------------------------------

        /// <summary>
        /// Section 5.1.1: a read of the data register gives the data register's bits for outputs and
        /// the pins for inputs; pins given as inputs are not driven. All 256 directions.
        /// </summary>
        [Test]
        public void DataRegister_MixesOutputsAndPins()
        {
            int driven = 0;
            _mfp.OnPortOutput += (byte value) => driven = value;
            for (int direction = 0; direction < 256; direction++)
            {
                byte written = (byte)(direction * 73);
                byte pins = (byte)((direction * 151) + 11);
                _mfp.WriteByte(Ddr, (byte)direction);
                _mfp.WriteByte(Gpdr, written);
                SetPins(pins);

                Assert.That(_mfp.ReadByte(Ddr), Is.EqualTo((byte)direction), "direction register");
                Assert.That(_mfp.ReadByte(Gpdr), Is.EqualTo((byte)((written & direction) | (pins & ~direction))),
                    "data register, direction $" + direction.ToString("X2"));
                Assert.That(_mfp.PeekByte(Gpdr), Is.EqualTo(_mfp.ReadByte(Gpdr)), "a debugger's look");
                Assert.That(driven, Is.EqualTo(written & direction), "pins driven high");
            }
        }

        /// <summary>
        /// A write of the data register to pins that are outputs causes no interrupt, and nor does a
        /// write of the active edge register for such a pin.
        /// </summary>
        /// <remarks>
        /// This is what RetroCore does. The manual speaks of "the input buffer" at the detector and
        /// does not say whether an output pin's own level gets there; no document was found.
        /// </remarks>
        [Test]
        public void OutputPins_CauseNoInterruptByWrites([Values(0x00, 0xFF, 0x5A)] int edges)
        {
            _mfp.WriteByte(Ddr, 0xFF);
            _mfp.WriteByte(Aer, (byte)edges);
            Allow(0xFF);
            ClearPending();

            _mfp.WriteByte(Gpdr, 0xFF);
            _mfp.WriteByte(Gpdr, 0x00);
            _mfp.WriteByte(Aer, (byte)~edges);
            _mfp.WriteByte(Aer, (byte)edges);

            Assert.That(Pending(), Is.EqualTo(0));
            Assert.That(_irq, Is.False);
        }

        // ---- Enable, pending, mask ---------------------------------------------------------

        /// <summary>
        /// Section 4.3.1: a channel that is not enabled ignores its interrupt. It is not remembered
        /// either: enabling the channel afterwards shows nothing. The other seven are not disturbed.
        /// </summary>
        [Test]
        public void NotEnabled_TheEdgeIsLost([Range(0, 7)] int pin)
        {
            int own = 1 << pin;
            WritePair(Iera, Ierb, ChannelsOfPins(0xFF & ~own));
            WritePair(Imra, Imrb, 0xFFFF);
            _mfp.WriteByte(Aer, 0xFF);
            ClearPending();

            SetPins(0xFF);
            Assert.That(Pending(), Is.EqualTo(ChannelsOfPins(0xFF & ~own)), "all but the channel that is off");

            WritePair(Iera, Ierb, ChannelsOfPins(0xFF));
            Assert.That(Pending(), Is.EqualTo(ChannelsOfPins(0xFF & ~own)), "enabling it brings nothing back");
        }

        /// <summary>
        /// Section 4.3.1: a zero in the enable register clears the pending bit of that channel; the
        /// request goes away when nothing else is pending. The in-service bit stays.
        /// </summary>
        [Test]
        public void DisableAChannel_ClearsItsPendingBit([Range(0, 7)] int pin)
        {
            int own = 1 << pin;
            int other = 1 << ((pin + 3) % 8);
            _mfp.WriteByte(Aer, 0xFF);
            Allow(0xFF);
            ClearPending();
            SetPins(own | other);

            WritePair(Iera, Ierb, ChannelsOfPins(0xFF & ~own));
            Assert.That(Pending(), Is.EqualTo(ChannelsOfPins(other)), "its own pending bit only");
            Assert.That(_irq, Is.True, "the other one still asks");

            WritePair(Iera, Ierb, ChannelsOfPins(0xFF & ~own & ~other));
            Assert.That(Pending(), Is.EqualTo(0), "both off");
            Assert.That(_irq, Is.False, "nothing asks");
        }

        /// <summary>
        /// Section 4.3.1: disabling a channel does not change its in-service bit.
        /// </summary>
        [Test]
        public void DisableAChannel_LeavesItsInServiceBit([Range(0, 7)] int pin)
        {
            int own = 1 << pin;
            _mfp.WriteByte(Vr, 0x48);
            _mfp.WriteByte(Aer, 0xFF);
            Allow(own);
            _mfp.SetPortLineInput(pin, true);
            _mfp.HandleInterruptAcknowledge();
            Assert.That(ReadPair(Isra, Isrb), Is.EqualTo(ChannelsOfPins(own)), "in service");

            WritePair(Iera, Ierb, 0);
            Assert.That(ReadPair(Isra, Isrb), Is.EqualTo(ChannelsOfPins(own)), "still in service");
        }

        /// <summary>
        /// Section 4.3.3: a zero in the mask register keeps the request away but the pending bit is
        /// still set; a one lets a pending interrupt through at once.
        /// </summary>
        [Test]
        public void Mask_HoldsTheRequestButNotThePendingBit([Range(0, 7)] int pin)
        {
            int own = 1 << pin;
            WritePair(Iera, Ierb, ChannelsOfPins(0xFF));
            WritePair(Imra, Imrb, 0xFFFF & ~ChannelsOfPins(own));
            _mfp.WriteByte(Aer, 0xFF);
            ClearPending();

            _mfp.SetPortLineInput(pin, true);
            Assert.That(Pending(), Is.EqualTo(ChannelsOfPins(own)), "pending while masked");
            Assert.That(_irq, Is.False, "no request while masked");

            WritePair(Imra, Imrb, ChannelsOfPins(own));
            Assert.That(_irq, Is.True, "request when the mask is lifted");

            WritePair(Imra, Imrb, 0);
            Assert.That(_irq, Is.False, "gone when it is masked again");
            Assert.That(Pending(), Is.EqualTo(ChannelsOfPins(own)), "and still pending");
        }

        /// <summary>
        /// Section 4.3.2: writing a zero clears a pending bit, writing a one changes nothing; no
        /// pending bit can be set by a write. All 256 values for the pins that are pending.
        /// </summary>
        [Test]
        public void PendingRegister_CanOnlyBeCleared()
        {
            _mfp.WriteByte(Aer, 0xFF);
            Allow(0xFF);
            WritePair(Ipra, Iprb, 0xFFFF);
            Assert.That(Pending(), Is.EqualTo(0), "ones set nothing");

            for (int kept = 0; kept < 256; kept++)
            {
                SetPins(0x00);
                SetPins(0xFF);
                Assert.That(Pending(), Is.EqualTo(ChannelsOfPins(0xFF)), "all pending");

                WritePair(Ipra, Iprb, ChannelsOfPins(kept));
                Assert.That(Pending(), Is.EqualTo(ChannelsOfPins(kept)), "zeros clear, ones keep");
                Assert.That(_irq, Is.EqualTo(kept != 0), "request with $" + kept.ToString("X2") + " left");
            }
        }

        // ---- Order, vectors and in-service -------------------------------------------------

        /// <summary>
        /// Sections 4.1.1 and 4.1.2: with all pins pending the acknowledge cycles give them from the
        /// highest channel to the lowest, with the vector made of the high half of the vector register
        /// and the channel number. The request stays until the last one is taken. Automatic end of
        /// interrupt (section 4.4.2) leaves no in-service bit.
        /// </summary>
        [Test]
        public void Acknowledge_ServesThePinsByPriority([Values(0x00, 0x40, 0xF0)] int vectorBase)
        {
            _mfp.WriteByte(Vr, (byte)vectorBase);
            _mfp.WriteByte(Aer, 0xFF);
            Allow(0xFF);
            ClearPending();
            SetPins(0xFF);

            int left = ChannelsOfPins(0xFF);
            for (int i = 0; i < PinsByPriority.Length; i++)
            {
                int channel = ChannelOfPin[PinsByPriority[i]];
                Assert.That(_irq, Is.True, "request before acknowledge " + i);
                Assert.That(_mfp.PeekInterruptVector(), Is.EqualTo((byte)(vectorBase | channel)), "a debugger's look at the vector");
                Assert.That(Pending(), Is.EqualTo(left), "the look takes nothing");

                byte vector = _mfp.HandleInterruptAcknowledge();

                left &= ~(1 << channel);
                Assert.That(vector, Is.EqualTo((byte)(vectorBase | channel)), "vector " + i);
                Assert.That(Pending(), Is.EqualTo(left), "pending after acknowledge " + i);
                Assert.That(ReadPair(Isra, Isrb), Is.EqualTo(0), "in service after acknowledge " + i);
            }

            Assert.That(_irq, Is.False, "no request after the last");
        }

        /// <summary>
        /// Section 4.4.3, software end of interrupt: the acknowledge sets the in-service bit. A lower
        /// channel is then recorded as pending but asks for nothing; a higher one asks and is served.
        /// Every pair of pins.
        /// </summary>
        [Test]
        public void InService_BlocksLowerPinsOnly([Range(0, 7)] int servedPin, [Range(0, 7)] int secondPin)
        {
            if (servedPin == secondPin)
            {
                secondPin = -1; // the pin itself, without a second one
            }

            _mfp.WriteByte(Vr, 0x68);
            _mfp.WriteByte(Aer, 0xFF);
            Allow(0xFF);
            ClearPending();
            _mfp.SetPortLineInput(servedPin, true);
            Assert.That(_mfp.HandleInterruptAcknowledge(), Is.EqualTo((byte)(0x60 | ChannelOfPin[servedPin])), "vector");
            Assert.That(ReadPair(Isra, Isrb), Is.EqualTo(1 << ChannelOfPin[servedPin]), "in service");
            Assert.That(Pending(), Is.EqualTo(0), "not pending any more");
            Assert.That(_irq, Is.False, "no request");

            if (secondPin < 0)
            {
                return;
            }

            bool isHigher = secondPin > servedPin;
            _mfp.SetPortLineInput(secondPin, true);
            Assert.That(Pending(), Is.EqualTo(1 << ChannelOfPin[secondPin]), "the second one is recorded");
            Assert.That(_irq, Is.EqualTo(isHigher), "the second one asks");
            if (isHigher)
            {
                Assert.That(_mfp.HandleInterruptAcknowledge(), Is.EqualTo((byte)(0x60 | ChannelOfPin[secondPin])), "and is served");
                Assert.That(ReadPair(Isra, Isrb), Is.EqualTo((1 << ChannelOfPin[servedPin]) | (1 << ChannelOfPin[secondPin])), "both in service");
            }
        }

        /// <summary>
        /// Section 4.4.3: a write clears the in-service bits with a zero and keeps those with a one; no
        /// bit can be set. Clearing the software end of interrupt bit of the vector register clears
        /// them all (section 4.4.2: "forced low").
        /// </summary>
        [Test]
        public void InServiceRegister_CanOnlyBeCleared([Range(0, 7)] int pin, [Values] bool isByVectorRegister)
        {
            _mfp.WriteByte(Vr, 0x48);
            _mfp.WriteByte(Aer, 0xFF);
            Allow(0xFF);
            _mfp.SetPortLineInput(pin, true);
            _mfp.HandleInterruptAcknowledge();
            int channel = 1 << ChannelOfPin[pin];

            WritePair(Isra, Isrb, 0xFFFF);
            Assert.That(ReadPair(Isra, Isrb), Is.EqualTo(channel), "ones change nothing");

            if (isByVectorRegister)
            {
                _mfp.WriteByte(Vr, 0x40);
            }
            else
            {
                WritePair(Isra, Isrb, 0xFFFF & ~channel);
            }

            Assert.That(ReadPair(Isra, Isrb), Is.EqualTo(0), "cleared");
        }

        /// <summary>
        /// Reset: all pins are inputs, nothing is enabled, pending, masked in or in service (the
        /// register tables of sections 4.3 and 5.1 give 0 for every bit).
        /// </summary>
        [Test]
        public void Reset_ClearsEveryRegisterOfThePort()
        {
            _mfp.WriteByte(Vr, 0x48);
            _mfp.WriteByte(Ddr, 0x0F);
            _mfp.WriteByte(Aer, 0xFF);
            Allow(0xFF);
            SetPins(0xFF);
            _mfp.HandleInterruptAcknowledge();

            _mfp.Reset();

            uint[] registers = { Aer, Ddr, Iera, Ierb, Ipra, Iprb, Isra, Isrb, Imra, Imrb };
            for (int i = 0; i < registers.Length; i++)
            {
                Assert.That(_mfp.ReadByte(registers[i]), Is.EqualTo((byte)0), "register " + registers[i].ToString("X6"));
            }
        }

        /// <summary>
        /// A debugger's look at every register of the interrupt part changes nothing: pending,
        /// in-service and the request stay as they were.
        /// </summary>
        [Test]
        public void Peek_ChangesNothing()
        {
            _mfp.WriteByte(Vr, 0x48);
            _mfp.WriteByte(Aer, 0xFF);
            Allow(0xFF);
            SetPins(0xFF);
            _mfp.HandleInterruptAcknowledge();
            _mfp.HandleInterruptAcknowledge();
            SetPins(0x3F);
            int pending = Pending();
            int inService = ReadPair(Isra, Isrb);

            for (uint address = BaseAddress; address < BaseAddress + 0x40; address++)
            {
                _mfp.PeekByte(address);
            }

            Assert.That(Pending(), Is.EqualTo(pending));
            Assert.That(ReadPair(Isra, Isrb), Is.EqualTo(inService));
        }
    }
}
