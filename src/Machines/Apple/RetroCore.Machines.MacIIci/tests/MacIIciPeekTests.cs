//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Apple.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Two windows of the Mac IIci act when they are read. A look from the debugger's memory window
    /// must not make them act.
    /// </summary>
    [TestFixture]
    public sealed class MacIIciPeekTests
    {
        /// <summary>
        /// The first read of the ROM region takes the ROM away from address 0. A look at the ROM
        /// before the processor started would take it away too early, and the reset vector with it.
        /// </summary>
        [Test]
        public void ALookAtTheRom_LeavesTheOverlay()
        {
            RomBootOverlayTrigger rom = new RomBootOverlayTrigger(new byte[] { 0x11, 0x22, 0x33, 0x44 }, 0x4000_0000);
            int reads = 0;
            rom.OnFirstRead += () => reads++;
            IMemoryDevice window = rom;

            Assert.That(window.PeekByte(0x4000_0002), Is.EqualTo(0x33));
            Assert.That(reads, Is.Zero, "a look is not the first read");
            Assert.That(window.ReadByte(0x4000_0002), Is.EqualTo(0x33));
            Assert.That(reads, Is.EqualTo(1));
        }

        /// <summary>
        /// A read of the SCSI data window takes the byte and drops the chip's DMA request. A look
        /// leaves the request up.
        /// </summary>
        [Test]
        public void ALookAtTheScsiDataWindow_LeavesTheDmaRequest()
        {
            SCSIBus bus = new SCSIBus();
            NCR5380SCSI ncr = new NCR5380SCSI(bus, 7, 0);
            MacScsiController card = new MacScsiController(ncr, bus);
            ncr.WriteRegister(1, 0x08);   // Initiator Command register: ASSERT BSY (DMA mode can only be set while BSY is active)
            ncr.WriteRegister(2, 0x02);   // Mode register: DMA mode
            ncr.WriteRegister(5, 0x00);   // Start DMA Send
            for (int clock = 0; clock < 4 && !ncr.DrqAsserted; clock++)
            {
                bus.Clock();
            }
            Assert.That(ncr.DrqAsserted, Is.True, "the chip asks for a byte");
            IMemoryDevice window = new ScsiDrqWindow(card, 0x50F1_2000, 0x50F1_3FFF, "SCSI-DRQ");

            window.PeekByte(0x50F1_2000);

            Assert.That(ncr.DrqAsserted, Is.True, "the request is still up after a look");
            window.ReadByte(0x50F1_2000);
            Assert.That(ncr.DrqAsserted, Is.False, "the processor's read takes it");
        }
    }
}
