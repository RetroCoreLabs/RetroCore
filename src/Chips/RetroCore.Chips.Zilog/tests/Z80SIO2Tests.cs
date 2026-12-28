//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Zilog.SIO;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Chips.Zilog.Tests
{
    /// <summary>
    /// Indirect register-file tests for the Z80 SIO/2 — the chip browser reads
    /// logical RR0..RR2 per channel via the side-effect-free peek path.
    /// </summary>
    [TestFixture]
    public class Z80SIO2Tests
    {
        private static Z80SIO2 NewChip() => new Z80SIO2(0x00, "sio-test");

        [Test]
        public void IndirectRegisterMap_IsDeclared_WithTwoChannels()
        {
            ChipIndirectRegisterMapAttribute? map =
                (ChipIndirectRegisterMapAttribute?)System.Attribute.GetCustomAttribute(
                    typeof(Z80SIO2), typeof(ChipIndirectRegisterMapAttribute));

            Assert.That(map, Is.Not.Null, "Z80SIO2 must declare [ChipIndirectRegisterMap]");
            Assert.That(map!.ChannelCount, Is.EqualTo(2), "SIO has two channels");
            Assert.That(map.RegisterEnum, Is.EqualTo(typeof(Z80SioReadRegister)));
            Assert.That(NewChip() is IIndirectRegisterFile, "Z80SIO2 must implement IIndirectRegisterFile");
        }

        /// <summary>
        /// RR2 on channel B with "status affects vector" (WR1 bit 2) and nothing pending reads the
        /// vector with 011 in bits 3-1. It threw "Index was outside the bounds of the array": the
        /// loop ran over the 8 interrupt states but the Z80 SIO priority table has 6 entries.
        /// chip.dump on the TDV terminals hit it.
        /// </summary>
        [Test]
        public void PeekRR2_StatusAffectsVector_NothingPending_ReadsTheVectorWith011()
        {
            Z80SIO2 sio = NewChip();
            sio.Write(3, 0x02);
            sio.Write(3, 0x40);
            sio.Write(3, 0x01);
            sio.Write(3, 0x04);
            Assert.That(((IIndirectRegisterFile)sio).PeekIndirectRegister(1, 2), Is.EqualTo((byte)0x46));
        }

        /// <summary>
        /// A SIO at port 4, where the Tiki-100 has it, answers on its four ports. The port methods took
        /// the start off and the register methods took it off again, so every access missed.
        /// </summary>
        [Test]
        public void Ports_AtAStartOtherThanZero_ReachTheRegisters()
        {
            IIODevice ports = new Z80SIO2(0x04, "sio-test");
            ports.WritePort(7, 0x02);    // channel B control: point at WR2
            ports.WritePort(7, 0x40);    // the vector
            ports.WritePort(7, 0x02);    // point at RR2
            Assert.That(ports.ReadPort(7), Is.EqualTo(0x40));
        }

        /// <summary>
        /// A look at the ports takes no received byte out of the FIFO and leaves the register
        /// pointer in WR0 alone. A read does both.
        /// </summary>
        [Test]
        public void PeekPort_LeavesTheReceivedByteAndTheRegisterPointer()
        {
            Z80SIO2 sio = NewChip();
            sio.Write(3, 0x02);          // channel B: point at WR2
            sio.Write(3, 0x40);          // the vector
            sio.Write(3, 0x02);          // point at RR2
            IIODevice ports = sio;

            Assert.That(ports.PeekPort(3), Is.EqualTo(0x40), "a look shows the register the pointer selects");
            Assert.That(ports.PeekPort(3), Is.EqualTo(0x40), "and the pointer still selects it");
            Assert.That(sio.Read(3), Is.EqualTo(0x40), "the program reads the same register");
            Assert.That(sio.Read(3), Is.Not.EqualTo(0x40), "the program's read put the pointer back to RR0");
        }

        [Test]
        public void PeekIndirectRegister_RR2_IsChannelBOnly()
        {
            IIndirectRegisterFile file = NewChip();

            // Per the Z80 SIO spec, RR2 (interrupt vector) reads as 0 on channel A
            // and returns the vector on channel B. This confirms the peek routes
            // to the correct channel and is stable across repeated reads.
            Assert.That(file.PeekIndirectRegister(0, 2), Is.EqualTo((byte)0),
                "RR2 on channel A always reads 0");
            byte first = file.PeekIndirectRegister(1, 2);
            byte second = file.PeekIndirectRegister(1, 2);
            Assert.That(second, Is.EqualTo(first), "repeated RR2 peek on channel B must be stable (no side effect)");
        }

        [Test]
        public void PeekIndirectRegister_OutOfRange_ReturnsZero()
        {
            IIndirectRegisterFile file = NewChip();
            Assert.That(file.PeekIndirectRegister(2, 0), Is.EqualTo((byte)0), "channel out of range");
            Assert.That(file.PeekIndirectRegister(0, 3), Is.EqualTo((byte)0), "register out of range");
        }

        /// <summary>
        /// Bytes arriving on the line while the CPU reads none: the three-byte receive FIFO fills
        /// and later ones overwrite its last place and set Receive Overrun Error, RR1 bit 5, for that character (Zilog UM0081). Before 2026-12-09
        /// the chip took a byte off the line only when its FIFO was empty, so it never overran.
        /// </summary>
        [Test]
        public void BytesNotRead_FillTheFifo_ThenTheFourthIsAnOverrun()
        {
            Z80SIO2 sio = new Z80SIO2(0, "sio");
            sio.Write(1, 0x04); // point at WR4
            sio.Write(1, 0x44); // x16 clock, 1 stop bit, no parity
            sio.Write(1, 0x03); // WR3
            sio.Write(1, 0xC1); // Rx 8 bits, receiver on
            for (int i = 0; i < 5; i++)
            {
                sio.SetRXByte(CHANNEL.A, (byte)(0x41 + i));
            }
            // Enough receive clocks for all five characters: 10 bit times x 16 clocks each.
            for (int edge = 0; edge < 5 * 10 * 16 + 32; edge++)
            {
                sio.SetRXC(CHANNEL.A, true);
                sio.SetRXC(CHANNEL.A, false);
            }
            Assert.That(sio.PendingReceiveCount(CHANNEL.A), Is.EqualTo(0), "all five left the line");
            // The error goes with the character in the FIFO's last place, which the later bytes
            // overwrote: RR1 shows it once the two before it have been read.
            Assert.That(sio.Read(0), Is.EqualTo(0x41), "first byte");
            Assert.That(sio.Read(0), Is.EqualTo(0x42), "second byte");
            sio.Write(1, 0x01); // point at RR1
            byte rr1 = sio.Read(1);
            Assert.That(rr1 & 0x20, Is.EqualTo(0x20), "receive overrun error in RR1 (read " + rr1.ToString("X2") + ")");
            Assert.That(sio.Read(0), Is.EqualTo(0x45), "the last byte to arrive took the third place");
        }

        /// <summary>
        /// A program that waits for a key reads the status register without a pause, so with the log off
        /// an access must not cost a text for the log.
        /// </summary>
        [Test]
        public void RegisterAccess_LogOff_BuildsNoText()
        {
            Z80SIO2 sio = NewChip();
            Assert.That(LogTextCheck.BytesWithLogOff(() => UseRegisters(sio)), Is.Zero);
        }

        /// <summary>With the log on, every access is still written, in the same words.</summary>
        [Test]
        public void RegisterAccess_LogOn_WritesTheAccess()
        {
            Z80SIO2 sio = NewChip();
            string[] expected =
            {
                "sio-test: Write V:02  => A:0003 Register:Channel_B_Command",
                "Z80SIO Channel B Null command",
                "sio-test: Write V:40  => A:0003 Register:Channel_B_Command",
                "Z80SIO Channel B Reg REG_WR2_INT_VECTOR <- 0x40",
                "Z80SIO Channel B",
                " - Interrupt Vector 0x40",
                "Z80SIO chb Read Status: 0x7C",
                "sio-test: Read V:7C <= A:0003 Register:Channel_B_Command",
            };
            Assert.That(LogTextCheck.LinesWithLogOn(() => UseRegisters(sio)), Is.EqualTo(expected));
        }

        // Sets the vector of channel B and reads one register back.
        private static void UseRegisters(Z80SIO2 sio)
        {
            sio.Write(3, 0x02);
            sio.Write(3, 0x40);
            sio.Read(3);
        }
    }
}
