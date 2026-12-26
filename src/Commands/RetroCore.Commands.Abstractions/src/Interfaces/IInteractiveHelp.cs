//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Optional service a UI adapter may provide so the built-in
    /// <c>help</c> command can render an interactive, navigable browser
    /// (Spectre selection prompt, Terminal.Gui dialog, Avalonia command
    /// palette, Blazor modal) instead of the flat-text fallback.
    /// </summary>
    /// <remarks>
    /// When the current terminal cannot render an interactive UI (stdout
    /// redirected, dumb terminal, non-ANSI cmd.exe), implementations should
    /// set <see cref="IsAvailable"/> to <see langword="false"/> so
    /// <c>help</c> auto-degrades to the plain-text renderer.
    /// </remarks>
    public interface IInteractiveHelp
    {
        /// <summary>
        /// <see langword="true"/> when the implementation can render an
        /// interactive UI right now. UIs re-evaluate this per invocation so
        /// piped output is detected even after startup.
        /// </summary>
        bool IsAvailable { get; }

        /// <summary>
        /// Show a category-grouped overview and let the user drill into a
        /// specific command. Returns the command the user selected, or
        /// <see langword="null"/> if they exited without choosing.
        /// </summary>
        ICommandDescriptor? ShowOverview();

        /// <summary>
        /// Show the detail view for one command.
        /// </summary>
        /// <param name="descriptor">The command to describe.</param>
        void ShowCommand(ICommandDescriptor descriptor);
    }
}
