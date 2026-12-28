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
    /// <summary>One line of the answer to <c>getServerHistory</c>: a request, an answer or an event.</summary>
    [DapWireType("Type")]
    public class ServerHistoryLine
    {
        /// <summary>When it was noted, as UTC time in the round-trip form.</summary>
        [JsonPropertyName("timestamp")]
        public string Timestamp { get; set; } = "";

        /// <summary><c>request</c>, <c>response</c> or <c>event</c>.</summary>
        [JsonPropertyName("kind")]
        public string Kind { get; set; } = "";

        /// <summary>The request's name, or the event's name.</summary>
        [JsonPropertyName("command")]
        public string Command { get; set; } = "";

        /// <summary>The request's number; a request and its answer carry the same. Left out for an event.</summary>
        [JsonPropertyName("requestSeq")]
        public int? RequestSeq { get; set; }

        /// <summary>For an answer: whether the request went well.</summary>
        [JsonPropertyName("success")]
        public bool? Success { get; set; }

        /// <summary>For an answer that did not go well: its message.</summary>
        [JsonPropertyName("message")]
        public string? Message { get; set; }

        /// <summary>For an answer: the time its request took, in milliseconds.</summary>
        [JsonPropertyName("durationMs")]
        public double? DurationMs { get; set; }
    }

    /// <summary>The answer to <c>getServerHistory</c> (RetroCore-custom).</summary>
    [DapWireType("Response")]
    public class GetServerHistoryResponseBody
    {
        /// <summary>The lines asked for, oldest first.</summary>
        [JsonPropertyName("entries")]
        public List<ServerHistoryLine> Entries { get; set; } = new List<ServerHistoryLine>();

        /// <summary>How many lines passed the filter, before the cut to <c>maxEntries</c>.</summary>
        [JsonPropertyName("matchingEntries")]
        public int MatchingEntries { get; set; }

        /// <summary>How many lines the server holds.</summary>
        [JsonPropertyName("totalEntries")]
        public int TotalEntries { get; set; }

        /// <summary>Requests among the lines the server holds.</summary>
        [JsonPropertyName("requestCount")]
        public int RequestCount { get; set; }

        /// <summary>Answers among them.</summary>
        [JsonPropertyName("responseCount")]
        public int ResponseCount { get; set; }

        /// <summary>Events among them.</summary>
        [JsonPropertyName("eventCount")]
        public int EventCount { get; set; }

        /// <summary>Answers that went well.</summary>
        [JsonPropertyName("successfulResponses")]
        public int SuccessfulResponses { get; set; }

        /// <summary>Answers that did not.</summary>
        [JsonPropertyName("failedResponses")]
        public int FailedResponses { get; set; }

        /// <summary>The mean time of the answers held, in milliseconds.</summary>
        [JsonPropertyName("averageResponseTimeMs")]
        public double AverageResponseTimeMs { get; set; }
    }
}
