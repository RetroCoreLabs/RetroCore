//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Single-producer/single-consumer ring buffer of host input events.
    /// </summary>
    /// <remarks>
    /// The UI thread enqueues (<see cref="TryEnqueue"/>) keyboard, pointer, and joystick events;
    /// the emulation thread drains them (<see cref="TryDequeue"/>) at the top of each tick and
    /// applies them to the machine. A fixed power-of-two ring avoids per-event allocation and the
    /// enumerator overhead of a managed queue.
    ///
    /// Correctness rests on the strict one-producer/one-consumer contract: the producer owns
    /// <c>_tail</c>, the consumer owns <c>_head</c>, and each publishes its index with
    /// <see cref="Volatile.Write(ref int, int)"/> after the slot write so the other thread never
    /// observes a half-written slot. When the ring is full the newest event is dropped and
    /// <see cref="DroppedCount"/> is incremented — acceptable for high-frequency pointer motion,
    /// which the UI coalesces before enqueueing.
    /// </remarks>
    public sealed class InputEventQueue
    {
        /// <summary>Backing storage; length is a power of two so index wrap is a single mask.</summary>
        private readonly HostInputEvent[] _buffer;

        /// <summary>Wrap mask, equal to capacity minus one.</summary>
        private readonly int _mask;

        /// <summary>Next slot the consumer will read. Owned by the consumer thread.</summary>
        private int _head;

        /// <summary>Next slot the producer will write. Owned by the producer thread.</summary>
        private int _tail;

        /// <summary>Count of events dropped because the ring was full.</summary>
        private long _droppedCount;

        /// <summary>
        /// Initializes a new <see cref="InputEventQueue"/> with the given capacity.
        /// </summary>
        /// <param name="capacity">
        /// Desired minimum capacity; rounded up to the next power of two. Defaults to 1024,
        /// far more than one frame of realistic input.
        /// </param>
        public InputEventQueue(int capacity = 1024)
        {
            int size = RoundUpToPowerOfTwo(capacity < 2 ? 2 : capacity);
            _buffer = new HostInputEvent[size];
            _mask = size - 1;
        }

        /// <summary>
        /// Gets the number of events dropped so far because the ring was full.
        /// </summary>
        /// <value>
        /// A running total of dropped events; useful as a diagnostic, not for control flow.
        /// </value>
        public long DroppedCount
        {
            get { return Interlocked.Read(ref _droppedCount); }
        }

        /// <summary>
        /// Enqueues an event from the producer (UI) thread.
        /// </summary>
        /// <remarks>
        /// Non-blocking. When the ring is full the event is discarded and
        /// <see cref="DroppedCount"/> is incremented.
        /// </remarks>
        /// <param name="evt">
        /// The event to enqueue.
        /// </param>
        /// <returns>
        /// <c>true</c> if the event was stored; <c>false</c> if the ring was full.
        /// </returns>
        public bool TryEnqueue(in HostInputEvent evt)
        {
            int tail = _tail;
            int next = (tail + 1) & _mask;

            if (next == Volatile.Read(ref _head))
            {
                // Ring full — drop the newest event rather than block the UI thread.
                Interlocked.Increment(ref _droppedCount);
                return false;
            }

            _buffer[tail] = evt;
            // Publish the new tail only after the slot is fully written.
            Volatile.Write(ref _tail, next);
            return true;
        }

        /// <summary>
        /// Dequeues the next event on the consumer (emulation) thread.
        /// </summary>
        /// <param name="evt">
        /// On success, the dequeued event; otherwise the default value.
        /// </param>
        /// <returns>
        /// <c>true</c> if an event was returned; <c>false</c> if the ring was empty.
        /// </returns>
        public bool TryDequeue(out HostInputEvent evt)
        {
            int head = _head;

            if (head == Volatile.Read(ref _tail))
            {
                // Ring empty.
                evt = default;
                return false;
            }

            evt = _buffer[head];
            // Publish the advanced head only after reading the slot.
            Volatile.Write(ref _head, (head + 1) & _mask);
            return true;
        }

        /// <summary>
        /// Rounds <paramref name="value"/> up to the next power of two.
        /// </summary>
        /// <param name="value">
        /// A positive value to round.
        /// </param>
        /// <returns>
        /// The smallest power of two greater than or equal to <paramref name="value"/>.
        /// </returns>
        private static int RoundUpToPowerOfTwo(int value)
        {
            int result = 1;
            while (result < value)
            {
                result <<= 1;
            }

            return result;
        }
    }
}
