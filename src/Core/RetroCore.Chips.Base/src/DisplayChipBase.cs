//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus.Memory;

namespace RetroCore.Chips.Base
{
    /// <summary>Named delegate for video sync signal transitions (VSYNC / HSYNC).</summary>
    /// <param name="isActive">True when the sync signal is asserted (high), false when deasserted (low).</param>
    public delegate void SyncSignalEventHandler(bool isActive);

    /// <summary>
    /// Abstract base for every display chip in the RetroCoreLabs ecosystem.
    /// Derives from <see cref="MemoryBase"/> so the chip's VRAM surface is
    /// immediately usable as an <see cref="IMemoryDevice"/> (machines attach it
    /// via <c>MachineBuilder.Memory().Chip(...)</c>), and implements
    /// <see cref="IDisplayChip"/> so the host UI can discover the chip and
    /// pull framebuffers.
    ///
    /// <para>Subclasses own the rendering logic — this base handles the
    /// boilerplate (framebuffer storage, capabilities / statistics structs,
    /// VSYNC / HSYNC events, <see cref="HasNewFrame"/> latch).</para>
    ///
    /// <para>Implements <see cref="ISchedulableDevice"/> (mirroring
    /// <c>ChipBase</c>) so a display chip can be registered directly with the
    /// machine's <c>DeviceScheduler</c> — no per-machine adapter. The default
    /// <see cref="Clock(in SchedulerTick)"/> forwards to the parameterless
    /// <see cref="Tick"/>, which is a no-op unless a derived chip overrides it
    /// (e.g. the RBV, which counts sub-frame ticks to drive its two-phase VBL
    /// signal). A display chip that is never scheduler-registered (e.g. MacVDC)
    /// simply inherits the no-op Tick and behaves exactly as before.</para>
    /// </summary>
    public abstract class DisplayChipBase : MemoryBase, IDisplayChip, ISchedulableDevice
    {
        /// <summary>Framebuffer — ARGB packed 0xAARRGGBB per pixel. Derived chips allocate and populate.</summary>
        protected uint[]? _displayBuffer;

        /// <summary>Capabilities surface — populated by derived chip in its constructor or <see cref="InitDisplay"/>.</summary>
        protected DisplayCapabilities _capabilities;

        /// <summary>Running statistics surface — frame count, current FPS, mode string.</summary>
        protected DisplayStatistics _displayStats;

        /// <summary>
        /// Live frame counter + actual-FPS tracker. Updated by
        /// <see cref="RecordFrameRendered"/>; the values are copied into
        /// <see cref="_displayStats"/> on every call so
        /// <see cref="GetDisplayStatistics"/> always returns the latest.
        /// </summary>
        protected readonly FrameRateTracker _frameTracker = new FrameRateTracker();

        private bool _hasNewFrame;

        /// <summary>Raised when the vertical sync signal changes state. Fires twice per frame (rising + falling edge).</summary>
        public event SyncSignalEventHandler? OnVsync;

        /// <summary>Raised when the horizontal sync signal changes state. Fires twice per scanline.</summary>
        public event SyncSignalEventHandler? OnHsync;

        /// <inheritdoc/>
        /// <remarks>Raised by <see cref="HasFrame"/>.</remarks>
        public event PictureDoneHandler? PictureDone;

        /// <summary>Accessor that derived types in other assemblies can use to swap the backing framebuffer.</summary>
        protected uint[]? Framebuffer
        {
            get => _displayBuffer;
            set => _displayBuffer = value;
        }

        /// <inheritdoc cref="MemoryBase(uint, uint, string)"/>
        protected DisplayChipBase(uint startAddress, uint length, string name) : base(startAddress, length, name)
        {
            _displayStats = new DisplayStatistics
            {
                FrameCount = 0,
                CurrentFPS = 0.0,
                VideoMode = "Unknown"
            };
            _capabilities = new DisplayCapabilities();
        }

        /// <inheritdoc/>
        public DisplayCapabilities Capabilities => _capabilities;

        /// <inheritdoc/>
        public DisplayStatistics GetDisplayStatistics() => _displayStats;

        /// <summary>Reset the common chunks of display state — frame count, FPS, mode. Subclasses typically call this from their own <see cref="MemoryBase.Reset"/> override in addition to chip-specific reset logic.</summary>
        public void ResetVideoChip()
        {
            _hasNewFrame = false;
            _displayStats.FrameCount = 0;
            _displayStats.CurrentFPS = 0.0;
            _displayStats.DroppedFrames = 0;
            _displayStats.LastFrameTime = 0.0;
            _displayStats.VideoMode = "Unknown";
            _capabilities.FrameCount = 0;
            _frameTracker.Reset();
        }

        /// <summary>
        /// Record that the chip just finished rendering a full frame.
        /// Increments <see cref="FrameRateTracker.FrameCount"/>, refreshes
        /// the live FPS measurement over a 1-second sliding window, and
        /// mirrors the values into <see cref="_displayStats"/> +
        /// <see cref="_capabilities"/> so <see cref="GetDisplayStatistics"/>
        /// always returns the latest. Subclasses call this once per
        /// completed frame (typically alongside <see cref="HasFrame"/> and
        /// <see cref="VSync"/>).
        /// </summary>
        protected void RecordFrameRendered()
        {
            _frameTracker.RecordFrame();
            _displayStats.FrameCount = _frameTracker.FrameCount;
            _displayStats.CurrentFPS = _frameTracker.CurrentFPS;
            _displayStats.LastFrameTime = _frameTracker.LastFrameTimeMs;
            _displayStats.DroppedFrames = _frameTracker.DroppedFrames;
            _capabilities.FrameCount = (int)_frameTracker.FrameCount;
        }

        /// <summary>
        /// Record that the chip skipped a frame (host is running behind
        /// real-time). Updates <see cref="FrameRateTracker.DroppedFrames"/>
        /// and mirrors into <see cref="_displayStats"/>.
        /// </summary>
        protected void RecordFrameDropped()
        {
            _frameTracker.RecordDroppedFrame();
            _displayStats.DroppedFrames = _frameTracker.DroppedFrames;
        }

        /// <summary>Raise the HSync event. Typically called from the chip's rendering loop when the horizontal beam transitions.</summary>
        public void HSync(bool isActive = true) => OnHsync?.Invoke(isActive);

        /// <summary>Raise the VSync event. Typically called from the chip's rendering loop at the end of a visible frame.</summary>
        public void VSync(bool isActive = true) => OnVsync?.Invoke(isActive);

        /// <summary>Flag that a new frame is available so the UI's next <see cref="HasNewFrame"/> read returns true.</summary>
        /// <param name="state"><see langword="true"/> when a picture is finished, which also raises <see cref="PictureDone"/>; <see langword="false"/> to take the flag back.</param>
        public void HasFrame(bool state = true)
        {
            _hasNewFrame = state;
            if (state)
            {
                PictureDone?.Invoke();
            }
        }

        /// <summary>Optional hook for derived chips that need explicit screen-size setup post-construction. Default is a no-op.</summary>
        public virtual void InitDisplay(int screenWidth, int screenHeight) { }

        /// <inheritdoc/>
        public virtual uint[]? GetDisplayBuffer() => _displayBuffer;

        /// <inheritdoc/>
        /// <remarks>
        /// Delegates to the virtual <see cref="GetDisplayBuffer"/> rather than reading
        /// <c>_displayBuffer</c> directly, so chips that override <see cref="GetDisplayBuffer"/> with
        /// a lazy pixel decode into their own buffer (e.g. the Atari ST Shifter, which fills its
        /// <c>Framebuffer</c> only when pulled) are honoured on the span path too. Reading the base
        /// field directly returned an empty span for those chips, so a host that consumed frames via
        /// the span (the threaded EmulationEngine) saw nothing while one using the array worked.
        /// </remarks>
        public ReadOnlySpan<uint> GetDisplayBufferSpan()
        {
            uint[]? buffer = GetDisplayBuffer();
            return buffer is null ? default : buffer.AsSpan();
        }

        /// <inheritdoc/>
        public virtual void SetActive(bool active) => _capabilities.IsActive = active;

        /// <summary>Reading the flag clears it — UI loops poll this to skip redundant draws.</summary>
        /// <inheritdoc/>
        /// <remarks>
        /// Virtual so a render-on-read chip (MacVDC) can opt in. Default <see langword="false"/>:
        /// most chips latch a frame from their own timing, and the host is right to skip a pull
        /// when nothing has changed.
        /// </remarks>
        public virtual bool RendersOnBufferRead => false;

        /// <inheritdoc/>
        public virtual bool HasNewFrame
        {
            get
            {
                bool result = _hasNewFrame;
                _hasNewFrame = false;
                return result;
            }
        }

        /// <summary>
        /// Advance the chip by one scheduler tick. Default implementation is a
        /// no-op; display chips that participate in frequency-based scheduling
        /// (e.g. the RBV, which counts sub-frame ticks to drive its two-phase
        /// VBL signal) override this. Mirrors <c>ChipBase.Tick</c> so a display
        /// chip can be registered with <c>DeviceScheduler</c> directly.
        /// </summary>
        public virtual void Tick()
        {
        }

        /// <summary>
        /// <see cref="ISchedulableDevice"/> entry point. Default implementation
        /// forwards to <see cref="Tick"/>, ignoring the tick payload — sufficient
        /// for every display chip whose advance is "one step per scheduled tick".
        /// Override directly when the tick's emulated nanoseconds or CPU-tick
        /// counter is needed. Mirrors <c>ChipBase.Clock</c>.
        /// </summary>
        /// <param name="tick">The scheduler tick payload (emulated time + CPU-tick counter).</param>
        public virtual void Clock(in SchedulerTick tick) => Tick();
    }
}
