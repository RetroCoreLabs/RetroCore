//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120 (Vol I Unprivileged, Vol II Privileged):
//     https://docs.riscv.org/
//   Rust reference (rvemu):       https://book.rvemu.app/
//   TinyEmu (Bellard):            https://bellard.org/tinyemu/
//

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.SystemBus;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// RISC-V CPU emulator: RV32I or RV64I base integer set, Zicsr, Zifencei and machine mode, with
    /// optional extensions chosen by <see cref="IsaExtensions"/> flags or a <see cref="CpuLevel"/> preset. Inherits <see cref="CpuBase"/> so any
    /// RetroCore <c>MachineBase</c>-derived machine can host it.
    /// </summary>
    /// <remarks>
    /// <para><b>Today.</b></para>
    /// The 40 RV32I instructions, the 12 RV64I additions, the 6 CSR ops, ECALL / EBREAK / MRET /
    /// WFI / FENCE / FENCE.I, and M with its 5 RV64 W forms; A, C, Zba, Zbb and Zbs as
    /// extensions; and with S, supervisor mode (SRET, SFENCE.VMA, delegation) and the Sv32
    /// (RV32) or Sv39 (RV64) MMU in <see cref="PageTranslation"/>. The width is fixed per hart
    /// (<see cref="Xlen"/>). F and D, single and double precision floating point, are
    /// extensions too; their arithmetic is the Common.SoftFloat package, a C# translation of
    /// Berkeley SoftFloat 3e. The bus is 32
    /// bits wide: an RV64 access above 4 GiB faults.
    /// <para><b>Decode.</b></para>
    /// Instructions are found through <see cref="RiscVInstructionset"/>, built from the
    /// <see cref="OpcodeAttribute"/> on each handler. Execution, the disassembler and the
    /// debugger all read that one table.
    /// <para><b>Option E plug-in</b></para>
    /// Wired from day 1: the <see cref="CpuStateRiscV.Translator"/> and
    /// <see cref="CpuStateRiscV.PhysicalBus"/> fields exist on the state struct, and every memory
    /// access in <see cref="MemoryAccess"/> dispatches through the three-tier path. The Sv32 and
    /// Sv39 MMU did not use it: <c>IAddressTranslator</c> carries 32-bit addresses and Sv39
    /// virtual addresses are 39 bits, so paging is built into the CPU and runs first. A
    /// translator, when set, sees the physical address paging produced.
    /// </remarks>
    [CpuDescription(
        endian: "LittleEndian",
        addressBits: 32,
        numericPresentation: "Hex",
        callStackConvention: "LinkRegister",
        linkRegister: "ra")]
    public partial class CpuRiscV : CpuBase
    {
        private readonly RiscVRegisters _regs;
        private readonly CpuLevel? _level;
        private readonly Xlen _xlen;
        private readonly IsaExtensions _enabledExtensions;
        private readonly RiscVInstructionset _instructionset;
        private readonly DecodeEntry[] _decode;
        private readonly uint[] _expand16;          // C: 16-bit code -> 32-bit instruction, 0 = illegal
        private readonly bool _hasC;
        private readonly CpuRiscVDisassembler _disasm;
        private int _pmpEntries = CSRFile.PMP_ENTRIES;
        private PhysicalMemoryQuery? _memoryAt;
        private DirectMemoryWindow? _directRam;
        // The bus when it is the usual one, which can say whether anybody listens; runs are made only then.
        private readonly RetroCore.SystemBus.SystemBus? _systemBus;
        private uint _ramStart;
        private uint _ramLength;
        private LogicalAccessWatch? _dataWatch;
        private int _hpmCounters;
        private int _triggers = 1;

        /// <summary>
        /// Constructs a CPU bound to <paramref name="bus"/> from a named preset.
        /// </summary>
        /// <param name="bus">
        /// System bus the CPU reads memory through.
        /// </param>
        /// <param name="level">
        /// The preset; it stands for a set of <see cref="IsaExtensions"/>.
        /// </param>
        /// <param name="options">
        /// What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.
        /// </param>
        /// <exception cref="System.NotSupportedException">
        /// The preset names an extension that is not implemented yet, or the options ask for a way of counting clocks the CPU
        /// does not have.
        /// </exception>
        public CpuRiscV(ISystemBus bus, CpuLevel level = CpuLevel.RV32I_MAFD_None, CpuOptions? options = null)
            : this(bus, level.ToXlen(), level.ToExtensions(), options)
        {
            _level = level;
        }

        /// <summary>
        /// Constructs an RV32 CPU bound to <paramref name="bus"/> with exactly the extensions in <paramref name="extensions"/>.
        /// </summary>
        /// <param name="bus">
        /// System bus the CPU reads memory through.
        /// </param>
        /// <param name="extensions">
        /// The extensions on top of I and Zicsr, which are always present.
        /// </param>
        /// <param name="options">
        /// What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.
        /// </param>
        /// <exception cref="System.NotSupportedException">
        /// <paramref name="extensions"/> holds a flag outside <see cref="IsaExtensions.Implemented"/>, or the options ask for a
        /// way of counting clocks the CPU does not have.
        /// </exception>
        public CpuRiscV(ISystemBus bus, IsaExtensions extensions, CpuOptions? options = null)
            : this(bus, Xlen.Rv32, extensions, options)
        {
        }

        /// <summary>
        /// Constructs a CPU bound to <paramref name="bus"/> with one register width and exactly the extensions in <paramref name="extensions"/>.
        /// </summary>
        /// <param name="bus">
        /// System bus the CPU reads memory through.
        /// </param>
        /// <param name="xlen">
        /// <see cref="Xlen.Rv32"/> or <see cref="Xlen.Rv64"/>; fixed for the life of the hart (misa.MXL is read-only).
        /// </param>
        /// <param name="extensions">
        /// The extensions on top of I and Zicsr, which are always present.
        /// </param>
        /// <param name="options">
        /// What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.
        /// </param>
        /// <exception cref="System.NotSupportedException">
        /// <paramref name="extensions"/> holds a flag outside <see cref="IsaExtensions.Implemented"/>, or the options ask for a
        /// way of counting clocks the CPU does not have.
        /// </exception>
        /// <exception cref="System.ArgumentOutOfRangeException">
        /// <paramref name="xlen"/> is not exactly one width.
        /// </exception>
        /// <exception cref="System.ArgumentException">
        /// <paramref name="extensions"/> holds D without F, or Sstc without S.
        /// </exception>
        public CpuRiscV(ISystemBus bus, Xlen xlen, IsaExtensions extensions, CpuOptions? options = null)
            : base(bus, CpuTimings.Fast, options)
        {
            _systemBus = bus as RetroCore.SystemBus.SystemBus;
            IsaExtensions missing = extensions & ~IsaExtensions.Implemented;
            if (missing != IsaExtensions.None)
            {
                throw new System.NotSupportedException("RISC-V extensions not implemented: " + missing + ".");
            }
            // The D chapter opens with "The D extension depends on the F extension": a hart with D
            // and no F does not exist.
            if ((extensions & IsaExtensions.D) != 0 && (extensions & IsaExtensions.F) == 0)
            {
                throw new System.ArgumentException("RISC-V extension D needs F.", nameof(extensions));
            }
            // Sstc compares for the supervisor timer interrupt, which only S-mode has.
            if ((extensions & IsaExtensions.Sstc) != 0 && (extensions & IsaExtensions.S) == 0)
            {
                throw new System.ArgumentException("RISC-V extension Sstc needs S.", nameof(extensions));
            }
            AddressMask = 0xFFFFFFFFu;
            _xlen = xlen;
            _enabledExtensions = extensions;
            _instructionset = RiscVInstructionset.For(xlen, _enabledExtensions);
            _decode = _instructionset.L1;
            _expand16 = _instructionset.Expand16;
            _hasC = (extensions & IsaExtensions.C) != 0;
            _regs = new RiscVRegisters();
            CpuRegisters = _regs;
            _regs.ResetRegs();
            ConnectMemory();
            ApplyMisaExtensions();

            _disasm = new CpuRiscVDisassembler(this);
            SwitchJit();
        }

        /// <summary>
        /// Direct ref to the hot-path state, used by tests and tracers.
        /// </summary>
        public ref CpuStateRiscV State => ref _regs.State;

        /// <summary>
        /// Strongly-typed accessor for the register file.
        /// </summary>
        public RiscVRegisters Registers => _regs;

        /// <summary>
        /// The preset this instance was constructed with, or null when it was built from flags.
        /// </summary>
        public CpuLevel? Level => _level;

        /// <summary>
        /// The register width: <see cref="Xlen.Rv32"/> or <see cref="Xlen.Rv64"/>.
        /// </summary>
        public Xlen Xlen => _xlen;

        /// <summary>
        /// The extensions this hart has, on top of I and Zicsr.
        /// </summary>
        public IsaExtensions EnabledExtensions => _enabledExtensions;

        /// <summary>
        /// How many PMP entries the hart has: 0, 16 or 64 (default 64). Kept across resets.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when set to anything but 0, 16 or 64.
        /// </exception>
        public int PmpEntries
        {
            get => _pmpEntries;
            set
            {
                _regs.State.Csrs.SetPmpEntries(value);
                _pmpEntries = value;
            }
        }

        /// <summary>
        /// Tells the hart whether anything is mapped at a physical address, for the one fault it
        /// raises without making the access: a store-conditional that fails (no reservation)
        /// still faults as a store, so one aimed where nothing is mapped is a store/AMO access
        /// fault. Null (the default) takes every address to answer. Kept across resets.
        /// </summary>
        public PhysicalMemoryQuery? MemoryAt
        {
            get => _memoryAt;
            set
            {
                _memoryAt = value;
                _regs.State.MemoryAt = value;
            }
        }

        /// <summary>
        /// The machine's RAM as a <see cref="DirectMemoryWindow"/> of its bus, for generated code only: without it the
        /// JIT makes none. The hart's own fetches, loads and stores always call the bus. Setting it also tells the
        /// hart where that RAM is (<see cref="SetRam"/>). Kept across resets.
        /// </summary>
        public DirectMemoryWindow? DirectRam
        {
            get => _directRam;
            set
            {
                if (_directRam != null) _directRam.Changed -= UpdateJitStop;
                _directRam = value;
                if (value != null)
                {
                    value.Changed += UpdateJitStop;
                    _ramStart = value.Start;
                    _ramLength = value.End - value.Start + 1;
                }
                ConnectMemory();
            }
        }

        /// <summary>
        /// Tells the hart which addresses are plain RAM. An access there reaches no device, so a run of decoded
        /// instructions (<see cref="RunAhead"/>) may start there and go on after it. Kept across resets.
        /// </summary>
        /// <param name="start">
        /// The first address.
        /// </param>
        /// <param name="length">
        /// The size in bytes; 0 (the default) makes every instruction a single step.
        /// </param>
        public void SetRam(uint start, uint length)
        {
            _ramStart = start;
            _ramLength = length;
            ConnectMemory();
        }

        /// <summary>
        /// How many of mhpmcounter3-31 exist as writable registers, from counter 3 up: 0 to 29
        /// (default 0). No event can be selected, so they never count. Kept across resets.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when set outside 0 to 29.
        /// </exception>
        public int HpmCounters
        {
            get => _hpmCounters;
            set
            {
                _regs.State.Csrs.SetHpmCounters(value);
                _hpmCounters = value;
            }
        }

        /// <summary>
        /// How many Sdtrig triggers the hart has: 1 to <see cref="CSRFile.MAX_TRIGGERS"/> (default 1).
        /// Kept across resets.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when set outside 1 to <see cref="CSRFile.MAX_TRIGGERS"/>.
        /// </exception>
        public int Triggers
        {
            get => _triggers;
            set
            {
                _regs.State.Csrs.SetTriggers(value);
                _triggers = value;
            }
        }

        /// <summary>
        /// The decode table this CPU executes from.
        /// </summary>
        public RiscVInstructionset Instructionset => _instructionset;

        /// <summary>
        /// Strongly-typed accessor for the disassembler.
        /// </summary>
        public CpuRiscVDisassembler Disassembler => _disasm;

        /// <summary>
        /// The disassembler through the abstract surface, so cross-CPU tooling (DAP disassemble,
        /// listing generator, code-trace formatter) can render RISC-V without knowing the CPU type.
        /// </summary>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>
        /// Creates the RISC-V tracer: PC, instruction word, disassembly, changed registers and traps.
        /// </summary>
        /// <returns>
        /// A new <see cref="RiscVTracer"/> bound to this CPU.
        /// </returns>
        public override DisassemblyTracer CreateDisassemblyTracer() => new RiscVTracer(this);

        /// <summary>
        /// Hardware-resets the CPU.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _regs.ResetRegs();
            _regs.State.MemoryAt = _memoryAt;
            ConnectMemory();
            // ResetRegs made a new CSR file, so a new translation cache: the JIT's page tables are
            // hooked onto it again, or a fence would no longer empty them, and the hart again
            // notes its loads and stores in them. Their entries were made under the state before
            // the reset (PMP, satp, the mode), so they are emptied.
            if (_jitMemory != null)
            {
                _jitMemory.ForgetAll();
                _regs.State.JitMemory = _jitMemory;
                _regs.State.Csrs.Tlb.Jit = _jitMemory;
            }
            ApplyMisaExtensions();
        }

        /// <summary>
        /// Stops the CPU for the debugger, as <see cref="CpuBase.EnterStopMode"/> does, and tells
        /// generated code to leave (<see cref="CpuStateRiscV.JitStop"/>).
        /// </summary>
        /// <param name="mode">The stop mode.</param>
        /// <param name="reason">Why, for the debugger.</param>
        /// <param name="faultingPc">The PC of a fault, or 0.</param>
        public override void EnterStopMode(StopMode mode, string reason, uint faultingPc = 0)
        {
            base.EnterStopMode(mode, reason, faultingPc);
            UpdateJitStop();
        }

        /// <summary>
        /// Lets the CPU run again, as <see cref="CpuBase.ClearStopMode"/> does, and lets generated
        /// code run again.
        /// </summary>
        public override void ClearStopMode()
        {
            base.ClearStopMode();
            UpdateJitStop();
        }

        /// <summary>
        /// Tells the hart that nothing answered at a physical address it was accessing. The
        /// machine passes this to its bus as the unmapped-access handler
        /// (<c>SystemBus.SetUnmappedAccessHandler</c>); the access then ends in the access fault
        /// of its kind (instruction, load, or store/AMO) with the virtual address in the trap
        /// value, as for any physical address with no memory behind it (Vol II "Physical Memory
        /// Attributes").
        /// </summary>
        /// <param name="physicalAddress">
        /// The address nothing answered at.
        /// </param>
        /// <param name="space">
        /// The bus address space; the RISC-V machines use one, space 0.
        /// </param>
        /// <param name="isRead">
        /// True for a read, false for a write. The hart knows which access it was making, so
        /// neither this nor the address is needed to pick the trap.
        /// </param>
        public void SignalNoMemory(uint physicalAddress, int space, bool isRead)
        {
            _regs.State.NoMemory = 1;
        }

        /// <summary>
        /// Executes exactly one instruction: take a pending interrupt, or fetch at <c>PC</c>,
        /// advance <c>PC</c> by the instruction's length (4, or 2 for a C instruction), dispatch,
        /// then enter any trap the instruction raised.
        /// </summary>
        /// <returns>
        /// The number of cycles consumed: 1 per instruction, as no cycle timing is modelled.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Non-virtual per <c>feedback_cpu_hot_path_non_virtual</c>; the JIT inlines through this.
        /// </para>
        /// <para>
        /// Counters: mcycle counts every executed instruction, minstret only those that retire
        /// (an instruction that traps does not, Vol I "Zicntr"). A CSR write to either counter
        /// replaces that instruction's own increment. While WFI waits nothing is counted: the
        /// core is idle, and the spec leaves sleep cycles to the implementation.
        /// </para>
        /// <para>
        /// A RetroCore debugger breakpoint at PC pauses the emulator before anything runs and
        /// returns 0, the same check every CPU makes. The guest's own Sdtrig trigger is
        /// separate: it raises a breakpoint exception inside the guest (see <see cref="Trigger"/>).
        /// </para>
        /// <para>
        /// A 16-bit C instruction is looked up in the expansion table and runs as the 32-bit
        /// instruction it stands for. A reserved code expands to 0, which no leaf accepts, so it
        /// traps as illegal with the 16 instruction bits in mtval. Without C every fetch is 32
        /// bits, and a word whose bits 1:0 are not 11 is illegal.
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            if (CheckBreakpointAndHaltIfHit()) return 0;

            ref CpuStateRiscV s = ref _regs.State;
            CSRFile csrs = s.Csrs;
            uint pending = csrs.Mip & csrs.Mie;

            if (s.stopMode != StopMode.NONE)
            {
                // WFI wakes on an interrupt pending and enabled in mie, whatever MIE says (Vol II section 2.1.3.3).
                if (s.stopMode != StopMode.WAIT || pending == 0)
                {
                    TotalCycles++;   // stalled: time passes, nothing executes
                    return 1;
                }
                s.stopMode = StopMode.NONE;
            }

            // In M-mode only M-mode interrupts can be taken, and only while MIE = 1 (Vol II
            // section 2.1.1.9); that test is enough to skip the call. TryServiceInterrupt applies
            // the rest, delegation included.
            if (pending != 0 && (s.PrivMode != CpuStateRiscV.PRIV_M || (csrs.Mstatus & CSRFile.MSTATUS_MIE) != 0)
                && TrapHandling.TryServiceInterrupt(ref s, pending))
            {
                csrs.Mcycle += csrs.CycleStep;
                AccountInstruction(1);
                return 1;
            }

            return ExecuteFetched(ref s, _hasC ? MemoryAccess.FetchCompressed(ref s) : MemoryAccess.FetchInstruction(ref s));
        }

        // Runs the instruction just fetched from PC, or enters the trap the fetch raised.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int ExecuteFetched(ref CpuStateRiscV s, uint ir)
        {
            CSRFile csrs = s.Csrs;
            ulong currentPc = s.PC;
            // Without C there is nothing to expand: a word whose bits 1:0 are not 11 fails the
            // leaf check below like any other illegal encoding.
            uint word = ir;
            uint length = 4;
            if (_hasC && (ir & 0x3u) != 0x3u)
            {
                word = _expand16[ir & 0xFFFFu];
                length = 2;
            }
            s.IR = ir;

            // Tracer hook (zero-overhead when no tracer).
            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent((uint)currentPc, ir, (byte)length, InstructionFlags.None, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            // A fetch fault runs nothing.
            if (s.TrapPending == 0)
            {
                // Advance PC; instruction handlers overwrite PC explicitly for branches / jumps.
                s.InstrPc = currentPc;
                s.PC = currentPc + length;

                // Decode and execute. The leaf check catches every bit the index did not look at.
                ref DecodeEntry e = ref RiscVInstructionset.Lookup(_decode, word);
                if ((word & e.Mask) == e.Match)
                {
                    unsafe { e.Exec(ref s, word); }
                }
                else
                {
                    Instructions.OpILLEGAL(ref s, ir);
                }

                // x0 is hardwired to zero; undo any write to it (see RegisterAccess).
                s.X0 = 0;
            }

            if ((s.TrapPending | csrs.CounterWritten) == 0)
            {
                csrs.Minstret += csrs.InstretStep;
                csrs.Mcycle += csrs.CycleStep;
            }
            else
            {
                FinishTrapOrCounterWrite(ref s, currentPc);
            }

            if (trace) TraceInstruction(in evt, CpuTraceStage.AfterExecution);

            s.TotalInstructionsExecuted++;
            AccountInstruction(1);
            return 1;
        }

        /// <summary>
        /// Lets up to <paramref name="maxCycles"/> cycles pass in one step while the hart waits
        /// in WFI with nothing to wake it.
        /// </summary>
        /// <param name="maxCycles">
        /// The most cycles to let pass: the caller's distance to the next thing that can raise
        /// an interrupt (a device deadline, the end of its batch).
        /// </param>
        /// <returns>
        /// The cycles that passed, 0 when the hart is not idle.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Each such cycle in <see cref="ExecuteOne"/> only adds 1 to <c>TotalCycles</c> (WFI
        /// counts nothing in mcycle or minstret), so passing them in one step is the same as
        /// calling <see cref="ExecuteOne"/> that many times, provided no interrupt becomes
        /// pending in between. That is the caller's promise: nothing outside the CPU changes
        /// mip before <paramref name="maxCycles"/> have gone by.
        /// </para>
        /// <para>
        /// While the debugger's breakpoint checks are armed (<see cref="CpuBase.BreakpointChecksArmed"/>)
        /// nothing is skipped, so a breakpoint still sees every step; a pause stops the skip as it
        /// stops a step. A debugger that is only attached, as the RetroCore app attaches one to
        /// every machine, changes nothing here: an idle step runs no instruction, so all it could
        /// do differently is a breakpoint check. Measured 2026-11-01 on the Debian desktop boot
        /// with a debugger attached and no breakpoint: once the desktop was up, almost every one
        /// of each billion instructions counted was such an idle step, taken one at a time.
        /// </para>
        /// </remarks>
        public long SkipIdle(long maxCycles)
        {
            ref CpuStateRiscV s = ref _regs.State;
            if (maxCycles <= 0 || s.stopMode != StopMode.WAIT || BreakpointChecksArmed || StopMode != StopMode.NONE) return 0;
            CSRFile csrs = s.Csrs;
            if ((csrs.Mip & csrs.Mie) != 0) return 0;
            TotalCycles += maxCycles;
            return maxCycles;
        }

        /// <summary>
        /// Executes instructions until <paramref name="targetCycles"/> cycles have retired.
        /// </summary>
        /// <param name="targetCycles">
        /// Cycles to run.
        /// </param>
        /// <returns>
        /// Cycles actually run.
        /// </returns>
        public long ExecuteMany(int targetCycles)
        {
            long start = TotalCycles;
            long end = start + targetCycles;
            // A hart waiting in WFI still uses up cycles, so devices keep running.
            // A debugger pause (CpuBase.StopMode) ends the loop: ExecuteOne then runs nothing.
            while (TotalCycles < end && (_regs.State.stopMode & ~StopMode.WAIT) == StopMode.NONE
                   && StopMode == StopMode.NONE)
            {
                ExecuteOne();
            }
            return TotalCycles - start;
        }

        /// <summary>
        /// Disassembles the memory range from <paramref name="start"/> up to, not including, <paramref name="end"/>.
        /// </summary>
        /// <param name="start">
        /// First address.
        /// </param>
        /// <param name="end">
        /// End address, exclusive.
        /// </param>
        /// <returns>
        /// One line per instruction, keyed by address.
        /// </returns>
        public Dictionary<uint, string> Disassemble(uint start, uint end) => _disasm.Disassemble(start, end);

        /// <summary>
        /// Sets <c>misa</c> from the hart's base width, privilege modes and extensions.
        /// </summary>
        /// <remarks>
        /// MXL in bits XLEN-1:XLEN-2: 1 for RV32, 2 for RV64. Each letter occupies bit
        /// (letter - 'A') (Vol II section 2.1.1.1). U is set because the hart has user mode.
        /// </remarks>
        private void ApplyMisaExtensions()
        {
            ulong misa = (_xlen == Xlen.Rv64 ? 2ul << 62 : 1ul << 30) | (1u << ('I' - 'A')) | (1u << ('U' - 'A'));
            if ((_enabledExtensions & IsaExtensions.S) != 0) misa |= 1u << ('S' - 'A');
            if ((_enabledExtensions & IsaExtensions.M) != 0) misa |= 1u << ('M' - 'A');
            if ((_enabledExtensions & IsaExtensions.A) != 0) misa |= 1u << ('A' - 'A');
            if ((_enabledExtensions & IsaExtensions.C) != 0) misa |= 1u << ('C' - 'A');
            if ((_enabledExtensions & IsaExtensions.F) != 0) misa |= 1u << ('F' - 'A');
            if ((_enabledExtensions & IsaExtensions.D) != 0) misa |= 1u << ('D' - 'A');
            if ((_enabledExtensions & IsaExtensions.V) != 0) misa |= 1u << ('V' - 'A');
            if ((_enabledExtensions & IsaExtensions.H) != 0) misa |= 1u << ('H' - 'A');
            // The Z* and S* extensions have no misa letter; the CSR file reads them from the flags.
            _regs.State.Csrs.Configure(_xlen, misa, _enabledExtensions);
            _regs.State.Csrs.SetPmpEntries(_pmpEntries);
            _regs.State.Csrs.SetHpmCounters(_hpmCounters);
            _regs.State.Csrs.SetTriggers(_triggers);
        }

        // Enters the trap the instruction raised, or applies its counter writes.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void FinishTrapOrCounterWrite(ref CpuStateRiscV s, ulong instructionPc)
        {
            CSRFile csrs = s.Csrs;
            byte written = csrs.CounterWritten;
            csrs.CounterWritten = 0;
            if ((written & CSRFile.CounterWrite.Cycle) == 0) csrs.Mcycle += csrs.CycleStep;
            if (s.TrapPending != 0)
            {
                TrapHandling.EnterPendingTrap(ref s, instructionPc);
            }
            else if ((written & CSRFile.CounterWrite.Instret) == 0)
            {
                csrs.Minstret += csrs.InstretStep;
            }
            if ((written & CSRFile.CounterWrite.Inhibit) != 0) csrs.ApplyCountinhibit();
        }
    }
}
