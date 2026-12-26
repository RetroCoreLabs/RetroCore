//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using Avalonia.Controls;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The drawn operator panel of the attached machine, in its own window.
    /// </summary>
    /// <remarks>
    /// <para>The window holds one <see cref="OperatorPanelView"/>, the same live panel the main
    /// window's Display tab shows for a machine whose panel is its main display; see that class
    /// for how clicks and lamp snapshots are handled. The window stays as an extra: for a machine whose
    /// panel is not its main display, PANEL... on the toolbar strip, View / Operator Panel and
    /// <c>panel.window</c> open it.</para>
    /// </remarks>
    public sealed class OperatorPanelWindow : Window
    {
        /// <summary>The live panel.</summary>
        private readonly OperatorPanelView _view;

        /// <summary>Open the panel of the host's attached machine.</summary>
        /// <param name="host">The host.</param>
        public OperatorPanelWindow(Hosting.RetroCoreHost host)
        {
            ArgumentNullException.ThrowIfNull(host);
            Title = "Operator panel";
            Width = 1120;
            Height = 760;
            Background = Themes.ThemeBrushes.WindowBackground;
            _view = new OperatorPanelView(host, false);
            Content = _view;
            Opened += (_, _) => ShowMachine();
        }

        /// <summary>
        /// Gets the drawn panel (for tests).
        /// </summary>
        public OperatorPanelControl Panel => _view.Panel;

        /// <summary>
        /// Gets the text of the status line (for tests).
        /// </summary>
        public string StatusText => _view.StatusText;

        /// <summary>Show the attached machine's panel and read it once.</summary>
        public void ShowMachine()
        {
            _view.ShowMachine();
            string title = _view.PanelTitle;
            Title = title.Length > 0 ? "Operator panel - " + title : "Operator panel";
        }

        /// <summary>Read the machine's panel in the machine lock and draw it (paused machine, after a click).</summary>
        public void ReadInLock()
        {
            _view.ReadInLock();
        }

        /// <summary>
        /// Runs one tick of the panel's 30 Hz timer now (for headless tests, whose clock never
        /// fires a DispatcherTimer; see MacFinderScreenshotTests).
        /// </summary>
        public void TickForTests()
        {
            _view.TickForTests();
        }
    }
}
