//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.SPARC;

// Break points on physical addresses and in one program: see CpuBase.BreakpointPlace.cs.
public partial class SPARCCpu
{
    // Address space identifiers of an instruction fetch (SPARC V8, Appendix I).
    private const int UserInstruction = 0x08;
    private const int SupervisorInstruction = 0x09;

    private DebuggerProgramKind[]? _contextKinds;

    /// <inheritdoc/>
    public override bool TryTranslateFetchForDebugger(uint address, out uint physical)
    {
        ref CpuState cpu = ref _regs.State;
        IAddressTranslator? translator = cpu.Translator;
        if (translator == null)
        {
            physical = address;
            return true;
        }
        bool supervisor = cpu.Version < 9 ? (cpu.PSR & CpuState.PSR_S) != 0 : (cpu.PSTATE & CpuState.PSTATE_PRIV) != 0;
        return translator.TestAddress(address, AccessKind.InstructionFetch, supervisor ? SupervisorInstruction : UserInstruction,
            out physical, out _, out _);
    }

    /// <inheritdoc/>
    public override DebuggerProgramKind[] DebuggerProgramKinds
    {
        get
        {
            if (_regs.State.Translator is not IProgramNumberSource contexts) return Array.Empty<DebuggerProgramKind>();
            return _contextKinds ??= new[]
            {
                new DebuggerProgramKind("context", "Context number of the MMU", contexts.HighestProgramNumber, contexts.HighestProgramNumber),
            };
        }
    }

    /// <inheritdoc/>
    public override bool TryGetDebuggerProgram(int kind, out ulong value)
    {
        uint number = 0;
        bool numbered = kind == 0 && _regs.State.Translator is IProgramNumberSource contexts && contexts.TryGetProgramNumber(out number);
        value = number;
        return numbered;
    }
}
