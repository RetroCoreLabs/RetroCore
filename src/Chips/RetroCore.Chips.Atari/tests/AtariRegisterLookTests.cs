//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Atari.Blitter;
using RetroCore.Chips.Atari.DMA;
using RetroCore.Chips.Atari.Shifter;
using RetroCore.Chips.Atari.Storage.Stx;

namespace RetroCore.Chips.Atari.Tests
{
    /// <summary>
    /// The registers of the Atari ST chips as the chip tools show them. Looking must not change a chip.
    /// </summary>
    [TestFixture]
    public class AtariRegisterLookTests
    {
        private static ulong Look(object chip, string name)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, name, out ChipRegisterDescriptor? register), Is.True, name);
            return ChipRegisterInspection.ReadRegister(chip, register!, 0, live: false);
        }

        /// <summary>
        /// A look at the address counter of the picture does not run the beam on; a read does.
        /// </summary>
        [Test]
        public void Shifter_ALookAtTheCounter_DoesNotWakeTheChip()
        {
            AtariSTShifter shifter = new AtariSTShifter();
            int wakes = 0;
            shifter.AttachWake(() => wakes++, 8_000_000);

            Look(shifter, nameof(AtariSTShifterRegister.CounterLow));
            Look(shifter, nameof(AtariSTShifterRegister.CounterMid));
            Look(shifter, nameof(AtariSTShifterRegister.CounterHigh));
            Assert.That(wakes, Is.Zero);

            shifter.Read(0xFF8209);
            Assert.That(wakes, Is.EqualTo(1));
        }

        /// <summary>
        /// A colour is one register of two bytes, high byte first.
        /// </summary>
        [Test]
        public void Shifter_AColour_IsOneRegister()
        {
            AtariSTShifter shifter = new AtariSTShifter();
            shifter.Write(0xFF8242, 0x07);
            shifter.Write(0xFF8243, 0x31);
            Assert.That(Look(shifter, nameof(AtariSTShifterRegister.Color1)), Is.EqualTo(0x0731));
        }

        /// <summary>
        /// The mode of the DMA chip can only be written; the tools show what was written.
        /// </summary>
        [Test]
        public void Dma_TheWrittenMode_IsShown()
        {
            AtariSTDMA dma = new AtariSTDMA(new StxFloppyController());
            dma.WriteByte(0xFF8606, 0x00);
            dma.WriteByte(0xFF8607, 0x90);
            dma.WriteByte(0xFF8604, 0x01);
            dma.WriteByte(0xFF8605, 0x02);
            Assert.That(Look(dma, nameof(AtariSTDmaWrittenRegister.Mode)), Is.EqualTo(0x90));
            Assert.That(Look(dma, nameof(AtariSTDmaWrittenRegister.SectorCount)), Is.EqualTo(0x0102));
        }

        /// <summary>
        /// The registers of the blitter are words, and its two addresses are four bytes.
        /// </summary>
        [Test]
        public void Blitter_WordsAndAddresses_AreWhole()
        {
            AtariBlitter blitter = new AtariBlitter();
            blitter.WriteByte(0xFF8A02, 0x12);
            blitter.WriteByte(0xFF8A03, 0x34);
            blitter.WriteByte(0xFF8A25, 0x05);
            blitter.WriteByte(0xFF8A26, 0x67);
            blitter.WriteByte(0xFF8A27, 0x88);
            Assert.That(Look(blitter, nameof(AtariBlitterRegister.Halftone1)), Is.EqualTo(0x1234));
            Assert.That(Look(blitter, nameof(AtariBlitterRegister.SourceAddr)), Is.EqualTo(0x056788));
        }

        /// <summary>
        /// The controller for protected disks has the four registers of the WD1772, and a look at the status leaves the
        /// interrupt of a finished command.
        /// </summary>
        [Test]
        public void StxController_ALookAtTheStatus_LeavesTheInterrupt()
        {
            StxFloppyController fdc = new StxFloppyController();
            bool line = false;
            fdc.OnInterruptRequest += asserted => line = asserted;
            fdc.WritePort(0, 0x00);   // restore
            Assert.That(line, Is.True);
            Assert.That(ChipRegisterInspection.DescribeRegisters(fdc), Has.Length.EqualTo(4));

            Look(fdc, "StatusCommandRegister");
            Assert.That(line, Is.True, "a look leaves the line");
            fdc.ReadPort(0);
            Assert.That(line, Is.False, "a read lets it go");
        }
    }
}
