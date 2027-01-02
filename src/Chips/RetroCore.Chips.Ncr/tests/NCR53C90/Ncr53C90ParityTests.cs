//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 31, 33 and 47 to 49
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 15, 24 and 25
//

using NUnit.Framework;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// Parity: what of it can be tested today, and a list of what is missing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The SCSI bus of this program has eight data lines and no parity line, so the chip has nothing
    /// to check and nothing to generate, and the parity part of the chip is not built.
    /// </para>
    /// <para>
    /// What the bus must get before the rest can be written and tested: a ninth data line (DBP)
    /// that every device drives with its data byte and that a device can drive wrong on purpose.
    /// </para>
    /// <para>
    /// The tests to write then, with their place in the data manuals:
    /// </para>
    /// <para>
    /// - Configuration 1 bit 4 set: a received byte with wrong parity sets status bit 5; the bit is
    ///   cleared by reading the interrupt register (53C90 data sheet pages 31 and 33).
    /// - Configuration 1 bit 4 clear: wrong parity is not seen (page 33).
    /// - As initiator the chip drives ATN when a byte with wrong parity arrives (53C94 data sheet page
    ///   15).
    /// - Configuration 1 bit 5, parity test mode: the parity bit sent is bit 7 of the byte (53C90 data
    ///   sheet page 33).
    /// - Selected with ATN with a message byte of wrong parity: the sequence stops at step 0 (53C90 data
    ///   sheet pages 47 and 49).
    /// - A command byte of wrong parity in the command sequence: the sequence stops at step 1 (pages 47
    ///   and 55).
    /// - A selection or reselection with wrong parity on the ID bits is not answered (page 49).
    /// - 53C94 configuration 2 bits 0, 1 and 2: parity on the DMA bus, on register writes, and abort on a
    ///   parity error in target role (53C94 data sheet page 25).
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class Ncr53C90ParityTests
    {
        [Test]
        public void ParityBitsOfConfiguration1_AreKept_C90Page33()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Wr(Ncr53C90Bench.RegConfig1, 0x37);
            Assert.That(b.Rd(Ncr53C90Bench.RegConfig1), Is.EqualTo(0x37), "parity enable and parity test mode");
        }

        [Test]
        public void WithParityCheckingOn_ABusWithoutAParityLineGivesNoParityError()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Wr(Ncr53C90Bench.RegConfig1, 0x17);
            b.AddPhase(Ncr53C90Bench.PhaseDataIn, 0x01, 0x03, 0x07);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.Connect();
            b.DmaInput = true;
            b.SetCount(3);
            b.Command(CommandCode.TransferInfo, dma: true);
            Assert.That(b.RunToInterrupt(), Is.GreaterThan(0));
            Assert.That(b.Rd(Ncr53C90Bench.RegStatus) & 0x20, Is.EqualTo(0), "status bit 5, parity error");
            Assert.That(b.Line(RetroCore.Buses.SCSI.SCSIControl.Attention), Is.False, "no ATN for a parity error");
        }
    }
}
