//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MC68K
{
    // Break points on physical addresses and in one program: see CpuBase.BreakpointPlace.cs.
    public partial class MC68KCpu
    {
        // Function codes of an instruction fetch.
        private const int SupervisorProgram = 6;
        private const int UserProgram = 2;

        // Bits 3 to 0 of a root pointer are not part of the address of the table.
        private const uint RootMask = 0xFFFFFFF0u;

        private static readonly DebuggerProgramKind[] s_rootKinds =
        {
            new DebuggerProgramKind("root", "Physical address of the user program's translation table (CRP)", RootMask, uint.MaxValue),
        };

        // A 68040 and a 68060 have a root pointer for the user and one for the supervisor; bits 8 to 0 are zero.
        private const uint RootMask040 = 0xFFFFFE00u;

        private static readonly DebuggerProgramKind[] s_rootKinds040 =
        {
            new DebuggerProgramKind("root", "Physical address of the user program's translation table (URP)", RootMask040, uint.MaxValue),
        };

        private DebuggerProgramKind[]? _contextKinds;

        /// <inheritdoc/>
        /// <remarks>
        /// Asks <see cref="IAddressTranslator.TestAddress"/>, the look that also leaves the bus error registers of
        /// a Sun-3 alone.
        /// </remarks>
        public override bool TryTranslateFetchForDebugger(uint address, out uint physical)
        {
            IAddressTranslator? translator = LogicalAccessWatch.Without(_state.Translator);
            if (translator == null) return MmuTranslator.TryLook(ref _state, address, isProgram: true, out physical);
            int functionCode = _state.SupervisorFlag != 0 ? SupervisorProgram : UserProgram;
            return translator.TestAddress(address, AccessKind.InstructionFetch, functionCode, out physical, out _, out _);
        }

        /// <inheritdoc/>
        public override DebuggerProgramKind[] DebuggerProgramKinds
        {
            get
            {
                if (LogicalAccessWatch.Without(_state.Translator) is IProgramNumberSource contexts)
                {
                    return _contextKinds ??= new[]
                    {
                        new DebuggerProgramKind("context", "Context number of the MMU", contexts.HighestProgramNumber, contexts.HighestProgramNumber),
                    };
                }
                if (!HasRootPointer) return Array.Empty<DebuggerProgramKind>();
                return _state.Is040Plus != 0 ? s_rootKinds040 : s_rootKinds;
            }
        }

        // The processor's own MMU (68030, 68040, 68060), on a machine that does not put another in its place.
        private bool HasRootPointer => _level >= CpuLevel.M68030 && LogicalAccessWatch.Without(_state.Translator) == null;

        /// <inheritdoc/>
        public override bool TryGetDebuggerProgram(int kind, out ulong value)
        {
            value = 0;
            if (kind != 0) return false;
            if (LogicalAccessWatch.Without(_state.Translator) is IProgramNumberSource contexts)
            {
                bool numbered = contexts.TryGetProgramNumber(out uint number);
                value = number;
                return numbered;
            }
            if (_state.Is040Plus != 0)
            {
                value = _state.URP & RootMask040;
                return HasRootPointer && Mc68040Mmu.UsesTables(ref _state);
            }
            value = _state.CRP & RootMask;
            return HasRootPointer && _state.MmuEnabled != 0;
        }
    }
}
