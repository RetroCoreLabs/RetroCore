//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86).
//   "page" in this file is the printed page number of that manual.
//
//
// What these tests need from the bus:
//   The SCSI bus of this program has eight data lines and no parity line (DBP). The chip takes
//   the line through INcr5380ParityLine, and these tests give it a line of their own. They prove
//   the chip's side. Parity between the chip and a disk can be tested only when the bus carries
//   DBP and the devices drive and check it.
//

using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Parity: the DBP line the chip drives, the check of received bytes, the PARITY ERROR latch
    /// and the parity interrupt (pages 10, 12, 13, 15, 16, 17 and 21).
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class Ncr5380ParityTests
    {
        private Ncr5380Bench _b = null!;
        private TestParityLine _line = null!;

        /// <summary>
        /// A new chip on a new bus for every test, with a parity line.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _b = new Ncr5380Bench();
            _line = new TestParityLine();
            _b.Chip.ParityLine = _line;
        }

        /// <summary>
        /// Page 12: with ASSERT DATA BUS the chip drives DBP so that the nine lines carry an odd
        /// number of ones. All 256 bytes.
        /// </summary>
        [Test]
        public void Generation_GivesOddParity_ForEveryByte()
        {
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            for (int value = 0; value < 256; value++)
            {
                _b.Write(Ncr5380Bench.Data, value);
                int ones = _line.Chip ? 1 : 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((value & (1 << bit)) != 0) ones++;
                }
                Assert.That(ones & 1, Is.EqualTo(1), "byte " + value);
            }
        }

        /// <summary>
        /// Page 12: DBP is driven only with the data lines. With ASSERT DATA BUS off the chip
        /// lets DBP go.
        /// </summary>
        [Test]
        public void Generation_StopsWhenTheDataDriversAreOff()
        {
            _b.Write(Ncr5380Bench.Data, 0x00);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrDataBus);
            Assert.That(_line.Chip, Is.True, "0 has no ones: DBP true");
            _b.Write(Ncr5380Bench.Icr, 0);
            Assert.That(_line.Chip, Is.False);
        }

        /// <summary>
        /// Page 15: bit 0 of Current SCSI Bus Status shows DBP as it is now.
        /// </summary>
        [Test]
        public void BusStatus_Bit0_FollowsTheParityLine()
        {
            Assert.That(_b.Bit(Ncr5380Bench.Status, Ncr5380Bits.StatusParity), Is.False);
            _line.Other = true;
            Assert.That(_b.Bit(Ncr5380Bench.Status, Ncr5380Bits.StatusParity), Is.True);
            _line.Other = false;
            Assert.That(_b.Bit(Ncr5380Bench.Status, Ncr5380Bits.StatusParity), Is.False);
        }

        /// <summary>
        /// Page 10: with ENABLE PARITY CHECKING a read of Current SCSI Data checks the parity.
        /// Page 16: a wrong DBP sets PARITY ERROR.
        /// </summary>
        [Test]
        public void Check_AtAReadOfCurrentData_SetsParityError_OnBadParity()
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeParityCheck);
            OtherPuts(0x37, goodParity: true);
            Assert.That(_b.Read(Ncr5380Bench.Data), Is.EqualTo(0x37));
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.False, "good parity");

            OtherPuts(0x37, goodParity: false);
            _b.Read(Ncr5380Bench.Data);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.True, "bad parity");
            Assert.That(_b.Irq, Is.False, "ENABLE PARITY INTERRUPT is off");
        }

        /// <summary>
        /// Page 13: without ENABLE PARITY CHECKING "parity error information will be ignored".
        /// </summary>
        [Test]
        public void Check_IsOff_WithoutEnableParityChecking()
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeParityInterrupt);
            OtherPuts(0x37, goodParity: false);
            _b.Read(Ncr5380Bench.Data);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.False);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Pages 13 and 21: with ENABLE PARITY CHECKING and ENABLE PARITY INTERRUPT a parity
        /// error makes an interrupt.
        /// </summary>
        [Test]
        public void Error_Interrupts_WithEnableParityInterrupt()
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeParityCheck | Ncr5380Bits.ModeParityInterrupt);
            OtherPuts(0x37, goodParity: false);
            _b.Read(Ncr5380Bench.Data);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.IrqRises, Is.EqualTo(1));
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.True);
        }

        /// <summary>
        /// Page 16: PARITY ERROR is a latch: a later good byte leaves it set. Page 17: a read of
        /// address 7 resets it.
        /// </summary>
        [Test]
        public void Error_IsALatch_ResetByAddress7()
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeParityCheck);
            OtherPuts(0x37, goodParity: false);
            _b.Read(Ncr5380Bench.Data);
            OtherPuts(0x37, goodParity: true);
            _b.Read(Ncr5380Bench.Data);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.True);
            _b.Read(Ncr5380Bench.ResetIrq);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.False);
        }

        /// <summary>
        /// Page 15: "parity will be checked during selection". A selection with bad parity sets
        /// PARITY ERROR together with the selection interrupt.
        /// </summary>
        [Test]
        public void Check_DuringSelection()
        {
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeParityCheck);
            _b.Write(Ncr5380Bench.Status, 0x80);
            OtherPuts(0x81, goodParity: false);
            _b.Other.Drive(SCSIControl.Select);
            Assert.That(_b.Irq, Is.True, "the selection interrupt");
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.True);
        }

        /// <summary>
        /// Page 21: parity is checked when a byte is taken in by a DMA receive. A bad byte sets
        /// PARITY ERROR; the transfer goes on.
        /// </summary>
        [Test]
        public void Check_OfAByteTakenInByDmaReceive()
        {
            _b.TargetHoldsBus(SCSIControl.Input);
            _b.Write(Ncr5380Bench.Tcr, Ncr5380Bits.TcrIo);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma | Ncr5380Bits.ModeParityCheck | Ncr5380Bits.ModeParityInterrupt);
            _b.Write(Ncr5380Bench.ResetIrq, 0);

            OtherPuts(0x10, goodParity: true);
            _b.Other.Assert(SCSIControl.Request);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.False);
            _b.Other.Release(SCSIControl.Request);
            Assert.That(_b.Chip.DmaRead(), Is.EqualTo(0x10));

            OtherPuts(0x11, goodParity: false);
            _b.Other.Assert(SCSIControl.Request);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.True);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.Drq, Is.True, "the byte is still handed on");
        }

        /// <summary>
        /// Without a parity line the chip reads DBP as false and checks nothing. This is how the
        /// chip sits on today's bus; no document describes a chip with DBP not connected.
        /// </summary>
        [Test]
        public void WithoutAParityLine_NothingIsChecked()
        {
            _b.Chip.ParityLine = null;
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeParityCheck | Ncr5380Bits.ModeParityInterrupt);
            _b.Other.PutData(0x37);
            _b.Read(Ncr5380Bench.Data);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasParityError), Is.False);
            Assert.That(_b.Bit(Ncr5380Bench.Status, Ncr5380Bits.StatusParity), Is.False);
            Assert.That(_b.Irq, Is.False);
        }

        // Puts a byte on the data lines from the other device, with good or bad parity. SCSI
        // parity is odd: DBP is true when the byte has an even number of ones.
        private void OtherPuts(byte value, bool goodParity)
        {
            int ones = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                if ((value & (1 << bit)) != 0) ones++;
            }
            bool good = (ones & 1) == 0;
            _b.Other.PutData(value);
            _line.Other = goodParity ? good : !good;
        }

        // A DBP line for the tests: true when the chip or the other side drives it.
        private sealed class TestParityLine : INcr5380ParityLine
        {
            public bool Chip { get; private set; }

            public bool Other { get; set; }

            public bool Asserted => Chip || Other;

            public void Drive(bool asserted)
            {
                Chip = asserted;
            }
        }
    }
}
