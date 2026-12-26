//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Help;
using Spectre.Console;

namespace RetroCore.Commands.Console.Spectre
{
    /// <summary>
    /// Interactive help browser. Categories → commands → detail, using
    /// Spectre <c>SelectionPrompt</c> for navigation. Implements
    /// <see cref="IInteractiveHelp"/> so the built-in <c>help</c> command
    /// can call it without referencing the Spectre package.
    /// </summary>
    public sealed class InteractiveHelpBrowser : IInteractiveHelp
    {
        private readonly HelpIndex _index;
        private readonly HelpRenderer _renderer;
        private readonly IAnsiConsole _console;

        /// <summary>Construct a browser.</summary>
        /// <param name="index">Help index.</param>
        /// <param name="renderer">Plain-text renderer for redirected output.</param>
        /// <param name="console">Optional Spectre console.</param>
        public InteractiveHelpBrowser(HelpIndex index, HelpRenderer renderer, IAnsiConsole? console = null)
        {
            _index = index ?? throw new ArgumentNullException(nameof(index));
            _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
            _console = console ?? AnsiConsole.Console;
        }

        /// <inheritdoc/>
        public bool IsAvailable => _console.Profile.Capabilities.Interactive
            && !System.Console.IsOutputRedirected;

        /// <inheritdoc/>
        public ICommandDescriptor? ShowOverview() => Show();

        /// <inheritdoc/>
        public void ShowCommand(ICommandDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            ShowCommandDetail(descriptor);
        }

        /// <summary>
        /// Open the browser. Returns the chosen <see cref="ICommandDescriptor"/>
        /// when the user picks one, or <see langword="null"/> if they exit.
        /// </summary>
        public ICommandDescriptor? Show()
        {
            if (!IsAvailable)
            {
                _console.WriteLine(_renderer.RenderOverview());
                return null;
            }

            while (true)
            {
                Dictionary<string, List<ICommandDescriptor>> byCategory = _index.GroupByCategory();
                if (byCategory.Count == 0)
                {
                    _console.MarkupLine("[yellow]No active commands.[/]");
                    return null;
                }

                List<string> catKeys = new List<string>(byCategory.Keys);
                catKeys.Sort(StringComparer.OrdinalIgnoreCase);
                catKeys.Add("<exit>");

                SelectionPrompt<string> catPrompt = new SelectionPrompt<string>()
                    .Title("[bold]Available command categories[/]")
                    .PageSize(Math.Max(3, Math.Min(catKeys.Count, 12)));
                for (int i = 0; i < catKeys.Count; i++) catPrompt.AddChoice(catKeys[i]);

                string chosenCat = catPrompt.Show(_console);
                if (chosenCat == "<exit>") return null;

                List<ICommandDescriptor> commands = byCategory[chosenCat];
                commands.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));

                ICommandDescriptor? picked = BrowseCommandsInCategory(chosenCat, commands);
                if (picked != null) return picked;
                // else loop back to category view
            }
        }

        private ICommandDescriptor? BrowseCommandsInCategory(string category, List<ICommandDescriptor> commands)
        {
            List<string> entries = new List<string>(commands.Count + 1);
            for (int i = 0; i < commands.Count; i++)
            {
                entries.Add(commands[i].Path);
            }
            entries.Add("<back>");

            SelectionPrompt<string> prompt = new SelectionPrompt<string>()
                .Title("[bold]" + Markup.Escape(category) + "[/]")
                .PageSize(Math.Max(3, Math.Min(entries.Count, 15)));
            for (int i = 0; i < entries.Count; i++) prompt.AddChoice(entries[i]);

            string chosen = prompt.Show(_console);
            if (chosen == "<back>") return null;

            for (int i = 0; i < commands.Count; i++)
            {
                if (string.Equals(commands[i].Path, chosen, StringComparison.Ordinal))
                {
                    ShowCommandDetail(commands[i]);
                    return commands[i];
                }
            }
            return null;
        }

        private void ShowCommandDetail(ICommandDescriptor c)
        {
            // HelpRenderer emits plain text that frequently contains literal
            // '[' / ']' characters — "Usage: echo [text]", "[optional]",
            // "[required]" — which Spectre's Markup parser interprets as
            // style tags and throws on. Use Text (no markup parsing) for the
            // body; the header keeps markup because we build it safely here.
            string header = "[bold]" + Markup.Escape(c.Path) + "[/]";
            Panel panel = new Panel(new Text(_renderer.RenderCommand(c)))
            {
                Header = new PanelHeader(header),
                Border = BoxBorder.Rounded,
            };
            _console.Write(panel);
        }
    }
}
