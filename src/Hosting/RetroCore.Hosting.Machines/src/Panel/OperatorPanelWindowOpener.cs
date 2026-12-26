//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Panel
{
    /// <summary>
    /// Opens the host's drawn operator panel; returns what happened, in plain words.
    /// </summary>
    /// <returns>
    /// The answer line, or null when the host could not open it.
    /// </returns>
    public delegate string? OperatorPanelWindowOpen();

    /// <summary>
    /// A host that can draw the operator panel (the window app) hands one of these to the command
    /// stack (<c>CliBootstrapOptions.ExtraServices</c>), and <c>panel.window</c> uses it.
    /// </summary>
    /// <remarks>
    /// A host without a drawn panel (retrocore-cli) gives none, and <c>panel.window</c> then says to
    /// use <c>panel.show</c>. Nothing opens the panel by itself: only this command, a script line
    /// that runs it, View / Operator Panel, or the PANEL button (no windows open on their own, Ronny 2026-11-18).
    /// </remarks>
    public sealed class OperatorPanelWindowOpener
    {
        /// <summary>The host's open function.</summary>
        private readonly OperatorPanelWindowOpen _open;

        /// <summary>
        /// Initializes a new instance of the <see cref="OperatorPanelWindowOpener"/> class.
        /// </summary>
        /// <param name="open">
        /// Opens the drawn panel; called on the thread the command runs on, so the host moves the
        /// work to its UI thread itself.
        /// </param>
        public OperatorPanelWindowOpener(OperatorPanelWindowOpen open)
        {
            _open = open;
        }

        /// <summary>
        /// Opens the drawn panel.
        /// </summary>
        /// <returns>
        /// The answer line, or null when it could not be opened.
        /// </returns>
        public string? Open() => _open();
    }
}
