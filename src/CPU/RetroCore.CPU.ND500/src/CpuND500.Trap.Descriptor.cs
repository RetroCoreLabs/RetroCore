//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 Descriptor Range Trap Handler
    /// </summary>
    public partial class CpuND500
    {
        /// <summary>
        /// Raise Descriptor Range trap (Ignorable)
        /// Triggered when descriptor array bounds check fails
        /// Reference: instructions.md - "Illegal indexing is trapped as a Descriptor Range error (DR)"
        /// </summary>
        /// <param name="pc">Program counter where trap occurred</param>
        /// <param name="descriptorAddr">Address of 8-byte descriptor</param>
        /// <param name="indexRegister">Index register number (1-4 for I1-I4)</param>
        /// <param name="indexValue">Actual index value that failed bounds check</param>
        /// <param name="arrayLength">Array length from descriptor</param>
        public void TrapDescriptorRange(uint pc, uint descriptorAddr, byte indexRegister, uint indexValue, uint arrayLength)
        {
            string description = $"Descriptor range error: I{indexRegister}={indexValue} out of bounds [0, {arrayLength}) at descriptor@0x{descriptorAddr:X8}";
            RaiseTrap(TrapCondition.DR, pc, descriptorAddr, description);
        }
    }
}
