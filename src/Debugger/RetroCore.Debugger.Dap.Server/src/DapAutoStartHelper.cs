//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;

namespace RetroCore.Debugger.Dap.Server
{
    /// <summary>
    /// Single entry point for "bind the DAP TCP listener at process startup"
    /// shared by every runner. The CLI's <c>dap.start</c> command and the
    /// command-line <c>--dap</c> flag on retrocore-cli both route through here
    /// so the listener is bound identically regardless of how it was
    /// requested.
    /// </summary>
    public static class DapAutoStartHelper
    {
        /// <summary>Default DAP TCP port — matches nd100x and the libdap reference implementation.</summary>
        public const int DefaultPort = 4711;

        /// <summary>
        /// Bind <paramref name="session"/>'s TCP listener on
        /// <paramref name="port"/> and configure wait-for-client semantics
        /// before any client connects. Idempotent: a second call with the
        /// listener already bound is a no-op.
        /// </summary>
        /// <param name="session">DAP session to bind to.</param>
        /// <param name="port">TCP port. <c>0</c> lets the OS pick — read <see cref="DapDebugSession.TcpPort"/> afterwards.</param>
        /// <param name="waitForClient">When <see langword="true"/>, the session holds the CPU at entry on attach and emits <c>stopped/entry</c> in response to the first DAP <c>launch</c> / <c>attach</c> request. Mirrors nd100x's <c>--debugger</c> + <c>stopAtEntry</c> flow.</param>
        /// <param name="bindAddress">Network interface to bind. <see langword="null"/> = loopback (127.0.0.1, default; same-machine only). <see cref="IPAddress.Any"/> = all interfaces (reachable from WSL / LAN — see <see cref="DapDebugSession.StartTcp"/> for the security note).</param>
        public static void Start(DapDebugSession session, int port, bool waitForClient, IPAddress? bindAddress = null)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            session.WaitForClient = waitForClient;
            if (session.TcpPort == 0)
            {
                session.StartTcp(port, bindAddress);
            }
        }
    }
}
