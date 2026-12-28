//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Server.Monitoring;

namespace RetroCore.Debugger.Dap.Server
{
    // What a host can show about the debugger server itself: the last requests, answers and
    // events (History), a running log of the same plus clients coming and going (ActivityLog),
    // and the counts per client connection (Statistics).
    //
    // Requests are noted whichever way they come in (TCP, pipe, socket, stdio, or a client in
    // the same process). Connections and bytes are counted for TCP only, as in the old server.
    public sealed partial class DapDebugSession
    {
        /// <summary>The last 100 requests, answers and events, each answer with the time its request took.</summary>
        public DapServerHistory History { get; } = new DapServerHistory();

        /// <summary>The last 500 lines of what the server did: requests, answers, events, clients coming and going.</summary>
        public DapActivityLog ActivityLog { get; } = new DapActivityLog();

        /// <summary>When the TCP port was opened and every TCP client connection with its counts.</summary>
        public DapServerStatistics Statistics { get; } = new DapServerStatistics();

        private void NoteRequestIn(DapRequest request)
        {
            History.AddRequest(request);
            ActivityLog.AddRequest(request.Command);
        }

        private void NoteAnswerOut(DapResponse response, double durationMs)
        {
            History.AddResponse(response, durationMs);
            ActivityLog.AddResponse(response.Command, response.Success, (int)durationMs, response.Message);
        }

        private void NoteEventOut(DapEvent evt)
        {
            History.AddEvent(evt);
            ActivityLog.AddEvent(evt.Event);
        }

        private void OnTcpClientConnected(DapClientConnectionInfo connection)
        {
            Statistics.RecordConnection(connection);
            ActivityLog.AddEvent("client.connected", connection.ClientAddress + ":" + connection.ClientPort);
        }

        private void OnTcpClientDisconnected(DapClientConnectionInfo connection, string reason)
        {
            ActivityLog.AddEvent("client.disconnected", connection.ClientAddress + ":" + connection.ClientPort);
        }
    }
}
