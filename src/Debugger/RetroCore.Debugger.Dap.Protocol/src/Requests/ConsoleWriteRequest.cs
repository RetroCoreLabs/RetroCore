//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Requests
{
    /// <summary>
    /// Arguments for the <c>libdap</c>-custom <c>consoleWrite</c> request — send
    /// bytes into a captured terminal device as if the user typed them.
    /// </summary>
    [DapWireType("Request")]
    public class ConsoleWriteRequest
    {
        /// <summary>IOX base address of the terminal device.</summary>
        [JsonPropertyName("terminal")]
        public int Terminal { get; set; }

        /// <summary>
        /// Input to inject. Interpreted as raw text unless <see cref="Hex"/>, in
        /// which case it's a hex-encoded byte stream.
        /// </summary>
        [JsonPropertyName("input")]
        public string Input { get; set; } = "";

        /// <summary>True — <see cref="Input"/> is hex-encoded bytes (e.g., for control characters).</summary>
        [JsonPropertyName("hex")]
        public bool Hex { get; set; }
    }
}
