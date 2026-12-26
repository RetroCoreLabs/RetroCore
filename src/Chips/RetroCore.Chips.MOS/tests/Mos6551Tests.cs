//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.Acia.MOS6551;
using NUnit.Framework;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Validation of the MOS6551 ACIA boot-faithful stub: the Status register reports the
    /// transmitter permanently ready (TDRE set) and the receiver permanently empty (RDRF clear),
    /// writing the transmit data register never stalls, and the Command / Control registers store
    /// what the guest writes. The register select uses only address bits 0-1 (the Commodore LCD
    /// mirrors the chip across <c>$F980-$F9FF</c>).
    /// </summary>
    [TestFixture]
    public class Mos6551Tests
    {
        private const uint Base = 0xF980;
        private const uint Data = Base + 0;
        private const uint Status = Base + 1;
        private const uint Command = Base + 2;
        private const uint Control = Base + 3;

        // Status bit positions (MOS6551 datasheet).
        private const byte Rdrf = 1 << 3;  // Receive Data Register Full
        private const byte Tdre = 1 << 4;  // Transmit Data Register Empty
        private const byte Irq = 1 << 7;   // Interrupt Request

        [Test]
        public void Status_ReportsTransmitReady_ReceiveEmpty()
        {
            MOS6551 acia = new MOS6551(Base, 0x80);
            byte status = acia.ReadByte(Status);

            Assert.That(status & Tdre, Is.EqualTo(Tdre), "Transmitter must always be ready (TDRE set).");
            Assert.That(status & Rdrf, Is.EqualTo(0), "Receiver must always be empty (RDRF clear).");
        }

        [Test]
        public void WritingData_DoesNotStall_AndKeepsTransmitReady()
        {
            MOS6551 acia = new MOS6551(Base, 0x80);

            // The KERNAL can fire bytes at the transmit register indefinitely; each accepted, TDRE stays set.
            for (int i = 0; i < 256; i++)
                acia.WriteByte(Data, (byte)i);

            Assert.That(acia.ReadByte(Status) & Tdre, Is.EqualTo(Tdre), "TDRE must remain set after transmits.");
            // There is no modem, so reading the data register returns 0 (no received byte).
            Assert.That(acia.ReadByte(Data), Is.EqualTo(0));
        }

        [Test]
        public void ReadingStatus_ClearsIrqFlag()
        {
            MOS6551 acia = new MOS6551(Base, 0x80);

            // PeekByte must not clear; ReadByte must clear the IRQ bit. The stub never sets IRQ on its
            // own, so after a read it is guaranteed clear (and the read must not throw / hang).
            byte peeked = acia.PeekByte(Status);
            byte read = acia.ReadByte(Status);
            Assert.That(read & Irq, Is.EqualTo(0), "IRQ flag must be clear after reading status.");
            Assert.That(peeked & Tdre, Is.EqualTo(Tdre));
        }

        [Test]
        public void CommandAndControl_StoreWhatWasWritten()
        {
            MOS6551 acia = new MOS6551(Base, 0x80);

            acia.WriteByte(Command, 0x1B);
            acia.WriteByte(Control, 0x9E);
            Assert.That(acia.ReadByte(Command), Is.EqualTo(0x1B), "Command register must read back the written value.");
            Assert.That(acia.ReadByte(Control), Is.EqualTo(0x9E), "Control register must read back the written value.");
        }

        [Test]
        public void Mirror_FoldsToTheSameFourRegisters()
        {
            MOS6551 acia = new MOS6551(Base, 0x80);
            acia.WriteByte(Control, 0x42);

            // The mirror at $F980+0x7C uses only address bits 0-1, so +0x7F selects the same Control reg.
            Assert.That(acia.ReadByte(Base + 0x7F), Is.EqualTo(0x42), "The $7C mirror must fold onto the same register.");
        }
    }
}
