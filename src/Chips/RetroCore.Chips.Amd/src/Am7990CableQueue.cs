//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Threading;
using RetroCore.Abstractions.Network;

namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// The frames that wait on the cable in front of an Am7990: the host network puts them in from its own thread, and
    /// the chip takes them out on the machine's thread.
    /// </summary>
    /// <remarks>
    /// The chip's state is never touched from the host's thread; this queue is the only thing the two share.
    /// </remarks>
    internal sealed class Am7990CableQueue
    {
        private readonly byte[]?[] _frames = new byte[Slots][];
        private readonly object _lock = new object();

        // Frames in the queue. Changed under the lock only, and read without it by IsEmpty.
        private int _count;

        // The slot of the oldest frame.
        private int _oldest;

        /// <summary>
        /// Bytes in the frame check sequence at the end of every frame on the cable.
        /// </summary>
        public const int FcsBytes = 4;

        // A power of two. The host networks hand over up to 64 frames in one go, and a frame waits here until the cable
        // is free, so there is room for two such bursts.
        private const int Slots = 128;

        /// <summary>
        /// Gets a value indicating whether no frame waits.
        /// </summary>
        /// <remarks>
        /// Read without the lock: the host's thread changes the count only under the lock, and the lock's release
        /// publishes it, so a read of 0 is at worst one clock late. A machine may clock the chip at its CPU clock, and
        /// taking the lock on every clock cost 99% of a Sun-4m SPARCstation 5 run.
        /// </remarks>
        public bool IsEmpty => Volatile.Read(ref _count) == 0;

        /// <summary>
        /// Writes the frame check sequence of some data behind it, in the order the bytes go on the cable.
        /// </summary>
        /// <param name="buffer">
        /// The data, with room for four more bytes after it.
        /// </param>
        /// <param name="length">
        /// The number of data bytes.
        /// </param>
        public static void AppendFcs(Span<byte> buffer, int length)
        {
            uint fcs = EthernetFcs.Compute(buffer.Slice(0, length));
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(length, FcsBytes), fcs);
        }

        /// <summary>
        /// Tells whether the last four bytes of a frame are the right check sequence for the bytes before them.
        /// </summary>
        /// <param name="frame">
        /// The frame with its check sequence.
        /// </param>
        /// <returns>
        /// <c>true</c> when it is right; <c>false</c> when it is wrong or the frame is too short to have one.
        /// </returns>
        public static bool HasRightFcs(ReadOnlySpan<byte> frame)
        {
            int dataBytes = frame.Length - FcsBytes;
            return dataBytes >= 0
                && EthernetFcs.Compute(frame.Slice(0, dataBytes)) == BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(dataBytes));
        }

        /// <summary>
        /// Puts a copy of a frame in the queue, with the check sequence a host network leaves out.
        /// </summary>
        /// <param name="frame">
        /// The frame as the host network delivers it, without a check sequence.
        /// </param>
        /// <returns>
        /// <c>false</c> when the queue is full and the frame is lost.
        /// </returns>
        public bool TryPut(ReadOnlySpan<byte> frame)
        {
            byte[] onTheCable = new byte[frame.Length + FcsBytes];
            frame.CopyTo(onTheCable);
            AppendFcs(onTheCable, frame.Length);
            lock (_lock)
            {
                if (_count == Slots)
                {
                    return false;
                }
                _frames[(_oldest + _count) & (Slots - 1)] = onTheCable;
                _count++;
                return true;
            }
        }

        /// <summary>
        /// Takes the oldest frame out of the queue.
        /// </summary>
        /// <returns>
        /// The frame with its check sequence, or null when none waits.
        /// </returns>
        public byte[]? Take()
        {
            lock (_lock)
            {
                if (_count == 0)
                {
                    return null;
                }
                byte[]? frame = _frames[_oldest];
                _frames[_oldest] = null;
                _oldest = (_oldest + 1) & (Slots - 1);
                _count--;
                return frame;
            }
        }
    }
}
