//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — part of the shared serial server.
#if !BROWSER
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// The first thing the telnet side does with a new client while 3270 mode is on: asks it what
    /// terminal it is (RFC 1091), so a TN3270 client can be told from a plain telnet client.
    /// </summary>
    /// <remarks>
    /// <para>What is sent: <c>IAC DO TERMINAL-TYPE</c>; if the client answers <c>IAC WILL
    /// TERMINAL-TYPE</c>, <c>IAC SB TERMINAL-TYPE SEND IAC SE</c>. These are exactly the first two
    /// steps of a TN3270 server's negotiation (RFC 1576 section 4), so for a 3270 client nothing
    /// extra was said, and the display station's own negotiation goes on from there.</para>
    /// <para>How the answer is read:</para>
    /// <list type="bullet">
    ///   <item><description>a terminal type starting <c>IBM-3278</c> or <c>IBM-3279</c>: a 3270 client;</description></item>
    ///   <item><description>any other terminal type (<c>XTERM</c>, <c>VT100</c>, <c>ANSI</c>), <c>IAC WONT
    ///     TERMINAL-TYPE</c>, a typed character, or no answer within the wait: a plain telnet client,
    ///     which gets the serial port menu as before.</description></item>
    /// </list>
    /// <para>Every byte the client sent is kept (<see cref="Received"/>): a 3270 endpoint reads it
    /// again, and for a plain client it is put back in front of what it types next, so nothing it
    /// typed while being asked is lost.</para>
    /// <para>Waits with <see cref="Socket.Poll(int, SelectMode)"/>, never with a socket read timeout:
    /// on Windows a receive that times out leaves the socket in an undefined state.</para>
    /// </remarks>
    internal sealed class TerminalTypeProbe
    {
        private const byte Iac = 255;
        private const byte Will = 251;
        private const byte Wont = 252;
        private const byte Do = 253;
        private const byte Dont = 254;
        private const byte Sb = 250;
        private const byte Se = 240;
        private const byte TerminalType = 24;
        private const byte TerminalTypeIs = 0;
        private const byte TerminalTypeSend = 1;

        // IAC DO TERMINAL-TYPE (RFC 1091).
        private static readonly byte[] AskWill = { Iac, Do, TerminalType };

        // IAC SB TERMINAL-TYPE SEND IAC SE (RFC 1091).
        private static readonly byte[] AskType = { Iac, Sb, TerminalType, TerminalTypeSend, Iac, Se };

        private readonly MemoryStream _sent = new MemoryStream(16);
        private readonly MemoryStream _received = new MemoryStream(64);

        /// <summary>Gets the terminal type the client sent, or null when it sent none.</summary>
        internal string? TerminalTypeText { get; private set; }

        /// <summary>Gets what the server sent while asking.</summary>
        internal byte[] Sent => _sent.ToArray();

        /// <summary>Gets every byte the client sent while being asked.</summary>
        internal byte[] Received => _received.ToArray();

        /// <summary>
        /// Asks the client for its terminal type and waits for the answer.
        /// </summary>
        /// <param name="client">The accepted client.</param>
        /// <param name="waitMilliseconds">How long to wait for the answer in all.</param>
        /// <returns>False when the client left while being asked; otherwise true (see <see cref="TerminalTypeText"/>).</returns>
        internal bool Run(TcpClient client, int waitMilliseconds)
        {
            Socket socket = client.Client;
            if (!Send(socket, AskWill)) return false;

            Stopwatch clock = Stopwatch.StartNew();
            byte[] buffer = new byte[256];
            Parser parser = new Parser();
            while (true)
            {
                long left = waitMilliseconds - clock.ElapsedMilliseconds;
                if (left <= 0) return true;   // no answer in time: a plain client

                bool readable;
                try { readable = socket.Poll((int)Math.Min(left * 1000, int.MaxValue), SelectMode.SelectRead); }
                catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException) { return false; }
                if (!readable) return true;

                int n;
                try { n = socket.Receive(buffer); }
                catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException) { return false; }
                if (n <= 0) return false;     // the client left
                _received.Write(buffer, 0, n);

                for (int i = 0; i < n; i++)
                {
                    ProbeStep step = parser.Feed(buffer[i]);
                    if (step == ProbeStep.Will)
                    {
                        if (!Send(socket, AskType)) return false;
                    }
                    else if (step == ProbeStep.Wont || step == ProbeStep.Data)
                    {
                        return true;           // a plain client
                    }
                    else if (step == ProbeStep.Type)
                    {
                        TerminalTypeText = parser.TypeText;
                        return true;
                    }
                }
            }
        }

        // Sends and remembers what was sent; false when the client is gone.
        private bool Send(Socket socket, byte[] bytes)
        {
            try { socket.Send(bytes); }
            catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException) { return false; }
            _sent.Write(bytes, 0, bytes.Length);
            return true;
        }

        /// <summary>What one byte of the client's answer completed.</summary>
        private enum ProbeStep
        {
            /// <summary>Nothing yet.</summary>
            None,

            /// <summary>IAC WILL TERMINAL-TYPE.</summary>
            Will,

            /// <summary>IAC WONT TERMINAL-TYPE.</summary>
            Wont,

            /// <summary>A data byte (the user typed something).</summary>
            Data,

            /// <summary>IAC SB TERMINAL-TYPE IS ... IAC SE.</summary>
            Type,
        }

        /// <summary>
        /// The telnet byte layer, just far enough to find the terminal-type answer (RFC 854): other
        /// commands and negotiations are skipped, as the menu's own filter would skip them.
        /// </summary>
        private sealed class Parser
        {
            private readonly StringBuilder _sb = new StringBuilder(32);
            private int _state;        // 0 data, 1 after IAC, 2 after verb, 3 in SB, 4 IAC in SB
            private byte _verb;

            /// <summary>Gets the type text of the last complete SB TERMINAL-TYPE IS.</summary>
            internal string TypeText { get; private set; } = string.Empty;

            /// <summary>Takes one byte.</summary>
            /// <param name="b">The byte.</param>
            /// <returns>What it completed.</returns>
            internal ProbeStep Feed(byte b)
            {
                switch (_state)
                {
                    case 0:
                        if (b == Iac) { _state = 1; return ProbeStep.None; }
                        // A NUL or LF straight after nothing is still something the user sent.
                        return ProbeStep.Data;
                    case 1:
                        if (b == Will || b == Wont || b == Do || b == Dont) { _verb = b; _state = 2; return ProbeStep.None; }
                        if (b == Sb) { _sb.Clear(); _state = 3; return ProbeStep.None; }
                        _state = 0;
                        // IAC IAC is a data byte 255; any other command (NOP, GA, ...) carries nothing.
                        return b == Iac ? ProbeStep.Data : ProbeStep.None;
                    case 2:
                        _state = 0;
                        if (b == TerminalType && _verb == Will) return ProbeStep.Will;
                        if (b == TerminalType && _verb == Wont) return ProbeStep.Wont;
                        return ProbeStep.None;
                    case 3:
                        if (b == Iac) { _state = 4; return ProbeStep.None; }
                        if (_sb.Length < 64) _sb.Append((char)b);
                        return ProbeStep.None;
                    default:
                        if (b == Iac)
                        {
                            // IAC IAC inside SB is one 255.
                            _state = 3;
                            if (_sb.Length < 64) _sb.Append((char)255);
                            return ProbeStep.None;
                        }
                        _state = 0;
                        if (b != Se) return ProbeStep.None;
                        // SB TERMINAL-TYPE IS <text>
                        if (_sb.Length >= 2 && _sb[0] == (char)TerminalType && _sb[1] == (char)TerminalTypeIs)
                        {
                            TypeText = _sb.ToString(2, _sb.Length - 2);
                            return ProbeStep.Type;
                        }
                        return ProbeStep.None;
                }
            }
        }
    }
}
#endif
