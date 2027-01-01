//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;

// TODO: Double check all 8085 details
// https://github.com/EtchedPixels/EmulatorKit/blob/master/intel_8085_emulator.c#L394

/*
    Reference:
        Intel, MCS-80/85 Family User's Manual, January 1983 (8085: chapter 2, 8080: chapter 4,
        instructions and clock states of both: chapter 5)

        https://en.wikipedia.org/wiki/Intel_8080
        https://en.wikipedia.org/wiki/Intel_8085

        https://sbc-85.com/download/8085-reference-card-hex/

    8080 Instruction Set
        https://www.pastraiser.com/cpu/i8080/i8080_opcodes.html

    8085 Instruction Set
        https://www.pastraiser.com/cpu/i8085/i8085_opcodes.html

    8085 Instruction Set, PDF with details
        https://gpbarkot.org.in/download/file/ihoN4LlRHP.pdf

    Diff 8080 and z80
        https://retrocomputing.stackexchange.com/questions/1610/how-did-the-z80-instruction-set-differ-from-the-8080

    Diff 8085 vs 8080 (essential: more interrupt pins)
        https://www.geeksforgeeks.org/difference-between-8080-and-8085-microprocessor/

    Diff 8080 and 8086
        https://www.quora.com/What-is-the-difference-between-8080-and-8086

    CPU Tests: (All tests run successfully)
        https://altairclone.com/downloads/cpu_tests/

    Code reference (C# Implementation has been verified against these emulators in addition to test programs)
        https://github.com/omerjerk/i8080-emu/blob/master/8080emu.c
        https://github.com/mamedev/mame/blob/master/src/devices/cpu/i8085/i8085.cpp
        https://github.com/EtchedPixels/RC2014/blob/master/intel_8085_emulator.c
        https://github.com/superzazu/8080
*/

namespace RetroCore.CPU.Intel8080
{
    /// <summary>
    /// Intel 8080 / 8085 CPU — shell implementation.
    ///
    /// <para>This class is the entry point for the CPU.Intel8080 NuGet package.
    /// It inherits <see cref="CpuBase"/>, owns strongly-typed fields for its
    /// <see cref="Intel8080Registers"/> and future instruction set / disassembler,
    /// and reads a <see cref="CpuDescriptionAttribute"/> for its metadata. No
    /// <c>CpuContext</c>, no generic type parameters, no runtime casts — matches
    /// PACKAGE-STANDARD.md §6.12.</para>
    ///
    /// <para><b>State of the port.</b> This initial drop brings across the
    /// architectural scaffolding (registers, instruction POCOs, fetched-instruction
    /// type) and proves the new <see cref="CpuBase"/>/<see cref="RegistersBase"/>
    /// inheritance works end-to-end. The opcode dispatch table, instruction
    /// implementations, fetch/decode pipeline, and disassembler are ported in
    /// subsequent commits so each layer lands reviewable on its own.</para>
    /// </summary>
    [CpuDescription(
        endian: "LittleEndian",
        addressBits: 16,
        numericPresentation: "Hex",
        callStackConvention: "StackBased",
        stackRegister: "SP")]
    public partial class Cpu8080 : CpuBase
    {
        /// <summary>
        /// CPU silicon variant — the flag layout, unused-bit handling, and cycle
        /// counts of a handful of opcodes differ between the 8080 and the 8085.
        /// </summary>
        public enum CpuType
        {
            /// <summary>Intel 8080 — the original 1974 part.</summary>
            Cpu8080,

            /// <summary>Intel 8085 — adds dedicated interrupt pins (RST5.5/6.5/7.5, TRAP) and a handful of new opcodes.</summary>
            CPU8085,

            /// <summary>
            /// CA80C85B of Calmos, Newbridge and Tundra. It is the same as <see cref="CPU8085"/> here:
            /// its maker calls it fully compatible and documents the ten extra instructions.
            /// </summary>
            CPU80C85B
        }

        private readonly CpuType _cpuType;
        private readonly Intel8080Registers _regs;
        private readonly Intel8080Instructionset _inst;
        private readonly Cpu8080Disassembler _disasm;

        /// <summary>
        /// Set by conditional-branch handlers (Jcc, Ccc, Rcc) to signal whether the
        /// branch was actually taken. Read by the <see cref="RetroCore.Debugger.Abstractions.ICallStackTracker"/>
        /// (when attached) so conditional CALL / RET instructions only push / pop
        /// the debugger-side call stack when the branch actually occurred. Always
        /// re-assigned at the top of each conditional handler — stale values are
        /// never observed.
        /// </summary>
        public bool BranchTaken;
        /// <summary>
        /// Reads the 8085 SID (serial input data) pin. Sampled by RIM into bit 7 of A.
        /// </summary>
        /// <returns>
        /// True when the pin is high.
        /// </returns>
        public delegate bool SerialInputRead();

        /// <summary>
        /// Drives the 8085 SOD (serial output data) pin. Called by SIM when bit 6 of A (SOE) is set.
        /// </summary>
        /// <param name="level">
        /// The new pin level, bit 7 of A.
        /// </param>
        public delegate void SerialOutputWrite(bool level);

        /// <summary>
        /// The board's SID pin driver. When null, RIM falls back to reading I/O port 0xFFFF on the bus
        /// (the legacy wiring) and treats any non-zero byte as a high pin.
        /// </summary>
        public SerialInputRead? OnSerialInput;

        /// <summary>
        /// The board's SOD pin sink. When null, SIM falls back to writing I/O port 0xFFFF on the bus
        /// (the legacy wiring).
        /// </summary>
        public SerialOutputWrite? OnSerialOutput;

        /// <summary>Strongly-typed accessor for the 8080 register file — instruction handlers use this rather than casting the base <c>CpuRegisters</c> field.</summary>
        public Intel8080Registers Registers => _regs;

        /// <summary>Strongly-typed accessor for the 8080 instruction set — lets external code enumerate registered opcodes without a cast.</summary>
        public Intel8080Instructionset Instructionset => _inst;

        /// <summary>Strongly-typed accessor for the 8080 disassembler — tracers / debugger UI / tests format instructions without a cast.</summary>
        public Cpu8080Disassembler Disassembler => _disasm;

        /// <inheritdoc/>
        public override bool TryGetStackPointer(out uint address)
        {
            address = _regs.State.SP;
            return true;
        }

        /// <summary>
        /// Where "step over" stops: the address after the instruction when it calls a subroutine.
        /// CALL, the conditional calls and RST do.
        /// </summary>
        /// <param name="address">
        /// The address after the call; 0 when there is no call.
        /// </param>
        /// <returns>
        /// True when the next instruction is a call.
        /// </returns>
        public override bool TryGetStepOverTarget(out uint address)
        {
            uint pc = BreakpointAddress;
            uint length = CallLength(pc);
            address = length == 0 ? 0 : (pc + length) & 0xFFFF;
            return length != 0;
        }

        // Bytes of the call at pc, 0 when the instruction is not a call.
        private uint CallLength(uint pc)
        {
            byte opcode = ReadByteForDebugger(pc);
            if (opcode == 0xCD || (opcode & 0xC7) == 0xC4) return 3;    // CALL, Ccc
            if ((opcode & 0xC7) == 0xC7) return 1;                      // RST n
            // The unused codes: three more CALLs on the 8080; the 8085 has other instructions there,
            // and RSTV, which calls when V is set.
            if (_cpuType == CpuType.Cpu8080) return opcode == 0xDD || opcode == 0xED || opcode == 0xFD ? 3u : 0u;
            return opcode == 0xCB ? 1u : 0u;
        }

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>Reports which silicon variant this CPU instance is emulating — set at construction time and immutable.</summary>
        public CpuType Variant => _cpuType;

        /// <summary>
        /// Construct an Intel 8080 (or 8085 when <paramref name="cpuType"/> is specified)
        /// wired to <paramref name="systemBus"/>. The registers and instruction set
        /// are created and assigned directly — no cast, no generic type parameter,
        /// no <c>CpuContext</c>. Matches PACKAGE-STANDARD.md §6.12.
        /// </summary>
        /// <param name="systemBus">System bus the CPU reads memory and IO through. Must not be null.</param>
        /// <param name="cpuType">Silicon variant to emulate. Defaults to the Intel 8080.</param>
        /// <param name="options">What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.</param>
        /// <exception cref="NotSupportedException">The options ask for a way of counting clocks the CPU does not have.</exception>
        public Cpu8080(ISystemBus systemBus, CpuType cpuType = CpuType.Cpu8080, CpuOptions? options = null)
            : base(systemBus, CpuTimings.Normal, options)
        {
            _cpuType = cpuType;
            _regs = new Intel8080Registers(cpuType);
            CpuRegisters = _regs;           // implicit upcast, not a runtime cast
            // Endian flows automatically from [CpuDescription] in CpuBase ctor.
            AddressMask = 0xFFFFu;          // 16-bit address bus

            _inst = new Intel8080Instructionset(this, _regs, systemBus, cpuType);
            _disasm = new Cpu8080Disassembler(this, _regs, systemBus);
        }

        /// <summary>
        /// Clocks <see cref="ExecuteOne"/> lets pass at a time while the CPU is halted: one halt
        /// state, because interrupts are sampled in every one of them.
        /// </summary>
        /// <remarks>
        /// Source: Intel, MCS-80/85 Family User's Manual, January 1983: page 2-16 for the 8085, pages
        /// 4-13 and 4-14 (figure 4-11) for the 8080.
        /// </remarks>
        private const int HaltStateClocks = 1;

        /// <inheritdoc/>
        /// <remarks>
        /// The stack is data too.
        /// </remarks>
        public override bool WatchLogicalAccesses(MemoryAccessedHandler? handler)
        {
            _inst.DataBus = DataBusFor(handler);
            return true;
        }

        /// <summary>Hardware-reset the CPU — delegates to base (clears IRQ latch, StopMode, counters) then resets the 8080 register file.</summary>
        public override void Reset()
        {
            base.Reset();
            _regs.ResetRegs();
        }

        /// <summary>
        /// Retire exactly one 8080 instruction: fetch at <c>PC</c>, decode, advance
        /// <c>PC</c> past the instruction bytes, invoke the handler, and account
        /// cycles + instruction counts on both the registers (legacy handlers read
        /// <c>_regs.Cycles</c> / <c>_regs.TotalInstructionsExecuted</c>) and the
        /// base CPU counters. Returns the number of cycles the retired instruction
        /// consumed.
        ///
        /// <para><b>Not virtual</b> per §6.9 of the package standard — the concrete
        /// CPU keeps its execute loop non-virtual so the JIT can inline through.
        /// Machines call this directly on a typed <see cref="Cpu8080"/> field.</para>
        ///
        /// <para>Trace hook: if a tracer is attached and enabled (<see cref="CpuBase.TraceActive"/>),
        /// the method calls <c>TraceInstruction(BeforeExecution)</c> before dispatch
        /// and <c>TraceInstruction(AfterExecution)</c> afterward so the tracer can
        /// diff pre/post register state.</para>
        /// </summary>
        /// <returns>
        /// Cycles consumed by this instruction (0 on invalid fetch), plus those of the interrupt
        /// entry when an interrupt was taken just before it. While the CPU is halted after HLT no
        /// instruction is run or counted and it returns the one cycle of a halt state.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            // Honor DAP instruction breakpoints BEFORE fetching the next
            // opcode. Inlined from CpuBase; null-checked Debugger field so
            // the hot path is one predicted-not-taken branch when no
            // debugger is attached. This is the SINGLE source of truth for
            // breakpoint enforcement — machines don't need to know about
            // BPs, they just call ExecuteOne and trust the CPU to halt
            // itself if a BP fires. Returns 0 cycles when halted (no
            // instruction executed). Not after HLT: PC then stands on the next
            // instruction, which runs only when an interrupt handler returns to it.
            if ((_regs.State.stopMode & StopMode.WAIT) == 0 && CheckBreakpointAndHaltIfHit()) return 0;

            // Service any pending interrupt between instruction boundaries —
            // matches the silicon's interrupt-sampling window. Cheap when no
            // interrupt is pending (single int compare + early return inside
            // CheckForInterrupt); full dispatch only fires when the latch has
            // a bit set.
            int interruptClocks = 0;
            if (_regs.InterruptPending != 0)
            {
                interruptClocks = CheckForInterrupt();
                // Counted before the handler's first instruction is traced, so the trace shows that
                // instruction starting after the entry.
                AccountCycles(interruptClocks);

                // The interrupt moved PC, and the check above was for the interrupted instruction.
                if (interruptClocks != 0 && CheckBreakpointAndHaltIfHit()) return interruptClocks;
            }

            // Halted, and no interrupt ended it: time goes on and no instruction is run.
            if ((_regs.State.stopMode & StopMode.WAIT) != 0)
            {
                AccountCycles(HaltStateClocks);
                return interruptClocks + HaltStateClocks;
            }

            uint currentPc = _regs.PC;

            // Fetch + decode — reuses the pooled Intel8080FetchedInstruction,
            // zero allocations on the hot path.
            Intel8080FetchedInstruction? fetched = FetchInstruction(currentPc);
            if (fetched == null || fetched.instruction == null)
            {
                return interruptClocks;
            }

            _regs.fetchedInstructionRef = fetched;

            // Pick the right cycle table for the silicon variant — branch is
            // branch-predictor friendly because _cpuType is immutable per CPU instance.
            Intel8080Instruction inst = fetched.Instruction!;
            int cycles = _cpuType != CpuType.Cpu8080 ? inst.Cycles8085 : inst.Cycles;
            _regs.Cycles = cycles;

            // Handle EI delayed interrupt enable - BEFORE executing the fetched instruction.
            if (_regs.InterruptEnablePending)
            {
                _regs.InterruptEnable = true;
                _regs.InterruptEnablePending = false;
            }

            // Trace hook — the caller pays one field-read + AND when tracing is off.
            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent(currentPc, fetched.OpCode, fetched.InstructionSize, inst.Flags, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            // Advance PC past this instruction's bytes, then dispatch.
            _regs.PC = (uint)((currentPc + fetched.InstructionSize) & AddressMask);
            inst.Execute!.Invoke();

            if (trace)
            {
                TraceInstruction(in evt, CpuTraceStage.AfterExecution);
            }

            // Pick up the handler's post-dispatch cycle count — conditional-branch
            // handlers (Jcc / Ccc / Rcc) bump `_regs.Cycles += 6` when the branch
            // actually taken, and a few other handlers adjust it too. The base
            // table value was the *minimum*; the handler-adjusted value is the
            // truth. Using the pre-dispatch value here under-counted cycles by
            // 6 per taken conditional branch — a measurable drift on real
            // diagnostic binaries (~2% cumulative on 8080PRE / TST8080).
            int actualCycles = _regs.Cycles;
            AccountInstruction(actualCycles);
            _regs.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return interruptClocks + actualCycles;
        }
    }
}
