//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 DESC and ALT Prefix Handling
    ///
    /// DESC Prefix: Descriptor-based array bounds checking
    /// ALT Prefix: Alternative domain data access
    ///
    /// Reference: E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\ND500\spec\instructions.md
    /// </summary>
    public partial class CpuND500
    {
        /// <summary>
        /// Process DESC prefix: Descriptor array bounds checking
        ///
        /// DESC prefix uses an 8-byte descriptor for array access:
        /// - Bytes 0-3: Array length (max elements)
        /// - Bytes 4-7: Base address (element 0)
        /// - Index from I1-I4 register (specified by DescRegister)
        /// - Final address = base + (index * element_size)
        /// - Bounds check: if (index &lt; 0 || index &gt;= length) → DR trap
        ///
        /// Reference: instructions.md - "A descriptor is used for addressing arrays and strings"
        /// </summary>
        /// <param name="descriptorAddr">Address of 8-byte descriptor</param>
        /// <param name="descRegister">Index register number (1-4 for I1-I4)</param>
        /// <param name="elementSize">Size of array elements in bytes</param>
        /// <returns>Final computed address or 0 if trap occurred</returns>
        private uint ProcessDESCPrefix(uint descriptorAddr, byte descRegister, byte elementSize)
        {
            // Read descriptor: [length:4][base:4] (big-endian)
            uint arrayLength = ReadUInt32BE(descriptorAddr + 0);
            uint baseAddress = ReadUInt32BE(descriptorAddr + 4);

            // Get index value from specified index register (I1-I4)
            uint indexValue = descRegister switch
            {
                1 => regs.I1,
                2 => regs.I2,
                3 => regs.I3,
                4 => regs.I4,
                _ => 0u
            };

            // Bounds check: index must be in range [0, length)
            // Negative index check: cast to int to detect negative values
            if ((int)indexValue < 0 || indexValue >= arrayLength)
            {
                // Descriptor Range (DR) trap condition
                TrapDescriptorRange(regs.PC, descriptorAddr, descRegister, indexValue, arrayLength);
                return 0;  // Trap triggered, return zero address
            }

            // Calculate final address: base + (index * element_size)
            uint finalAddress = baseAddress + (indexValue * elementSize);

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] DESC: descriptor@0x{descriptorAddr:X8} I{descRegister}={indexValue} len={arrayLength} -> 0x{finalAddress:X8}",
                    Logger.LogLevel.CPU);
            }

            return finalAddress;
        }

        /// <summary>
        /// Process ALT prefix: Alternative domain data access
        ///
        /// ALT prefix causes data access to use CAD (Current Alternative Domain)
        /// instead of CED (Current Executing Domain).
        ///
        /// From spec: "Instructions will always be fetched from CED, but data will be
        /// taken from CAD when the address code prefix ALT is used."
        ///
        /// Purpose: Allows called routines to access data from the calling domain.
        ///
        /// Reference: instructions.md line 333
        /// </summary>
        /// <param name="address">Virtual address to access</param>
        /// <returns>Address (translation handled by MMU if enabled)</returns>
        private uint ProcessALTPrefix(uint address)
        {
            byte cedDomain = (byte)regs.CED;
            byte cadDomain = (byte)regs.CAD;

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] ALT access: Using CAD domain {cadDomain} instead of CED {cedDomain} @0x{address:X8}",
                    Logger.LogLevel.CPU);
            }

            // If MMU enabled and domains differ, the memory system will use CAD for translation
            // The actual translation happens in ReadMemory/WriteMemory via MMU
            // Here we just mark that ALT was used (for awareness/logging)

            // Note: Full implementation would temporarily swap CED with CAD during memory access
            // so that TranslateVirtualAddress uses CAD's PCB capabilities instead of CED's
            if ((programMMUEnabled || dataMMUEnabled) && cedDomain != cadDomain)
            {
                // Memory operations will check operand.Prefix for ALT flag
                // and use CAD domain's capabilities for translation
            }

            return address;
        }
    }
}
