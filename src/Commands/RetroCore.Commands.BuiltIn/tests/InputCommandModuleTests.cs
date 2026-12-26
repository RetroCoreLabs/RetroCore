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
    public sealed class InputCommandModuleTests
    {
        private static (CommandDispatcher, RecordingContext, InputModeState) Setup()
        {
            InputModeState state = new InputModeState();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new InputCommandModule(state));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx, state);
        }

        private static (CommandDispatcher, RecordingContext) SetupDegraded()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new InputCommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx);
        }

        [Test]
        public void Default_State_Is_Text_Mode()
        {
            InputModeState s = new InputModeState();
            Assert.That(s.TextInputEnabled, Is.True);
            Assert.That(s.ModeLabel, Is.EqualTo("text"));
        }

        [Test]
        public void Mode_Label_Reflects_Toggle()
        {
            InputModeState s = new InputModeState();
            s.TextInputEnabled = false;
            Assert.That(s.ModeLabel, Is.EqualTo("matrix"));
        }

        [Test]
        public void Set_Text_Mode()
        {
            (CommandDispatcher d, RecordingContext ctx, InputModeState state) = Setup();
            state.TextInputEnabled = false;

            ICommandResult r = d.InvokeText("input.mode text", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(state.TextInputEnabled, Is.True);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("text"));
        }

        [Test]
        public void Set_Matrix_Mode()
        {
            (CommandDispatcher d, RecordingContext ctx, InputModeState state) = Setup();

            ICommandResult r = d.InvokeText("input.mode matrix", ctx);

            Assert.That(r.Success, Is.True);
            Assert.That(state.TextInputEnabled, Is.False);
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("matrix"));
        }

        [Test]
        public void Set_Mode_Is_Case_Insensitive()
        {
            (CommandDispatcher d, RecordingContext ctx, InputModeState state) = Setup();

            d.InvokeText("input.mode MATRIX", ctx);
            Assert.That(state.TextInputEnabled, Is.False);

            d.InvokeText("input.mode TeXt", ctx);
            Assert.That(state.TextInputEnabled, Is.True);
        }

        [Test]
        public void Set_Unknown_Mode_Errors_Without_Changing_State()
        {
            (CommandDispatcher d, RecordingContext ctx, InputModeState state) = Setup();
            state.TextInputEnabled = true;

            d.InvokeText("input.mode bogus", ctx);

            Assert.That(state.TextInputEnabled, Is.True);
            Assert.That(ctx.Sink.Errors[0], Does.Contain("Unknown mode"));
        }

        [Test]
        public void Status_Reports_Current_Mode()
        {
            (CommandDispatcher d, RecordingContext ctx, InputModeState state) = Setup();
            state.TextInputEnabled = false;
            ctx.Sink.Lines.Clear();

            d.InvokeText("input.status", ctx);

            string joined = string.Join('\n', ctx.Sink.Lines);
            Assert.That(joined, Does.Contain("matrix"));
            Assert.That(joined, Does.Contain("disabled"));
        }

        [Test]
        public void Degraded_SetMode_Errors()
        {
            (CommandDispatcher d, RecordingContext ctx) = SetupDegraded();

            d.InvokeText("input.mode text", ctx);

            Assert.That(ctx.Sink.Errors[0], Does.Contain("does not expose"));
        }

        [Test]
        public void Degraded_Status_Reports_No_Toggle()
        {
            (CommandDispatcher d, RecordingContext ctx) = SetupDegraded();

            d.InvokeText("input.status", ctx);

            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("does not expose"));
        }
    }
}
