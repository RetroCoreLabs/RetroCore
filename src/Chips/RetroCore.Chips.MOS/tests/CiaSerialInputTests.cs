//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The serial port as an input. E is the clock with a rising edge on CNT. Sources: MOS 6526 data sheet, section
    /// Serial port (bit 7 first, SP taken at the rising edge, flag and byte after the eighth); the transistor-level
    /// study of the 8521, sections 11a, 11b and 12, and the logic design made from it (the clocks); the cia-sdr-icr
    /// program of the C64 test programs (change of direction).
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaSerialInputTests
    {
        /// <summary>
        /// All 256 bytes one after the other without a pause: each comes to register C with its flag, and register C keeps
        /// the byte before it until then, never the bits on their way.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        [Test]
        public void EveryByte_ComesIn([Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part)
        {
            CiaTestChip cia = new CiaTestChip(part);
            int before = 0;
            for (int value = 0; value < 256; value++)
            {
                int sent = value ^ 0xA5;
                for (int bit = 0; bit < 8; bit++)
                {
                    Assert.That(cia.Read(SerialData), Is.EqualTo(before), $"byte {value}, {bit} bits in");
                    Assert.That(cia.Peek(Interrupt), Is.Zero);
                    _ = cia.ReceiveBits(sent << bit, 1);
                    cia.Run(8);
                }
                Assert.That(cia.Read(SerialData), Is.EqualTo(sent));
                Assert.That(cia.Read(Interrupt), Is.EqualTo(FromSerial));
                cia.Run(2);
                before = sent;
            }
        }

        /// <summary>
        /// Flag and byte come four clocks after the eighth edge (logic design made from the study).
        /// </summary>
        [Test]
        public void FlagAndByte_ComeFourClocksAfterTheEighthEdge()
        {
            CiaTestChip cia = new CiaTestChip();
            long edge = cia.ReceiveBits(0xC6, 8);
            while (cia.Now < edge + 8)
            {
                cia.Run(1);
                bool come = cia.Now >= edge + 4;
                Assert.That(cia.Peek(Interrupt), Is.EqualTo(come ? FromSerial : 0), $"flag, E+{cia.Now - edge}");
                Assert.That(cia.Peek(SerialData), Is.EqualTo(come ? 0xC6 : 0), $"byte, E+{cia.Now - edge}");
            }
        }

        /// <summary>
        /// SP is taken in the middle of E+2 (study, section 12). A level that comes right after the edge, in E, is still
        /// taken; one that comes three clocks after it is not.
        /// </summary>
        /// <param name="bit">
        /// The bit, 7 comes first.
        /// </param>
        /// <param name="late">
        /// Clocks from the edge to the change of SP.
        /// </param>
        /// <param name="level">
        /// Level after the change; before it SP is the opposite.
        /// </param>
        [Test]
        public void Sp_IsTakenTwoClocksAfterTheEdge([Range(0, 7)] int bit, [Values(0, 1, 3, 4)] int late, [Values] bool level)
        {
            CiaTestChip cia = new CiaTestChip();
            int others = level ? 0x00 : 0xFF;
            _ = cia.ReceiveBits(others, 7 - bit);
            cia.Run(8);
            cia.Chip.SetCntInput(false);
            cia.Chip.SetSpInput(!level);
            cia.Run(8);
            cia.Chip.SetCntInput(true);
            cia.Run(late);
            cia.Chip.SetSpInput(level);
            cia.Run(8);
            _ = cia.ReceiveBits(others, bit);
            cia.Run(8);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FromSerial));
            Assert.That(cia.Read(SerialData), Is.EqualTo(late <= 1 ? others ^ 1 << bit : others));
        }

        /// <summary>
        /// CNT may fall again one clock after its rise: the bit still comes in, SP being held (forum64, thread 109935).
        /// </summary>
        [Test]
        public void ShortCntPulse_StillTakesTheBit()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetCntInput(false);
            cia.Run(8);
            for (int bit = 7; bit >= 0; bit--)
            {
                cia.Chip.SetSpInput((0x93 >> bit & 1) != 0);
                cia.Run(1);
                cia.Chip.SetCntInput(true);
                cia.Run(1);
                cia.Chip.SetCntInput(false);
                cia.Run(4);
            }
            cia.Run(4);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FromSerial));
            Assert.That(cia.Read(SerialData), Is.EqualTo(0x93));
        }

        /// <summary>
        /// Only rising edges of CNT count: not a falling one, not a change of SP, not the same level again.
        /// </summary>
        [Test]
        public void OnlyRisingEdges_TakeABit()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetCntInput(true);
            cia.Run(8);
            for (int i = 0; i < 50; i++)
            {
                cia.Chip.SetSpInput(i % 2 == 0);
                cia.Chip.SetCntInput(true);
                cia.Run(5);
            }
            // CNT is high; seven edges and then a fall make no byte.
            _ = cia.ReceiveBits(0xFF, 7);
            cia.Run(8);
            cia.Chip.SetCntInput(false);
            cia.Run(20);
            Assert.That(cia.Peek(Interrupt), Is.Zero);
            Assert.That(cia.Read(SerialData), Is.Zero);
            cia.Chip.SetCntInput(true);
            cia.Run(8);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FromSerial), "the eighth");
        }

        /// <summary>
        /// Timer A plays no part in receiving.
        /// </summary>
        [Test]
        public void TimerA_DoesNotClockTheInput()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(TimerA, 3);
            cia.Write(ControlA, 0x11);
            _ = cia.ReceiveBits(0x2E, 5);
            cia.Run(500);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FromTimerA));
            _ = cia.ReceiveBits(0x2E << 5, 3);
            cia.Run(8);
            Assert.That(cia.Read(SerialData), Is.EqualTo(0x2E));
        }

        /// <summary>
        /// A byte written to register C while bits come in does not get among them; the byte received replaces it.
        /// </summary>
        [Test]
        public void WriteWhileReceiving_LeavesTheBits()
        {
            CiaTestChip cia = new CiaTestChip();
            _ = cia.ReceiveBits(0xD8, 4);
            cia.Run(8);
            cia.Write(SerialData, 0x77);
            Assert.That(cia.Read(SerialData), Is.EqualTo(0x77));
            _ = cia.ReceiveBits(0xD8 << 4, 4);
            cia.Run(8);
            Assert.That(cia.Read(SerialData), Is.EqualTo(0xD8));
        }

        /// <summary>
        /// The direction changed to output after each number of bits received: 1 to 7 bits give the flag as if the byte were
        /// finished, none and eight do not (study, section 11b; cia-sdr-icr). The bits are gone: after a change back a
        /// whole byte is needed again.
        /// </summary>
        /// <param name="bits">
        /// Bits received before.
        /// </param>
        [Test]
        public void ChangeToOutput_AfterEachBit([Range(0, 8)] int bits)
        {
            CiaTestChip cia = new CiaTestChip();
            _ = cia.ReceiveBits(0xFF, bits);
            cia.Run(100);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(bits == 8 ? FromSerial : 0));
            cia.Write(ControlA, 0x40);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(bits is >= 1 and <= 7 ? FromSerial : 0));

            cia.Run(100);
            cia.Write(ControlA, 0x00);
            cia.Run(100);
            Assert.That(cia.Read(Interrupt), Is.Zero, "back to input, nothing shifted since");
            _ = cia.ReceiveBits(0x00, 7);
            cia.Run(8);
            Assert.That(cia.Peek(Interrupt), Is.Zero, "seven bits");
            cia.Chip.SetCntInput(false);
            cia.Run(8);
            cia.Chip.SetCntInput(true);
            cia.Run(8);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FromSerial), "eight bits");
            Assert.That(cia.Read(SerialData), Is.Zero);
        }

        /// <summary>
        /// A reset forgets the bits received so far (study, section 11b).
        /// </summary>
        [Test]
        public void Reset_ForgetsTheBits()
        {
            CiaTestChip cia = new CiaTestChip();
            _ = cia.ReceiveBits(0xFF, 5);
            cia.Run(8);
            cia.Chip.Reset();
            _ = cia.ReceiveBits(0x00, 7);
            cia.Run(8);
            Assert.That(cia.Peek(Interrupt), Is.Zero);
            cia.Chip.SetCntInput(false);
            cia.Run(8);
            cia.Chip.SetCntInput(true);
            cia.Run(8);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromSerial));
            Assert.That(cia.Read(SerialData), Is.Zero);
        }
    }
}
