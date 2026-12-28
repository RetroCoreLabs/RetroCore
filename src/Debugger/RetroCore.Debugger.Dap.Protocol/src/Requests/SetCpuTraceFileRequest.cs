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
    /// Arguments of <c>setCpuTraceFile</c> (RetroCore-custom): the file the CPU writes every
    /// trace line to, beside the trace ring. Give <see cref="Path"/> to open a file, or
    /// <see cref="Close"/> to close the one that is open; with neither, the request only asks
    /// how things stand. Lines are written only while tracing is on (<c>setCpuTracing</c>).
    /// </summary>
    /// <remarks>
    /// This is a request of its own, and not a field of <c>setCpuTracing</c>, because that
    /// request clears the single-address trace filter whenever the filter is left out.
    /// </remarks>
    [DapWireType("Request")]
    public class SetCpuTraceFileRequest
    {
        /// <summary>The file to open, on the machine the server runs on. A file that is open already is closed first.</summary>
        [JsonPropertyName("path")]
        public string? Path { get; set; }

        /// <summary>True: lines are added to the end of the file. Left out or false: the file is emptied first.</summary>
        [JsonPropertyName("append")]
        public bool? Append { get; set; }

        /// <summary>True: close the file that is open. Not together with <see cref="Path"/>.</summary>
        [JsonPropertyName("close")]
        public bool? Close { get; set; }
    }
}
