//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Commands.Abstractions;

namespace RetroCore.Desktop.Hosting
{
    /// <summary>
    /// Non-interactive command prompter for the GUI, where commands never block to read input.
    /// </summary>
    /// <remarks>
    /// A desktop GUI cannot synchronously block the command thread waiting for a modal answer the
    /// way a terminal REPL does, so this prompter returns parameter defaults, the menu default
    /// index, and the supplied default for confirmations. Interactive parameter collection is the
    /// job of the per-command Avalonia forms (a later phase); until then, commands that need a
    /// value should be invoked with explicit arguments from the console or a menu action.
    /// </remarks>
    public sealed class NullPrompter : ICommandPrompter
    {
        /// <summary>
        /// Returns the parameter's default value without prompting.
        /// </summary>
        /// <param name="parameter">
        /// Descriptor of the argument being collected.
        /// </param>
        /// <param name="ctx">
        /// Current command context.
        /// </param>
        /// <returns>
        /// The parameter's <see cref="IParameterDescriptor.DefaultValue"/>.
        /// </returns>
        public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx)
        {
            return parameter.DefaultValue;
        }

        /// <summary>
        /// Returns the default menu index without presenting a menu.
        /// </summary>
        /// <param name="title">
        /// Menu title (unused).
        /// </param>
        /// <param name="options">
        /// Menu choice labels (unused).
        /// </param>
        /// <param name="defaultIndex">
        /// The index to return.
        /// </param>
        /// <param name="timeout">
        /// Optional timeout (unused).
        /// </param>
        /// <returns>
        /// The supplied <paramref name="defaultIndex"/>.
        /// </returns>
        public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
        {
            return defaultIndex;
        }

        /// <summary>
        /// Returns the supplied default answer without asking.
        /// </summary>
        /// <param name="question">
        /// The question text (unused).
        /// </param>
        /// <param name="defaultAnswer">
        /// The answer to return.
        /// </param>
        /// <returns>
        /// The supplied <paramref name="defaultAnswer"/>.
        /// </returns>
        public bool Confirm(string question, bool defaultAnswer)
        {
            return defaultAnswer;
        }
    }
}
