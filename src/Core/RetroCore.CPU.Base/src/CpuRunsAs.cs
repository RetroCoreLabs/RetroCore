//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// What a CPU does with the options it was given.
    /// </summary>
    /// <param name="Timing">
    /// How it counts its clocks. Never <see cref="CpuTiming.Automatic"/>.
    /// </param>
    /// <param name="Jit">
    /// What its JIT does now.
    /// </param>
    /// <param name="Why">
    /// One sentence when something that was asked for does not run, else empty.
    /// </param>
    public readonly record struct CpuRunsAs(CpuTiming Timing, CpuJitState Jit, string Why);
}
