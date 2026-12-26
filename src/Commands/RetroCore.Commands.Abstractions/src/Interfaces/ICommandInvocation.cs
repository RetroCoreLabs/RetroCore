//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Structured representation of one command invocation. Produced by the
    /// text parser when a user types a command, or built directly by a UI
    /// when the user clicks a menu or fills a form. Both paths converge on
    /// the same <see cref="ICommandDispatcher.Invoke"/>.
    /// </summary>
    public interface ICommandInvocation
    {
        /// <summary>Dotted command path to invoke (e.g. <c>mount.list</c>).</summary>
        string CommandPath { get; }

        /// <summary>
        /// Positional argument values. Index matches
        /// <see cref="IParameterDescriptor.Position"/>. Entries may be
        /// <see langword="null"/> if the caller wants the default applied.
        /// </summary>
        IReadOnlyList<object?> Arguments { get; }

        /// <summary>
        /// Option values keyed by option name (without leading dashes).
        /// Missing keys fall back to
        /// <see cref="IOptionDescriptor.DefaultValue"/>.
        /// </summary>
        IReadOnlyDictionary<string, object?> Options { get; }

        /// <summary>Where this invocation originated.</summary>
        CommandInvocationSource Source { get; }
    }
}
