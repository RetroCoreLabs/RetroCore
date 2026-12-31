//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Server.Hosting;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Lets a debugger's requests take turns with an <see cref="EmulationEngine"/>.
    /// </summary>
    public sealed class EngineDapHost : IDapMachineHost
    {
        private readonly EmulationEngine _engine;

        /// <summary>
        /// Initializes a new instance of the <see cref="EngineDapHost"/> class.
        /// </summary>
        /// <param name="engine">
        /// The engine that runs the machine.
        /// </param>
        public EngineDapHost(EmulationEngine engine)
        {
            _engine = engine;
        }

        /// <inheritdoc/>
        public bool IsRunning => _engine.AutoRun;

        /// <inheritdoc/>
        public void SetRunning(bool run) => _engine.SetAutoRun(run);

        /// <inheritdoc/>
        public void RunBetweenSlices(DapMachineWork work) => _engine.Invoke(() => work());
    }
}
