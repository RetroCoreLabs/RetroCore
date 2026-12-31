//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Server.Hosting;
using RetroCore.Hosting.Machines.Bootstrap;

namespace RetroCore.Tools.DapMachineHost
{
    /// <summary>
    /// Lets a debugger's requests take turns with this program's own loop.
    /// </summary>
    internal sealed class GateDapHost : IDapMachineHost
    {
        private readonly MachineGate _gate;
        private readonly HeadlessRunControl _runControl;

        /// <summary>
        /// Initializes a new instance of the <see cref="GateDapHost"/> class.
        /// </summary>
        /// <param name="gate">
        /// The gate the loop runs its slices in.
        /// </param>
        /// <param name="runControl">
        /// Whether the loop runs.
        /// </param>
        public GateDapHost(MachineGate gate, HeadlessRunControl runControl)
        {
            _gate = gate;
            _runControl = runControl;
        }

        /// <inheritdoc/>
        public bool IsRunning => _runControl.IsAutoRunning;

        /// <inheritdoc/>
        public void SetRunning(bool run) => _runControl.SetAutoRun(run);

        /// <inheritdoc/>
        public void RunBetweenSlices(DapMachineWork work) => _gate.Run(() => work());
    }
}
