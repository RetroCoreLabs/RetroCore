//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using RetroCore.Devices.S370.Display3270;
using RetroIO.Protocols.Tn3270;
using ScreenModel = RetroIO.Protocols.Tn3270.Display3270;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>Who owns the screen of a logical unit (GA23-0061-2 chapter 5, "Device Ownership").</summary>
    public enum Ibm3274ScreenOwner
    {
        /// <summary>No session: the LU is not active.</summary>
        Unowned,

        /// <summary>The SSCP-SLU session: the host's control program writes plain text.</summary>
        Sscp,

        /// <summary>An LU-LU session is bound: a host program writes the 3270 data stream.</summary>
        Program,
    }

    /// <summary>The send/receive state of a half-duplex flip-flop LU-LU session (GA23-0061-2 chapter 5, "Session States").</summary>
    public enum Ibm3274Direction
    {
        /// <summary>Either end may begin: between brackets.</summary>
        Contention,

        /// <summary>The 3274 may send (the host gave it the direction).</summary>
        Send,

        /// <summary>The host may send; the 3274 waits.</summary>
        Receive,
    }

    /// <summary>
    /// One display logical unit (LU type 2) of an SNA 3274 with a 3278 behind it. The screen is a
    /// TN3270 client: it connects through the machine's shared 3270 server like a channel 3270,
    /// and a connected client is a display with its power on.
    /// </summary>
    /// <remarks>
    /// <para>The outbound 3270 data stream is checked by RetroIO's screen model (the same one the
    /// channel 3270 uses) and passed to the client; the client's inbound records are the inbound
    /// data stream and go to the host as they are. The model also holds what the SSCP writes on the
    /// SSCP-SLU session, which is sent to the client as a full write.</para>
    /// <para>Client events come on host threads and are queued; everything else runs on the machine
    /// thread.</para>
    /// </remarks>
    public sealed class Ibm3274SnaUnit : IStationDevice
    {
        private const byte ActivateLogicalUnit = 0x0D;
        private const byte DeactivateLogicalUnit = 0x0E;
        private const byte Bind = 0x31;
        private const byte Unbind = 0x32;
        private const byte StartDataTraffic = 0xA0;
        private const byte Clear = 0xA1;
        private const byte Cancel = 0x83;
        private const byte Chase = 0x84;
        private const byte BidRequest = 0xC8;

        // A chain the host sends is collected here and applied to the screen at its end. A
        // chosen limit; a longer chain gets sense X'1002' (RU length error).
        private const int ChainLimit = 16384;

        private readonly Ibm3274Sna _sna;
        private readonly ScreenModel _screen;
        private readonly ConcurrentQueue<StationEvent> _events = new ConcurrentQueue<StationEvent>();
        private readonly byte[] _chain = new byte[ChainLimit];
        private readonly byte[][] _inbound = new byte[16][];
        private readonly int _model;
        private IDisplayStationLink? _link;
        private byte[]? _captured;
        private bool _capturing;
        private int _chainLength;
        private bool _inChain;
        private bool _chainError;

        // Set when a Read Partition Query came in a chain without change direction and was passed
        // to the display anyway (Ronny's decision of 2026-12-04, see Data): the next inbound record,
        // the query reply, may be sent while the host holds the direction.
        private bool _queryReplyOutOfTurn;
        private ushort _expectedSnf;
        private ushort _sendSnf;
        private int _maxInboundRu = 256;
        private int _sendPacing;
        private int _paceLeft;
        private byte _inboundResponseMode = Ibm3274Sna.DefiniteResponse1 | Ibm3274Sna.ExceptionResponse;
        private int _inboundHead;
        private int _inboundCount;
        private bool _notifyPending;

        /// <summary>Make a unit.</summary>
        /// <param name="sna">The 3274's SNA half.</param>
        /// <param name="address">The local address, 2 to 33.</param>
        /// <param name="model">The 3278 model, 2 to 5.</param>
        internal Ibm3274SnaUnit(Ibm3274Sna sna, byte address, int model)
        {
            _sna = sna;
            Address = address;
            _model = model;

            // The default size of every 3278 model is 24 x 80; the alternate is the model's own
            // (GA23-0061-2 page 1-21, the table of default screen sizes).
            int rows = model switch { 3 => 32, 4 => 43, 5 => 27, _ => 24 };
            int columns = model == 5 ? 132 : 80;
            _screen = new ScreenModel(24, 80, rows, columns);
            _screen.InboundRecord += ModelRecord;
            _screen.ProtocolError += ModelError;
        }

        /// <summary>Gets the local address (DAF' of requests to it).</summary>
        public byte Address { get; }

        /// <summary>Gets the 3278 model.</summary>
        public int Model => _model;

        /// <summary>Gets a value indicating whether the SSCP-SLU session is active (ACTLU answered).</summary>
        public bool Active { get; private set; }

        /// <summary>Gets a value indicating whether an LU-LU session is bound.</summary>
        public bool Bound { get; private set; }

        /// <summary>Gets the primary LU's address, while bound.</summary>
        public byte PrimaryAddress { get; private set; }

        /// <summary>Gets a value indicating whether data traffic is active (SDT answered, no CLEAR since).</summary>
        public bool DataTraffic { get; private set; }

        /// <summary>Gets a value indicating whether the session is between brackets.</summary>
        public bool BetweenBrackets { get; private set; } = true;

        /// <summary>Gets the send/receive state.</summary>
        public Ibm3274Direction Direction { get; private set; }

        /// <summary>Gets who owns the screen.</summary>
        public Ibm3274ScreenOwner Owner => Bound ? Ibm3274ScreenOwner.Program : Active ? Ibm3274ScreenOwner.Sscp : Ibm3274ScreenOwner.Unowned;

        /// <summary>Gets a value indicating whether the display's power is on: a TN3270 client is connected.</summary>
        public bool PowerOn => _link != null;

        /// <summary>Gets the screen model: what the host wrote, checked.</summary>
        public ScreenModel Screen => _screen;

        /// <summary>Gets the last error the screen model reported for an outbound record, or empty.</summary>
        public string LastScreenError { get; private set; } = string.Empty;

        /// <inheritdoc/>
        public void StationConnected(IDisplayStationLink link)
        {
            ArgumentNullException.ThrowIfNull(link);
            _events.Enqueue(new StationEvent(StationEventKind.Connected, link, null));
        }

        /// <inheritdoc/>
        public void StationRecord(ReadOnlySpan<byte> record) => _events.Enqueue(new StationEvent(StationEventKind.Record, null, record.ToArray()));

        /// <inheritdoc/>
        public void StationDisconnected(IDisplayStationLink link)
        {
            ArgumentNullException.ThrowIfNull(link);
            _events.Enqueue(new StationEvent(StationEventKind.Disconnected, link, null));
        }

        /// <inheritdoc/>
        public void StationResponse(bool positive, byte status)
        {
            // The session asks the client for no responses.
        }

        /// <inheritdoc/>
        public void StationErrorCleared()
        {
            // No error is reported to the client.
        }

        /// <summary>End every session of the unit: ACTPU, DACTPU or a link reset.</summary>
        internal void Deactivate()
        {
            if (Bound) EndSession();
            Active = false;
            _notifyPending = false;
            _inboundCount = 0;
        }

        /// <summary>A request for this unit, the PU active.</summary>
        /// <param name="th">Transmission header.</param>
        /// <param name="rh">Request header.</param>
        /// <param name="ru">Request unit.</param>
        internal void RequestReceived(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            byte category = (byte)(rh[0] & Ibm3274Sna.CategoryMask);
            byte code = ru.Length > 0 && category != Ibm3274Sna.CategoryFmd ? ru[0] : (byte)0;
            byte origin = th[3];

            if (category == Ibm3274Sna.CategorySc && code == ActivateLogicalUnit)
            {
                ActivateUnit(th, rh, ru);
                return;
            }

            if (!Active)
            {
                // Page 5-8: before ACTLU and after DACTLU, "SLU not active".
                _sna.Respond(th, rh, ru, 0x80090000, default, false);
                return;
            }

            if (category == Ibm3274Sna.CategorySc && code == DeactivateLogicalUnit)
            {
                if (Bound) EndSession();
                Active = false;
                _notifyPending = false;
                _sna.Respond(th, rh, ru, 0, stackalloc byte[] { DeactivateLogicalUnit }, false);
                return;
            }

            if (category == Ibm3274Sna.CategorySc && code == Bind)
            {
                BindSession(th, rh, ru);
                return;
            }

            bool fromSscp = origin == _sna.SscpAddress && !(Bound && origin == PrimaryAddress);
            if (fromSscp && category == Ibm3274Sna.CategoryFmd)
            {
                SscpData(th, rh, ru);
                return;
            }

            if (!Bound || origin != PrimaryAddress)
            {
                // Page 5-9: a request of the LU-LU session other than BIND with no session gets
                // X'8005' (no session).
                _sna.Respond(th, rh, ru, 0x80050000, default, false);
                return;
            }

            switch (category)
            {
                case Ibm3274Sna.CategorySc:
                    SessionControl(th, rh, ru, code);
                    return;
                case Ibm3274Sna.CategoryDfc:
                    DataFlowControl(th, rh, ru, code);
                    return;
                case Ibm3274Sna.CategoryFmd:
                    Data(th, rh, ru);
                    return;
                default:
                    _sna.Report("IBM 3274: a network control request to LU " + Address + " is not built; it gets sense X'1007' (category not supported).");
                    _sna.Respond(th, rh, ru, 0x10070000, default, false);
                    return;
            }
        }

        /// <summary>A response from the host to something this unit sent.</summary>
        /// <param name="th">Transmission header.</param>
        /// <param name="rh">Response header.</param>
        /// <param name="ru">Response unit.</param>
        internal void ResponseReceived(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            bool negative = (rh[1] & Ibm3274Sna.ExceptionResponse) != 0;
            if ((rh[1] & Ibm3274Sna.Pacing) != 0) _paceLeft += _sendPacing;
            if (_notifyPending && th[3] == 0)
            {
                // Page 5-9: a negative response to Notify means the SSCP does not take Notify;
                // every BIND to a powered-off device then gets X'080A' until a new ACTPU.
                _notifyPending = false;
                if (negative) _sna.PowerOffSense = Ibm3274Sna.SensePowerOffNoNotify;
                return;
            }

            if (negative)
            {
                uint sense = ru.Length >= 4 ? BinaryPrimitives.ReadUInt32BigEndian(ru) : 0;
                _sna.Report("IBM 3274: LU " + Address + " got a negative response, sense X'" + sense.ToString("X8")
                    + "', to data it sent. The 3274's error recovery for it (ERP1, Cancel) is not built.");
            }
        }

        /// <summary>Hand over to the PU what waits: the client's events and records, while polled.</summary>
        internal void Pump()
        {
            while (_events.TryDequeue(out StationEvent e))
            {
                switch (e.Kind)
                {
                    case StationEventKind.Connected:
                        _link = e.Link;
                        PowerChanged(true);
                        ShowScreen();
                        break;
                    case StationEventKind.Disconnected:
                        if (_link == e.Link)
                        {
                            _link = null;
                            PowerChanged(false);
                        }

                        break;
                    default:
                        OperatorRecord(e.Record!);
                        break;
                }
            }

            SendInbound();
        }

        private void ActivateUnit(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            // Page 5-8: a second ACTLU ends the LU-LU session and answers positively again.
            if (Bound) EndSession();
            bool wasActive = Active;
            Active = true;
            _notifyPending = false;
            if (!wasActive) _screen.Unbind();

            // RSP(ACTLU) (GA27-3136-5 page 4-170): the request code; the type of activation
            // selected, the same as asked; the FM and TS profiles, the same as asked; control
            // vector X'00' in bytes 3-7; control vector X'0C' in bytes 8-23. GA23-0061-2 page 5-9
            // says the 3274 puts X'0C' there to give the device's power. The values are those
            // GA27-3136-5 gives for a two-byte response (no session limit given, count 0, mode
            // table name eight blanks), with the secondary LU capability of the 3274's Notify
            // (page 5-9): b'0011' with power on, b'0001' with power off. Vector X'00' is left at
            // its defaults (all 0): the 3274 manual does not give it (BUGS.md).
            Span<byte> reply = stackalloc byte[24];
            reply.Clear();
            reply[0] = ActivateLogicalUnit;
            reply[1] = ru.Length > 1 ? ru[1] : (byte)0x01;
            reply[2] = ru.Length > 2 ? ru[2] : (byte)0;
            reply[3] = 0x00;
            reply[4] = 0x03;
            reply[8] = 0x0C;
            reply[9] = 0x0E;
            reply[10] = PowerOn ? (byte)0x03 : (byte)0x01;
            reply.Slice(16, 8).Fill(0x40);
            _sna.Respond(th, rh, ru, 0, reply, false);
        }

        private void BindSession(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            byte origin = th[3];
            if (Bound)
            {
                // Page 5-9: X'0815' from the same sender, X'0805' from another.
                _sna.Respond(th, rh, ru, origin == PrimaryAddress ? 0x08150000u : 0x08050000u, default, false);
                return;
            }

            if (!PowerOn)
            {
                _sna.Respond(th, rh, ru, _sna.PowerOffSense, default, false);
                return;
            }

            string? why = CheckBind(ru);
            BindImage image = default;
            if (why == null && !BindImage.TryRead(ru, out image, out string? error)) why = error;
            if (why == null && !_screen.ApplyBind(in image)) why = "the screen sizes in bytes 20 to 24 do not fit a 3278 model " + _model + " (Figure 1-11): " + LastScreenError;
            if (why != null)
            {
                LastScreenError = why;
                _sna.Respond(th, rh, ru, 0x08210000, default, false);
                return;
            }

            Bound = true;
            PrimaryAddress = origin;
            DataTraffic = false;
            ResetFlows();

            // Byte 10: the largest RU the 3274 may send, at most 1024 (page 5-30). Byte 8, bits
            // 2-7: the secondary's send pacing count (GA27-3136-5, BIND). Byte 5, bits 2-3: the
            // response the secondary asks for its chains, b'01' exception, b'10' definite, b'11'
            // either; with b'11' this 3274 asks for exception response, a chosen value (BUGS.md).
            // Bits 2-3 count from the leftmost bit 0: mask X'30' (before 2026-12-03 the code read
            // bits 4-5 by mistake, which TK5's X'90' hid: both readings gave exception response).
            _maxInboundRu = Math.Min(1024, RuSize(ru[10]));
            _sendPacing = ru[8] & 0x3F;
            _paceLeft = _sendPacing;
            _inboundResponseMode = ((ru[5] >> 4) & 3) == 2 ? Ibm3274Sna.DefiniteResponse1 : (byte)(Ibm3274Sna.DefiniteResponse1 | Ibm3274Sna.ExceptionResponse);
            _sna.Respond(th, rh, ru, 0, stackalloc byte[] { Bind }, false);
            ShowScreen();
        }

        /// <summary>
        /// The checks of GA23-0061-2 Figure 5-22 (page 5-62) for LU type 2. Bytes 20 to 24 are the
        /// screen model's (<see cref="ScreenModel.ApplyBind"/>, Figure 1-11).
        /// </summary>
        /// <param name="ru">The BIND.</param>
        /// <returns>Null when it passes, else why not.</returns>
        private static string? CheckBind(ReadOnlySpan<byte> ru)
        {
            if (ru.Length < BindImage.LengthWithScreenSize)
            {
                return "the BIND has " + ru.Length + " bytes and stops before byte 24; what a 3274 does with a shorter one is not in Figure 5-22 (BUGS.md)";
            }

            if ((ru[1] & 0xF0) != 0x00 || (ru[1] & 0x0F) != 0x01) return "byte 1 is not X'01'";
            if (ru[2] != 0x03 || ru[3] != 0x03) return "bytes 2 and 3 are not X'03'";
            if ((ru[4] & 0x40) != 0) return "byte 4 bit 1 is 1";
            if ((ru[4] & 0x30) == 0) return "byte 4 bits 2-3 are 00";
            if ((ru[4] & 0x02) != 0) return "byte 4 bit 6 is 1";
            if ((ru[4] & 0x01) == 0) return "byte 4 bit 7 is 0";
            if ((ru[5] & 0x80) == 0) return "byte 5 bit 0 is 0";
            if ((ru[5] & 0x30) == 0) return "byte 5 bits 2-3 are 00";
            if ((ru[6] & 0x40) != 0) return "byte 6 bit 1 is 1";
            if ((ru[6] & 0x20) == 0) return "byte 6 bit 2 is 0";
            if ((ru[6] & 0x10) == 0) return "byte 6 bit 3 is 0";
            if ((ru[7] & 0xC0) != 0x80) return "byte 7 bits 0-1 are not 10";
            if ((ru[7] & 0x20) != 0) return "byte 7 bit 2 is 1";
            if ((ru[7] & 0x10) != 0) return "byte 7 bit 3 is 1";

            // Byte 10 is checked; page 5-30 gives the rule: at least 64 bytes.
            if (RuSize(ru[10]) < 64) return "byte 10 asks for RUs under 64 bytes";
            if (ru[14] != 0x02) return "byte 14 is not LU type 2";
            if (ru.Length > 26 && ru[26] != 0x00) return "byte 26 is not X'00'";

            // Byte 6 bit 4 is "feature dependent" in Figure 5-22, with no rule given (BUGS.md):
            // it is not checked.
            return null;
        }

        /// <summary>An RU size byte: a mantissa in bits 0-3 times 2 to the power of bits 4-7; 0 for X'00' (GA23-0061-2 page 5-12).</summary>
        private static int RuSize(byte value) => value < 0x80 ? 0 : (value >> 4) << (value & 0x0F);

        private void SessionControl(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru, byte code)
        {
            switch (code)
            {
                case Unbind:
                    EndSession();
                    _sna.Respond(th, rh, ru, 0, stackalloc byte[] { Unbind }, false);

                    // Page 5-9: at Unbind the SLU checks the power; off, a Notify goes to the SSCP.
                    if (!PowerOn) SendNotify(false);
                    return;
                case StartDataTraffic:
                    DataTraffic = true;
                    _sna.Respond(th, rh, ru, 0, stackalloc byte[] { StartDataTraffic }, false);
                    return;
                case Clear:
                    DataTraffic = false;
                    ResetFlows();
                    _sna.Respond(th, rh, ru, 0, stackalloc byte[] { Clear }, false);
                    return;
                default:
                    _sna.Report("IBM 3274: session control request X'" + code.ToString("X2") + "' to LU " + Address + " is not built; it gets sense X'1003'.");
                    _sna.Respond(th, rh, ru, 0x10030000, default, false);
                    return;
            }
        }

        private void DataFlowControl(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru, byte code)
        {
            if (!DataTraffic)
            {
                _sna.Respond(th, rh, ru, 0x20050000, default, false);
                return;
            }

            if (!InSequence(th, rh, ru)) return;
            switch (code)
            {
                case Cancel:
                    // Ends the chain the host was sending; what came of it is thrown away.
                    _inChain = false;
                    _chainError = false;
                    _chainLength = 0;
                    _sna.Respond(th, rh, ru, 0, stackalloc byte[] { Cancel }, false);
                    return;
                case Chase:
                    // Every earlier response has been queued already.
                    _sna.Respond(th, rh, ru, 0, stackalloc byte[] { Chase }, false);
                    return;
                case BidRequest:
                    // Between brackets with nothing of its own begun, the 3274 lets the host
                    // begin; otherwise X'0813', bracket bid reject.
                    bool free = BetweenBrackets && _inboundCount == 0;
                    _sna.Respond(th, rh, ru, free ? 0u : 0x08130000u, stackalloc byte[] { BidRequest }, false);
                    return;
                default:
                    _sna.Report("IBM 3274: data flow control request X'" + code.ToString("X2") + "' to LU " + Address + " is not built; it gets sense X'1003'.");
                    _sna.Respond(th, rh, ru, 0x10030000, default, false);
                    return;
            }
        }

        private void Data(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            if (!DataTraffic)
            {
                _sna.Respond(th, rh, ru, 0x20050000, default, false);
                return;
            }

            if (!InSequence(th, rh, ru)) return;
            bool begin = (rh[0] & Ibm3274Sna.BeginChain) != 0;
            bool end = (rh[0] & Ibm3274Sna.EndChain) != 0;
            bool pacing = (rh[1] & Ibm3274Sna.Pacing) != 0;
            uint sense = 0;

            if (_chainError && !begin)
            {
                // After a negative response the rest of the chain is thrown away (ERP1).
                if (end) _chainError = false;
                Paced(th, pacing, false);
                return;
            }

            if (begin == _inChain)
            {
                sense = 0x20020000;
            }
            else if (begin && BetweenBrackets && (rh[2] & Ibm3274Sna.BeginBracket) == 0)
            {
                sense = 0x20030000;
            }
            else if (begin && !BetweenBrackets && (rh[2] & Ibm3274Sna.BeginBracket) != 0)
            {
                sense = 0x20030000;
            }
            else if (begin && Direction == Ibm3274Direction.Send)
            {
                // The 3274 holds the direction: X'081B', receiver in transmit mode.
                sense = 0x081B0000;
            }
            else if (_chainLength + ru.Length > ChainLimit)
            {
                sense = 0x10020000;
            }

            if (sense != 0)
            {
                _inChain = false;
                _chainLength = 0;
                _chainError = !end;
                bool sent = _sna.Respond(th, rh, ru, sense, default, pacing);
                Paced(th, pacing, sent);
                return;
            }

            if (begin)
            {
                _inChain = true;
                _chainLength = 0;
                if ((rh[2] & Ibm3274Sna.BeginBracket) != 0) BetweenBrackets = false;
                Direction = Ibm3274Direction.Receive;
            }

            ru.CopyTo(_chain.AsSpan(_chainLength));
            _chainLength += ru.Length;
            if (end)
            {
                _inChain = false;

                // DELIBERATE DEPARTURE from GA23-0061-2 page 1-35 and page 1-65 (Processing of
                // Read Partition-Query, SNA, condition 1d), decided by Ronny on 2026-12-04: the
                // manual rejects a query in a chain without change direction, or with end bracket,
                // with X'0829'. TSO on TK5 (terminal mode MHP3278E, extended data stream) sends its
                // query so after its first screen, while it holds the direction of a half-duplex
                // flip-flop session, and then waits for the reply; with X'0829' it shows IKT00405I
                // and loops. This 3274 passes such a query to the display and sends the query reply
                // out of turn: as soon as the display gives it, in the host's bracket, with change
                // direction on its last element (the reply is what the host asked for, so it is
                // sent as the manual's step 4 "the data is transmitted inbound" would, only without
                // waiting for a change direction that TSO never sends). README "Query without change
                // direction"; Nuget BUGS.md.
                bool canReply = (rh[2] & Ibm3274Sna.ChangeDirection) != 0 && (rh[2] & Ibm3274Sna.EndBracket) == 0;
                if (!canReply && Sna3270Streams.HoldsQuery(_chain.AsSpan(0, _chainLength)))
                {
                    sense = ApplyChain();
                    if (sense == 0) _queryReplyOutOfTurn = true;
                }
                else
                {
                    sense = ApplyChain();
                }
                if (sense == 0)
                {
                    if ((rh[2] & Ibm3274Sna.EndBracket) != 0)
                    {
                        BetweenBrackets = true;
                        Direction = Ibm3274Direction.Contention;
                    }

                    if ((rh[2] & Ibm3274Sna.ChangeDirection) != 0) Direction = Ibm3274Direction.Send;
                }
            }

            bool responded = _sna.Respond(th, rh, ru, sense, default, pacing);
            Paced(th, pacing, responded);
        }

        /// <summary>The 3274 is ready again at once: the pacing response goes in the response, or alone.</summary>
        private void Paced(ReadOnlySpan<byte> th, bool asked, bool inResponse)
        {
            if (asked && !inResponse) _sna.IsolatedPacingResponse(th);
        }

        /// <summary>Check the sequence number of a normal-flow request of the LU-LU session (X'2001').</summary>
        private bool InSequence(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            ushort snf = BinaryPrimitives.ReadUInt16BigEndian(th.Slice(4));
            ushort expected = (ushort)(_expectedSnf + 1);
            if (snf != expected)
            {
                _sna.Respond(th, rh, ru, 0x20010000, default, false);
                return false;
            }

            _expectedSnf = expected;
            return true;
        }

        /// <summary>Apply a whole chain to the screen and pass it to the display.</summary>
        /// <returns>0, or the sense of the error.</returns>
        private uint ApplyChain()
        {
            ReadOnlySpan<byte> record = _chain.AsSpan(0, _chainLength);
            _chainLength = 0;
            if (record.Length == 0) return 0;
            if (_link == null)
            {
                _sna.Report("IBM 3274: LU " + Address + " got data in its LU-LU session with the display powered off; the 3274's LUSTAT for it is not built. It gets sense X'080A'.");
                return 0x080A0000;
            }

            if (!_screen.ProcessOutbound(record)) return 0x10050000;
            _link.SendRecord(record);
            return 0;
        }

        /// <summary>A message from the SSCP on the SSCP-SLU session: plain text (GA23-0061-2 page 5-37).</summary>
        private void SscpData(ReadOnlySpan<byte> th, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            if (Bound || (rh[0] & Ibm3274Sna.FormatIndicator) != 0)
            {
                _sna.Report("IBM 3274: LU " + Address + " got " + (Bound ? "SSCP data while an LU-LU session is bound" : "a formatted request from the SSCP")
                    + "; this is not built. It gets sense X'1003'.");
                _sna.Respond(th, rh, ru, 0x10030000, default, false);
                return;
            }

            if (!_screen.ProcessSscpLuData(ru))
            {
                _sna.Respond(th, rh, ru, 0x10050000, default, false);
                return;
            }

            _sna.Respond(th, rh, ru, 0, default, false);
            ShowScreen();
        }

        /// <summary>The operator's record from the client: the inbound 3270 data stream.</summary>
        private void OperatorRecord(byte[] record)
        {
            if (!Bound)
            {
                _sna.Report("IBM 3274: LU " + Address + ": the operator sent from the screen while it is "
                    + (Active ? "owned by the SSCP; character-coded input on the SSCP-SLU session is not built" : "unowned; it goes nowhere") + ".");
                return;
            }

            if (_inboundCount == _inbound.Length)
            {
                _sna.Report("IBM 3274: LU " + Address + ": more than " + _inbound.Length + " records of the operator wait; this one is dropped.");
                return;
            }

            _inbound[(_inboundHead + _inboundCount) % _inbound.Length] = record;
            _inboundCount++;
        }

        /// <summary>
        /// Send what the operator sent, when the session lets the 3274 send: data traffic active,
        /// between brackets or holding the direction. Each record is one chain: the first element
        /// begins a bracket when between brackets, the last changes the direction (page 5-23:
        /// "CD with each LIC or OIC").
        /// </summary>
        private void SendInbound()
        {
            Span<byte> rh = stackalloc byte[3];
            while (_inboundCount > 0 && Bound && DataTraffic && (Direction != Ibm3274Direction.Receive || _queryReplyOutOfTurn))
            {
                byte[] record = _inbound[_inboundHead];
                int pieces = Math.Max(1, (record.Length + _maxInboundRu - 1) / _maxInboundRu);
                if (_sendPacing > 0 && _paceLeft < pieces) return;
                _inboundHead = (_inboundHead + 1) % _inbound.Length;
                _inboundCount--;
                _queryReplyOutOfTurn = false;

                for (int i = 0; i < pieces; i++)
                {
                    int at = i * _maxInboundRu;
                    int length = Math.Min(_maxInboundRu, record.Length - at);
                    bool first = i == 0;
                    bool last = i == pieces - 1;
                    bool paced = _sendPacing > 0 && _paceLeft == _sendPacing;
                    if (_sendPacing > 0) _paceLeft--;
                    rh[0] = (byte)(Ibm3274Sna.CategoryFmd | (first ? Ibm3274Sna.BeginChain : 0) | (last ? Ibm3274Sna.EndChain : 0));
                    rh[1] = (byte)(_inboundResponseMode | (paced ? Ibm3274Sna.Pacing : 0));
                    rh[2] = (byte)((first && BetweenBrackets ? Ibm3274Sna.BeginBracket : 0) | (last ? Ibm3274Sna.ChangeDirection : 0));
                    _sendSnf++;
                    _sna.Queue(PrimaryAddress, Address, _sendSnf, false, rh, record.AsSpan(at, length));
                }

                BetweenBrackets = false;
                Direction = Ibm3274Direction.Receive;
            }
        }

        /// <summary>The power of the display changed: a Notify to the SSCP while it owns the LU and no session is bound (page 5-9).</summary>
        private void PowerChanged(bool on)
        {
            if (Bound && !on)
            {
                _sna.Report("IBM 3274: the display of LU " + Address + " went off during an LU-LU session; the 3274's negative response and LUSTAT for it are not built.");
                return;
            }

            if (Active && !Bound) SendNotify(on);
        }

        /// <summary>Notify, as GA23-0061-2 page 5-8 and 5-9 give it, to the SSCP.</summary>
        private void SendNotify(bool on)
        {
            Span<byte> rh = stackalloc byte[] { 0x0B, 0x80, 0x00 };
            Span<byte> ru = stackalloc byte[] { 0x81, 0x06, 0x20, 0x0C, 0x06, (byte)(on ? 0x03 : 0x01), 0x00, 0x00, 0x00, 0x00, 0x00 };
            _notifyPending = true;
            _sna.Queue(0x00, Address, 0, false, rh, ru);
        }

        private void EndSession()
        {
            Bound = false;
            DataTraffic = false;
            ResetFlows();
            _inboundCount = 0;
            _screen.Unbind();
            ShowScreen();
        }

        private void ResetFlows()
        {
            _expectedSnf = 0;
            _sendSnf = 0;
            _inChain = false;
            _chainError = false;
            _queryReplyOutOfTurn = false;
            _chainLength = 0;
            BetweenBrackets = true;
            Direction = Ibm3274Direction.Contention;
            _paceLeft = _sendPacing;
        }

        /// <summary>Put the screen model's contents on the client, as one Erase/Write with keyboard restore.</summary>
        private void ShowScreen()
        {
            if (_link == null) return;
            _capturing = true;
            _captured = null;
            _screen.ProcessOutbound(stackalloc byte[] { Command3270.ReadBuffer });
            _capturing = false;
            if (_captured == null)
            {
                _sna.Report("IBM 3274: LU " + Address + ": the screen could not be read to show it (" + LastScreenError + ").");
                return;
            }

            // WCC X'02': keyboard restore (GA23-0059-4 Figure 3-4).
            _link.SendRecord(Ibm3270Records.FullWrite(Command3270.EraseWrite, 0x02, _captured, _screen.Size));
        }

        private void ModelRecord(ReadOnlySpan<byte> record)
        {
            if (_capturing) _captured = record.ToArray();
        }

        private void ModelError(string message) => LastScreenError = message;

        private enum StationEventKind
        {
            Connected,
            Record,
            Disconnected,
        }

        private readonly record struct StationEvent(StationEventKind Kind, IDisplayStationLink? Link, byte[]? Record);
    }
}
