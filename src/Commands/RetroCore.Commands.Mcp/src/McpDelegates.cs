//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text.Json;
using RetroCore.Commands.Mcp.Protocol;

namespace RetroCore.Commands.Mcp
{
    /// <summary>
    /// Handles one <c>tools/call</c> invocation for a registered
    /// <see cref="McpTool"/>. The <paramref name="arguments"/> element is the
    /// raw JSON <c>arguments</c> object the client supplied (its
    /// <see cref="JsonValueKind"/> is <see cref="JsonValueKind.Object"/>, or
    /// <see cref="JsonValueKind.Undefined"/> when the client sent none).
    /// </summary>
    /// <param name="arguments">The tool's JSON arguments object.</param>
    /// <returns>The text result returned to the model.</returns>
    public delegate McpToolResult McpToolHandler(JsonElement arguments);

    /// <summary>
    /// Marshals <paramref name="action"/> onto the host's machine/UI thread and
    /// blocks until it completes. A Cli host whose commands mutate machine
    /// state from a single thread supplies one of these so MCP calls (which
    /// arrive on a socket thread) do not race the per-frame machine tick. A
    /// host with no distinguished thread may simply invoke inline.
    /// </summary>
    /// <param name="action">The work to run on the host thread.</param>
    public delegate void McpThreadMarshaller(McpMarshalledAction action);

    /// <summary>A unit of work marshalled onto the host thread by <see cref="McpThreadMarshaller"/>.</summary>
    public delegate void McpMarshalledAction();

    /// <summary>
    /// Returns the most recent CLI output / scrollback as plain text, newest
    /// last. Supplied by the host because the scrollback buffer lives in the
    /// host UI layer (this package does not depend on it). Backs the
    /// <c>cli_output</c> tool.
    /// </summary>
    /// <param name="maxLines">Maximum number of trailing lines to return.</param>
    /// <returns>The trailing scrollback text, newline-separated.</returns>
    public delegate string McpOutputReader(int maxLines);
}
