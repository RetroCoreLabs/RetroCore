//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Ibm.Video;
using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa.Tests
{
    /// <summary>
    /// The IBM display cards of the PC and XT (cards <c>cga</c> and <c>mda</c>) on their own, in
    /// no machine: the catalogue, the resources, and the buffer the chip reads its characters
    /// from. The cards in a machine are tested in the PC/XT package (<c>XtBiosChoiceTests</c>).
    /// </summary>
    /// <remarks>
    /// IBM Personal Computer XT Technical Reference, April 1983 (1502237): the Monochrome Adapter
    /// (4K bytes at B0000h, ports 3B0h-3BFh) and the Color/Graphics Monitor Adapter (16K bytes at
    /// B8000h, ports 3D0h-3DFh).
    /// </remarks>
    [TestFixture]
    public class IbmPcDisplayCardTests
    {
        /// <summary>
        /// The card list finds both cards as 8-bit cards with no jumpers.
        /// </summary>
        /// <param name="id">The card id.</param>
        /// <param name="type">The card's class.</param>
        [TestCase("cga", typeof(CgaDisplayAdapterCard))]
        [TestCase("mda", typeof(MdaDisplayAdapterCard))]
        public void Catalogue_FindsTheCard_AsAn8BitCard(string id, Type type)
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(CgaDisplayAdapterCard).Assembly);

            IsaCardInfo? info = catalogue.Find(id);
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.CardType, Is.EqualTo(type));
            Assert.That(info.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits8));
            Assert.That(info.Jumpers.Length, Is.EqualTo(0));
        }

        /// <summary>
        /// The CGA card claims ports 3D0h-3DFh and its 16 KB buffer at B8000h; the MDA card ports
        /// 3B0h-3BFh and its 4 KB buffer at B0000h.
        /// </summary>
        [Test]
        public void Resources_AreTheChipsPortsAndTheBufferOnTheCard()
        {
            CgaDisplayAdapterCard cga = new CgaDisplayAdapterCard(new IbmPcVideoCard(PcVideoAdapter.Cga, "CGA"), 1_000_000);
            IsaResources c = cga.GetResources(IsaJumperSettings.Defaults(typeof(CgaDisplayAdapterCard)));
            Assert.That(c.Count, Is.EqualTo(2));
            Assert.That(c[0].Kind, Is.EqualTo(IsaResourceKind.IoPorts));
            Assert.That(c[0].First, Is.EqualTo(0x3D0u));
            Assert.That(c[0].Last, Is.EqualTo(0x3DFu));
            Assert.That(c[1].Kind, Is.EqualTo(IsaResourceKind.Memory));
            Assert.That(c[1].First, Is.EqualTo(0xB8000u));
            Assert.That(c[1].Last, Is.EqualTo(0xBBFFFu));

            MdaDisplayAdapterCard mda = new MdaDisplayAdapterCard(new IbmPcVideoCard(PcVideoAdapter.Mda, "MDA"), 1_000_000);
            IsaResources m = mda.GetResources(IsaJumperSettings.Defaults(typeof(MdaDisplayAdapterCard)));
            Assert.That(m[0].First, Is.EqualTo(0x3B0u));
            Assert.That(m[0].Last, Is.EqualTo(0x3BFu));
            Assert.That(m[1].First, Is.EqualTo(0xB0000u));
            Assert.That(m[1].Last, Is.EqualTo(0xB0FFFu));
        }

        /// <summary>
        /// A card refuses a chip set up as the other adapter.
        /// </summary>
        [Test]
        public void Card_RefusesAChipSetUpAsTheOtherAdapter()
        {
            Assert.Throws<ArgumentException>(() => new CgaDisplayAdapterCard(new IbmPcVideoCard(PcVideoAdapter.Mda, "MDA"), 1_000_000));
            Assert.Throws<ArgumentException>(() => new MdaDisplayAdapterCard(new IbmPcVideoCard(PcVideoAdapter.Cga, "CGA"), 1_000_000));
        }

        /// <summary>
        /// The chip's character fetches go round inside the buffer on the card, as the 6845's own
        /// address lines only reach that far.
        /// </summary>
        [Test]
        public void Buffer_FetchGoesRoundInsideTheCardMemory()
        {
            IsaCardMemory buffer = new IsaCardMemory(0xB0000u, 4096, "test");
            buffer.WriteByte(0xB0000u, 0x41);
            buffer.WriteByte(0xB0FFFu, 0x42);
            Assert.That(buffer.ReadByte(0xB0FFFu), Is.EqualTo(0x42));
            Assert.That(buffer.Fetch(0xB1000u), Is.EqualTo(0x41), "4 KB past the start is the start again");
            Assert.That(buffer.IsMappedAddress(0xB1000u), Is.False, "the bus sees only the 4 KB");
        }
    }
}
