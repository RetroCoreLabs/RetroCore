//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Common;
using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The <c>log.*</c> commands: they work with no debugger connection, send to several places
    /// at once, and never take an open log window's lines away.
    /// </summary>
    [TestFixture]
    public sealed class LogCommandModuleTests
    {
        private static (CommandDispatcher, RecordingContext) Setup()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new LogCommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx);
        }

        [Test]
        public void LogOn_AddsTheConsole_LogOffRemovesIt()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            var originalDest = Logger.GetDestination();
            try
            {
                Logger.SetDestination(Logger.LogDestination.Disabled);
                d.InvokeText("log.on", ctx);
                Assert.That(Logger.GetDestination(),
                    Is.EqualTo(Logger.LogDestination.Console));

                d.InvokeText("log.off", ctx);
                Assert.That(Logger.GetDestination(),
                    Is.EqualTo(Logger.LogDestination.Disabled));
            }
            finally
            {
                Logger.SetDestination(originalDest);
            }
        }

        [Test]
        public void LogDest_SendsToSeveralPlaces_AndLogOffKeepsAnOpenWindow()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            var originalDest = Logger.GetDestination();
            try
            {
                // A log window is open: the event channel is on.
                Logger.SetDestination(Logger.LogDestination.Event);

                d.InvokeText("log.dest console,trace", ctx);
                Assert.That(Logger.GetDestination(),
                    Is.EqualTo(Logger.LogDestination.Console
                        | Logger.LogDestination.Trace
                        | Logger.LogDestination.Event),
                    "Both places must be on, and the open window must keep its lines.");

                d.InvokeText("log.off", ctx);
                Assert.That(Logger.GetDestination(),
                    Is.EqualTo(Logger.LogDestination.Event),
                    "log.off silences the outside places, not the open window.");
            }
            finally
            {
                Logger.SetDestination(originalDest);
            }
        }

        [Test]
        public void LogDest_UnknownName_IsAnError_AndChangesNothing()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            var originalDest = Logger.GetDestination();
            try
            {
                Logger.SetDestination(Logger.LogDestination.Console);
                d.InvokeText("log.dest console,printer", ctx);
                Assert.That(Logger.GetDestination(),
                    Is.EqualTo(Logger.LogDestination.Console));
                Assert.That(ctx.Sink.Errors, Is.Not.Empty);
            }
            finally
            {
                Logger.SetDestination(originalDest);
            }
        }

        [Test]
        public void LogLevel_TakesANameOrANumber()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            Logger.LogLevel before = Logger.GetLogLevel();
            try
            {
                d.InvokeText("log.level warning", ctx);
                Assert.That(Logger.GetLogLevel(), Is.EqualTo(Logger.LogLevel.Warning));

                d.InvokeText("log.level 1", ctx);
                Assert.That(Logger.GetLogLevel(), Is.EqualTo(Logger.LogLevel.CPU));

                d.InvokeText("log.level loud", ctx);
                Assert.That(Logger.GetLogLevel(), Is.EqualTo(Logger.LogLevel.CPU), "an unknown level changes nothing");
                Assert.That(ctx.Sink.Errors, Is.Not.Empty);
            }
            finally
            {
                Logger.SetLogLevel(before);
            }
        }
    }
}
