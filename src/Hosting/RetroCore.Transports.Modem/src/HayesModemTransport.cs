//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Transports.Tcp;

namespace RetroCore.Transports.Modem
{
    /// <summary>
    /// Hayes Smartmodem-compatible AT-command transport. Sits between an
    /// emulated machine's serial port and a network carrier; while the
    /// guest is in command mode AT commands are parsed locally and
    /// responses (<c>OK</c>, <c>CONNECT</c>, <c>NO CARRIER</c>) are
    /// synthesised. While the guest is in data mode bytes flow
    /// transparently between the machine port and the inner transport.
    /// </summary>
    /// <remarks>
    /// <para>Ported from <c>modem_process_cmd()</c> in
    /// <c>~/repos/tiki100/src/devices/serial/serial_net.c</c>. Supports
    /// the same command set: <c>Z</c>, <c>E0/E1</c>, <c>H/H0</c>,
    /// <c>O</c>, <c>DT/DP</c>, <c>I0..I4</c>, <c>+IP?</c>,
    /// <c>+STATUS?</c>, <c>+PORT=</c>, <c>+TELNET=0/1</c>. The
    /// server-mode commands (<c>+SERVER=1,PORT</c>, <c>ATA</c>)
    /// are accepted by the parser but currently return <c>ERROR</c> —
    /// implementing the accept-one-at-a-time RING flow needs an
    /// extension to <see cref="TcpListenTransport"/> and is deferred.
    /// </para>
    /// <para>The <c>+++</c> escape sequence transitions DataMode →
    /// CommandMode. Pre-guard time is honoured (at least 1s of
    /// inactivity before the first <c>+</c>); the C reference's
    /// post-guard time is best-effort here — we transition on the third
    /// <c>+</c> immediately. Most retro guests work fine with the
    /// simpler shape.</para>
    /// </remarks>
    public sealed class HayesModemTransport : IConsoleTransport
    {
        private const int RxDrainIntervalMs = 20;
        private const int RxDrainBytesPerTick = 16;
        private const int EscapeGuardTimeMs = 1000;

        private readonly HayesAtParser _parser = new HayesAtParser();
        private readonly object _lock = new object();
        private readonly Queue<byte> _rxQueue = new Queue<byte>();
        private readonly StringBuilder _cmdBuffer = new StringBuilder(128);

        private IConsoleTransport _inner;
        private IMachineConsole? _machinePort;
        private ConsoleTransportState _state;
        private ModemState _modemState;
        private bool _echoEnabled;
        private bool _telnetFilter;
        private int _defaultPort;
        private readonly ModemPhoneBook? _phoneBook;
        private CarrierBridge? _carrier;
        private Timer? _rxDrainTimer;

        // +++ escape state
        private int _plusCount;
        private long _lastNonPlusTicks;

        /// <summary>
        /// Wraps an inner transport with Hayes-style command processing.
        /// </summary>
        /// <param name="inner">Initial carrier — typically a <c>NullTransport</c> when the modem will dial out on <c>ATD</c>, or a pre-built <c>TcpConnectTransport</c> for a hard-wired link.</param>
        public HayesModemTransport(IConsoleTransport inner)
            : this(inner, null)
        {
        }

        /// <summary>
        /// Wraps an inner transport with Hayes-style command processing and a phone book.
        /// </summary>
        /// <param name="inner">Initial carrier — typically a <c>NullTransport</c> when the modem will dial out on <c>ATD</c>, or a pre-built <c>TcpConnectTransport</c> for a hard-wired link.</param>
        /// <param name="phoneBook">The phone book looked up first on every <c>ATD</c>: a listed number is called at its host and port. Null for none.</param>
        public HayesModemTransport(IConsoleTransport inner, ModemPhoneBook? phoneBook)
        {
            _phoneBook = phoneBook;
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _state = ConsoleTransportState.Idle;
            _modemState = ModemState.CommandMode;
            _echoEnabled = true;
            _telnetFilter = false;
            _defaultPort = 23;
        }

        /// <summary>The phone book looked up first on every <c>ATD</c>, or null for none.</summary>
        public ModemPhoneBook? PhoneBook => _phoneBook;

        /// <summary>Current modem-protocol state.</summary>
        public ModemState ModemState => _modemState;

        /// <summary>The currently-wired inner transport. Swapped out by <c>ATD</c> / <c>ATH</c>.</summary>
        public IConsoleTransport Inner => _inner;

        /// <inheritdoc />
        public string Name => "hayes-modem";

        /// <inheritdoc />
        public ConsoleTransportState State => _state;

        /// <inheritdoc />
        public event ConsoleTransportStateChanged? OnStateChanged;

        /// <inheritdoc />
        public void Attach(IMachineConsole console)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (ReferenceEquals(console, _machinePort)) return;
            if (_machinePort != null) Detach();

            _machinePort = console;
            _machinePort.OnByteOutput += OnMachineByteOutput;
            _carrier = new CarrierBridge(this);
            _lastNonPlusTicks = Environment.TickCount64;

            // Drain RX queue back into the machine port at a steady rate
            // so the chip's small RX FIFO doesn't drop modem responses.
            _rxDrainTimer = new Timer(RxDrainTick, null, RxDrainIntervalMs, RxDrainIntervalMs);

            TransitionTo(ConsoleTransportState.Opening, string.Empty);
            TransitionTo(ConsoleTransportState.Open, string.Empty);
        }

        /// <inheritdoc />
        public void Detach()
        {
            if (_machinePort == null) return;

            try { _inner.Detach(); } catch { }
            _machinePort.OnByteOutput -= OnMachineByteOutput;
            _machinePort = null;

            Timer? t = _rxDrainTimer;
            _rxDrainTimer = null;
            t?.Dispose();

            lock (_lock)
            {
                _rxQueue.Clear();
                _cmdBuffer.Clear();
            }

            _modemState = ModemState.CommandMode;
            _plusCount = 0;
            _carrier = null;
            TransitionTo(ConsoleTransportState.Closed, string.Empty);
        }

        // ---- Machine → modem ---------------------------------------------------

        private void OnMachineByteOutput(byte b)
        {
            if (_modemState == ModemState.CommandMode)
            {
                if (_echoEnabled) EnqueueRx(b);

                if (b == 0x0D)
                {
                    string line;
                    lock (_lock)
                    {
                        line = _cmdBuffer.ToString();
                        _cmdBuffer.Clear();
                    }
                    if (line.Length > 0)
                    {
                        ProcessCommandLine(line);
                    }
                }
                else if (b == 0x0A)
                {
                    // LF ignored in command mode.
                }
                else if (b == 8 || b == 127)
                {
                    lock (_lock)
                    {
                        if (_cmdBuffer.Length > 0) _cmdBuffer.Length -= 1;
                    }
                }
                else
                {
                    lock (_lock)
                    {
                        if (_cmdBuffer.Length < 127) _cmdBuffer.Append((char)b);
                    }
                }
                return;
            }

            // DataMode — handle +++ escape, then forward to carrier.
            HandleEscapeByte(b);
            CarrierBridge? carrier = _carrier;
            if (carrier != null && _modemState == ModemState.DataMode)
            {
                carrier.RaiseByteOutput(b);
            }
        }

        private void HandleEscapeByte(byte b)
        {
            long now = Environment.TickCount64;
            if (b == (byte)'+')
            {
                if (_plusCount == 0)
                {
                    // First + needs ≥ 1s of inactivity before it.
                    if (now - _lastNonPlusTicks < EscapeGuardTimeMs) return;
                    _plusCount = 1;
                }
                else
                {
                    _plusCount++;
                }
                if (_plusCount >= 3)
                {
                    _plusCount = 0;
                    _modemState = ModemState.CommandMode;
                    EmitResponseLine("OK");
                }
            }
            else
            {
                _plusCount = 0;
                _lastNonPlusTicks = now;
            }
        }

        // ---- Modem → machine ---------------------------------------------------

        private void EnqueueRx(byte b)
        {
            lock (_lock)
            {
                _rxQueue.Enqueue(b);
            }
        }

        private void EnqueueRx(ReadOnlySpan<byte> data)
        {
            lock (_lock)
            {
                for (int i = 0; i < data.Length; i++) _rxQueue.Enqueue(data[i]);
            }
        }

        private void EmitResponseLine(string response)
        {
            // Hayes responses are surrounded by CR/LF on both sides.
            byte[] crlf = new byte[] { 0x0D, 0x0A };
            EnqueueRx(crlf);
            byte[] body = Encoding.ASCII.GetBytes(response);
            EnqueueRx(body);
            EnqueueRx(crlf);
        }

        private void EmitRaw(string text)
        {
            EnqueueRx(Encoding.ASCII.GetBytes(text));
        }

        private void RxDrainTick(object? state)
        {
            IMachineConsole? port = _machinePort;
            if (port == null) return;

            int drained = 0;
            while (drained < RxDrainBytesPerTick)
            {
                byte b;
                lock (_lock)
                {
                    if (_rxQueue.Count == 0) return;
                    b = _rxQueue.Peek();
                }
                if (!port.TryWriteByte(b)) return; // FIFO full — wait next tick
                lock (_lock)
                {
                    if (_rxQueue.Count > 0) _rxQueue.Dequeue();
                }
                drained++;
            }
        }

        // ---- Command dispatch --------------------------------------------------

        private void ProcessCommandLine(string line)
        {
            AtCommand cmd;
            try
            {
                cmd = _parser.ParseLine(Encoding.ASCII.GetBytes(line));
            }
            catch
            {
                EmitResponseLine("ERROR");
                return;
            }

            switch (cmd.Command)
            {
                case '\0':
                    EmitResponseLine("OK");
                    break;

                case 'Z':
                    Reset();
                    EmitResponseLine("OK");
                    break;

                case 'E':
                    if (cmd.Parameter == "0") { _echoEnabled = false; EmitResponseLine("OK"); }
                    else if (cmd.Parameter == "1") { _echoEnabled = true; EmitResponseLine("OK"); }
                    else EmitResponseLine("ERROR");
                    break;

                case 'H':
                    if (cmd.Parameter == "" || cmd.Parameter == "0")
                    {
                        HangUp();
                        EmitResponseLine("OK");
                    }
                    else EmitResponseLine("ERROR");
                    break;

                case 'O':
                    if (IsCarrierUp())
                    {
                        _modemState = ModemState.DataMode;
                        EmitResponseLine("CONNECT");
                    }
                    else EmitResponseLine("NO CARRIER");
                    break;

                case 'A':
                    // Server / RING mode is deferred — see class XML docs.
                    EmitResponseLine("NO CARRIER");
                    break;

                case 'D':
                    Dial(cmd.Parameter);
                    break;

                case 'I':
                    DispatchInformation(cmd.Parameter);
                    break;

                case '+':
                    DispatchExtension(cmd.Extension, cmd.Parameter);
                    break;

                default:
                    EmitResponseLine("ERROR");
                    break;
            }
        }

        private void DispatchInformation(string param)
        {
            switch (param)
            {
                case "":
                case "0":
                    EmitRaw("\r\nRetroCoreLabs Virtual Modem\r\n");
                    EmitResponseLine("OK");
                    break;
                case "1":
                    EmitRaw("\r\nv1.0\r\n");
                    EmitResponseLine("OK");
                    break;
                case "2":
                    EmitRaw("\r\n000\r\n");
                    EmitResponseLine("OK");
                    break;
                case "3":
                    EmitRaw("\r\nRetroCore Hayes AT Compatible Modem\r\n");
                    EmitResponseLine("OK");
                    break;
                case "4":
                    EmitRaw("\r\nHayes AT command set — dial: ATDT host:port\r\n");
                    EmitResponseLine("OK");
                    break;
                default:
                    EmitResponseLine("ERROR");
                    break;
            }
        }

        private void DispatchExtension(string extension, string parameter)
        {
            switch (extension)
            {
                case "IP?":
                    EmitRaw("\r\n127.0.0.1\r\n");
                    EmitResponseLine("OK");
                    break;
                case "STATUS?":
                    EmitRaw(IsCarrierUp() ? "\r\nCONNECTED\r\n" : "\r\nDISCONNECTED\r\n");
                    EmitResponseLine("OK");
                    break;
                case "PORT":
                    if (int.TryParse(parameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)
                        && p > 0 && p <= 65535)
                    {
                        _defaultPort = p;
                        EmitResponseLine("OK");
                    }
                    else EmitResponseLine("ERROR");
                    break;
                case "TELNET":
                    if (parameter == "0") { _telnetFilter = false; EmitResponseLine("OK"); }
                    else if (parameter == "1") { _telnetFilter = true; EmitResponseLine("OK"); }
                    else EmitResponseLine("ERROR");
                    break;
                case "SERVER":
                    // Server mode deferred — see class XML docs.
                    EmitResponseLine("ERROR");
                    break;
                default:
                    EmitResponseLine("ERROR");
                    break;
            }
        }

        // ---- Carrier management ------------------------------------------------

        private void Reset()
        {
            HangUp();
            _echoEnabled = true;
            _telnetFilter = false;
            _defaultPort = 23;
            _modemState = ModemState.CommandMode;
        }

        private void HangUp()
        {
            try { _inner.Detach(); } catch { }
            if (_modemState == ModemState.DataMode) EmitResponseLine("NO CARRIER");
            _modemState = ModemState.CommandMode;
        }

        private bool IsCarrierUp() => _inner.State == ConsoleTransportState.Open;

        private void Dial(string destination)
        {
            // Strip optional T / P (tone / pulse selector).
            int idx = 0;
            if (idx < destination.Length && (destination[idx] == 'T' || destination[idx] == 'P' || destination[idx] == 't' || destination[idx] == 'p'))
            {
                idx++;
            }
            while (idx < destination.Length && destination[idx] == ' ') idx++;

            string target = destination.Substring(idx);
            string host;
            int port = _defaultPort;
            int colon = target.LastIndexOf(':');
            if (_phoneBook != null && _phoneBook.TryLookup(target, out string listedHost, out int listedPort))
            {
                // A number in the phone book is called at its host and port.
                host = listedHost;
                port = listedPort;
            }
            else if (colon > 0)
            {
                host = target.Substring(0, colon);
                if (!int.TryParse(target.AsSpan(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out port)
                    || port <= 0 || port > 65535)
                {
                    EmitResponseLine("NO CARRIER");
                    return;
                }
            }
            else
            {
                host = target;
            }

            if (string.IsNullOrWhiteSpace(host))
            {
                EmitResponseLine("NO CARRIER");
                return;
            }

            // Tear down any prior inner; build a fresh TCP connect.
            try { _inner.Detach(); } catch { }
            TcpConnectTransport newInner = new TcpConnectTransport(host, port, _telnetFilter);
            _inner = newInner;
            _modemState = ModemState.ConnectingMode;
            EmitRaw("\r\n");

            newInner.OnStateChanged += OnInnerStateChanged;
            newInner.Attach(_carrier!);
        }

        private void OnInnerStateChanged(ConsoleTransportState state, string reason)
        {
            if (_modemState == ModemState.ConnectingMode)
            {
                if (state == ConsoleTransportState.Open)
                {
                    _modemState = ModemState.DataMode;
                    _plusCount = 0;
                    _lastNonPlusTicks = Environment.TickCount64;
                    EmitResponseLine("CONNECT");
                }
                else if (state == ConsoleTransportState.Failed)
                {
                    _modemState = ModemState.CommandMode;
                    EmitResponseLine("NO CARRIER");
                }
            }
            else if (_modemState == ModemState.DataMode)
            {
                if (state == ConsoleTransportState.Closed || state == ConsoleTransportState.Failed)
                {
                    _modemState = ModemState.CommandMode;
                    EmitResponseLine("NO CARRIER");
                }
            }
        }

        private void OnCarrierByteFromInner(byte b)
        {
            // Bytes from the remote endpoint. Pass through in DataMode;
            // discard in any other mode (we're not the right addressee).
            if (_modemState != ModemState.DataMode) return;
            EnqueueRx(b);
        }

        private void TransitionTo(ConsoleTransportState next, string reason)
        {
            if (_state == next) return;
            _state = next;
            OnStateChanged?.Invoke(next, reason);
        }

        // ---- Carrier bridge ----------------------------------------------------

        /// <summary>
        /// Synthesised <see cref="IMachineConsole"/> the inner transport
        /// attaches to. Bytes the inner writes (network → machine) arrive
        /// at <see cref="TryWriteByte"/> and are routed through the
        /// modem's mode-aware byte handler. The modem invokes
        /// <see cref="RaiseByteOutput"/> on this bridge to send bytes
        /// outbound through the inner transport.
        /// </summary>
        private sealed class CarrierBridge : IMachineConsole
        {
            private readonly HayesModemTransport _owner;

            public CarrierBridge(HayesModemTransport owner) { _owner = owner; }

            public string Name => "hayes-carrier";
            public ConsoleKind Kind => ConsoleKind.Serial;
            public int? BaudRate => null;
            public Encoding Encoding => Encoding.ASCII;
            public bool CanAcceptInput => true;
            public int PendingInputCount => 0;
            public int PendingOutputCount => 0;

            public event ConsoleByteOutput? OnByteOutput;
            public event ConsoleBytesOutput? OnBytesOutput;

            public bool TryWriteByte(byte b)
            {
                _owner.OnCarrierByteFromInner(b);
                return true;
            }

            public bool TryWriteBytes(ReadOnlySpan<byte> data)
            {
                for (int i = 0; i < data.Length; i++) _owner.OnCarrierByteFromInner(data[i]);
                return true;
            }

            internal void RaiseByteOutput(byte b)
            {
                OnByteOutput?.Invoke(b);
            }

            internal void RaiseBytesOutput(ReadOnlySpan<byte> data)
            {
                OnBytesOutput?.Invoke(data);
            }
        }
    }
}
