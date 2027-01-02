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

using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Arbitration (pages 12, 13 and 18, timing table 11.10 on page 33): what the chip does by
    /// itself. The arbitration delay and the look for a higher ID are the program's work.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class Ncr5380ArbitrationTests
    {
        private const int OwnIdBit = 0x08;

        private Ncr5380Bench _b = null!;

        /// <summary>
        /// A new chip on a new bus for every test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _b = new Ncr5380Bench();
        }

        /// <summary>
        /// Page 12, AIP: on a free bus the chip asserts BSY and puts Output Data on the bus, and
        /// AIP reads 1. LA stays 0.
        /// </summary>
        [Test]
        public void FreeBus_ChipDrivesBsyAndItsId_AndSetsAip()
        {
            StartArbitration();
            _b.Clock(1);
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True, "AIP");
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrLa), Is.False, "LA");
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Busy));
            Assert.That(_b.Other.BusData, Is.EqualTo(OwnIdBit), "the ID goes out without ASSERT DATA BUS");
            Assert.That(_b.Read(Ncr5380Bench.Icr) & Ncr5380Bits.IcrBsy, Is.EqualTo(0), "ASSERT BSY is the program's bit and was not written");
        }

        /// <summary>
        /// Page 13: "The NCR 5380 will wait for a bus free condition before entering the
        /// arbitration phase." With BSY held by another device nothing happens; when BSY goes
        /// false the chip arbitrates without a new write.
        /// </summary>
        [Test]
        public void BusyBus_ChipWaits_AndArbitratesWhenTheBusComesFree()
        {
            _b.Other.Drive(SCSIControl.Busy);
            StartArbitration();
            _b.Clock(1000);
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False, "no AIP while the bus is busy");
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00), "the ID is not on the bus");
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(Ncr5380Bits.ModeArbitrate), "the chip keeps waiting");

            _b.Other.Drive(0);
            _b.Clock(1);
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True, "AIP once the bus is free");
            Assert.That(_b.Line(SCSIControl.Busy), Is.True);
            Assert.That(_b.Other.BusData, Is.EqualTo(OwnIdBit));
        }

        /// <summary>
        /// Page 18: "Arbitration will begin if the bus is free, SEL is inactive and the
        /// ARBITRATION bit is active." With SEL true the chip waits.
        /// </summary>
        [Test]
        public void SelActive_ChipWaits()
        {
            _b.Other.Drive(SCSIControl.Select);
            StartArbitration();
            _b.Clock(1000);
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False);
            _b.Other.Drive(0);
            _b.Clock(1);
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// Page 12, LA: SEL from another device during arbitration sets LA. Table 11.10: the chip clears
        /// the bus.
        /// </summary>
        /// <remarks>
        /// AIP stays until ARBITRATE is reset.
        /// </remarks>
        [Test]
        public void SelFromAnotherDevice_SetsLa_AndTheChipLeavesTheBus()
        {
            StartArbitration();
            _b.Clock(1);
            _b.Other.Drive(SCSIControl.Select);
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrLa), Is.True, "LA");
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True, "AIP stays");
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Select), "the chip's BSY is gone");
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00), "the chip's ID is gone");
        }

        /// <summary>
        /// Page 12: AIP "will remain active until the ARBITRATE bit is reset"; LA needs ARBITRATE
        /// active. Writing ARBITRATE 0 clears both.
        /// </summary>
        [Test]
        public void ArbitrateReset_ClearsAipAndLa()
        {
            StartArbitration();
            _b.Clock(1);
            _b.Other.Drive(SCSIControl.Select);
            _b.Write(Ncr5380Bench.Mode, 0);
            Assert.That(_b.Read(Ncr5380Bench.Icr) & (Ncr5380Bits.IcrAipOrTest | Ncr5380Bits.IcrLa), Is.EqualTo(0));
        }

        /// <summary>
        /// Page 12: LA is set by SEL only. Page 18: the data bus is "examined to determine if arbitration
        /// has been won" by the program.
        /// </summary>
        /// <remarks>
        /// A higher ID on the data lines leaves LA 0 and the chip on the bus; the program reads it at
        /// address 0.
        /// </remarks>
        [Test]
        public void HigherIdOnTheDataLines_DoesNotSetLa()
        {
            StartArbitration();
            _b.Clock(1);
            _b.Other.PutData(0x80);
            _b.Other.Drive(SCSIControl.Busy);
            _b.Clock(10);
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrLa), Is.False);
            Assert.That(_b.Read(Ncr5380Bench.Data), Is.EqualTo(0x80 | OwnIdBit), "both IDs are there for the program to see");
        }

        /// <summary>
        /// Page 12: LA means SEL "asserted by another bus device". The chip's own ASSERT SEL,
        /// written by the program that has won, does not set it.
        /// </summary>
        [Test]
        public void OwnSel_DoesNotSetLa()
        {
            StartArbitration();
            _b.Clock(1);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy | Ncr5380Bits.IcrSel);
            _b.Clock(10);
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrLa), Is.False);
            Assert.That(_b.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// After ARBITRATE is reset the arbitration logic drives nothing: what is on the bus is
        /// what the program's own bits drive (flow chart on page 36: set SEL, then reset
        /// ARBITRATE).
        /// </summary>
        [Test]
        public void ArbitrateReset_LeavesOnlyTheProgramsLines()
        {
            StartArbitration();
            _b.Clock(1);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy | Ncr5380Bits.IcrSel);
            _b.Write(Ncr5380Bench.Mode, 0);
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Busy | SCSIControl.Select));
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00), "no ASSERT DATA BUS: the ID is gone");
            _b.Write(Ncr5380Bench.Icr, 0);
            Assert.That(_b.Other.BusLines, Is.EqualTo((SCSIControl)0));
        }

        /// <summary>
        /// Table 11.10, page 33: with the times of the manual the chip starts to arbitrate 2200
        /// ns after the bus came free, and not a clock sooner. Here the bit is written at the
        /// moment the bus comes free.
        /// </summary>
        [Test]
        public void WithManualTimes_ArbitrationStartsAfterTheWait()
        {
            const int ClockHz = 5_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int wait = bench.Chip.Timing.ArbitrationStart;
            Assert.That(wait, Is.EqualTo(11), "2200 ns at 200 ns a clock");
            bench.BusComesFree();

            bench.Write(Ncr5380Bench.Data, OwnIdBit);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            bench.Clock(wait - 1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False, "one clock early");
            Assert.That(bench.Line(SCSIControl.Busy), Is.False);
            bench.Clock(1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
            Assert.That(bench.Line(SCSIControl.Busy), Is.True);
        }

        /// <summary>
        /// Table 11.10, page 33, "ARBITRATE start from BSY false": the time runs from the moment
        /// the bus came free, not from the write of the bit. With ARBITRATE set on a busy bus,
        /// arbitration starts 2200 ns after BSY goes false.
        /// </summary>
        [Test]
        public void WithManualTimes_ArbitrationStarts_AfterBsyGoesFalse()
        {
            const int ClockHz = 5_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int wait = bench.Chip.Timing.ArbitrationStart;
            bench.Other.Drive(SCSIControl.Busy);
            bench.Write(Ncr5380Bench.Data, OwnIdBit);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            bench.Clock(50);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False, "the bus is busy");

            bench.Other.Drive(0);
            bench.Clock(wait - 1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False, "one clock early");
            bench.Clock(1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// Page 18: "Arbitration is accomplished using a bus-free filter". The filter times BSY
        /// and SEL whether ARBITRATE is set or not, so on a bus that has been free for 2200 ns
        /// arbitration begins with the write of the bit.
        /// </summary>
        [Test]
        public void WithManualTimes_OnABusFreeForLong_ArbitrationStartsWithTheBit()
        {
            const int ClockHz = 5_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int wait = bench.Chip.Timing.ArbitrationStart;
            bench.Other.Drive(SCSIControl.Busy);
            bench.Other.Drive(0);
            bench.Clock(wait);

            bench.Write(Ncr5380Bench.Data, OwnIdBit);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
            Assert.That(bench.Line(SCSIControl.Busy), Is.True);
        }

        /// <summary>
        /// A chip that was just switched on sits on a bus that has been free for long: the first
        /// arbitration begins with the write of the bit. No document says what the filter holds
        /// at power-on; a program cannot write the bit within 2200 ns of it.
        /// </summary>
        [Test]
        public void WithManualTimes_AfterPowerOn_ArbitrationStartsWithTheBit()
        {
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: 5_000_000);
            bench.Write(Ncr5380Bench.Data, OwnIdBit);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// The same filter: the bit written when the bus has been free for a part of the time
        /// waits for the rest of it only.
        /// </summary>
        [Test]
        public void WithManualTimes_TheBitWrittenPartWayThroughTheWait_WaitsForTheRest()
        {
            const int ClockHz = 5_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int wait = bench.Chip.Timing.ArbitrationStart;
            bench.Other.Drive(SCSIControl.Select);
            bench.Other.Drive(0);
            bench.Clock(4);

            bench.Write(Ncr5380Bench.Data, OwnIdBit);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            bench.Clock(wait - 4 - 1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False, "one clock early");
            bench.Clock(1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// Page 18: the bus must stay free for the whole wait. BSY that comes back during it
        /// starts the wait again.
        /// </summary>
        [Test]
        public void WithManualTimes_BsyDuringTheWait_StartsTheWaitAgain()
        {
            const int ClockHz = 5_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int wait = bench.Chip.Timing.ArbitrationStart;
            bench.BusComesFree();

            bench.Write(Ncr5380Bench.Data, OwnIdBit);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            bench.Clock(wait - 1);
            bench.Other.Drive(SCSIControl.Busy);
            bench.Other.Drive(0);
            bench.Clock(wait - 1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.False, "the wait began again");
            bench.Clock(1);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrAipOrTest), Is.True);
        }

        /// <summary>
        /// Table 11.10: after SEL from another device the chip clears the bus within 600 ns.
        /// </summary>
        [Test]
        public void WithManualTimes_LostArbitration_ClearsTheBusAfterTheWait()
        {
            const int ClockHz = 5_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            bench.Write(Ncr5380Bench.Data, OwnIdBit);
            bench.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
            bench.Clock(bench.Chip.Timing.ArbitrationStart);

            bench.Other.Drive(SCSIControl.Select);
            Assert.That(bench.Bit(Ncr5380Bench.Icr, Ncr5380Bits.IcrLa), Is.True, "LA at once");
            int clear = bench.Chip.Timing.BusClearFromSel;
            Assert.That(clear, Is.EqualTo(3), "600 ns at 200 ns a clock");
            bench.Clock(clear - 1);
            Assert.That(bench.Line(SCSIControl.Busy), Is.True, "still inside the delay");
            bench.Clock(1);
            Assert.That(bench.Line(SCSIControl.Busy), Is.False);
        }

        private void StartArbitration()
        {
            _b.Write(Ncr5380Bench.Data, OwnIdBit);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeArbitrate);
        }
    }
}
