//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.Base;

namespace RetroCore.Debugger.Dap.Parity.Tests.Fakes
{
    /// <summary>Minimal <see cref="CpuBase"/> subclass for end-to-end tests — exposes the protected helpers.</summary>
    public sealed class FakeCpu : CpuBase
    {
        public FakeCpu(ISystemBus bus) : base(bus) { }

        /// <summary>Public façade over <see cref="CpuBase.EnterStopMode"/> so tests can trigger the event.</summary>
        public void TriggerStopMode(StopMode mode, string reason, uint faultingPc = 0)
        {
            EnterStopMode(mode, reason, faultingPc);
        }
    }
}
