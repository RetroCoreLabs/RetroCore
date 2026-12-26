//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Mcp
{
    /// <summary>
    /// One tool the <see cref="McpServer"/> advertises via <c>tools/list</c>
    /// and dispatches via <c>tools/call</c>. Immutable after construction;
    /// the registry is built once before the server starts and read-only
    /// thereafter, so no locking is needed on the hot path.
    /// </summary>
    public sealed class McpTool
    {
        /// <summary>Unique tool name (the key the client passes to <c>tools/call</c>).</summary>
        public string Name { get; }

        /// <summary>Human/model-readable description of what the tool does.</summary>
        public string Description { get; }

        /// <summary>
        /// JSON Schema for the tool's arguments, as a raw JSON object string
        /// (for example <c>{"type":"object","properties":{...}}</c>). Written
        /// verbatim into the <c>inputSchema</c> field of <c>tools/list</c>.
        /// </summary>
        public string InputSchemaJson { get; }

        /// <summary>Handler invoked when the client calls this tool.</summary>
        public McpToolHandler Handler { get; }

        /// <summary>Construct a tool descriptor.</summary>
        /// <param name="name">Unique tool name.</param>
        /// <param name="description">Model-readable description.</param>
        /// <param name="inputSchemaJson">Raw JSON-object schema string for the arguments.</param>
        /// <param name="handler">Invocation handler.</param>
        /// <exception cref="ArgumentException">When <paramref name="name"/> is null/empty.</exception>
        /// <exception cref="ArgumentNullException">When <paramref name="handler"/> is null.</exception>
        public McpTool(string name, string description, string inputSchemaJson, McpToolHandler handler)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("Tool name is required", nameof(name));
            Name = name;
            Description = description ?? string.Empty;
            // An object schema with no properties is the minimal valid default —
            // tools that take no arguments still need a schema for the client.
            InputSchemaJson = string.IsNullOrEmpty(inputSchemaJson)
                ? "{\"type\":\"object\",\"properties\":{}}"
                : inputSchemaJson;
            Handler = handler ?? throw new ArgumentNullException(nameof(handler));
        }
    }
}
