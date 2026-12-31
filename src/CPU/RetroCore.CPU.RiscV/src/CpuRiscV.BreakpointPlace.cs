//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.RiscV
{
    // Break points on physical addresses and in one program: see CpuBase.BreakpointPlace.cs.
    public partial class CpuRiscV
    {
        // satp holds the number of the root table's page; the debugger shows the table's address (Vol II "satp").
        private const int PageShift = 12;
        private const ulong RootPage32 = 0x003F_FFFFul;
        private const ulong RootPage64 = 0x0000_0FFF_FFFF_FFFFul;
        private const ulong RootMask = 0x00FF_FFFF_FFFF_F000ul;

        private static readonly DebuggerProgramKind[] s_programKinds =
        {
            new DebuggerProgramKind("root", "Physical address of the root page table (satp)", RootMask, 0x00FF_FFFF_FFFF_FFFFul),
        };

        /// <inheritdoc/>
        public override bool TryTranslateFetchForDebugger(uint address, out uint physical)
        {
            ref CpuStateRiscV s = ref _regs.State;
            return TryDebugPhysical(address, s.Csrs.PagingMode != 0 && s.PrivMode != CpuStateRiscV.PRIV_M, out physical);
        }

        /// <inheritdoc/>
        public override DebuggerProgramKind[] DebuggerProgramKinds
            => _regs.State.Csrs.HasS ? s_programKinds : Array.Empty<DebuggerProgramKind>();

        /// <inheritdoc/>
        public override bool TryGetDebuggerProgram(int kind, out ulong value)
        {
            CSRFile csrs = _regs.State.Csrs;
            value = (csrs.Satp & (csrs.Xlen == Xlen.Rv64 ? RootPage64 : RootPage32)) << PageShift;
            return kind == 0 && csrs.PagingMode != 0;
        }
    }
}
