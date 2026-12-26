// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// MC68000 effective address calculation cycle costs.
    /// From the M68000 Programmer's Reference Manual, Table 8-4.
    /// These represent the additional cycles for each addressing mode
    /// beyond the instruction's base execution time.
    ///
    /// Values are in full clock cycles (not half-cycles).
    /// </summary>
    internal static class EACycles
    {
        // Byte/Word EA access cycles indexed by (mode * 8 + reg)
        // Mode 0-6 use only the mode index (reg doesn't matter)
        // Mode 7 (Extended) uses the reg field to select sub-mode
        private static readonly int[] CyclesBW =
        {
            // Mode 0: Dn — 0 cycles
            0, 0, 0, 0, 0, 0, 0, 0,
            // Mode 1: An — 0 cycles
            0, 0, 0, 0, 0, 0, 0, 0,
            // Mode 2: (An) — 4 cycles
            4, 4, 4, 4, 4, 4, 4, 4,
            // Mode 3: (An)+ — 4 cycles
            4, 4, 4, 4, 4, 4, 4, 4,
            // Mode 4: -(An) — 6 cycles
            6, 6, 6, 6, 6, 6, 6, 6,
            // Mode 5: (d16,An) — 8 cycles
            8, 8, 8, 8, 8, 8, 8, 8,
            // Mode 6: (d8,An,Xn) — 10 cycles
            10, 10, 10, 10, 10, 10, 10, 10,
            // Mode 7: Extended — varies by register
            8,   // reg 0: (xxx).W — 8 cycles
            12,  // reg 1: (xxx).L — 12 cycles
            8,   // reg 2: (d16,PC) — 8 cycles
            10,  // reg 3: (d8,PC,Xn) — 10 cycles
            4,   // reg 4: #imm — 4 cycles
            0,   // reg 5: reserved
            0,   // reg 6: reserved
            0,   // reg 7: reserved
        };

        // Long EA access cycles indexed by (mode * 8 + reg)
        private static readonly int[] CyclesL =
        {
            // Mode 0: Dn — 0 cycles
            0, 0, 0, 0, 0, 0, 0, 0,
            // Mode 1: An — 0 cycles
            0, 0, 0, 0, 0, 0, 0, 0,
            // Mode 2: (An) — 8 cycles
            8, 8, 8, 8, 8, 8, 8, 8,
            // Mode 3: (An)+ — 8 cycles
            8, 8, 8, 8, 8, 8, 8, 8,
            // Mode 4: -(An) — 10 cycles
            10, 10, 10, 10, 10, 10, 10, 10,
            // Mode 5: (d16,An) — 12 cycles
            12, 12, 12, 12, 12, 12, 12, 12,
            // Mode 6: (d8,An,Xn) — 14 cycles
            14, 14, 14, 14, 14, 14, 14, 14,
            // Mode 7: Extended — varies by register
            12,  // reg 0: (xxx).W — 12 cycles
            16,  // reg 1: (xxx).L — 16 cycles
            12,  // reg 2: (d16,PC) — 12 cycles
            14,  // reg 3: (d8,PC,Xn) — 14 cycles
            8,   // reg 4: #imm — 8 cycles
            0,   // reg 5: reserved
            0,   // reg 6: reserved
            0,   // reg 7: reserved
        };

        /// <summary>
        /// Get the EA access cycle cost for a given addressing mode, register, and size.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int GetCycles(AddressingMode mode, int reg, OperationSize size)
        {
            int index = ((int)mode << 3) | (reg & 7);
            return size == OperationSize.Long ? CyclesL[index] : CyclesBW[index];
        }

        /// <summary>
        /// Get the EA access cycle cost for a given addressing mode, register, and size.
        /// Adds the cost directly to cpu.Cycles.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void Add(ref CpuState cpu, AddressingMode mode, int reg, OperationSize size)
        {
            int index = ((int)mode << 3) | (reg & 7);
            cpu.Cycles += size == OperationSize.Long ? CyclesL[index] : CyclesBW[index];
        }
    }
}
