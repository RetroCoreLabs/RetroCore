//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.ND100
{
    // Break points on physical addresses and in one program: see CpuBase.BreakpointPlace.cs.
    public partial class CpuND100
    {
        private const uint PhysicalAddressBits = 0xFFFFFF;   // 24 bits, counted in words
        private const int LevelKind = 0;
        private const int RingKind = 1;
        private const int RingMask = 3;                      // PCR bits 1 and 0

        private static readonly DebuggerProgramKind[] s_programKinds =
        {
            new DebuggerProgramKind("level", "Program level (PIL)", 15, 15),
            new DebuggerProgramKind("ring", "Protection ring of the level (PCR)", RingMask, RingMask),
        };

        /// <inheritdoc/>
        public override uint PhysicalFetchAddressMask => PhysicalAddressBits;

        /// <inheritdoc/>
        /// <remarks>
        /// Both addresses count 16-bit words. An instruction comes through the level's normal page table.
        /// </remarks>
        public override bool TryTranslateFetchForDebugger(uint address, out uint physical)
        {
            int found = Dbg_MapVirtualToPhysical(address, useAPT: false, pil: -1);
            physical = (uint)found;
            return found >= 0;
        }

        /// <inheritdoc/>
        public override DebuggerProgramKind[] DebuggerProgramKinds => s_programKinds;

        /// <inheritdoc/>
        public override bool TryGetDebuggerProgram(int kind, out ulong value)
        {
            switch (kind)
            {
                case LevelKind:
                    value = (ulong)regs.PIL;
                    return true;
                case RingKind:
                    value = (ulong)(regs.PCR[regs.PIL] & RingMask);
                    return true;
                default:
                    value = 0;
                    return false;
            }
        }
    }
}
