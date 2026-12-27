//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;
using RetroCore.Buses.NDBus.Serial;

namespace RetroCore.Machines.ND100.Tests.Mocks
{
    /// <summary>
    /// A serial port that exists only in memory, for testing <see cref="SerialModem"/> without a
    /// real COM port. Two of them can be cross-wired (<see cref="CreatePair"/>): what one writes,
    /// the other reads - like a null-modem cable. Everything written is also kept in
    /// <see cref="Written"/> so a test can check the bytes went out unchanged.
    /// </summary>
    public sealed class FakeSerialLine : ISerialLine
    {
        private readonly object _lock = new object();

        // Bytes waiting to be read. Grows as needed; _head.._tail is the unread part.
        private byte[] _inbound = new byte[65536];
        private int _head;
        private int _tail;

        // Everything written to this line, in order.
        private byte[] _written = new byte[65536];
        private int _writtenCount;

        private FakeSerialLine? _peer;
        private bool _open;
        private volatile bool _unplugged;

        /// <summary>
        /// Create an unconnected line. Writes are only recorded.
        /// </summary>
        public FakeSerialLine(string portName)
        {
            PortName = portName;
        }

        /// <summary>
        /// Two lines wired to each other, like a null-modem cable.
        /// </summary>
        public static (FakeSerialLine a, FakeSerialLine b) CreatePair(string nameA, string nameB)
        {
            FakeSerialLine a = new FakeSerialLine(nameA);
            FakeSerialLine b = new FakeSerialLine(nameB);
            a._peer = b;
            b._peer = a;
            return (a, b);
        }

        /// <summary>
        /// When true, <see cref="Open"/> throws, as a missing or busy port does.
        /// </summary>
        public bool FailOpen { get; set; }

        /// <inheritdoc />
        public string PortName { get; }

        /// <inheritdoc />
        public bool IsOpen => _open && !_unplugged;

        /// <inheritdoc />
        public bool DtrEnable { get; set; }

        /// <inheritdoc />
        public bool RtsEnable { get; set; }

        /// <inheritdoc />
        public bool DsrHolding => _peer != null && _peer.DtrEnable;

        /// <inheritdoc />
        public bool CtsHolding => _peer != null && _peer.RtsEnable;

        /// <inheritdoc />
        public bool CDHolding => _peer != null && _peer.DtrEnable;

        /// <summary>
        /// A copy of every byte written to this line so far.
        /// </summary>
        public byte[] Written
        {
            get
            {
                lock (_lock)
                {
                    byte[] copy = new byte[_writtenCount];
                    Array.Copy(_written, copy, _writtenCount);
                    return copy;
                }
            }
        }

        /// <inheritdoc />
        public void Open()
        {
            if (FailOpen) throw new UnauthorizedAccessException($"Access to the port '{PortName}' is denied.");
            _open = true;
        }

        /// <inheritdoc />
        public void Close()
        {
            _open = false;
            lock (_lock) { Monitor.PulseAll(_lock); }
        }

        /// <summary>
        /// Pretend the USB device was pulled out: reads and writes fail from now on.
        /// </summary>
        public void Unplug()
        {
            _unplugged = true;
            lock (_lock) { Monitor.PulseAll(_lock); }
        }

        /// <summary>
        /// Put bytes on the line as if the far end had sent them.
        /// </summary>
        public void Inject(byte[] data, int offset, int count)
        {
            lock (_lock)
            {
                if (_tail + count > _inbound.Length)
                {
                    int pending = _tail - _head;
                    int size = _inbound.Length;
                    while (size < pending + count) size *= 2;
                    byte[] grown = new byte[size];
                    Array.Copy(_inbound, _head, grown, 0, pending);
                    _inbound = grown;
                    _head = 0;
                    _tail = pending;
                }
                Array.Copy(data, offset, _inbound, _tail, count);
                _tail += count;
                Monitor.PulseAll(_lock);
            }
        }

        /// <inheritdoc />
        public int Read(byte[] buffer, int offset, int count)
        {
            lock (_lock)
            {
                if (_head == _tail && _open && !_unplugged)
                {
                    // Same behaviour as SerialPort with ReadTimeout = 100 ms.
                    Monitor.Wait(_lock, 100);
                }
                if (_unplugged) throw new IOException("The device is not connected.");
                if (!_open) throw new InvalidOperationException("The port is closed.");
                if (_head == _tail) throw new TimeoutException();

                int n = Math.Min(count, _tail - _head);
                Array.Copy(_inbound, _head, buffer, offset, n);
                _head += n;
                if (_head == _tail) { _head = 0; _tail = 0; }
                return n;
            }
        }

        /// <inheritdoc />
        public void Write(byte[] buffer, int offset, int count)
        {
            if (_unplugged) throw new IOException("The device is not connected.");
            if (!_open) throw new InvalidOperationException("The port is closed.");
            lock (_lock)
            {
                if (_writtenCount + count > _written.Length)
                {
                    int size = _written.Length;
                    while (size < _writtenCount + count) size *= 2;
                    Array.Resize(ref _written, size);
                }
                Array.Copy(buffer, offset, _written, _writtenCount, count);
                _writtenCount += count;
            }
            _peer?.Inject(buffer, offset, count);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Close();
        }
    }
}
