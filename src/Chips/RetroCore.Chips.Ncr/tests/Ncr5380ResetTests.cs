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
using NUnit.Framework;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The three resets of section 9 (page 23): the RESET pin, a SCSI bus reset received, and a
    /// SCSI bus reset issued with ASSERT RST.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public sealed class Ncr5380ResetTests
    {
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
        /// Page 23, 9.1: the RESET pin clears all internal logic and control registers and makes
        /// no SCSI bus reset. Page 19: it also resets IRQ.
        /// </summary>
        [Test]
        public void ResetPin_ClearsEverything_AndMakesNoBusReset()
        {
            FillRegisters();
            _b.Write(Ncr5380Bench.BusAndStatus, 0);
            Assert.That(_b.Drq, Is.True, "a DMA send was started");
            _b.Other.Drive(SCSIControl.Busy | SCSIControl.Reset);
            _b.Other.Drive(SCSIControl.Busy);
            Assert.That(_b.Irq, Is.True, "an interrupt is pending");
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrAtn);
            _b.Write(Ncr5380Bench.Tcr, 0x05);

            _b.Chip.Reset();

            Assert.That(_b.Irq, Is.False, "IRQ reset");
            Assert.That(_b.Drq, Is.False, "DRQ gone");
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(0));
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(0));
            Assert.That(_b.Read(Ncr5380Bench.Tcr), Is.EqualTo(0));
            Assert.That(_b.Read(Ncr5380Bench.BusAndStatus) & ~(Ncr5380Bits.BasPhaseMatch), Is.EqualTo(0));
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Busy), "the chip drives nothing; RST is not asserted");
        }

        /// <summary>
        /// Page 23, 9.1: the device reset a board gives is the same RESET pin.
        /// </summary>
        [Test]
        public void DeviceReset_IsTheResetPin()
        {
            FillRegisters();
            _b.Chip.DeviceReset();
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(0));
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(0));
            Assert.That(_b.Read(Ncr5380Bench.Tcr), Is.EqualTo(0));
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Busy));
        }

        /// <summary>
        /// Page 23, 9.3, and page 12: ASSERT RST puts RST on the bus, makes IRQ active and resets
        /// all registers except the interrupt latch and the ASSERT RST bit itself.
        /// </summary>
        [Test]
        public void AssertRst_ResetsAllButTheInterruptAndItsOwnBit()
        {
            FillRegisters();
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrRst | Ncr5380Bits.IcrAtn | Ncr5380Bits.IcrSel);

            Assert.That(_b.Line(SCSIControl.Reset), Is.True, "RST on the bus");
            Assert.That(_b.Irq, Is.True, "IRQ active");
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(Ncr5380Bits.IcrRst), "only ASSERT RST is left");
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(0));
            Assert.That(_b.Read(Ncr5380Bench.Tcr), Is.EqualTo(0));
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Busy | SCSIControl.Reset), "no other line of the chip");
            Assert.That(_b.Bit(Ncr5380Bench.Status, Ncr5380Bits.StatusRst), Is.True);
        }

        /// <summary>
        /// Page 12: "The RST signal will remain asserted until this bit is reset". Page 23: the
        /// interrupt latch outlives the reset; page 17: only a read of address 7 clears it.
        /// </summary>
        [Test]
        public void AssertRst_StaysUntilTheBitIsReset_AndTheInterruptUntilItIsRead()
        {
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrRst);
            _b.Clock(100);
            Assert.That(_b.Line(SCSIControl.Reset), Is.True, "RST does not end by itself");

            _b.Write(Ncr5380Bench.Icr, 0);
            Assert.That(_b.Line(SCSIControl.Reset), Is.False);
            Assert.That(_b.Irq, Is.True, "the interrupt is still there");

            _b.Read(Ncr5380Bench.ResetIrq);
            Assert.That(_b.Irq, Is.False);
        }

        /// <summary>
        /// Page 12: "Whenever a one is written to bit 7" the reset and the interrupt happen, so a
        /// second write after the interrupt was read interrupts again.
        /// </summary>
        [Test]
        public void AssertRst_WrittenAgain_InterruptsAgain()
        {
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrRst);
            _b.Read(Ncr5380Bench.ResetIrq);
            Assert.That(_b.Irq, Is.False);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrRst);
            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.IrqRises, Is.EqualTo(2));
        }

        /// <summary>
        /// Page 23, 9.2, and page 21: RST from another device makes an interrupt that cannot be
        /// disabled, resets all registers and takes the chip off the bus.
        /// </summary>
        [Test]
        public void RstReceived_Interrupts_ResetsRegisters_AndReleasesTheBus()
        {
            _b.Write(Ncr5380Bench.Data, 0xFF);
            _b.Write(Ncr5380Bench.Tcr, 0x07);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeParityCheck);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy | Ncr5380Bits.IcrSel | Ncr5380Bits.IcrAtn | Ncr5380Bits.IcrDataBus);
            Assert.That(_b.Line(SCSIControl.Busy), Is.True);

            _b.Other.Drive(SCSIControl.Reset);

            Assert.That(_b.Irq, Is.True);
            Assert.That(_b.IrqRises, Is.EqualTo(1));
            Assert.That(_b.Other.BusLines, Is.EqualTo(SCSIControl.Reset), "only the other device's RST is left");
            Assert.That(_b.Other.BusData, Is.EqualTo(0x00));
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(0));
            Assert.That(_b.Read(Ncr5380Bench.Mode), Is.EqualTo(0));
            Assert.That(_b.Read(Ncr5380Bench.Tcr), Is.EqualTo(0));
        }

        /// <summary>
        /// Page 21, the note: RST is not latched in bit 7 of Current SCSI Bus Status; when it is
        /// gone the interrupt is "determined by default".
        /// </summary>
        [Test]
        public void RstReceived_IsNotLatchedInTheStatusRegister()
        {
            _b.Other.Drive(SCSIControl.Reset);
            Assert.That(_b.Bit(Ncr5380Bench.Status, Ncr5380Bits.StatusRst), Is.True);
            _b.Other.Drive(0);
            Assert.That(_b.Bit(Ncr5380Bench.Status, Ncr5380Bits.StatusRst), Is.False);
            Assert.That(_b.Bit(Ncr5380Bench.BusAndStatus, Ncr5380Bits.BasIrq), Is.True, "the interrupt stays");
        }

        /// <summary>
        /// Page 21: the interrupt comes "when the RST signal transitions to true": once per
        /// transition, and again at the next one.
        /// </summary>
        [Test]
        public void RstReceived_InterruptsOncePerTransition()
        {
            _b.Other.Drive(SCSIControl.Reset);
            _b.Read(Ncr5380Bench.ResetIrq);
            _b.Clock(10);
            Assert.That(_b.Irq, Is.False, "RST still true: no new interrupt");
            _b.Other.Drive(0);
            _b.Other.Drive(SCSIControl.Reset);
            Assert.That(_b.Irq, Is.True, "a new transition");
            Assert.That(_b.IrqRises, Is.EqualTo(2));
        }

        /// <summary>
        /// Page 23, 9.2: a received RST keeps the ASSERT RST bit. A chip that asserts RST itself
        /// keeps doing so when another device asserts it too.
        /// </summary>
        [Test]
        public void RstReceived_KeepsTheAssertRstBit()
        {
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrRst);
            _b.Other.Drive(SCSIControl.Reset);
            _b.Other.Drive(0);
            Assert.That(_b.Read(Ncr5380Bench.Icr), Is.EqualTo(Ncr5380Bits.IcrRst));
            Assert.That(_b.Line(SCSIControl.Reset), Is.True, "the chip still asserts RST");
        }

        /// <summary>
        /// Page 21: with the times of the manual the chip lets the bus go within the bus clear
        /// delay of 800 ns after RST, not later.
        /// </summary>
        [Test]
        public void RstReceived_WithManualTimes_ReleasesTheBusAfterTheBusClearDelay()
        {
            const int ClockHz = 5_000_000;
            Ncr5380Bench bench = new Ncr5380Bench(clockHz: ClockHz);
            int clocks = bench.Chip.Timing.BusClearFromRst;
            Assert.That(clocks, Is.EqualTo(4), "800 ns at 200 ns a clock");

            bench.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrBsy);
            bench.Other.Drive(SCSIControl.Reset);
            Assert.That(bench.Irq, Is.True, "the interrupt does not wait");
            Assert.That(bench.Read(Ncr5380Bench.Icr), Is.EqualTo(0), "the registers are reset at once");
            bench.Clock(clocks - 1);
            Assert.That(bench.Line(SCSIControl.Busy), Is.True, "still inside the delay");
            bench.Clock(1);
            Assert.That(bench.Line(SCSIControl.Busy), Is.False, "released at the end of the delay");
        }

        // Fills every register a program can write, with the other device holding BSY so that
        // DMA MODE can be set (page 14).
        private void FillRegisters()
        {
            _b.Other.Drive(SCSIControl.Busy);
            _b.Write(Ncr5380Bench.Data, 0xFF);
            _b.Write(Ncr5380Bench.Tcr, 0x0F);
            _b.Write(Ncr5380Bench.Mode, Ncr5380Bits.ModeDma | Ncr5380Bits.ModeEopInterrupt | Ncr5380Bits.ModeParityInterrupt | Ncr5380Bits.ModeBlock);
            _b.Write(Ncr5380Bench.Status, 0xFF);
            _b.Write(Ncr5380Bench.Icr, Ncr5380Bits.IcrAtn | Ncr5380Bits.IcrAck | Ncr5380Bits.IcrSel);
        }
    }
}
