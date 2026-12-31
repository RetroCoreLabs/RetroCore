//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Threading;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.Common;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Named delegate fired when <see cref="MemoryStreamer.ProcessEvents"/>
    /// hands a batch of events to a subscriber. Replaces the legacy
    /// <c>Action{ReadOnlySpan{MemoryAccessEvent}}</c> signature
    /// per the project's named-delegate rule.
    /// </summary>
    /// <param name="events">Slice of recorded events, owned by the streamer — do not retain past the callback return.</param>
    public delegate void MemoryEventsBatchHandler(ReadOnlySpan<MemoryAccessEvent> events);

    /// <summary>
    /// Zero-allocation memory-access streamer for debugger frontends.
    /// <list type="bullet">
    ///   <item><description>Lock-free ring buffer (buffer size must be a power of 2).</description></item>
    ///   <item><description>Drop-oldest-on-overflow so the hot path never blocks.</description></item>
    ///   <item><description>Batch processing so the UI thread amortises delivery.</description></item>
    ///   <item><description>Exception-safe — a throwing subscriber is logged and swallowed.</description></item>
    /// </list>
    /// Attach an instance to <see cref="SystemBus.MemoryStreamer"/> (or any
    /// <see cref="Abstractions.ISystemBus.MemoryStreamer"/>) to start recording. The bus
    /// records events only when <see cref="IsEnabled"/> is true, so a null /
    /// disabled streamer costs one branch per access.
    /// </summary>
    public sealed class MemoryStreamer : IMemoryStreamer, IDisposable
    {
        // Ring buffer for zero-allocation storage
        private readonly MemoryAccessEvent[] _ringBuffer;
        private readonly int _bufferMask;   // bufferSize - 1 for fast modulo
        private readonly int _bufferSize;
        private readonly ArrayPool<MemoryAccessEvent> _arrayPool;

        // Thread-safe indices
        private volatile int _writeIndex;
        private int _readIndex;             // Only the read thread mutates this.

        // Statistics
        private long _totalEventsRecorded;
        private long _totalEventsDropped;

        /// <summary>Subscriber fired on each <see cref="ProcessEvents"/> call when at least one event is available.</summary>
        public MemoryEventsBatchHandler? OnEventsBatch;

        /// <summary>
        /// A streamer that was in the bus's slot before this one and still wants every access (a
        /// running bus trace, see <see cref="MemoryBusTrace"/>): each access is handed on to it
        /// after this streamer has queued it, enabled or not. Null hands nothing on.
        /// </summary>
        public IMemoryStreamer? Next { get; set; }

        /// <summary>
        /// Enable/disable recording. When false, <see cref="RecordMemoryAccess(uint, uint, MemoryAccessType, int)"/> returns on the very first branch so the overhead is one compare per access.
        /// </summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>Total number of memory access events recorded since construction / last <see cref="Clear"/>.</summary>
        public long TotalEventsRecorded => _totalEventsRecorded;

        /// <summary>Total number of events dropped because the ring buffer filled up.</summary>
        public long TotalEventsDropped => _totalEventsDropped;

        /// <summary>Events currently available for processing. Always at least 0.</summary>
        public int AvailableEvents => Math.Max(0, (_writeIndex - _readIndex) & int.MaxValue);

        /// <summary>Capacity of the ring buffer (events).</summary>
        public int BufferSize => _bufferSize;

        /// <summary>Construct a streamer with a ring buffer of <paramref name="bufferSize"/> events. <paramref name="bufferSize"/> must be a power of 2 — 65536 is typical for a debugger UI.</summary>
        public MemoryStreamer(int bufferSize = 65536)
        {
            if (bufferSize <= 0 || (bufferSize & (bufferSize - 1)) != 0)
                throw new ArgumentException($"Buffer size must be a power of 2, got {bufferSize}");

            _bufferSize = bufferSize;
            _bufferMask = bufferSize - 1;
            _arrayPool = ArrayPool<MemoryAccessEvent>.Shared;

            _ringBuffer = _arrayPool.Rent(bufferSize);
            Array.Clear(_ringBuffer, 0, bufferSize);
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
        {
            RecordMemoryAccess(address, value, accessType, MemoryAccessEvent.NoSpace);
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
        {
            Next?.RecordMemoryAccess(address, value, accessType, space);
            if (IsEnabled) Keep(new MemoryAccessEvent(address, value, accessType, space));
        }

        /// <inheritdoc/>
        public void RecordChipAccess(uint address, uint value, MemoryAccessType accessType, int space, int chip)
        {
            Next?.RecordChipAccess(address, value, accessType, space, chip);
            if (IsEnabled) Keep(new MemoryAccessEvent(address, value, accessType | MemoryAccessType.DMA, space, chip));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Keep(in MemoryAccessEvent access)
        {
            // Interlocked.Increment returns the NEW value; subtract 1 so the
            // first write lands at ring[0], matching the reader's 0-based
            // walk from _readIndex.
            int writePos = (Interlocked.Increment(ref _writeIndex) - 1) & _bufferMask;
            _ringBuffer[writePos] = access;
            Interlocked.Increment(ref _totalEventsRecorded);

            int currentRead = _readIndex;
            int currentWrite = _writeIndex;
            if (((currentWrite - currentRead) & int.MaxValue) > _bufferSize)
            {
                Interlocked.Increment(ref _totalEventsDropped);
            }
        }

        /// <summary>Hand available events to <see cref="OnEventsBatch"/>. Call from a UI thread at a fixed cadence (20–60 Hz).</summary>
        /// <param name="maxBatchSize">Cap on events delivered this call (default: unlimited).</param>
        /// <returns>Number of events delivered.</returns>
        public int ProcessEvents(int maxBatchSize = int.MaxValue)
        {
            if (OnEventsBatch == null) return 0;

            int currentWrite = _writeIndex;
            int availableEvents = (currentWrite - _readIndex) & int.MaxValue;
            if (availableEvents == 0) return 0;

            // More came than the ring holds: the oldest slots were written over (and counted in
            // TotalEventsDropped as they were), so only the newest ring-full is still there. Skip
            // the rest; walking the whole distance would hand over every slot several times.
            if (availableEvents > _bufferSize)
            {
                _readIndex = (_readIndex + (availableEvents - _bufferSize)) & int.MaxValue;
                availableEvents = _bufferSize;
            }

            int eventsToProcess = Math.Min(availableEvents, maxBatchSize);
            MemoryAccessEvent[] tempBuffer = _arrayPool.Rent(eventsToProcess);

            try
            {
                int copied = 0;
                for (int i = 0; i < eventsToProcess; i++)
                {
                    int readPos = (_readIndex + i) & _bufferMask;
                    tempBuffer[copied++] = _ringBuffer[readPos];
                }

                _readIndex = (_readIndex + eventsToProcess) & int.MaxValue;

                try
                {
                    OnEventsBatch(new ReadOnlySpan<MemoryAccessEvent>(tempBuffer, 0, copied));
                }
                catch (Exception ex)
                {
                    Logger.Log($"MemoryStreamer callback exception: {ex.Message}", Logger.LogLevel.Error);
                }

                return copied;
            }
            finally
            {
                _arrayPool.Return(tempBuffer);
            }
        }

        /// <summary>Drop all pending events and reset the recorded/dropped counters.</summary>
        public void Clear()
        {
            _readIndex = _writeIndex;
            Interlocked.Exchange(ref _totalEventsRecorded, 0);
            Interlocked.Exchange(ref _totalEventsDropped, 0);
        }

        /// <summary>Snapshot of streamer statistics — useful for debugger status bars.</summary>
        public (long Recorded, long Dropped, int Available, double DropRate) GetStatistics()
        {
            long recorded = _totalEventsRecorded;
            long dropped = _totalEventsDropped;
            int available = AvailableEvents;
            double dropRate = recorded > 0 ? (double)dropped / recorded : 0.0;
            return (recorded, dropped, available, dropRate);
        }

        /// <summary>Return the rented ring buffer to the pool.</summary>
        public void Dispose()
        {
            if (_ringBuffer != null)
            {
                _arrayPool.Return(_ringBuffer);
            }
        }
    }
}
