//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// What is asked of a CPU. The same for every CPU package.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every CPU takes it as the last parameter of its constructor, and
    /// <see cref="CpuBase.Use(CpuOptions)"/> changes it later. It is a wish:
    /// <see cref="CpuBase.RunsAs"/> tells what the CPU makes of it.
    /// </para>
    /// <para>
    /// One rule for what a CPU does not have. When only the speed would change, it runs without it and says
    /// so in <see cref="CpuRunsAs.Why"/>. When the program would see the difference, it is an error.
    /// </para>
    /// </remarks>
    public sealed record CpuOptions
    {
        /// <summary>
        /// Gets the options of a CPU that was given none: everything automatic.
        /// </summary>
        public static CpuOptions Default { get; } = new CpuOptions();

        /// <summary>
        /// Gets how the CPU counts its clocks.
        /// </summary>
        public CpuTiming Timing { get; init; }

        /// <summary>
        /// Gets whether the CPU runs its program as code of this computer.
        /// </summary>
        public CpuJit Jit { get; init; }
    }
}
