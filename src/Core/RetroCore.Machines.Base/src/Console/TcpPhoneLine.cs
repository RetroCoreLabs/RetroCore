//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Machines.Base.Console
{
    /// <summary>
    /// A telephone line for an emulated modem, carried over TCP: a call out is a TCP connection,
    /// and a TCP connection to the listening port is a call in that rings the modem.
    /// </summary>
    /// <remarks>
    /// <para>The exchange's numbering, chosen for RetroCore (no telephone network is involved):</para>
    ///  - a number listed in the machine's phone book (<see cref="ModemPhoneBook"/>) is called at
    ///    the host and port the book gives, for example 5551234 to a dial-up server's port;
    ///  - a number holding a dot or a colon is a network address, host or host:port (port 23 when
    ///    none is given), for example <c>bbs.example.org:23</c>;
    ///  - a number of digits only is a TCP port on this computer, so two emulated machines on one
    ///    computer can call each other: a modem listening on port 2323 is reached by dialling 2323;
    ///  - anything else, or a port outside 1 to 65535, is a number that does not exist, and the call
    ///    ends at once (the modem reports NO CARRIER after its own wait).
    /// <para>While the modem is off the hook, or a call already rings, a new caller is refused: the
    /// connection is closed at once, as a busy line.</para>
    /// <para>Threads: the sockets are served by background threads; the modem reads every state
    /// from the machine thread. Each call's two directions are byte rings guarded by one lock.</para>
    /// </remarks>
    public sealed class TcpPhoneLine : IModemPhoneLine, IDisposable
    {
        private readonly object _gate = new object();
        private readonly int _listenPort;
        private readonly ModemPhoneBook? _phoneBook;
        private TcpListener? _listener;
        private Thread? _acceptThread;
        private volatile bool _disposed;
        private volatile bool _offHook;
        private TcpCall? _ringing;

        // Every call this line placed or rang, so Dispose can end those still going.
        private readonly System.Collections.Generic.List<TcpCall> _calls = new System.Collections.Generic.List<TcpCall>();

        /// <summary>
        /// Builds the line, listening for incoming calls on <paramref name="listenPort"/>.
        /// </summary>
        /// <param name="listenPort">
        /// The TCP port callers connect to, or 0 for a line that takes no incoming calls.
        /// </param>
        public TcpPhoneLine(int listenPort)
            : this(listenPort, null)
        {
        }

        /// <summary>
        /// Builds the line with a phone book, listening for incoming calls on
        /// <paramref name="listenPort"/>.
        /// </summary>
        /// <param name="listenPort">
        /// The TCP port callers connect to, or 0 for a line that takes no incoming calls.
        /// </param>
        /// <param name="phoneBook">
        /// The machine's phone book, looked up first on every call: a listed number is called at
        /// its host and port. Null, or a number not listed, is dialled by the line's own numbering
        /// (see the class remarks). The book is read at each call, so a change to it counts for
        /// the next call.
        /// </param>
        public TcpPhoneLine(int listenPort, ModemPhoneBook? phoneBook)
        {
            _phoneBook = phoneBook;
            if (listenPort < 0 || listenPort > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(listenPort));
            }
            _listenPort = listenPort;
            if (listenPort > 0)
            {
                _listener = new TcpListener(IPAddress.Any, listenPort);
                _listener.Start();
                _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "Modem line, port " + listenPort };
                _acceptThread.Start();
            }
        }

        /// <summary>
        /// Gets the TCP port callers connect to, or 0 when the line takes no incoming calls.
        /// </summary>
        public int ListenPort => _listenPort;

        /// <inheritdoc />
        public IModemCall? RingingCall
        {
            get
            {
                lock (_gate)
                {
                    TcpCall? call = _ringing;
                    if (call != null && call.State != ModemCallState.Ringing)
                    {
                        // Answered, or the caller gave up.
                        _ringing = null;
                        return null;
                    }
                    return call;
                }
            }
        }

        /// <inheritdoc />
        public IModemCall Dial(string number)
        {
            // A line that has been closed places no new call: the machine thread can still be
            // running for a moment after its machine was released, and nothing would end the call.
            if (_disposed)
            {
                return TcpCall.Unreachable();
            }
            string host;
            int port;
            // The phone book first: a listed number reaches its host and port.
            if (_phoneBook == null || !_phoneBook.TryLookup(number, out host, out port))
            {
                if (!TryResolve(number, out host, out port))
                {
                    return TcpCall.Unreachable();
                }
            }
            TcpCall call = TcpCall.Connect(host, port);
            Track(call);
            return call;
        }

        /// <inheritdoc />
        public void SetOffHook(bool offHook)
        {
            _offHook = offHook;
        }

        /// <summary>
        /// Stops listening and ends every call on the line: ringing, being placed, or connected.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            try
            {
                _listener?.Stop();
            }
            catch (SocketException)
            {
                // Already stopped.
            }
            lock (_gate)
            {
                _ringing = null;
                for (int i = 0; i < _calls.Count; i++)
                {
                    _calls[i].HangUp();
                }
                _calls.Clear();
            }
        }

        // Remembers a call for Dispose, forgetting those already over.
        private void Track(TcpCall call)
        {
            lock (_gate)
            {
                for (int i = _calls.Count - 1; i >= 0; i--)
                {
                    if (_calls[i].State == ModemCallState.Ended)
                    {
                        _calls.RemoveAt(i);
                    }
                }
                _calls.Add(call);
            }
        }

        // Turns a dialled number into a TCP address (see the class remarks).
        private static bool TryResolve(string number, out string host, out int port)
        {
            host = string.Empty;
            port = 0;
            string text = number.Trim();
            if (text.Length == 0)
            {
                return false;
            }
            if (text.IndexOf('.') >= 0 || text.IndexOf(':') >= 0)
            {
                int colon = text.LastIndexOf(':');
                if (colon < 0)
                {
                    host = text;
                    port = 23;
                    return true;
                }
                host = text.Substring(0, colon);
                return host.Length > 0
                    && int.TryParse(text.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out port)
                    && port >= 1 && port <= 65535;
            }
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] < '0' || text[i] > '9')
                {
                    return false;
                }
            }
            host = "127.0.0.1";
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port >= 1 && port <= 65535;
        }

        private void AcceptLoop()
        {
            TcpListener? listener = _listener;
            while (!_disposed && listener != null)
            {
                Socket socket;
                try
                {
                    socket = listener.AcceptSocket();
                }
                catch (SocketException)
                {
                    return;      // stopped
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                lock (_gate)
                {
                    bool busy = _offHook || (_ringing != null && _ringing.State == ModemCallState.Ringing);
                    if (busy || _disposed)
                    {
                        TcpCall.Refuse(socket);
                        continue;
                    }
                    TcpCall incoming = TcpCall.Incoming(socket);
                    _ringing = incoming;
                    Track(incoming);   // the lock is taken again inside; a Monitor allows that
                }
            }
        }

        /// <summary>
        /// One call over one TCP connection.
        /// </summary>
        private sealed class TcpCall : IModemCall
        {
            private const int RingSize = 64 * 1024;

            private readonly object _gate = new object();
            private readonly byte[] _rx = new byte[RingSize];
            private readonly byte[] _tx = new byte[RingSize];
            private readonly AutoResetEvent _txReady = new AutoResetEvent(false);
            private int _rxHead, _rxCount, _txHead, _txCount;
            private volatile int _state;
            private Socket? _socket;

            private TcpCall(ModemCallState state)
            {
                _state = (int)state;
            }

            public ModemCallState State => (ModemCallState)_state;

            public static TcpCall Unreachable()
            {
                return new TcpCall(ModemCallState.Ended);
            }

            public static TcpCall Connect(string host, int port)
            {
                TcpCall call = new TcpCall(ModemCallState.Ringing);
                Thread t = new Thread(() => call.ConnectAndRun(host, port)) { IsBackground = true, Name = "Modem call to " + host + ":" + port };
                t.Start();
                return call;
            }

            public static TcpCall Incoming(Socket socket)
            {
                TcpCall call = new TcpCall(ModemCallState.Ringing);
                call._socket = socket;
                call.StartPumps();
                return call;
            }

            public static void Refuse(Socket socket)
            {
                try
                {
                    socket.Close();
                }
                catch (SocketException)
                {
                    // Gone already.
                }
            }

            public void Answer()
            {
                Interlocked.CompareExchange(ref _state, (int)ModemCallState.Connected, (int)ModemCallState.Ringing);
            }

            public bool TrySend(byte value)
            {
                if (_state == (int)ModemCallState.Ended)
                {
                    return true;     // the far end is gone: what is sent now is lost on the line
                }
                lock (_gate)
                {
                    if (_txCount == RingSize)
                    {
                        return false;
                    }
                    _tx[(_txHead + _txCount) % RingSize] = value;
                    _txCount++;
                }
                _txReady.Set();
                return true;
            }

            public bool TryReceive(out byte value)
            {
                // Data reaches the modem only once the call is up: before that there is no carrier.
                if (_state != (int)ModemCallState.Connected || Volatile.Read(ref _rxCount) == 0)
                {
                    value = 0;
                    return false;
                }
                lock (_gate)
                {
                    if (_rxCount == 0)
                    {
                        value = 0;
                        return false;
                    }
                    value = _rx[_rxHead];
                    _rxHead = (_rxHead + 1) % RingSize;
                    _rxCount--;
                    return true;
                }
            }

            public void HangUp()
            {
                _state = (int)ModemCallState.Ended;
                Socket? s = _socket;
                if (s != null)
                {
                    try
                    {
                        s.Shutdown(SocketShutdown.Both);
                    }
                    catch (SocketException)
                    {
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    s.Close();
                }
                _txReady.Set();
            }

            private void ConnectAndRun(string host, int port)
            {
                Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    socket.Connect(host, port);
                }
                catch (SocketException)
                {
                    socket.Close();
                    _state = (int)ModemCallState.Ended;
                    return;
                }
                _socket = socket;
                if (Interlocked.CompareExchange(ref _state, (int)ModemCallState.Connected, (int)ModemCallState.Ringing) != (int)ModemCallState.Ringing)
                {
                    // Hung up while the call was being placed.
                    socket.Close();
                    return;
                }
                StartPumps();
            }

            private void StartPumps()
            {
                Thread reader = new Thread(ReadLoop) { IsBackground = true, Name = "Modem call reader" };
                Thread writer = new Thread(WriteLoop) { IsBackground = true, Name = "Modem call writer" };
                reader.Start();
                writer.Start();
            }

            private void ReadLoop()
            {
                Socket? socket = _socket;
                byte[] buffer = new byte[4096];
                while (socket != null && _state != (int)ModemCallState.Ended)
                {
                    int n;
                    try
                    {
                        n = socket.Receive(buffer);
                    }
                    catch (SocketException)
                    {
                        n = 0;
                    }
                    catch (ObjectDisposedException)
                    {
                        n = 0;
                    }
                    if (n == 0)
                    {
                        _state = (int)ModemCallState.Ended;
                        _txReady.Set();
                        return;
                    }
                    int i = 0;
                    while (i < n && _state != (int)ModemCallState.Ended)
                    {
                        lock (_gate)
                        {
                            while (i < n && _rxCount < RingSize)
                            {
                                _rx[(_rxHead + _rxCount) % RingSize] = buffer[i++];
                                _rxCount++;
                            }
                        }
                        if (i < n)
                        {
                            // The modem has not taken what came before: wait, the far end waits too.
                            Thread.Sleep(5);
                        }
                    }
                }
            }

            private void WriteLoop()
            {
                Socket? socket = _socket;
                byte[] buffer = new byte[4096];
                while (socket != null)
                {
                    _txReady.WaitOne();
                    if (_state == (int)ModemCallState.Ended)
                    {
                        return;
                    }
                    int n;
                    lock (_gate)
                    {
                        n = _txCount < buffer.Length ? _txCount : buffer.Length;
                        for (int i = 0; i < n; i++)
                        {
                            buffer[i] = _tx[(_txHead + i) % RingSize];
                        }
                        _txHead = (_txHead + n) % RingSize;
                        _txCount -= n;
                        if (_txCount > 0)
                        {
                            _txReady.Set();
                        }
                    }
                    if (n == 0)
                    {
                        continue;
                    }
                    try
                    {
                        socket.Send(buffer, 0, n, SocketFlags.None);
                    }
                    catch (SocketException)
                    {
                        _state = (int)ModemCallState.Ended;
                        return;
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                }
            }
        }
    }
}
