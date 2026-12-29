//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;
using RetroCore.SystemBus;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    using SystemBus = RetroCore.SystemBus.SystemBus;
    /// <summary>
    /// Covers the Cartridge window: it shows the inserted cartridge's details and the slot facts the
    /// machine declares, and its Insert and Eject buttons change what it shows.
    /// </summary>
    /// <remarks>
    /// The assertions are on the text the window renders, not just on its report: a window that
    /// builds the right report and draws nothing would otherwise pass.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class CartridgeWindowTests
    {
        [AvaloniaTest]
        public void InsertedCartridge_ShowsItsDetailsAndTheSlotFacts()
        {
            CartMachine machine = new CartMachine();
            machine.Card = new RomCartridge(new byte[0x2000], 0xC000, "Adventure.rom");

            CartridgeWindow window = new CartridgeWindow(machine);
            try
            {
                window.Show();

                Assert.That(window.Report.HasSlot, Is.True);
                Assert.That(LogicalTreeSearch.FindText(window, "Adventure.rom"), Is.Not.Null, "the inserted name");
                Assert.That(LogicalTreeSearch.FindText(window, "Loaded from a file"), Is.Not.Null);
                Assert.That(LogicalTreeSearch.FindText(window, "ROM cartridge"), Is.Not.Null, "the card's kind");
                Assert.That(LogicalTreeSearch.FindText(window, "8 KB"), Is.Not.Null, "the card's size");
                Assert.That(LogicalTreeSearch.FindText(window, "$C000-$DFFF"), Is.Not.Null, "where the card maps");
                Assert.That(LogicalTreeSearch.FindText(window, ".rom, .ccc"), Is.Not.Null, "the accepted file types");
                Assert.That(LogicalTreeSearch.FindText(window, "Disk Controller"), Is.Not.Null, "the built-in row");
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Eject")[0].IsEnabled, Is.True);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void Eject_EmptiesTheSlotAndReportsIt()
        {
            CartMachine machine = new CartMachine();
            machine.Card = new RomCartridge(new byte[0x2000], 0xC000, "Adventure.rom");
            List<string?> changes = new List<string?>();

            CartridgeWindow window = new CartridgeWindow(machine);
            window.MediaChanged += path => changes.Add(path);
            try
            {
                window.Show();
                Click(LogicalTreeSearch.ButtonsCaptioned(window, "Eject")[0]);

                Assert.That(window.Report.Current, Is.Null);
                Assert.That(changes.Count, Is.EqualTo(1));
                Assert.That(changes[0], Is.Null, "an eject is reported with no path");
                Assert.That(LogicalTreeSearch.FindText(window, "Slot is empty"), Is.Not.Null);
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Eject")[0].IsEnabled, Is.False);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void InsertBuiltIn_ShowsTheBuiltIn()
        {
            CartMachine machine = new CartMachine();
            CartridgeWindow window = new CartridgeWindow(machine);
            try
            {
                window.Show();
                Assert.That(window.Report.Current, Is.Null);

                Click(LogicalTreeSearch.ButtonsCaptioned(window, "Insert")[0]);

                Assert.That(window.Report.Current, Is.Not.Null);
                Assert.That(window.Report.Current!.IsBuiltIn, Is.True);
                Assert.That(LogicalTreeSearch.FindText(window, "Built-in cartridge"), Is.Not.Null);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void CartridgeWithAButton_HasItInTheWindow()
        {
            ButtonCartMachine machine = new ButtonCartMachine();
            machine.Card = new RomCartridge(new byte[0x2000], 0xC000, "Freezer.rom");
            CartridgeWindow window = new CartridgeWindow(machine);
            try
            {
                window.Show();
                Click(LogicalTreeSearch.ButtonsCaptioned(window, "Freeze")[0]);
                Assert.That(machine.Pressed, Is.EqualTo(new[] { "Freeze" }));

                Click(LogicalTreeSearch.ButtonsCaptioned(window, "Eject")[0]);
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Freeze").Count, Is.EqualTo(0), "gone with the cartridge");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void MachineWithoutASlot_SaysSo()
        {
            CartridgeWindow window = new CartridgeWindow(new StubMachine(new SystemBus()));
            try
            {
                window.Show();
                Assert.That(window.Report.HasSlot, Is.False);
                Assert.That(LogicalTreeSearch.FindText(window, "The current machine has no cartridge slot."), Is.Not.Null);
                Assert.That(LogicalTreeSearch.ButtonsCaptioned(window, "Eject").Count, Is.EqualTo(0));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void NoMachine_SaysSo()
        {
            CartridgeWindow window = new CartridgeWindow(null);
            try
            {
                window.Show();
                Assert.That(LogicalTreeSearch.FindText(window, "No machine is attached."), Is.Not.Null);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Raises the click of <paramref name="button"/> the way a user press does.
        /// </summary>
        private static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        /// <summary>
        /// A machine with a cartridge slot holding whatever card the test puts in.
        /// </summary>
        [CartridgeSupport(SupportsHotSwap = false, RequiresReset = true, FileExtensions = ".rom,.ccc")]
        private class CartMachine : StubMachine, ICartridgeMachine
        {
            private static readonly CartridgeDescriptor[] Catalogue =
            {
                new CartridgeDescriptor("dc", "Disk Controller", "A floppy controller cartridge."),
            };

            public CartMachine() : base(new SystemBus())
            {
            }

            public IExpansionCard? Card { get; set; }

            public bool CardIsBuiltIn { get; set; }

            public IReadOnlyList<CartridgeDescriptor> BuiltInCartridges => Catalogue;

            public string[] CartridgeFileExtensions => new[] { ".rom", ".ccc" };

            public CartridgeInfo? CurrentCartridge => CartridgeInfo.FromCard(Card, CardIsBuiltIn);

            public bool InsertBuiltInCartridge(string id)
            {
                Card = new RomCartridge(new byte[0x2000], 0xC000, "Disk Controller");
                CardIsBuiltIn = true;
                return true;
            }

            public bool InsertCartridgeFromFile(string path) => false;

            public bool EjectCartridge()
            {
                bool had = Card != null;
                Card = null;
                return had;
            }
        }

        /// <summary>
        /// The same machine with a cartridge that has a freeze button.
        /// </summary>
        private sealed class ButtonCartMachine : CartMachine, ICartridgeButtonMachine
        {
            public List<string> Pressed { get; } = new List<string>();

            public IReadOnlyList<string> CartridgeButtons => Card == null ? new string[0] : new[] { "Freeze" };

            public bool PressCartridgeButton(string name)
            {
                Pressed.Add(name);
                return true;
            }
        }
    }
}
