//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Covers <see cref="MouseCommandModule"/> — the scriptable <c>mouse.*</c> commands that drive an
    /// <see cref="IPointerInputMachine"/> from the CLI. The fake pointer machine records every
    /// <see cref="IPointerInputMachine.MovePointer"/> call so the relative-delta + held-button contract can be
    /// asserted exactly.
    /// </summary>
    [TestFixture]
    public sealed class MouseCommandModuleTests
    {
        /// <summary>Records every MovePointer call (delta + button levels) so the test can assert the contract.</summary>
        private sealed class FakePointerMachine : IPointerInputMachine
        {
            public readonly List<(int dx, int dy, bool b1, bool b2)> Moves = new List<(int, int, bool, bool)>();

            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
                => Moves.Add((deltaX, deltaY, button1, button2));
        }

        private static MachineCatalogueEntry Entry(string id)
            => new MachineCatalogueEntry
            {
                Id = id,
                DisplayName = id,
                AssemblyPath = @"C:\fake\" + id + ".dll",
                MachineTypeFullName = "Fake." + id,
                FilesPresent = true,
            };

        private sealed class Harness
        {
            public CommandDispatcher Dispatcher = default!;
            public RecordingContext Ctx = default!;
            public FakeSession Session = default!;
        }

        private static Harness Setup(object? machine)
        {
            FakeSession session = new FakeSession { MachineToAttach = machine };
            FakeCatalogue catalogue = new FakeCatalogue();

            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, catalogue));
            registry.AddModule(new MouseCommandModule(session));

            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            catalogue.Add(Entry("fake"));

            Harness h = new Harness { Dispatcher = dispatcher, Ctx = ctx, Session = session };
            if (machine != null)
            {
                dispatcher.InvokeText("machine.start fake", ctx);
                ctx.Sink.Lines.Clear();
                ctx.Sink.Errors.Clear();
            }
            return h;
        }

        [Test]
        public void Move_Forwards_Relative_Delta_With_No_Buttons()
        {
            FakePointerMachine m = new FakePointerMachine();
            Harness h = Setup(m);

            h.Dispatcher.InvokeText("mouse.move 10 -5", h.Ctx);

            Assert.That(m.Moves, Has.Count.EqualTo(1));
            Assert.That(m.Moves[0], Is.EqualTo((10, -5, false, false)));
        }

        [Test]
        public void Down_Holds_Button_And_Subsequent_Move_Carries_It()
        {
            FakePointerMachine m = new FakePointerMachine();
            Harness h = Setup(m);

            h.Dispatcher.InvokeText("mouse.down 1", h.Ctx);   // press left, no motion
            h.Dispatcher.InvokeText("mouse.move 3 4", h.Ctx); // drag with left held

            Assert.That(m.Moves[0], Is.EqualTo((0, 0, true, false)), "down emits a no-motion press");
            Assert.That(m.Moves[1], Is.EqualTo((3, 4, true, false)), "the drag carries the held button");
        }

        [Test]
        public void Up_Releases_The_Held_Button()
        {
            FakePointerMachine m = new FakePointerMachine();
            Harness h = Setup(m);

            h.Dispatcher.InvokeText("mouse.down 1", h.Ctx);
            h.Dispatcher.InvokeText("mouse.up 1", h.Ctx);

            Assert.That(m.Moves[^1], Is.EqualTo((0, 0, false, false)));
        }

        [Test]
        public void Click_Emits_Press_Then_Release_At_Current_Position()
        {
            FakePointerMachine m = new FakePointerMachine();
            Harness h = Setup(m);

            h.Dispatcher.InvokeText("mouse.click", h.Ctx); // default = left

            Assert.That(m.Moves, Has.Count.EqualTo(2));
            Assert.That(m.Moves[0], Is.EqualTo((0, 0, true, false)), "press");
            Assert.That(m.Moves[1], Is.EqualTo((0, 0, false, false)), "release");
        }

        [Test]
        public void Click_Button_2_Uses_The_Right_Button()
        {
            FakePointerMachine m = new FakePointerMachine();
            Harness h = Setup(m);

            h.Dispatcher.InvokeText("mouse.click 2", h.Ctx);

            Assert.That(m.Moves[0], Is.EqualTo((0, 0, false, true)));
            Assert.That(m.Moves[1], Is.EqualTo((0, 0, false, false)));
        }

        /// <summary>A pointer machine whose mouse has a middle button.</summary>
        private sealed class ThreeButtonMachine : IPointerInputMachine
        {
            public readonly List<(int dx, bool middle)> Moves = new List<(int, bool)>();

            public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
                => MoveThreeButtonPointer(deltaX, deltaY, button1, button2, false);

            public void MoveThreeButtonPointer(int deltaX, int deltaY, bool button1, bool button2, bool button3)
                => Moves.Add((deltaX, button3));
        }

        [Test]
        public void Button_3_Is_Held_While_Dragging()
        {
            ThreeButtonMachine m = new ThreeButtonMachine();
            Harness h = Setup(m);

            h.Dispatcher.InvokeText("mouse.down 3", h.Ctx);
            h.Dispatcher.InvokeText("mouse.move 7 0", h.Ctx);
            h.Dispatcher.InvokeText("mouse.up 3", h.Ctx);

            Assert.That(m.Moves, Is.EqualTo(new[] { (0, true), (7, true), (0, false) }));
        }

        [Test]
        public void Invalid_Button_Reports_Error_And_Does_Not_Move()
        {
            FakePointerMachine m = new FakePointerMachine();
            Harness h = Setup(m);

            h.Dispatcher.InvokeText("mouse.down 9", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors, Is.Not.Empty);
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("button must be 1"));
            Assert.That(m.Moves, Is.Empty);
        }

        [Test]
        public void Move_Without_Machine_Reports_Error()
        {
            Harness h = Setup(null);

            h.Dispatcher.InvokeText("mouse.move 1 1", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }

        [Test]
        public void Move_On_Non_Pointer_Machine_Reports_Error()
        {
            // A plain object is attached — it does NOT implement IPointerInputMachine.
            Harness h = Setup(new object());

            h.Dispatcher.InvokeText("mouse.move 1 1", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("does not accept pointer input"));
        }

        [Test]
        public void Degraded_Move_Errors_Without_Session()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MouseCommandModule());   // parameterless ctor — no session
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);

            dispatcher.InvokeText("mouse.move 1 1", ctx);

            Assert.That(ctx.Sink.Errors[0], Does.Contain("Host did not register"));
        }
    }
}
