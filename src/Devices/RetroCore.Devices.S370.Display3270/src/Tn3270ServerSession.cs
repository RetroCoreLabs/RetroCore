//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Text;
using RetroIO.Protocols.Telnet;
using RetroIO.Protocols.Tn3270;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>Bytes the session wants written to the client.</summary>
    /// <param name="bytes">The bytes; only valid during the call.</param>
    public delegate void Tn3270OutputHandler(ReadOnlySpan<byte> bytes);

    /// <summary>One inbound 3270 record from the client, telnet framing (and TN3270E header) removed.</summary>
    /// <param name="record">The record; only valid during the call.</param>
    public delegate void Tn3270RecordHandler(ReadOnlySpan<byte> record);

    /// <summary>The client has reached 3270 mode (again).</summary>
    /// <param name="terminalType">The terminal type it sent, for example IBM-3278-2.</param>
    public delegate void Tn3270ReadyHandler(string terminalType);

    /// <summary>The session cannot go on (the client refused an option, wrong model).</summary>
    /// <param name="reason">Why, in plain words.</param>
    public delegate void Tn3270FailedHandler(string reason);

    /// <summary>Something the session ignored, worth a log line.</summary>
    /// <param name="message">What, in plain words.</param>
    public delegate void Tn3270NoticeHandler(string message);

    /// <summary>
    /// A TN3270E RESPONSE message from the client (RFC 2355 section 10.4.1): its answer to a record
    /// the session sent with ERROR-RESPONSE.
    /// </summary>
    /// <param name="positive">True for POSITIVE-RESPONSE, false for NEGATIVE-RESPONSE.</param>
    /// <param name="status">The one data byte: for a negative response 0 Command Reject, 1 Intervention Required, 2 Operation Check, 3 Component Disconnected.</param>
    /// <param name="sequence">The SEQ-NUMBER of the record answered.</param>
    public delegate void Tn3270ResponseHandler(bool positive, byte status, ushort sequence);

    /// <summary>
    /// A TN3270E REQUEST message with ERR-COND-CLEARED from the client (RFC 2355 section 10.4.1):
    /// an error condition it reported earlier is over.
    /// </summary>
    public delegate void Tn3270ErrorClearedHandler();

    /// <summary>
    /// The server side of a TN3270 session, plain (RFC 1576) or TN3270E (RFC 2355), without a
    /// socket: bytes in through <see cref="Feed"/>, bytes out through the output handler. The telnet
    /// byte layer and the option negotiation are RetroIO's shared <see cref="TelnetReader"/>,
    /// <see cref="TelnetEncoder"/> and <see cref="TelnetOptionNegotiator"/> (RFC 1143).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Negotiation (RFC 1576 section 4): the server sends DO TERMINAL-TYPE; when the client agrees
    /// it is asked for its type (SB TERMINAL-TYPE SEND, RFC 1091); a type of the form IBM-3278-n or
    /// IBM-3279-n, with or without -E, naming the configured model, is taken; then EOR (RFC 885) and
    /// BINARY (RFC 856) are asked for in both directions. With all of them on, the session is in
    /// 3270 mode and every record ends with IAC EOR.
    /// </para>
    /// <para>
    /// TN3270E (RFC 2355), when <see cref="Tn3270SessionOptions.OfferTn3270E"/> is on: after the
    /// terminal type the server sends DO TN3270E instead of asking for EOR and BINARY. A client that
    /// answers WONT goes on in plain TN3270 (RFC 2355 section 2). A client that answers WILL is sent
    /// SEND DEVICE-TYPE and must ask for this station's device type (section 7.1), optionally with
    /// CONNECT or ASSOCIATE; then it starts the FUNCTIONS negotiation (section 7.2). This session
    /// takes RESPONSES, and for a printer DATA-STREAM-CTL; it removes BIND-IMAGE and SYSREQ, which
    /// "can only be supported when the TN3270E server represents SNA terminals" / "SNA devices"
    /// (sections 10.3, 10.5), and SCS-CTL-CODES, because GA23-0061-2 page 2-25 gives SCS control
    /// codes to the 3287 only "when operating as LU type 1" (an SNA session), and this is a local
    /// non-SNA 3274. Once both are agreed the session is in 3270 mode and every record carries the
    /// 5-byte header (section 8.1): 3270-DATA, and with RESPONSES the flag ERROR-RESPONSE ("A non-SNA
    /// server should set RESPONSE-FLAG to ERROR-RESPONSE", section 10.4) and a sequence number.
    /// </para>
    /// <para>
    /// NVT mode. Plain TN3270: when the client turns BINARY or EOR off it has left 3270 mode
    /// (RFC 1576 section 4); the session asks for them again once, and when they are back on it is
    /// in 3270 mode again and raises <see cref="Ready"/>, so the device sends the whole screen.
    /// TN3270E: an NVT-DATA message is a request to switch to NVT mode, and the client erases its
    /// screen on every switch (RFC 2355 section 9.1); the session takes the switch and switches
    /// straight back by raising <see cref="Ready"/>: the device's whole screen then goes out as
    /// 3270-DATA, which is the switch back. Data in NVT mode, before 3270 mode or after it, is
    /// dropped with a notice: a display station on a local 3274 takes input only as the 3270 data
    /// stream from its keyboard (GA23-0061-2 chapter 1), and this server holds no NVT dialog of its
    /// own (RFC 1576 section 4 makes one optional: "Some existing TN3270 servers start a client
    /// connection using an NVT telnet dialog").
    /// </para>
    /// <para>
    /// ATTN and SYS REQ. IAC BREAK (RFC 1576 section 8) and, under TN3270E, IAC IP (RFC 2355
    /// section 11) stand for the ATTN key; both RFCs say a server for non-SNA 3270 devices ignores
    /// them, and GA23-0061-2 page C-10 says the same of the station: ATTN works "in an SNA LU-LU
    /// session" and "Use of ATTN in any session except LU-LU causes an Input Inhibit Minus
    /// Function", which nothing at the host sees. IAC AO stands for SYS REQ only when the SYSREQ
    /// function is agreed (RFC 2355 section 10.5.2), which it never is here, so it is ignored. In a
    /// local D unit the SYS REQ key "performs the test-request function" (GA23-0061-2 page C-8); a
    /// TN3270 client sends that as a 3270 record starting SOH % / STX, which reaches the device like
    /// any other record (<see cref="Ibm3270Display"/> runs the test request read). IAC IP in plain
    /// TN3270 is "interpreted by some telnet servers as a SYSREQ key" and "servers representing
    /// non-SNA 3270 terminals may ignore" it (RFC 1576 section 9); this one ignores it.
    /// </para>
    /// <para>Not thread-safe: the caller serialises <see cref="Start"/>, <see cref="Feed"/> and <see cref="SendRecord"/>.</para>
    /// <para>Shared serial server (2026-12-02): that server asks a client for its terminal type
    /// itself, before it knows which display station the client goes to. <see cref="Resume"/> then
    /// runs this same negotiation from the start, checks that it would have sent exactly what the
    /// server sent, and reads what the client already answered, so the negotiation exists once.
    /// <see cref="Tn3270SessionOptions"/> says which terminal type forms are taken.</para>
    /// </remarks>
    public sealed class Tn3270ServerSession
    {
        // RFC 2355 section 3: the TN3270E subnegotiation codes.
        // REQUEST-FLAG ERR-COND-CLEARED, 0x00 (RFC 2355 section 8.1.1).
        private const byte RequestErrorConditionCleared = 0x00;

        private const byte EAssociate = 0x00;
        private const byte EConnect = 0x01;
        private const byte EDeviceType = 0x02;
        private const byte EFunctions = 0x03;
        private const byte EIs = 0x04;
        private const byte EReason = 0x05;
        private const byte EReject = 0x06;
        private const byte ERequest = 0x07;
        private const byte ESend = 0x08;

        // RFC 2355 section 3: reason codes.
        private const byte ReasonInvalidAssociate = 0x02;
        private const byte ReasonInvalidName = 0x03;
        private const byte ReasonInvalidDeviceType = 0x04;
        private const byte ReasonUnsupportedRequest = 0x07;

        // RFC 2355 section 3: function codes.
        private const byte FunctionBindImage = 0x00;
        private const byte FunctionDataStreamCtl = 0x01;
        private const byte FunctionResponses = 0x02;
        private const byte FunctionScsCtlCodes = 0x03;
        private const byte FunctionSysReq = 0x04;

        // RFC 2355 section 10.4: "If the counter reaches the maximum of 32767, it should be
        // restarted at zero."
        private const ushort MaxSequence = 32767;

        // The display model: the one made with, or the client's once its terminal type is read
        // when Tn3270SessionOptions.TakeClientModel is on.
        private int _model;
        private readonly Tn3270SessionOptions _options;
        private readonly Tn3270OutputHandler _output;
        private readonly TelnetReader _reader;
        private readonly TelnetOptionNegotiator _negotiator;
        private readonly ArrayBufferWriter<byte> _out = new ArrayBufferWriter<byte>(1024);
        private byte[] _record = new byte[4096];
        private int _recordLength;
        private bool _failed;

        // Resume: bytes the shared server already sent the client, which the negotiation must
        // produce again and which are then not sent a second time; null when not resuming.
        private byte[]? _alreadySent;
        private int _alreadySentMatched;

        // Plain TN3270: EOR and BINARY have been asked for (after the type, or after TN3270E was refused).
        private bool _plainAsked;

        // Plain TN3270: the client turned BINARY or EOR off once and was asked again.
        private bool _plainReasked;

        // BINARY or EOR to ask for again once the bytes being read are handled: asking inside the
        // option-changed call would put the DO/WILL ahead of the negotiator's own DONT/WONT
        // acknowledgment, and the client would read the acknowledgment last (RFC 854 order).
        private int _reaskOption = -1;
        private bool _reaskLocal;

        // TN3270E: where its negotiation is, the agreed functions, and the outbound sequence counter.
        private EStage _eStage;
        private bool _responses;
        private bool _addedDataStreamCtl;
        private ushort _sequence;
        private byte[] _lastFunctionsRequested = Array.Empty<byte>();

        /// <summary>
        /// Create a session for one client.
        /// </summary>
        /// <param name="model">The configured display model, 2 to 5; the client must name it.</param>
        /// <param name="output">Where bytes for the client go.</param>
        public Tn3270ServerSession(int model, Tn3270OutputHandler output)
            : this(model, output, new Tn3270SessionOptions())
        {
        }

        /// <summary>
        /// Create a session for one client, with the terminal type forms it takes.
        /// </summary>
        /// <param name="model">The configured display model, 2 to 5; the client must name it.</param>
        /// <param name="output">Where bytes for the client go.</param>
        /// <param name="options">Which terminal type forms are taken, and whether TN3270E is offered.</param>
        /// <exception cref="ArgumentException">TN3270E is offered without a device name.</exception>
        public Tn3270ServerSession(int model, Tn3270OutputHandler output, Tn3270SessionOptions options)
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(options);
            if (options.OfferTn3270E && string.IsNullOrEmpty(options.DeviceName))
            {
                throw new ArgumentException("TN3270E needs a device name to return in DEVICE-TYPE IS ... CONNECT (RFC 2355 section 7.1.4).", nameof(options));
            }

            _options = options;
            _model = model;
            _output = output;
            _reader = new TelnetReader(new ReaderHandler(this));
            _negotiator = new TelnetOptionNegotiator(new Policy(options.OfferTn3270E), SendNegotiation);
            _negotiator.OptionChanged += OnOptionChanged;
        }

        /// <summary>Raised for every complete inbound 3270 record in 3270 mode.</summary>
        public event Tn3270RecordHandler? RecordReceived;

        /// <summary>
        /// Raised when the session reaches 3270 mode, and again each time it comes back to it after
        /// NVT mode (the client's screen was reset, so the device sends it the whole screen).
        /// </summary>
        public event Tn3270ReadyHandler? Ready;

        /// <summary>Raised once, when the session cannot go on; the caller closes the connection.</summary>
        public event Tn3270FailedHandler? Failed;

        /// <summary>Raised for something ignored (a telnet command, data outside 3270 mode).</summary>
        public event Tn3270NoticeHandler? Notice;

        /// <summary>Raised for a TN3270E RESPONSE message from the client (RESPONSES agreed).</summary>
        public event Tn3270ResponseHandler? ResponseReceived;

        /// <summary>Raised for a TN3270E REQUEST ERR-COND-CLEARED from the client (RESPONSES agreed).</summary>
        public event Tn3270ErrorClearedHandler? ErrorConditionCleared;

        /// <summary>Gets the terminal type the client sent, or null before it did.</summary>
        public string? TerminalType { get; private set; }

        /// <summary>
        /// Gets the display model the session runs at, 2 to 5 (1 for a printer): the one it was
        /// made with, or the client's once its terminal type is read when
        /// <see cref="Tn3270SessionOptions.TakeClientModel"/> is on.
        /// </summary>
        public int Model => _model;

        /// <summary>Gets a value indicating whether the session is in 3270 mode.</summary>
        public bool In3270Mode { get; private set; }

        /// <summary>Gets a value indicating whether TN3270E is in effect (negotiated, functions agreed).</summary>
        public bool Tn3270E => _eStage == EStage.Done;

        /// <summary>Gets the device type the TN3270E client asked for and was given, or null.</summary>
        public string? DeviceType { get; private set; }

        /// <summary>Gets a value indicating whether the TN3270E RESPONSES function is agreed.</summary>
        public bool Responses => _responses && Tn3270E;

        /// <summary>Begin the negotiation: IAC DO TERMINAL-TYPE (RFC 1576 section 4).</summary>
        public void Start()
        {
            _negotiator.RequestRemoteEnable(TelnetOption.TerminalType);
            Flush();
        }

        /// <summary>
        /// Begin the negotiation for a client that another server already asked for its terminal
        /// type (the shared serial server). The negotiation runs from the start as
        /// <see cref="Start"/> would; what it sends is checked against <paramref name="alreadySent"/>
        /// and, where equal, not sent again; then <paramref name="received"/> is read as if it had
        /// just arrived.
        /// </summary>
        /// <param name="alreadySent">What the other server sent the client (IAC DO TERMINAL-TYPE, then IAC SB TERMINAL-TYPE SEND IAC SE).</param>
        /// <param name="received">Every byte the client sent so far.</param>
        /// <remarks>
        /// When the negotiation would have sent something else than <paramref name="alreadySent"/>,
        /// the two sides no longer agree on where the negotiation is, and the session fails with
        /// that reason rather than guessing.
        /// </remarks>
        public void Resume(ReadOnlySpan<byte> alreadySent, ReadOnlySpan<byte> received)
        {
            _alreadySent = alreadySent.ToArray();
            _alreadySentMatched = 0;
            Start();
            if (received.Length > 0) Feed(received);
        }

        /// <summary>Take bytes received from the client.</summary>
        /// <param name="bytes">The bytes, split anywhere.</param>
        public void Feed(ReadOnlySpan<byte> bytes)
        {
            _reader.Feed(bytes);
            if (_reaskOption >= 0)
            {
                byte option = (byte)_reaskOption;
                _reaskOption = -1;
                if (_reaskLocal)
                {
                    _negotiator.RequestLocalEnable(option);
                }
                else
                {
                    _negotiator.RequestRemoteEnable(option);
                }
            }

            Flush();
        }

        /// <summary>
        /// Send one outbound 3270 record: in TN3270E the 5-byte header first (RFC 2355 section 8.1),
        /// then the data with every 255 doubled, then IAC EOR (RFC 1576 section 4; RFC 885).
        /// </summary>
        /// <param name="record">The record, command byte first.</param>
        /// <exception cref="InvalidOperationException">The session is not in 3270 mode.</exception>
        public void SendRecord(ReadOnlySpan<byte> record)
        {
            if (!In3270Mode)
            {
                throw new InvalidOperationException("A 3270 record cannot be sent before the session is in 3270 mode.");
            }

            if (Tn3270E)
            {
                // RESPONSE-FLAG ERROR-RESPONSE for a non-SNA server, and the sequence counter that
                // "must be set regardless of the value of the RESPONSE-FLAG field" (section 10.4);
                // without RESPONSES the flag is NO-RESPONSE and the number 0 (section 8.1.4).
                Span<byte> header = stackalloc byte[Tn3270EHeader.Length];
                ushort sequence = 0;
                byte flag = Tn3270EResponseFlag.NoResponse;
                if (_responses)
                {
                    sequence = _sequence;
                    _sequence = _sequence == MaxSequence ? (ushort)0 : (ushort)(_sequence + 1);
                    flag = Tn3270EResponseFlag.ErrorResponse;
                }

                new Tn3270EHeader(Tn3270EDataType.Data3270, 0, flag, sequence).Write(header);

                // The header goes through the same doubling as the data: a sequence byte of 255
                // "should be doubled ... this is standard IAC escaping" (section 8.1.4).
                TelnetEncoder.WriteData(_out, header);
            }

            TelnetEncoder.WriteData(_out, record);
            TelnetEncoder.WriteCommand(_out, TelnetCommand.EndOfRecord);
            Flush();
        }

        /// <summary>Write what has been queued to the output.</summary>
        private void Flush()
        {
            if (_out.WrittenCount == 0)
            {
                return;
            }

            ReadOnlySpan<byte> written = _out.WrittenSpan;
            byte[]? already = _alreadySent;
            if (already != null && _alreadySentMatched < already.Length)
            {
                // Resume: the start of what the negotiation sends was sent by the other server.
                int n = Math.Min(written.Length, already.Length - _alreadySentMatched);
                if (!written.Slice(0, n).SequenceEqual(already.AsSpan(_alreadySentMatched, n)))
                {
                    _out.ResetWrittenCount();
                    _alreadySent = null;
                    Fail("The shared server's terminal-type question differs from this display station's negotiation; the two no longer agree where the negotiation is.");
                    return;
                }

                _alreadySentMatched += n;
                written = written.Slice(n);
            }

            if (written.Length > 0)
            {
                _output(written);
            }

            _out.ResetWrittenCount();
        }

        /// <summary>The negotiator's reply: IAC verb option.</summary>
        /// <param name="verb">WILL, WONT, DO or DONT.</param>
        /// <param name="option">The option.</param>
        private void SendNegotiation(byte verb, byte option) => TelnetEncoder.WriteNegotiation(_out, verb, option);

        /// <summary>An option became fully on or off.</summary>
        /// <param name="option">The option.</param>
        /// <param name="local">True for this side.</param>
        /// <param name="enabled">The new state.</param>
        private void OnOptionChanged(byte option, bool local, bool enabled)
        {
            if (option == TelnetOption.TerminalType && !local)
            {
                if (enabled)
                {
                    // RFC 1091: IAC SB TERMINAL-TYPE SEND IAC SE.
                    Span<byte> send = stackalloc byte[1];
                    send[0] = TelnetOption.TerminalTypeSend;
                    TelnetEncoder.WriteSubnegotiation(_out, TelnetOption.TerminalType, send);
                }
                else if (TerminalType == null)
                {
                    Fail("The client will not send its terminal type, so it cannot be a TN3270 client (RFC 1576 section 4).");
                }

                return;
            }

            if (option == TelnetOption.Tn3270E && !local)
            {
                if (enabled)
                {
                    // RFC 2355 section 7: the first subnegotiation is the device type, and only the
                    // server sends SEND DEVICE-TYPE.
                    _eStage = EStage.DeviceType;
                    Span<byte> send = stackalloc byte[2];
                    send[0] = ESend;
                    send[1] = EDeviceType;
                    TelnetEncoder.WriteSubnegotiation(_out, TelnetOption.Tn3270E, send);
                }
                else
                {
                    LeaveTn3270E("The client turned TN3270E off");
                }

                return;
            }

            if (option == TelnetOption.Binary || option == TelnetOption.EndOfRecord)
            {
                if (!enabled && In3270Mode && !Tn3270E)
                {
                    // RFC 1576 section 4: without BINARY or EOR the connection "does not satisfy
                    // the requirements for a valid TN3270 session" - NVT mode. A display station has
                    // no NVT function, so the session asks for the option once more; when it is on
                    // again, CheckReady raises Ready and the device sends the whole screen.
                    In3270Mode = false;
                    Notice?.Invoke("The client turned off " + (option == TelnetOption.Binary ? "BINARY" : "EOR") + " and left 3270 mode (RFC 1576 section 4); a 3274 display station has no NVT function, so the server asks for it again.");
                    if (!_plainReasked)
                    {
                        _plainReasked = true;
                        _reaskOption = option;
                        _reaskLocal = local;
                    }

                    return;
                }

                if (enabled)
                {
                    CheckReady();
                }
            }
        }

        /// <summary>A subnegotiation from the client.</summary>
        /// <param name="option">The option.</param>
        /// <param name="parameters">Its bytes.</param>
        private void OnSubnegotiation(byte option, ReadOnlySpan<byte> parameters)
        {
            if (option == TelnetOption.Tn3270E)
            {
                OnTn3270ESubnegotiation(parameters);
                return;
            }

            if (option != TelnetOption.TerminalType || parameters.Length < 1 || parameters[0] != TelnetOption.TerminalTypeIs)
            {
                Notice?.Invoke("Subnegotiation for option " + option + " ignored.");
                return;
            }

            // RFC 1091: the type is ASCII; RFC 1576 section 4 names the 3270 forms.
            string type = Encoding.ASCII.GetString(parameters.Slice(1));
            TerminalType = type;

            // The shared serial server's own form IBM-3278-2@0C0: the part after @ chose the
            // station there and is not part of the 3270 type.
            string model3270 = type;
            int at = type.IndexOf('@');
            if (at >= 0 && _options.AllowSelector)
            {
                model3270 = type.Substring(0, at);
            }

            if (!TryParseModel(model3270, out int model))
            {
                Fail(_options.Printer
                    ? "Terminal type '" + type + "' is not the 3287 printer type IBM-3287-1 (RFC 2355 section 7.1)."
                    : "Terminal type '" + type + "' is not an IBM 3278 or 3279 (IBM-3278-n or IBM-3279-n, RFC 1576 section 4).");
                return;
            }

            if (_options.TakeClientModel && !_options.Printer)
            {
                // The display runs at the client's model (see Tn3270SessionOptions.TakeClientModel).
                _model = model;
            }
            else if (model != _model)
            {
                Fail("Terminal type '" + type + "' is model " + model + "; this display is configured as model " + _model + ".");
                return;
            }

            if (_options.OfferTn3270E && _eStage == EStage.None)
            {
                // TN3270E first; plain TN3270 only when the client refuses it (RFC 2355 section 2:
                // a server "capable of both types ... would attempt to negotiate TN3270E first").
                _eStage = EStage.Offered;
                _negotiator.RequestRemoteEnable(TelnetOption.Tn3270E);
                return;
            }

            AskForPlain();
        }

        /// <summary>Plain TN3270: ask for EOR and BINARY both ways (RFC 1576 section 4).</summary>
        private void AskForPlain()
        {
            if (_plainAsked)
            {
                CheckReady();
                return;
            }

            _plainAsked = true;
            _negotiator.RequestRemoteEnable(TelnetOption.EndOfRecord);
            _negotiator.RequestLocalEnable(TelnetOption.EndOfRecord);
            _negotiator.RequestRemoteEnable(TelnetOption.Binary);
            _negotiator.RequestLocalEnable(TelnetOption.Binary);
            CheckReady();
        }

        /// <summary>
        /// TN3270E is off (refused, or turned off by either side): "both sides are free to negotiate
        /// other Telnet options (including traditional tn3270)" (RFC 2355 section 7.1.5).
        /// </summary>
        /// <param name="why">What happened, for the notice.</param>
        private void LeaveTn3270E(string why)
        {
            if (_eStage == EStage.None || _eStage == EStage.Refused || _failed)
            {
                return;
            }

            bool was3270 = In3270Mode;
            _eStage = EStage.Refused;
            _responses = false;
            DeviceType = null;
            In3270Mode = false;
            Notice?.Invoke(why + "; the session goes on in plain TN3270 (RFC 1576).");
            if (TerminalType != null)
            {
                if (was3270)
                {
                    // EOR and BINARY were never negotiated under TN3270E (section 4: they are
                    // implied); ask for them now.
                    _plainAsked = false;
                }

                AskForPlain();
            }
        }

        /// <summary>One TN3270E subnegotiation from the client (RFC 2355 sections 4 and 7).</summary>
        /// <param name="p">Its bytes after the option code.</param>
        private void OnTn3270ESubnegotiation(ReadOnlySpan<byte> p)
        {
            if (_eStage == EStage.None || _eStage == EStage.Refused || p.Length < 2)
            {
                Notice?.Invoke("A TN3270E subnegotiation came outside a TN3270E negotiation; ignored.");
                return;
            }

            if (p[0] == EDeviceType && p[1] == ERequest)
            {
                if (_eStage != EStage.DeviceType)
                {
                    Notice?.Invoke("TN3270E DEVICE-TYPE REQUEST after the device type was agreed; ignored.");
                    return;
                }

                OnDeviceTypeRequest(p.Slice(2));
                return;
            }

            if (p[0] == EFunctions && (p[1] == ERequest || p[1] == EIs))
            {
                // Section 7: "Only after [DEVICE-TYPE] has been successfully negotiated can the
                // client and server exchange FUNCTIONS information." After that, "both sides are
                // free to transmit FUNCTIONS REQUEST and FUNCTIONS IS commands as needed".
                if (_eStage != EStage.Functions && _eStage != EStage.Done)
                {
                    Notice?.Invoke("TN3270E FUNCTIONS before the device type was agreed; ignored.");
                    return;
                }

                if (p[1] == ERequest)
                {
                    OnFunctionsRequest(p.Slice(2));
                }
                else
                {
                    OnFunctionsIs(p.Slice(2));
                }

                return;
            }

            Notice?.Invoke("TN3270E subnegotiation " + p[0] + " " + p[1] + " is not one a client sends (RFC 2355 section 4); ignored.");
        }

        /// <summary>DEVICE-TYPE REQUEST &lt;type&gt; [CONNECT name | ASSOCIATE name] (RFC 2355 section 7.1).</summary>
        /// <param name="p">The bytes after REQUEST.</param>
        private void OnDeviceTypeRequest(ReadOnlySpan<byte> p)
        {
            int end = 0;
            while (end < p.Length && p[end] != EConnect && p[end] != EAssociate)
            {
                end++;
            }

            // Section 7.1: "Device-type names are NVT ASCII strings, all upper case."
            string type = Encoding.ASCII.GetString(p.Slice(0, end));
            byte how = end < p.Length ? p[end] : (byte)0xFF;
            string name = end < p.Length ? Encoding.ASCII.GetString(p.Slice(end + 1)) : string.Empty;

            if (!DeviceTypeTaken(type))
            {
                RejectDeviceType(ReasonInvalidDeviceType, "device type '" + type + "' is not this station's");
                return;
            }

            if (how == EConnect)
            {
                // Section 7.1.2: a device name or a pool's resource name; upper and lower case are
                // equivalent (section 7.1.1).
                bool device = string.Equals(name, _options.DeviceName, StringComparison.OrdinalIgnoreCase);
                bool pool = _options.ResourceName.Length > 0 && string.Equals(name, _options.ResourceName, StringComparison.OrdinalIgnoreCase);
                if (!device && !pool)
                {
                    RejectDeviceType(ReasonInvalidName, "CONNECT " + name + " names neither this station (" + _options.DeviceName + ") nor its group");
                    return;
                }
            }
            else if (how == EAssociate)
            {
                // Section 7.1.3: only for a printer, and only with a partner defined.
                if (!_options.Printer)
                {
                    RejectDeviceType(ReasonInvalidAssociate, "ASSOCIATE asked for with a display device type");
                    return;
                }

                if (_options.PartnerDisplay.Length == 0)
                {
                    RejectDeviceType(ReasonUnsupportedRequest, "ASSOCIATE " + name + ", but this printer is no display station's partner");
                    return;
                }

                if (!string.Equals(name, _options.PartnerDisplay, StringComparison.OrdinalIgnoreCase))
                {
                    RejectDeviceType(ReasonInvalidName, "ASSOCIATE " + name + ", but this printer is the partner of " + _options.PartnerDisplay);
                    return;
                }
            }

            // Section 7.1.4: DEVICE-TYPE IS <device-type> CONNECT <device-name>.
            DeviceType = type;
            _eStage = EStage.Functions;
            byte[] name8 = Encoding.ASCII.GetBytes(_options.DeviceName.ToUpperInvariant());
            byte[] typeBytes = Encoding.ASCII.GetBytes(type);
            byte[] reply = new byte[2 + typeBytes.Length + 1 + name8.Length];
            reply[0] = EDeviceType;
            reply[1] = EIs;
            typeBytes.CopyTo(reply, 2);
            reply[2 + typeBytes.Length] = EConnect;
            name8.CopyTo(reply, 3 + typeBytes.Length);
            TelnetEncoder.WriteSubnegotiation(_out, TelnetOption.Tn3270E, reply);
        }

        /// <summary>
        /// Whether a TN3270E device type is this station's: for a display IBM-3278-n or IBM-3278-n-E
        /// with n the configured model (RFC 2355 section 7.1 lists no 3279 type and IBM-DYNAMIC has
        /// no fixed size, which this station has); for a printer IBM-3287-1.
        /// </summary>
        /// <param name="type">The device type.</param>
        /// <returns>True when taken.</returns>
        private bool DeviceTypeTaken(string type)
        {
            if (_options.Printer)
            {
                return type == "IBM-3287-1";
            }

            if (_options.TakeClientModel
                && type.Length >= 10 && type.StartsWith("IBM-3278-", StringComparison.Ordinal)
                && type[9] >= '2' && type[9] <= '5'
                && (type.Length == 10 || (type.Length == 12 && type[10] == '-' && type[11] == 'E' && _options.AcceptExtended)))
            {
                // The display runs at the model of the device type the client asks for.
                _model = type[9] - '0';
                return true;
            }

            string plain = "IBM-3278-" + (char)('0' + _model);
            return type == plain || (type == plain + "-E" && _options.AcceptExtended);
        }

        /// <summary>DEVICE-TYPE REJECT REASON &lt;code&gt; (RFC 2355 section 7.1.5); the client may ask again.</summary>
        /// <param name="reason">The reason code.</param>
        /// <param name="why">What was wrong, for the notice.</param>
        private void RejectDeviceType(byte reason, string why)
        {
            Notice?.Invoke("TN3270E device type refused: " + why + ".");
            Span<byte> reply = stackalloc byte[4];
            reply[0] = EDeviceType;
            reply[1] = EReject;
            reply[2] = EReason;
            reply[3] = reason;
            TelnetEncoder.WriteSubnegotiation(_out, TelnetOption.Tn3270E, reply);
        }

        /// <summary>
        /// FUNCTIONS REQUEST from the client (RFC 2355 section 7.2.1): accept it with FUNCTIONS IS
        /// when every function in it is one this session supports; otherwise answer with a REQUEST
        /// of the ones it does.
        /// </summary>
        /// <param name="list">The function list.</param>
        private void OnFunctionsRequest(ReadOnlySpan<byte> list)
        {
            // Keep the client's order, drop what this session does not support ("an unrecognized
            // function code ... the recipient should simply remove", section 7.2.2), drop repeats.
            Span<byte> ours = stackalloc byte[8];
            int count = 0;
            bool hasDataStream = false;
            for (int i = 0; i < list.Length; i++)
            {
                byte f = list[i];
                if (!Supported(f) || ours.Slice(0, count).IndexOf(f) >= 0)
                {
                    continue;
                }

                if (count < ours.Length)
                {
                    ours[count++] = f;
                }

                hasDataStream |= f == FunctionDataStreamCtl;
            }

            if (_options.Printer && !hasDataStream)
            {
                // Section 10.2: for a printer "either the SCS-CTL-CODES function or the
                // DATA-STREAM-CTL function, or both, must be negotiated"; SCS is not offered here,
                // so DATA-STREAM-CTL is added - once. Section 7.2.1: "both parties must not add to
                // the function-list it receives any function that it has previously added and that
                // the other side has removed"; then it is an impasse, and "the 'offended' party
                // should terminate the negotiation by sending an IAC DON'T ... TN3270E".
                if (_addedDataStreamCtl)
                {
                    Notice?.Invoke("The TN3270E printer client will not take DATA-STREAM-CTL, the only print data stream a 3287 on a local 3274 receives (GA23-0061-2 page 2-25: SCS only as LU type 1).");
                    _negotiator.RequestRemoteDisable(TelnetOption.Tn3270E);
                    LeaveTn3270E("TN3270E functions could not be agreed");
                    return;
                }

                _addedDataStreamCtl = true;
                if (count < ours.Length)
                {
                    ours[count++] = FunctionDataStreamCtl;
                }
            }

            if (SameSet(ours.Slice(0, count), list))
            {
                // "it sends the FUNCTIONS IS command with the function-list exactly as it was
                // received" (section 7.2.1).
                SendFunctions(EIs, list);
                Agree(list);
                return;
            }

            _lastFunctionsRequested = ours.Slice(0, count).ToArray();
            SendFunctions(ERequest, ours.Slice(0, count));
        }

        /// <summary>FUNCTIONS IS from the client: it accepted the list this session asked for.</summary>
        /// <param name="list">The function list.</param>
        private void OnFunctionsIs(ReadOnlySpan<byte> list)
        {
            // "the list of functions in the FUNCTIONS IS command must match the list that was
            // received in the previous FUNCTIONS REQUEST command" (section 4).
            if (!SameSet(list, _lastFunctionsRequested))
            {
                Notice?.Invoke("TN3270E FUNCTIONS IS does not match the list the server asked for; ignored.");
                return;
            }

            Agree(list);
        }

        /// <summary>The functions are agreed: TN3270E 3270 mode begins (RFC 2355 section 7.2.1).</summary>
        /// <param name="list">The agreed functions.</param>
        private void Agree(ReadOnlySpan<byte> list)
        {
            bool first = _eStage != EStage.Done;
            _responses = list.IndexOf(FunctionResponses) >= 0;
            _eStage = EStage.Done;
            if (first)
            {
                // "The connection is initially in 3270 mode when TN3270E operation is successfully
                // negotiated" (section 9.1).
                In3270Mode = true;
                _recordLength = 0;
                _sequence = 0;
                Ready?.Invoke(TerminalType ?? string.Empty);
            }
        }

        /// <summary>Whether this session takes a TN3270E function (see the class remarks).</summary>
        /// <param name="function">The function code.</param>
        /// <returns>True for RESPONSES, and DATA-STREAM-CTL on a printer.</returns>
        private bool Supported(byte function)
        {
            switch (function)
            {
                case FunctionResponses:
                    // Section 10.4: "for both terminal and printer sessions connected to both SNA
                    // and non-SNA servers".
                    return true;
                case FunctionDataStreamCtl:
                    return _options.Printer;
                case FunctionScsCtlCodes:
                case FunctionBindImage:
                case FunctionSysReq:
                default:
                    return false;
            }
        }

        /// <summary>IAC SB TN3270E FUNCTIONS verb list IAC SE.</summary>
        /// <param name="verb">REQUEST or IS.</param>
        /// <param name="list">The functions.</param>
        private void SendFunctions(byte verb, ReadOnlySpan<byte> list)
        {
            byte[] reply = new byte[2 + list.Length];
            reply[0] = EFunctions;
            reply[1] = verb;
            list.CopyTo(reply.AsSpan(2));
            TelnetEncoder.WriteSubnegotiation(_out, TelnetOption.Tn3270E, reply);
        }

        /// <summary>True when two function lists hold the same functions, order and repeats aside.</summary>
        /// <param name="a">One list.</param>
        /// <param name="b">The other.</param>
        /// <returns>True when the same set.</returns>
        private static bool SameSet(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                if (b.IndexOf(a[i]) < 0) return false;
            }

            for (int i = 0; i < b.Length; i++)
            {
                if (a.IndexOf(b[i]) < 0) return false;
            }

            return true;
        }

        /// <summary>
        /// Read the model number out of IBM-3278-n, IBM-3279-n, with an optional -E after it.
        /// </summary>
        /// <param name="type">The terminal type.</param>
        /// <param name="model">The model number.</param>
        /// <returns>True when the type has that form.</returns>
        private bool TryParseModel(string type, out int model)
        {
            model = 0;
            string upper = type.ToUpperInvariant();

            // A printer session takes the printer type alone: IBM-3287-1, the printer device type of
            // RFC 2355 section 7.1, sent here as the plain telnet terminal type.
            if (_options.Printer)
            {
                if (upper != "IBM-3287-1")
                {
                    return false;
                }

                model = 1;
                return true;
            }

            // IBM-3278 / IBM-3279 with no model number: taken only when the options name the model
            // it stands for (the shared server's console.mux.3270.model).
            if (_options.UnnamedModel != 0 && (upper == "IBM-3278" || upper == "IBM-3279"))
            {
                model = _options.UnnamedModel;
                return true;
            }

            if (upper.Length < 10 || !(upper.StartsWith("IBM-3278-", StringComparison.Ordinal) || upper.StartsWith("IBM-3279-", StringComparison.Ordinal)))
            {
                return false;
            }

            char digit = upper[9];
            if (digit < '2' || digit > '5')
            {
                return false;
            }

            string rest = upper.Substring(10);
            if (rest.Length != 0 && rest != "-E")
            {
                return false;
            }

            if (rest.Length != 0 && !_options.AcceptExtended)
            {
                return false;
            }

            model = digit - '0';
            return true;
        }

        /// <summary>Plain TN3270: into 3270 mode once the type is taken and EOR and BINARY are on both ways.</summary>
        private void CheckReady()
        {
            if (In3270Mode || _failed || TerminalType == null || !_plainAsked)
            {
                return;
            }

            if (_negotiator.IsLocalEnabled(TelnetOption.EndOfRecord) && _negotiator.IsRemoteEnabled(TelnetOption.EndOfRecord)
                && _negotiator.IsLocalEnabled(TelnetOption.Binary) && _negotiator.IsRemoteEnabled(TelnetOption.Binary))
            {
                In3270Mode = true;
                _plainReasked = false;
                _recordLength = 0;
                Ready?.Invoke(TerminalType);
            }
        }

        /// <summary>Data from the client.</summary>
        /// <param name="data">The bytes.</param>
        private void OnData(ReadOnlySpan<byte> data)
        {
            if (!In3270Mode)
            {
                Notice?.Invoke(data.Length + " data bytes outside 3270 mode ignored: a 3274 display station takes input only as the 3270 data stream, and this server holds no NVT dialog (RFC 1576 section 4).");
                return;
            }

            if (_recordLength + data.Length > _record.Length)
            {
                Array.Resize(ref _record, Math.Max(_record.Length * 2, _recordLength + data.Length));
            }

            data.CopyTo(_record.AsSpan(_recordLength));
            _recordLength += data.Length;
        }

        /// <summary>IAC EOR: one record is complete.</summary>
        private void OnEndOfRecord()
        {
            if (!In3270Mode)
            {
                return;
            }

            int length = _recordLength;
            _recordLength = 0;
            if (!Tn3270E)
            {
                RecordReceived?.Invoke(_record.AsSpan(0, length));
                return;
            }

            OnTn3270EMessage(_record.AsSpan(0, length));
        }

        /// <summary>One TN3270E data message from the client: header, then data (RFC 2355 section 8).</summary>
        /// <param name="message">The message, IAC doubling already removed.</param>
        private void OnTn3270EMessage(ReadOnlySpan<byte> message)
        {
            if (!Tn3270EHeader.TryRead(message, out Tn3270EHeader header))
            {
                Notice?.Invoke("A TN3270E message shorter than its 5-byte header was ignored (RFC 2355 section 8.1).");
                return;
            }

            ReadOnlySpan<byte> data = message.Slice(Tn3270EHeader.Length);
            switch (header.DataType)
            {
                case Tn3270EDataType.Data3270:
                    RecordReceived?.Invoke(data);
                    if (_responses && header.ResponseFlag == Tn3270EResponseFlag.AlwaysResponse)
                    {
                        // Section 10.4.1: ALWAYS-RESPONSE asks for a response either way. The record
                        // is now with the device; nothing in it can fail before the device reads it,
                        // so the answer is positive.
                        SendResponse(header.SequenceNumber);
                    }

                    return;

                case Tn3270EDataType.NvtData:
                    // Section 9.1: a request to switch to NVT mode, after which the client has
                    // erased its screen. The station has no NVT function: the data is dropped and
                    // the session switches straight back, which the device's whole screen as
                    // 3270-DATA does (Ready).
                    Notice?.Invoke(data.Length + " bytes of TN3270E NVT-DATA ignored: a 3274 display station takes input only as the 3270 data stream; back to 3270 mode with the whole screen (RFC 2355 section 9.1).");
                    _recordLength = 0;
                    Ready?.Invoke(TerminalType ?? string.Empty);
                    return;

                case Tn3270EDataType.Response:
                    if (!_responses)
                    {
                        break;
                    }

                    // Section 10.4.1: one byte of status in the data portion.
                    ResponseReceived?.Invoke(header.ResponseFlag == Tn3270EResponseFlag.Positive, data.Length > 0 ? data[0] : (byte)0, header.SequenceNumber);
                    return;

                case Tn3270EDataType.Request:
                    if (!_responses || header.RequestFlag != RequestErrorConditionCleared)
                    {
                        break;
                    }

                    ErrorConditionCleared?.Invoke();
                    return;
            }

            // SCS-DATA, BIND-IMAGE, UNBIND, SSCP-LU-DATA and PRINT-EOJ belong to functions not agreed
            // or to the server alone; a party using them "will be considered non-conforming and in
            // violation of the protocol" (section 10).
            Notice?.Invoke("TN3270E data type " + header.DataType + " from the client belongs to no agreed function (RFC 2355 section 10); ignored.");
        }

        /// <summary>A POSITIVE-RESPONSE with status 0 for a client message (RFC 2355 section 10.4.1).</summary>
        /// <param name="sequence">The SEQ-NUMBER of the message answered.</param>
        private void SendResponse(ushort sequence)
        {
            Span<byte> message = stackalloc byte[Tn3270EHeader.Length + 1];
            int n = Tn3270EHeader.WriteResponse(sequence, true, Tn3270EResponseStatus.Successful, message);
            TelnetEncoder.WriteData(_out, message.Slice(0, n));
            TelnetEncoder.WriteCommand(_out, TelnetCommand.EndOfRecord);
        }

        /// <summary>A telnet command from the client (see the class remarks for ATTN and SYS REQ).</summary>
        /// <param name="command">The command byte.</param>
        private void OnCommand(byte command)
        {
            switch (command)
            {
                case TelnetCommand.NoOperation:
                    // RFC 1576 section 5: carries nothing.
                    return;
                case TelnetCommand.Break:
                    Notice?.Invoke("Telnet BREAK (ATTN, RFC 1576 section 8) ignored: a non-SNA server ignores it, and on a local 3274 ATTN outside an SNA LU-LU session gives only Input Inhibit Minus Function (GA23-0061-2 page C-10).");
                    return;
                case TelnetCommand.InterruptProcess:
                    Notice?.Invoke(Tn3270E
                        ? "Telnet IP (ATTN, RFC 2355 section 11) ignored: a server for non-SNA 3270 devices ignores it, and on a local 3274 ATTN outside an SNA LU-LU session gives only Input Inhibit Minus Function (GA23-0061-2 page C-10)."
                        : "Telnet IP ignored: RFC 1576 section 9 lets a server for non-SNA terminals ignore it; on a local 3274 SYS REQ is the test request read, which the client sends as a 3270 record (GA23-0061-2 page C-8).");
                    return;
                case TelnetCommand.AbortOutput:
                    Notice?.Invoke("Telnet AO (SYS REQ) ignored: the TN3270E SYSREQ function is not agreed - it needs an SNA server (RFC 2355 section 10.5.2).");
                    return;
                default:
                    Notice?.Invoke("Telnet command " + command + " ignored.");
                    return;
            }
        }

        /// <summary>Fail once.</summary>
        /// <param name="reason">Why.</param>
        private void Fail(string reason)
        {
            if (_failed)
            {
                return;
            }

            _failed = true;
            In3270Mode = false;
            Failed?.Invoke(reason);
        }

        /// <summary>Where the TN3270E negotiation is.</summary>
        private enum EStage
        {
            /// <summary>Not offered (yet).</summary>
            None,

            /// <summary>DO TN3270E sent, no answer yet.</summary>
            Offered,

            /// <summary>SEND DEVICE-TYPE sent, waiting for an acceptable REQUEST.</summary>
            DeviceType,

            /// <summary>DEVICE-TYPE IS sent, waiting for the functions to be agreed.</summary>
            Functions,

            /// <summary>Agreed: TN3270E is in effect.</summary>
            Done,

            /// <summary>Refused or turned off: plain TN3270.</summary>
            Refused,
        }

        /// <summary>What the server accepts (RFC 1576 section 3; RFC 2355 section 4).</summary>
        private sealed class Policy : ITelnetOptionPolicy
        {
            private readonly bool _tn3270E;

            /// <summary>Create the policy.</summary>
            /// <param name="tn3270E">True when TN3270E is offered.</param>
            public Policy(bool tn3270E) => _tn3270E = tn3270E;

            /// <inheritdoc/>
            public bool AcceptLocal(byte option) =>
                option == TelnetOption.Binary || option == TelnetOption.EndOfRecord || (_tn3270E && option == TelnetOption.Tn3270E);

            /// <inheritdoc/>
            public bool AcceptRemote(byte option) =>
                option == TelnetOption.Binary || option == TelnetOption.EndOfRecord || option == TelnetOption.TerminalType
                || (_tn3270E && option == TelnetOption.Tn3270E);
        }

        /// <summary>Passes what the telnet reader finds to the session.</summary>
        private sealed class ReaderHandler : ITelnetReaderHandler
        {
            private readonly Tn3270ServerSession _session;

            /// <summary>Create the handler.</summary>
            /// <param name="session">The session.</param>
            public ReaderHandler(Tn3270ServerSession session) => _session = session;

            /// <inheritdoc/>
            public void OnData(ReadOnlySpan<byte> data) => _session.OnData(data);

            /// <inheritdoc/>
            public void OnEndOfRecord() => _session.OnEndOfRecord();

            /// <inheritdoc/>
            public void OnNegotiation(byte verb, byte option)
            {
                _session._negotiator.Receive(verb, option);

                // A WONT to our DO TERMINAL-TYPE: the client will never say what it is.
                if (verb == TelnetCommand.Wont && option == TelnetOption.TerminalType && _session.TerminalType == null)
                {
                    _session.Fail("The client will not send its terminal type, so it cannot be a TN3270 client (RFC 1576 section 4).");
                }

                // A WONT to our DO TN3270E before it was ever on: the negotiator reports no change
                // (it was never enabled), so the fallback to plain TN3270 is started here.
                if (verb == TelnetCommand.Wont && option == TelnetOption.Tn3270E && _session._eStage == EStage.Offered)
                {
                    _session.LeaveTn3270E("The client refused TN3270E");
                }
            }

            /// <inheritdoc/>
            public void OnSubnegotiation(byte option, ReadOnlySpan<byte> parameters) => _session.OnSubnegotiation(option, parameters);

            /// <inheritdoc/>
            public void OnCommand(byte command) => _session.OnCommand(command);
        }
    }
}
