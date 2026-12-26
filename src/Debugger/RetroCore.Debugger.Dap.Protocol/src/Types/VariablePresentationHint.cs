//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>
    /// Client-UI rendering hints for a variable — icon, modifiers, visibility,
    /// lazy-load flag. All fields optional.
    /// </summary>
    [DapWireType("Type")]
    public class VariablePresentationHint
    {
        /// <summary>Broad category of the variable (property / method / class / ...).</summary>
        [JsonPropertyName("kind")]
        public DapPresentationHintKind Kind { get; set; }

        /// <summary>Flags describing how to render (static, readOnly, rawString, ...).</summary>
        [JsonPropertyName("attributes")]
        public DapPresentationHintAttribute Attributes { get; set; }

        /// <summary>Access level (public / private / protected / internal / final).</summary>
        [JsonPropertyName("visibility")]
        public DapVisibility Visibility { get; set; }

        /// <summary>True = don't eagerly evaluate — show a placeholder and fetch on expand.</summary>
        [JsonPropertyName("lazy")]
        public bool? Lazy { get; set; }
    }
}
