//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    [TestFixture]
    public sealed class DisplayCommandModuleTests
    {
        private static MachineCatalogueEntry Entry(string id)
            => new MachineCatalogueEntry
            {
                Id = id,
                DisplayName = id,
                AssemblyPath = @"C:\fake\" + id + ".dll",
                MachineTypeFullName = "Fake." + id,
                FilesPresent = true,
            };

        private static (CommandDispatcher, RecordingContext, FakeSurface, FakeSession) Setup(bool surfaceAvailable = true)
        {
            FakeSession session = new FakeSession();
            FakeCatalogue catalogue = new FakeCatalogue();
            FakeSurface surface = new FakeSurface { Availability = surfaceAvailable };

            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, catalogue));
            registry.AddModule(new DisplayCommandModule(surface, session));

            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);

            catalogue.Add(Entry("tiki100"));
            return (dispatcher, ctx, surface, session);
        }

        [Test]
        public void Open_When_Surface_Unavailable_Errors_And_Does_Not_Call_Surface()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSurface surface, FakeSession session) = Setup(surfaceAvailable: false);
            d.InvokeText("machine.start tiki100", ctx);
            ctx.Sink.Lines.Clear();

            d.InvokeText("display.open", ctx);

            Assert.That(surface.OpenCount, Is.EqualTo(0));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No display surface available"));
            _ = session;
        }

        [Test]
        public void Open_Without_Machine_Errors()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSurface surface, _) = Setup();

            d.InvokeText("display.open", ctx);

            Assert.That(surface.OpenCount, Is.EqualTo(0));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("No machine attached"));
        }

        [Test]
        public void Open_With_Machine_And_Surface_Calls_Open()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSurface surface, _) = Setup();
            d.InvokeText("machine.start tiki100", ctx);
            ctx.Sink.Lines.Clear();

            d.InvokeText("display.open", ctx);

            Assert.That(surface.OpenCount, Is.EqualTo(1));
            Assert.That(surface.IsOpen, Is.True);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("Display surface opened"));
        }

        [Test]
        public void Open_Exception_Surfaces_As_Error()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSurface surface, _) = Setup();
            d.InvokeText("machine.start tiki100", ctx);
            ctx.Sink.Errors.Clear();
            surface.OpenThrows = new InvalidOperationException("kaboom");

            d.InvokeText("display.open", ctx);

            Assert.That(ctx.Sink.Errors[0], Does.Contain("display.open failed").And.Contains("kaboom"));
        }

        [Test]
        public void Close_When_Not_Open_Is_Noop()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSurface surface, _) = Setup();

            d.InvokeText("display.close", ctx);

            Assert.That(surface.CloseCount, Is.EqualTo(0));
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("already closed"));
        }

        [Test]
        public void Close_When_Open_Closes_And_Confirms()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSurface surface, _) = Setup();
            d.InvokeText("machine.start tiki100", ctx);
            d.InvokeText("display.open", ctx);
            ctx.Sink.Lines.Clear();

            d.InvokeText("display.close", ctx);

            Assert.That(surface.CloseCount, Is.EqualTo(1));
            Assert.That(surface.IsOpen, Is.False);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("Display surface closed"));
        }

        [Test]
        public void Status_Emits_Detail_Table_With_All_Fields()
        {
            (CommandDispatcher d, RecordingContext ctx, _, _) = Setup();

            ICommandResult r = d.InvokeText("display.status", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(ctx.Sink.Tables, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Tables[0].RowCount, Is.EqualTo(4));
        }
    }
}
