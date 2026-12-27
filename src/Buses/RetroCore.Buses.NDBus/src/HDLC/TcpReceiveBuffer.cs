//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Threading;

namespace RetroCore.Buses.NDBus.HDLC
{
    /// <summary>
    /// High-performance, non-allocating ring buffer for TCP receive data.
    /// Uses ArrayPool for zero-allocation buffering and supports pull-based data consumption.
    /// Thread-safe for concurrent enqueue/dequeue operations.
    /// </summary>
    internal class TcpReceiveBuffer : IDisposable
    {
        private byte[] _buffer;
        private int _head;        // Write position
        private int _tail;        // Read position
        private int _count;       // Number of bytes available
        private readonly int _capacity;
        private readonly object _lock = new object();
        private bool _disposed = false;

        /// <summary>
        /// Creates a new TCP receive buffer with specified capacity.
        /// </summary>
        /// <param name="capacity">Buffer capacity in bytes (default 2MB to absorb TX bursts)</param>
        public TcpReceiveBuffer(int capacity = 2 * 1024 * 1024)
        {
            _capacity = capacity;
            _buffer = ArrayPool<byte>.Shared.Rent(capacity);
            _head = 0;
            _tail = 0;
            _count = 0;
        }

        /// <summary>
        /// Gets the number of bytes available to read.
        /// </summary>
        public int Available
        {
            get
            {
                lock (_lock)
                {
                    return _count;
                }
            }
        }

        /// <summary>
        /// Gets the number of free bytes available for writing.
        /// </summary>
        public int FreeSpace
        {
            get
            {
                lock (_lock)
                {
                    return _capacity - _count;
                }
            }
        }

        /// <summary>
        /// Enqueues TCP packet data into the buffer.
        /// Returns immediately after queueing.
        /// </summary>
        /// <param name="data">TCP packet data</param>
        /// <param name="length">Number of bytes to enqueue</param>
        /// <returns>Number of bytes actually enqueued (may be less than requested if buffer full)</returns>
        public int Enqueue(byte[] data, int length)
        {
            if (data == null || length <= 0)
                return 0;

            lock (_lock)
            {
                if (_disposed)
                    return 0;

                // Calculate how much we can actually write
                int bytesToWrite = Math.Min(length, _capacity - _count);
                if (bytesToWrite == 0)
                    return 0; // Buffer full

                int written = 0;

                // Write in two parts if wrapping around
                if (_head + bytesToWrite > _capacity)
                {
                    // Write to end of buffer
                    int firstPart = _capacity - _head;
                    Array.Copy(data, 0, _buffer, _head, firstPart);
                    _head = 0;
                    written = firstPart;

                    // Write wrapped part
                    int secondPart = bytesToWrite - firstPart;
                    Array.Copy(data, firstPart, _buffer, _head, secondPart);
                    _head = secondPart;
                    written += secondPart;
                }
                else
                {
                    // Simple write without wrap
                    Array.Copy(data, 0, _buffer, _head, bytesToWrite);
                    _head = (_head + bytesToWrite) % _capacity;
                    written = bytesToWrite;
                }

                _count += written;
                return written;
            }
        }

        /// <summary>
        /// Dequeues a single byte from the buffer.
        /// Pull-based operation for state machine consumption.
        /// </summary>
        /// <param name="data">Output byte</param>
        /// <returns>True if byte was read, false if buffer empty</returns>
        public bool DequeueByte(out byte data)
        {
            lock (_lock)
            {
                if (_disposed || _count == 0)
                {
                    data = 0;
                    return false;
                }

                data = _buffer[_tail];
                _tail = (_tail + 1) % _capacity;
                _count--;
                return true;
            }
        }

        /// <summary>
        /// Dequeues multiple bytes from the buffer.
        /// Pull-based operation for bulk consumption.
        /// </summary>
        /// <param name="destination">Destination buffer</param>
        /// <param name="maxBytes">Maximum bytes to read</param>
        /// <returns>Number of bytes actually read</returns>
        public int Dequeue(byte[] destination, int maxBytes)
        {
            if (destination == null || maxBytes <= 0)
                return 0;

            lock (_lock)
            {
                if (_disposed || _count == 0)
                    return 0;

                // Calculate how much we can actually read
                int bytesToRead = Math.Min(maxBytes, _count);
                int read = 0;

                // Read in two parts if wrapping around
                if (_tail + bytesToRead > _capacity)
                {
                    // Read to end of buffer
                    int firstPart = _capacity - _tail;
                    Array.Copy(_buffer, _tail, destination, 0, firstPart);
                    _tail = 0;
                    read = firstPart;

                    // Read wrapped part
                    int secondPart = bytesToRead - firstPart;
                    Array.Copy(_buffer, _tail, destination, firstPart, secondPart);
                    _tail = secondPart;
                    read += secondPart;
                }
                else
                {
                    // Simple read without wrap
                    Array.Copy(_buffer, _tail, destination, 0, bytesToRead);
                    _tail = (_tail + bytesToRead) % _capacity;
                    read = bytesToRead;
                }

                _count -= read;
                return read;
            }
        }

        /// <summary>
        /// Peeks at the next byte without removing it from the buffer.
        /// Useful for state machine lookahead.
        /// </summary>
        /// <param name="data">Output byte</param>
        /// <returns>True if byte was peeked, false if buffer empty</returns>
        public bool PeekByte(out byte data)
        {
            lock (_lock)
            {
                if (_disposed || _count == 0)
                {
                    data = 0;
                    return false;
                }

                data = _buffer[_tail];
                return true;
            }
        }

        /// <summary>
        /// Clears all data from the buffer.
        /// </summary>
        public void Clear()
        {
            lock (_lock)
            {
                if (_disposed)
                    return;

                _head = 0;
                _tail = 0;
                _count = 0;
            }
        }

        /// <summary>
        /// Gets buffer statistics for monitoring/debugging.
        /// </summary>
        public (int capacity, int used, int free, int utilizationPercent) GetStatistics()
        {
            lock (_lock)
            {
                if (_disposed)
                    return (_capacity, 0, _capacity, 0);

                int utilizationPercent = (_count * 100) / _capacity;
                return (_capacity, _count, _capacity - _count, utilizationPercent);
            }
        }

        /// <summary>
        /// Disposes the buffer and returns rented array to pool.
        /// </summary>
        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                    return;

                _disposed = true;

                if (_buffer != null)
                {
                    ArrayPool<byte>.Shared.Return(_buffer);
                    _buffer = null;
                }
            }
        }
    }
}
