//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;

namespace RetroCore.Machines.ND500
{
    /// <summary>
    /// A machine with one or more ND-500 or ND-5000 processors that the <c>nd500.*</c> commands
    /// can look at: the ND-100 with processors behind its cards, and the stand-alone ND-500.
    /// </summary>
    public interface INd500ProcessorHost
    {
        /// <summary>
        /// Whether the operating system runs on another computer, the ND-100, and decides what the
        /// processors run. Commands that load or switch programs are refused then.
        /// </summary>
        bool ProcessorsBelongToGuestSystem { get; }

        /// <summary>Finds a processor by its number.</summary>
        /// <param name="number">Processor number, 1 to 4.</param>
        /// <returns>The processor, or null when the machine has none with that number.</returns>
        CpuND500? FindNd500Processor(int number);
    }
}
