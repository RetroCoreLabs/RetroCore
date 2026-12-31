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
using RetroCore.Common;

/*
    Reference:
        Motorola MC6809 Programming Manual — https://www.maddes.net/m6809pm/
        MC6809/6309 instruction reference — http://atjs.mbnet.fi/mc6809/Information/6809.htm
        Other ports used as cross-references:
            https://github.com/6809/MC6809
            https://github.com/raybellis/usim
            https://github.com/MoleskiCoder/EightBitNet/tree/master/MC6809
            https://github.com/mamedev/mame/tree/master/src/devices/cpu/m6809

    Architectural summary:
        - 8-bit data, 16-bit address (64 KB).
        - Big-endian memory layout for 16-bit operands.
        - A, B accumulators (also addressable as 16-bit D = A:B).
        - X, Y index; S (system), U (user) stack pointers.
        - DP direct-page register (top byte for direct addressing).
        - CC condition-code register (E, F, H, I, N, Z, V, C).
        - Three dispatch tables: root / 0x10-prefix / 0x11-prefix.

    Verification targets (for future turns):
        - Dragon 32 / Dragon 64 ROM boot.
        - Tandy Color Computer (CoCo) ROM boot.
        - 6809 test suites (FIG-Forth, Extended BASIC).
*/

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Motorola 6809 CPU — main shell. Hooks the register file, instruction
    /// set, disassembler and fetch pipeline onto <see cref="CpuBase"/>.
    /// </summary>
    /// <remarks>
    /// <para>Construction is zero-cast: strongly-typed <see cref="Registers"/>,
    /// <see cref="Instructionset"/>, <see cref="Disassembler"/> are assigned
    /// directly (no <c>CpuContext</c>, no generics).</para>
    ///
    /// <para><b>Endian</b> is set to <see cref="Endian.BigEndian"/> — 6809 word
    /// reads / writes use big-endian byte order on the bus.</para>
    /// </remarks>
    [CpuDescription(
        endian: "BigEndian",
        addressBits: 16,
        numericPresentation: "CmbHex",
        callStackConvention: "StackBased",
        stackRegister: "S")]
    public partial class CpuMC6809 : CpuBase
    {
        /// <summary>MC6809 reset vector — CPU loads PC from this address on reset.</summary>
        public const ushort ResetVector = 0xFFFE;

        /// <summary>NMI vector (always serviced).</summary>
        public const ushort NmiVector = 0xFFFC;

        /// <summary>SWI vector (unconditional software interrupt).</summary>
        public const ushort SwiVector = 0xFFFA;

        /// <summary>IRQ vector (maskable).</summary>
        public const ushort IrqVector = 0xFFF8;

        /// <summary>FIRQ vector (fast, saves PC+CC only).</summary>
        public const ushort FirqVector = 0xFFF6;

        /// <summary>SWI2 vector (0x10-prefix software interrupt).</summary>
        public const ushort Swi2Vector = 0xFFF4;

        /// <summary>SWI3 vector (0x11-prefix software interrupt).</summary>
        public const ushort Swi3Vector = 0xFFF2;

        private readonly MC6809Registers _regs;
        private readonly MC6809Instructionset _inst;
        private readonly CpuMC6809Disassembler _disasm;

        /// <summary>Strongly-typed accessor for the 6809 register file — instruction handlers read this rather than casting the base <see cref="CpuBase.CpuRegisters"/> field.</summary>
        public MC6809Registers Registers => _regs;

        /// <summary>Strongly-typed accessor for the 6809 instruction set — lets external code enumerate registered opcodes across all three tables without a cast.</summary>
        public MC6809Instructionset Instructionset => _inst;

        /// <summary>Strongly-typed accessor for the 6809 disassembler — tooling can request a formatted instruction without going through the abstract <see cref="DisassemblerBase"/> surface.</summary>
        public CpuMC6809Disassembler Disassembler => _disasm;

        /// <inheritdoc/>
        public override bool TryGetStackPointer(out uint address)
        {
            address = _regs.State.S;
            return true;
        }

        /// <summary>
        /// Where "step over" stops: the address after the instruction when it calls a subroutine.
        /// JSR, BSR, LBSR and the three SWI do.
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
            switch (ReadByteForDebugger(pc))
            {
                case 0x8D: return 2;    // BSR
                case 0x9D: return 2;    // JSR direct
                case 0x17: return 3;    // LBSR
                case 0xBD: return 3;    // JSR extended
                case 0xAD: return 2 + IndexedOffsetBytes(ReadByteForDebugger((pc + 1) & 0xFFFF));   // JSR indexed
                case 0x3F: return 1;    // SWI
                case 0x10:              // SWI2
                case 0x11:              // SWI3
                    return ReadByteForDebugger((pc + 1) & 0xFFFF) == 0x3F ? 2u : 0u;
                default: return 0;
            }
        }

        // The offset or address bytes after an indexed postbyte (MC6809 Programming Manual, indexed
        // addressing postbyte register bit assignments).
        private static uint IndexedOffsetBytes(byte postbyte)
        {
            if ((postbyte & 0x80) == 0) return 0;       // 5-bit offset in the postbyte itself
            switch (postbyte & 0x0F)
            {
                case 0x08:                              // 8-bit offset from the register
                case 0x0C: return 1;                    // 8-bit offset from PC
                case 0x09:                              // 16-bit offset from the register
                case 0x0D:                              // 16-bit offset from PC
                case 0x0F: return 2;                    // [address]
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>
        /// External HALT line. Assert (set <c>true</c>) to freeze the CPU at the
        /// next instruction boundary; deassert (<c>false</c>) to resume. Driven
        /// by an external device such as the CoCo Disk BASIC floppy controller
        /// during HALT-mode sector reads — see <see cref="CpuState6809.HaltLine"/>.
        /// </summary>
        public bool HaltLine
        {
            get => _regs.State.HaltLine;
            set => _regs.State.HaltLine = value;
        }

        /// <summary>
        /// Construct a 6809 CPU wired to <paramref name="systemBus"/>. Registers and
        /// instruction set are created and assigned directly — no cast, no generic
        /// type parameter, no <c>CpuContext</c>.
        /// </summary>
        /// <param name="systemBus">System bus the CPU reads memory and IO through. Must not be null.</param>
        /// <param name="options">What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.</param>
        /// <exception cref="NotSupportedException">The options ask for a way of counting clocks the CPU does not have.</exception>
        public CpuMC6809(ISystemBus systemBus, CpuOptions? options = null)
            : base(systemBus, CpuTimings.Normal, options)
        {
            _regs = new MC6809Registers();
            CpuRegisters = _regs;           // implicit upcast, not a cast operator
            // Endian flows automatically from [CpuDescription] in CpuBase ctor.
            AddressMask = 0xFFFFu;          // 16-bit address bus

            _inst = new MC6809Instructionset(this, _regs, systemBus!);
            _disasm = new CpuMC6809Disassembler(this, _regs);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The stack and the interrupt vectors are data too. The reset vector is not: the program does not read it.
        /// </remarks>
        public override bool WatchLogicalAccesses(MemoryAccessedHandler? handler)
        {
            _inst.DataBus = DataBusFor(handler);
            return true;
        }

        /// <summary>
        /// Hardware-reset the CPU — delegates to base (clears IRQ latch, StopMode,
        /// counters) then resets the 6809 register file and loads PC from the
        /// reset vector. Per the 6809 spec, CC is masked to disable IRQ and FIRQ
        /// on reset.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _regs.ResetRegs();

            // Load PC from the reset vector at 0xFFFE / 0xFFFF. 6809 is big-endian
            // so the high byte is at the lower address.
            if (Bus != null)
            {
                byte hi = Bus.ReadMemory(ResetVector);
                byte lo = Bus.ReadMemory(ResetVector + 1);
                _regs.State.PC = (ushort)((hi << 8) | lo);
            }

            Logger.Log($"[CPU MC6809] Reset — PC=${_regs.State.PC:X4}", Logger.LogLevel.CPU);
        }

        /// <summary>
        /// Retire exactly one 6809 instruction. Non-virtual so the JIT can
        /// inline through. Returns the cycles consumed.
        /// </summary>
        /// <remarks>
        /// <list type="number">
        ///   <item><description>If <see cref="MC6809Registers.WaitingForSync"/> is set, wait for any unmasked IRQ/NMI/FIRQ — until then every call is a 1-cycle no-op.</description></item>
        ///   <item><description>Check and service any pending NMI / FIRQ / IRQ at instruction boundary.</description></item>
        ///   <item><description>If <see cref="MC6809Registers.WaitingForCwai"/> is set but no interrupt fired, return a 1-cycle idle.</description></item>
        ///   <item><description>Fetch opcode + operands via <see cref="FetchInstruction"/>.</description></item>
        ///   <item><description>Compute the effective address from pre-decoded operand fields.</description></item>
        ///   <item><description>Run the instruction-handler delegate; bump <c>TotalInstructionsExecuted</c> / <c>TotalCycles</c>.</description></item>
        /// </list>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            // BP check at the top — single source of truth. See Cpu8080.cs
            // header note. Zero hot-path cost when no debugger is attached.
            if (CheckBreakpointAndHaltIfHit()) return 0;

            // ── External HALT line ───────────────────────────────────────
            // A device (e.g. the CoCo Disk BASIC floppy controller) can assert
            // HALT to freeze the CPU at an instruction boundary. While asserted
            // the CPU fetches nothing, PC is held, and IRQ/FIRQ are deferred
            // (the latches persist) — matching the real 6809, which tri-states
            // the bus on HALT. One predictable not-taken branch when no device
            // drives the line.
            if (_regs.State.HaltLine)
            {
                AccountInstruction(1);
                return 1;
            }

            // ── Interrupt synchroniser clock ─────────────────────────────
            // Clock the one-instruction interrupt-recognition flip-flop at the
            // instruction boundary (and on every idle tick while in SYNC / CWAI).
            // The CPU services from the DELAYED output below, so a freshly-
            // asserted IRQ / FIRQ is not acted on until the following instruction
            // — the latency NitrOS-9's MMU-remap / task-switch critical sections
            // rely on. NMI takes the same delay (MC6809 datasheet page 9 footnote);
            // only a line raised while parked in SYNC / CWAI latches immediately
            // (see RaiseInterrupt). Mirrors VCC mc6809.cpp apart from the NMI case.
            LatchInterrupts();

            // ── Interrupt sampling (from the delayed latch output) ───────
            if (_regs.State.IrqLatchQ != 0 && CheckForInterrupt())
            {
                int intCycles = _regs.State.Cycles;
                AccountInstruction(intCycles);
                return intCycles;
            }

            // ── SYNC wait ────────────────────────────────────────────────
            // SYNC resumes as soon as ANY interrupt line is asserted (sampled
            // immediately via PendingIrqMask). If that interrupt was unmasked it
            // was already serviced above (ServiceInterrupt clears WaitingForSync);
            // if it was masked we just clear the wait and run the instruction
            // following SYNC.
            if (_regs.State.WaitingForSync)
            {
                if (_regs.State.PendingIrqMask == 0)
                {
                    AccountInstruction(1);
                    return 1;
                }
                _regs.State.WaitingForSync = false;
            }

            // ── CWAI wait ────────────────────────────────────────────────
            if (_regs.State.WaitingForCwai)
            {
                AccountInstruction(1);
                return 1;
            }

            // ── Fetch ────────────────────────────────────────────────────
            uint currentPc = _regs.State.PC;
            MC6809FetchedInstruction? fetched = FetchInstruction(currentPc);
            if (fetched == null || fetched.Instruction == null)
            {
                Logger.Log($"[CPU MC6809] Illegal instruction at ${currentPc:X4} — treated as NOP", Logger.LogLevel.Error);
                _regs.State.PC = (ushort)((currentPc + 1u) & AddressMask);
                AccountInstruction(2);
                return 2;
            }

            _regs.fetchedInstructionRef = fetched;
            MC6809Instruction inst = fetched.Instruction;
            _regs.State.Cycles = inst.Cycles;
            _regs.State.extraCycles = 0;

            // Advance PC past the entire instruction (prefix + opcode + operands)
            _regs.State.PC = (ushort)((currentPc + fetched.InstructionSize) & AddressMask);

            // Cache addressing mode — read once, reuse for EA + post-exec gates.
            MC6809AddressingMode mode = inst.AddressingMode;

            // Immediate-mode handlers read _regs.State.FetchedValue directly.
            if (mode == MC6809AddressingMode.Immediate ||
                mode == MC6809AddressingMode.ImmediateW)
            {
                _regs.State.FetchedValue = fetched.ImmediateValue;
            }

            // Compute EA only when the instruction needs one. Inherent /
            // Immediate modes don't access memory — skip the stale AddressAbsolute
            // write the legacy else branch used to do.
            bool needsEA = mode != MC6809AddressingMode.Inherent
                        && mode != MC6809AddressingMode.Immediate
                        && mode != MC6809AddressingMode.ImmediateW;
            if (needsEA)
            {
                _regs.State.AddressAbsolute = _inst.GetEffectiveAddress();
            }

            // ── Tracer (fast gate) ───────────────────────────────────────
            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent(currentPc, fetched.OpCode, fetched.InstructionSize, inst.Flags, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            // ── Dispatch ─────────────────────────────────────────────────
            inst.Execute!.Invoke();

            if (trace)
            {
                TraceInstruction(in evt, CpuTraceStage.AfterExecution);
            }

            // Stamp last EA for disassembler / debugger display. Always: a client may
            // connect and look after the instruction has run, and one store costs less
            // than asking whether somebody watches.
            if (needsEA)
            {
                _regs.State.LastExecutedEA = (ushort)_regs.State.AddressAbsolute;
            }

            int actualCycles = _regs.State.Cycles + _regs.State.extraCycles;
            AccountInstruction(actualCycles);
            _regs.State.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return actualCycles;
        }
    }
}
