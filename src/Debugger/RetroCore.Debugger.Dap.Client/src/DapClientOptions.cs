//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Client
{
    /// <summary>Tunable options for <see cref="DapClient"/>.</summary>
    public sealed class DapClientOptions
    {
        /// <summary>Default request timeout when none is supplied per-call.</summary>
        public int DefaultRequestTimeoutMs { get; set; } = 5000;

        /// <summary>
        /// Starting seq number — requests counts up from here. Independent of the
        /// server's seq counter per DAP spec.
        /// </summary>
        public int InitialSeq { get; set; } = 0;
    }
}
