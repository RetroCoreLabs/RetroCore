//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Console.Host;
using NUnit.Framework;

namespace RetroCore.Commands.Console.Tests
{
    [TestFixture]
    public sealed class ConsoleCliHostExitTests
    {
        // Regression for demo bug:
        //   `exit` printed "Goodbye." but the REPL loop kept blocking on ReadLine
        //   because CoreCommandModule.Exit set a local flag in Program.cs while
        //   ConsoleCliHost.Run reads its own Exit property. The host must
        //   observe Exit flip and drop out of its loop on the next iteration.
        [Test]
        public void Host_Exits_When_Exit_Property_Set()
        {
            using StringReader reader = new StringReader("should-not-be-read\n");
            TextReader originalIn = System.Console.In;
            System.Console.SetIn(reader);
            try
            {
                CountingDispatcher dispatcher = new CountingDispatcher();
                FakeContext ctx = new FakeContext();
                ConsoleCliHost host = new ConsoleCliHost(dispatcher, ctx) { Prompt = "test> " };

                // Flip Exit BEFORE Run starts; ReadLine would otherwise block waiting.
                host.Exit = true;

                host.Run();

                Assert.That(dispatcher.InvokeCount, Is.EqualTo(0), "No commands should have run");
            }
            finally { System.Console.SetIn(originalIn); }
        }

        private sealed class CountingDispatcher : ICommandDispatcher
        {
            public int InvokeCount;
            public ICommandResult Invoke(ICommandInvocation invocation, ICommandContext ctx)
                { InvokeCount++; return CommandResult.Ok(); }
            public ICommandResult InvokeText(string line, ICommandContext ctx)
                { InvokeCount++; return CommandResult.Ok(); }
            public IReadOnlyList<CompletionItem> GetCompletions(string line, int caret, ICommandContext ctx)
                => Array.Empty<CompletionItem>();
            public ICommandResolution Resolve(string commandPath, ICommandContext ctx)
                => new FakeResolution();
            public IReadOnlyList<ICommandDescriptor> GetActiveCommands(ICommandContext ctx)
                => Array.Empty<ICommandDescriptor>();

            private sealed class FakeResolution : ICommandResolution
            {
                public ICommandDescriptor? Descriptor => null;
                public bool IsActive => false;
                public string? InactiveReason => null;
                public IReadOnlyList<string> Suggestions => Array.Empty<string>();
            }
        }

        private sealed class FakeContext : ICommandContext
        {
            public object? Host => null;
            public ICommandOutputSink Output { get; } = new NullSink();
            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();
            public IServiceProvider Services { get; } = new NullServices();
            public bool IsOnMachineThread => true;
            public event ContextChanged? HostChanged;
            public void InvokeOnMachineThread(MachineThreadAction action) => action();
            public void NoopWarn() => HostChanged?.Invoke(null, this);

            private sealed class NullSink : ICommandOutputSink
            {
                public void WriteText(string text) { }
                public void WriteLine(string line) { }
                public void WriteError(string message) { }
                public void WriteTable(ITableModel table) { }
                public void WriteTree(ITreeModel tree) { }
                public void WriteProgress(IProgressModel progress) { }
            }
            private sealed class NullServices : IServiceProvider { public object? GetService(Type serviceType) => null; }
        }
    }
}
