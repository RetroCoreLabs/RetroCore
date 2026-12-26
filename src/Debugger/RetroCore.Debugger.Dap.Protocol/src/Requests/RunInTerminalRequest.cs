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
    /// <summary>
    /// Arguments for the reverse request <c>runInTerminal</c> — the adapter asks
    /// the client to spawn a command in an integrated/external terminal.
    /// </summary>
    [DapWireType("Request")]
    public class RunInTerminalRequest
    {
        /// <summary>
        /// <c>"integrated"</c> (in the editor's embedded terminal) or
        /// <c>"external"</c> (spawn a new terminal window).
        /// </summary>
        [JsonPropertyName("kind")]
        public string? Kind { get; set; }

        /// <summary>Window title for the terminal.</summary>
        [JsonPropertyName("title")]
        public string? Title { get; set; }

        /// <summary>Working directory the command should launch in.</summary>
        [JsonPropertyName("cwd")]
        public string Cwd { get; set; } = "";

        /// <summary>Command + args to execute.</summary>
        [JsonPropertyName("args")]
        public List<string>? Args { get; set; }

        /// <summary>Environment variables to set/unset (null value = unset).</summary>
        [JsonPropertyName("env")]
        public Dictionary<string, string?>? Env { get; set; }

        /// <summary>True — interpret <see cref="Args"/> as a shell-escaped string (<c>args[0]</c> only).</summary>
        [JsonPropertyName("argsCanBeInterpretedByShell")]
        public bool? ArgsCanBeInterpretedByShell { get; set; }
    }
}
