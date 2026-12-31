//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC CPU emulator.
/// Wraps CpuState and provides the execution loop, reset, and dispatch.
/// Supports v7 (MB86900), v8 (CY7C601), and v9 (STP1030/STP1031).
/// </summary>
/// <remarks>
/// Inherits <see cref="CpuBase"/> so SPARC can be hosted by
/// <c>RetroCore.Machines.Base.MachineBase</c>-derived machines.
/// SPARC's trap / interrupt model is internal (TrapType, WIM, PSR.PIL,
/// <see cref="CpuState.SpcFlags"/>); the external entry points
/// <see cref="RaiseInterrupt(int)"/> / <see cref="ClearInterrupt()"/> drive
/// that latch directly. The inherited <see cref="CpuBase.RaiseInterrupt"/> /
/// <see cref="CpuBase.ClearInterrupt"/> defaults are not used.
/// </remarks>
[CpuDescription(
    endian: "BigEndian",
    addressBits: 32,
    numericPresentation: "Hex",
    callStackConvention: "RegisterWindow",
    stackRegister: "%o6",
    linkRegister: "%o7")]
public partial class SPARCCpu : CpuBase
{
    // The instructions of this CPU's level.
    private readonly unsafe delegate*<ref CpuState, uint, void>* _routines;
    private readonly SPARCRegisters _regs;
    private readonly CpuLevel _level;
    private BranchFoldingRead? _branchFolding;

    /// <summary>
    /// CPU-agnostic disassembler used by the debugger UI, listing generator, and
    /// the unified execution-trace ring. Constructed once in the ctor.
    /// </summary>
    private readonly SPARCDisassembler _disassembler;

    /// <summary>Disassembler exposed to cross-CPU tooling via <see cref="CpuBase.DebuggerDisassembler"/>.</summary>
    public override RetroCore.CPU.Base.DisassemblerBase? DebuggerDisassembler => _disassembler;

    /// <summary>Direct access to CPU state for debugging and testing.</summary>
    public ref CpuState State => ref _regs.State;

    /// <summary>Strongly-typed accessor for the SPARC register file — debugger / trace formatters / tests use this rather than casting the base <c>CpuRegisters</c> field.</summary>
    public SPARCRegisters Registers => _regs;

    /// <summary>The CPU level this instance was initialized with.</summary>
    public CpuLevel Level => _level;

    /// <summary>
    /// Which integer unit's cycle costs <see cref="ExecuteOne"/> returns.
    /// </summary>
    /// <remarks>
    /// Default <see cref="SparcTimingModel.OneCyclePerInstruction"/>. A machine sets the
    /// model of the part on its board and advances its device scheduler by the value
    /// <see cref="ExecuteOne"/> returns.
    /// </remarks>
    public SparcTimingModel Timing
    {
        get => (SparcTimingModel)_regs.State.TimingModel;
        set
        {
            _regs.State.TimingModel = (int)value;
            Timings = value == SparcTimingModel.OneCyclePerInstruction ? CpuTimings.Fast : CpuTimings.Normal;
            _regs.State.LoadUseReg = 0;
            _regs.State.MicroSparc2 = value == SparcTimingModel.MicroSparc2
                ? new MicroSparc2Timing { BranchFolding = _branchFolding }
                : null;
        }
    }

    /// <summary>
    /// Reads whether the processor may fold integer branches into their delay slots.
    /// </summary>
    /// <returns>
    /// True while folding is allowed.
    /// </returns>
    public delegate bool BranchFoldingRead();

    /// <summary>
    /// The branch folding bit of the microSPARC-II: bit 21 (BF) of the processor control register,
    /// which is in the MMU. Only <see cref="SparcTimingModel.MicroSparc2"/> reads it; null is off.
    /// </summary>
    public BranchFoldingRead? BranchFolding
    {
        get => _branchFolding;
        set
        {
            _branchFolding = value;
            if (_regs.State.MicroSparc2 != null)
            {
                _regs.State.MicroSparc2.BranchFolding = value;
            }
        }
    }

    /// <summary>
    /// The floating-point unit on the board.
    /// </summary>
    /// <remarks>
    /// Default <see cref="SparcFpuModel.HostFloat"/>. Setting it puts the FPU in its power-on
    /// state: fp_execute with the queue empty, and its own version number in the FSR.
    /// </remarks>
    public SparcFpuModel Fpu
    {
        get => (SparcFpuModel)_regs.State.FpuModel;
        set
        {
            _regs.State.FpuModel = (int)value;
            if (value != SparcFpuModel.HostFloat)
            {
                SparcFpu.Reset(ref _regs.State);
            }
        }
    }

    // The debugger's watch over the program's data, or null.
    private LogicalAccessPath? _dataWatch;

    /// <summary>Pending external interrupt level (0 = none, 1-15 for v7/v8).</summary>
    public int PendingInterruptLevel;

    /// <summary>
    /// Create a new SPARC CPU emulator.
    /// </summary>
    /// <param name="bus">
    /// The bus of the machine.
    /// </param>
    /// <param name="level">
    /// Which processor of the family it is.
    /// </param>
    /// <param name="options">
    /// What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.
    /// </param>
    /// <exception cref="NotSupportedException">
    /// The options ask for a way of counting clocks the CPU does not have.
    /// </exception>
    public SPARCCpu(ISystemBus bus, CpuLevel level = CpuLevel.MB86900, CpuOptions? options = null)
        : base(bus, CpuTimings.Fast, options)
    {
        // Endian flows automatically from [CpuDescription] in CpuBase ctor.
        AddressMask = 0xFFFFFFFFu;
        _level = level;
        _regs = new SPARCRegisters();
        CpuRegisters = _regs;
        _regs.State = default;
        _regs.State.Bus = bus;
        _regs.State.Owner = this;
        _regs.State.Level = level;

        // Set version and window count
        switch (level)
        {
            case CpuLevel.MB86900:
                _regs.State.Version = 7;
                _regs.State.NWindows = 7;
                _regs.State.PSR = 0x00000000; // IMPL=0 (Fujitsu), VER=0
                break;

            case CpuLevel.CY7C601:
                _regs.State.Version = 8;
                _regs.State.NWindows = 8;
                _regs.State.PSR = 0x10000000; // IMPL=1 (Cypress), VER=0
                break;

            case CpuLevel.STP1030:
                _regs.State.Version = 9;
                _regs.State.NWindows = 8;
                _regs.State.MaxTL = 5;
                // VER: MANUF=0x003E, IMPL=0x0010, MASK=0, MAXTL=5, MAXWIN=7
                _regs.State.VER = ((ulong)0x003E << 48) | ((ulong)0x0010 << 32) | ((ulong)5 << 8) | 7;
                break;

            case CpuLevel.STP1031:
                _regs.State.Version = 9;
                _regs.State.NWindows = 8;
                _regs.State.MaxTL = 5;
                // VER: MANUF=0x003E, IMPL=0x0011, MASK=0, MAXTL=5, MAXWIN=7
                _regs.State.VER = ((ulong)0x003E << 48) | ((ulong)0x0011 << 32) | ((ulong)5 << 8) | 7;
                break;
        }

        // Initialize window state
        _regs.State.CWP = 0;

        // Start in supervisor mode with traps disabled
        if (_regs.State.Version < 9)
        {
            RegisterAccess.UpdateWindowBase(ref _regs.State);
            _regs.State.PSR |= CpuState.PSR_S; // Supervisor mode
            // ET=0 (traps disabled initially, PROM will enable them)
        }
        else
        {
            RegisterAccess.UpdateWindowBase64(ref _regs.State);
            _regs.State.PSTATE = CpuState.PSTATE_PRIV; // Supervisor, interrupts disabled
            // Initialize v9 window state
            _regs.State.CANSAVE = (byte)(_regs.State.NWindows - 2);  // All windows available except current+1
            _regs.State.CANRESTORE = 0;
            _regs.State.CLEANWIN = (byte)(_regs.State.NWindows - 1);
            _regs.State.OTHERWIN = 0;
        }

        // Initialize ActiveASI to supervisor data (default for all bus accesses)
        _regs.State.ActiveASI = 0x0B;

        _disassembler = new SPARCDisassembler(this);

        unsafe
        {
            _routines = DispatchTable.For(level);
        }
        SwitchJit();
    }

    /// <summary>
    /// Reset the CPU.
    /// </summary>
    public override void Reset()
    {
        base.Reset();
        if (_regs.State.Version < 9)
        {
            // v7/v8 reset: ET=0, S=1, PC=0, nPC=4
            uint impl_ver = _regs.State.PSR & (CpuState.PSR_IMPL | CpuState.PSR_VER);
            _regs.State.PSR = impl_ver | CpuState.PSR_S;
            _regs.State.PC = 0;
            _regs.State.NPC = 4;
            _regs.State.CWP = 0;
            RegisterAccess.UpdateWindowBase(ref _regs.State);
        }
        else
        {
            // v9 reset
            _regs.State.PSTATE = CpuState.PSTATE_PRIV | CpuState.PSTATE_RED;
            _regs.State.TL = _regs.State.MaxTL;
            _regs.State.PC64 = 0;
            _regs.State.NPC64 = 4;
        }

        _regs.State.HaltedFlag = 0;
        _regs.State.SpcFlags = 0;
        _regs.State.Annulled = 0;
        _regs.State.LoadUseReg = 0;   // the timing model itself survives a reset
        _regs.State.MicroSparc2?.Clear();
        _regs.State.ActiveASI = 0x0B; // Default: supervisor data

        // ASSUMPTION: a reset returns a microSPARC FPU to fp_execute with its queue empty;
        // neither the V8 manual nor the microSPARC guide says what a reset does to the FPU.
        if (_regs.State.FpuModel != (int)SparcFpuModel.HostFloat)
        {
            SparcFpu.Reset(ref _regs.State);
        }
    }

    /// <summary>
    /// Cold-path debugger read (see <see cref="CpuBase.ReadByteForDebugger"/>): returns the
    /// byte the CPU currently sees at the given LOGICAL address. When an Option-E address
    /// translator (the Sun-4 / SPARCstation MMU) is installed the read is translated through
    /// it and served from the physical bus, exactly like execution — so <c>mem.dump</c> /
    /// <c>disassemble</c> BYTES see real RAM/PROM instead of <c>0xFF</c> off the empty flat bus.
    /// </summary>
    /// <remarks>
    /// Mirrors the execution data-read ASI selection (supervisor data 0x0B / user data 0x0A,
    /// chosen from <c>PSR.S</c> on v7/v8 or <c>PSTATE.PRIV</c> on v9) so the debugger reads the
    /// space the CPU would currently use — but passes that ASI to the COLD verb
    /// <see cref="IAddressTranslator.TranslateAtContext"/> in the CURRENT context
    /// (<c>contextOverride = -1</c>). Unlike the hot <c>Translate</c> the execution path uses,
    /// the cold verb never updates MMU reference/modified bits or the TLB, never raises a SPARC
    /// data-access trap, and — crucially — does NOT write <see cref="CpuState.ActiveASI"/>, so no
    /// live CPU state is disturbed. An unmapped/faulting address returns the <c>0xFF</c> sentinel.
    /// Honours the full <see cref="CpuBase.ReadByteForDebugger"/> override contract.
    /// </remarks>
    /// <param name="address">Logical (CPU-visible) address to read.</param>
    /// <returns>The byte at <paramref name="address"/>, translated when a translator is installed; <c>0xFF</c> when unmapped.</returns>
    public override byte ReadByteForDebugger(uint address)
    {
        ref CpuState cpu = ref _regs.State;
        IAddressTranslator? translator = cpu.Translator;
        if (translator != null)
        {
            // Supervisor data 0x0B / user data 0x0A — same selection as the execution data path,
            // but computed into a LOCAL so we never mutate cpu.ActiveASI (cold = no state change).
            int asi = (cpu.Version < 9)
                ? ((cpu.PSR & CpuState.PSR_S) != 0 ? 0x0B : 0x0A)
                : ((cpu.PSTATE & CpuState.PSTATE_PRIV) != 0 ? 0x0B : 0x0A);

            if (translator.TranslateAtContext(address, AccessKind.Read, asi, -1,
                                              out uint pa, out int space, out _))
            {
                // A PEEK, not a guest read: no device register is read for real, the memory
                // streamer sees nothing, and an unclaimed address gives the space's default byte
                // instead of calling its unmapped handler (2026-11-22; the 68K got the same fix).
                // What the program stored may still be in a copy-back cache only.
                return cpu.MemoryPath != null && cpu.MemoryPath.TryReadStoredForDebugger(pa, space, out byte stored)
                    ? stored
                    : cpu.PhysicalBus!.PeekPhysical(pa, space);
            }
            return 0xFF; // unmapped — sentinel, never throw (flat bus is meaningless here)
        }

        // No translator → flat bus, read as a debugger look (no side effects).
        return cpu.Bus.ReadMemory(address, ReadFlags.Debugger);
    }

    /// <summary>
    /// Gets whether the write on the physical bus now is the debugger's and not a store of the
    /// machine. Memory that asks the instruction for the size of a store must not do so then: the
    /// instruction in <see cref="CpuState.IR"/> has nothing to do with the write.
    /// </summary>
    public bool IsDebuggerWriting { get; private set; }

    /// <summary>
    /// Cold-path debugger write (see <see cref="CpuBase.WriteByteForDebugger"/>): the write
    /// counterpart of <see cref="ReadByteForDebugger"/>. Translates the LOGICAL address through
    /// the active Option-E translator using the COLD verb
    /// <see cref="IAddressTranslator.TranslateAtContext"/> (no ref/mod/TLB mutation, no trap, no
    /// <see cref="CpuState.ActiveASI"/> change) and writes the resulting physical byte; an
    /// unmapped address drops the write. Falls back to the flat bus when no translator is
    /// installed. Honours the <see cref="CpuBase.WriteByteForDebugger"/> override contract.
    /// <see cref="IsDebuggerWriting"/> is set while the byte is written. A cache that holds the
    /// address gets the byte too, or the program would go on reading the old one.
    /// </summary>
    /// <param name="address">Logical (CPU-visible) address to write.</param>
    /// <param name="value">The byte to store; dropped when the address is unmapped.</param>
    public override void WriteByteForDebugger(uint address, byte value)
    {
        ref CpuState cpu = ref _regs.State;
        IAddressTranslator? translator = cpu.Translator;
        if (translator != null)
        {
            int asi = (cpu.Version < 9)
                ? ((cpu.PSR & CpuState.PSR_S) != 0 ? 0x0B : 0x0A)
                : ((cpu.PSTATE & CpuState.PSTATE_PRIV) != 0 ? 0x0B : 0x0A);

            if (translator.TranslateAtContext(address, AccessKind.Write, asi, -1,
                                              out uint pa, out int space, out _))
            {
                IsDebuggerWriting = true;
                try
                {
                    cpu.PhysicalBus!.WritePhysical(pa, space, value);
                    cpu.MemoryPath?.UpdateCachesForDebugger(address, pa, space, value);
                }
                finally
                {
                    IsDebuggerWriting = false;
                }
            }
            return; // unmapped — drop the write
        }

        cpu.Bus.WriteMemory(address, value);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The address is the virtual one, before the MMU, as in <see cref="ReadByteForDebugger"/>. The instructions that name
    /// an address space are told for ASI 0x0A and 0x0B, user and supervisor data; the primary and secondary spaces of
    /// Version 9 (ASI 0x80 up) are not.
    /// </remarks>
    public override bool WatchLogicalAccesses(MemoryAccessedHandler? handler)
    {
        WatchData(handler, _dataWatch?.CachedHandler);
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Told for the accesses of <see cref="WatchLogicalAccesses"/> and for the bypass spaces (ASI 0x20 to 0x2F).
    /// </remarks>
    public override void WatchCachedAccesses(MemoryAccessedHandler? handler) => WatchData(_dataWatch?.Handler, handler);

    // One path does both. It stays in place while either is wanted, so no access goes by unseen when the other changes.
    private void WatchData(MemoryAccessedHandler? logical, MemoryAccessedHandler? cached)
    {
        if (logical == null && cached == null)
        {
            _dataWatch?.Remove();
            _dataWatch = null;
            return;
        }
        LogicalAccessPath watch = _dataWatch ?? new LogicalAccessPath(this);
        watch.Handler = logical;
        watch.CachedHandler = cached;
        _dataWatch = watch;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Sets nPC to the instruction after it, and the instruction there is not annulled.
    /// </remarks>
    public override bool TryGotoAddress(uint address, out string? error)
    {
        if ((address & 3) != 0)
        {
            error = "a SPARC instruction address is a multiple of 4";
            return false;
        }
        ref CpuState cpu = ref _regs.State;
        cpu.PC = address;
        cpu.NPC = address + 4;
        cpu.PC64 = address;
        cpu.NPC64 = address + 4ul;
        cpu.Annulled = 0;
        error = null;
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The calls are CALL and JMPL with the return address in %o7.
    /// </remarks>
    public override bool TryGetStepOverTarget(out uint address)
    {
        uint pc = _regs.State.PC;
        bool isCall = _regs.State.Annulled == 0 && IsCall(ReadWordForDebugger(pc));
        address = isCall ? BehindUnimp(pc + AfterDelaySlot) : 0;
        return isCall;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Behind a call that returns a structure it is the instruction after the UNIMP. The return
    /// address of a trap is not behind a call and stays.
    /// </remarks>
    public override uint GetStepOutTarget(uint returnAddress)
        => IsCall(ReadWordForDebugger(returnAddress - AfterDelaySlot)) ? BehindUnimp(returnAddress) : returnAddress;

    /// <summary>
    /// Whether an instruction is a subroutine call: CALL, or JMPL with rd = %o7, which is the
    /// synthetic "call address" (SPARC Architecture Manual Version 8, Table A-1).
    /// </summary>
    /// <param name="instruction">
    /// The instruction word.
    /// </param>
    /// <returns>
    /// True for a call.
    /// </returns>
    internal static bool IsCall(uint instruction)
        => (instruction >> 30) == 1 || (instruction & 0xFFF8_0000u) == 0x9FC0_0000u;

    /// <summary>
    /// Whether an instruction returns from a subroutine: JMPL %o7+n,%g0 (retl) or JMPL %i7+n,%g0
    /// (ret), Table A-1 of the Version 8 manual.
    /// </summary>
    /// <param name="instruction">
    /// The instruction word.
    /// </param>
    /// <returns>
    /// True for a return. n is not looked at: it is 8, or 12 behind a call that returns a structure.
    /// </returns>
    internal static bool IsReturn(uint instruction)
        => (instruction & 0xFFFB_E000u) == 0x81C3_E000u;

    /// <summary>
    /// Tells the debugger's call tracker, when there is one, about a call.
    /// </summary>
    /// <param name="callerPc">
    /// The address of the call.
    /// </param>
    /// <param name="target">
    /// The address of the subroutine.
    /// </param>
    internal void ReportCall(uint callerPc, uint target)
    {
        RetroCore.Debugger.Abstractions.ICallStackTracker? tracker = CallStack;
        // The UNIMP behind a call that returns a structure is looked for in GetStepOutTarget: a read
        // of memory here, at each call, took two thirds of the time of a SPARCstation 5.
        if (tracker != null) tracker.OnCall(callerPc, target, callerPc + AfterDelaySlot);
    }

    /// <summary>
    /// Tells the debugger's call tracker, when there is one, that a subroutine returns.
    /// </summary>
    /// <param name="instruction">
    /// The JMPL that returns (<see cref="IsReturn"/>).
    /// </param>
    /// <param name="target">
    /// Where it goes. Behind a call that returns a structure that is 4 beyond the address
    /// <see cref="ReportCall"/> gave.
    /// </param>
    internal void ReportReturn(uint instruction, uint target)
    {
        const uint Simm13Mask = 0x1FFF;
        CallStack?.OnReturn((instruction & Simm13Mask) == AfterDelaySlot + 4 ? target - 4 : target);
    }

    /// <summary>
    /// Tells the debugger's call tracker, when there is one, that a trap handler starts.
    /// </summary>
    /// <remarks>
    /// The handler returns with JMPL and RETT either to the saved PC in its %l1, to have the
    /// instruction run again, or to the saved nPC in its %l2, to go on behind it (Version 8 manual,
    /// section B.26, "Return from Trap Instruction"). Which one is the handler's choice. A software
    /// trap (Ticc, trap types 0x80 up) would trap again, so it goes on behind; interrupts, window
    /// traps and page faults run the instruction again. A handler that carries out an instruction
    /// the processor lacks goes on behind it too, and a step out of that one does not stop.
    /// </remarks>
    /// <param name="trappedPc">
    /// The address of the instruction the trap was taken at.
    /// </param>
    /// <param name="handler">
    /// The handler's first address.
    /// </param>
    /// <param name="trapType">
    /// The trap type, bits 11-4 of the TBR.
    /// </param>
    internal void ReportTrap(uint trappedPc, uint handler, byte trapType)
    {
        RetroCore.Debugger.Abstractions.ICallStackTracker? tracker = CallStack;
        if (tracker == null) return;
        const int SavedPc = 17;    // %l1
        const int SavedNpc = 18;   // %l2
        tracker.OnCall(trappedPc, handler, RegisterAccess.ReadReg(ref State, trapType >= 0x80 ? SavedNpc : SavedPc));
    }

    // From a call to the instruction after its delay slot, in bytes.
    private const uint AfterDelaySlot = 8;

    // The address given, or the one after it when an UNIMP stands there: a call that expects a
    // structure back has one behind its delay slot, and the subroutine returns to the instruction
    // after it (Version 8 manual, section D.3, page 196). UNIMP is op 0 with op2 0.
    private uint BehindUnimp(uint afterDelaySlot)
        => (ReadWordForDebugger(afterDelaySlot) & 0xC1C0_0000u) == 0 ? afterDelaySlot + 4 : afterDelaySlot;

    private uint ReadWordForDebugger(uint address)
        => ((uint)ReadByteForDebugger(address) << 24) | ((uint)ReadByteForDebugger(address + 1) << 16)
            | ((uint)ReadByteForDebugger(address + 2) << 8) | ReadByteForDebugger(address + 3);

    /// <summary>
    /// Adds clocks the processor stood still waiting for memory after an instruction, so that
    /// the cycle count is the time that has passed on the machine.
    /// </summary>
    /// <remarks>
    /// Only the machine knows how slow the memory on its board is. A host sizes a frame by the
    /// cycle count, so waits that are left out make it run the machine too far.
    /// </remarks>
    /// <param name="clocks">
    /// Processor clocks, not counted in what <see cref="ExecuteOne"/> returned.
    /// </param>
    public void AddWaitClocks(int clocks)
    {
        _regs.State.TotalCycles += clocks;
        AccountCycles(clocks);
    }

    /// <summary>
    /// Execute a single instruction. Returns cycle count.
    /// Implements SPARC delay slot model: fetch at PC, execute, then advance PC=nPC, nPC=nPC+4.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ExecuteOne()
    {
        ref CpuState state = ref _regs.State;
        if ((state.HaltedFlag | state.Annulled) != 0 || (state.SpcFlags != 0 && SpecialFlagIsDue(ref state)) || (IsObserved && !WantsOnlyRecentAddresses))
        {
            int finished = BeforeInstruction();
            if (finished >= 0)
            {
                return finished;
            }
        }
        else if (IsObserved)
        {
            NoteRecentAddress(state.PC);
        }

#if CYCLE_ACCURATE
        state.Cycles = 0;
#endif
        state.TrapEntered = 0;

        // A new instruction starts with no access trap taken (see CpuState.AccessTrapTaken).
        state.AccessTrapTaken = 0;

        // Fetch 32-bit instruction at PC
        // Fetching marks the access as an instruction fetch for SignalAccessError: an
        // LDA / STA with ASI 0x08 or 0x09 is a data access in an instruction space.
        InstructionWindow? window = state.FetchWindow;
        if (window == null || !window.TryFetch(state.PC, (state.PSR & CpuState.PSR_S) / CpuState.PSR_S, out uint instr))
        {
            state.Fetching = 1;
            instr = MemoryAccess.FetchInstruction(ref state);
            state.Fetching = 0;
        }

        // The fetch itself faulted: instruction_access_exception has already been
        // entered (PC = TBR). Nothing was fetched, so nothing executes — the
        // returned word is a sentinel, not an instruction (SPARC V8 §7.1, precise trap).
        if (state.AccessTrapTaken != 0)
        {
            return EndFetchTrap();
        }

        state.IR = instr;

        // Canonical ICpuTracer hook — single field read + AND + predictable
        // branch when no tracer is attached. Concrete tracers attach via
        // cpu.Tracer = new DisassemblyTracer(...); cpu.TracingEnabled = true;
        bool trace = TraceActive;

        // Save current PC/nPC before execution (instruction may modify nPC for branches)
        uint currentPC = state.PC;
        uint currentNPC = state.NPC;
        if (trace)
        {
            TraceStage(currentPC, instr, CpuTraceStage.BeforeExecution);
        }

        unsafe
        {
            DispatchTable.Execute(_routines, ref state, instr);
        }

        if (trace)
        {
            TraceStage(currentPC, instr, CpuTraceStage.AfterExecution);
        }

        // Advance PC: PC = old nPC, nPC = nPC + 4 (unless instruction changed them)
        // Branch instructions set NPC to the branch target; we only advance if NPC wasn't changed.
        // An access trap taken during the instruction has already set PC = TBR,
        // nPC = TBR + 4; it must never be advanced past, even when TBR happens to
        // equal the trapping instruction's own address.
        if (state.AccessTrapTaken != 0)
        {
            // trap entered by the memory path — PC / nPC already point at the trap table
        }
        else if (state.PC == currentPC && state.NPC == currentNPC)
        {
            // No branch taken: normal sequential advance
            state.PC = currentNPC;
            state.NPC = currentNPC + 4;
        }
        else if (state.PC == currentPC)
        {
            // Branch changed NPC but PC still points to the branch instruction.
            // This is the normal case: branch sets NPC = target, we set PC = old NPC
            // But the instruction handler should have set PC = currentNPC already.
            // If we get here, the handler changed NPC but forgot to set PC.
            state.PC = currentNPC;
        }
        // else: instruction changed both PC and NPC (trap, RETT, etc.) - leave as-is

        // Normal instruction-retire path: the retired instruction and the clocks its timing
        // model gives it go on the base CpuBase counters (TotalInstructionsExecuted +
        // TotalCycles), which a host reads to turn a frame of clocks into instructions.
#if CYCLE_ACCURATE
        int cycles = state.Cycles;
#else
        int cycles = RetireCycles(ref state, instr, currentPC);
#endif
        state.TotalCycles += cycles;
        AccountInstruction(cycles);
        return cycles;
    }

    /// <summary>
    /// What can come before an instruction, or in its place: a halted CPU, a breakpoint, an
    /// interrupt, an annulled delay slot.
    /// </summary>
    /// <returns>
    /// The clocks to return when no instruction runs now, 0 at a breakpoint; -1 when the
    /// instruction at PC runs.
    /// </returns>
    /// <remarks>
    /// Kept out of <see cref="ExecuteOne"/>: hardly any instruction needs it, and there it would
    /// make each one slower.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int BeforeInstruction()
    {
        ref CpuState state = ref _regs.State;
        if (state.HaltedFlag != 0)
        {
            return 1;
        }

        // An annulled delay slot is not executed, so a breakpoint on it does not stop there.
        // Returns 0 at a stop: nothing ran and no time passed.
        if (state.Annulled == 0 && CheckBreakpointAndHaltIfHit())
        {
            return 0;
        }

#if CYCLE_ACCURATE
        state.Cycles = 0;
#endif
        state.TrapEntered = 0;

        // Check for pending interrupts
        if (state.SpcFlags != 0 && HandleSpecialFlags())
        {
#if CYCLE_ACCURATE
            state.TotalCycles += state.Cycles;
            AccountInstruction(state.Cycles);
            return state.Cycles;
#else
            // An interrupt trap entry; the timing model charges a trap entry for it.
            int trapCycles = TrapEntryCycles(state.TimingModel);
            state.LoadUseReg = 0;
            state.TotalCycles += trapCycles;
            AccountInstruction(trapCycles);
            return trapCycles;
#endif
        }

        // Check if this instruction is annulled (delay slot of untaken branch)
        if (state.Annulled != 0)
        {
            state.Annulled = 0;
            // Skip this instruction, advance PC
            state.PC = state.NPC;
            state.NPC += 4;
            // The annulled slot takes one cycle on every model (L64801 Table 2.2 notes 3, 4)
            // and uses no register.
            state.LoadUseReg = 0;
#if CYCLE_ACCURATE
            state.Cycles = 1;
            state.TotalCycles += 1;
            AccountInstruction(1);
            return 1;
#else
            state.TotalCycles++;
            AccountInstruction(1);
            return 1;
#endif
        }
        return -1;
    }

    /// <summary>
    /// Ends the step of a fetch that trapped.
    /// </summary>
    /// <returns>
    /// The clocks of the trap entry.
    /// </returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private int EndFetchTrap()
    {
        ref CpuState state = ref _regs.State;
#if CYCLE_ACCURATE
        state.TotalCycles += state.Cycles;
        AccountInstruction(state.Cycles);
        return state.Cycles;
#else
        int fetchTrapCycles = TrapEntryCycles(state.TimingModel);
        state.LoadUseReg = 0;
        state.TotalCycles += fetchTrapCycles;
        AccountInstruction(fetchTrapCycles);
        return fetchTrapCycles;
#endif
    }

    /// <summary>
    /// Gives the tracer one stage of an instruction.
    /// </summary>
    /// <param name="pc">
    /// The instruction's address.
    /// </param>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    /// <param name="stage">
    /// Before or after the execution.
    /// </param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TraceStage(uint pc, uint instr, CpuTraceStage stage)
    {
        CpuTraceEvent evt = new CpuTraceEvent(pc, instr, 4, InstructionFlags.None, this);
        TraceInstruction(in evt, stage);
    }

    /// <summary>
    /// Cycles the timing model charges for a retired instruction.
    /// </summary>
    /// <param name="state">
    /// The CPU state; it holds the <see cref="SparcTimingModel"/> value.
    /// </param>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    /// <param name="pc">
    /// The instruction's address.
    /// </param>
    /// <returns>
    /// Processor clocks.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int RetireCycles(ref CpuState state, uint instr, uint pc)
    {
        if (state.TimingModel == (int)SparcTimingModel.OneCyclePerInstruction) return 1;
        if (state.TimingModel == (int)SparcTimingModel.L64801) return L64801Timing.Cost(ref state, instr);
        if (state.TimingModel == (int)SparcTimingModel.CY7C601) return Cy7C601Timing.Cost(ref state, instr);
        if (state.TimingModel == (int)SparcTimingModel.MicroSparc) return MicroSparcTiming.Cost(ref state, instr);
        if (state.TimingModel == (int)SparcTimingModel.MicroSparc2) return state.MicroSparc2!.Cost(ref state, instr, pc);
        return 1;
    }

    /// <summary>
    /// Cycles the timing model charges for a trap entry.
    /// </summary>
    /// <param name="model">
    /// The <see cref="SparcTimingModel"/> value held in the CPU state.
    /// </param>
    /// <returns>
    /// Processor clocks.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TrapEntryCycles(int model)
    {
        if (model == (int)SparcTimingModel.L64801) return L64801Timing.TrapEntryCycles;
        if (model == (int)SparcTimingModel.CY7C601) return Cy7C601Timing.TrapEntryCycles;
        if (model == (int)SparcTimingModel.MicroSparc) return MicroSparcTiming.TrapEntryCycles;
        if (model == (int)SparcTimingModel.MicroSparc2) return MicroSparc2Timing.TrapEntryCycles;
        return 1;
    }

    /// <summary>
    /// Execute instructions until target cycle count is reached.
    /// </summary>
    public long ExecuteMany(int targetCycles)
    {
        long start = _regs.State.TotalCycles;
        long end = start + targetCycles;

        while (_regs.State.TotalCycles < end && _regs.State.HaltedFlag == 0)
        {
            ExecuteOne();
        }

        return _regs.State.TotalCycles - start;
    }

    /// <summary>
    /// Signal an external interrupt at the given level (1-15).
    /// </summary>
    /// <remarks>
    /// The level stays pending until <see cref="ClearInterrupt"/>, also after the trap is
    /// taken, as an interrupt request line does: the machine drives it from its interrupt
    /// controller's output and clears it when that output drops.
    /// </remarks>
    public void RaiseInterrupt(int level)
    {
        PendingInterruptLevel = level;
        _regs.State.SpcFlags |= CpuState.SPC_INTERRUPT;
    }

    /// <summary>
    /// Clear external interrupt.
    /// </summary>
    public void ClearInterrupt()
    {
        PendingInterruptLevel = 0;
        _regs.State.SpcFlags &= ~CpuState.SPC_INTERRUPT;
    }

    /// <summary>
    /// Read integer register r[<paramref name="reg"/>] of the current window, without side effects.
    /// </summary>
    /// <remarks>
    /// For a machine's memory system, which on some boards latches the data of a store that
    /// failed after the CPU went on (the Sun-4c asynchronous error data registers), and reads
    /// that data from the store's rd while the store is still in progress.
    /// </remarks>
    /// <param name="reg">
    /// Register number 0-31 (g0-g7, o0-o7, l0-l7, i0-i7); r[0] reads 0.
    /// </param>
    /// <returns>
    /// The register's value.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="reg"/> is outside 0-31.
    /// </exception>
    public uint ReadIntegerRegister(int reg)
    {
        if ((uint)reg > 31) throw new ArgumentOutOfRangeException(nameof(reg), reg, "SPARC integer registers are r[0]-r[31]");
        return RegisterAccess.ReadReg(ref _regs.State, reg);
    }

    /// <summary>
    /// The memory system reports that the access now in progress failed (for
    /// example a bus timeout: nobody answered the physical address). Enters the
    /// access trap for it, precisely, exactly as a translation fault does:
    /// instruction_access_exception (tt 0x01) when the access is an instruction
    /// fetch, data_access_exception (tt 0x09) otherwise.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Called by a machine from inside the physical bus access (its unmapped-access
    /// handler), while the CPU is still inside the load, store or fetch. The access
    /// then returns the bus's default value, the instruction handler sees
    /// <see cref="CpuState.AccessTrapTaken"/> and writes nothing (SPARC V8 §7.1-7.2).
    /// </para>
    /// <para>
    /// Fetch or data is decided by <see cref="CpuState.Fetching"/>, which is set only while
    /// the CPU fetches the next instruction. A load or store alternate with ASI 0x08 or
    /// 0x09 is a data access, so it enters data_access_exception: the SPARC V8 manual
    /// lists data_access_exception, and not instruction_access_exception, among the traps
    /// of every load and store including the alternate-space forms (Appendix B.1 "Load
    /// Integer Instructions" and B.4 "Store Integer Instructions"), and defines
    /// instruction_access_exception as an error "on an instruction access" (chapter 7).
    /// </para>
    /// <para>
    /// Why 0x01 / 0x09 and not instruction_access_error 0x21 / data_access_error 0x29:
    /// V8 names neither for a bus timeout. The Sun-4c's memory fault handler is entered
    /// through 0x01 and 0x09 and reads the synchronous error register to find the
    /// timeout. The 0x2x types are used on the sun4m only.
    /// </para>
    /// </remarks>
    public void SignalAccessError()
    {
        ref CpuState cpu = ref _regs.State;
        bool isFetch = cpu.Fetching != 0;
        MemoryAccess.RaiseBusError(ref cpu, isFetch);
    }

    /// <summary>
    /// Report an access error on the access in progress: instruction_access_error (tt 0x21) or data_access_error (tt 0x29).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The same call contract as <see cref="SignalAccessError"/> (from inside the physical bus
    /// access or an ASI hook, while the CPU is still inside the load, store or fetch), but the
    /// peremptory error traps of SPARC V8 Table 7-1 instead of the blocking exceptions. A
    /// machine uses it where its hardware manual says so: the TI TMS390S10 microSPARC guide,
    /// Table 10.1, sends a CPU SBus read timeout or error acknowledge to the data access error
    /// trap.
    /// </para>
    /// <para>
    /// Fetch or data is decided by <see cref="CpuState.Fetching"/>, as for
    /// <see cref="SignalAccessError"/>: a load or store alternate is a data access whatever its ASI.
    /// </para>
    /// </remarks>
    public void SignalAccessErrorTrap()
    {
        ref CpuState cpu = ref _regs.State;
        bool isFetch = cpu.Fetching != 0;
        MemoryAccess.RaiseAccessError(ref cpu, isFetch);
    }

    /// <summary>
    /// Report that a store the processor went on after has failed: data_store_error (tt 0x2B) at the next instruction boundary.
    /// </summary>
    /// <remarks>
    /// The trap is deferred, so the saved PC is that of an instruction after the store. While
    /// PSR.ET is 0 it waits and is taken "automatically when traps are re-enabled" (SuperSPARC
    /// "Viking" manual, Sun 800-4510-02, page 113); it comes before every trap but reset (page 116).
    /// </remarks>
    public void SignalDataStoreError()
    {
        _regs.State.SpcFlags |= CpuState.SPC_DATA_STORE_ERROR;
    }

    /// <summary>
    /// True while a data_store_error waits to be taken.
    /// </summary>
    public bool DataStoreErrorPending => (_regs.State.SpcFlags & CpuState.SPC_DATA_STORE_ERROR) != 0;

    // False while all that waits is an interrupt the PSR keeps out. A kernel that writes to the screen at
    // a high PIL has the clock interrupt waiting for thousands of instructions, and those then need
    // nothing done in front of them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool SpecialFlagIsDue(ref CpuState state)
    {
        return state.SpcFlags != CpuState.SPC_INTERRUPT || InterruptIsAllowed(ref state);
    }

    // Whether the pending interrupt level is taken now: V7 and V8, by ET and PIL.
    private bool InterruptIsAllowed(ref CpuState state)
    {
        if (state.Version >= 9 || (state.PSR & CpuState.PSR_ET) == 0)
        {
            return false;
        }
        // Level 15 is the non-maskable level: it is taken whatever PIL holds, and
        // only ET keeps it out (SuperSPARC "Viking" manual, Sun 800-4510-02, page
        // 119: "Requests at levels higher than the current PIL, or equal to 15
        // (non-maskable) will be taken", and page 186). Measured 2026-11-17 on the
        // SS20 OBP 2.25 PROM: it raises soft interrupt 15 with PIL 15 and waits for
        // its level-15 handler to clear it; with "> PIL" only, it waited for ever.
        int pil = (int)((state.PSR & CpuState.PSR_PIL) >> 8);
        return PendingInterruptLevel == 15 || PendingInterruptLevel > pil;
    }

    /// <summary>Returns true if an exception was taken (caller should not fetch/execute).</summary>
    private bool HandleSpecialFlags()
    {
        if (DataStoreErrorPending && (_regs.State.PSR & CpuState.PSR_ET) != 0)
        {
            _regs.State.SpcFlags &= ~CpuState.SPC_DATA_STORE_ERROR;
            ExceptionHandling.Trap32(ref _regs.State, ExceptionHandling.TT_DATA_STORE_ERROR);
            return true;
        }
        if ((_regs.State.SpcFlags & CpuState.SPC_INTERRUPT) != 0 && InterruptIsAllowed(ref _regs.State))
        {
            // The request is a LEVEL, not an event: taking the trap leaves it pending.
            // Trap entry clears ET, so it is not taken again inside the handler; the
            // request goes away only when the device drops its line and the machine
            // calls ClearInterrupt. The Sun-4c's interrupts are level sensitive (S4
            // Chip Set CS p235). This used to clear the request on trap entry, so a
            // level the interrupt register still drove was forgotten whenever its
            // computed level did not change afterwards: measured 2026-10-29 on the
            // IPX, interrupt register IPL 14 with the counter 1 line high and this
            // field 0, no trap in 20 million instructions, and the OpenBoot 2.9
            // console waiting for a timer tick for ever.
            ExceptionHandling.InterruptTrap32(ref _regs.State, PendingInterruptLevel);
            return true;
        }

        return false;
    }
}
