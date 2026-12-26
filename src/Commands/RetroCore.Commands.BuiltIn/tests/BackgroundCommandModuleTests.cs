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
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    [TestFixture]
    public sealed class BackgroundCommandModuleTests
    {
        private static (CommandDispatcher, RecordingContext, BackgroundVisibilityState) Setup()
        {
            BackgroundVisibilityState state = new BackgroundVisibilityState();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new BackgroundCommandModule(state));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx, state);
        }

        private static (CommandDispatcher, RecordingContext) SetupDegraded()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new BackgroundCommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx);
        }

        [Test]
        public void Default_State_Is_Visible()
        {
            BackgroundVisibilityState s = new BackgroundVisibilityState();
            Assert.That(s.Visible, Is.True);
        }

        [Test]
        public void BgOn_Sets_Visible_True()
        {
            (CommandDispatcher d, RecordingContext ctx, BackgroundVisibilityState state) = Setup();
            state.Visible = false;

            ICommandResult r = d.InvokeText("bg.on", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(state.Visible, Is.True);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("half-visible"));
        }

        [Test]
        public void BgOff_Sets_Visible_False()
        {
            (CommandDispatcher d, RecordingContext ctx, BackgroundVisibilityState state) = Setup();

            ICommandResult r = d.InvokeText("bg.off", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(state.Visible, Is.False);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("hidden"));
        }

        [Test]
        public void BgToggle_Flips_Visible()
        {
            (CommandDispatcher d, RecordingContext ctx, BackgroundVisibilityState state) = Setup();
            Assert.That(state.Visible, Is.True);

            d.InvokeText("bg.toggle", ctx);
            Assert.That(state.Visible, Is.False);

            d.InvokeText("bg.toggle", ctx);
            Assert.That(state.Visible, Is.True);
        }

        [Test]
        public void BgStatus_Reports_Current_State()
        {
            (CommandDispatcher d, RecordingContext ctx, BackgroundVisibilityState state) = Setup();
            state.Visible = false;
            ctx.Sink.Lines.Clear();

            d.InvokeText("bg.status", ctx);

            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("hidden"));
        }

        [Test]
        public void Degraded_BgOn_Errors()
        {
            (CommandDispatcher d, RecordingContext ctx) = SetupDegraded();

            d.InvokeText("bg.on", ctx);

            Assert.That(ctx.Sink.Errors[0], Does.Contain("does not support"));
        }

        [Test]
        public void Degraded_BgOff_Errors()
        {
            (CommandDispatcher d, RecordingContext ctx) = SetupDegraded();

            d.InvokeText("bg.off", ctx);

            Assert.That(ctx.Sink.Errors[0], Does.Contain("does not support"));
        }

        [Test]
        public void Degraded_BgToggle_Errors()
        {
            (CommandDispatcher d, RecordingContext ctx) = SetupDegraded();

            d.InvokeText("bg.toggle", ctx);

            Assert.That(ctx.Sink.Errors[0], Does.Contain("does not support"));
        }

        [Test]
        public void Degraded_BgStatus_Reports_Unsupported()
        {
            (CommandDispatcher d, RecordingContext ctx) = SetupDegraded();

            d.InvokeText("bg.status", ctx);

            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("does not support"));
        }
    }
}
