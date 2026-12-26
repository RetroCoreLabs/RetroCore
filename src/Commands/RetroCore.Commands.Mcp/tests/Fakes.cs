//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Mcp.Tests
{
    /// <summary>Runs one command line against a context; lets a test script the behaviour.</summary>
    internal delegate ICommandResult FakeInvokeTextHandler(string line, ICommandContext ctx);

    /// <summary>Minimal <see cref="ICommandDispatcher"/> double for bridge tests.</summary>
    internal sealed class FakeDispatcher : ICommandDispatcher
    {
        private readonly FakeInvokeTextHandler _invokeText;
        private readonly List<ICommandDescriptor> _commands;

        public FakeDispatcher(FakeInvokeTextHandler invokeText, List<ICommandDescriptor>? commands = null)
        {
            _invokeText = invokeText;
            _commands = commands ?? new List<ICommandDescriptor>();
        }

        public ICommandResult Invoke(ICommandInvocation invocation, ICommandContext ctx)
            => throw new NotSupportedException();

        public ICommandResult InvokeText(string line, ICommandContext ctx) => _invokeText(line, ctx);

        public IReadOnlyList<CompletionItem> GetCompletions(string line, int caret, ICommandContext ctx)
            => Array.Empty<CompletionItem>();

        public ICommandResolution Resolve(string commandPath, ICommandContext ctx)
            => throw new NotSupportedException();

        public IReadOnlyList<ICommandDescriptor> GetActiveCommands(ICommandContext ctx) => _commands;
    }

    /// <summary>Minimal <see cref="ICommandContext"/> double.</summary>
    internal sealed class FakeContext : ICommandContext
    {
        public FakeContext(ICommandOutputSink output)
        {
            Output = output;
            State = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }

        public object? Host { get; set; }
        public ICommandOutputSink Output { get; }
        public IDictionary<string, object?> State { get; }
        public IServiceProvider Services { get; } = new EmptyServiceProvider();
        public bool IsOnMachineThread => true;
        public event ContextChanged? HostChanged;
        public void InvokeOnMachineThread(MachineThreadAction action) => action();

        // Suppress "event never used" — the contract requires it; a test may raise it.
        internal void RaiseHostChanged() => HostChanged?.Invoke(this, this);

        private sealed class EmptyServiceProvider : IServiceProvider
        {
            public object? GetService(Type serviceType) => null;
        }
    }

    /// <summary>Simple <see cref="ICommandResult"/> double.</summary>
    internal sealed class FakeResult : ICommandResult
    {
        public bool Success { get; init; } = true;
        public int ExitCode { get; init; }
        public string? ErrorMessage { get; init; }
        public Exception? Exception { get; init; }
        public object? ReturnValue { get; init; }
        public CommandResultKind Kind { get; init; } = CommandResultKind.Success;
    }

    /// <summary>Simple <see cref="ICommandDescriptor"/> double.</summary>
    internal sealed class FakeDescriptor : ICommandDescriptor
    {
        public FakeDescriptor(string path, string description)
        {
            Path = path;
            Description = description;
        }

        public string Path { get; }
        public string Description { get; }
        public string? Category => null;
        public string? DetailedHelp { get; init; }
        public IReadOnlyList<string> Aliases { get; init; } = Array.Empty<string>();
        public IReadOnlyList<IParameterDescriptor> Parameters { get; init; } = Array.Empty<IParameterDescriptor>();
        public IReadOnlyList<IOptionDescriptor> Options { get; init; } = Array.Empty<IOptionDescriptor>();
        public string ModuleName => "fake";
        public bool Hidden { get; init; }
        public bool RequiresMachineThread => false;
    }

    /// <summary>Minimal positional-parameter descriptor double.</summary>
    internal sealed class FakeParam : IParameterDescriptor
    {
        public FakeParam(string name, string description, bool required)
        {
            Name = name;
            Description = description;
            Required = required;
        }

        public string Name { get; }
        public string Description { get; }
        public ParameterType Type => default;
        public Type ClrType => typeof(string);
        public int Position => 0;
        public bool Required { get; }
        public object? DefaultValue => null;
        public CompletionProvider? Completions => null;
        public ParameterValidator? Validator => null;
    }

    /// <summary>Minimal named-option descriptor double.</summary>
    internal sealed class FakeOption : IOptionDescriptor
    {
        public FakeOption(string name, string description, bool isFlag, params string[] aliases)
        {
            Name = name;
            Description = description;
            IsFlag = isFlag;
            Aliases = aliases;
        }

        public string Name { get; }
        public IReadOnlyList<string> Aliases { get; }
        public string Description { get; }
        public ParameterType Type => default;
        public Type ClrType => typeof(string);
        public bool Required => false;
        public bool IsFlag { get; }
        public object? DefaultValue => null;
        public CompletionProvider? Completions => null;
        public ParameterValidator? Validator => null;
    }
}
