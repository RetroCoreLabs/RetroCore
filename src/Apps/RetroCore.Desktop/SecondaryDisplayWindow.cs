//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Media;

using RetroCore.Hosting;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// A standalone window showing one secondary display of a multi-display machine.
    /// </summary>
    /// <remarks>
    /// The C128 drives the VIC-II (primary) and the VDC (secondary 80-column screen) at the same
    /// time. The primary stays in the main
    /// window; with the machine's <c>screens</c> option set to <c>windows</c>, each secondary head
    /// gets one of these windows (with <c>tabs</c> it is a tab instead, see
    /// <see cref="ViewModels.ScreenTabViewModel"/>). It hosts a display-only
    /// <see cref="FrameSurfaceControl"/> bound to that head's <see cref="FrameBufferExchange"/> — no
    /// input is routed here, keyboard/pointer always belong to the primary surface.
    /// </remarks>
    public sealed class SecondaryDisplayWindow : Window
    {
        /// <summary>The inner display surface.</summary>
        private readonly FrameSurfaceControl _surface;

        /// <summary>
        /// Builds a secondary display window bound to the given framebuffer exchange.
        /// </summary>
        /// <param name="title">
        /// The window title (for example the machine name plus the head label).
        /// </param>
        /// <param name="frames">
        /// The secondary head's framebuffer hand-off.
        /// </param>
        /// <param name="width">
        /// Native display width in pixels, used for the initial window size.
        /// </param>
        /// <param name="height">
        /// Native display height in pixels, used for the initial window size.
        /// </param>
        public SecondaryDisplayWindow(string title, FrameBufferExchange frames, int width, int height)
        {
            Title = title;
            Background = Brushes.Black;
            ShowInTaskbar = false;

            // Open at 2× native where sensible so small retro resolutions are comfortable.
            Width = width > 0 ? width * 2 : 640;
            Height = height > 0 ? height * 2 : 400;

            _surface = new FrameSurfaceControl();
            _surface.SetSource(frames);
            Content = _surface;

            _surface.StartRendering();
        }

        /// <summary>
        /// Draws this screen with the same scaling and smoothing as the main display.
        /// </summary>
        /// <param name="mode">
        /// How the picture fits the window.
        /// </param>
        /// <param name="smooth">
        /// Whether the picture is smoothed when scaled.
        /// </param>
        public void ApplyScaling(DisplayScalingMode mode, bool smooth)
        {
            _surface.ScalingMode = mode;
            _surface.Smoothing = smooth;
            _surface.InvalidateVisual();
        }

        /// <summary>
        /// Stops the surface polling when the window closes.
        /// </summary>
        /// <param name="e">
        /// Close event data.
        /// </param>
        protected override void OnClosed(System.EventArgs e)
        {
            _surface.StopRendering();
            base.OnClosed(e);
        }
    }
}
