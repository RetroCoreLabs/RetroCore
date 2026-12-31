//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.S370
{
    // Break points on physical addresses and in one program: see CpuBase.BreakpointPlace.cs.
    public sealed partial class S370Cpu
    {
        // Control register 1: bits 8-25 are the address of the segment table (GA22-7000-4 page 58).
        private const uint SegmentTableMask = 0x00FFFFC0u;

        private static readonly DebuggerProgramKind[] s_programKinds =
        {
            new DebuggerProgramKind("segtable", "Real address of the segment table (control register 1)", SegmentTableMask, uint.MaxValue),
        };

        /// <inheritdoc/>
        /// <remarks>
        /// The address is the one in the PSW: logical while translation is on, else real. The physical address is
        /// the absolute one, after prefixing. A translation the buffer holds counts before the tables, as for the program.
        /// </remarks>
        public override bool TryTranslateFetchForDebugger(uint address, out uint physical)
        {
            address &= AddressMask24;
            uint block = address >> S370StorageKeys.BlockShift;
            TlbEntry entry = _tlb[block & (TlbEntries - 1)];
            if (entry.Tag == (block | _space))
            {
                physical = entry.Absolute | (address & BlockMask);
                return true;
            }

            uint real = address;
            physical = 0;
            if (TranslationActive && Walk(address, out real, out _, out _, ReadFlags.Debugger) != S370ProgramInterruption.None) return false;
            physical = RealToAbsolute(real);
            return IsInStorage(physical, 1);
        }

        /// <inheritdoc/>
        public override DebuggerProgramKind[] DebuggerProgramKinds => _datInstalled ? s_programKinds : Array.Empty<DebuggerProgramKind>();

        /// <inheritdoc/>
        public override bool TryGetDebuggerProgram(int kind, out ulong value)
        {
            value = _regs.State.CR1 & SegmentTableMask;
            return kind == 0 && TranslationActive;
        }
    }
}
