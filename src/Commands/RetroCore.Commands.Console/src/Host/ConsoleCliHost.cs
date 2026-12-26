//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Console.Host
{
    /// <summary>
    /// REPL loop driver. Prints a prompt, reads one line with completion and
    /// history, dispatches it via <see cref="ICommandDispatcher"/>, and
    /// continues until the user sets <see cref="Exit"/> or hits EOF.
    /// </summary>
    public sealed class ConsoleCliHost
    {
        private readonly ICommandDispatcher _dispatcher;
        private readonly ICommandContext _ctx;
        private readonly ConsoleHistoryBuffer _history;
        private readonly ConsoleLineReader _reader;

        /// <summary>Construct a host.</summary>
        /// <param name="dispatcher">Command dispatcher.</param>
        /// <param name="ctx">Context passed to every invocation.</param>
        /// <param name="historyCapacity">Number of history entries retained.</param>
        public ConsoleCliHost(ICommandDispatcher dispatcher, ICommandContext ctx, int historyCapacity = 200)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            _ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
            _history = new ConsoleHistoryBuffer(historyCapacity);
            _reader = new ConsoleLineReader(_history, CompletionCallback);
        }

        /// <summary>When set to <see langword="true"/>, <see cref="Run"/> returns on the next iteration.</summary>
        public bool Exit { get; set; }

        /// <summary>Prompt string shown before each line.</summary>
        public string Prompt { get; set; } = "> ";

        /// <summary>History buffer — inspect for tests or custom adapters.</summary>
        public ConsoleHistoryBuffer History => _history;

        /// <summary>
        /// Run the REPL until EOF or <see cref="Exit"/> is set.
        /// </summary>
        public void Run()
        {
            while (!Exit)
            {
                string? line = _reader.ReadLine(Prompt);
                if (line == null) break;           // EOF (piped stdin)
                if (string.IsNullOrWhiteSpace(line)) continue;

                ICommandResult result = _dispatcher.InvokeText(line, _ctx);
                HandleResult(result);
            }
        }

        private void HandleResult(ICommandResult result)
        {
            if (result.Success) return;
            if (!string.IsNullOrEmpty(result.ErrorMessage))
            {
                _ctx.Output.WriteError(result.ErrorMessage!);
            }
            else
            {
                _ctx.Output.WriteError(result.Kind.ToString());
            }
        }

        private IReadOnlyList<CompletionItem> CompletionCallback(string line, int caret)
        {
            return _dispatcher.GetCompletions(line, caret, _ctx);
        }
    }
}
