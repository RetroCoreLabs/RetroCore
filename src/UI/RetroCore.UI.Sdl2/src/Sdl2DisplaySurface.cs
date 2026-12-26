//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Hosting.Abstractions;
using SDL2;

namespace RetroCore.UI.Sdl2
{
    /// <summary>
    /// <see cref="IDisplaySurface"/> implementation for an SDL window owned by
    /// the runner. Holds the <see cref="IntPtr"/> SDL window handle and uses
    /// <see cref="SDL.SDL_ShowWindow"/> / <see cref="SDL.SDL_HideWindow"/> to
    /// toggle visibility; <see cref="SDL.SDL_RaiseWindow"/> brings the window
    /// to the front on <see cref="Open"/>.
    /// </summary>
    /// <remarks>
    /// Window lifecycle (creation, size, event pump, rendering) is the
    /// runner's concern — this class only toggles visibility and reports
    /// state. The window handle passed to the constructor must remain valid
    /// for the lifetime of this surface; <see cref="Close"/> does not
    /// destroy the window.
    /// <para>A runner that decides on its window only after the machine is built makes the surface
    /// with no window (the parameterless constructor) and hands the window over with
    /// <see cref="AttachWindow"/> once it exists. Until then <see cref="IsAvailable"/> is false and
    /// <see cref="Open"/> does nothing.</para>
    /// </remarks>
    public sealed class Sdl2DisplaySurface : IDisplaySurface
    {
        private IntPtr _window;
        private bool _isOpen;

        /// <summary>Construct a surface backed by an existing SDL window.</summary>
        /// <param name="window">Handle returned by <see cref="SDL.SDL_CreateWindow"/>. Must not be <see cref="IntPtr.Zero"/>.</param>
        /// <param name="startOpen">When <see langword="true"/>, the surface reports <see cref="IsOpen"/> = <see langword="true"/> at construction (i.e. the window was created visible).</param>
        public Sdl2DisplaySurface(IntPtr window, bool startOpen = true)
        {
            if (window == IntPtr.Zero) throw new ArgumentException("SDL window handle cannot be IntPtr.Zero.", nameof(window));
            _window = window;
            _isOpen = startOpen;
        }

        /// <summary>
        /// Construct a surface with no window yet; <see cref="AttachWindow"/> gives it one.
        /// </summary>
        public Sdl2DisplaySurface()
        {
        }

        /// <summary>The SDL window handle wrapped by this surface.</summary>
        public IntPtr WindowHandle => _window;

        /// <inheritdoc/>
        public bool IsAvailable => _window != IntPtr.Zero;

        /// <inheritdoc/>
        public bool IsOpen => _isOpen;

        /// <inheritdoc/>
        public event SurfaceOpened? OnOpened;

        /// <inheritdoc/>
        public event SurfaceClosed? OnClosed;

        /// <inheritdoc/>
        public void Open(object machine)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            if (_window == IntPtr.Zero) return;   // no window (yet): nothing to show
            if (_isOpen) { SDL.SDL_RaiseWindow(_window); return; }
            SDL.SDL_ShowWindow(_window);
            SDL.SDL_RaiseWindow(_window);
            _isOpen = true;
            SurfaceOpened? h = OnOpened;
            if (h != null) h(this, machine);
        }

        /// <summary>
        /// Hands over the window, for a surface made with no window.
        /// </summary>
        /// <param name="window">
        /// Handle returned by <see cref="SDL.SDL_CreateWindow"/>. Must not be <see cref="IntPtr.Zero"/>.
        /// </param>
        /// <param name="open">
        /// Whether the window counts as shown from now on.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="window"/> is <see cref="IntPtr.Zero"/>.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the surface already has a window.
        /// </exception>
        public void AttachWindow(IntPtr window, bool open)
        {
            if (window == IntPtr.Zero) throw new ArgumentException("SDL window handle cannot be IntPtr.Zero.", nameof(window));
            if (_window != IntPtr.Zero) throw new InvalidOperationException("The surface already has a window.");
            _window = window;
            _isOpen = open;
        }

        /// <inheritdoc/>
        public void Close()
        {
            if (!_isOpen) return;
            SDL.SDL_HideWindow(_window);
            _isOpen = false;
            SurfaceClosed? h = OnClosed;
            if (h != null) h(this);
        }

        /// <inheritdoc/>
        public int WindowWidth
        {
            get
            {
                if (_window == IntPtr.Zero) return 0;
                SDL.SDL_GetWindowSize(_window, out int w, out _);
                return w;
            }
        }

        /// <inheritdoc/>
        public int WindowHeight
        {
            get
            {
                if (_window == IntPtr.Zero) return 0;
                SDL.SDL_GetWindowSize(_window, out _, out int h);
                return h;
            }
        }
    }
}
