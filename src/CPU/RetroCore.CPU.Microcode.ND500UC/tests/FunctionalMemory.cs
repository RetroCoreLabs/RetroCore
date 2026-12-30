//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Makes the memory the comparison processor (the ND-500 processor that runs instruction by
    /// instruction) runs on: a bus with nothing but RAM on it, from address 0.
    /// </summary>
    internal static class FunctionalMemory
    {
        /// <summary>A bus with RAM from address 0.</summary>
        /// <param name="bytes">Size of the RAM.</param>
        /// <returns>The bus.</returns>
        internal static RetroCore.SystemBus.SystemBus Create(uint bytes) =>
            new MachineBuilder().Memory().Ram(0, bytes - 1, "RAM").Build();
    }
}
