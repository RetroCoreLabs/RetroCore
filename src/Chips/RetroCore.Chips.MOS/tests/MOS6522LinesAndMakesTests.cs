//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests.VIA
{
    /// <summary>
    /// The lines the chip gives, what the makes differ in, and which accesses wake a sleeping chip.
    /// </summary>
    [TestFixture]
    public class MOS6522LinesAndMakesTests
    {
        private const uint PortB = 0;
        private const uint PortA = 1;
        private const uint DirectionA = 3;
        private const uint Timer1Low = 4;
        private const uint Timer1High = 5;
        private const uint ShiftByte = 10;
        private const uint AuxiliaryControl = 11;
        private const uint PeripheralControl = 12;
        private const uint Flags = 13;

        /// <summary>
        /// Mode 6 sends with the system clock: eight low pulses on CB1, each one clock wide.
        /// </summary>
        [Test]
        public void SendingWithTheSystemClock_GivesEightPulsesOnCb1()
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            Assert.That(CountCb1Falls(via, 0x18, 0x5A), Is.EqualTo(8));
        }

        /// <summary>
        /// Mode 2 takes a byte in with nine pulses on the first chips; Synertek's own has eight
        /// (application note AN5, 5.1).
        /// </summary>
        [TestCase(Mos6522Model.Nmos, 9)]
        [TestCase(Mos6522Model.Synertek, 8)]
        [TestCase(Mos6522Model.Cmos, 8)]
        public void TakingAByteWithTheSystemClock_PulsesOnCb1(Mos6522Model model, int pulses)
        {
            Assert.That(CountCb1Falls(NewChip(model), 0x08, 0x00), Is.EqualTo(pulses));
        }

        /// <summary>
        /// Mode 0: the NMOS chip shifts on (Rockwell, SR Mode 0), the W65C22 does not (WDC, 2.12.1).
        /// </summary>
        [TestCase(Mos6522Model.Nmos, 0x01)]
        [TestCase(Mos6522Model.Synertek, 0x01)]
        [TestCase(Mos6522Model.Cmos, 0x00)]
        public void ModeZero_AnEdgeOnCb1(Mos6522Model model, int expected)
        {
            MOS6522VIA via = NewChip(model);
            via.WriteByte(ShiftByte, 0x00);
            via.SetCb2Input(true);
            via.SetCb1(false);
            via.Tick();
            via.SetCb1(true);
            via.Tick();
            Assert.That(via.PeekByte(ShiftByte), Is.EqualTo(expected));
        }

        /// <summary>
        /// The board is told when pins of port A become outputs or inputs.
        /// </summary>
        [Test]
        public void PortADirection_IsTold()
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            via.WriteByte(PortA, 0x5A);
            int output = -1;
            int direction = -1;
            via.OnPortADirection += (data, mask) =>
            {
                output = data;
                direction = mask;
            };
            via.WriteByte(DirectionA, 0x0F);
            Assert.That(output, Is.EqualTo(0x5A));
            Assert.That(direction, Is.EqualTo(0x0F));
        }

        /// <summary>
        /// Registers 0-3 and 13-15 and the pins have nothing to do with the clock: they leave the chip
        /// asleep, and what they do is there at once.
        /// </summary>
        [Test]
        public void PortsAndFlags_DoNotWakeTheChip()
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            int wakes = 0;
            via.AttachWake(() => wakes++, 1_000_000.0);
            via.WriteByte(PortB, 1);
            via.ReadByte(PortB);
            via.ReadByte(PortA);
            via.SetPortAInput(0x7F);
            via.SetPortBInput(0x7F);
            via.SetCa1(false);
            via.ReadByte(Flags);
            Assert.That(wakes, Is.Zero);
            Assert.That(via.ReadByte(Flags) & 0x02, Is.EqualTo(0x02));
        }

        /// <summary>
        /// Reading a counter wakes the chip, so that it is up to date.
        /// </summary>
        [TestCase(4u)]
        [TestCase(5u)]
        [TestCase(8u)]
        [TestCase(9u)]
        public void Counters_WakeTheChip(uint register)
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            int wakes = 0;
            via.AttachWake(() => wakes++, 1_000_000.0);
            via.PeekByte(register);
            Assert.That(wakes, Is.EqualTo(1));
        }

        /// <summary>
        /// A pulse on CA2 ends in the next clock, so the access that starts it wakes the chip.
        /// </summary>
        [Test]
        public void PulseOnCa2_WakesTheChip()
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            via.WriteByte(PeripheralControl, 0x0A);
            int wakes = 0;
            via.AttachWake(() => wakes++, 1_000_000.0);
            via.ReadByte(PortA);
            Assert.That(wakes, Is.EqualTo(1));
            Assert.That(via.ClocksUntilWork(), Is.Zero);
            Assert.That(via.Ca2OutputLevel, Is.False);
            via.Tick();
            Assert.That(via.Ca2OutputLevel, Is.True);
        }

        /// <summary>
        /// With PB6 as the thing counted, a change of the pin wakes the chip.
        /// </summary>
        [Test]
        public void CountedPin_WakesTheChip()
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            via.WriteByte(AuxiliaryControl, 0x20);
            via.Tick();
            via.Tick();
            Assert.That(via.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
            int wakes = 0;
            via.AttachWake(() => wakes++, 1_000_000.0);
            via.SetPortBInput(0xBF);
            Assert.That(wakes, Is.EqualTo(1));
            Assert.That(via.ClocksUntilWork(), Is.Zero);
        }

        /// <summary>
        /// Timer 1 asked for its next work, then given all those clocks in one call: the flag comes in
        /// the last one and not before.
        /// </summary>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(1000)]
        public void Timer1_SleepsUntilTheClockOfItsTimeOut(int latch)
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            via.WriteByte(Timer1Low, (byte)latch);
            via.WriteByte(Timer1High, (byte)(latch >> 8));
            long quiet = via.ClocksUntilWork();
            Assert.That(quiet, Is.EqualTo(latch + 1L));
            via.Clock(new SchedulerTick(0, 0, quiet));
            Assert.That(via.PeekByte(Flags) & 0x40, Is.Zero);
            via.Clock(new SchedulerTick(0, 0, 1));
            Assert.That(via.PeekByte(Flags) & 0x40, Is.EqualTo(0x40));
        }

        /// <summary>
        /// NO DOCUMENT GIVES THIS CLOCK. With an outside clock the flag comes one clock after the
        /// eighth shift. The data sheets only draw it after the eighth edge.
        /// </summary>
        [Test]
        public void Mode3_TheFlagComesOneClockAfterTheEighthShift()
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            via.WriteByte(AuxiliaryControl, 0x0C);
            via.WriteByte(ShiftByte, 0x00);
            for (int i = 0; i < 8; i++)
            {
                via.SetCb1(false);
                via.Tick();
                via.SetCb1(true);
                via.Tick();
            }

            Assert.That(via.PeekByte(Flags) & 0x04, Is.Zero);
            via.Tick();
            Assert.That(via.PeekByte(Flags) & 0x04, Is.EqualTo(0x04));
        }

        /// <summary>
        /// NO DOCUMENT SAYS THIS. Bits put out on CB2 set the CB2 flag when register 12 makes the line
        /// an input with that edge.
        /// </summary>
        [TestCase((byte)0x00)]
        [TestCase((byte)0x40)]
        public void BitsPutOut_SetTheCb2Flag(byte control)
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            via.WriteByte(PeripheralControl, control);
            via.WriteByte(AuxiliaryControl, 0x18);
            via.WriteByte(ShiftByte, 0x55);
            for (int i = 0; i < 20; i++)
            {
                via.Tick();
            }

            Assert.That(via.PeekByte(Flags) & 0x08, Is.EqualTo(0x08));
        }

        /// <summary>
        /// NO DOCUMENT SAYS THIS. Mode 0 throws a transfer away; the next mode waits for a new access.
        /// </summary>
        [Test]
        public void TransferStoppedByModeZero_NeedsANewAccess()
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            via.WriteByte(AuxiliaryControl, 0x18);
            via.WriteByte(ShiftByte, 0x35);
            via.Tick();
            via.Tick();
            via.WriteByte(AuxiliaryControl, 0x00);
            via.Tick();
            via.WriteByte(AuxiliaryControl, 0x18);
            for (int i = 0; i < 40; i++)
            {
                via.Tick();
            }

            Assert.That(via.PeekByte(Flags) & 0x04, Is.Zero);
        }

        /// <summary>
        /// NO DOCUMENT SAYS THIS. A handshake line that is low goes high when register 12 gets another
        /// mode or the chip is reset, and the board is told.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void HandshakeLineLow_GoesHighWithANewModeOrAReset(bool isReset)
        {
            MOS6522VIA via = NewChip(Mos6522Model.Nmos);
            via.WriteByte(PeripheralControl, 0x08);
            via.WriteByte(PortA, 1);
            Assert.That(via.Ca2OutputLevel, Is.False);
            int rises = 0;
            via.OnCa2Output += level => rises += level ? 1 : 0;
            if (isReset)
            {
                via.Reset();
            }
            else
            {
                via.WriteByte(PeripheralControl, 0x00);
            }

            Assert.That(rises, Is.EqualTo(1));
        }

        /// <summary>
        /// NO DOCUMENT SAYS THIS. While a byte is taken in, the board can pull CB2 low although register
        /// 12 makes the line an output that rests high. The Commodore LCD reads its keyboard so.
        /// </summary>
        [TestCase((byte)0xA0, false, 0x00)]
        [TestCase((byte)0xA0, true, 0xFF)]
        [TestCase((byte)0xE0, false, 0x00)]
        [TestCase((byte)0xC0, true, 0x00)]
        public void TakingAByte_TheLowOneWinsOnCb2(byte control, bool board, int expected)
        {
            MOS6522VIA via = NewChip(Mos6522Model.Cmos);
            via.WriteByte(PeripheralControl, control);
            via.SetCb2Input(board);
            via.WriteByte(AuxiliaryControl, 0x08);
            via.WriteByte(ShiftByte, 0x5A);
            for (int i = 0; i < 20; i++)
            {
                via.Tick();
            }

            Assert.That(via.PeekByte(ShiftByte), Is.EqualTo(expected));
        }

        private static MOS6522VIA NewChip(Mos6522Model model)
        {
            MOS6522VIA via = new MOS6522VIA("VIA", model);
            via.Reset();
            via.SetCa1(true);
            via.SetCb1(true);
            via.Tick();
            return via;
        }

        private static int CountCb1Falls(MOS6522VIA via, byte control, byte data)
        {
            int falls = 0;
            via.OnCb1Output += level => falls += level ? 0 : 1;
            via.WriteByte(AuxiliaryControl, control);
            via.WriteByte(ShiftByte, data);
            for (int i = 0; i < 40; i++)
            {
                via.Tick();
            }

            Assert.That(via.PeekByte(Flags) & 0x04, Is.EqualTo(0x04));
            return falls;
        }
    }
}
