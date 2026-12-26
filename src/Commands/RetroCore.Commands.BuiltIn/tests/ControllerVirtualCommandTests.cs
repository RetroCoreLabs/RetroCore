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
    /// Covers the <c>controller.*</c> commands (the pads, the virtual pads) and
    /// <c>machine.controller.ports</c>, driven as text through the dispatcher the way the console
    /// and MCP's <c>cli_run</c> drive them, against a fake machine with a real router.
    /// </summary>
    [TestFixture]
    public sealed class ControllerVirtualCommandTests
    {
        /// <summary>
        /// Plug, press, move: the port sees it after the router's next frame, and
        /// <c>machine.controller.ports</c> shows what the machine sees.
        /// </summary>
        [Test]
        public void VirtualPad_DrivesThePort_ThroughTheCommands()
        {
            Rig rig = new Rig();

            Assert.That(rig.Run("controller.virtual.plug"), Is.True);
            Assert.That(rig.Ctx.Sink.Lines[0], Does.StartWith("pad1: Virtual pad 1 plugged in"));

            rig.Run("machine.controller.setup control2 source=pad1");
            rig.Run("controller.virtual.press pad1 a");
            rig.Run("controller.virtual.stick 1 left min centre");
            Assert.That(rig.Ctx.Sink.Lines[rig.Ctx.Sink.Lines.Count - 1], Is.EqualTo("pad1  buttons=a left=-32768,0 right=0,0 lt=0 rt=0"));

            rig.Router.Update();
            Assert.That(rig.Machine.Second.State.Directions, Is.EqualTo(ControllerDirections.Left));
            Assert.That(rig.Machine.Second.State.Fire, Is.EqualTo(1));

            rig.Ctx.Sink.Lines.Clear();
            rig.Run("machine.controller.ports");
            Assert.That(rig.Ctx.Sink.Lines[1], Does.StartWith("control2  Control port 2"));
            Assert.That(rig.Ctx.Sink.Lines[1], Does.Contain("source=pad1"));
            Assert.That(rig.Ctx.Sink.Lines[1], Does.Contain("now: directions=Left fire=1"));
            Assert.That(rig.Ctx.Sink.Lines[2], Is.EqualTo("machine.controller.keyboard off"));

            rig.Run("controller.virtual.release pad1");
            rig.Router.Update();
            Assert.That(rig.Machine.Second.State, Is.EqualTo(ControllerPortState.Idle));

            rig.Run("controller.virtual.unplug pad1");
            Assert.That(rig.Pads.Count, Is.EqualTo(0));
            Assert.That(rig.Ctx.Sink.Errors, Is.Empty);
        }

        /// <summary>
        /// The pad list names real and virtual pads; a real pad is refused by name, and bad pads,
        /// buttons, sticks and positions are refused in plain words.
        /// </summary>
        [Test]
        public void Commands_RefuseWhatTheyCannotDo()
        {
            Rig rig = new Rig();
            rig.Inbox.Connect(42, "Desk pad");
            rig.Run("controller.virtual.plug Test pad");
            rig.Ctx.Sink.Lines.Clear();

            rig.Run("controller.pads");
            Assert.That(rig.Ctx.Sink.Lines[0], Does.StartWith("pad1  Desk pad  (real)"));
            Assert.That(rig.Ctx.Sink.Lines[1], Does.StartWith("pad2  Test pad  (virtual)"));

            rig.Run("controller.virtual.press pad1 a");
            Assert.That(rig.Ctx.Sink.Errors[0], Does.Contain("pad1 is a real pad"));
            rig.Run("controller.virtual.press pad9 a");
            Assert.That(rig.Ctx.Sink.Errors[1], Does.Contain("pad9 is not plugged in"));
            rig.Run("controller.virtual.press pad2 jump");
            Assert.That(rig.Ctx.Sink.Errors[2], Does.Contain("Unknown button"));
            rig.Run("controller.virtual.stick pad2 middle 0 0");
            Assert.That(rig.Ctx.Sink.Errors[3], Does.Contain("left or right"));
            rig.Run("controller.virtual.stick pad2 left 40000 0");
            Assert.That(rig.Ctx.Sink.Errors[4], Does.Contain("not a position"));
            rig.Run("controller.virtual.trigger pad2 left -5");
            Assert.That(rig.Ctx.Sink.Errors[5], Does.Contain("0 to 32767"));
            Assert.That(rig.Pads.TryGetState(1, out GamepadState state), Is.True);
            Assert.That(state.Buttons, Is.EqualTo(GamepadButtons.None), "a refused command changes nothing");
        }

        /// <summary>
        /// The trigger command, the state of all pads, and unplugging all.
        /// </summary>
        [Test]
        public void Trigger_State_UnplugAll()
        {
            Rig rig = new Rig();
            rig.Run("controller.virtual.plug");
            rig.Run("controller.virtual.plug");
            rig.Run("controller.virtual.trigger pad2 right max");
            rig.Ctx.Sink.Lines.Clear();

            rig.Run("controller.virtual.state");
            Assert.That(rig.Ctx.Sink.Lines, Has.Count.EqualTo(2));
            Assert.That(rig.Ctx.Sink.Lines[1], Is.EqualTo("pad2  buttons=rt left=0,0 right=0,0 lt=0 rt=32767"));

            rig.Run("controller.virtual.unplug all");
            Assert.That(rig.Ctx.Sink.Lines[2], Is.EqualTo("2 virtual pad(s) unplugged."));
            Assert.That(rig.Inbox.ConnectedCount, Is.EqualTo(0));
        }

        /// <summary>
        /// A program that gave the module no pad inbox says so instead of failing quietly.
        /// </summary>
        [Test]
        public void NoInbox_SaysSo()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new ControllerCommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);

            dispatcher.InvokeText("controller.virtual.plug", ctx);

            Assert.That(ctx.Sink.Errors[0], Does.Contain("no game pad inbox"));
        }

        // The command stack, a fake machine with two ports, the pad inbox, its virtual pads and a
        // router attached to the machine.
        private sealed class Rig
        {
            public Rig()
            {
                Machine = new FakeControllerMachine();
                Inbox = new GamepadInbox();
                Pads = new VirtualGamepads(Inbox);
                Router = new ControllerRouter(Inbox);
                Router.Attach(Machine);

                FakeCatalogue cat = new FakeCatalogue();
                FakeSession session = new FakeSession { MachineToAttach = Machine };
                CommandRegistry registry = new CommandRegistry();
                registry.AddModule(new MachineCommandModule(session, cat));
                registry.AddModule(new ControllerCommandModule(Pads));
                Dispatcher = new CommandDispatcher(registry);
                Ctx = new RecordingContext();
                registry.BindContext(Ctx);
                cat.Add(new MachineCatalogueEntry
                {
                    Id = "c",
                    DisplayName = "Controller machine",
                    AssemblyPath = @"C:\fake\c.dll",
                    MachineTypeFullName = "Fake.c",
                    FilesPresent = true,
                });
                Dispatcher.InvokeText("machine.start c", Ctx);
                Ctx.Sink.Lines.Clear();
                Ctx.Sink.Errors.Clear();
            }

            public FakeControllerMachine Machine { get; }

            public GamepadInbox Inbox { get; }

            public VirtualGamepads Pads { get; }

            public ControllerRouter Router { get; }

            public CommandDispatcher Dispatcher { get; }

            public RecordingContext Ctx { get; }

            public bool Run(string line)
            {
                ICommandResult r = Dispatcher.InvokeText(line, Ctx);
                return r.Success;
            }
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
