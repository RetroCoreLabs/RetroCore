//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>A message unit for the 3274's SNA half: an information field that came in sequence.</summary>
    /// <param name="message">Transmission header, request/response header and unit; only valid during the call.</param>
    public delegate void SdlcMessageReceived(ReadOnlySpan<byte> message);

    /// <summary>The link was set or ended (SNRM, DISC): the physical unit is no longer active (GA23-0061-2 page 5-58).</summary>
    public delegate void SdlcLinkReset();

    /// <summary>The station is about to answer a poll with what it has queued; the machine thread.</summary>
    public delegate void SdlcAnswering();

    /// <summary>The station cannot go on, in plain words.</summary>
    /// <param name="message">What and why.</param>
    public delegate void LineStationProblem(string message);

    /// <summary>
    /// An IBM 3274 as SDLC secondary station on a half-duplex line: the link half of GA23-0061-2
    /// pages 5-56 to 5-60, with GA27-3093-3 pages 31 to 42 where the 3274 manual refers to it.
    /// </summary>
    /// <remarks>
    /// <para>It answers only when polled, after the other end's carrier went, and after its own
    /// turnaround time. Modulo 8, up to seven frames outstanding.</para>
    /// <para>The SNA half of the 3274 (physical unit, display logical units, the display data
    /// stream: the rest of chapter 5) is <see cref="Ibm3274Sna"/>, made when the line file gives the
    /// 3274 display LUs. Without it nothing listens to <see cref="MessageReceived"/>, and the first
    /// information frame stops the station with a <see cref="Problem"/>; nothing is answered in its
    /// place.</para>
    /// </remarks>
    public sealed class Ibm3274SdlcStation : ILineStation, ISnaPeripheralLink
    {
        private readonly SdlcBitReceiver _receiver;
        private readonly SdlcBitSender _sender;
        private readonly byte _address;
        private readonly long _turnaround;
        private readonly byte[][] _queue = new byte[MaximumQueue][];
        private readonly int[] _queueLength = new int[MaximumQueue];
        private readonly byte[] _rejected = new byte[3];
        private readonly byte[] _identification = new byte[6];
        private readonly byte[] _test = new byte[MaximumInformation];
        private LineWake? _wake;
        private int _testLength;
        private int _queueHead;
        private int _queued;
        private int _unconfirmed;
        private int _sendNumber;
        private int _receiveNumber;
        private bool _normalMode;
        private bool _frameReject;
        private bool _otherBusy;
        private bool _polled;
        private bool _lineCarrier;
        private bool _carrier;
        private bool _stopped;
        private byte _response;
        private long _replyAt = long.MaxValue;
        private long _sendAt = long.MaxValue;

        /// <summary>The longest information field: six bytes of transmission header, three of request/response header, 256 of unit (GA23-0061-2 page 5-59).</summary>
        public const int MaximumInformation = 6 + 3 + 256;

        /// <summary>The most information frames it keeps to send. A chosen value: a whole modulo-8 window and one more.</summary>
        public const int MaximumQueue = 8;

        private const byte Final = 0x10;
        private const byte SetNormalResponseMode = 0x83;
        private const byte Disconnect = 0x43;
        private const byte Test = 0xE3;
        private const byte ExchangeIdentification = 0xAF;
        private const byte UnnumberedAcknowledgment = 0x63;
        private const byte DisconnectedMode = 0x0F;
        private const byte FrameReject = 0x87;
        private const byte ReceiveReady = 0x01;
        private const byte ReceiveNotReady = 0x05;

        // FRMR status bits w, x, y, z (GA27-3093-3 page 41, Figure 19). The figure is drawn with the
        // first-sent (low-order) bit on the left, the same way byte 1 of the field puts N(S) before
        // N(R); so w is X'01', not X'80'. ISO 4335 puts W, X, Y and Z in the same places.
        private const byte RejectInvalidCommand = 0x01;
        private const byte RejectProhibitedInformation = 0x02;
        private const byte RejectTooLong = 0x04;
        private const byte RejectInvalidNr = 0x08;

        /// <summary>Make a station, in normal disconnected mode.</summary>
        /// <param name="settings">The line's settings.</param>
        public Ibm3274SdlcStation(CommLineSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            _address = settings.StationAddress;
            _turnaround = settings.TurnaroundNanoseconds;

            // Room for more than the longest information field, so a too long one is rejected and
            // not just dropped; a longer frame still is dropped. A chosen value.
            _receiver = new SdlcBitReceiver(1024, settings.Nrzi);

            // Two zero bytes, a flag, and seven frames with two bytes of header, two of check and a flag.
            _sender = new SdlcBitSender(3 + (7 * (MaximumInformation + 5)), settings.Nrzi);
            for (int i = 0; i < MaximumQueue; i++) _queue[i] = new byte[MaximumInformation];

            WriteIdentification(_identification, settings.TerminalId);
        }

        /// <summary>Raised for an information field received in sequence.</summary>
        public event SdlcMessageReceived? MessageReceived;

        /// <summary>Raised when the link is set or ended.</summary>
        public event SdlcLinkReset? LinkReset;

        /// <summary>Raised when the station stops.</summary>
        public event LineStationProblem? Problem;

        /// <summary>Raised just before numbered frames are built for a poll, so what waits to be sent can be queued first.</summary>
        public event SdlcAnswering? Answering;

        /// <inheritdoc/>
        public bool Connected => !_stopped;

        /// <inheritdoc/>
        public bool Carrier => _carrier;

        /// <inheritdoc/>
        public long NextChange => Math.Min(_replyAt, _sendAt);

        /// <summary>Gets a value indicating whether the station is in normal response mode.</summary>
        public bool NormalResponseMode => _normalMode;

        /// <summary>Gets or sets a value indicating whether the station has no room: it answers Receive Not Ready and takes no information frames.</summary>
        public bool Busy { get; set; }

        /// <summary>Gets the SNA side of the 3274 (its PU and display LUs), or null when the line file gave it none.</summary>
        public Ibm3274Sna? Sna { get; internal set; }

        /// <summary>Gets the last problem, or an empty text.</summary>
        public string LastProblem { get; private set; } = string.Empty;

        /// <summary>Gets the frames dropped for a bad check, length or boundary.</summary>
        public int DroppedFrames => _receiver.Dropped;

        /// <inheritdoc/>
        public void AttachWake(LineWake wake) => _wake = wake;

        /// <summary>
        /// A problem of the SNA side that does not stop the link: something the manuals leave open
        /// or that is not built, said in plain words.
        /// </summary>
        /// <param name="message">The problem.</param>
        public void Report(string message)
        {
            LastProblem = message;
            Problem?.Invoke(message);
        }

        /// <summary>
        /// The 3274's identification, the information field of its XID response (GA23-0061-2 page
        /// 5-59): format 0 and PU type 2 (X'02'), a reserved byte, then the block number X'017' in 12
        /// bits and the terminal identification in 20 bits. The same six bytes go in a REQCONT
        /// (GA27-3136-5 page 4-137, "XID I-field image") when a boundary node reports the station.
        /// </summary>
        /// <param name="target">Six bytes.</param>
        /// <param name="terminalId">The terminal identification; its low 20 bits are used.</param>
        public static void WriteIdentification(Span<byte> target, uint terminalId)
        {
            uint id = terminalId & 0xFFFFF;
            target[0] = 0x02;
            target[1] = 0x00;
            target[2] = 0x01;
            target[3] = (byte)(0x70 | (id >> 16));
            target[4] = (byte)(id >> 8);
            target[5] = (byte)id;
        }

        /// <summary>Queue an information field for the next poll.</summary>
        /// <param name="message">The field.</param>
        /// <returns>False when the link is not in normal response mode or the queue is full.</returns>
        public bool Send(ReadOnlySpan<byte> message)
        {
            if (!_normalMode || _queued == MaximumQueue || message.Length > MaximumInformation) return false;
            int slot = (_queueHead + _queued) % MaximumQueue;
            message.CopyTo(_queue[slot]);
            _queueLength[slot] = message.Length;
            _queued++;
            return true;
        }

        /// <inheritdoc/>
        public void Advance(long time)
        {
            if (time >= _replyAt)
            {
                // Request to send; the modem answers after the turnaround.
                _carrier = true;
                _sendAt = _replyAt + _turnaround;
                _replyAt = long.MaxValue;
                _wake?.Invoke();
            }

            if (time < _sendAt) return;
            _sendAt = long.MaxValue;
            BuildReply();
        }

        /// <inheritdoc/>
        public void LineCarrier(bool on, long time)
        {
            _lineCarrier = on;
            if (on || _stopped) return;
            _receiver.Reset();
            if (!_polled) return;
            _polled = false;
            _replyAt = time;
        }

        /// <inheritdoc/>
        public void ReceiveBit(bool mark)
        {
            if (_stopped || _carrier || !_lineCarrier) return;
            if (_receiver.Receive(mark)) Received(_receiver.Frame);
        }

        /// <inheritdoc/>
        public bool SendBit()
        {
            // Marks between request to send and clear to send.
            if (_sendAt != long.MaxValue) return true;
            bool mark = _sender.Next();
            if (_sender.Done) _carrier = false;
            return mark;
        }

        private void Received(ReadOnlySpan<byte> frame)
        {
            // Its own address or the broadcast address (GA27-3093-3 page 24).
            if (frame[0] != _address && frame[0] != 0xFF) return;
            byte control = frame[1];
            ReadOnlySpan<byte> information = frame.Slice(2);
            if ((control & 0x03) == 0x03) Unnumbered((byte)(control & ~Final), information);
            else if (_normalMode && !_frameReject) Numbered(control, information);
            if ((control & Final) != 0 && !_stopped) _polled = true;
        }

        /// <summary>SNRM, DISC, TEST, XID and what the 3274 does not have (pages 5-57 to 5-59).</summary>
        private void Unnumbered(byte command, ReadOnlySpan<byte> information)
        {
            _response = 0;
            switch (command)
            {
                case SetNormalResponseMode:
                case Disconnect:
                    if (information.Length != 0)
                    {
                        Reject(command, RejectProhibitedInformation);
                        return;
                    }

                    // "DM is sent in response to any command except Test and XID" (page 5-58).
                    if (command == Disconnect && !_normalMode) return;
                    _normalMode = command == SetNormalResponseMode;
                    _frameReject = false;
                    _otherBusy = false;
                    _sendNumber = 0;
                    _receiveNumber = 0;
                    _unconfirmed = 0;
                    _queued = 0;
                    _response = UnnumberedAcknowledgment;
                    LinkReset?.Invoke();
                    return;
                case Test:
                    // The FRMR condition answers everything but a mode-setting command (GA27-3093-3 page 40).
                    if (_frameReject) return;
                    _testLength = information.Length <= _test.Length ? information.Length : 0;
                    information.Slice(0, _testLength).CopyTo(_test);
                    _response = Test;
                    return;
                case ExchangeIdentification:
                    if (!_frameReject) _response = ExchangeIdentification;
                    return;
                default:
                    Reject(command, RejectInvalidCommand);
                    return;
            }
        }

        private void Numbered(byte control, ReadOnlySpan<byte> information)
        {
            int confirmed = control >> 5;
            int count = (confirmed - _sendNumber) & 7;
            bool supervisory = (control & 1) != 0;
            byte status = 0;
            if (supervisory)
            {
                // The 3274 supports only RR and RNR (page 5-57).
                if ((control & 0x0F) is not ReceiveReady and not ReceiveNotReady) status |= RejectInvalidCommand;
                if (information.Length != 0) status |= RejectProhibitedInformation;
            }
            else if (information.Length > MaximumInformation)
            {
                status |= RejectTooLong;
            }

            if (count > _unconfirmed) status |= RejectInvalidNr;
            if (status != 0)
            {
                Reject(control, status);
                return;
            }

            // Frames not confirmed are sent again at the next poll, from this count on (page 5-59).
            _response = 0;
            _queueHead = (_queueHead + count) % MaximumQueue;
            _queued -= count;
            _sendNumber = confirmed;
            _unconfirmed -= count;
            bool poll = (control & Final) != 0;
            if (supervisory && (control & 0x0F) == ReceiveNotReady) _otherBusy = true;
            else if (poll) _otherBusy = false;
            if (supervisory || ((control >> 1) & 7) != _receiveNumber || Busy) return;
            if (MessageReceived == null)
            {
                Stop("IBM 3274: an SNA message arrived, and the SNA half of the 3274 is not built.");
                return;
            }

            _receiveNumber = (_receiveNumber + 1) & 7;
            MessageReceived.Invoke(information);
        }

        /// <summary>Enter the frame reject condition, with what figure 19 of GA27-3093-3 (page 41) reports.</summary>
        private void Reject(byte control, byte status)
        {
            // "Command reject conditions are not present in NDM" (GA23-0061-2 page 5-57).
            if (!_normalMode || _frameReject) return;
            _frameReject = true;
            _rejected[0] = control;
            _rejected[1] = (control & 0x03) == 0x03 ? (byte)0 : (byte)((_receiveNumber << 5) | (((_sendNumber + _unconfirmed) & 7) << 1));
            _rejected[2] = status;
        }

        private void BuildReply()
        {
            _sender.Begin();
            byte response = _response;
            _response = 0;
            if (_frameReject)
            {
                _sender.Add(_address, FrameReject | Final, _rejected);
                return;
            }

            switch (response)
            {
                case UnnumberedAcknowledgment:
                    _sender.Add(_address, UnnumberedAcknowledgment | Final, default);
                    return;
                case Test:
                    _sender.Add(_address, Test | Final, _test.AsSpan(0, _testLength));
                    return;
                case ExchangeIdentification:
                    _sender.Add(_address, ExchangeIdentification | Final, _identification);
                    return;
                default:
                    BuildNumberedReply();
                    return;
            }
        }

        private void BuildNumberedReply()
        {
            if (!_normalMode)
            {
                _sender.Add(_address, DisconnectedMode | Final, default);
                return;
            }

            Answering?.Invoke();
            int frames = _otherBusy ? 0 : Math.Min(_queued, 7);
            for (int i = 0; i < frames; i++)
            {
                int slot = (_queueHead + i) % MaximumQueue;
                int control = (_receiveNumber << 5) | (((_sendNumber + i) & 7) << 1);
                if (i == frames - 1) control |= Final;
                _sender.Add(_address, (byte)control, _queue[slot].AsSpan(0, _queueLength[slot]));
            }

            if (frames > _unconfirmed) _unconfirmed = frames;
            if (frames != 0) return;
            int status = (Busy ? ReceiveNotReady : ReceiveReady) | Final | (_receiveNumber << 5);
            _sender.Add(_address, (byte)status, default);
        }

        private void Stop(string message)
        {
            _stopped = true;
            _normalMode = false;
            _polled = false;
            LastProblem = message;
            Problem?.Invoke(message);
            _wake?.Invoke();
        }
    }
}
