//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>One client connection in the answer to <c>getServerStatistics</c>.</summary>
    [DapWireType("Type")]
    public class ServerConnectionLine
    {
        /// <summary>The client's address.</summary>
        [JsonPropertyName("clientAddress")]
        public string ClientAddress { get; set; } = "";

        /// <summary>The client's port.</summary>
        [JsonPropertyName("clientPort")]
        public int ClientPort { get; set; }

        /// <summary>When the client came, as UTC time in the round-trip form.</summary>
        [JsonPropertyName("connectedAt")]
        public string ConnectedAt { get; set; } = "";

        /// <summary>When the client went. Left out while it is still there.</summary>
        [JsonPropertyName("disconnectedAt")]
        public string? DisconnectedAt { get; set; }

        /// <summary>Bytes of message bodies that came from the client.</summary>
        [JsonPropertyName("bytesReceived")]
        public long BytesReceived { get; set; }

        /// <summary>Bytes of message bodies sent to the client.</summary>
        [JsonPropertyName("bytesSent")]
        public long BytesSent { get; set; }

        /// <summary>Requests that came from the client.</summary>
        [JsonPropertyName("requestsReceived")]
        public int RequestsReceived { get; set; }

        /// <summary>Answers sent to the client.</summary>
        [JsonPropertyName("responsesSent")]
        public int ResponsesSent { get; set; }

        /// <summary>Events sent to the client.</summary>
        [JsonPropertyName("eventsSent")]
        public int EventsSent { get; set; }
    }

    /// <summary>One of the last messages over TCP in the answer to <c>getServerStatistics</c>.</summary>
    [DapWireType("Type")]
    public class ServerMessageLine
    {
        /// <summary>When, as UTC time in the round-trip form.</summary>
        [JsonPropertyName("timestamp")]
        public string Timestamp { get; set; } = "";

        /// <summary><c>received</c> or <c>sent</c>.</summary>
        [JsonPropertyName("direction")]
        public string Direction { get; set; } = "";

        /// <summary><c>request</c>, <c>response</c> or <c>event</c>.</summary>
        [JsonPropertyName("kind")]
        public string Kind { get; set; } = "";

        /// <summary>The request's or event's name.</summary>
        [JsonPropertyName("command")]
        public string Command { get; set; } = "";

        /// <summary>The size of the message body in bytes.</summary>
        [JsonPropertyName("bytes")]
        public int Bytes { get; set; }

        /// <summary>For an answer: whether the request went well. True for requests and events.</summary>
        [JsonPropertyName("success")]
        public bool Success { get; set; }
    }

    /// <summary>The answer to <c>getServerStatistics</c> (RetroCore-custom). Only TCP is counted.</summary>
    [DapWireType("Response")]
    public class GetServerStatisticsResponseBody
    {
        /// <summary>The TCP port, or 0 while none is open.</summary>
        [JsonPropertyName("serverPort")]
        public int ServerPort { get; set; }

        /// <summary>When the TCP port was opened. Left out while it has not been.</summary>
        [JsonPropertyName("serverStartedAt")]
        public string? ServerStartedAt { get; set; }

        /// <summary>How many client connections there have been.</summary>
        [JsonPropertyName("totalConnections")]
        public int TotalConnections { get; set; }

        /// <summary>How many clients are there right now.</summary>
        [JsonPropertyName("activeConnections")]
        public int ActiveConnections { get; set; }

        /// <summary>Bytes of message bodies received over all connections.</summary>
        [JsonPropertyName("totalBytesReceived")]
        public long TotalBytesReceived { get; set; }

        /// <summary>Bytes of message bodies sent over all connections.</summary>
        [JsonPropertyName("totalBytesSent")]
        public long TotalBytesSent { get; set; }

        /// <summary>Every connection, oldest first.</summary>
        [JsonPropertyName("connections")]
        public List<ServerConnectionLine> Connections { get; set; } = new List<ServerConnectionLine>();

        /// <summary>The last 20 messages over TCP with their size, oldest first.</summary>
        [JsonPropertyName("recentMessages")]
        public List<ServerMessageLine> RecentMessages { get; set; } = new List<ServerMessageLine>();
    }
}
