//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Mcp.Transport
{
    /// <summary>
    /// Processes one inbound JSON-RPC line and returns the JSON-RPC response
    /// line, or <see langword="null"/> when the message was a notification
    /// (no response is written for notifications, per JSON-RPC 2.0). The
    /// returned string must not contain an embedded newline — the transport
    /// frames messages by appending a single <c>\n</c>.
    /// </summary>
    /// <param name="requestJson">The raw JSON-RPC request/notification text (no trailing newline).</param>
    /// <returns>The response JSON, or <see langword="null"/> for notifications.</returns>
    public delegate string? McpMessageHandler(string requestJson);
}
