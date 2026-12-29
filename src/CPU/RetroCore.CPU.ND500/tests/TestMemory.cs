//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: TestMemory.cs
// PURPOSE: The memory of the ND-500 processor tests: a bus with nothing but RAM on it, from address 0.
// ============================================================================

using RetroCore.SystemBus;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>Makes the bus the ND-500 processor tests run on.</summary>
    internal static class TestMemory
    {
        /// <summary>A bus with RAM from address 0.</summary>
        /// <param name="bytes">Size of the RAM.</param>
        internal static RetroCore.SystemBus.SystemBus Create(uint bytes) =>
            new MachineBuilder().Memory().Ram(0, bytes - 1, "RAM").Build();
    }
}
