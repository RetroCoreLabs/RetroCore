//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

using RetroCore.Hosting;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Display-only surface that polls a <see cref="FrameBufferExchange"/> and draws its frames.
    /// </summary>
    /// <remarks>
    /// This is the shared rendering mechanism for every display the host shows — the primary screen
    /// (<see cref="EmulatorDisplayControl"/>), each secondary head of a multi-display machine (C128 VDC,
    /// multi-head Sun; <see cref="MachineScreenControl"/>) and the serial-port terminals.
    ///
    /// <para>A UI-thread timer (~60 Hz) calls <see cref="FrameBufferExchange.TryConsume"/>; a fresh
    /// frame is copied into a reused <see cref="WriteableBitmap"/> and the control invalidated, so an
    /// idle display costs no redraw and the emulation thread is never blocked. The framebuffer is
    /// ARGB (<c>0xAARRGGBB</c>), which on a little-endian host is exactly
    /// <see cref="PixelFormat.Bgra8888"/>, so the copy is a straight memory move. Pixels are drawn
    /// nearest-neighbour unless <see cref="Smoothing"/> is on, fitted by <see cref="ScalingMode"/>
    /// (see <see cref="DisplayScaling"/>), centred and letterboxed where the mode leaves room.</para>
    /// </remarks>
    public class FrameSurfaceControl : Control
    {
        /// <summary>UI-thread timer that polls for new frames.</summary>
        private readonly DispatcherTimer _timer;

        /// <summary>
        /// True between <see cref="StartRendering"/> and <see cref="StopRendering"/>: the timer
        /// runs whenever the control is in the visual tree.
        /// </summary>
        private bool _renderingWanted;

        /// <summary>The framebuffer hand-off this surface draws, or <c>null</c> when detached.</summary>
        private FrameBufferExchange? _source;

        /// <summary>The reused bitmap the framebuffer is copied into, or <c>null</c> before the first frame.</summary>
        private WriteableBitmap? _bitmap;

        /// <summary>Current bitmap width in pixels.</summary>
        private int _bitmapWidth;

        /// <summary>Current bitmap height in pixels.</summary>
        private int _bitmapHeight;

        /// <summary>Horizontal pixel-aspect factor of the current frame (display px per source px).</summary>
        private int _xFactor = 1;

        /// <summary>Vertical pixel-aspect factor of the current frame.</summary>
        private int _yFactor = 1;

        /// <summary>Whether bilinear (smooth) upscaling is enabled; default crisp nearest-neighbour.</summary>
        private bool _smoothing;

        /// <summary>Backing field for <see cref="ScalingMode"/>.</summary>
        private DisplayScalingMode _scalingMode = DisplayScaling.DefaultMode;

        /// <summary>
        /// How the framebuffer is fitted into this control.
        /// </summary>
        /// <value>
        /// <see cref="DisplayScaling.DefaultMode"/> (keep aspect ratio, letterboxed) by default.
        /// It was <see cref="DisplayScalingMode.Integer"/> before the host had a global display
        /// setting; the main window now sets it from Preferences.
        /// </value>
        /// <remarks>
        /// Setting it redraws at once, so a change made in Preferences shows without waiting for
        /// the machine's next frame — a machine sitting at a still screen may not send one.
        /// </remarks>
        public DisplayScalingMode ScalingMode
        {
            get => _scalingMode;
            set
            {
                if (_scalingMode == value) return;
                _scalingMode = value;
                InvalidateVisual();
            }
        }

        /// <summary>Effective horizontal display px per source px at the last render (scale × XFactor), for pointer mapping.</summary>
        protected double RenderScaleX { get; private set; } = 1;

        /// <summary>
        /// Gets a value indicating whether a machine picture is shown (a frame has arrived).
        /// Before that nothing is drawn, so the pointer has no picture to move into.
        /// </summary>
        public bool HasPicture => _bitmap != null && _bitmapWidth > 0 && _bitmapHeight > 0;

        /// <summary>Effective vertical display px per source px at the last render (scale × YFactor), for pointer mapping.</summary>
        protected double RenderScaleY { get; private set; } = 1;

        /// <summary>Horizontal letterbox offset used at the last render, in control pixels.</summary>
        protected double RenderOffsetX { get; private set; }

        /// <summary>Vertical letterbox offset used at the last render, in control pixels.</summary>
        protected double RenderOffsetY { get; private set; }

        /// <summary>
        /// Enables bilinear upscaling instead of crisp nearest-neighbour. Default
        /// <c>false</c> (crisp) so pixel-art machines are never blurred. A host may turn
        /// it on for soft-CRT-style displays such as BBC MODE 7 teletext, mirroring how
        /// BeebEm applies smoothing to its teletext output.
        /// </summary>
        public bool Smoothing
        {
            get => _smoothing;
            set
            {
                if (_smoothing == value)
                {
                    return;
                }
                _smoothing = value;
                RenderOptions.SetBitmapInterpolationMode(
                    this,
                    value ? BitmapInterpolationMode.HighQuality : BitmapInterpolationMode.None);
                InvalidateVisual();
            }
        }

        /// <summary>
        /// Initializes the surface and its frame-polling timer (not yet started).
        /// </summary>
        public FrameSurfaceControl()
        {
            // Crisp upscaling by default — never blur retro pixels unless asked.
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1000.0 / 60.0),
            };
            _timer.Tick += OnTimerTick;
        }

        /// <summary>
        /// Sets the framebuffer exchange this surface draws.
        /// </summary>
        /// <param name="source">
        /// The exchange to poll, or <c>null</c> to draw nothing.
        /// </param>
        public void SetSource(FrameBufferExchange? source)
        {
            _source = source;
        }

        /// <summary>
        /// Gets the frame exchange this surface draws from, or null (for tests).
        /// </summary>
        public FrameBufferExchange? SourceForTests => _source;

        /// <summary>
        /// Runs one tick of the frame timer now (for headless tests).
        /// </summary>
        /// <remarks>
        /// Avalonia's headless platform runs a controlled clock that real time does not advance, so
        /// the 60 Hz DispatcherTimer never fires there (see MacFinderScreenshotTests). A test pumps
        /// the surface with this instead; it is the same code the timer runs.
        /// </remarks>
        public void PollFrameForTests()
        {
            OnTimerTick(null, EventArgs.Empty);
        }

        /// <summary>
        /// Starts polling for frames.
        /// </summary>
        public void StartRendering()
        {
            _renderingWanted = true;
            _timer.Start();
        }

        /// <summary>
        /// Blanks the surface — discards any pending frame and drops the bitmap, so the previous
        /// machine's image is not left on screen after a switch until the new machine draws.
        /// </summary>
        public void ClearSurface()
        {
            // Drain any frame still sitting in the exchange (the old machine's last frame).
            if (_source != null)
            {
                while (_source.TryConsume(out _, out _, out _))
                {
                }
            }

            _bitmap = null;
            _bitmapWidth = 0;
            _bitmapHeight = 0;
            InvalidateVisual();
        }

        /// <summary>
        /// Stops polling for frames.
        /// </summary>
        public void StopRendering()
        {
            _renderingWanted = false;
            _timer.Stop();
        }

        /// <summary>
        /// Draws the current framebuffer bitmap, scaled and centred within the control bounds.
        /// </summary>
        /// <param name="context">
        /// The drawing context.
        /// </param>
        public override void Render(DrawingContext context)
        {
            base.Render(context);

            WriteableBitmap? bitmap = _bitmap;
            if (bitmap == null || _bitmapWidth <= 0 || _bitmapHeight <= 0)
            {
                return;
            }

            double boundsWidth = Bounds.Width;
            double boundsHeight = Bounds.Height;
            if (boundsWidth <= 0 || boundsHeight <= 0)
            {
                return;
            }

            if (!DisplayScaling.Compute(
                    _bitmapWidth, _bitmapHeight, _xFactor, _yFactor,
                    boundsWidth, boundsHeight, ScalingMode,
                    out double scaleX, out double scaleY,
                    out double offsetX, out double offsetY))
            {
                return;
            }

            double drawWidth = _bitmapWidth * scaleX;
            double drawHeight = _bitmapHeight * scaleY;

            // Remember the geometry so pointer motion (in subclasses) can map to guest pixels.
            RenderScaleX = scaleX;
            RenderScaleY = scaleY;
            RenderOffsetX = offsetX;
            RenderOffsetY = offsetY;

            Rect source = new Rect(0, 0, _bitmapWidth, _bitmapHeight);
            Rect destination = new Rect(offsetX, offsetY, drawWidth, drawHeight);
            if (_smoothing || (scaleX >= 1.0 && scaleY >= 1.0))
            {
                context.DrawImage(bitmap, source, destination);
                return;
            }

            // Made smaller with no smoothing, whole dots and thin lines of the picture would be left out.
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            {
                context.DrawImage(bitmap, source, destination);
            }
        }

        /// <summary>
        /// Stops the timer when the control leaves the visual tree.
        /// </summary>
        /// <param name="e">
        /// Event data.
        /// </param>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _timer.Stop();
            base.OnDetachedFromVisualTree(e);
        }

        /// <summary>
        /// Starts the timer again when the control comes back into the visual tree while rendering
        /// is wanted.
        /// </summary>
        /// <remarks>
        /// The dock takes the screen out of the tree and puts it back when it lays itself out again
        /// (a terminal tab or the Operator panel strip appearing). The timer stopped on the way out
        /// and nothing started it again, so the screen kept the last picture it had for good: the
        /// S/370's console banner, with no HELLO and no MVS text after it (2026-12-02).
        /// </remarks>
        /// <param name="e">
        /// Event data.
        /// </param>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (_renderingWanted) _timer.Start();
        }

        /// <summary>
        /// Polls the source for a fresh frame and invalidates the control when one arrives.
        /// </summary>
        /// <param name="sender">
        /// The timer.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        /// <summary>
        /// Called once per frame tick, before any frame is consumed. Does nothing by default.
        /// </summary>
        protected virtual void OnFrameTick()
        {
        }

        private void OnTimerTick(object? sender, EventArgs e)
        {
            // Per-frame hook for subclasses (console paste drip); runs even with no frame source.
            OnFrameTick();

            FrameBufferExchange? source = _source;
            if (source == null)
            {
                return;
            }

            if (source.TryConsume(out uint[]? buffer, out int width, out int height) && buffer != null)
            {
                // Pixel-aspect factors travel with the consumed frame (set by the engine).
                _xFactor = source.FrontXFactor;
                _yFactor = source.FrontYFactor;
                UploadFrame(buffer, width, height);
                InvalidateVisual();
            }
        }

        /// <summary>
        /// Copies a freshly consumed frame into the bitmap, growing it on a resolution change.
        /// </summary>
        /// <param name="buffer">
        /// ARGB pixel buffer of length at least <paramref name="width"/> times <paramref name="height"/>.
        /// </param>
        /// <param name="width">
        /// Frame width in pixels.
        /// </param>
        /// <param name="height">
        /// Frame height in pixels.
        /// </param>
        private unsafe void UploadFrame(uint[] buffer, int width, int height)
        {
            if (_bitmap == null || _bitmapWidth != width || _bitmapHeight != height)
            {
                _bitmap = new WriteableBitmap(
                    new PixelSize(width, height),
                    new Vector(96, 96),
                    PixelFormat.Bgra8888,
                    AlphaFormat.Opaque);
                _bitmapWidth = width;
                _bitmapHeight = height;
            }

            using (ILockedFramebuffer locked = _bitmap.Lock())
            {
                int rowBytes = locked.RowBytes;
                byte* destBase = (byte*)locked.Address;

                fixed (uint* srcBase = buffer)
                {
                    // Copy row by row to honour the bitmap stride (which may exceed width*4).
                    int srcRowBytes = width * 4;
                    for (int y = 0; y < height; y++)
                    {
                        byte* srcRow = (byte*)(srcBase + (y * width));
                        byte* destRow = destBase + (y * rowBytes);
                        Buffer.MemoryCopy(srcRow, destRow, rowBytes, srcRowBytes);
                    }
                }
            }
        }
    }
}
