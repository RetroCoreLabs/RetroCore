//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Controllers;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Covers the <c>machine.controller.setup</c> and <c>machine.controller.keyboard</c> commands
    /// (both are .ini lines) against a fake machine with two controller ports.
    /// </summary>
    [TestFixture]
    public sealed class ControllerCommandModuleTests
    {
        /// <summary>
        /// With no port the command lists every port as an .ini line.
        /// </summary>
        [Test]
        public void Setup_ListsEveryPort()
        {
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(new FakeControllerMachine());

            ICommandResult r = d.InvokeText("machine.controller.setup", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Lines, Has.Count.EqualTo(2));
            Assert.That(ctx.Sink.Lines[0], Does.StartWith("machine.controller.setup control1 source=pad1 directions=both fire1=face keys=numpad"));
            Assert.That(ctx.Sink.Lines[1], Does.StartWith("machine.controller.setup control2 source=pad2"));
        }

        /// <summary>
        /// A line changes the port's mapping at once and echoes the new .ini line; a bad setting
        /// and an unknown port are refused in plain words.
        /// </summary>
        [Test]
        public void Setup_ChangesAPort()
        {
            FakeControllerMachine machine = new FakeControllerMachine();
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(machine);

            d.InvokeText("machine.controller.setup control2 source=keyboard keys=wasd", ctx);

            Assert.That(machine.Second.Settings.Source, Is.EqualTo(ControllerSource.Keyboard));
            Assert.That(machine.Second.Settings.Keys, Is.EqualTo(KeyboardKeySet.WasdAndSpace));
            Assert.That(machine.Second.IsSetUp, Is.True);
            Assert.That(ctx.Sink.Lines[0], Does.Contain("source=keyboard"));

            d.InvokeText("machine.controller.setup control9 source=pad1", ctx);
            d.InvokeText("machine.controller.setup control1 colour=red", ctx);
            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(2));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("control1, control2"));
            Assert.That(machine.First.IsSetUp, Is.False, "a refused line changes nothing");
        }

        /// <summary>
        /// The keyboard switch turns on and off and says what it is.
        /// </summary>
        [Test]
        public void Keyboard_Switch()
        {
            FakeControllerMachine machine = new FakeControllerMachine();
            (CommandDispatcher d, RecordingContext ctx, _) = Setup(machine);

            d.InvokeText("machine.controller.keyboard on", ctx);
            Assert.That(machine.ControllerPorts.KeyboardJoystick, Is.True);
            Assert.That(ctx.Sink.Lines[0], Is.EqualTo("machine.controller.keyboard on"));

            d.InvokeText("machine.controller.keyboard off", ctx);
            Assert.That(machine.ControllerPorts.KeyboardJoystick, Is.False);

            d.InvokeText("machine.controller.keyboard maybe", ctx);
            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
        }

        private static (CommandDispatcher, RecordingContext, FakeSession) Setup(object machine)
        {
            FakeCatalogue cat = new FakeCatalogue();
            FakeSession session = new FakeSession { MachineToAttach = machine };
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, cat));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            cat.Add(new MachineCatalogueEntry
            {
                Id = "c",
                DisplayName = "Controller machine",
                AssemblyPath = @"C:\fake\c.dll",
                MachineTypeFullName = "Fake.c",
                FilesPresent = true,
            });
            dispatcher.InvokeText("machine.start c", ctx);
            ctx.Sink.Lines.Clear();
            ctx.Sink.Errors.Clear();
            return (dispatcher, ctx, session);
        }

        // A machine with two joystick ports.
        private sealed class FakeControllerMachine : IControllerPortMachine
        {
            public FakeControllerMachine()
            {
                First = new ControllerPort(new ControllerPortInfo("control1", "Control port 1", ControllerPortKind.Switches, fireButtons: 1), 0, null);
                Second = new ControllerPort(new ControllerPortInfo("control2", "Control port 2", ControllerPortKind.Switches, fireButtons: 1), 1, null);
                ControllerPorts = new ControllerPortList(First, Second);
            }

            public ControllerPort First { get; }

            public ControllerPort Second { get; }

            public ControllerPortList ControllerPorts { get; }
        }
    }
}
