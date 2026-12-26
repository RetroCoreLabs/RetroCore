//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;

namespace RetroCore.Desktop.Hosting
{
    /// <summary>
    /// Avalonia implementation of the host graphics surface that the built-in <c>display.*</c>
    /// commands drive.
    /// </summary>
    /// <remarks>
    /// In the Avalonia shell the machine framebuffer is always shown by a docked
    /// <see cref="Controls.EmulatorDisplayControl"/>, so opening and closing the surface is a
    /// matter of focusing or hiding that panel rather than creating a window. This type tracks the
    /// open state and raises the contract events; the shell subscribes to bring the display panel
    /// forward. The control reads pixels straight from the engine's framebuffer exchange, so the
    /// surface itself carries no pixel data.
    /// </remarks>
    public sealed class AvaloniaDisplaySurface : IDisplaySurface
    {
        /// <summary>Backing state for <see cref="IsOpen"/>.</summary>
        private bool _isOpen;

        /// <summary>Current window width reported by the shell, or zero when unknown.</summary>
        private int _windowWidth;

        /// <summary>Current window height reported by the shell, or zero when unknown.</summary>
        private int _windowHeight;

        /// <summary>
        /// Raised after <see cref="Open"/> brings the display panel forward.
        /// </summary>
        public event SurfaceOpened? OnOpened;

        /// <summary>
        /// Raised after <see cref="Close"/> hides the display panel.
        /// </summary>
        public event SurfaceClosed? OnClosed;

        /// <summary>
        /// Gets a value indicating whether this runner can display graphics.
        /// </summary>
        /// <value>
        /// Always <c>true</c> for the Avalonia runner.
        /// </value>
        public bool IsAvailable
        {
            get { return true; }
        }

        /// <summary>
        /// Gets a value indicating whether the display panel is currently shown.
        /// </summary>
        /// <value>
        /// <c>true</c> between <see cref="Open"/> and <see cref="Close"/>.
        /// </value>
        public bool IsOpen
        {
            get { return _isOpen; }
        }

        /// <summary>
        /// Gets the current display surface width in pixels.
        /// </summary>
        /// <value>
        /// The shell-reported window width, or zero when unknown.
        /// </value>
        public int WindowWidth
        {
            get { return _windowWidth; }
        }

        /// <summary>
        /// Gets the current display surface height in pixels.
        /// </summary>
        /// <value>
        /// The shell-reported window height, or zero when unknown.
        /// </value>
        public int WindowHeight
        {
            get { return _windowHeight; }
        }

        /// <summary>
        /// Marks the surface open and asks the shell to bring the display panel forward.
        /// </summary>
        /// <param name="machine">
        /// The machine whose framebuffer is shown (runtime type <c>MachineBase</c>).
        /// </param>
        public void Open(object machine)
        {
            _isOpen = true;
            OnOpened?.Invoke(this, machine);
        }

        /// <summary>
        /// Marks the surface closed and asks the shell to hide the display panel.
        /// </summary>
        public void Close()
        {
            if (!_isOpen)
            {
                return;
            }

            _isOpen = false;
            OnClosed?.Invoke(this);
        }

        /// <summary>
        /// Records the live window dimensions reported by the shell.
        /// </summary>
        /// <remarks>
        /// The display panel calls this as it resizes so the <c>display.*</c> commands can report
        /// the current surface size.
        /// </remarks>
        /// <param name="width">
        /// Current window width in pixels.
        /// </param>
        /// <param name="height">
        /// Current window height in pixels.
        /// </param>
        public void SetWindowSize(int width, int height)
        {
            _windowWidth = width;
            _windowHeight = height;
        }
    }
}
