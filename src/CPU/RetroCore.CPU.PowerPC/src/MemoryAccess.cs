// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Big-endian memory access for PowerPC.
/// All reads/writes go through ISystemBus.
/// </summary>
internal static class MemoryAccess
{
    /// <summary>
    /// Fetch the next 32-bit instruction word at PC, advance PC by 4.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint FetchInstruction(ref CpuState cpu)
    {
        uint addr = cpu.PC;
        cpu.PC += 4;
        return cpu.Bus.ReadMemory32(addr);
    }

    // ── Byte Access ────────────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadByte(ref CpuState cpu, uint address)
    {
        return cpu.Bus.ReadMemory(address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteByte(ref CpuState cpu, uint address, byte value)
    {
        cpu.Bus.WriteMemory(address, value);
    }

    // ── Halfword Access (16-bit, big-endian) ───────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort ReadHalf(ref CpuState cpu, uint address)
    {
        return cpu.Bus.ReadMemory16(address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteHalf(ref CpuState cpu, uint address, ushort value)
    {
        cpu.Bus.WriteMemory16(address, value);
    }

    // ── Word Access (32-bit, big-endian) ───────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ReadWord(ref CpuState cpu, uint address)
    {
        return cpu.Bus.ReadMemory32(address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteWord(ref CpuState cpu, uint address, uint value)
    {
        cpu.Bus.WriteMemory32(address, value);
    }

    // ── Byte-Reversed Access ───────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort ReadHalfReversed(ref CpuState cpu, uint address)
    {
        ushort val = cpu.Bus.ReadMemory16(address);
        return (ushort)((val >> 8) | (val << 8));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ReadWordReversed(ref CpuState cpu, uint address)
    {
        uint val = cpu.Bus.ReadMemory32(address);
        return ((val >> 24) & 0xFF) |
               ((val >> 8) & 0xFF00) |
               ((val << 8) & 0xFF0000) |
               ((val << 24) & 0xFF000000);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteHalfReversed(ref CpuState cpu, uint address, ushort value)
    {
        cpu.Bus.WriteMemory16(address, (ushort)((value >> 8) | (value << 8)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteWordReversed(ref CpuState cpu, uint address, uint value)
    {
        uint rev = ((value >> 24) & 0xFF) |
                   ((value >> 8) & 0xFF00) |
                   ((value << 8) & 0xFF0000) |
                   ((value << 24) & 0xFF000000);
        cpu.Bus.WriteMemory32(address, rev);
    }
}
