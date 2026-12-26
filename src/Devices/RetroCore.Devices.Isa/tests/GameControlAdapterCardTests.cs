//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Buses.Isa.GamePort;

namespace RetroCore.Devices.Isa.Tests
{
    /// <summary>
    /// The IBM Game Control Adapter (card <c>gameport</c>) on its own, in no machine: the
    /// catalogue, its one port, and the one-shot time of the book's equation. The tests of the
    /// card in a PC/AT are in the PC/AT package (<c>PcAtGameControlAdapterCardTests</c>).
    /// </summary>
    /// <remarks>
    /// Page numbers are those of the IBM Personal Computer Technical Reference, 6025008, August
    /// 1981: the adapter p.2-117 to 2-122, its logic p.D-49, and the BIOS listing p.A-17.
    /// </remarks>
    [TestFixture]
    public class GameControlAdapterCardTests
    {
        /// <summary>
        /// The card list finds the card as an 8-bit card with no jumpers.
        /// </summary>
        [Test]
        public void Catalogue_FindsTheCard_AsAn8BitCardWithNoJumpers()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(GameControlAdapterCard).Assembly);

            IsaCardInfo? info = catalogue.Find("gameport");
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.CardType, Is.EqualTo(typeof(GameControlAdapterCard)));
            Assert.That(info.Identity.Name, Is.EqualTo("IBM Game Control Adapter"));
            Assert.That(info.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits8));
            Assert.That(info.Jumpers.Length, Is.EqualTo(0));
        }

        /// <summary>
        /// The card claims port 201h and nothing else: no interrupt, no DMA (p.2-119).
        /// </summary>
        [Test]
        public void Resources_AreThePort201hOnly()
        {
            GameControlAdapterCard card = new GameControlAdapterCard(() => 0);
            IsaResources r = card.GetResources(IsaJumperSettings.Defaults(typeof(GameControlAdapterCard)));

            Assert.That(r.Count, Is.EqualTo(1));
            Assert.That(r[0].Kind, Is.EqualTo(IsaResourceKind.IoPorts));
            Assert.That(r[0].First, Is.EqualTo(0x201u));
            Assert.That(r[0].Last, Is.EqualTo(0x201u));
        }

        /// <summary>
        /// The book's equation, Time = 24.2 us + 0.011 (r) us (p.2-119).
        /// </summary>
        /// <param name="ohms">
        /// The resistance.
        /// </param>
        /// <param name="nanoseconds">
        /// The time the equation gives.
        /// </param>
        [TestCase(0L, 24_200L)]
        [TestCase(50_000L, 574_200L)]
        [TestCase(100_000L, 1_124_200L)]
        public void PulseTime_IsTheBooksEquation(long ohms, long nanoseconds)
        {
            Assert.That(PcGamePort.PulseNanoseconds(ohms), Is.EqualTo(nanoseconds));
        }
    }
}
