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

        /// <summary>
        /// A read of data as a program does it: the processor may add memory for it, and a refusal is
        /// a trap. (A look from the debugger, TryTranslateDataForInspection, does neither.)
        /// </summary>
        /// <param name="cpu">The processor.</param>
        /// <param name="virtualAddress">The address.</param>
        /// <param name="physical">Where it lies, or 0 when it is refused.</param>
        /// <returns>True when the address is there.</returns>
        public static bool ProgramReads(CpuND500 cpu, uint virtualAddress, out uint physical)
        {
            try
            {
                physical = cpu.TranslateVirtualAddress(virtualAddress, false, false);
            }
            catch (CPUException)
            {
                physical = 0;
            }

            return physical != 0;
        }
    }
}
