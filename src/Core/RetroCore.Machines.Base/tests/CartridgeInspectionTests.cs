//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Expansion;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Coverage of <see cref="CartridgeInspection"/>, the shared logic behind the cartridge
    /// information a host shows: slot facts from the machine's attribute and capability, and the
    /// inserted cartridge's own details.
    /// </summary>
    [TestFixture]
    public class CartridgeInspectionTests
    {
        [Test]
        public void NoMachine_ReportsNoSlot()
        {
            CartridgeReport report = CartridgeInspection.Describe(null);

            Assert.That(report.HasSlot, Is.False);
            Assert.That(report.Current, Is.Null);
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "Cartridge slot"), Is.EqualTo("no machine attached"));
        }

        [Test]
        public void MachineWithoutTheCapability_ReportsNoSlot()
        {
            CartridgeReport report = CartridgeInspection.Describe(new PlainMachine());

            Assert.That(report.HasSlot, Is.False);
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "Cartridge slot"), Is.EqualTo("none"));
        }

        [Test]
        public void DeclaredMachine_ReportsAttributeAndCapabilityFacts()
        {
            DeclaredCartMachine machine = new DeclaredCartMachine();
            CartridgeReport report = CartridgeInspection.Describe(machine);

            Assert.That(report.HasSlot, Is.True);
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "File types"), Is.EqualTo(".rom, .ccc"));
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "Hot-swap"), Is.EqualTo("yes"));
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "Needs reset"), Is.EqualTo("no"));
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "Built-ins"), Is.EqualTo("Disk Controller, Editor"));
            Assert.That(report.Current, Is.Null, "nothing is inserted yet");
        }

        [Test]
        public void UndeclaredMachine_DoesNotInventTheAttributeDefaults()
        {
            CartridgeReport report = CartridgeInspection.Describe(new UndeclaredCartMachine());

            Assert.That(report.HasSlot, Is.True);
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "Hot-swap"), Is.EqualTo(CartridgeInspection.NotDeclared));
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "Needs reset"), Is.EqualTo(CartridgeInspection.NotDeclared));
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "File types"), Is.EqualTo("none"));
            Assert.That(CartridgeInspection.FindDetail(report.Slot, "Built-ins"), Is.Null, "no built-ins row when the machine bundles none");
        }

        [Test]
        public void InsertedCartridge_CarriesTheMachinesDetails()
        {
            DeclaredCartMachine machine = new DeclaredCartMachine();
            machine.Current = new CartridgeInfo("game.rom", false, new[]
            {
                new CartridgeDetail("Size", "16 KB"),
                new CartridgeDetail("Banks", "4"),
            });

            CartridgeReport report = CartridgeInspection.Describe(machine);

            Assert.That(report.Current, Is.Not.Null);
            Assert.That(report.Current!.Name, Is.EqualTo("game.rom"));
            Assert.That(report.Current.Details.Count, Is.EqualTo(2));
            Assert.That(report.Current.Details[0].Label, Is.EqualTo("Size"));
            Assert.That(report.Current.Details[1].Value, Is.EqualTo("4"));
        }

        [Test]
        public void CartridgeInfoWithoutDetails_HasAnEmptyList()
        {
            CartridgeInfo info = new CartridgeInfo("x", true);
            Assert.That(info.Details, Is.Not.Null);
            Assert.That(info.Details.Count, Is.EqualTo(0));
        }

        [Test]
        public void FromCard_EmptyPortIsNull()
        {
            Assert.That(CartridgeInfo.FromCard(null, false), Is.Null);
        }

        [Test]
        public void FromCard_RomCartridgeDescribesItsKindSizeAndWindow()
        {
            RomCartridge card = new RomCartridge(new byte[0x2000], 0xC000, "Game.rom");

            CartridgeInfo? info = CartridgeInfo.FromCard(card, isBuiltIn: false);

            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Name, Is.EqualTo("Game.rom"));
            Assert.That(info.IsBuiltIn, Is.False);
            Assert.That(CartridgeInspection.FindDetail(info.Details, "Kind"), Is.EqualTo("ROM cartridge"));
            Assert.That(CartridgeInspection.FindDetail(info.Details, "Size"), Is.EqualTo("8 KB"));
            Assert.That(CartridgeInspection.FindDetail(info.Details, "Mapped at"), Is.EqualTo("$C000-$DFFF"));
        }

        [Test]
        public void FromCard_CardWithoutDescribeIsReportedByNameOnly()
        {
            CartridgeInfo? info = CartridgeInfo.FromCard(new NamedOnlyCard(), isBuiltIn: true);

            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Name, Is.EqualTo("Plain"));
            Assert.That(info.IsBuiltIn, Is.True);
            Assert.That(info.Details.Count, Is.EqualTo(0));
        }

        [Test]
        public void AddressRange_PadsToFourHexDigits()
        {
            Assert.That(CartridgeInspection.AddressRange(0x80, 0xFF), Is.EqualTo("$0080-$00FF"));
            Assert.That(CartridgeInspection.AddressRange(0x20000, 0x3FFFF), Is.EqualTo("$20000-$3FFFF"));
        }

        private sealed class NamedOnlyCard : IExpansionCard
        {
            public string Name => "Plain";
            public void Install(IExpansionHost host) { }
            public void Uninstall() { }
        }

        private sealed class PlainMachine : MachineBase
        {
            public PlainMachine() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus())) { }
            public override void Reset() { }
            public override long Run(int maxInstructions) => 0;
        }

        private class CartMachineBase : MachineBase, ICartridgeMachine
        {
            public CartMachineBase() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus())) { }

            public CartridgeInfo? Current { get; set; }

            public virtual IReadOnlyList<CartridgeDescriptor> BuiltInCartridges => System.Array.Empty<CartridgeDescriptor>();
            public virtual string[] CartridgeFileExtensions => System.Array.Empty<string>();
            public CartridgeInfo? CurrentCartridge => Current;
            public bool InsertBuiltInCartridge(string id) => false;
            public bool InsertCartridgeFromFile(string path) => false;
            public bool EjectCartridge() => false;
            public override void Reset() { }
            public override long Run(int maxInstructions) => 0;
        }

        [CartridgeSupport(SupportsHotSwap = true, RequiresReset = false, FileExtensions = ".rom,.ccc")]
        private sealed class DeclaredCartMachine : CartMachineBase
        {
            public override IReadOnlyList<CartridgeDescriptor> BuiltInCartridges => new[]
            {
                new CartridgeDescriptor("dc", "Disk Controller", "Floppy controller."),
                new CartridgeDescriptor("ed", "Editor", "Text editor."),
            };

            public override string[] CartridgeFileExtensions => new[] { ".rom", ".ccc" };
        }

        private sealed class UndeclaredCartMachine : CartMachineBase
        {
        }
    }
}
