//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa.Tests
{
    /// <summary>
    /// The serial card (<see cref="PcSerialCard"/>) on its own, in no machine: what the card
    /// claims for each jumper setting, and the card catalogue. The tests of the card in a PC/AT
    /// are in the PC/AT package (<c>PcAtIsaSerialCardTests</c>).
    /// </summary>
    [TestFixture]
    public class PcSerialCardTests
    {
        /// <summary>
        /// Each port jumper setting claims its eight ports and its interrupt line: COM1 3F8h IRQ 4,
        /// COM2 2F8h IRQ 3 (IBM PC AT Technical Reference, Serial/Parallel Adapter, pages 1-2),
        /// COM3 3E8h IRQ 4, COM4 2E8h IRQ 3 (HelpPC 2.10).
        /// </summary>
        /// <param name="com">
        /// The jumper setting, 1 to 4.
        /// </param>
        /// <param name="basePort">
        /// The first port it claims.
        /// </param>
        /// <param name="irq">
        /// The interrupt line it claims.
        /// </param>
        [TestCase(1, 0x3F8u, 4)]
        [TestCase(2, 0x2F8u, 3)]
        [TestCase(3, 0x3E8u, 4)]
        [TestCase(4, 0x2E8u, 3)]
        public void Resources_FollowThePortJumper(int com, uint basePort, int irq)
        {
            PcSerialCard card = new PcSerialCard(new MachineConsole("test", ConsoleKind.Serial), 0x3F8);
            IsaResources r = card.GetResources(PcSerialCard.SettingsFor(com));

            Assert.That(r.Count, Is.EqualTo(2));
            Assert.That(r[0].Kind, Is.EqualTo(IsaResourceKind.IoPorts));
            Assert.That(r[0].First, Is.EqualTo(basePort));
            Assert.That(r[0].Last, Is.EqualTo(basePort + 7));
            Assert.That(r[1].Kind, Is.EqualTo(IsaResourceKind.Irq));
            Assert.That(r[1].First, Is.EqualTo((uint)irq));
        }

        /// <summary>
        /// The card's port jumper refuses a setting its choices do not list.
        /// </summary>
        [Test]
        public void PortJumper_RefusesCom5()
        {
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(PcSerialCard));
            Assert.That(settings.Get(PcSerialCard.PortJumper), Is.EqualTo("COM1"), "factory setting");
            Assert.Throws<System.ArgumentException>(() => settings.Set(PcSerialCard.PortJumper, "COM5"));
        }

        /// <summary>
        /// The card catalogue finds the serial card by its attribute, as an 8-bit card with the
        /// four port settings and COM1 as the factory setting.
        /// </summary>
        [Test]
        public void Catalogue_FindsTheSerialCard()
        {
            IsaCardCatalogue catalogue = new IsaCardCatalogue();
            catalogue.Scan(typeof(PcSerialCard).Assembly);

            IsaCardInfo? info = catalogue.Find("serial");
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.CardType, Is.EqualTo(typeof(PcSerialCard)));
            Assert.That(info.Identity.Width, Is.EqualTo(IsaSlotWidth.Bits8));
            Assert.That(info.Jumpers.Length, Is.EqualTo(1));
            Assert.That(info.Jumpers[0].GetChoices(), Is.EqualTo(new[] { "COM1", "COM2", "COM3", "COM4" }));
            Assert.That(info.Jumpers[0].Default, Is.EqualTo("COM1"));
            Assert.That(catalogue.CardsForSlot(IsaSlotWidth.Bits8), Does.Contain(info));
        }
    }
}
