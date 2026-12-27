//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND500.Shell
{
    /// <summary>
    /// Single-client TCP/telnet terminal host for the ND-500 shell.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A PORT of the reference implementation in nd500x, <c>src/frontend/nd500x/nd500x_telnet.c</c>
    /// (whose own IAC state machine and negotiation come from nd100x
    /// <c>src/ndlib/telnetserver.c</c>). The line discipline below - negotiation bytes, server-side
    /// echo, backspace, the ESC user-break, CR/LF pairing, the NUL drop and the LF-&gt;CRLF dedup -
    /// is mirrored from that file deliberately, so a telnet session against either emulator behaves
    /// identically. Do not "improve" it in isolation; change both or neither.
    /// </para>
    /// <para>
    /// It serves TWO surfaces at once, exactly as the C does:
    /// <list type="bullet">
    /// <item><description><see cref="INd500ShellTerminal"/> - line I/O for the shell REPL
    /// (<c>nd500x_telnet_readline</c> / <c>nd500x_telnet_write</c>).</description></item>
    /// <item><description><see cref="IConsoleIO"/> - the byte-level console a running DOM's
    /// INBT/OUTBT/DVINST talk to (<c>nd500x_telnet_console</c>), so a program started from the shell
    /// reaches the same client.</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// Single client by design: one listening socket, one connection. That is all the shell needs,
    /// and it matches the C.
    /// </para>
    /// </remarks>
    public sealed class Nd500TelnetTerminal : INd500ShellTerminal, IConsoleIO, IDisposable
    {
        // Telnet protocol (RFC 854/855) - same constants as nd500x_telnet.c.
        private const byte IAC = 255;
        private const byte WILL = 251;
        private const byte WONT = 252;
        private const byte DO = 253;
        private const byte DONT = 254;
        private const byte SB = 250;
        private const byte SE = 240;
        private const byte OPT_ECHO = 1;
        private const byte OPT_SGA = 3;      // suppress go-ahead
        private const byte OPT_LINEMODE = 34;

        /// <summary>Input ring size - INBUF_SIZE in the C.</summary>
        private const int InBufSize = 4096;

        /// <summary>IAC state machine states (from nd100x via nd500x).</summary>
        private enum IacState
        {
            Data = 0,
            Iac,
            Will,
            Wont,
            Do,
            Dont,
            Sb,
            SbData,
            SbIac,
        }

        // Input ring buffer: bytes decoded from the client, IAC already stripped.
        // Fixed array + head/tail indices - no allocation on the receive path.
        private readonly byte[] _in = new byte[InBufSize];
        private readonly object _inLock = new object();
        private int _inHead;   // write index
        private int _inTail;   // read index

        private TcpListener _listener;
        private Socket _client;
        private Thread _acceptThread;
        private volatile bool _connected;
        private volatile bool _shutdown;

        /// <summary>Last byte written out, for the LF-&gt;CRLF dedup (g_last_out in the C).</summary>
        private int _lastOut;

        /// <summary>
        /// Set when a CR was consumed by <see cref="ReadLine"/>, so a following LF (the other half
        /// of the client's CR LF) is swallowed. Static in the C; per-instance here because each
        /// terminal owns its own connection.
        /// </summary>
        private bool _swallowLf;

        /// <summary>The TCP port the terminal listens on. Zero until <see cref="Start"/> succeeds.</summary>
        public int LocalPort { get; private set; }

        /// <summary>True while a client is connected (nd500x_telnet_connected).</summary>
        public bool IsConnected => _connected;

        // ----------------------------------------------------------------- lifecycle ---

        /// <summary>
        /// Start listening on <paramref name="port"/>. Mirrors <c>nd500x_telnet_start</c>.
        /// </summary>
        /// <param name="port">TCP port to bind, or 0 to let the OS choose a free one (tests).</param>
        /// <returns>True on success; false if the socket could not be bound.</returns>
        public bool Start(int port)
        {
            try
            {
                _listener = new TcpListener(IPAddress.Any, port);
                // SO_REUSEADDR, as the C sets before bind.
                _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _listener.Start(1);   // backlog 1 - single client
                LocalPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            }
            catch (SocketException ex)
            {
                Logger.Log($"[telnet] bind/listen failed on port {port}: {ex.Message}", Logger.LogLevel.Error);
                _listener = null;
                return false;
            }

            _shutdown = false;
            _acceptThread = new Thread(AcceptLoop)
            {
                IsBackground = true,
                Name = "Nd500Telnet.Accept:" + LocalPort,
            };
            _acceptThread.Start();

            Logger.Log($"[telnet] listening on port {LocalPort} - connect with: telnet localhost {LocalPort}",
                Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Block until a client connects and negotiation has been sent.
        /// Mirrors <c>nd500x_telnet_wait_client</c>.
        /// </summary>
        /// <returns>True when a client is live; false on shutdown.</returns>
        public bool WaitForClient()
        {
            lock (_inLock)
            {
                while (!_connected && !_shutdown)
                {
                    Monitor.Wait(_inLock);
                }
                return _connected;
            }
        }

        /// <summary>Stop the server and close the sockets. Mirrors <c>nd500x_telnet_stop</c>.</summary>
        public void Stop()
        {
            _shutdown = true;
            lock (_inLock)
            {
                // Wake every blocked reader so they observe the shutdown and unwind.
                Monitor.PulseAll(_inLock);
            }

            // The accept loop closes the client socket itself when the peer goes away and then
            // clears _client. Stop() can therefore capture a socket that is ALREADY disposed, and
            // Shutdown/Close on a disposed Socket throws ObjectDisposedException - not
            // SocketException. Catching only the latter let that escape Dispose(), which failed
            // teardown whenever a session had ended before the terminal was stopped.
            Socket client = _client;
            if (client != null)
            {
                try { client.Shutdown(SocketShutdown.Both); } catch (SocketException) { } catch (ObjectDisposedException) { }
                try { client.Close(); } catch (SocketException) { } catch (ObjectDisposedException) { }
                _client = null;
            }

            TcpListener listener = _listener;
            if (listener != null)
            {
                try { listener.Stop(); } catch (SocketException) { } catch (ObjectDisposedException) { }
                _listener = null;
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Stop();
        }

        // ------------------------------------------------------------------ accept ---

        /// <summary>
        /// Accept a client, negotiate, then decode its bytes into the ring until it goes away.
        /// Mirrors <c>accept_thread_fn</c>.
        /// </summary>
        private void AcceptLoop()
        {
            while (!_shutdown)
            {
                Socket fd;
                try
                {
                    TcpListener listener = _listener;
                    if (listener == null) break;
                    fd = listener.AcceptSocket();
                }
                catch (SocketException)
                {
                    if (_shutdown) break;
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (InvalidOperationException)
                {
                    break;
                }

                try { fd.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.NoDelay, true); } catch (SocketException) { }

                // Put the client in character-at-a-time mode with SERVER echo:
                // IAC WILL ECHO, IAC WILL SGA, IAC DONT LINEMODE - same as nd100x/nd500x.
                // Without this the client keeps local line editing and every keystroke would be
                // echoed twice (once locally, once by us).
                _client = fd;
                byte[] nego =
                {
                    IAC, WILL, OPT_ECHO,
                    IAC, WILL, OPT_SGA,
                    IAC, DONT, OPT_LINEMODE,
                };
                SockSend(nego, 0, nego.Length);

                Logger.Log($"[telnet] client connected from {fd.RemoteEndPoint}", Logger.LogLevel.Machine);

                lock (_inLock)
                {
                    _connected = true;
                    _inHead = 0;
                    _inTail = 0;
                    _swallowLf = false;
                    Monitor.PulseAll(_inLock);
                }

                ReceiveLoop(fd);

                lock (_inLock)
                {
                    _connected = false;
                    _client = null;
                    Monitor.PulseAll(_inLock);
                }
                try { fd.Close(); } catch (SocketException) { }
                Logger.Log("[telnet] client disconnected", Logger.LogLevel.Machine);
            }
        }

        /// <summary>Run the IAC state machine over the client's byte stream until it closes.</summary>
        /// <param name="fd">The connected client socket.</param>
        private void ReceiveLoop(Socket fd)
        {
            IacState st = IacState.Data;
            byte[] buf = new byte[1024];

            while (!_shutdown)
            {
                int n;
                try
                {
                    n = fd.Receive(buf, 0, buf.Length, SocketFlags.None);
                }
                catch (SocketException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                if (n <= 0) break;

                // Receive-side trace. Without it there is no way to tell "the client never sent"
                // from "we received it but the reader never woke" - the two look identical from
                // outside, and they have completely different causes.
                Logger.Log($"[telnet] received {n} byte(s) from client", Logger.LogLevel.Debug);

                for (int i = 0; i < n; i++)
                {
                    byte b = buf[i];
                    switch (st)
                    {
                        case IacState.Data:
                            if (b == IAC) st = IacState.Iac;
                            else InPush(b);
                            break;

                        case IacState.Iac:
                            switch (b)
                            {
                                case WILL: st = IacState.Will; break;
                                case WONT: st = IacState.Wont; break;
                                case DO: st = IacState.Do; break;
                                case DONT: st = IacState.Dont; break;
                                case SB: st = IacState.Sb; break;
                                case IAC: InPush(IAC); st = IacState.Data; break;   // escaped 255
                                default: st = IacState.Data; break;
                            }
                            break;

                        case IacState.Will:
                        case IacState.Wont:
                        case IacState.Do:
                        case IacState.Dont:
                            st = IacState.Data;    // ignore the option byte
                            break;

                        case IacState.Sb:
                            st = IacState.SbData;
                            break;

                        case IacState.SbData:
                            if (b == IAC) st = IacState.SbIac;
                            break;

                        case IacState.SbIac:
                            st = (b == SE) ? IacState.Data : IacState.SbData;
                            break;
                    }
                }
            }
        }

        // -------------------------------------------------------------- input ring ---

        /// <summary>Push one decoded byte; drops on overflow, exactly as the C does.</summary>
        /// <param name="b">Byte to queue.</param>
        private void InPush(byte b)
        {
            lock (_inLock)
            {
                int next = (_inHead + 1) % InBufSize;
                if (next != _inTail)
                {
                    _in[_inHead] = b;
                    _inHead = next;
                }
                Monitor.PulseAll(_inLock);
            }
        }

        /// <summary>Pop one byte, or -1 when the ring is empty. Non-blocking.</summary>
        private int InPop()
        {
            lock (_inLock)
            {
                if (_inTail == _inHead) return -1;
                int r = _in[_inTail];
                _inTail = (_inTail + 1) % InBufSize;
                return r;
            }
        }

        /// <summary>
        /// Return the next queued byte without consuming it, or -1 when empty.
        /// </summary>
        /// <remarks>
        /// Used by the ESC handling in <see cref="ReadLine"/>: a following <see cref="InPop"/>
        /// returns the same byte, so a non-break character is left intact for the program.
        /// </remarks>
        private int InPeek()
        {
            lock (_inLock)
            {
                if (_inTail == _inHead) return -1;
                return _in[_inTail];
            }
        }

        /// <summary>True when at least one byte is queued.</summary>
        private bool InAvailable()
        {
            lock (_inLock)
            {
                return _inTail != _inHead;
            }
        }

        /// <summary>
        /// Block until a byte is available or the client goes away.
        /// </summary>
        /// <returns>True when input is available; false on disconnect/shutdown.</returns>
        private bool InWait()
        {
            lock (_inLock)
            {
                while (_inTail == _inHead && _connected && !_shutdown)
                {
                    Monitor.Wait(_inLock);
                }
                return _inTail != _inHead;
            }
        }

        // ------------------------------------------------------------------ output ---

        /// <summary>Raw send to the client; short writes are reported, not hidden.</summary>
        /// <param name="buf">Buffer holding the bytes.</param>
        /// <param name="offset">Start offset in <paramref name="buf"/>.</param>
        /// <param name="len">Number of bytes to send.</param>
        /// <returns>Bytes actually sent.</returns>
        private int SockSend(byte[] buf, int offset, int len)
        {
            Socket fd = _client;
            if (fd == null) return 0;

            int off = 0;
            while (off < len)
            {
                int n;
                try
                {
                    n = fd.Send(buf, offset + off, len - off, SocketFlags.None);
                }
                catch (SocketException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                if (n <= 0) break;
                off += n;
            }

            if (off < len)
            {
                // The C prints this too: a short send IS real byte loss, so make it visible
                // rather than silently truncating the terminal's output.
                Logger.Log($"[telnet] SHORT SEND: {off} of {len} bytes (client gone?) - REAL byte loss",
                    Logger.LogLevel.Warning);
            }
            return off;
        }

        /// <summary>Send a single byte.</summary>
        /// <param name="b">Byte to send.</param>
        private void SockSendByte(byte b)
        {
            byte[] one = new byte[1];
            one[0] = b;
            SockSend(one, 0, 1);
        }

        // ------------------------------------------------------- IConsoleIO surface ---

        /// <inheritdoc/>
        /// <remarks>
        /// BLOCKS until a byte arrives, mirroring the stdio console's raw VMIN=1 read - and the C's
        /// <c>tel_read_char</c>. This is load-bearing: a char-at-a-time line read (503B DVINST reads
        /// until the CR break) calls ReadChar repeatedly, and returning -1 on an empty ring during a
        /// human's pause between keystrokes would be read as EOF, returning a PARTIAL line. Every
        /// telnet command would then truncate at its first character.
        /// </remarks>
        public int ReadChar()
        {
            if (!InWait()) return -1;   // EOF: client gone
            return InPop();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Drops NUL (0x00) - VT100/SINTRAN fill/timing padding with no display meaning; some
        /// emulators advance the cursor on it and shift the whole screen a column. Expands a bare LF
        /// to CR LF, skipping the CR when one was just written so CRs are not doubled.
        /// </remarks>
        public void WriteChar(int ch)
        {
            byte c = (byte)ch;
            if (c == 0x00) return;

            if (c == (byte)'\n' && _lastOut != '\r')
            {
                byte[] crlf = { (byte)'\r', (byte)'\n' };
                SockSend(crlf, 0, 2);
            }
            else
            {
                SockSendByte(c);
            }
            _lastOut = c;
        }

        /// <inheritdoc/>
        public bool IsInputAvailable()
        {
            return InAvailable();
        }

        /// <inheritdoc/>
        public bool IsShutdown => _shutdown || !_connected;

        /// <inheritdoc/>
        /// <remarks>A telnet client is a real interactive terminal, so DVINST yields and waits.</remarks>
        public bool IsInteractive => true;

        /// <inheritdoc/>
        /// <remarks>MON 313B IBRISZ NoInBuffer - the ring really can answer this one.</remarks>
        public int InputRemaining
        {
            get
            {
                lock (_inLock)
                {
                    int n = _inHead - _inTail;
                    if (n < 0) n += InBufSize;
                    return n;
                }
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// MON 313B IBRISZ NoUntilBreak. Per the manual contract (ND-860228 lines 14054-14056) this
        /// is NOT the same as <see cref="InputRemaining"/>: with no CR queued yet it must report 0.
        /// </remarks>
        public int InputUntilBreak
        {
            get
            {
                lock (_inLock)
                {
                    int idx = _inTail;
                    int count = 0;
                    while (idx != _inHead)
                    {
                        if (_in[idx] == (byte)'\r') return count;
                        count++;
                        idx = (idx + 1) % InBufSize;
                    }
                    return 0;   // no break character queued yet
                }
            }
        }

        // -------------------------------------------------- INd500ShellTerminal ---

        /// <inheritdoc/>
        public void Write(string text)
        {
            if (text == null) return;
            for (int i = 0; i < text.Length; i++)
            {
                WriteChar(text[i]);
            }
        }

        /// <inheritdoc/>
        public void WriteLine(string text)
        {
            Write(text);
            WriteChar('\n');
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Port of <c>nd500x_telnet_readline</c>. Returns null where the C returns -1 (client gone),
        /// which the shell treats exactly like EXIT. An empty string is a bare Enter - a new prompt,
        /// NOT end of session - and a lone ESC aborts the typed line the way SINTRAN's command
        /// processor does.
        /// </remarks>
        public string ReadLine()
        {
            StringBuilder line = new StringBuilder(80);

            for (; ; )
            {
                if (!InWait()) return null;          // disconnected
                int c = InPop();
                if (c < 0) continue;
                if (c == 0) continue;                // CR NUL / padding: ignore the NUL

                if (_swallowLf)                      // second half of a CR LF pair
                {
                    _swallowLf = false;
                    if (c == '\n') continue;
                }

                if (c == 27)                         // ESC
                {
                    // An ESC introducing a CSI/SS3 sequence (arrow / function keys: ESC '[' ... or
                    // ESC 'O' ...) is NOT an abort - drain and ignore it. The reader thread pushes a
                    // key's whole sequence at once, so the introducer is already queued.
                    if (InAvailable())
                    {
                        int nx = InPeek();
                        if (nx == '[' || nx == 'O')
                        {
                            InPop();                 // consume the introducer
                            int f;
                            while (InAvailable() && (f = InPeek()) >= 0 && !(f >= 0x40 && f <= 0x7E))
                            {
                                InPop();
                            }
                            if (InAvailable()) InPop();   // the final byte
                            continue;
                        }
                    }

                    // Lone ESC: abort the current command line (SINTRAN user-break on the command
                    // processor). Discard what was typed and give a fresh line.
                    Write("\r\nABORTED\r\n");
                    return string.Empty;
                }

                if (c == '\r' || c == '\n')          // Enter: emit newline, return the line
                {
                    if (c == '\r') _swallowLf = true;
                    Write("\r\n");
                    return line.ToString();          // even empty: a bare Enter gives a new prompt
                }

                if (c == 8 || c == 127)              // backspace / DEL
                {
                    if (line.Length > 0)
                    {
                        line.Length = line.Length - 1;
                        Write("\b \b");
                    }
                    continue;
                }

                if (c >= 32)
                {
                    line.Append((char)c);
                    SockSendByte((byte)c);           // echo
                }
            }
        }
    }
}
