//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// One run held by the decoded-run cache (<see cref="CpuRiscV.GetHottestDecodedRuns"/>).
    /// </summary>
    public readonly struct DecodedRunInfo
    {
        /// <summary>
        /// Physical address of the run's first instruction.
        /// </summary>
        public readonly uint PhysicalAddress;

        /// <summary>
        /// Times the run was entered since it was decoded (saturates at <see cref="uint.MaxValue"/>).
        /// </summary>
        public readonly uint Entries;

        /// <summary>
        /// Instructions in the run.
        /// </summary>
        public readonly int Instructions;

        /// <summary>
        /// Bytes the run's instructions take in memory.
        /// </summary>
        public readonly int Bytes;

        /// <summary>
        /// Makes the description of one run.
        /// </summary>
        /// <param name="physicalAddress">Physical address of the first instruction.</param>
        /// <param name="entries">Times the run was entered.</param>
        /// <param name="instructions">Instructions in the run.</param>
        /// <param name="bytes">Bytes the instructions take.</param>
        public DecodedRunInfo(uint physicalAddress, uint entries, int instructions, int bytes)
        {
            PhysicalAddress = physicalAddress;
            Entries = entries;
            Instructions = instructions;
            Bytes = bytes;
        }
    }
}
