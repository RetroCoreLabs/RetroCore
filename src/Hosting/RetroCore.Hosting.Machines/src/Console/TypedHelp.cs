//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Help;
using RetroCore.Commands.History;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Shows the help menu for a <c>help</c> that a person typed, and lets every other one be answered in text.
    /// </summary>
    /// <remarks>
    /// A script, a console rule or a program on the MCP port may also run <c>help</c>. Nobody would answer a
    /// menu there, so the menu is shown only for the line the program ran through <see cref="RunTyped"/>, on
    /// the thread that runs it.
    /// </remarks>
    public sealed class TypedHelp : IInteractiveHelp
    {
        private readonly MenuShower _show;
        private readonly bool _alsoForOneCommand;
        private int _typedOn;

        /// <summary>
        /// Shows the menu.
        /// </summary>
        /// <param name="menu">The menu, on the page it shall start with.</param>
        /// <returns>The command the person wants on the command line, or null.</returns>
        public delegate ICommandDescriptor? MenuShower(HelpMenu menu);

        /// <summary>
        /// Runs a command line.
        /// </summary>
        /// <param name="line">The line.</param>
        public delegate void LineRunner(string line);

        /// <summary>
        /// Initializes a new instance of the <see cref="TypedHelp"/> class.
        /// </summary>
        /// <param name="show">Shows the menu in this program's way.</param>
        /// <param name="alsoForOneCommand">
        /// True when <c>help device.boot</c> opens the menu too, on that command; false when it prints the text.
        /// </param>
        public TypedHelp(MenuShower show, bool alsoForOneCommand)
        {
            _alsoForOneCommand = alsoForOneCommand;
            _show = show ?? throw new ArgumentNullException(nameof(show));
        }

        /// <summary>
        /// Gets or sets the commands the menu shows. Set once the command stack is built.
        /// </summary>
        public HelpIndex? Index { get; set; }

        /// <summary>
        /// Gets or sets where the typed lines are kept for the <c>history</c> command. Set once the command
        /// stack is built; null keeps none.
        /// </summary>
        public TypedCommandHistory? History { get; set; }

        /// <inheritdoc/>
        public bool IsAvailable => Index != null && _typedOn == Environment.CurrentManagedThreadId;

        /// <summary>
        /// Runs a line a person typed and keeps it in <see cref="History"/>. When it asks for help, the help
        /// comes as a menu.
        /// </summary>
        /// <param name="line">The line.</param>
        /// <param name="run">Runs it.</param>
        public void RunTyped(string line, LineRunner run)
        {
            ArgumentNullException.ThrowIfNull(line);
            ArgumentNullException.ThrowIfNull(run);
            History?.Add(line);
            if (!AsksForHelp(line))
            {
                run(line);
                return;
            }

            _typedOn = Environment.CurrentManagedThreadId;
            try
            {
                run(line);
            }
            finally
            {
                _typedOn = 0;
            }
        }

        /// <inheritdoc/>
        public ICommandDescriptor? ShowOverview()
        {
            return _show(new HelpMenu(Index!));
        }

        /// <inheritdoc/>
        public void ShowCommand(ICommandDescriptor descriptor)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            HelpMenu menu = new HelpMenu(Index!);
            if (menu.ShowCommand(descriptor.Path)) _show(menu);
        }

        private bool AsksForHelp(string line)
        {
            string text = line.Trim();
            return text.StartsWith("help", StringComparison.OrdinalIgnoreCase) && (text.Length == 4 || (_alsoForOneCommand && text[4] == ' '));
        }
    }
}
