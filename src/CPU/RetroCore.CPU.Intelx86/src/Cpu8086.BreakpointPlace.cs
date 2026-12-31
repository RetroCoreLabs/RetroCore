//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intelx86
{
    // Break points on physical addresses and in one program: see CpuBase.BreakpointPlace.cs.
    public partial class Cpu8086
    {
        private const uint PageDirectoryMask = 0xFFFFF000u;

        private static readonly DebuggerProgramKind[] s_programKinds =
        {
            new DebuggerProgramKind("directory", "Physical address of the page directory (CR3)", PageDirectoryMask, uint.MaxValue),
        };

        private bool HasPaging => _level >= CpuLevel.Intel80386;

        /// <inheritdoc/>
        public override uint PhysicalFetchAddressMask => HasPaging ? uint.MaxValue : AddressMask;

        /// <inheritdoc/>
        /// <remarks>
        /// The address is the linear one, as in <see cref="BreakpointAddress"/>.
        /// </remarks>
        public override bool TryTranslateFetchForDebugger(uint address, out uint physical)
            => ProtectedSegmenter.PeekLinearForDebugger(address, out physical);

        /// <inheritdoc/>
        public override DebuggerProgramKind[] DebuggerProgramKinds => HasPaging ? s_programKinds : Array.Empty<DebuggerProgramKind>();

        /// <inheritdoc/>
        public override bool TryGetDebuggerProgram(int kind, out ulong value)
        {
            ref CpuState8086 s = ref _regs.State;
            value = s.CR3 & PageDirectoryMask;
            return kind == 0 && HasPaging && (s.CR0 >> 31) != 0;
        }
    }
}
