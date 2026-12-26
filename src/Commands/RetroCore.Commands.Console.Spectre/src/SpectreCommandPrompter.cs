//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using Spectre.Console;

namespace RetroCore.Commands.Console.Spectre
{
    /// <summary>
    /// Spectre.Console <see cref="ICommandPrompter"/> — overlay selection,
    /// styled text prompts, yes/no confirm. Falls back to a plain
    /// <see cref="Console.Prompter.ConsoleCommandPrompter"/> when the
    /// terminal cannot render ANSI.
    /// </summary>
    public sealed class SpectreCommandPrompter : ICommandPrompter
    {
        private readonly IAnsiConsole _console;
        private readonly Console.Prompter.ConsoleCommandPrompter _fallback;
        private readonly bool _interactive;

        /// <summary>Construct a prompter.</summary>
        /// <param name="console">Optional Spectre console.</param>
        public SpectreCommandPrompter(IAnsiConsole? console = null)
        {
            _console = console ?? AnsiConsole.Console;
            _interactive = _console.Profile.Capabilities.Interactive;
            _fallback = new Console.Prompter.ConsoleCommandPrompter();
        }

        /// <inheritdoc/>
        public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx)
        {
            if (!_interactive) return _fallback.Prompt(parameter, ctx);
            if (parameter == null) throw new ArgumentNullException(nameof(parameter));

            string label = Markup.Escape(parameter.Name)
                + (string.IsNullOrEmpty(parameter.Description) ? string.Empty : " [grey](" + Markup.Escape(parameter.Description) + ")[/]");

            if (parameter.ClrType == typeof(bool))
            {
                ConfirmationPrompt cp = new ConfirmationPrompt(label)
                {
                    DefaultValue = parameter.DefaultValue is bool b ? b : true,
                };
                return cp.Show(_console);
            }

            TextPrompt<string> tp = new TextPrompt<string>(label + ":")
            {
                AllowEmpty = !parameter.Required,
            };
            if (parameter.DefaultValue != null)
            {
                tp.DefaultValue(parameter.DefaultValue.ToString() ?? string.Empty);
            }
            return tp.Show(_console);
        }

        /// <inheritdoc/>
        public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
        {
            if (options == null || options.Count == 0) return null;
            if (!_interactive) return _fallback.Choose(title, options, defaultIndex, timeout);

            // Spectre requires PageSize >= 3; clamp small menus so we don't throw.
            int pageSize = Math.Max(3, Math.Min(options.Count, 10));
            SelectionPrompt<int> sp = new SelectionPrompt<int>()
                .Title(string.IsNullOrEmpty(title) ? "Select an option:" : title)
                .PageSize(pageSize)
                .HighlightStyle(new Style(Color.Yellow));

            for (int i = 0; i < options.Count; i++)
            {
                sp.AddChoice(i);
            }
            sp.UseConverter(i => i >= 0 && i < options.Count ? options[i] : i.ToString());

            // Timeout support is limited by SelectionPrompt's blocking API; for
            // short auto-runs we simply show the prompt and block on a key.
            return sp.Show(_console);
        }

        /// <inheritdoc/>
        public bool Confirm(string question, bool defaultAnswer)
        {
            if (!_interactive) return _fallback.Confirm(question, defaultAnswer);
            ConfirmationPrompt cp = new ConfirmationPrompt(Markup.Escape(question ?? string.Empty))
            {
                DefaultValue = defaultAnswer,
            };
            return cp.Show(_console);
        }
    }
}
