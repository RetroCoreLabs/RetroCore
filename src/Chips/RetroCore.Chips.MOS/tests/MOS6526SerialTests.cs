//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Validation of the MOS 6526 CIA serial shift register (SDR, register $0C,
    /// direction selected by CRA bit 6), checked against the 6526 datasheet and
    /// the documented reference behaviour:
    ///  - output mode: two Timer A underflows per bit, data shifted MSB-first on
    ///    SP, CNT driven as the output clock, the SP interrupt (ICR bit 3) raised
    ///    after the eighth bit.
    ///  - input mode: bits clocked in on positive CNT edges sampling SP, MSB-first,
    ///    the assembled byte latched into SDR and the SP interrupt raised after the
    ///    eighth bit.
    /// The chip is mapped at base 0x0000 with a 16-byte window so register offsets
    /// equal the absolute address.
    /// </summary>
    [TestFixture]
    public class MOS6526SerialTests
    {
        // Register offsets (low 4 bits of the bus address).
        private const uint TALO = 0x04;
        private const uint TAHI = 0x05;
        private const uint SDR = 0x0C;
        private const uint ICR = 0x0D;
        private const uint CRA = 0x0E;

        // CRA bits.
        private const byte CRA_START = 0x01;   // start Timer A
        private const byte CRA_SPOUT = 0x40;   // serial port = output

        // ICR bits.
        private const byte ICR_SP = 0x08;      // serial port interrupt (bit 3)

        private static MOS6526 NewChip()
        {
            MOS6526 cia = new MOS6526("CIA-Test");
            cia.SetAddressRange(0x0000, 0x000F);
            cia.Reset();
            return cia;
        }

        /// <summary>
        /// Serial OUTPUT: a byte written to SDR with the port in output mode and
        /// Timer A running is shifted out whole. OnSerialOutput must report the
        /// exact byte, and the SP interrupt (ICR bit 3) must be set afterwards.
        /// </summary>
        [Test]
        public void SerialOutput_ShiftsWholeByte_RaisesSpInterrupt()
        {
            MOS6526 cia = NewChip();

            byte? sentByte = null;
            cia.OnSerialOutput += b => sentByte = b;

            // Timer A: small latch so it underflows quickly. Load while stopped,
            // then start in continuous mode with the serial port as output.
            cia.WriteByte(TALO, 0x02);
            cia.WriteByte(TAHI, 0x00);
            cia.WriteByte(CRA, (byte)(CRA_START | CRA_SPOUT));

            // Queue the byte to transmit.
            cia.WriteByte(SDR, 0xA5);

            // Run until the byte has shifted out (8 bits * 2 underflows, each a few
            // φ2 cycles). 2000 ticks is a generous ceiling.
            for (int i = 0; i < 2000 && sentByte == null; i++)
                cia.Tick();

            Assert.That(sentByte, Is.EqualTo((byte)0xA5), "the whole SDR byte should be shifted out");

            // The SP interrupt flag must be set in the ICR after the transfer.
            byte icr = cia.ReadByte(ICR);
            Assert.That(icr & ICR_SP, Is.EqualTo(ICR_SP), "ICR bit 3 (SP) must be set after 8 bits out");
        }

        /// <summary>
        /// Serial OUTPUT bit order: the bits captured on SP at each CNT rising edge
        /// must reconstruct the SDR byte MSB-first.
        /// </summary>
        [Test]
        public void SerialOutput_IsMsbFirst()
        {
            MOS6526 cia = NewChip();

            // Capture SP at every CNT rising edge — that is the sampling instant.
            List<bool> sampledBits = new List<bool>();
            bool lastCnt = true;     // CNT idles high
            bool spLevel = true;
            cia.OnSpOutput += level => spLevel = level;
            cia.OnCntOutput += cnt =>
            {
                if (!lastCnt && cnt)        // rising edge
                    sampledBits.Add(spLevel);
                lastCnt = cnt;
            };

            bool done = false;
            cia.OnSerialOutput += _ => done = true;

            cia.WriteByte(TALO, 0x02);
            cia.WriteByte(TAHI, 0x00);
            cia.WriteByte(CRA, (byte)(CRA_START | CRA_SPOUT));
            cia.WriteByte(SDR, 0xA5);   // 1010 0101

            for (int i = 0; i < 2000 && !done; i++)
                cia.Tick();

            Assert.That(sampledBits.Count, Is.GreaterThanOrEqualTo(8), "should sample at least 8 bits");

            // Reconstruct the first 8 sampled bits MSB-first.
            byte reconstructed = 0;
            for (int i = 0; i < 8; i++)
                reconstructed = (byte)((reconstructed << 1) | (sampledBits[i] ? 1 : 0));

            Assert.That(reconstructed, Is.EqualTo((byte)0xA5), "bits must be shifted MSB-first");
        }

        /// <summary>
        /// Serial INPUT: clocking eight bits in on positive CNT edges (sampling SP,
        /// MSB-first) latches the assembled byte into SDR and raises the SP interrupt.
        /// </summary>
        [Test]
        public void SerialInput_ClocksByteIn_OnPositiveCntEdges()
        {
            MOS6526 cia = NewChip();

            // CRA defaults to 0 → serial port is an input. Shift in 0x96 MSB-first.
            const byte value = 0x96;   // 1001 0110
            for (int bit = 7; bit >= 0; bit--)
            {
                bool level = ((value >> bit) & 1) != 0;
                cia.SetSpInput(level);
                cia.SetCntInput(false);   // ensure low
                cia.Tick();
                cia.SetCntInput(true);    // rising edge clocks the bit in
                for (int clock = 0; clock < 4; clock++) cia.Tick();   // SP is taken two clocks after the edge
            }

            byte sdr = cia.ReadByte(SDR);
            Assert.That(sdr, Is.EqualTo(value), "the assembled byte must be readable in SDR");

            byte icr = cia.ReadByte(ICR);
            Assert.That(icr & ICR_SP, Is.EqualTo(ICR_SP), "ICR bit 3 (SP) must be set after 8 bits in");
        }

        /// <summary>
        /// The byte-at-a-time convenience path used by the HLE IEC bus delivers a
        /// received byte directly into SDR and raises the SP interrupt.
        /// </summary>
        [Test]
        public void QueueSerialInput_DeliversByteAndRaisesInterrupt()
        {
            MOS6526 cia = NewChip();

            cia.QueueSerialInput(0x3C);
            cia.Tick();

            Assert.That(cia.ReadByte(SDR), Is.EqualTo((byte)0x3C));
            byte icr = cia.ReadByte(ICR);
            Assert.That(icr & ICR_SP, Is.EqualTo(ICR_SP));
        }

        /// <summary>
        /// In input mode, no CNT edges means nothing is shifted and SDR stays at its
        /// reset value — guards against the shift register self-clocking.
        /// </summary>
        [Test]
        public void SerialInput_NoCntEdges_ShiftsNothing()
        {
            MOS6526 cia = NewChip();

            cia.SetSpInput(true);
            for (int i = 0; i < 50; i++)
                cia.Tick();

            byte icr = cia.ReadByte(ICR);
            Assert.That(icr & ICR_SP, Is.EqualTo(0), "no CNT edges → no serial interrupt");
        }

        /// <summary>
        /// Turning the serial port round is reported once for each change, not for a write that keeps
        /// the direction, and not by a reset.
        /// </summary>
        [Test]
        public void SerialDirection_IsReportedOnlyWhenItChanges()
        {
            MOS6526 cia = NewChip();
            List<bool> seen = new List<bool>();
            cia.OnSerialDirectionChanged += output => seen.Add(output);

            cia.WriteByte(CRA, CRA_SPOUT);
            cia.WriteByte(CRA, CRA_SPOUT | CRA_START);
            cia.WriteByte(CRA, CRA_START);
            cia.WriteByte(CRA, CRA_SPOUT);
            cia.Reset();

            Assert.That(seen, Is.EqualTo(new[] { true, false, true }));
        }
    }
}
