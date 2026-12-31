// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using PPCBase = RetroCore.CPU.Base.CpuBase;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// PowerPC CPU emulator.
/// Wraps CpuState and provides the execution loop, reset, and dispatch.
///
/// Inherits from <see cref="RetroCore.CPU.Base.CpuBase"/> for cross-CPU
/// state (Bus, StopMode, TotalCycles, IDebuggerHost, IRQ latch). ExecuteOne / ExecuteMany /
/// fetch / dispatch remain non-virtual on this concrete class so the JIT can inline through
/// them — the base class deliberately exposes no abstract execute method to keep the hot
/// path free of virtual-dispatch overhead (see PACKAGE-STANDARD.md §6).
/// </summary>
[RetroCore.CPU.Base.CpuDescription(
    endian: "BigEndian",
    addressBits: 32,
    numericPresentation: "Hex",
    callStackConvention: "LinkRegister",
    stackRegister: "R1",
    linkRegister: "LR")]
public partial class PowerPCCpu : PPCBase
{
    private CpuState _state;
    private readonly CpuLevel _level;
    private readonly PowerPCDisassembler _disassembler;

    /// <summary>Direct access to CPU state for debugging and testing.</summary>
    public ref CpuState State => ref _state;

    /// <summary>The CPU level this instance was initialized with.</summary>
    public CpuLevel Level => _level;

    /// <summary>
    /// CPU-agnostic disassembler used by the debugger UI, listing generator, and the
    /// unified execution-trace ring. Wraps the static <see cref="PowerPCDisassembler"/>
    /// formatter and reads instruction words with <see cref="RetroCore.CPU.Base.CpuBase.ReadCode32ForDebugger"/>.
    /// </summary>
    public override RetroCore.CPU.Base.DisassemblerBase? DebuggerDisassembler => _disassembler;

    /// <summary>Pending external interrupt level (0 = none).</summary>
    public int PendingInterrupt;

    /// <summary>
    /// Create a new PowerPC CPU emulator.
    /// </summary>
    /// <param name="bus">System bus for memory access.</param>
    /// <param name="level">Which processor of the family it is.</param>
    /// <param name="options">What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.</param>
    /// <exception cref="NotSupportedException">The options ask for a way of counting clocks the CPU does not have.</exception>
    public PowerPCCpu(ISystemBus bus, CpuLevel level = CpuLevel.G3_750, CpuOptions? options = null)
        : base(bus, CpuTimings.Fast, options)
    {
        _level = level;
        _state = default;
        _state.Bus = bus;
        _state.Level = level;

        // Set PVR based on level
        _state.PVR = level switch
        {
            CpuLevel.PPC601 => 0x00010001,
            CpuLevel.PPC603 => 0x00030001,
            CpuLevel.PPC604 => 0x00040001,
            CpuLevel.G3_750 => 0x00080200,
            CpuLevel.G4_7400 => 0x000C0200,
            CpuLevel.G4_7450 => 0x80000200,
            _ => 0x00080200,
        };

        // MSR: start in supervisor mode with FP enabled
        _state.MSR = 0x00002030; // FP + IR + DR (basic supervisor)

        DispatchTable.Build(level);

        // CpuBase.CpuRegisters — debugger/UI view over the mutable CpuState struct.
        // Properties on PowerPCRegisters read through to _state, so the register window
        // always shows live values without any copy.
        CpuRegisters = new PowerPCRegisters(this);

        _disassembler = new PowerPCDisassembler(this);
    }

    /// <summary>
    /// Create a new PowerPC CPU emulator without bus (for testing only).
    /// The base-class Bus reference is null in this path — callers must not execute
    /// instructions until they assign a real bus.
    /// </summary>
    public PowerPCCpu()
        : base(null!)
    {
        _level = CpuLevel.G3_750;
        _state = default;
        _state.Level = _level;
        _state.PVR = 0x00080200;
        _state.MSR = 0x00002030;
        DispatchTable.Build(_level);
        CpuRegisters = new PowerPCRegisters(this);

        _disassembler = new PowerPCDisassembler(this);
    }

    /// <summary>
    /// Reset the CPU. Loads PC from reset vector (0x00000100).
    /// </summary>
    public override void Reset()
    {
        base.Reset();

        if (_state.Bus == null) return;

        _state.MSR = 0x00000040; // IP=0, supervisor, FP disabled
        _state.PC = 0xFFF00100;  // Reset vector (with IP=1 in MSR)
        _state.HaltedFlag = 0;
        _state.SpcFlags = 0;
        _state.ReservationValid = 0;
    }

    /// <summary>
    /// Execute a single instruction. Returns cycle count.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ExecuteOne()
    {
        if (_state.HaltedFlag != 0)
            return 1;

#if CYCLE_ACCURATE
        _state.Cycles = 0;
#endif

        _state.PPC = _state.PC;

        // Check for pending interrupts (must return immediately after taking exception)
        if (_state.SpcFlags != 0 && HandleSpecialFlags())
        {
            // Exception was taken; don't fetch/execute this cycle
#if CYCLE_ACCURATE
            _state.TotalCycles += _state.Cycles;
            return _state.Cycles;
#else
            _state.TotalCycles++;
            return 1;
#endif
        }

        // Fetch 32-bit instruction
        uint instr = MemoryAccess.FetchInstruction(ref _state);
        _state.IR = instr;

        // Unified trace hook — the caller pays one field-read + AND when tracing is off.
        // The PC column tracks the executing instruction (PPC), matching the disassembly
        // address; the opcode is the fetched 32-bit word (IR); PowerPC instructions are
        // a fixed 4 bytes wide.
        bool trace = TraceActive;
        CpuTraceEvent evt = default;
        if (trace)
        {
            evt = new CpuTraceEvent(_state.PPC, _state.IR, 4, InstructionFlags.None, this);
            TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
        }

        // Two-level dispatch: primary opcode bits 0-5
        int primary = (int)(instr >> 26);
        DispatchTable.Primary[primary](ref _state, instr);

        if (trace)
        {
            TraceInstruction(in evt, CpuTraceStage.AfterExecution);
        }

        // Account the retired instruction on the base CPU counters (normal retire path
        // only — the halt and exception early-returns above do not reach here).
        AccountInstruction(1);

#if CYCLE_ACCURATE
        _state.TotalCycles += _state.Cycles;
        return _state.Cycles;
#else
        _state.TotalCycles++;
        return 1;
#endif
    }

    /// <summary>
    /// Execute instructions until target cycle count is reached.
    /// </summary>
    public long ExecuteMany(int targetCycles)
    {
        long start = _state.TotalCycles;
        long end = start + targetCycles;

        while (_state.TotalCycles < end && _state.HaltedFlag == 0)
        {
            ExecuteOne();
        }

        return _state.TotalCycles - start;
    }

    /// <summary>
    /// Signal an external interrupt (PowerPC-specific overload — no args; for polymorphic
    /// callers use <see cref="PPCBase.RaiseInterrupt(Base.IrqType)"/>).
    /// </summary>
    public void RaiseInterrupt()
    {
        _state.SpcFlags |= CpuState.SPC_INTERRUPT;
    }

    /// <summary>
    /// Clear external interrupt (PowerPC-specific overload — no args).
    /// </summary>
    public void ClearInterrupt()
    {
        _state.SpcFlags &= ~CpuState.SPC_INTERRUPT;
    }

    /// <summary>Returns true if an exception was taken (caller should not fetch/execute).</summary>
    private bool HandleSpecialFlags()
    {
        // External interrupt: MSR[EE] must be set (bit 15)
        if ((_state.SpcFlags & CpuState.SPC_INTERRUPT) != 0 && (_state.MSR & 0x00008000) != 0)
        {
            _state.SpcFlags &= ~CpuState.SPC_INTERRUPT;
            ExceptionHandling.RaiseException(ref _state, 0x00500); // External interrupt vector
            return true;
        }

        // Decrementer
        if ((_state.SpcFlags & CpuState.SPC_DECREMENTER) != 0 && (_state.MSR & 0x00008000) != 0)
        {
            _state.SpcFlags &= ~CpuState.SPC_DECREMENTER;
            ExceptionHandling.RaiseException(ref _state, 0x00900);
            return true;
        }

        return false;
    }
}
