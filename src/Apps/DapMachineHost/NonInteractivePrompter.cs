//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Tools.DapMachineHost
{
    /// <summary>
    /// <see cref="ICommandPrompter"/> that never blocks on user input —
    /// returns parameter default values, the default-index choice, and
    /// the default boolean for any prompt. Used in <c>--eval</c> and
    /// <c>--script</c> modes where there's no human at the keyboard.
    /// </summary>
    /// <remarks>
    /// The interactive console host uses <c>ConsoleCommandPrompter</c>
    /// (reads stdin) instead. This prompter is for unattended sessions.
    /// </remarks>
    internal sealed class NonInteractivePrompter : ICommandPrompter
    {
        public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx)
            => parameter.DefaultValue;

        public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
            => defaultIndex;

        public bool Confirm(string question, bool defaultAnswer)
            => defaultAnswer;
    }
}
