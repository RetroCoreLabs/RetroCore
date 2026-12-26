//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Protocol.Constants
{
    /// <summary>
    /// Static DAP protocol metadata.
    /// </summary>
    public static class DapProtocolVersion
    {
        /// <summary>
        /// Default TCP port — matches the existing <c>Emulated.DAP</c> default and
        /// the <c>libdap</c> mock server, so VS Code launch configs keep working
        /// unchanged when switching from the legacy module to the NuGet server.
        /// </summary>
        public const int DefaultTcpPort = 4712;

        /// <summary>Textual protocol version advertised in the <c>initialize</c> handshake.</summary>
        public const string Version = "1.0";
    }
}
