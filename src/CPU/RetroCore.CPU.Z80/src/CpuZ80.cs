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
using RetroCore.Common;

/*
    Reference:
        https://en.wikipedia.org/wiki/Zilog_Z80
        http://www.z80.info/z80-documented.pdf
        https://pastraiser.com/cpu/z80/z80_opcodes.html    (main table)
        https://pastraiser.com/cpu/z80/z80_opcodes_cb.html (CB-prefix — bit manipulation)
        https://pastraiser.com/cpu/z80/z80_opcodes_ed.html (ED-prefix — extended)

    Relationship to Intel 8080:
        The Z80 is a superset of the 8080 — every 8080 opcode is present with the same
        semantics, plus a full shadow register set, IX/IY index registers, bit
        manipulation (CB prefix), block transfer / compare / IO instructions (ED prefix),
        three interrupt modes, undocumented SLL / IXH / IXL / flag-bit-3-5 behaviour that
        many test suites (zexall in particular) validate.

    Verification targets:
        zexdoc / zexall / prelim — the canonical Z80 diagnostic suites.
        CP/M software: WordStar, MBASIC, Turbo Pascal, Multiplan.
*/

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Zilog Z80 CPU.
    /// </summary>
    /// <remarks>
    /// The parts of the class are in files of their own: the fetch of an instruction with its prefixes, the interrupts,
    /// and the run with every bus cycle told to an <see cref="IZ80BusClock"/>. The registers are in
    /// <see cref="Z80Registers"/>, the opcode tables and the instructions in <see cref="Z80Instructionset"/>, and the
    /// text of an instruction comes from <see cref="CpuZ80Disassembler"/>.
    /// </remarks>
    [CpuDescription(
        endian: "LittleEndian",
        addressBits: 16,
        numericPresentation: "Hex",
        callStackConvention: "StackBased",
        stackRegister: "SP")]
    public partial class CpuZ80 : CpuBase
    {
        private readonly Z80Registers _regs;
        private readonly Z80Instructionset _inst;
        private readonly CpuZ80Disassembler _disasm;

        /// <summary>
        /// Constructs a Z80 CPU wired to <paramref name="systemBus"/>.
        /// </summary>
        /// <remarks>
        /// Registers and instruction set are created and assigned directly: no cast, no generic type parameter, no
        /// <c>CpuContext</c>.
        /// </remarks>
        /// <param name="systemBus">
        /// System bus the CPU reads memory and IO through. Must not be null.
        /// </param>
        /// <param name="options">
        /// What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// The options ask for a way of counting clocks the CPU does not have.
        /// </exception>
        public CpuZ80(ISystemBus systemBus, CpuOptions? options = null)
            : base(systemBus, CpuTimings.Normal | CpuTimings.Accurate, options)
        {
            _regs = new Z80Registers();
            CpuRegisters = _regs;           // implicit upcast, not a cast operator
            // Endian flows automatically from [CpuDescription] in CpuBase ctor.
            AddressMask = 0xFFFFu;          // 16-bit address bus

            _dataBus = systemBus;
            _inst = new Z80Instructionset(this, _regs, systemBus);
            _disasm = new CpuZ80Disassembler(this, _regs, systemBus);
        }

        /// <summary>
        /// Strongly-typed accessor for the Z80 register file — instruction handlers read this rather than casting the
        /// base <see cref="CpuBase.CpuRegisters"/> field.
        /// </summary>
        public Z80Registers Registers => _regs;

        /// <summary>
        /// Strongly-typed accessor for the Z80 instruction set — lets external code enumerate registered opcodes across
        /// all seven prefix tables without a cast.
        /// </summary>
        public Z80Instructionset Instructionset => _inst;

        /// <summary>
        /// Strongly-typed accessor for the Z80 disassembler — tooling can request a formatted instruction without going
        /// through the abstract <see cref="DisassemblerBase"/> surface.
        /// </summary>
        public CpuZ80Disassembler Disassembler => _disasm;

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <inheritdoc/>
        public override bool TryGetStackPointer(out uint address)
        {
            address = _regs.State.SP;
            return true;
        }

        /// <summary>
        /// Where "step over" stops: the address after the instruction when it calls a subroutine.
        /// CALL, CALL cc and RST do.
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

        /// <inheritdoc/>
        /// <remarks>
        /// The stack and the vector table of interrupt mode 2 are data too. The bytes of an instruction are not, wherever
        /// it reads them.
        /// </remarks>
        public override bool WatchLogicalAccesses(MemoryAccessedHandler? handler)
        {
            _dataBus = DataBusFor(handler);
            UseDataBus();
            return true;
        }

        /// <summary>
        /// Hardware-reset the CPU — delegates to base (clears IRQ latch, StopMode, counters) then resets the Z80
        /// register file.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _regs.ResetRegs();
        }

        /// <summary>
        /// Runs exactly one Z80 instruction, or accepts one interrupt.
        /// </summary>
        /// <remarks>
        /// Fetches at <c>PC</c>, decodes (including prefix bytes), advances <c>PC</c> past the instruction's bytes,
        /// dispatches to the handler, then accounts the cycles on the base CPU counters. Not virtual, so the JIT can
        /// inline through it.
        /// </remarks>
        /// <returns>
        /// The T-states used; 0 when a breakpoint stopped the CPU first.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            // A machine whose hardware can hold the CPU back has given it a clock: then every bus cycle is run
            // and told by itself (CpuZ80.BusClock.cs). Without one this is a single test of a field.
            if (_busClock != null) return ExecuteOneClocked();

            // BP check at the top — single source of truth. See Cpu8080.cs
            // header note. Zero hot-path cost when no debugger is attached.
            if (CheckBreakpointAndHaltIfHit()) return 0;

            // Interrupt sampling happens at instruction boundary — any pending
            // NMI or serviceable INT delivers before the next fetch.
            // After EI, or after a prefix that another prefix made useless, a maskable interrupt
            // waits for one instruction more (see IntHeldForOneInstruction).
            bool intHeld = _regs.State.IntHeldForOneInstruction;
            _regs.State.IntHeldForOneInstruction = false;
            if (_regs.State.NmiPending
                || ((_regs.State.IntPending || _regs.State.IntLineActive) && _regs.State.IFF1 && !intHeld))
            {
                _regs.State.Cycles = 0;
                CountRefresh(1);
                CheckForInterrupt();
                int preFetchCycles = _regs.State.Cycles;
                AccountInstruction(preFetchCycles);
                return preFetchCycles;
            }

            uint currentPc = _regs.State.PC;

            // Fetch (pooled Z80FetchedInstruction, zero allocation).
            Z80FetchedInstruction? fetched = FetchInstruction(currentPc);
            CountRefresh(fetched != null && fetched.HasPrefix && !fetched.IsLostPrefix ? 2 : 1);
            if (fetched != null && fetched.IsLostPrefix)
            {
                // Only the first prefix is used up, in its own 4 T-state fetch. The next one starts
                // the instruction, and no maskable interrupt comes between the two.
                _regs.State.PC = (ushort)((currentPc + 1) & AddressMask);
                _regs.State.IntHeldForOneInstruction = true;
                AccountInstruction(4);
                return 4;
            }
            if (fetched == null || fetched.instruction == null)
            {
                // Null instruction handling depends on whether a prefix was
                // consumed. Unregistered ED slots are 2-byte 8-cycle NOPs per
                // Zilog documented behaviour (silicon swallows the two bytes
                // and does nothing). Unprefixed unknowns are illegal — treat
                // as a 4-cycle NOP so the CPU doesn't stall, and log.
                int advance = 1;
                int nopCycles = 4;
                if (fetched != null && fetched.InstructionSize >= 2)
                {
                    advance = fetched.InstructionSize;
                    nopCycles = fetched.HasPrefix ? 8 : 4;
                }
                else
                {
                    Logger.Log($"[CPU Z80] Unimplemented opcode at {currentPc:X4} — treated as NOP", Logger.LogLevel.Error);
                }
                _regs.State.PC = (ushort)((currentPc + advance) & AddressMask);
                AccountInstruction(nopCycles);
                return nopCycles;
            }

            _regs.FetchedInstruction = fetched;
            Z80Instruction inst = fetched.Instruction!;
            int cycles = inst.Cycles;
            // Prefix fallbacks paid 4 T-states for the prefix fetch before
            // landing on the main-table handler — add them back now.
            if (fetched.IsPrefixFallback) cycles += 4;
            _regs.State.Cycles = cycles;

            // Tracer hook — fast inline gate.
            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent(currentPc, fetched.OpCode, fetched.InstructionSize, inst.Flags, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            // Advance PC past the entire instruction (including prefix +
            // operand bytes) and dispatch.
            _regs.State.PC = (ushort)((currentPc + fetched.InstructionSize) & AddressMask);
            inst.Execute!.Invoke();

            if (trace)
            {
                TraceInstruction(in evt, CpuTraceStage.AfterExecution);
            }

            int actualCycles = _regs.State.Cycles;
            AccountInstruction(actualCycles);
            _regs.State.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return actualCycles;
        }

        // Bytes of the call at pc, 0 when the instruction is not a call.
        private uint CallLength(uint pc)
        {
            byte opcode = ReadByteForDebugger(pc);
            if (opcode == 0xCD || (opcode & 0xC7) == 0xC4) return 3;    // CALL nn, CALL cc,nn
            return (opcode & 0xC7) == 0xC7 ? 1u : 0u;                   // RST p
        }

        /// <summary>
        /// Counts first machine cycles in R.
        /// </summary>
        /// <remarks>
        /// One for each opcode or prefix byte that is fetched as such, and one when an interrupt is taken. DD CB and FD
        /// CB count two, their last two bytes none. Bit 7 stays as LD R,A left it ("The Undocumented Z80 Documented",
        /// 6.1; Zilog UM008011-0816 p. 3).
        /// </remarks>
        /// <param name="cycles">
        /// How many to count.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void CountRefresh(int cycles)
        {
            byte r = _regs.State.R;
            _regs.State.R = (byte)((r & 0x80) | ((r + cycles) & 0x7F));
        }
    }
}
