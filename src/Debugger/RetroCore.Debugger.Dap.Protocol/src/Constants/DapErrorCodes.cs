//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Protocol.Constants
{
    /// <summary>
    /// DAP error codes. The negative codes (-32700..-32603) mirror the JSON-RPC 2.0
    /// base protocol; positive codes (1001+) are DAP-specific. <c>libdap</c> parity
    /// adds <see cref="UnknownError"/> and <see cref="NotActive"/>.
    /// </summary>
    public static class DapErrorCodes
    {
        // ── JSON-RPC 2.0 base ─────────────────────────────────────────────

        /// <summary>Invalid JSON was received.</summary>
        public const int ParseError = -32700;

        /// <summary>Request object is missing required fields or has invalid types.</summary>
        public const int InvalidRequest = -32600;

        /// <summary>Command is not recognised.</summary>
        public const int MethodNotFound = -32601;

        /// <summary>Arguments object is invalid for the requested command.</summary>
        public const int InvalidParams = -32602;

        /// <summary>Unexpected server-side failure.</summary>
        public const int InternalError = -32603;

        // ── DAP-specific ──────────────────────────────────────────────────

        /// <summary>A request that requires the debuggee to be stopped was sent while running.</summary>
        public const int NotStopped = 1001;

        /// <summary>Referenced thread id does not exist.</summary>
        public const int InvalidThreadId = 1002;

        /// <summary>Referenced stack-frame id does not exist.</summary>
        public const int InvalidFrameId = 1003;

        /// <summary>Command is a valid DAP command but the adapter has no handler.</summary>
        public const int UnknownCommand = 1004;

        /// <summary>Adapter explicitly does not support the requested capability.</summary>
        public const int NotSupported = 1005;

        /// <summary>Request handler timed out.</summary>
        public const int Timeout = 1006;

        /// <summary>
        /// Unspecified internal error — matches <c>libdap</c>'s generic catch-all.
        /// Prefer <see cref="InternalError"/> for JSON-RPC-level failures; reserve
        /// this for DAP-layer failures that don't fit a more specific code.
        /// </summary>
        public const int UnknownError = 1007;

        /// <summary>No active debug session (request arrived before <c>launch</c>/<c>attach</c> or after <c>disconnect</c>).</summary>
        public const int NotActive = 1008;
    }
}
