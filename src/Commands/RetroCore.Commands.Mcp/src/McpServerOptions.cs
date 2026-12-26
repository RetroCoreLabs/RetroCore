//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Mcp
{
    /// <summary>
    /// Construction options for <see cref="McpServer"/>. The server reports
    /// <see cref="ServerName"/> / <see cref="ServerVersion"/> back to the client
    /// in the <c>initialize</c> handshake's <c>serverInfo</c> block.
    /// </summary>
    public sealed class McpServerOptions
    {
        /// <summary>Server name advertised to clients. Defaults to "RetroCore.Commands.Mcp".</summary>
        public string ServerName { get; init; } = "RetroCore.Commands.Mcp";

        /// <summary>Server version advertised to clients. Defaults to "1.0.0".</summary>
        public string ServerVersion { get; init; } = "1.0.0";

        /// <summary>
        /// Optional human-readable instructions returned in the
        /// <c>initialize</c> result, hinting the LLM at how to use the tools.
        /// When null/empty the field is omitted.
        /// </summary>
        public string? Instructions { get; init; }
    }
}
