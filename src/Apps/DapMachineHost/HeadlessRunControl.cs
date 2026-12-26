//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Tools.DapMachineHost
{
    /// <summary>
    /// <see cref="IMachineRunControl"/> backed by a <c>volatile bool</c>.
    /// The background CPU-loop thread reads this on every frame; the
    /// DAP session's <c>RunRequested</c>/<c>PauseRequested</c> events
    /// write it. No locks — a single boolean read is cheap and never tears.
    /// </summary>
    /// <remarks>
    /// Defaults to <see langword="true"/> so a machine attached without
    /// <c>--dap --wait</c> starts ticking immediately. The DapDebugSession's
    /// <c>PauseRequested</c> handler flips this to <see langword="false"/>
    /// when <c>WaitForClient</c> is in effect, before <c>machine.create</c>'s
    /// Attach completes.
    /// <para>
    /// Note: <c>CliIntegrationBootstrap</c> currently pre-registers
    /// <c>MachineCommandModule</c> with the 2-arg ctor (no
    /// <see cref="IMachineRunControl"/>), so the CLI's <c>machine.run</c> /
    /// <c>machine.pause</c> / <c>machine.create</c> cannot toggle this
    /// instance. External control therefore flows through the DAP delegate
    /// events (<c>RunRequested</c> / <c>PauseRequested</c>). Follow-up:
    /// extend the bootstrap to use the 3-arg <c>MachineCommandModule</c>
    /// ctor when an <c>IMachineRunControl</c> is available in
    /// <c>ExtraServices</c>; that would also benefit retrocore-cli.
    /// </para>
    /// </remarks>
    internal sealed class HeadlessRunControl : IMachineRunControl
    {
        private volatile bool _autoRun = true;

        /// <summary><see langword="true"/> when the CPU loop should be ticking.</summary>
        public bool IsAutoRunning => _autoRun;

        /// <summary>Toggle the auto-tick gate. Safe to call from any thread.</summary>
        public void SetAutoRun(bool enabled) => _autoRun = enabled;
    }
}
