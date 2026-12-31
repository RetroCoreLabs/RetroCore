//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using SDL3;

namespace RetroCore.UI.Sdl3
{
    /// <summary>
    /// Zero-allocation SDL framebuffer blitter. Owns one streaming
    /// texture (<c>SDL_CreateTexture</c>) whose lifetime follows the
    /// attached machine's display geometry — recreated only when the
    /// native width/height change (usually: once per attach). Per-frame
    /// work is a single <c>SDL_UpdateTexture</c> with a pinned
    /// <c>uint[]</c> of ARGB pixels plus one <c>SDL_RenderCopy</c>.
    /// No managed heap allocations per call.
    /// </summary>
    /// <remarks>
    /// Integer-only nearest-neighbour upscale. Natural size is
    /// <c>native × (XFactor, YFactor)</c> from the <c>[Machine]</c>
    /// attribute. The largest integer N ≥ 1 such that
    /// <c>natural × N</c> fits inside the current window is picked;
    /// remaining window space is letter/pillarboxed. User drags the
    /// window bigger to jump to the next integer scale. When even N = 1
    /// does not fit, the frame is scaled down to fit with its aspect kept
    /// (<see cref="ComputeDestination"/>), never cropped.
    /// </remarks>
    public sealed class Sdl3FramebufferBlitter
    {
        private readonly IntPtr _renderer;
        private IntPtr _texture;
        private int _width;
        private int _height;

        // Geometry of the MOST RECENT Draw, captured so the host can map a
        // host-window mouse delta back into emulated guest-screen pixels. The
        // emulated pointer (GEM cursor, ADB cursor, ...) lives in guest pixels
        // (_lastGuestW × _lastGuestH); the framebuffer is presented on screen as
        // a centred _lastDstW × _lastDstH rectangle. A host motion of N window
        // pixels is therefore N × guest / dst guest pixels. Zero until first draw.
        private int _lastGuestW;
        private int _lastGuestH;
        private int _lastDstW;
        private int _lastDstH;
        // Top-left corner of that centred rectangle in window pixels — needed to map an ABSOLUTE
        // window click (not just a delta) back to a guest pixel for absolute-pointer taps.
        private int _lastDstX;
        private int _lastDstY;

        /// <summary>Construct the blitter against an SDL renderer handle. The renderer is owned by the host.</summary>
        /// <param name="renderer">SDL renderer handle from <c>SDL_CreateRenderer</c>.</param>
        public Sdl3FramebufferBlitter(IntPtr renderer) { _renderer = renderer; }

        /// <summary>
        /// Gets the width in pixels of the last uploaded picture; 0 before the first upload.
        /// </summary>
        public int PictureWidth => _width;

        /// <summary>
        /// Gets the height in pixels of the last uploaded picture; 0 before the first upload.
        /// </summary>
        public int PictureHeight => _height;

        /// <summary>
        /// Works out the window size that shows a picture at the largest whole-number scale that
        /// fits the space the screen gives.
        /// </summary>
        /// <remarks>
        /// Every picture pixel then becomes the same whole number of window pixels across and
        /// down, so text is never stretched or smoothed. A picture larger than the space is
        /// given its own size (scale 1); the draw then shrinks it to fit.
        /// </remarks>
        /// <param name="naturalW">
        /// Picture width times its pixel-aspect factor across.
        /// </param>
        /// <param name="naturalH">
        /// Picture height times its pixel-aspect factor down.
        /// </param>
        /// <param name="spaceW">
        /// Widest window the screen gives room for.
        /// </param>
        /// <param name="spaceH">
        /// Tallest window the screen gives room for.
        /// </param>
        /// <param name="windowW">
        /// The window width to use.
        /// </param>
        /// <param name="windowH">
        /// The window height to use.
        /// </param>
        public static void ComputeWindowSize(int naturalW, int naturalH, int spaceW, int spaceH, out int windowW, out int windowH)
        {
            if (naturalW < 1) naturalW = 1;
            if (naturalH < 1) naturalH = 1;
            int scale = spaceW / naturalW;
            int scaleY = spaceH / naturalH;
            if (scaleY < scale) scale = scaleY;
            if (scale < 1) scale = 1;
            windowW = naturalW * scale;
            windowH = naturalH * scale;
        }

        /// <summary>
        /// Upload the current framebuffer and draw it centred + integer-
        /// upscaled inside a <paramref name="windowW"/> ×
        /// <paramref name="windowH"/> viewport. Returns
        /// <see langword="true"/> when the framebuffer was drawn (so the
        /// caller knows to dim an overlay on top).
        /// </summary>
        /// <param name="display">Display chip to pull pixels from.</param>
        /// <param name="windowW">Current window width.</param>
        /// <param name="windowH">Current window height.</param>
        /// <param name="xFactor">Horizontal pixel-aspect factor from <c>[Machine].XFactor</c>.</param>
        /// <param name="yFactor">Vertical pixel-aspect factor from <c>[Machine].YFactor</c>.</param>
        /// <param name="nativeWidth">Native framebuffer width from <c>[Machine].ScreenWidth</c>. When ≤ 0, the blitter falls back to <c>display.Capabilities.Width</c>.</param>
        /// <param name="nativeHeight">Native framebuffer height from <c>[Machine].ScreenHeight</c>. When ≤ 0, falls back to <c>display.Capabilities.Height</c>.</param>
        /// <returns><see langword="true"/> on successful draw; <see langword="false"/> when the chip has no pixels yet or the texture couldn't be created.</returns>
        public unsafe bool Draw(IDisplayChip display, int windowW, int windowH, int xFactor, int yFactor, int nativeWidth, int nativeHeight)
        {
            if (display == null) return false;
            // Use the [Machine] attribute's declared native dimensions
            // rather than the chip's dynamic caps.Width / caps.Height.
            // Some chips (Tiki-100) change caps.Width between
            // 256 / 512 / 1024 as video modes flip, even though the
            // "machine's native display" is stable at the attribute
            // value. Using the attribute keeps renderers consistent
            // across mode changes.
            int w = nativeWidth;
            int h = nativeHeight;
            if (w <= 0 || h <= 0)
            {
                DisplayCapabilities fallback = display.Capabilities;
                w = fallback.Width;
                h = fallback.Height;
            }
            if (w <= 0 || h <= 0) return false;

            // Some chips (Tiki-100) do lazy index-to-ARGB conversion
            // inside GetDisplayBuffer; calling the array form triggers
            // that build — the span form would return a stale zero
            // buffer. GetDisplayBuffer returns the same underlying
            // array each time (no allocation), so this path is still
            // zero-alloc per frame.
            uint[]? pixels = display.GetDisplayBuffer();
            if (pixels == null) return false;
            int required = w * h;
            if (pixels.Length < required) return false;

            // Compute the actual stride of the pixel buffer. For most
            // chips this equals w × 4, but some (Tiki-100's TikiDisplay)
            // keep a fixed-max-width buffer (1024 pixels wide) and
            // expose a dynamic caps.Width that shrinks to 256 / 512 /
            // 1024 depending on the current video mode. When the
            // texture is narrower than the buffer, the correct SDL
            // pitch is the BUFFER'S row stride — SDL grabs the
            // leftmost `w` pixels per row and advances by `pitch`
            // bytes to the next row.
            int bufferStridePixels = pixels.Length / h;
            if (bufferStridePixels < w) bufferStridePixels = w;

            if (!Upload(pixels, w, h, bufferStridePixels)) return false;
            return DrawLast(windowW, windowH, xFactor, yFactor);
        }

        /// <summary>
        /// Copies one finished frame into the picture texture, without drawing it.
        /// </summary>
        /// <remarks>
        /// The frame comes from the machine thread's published copy (the engine's frame exchange),
        /// so the window thread never reads the display chip while the machine writes it. Call
        /// <see cref="DrawLast"/> on every window pass, and this only when a new frame arrived.
        /// </remarks>
        /// <param name="pixels">
        /// The ARGB pixels, row after row.
        /// </param>
        /// <param name="width">
        /// The frame width in pixels.
        /// </param>
        /// <param name="height">
        /// The frame height in pixels.
        /// </param>
        /// <param name="stridePixels">
        /// Pixels from the start of one row to the start of the next; at least <paramref name="width"/>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the texture now holds the frame; <see langword="false"/> when
        /// the frame is empty, too short for its size, or the texture could not be made.
        /// </returns>
        public unsafe bool Upload(uint[] pixels, int width, int height, int stridePixels)
        {
            if (pixels == null || width <= 0 || height <= 0) return false;
            if (stridePixels < width) stridePixels = width;
            if (pixels.Length < (stridePixels * (height - 1)) + width) return false;

            if (_texture == IntPtr.Zero || _width != width || _height != height)
            {
                if (_texture != IntPtr.Zero) SDL.DestroyTexture(_texture);
                _texture = SDL.CreateTexture(
                    _renderer,
                    SDL.PixelFormat.ARGB8888,
                    SDL.TextureAccess.Streaming,
                    width, height);
                if (_texture == IntPtr.Zero) { _width = _height = 0; return false; }
                _width = width;
                _height = height;
                // Retro displays want sharp pixels, not bilinear blur.
                SDL.SetTextureScaleMode(_texture, SDL.ScaleMode.Nearest);
            }

            // Pin the array and hand SDL a raw pointer — zero managed allocation.
            fixed (uint* pPixels = pixels)
            {
                int pitch = stridePixels * sizeof(uint);
                SDL.UpdateTexture(_texture, IntPtr.Zero, (IntPtr)pPixels, pitch);
            }

            return true;
        }

        /// <summary>
        /// Draws the last uploaded frame centred and scaled inside the window.
        /// </summary>
        /// <param name="windowW">
        /// Current window width.
        /// </param>
        /// <param name="windowH">
        /// Current window height.
        /// </param>
        /// <param name="xFactor">
        /// Horizontal pixel-aspect factor of the frame.
        /// </param>
        /// <param name="yFactor">
        /// Vertical pixel-aspect factor of the frame.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when a frame was drawn; <see langword="false"/> when none was uploaded yet.
        /// </returns>
        public bool DrawLast(int windowW, int windowH, int xFactor, int yFactor)
        {
            if (_texture == IntPtr.Zero || _width <= 0 || _height <= 0) return false;
            if (xFactor < 1) xFactor = 1;
            if (yFactor < 1) yFactor = 1;
            int w = _width;
            int h = _height;

            ComputeDestination(windowW, windowH, w * xFactor, h * yFactor, out int dstX, out int dstY, out int dstW, out int dstH);

            SDL.FRect dst;
            dst.X = dstX;
            dst.Y = dstY;
            dst.W = dstW;
            dst.H = dstH;
            SDL.RenderTexture(_renderer, _texture, IntPtr.Zero, in dst);

            // Remember the mapping for host-mouse → guest-pointer conversion.
            _lastGuestW = w;
            _lastGuestH = h;
            _lastDstW = dstW;
            _lastDstH = dstH;
            _lastDstX = dstX;
            _lastDstY = dstY;
            return true;
        }

        /// <summary>
        /// Where in the window the framebuffer is drawn: centred, whole, and as large as fits.
        /// </summary>
        /// <remarks>
        /// <para>
        /// When the natural size fits, it is scaled by the largest whole number that still fits,
        /// so every guest pixel becomes the same number of window pixels.
        /// </para>
        /// <para>
        /// When the natural size is larger than the window, it is scaled down to fit, keeping its
        /// aspect. Before this, the scale was held at 1 and the rectangle ran past the window on
        /// every side, so only the middle of the guest screen showed: a 1280x800 RISC-V desktop in
        /// the 960x600 start window showed its black middle and the pointer, and none of its panels.
        /// </para>
        /// </remarks>
        /// <param name="windowW">
        /// The window width in pixels.
        /// </param>
        /// <param name="windowH">
        /// The window height in pixels.
        /// </param>
        /// <param name="naturalW">
        /// The framebuffer width times its horizontal factor.
        /// </param>
        /// <param name="naturalH">
        /// The framebuffer height times its vertical factor.
        /// </param>
        /// <param name="dstX">
        /// The left edge of the drawn rectangle.
        /// </param>
        /// <param name="dstY">
        /// The top edge of the drawn rectangle.
        /// </param>
        /// <param name="dstW">
        /// The width of the drawn rectangle.
        /// </param>
        /// <param name="dstH">
        /// The height of the drawn rectangle.
        /// </param>
        public static void ComputeDestination(int windowW, int windowH, int naturalW, int naturalH, out int dstX, out int dstY, out int dstW, out int dstH)
        {
            if (naturalW < 1) naturalW = 1;
            if (naturalH < 1) naturalH = 1;
            if (naturalW <= windowW && naturalH <= windowH)
            {
                // Integer-only nearest-neighbour upscale.
                int scale = windowW / naturalW;
                int scaleY = windowH / naturalH;
                if (scaleY < scale) scale = scaleY;
                dstW = naturalW * scale;
                dstH = naturalH * scale;
            }
            else
            {
                // Too large: shrink to fit, keeping the aspect. Whichever side is the tighter fit
                // takes the whole window; long arithmetic so a large frame cannot overflow.
                if ((long)naturalW * windowH <= (long)naturalH * windowW)
                {
                    dstH = windowH;
                    dstW = (int)((long)naturalW * windowH / naturalH);
                }
                else
                {
                    dstW = windowW;
                    dstH = (int)((long)naturalH * windowW / naturalW);
                }
                if (dstW < 1) dstW = 1;
                if (dstH < 1) dstH = 1;
            }
            dstX = (windowW - dstW) / 2;
            dstY = (windowH - dstH) / 2;
        }

        /// <summary>
        /// Convert a host-window pixel motion delta into emulated guest-screen
        /// pixels, using the geometry of the most recent <see cref="Draw"/> call.
        /// </summary>
        /// <remarks>
        /// The emulated pointer device (Atari IKBD mouse, Apple ADB mouse, …)
        /// moves in guest-screen pixels, but SDL reports motion in host-window
        /// pixels. Without this conversion the emulated cursor moves
        /// <c>dst / guest</c> times too fast and races off-screen — and because
        /// the host OS cursor (not in relative mode) then leaves the window on one
        /// side, motion events stop arriving in that direction and the cursor
        /// appears stuck in a corner. This mirrors Hatari's
        /// <c>sdl/gui_event.c</c> window-scale correction, including carrying the
        /// sub-pixel remainder so slow motion is not lost to integer division.
        /// </remarks>
        /// <param name="hostDx">Host-window horizontal motion (SDL <c>xrel</c>).</param>
        /// <param name="hostDy">Host-window vertical motion (SDL <c>yrel</c>).</param>
        /// <param name="remainderX">Caller-owned horizontal sub-pixel remainder carried between calls.</param>
        /// <param name="remainderY">Caller-owned vertical sub-pixel remainder carried between calls.</param>
        /// <param name="guestDx">Resulting horizontal motion in guest-screen pixels.</param>
        /// <param name="guestDy">Resulting vertical motion in guest-screen pixels.</param>
        /// <returns>
        /// <see langword="true"/> when a draw has happened and the geometry is
        /// known (the out values are in guest pixels); <see langword="false"/>
        /// before the first frame, in which case the host deltas are passed
        /// through unchanged.
        /// </returns>
        public bool MapHostDeltaToGuest(
            float hostDx, float hostDy, ref double remainderX, ref double remainderY,
            out int guestDx, out int guestDy)
        {
            // Before the first frame (or a zero-size draw) we have no mapping —
            // pass the host deltas through so the pointer still works, roughly.
            if (_lastGuestW <= 0 || _lastGuestH <= 0 || _lastDstW <= 0 || _lastDstH <= 0)
            {
                guestDx = (int)hostDx;
                guestDy = (int)hostDy;
                return false;
            }

            // guest = host * guestPixels / displayedPixels, carrying remainder.
            double nx = (double)hostDx * _lastGuestW + remainderX;
            guestDx = (int)(nx / _lastDstW);
            remainderX = nx - (double)guestDx * _lastDstW;

            double ny = (double)hostDy * _lastGuestH + remainderY;
            guestDy = (int)(ny / _lastDstH);
            remainderY = ny - (double)guestDy * _lastDstH;
            return true;
        }

        /// <summary>
        /// Map an ABSOLUTE host-window pixel (an SDL mouse-button coordinate) to a guest-display
        /// pixel, using the geometry of the most recent <see cref="Draw"/> call.
        /// </summary>
        /// <remarks>
        /// This is the absolute counterpart to <see cref="MapHostDeltaToGuest"/>: it is what an
        /// absolute-pointer tap (e.g. the Commodore LCD touch-style app picker) needs.
        /// The framebuffer is drawn as a centred <c>_lastDstW x _lastDstH</c> rectangle at
        /// <c>(_lastDstX, _lastDstY)</c>; a click inside it maps to
        /// <c>guest = (win - dstOrigin) * guestSize / dstSize</c>. A click in the letterbox border
        /// (outside that rectangle) returns <see langword="false"/> so the caller delivers nothing.
        /// </remarks>
        /// <param name="windowX">Horizontal window pixel (SDL <c>button.x</c>).</param>
        /// <param name="windowY">Vertical window pixel (SDL <c>button.y</c>).</param>
        /// <param name="guestX">Resulting horizontal guest-display pixel.</param>
        /// <param name="guestY">Resulting vertical guest-display pixel.</param>
        /// <returns>
        /// <see langword="true"/> when the click falls inside the drawn framebuffer rectangle and the
        /// out values are valid guest pixels; otherwise <see langword="false"/> (before the first
        /// frame, or a click in the letterbox border).
        /// </returns>
        public bool MapWindowPixelToGuest(int windowX, int windowY, out int guestX, out int guestY)
            => MapWindowPixelToGuest(
                windowX, windowY,
                _lastDstX, _lastDstY, _lastDstW, _lastDstH, _lastGuestW, _lastGuestH,
                out guestX, out guestY);

        /// <summary>
        /// Pure window-pixel to guest-pixel mapping given the centred-rectangle geometry, split out so
        /// it can be unit-tested without an SDL renderer (the instance overload feeds it the last frame).
        /// </summary>
        /// <param name="windowX">Horizontal window pixel.</param>
        /// <param name="windowY">Vertical window pixel.</param>
        /// <param name="dstX">Left edge of the drawn framebuffer rectangle, in window pixels.</param>
        /// <param name="dstY">Top edge of the drawn framebuffer rectangle, in window pixels.</param>
        /// <param name="dstW">Width of the drawn framebuffer rectangle, in window pixels.</param>
        /// <param name="dstH">Height of the drawn framebuffer rectangle, in window pixels.</param>
        /// <param name="guestW">Guest framebuffer width, in guest pixels.</param>
        /// <param name="guestH">Guest framebuffer height, in guest pixels.</param>
        /// <param name="guestX">Resulting horizontal guest pixel.</param>
        /// <param name="guestY">Resulting vertical guest pixel.</param>
        /// <returns>
        /// <see langword="true"/> when the click is inside the rectangle; <see langword="false"/> for a
        /// degenerate geometry or a click in the letterbox border.
        /// </returns>
        public static bool MapWindowPixelToGuest(
            int windowX, int windowY,
            int dstX, int dstY, int dstW, int dstH, int guestW, int guestH,
            out int guestX, out int guestY)
        {
            guestX = 0;
            guestY = 0;
            if (guestW <= 0 || guestH <= 0 || dstW <= 0 || dstH <= 0) return false;

            int relX = windowX - dstX;
            int relY = windowY - dstY;
            // Reject clicks in the centred letterbox border — there is no guest pixel there.
            if (relX < 0 || relY < 0 || relX >= dstW || relY >= dstH) return false;

            guestX = relX * guestW / dstW;
            guestY = relY * guestH / dstH;
            return true;
        }

        /// <summary>Destroy the underlying SDL texture. Safe to call repeatedly. Call from the host's machine-detached event so the next attach recreates the texture at the new dimensions.</summary>
        public void Release()
        {
            if (_texture != IntPtr.Zero)
            {
                SDL.DestroyTexture(_texture);
                _texture = IntPtr.Zero;
            }
            _width = _height = 0;
        }
    }
}
