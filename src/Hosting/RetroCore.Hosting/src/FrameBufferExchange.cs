//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Lock-free triple buffer that hands ARGB framebuffers from the emulation thread to the
    /// UI thread without tearing.
    /// </summary>
    /// <remarks>
    /// <para><b>Why three buffers</b></para>
    /// One producer (the emulation thread) and one consumer (the UI render tick) never block
    /// each other: the producer always has a private buffer to draw into, the consumer always
    /// has a private buffer to read, and a third "mailbox" buffer holds the most recently
    /// completed frame. The producer can publish many frames while the consumer is slow; the
    /// consumer simply picks up the newest one and the intermediate frames are dropped — which
    /// is exactly the right policy for a display (stale frames have no value).
    ///
    /// <para><b>How publication is synchronized</b></para>
    /// A single atomic word <c>_flags</c> encodes the mailbox buffer index (low two bits) plus
    /// a "dirty" bit set when the producer publishes a fresh frame. Producer and consumer swap
    /// their private buffer with the mailbox using one <see cref="Interlocked.Exchange(ref int, int)"/>,
    /// which is a full memory barrier — so the per-buffer width/height written by the producer
    /// are visible to the consumer once it acquires that buffer. There are no locks and no
    /// per-frame allocations.
    ///
    /// <para><b>Resolution changes</b></para>
    /// Each of the three slots carries its own width/height and is grown independently, so a
    /// machine that switches video mode (for example the Atari ST Shifter) never makes the
    /// consumer read a buffer whose dimensions disagree with its pixel count.
    /// </remarks>
    public sealed class FrameBufferExchange
    {
        /// <summary>Number of physical buffers. Three is the minimum for lock-free SPSC hand-off.</summary>
        private const int BufferCount = 3;

        /// <summary>Mask selecting the buffer index out of <c>_flags</c> (indices 0..2 fit in two bits).</summary>
        private const int IndexMask = 0x3;

        /// <summary>Bit in <c>_flags</c> set by the producer to mark an unread fresh frame.</summary>
        private const int DirtyBit = 0x4;

        /// <summary>The three pixel buffers, each ARGB 0xAARRGGBB. Grown lazily per slot.</summary>
        private readonly uint[]?[] _buffers = new uint[BufferCount][];

        /// <summary>Per-slot frame width in pixels.</summary>
        private readonly int[] _width = new int[BufferCount];

        /// <summary>Per-slot frame height in pixels.</summary>
        private readonly int[] _height = new int[BufferCount];

        /// <summary>Per-slot horizontal pixel-aspect factor (how many display pixels wide each source pixel is).</summary>
        private readonly int[] _xFactor = new int[BufferCount];

        /// <summary>Per-slot vertical pixel-aspect factor (how many display pixels tall each source pixel is).</summary>
        private readonly int[] _yFactor = new int[BufferCount];

        /// <summary>Index of the buffer the producer currently draws into. Producer-thread only.</summary>
        private int _back = 1;

        /// <summary>Index of the buffer the consumer currently reads. Consumer-thread only.</summary>
        private int _front;

        /// <summary>
        /// Shared atomic state: low two bits hold the mailbox buffer index, <see cref="DirtyBit"/>
        /// flags an unread fresh frame. Starts pointing at slot 2 with no fresh frame.
        /// </summary>
        private int _flags = 2;

        /// <summary>
        /// Returns a writable span over the producer's private back buffer, sized to
        /// <paramref name="width"/> by <paramref name="height"/>.
        /// </summary>
        /// <remarks>
        /// Call from the emulation thread, copy the machine framebuffer into the returned span,
        /// then call <see cref="Publish"/>. Grows the back buffer when the requested frame is
        /// larger than the slot's current capacity; the buffer is never shrunk, so steady-state
        /// rendering does not allocate.
        /// </remarks>
        /// <param name="width">
        /// Frame width in pixels.
        /// </param>
        /// <param name="height">
        /// Frame height in pixels.
        /// </param>
        /// <param name="xFactor">
        /// Horizontal pixel-aspect factor (display pixels per source pixel). Defaults to 1.
        /// </param>
        /// <param name="yFactor">
        /// Vertical pixel-aspect factor (display pixels per source pixel). Defaults to 1.
        /// </param>
        /// <returns>
        /// A span of exactly <paramref name="width"/> times <paramref name="height"/> pixels.
        /// </returns>
        public Span<uint> BeginWrite(int width, int height, int xFactor = 1, int yFactor = 1)
        {
            int back = _back;
            int length = width * height;

            uint[]? buffer = _buffers[back];
            if (buffer == null || buffer.Length < length)
            {
                buffer = new uint[length];
                _buffers[back] = buffer;
            }

            _width[back] = width;
            _height[back] = height;
            _xFactor[back] = xFactor;
            _yFactor[back] = yFactor;

            return buffer.AsSpan(0, length);
        }

        /// <summary>
        /// Gets the horizontal pixel-aspect factor of the most recently consumed frame.
        /// </summary>
        /// <remarks>
        /// Consumer-thread only; valid after a successful <see cref="TryConsume"/>.
        /// </remarks>
        /// <value>
        /// Display pixels per source pixel horizontally (at least 1).
        /// </value>
        public int FrontXFactor
        {
            get
            {
                int f = _xFactor[_front];
                return f > 0 ? f : 1;
            }
        }

        /// <summary>
        /// Gets whether a frame was published since the consumer last took one, without taking it.
        /// </summary>
        /// <remarks>
        /// Consumer side. A window that draws only when something changed asks this before it
        /// decides to draw; <see cref="TryConsume"/> then takes the frame as before.
        /// </remarks>
        /// <value>
        /// <see langword="true"/> when <see cref="TryConsume"/> would take a new frame now.
        /// </value>
        public bool HasNewFrame => (Volatile.Read(ref _flags) & DirtyBit) != 0;

        /// <summary>
        /// Gets the vertical pixel-aspect factor of the most recently consumed frame.
        /// </summary>
        /// <remarks>
        /// Consumer-thread only; valid after a successful <see cref="TryConsume"/>.
        /// </remarks>
        /// <value>
        /// Display pixels per source pixel vertically (at least 1).
        /// </value>
        public int FrontYFactor
        {
            get
            {
                int f = _yFactor[_front];
                return f > 0 ? f : 1;
            }
        }

        /// <summary>
        /// Publishes the back buffer as the newest frame and takes a fresh buffer to draw into.
        /// </summary>
        /// <remarks>
        /// Producer-thread only. Atomically swaps the back buffer into the mailbox and sets the
        /// dirty bit so the next <see cref="TryConsume"/> picks it up.
        /// </remarks>
        public void Publish()
        {
            // Swap our back buffer into the mailbox; whatever was in the mailbox becomes our
            // new back buffer. The Exchange is a full barrier, so the width/height we wrote
            // above are visible to the consumer when it later acquires this slot.
            int previous = Interlocked.Exchange(ref _flags, DirtyBit | _back);
            _back = previous & IndexMask;
        }

        /// <summary>
        /// Acquires the most recently published frame if one is available since the last call.
        /// </summary>
        /// <remarks>
        /// Consumer-thread only. Returns <c>false</c> (leaving the front buffer untouched) when
        /// no new frame has been published, so the UI can skip a redundant blit.
        /// </remarks>
        /// <param name="buffer">
        /// On success, the ARGB pixel buffer to read; otherwise <c>null</c>.
        /// </param>
        /// <param name="width">
        /// On success, the frame width in pixels; otherwise zero.
        /// </param>
        /// <param name="height">
        /// On success, the frame height in pixels; otherwise zero.
        /// </param>
        /// <returns>
        /// <c>true</c> when a fresh frame was acquired; otherwise <c>false</c>.
        /// </returns>
        public bool TryConsume(out uint[]? buffer, out int width, out int height)
        {
            if ((Volatile.Read(ref _flags) & DirtyBit) == 0)
            {
                // No fresh frame since last consume.
                buffer = null;
                width = 0;
                height = 0;
                return false;
            }

            // Swap our front buffer into the mailbox (clearing the dirty bit because the front
            // index carries no dirty bit); take the freshly published mailbox buffer as our new
            // front. Full barrier makes the producer's pixel writes + dimensions visible here.
            int previous = Interlocked.Exchange(ref _flags, _front);
            _front = previous & IndexMask;

            buffer = _buffers[_front];
            width = _width[_front];
            height = _height[_front];
            return buffer != null;
        }

        /// <summary>
        /// Gets the frame the consumer took last, again, without taking a new one.
        /// </summary>
        /// <remarks>
        /// Consumer-thread only. The engine publishes a display only when its picture changed, so a
        /// window that switches from one source to another (the machine's screen, a console, a
        /// second head) and back must redraw the last frame it took from that source: no new one
        /// arrives while the picture stands still. The front buffer belongs to the consumer, so
        /// reading it again is safe. The pixels are packed, <paramref name="width"/> per row.
        /// </remarks>
        /// <param name="buffer">
        /// The pixels of the last taken frame; null when none was taken yet.
        /// </param>
        /// <param name="width">
        /// The frame width in pixels.
        /// </param>
        /// <param name="height">
        /// The frame height in pixels.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when a frame was taken before.
        /// </returns>
        public bool TryGetFront(out uint[]? buffer, out int width, out int height)
        {
            buffer = _buffers[_front];
            width = _width[_front];
            height = _height[_front];
            return buffer != null && width > 0 && height > 0;
        }
    }
}
