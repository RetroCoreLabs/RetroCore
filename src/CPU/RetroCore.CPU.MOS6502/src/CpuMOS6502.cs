//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;

/*
    References:

        Datasheet / programming manual
            http://archive.6502.org/datasheets/mos_6500_mpu_preliminary_may_1976.pdf
            http://www.6502.org/tutorials/65c02opcodes.html
            http://archive.6502.org/datasheets/wdc_w65c02s_mar_2000.pdf

        Opcode reference (illegal / undocumented set)
            https://www.masswerk.at/6502/6502_instruction_set.html
            http://www.oxyron.de/html/opcodes02.html

        Decimal-mode details (ADC / SBC on NMOS vs CMOS)
            http://www.6502.org/tutorials/decimal_mode.html

        Test suites used to verify correctness
            https://github.com/TomHarte/ProcessorTests/tree/main/6502   (SingleStepTests)
            https://github.com/Klaus2m5/6502_65C02_functional_tests     (Klaus Dormann)

        Reference emulators cross-checked against
            MAME src/devices/cpu/m6502/*
            lib6502, py65
            VICE (Commodore 64 reference implementation)
*/

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// MOS Technology 6502 / WDC 65C02 CPU — shell implementation.
    ///
    /// <para>This class is the entry point for the <c>CPU.MOS6502</c> NuGet package.
    /// It inherits <see cref="CpuBase"/>, owns strongly-typed fields for its
    /// <see cref="MOS6502Registers"/> (and — once phases 7 / 9 land — its
    /// <c>MOS6502Instructionset</c> and <c>CpuMOS6502Disassembler</c>), and reads a
    /// <see cref="CpuDescriptionAttribute"/> for its metadata. No <c>CpuContext</c>,
    /// no generic type parameters, no runtime casts — matches PACKAGE-STANDARD.md
    /// §6.12.</para>
    ///
    /// <para><b>State of the port.</b> This initial drop brings across the architectural
    /// scaffolding (<see cref="CpuLevel6502"/>, <see cref="CpuState6502"/>,
    /// <see cref="MOS6502Registers"/>, <see cref="MOS6502Instruction"/>,
    /// <see cref="MOS6502FetchedInstruction"/>, <see cref="AddressingMode"/>) and proves
    /// the new <see cref="CpuBase"/> / <see cref="RegistersBase"/> inheritance works
    /// end-to-end. The opcode dispatch tables, fetch / decode pipeline, interrupt
    /// service, instruction implementations, and disassembler are ported in subsequent
    /// commits so each layer lands reviewable on its own (see <c>src/docs/README.md</c>
    /// for the layer status table).</para>
    ///
    /// <para><b>Variant selection</b>: passed into the constructor via
    /// <see cref="CpuLevel6502"/>. The variant is stored in the registers struct and is
    /// never mutated at runtime — the dispatch loop reads it once per instruction to
    /// pick the CMOS cycle count when relevant, but never reroutes dispatch based on
    /// variant.</para>
    /// </summary>
    [CpuDescription(
        endian: "LittleEndian",
        addressBits: 16,
        numericPresentation: "Hex",
        callStackConvention: "StackBased",
        stackRegister: "SP")]
    public partial class CpuMOS6502 : CpuBase
    {
        private readonly CpuLevel6502 _cpuLevel;
        private readonly MOS6502Registers _regs;
        private readonly MOS6502Instructionset _inst;
        private readonly CpuMOS6502Disassembler _disasm;

        /// <summary>
        /// Set by conditional-branch handlers (<c>Bcc</c>, <c>BBRx</c>, <c>BBSx</c>) to
        /// signal whether the branch was actually taken. The tracer (when attached)
        /// reads this so conditional transfers only affect its synthetic call-stack
        /// when the branch actually fires. Always re-assigned at the top of each
        /// conditional handler — stale values are never observed.
        /// </summary>
        public bool BranchTaken;

        /// <summary>
        /// State of the RDY input pin. When held low the CPU stalls — used by the
        /// C64 VIC-II to "steal" cycles during a bad line. See <see cref="SetRdy"/>.
        /// </summary>
        private bool _rdy = true;

        /// <summary>
        /// Per-address gate for <see cref="RegisterPcTrap"/>: a 64 KB bool map so the
        /// execute loop can test "is there a trap at this PC?" with a single array
        /// read. <c>null</c> until the first trap is registered, so the cold path
        /// (no traps) costs nothing.
        /// </summary>
        private bool[]? _pcTrapMap;

        /// <summary>The registered PC-trap handlers, keyed by trap address. Created lazily alongside <see cref="_pcTrapMap"/>.</summary>
        private System.Collections.Generic.Dictionary<ushort, PcTrapHandler>? _pcTraps;

        /// <summary>
        /// Handler for a host PC trap. Invoked at the instruction boundary when the
        /// program counter reaches a <see cref="RegisterPcTrap"/> address, before the
        /// real instruction is fetched.
        /// </summary>
        /// <remarks>
        /// Return <c>true</c> to claim the address: the handler must have already moved
        /// the program counter (typically by emulating an RTS) and set any result
        /// registers, and the real instruction at the trap address is skipped this step.
        /// Return <c>false</c> to decline (for example a KERNAL LOAD trap that only
        /// handles disk devices declines for the tape device), in which case the real
        /// instruction executes normally.
        /// </remarks>
        /// <returns><c>true</c> when the trap was handled; <c>false</c> to fall through to the real instruction.</returns>
        public delegate bool PcTrapHandler();

        /// <summary>
        /// Current RDY pin level (true = ready, false = stalled).
        /// </summary>
        public bool Rdy
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _rdy;
        }

        /// <summary>
        /// Drive the RDY input pin. While RDY is low the CPU is frozen and
        /// <see cref="ExecuteOne"/> consumes one stall cycle per call without
        /// retiring an instruction — the model the C64 VIC-II uses to halt the 6510
        /// for the duration of a bad line (≈40–43 cycles).
        /// </summary>
        /// <remarks>
        /// On real silicon RDY only halts the CPU on read cycles, so a 6510 can still
        /// complete up to three pending write cycles after RDY drops. This
        /// instruction-stepped core freezes between whole instructions instead, which
        /// is the standard batched-emulation approximation and is sufficient for bad
        /// line timing; it does not reproduce the "three writes after RDY" edge case.
        /// </remarks>
        /// <param name="ready">New RDY level — false stalls the CPU, true resumes it.</param>
        public void SetRdy(bool ready) => _rdy = ready;

        /// <summary>
        /// Pulse the hardware <b>SO</b> (Set-Overflow) input pin — an asynchronous edge that
        /// forces the processor-status <b>V</b> (overflow) flag to 1. SO can only <i>set</i> V,
        /// never clear it (a high-to-low transition on the SO pin latches V; there is no pin
        /// edge that resets it — only an instruction such as <c>CLV</c> clears V).
        /// </summary>
        /// <remarks>
        /// This is a genuine 6502 pin, not present on every host machine but central to the
        /// Commodore disk-drive read loop: the 1541/1571 disk controller wires the drive's
        /// "BYTE READY" signal from the read-head shift register to the SO pin, so the drive
        /// ROM polls a fresh GCR byte with a tight <c>BVC *</c> ("branch while overflow clear")
        /// wait and a following <c>CLV</c>. See the VICE 1541 read path
        /// (<c>src/drive/iecieee/via2d.c</c> → <c>drive_cpu_set_overflow</c>), whose comment
        /// records that "the V flag bit can be asserted (but not negated) when SO changes from
        /// 1 to 0" — exactly the set-only semantics modelled here. Harmless on any machine that
        /// never calls it.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetOverflow() => _regs.State.V = true;

        /// <summary>
        /// Register a host trap at a program-counter address. When execution reaches
        /// <paramref name="address"/> the <paramref name="handler"/> runs at the
        /// instruction boundary, before the real instruction is fetched.
        /// </summary>
        /// <remarks>
        /// This is the hook the C64 KERNAL LOAD/SAVE HLE fast-path uses: trap the
        /// published KERNAL entry (<c>$FFD5</c> LOAD), service the request in host
        /// code, then RTS. Traps survive <see cref="Reset"/> because they are host
        /// configuration, not CPU state. Registering the same address twice replaces
        /// the handler.
        /// </remarks>
        /// <param name="address">Program-counter address to trap.</param>
        /// <param name="handler">Handler invoked when the program counter reaches <paramref name="address"/>.</param>
        public void RegisterPcTrap(ushort address, PcTrapHandler handler)
        {
            _pcTrapMap ??= new bool[0x10000];
            _pcTraps ??= new System.Collections.Generic.Dictionary<ushort, PcTrapHandler>();
            _pcTrapMap[address] = true;
            _pcTraps[address] = handler;
        }

        /// <summary>Remove a trap previously registered with <see cref="RegisterPcTrap"/>.</summary>
        /// <param name="address">The trap address to clear.</param>
        public void ClearPcTrap(ushort address)
        {
            if (_pcTrapMap != null)
            {
                _pcTrapMap[address] = false;
            }
            _pcTraps?.Remove(address);
        }

        /// <summary>Strongly-typed accessor for the 6502 register file — instruction handlers use this rather than casting the base <see cref="CpuBase.CpuRegisters"/> field.</summary>
        public MOS6502Registers Registers
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _regs;
        }

        /// <summary>Strongly-typed accessor for the 6502 instruction set — lets external code enumerate registered opcodes and call the pipeline helpers without a cast.</summary>
        public MOS6502Instructionset Instructionset
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _inst;
        }

        /// <summary>Strongly-typed accessor for the 6502 disassembler — tracers / debugger UI / tests format instructions without a cast.</summary>
        public CpuMOS6502Disassembler Disassembler
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _disasm;
        }

        /// <inheritdoc/>
        public override bool TryGetStackPointer(out uint address)
        {
            address = _regs.State.SP;
            return true;
        }

        /// <summary>
        /// Where "step over" stops: the address after the instruction when it calls a subroutine.
        /// JSR and BRK do; BRK goes on two bytes behind itself.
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

        // Bytes from the call at pc to where it returns, 0 when the instruction is not a call.
        private uint CallLength(uint pc)
        {
            switch (ReadByteForDebugger(pc))
            {
                case 0x20: return 3;    // JSR
                case 0x00: return 2;    // BRK
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>Reports which silicon variant this CPU instance is emulating — set at construction time and immutable.</summary>
        public CpuLevel6502 CpuLevel
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _cpuLevel;
        }

        /// <summary>
        /// Construct an MOS 6502 (or WDC 65C02 when <paramref name="cpuLevel"/> is
        /// <see cref="CpuLevel6502.CMOS_65C02"/>) wired to <paramref name="systemBus"/>.
        /// The registers are created and assigned directly — no cast, no generic type
        /// parameter, no <c>CpuContext</c>. Matches PACKAGE-STANDARD.md §6.12.
        /// </summary>
        /// <param name="systemBus">System bus the CPU reads memory and IO through. Must not be null.</param>
        /// <param name="cpuLevel">Silicon variant to emulate. Defaults to <see cref="CpuLevel6502.NMOS"/>.</param>
        /// <param name="options">What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.</param>
        /// <exception cref="NotSupportedException">The options ask for a way of counting clocks the CPU does not have.</exception>
        public CpuMOS6502(ISystemBus systemBus, CpuLevel6502 cpuLevel = CpuLevel6502.NMOS, CpuOptions? options = null)
            : base(systemBus, CpuTimings.Normal | CpuTimings.Accurate, options)
        {
            _cpuLevel = cpuLevel;
            _regs = new MOS6502Registers(cpuLevel);
            CpuRegisters = _regs;               // implicit upcast, not a runtime cast
            // Endian flows automatically from [CpuDescription] in CpuBase ctor.
            AddressMask = 0xFFFFu;              // 16-bit address bus on NMOS / 65C02
            _dataBus = systemBus;

            _inst = new MOS6502Instructionset(this, _regs, systemBus, cpuLevel);
            _disasm = new CpuMOS6502Disassembler(this, _inst);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Reported are the reads and writes the instruction is there for, the stack and the interrupt vectors. The
        /// clocks a 6502 fills with an access it has no use for are not: the read of an indexed address before the
        /// carry, and the write back of the old value by an instruction like INC.
        /// </remarks>
        public override bool WatchLogicalAccesses(MemoryAccessedHandler? handler)
        {
            _dataBus = DataBusFor(handler);
            _inst.SetDataBus(_dataBus);
            return true;
        }

        /// <summary>
        /// Hardware-reset the CPU — delegates to base (clears IRQ latch, StopMode,
        /// counters) then resets the 6502 register file. Silicon reset does three
        /// implicit stack pushes before fetching the reset vector from <c>$FFFC/$FFFD</c>;
        /// the post-reset stack pointer of <c>0xFD</c> is set inside
        /// <see cref="MOS6502Registers.ResetRegs"/>.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _regs.ResetRegs();
            _inst.ResetPipeline();
            _rdy = true;   // RDY released on reset
            ResetBusClock();
        }

        /// <summary>
        /// Retire exactly one 6502 instruction: service any pending interrupt at the
        /// instruction boundary, fetch the opcode at PC, look up the handler, resolve
        /// the effective address via the pipeline (<see cref="MOS6502Instructionset.CalculateAbsoluteAddress"/>),
        /// fetch the operand (<see cref="MOS6502Instructionset.fetch"/>), invoke the
        /// handler, account cycles on the base counters, and return the final cycle
        /// cost. Non-virtual per §6.9 of the package standard so the JIT can inline
        /// through.
        ///
        /// <para>Interrupt priority at the boundary: RESET over NMI over IRQ (masked by
        /// the I flag). When an interrupt fires, the pipeline charges its vector-fetch
        /// cycles and returns immediately; the next call services the instruction at
        /// the new PC.</para>
        ///
        /// <para>Trace hook: when a tracer is attached and enabled
        /// (<see cref="CpuBase.TraceActive"/>), the method calls <c>TraceInstruction</c>
        /// <c>BeforeExecution</c> before dispatch and <c>AfterExecution</c> after so the
        /// tracer can diff pre / post register state.</para>
        /// </summary>
        /// <returns>Cycles consumed by this instruction (or the serviced interrupt).</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            // BP check at the top — single source of truth. See Cpu8080.cs
            // header note. Zero hot-path cost when no debugger is attached.
            if (CheckBreakpointAndHaltIfHit()) return 0;

            if (_busClock != null) return ExecuteOneClocked();
            if (_accessClock != null) return ExecuteOneReported(_accessClock);
            return ExecuteInstruction();
        }

        // One instruction or one interrupt entry, its bus accesses all at once.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ExecuteInstruction()
        {
            // RDY held low (e.g. VIC-II bad-line cycle-steal): the CPU is frozen.
            // Return one stall cycle so the scheduler advances time without retiring
            // an instruction or servicing interrupts.
            if (!_rdy) return 1;

            // Halted? Return 1 "cycle" to let the scheduler advance time without
            // retiring instructions. Matches legacy JAM semantics.
            if ((_regs.State.stopMode & (StopMode.STOP | StopMode.HALT | StopMode.CRASHED)) != 0)
            {
                return 1;
            }

            // Service pending interrupts at the instruction boundary — the pipeline
            // already charges cycles internally, and a successful dispatch leaves PC
            // at the handler so the next ExecuteOne retires the handler's first
            // instruction.
            int irqCycles = _inst.CheckAndServiceInterrupt();
            if (irqCycles > 0)
            {
                AccountInstruction(irqCycles);
                return irqCycles;
            }

            uint currentPc = _regs.State.PC;

            // Host PC traps (e.g. the C64 KERNAL LOAD HLE fast-path). Gated on the
            // map so the no-trap case is a single null check; when armed it is one
            // array read, and only a real hit pays the dictionary lookup + handler
            // call. A handler that returns true has already moved PC (an RTS) and set
            // result registers, so the real instruction is skipped this step.
            if (_pcTrapMap != null && _pcTrapMap[(int)currentPc]
                && _pcTraps![(ushort)currentPc]())
            {
                AccountInstruction(2);
                return 2;
            }

            // Fetch opcode + advance PC past the opcode byte.
            byte opcode = Bus.ReadMemory(currentPc);
            _regs.State.PC = (ushort)((currentPc + 1) & 0xFFFF);

            MOS6502Instruction? instr = _inst.Lookup(opcode);
            if (instr == null)
            {
                // Shouldn't happen — every slot in the dispatch table is filled at
                // construction — but bail cleanly rather than throw on the hot path.
                RetroCore.Common.Logger.Log(
                    $"[CPU 6502] Invalid opcode {currentPc:X4} {opcode:X2}",
                    RetroCore.Common.Logger.LogLevel.Error);
                _regs.State.stopMode |= StopMode.CRASHED;
                return 0;
            }

            _regs.CurrentInstruction = instr;

            // Base cycle count — variant-aware. ADC / SBC / branches etc. bump this
            // post-dispatch when they trigger a cycle penalty, and the final value is
            // what we account on the base counters.
            int cycles = _cpuLevel == CpuLevel6502.CMOS_65C02 ? instr.CyclesCMOS : instr.Cycles;
            _regs.State.Cycles = cycles;

            // Resolve effective address + fetch operand byte (no-op for Implicit
            // / Relative / Accumulator).
            _inst.CalculateAbsoluteAddress(instr.AddressingMode);
            _inst.fetch();

            // Trace hook (fast gate on TraceActive — zero overhead when not tracing).
            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent(currentPc, opcode, 1, instr.Flags, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            // Dispatch — single indirect call through the handler delegate.
            instr.Execute!.Invoke();

            if (trace)
            {
                TraceInstruction(in evt, CpuTraceStage.AfterExecution);
            }

            // Pick up the handler's post-dispatch cycle count — branch / page-cross /
            // ALU handlers bump _regs.Cycles by 1–2 when appropriate, so the final
            // value is what we account.
            int actualCycles = _regs.State.Cycles;
            AccountInstruction(actualCycles);
            _regs.State.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return actualCycles;
        }
    }
}
