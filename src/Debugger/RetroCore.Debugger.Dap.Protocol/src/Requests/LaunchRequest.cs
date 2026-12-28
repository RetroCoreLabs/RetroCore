//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>Arguments for <c>launch</c> — start a new debuggee.</summary>
    [DapWireType("Request")]
    public class LaunchRequest
    {
        /// <summary>Path to the program/ROM/image to load.</summary>
        [JsonPropertyName("program")]
        public string? Program { get; set; }

        /// <summary>Program arguments (command-line or pre-boot state).</summary>
        [JsonPropertyName("args")]
        public List<string>? Args { get; set; }

        /// <summary>Working directory for the debuggee.</summary>
        [JsonPropertyName("cwd")]
        public string? Cwd { get; set; }

        /// <summary>Environment variables to pass to the debuggee.</summary>
        [JsonPropertyName("env")]
        public Dictionary<string, string>? Env { get; set; }

        /// <summary>True — pause before executing the first instruction.</summary>
        [JsonPropertyName("stopOnEntry")]
        public bool StopOnEntry { get; set; }

        /// <summary>True — run without attaching the debugger.</summary>
        [JsonPropertyName("noDebug")]
        public bool NoDebug { get; set; }

        /// <summary>Source file (when program is a binary without embedded source paths).</summary>
        [JsonPropertyName("sourceFile")]
        public string? SourceFile { get; set; }

        /// <summary>Symbol / map file accompanying the program.</summary>
        [JsonPropertyName("mapFile")]
        public string? MapFile { get; set; }

        /// <summary>Hex-formatted start address of the .text segment (for raw binaries).</summary>
        [JsonPropertyName("textStart")]
        public string? TextStart { get; set; }

        /// <summary>The number base values are shown in: <c>octal</c>, <c>decimal</c> or <c>hex</c> (libdap-custom).</summary>
        [JsonPropertyName("radix")]
        public string? Radix { get; set; }
    }
}
