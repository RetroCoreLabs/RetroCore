//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.InteropServices;
using SDL3;

namespace RetroCore.Cli
{
    /// <summary>
    /// Host-side bridge for the <c>host.*</c> debug commands that need to touch
    /// the SDL renderer. Screenshot capture (<c>SDL_RenderReadPixels</c>) is not
    /// thread-safe and must run on the SDL main-loop thread, so the command only
    /// records a <em>request</em>; the main loop calls <see cref="ServicePending"/>
    /// once per frame (right after <c>Render()</c>, before <c>SDL_RenderPresent</c>)
    /// to fulfil it against the freshly-drawn back buffer.
    /// </summary>
    /// <remarks>
    /// In practice MCP-issued commands already execute on the main-loop thread
    /// (they are marshalled through the per-frame queue drain), so the request /
    /// service handshake is single-threaded. The lock is retained so the bridge
    /// stays correct if a future caller posts a request from another thread.
    /// </remarks>
    public sealed class HostDebugBridge
    {
        /// <summary>Guards <see cref="_pendingPath"/> / <see cref="_lastResult"/> against cross-thread posting.</summary>
        private readonly object _lock = new object();

        /// <summary>Absolute path a screenshot is queued to, or <see langword="null"/> when none is pending.</summary>
        private string? _pendingPath;

        /// <summary>Human-readable outcome of the most recently serviced screenshot, for <c>host.screenshot.status</c>.</summary>
        private string? _lastResult;

        /// <summary>The outcome text of the most recently serviced screenshot request, or <see langword="null"/> if none has completed.</summary>
        public string? LastResult
        {
            get { lock (_lock) { return _lastResult; } }
        }

        /// <summary>Gets whether a screenshot is waiting for the next drawn frame (the window then draws).</summary>
        public bool HasPending
        {
            get { lock (_lock) { return _pendingPath != null; } }
        }

        /// <summary>
        /// Queue a screenshot to be written to <paramref name="path"/> on the next
        /// serviced frame. Replaces any still-pending request.
        /// </summary>
        /// <param name="path">Absolute destination path for the PNG.</param>
        public void RequestScreenshot(string path)
        {
            lock (_lock)
            {
                _pendingPath = path;
                _lastResult = null;
            }
        }

        /// <summary>
        /// Fulfil any pending screenshot request by reading the renderer's back
        /// buffer and encoding it as PNG. Call once per frame on the SDL main-loop
        /// thread after the scene has been drawn and before the buffers are
        /// swapped. No-op when nothing is pending.
        /// </summary>
        /// <param name="renderer">The host's <c>SDL_Renderer*</c>.</param>
        public void ServicePending(IntPtr renderer)
        {
            string? path;
            lock (_lock)
            {
                path = _pendingPath;
                _pendingPath = null;
            }
            if (path == null) return;

            string result = Capture(renderer, path);
            lock (_lock) { _lastResult = result; }
        }

        /// <summary>Read the renderer's pixels and write them to <paramref name="path"/> as PNG.</summary>
        /// <param name="renderer">The host's <c>SDL_Renderer*</c>.</param>
        /// <param name="path">Absolute destination path.</param>
        /// <returns>An outcome string — success with dimensions, or the SDL / IO error.</returns>
        private static string Capture(IntPtr renderer, string path)
        {
            IntPtr shot = SDL.RenderReadPixels(renderer, null);
            if (shot == IntPtr.Zero)
            {
                return "screenshot failed: SDL_RenderReadPixels: " + SDL.GetError();
            }

            int w;
            int h;
            byte[] pixels;
            IntPtr rgba = IntPtr.Zero;
            try
            {
                // ABGR8888 lays the channels out as bytes R, G, B, A in memory on a little-endian
                // host: the order PngWriter expects, so nothing is swapped here.
                rgba = SDL.ConvertSurface(shot, SDL.PixelFormat.ABGR8888);
                if (rgba == IntPtr.Zero)
                {
                    return "screenshot failed: SDL_ConvertSurface: " + SDL.GetError();
                }
                SDL.Surface surface = Marshal.PtrToStructure<SDL.Surface>(rgba);
                w = surface.Width;
                h = surface.Height;
                pixels = new byte[w * 4 * h];
                for (int y = 0; y < h; y++)
                {
                    // A row in SDL's memory may be longer than its pixels.
                    Marshal.Copy(surface.Pixels + y * surface.Pitch, pixels, y * w * 4, w * 4);
                }
            }
            finally
            {
                if (rgba != IntPtr.Zero) SDL.DestroySurface(rgba);
                SDL.DestroySurface(shot);
            }

            try
            {
                PngWriter.Write(path, w, h, pixels);
            }
            catch (Exception ex)
            {
                return "screenshot failed: could not write '" + path + "': " + ex.Message;
            }

            return "screenshot written: " + w + "x" + h + " -> " + path;
        }
    }
}
