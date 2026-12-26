//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa.Tests
{
    /// <summary>
    /// The IBM AT Fixed Disk and Diskette Drive Adapter (card <c>atdisk</c>) and the second IDE
    /// channel (card <c>ide2</c>) on their own, in no machine: the catalogue and the resources
    /// each jumper setting claims. The tests of the cards in a PC/AT are in the PC/AT package
    /// (<c>PcAtDiskAdapterCardTests</c>).
    /// </summary>
    /// <remarks>
    /// Addresses from the IBM PC AT Technical Reference, March 1984, the adapter's chapter,
    /// Interfaces: primary 1F0h-1F7h and 3F6h (fixed disk, IRQ 14), 3F0h (diskette, IRQ 6, DMA 2);
    /// secondary 170h-177h and 376h, and 370h.
    /// </remarks>
    [TestFixture]
    public class AtFixedDiskDisketteCardTests
    {
        /// <summary>
        /// The card list finds both cards as 16-bit cards that were on the board; the adapter has
        /// its two address jumpers at the primary addresses, the second channel none.
        /// </summary>
        [Test]
        public void Catalogue_FindsBothCards()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(AtFixedDiskDisketteCard).Assembly);

            IsaCardInfo? disk = catalogue.Find("atdisk");
            IsaCardInfo? ide2 = catalogue.Find("ide2");
            Assert.That(disk, Is.Not.Null);
            Assert.That(ide2, Is.Not.Null);
            Assert.That(disk!.Identity.Name, Is.EqualTo("IBM AT Fixed Disk and Diskette Drive Adapter"));
            Assert.That(disk.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits16));
            Assert.That(disk.Identity.WasOnBoard, Is.True);
            Assert.That(disk.Jumpers.Length, Is.EqualTo(2));
            Assert.That(disk.Jumpers[0].Name + "=" + disk.Jumpers[0].Default, Is.EqualTo("disk=1F0"));
            Assert.That(disk.Jumpers[1].Name + "=" + disk.Jumpers[1].Default, Is.EqualTo("diskette=3F0"));
            Assert.That(ide2!.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits16));
            Assert.That(ide2.Identity.WasOnBoard, Is.True);
            Assert.That(ide2.Jumpers.Length, Is.EqualTo(0));
        }

        /// <summary>
        /// The adapter at its factory settings claims what the board decoded before: 1F0h-1F7h,
        /// 3F6h, IRQ 14; 3F0h-3F5h, 3F7h, IRQ 6, DMA 2. The secondary settings move all of it.
        /// </summary>
        [Test]
        public void Adapter_Resources_FollowTheJumpers()
        {
            IsaJumperSettings primary = IsaJumperSettings.Defaults(typeof(AtFixedDiskDisketteCard));
            IsaJumperSettings secondary = IsaJumperSettings.Defaults(typeof(AtFixedDiskDisketteCard));
            secondary.Set("disk", "170");
            secondary.Set("diskette", "370");
            AtFixedDiskDisketteCard card = NewCard();

            IsaResources p = card.GetResources(primary);
            IsaResources s = card.GetResources(secondary);

            Assert.That(p.CoversPorts(0x1F0, 0x1F7), Is.True);
            Assert.That(p.CoversPorts(0x3F6, 0x3F6), Is.True);
            Assert.That(p.CoversPorts(0x3F0, 0x3F5), Is.True);
            Assert.That(p.CoversPorts(0x3F7, 0x3F7), Is.True);
            Assert.That(p.HasIrq(14) && p.HasIrq(6) && p.HasDma(2), Is.True);
            Assert.That(s.CoversPorts(0x170, 0x177), Is.True);
            Assert.That(s.CoversPorts(0x376, 0x376), Is.True);
            Assert.That(s.CoversPorts(0x370, 0x375), Is.True);
            Assert.That(s.CoversPorts(0x377, 0x377), Is.True);
            Assert.That(s.CoversPorts(0x1F0, 0x1F0) || s.CoversPorts(0x3F0, 0x3F0), Is.False);
            Assert.That(s.HasIrq(14) && s.HasIrq(6) && s.HasDma(2), Is.True, "the interrupt lines and DMA channel do not move");
        }

        private static AtFixedDiskDisketteCard NewCard()
        {
            return new AtFixedDiskDisketteCard(new RetroCore.Buses.ATA.AtaBus(),
                new RetroCore.Chips.Nec.Floppy.UPD765.UPD765FDC(0x3F0, 8, "test"), 1_000_000);
        }
    }
}
