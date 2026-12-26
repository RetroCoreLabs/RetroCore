//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;

namespace RetroCore.Commands.Scripting.Tests
{
    [CommandModule(Name = "t", Description = "Test module")]
    internal sealed class RecordingTestModule
    {
        public readonly List<string> Calls = new List<string>();

        [Command("record", Description = "Record a call")]
        public void Record([Arg(Name = "tag")] string tag, ICommandContext ctx)
        {
            Calls.Add(tag);
            ctx.Output.WriteLine("record:" + tag);
        }

        [Command("fail", Description = "Fail with a message")]
        public ICommandResult Fail()
        {
            return CommandResult.Error("deliberate failure");
        }
    }

    internal sealed class RecordingContext : ICommandContext
    {
        public RecordingContext()
        {
            Sink = new RecordingSink();
            State = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }

        public object? Host { get; set; }
        public ICommandOutputSink Output => Sink;
        public RecordingSink Sink { get; }
        public IDictionary<string, object?> State { get; }
        public IServiceProvider Services { get; } = new NullServices();
        public bool IsOnMachineThread => true;
        public event ContextChanged? HostChanged;
        public void InvokeOnMachineThread(MachineThreadAction action) => action();
        public void RaiseHostChanged() => HostChanged?.Invoke(null, this);

        private sealed class NullServices : IServiceProvider { public object? GetService(Type serviceType) => null; }
    }

    internal sealed class RecordingSink : ICommandOutputSink
    {
        public readonly List<string> Lines = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public void WriteText(string text) => Lines.Add(text);
        public void WriteLine(string line) => Lines.Add(line);
        public void WriteError(string message) => Errors.Add(message);
        public void WriteTable(ITableModel table) { }
        public void WriteTree(ITreeModel tree) { }
        public void WriteProgress(IProgressModel progress) { }
    }

    internal sealed class ScriptedPrompter : ICommandPrompter
    {
        public int ChooseDefaultIndex = 0;
        public List<string> ChoseFrom = new List<string>();

        public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;

        // Answers to give in order (null = Esc, leave the menu); when it runs out, the default.
        public Queue<int?> Answers = new Queue<int?>();
        public List<string> Titles = new List<string>();
        public List<int> Defaults = new List<int>();

        public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
        {
            for (int i = 0; i < options.Count; i++) ChoseFrom.Add(options[i]);
            Titles.Add(title);
            Defaults.Add(defaultIndex);
            return Answers.Count > 0 ? Answers.Dequeue() : defaultIndex;
        }

        public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => null;
    }

    internal static class Setup
    {
        public static (RecordingTestModule module, Interpreter.ScriptHost host, RecordingContext ctx, ScriptedPrompter prompter)
            Build()
        {
            RecordingTestModule module = new RecordingTestModule();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(module);
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            ScriptedPrompter prompter = new ScriptedPrompter();
            Interpreter.ScriptHost host = new Interpreter.ScriptHost(dispatcher, prompter);
            return (module, host, ctx, prompter);
        }
    }
}
