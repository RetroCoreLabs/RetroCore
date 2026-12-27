using System;
using System.Buffers;

namespace RetroCore.Machines.ND100.Tests.Mocks
{
    /// <summary>
    /// High-performance memory channel connecting two HDLC adapters for testing.
    /// Uses ring buffers for bidirectional communication without TCP overhead.
    /// </summary>
    public class MemoryChannel : IDisposable
    {
        private readonly RingBuffer _channelAtoB;
        private readonly RingBuffer _channelBtoA;
        private volatile bool _disposed = false;

        /// <summary>
        /// Creates a bidirectional memory channel with specified buffer size
        /// </summary>
        /// <param name="bufferSize">Size of each direction's buffer (default 64KB)</param>
        public MemoryChannel(int bufferSize = 65536)
        {
            _channelAtoB = new RingBuffer(bufferSize);
            _channelBtoA = new RingBuffer(bufferSize);
        }

        /// <summary>
        /// Write data from side A to side B
        /// </summary>
        public int WriteAtoB(byte[] data, int length)
        {
            if (_disposed) return 0;
            return _channelAtoB.Write(data, length);
        }

        /// <summary>
        /// Read data on side B (written by A)
        /// </summary>
        public int ReadOnB(byte[] buffer, int maxLength)
        {
            if (_disposed) return 0;
            return _channelAtoB.Read(buffer, maxLength);
        }

        /// <summary>
        /// Write data from side B to side A
        /// </summary>
        public int WriteBtoA(byte[] data, int length)
        {
            if (_disposed) return 0;
            return _channelBtoA.Write(data, length);
        }

        /// <summary>
        /// Read data on side A (written by B)
        /// </summary>
        public int ReadOnA(byte[] buffer, int maxLength)
        {
            if (_disposed) return 0;
            return _channelBtoA.Read(buffer, maxLength);
        }

        /// <summary>
        /// Check if data is available on side A
        /// </summary>
        public int AvailableOnA => _disposed ? 0 : _channelBtoA.Available;

        /// <summary>
        /// Check if data is available on side B
        /// </summary>
        public int AvailableOnB => _disposed ? 0 : _channelAtoB.Available;

        /// <summary>
        /// Clear all buffered data
        /// </summary>
        public void Clear()
        {
            if (_disposed) return;
            _channelAtoB.Clear();
            _channelBtoA.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            _channelAtoB?.Dispose();
            _channelBtoA?.Dispose();
        }

        /// <summary>
        /// Simple ring buffer using ArrayPool for zero-allocation
        /// </summary>
        private class RingBuffer : IDisposable
        {
            private byte[] _buffer;
            private int _head;    // Write position
            private int _tail;    // Read position
            private int _count;   // Bytes available
            private readonly int _capacity;
            private readonly object _lock = new object();
            private bool _disposed = false;

            public RingBuffer(int capacity)
            {
                _capacity = capacity;
                _buffer = ArrayPool<byte>.Shared.Rent(capacity);
                _head = 0;
                _tail = 0;
                _count = 0;
            }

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

            public int Write(byte[] data, int length)
            {
                if (data == null || length <= 0) return 0;

                lock (_lock)
                {
                    if (_disposed) return 0;

                    // Calculate available space
                    int bytesToWrite = Math.Min(length, _capacity - _count);
                    if (bytesToWrite == 0) return 0;

                    int written = 0;

                    // Handle wrap-around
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

            public int Read(byte[] destination, int maxBytes)
            {
                if (destination == null || maxBytes <= 0) return 0;

                lock (_lock)
                {
                    if (_disposed || _count == 0) return 0;

                    // Calculate available data
                    int bytesToRead = Math.Min(maxBytes, _count);
                    int read = 0;

                    // Handle wrap-around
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

            public void Clear()
            {
                lock (_lock)
                {
                    if (_disposed) return;
                    _head = 0;
                    _tail = 0;
                    _count = 0;
                }
            }

            public void Dispose()
            {
                lock (_lock)
                {
                    if (_disposed) return;
                    _disposed = true;

                    if (_buffer != null)
                    {
                        ArrayPool<byte>.Shared.Return(_buffer);
                        _buffer = null!;
                    }
                }
            }
        }
    }
}
