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
using System.Threading;
using RetroIO.Protocols.Hdlc;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// The far end of an SDLC line over TCP as whole frames: what the line sends is taken apart into
    /// frames (flags, zero deletion, NRZI and the frame check by <see cref="SdlcBitReceiver"/>) and
    /// each good frame goes over TCP as one HDLC frame, byte-stuffed, by RetroIO.Protocols.Hdlc's
    /// <see cref="HdlcEncoder"/>; frames from TCP (<see cref="HdlcDecoder"/>) are played onto the line
    /// at its speed, with flags, zero insertion and the frame check, by <see cref="SdlcBitSender"/>.
    /// </summary>
    /// <remarks>
    /// <para>The TCP stream is the one nd100x <c>--hdlc</c> and the HDLC gateway use:
    /// <c>7E</c>, the frame (address, control, information) and its frame check with <c>7E</c> and
    /// <c>7D</c> sent as <c>7D</c> and the byte XOR <c>20</c>, <c>7E</c> (<see cref="Options"/>). The
    /// frame check is the same on the line and in the stream (ISO 3309, GA27-3093-3 page 32), so a
    /// frame crosses unchanged, check included.</para>
    /// <para>A frame with a bad check, an aborted frame (seven ones), a frame not ending on a byte
    /// boundary or one longer than <see cref="MaximumFrame"/> bytes is dropped, in both directions;
    /// the far end's link level sends again, as on a real line.</para>
    /// <para><b>Line signals - a stated departure.</b> The stream carries frames only: no request to
    /// send, no carrier, no idle. So: the far end is there (ring, or data set ready on a switched
    /// line) while the TCP connection is there; its carrier (received line signal detector here) is on
    /// from the first bit of a frame from TCP until the flag after the last frame waiting, and off
    /// otherwise - a burst per group of frames, as a polled secondary answers on a half-duplex line.
    /// This end's request to send is not sent anywhere; when it goes off, a frame half received is
    /// forgotten. A real duplex line between two 3705s keeps both carriers on and sends flags between
    /// frames; that is not built (it would make the 3705 receive bit by bit all the time).</para>
    /// <para>The socket is read on a host thread; frames are played and sent on the machine thread.</para>
    /// </remarks>
    public sealed class HdlcFrameStation : ILineStation, ITcpLineEnd
    {
        private readonly ConcurrentQueue<byte[]> _incoming = new ConcurrentQueue<byte[]>();
        private readonly CommLineSettings _settings;
        private readonly LineTcpConnection _connection;
        private readonly SdlcBitReceiver _receiver;
        private readonly SdlcBitSender _sender;
        private readonly byte[] _encoded = new byte[HdlcEncoder.GetMaxEncodedLength(MaximumFrame - 2)];
        private volatile NetworkStream? _stream;
        private LineWake? _wake;
        private bool _sending;
        private long _nextPoll;
        private long _droppedFromTcp;
        private long _framesFromTcp;
        private int _queued;

        /// <summary>
        /// The longest frame in bytes, frame check included: 4105, the HDLC gateway's
        /// <c>GW_FRAME_MAX</c> and RetroIO.Protocols.Hdlc's X.25 limit (address, control of two bytes, a packet
        /// header of four and 4096 data bytes, the check).
        /// </summary>
        public const int MaximumFrame = 4105;

        /// <summary>
        /// The frames from TCP that wait to be played at most; more are dropped. A chosen guard: a
        /// link level waits for acknowledgements long before (SDLC sends at most 7 or 127 frames).
        /// </summary>
        public const int MaximumWaiting = 128;

        /// <summary>How often in machine time the machine thread looks for frames.</summary>
        private const long PollNanoseconds = 1_000_000;

        /// <summary>A mark in the queue: the connection came.</summary>
        private static readonly byte[] Came = new byte[0];

        /// <summary>A mark in the queue: the connection went.</summary>
        private static readonly byte[] Went = new byte[0];

        /// <summary>Make the far end; <see cref="Start"/> listens or calls.</summary>
        /// <param name="settings">The line's settings (<see cref="CommLineSettings.Nrzi"/> for the line).</param>
        public HdlcFrameStation(CommLineSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            _settings = settings;
            _receiver = new SdlcBitReceiver(MaximumFrame, settings.Nrzi);

            // The 16 zeros and the opening flag, the frame, its check, the closing flag.
            _sender = new SdlcBitSender(3 + MaximumFrame + 1, settings.Nrzi);
            _connection = new LineTcpConnection(settings, "Line HDLC", Serve);
        }

        /// <summary>
        /// Gets the framing of the TCP stream: only <c>7E</c> and <c>7D</c> escaped (ITU-T X.25 clause
        /// 2.2.2.2; what real ND machines and the HDLC gateway send; a decoder reads any escaping), the
        /// frame check by the framer, frames of 4 to <see cref="MaximumFrame"/> bytes.
        /// </summary>
        public static HdlcFramerOptions Options { get; } = HdlcFramerOptions.Xmsg with { MaxFrameLength = MaximumFrame };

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

        /// <summary>Gets the frames from the line sent over TCP.</summary>
        public long FramesToTcp { get; private set; }

        /// <summary>Gets the frames from TCP played onto the line.</summary>
        public long FramesToLine { get; private set; }

        /// <summary>Gets the frames from the line dropped for a bad check, length or byte boundary (aborts are not counted).</summary>
        public int DroppedFromLine => _receiver.Dropped;

        /// <summary>Gets the frames from TCP dropped: bad check, too short, too long, aborted, or too many waiting.</summary>
        public long DroppedFromTcp => Interlocked.Read(ref _droppedFromTcp);

        /// <summary>Gets the good frames that came from TCP.</summary>
        public long FramesFromTcp => Interlocked.Read(ref _framesFromTcp);

        /// <inheritdoc/>
        public void Start() => _connection.Start();

        /// <inheritdoc/>
        public void AttachWake(LineWake wake) => _wake = wake;

        /// <inheritdoc/>
        public void Advance(long time)
        {
            if (time < _nextPoll) return;
            _nextPoll = ((time / PollNanoseconds) + 1) * PollNanoseconds;
            TakeFrames();
        }

        /// <inheritdoc/>
        public void LineCarrier(bool on, long time)
        {
            // The stream has no request to send; a frame cut off by it going off is forgotten.
            if (!on) _receiver.Reset();
        }

        /// <inheritdoc/>
        public void ReceiveBit(bool mark)
        {
            if (!Connected || !_receiver.Receive(mark)) return;
            int length = HdlcEncoder.Encode(_receiver.Frame, _encoded, Options);
            FramesToTcp++;
            Write(_encoded.AsSpan(0, length));
        }

        /// <inheritdoc/>
        public bool SendBit()
        {
            if (!_sending) return true;
            bool mark = _sender.Next();
            if (!_sender.Done) return mark;

            // The next frame waiting goes on in the same burst; the last one's flag ends it.
            if (_incoming.TryPeek(out byte[]? next) && next.Length != 0 && _incoming.TryDequeue(out next))
            {
                Interlocked.Decrement(ref _queued);
                _sender.Continue();
                Add(next);
            }
            else
            {
                _sending = false;
                Carrier = false;
            }

            return mark;
        }

        /// <summary>Stop listening or calling and close the connection.</summary>
        public void Dispose() => _connection.Dispose();

        /// <summary>Take the connection's comings and goings, and the first frame of a burst.</summary>
        private void TakeFrames()
        {
            bool changed = false;
            while (!_sending && _incoming.TryDequeue(out byte[]? item))
            {
                changed = true;
                if (ReferenceEquals(item, Came))
                {
                    Connected = true;
                    _receiver.Reset();
                }
                else if (ReferenceEquals(item, Went))
                {
                    Connected = false;
                    Carrier = false;
                }
                else
                {
                    Interlocked.Decrement(ref _queued);
                    if (!Connected) continue;
                    _sender.Begin();
                    Add(item);
                    _sending = true;
                    Carrier = true;
                }
            }

            if (changed) _wake?.Invoke();
        }

        private void Add(byte[] frame)
        {
            _sender.Add(frame[0], frame[1], frame.AsSpan(2));
            FramesToLine++;
        }

        private void Write(ReadOnlySpan<byte> bytes)
        {
            NetworkStream? stream = _stream;
            if (stream == null) return;
            try
            {
                stream.Write(bytes);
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
        /// <remarks>The stream has no greeting: frames only, whichever end called (<paramref name="calledOut"/> changes nothing).</remarks>
        private void Serve(TcpClient client, bool calledOut)
        {
            NetworkStream stream = client.GetStream();
            byte[] buffer = new byte[4096];
            using HdlcDecoder decoder = new HdlcDecoder(Options);
            _stream = stream;
            _incoming.Enqueue(Came);
            try
            {
                while (!_connection.Disposed)
                {
                    int read = stream.Read(buffer, 0, buffer.Length);
                    if (read == 0) return;
                    int offset = 0;
                    while (offset < read)
                    {
                        HdlcDecodeStatus status = decoder.Decode(buffer.AsSpan(offset, read - offset), out int consumed);
                        offset += consumed;
                        if (status == HdlcDecodeStatus.NeedMoreData) break;
                        if (status != HdlcDecodeStatus.FrameComplete || Volatile.Read(ref _queued) >= MaximumWaiting)
                        {
                            Interlocked.Increment(ref _droppedFromTcp);
                            continue;
                        }

                        // The frame without its check: the line's sender makes the check again,
                        // and for a good frame it is the same two bytes.
                        Interlocked.Increment(ref _framesFromTcp);
                        Interlocked.Increment(ref _queued);
                        _incoming.Enqueue(decoder.Frame.Slice(0, decoder.Frame.Length - 2).ToArray());
                    }
                }
            }
            finally
            {
                _stream = null;
                _incoming.Enqueue(Went);
            }
        }
    }
}
