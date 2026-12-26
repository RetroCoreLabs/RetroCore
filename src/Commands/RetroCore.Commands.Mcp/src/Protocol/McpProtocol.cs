//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Mcp.Protocol
{
    /// <summary>
    /// Wire-level constants for the Model Context Protocol (MCP) and its
    /// underlying JSON-RPC 2.0 envelope. Centralised here so the transport,
    /// the server, and any test harness all agree on method names, version
    /// strings, and error codes.
    /// </summary>
    public static class McpProtocol
    {
        /// <summary>JSON-RPC version string carried in every envelope.</summary>
        public const string JsonRpcVersion = "2.0";

        /// <summary>
        /// MCP protocol revision this server defaults to when a client does
        /// not request a specific one in its <c>initialize</c> call. The
        /// server echoes the client's requested version when present.
        /// </summary>
        public const string DefaultProtocolVersion = "2024-11-05";

        // ── MCP method names ──────────────────────────────────────────────

        /// <summary>Handshake request — negotiates protocol version + capabilities.</summary>
        public const string MethodInitialize = "initialize";

        /// <summary>Notification the client sends once initialisation completes.</summary>
        public const string MethodInitialized = "notifications/initialized";

        /// <summary>Lists the tools the server exposes.</summary>
        public const string MethodToolsList = "tools/list";

        /// <summary>Invokes one tool by name with an arguments object.</summary>
        public const string MethodToolsCall = "tools/call";

        /// <summary>Liveness check — returns an empty result.</summary>
        public const string MethodPing = "ping";

        // ── JSON-RPC error codes (subset we emit) ─────────────────────────

        /// <summary>Invalid JSON was received by the server.</summary>
        public const int ErrorParse = -32700;

        /// <summary>The JSON sent is not a valid Request object.</summary>
        public const int ErrorInvalidRequest = -32600;

        /// <summary>The method does not exist / is not available.</summary>
        public const int ErrorMethodNotFound = -32601;

        /// <summary>Invalid method parameters.</summary>
        public const int ErrorInvalidParams = -32602;

        /// <summary>Internal JSON-RPC error (handler threw, etc.).</summary>
        public const int ErrorInternal = -32603;
    }
}
