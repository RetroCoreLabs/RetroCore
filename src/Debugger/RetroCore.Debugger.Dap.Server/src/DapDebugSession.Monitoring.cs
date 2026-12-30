//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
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

        private static string TimeText(DateTime utc) => utc.ToString("O", CultureInfo.InvariantCulture);

        private static string KindText(DapServerHistoryKind kind)
        {
            return kind == DapServerHistoryKind.Request ? "request" : kind == DapServerHistoryKind.Response ? "response" : "event";
        }

        // getServerHistory: the lines of the history, filtered on name or error message and cut
        // to the newest maxEntries, with the sums over all lines held.
        private void HandleGetServerHistory(DapRequest req, DapResponse resp)
        {
            GetServerHistoryRequest? args = DeserialiseArgs<GetServerHistoryRequest>(req.Arguments);
            int max = args?.MaxEntries ?? 0;
            string? filter = string.IsNullOrEmpty(args?.Filter) ? null : args!.Filter;

            DapServerHistoryEntry[] lines = History.Snapshot();
            DapServerHistoryStats stats = History.GetStats();
            GetServerHistoryResponseBody body = new GetServerHistoryResponseBody
            {
                TotalEntries = stats.TotalEntries,
                RequestCount = stats.RequestCount,
                ResponseCount = stats.ResponseCount,
                EventCount = stats.EventCount,
                SuccessfulResponses = stats.SuccessfulResponses,
                FailedResponses = stats.FailedResponses,
                AverageResponseTimeMs = stats.AverageResponseTimeMs,
            };

            for (int i = 0; i < lines.Length; i++)
            {
                DapServerHistoryEntry line = lines[i];
                if (filter != null
                    && line.Command.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0
                    && (line.ErrorMessage == null || line.ErrorMessage.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0))
                {
                    continue;
                }
                body.Entries.Add(new ServerHistoryLine
                {
                    Timestamp = TimeText(line.TimestampUtc),
                    Kind = KindText(line.Kind),
                    Command = line.Command,
                    RequestSeq = line.RequestSeq,
                    Success = line.Success,
                    Message = line.ErrorMessage,
                    DurationMs = line.DurationMs,
                });
            }
            body.MatchingEntries = body.Entries.Count;
            if (max > 0 && body.Entries.Count > max)
            {
                body.Entries.RemoveRange(0, body.Entries.Count - max);
            }
            resp.Success = true;
            resp.Body = body;
        }

        // getServerStatistics: the TCP port, every connection with its counts, the last messages.
        private void HandleGetServerStatistics(DapResponse resp)
        {
            GetServerStatisticsResponseBody body = new GetServerStatisticsResponseBody
            {
                ServerPort = Statistics.ServerPort,
                ServerStartedAt = Statistics.ServerStartedAtUtc.HasValue ? TimeText(Statistics.ServerStartedAtUtc.Value) : null,
                TotalConnections = Statistics.TotalConnections,
                ActiveConnections = Statistics.ActiveConnections,
                TotalBytesReceived = Statistics.TotalBytesReceived,
                TotalBytesSent = Statistics.TotalBytesSent,
            };
            DapClientConnectionInfo[] connections = Statistics.GetConnections();
            for (int i = 0; i < connections.Length; i++)
            {
                DapClientConnectionInfo c = connections[i];
                DateTime? gone = c.DisconnectedAtUtc;
                body.Connections.Add(new ServerConnectionLine
                {
                    ClientAddress = c.ClientAddress,
                    ClientPort = c.ClientPort,
                    ConnectedAt = TimeText(c.ConnectedAtUtc),
                    DisconnectedAt = gone.HasValue ? TimeText(gone.Value) : null,
                    BytesReceived = c.BytesReceived,
                    BytesSent = c.BytesSent,
                    RequestsReceived = c.RequestsReceived,
                    ResponsesSent = c.ResponsesSent,
                    EventsSent = c.EventsSent,
                });
            }
            DapCommunicationEvent[] recent = Statistics.GetRecentMessages();
            for (int i = 0; i < recent.Length; i++)
            {
                DapCommunicationEvent m = recent[i];
                body.RecentMessages.Add(new ServerMessageLine
                {
                    Timestamp = TimeText(m.TimestampUtc),
                    Direction = m.Direction == DapMessageDirection.Received ? "received" : "sent",
                    Kind = KindText(m.Kind),
                    Command = m.Command,
                    Bytes = m.Bytes,
                    Success = m.Success,
                });
            }
            resp.Success = true;
            resp.Body = body;
        }

        private void OnTcpClientConnected(DapClientConnectionInfo connection)
        {
            Statistics.RecordConnection(connection);
            System.Threading.Interlocked.Increment(ref _tcpClients);
            ClientsChanged();
            ActivityLog.AddEvent("client.connected", connection.ClientAddress + ":" + connection.ClientPort);
        }

        private void OnTcpClientDisconnected(DapClientConnectionInfo connection, string reason)
        {
            System.Threading.Interlocked.Decrement(ref _tcpClients);
            ClientsChanged();
            ActivityLog.AddEvent("client.disconnected", connection.ClientAddress + ":" + connection.ClientPort);
        }
    }
}
