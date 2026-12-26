//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;

namespace RetroCore.Debugger.Dap.Server.Tests.Fakes
{
    /// <summary>Minimal <see cref="MachineBase"/> subclass used by end-to-end tests.</summary>
    internal sealed class FakeMachine : MachineBase
    {
        public FakeMachine(ISystemBus bus, CpuBase cpu) : base(bus, cpu) { }

        /// <inheritdoc/>
        public override void Reset()
        {
            Cpu.Reset();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => 0;
    }
}
