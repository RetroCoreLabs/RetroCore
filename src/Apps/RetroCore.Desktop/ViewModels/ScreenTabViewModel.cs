//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Dock.Model.Mvvm.Controls;

using RetroCore.Hosting;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop.ViewModels
{
    /// <summary>
    /// One extra screen of a machine with more than one, shown as a tab beside the main display.
    /// </summary>
    /// <remarks>
    /// <para>Used when the machine's <c>screens</c> option is <c>tabs</c>. It is a Dock document
    /// in the same document dock as <see cref="DisplayPanelViewModel"/>, so the dock draws the tab
    /// strip, and dragging a tab out of the window floats it into a window of its own, from which
    /// it can be docked back. None of that is code here: it is the dock's own document handling.</para>
    /// <para>The surface only shows pictures. Keyboard and pointer input always go to the main
    /// display, the same as for the separate windows of the <c>windows</c> layout.</para>
    /// </remarks>
    public sealed class ScreenTabViewModel : Document
    {
        /// <summary>
        /// The surface drawing this screen's frames.
        /// </summary>
        private readonly FrameSurfaceControl _surface;

        /// <summary>
        /// Creates the tab for one screen and starts drawing it.
        /// </summary>
        /// <param name="id">
        /// A dock id unique within the layout.
        /// </param>
        /// <param name="title">
        /// The tab text: the screen's name.
        /// </param>
        /// <param name="frames">
        /// The engine's frame hand-off for this screen.
        /// </param>
        public ScreenTabViewModel(string id, string title, FrameBufferExchange frames)
        {
            Id = id;
            Title = title;

            // A screen belongs to the machine, so the user cannot close it, only move it. Pinning
            // to an edge is meant for tool panels and would hide the picture.
            CanClose = false;
            CanFloat = true;
            CanPin = false;

            _surface = new FrameSurfaceControl();
            _surface.SetSource(frames);
            _surface.StartRendering();
        }

        /// <summary>
        /// Gets the surface the view hosts.
        /// </summary>
        public FrameSurfaceControl Surface
        {
            get { return _surface; }
        }

        /// <summary>
        /// Stops drawing. Called when the machine goes away or the tabs are rebuilt.
        /// </summary>
        public void StopRendering()
        {
            _surface.StopRendering();
        }
    }
}
