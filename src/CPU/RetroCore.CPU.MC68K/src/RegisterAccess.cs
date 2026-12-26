// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Register access helpers using unsafe Span trick for indexed register access.
    /// D0-D7 are contiguous fields; Span over them enables O(1) indexed access.
    /// A0-A6 are contiguous fields; A7 resolves to USP/SSP/MSP based on supervisor mode.
    /// </summary>
    public static class RegisterAccess
    {
        // Size increment table: Byte=1, Word=2, Long=4
        // For A7 byte operations, always adjust by 2 (word alignment)
        private static readonly int[] SizeIncrements = { 1, 2, 4 };

        /// <summary>
        /// Read a data register (0-7) by index.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadD(ref CpuState cpu, int reg)
        {
            return Unsafe.Add(ref cpu.D0, reg);
        }

        /// <summary>
        /// Write a data register (0-7) by index, respecting operation size.
        /// Byte writes only affect bits 0-7, word writes only affect bits 0-15.
        /// Long writes replace the full 32 bits.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteD(ref CpuState cpu, int reg, uint value, OperationSize size)
        {
            ref uint d = ref Unsafe.Add(ref cpu.D0, reg);
            switch (size)
            {
                case OperationSize.Byte:
                    d = (d & 0xFFFFFF00) | (value & 0xFF);
                    break;
                case OperationSize.Word:
                    d = (d & 0xFFFF0000) | (value & 0xFFFF);
                    break;
                case OperationSize.Long:
                    d = value;
                    break;
            }
        }

        /// <summary>
        /// Read an address register (0-7) by index.
        /// Register 7 is resolved to USP/SSP/MSP based on supervisor mode.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadA(ref CpuState cpu, int reg)
        {
            if (reg < 7)
                return Unsafe.Add(ref cpu.A0, reg);

            // A7: user → USP, supervisor → ISP (SSP) or MSP based on M flag (68020+)
            if (cpu.SupervisorFlag == 0)
                return cpu.USP;
            if (cpu.Is020Plus != 0 && cpu.MasterFlag != 0)
                return cpu.MSP;
            return cpu.SSP;
        }

        /// <summary>
        /// Write an address register (0-7) by index.
        /// Always writes full 32 bits (address registers don't do byte/word partial writes).
        /// Register 7 is resolved to USP/SSP/MSP based on supervisor mode.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteA(ref CpuState cpu, int reg, uint value)
        {
            if (reg < 7)
            {
                Unsafe.Add(ref cpu.A0, reg) = value;
                return;
            }

            // A7: user → USP, supervisor → ISP (SSP) or MSP based on M flag (68020+)
            if (cpu.SupervisorFlag == 0)
                cpu.USP = value;
            else if (cpu.Is020Plus != 0 && cpu.MasterFlag != 0)
                cpu.MSP = value;
            else
                cpu.SSP = value;
        }

        /// <summary>
        /// Get A7 value with explicit supervisor state (used during SR transitions).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint GetA7(ref CpuState cpu, bool isSupervisor)
        {
            if (!isSupervisor)
                return cpu.USP;
            if (cpu.Is020Plus != 0 && cpu.MasterFlag != 0)
                return cpu.MSP;
            return cpu.SSP;
        }

        /// <summary>
        /// Post-increment an address register by the operation size.
        /// A7 byte operations always increment by 2 (word alignment).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void IncA(ref CpuState cpu, int reg, OperationSize size)
        {
            int increment = SizeIncrements[(int)size];

            // A7 byte-size operations always adjust by 2 for word alignment
            if (reg == 7 && size == OperationSize.Byte)
                increment = 2;

            if (reg < 7)
            {
                Unsafe.Add(ref cpu.A0, reg) += (uint)increment;
            }
            else if (cpu.SupervisorFlag == 0)
            {
                cpu.USP += (uint)increment;
            }
            else if (cpu.Is020Plus != 0 && cpu.MasterFlag != 0)
            {
                cpu.MSP += (uint)increment;
            }
            else
            {
                cpu.SSP += (uint)increment;
            }
        }

        /// <summary>
        /// Pre-decrement an address register by the operation size.
        /// A7 byte operations always decrement by 2 (word alignment).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void DecA(ref CpuState cpu, int reg, OperationSize size)
        {
            int decrement = SizeIncrements[(int)size];

            // A7 byte-size operations always adjust by 2 for word alignment
            if (reg == 7 && size == OperationSize.Byte)
                decrement = 2;

            if (reg < 7)
            {
                Unsafe.Add(ref cpu.A0, reg) -= (uint)decrement;
            }
            else if (cpu.SupervisorFlag == 0)
            {
                cpu.USP -= (uint)decrement;
            }
            else if (cpu.Is020Plus != 0 && cpu.MasterFlag != 0)
            {
                cpu.MSP -= (uint)decrement;
            }
            else
            {
                cpu.SSP -= (uint)decrement;
            }
        }
    }
}
