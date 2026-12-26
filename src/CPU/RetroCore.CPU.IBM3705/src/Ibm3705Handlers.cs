//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.IBM3705
{
    /// <summary>The 51 instructions (GC30-3004-6 chapter 4). Page numbers at each are of that manual.</summary>
    internal static partial class Ibm3705Handlers
    {
        /// <summary>A code that is no instruction.</summary>
        internal static void OpInvalid(Ibm3705Cpu cpu, uint op) => cpu.InvalidOperation();

        /// <summary>Branch address: next instruction plus or minus T halfwords, bit 15 the sign (page 4-6).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint Displace(uint next, uint halfwords, uint op) => (op & 1) == 0 ? next + (2 * halfwords) : next - (2 * halfwords);

        /// <summary>The M field of BB: instruction bits 2, 3 and 8 (SY27-0107-6 page 6-630).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint BitOf(uint op) => ((op >> 11) & 6) | ((op >> 7) & 1);

        /// <summary>The odd register of a byte operand: bits 5-6 with a one added.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Odd(uint op) => ((op >> 8) & 6) | 1;

        /// <summary>The odd register of the R2 field of a byte instruction: bits 1-2.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Odd2(uint op) => ((op >> 12) & 6) | 1;

        /// <summary>R, or R1: bits 5-7.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Wide(uint op) => (op >> 8) & 7;

        /// <summary>B, or R2: bits 1-3.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Left(uint op) => (op >> 12) & 7;

        /// <summary>Whether N (bit 7) selects byte 1.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ByteOne(uint op) => (op & 0x0100) != 0;

        /// <summary>The byte R(N).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint GetByte(Ibm3705Cpu cpu, uint op)
        {
            uint value = cpu.GetReg(Odd(op));
            return (ByteOne(op) ? value : value >> 8) & 0xFF;
        }

        /// <summary>The byte R2(N2).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint GetByte2(Ibm3705Cpu cpu, uint op)
        {
            uint value = cpu.GetReg(Odd2(op));
            return ((op & 0x1000) != 0 ? value : value >> 8) & 0xFF;
        }

        /// <summary>Put a byte into R(N); the other bytes stay.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetByte(Ibm3705Cpu cpu, uint op, uint value)
        {
            uint register = Odd(op);
            uint old = cpu.GetReg(register);
            cpu.SetReg(register, ByteOne(op) ? (old & ~0xFFu) | value : (old & ~0xFF00u) | (value << 8));
        }

        /// <summary>C when the result is not zero, Z when it is.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void NotZero(Ibm3705Cpu cpu, uint result) => cpu.SetCz(result != 0, result == 0);

        /// <summary>A logical byte result.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LogicalByte(Ibm3705Cpu cpu, uint op, uint result)
        {
            SetByte(cpu, op, result);
            NotZero(cpu, result);
        }

        /// <summary>IC and LCR: C when the byte has an even number of one bits (zero is even), Z when it is zero.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ParityLatches(Ibm3705Cpu cpu, uint value) => cpu.SetCz((BitOperations.PopCount(value) & 1) == 0, value == 0);

        /// <summary>
        /// Add a byte to R(N): with N=0 byte 0, with N=1 bytes 0 and 1. Byte X takes the carry but
        /// does not affect the latches (page 4-5); the carry is the one out of byte 0.
        /// </summary>
        private static void AddByte(Ibm3705Cpu cpu, uint op, uint operand)
        {
            uint register = Odd(op);
            uint old = cpu.GetReg(register);
            if (ByteOne(op))
            {
                cpu.SetReg(register, old + operand);
                uint sum = (old & 0xFFFF) + operand;
                cpu.SetCz(sum > 0xFFFF, (sum & 0xFFFF) == 0);
            }
            else
            {
                cpu.SetReg(register, old + (operand << 8));
                uint sum = ((old >> 8) & 0xFF) + operand;
                cpu.SetCz(sum > 0xFF, (sum & 0xFF) == 0);
            }
        }

        /// <summary>Subtract a byte from R(N), as <see cref="AddByte"/>; C when the result is less than zero.</summary>
        private static void SubtractByte(Ibm3705Cpu cpu, uint op, uint operand)
        {
            uint register = Odd(op);
            uint old = cpu.GetReg(register);
            if (ByteOne(op))
            {
                cpu.SetReg(register, old - operand);
                uint first = old & 0xFFFF;
                cpu.SetCz(first < operand, first == operand);
            }
            else
            {
                cpu.SetReg(register, old - (operand << 8));
                uint first = (old >> 8) & 0xFF;
                cpu.SetCz(first < operand, first == operand);
            }
        }

        /// <summary>The result of a whole-register instruction: register 0 is a branch and leaves the latches (page 4-7).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetWide(Ibm3705Cpu cpu, uint op, uint value, bool c, bool z)
        {
            uint register = Wide(op);
            cpu.SetReg(register, value);
            if (register != 0) cpu.SetCz(c, z);
        }

        /// <summary>The result of a halfword instruction: bytes 0 and 1; byte X stays.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetHalf(Ibm3705Cpu cpu, uint op, uint value, bool c, bool z)
        {
            uint register = Wide(op);
            cpu.SetReg(register, (cpu.GetReg(register) & ~0xFFFFu) | (value & 0xFFFF));
            if (register != 0) cpu.SetCz(c, z);
        }

        /// <summary>A halfword result with C for not zero.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LogicalHalf(Ibm3705Cpu cpu, uint op, uint value) => SetHalf(cpu, op, value, value != 0, value == 0);

        /// <summary>A whole-register result with C for not zero.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LogicalWide(Ibm3705Cpu cpu, uint op, uint value) => SetWide(cpu, op, value, value != 0, value == 0);

        /// <summary>Base of an RS instruction: the register, or a constant when B is 0 (page 4-4).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Base(Ibm3705Cpu cpu, uint op, uint direct)
        {
            uint register = Left(op);
            return register == 0 ? direct : cpu.GetReg(register);
        }
    }
}
