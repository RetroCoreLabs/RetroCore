//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa.Tests
{
    /// <summary>
    /// The AST FourPort (Async Cluster Adapter) on its own, in no machine: its switches and
    /// factory settings, and the ports and interrupt lines each setting claims. The tests of the
    /// card in a PC/AT are in the PC/AT package (<c>PcAtAstFourPortCardTests</c>).
    /// </summary>
    /// <remarks>
    /// Every expected value comes from AST's "Async Cluster Adapter User's Manual", 000344-001A,
    /// June 1986 (bitsavers.org, pdf/astResearch), page numbers as given in each test.
    /// </remarks>
    [TestFixture]
    public class AstFourPortCardTests
    {
        /// <summary>
        /// The card catalogue finds the card as an 8-bit card with four switches and the factory
        /// settings of the manual's table 2-1 (page 2-4): compatible mode, SW3-2 ON (high range),
        /// IRQ 2, interrupt sharing disabled.
        /// </summary>
        [Test]
        public void Catalogue_FindsTheCard_WithItsFactorySettings()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(AstFourPortCard).Assembly);

            IsaCardInfo? info = catalogue.Find("fourport");
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.CardType, Is.EqualTo(typeof(AstFourPortCard)));
            Assert.That(info.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits8));
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(AstFourPortCard));
            Assert.That(settings.Get(AstFourPortCard.ModeJumper), Is.EqualTo("compatible"));
            Assert.That(settings.Get(AstFourPortCard.AddressJumper), Is.EqualTo("high"));
            Assert.That(settings.Get(AstFourPortCard.IrqJumper), Is.EqualTo("2"));
            Assert.That(settings.Get(AstFourPortCard.SharingJumper), Is.EqualTo("off"));
            Assert.Throws<ArgumentException>(() => settings.Set(AstFourPortCard.IrqJumper, "9"), "the switches reach IRQ 2 to 7 only (table 4-4)");
        }

        /// <summary>
        /// The channel bases and the vector address of each mode and address range (manual tables
        /// 4-1 to 4-3, page 4-2).
        /// </summary>
        /// <param name="mode">
        /// The mode switch.
        /// </param>
        /// <param name="address">
        /// The address range switch.
        /// </param>
        /// <param name="ch1">
        /// Channel 1's base.
        /// </param>
        /// <param name="ch2">
        /// Channel 2's base.
        /// </param>
        /// <param name="ch3">
        /// Channel 3's base.
        /// </param>
        /// <param name="ch4">
        /// Channel 4's base.
        /// </param>
        /// <param name="vector">
        /// The vector register.
        /// </param>
        [TestCase("enhanced", "high", 0x2A0u, 0x2A8u, 0x2B0u, 0x2B8u, 0x2BFu)]
        [TestCase("enhanced", "low", 0x1A0u, 0x1A8u, 0x1B0u, 0x1B8u, 0x1BFu)]
        [TestCase("compatible", "high", 0x3F8u, 0x2F8u, 0x2B0u, 0x2B8u, 0x2BFu)]
        [TestCase("compatible", "low", 0x3F8u, 0x2F8u, 0x1B0u, 0x1B8u, 0x1BFu)]
        public void Addresses_FollowTheManualsTables(string mode, string address, uint ch1, uint ch2, uint ch3, uint ch4, uint vector)
        {
            IsaJumperSettings settings = Settings(mode, address, "5");
            Assert.That(AstFourPortCard.ChannelBases(settings), Is.EqualTo(new[] { ch1, ch2, ch3, ch4 }));
            Assert.That(AstFourPortCard.VectorPort(settings), Is.EqualTo(vector));
        }

        /// <summary>
        /// Enhanced mode claims the 32 ports and the switches' line; compatible mode claims COM1
        /// and COM2 with IRQ 4 and IRQ 3, channels 3 and 4's 16 ports, and the switches' line
        /// (manual sections 4.1 and 4.2).
        /// </summary>
        [Test]
        public void Resources_FollowTheMode()
        {
            AstFourPortCard card = NewCard();
            IsaResources enhanced = card.GetResources(Settings("enhanced", "high", "5"));
            IsaResources compatible = card.GetResources(Settings("compatible", "low", "7"));

            Assert.That(enhanced.CoversPorts(0x2A0, 0x2BF), Is.True);
            Assert.That(enhanced.CoversPorts(0x29F, 0x29F), Is.False);
            Assert.That(enhanced.HasIrq(5), Is.True);
            Assert.That(enhanced.HasIrq(4) || enhanced.HasIrq(3), Is.False);

            Assert.That(compatible.CoversPorts(0x3F8, 0x3FF), Is.True);
            Assert.That(compatible.CoversPorts(0x2F8, 0x2FF), Is.True);
            Assert.That(compatible.CoversPorts(0x1B0, 0x1BF), Is.True);
            Assert.That(compatible.CoversPorts(0x1A0, 0x1AF), Is.False);
            Assert.That(compatible.HasIrq(4) && compatible.HasIrq(3) && compatible.HasIrq(7), Is.True);
        }

        // Settings for the card from the mode, address range and IRQ switches.
        private static IsaJumperSettings Settings(string mode, string address, string irq)
        {
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(AstFourPortCard));
            settings.Set(AstFourPortCard.ModeJumper, mode);
            settings.Set(AstFourPortCard.AddressJumper, address);
            settings.Set(AstFourPortCard.IrqJumper, irq);
            return settings;
        }

        // A card that is in no machine.
        private static AstFourPortCard NewCard()
        {
            RetroCore.Machines.Base.Console.MachineConsole[] consoles = new RetroCore.Machines.Base.Console.MachineConsole[4];
            for (int i = 0; i < 4; i++)
            {
                consoles[i] = new RetroCore.Machines.Base.Console.MachineConsole("t" + i, RetroCore.Abstractions.Machines.Console.ConsoleKind.Serial);
            }
            return new AstFourPortCard(consoles);
        }
    }
}
