//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net.Sockets;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// The far end of a line over TCP: one connection at a time, records both ways, each a type byte,
    /// a length of two bytes (high-order first) and that many bytes.
    /// </summary>
    /// <remarks>
    /// <para>Record types: 1 hello (one byte, <see cref="Version"/>; first in each direction), 2
    /// request to send (one byte, 0 or 1), 3 bits (two bytes, how many, then the bits, eight to a
    /// byte, low-order bit first).</para>
    /// <para>The connection is the telephone connection: there is ring, or data set ready, while it is
    /// there. Bits come out at the line's speed in machine time; a record is played without a gap, so
    /// a peer puts a whole transmission into one. A peer that breaks these rules is cut off.</para>
    /// <para>It listens, or with <see cref="CommLineSettings.CallHost"/> it calls the far end and calls
    /// again every second while the far end is not there (<see cref="LineTcpConnection"/>). The end
    /// that called sends its hello first; the end that answered replies with its own. So two
    /// RetroCore lines, one listening and one calling, are a line between two machines.</para>
    /// <para>The socket is read on a host thread; what it read is taken on the machine thread.</para>
    /// </remarks>
    public sealed class TcpLineStation : ILineStation, ITcpLineEnd
    {
        private readonly ConcurrentQueue<byte[]?> _incoming = new ConcurrentQueue<byte[]?>();
        private readonly CommLineSettings _settings;
        private readonly LineTcpConnection _connection;
        private readonly byte[] _out = new byte[MaximumBits / 8];
        private volatile NetworkStream? _stream;
        private LineWake? _wake;
        private byte[]? _bits;
        private int _bitCount;
        private int _bitAt;
        private int _outBits;
        private bool _lineCarrier;
        private long _nextPoll;

        /// <summary>The version of the records.</summary>
        public const byte Version = 1;

        /// <summary>The bits sent in one record at most.</summary>
        private const int MaximumBits = 4096;

        /// <summary>How often in machine time the machine thread looks for records.</summary>
        private const long PollNanoseconds = 1_000_000;

        private const byte Hello = 1;
        private const byte RequestToSend = 2;
        private const byte Bits = 3;

        /// <summary>Make the far end; <see cref="Start"/> listens or calls.</summary>
        /// <param name="settings">The line's settings.</param>
        public TcpLineStation(CommLineSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            _settings = settings;
            _connection = new LineTcpConnection(settings, "Line TCP", Serve);
        }

        /// <inheritdoc/>
        public bool Connected { get; private set; }

        /// <inheritdoc/>
        public bool Carrier { get; private set; }

        /// <inheritdoc/>
        public long NextChange => _connection.Started ? _nextPoll : long.MaxValue;

        /// <inheritdoc/>
        public int Port => _connection.Port;

        /// <inheritdoc/>
        public string? CallTarget => _settings.CallHost == null ? null : _settings.CallHost + ":" + _settings.CallPort.ToString(CultureInfo.InvariantCulture);

        /// <inheritdoc/>
        public void Start() => _connection.Start();

        /// <inheritdoc/>
        public void AttachWake(LineWake wake) => _wake = wake;

        /// <inheritdoc/>
        public void Advance(long time)
        {
            if (time < _nextPoll) return;
            _nextPoll = ((time / PollNanoseconds) + 1) * PollNanoseconds;
            TakeRecords();
        }

        /// <inheritdoc/>
        public void LineCarrier(bool on, long time)
        {
            if (!on) FlushBits();
            _lineCarrier = on;
            WriteOne(RequestToSend, on ? (byte)1 : (byte)0);
        }

        /// <inheritdoc/>
        public void ReceiveBit(bool mark)
        {
            if (!Connected) return;
            int at = _outBits >> 3;
            int bit = _outBits & 7;
            if (bit == 0) _out[at] = 0;
            if (mark) _out[at] |= (byte)(1 << bit);
            if (++_outBits == MaximumBits) FlushBits();
        }

        /// <inheritdoc/>
        public bool SendBit()
        {
            if (_bits == null) return true;
            bool mark = ((_bits[3 + (_bitAt >> 3)] >> (_bitAt & 7)) & 1) != 0;
            if (++_bitAt == _bitCount)
            {
                _bits = null;
                TakeRecords();
            }

            return mark;
        }

        /// <summary>Stop listening or calling and close the connection.</summary>
        public void Dispose() => _connection.Dispose();

        /// <summary>Whether a record follows the rules.</summary>
        private static bool Good(byte[] record, bool greeted)
        {
            if (!greeted) return record.Length == 2 && record[0] == Hello && record[1] == Version;
            if (record[0] == RequestToSend) return record.Length == 2;
            return record[0] == Bits && record.Length >= 3 && record.Length == 3 + ((((record[1] << 8) | record[2]) + 7) / 8);
        }

        /// <summary>Take records up to the next bits; a null is the end of the connection.</summary>
        private void TakeRecords()
        {
            bool changed = false;
            while (_bits == null && _incoming.TryDequeue(out byte[]? record))
            {
                changed = true;
                if (record == null)
                {
                    Connected = false;
                    Carrier = false;
                    _outBits = 0;
                    continue;
                }

                switch (record[0])
                {
                    case Hello:
                        Connected = true;

                        // The end that called sent its hello first, before anything else.
                        if (_settings.CallHost == null) WriteOne(Hello, Version);
                        if (_lineCarrier) WriteOne(RequestToSend, 1);
                        break;
                    case RequestToSend:
                        Carrier = record[1] != 0;
                        break;
                    default:
                        _bitCount = (record[1] << 8) | record[2];
                        _bitAt = 0;
                        if (_bitCount != 0) _bits = record;
                        break;
                }
            }

            if (changed) _wake?.Invoke();
        }

        private void FlushBits()
        {
            if (_outBits == 0) return;
            int bytes = (_outBits + 7) / 8;
            Span<byte> payload = stackalloc byte[2 + bytes];
            payload[0] = (byte)(_outBits >> 8);
            payload[1] = (byte)_outBits;
            _out.AsSpan(0, bytes).CopyTo(payload.Slice(2));
            _outBits = 0;
            Write(Bits, payload);
        }

        private void WriteOne(byte type, byte value)
        {
            Span<byte> payload = stackalloc byte[1];
            payload[0] = value;
            Write(type, payload);
        }

        private void Write(byte type, ReadOnlySpan<byte> payload)
        {
            NetworkStream? stream = _stream;
            if (stream == null || !Connected) return;
            Span<byte> record = stackalloc byte[3 + payload.Length];
            record[0] = type;
            record[1] = (byte)(payload.Length >> 8);
            record[2] = (byte)payload.Length;
            payload.CopyTo(record.Slice(3));
            try
            {
                stream.Write(record);
            }
            catch (IOException)
            {
                // The reader sees the connection go.
            }
            catch (ObjectDisposedException)
            {
                // The same.
            }
        }

        /// <summary>One connection, on the connection's host thread.</summary>
        private void Serve(TcpClient client, bool calledOut)
        {
            bool greeted = false;
            byte[] head = new byte[3];
            NetworkStream stream = client.GetStream();
            try
            {
                // The caller's hello goes before the stream is published, so the machine thread
                // cannot write at the same time.
                if (calledOut) stream.Write(new byte[] { Hello, 0, 1, Version });
                _stream = stream;
                while (!_connection.Disposed)
                {
                    stream.ReadExactly(head);
                    byte[] record = new byte[1 + ((head[1] << 8) | head[2])];
                    record[0] = head[0];
                    stream.ReadExactly(record.AsSpan(1));
                    if (!Good(record, greeted)) return;
                    greeted = true;
                    _incoming.Enqueue(record);
                }
            }
            finally
            {
                _stream = null;
                if (greeted) _incoming.Enqueue(null);
            }
        }
    }
}
