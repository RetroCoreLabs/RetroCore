//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary><c>machine.cartridge.press</c>: the buttons of the cartridge in the slot.</summary>
    [TestFixture]
    public sealed class MachineCartridgePressCommandTests
    {
        [Test]
        public void Press_PressesTheNamedButton()
        {
            FreezerMachine machine = new FreezerMachine("Freeze");
            RecordingContext ctx = Send(machine, "machine.cartridge.press freeze");
            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(machine.Pressed, Is.EqualTo(new[] { "freeze" }));
        }

        [Test]
        public void Press_WithNoName_ListsTheButtons()
        {
            FreezerMachine machine = new FreezerMachine("Freeze", "Reset");
            RecordingContext ctx = Send(machine, "machine.cartridge.press");
            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(ctx.Sink.Lines, Has.Some.EqualTo("Buttons: Freeze, Reset"));
            Assert.That(machine.Pressed, Is.Empty);
        }

        [Test]
        public void Press_WhatCannotBePressed_IsAnError()
        {
            Assert.That(Send(new FreezerMachine("Freeze"), "machine.cartridge.press fire").Sink.Errors,
                Is.EqualTo(new[] { "No button 'fire' on this cartridge. Buttons: Freeze" }));
            Assert.That(Send(new FreezerMachine(), "machine.cartridge.press freeze").Sink.Errors,
                Is.EqualTo(new[] { "This cartridge has no buttons." }));
            Assert.That(Send(new object(), "machine.cartridge.press freeze").Sink.Errors,
                Is.EqualTo(new[] { "The cartridges of this machine have no buttons." }));
        }

        private static RecordingContext Send(object machine, string command)
        {
            FakeCatalogue catalogue = new FakeCatalogue();
            MachineCatalogueEntry entry = new MachineCatalogueEntry
            {
                Id = "c64",
                DisplayName = "C64",
                AssemblyPath = "c64.dll",
                MachineTypeFullName = "Fake.C64",
                FilesPresent = true,
            };
            catalogue.Add(entry);
            FakeSession session = new FakeSession { MachineToAttach = machine };
            session.Attach(entry);
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, catalogue));
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            new CommandDispatcher(registry).InvokeText(command, ctx);
            return ctx;
        }

        private sealed class FreezerMachine : ICartridgeButtonMachine
        {
            private readonly string[] _buttons;

            public FreezerMachine(params string[] buttons)
            {
                _buttons = buttons;
            }

            public List<string> Pressed { get; } = new List<string>();

            public IReadOnlyList<string> CartridgeButtons => _buttons;

            public IReadOnlyList<CartridgeDescriptor> BuiltInCartridges => Array.Empty<CartridgeDescriptor>();

            public string[] CartridgeFileExtensions => new[] { ".crt" };

            public CartridgeInfo? CurrentCartridge => new CartridgeInfo("Freezer", isBuiltIn: false);

            public bool PressCartridgeButton(string name)
            {
                if (_buttons.Length == 0 || !string.Equals(name, _buttons[0], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                Pressed.Add(name);
                return true;
            }

            public bool InsertBuiltInCartridge(string id) => false;

            public bool InsertCartridgeFromFile(string path) => false;

            public bool EjectCartridge() => false;
        }
    }
}
