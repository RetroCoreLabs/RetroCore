//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — excluded from the net10.0-browser build (no raw host sockets in the browser).
#if !BROWSER
using System;
using System.Net;
using System.Net.Sockets;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// A telnet client of the shared serial server: its socket, with telnet commands taken out of
    /// what it types.
    /// </summary>
    internal sealed class TelnetClientLink : SharedClientLink
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly TelnetIacFilter? _iac;
        private readonly string _holder;
        private readonly object _writeLock = new object();
        private byte[] _raw = new byte[256];

        // Bytes read before the link existed, handed out by the first Read; null when none are left.
        private byte[]? _pending;

        /// <summary>Makes the link for an accepted telnet client.</summary>
        /// <param name="client">The accepted client.</param>
        /// <param name="address">The client's address, for the port list.</param>
        /// <param name="stripIac">Take telnet commands out of what the client types.</param>
        internal TelnetClientLink(TcpClient client, IPAddress address, bool stripIac)
            : this(client, address, stripIac, "telnet", null)
        {
        }

        /// <summary>Makes the link for an accepted client, with bytes already read from it.</summary>
        /// <param name="client">The accepted client.</param>
        /// <param name="address">The client's address, for the port list.</param>
        /// <param name="stripIac">Take telnet commands out of what the client types.</param>
        /// <param name="kind">What the holder text starts with: <c>telnet</c>, or <c>tn3270</c> for a 3270 client.</param>
        /// <param name="alreadyRead">
        /// Bytes the server read from the client before this link existed (while asking for its
        /// terminal type); the first <see cref="Read"/> returns them, filtered as usual, so nothing
        /// the client sent is lost. Null for none.
        /// </param>
        internal TelnetClientLink(TcpClient client, IPAddress address, bool stripIac, string kind, byte[]? alreadyRead)
        {
            _client = client;
            _stream = client.GetStream();
            _iac = stripIac ? new TelnetIacFilter() : null;
            _holder = kind + " from " + address;
            _pending = alreadyRead != null && alreadyRead.Length > 0 ? alreadyRead : null;
        }

        /// <inheritdoc />
        internal override string Holder => _holder;

        /// <inheritdoc />
        internal override int Read(byte[] buffer)
        {
            if (_raw.Length < buffer.Length) _raw = new byte[buffer.Length];
            int n;
            byte[]? pending = _pending;
            if (pending != null)
            {
                // What the server read while asking for the terminal type comes first.
                n = Math.Min(pending.Length, buffer.Length);
                Buffer.BlockCopy(pending, 0, _raw, 0, n);
                if (n == pending.Length)
                {
                    _pending = null;
                }
                else
                {
                    byte[] rest = new byte[pending.Length - n];
                    Buffer.BlockCopy(pending, n, rest, 0, rest.Length);
                    _pending = rest;
                }
            }
            else
            {
                try { n = _stream.Read(_raw, 0, buffer.Length); }
                catch (Exception ex) when (ex is System.IO.IOException || ex is ObjectDisposedException || ex is SocketException || ex is InvalidOperationException)
                {
                    return -1;
                }
                if (n <= 0) return -1;
            }
            if (_iac == null)
            {
                Buffer.BlockCopy(_raw, 0, buffer, 0, n);
                return n;
            }
            return _iac.Filter(new ReadOnlySpan<byte>(_raw, 0, n), buffer);
        }

        /// <inheritdoc />
        internal override void Write(ReadOnlySpan<byte> bytes)
        {
            lock (_writeLock)
            {
                try { _stream.Write(bytes); }
                catch (Exception ex) when (ex is System.IO.IOException || ex is ObjectDisposedException || ex is SocketException)
                {
                    // The client is gone; the reader sees it and the session ends.
                }
            }
        }

        /// <inheritdoc />
        internal override void Close()
        {
            try { _client.Close(); } catch (SocketException) { /* closing must not throw */ }
        }
    }
}
#endif
