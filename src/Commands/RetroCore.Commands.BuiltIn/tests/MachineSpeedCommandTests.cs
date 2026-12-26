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
    /// <c>machine.speed</c>: shows and switches the host's run speed through the run control.
    /// </summary>
    [TestFixture]
    public sealed class MachineSpeedCommandTests
    {
        [Test]
        public void Full_And_Normal_Switch_The_Host()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSpeedControl speed) = Setup();

            Assert.That(d.InvokeText("machine.speed full", ctx).Success, Is.True);
            Assert.That(speed.IsFullSpeed, Is.True);

            Assert.That(d.InvokeText("machine.speed normal", ctx).Success, Is.True);
            Assert.That(speed.IsFullSpeed, Is.False);
            Assert.That(ctx.Sink.Errors, Is.Empty);
        }

        [Test]
        public void No_Argument_Shows_The_Current_Speed()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSpeedControl speed) = Setup();
            speed.SetFullSpeed(true);

            d.InvokeText("machine.speed", ctx);

            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("Speed: full"));
            Assert.That(speed.IsFullSpeed, Is.True, "showing the speed must not change it");
        }

        [Test]
        public void An_Unknown_Word_Is_An_Error_And_Changes_Nothing()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSpeedControl speed) = Setup();

            d.InvokeText("machine.speed turbo", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(speed.IsFullSpeed, Is.False);
        }

        [Test]
        public void A_Percentage_Sets_The_Speed_And_Shows_The_Clock_It_Gives()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSpeedControl speed) = Setup();
            speed.SetFullSpeed(true);

            Assert.That(d.InvokeText("machine.speed 150", ctx).Success, Is.True);

            Assert.That(speed.SpeedPercent, Is.EqualTo(150));
            Assert.That(speed.IsFullSpeed, Is.False, "a percentage means paced, so it switches full speed off");
            string text = string.Join('\n', ctx.Sink.Lines);
            Assert.That(text, Does.Contain("150 %"));
            Assert.That(text, Does.Contain("rated 2.000 MHz"));
            Assert.That(text, Does.Contain("running at 3.000 MHz"));
            Assert.That(ctx.Sink.Errors, Is.Empty);
        }

        [Test]
        public void A_Percent_Sign_Is_Accepted()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSpeedControl speed) = Setup();

            d.InvokeText("machine.speed 50%", ctx);

            Assert.That(speed.SpeedPercent, Is.EqualTo(50));
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("running at 1.000 MHz"));
        }

        [Test]
        public void Normal_Goes_Back_To_100_Percent()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSpeedControl speed) = Setup();
            d.InvokeText("machine.speed 300", ctx);

            d.InvokeText("machine.speed normal", ctx);

            Assert.That(speed.SpeedPercent, Is.EqualTo(100));
            Assert.That(speed.IsFullSpeed, Is.False);
        }

        [Test]
        public void A_Percentage_Outside_The_Range_Is_Held_And_Reported()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSpeedControl speed) = Setup();

            d.InvokeText("machine.speed 5000", ctx);

            Assert.That(speed.SpeedPercent, Is.EqualTo(1000));
            Assert.That(string.Join('\n', ctx.Sink.Lines), Does.Contain("using 1000 %"));
        }

        [Test]
        public void Zero_Is_An_Error_And_Changes_Nothing()
        {
            (CommandDispatcher d, RecordingContext ctx, FakeSpeedControl speed) = Setup();

            d.InvokeText("machine.speed 0", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(speed.SpeedPercent, Is.EqualTo(100));
        }

        [Test]
        public void A_Host_Without_A_Speed_Setting_Says_So()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(new FakeSession(), new FakeCatalogue(), new RunOnlyControl()));
            CommandDispatcher d = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);

            d.InvokeText("machine.speed full", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("no speed setting"));
        }

        private static (CommandDispatcher, RecordingContext, FakeSpeedControl) Setup()
        {
            FakeSpeedControl speed = new FakeSpeedControl();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(new FakeSession(), new FakeCatalogue(), speed));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx, speed);
        }

        /// <summary>A run control that also carries the speed switch, as both hosts' do.</summary>
        private sealed class FakeSpeedControl : IMachineRunControl, IMachineSpeedControl
        {
            public bool IsAutoRunning { get; private set; } = true;

            public bool IsFullSpeed { get; private set; }

            public int SpeedPercent { get; private set; } = 100;

            /// <summary>A 2 MHz machine, so the clock a percentage gives is easy to check.</summary>
            public double RatedClockHz => 2_000_000.0;

            public void SetSpeedPercent(int percent)
            {
                // The same range both real hosts hold the setting to.
                SpeedPercent = percent < 10 ? 10 : (percent > 1000 ? 1000 : percent);
            }

            public void SetAutoRun(bool enabled)
            {
                IsAutoRunning = enabled;
            }

            public void SetFullSpeed(bool fullSpeed)
            {
                IsFullSpeed = fullSpeed;
            }
        }

        /// <summary>A run control with no speed switch.</summary>
        private sealed class RunOnlyControl : IMachineRunControl
        {
            public bool IsAutoRunning { get; private set; } = true;

            public void SetAutoRun(bool enabled)
            {
                IsAutoRunning = enabled;
            }
        }
    }
}
