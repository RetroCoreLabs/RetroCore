//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared check for machine tests. A test project takes it in with a Compile line in its project file.

#nullable enable

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Counts the pictures a machine makes in its own time.
    /// </summary>
    internal static class PictureRateCheck
    {
        private const int Seconds = 5;

        /// <summary>Runs a machine at full speed for five of its seconds.</summary>
        /// <param name="machine">A new machine with a CPU that counts cycles.</param>
        /// <param name="display">The chip that says when a picture is done.</param>
        /// <returns>The pictures in a second.</returns>
        public static double PicturesPerSecond(MachineBase machine, IDisplayChip display)
        {
            machine.Cpu.TurboMode = true;
            int pictures = 0;
            display.PictureDone += () => pictures++;
            long start = machine.Cpu.TotalCycles;
            while (machine.Cpu.TotalCycles - start < (long)machine.CpuClockHz * Seconds) machine.Run(1000);
            return (double)pictures / Seconds;
        }
    }
}
