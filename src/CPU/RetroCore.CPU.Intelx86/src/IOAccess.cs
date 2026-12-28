//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// 8086 I/O port access — separate 64 KB address space from memory.
    /// Wraps <c>ISystemBus.ReadIO</c> / <c>WriteIO</c> / <c>ReadIO16</c> /
    /// <c>WriteIO16</c>; the canonical I/O surface lives on the bus so all
    /// devices (PIC, PIT, UART, etc.) plug in via the same mechanism as
    /// memory-mapped chips.
    /// </summary>
    /// <remarks>
    /// 16-bit IN / OUT can either go straight to <c>ReadIO16</c> /
    /// <c>WriteIO16</c> (if the device understands 16-bit accesses) or
    /// split into two single-byte transactions; we route to the 16-bit
    /// overload and let the bus decide. <c>INS</c> / <c>OUTS</c> are
    /// implemented in the string-instruction handlers, not here.
    /// </remarks>
    internal static class IOAccess
    {
        /// <summary>Read one byte from I/O port <paramref name="port"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ReadPort(ref CpuState8086 s, ushort port)
        {
            byte value = s.Bus.ReadIO(port);
            ChargeBusTime(ref s, port, 1);
            return value;
        }

        /// <summary>Write one byte to I/O port <paramref name="port"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WritePort(ref CpuState8086 s, ushort port, byte value)
        {
            s.Bus.WriteIO(port, value);
            ChargeBusTime(ref s, port, 1);
        }

        /// <summary>Read one 16-bit word from I/O port <paramref name="port"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadPort16(ref CpuState8086 s, ushort port)
        {
            ushort value = s.Bus.ReadIO16(port);
            ChargeBusTime(ref s, port, 2);
            return value;
        }

        /// <summary>Write one 16-bit word to I/O port <paramref name="port"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WritePort16(ref CpuState8086 s, ushort port, ushort value)
        {
            s.Bus.WriteIO16(port, value);
            ChargeBusTime(ref s, port, 2);
        }

        /// <summary>
        /// Read one 32-bit dword from I/O port <paramref name="port"/> (80386+
        /// operand-size-32 IN). The bus exposes only 8/16-bit I/O, so a dword
        /// access is composed from the 16-bit word at <paramref name="port"/>
        /// (low half) and the word at <c>port + 2</c> (high half). An unmapped
        /// port returns <c>0xFFFF</c> per word, so a dword IN of an unmapped
        /// port reads <c>0xFFFFFFFF</c> — matching the SingleStepTests corpus.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="port">Base I/O port number.</param>
        /// <returns>The 32-bit value read.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadPort32(ref CpuState8086 s, ushort port)
        {
            uint value = (uint)(s.Bus.ReadIO16(port) | (s.Bus.ReadIO16((ushort)(port + 2)) << 16));
            ChargeBusTime(ref s, port, 4);
            return value;
        }

        /// <summary>
        /// Write one 32-bit dword to I/O port <paramref name="port"/> (80386+
        /// operand-size-32 OUT), composed as two 16-bit writes: the low half
        /// to <paramref name="port"/> and the high half to <c>port + 2</c>.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="port">Base I/O port number.</param>
        /// <param name="value">The 32-bit value to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WritePort32(ref CpuState8086 s, ushort port, uint value)
        {
            s.Bus.WriteIO16(port, (ushort)value);
            s.Bus.WriteIO16((ushort)(port + 2), (ushort)(value >> 16));
            ChargeBusTime(ref s, port, 4);
        }

        /// <summary>
        /// Add the board's bus time for one port access to the instruction's clock count
        /// (<see cref="Cpu8086.IoBusTiming"/>); nothing when the board gives no timing.
        /// </summary>
        /// <remarks>
        /// The access is taken to start at the instruction's first clock plus the bus time
        /// already charged in this instruction (a REP INS or OUTS charges each repetition in
        /// turn). The core counts an instruction's clocks as one sum, not clock by clock, so
        /// where inside the instruction the bus cycle really starts is not known; that only
        /// moves the start against a bus clock that is not the CPU's, by less than the
        /// instruction's own count (BUGS.md, "Intel x86, what the clocks leave out of instruction
        /// fetch and memory").
        /// </remarks>
        /// <param name="s">CPU state.</param>
        /// <param name="port">The first port of the access.</param>
        /// <param name="bytes">The access width the processor made: 1, 2 or 4.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ChargeBusTime(ref CpuState8086 s, ushort port, int bytes)
        {
            Cpu8086? cpu = s.OwningCpu;
            IIoBusTiming? timing = cpu?.IoBusTiming;
            if (timing != null)
            {
                s.MemoryClock?.FinishWrites(ref s);
                s.Cycles += timing.IoAccessClocks(port, bytes, cpu!.TotalCycles + s.Cycles);
            }
        }
    }
}
