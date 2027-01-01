//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Intelx86.Translation
{
    /// <summary>
    /// Read-only descriptor accessor used by
    /// the LAR / LSL / VERR / VERW / LLDT / LTR handlers, far transfers, gates and task switches. Resolves a selector
    /// to its descriptor in the GDT or LDT, parses the 8 bytes via
    /// <see cref="SegmentDescriptor"/>, and returns the result without
    /// mutating any CPU shadow state.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="SegmentLoader"/> which performs the same
    /// walk for a destination segment register (and writes the shadow).
    /// These are read-only probes used by instructions whose job is to
    /// inspect a descriptor without loading it into a segment register.
    /// </remarks>
    internal static class DescriptorReader
    {
        /// <summary>
        /// Resolve <paramref name="selector"/> to its descriptor. Returns
        /// false if the selector is null or out of range for the
        /// referenced descriptor table; the caller (LAR / LSL / etc.)
        /// signals failure by clearing ZF.
        /// </summary>
        /// <param name="cpu">CPU state with GDTR / LDTR populated.</param>
        /// <param name="selector">Segment selector — index[15:3] | TI[2] | RPL[1:0].</param>
        /// <param name="descriptor">Parsed descriptor on success; default on failure.</param>
        /// <returns>True if the descriptor was read; false on null selector or out-of-range.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryRead(ref CpuState8086 cpu, ushort selector, out SegmentDescriptor descriptor)
        {
            if ((selector & 0xFFFCu) == 0)
            {
                descriptor = default;
                return false;
            }

            bool useLdt = (selector & 0x4u) != 0;
            uint tableBase = useLdt ? cpu.LdtrBase : cpu.GdtrBase;
            uint tableLimit = useLdt ? cpu.LdtrLimit : cpu.GdtrLimit;
            uint slotOffset = (uint)(selector & 0xFFF8);

            if (slotOffset + 7u > tableLimit)
            {
                descriptor = default;
                return false;
            }

            System.Span<byte> blob = stackalloc byte[8];
            uint addr = tableBase + slotOffset;
            for (int i = 0; i < 8; i++)
            {
                blob[i] = SystemMemory.ReadByte(ref cpu, addr + (uint)i);
            }
            descriptor = SegmentDescriptor.Parse(blob);
            return true;
        }
    }
}
