//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Mcp.Protocol
{
    /// <summary>
    /// Outcome of one <c>tools/call</c> invocation. The server serialises this
    /// into the MCP <c>content</c> array (a single text block) and the
    /// <c>isError</c> flag. Kept deliberately small — MCP supports richer
    /// content types, but the CLI bridge only ever produces text.
    /// </summary>
    public readonly struct McpToolResult
    {
        /// <summary>Text payload returned to the LLM as a single text content block.</summary>
        public string Text { get; }

        /// <summary>
        /// <see langword="true"/> when the tool failed. MCP still delivers the
        /// <see cref="Text"/> to the model (so it can read the error), but
        /// flags the call as an error rather than a normal result.
        /// </summary>
        public bool IsError { get; }

        /// <summary>Construct a result.</summary>
        /// <param name="text">Text payload (never <see langword="null"/>; coerced to empty).</param>
        /// <param name="isError">Whether the call is an error.</param>
        public McpToolResult(string text, bool isError)
        {
            Text = text ?? string.Empty;
            IsError = isError;
        }

        /// <summary>Build a successful text result.</summary>
        /// <param name="text">Text payload.</param>
        /// <returns>A non-error <see cref="McpToolResult"/>.</returns>
        public static McpToolResult Ok(string text) => new McpToolResult(text, false);

        /// <summary>Build an error text result.</summary>
        /// <param name="text">Error message delivered to the model.</param>
        /// <returns>An error <see cref="McpToolResult"/>.</returns>
        public static McpToolResult Error(string text) => new McpToolResult(text, true);
    }
}
