//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Rendering cadence a display chip uses — informational only; the actual
    /// rendering is performed internally by the chip implementation. The UI
    /// uses this to decide whether to pull frames on a coarse schedule (Frame)
    /// or fine schedule (Pixel / Scanline).
    /// </summary>
    public enum DisplayRenderingMode
    {
        /// <summary>Entire frame rendered in one go (50/60 Hz).</summary>
        Frame,
        /// <summary>Pixel-level rendering — cycle-accurate timing (VIC-II, etc.).</summary>
        Pixel,
        /// <summary>Scanline-at-a-time rendering.</summary>
        Scanline
    }

    /// <summary>High-level classification of a display for UI organisation.</summary>
    public enum DisplayType
    {
        /// <summary>Primary graphics display (VIC-II, VGA, etc.).</summary>
        Primary,
        /// <summary>Secondary graphics display (C128 VDC, etc.).</summary>
        Secondary,
        /// <summary>Text-only display (80-column text, terminal).</summary>
        Text,
        /// <summary>Monochrome display (green / amber).</summary>
        Monochrome,
        /// <summary>Debug / diagnostic overlay.</summary>
        Debug
    }

    /// <summary>Description of a display chip's capabilities — consumed by the UI to select the active display and size its window.</summary>
    public struct DisplayCapabilities
    {
        /// <summary>Native pixel width.</summary>
        public int Width { get; set; }

        /// <summary>Native pixel height.</summary>
        public int Height { get; set; }

        /// <summary>
        /// DYNAMIC horizontal pixel-aspect / upscale factor for the CURRENT video
        /// mode (0 = not provided → the host falls back to the static
        /// <c>[Machine].XFactor</c>). A chip whose native resolution changes at
        /// runtime (e.g. the Atari ST Shifter switching low ↔ high res) sets this
        /// each frame so the host scales the framebuffer correctly per mode instead
        /// of using a single fixed factor. <c>Width * XFactor</c> is the constant
        /// logical display width.
        /// </summary>
        public int XFactor { get; set; }

        /// <summary>
        /// DYNAMIC vertical pixel-aspect / upscale factor for the current video
        /// mode (0 = not provided → host uses the static <c>[Machine].YFactor</c>).
        /// See <see cref="XFactor"/>.
        /// </summary>
        public int YFactor { get; set; }

        /// <summary>Recommended UI scale factor.</summary>
        public int ScaleFactor { get; set; }

        /// <summary>Refresh rate in Hz (50 for PAL, 60 for NTSC).</summary>
        public double RefreshRate { get; set; }

        /// <summary>Number of simultaneously-displayable colours.</summary>
        public int ColorDepth { get; set; }

        /// <summary>Human-readable display name used in UI selection menus.</summary>
        public string DisplayName { get; set; }

        /// <summary>High-level display classification.</summary>
        public DisplayType Type { get; set; }

        /// <summary>Whether this display is currently active/visible (relevant for multi-display machines like the C128).</summary>
        public bool IsActive { get; set; }

        /// <summary>Priority for default-display selection — higher wins.</summary>
        public int Priority { get; set; }

        /// <summary>Current video-mode description ("40x25 Text", "320x200 Graphics", etc.).</summary>
        public string VideoMode { get; set; }

        /// <summary>Frames rendered since last reset.</summary>
        public int FrameCount { get; set; }

        /// <summary>Rendering cadence used by this chip.</summary>
        public DisplayRenderingMode RenderingMode { get; set; }

        /// <summary>
        /// Every video mode the chip is capable of, in chip-defined order.
        /// Empty when the chip has a single fixed mode. Surfaced by the Cli
        /// <c>video.info</c> command so users can see what the chip CAN do,
        /// not just what it's doing right now.
        /// <para>
        /// Examples:
        /// <list type="bullet">
        ///   <item><description>MC6847: 8 entries (AlphaSemigraphics4, AlphaSemigraphics6, Semigraphics4, Semigraphics6, GraphicsG1C, GraphicsR1, GraphicsG1R, GraphicsR2).</description></item>
        ///   <item><description>VIC-II: text 40×25, bitmap 320×200, multicolour bitmap 160×200, extended-colour text, ...</description></item>
        ///   <item><description>MC6845: depends on register programming (open-ended) — typically left empty.</description></item>
        /// </list>
        /// </para>
        /// </summary>
        public string[]? SupportedVideoModes { get; set; }

        /// <summary>
        /// Crystal / master-oscillator frequency that ultimately drives this
        /// chip, in Hz. Different from <c>[Chip].Frequency</c> which is the
        /// chip's own operating clock — the crystal is upstream and often
        /// divides down to multiple chip clocks (e.g., Dragon master crystal
        /// 14.31818 MHz → /4 = 3.579545 MHz VDG clock → /16 = 0.895 MHz CPU).
        /// 0 means "not specified".
        /// </summary>
        public long CrystalHz { get; set; }
    }

    /// <summary>Performance + diagnostic counters for the most recent rendering window.</summary>
    public struct DisplayStatistics
    {
        /// <summary>Total frames rendered since reset.</summary>
        public long FrameCount { get; set; }

        /// <summary>Current frames-per-second measurement.</summary>
        public double CurrentFPS { get; set; }

        /// <summary>Frames dropped / skipped.</summary>
        public long DroppedFrames { get; set; }

        /// <summary>Last frame render time in milliseconds.</summary>
        public double LastFrameTime { get; set; }

        /// <summary>Current video mode or status string.</summary>
        public string VideoMode { get; set; }
    }

    /// <summary>
    /// Told when a display chip has finished drawing a picture.
    /// </summary>
    public delegate void PictureDoneHandler();

    /// <summary>
    /// Contract implemented by any chip that generates pixel output the host
    /// UI needs to display. Exposed uniformly so the host can discover all
    /// display chips on a machine (useful for machines with multiple displays)
    /// without machine-specific knowledge.
    /// </summary>
    public interface IDisplayChip : IChip
    {
        /// <summary>
        /// Current framebuffer pixel array. Stable reference until the chip's
        /// video mode or geometry changes. Pixels are typically ARGB-packed
        /// (<c>0xAARRGGBB</c>).
        /// </summary>
        uint[]? GetDisplayBuffer();

        /// <summary>Stable span over the framebuffer. Default implementation wraps <see cref="GetDisplayBuffer"/>; overrides can skip the extra indirection on hot paths.</summary>
        ReadOnlySpan<uint> GetDisplayBufferSpan()
        {
            uint[]? b = GetDisplayBuffer();
            return b is null ? default : b.AsSpan();
        }

        /// <summary>Display capabilities and properties.</summary>
        DisplayCapabilities Capabilities { get; }

        /// <summary>True when a new frame is ready since the last <see cref="GetDisplayBuffer"/> call — lets the UI skip redundant renders.</summary>
        bool HasNewFrame { get; }

        /// <summary>
        /// True when this chip only produces a frame — and only sets <see cref="HasNewFrame"/> — as
        /// a side effect of <see cref="GetDisplayBuffer"/> being called.
        /// </summary>
        /// <value><see langword="false"/> for a chip that latches a frame from its own timing.</value>
        /// <remarks>
        /// <para><b>Why a host must honour this.</b> The usual pattern is: the chip latches a new
        /// frame on VSYNC, and the host checks <see cref="HasNewFrame"/> to avoid pulling and
        /// blitting a screen that has not changed. A chip that RENDERS ON READ inverts that. The
        /// Mac's MacVDC builds its framebuffer by walking main RAM inside
        /// <see cref="GetDisplayBuffer"/> and sets the latch at the end of that walk, so the latch
        /// can never be true before the buffer is read.</para>
        /// <para>A host that gates the read on the latch therefore deadlocks: latch is false, so it
        /// does not read; it does not read, so the latch stays false. The screen is black for ever
        /// and nothing reports an error. That is exactly what happened to the Mac Classic — it
        /// worked in the SDL host, whose blitter pulls the buffer every frame without consulting
        /// the latch at all, and showed nothing everywhere else.</para>
        /// <para>Default is <see langword="false"/>, so existing chips are unaffected.</para>
        /// </remarks>
        bool RendersOnBufferRead => false;

        /// <summary>
        /// Raised by the chip, from its own timing, at the moment it has finished drawing a picture.
        /// </summary>
        /// <remarks>
        /// A host uses it to stop running the machine there, so it shows whole pictures at even times.
        /// Optional: a chip that has no such moment (it draws when its buffer is read, or only when
        /// something changed) does not implement it, and the host runs that machine in frames of a
        /// fixed length. The handler must be short; it runs inside the chip's clock.
        /// </remarks>
        event PictureDoneHandler? PictureDone
        {
            add { }
            remove { }
        }

        /// <summary>Performance / diagnostic counters.</summary>
        DisplayStatistics GetDisplayStatistics();

        /// <summary>Mark the display active or inactive — used by machines with multiple displays where only one is shown at a time.</summary>
        void SetActive(bool active);
    }
}
