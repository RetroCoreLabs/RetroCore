//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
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

        [Test]
        public void LogId_PutsTheTextInCapitalsInFrontOfEveryLogLine_AndOffTakesItAway()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            Logger.LogLevel levelBefore = Logger.GetLogLevel();
            Logger.LogDestination destinationBefore = Logger.GetDestination();
            LineKeeper keeper = new LineKeeper();
            System.Diagnostics.Trace.Listeners.Add(keeper);
            try
            {
                Logger.SetLogLevel(Logger.LogLevel.Information);
                Logger.SetDestination(Logger.LogDestination.Trace);

                d.InvokeText("log.id d103", ctx);
                Assert.That(ctx.Sink.Lines[ctx.Sink.Lines.Count - 1], Is.EqualTo("Log ID: D103"));
                Logger.Log("log id test line", Logger.LogLevel.Error);

                string? logged = keeper.LineWith("log id test line");
                Assert.That(logged, Is.Not.Null);
                Assert.That(logged, Does.StartWith("[ID:D103] ["));

                d.InvokeText("log.id", ctx);
                Assert.That(ctx.Sink.Errors, Is.Not.Empty, "no text is an error");

                d.InvokeText("log.id off", ctx);
                Logger.Log("line without an id", Logger.LogLevel.Error);
                Assert.That(keeper.LineWith("line without an id"), Is.Not.Null.And.Not.Contain("[ID:"));
            }
            finally
            {
                System.Diagnostics.Trace.Listeners.Remove(keeper);
                Logger.SetLogID(string.Empty);
                Logger.SetLogLevel(levelBefore);
                Logger.SetDestination(destinationBefore);
            }
        }

        // Keeps the lines written to the trace output.
        private sealed class LineKeeper : System.Diagnostics.TraceListener
        {
            private readonly object _lock = new object();
            private readonly List<string> _lines = new List<string>();

            public string? LineWith(string part)
            {
                lock (_lock)
                {
                    for (int i = 0; i < _lines.Count; i++)
                    {
                        if (_lines[i].Contains(part, StringComparison.Ordinal)) return _lines[i];
                    }

                    return null;
                }
            }

            public override void Write(string? message)
            {
            }

            public override void WriteLine(string? message)
            {
                lock (_lock)
                {
                    _lines.Add(message ?? string.Empty);
                }
            }
        }
    }
}
