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
    /// <summary>Body returned by <c>completions</c>.</summary>
    [DapWireType("Response")]
    public class CompletionsResponseBody
    {
        /// <summary>Candidate completions.</summary>
        [JsonPropertyName("targets")]
        public List<CompletionItem> Targets { get; set; } = new List<CompletionItem>();
    }

    /// <summary>Single completion candidate.</summary>
    public class CompletionItem
    {
        /// <summary>Display label.</summary>
        [JsonPropertyName("label")]
        public string Label { get; set; } = "";

        /// <summary>Text to insert (may differ from <see cref="Label"/>).</summary>
        [JsonPropertyName("text")]
        public string? Text { get; set; }

        /// <summary>String used for sorting (defaults to <see cref="Label"/>).</summary>
        [JsonPropertyName("sortText")]
        public string? SortText { get; set; }

        /// <summary>Detailed description shown in the completion popup.</summary>
        [JsonPropertyName("detail")]
        public string? Detail { get; set; }

        /// <summary>Kind hint (<c>"method"</c>, <c>"function"</c>, <c>"keyword"</c>, ...).</summary>
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        /// <summary>Character offset where the completion should be applied.</summary>
        [JsonPropertyName("start")]
        public int? Start { get; set; }

        /// <summary>Length of the substring the completion replaces.</summary>
        [JsonPropertyName("length")]
        public int? Length { get; set; }

        /// <summary>Number of characters to select after insertion.</summary>
        [JsonPropertyName("selectionStart")]
        public int? SelectionStart { get; set; }

        /// <summary>Length of the selection after insertion.</summary>
        [JsonPropertyName("selectionLength")]
        public int? SelectionLength { get; set; }
    }
}
