// -----------------------------------------------------------------------------------------------
//  BrowserDapTransport — a push-driven DAP server transport for the browser (WASM).
//
//  The built-in DAP transports (TcpServerTransport, …) own a socket and a background accept/read
//  loop. The browser sandbox has no raw sockets, so this transport is driven from the OUTSIDE:
//  bytes that arrive over a JS WebSocket (the gateway's 0x30 "dap-to-emu" frames) are handed to
//  FeedBytes(); the response/event bytes this transport produces are handed back to JS (which sends
//  them as 0x31 "dap-from-emu" frames) via the OnSend callback.
//
//  It plugs into the SAME DapDebugSession the in-process pop-out debugger drives (via
//  DapDebugSession.AddTransport), so an external DAP client tunnelled through the gateway and the
//  pop-out window are two clients on one debug session — exactly the multiplexing P4 needs.
//
//  Framing: DAP uses HTTP-style "Content-Length: N\r\n\r\n<body>" over the byte stream. WebSocket
//  frames don't align to message boundaries, so FeedBytes buffers and an incremental parser pulls
//  out whole messages as they complete.
// -----------------------------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;

namespace RetroCore.Hosting.Machines.Wasm
{
    /// <summary>
    /// A <see cref="IDapServerTransport"/> whose bytes flow over a JS WebSocket instead of a socket.
    /// Also serves as the per-connection <see cref="IDapResponseWriter"/> (the gateway tunnels a single
    /// DAP client, so one writer is enough).
    /// </summary>
    public sealed class BrowserDapTransport : IDapServerTransport, IDapResponseWriter
    {
        // Outbound: raw framed DAP bytes the host forwards to JS (→ 0x31 frames on the WebSocket).
        private readonly Action<byte[]> _onSend;

        // Receive buffer accumulating WebSocket payloads until whole DAP messages can be framed out.
        private readonly List<byte> _rx = new List<byte>();

        // The session's request dispatcher, supplied by Start().
        private DapServerRequestHandler? _onRequest;

        /// <summary>Creates the transport.</summary>
        /// <param name="onSend">Callback that ships framed DAP bytes to JS (the WebSocket send path).</param>
        public BrowserDapTransport(Action<byte[]> onSend)
        {
            _onSend = onSend ?? throw new ArgumentNullException(nameof(onSend));
        }

        /// <inheritdoc/>
        public bool IsRunning { get; private set; }

        /// <inheritdoc/>
        public void Start(DapServerRequestHandler onRequest)
        {
            _onRequest = onRequest;
            IsRunning = true;
        }

        /// <inheritdoc/>
        public void Stop()
        {
            IsRunning = false;
            _onRequest = null;
            _rx.Clear();
        }

        /// <inheritdoc/>
        public void Dispose() => Stop();

        /// <summary>
        /// Feed raw inbound DAP bytes (one WebSocket 0x30 payload). Extracts and dispatches every complete
        /// Content-Length-framed message; leftover partial bytes stay buffered for the next call.
        /// </summary>
        /// <param name="data">The bytes received from the tunnel.</param>
        public void FeedBytes(byte[] data)
        {
            if (!IsRunning || data == null || data.Length == 0)
            {
                return;
            }

            for (int i = 0; i < data.Length; i++)
            {
                _rx.Add(data[i]);
            }

            // Pull out as many whole messages as are buffered.
            while (true)
            {
                int headerEnd = IndexOfHeaderEnd();   // index of the "\r\n\r\n" start, or -1
                if (headerEnd < 0)
                {
                    return;   // header not complete yet
                }

                int contentLength = ParseContentLength(headerEnd);
                int bodyStart = headerEnd + 4;        // skip the CR LF CR LF

                if (contentLength < 0)
                {
                    // Malformed header — drop it and resync on the next message.
                    _rx.RemoveRange(0, bodyStart);
                    continue;
                }

                if (_rx.Count - bodyStart < contentLength)
                {
                    return;   // body not fully arrived yet
                }

                byte[] body = new byte[contentLength];
                _rx.CopyTo(bodyStart, body, 0, contentLength);
                _rx.RemoveRange(0, bodyStart + contentLength);

                Dispatch(body);
            }
        }

        // Dispatch one complete DAP message body to the session (requests only; responses/events would
        // come the other way).
        private void Dispatch(byte[] body)
        {
            DapServerRequestHandler? handler = _onRequest;
            if (handler == null)
            {
                return;
            }

            DapMessage msg = DapMessageParser.Parse(body);
            if (msg is DapRequest req)
            {
                // The handler runs SendRequest and calls back our Write() with the response.
                handler(req, this);
            }
        }

        /// <summary>Writes a response for the request just dispatched (sent back over the tunnel).</summary>
        public void Write(DapResponse response) => SendMessage(response);

        /// <summary>Broadcasts an asynchronous event (stopped/continued/…) over the tunnel.</summary>
        public void Broadcast(DapEvent evt) => SendMessage(evt);

        // Serialize + Content-Length-frame a message and hand the bytes to JS.
        private void SendMessage(DapMessage message)
        {
            byte[] bodyBytes = DapMessageParser.Serialize(message);
            using MemoryStream ms = new MemoryStream(bodyBytes.Length + 32);
            ContentLengthWriter.Write(ms, bodyBytes);
            _onSend(ms.ToArray());
        }

        // Find the start of the first "\r\n\r\n" in the receive buffer, or -1 if not present yet.
        private int IndexOfHeaderEnd()
        {
            int count = _rx.Count;
            for (int i = 0; i + 3 < count; i++)
            {
                if (_rx[i] == (byte)'\r' && _rx[i + 1] == (byte)'\n' && _rx[i + 2] == (byte)'\r' && _rx[i + 3] == (byte)'\n')
                {
                    return i;
                }
            }
            return -1;
        }

        // Parse the Content-Length value from the header region [0, headerEnd). Returns -1 if absent/invalid.
        private int ParseContentLength(int headerEnd)
        {
            // Header is ASCII "Content-Length: <n>\r\n[...]". Scan case-insensitively for the field.
            const string field = "content-length:";
            int n = headerEnd;
            for (int i = 0; i + field.Length <= n; i++)
            {
                bool match = true;
                for (int j = 0; j < field.Length; j++)
                {
                    byte b = _rx[i + j];
                    // lower-case A..Z for the comparison
                    if (b >= (byte)'A' && b <= (byte)'Z') { b = (byte)(b + 32); }
                    if (b != (byte)field[j]) { match = false; break; }
                }
                if (!match) { continue; }

                // Parse the integer that follows (skipping spaces) up to CR/LF.
                int k = i + field.Length;
                while (k < n && (_rx[k] == (byte)' ' || _rx[k] == (byte)'\t')) { k++; }
                int value = 0;
                bool any = false;
                while (k < n && _rx[k] >= (byte)'0' && _rx[k] <= (byte)'9')
                {
                    value = (value * 10) + (_rx[k] - (byte)'0');
                    any = true;
                    k++;
                }
                return any ? value : -1;
            }
            return -1;
        }
    }
}
