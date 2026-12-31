//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RetroCore.CPU.Base;
using RetroCore.NativeCode;

namespace RetroCore.CPU.SPARC;

public partial class SPARCCpu
{
    private SparcJit? _jit;

    // One line that tells why the JIT is off although it is wanted, or null.
    private string? _whyNoJit;

    /// <summary>
    /// What makes the memory for generated code; null for the usual way. A test puts one here that refuses.
    /// </summary>
    internal CodeMemoryMaker? CodeMemory;

    /// <summary>
    /// Whether <see cref="CpuJit.Automatic"/> means on, where the machine and the computer can.
    /// </summary>
    /// <param name="system">
    /// The system the program runs on.
    /// </param>
    /// <returns>
    /// True for Linux. False for Windows, where generated code can be switched on but nobody has tried it, and for
    /// every other system, which has none.
    /// </returns>
    public static bool JitByDefault(OSPlatform system) => system == OSPlatform.Linux;

    /// <summary>
    /// What the JIT does now: generated x86-64 code for the instructions <see cref="RunAhead"/> runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It needs x86-64 Windows or Linux, a computer that gives memory for code, a CPU level below
    /// Version 9 with eight register windows, and a machine that has given the CPU its windows on
    /// the caches (<see cref="CpuState.FetchWindow"/>, <see cref="CpuState.DataWindow"/>): the
    /// SuperSPARC machines. Everywhere else it stays off, and the CPU runs as before. The machine calls
    /// <see cref="CpuBase.Use"/> after it has given the windows.
    /// </para>
    /// <para>
    /// The guest cannot see the difference: registers, traps, memory and clocks are the same. See the
    /// "Generated code" part of the package's README.
    /// </para>
    /// </remarks>
    protected override CpuJitState JitState
    {
        get
        {
            if (_jit == null) return CpuJitState.Off;
            bool isHeldBack = IsObservedAtEachInstruction || _regs.State.TimingModel != 0 || !_jit.Fits(ref _regs.State);
            return isHeldBack ? CpuJitState.Waiting : CpuJitState.On;
        }
    }

    /// <inheritdoc/>
    protected override bool IsJitWanted
    {
        get
        {
            if (Options.Jit != CpuJit.Automatic) return Options.Jit == CpuJit.On;
            // Nobody misses it on a machine that has no windows on the caches.
            return _regs.State.FetchWindow != null && _regs.State.DataWindow != null && OperatingSystem.IsLinux()
                && RuntimeInformation.ProcessArchitecture == Architecture.X64 && JitByDefault(OSPlatform.Linux);
        }
    }

    /// <inheritdoc/>
    protected override string WhyNoJit => _whyNoJit ?? base.WhyNoJit;

    /// <inheritdoc/>
    protected override void OnOptionsChanged() => SwitchJit();

    // Makes the JIT as Options say. Where it cannot be made, _whyNoJit keeps the reason.
    private void SwitchJit()
    {
        bool on = IsJitWanted;
        _whyNoJit = null;
        if (on == (_jit != null)) return;
        if (on)
        {
            _jit = SparcJit.TryCreate(ref _regs.State, CodeMemory, out _whyNoJit);
            if (WantsRecentAddresses) _jit?.NoteInstructions(Recent);
            return;
        }
        _jit!.Dispose();
        _jit = null;
    }

    /// <summary>
    /// True while the JIT is there.
    /// </summary>
    public override bool CanRunAhead => _jit != null;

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
    /// flag that is due, an annulled delay slot, a halted CPU, a breakpoint, a register watch or a
    /// trace. <see cref="ExecuteOne"/> does all of that. While a client wants the recent addresses the code notes
    /// them itself; when a client comes or goes, all code is made again. Each
    /// instruction takes one clock, as <see cref="ExecuteOne"/> counts them on these machines.
    /// </remarks>
    /// <param name="most">
    /// The most instructions to run. No device may be due before the last of them has ended.
    /// </param>
    /// <returns>
    /// How many were run; 0 when the next one is for <see cref="ExecuteOne"/>.
    /// </returns>
    public sealed override int RunAhead(int most)
    {
        SparcJit? jit = _jit;
        if (jit == null || most <= 0) return 0;
        ref CpuState state = ref _regs.State;
        if ((state.HaltedFlag | state.Annulled | state.TimingModel) != 0 || state.NPC != state.PC + 4
            || (!GeneratedCodeFits(jit.NotesInstructions) && !MakeCodeFit(jit))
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
        while (ran < most && jit.StoppedBetweenBlocks && state.NPC == state.PC + 4 && GeneratedCodeFits(jit.NotesInstructions) && jit.Fits(ref state));
        if (ran == 0) return 0;
        // As ExecuteOne leaves them behind an instruction without a trap.
        state.TrapEntered = 0;
        state.AccessTrapTaken = 0;
        state.TotalCycles += ran;
        TotalInstructionsExecuted += ran;
        TotalCycles += ran;
        return ran;
    }

    // A client has come or gone, or something is wanted that generated code cannot do. False in the last case.
    // Only the thread that runs the CPU comes here, so the code is not running while it is dropped.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool MakeCodeFit(SparcJit jit)
    {
        if (IsObservedAtEachInstruction) return false;
        bool notes = WantsRecentAddresses;
        if (notes != jit.NotesInstructions) jit.NoteInstructions(notes ? Recent : null);
        return true;
    }
}
