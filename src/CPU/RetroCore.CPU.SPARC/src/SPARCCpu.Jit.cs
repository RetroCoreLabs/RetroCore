//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

public partial class SPARCCpu
{
    private SparcJit? _jit;

    /// <summary>
    /// Switches generated x86-64 code on for the instructions <see cref="RunGenerated"/> runs.
    /// Off by default.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It needs x86-64 Windows or Linux, a computer that gives memory for code, a CPU level below
    /// Version 9 with eight register windows, and a machine that has given the CPU its windows on
    /// the caches (<see cref="CpuState.FetchWindow"/>, <see cref="CpuState.DataWindow"/>): the
    /// SuperSPARC machines. Everywhere else it stays off, and the CPU runs as before.
    /// </para>
    /// <para>
    /// The guest cannot see the difference: registers, traps, memory and clocks are the same. See the
    /// "Generated code" part of the package's README.
    /// </para>
    /// </remarks>
    /// <value>
    /// True while it is on; still false after it was set to true where it cannot work.
    /// </value>
    public bool JitEnabled
    {
        get => _jit != null;
        set
        {
            if (value == (_jit != null)) return;
            if (value)
            {
#if !CYCLE_ACCURATE
                _jit = SparcJit.TryCreate(ref _regs.State, CodeMemory);
#endif
                return;
            }
            _jit!.Dispose();
            _jit = null;
        }
    }

    /// <summary>
    /// Asks the computer for the memory generated code goes to. A test puts one here that refuses.
    /// </summary>
    internal SparcJit.CodeMemoryMaker CodeMemory = SparcJit.MakeCodeMemory;

    /// <summary>
    /// The generated code, for tests and measurements; null while it is off.
    /// </summary>
    internal SparcJit? Jit => _jit;

    /// <summary>
    /// How many instructions generated code has run since it was switched on, annulled delay slots
    /// included.
    /// </summary>
    public long JitInstructions => _jit?.Instructions ?? 0;

    /// <summary>
    /// How many blocks of eight instructions were translated since generated code was switched on.
    /// </summary>
    public long JitBlocksMade => _jit?.BlocksMade ?? 0;

    /// <summary>
    /// Runs instructions as generated code, as far as there is code for them.
    /// </summary>
    /// <remarks>
    /// Nothing is run while something has to be done at the next instruction: an interrupt or another
    /// flag that is due, an annulled delay slot, a halted CPU, a breakpoint, a register watch, a trace
    /// or a client that wants the recent addresses. <see cref="ExecuteOne"/> does all of that. Each
    /// instruction takes one clock, as <see cref="ExecuteOne"/> counts them on these machines.
    /// </remarks>
    /// <param name="most">
    /// The most instructions to run. No device may be due before the last of them has ended.
    /// </param>
    /// <returns>
    /// How many were run; 0 when the next one is for <see cref="ExecuteOne"/>.
    /// </returns>
    public int RunGenerated(int most)
    {
        SparcJit? jit = _jit;
        if (jit == null || most <= 0) return 0;
        ref CpuState state = ref _regs.State;
        if ((state.HaltedFlag | state.Annulled | state.TimingModel) != 0 || state.NPC != state.PC + 4 || IsObserved
            || (state.SpcFlags != 0 && SpecialFlagIsDue(ref state)) || !jit.Fits(ref state))
        {
            return 0;
        }
        // One call never runs more than this, so that a flag or a watch set by another thread is seen in time.
        if (most > SparcJitContext.MostInstructions) most = SparcJitContext.MostInstructions;
        int ran = 0;
        // Most stops are at a block the window lost or got again, about 60 in 1000 instructions. Nothing the
        // checks above look at has changed there, so the next block runs at once and not behind one
        // instruction of ExecuteOne.
        do
        {
            int more = jit.Run(ref state, most - ran, this);
            if (more == 0) break;
            ran += more;
        }
        while (ran < most && jit.StoppedBetweenBlocks && state.NPC == state.PC + 4 && !IsObserved && jit.Fits(ref state));
        if (ran == 0) return 0;
        // As ExecuteOne leaves them behind an instruction without a trap.
        state.TrapEntered = 0;
        state.AccessTrapTaken = 0;
        state.TotalCycles += ran;
        TotalInstructionsExecuted += ran;
        TotalCycles += ran;
        return ran;
    }
}
