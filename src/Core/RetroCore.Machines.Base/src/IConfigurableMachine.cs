//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Contract implemented by a machine that accepts post-construction
    /// configuration from command-line arguments — used by the generic
    /// <c>machinerun</c> tool to forward machine-specific switches
    /// (<c>--disk 0=foo.dsk</c>, <c>--com ZORK.COM</c>, etc.) without the
    /// runner needing to know the machine's flags.
    /// </summary>
    public interface IConfigurableMachine
    {
        /// <summary>Apply command-line arguments. The runner passes every arg the user supplied after the machine-DLL path. Throw on parse errors — the runner reports them and exits with a non-zero status.</summary>
        void ConfigureFromArgs(string[] args);
    }
}
