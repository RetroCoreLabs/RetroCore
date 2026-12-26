//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.Intelx86.Translation
{
    /// <summary>
    /// The processor's own memory accesses to its system structures: the GDT,
    /// the LDT, the IDT and the TSS (descriptor reads, the accessed / busy bit
    /// write-backs, gate reads, the stack pointers and the I/O permission bitmap
    /// in the TSS, a task switch's state save and load), plus the call-gate copy
    /// of parameters from the caller's stack.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every base held in GDTR, IDTR, LDTR and TR is a LINEAR address (Intel SDM
    /// Vol 3A §3.5.1 "the base address is a linear address", §6.10, §7.2.1). With
    /// CR0.PG = 0 a linear address is the physical address. With CR0.PG = 1 it
    /// goes through the page tables like any other linear address. Before this
    /// class existed these accesses went to the bus directly, so an operating
    /// system that keeps its GDT at a paged virtual address (SCO Xenix 386 does,
    /// measured: <c>LGDT</c> right after paging is turned on, then a far jump)
    /// read whatever physical memory sat at that number and crashed.
    /// </para>
    /// <para>
    /// These are supervisor-level accesses whatever the current privilege level
    /// (Intel SDM Vol 3A §4.6, "implicit supervisor-mode accesses"), so a page
    /// fault raised here never sets the U/S bit of the error code. A failed
    /// translation throws <see cref="Cpu8086FaultException"/> with #PF: the
    /// instruction is abandoned before it changes anything else, exactly like a
    /// page fault on an ordinary operand. CR2 already holds the faulting linear
    /// address, set by the page walk.
    /// </para>
    /// <para>
    /// Not modelled (the page walk does not model it for any access yet): the
    /// U/S check of the page tables themselves.
    /// </para>
    /// </remarks>
    internal static class SystemMemory
    {
        /// <summary>Read one byte from a system structure at a linear address.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="linear">The linear address.</param>
        /// <returns>The byte.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ReadByte(ref CpuState8086 cpu, uint linear)
        {
            if ((cpu.CR0 & 0x80000000u) == 0)
            {
                // Paging off: the linear address is the physical one, through the board's
                // A20 gate (CpuState8086.A20ClearMask). The paged path's walk applies it too.
                return MemoryAccess.ReadBus(ref cpu, linear & ~cpu.A20ClearMask);
            }
            return MemoryAccess.ReadBus(ref cpu, ToPhysicalPaged(ref cpu, linear, AccessKind.Read));
        }

        /// <summary>Write one byte to a system structure at a linear address.</summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="linear">The linear address.</param>
        /// <param name="value">The byte to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteByte(ref CpuState8086 cpu, uint linear, byte value)
        {
            if ((cpu.CR0 & 0x80000000u) == 0)
            {
                MemoryAccess.WriteBus(ref cpu, linear & ~cpu.A20ClearMask, value);   // the board's A20 gate
                return;
            }
            MemoryAccess.WriteBus(ref cpu, ToPhysicalPaged(ref cpu, linear, AccessKind.Write), value);
        }

        /// <summary>
        /// Paging is on: walk the page tables. A failed walk throws #PF (error
        /// code: bit 0 = protection violation, bit 1 = write, bit 2 = 0 because
        /// the access is supervisor-level).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint ToPhysicalPaged(ref CpuState8086 cpu, uint linear, AccessKind kind)
        {
            Cpu8086 owner = cpu.OwningCpu
                ?? throw new InvalidOperationException("Paging is on but the CPU state has no owning CPU, so the page tables cannot be walked.");
            if (owner.ProtectedSegmenter.TranslateLinear(linear, kind, out uint physical, out TranslationFault fault))
            {
                return physical;
            }
            ushort code = 0;
            if (fault == TranslationFault.WriteToReadOnly) code |= 0x1;
            if (kind == AccessKind.Write) code |= 0x2;
            throw new Cpu8086FaultException(Instructions.Instructions.VectorPageFault, code, hasErrorCode: true);
        }
    }
}
