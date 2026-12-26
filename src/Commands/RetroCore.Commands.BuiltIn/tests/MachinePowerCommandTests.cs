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
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// <c>machine.poweroff</c> and <c>machine.poweron</c>, the shared commands every host (retrocore-cli
    /// and the desktop app) uses: Power Off keeps the machine selected, built again and not
    /// running; Power On runs it. <c>machine.stop</c> is the command that forgets the machine.
    /// </summary>
    [TestFixture]
    public sealed class MachinePowerCommandTests
    {
        /// <summary>Power off keeps the same machine selected, rebuilt and not running.</summary>
        [Test]
        public void PowerOff_KeepsTheMachineSelected_AndStopsIt()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSession s, RunControl run) = Setup();
            d.InvokeText("machine.start tiki100", ctx);
            object first = s.Current!;
            Assert.That(run.IsAutoRunning, Is.True, "precondition: running");

            d.InvokeText("machine.poweroff", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(s.IsAttached, Is.True, "the machine stays selected");
            Assert.That(s.CurrentEntry!.Id, Is.EqualTo("tiki100"), "the same machine");
            Assert.That(s.Current, Is.Not.SameAs(first), "built again, as a machine switched off and on is");
            Assert.That(run.IsAutoRunning, Is.False, "and not running");
            Assert.That(run.RunWhileSwitching, Is.False, "it was stopped before the new machine was built");
        }

        /// <summary>Power on after power off runs the same machine.</summary>
        [Test]
        public void PowerOn_RunsTheSameMachine()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSession s, RunControl run) = Setup();
            d.InvokeText("machine.start tiki100", ctx);
            d.InvokeText("machine.poweroff", ctx);

            d.InvokeText("machine.poweron", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(s.CurrentEntry!.Id, Is.EqualTo("tiki100"));
            Assert.That(run.IsAutoRunning, Is.True);
        }

        /// <summary>Power off with no machine says so.</summary>
        [Test]
        public void PowerOff_WithNoMachine_IsAnError()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSession s, RunControl _) = Setup();

            d.InvokeText("machine.poweroff", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(s.IsAttached, Is.False);
        }

        /// <summary>Builds the module with a fake session, catalogue and run control.</summary>
        /// <returns>The dispatcher, context, session and run control.</returns>
        private static (CommandDispatcher, RecordingContext, FakeSession, RunControl) Setup()
        {
            FakeCatalogue cat = new FakeCatalogue();
            cat.Add(new MachineCatalogueEntry
            {
                Id = "tiki100",
                DisplayName = "Tiki-100",
                AssemblyPath = @"C:\fake\tiki100.dll",
                MachineTypeFullName = "Fake.tiki100",
                FilesPresent = true,
            });
            FakeSession session = new FakeSession();
            RunControl run = new RunControl();
            session.OnAttached += (machine, entry) => run.RunWhileSwitching = run.IsAutoRunning && session.SwitchCount > 0;
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, cat, run));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx, session, run);
        }

        /// <summary>A run control that records the run flag.</summary>
        private sealed class RunControl : IMachineRunControl
        {
            /// <summary>Gets a value indicating whether the machine runs.</summary>
            public bool IsAutoRunning { get; private set; }

            /// <summary>Gets or sets whether the run flag was on when a switched machine was attached.</summary>
            public bool RunWhileSwitching { get; set; }

            /// <summary>Sets the run flag.</summary>
            /// <param name="enabled">The new value.</param>
            public void SetAutoRun(bool enabled)
            {
                IsAutoRunning = enabled;
            }
        }
    }
}
