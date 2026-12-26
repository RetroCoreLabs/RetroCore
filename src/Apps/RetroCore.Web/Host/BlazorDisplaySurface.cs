//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Wasm
{
    /// <summary>
    /// <see cref="IDisplaySurface"/> for the browser host — the WASM sibling of the SDL2 window surface
    /// and the Avalonia docked-control surface.
    /// </summary>
    /// <remarks>
    /// In the browser the "surface" is the &lt;canvas&gt; element the Blazor shell renders the machine
    /// framebuffer onto. This type carries no JS itself; it is the toolkit-agnostic open/close state and
    /// the events the shell subscribes to so it can show/hide the canvas and resize it to the machine's
    /// native resolution. The actual per-frame blit is driven by the shell's animation-frame callback,
    /// not by this surface.
    /// </remarks>
    public sealed class BlazorDisplaySurface : IDisplaySurface
    {
        /// <summary>Backing flag for <see cref="IsOpen"/>.</summary>
        private bool _isOpen;

        /// <summary>Backing field for <see cref="WindowWidth"/>.</summary>
        private int _windowWidth;

        /// <summary>Backing field for <see cref="WindowHeight"/>.</summary>
        private int _windowHeight;

        /// <inheritdoc />
        public event SurfaceOpened? OnOpened;

        /// <inheritdoc />
        public event SurfaceClosed? OnClosed;

        /// <inheritdoc />
        /// <remarks>The browser always has a canvas available, so this is always <see langword="true"/>.</remarks>
        public bool IsAvailable => true;

        /// <inheritdoc />
        public bool IsOpen => _isOpen;

        /// <inheritdoc />
        public int WindowWidth => _windowWidth;

        /// <inheritdoc />
        public int WindowHeight => _windowHeight;

        /// <summary>
        /// Records the live canvas pixel size, reported by the shell so pointer mapping and letterboxing
        /// can scale from host pixels to the machine's native resolution.
        /// </summary>
        /// <param name="width">Canvas width in CSS/backing pixels.</param>
        /// <param name="height">Canvas height in CSS/backing pixels.</param>
        public void SetWindowSize(int width, int height)
        {
            _windowWidth = width;
            _windowHeight = height;
        }

        /// <inheritdoc />
        public void Open(object machine)
        {
            // Safe to call when already open (per the contract) — only fire the event on a real transition.
            if (_isOpen)
            {
                return;
            }

            _isOpen = true;
            OnOpened?.Invoke(this, machine);
        }

        /// <inheritdoc />
        public void Close()
        {
            if (!_isOpen)
            {
                return;
            }

            _isOpen = false;
            OnClosed?.Invoke(this);
        }
    }
}
