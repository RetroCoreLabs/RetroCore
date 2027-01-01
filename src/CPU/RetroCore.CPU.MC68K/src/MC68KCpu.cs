// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Motorola 68000 series CPU emulator.
    /// Wraps CpuState and provides the execution loop, reset, and dispatch.
    /// </summary>
    /// <remarks>
    /// Inherits <see cref="CpuBase"/> so MC68K can be hosted by
    /// <c>RetroCore.Machines.Base.MachineBase</c>-derived machines.
    /// MC68K's interrupt model is internal (PendingInterruptLevel + PendingInterruptVector
    /// on <see cref="CpuState"/>), so the inherited <see cref="CpuBase.RaiseInterrupt"/>
    /// and <see cref="CpuBase.ClearInterrupt"/> are bridged to those fields rather than
    /// to the <c>CpuRegisters</c>-based default.
    /// </remarks>
    [CpuDescription(
        endian: "BigEndian",
        addressBits: 32,
        numericPresentation: "Hex",
        callStackConvention: "StackBased",
        stackRegister: "A7")]
    public partial class MC68KCpu : CpuBase
    {
        private CpuState _state;
        private CpuLevel _level;
        private unsafe delegate*<ref CpuState, ushort, void>* _routines;

        // The table of clocks of a 68030 that counts them (CountsMc68030Clocks) or of a 68020 that reports each
        // access, or null, and the tail of the last instruction, which the next one can overlap.
        private Mc68030Clocks.Line[]? _tableClocks;
        private int _tail;

        // The pipeline of a 68040 that reports each access, which has its own tables, or null.
        private Mc68040Pipeline? _pipeline040;

        // Whether the clocks come from the tables of a manual.
        private bool CountsTables => _tableClocks != null || _pipeline040 != null;
        private MC68KDisassembler? _disassembler;
        private readonly MC68KRegisters _regs;
        private readonly object _watchGate = new object();

        /// <summary>
        /// Gets or sets a value indicating whether each instruction returns the clocks of the MC68030, from
        /// the timing tables of its manual (<see cref="Mc68030Clocks"/>): code from the instruction cache,
        /// two-clock bus cycles, no wait states. False, as the core starts, for the clocks of the 68000, which
        /// is all the other processors have.
        /// </summary>
        /// <exception cref="NotSupportedException">
        /// When it is set for another processor.
        /// </exception>
        public bool CountsMc68030Clocks
        {
            get => _tableClocks != null && _level == CpuLevel.M68030;
            set
            {
                if (value && _level != CpuLevel.M68030)
                {
                    throw new NotSupportedException("The clocks of the 68030 need a 68030.");
                }
                _tableClocks = value ? Mc68030Clocks.Lines : null;
                _tail = 0;
            }
        }

        /// <summary>
        /// Direct access to CPU state for debugging and testing.
        /// </summary>
        public ref CpuState State => ref _state;

        /// <summary>
        /// Strongly-typed access to the <see cref="MC68KRegisters"/> surface — same instance
        /// as <see cref="CpuBase.CpuRegisters"/> but already cast to the concrete type so callers
        /// don't need a cast. Reflection-only metadata surface; instruction handlers still
        /// access the hot path via <see cref="State"/> or the <c>ref CpuState</c> parameter.
        /// </summary>
        public MC68KRegisters Registers => _regs;

        /// <summary>
        /// The CPU level this instance was initialized with.
        /// </summary>
        public CpuLevel Level => _level;

        /// <summary>
        /// Fired once per exception entry -- group 0 bus / address errors,
        /// group 1 traps, autovectored and vectored interrupts, TRAP #n.
        /// Invoked after the new handler PC has been loaded from the vector
        /// table, before the first handler instruction is dispatched.
        /// </summary>
        /// <remarks>
        /// Subscribers MUST be pure observers (no <see cref="CpuState"/>
        /// mutation, no nested CPU stepping). Off when no subscriber is
        /// attached -- the exception-entry hot path skips invocation via a
        /// single null-check on the underlying delegate field.
        ///
        /// Typical uses: unit-test assertions ("the first exception after
        /// VBR move had vector 3 and handler PC 0xFFFFFFFF"), boot-diagnostic
        /// tracing, and debugger surfaces.
        /// </remarks>
        public event Mc68KExceptionEnteredHandler ExceptionEntered
        {
            add { _state.ExceptionEntered += value; }
            remove { _state.ExceptionEntered -= value; }
        }

        /// <inheritdoc/>
        protected override bool HasAccessClock => _state.AccessClock != null;

        /// <summary>
        /// Create a new MC68K CPU emulator.
        /// </summary>
        /// <param name="bus">System bus for memory access.</param>
        /// <param name="level">CPU level (68000, 68010, etc.).</param>
        /// <param name="addressMask">
        /// The address lines the chip has, or 0 for the usual ones of its level. A 68EC020 is a 68020
        /// with 24 of them: <c>0x00FFFFFF</c>.
        /// </param>
        /// <param name="options">What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.</param>
        /// <exception cref="NotSupportedException">The options ask for a way of counting clocks the CPU does not have.</exception>
        public MC68KCpu(ISystemBus bus, CpuLevel level = CpuLevel.M68000, uint addressMask = 0, CpuOptions? options = null)
            : base(bus, TimingsOf(level), options)
        {
            // Endian flows automatically from [CpuDescription] in CpuBase ctor.
            _state = default;
            _state.Bus = bus;
            _state.Owner = this;

            SetLevel(level, addressMask);

            // Default to supervisor mode
            _state.SupervisorFlag = 1;

            // Wire the reflection-only register surface for the debugger UI.
            _regs = new MC68KRegisters(this);
            CpuRegisters = _regs;
            AddressMask = _state.AddressMask;

            // Disassembler instance for the DAP `disassemble` request; the
            // DapDebugSession reads it via CpuBase.DebuggerDisassembler. Bound to THIS cpu
            // (not the raw bus) so it reads instruction words through the active address
            // translator — disassembly on an MMU/space machine (e.g. the Atari ST, whose
            // RAM/ROM lives in a physical space) sees the CPU's logical view instead of an
            // empty flat bus that would decode to 0xFFFF (ILLEGAL).
            _disassembler = new MC68KDisassembler(this, level);
        }

        // The bus cycles that AttachAccessClock needs are known up to the 68030.
        private static CpuTimings TimingsOf(CpuLevel level)
        {
            return level <= CpuLevel.M68030 ? CpuTimings.Normal | CpuTimings.Accurate : CpuTimings.Normal;
        }

        // What makes the core one processor and not another.
        private void SetLevel(CpuLevel level, uint addressMask)
        {
            _level = level;
            Timings = TimingsOf(level);

            // Set address mask and feature flags based on CPU level
            _state.AddressMask = level >= CpuLevel.M68020 ? 0xFFFFFFFF : 0x00FFFFFF;
            if (addressMask != 0) _state.AddressMask = addressMask;
            _state.Is060 = level >= CpuLevel.M68060 ? 1 : 0;
            _state.Is040Plus = level >= CpuLevel.M68040 ? 1 : 0;
            _state.Is020Plus = level >= CpuLevel.M68020 ? 1 : 0;
            _state.Is010Plus = level >= CpuLevel.M68010 ? 1 : 0;
            _state.CpuLevel = level;
            // FPU: 68040/68060 have integrated FPU (always enabled).
            // For 68020/030, host must attach external 68881/68882 via MC68881.AttachTo().
            if (level >= CpuLevel.M68040)
            {
                _state.Fpu.FpuEnabled = 1;
                _state.Fpu.FpuType = (int)FpuType.Integrated68040;
                if (level >= CpuLevel.M68060)
                {
                    _state.Fpu.FsaveVersionByte = 0x60;
                    _state.Fpu.FsaveIdleFrameSize = 0x00;
                }
                else
                {
                    _state.Fpu.FsaveVersionByte = 0x41;
                    _state.Fpu.FsaveIdleFrameSize = 0x00;
                }
            }

            // The configuration register starts with one instruction at a time and the FPU on.
            if (level >= CpuLevel.M68060)
            {
                _state.PCR = Mc68040Mmu.Identity060;
            }

            // The routines of this CPU level
            unsafe { _routines = RoutineTable.For(level); }
        }

        /// <summary>
        /// Gets or sets whether a 68030 has its MMU. Without it the processor is a 68EC030.
        /// </summary>
        /// <remarks>
        /// The 68EC030 takes no exception for the MMU's instructions: PMOVE reaches the two access control registers and
        /// the status register, PTEST looks in those, PFLUSH and PLOAD have no effect (Motorola, MC68EC030/D,
        /// instruction table; M68000 Family Programmer's Reference Manual, pages 6-51 and 6-68). ASSUMPTION: a
        /// PMOVE to the registers that are not there is lost. The documents do not say.
        /// To be set before the processor runs. <see cref="Replace"/> puts in a processor with its MMU.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the MMU is taken from a processor that is not a 68030.
        /// </exception>
        public bool HasMmu
        {
            get => _level >= CpuLevel.M68030 && _state.IsWithoutMmu == 0;
            set
            {
                if (!value && _level != CpuLevel.M68030) throw new InvalidOperationException("Only a 68030 can be told to have no MMU.");
                _state.IsWithoutMmu = value ? 0 : 1;
            }
        }

        /// <summary>
        /// Puts another processor of the family in this one's place, as a processor card does.
        /// </summary>
        /// <remarks>
        /// The new processor is as after power on, with the bus, the debugger and the event handlers of the old
        /// one. A clock given to <see cref="AttachAccessClock"/>, an address translator and a coprocessor are taken off.
        /// The machine resets it before it runs. Not to be called while an instruction runs.
        /// </remarks>
        /// <param name="level">
        /// The new processor.
        /// </param>
        /// <param name="addressMask">
        /// The address lines it has, or 0 for the usual ones of its level.
        /// </param>
        public void Replace(CpuLevel level, uint addressMask = 0)
        {
            Mc68KExceptionEnteredHandler? entered = _state.ExceptionEntered;
            ISystemBus bus = _state.Bus;
            AttachAccessClock(null);
            CountsMc68030Clocks = false;
            _state = default;
            _state.Bus = bus;
            _state.Owner = this;
            _state.ExceptionEntered = entered;
            _state.SupervisorFlag = 1;
            SetLevel(level, addressMask);
            AddressMask = _state.AddressMask;
            _disassembler = new MC68KDisassembler(this, level);
        }

        /// <summary>
        /// Switches the floating point unit inside a 68060 on or off.
        /// </summary>
        /// <remarks>
        /// This sets bit DFP of the processor configuration register, as a MOVEC of the program does (M68060 User's
        /// Manual, section 3.2.2.5). A reset switches the unit on again. It is for a machine whose start code, which
        /// is not in the ROM the machine runs, switches the unit off before the system starts.
        /// </remarks>
        /// <param name="isOn">
        /// True to let the unit run floating point instructions, false to have each of them take the
        /// floating-point disabled exception.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the processor is not a 68060.
        /// </exception>
        public void SwitchFloatingPointUnit(bool isOn)
        {
            if (_state.Is060 == 0) throw new InvalidOperationException("Only a 68060 can switch its floating point unit off.");
            uint off = Instructions.ConfigurationFloatingPointOff;
            Instructions.WriteConfiguration060(ref _state, isOn ? _state.PCR & ~off : _state.PCR | off);
        }

        /// <summary>The 68K instance the DAP debugger surface routes <c>disassemble</c> requests through.</summary>
        public override CPU.Base.DisassemblerBase? DebuggerDisassembler => _disassembler;

        /// <summary>
        /// Translates a logical (virtual) address to a physical address using the CPU's CURRENT
        /// MMU state, for debugger and boot-diagnostic use.
        /// </summary>
        /// <remarks>
        /// <para>
        /// When the MMU is disabled the logical address is returned unchanged. The translation is
        /// performed without any effect on the machine: no register, no kept translation and no
        /// <c>MMUSR</c> changes — it is safe to call from a debugger between instructions.
        /// </para>
        /// <para>
        /// This is the supported way for a host to read CPU-visible memory under an active page
        /// table (e.g. the Mac IIci 24-bit ROM window, where logical <c>0x008xxxxx</c> maps to
        /// ROM and low logical RAM is NOT identity-mapped). Translate the address, then read the
        /// resulting physical address from the bus.
        /// </para>
        /// </remarks>
        /// <param name="logical">The logical (virtual) address to translate.</param>
        /// <param name="isRead"><c>true</c> for a read access, <c>false</c> for a write access (the access type can select a different transparent-translation / page-protection result).</param>
        /// <param name="physical">The resulting physical address, or <c>0</c> if the translation faulted.</param>
        /// <returns><c>true</c> if translation succeeded; <c>false</c> if it faulted (no valid mapping).</returns>
        public bool TryTranslateLogicalToPhysical(uint logical, bool isRead, out uint physical)
        {
            return MmuTranslator.TryLook(ref _state, logical, isProgram: false, out physical);
        }

        /// <summary>
        /// Cold-path debugger read (see <see cref="CpuBase.ReadByteForDebugger"/>): returns
        /// the byte the CPU currently sees at the given LOGICAL address. When an Option-E
        /// address translator is installed (the MMU/space machines — Atari ST, Sun-2/3/4,
        /// Mac SE-30 / IIci, …) the read is translated through it and served from the
        /// physical bus, exactly like the execution path — so <c>mem.dump</c> /
        /// <c>disassemble</c> BYTES see real RAM/ROM instead of <c>0xFF</c> off the empty
        /// flat bus.
        /// </summary>
        /// <remarks>
        /// Uses <see cref="IAddressTranslator.TranslateAtContext"/> — the COLD verb — so the
        /// read never updates page-table ref/mod bits or the ATC and never throws; an
        /// unmapped address returns the <c>0xFF</c> sentinel. The current data-space function
        /// code (supervisor data 5 / user data 1) is passed as the side channel and the
        /// current translation context is used (<c>contextOverride = -1</c>). This is
        /// not routed through <see cref="TryTranslateLogicalToPhysical"/> when a translator is
        /// installed: that one knows the CPU's own MMU (<c>MmuTranslator</c>) only.
        /// <para>Honours the full <see cref="CpuBase.ReadByteForDebugger"/> override contract
        /// (cold, non-throwing, no live-state mutation, current context).</para>
        /// </remarks>
        /// <param name="address">Logical (CPU-visible) address to read.</param>
        /// <returns>The byte at <paramref name="address"/>, translated when a translator is installed; <c>0xFF</c> when unmapped.</returns>
        public override byte ReadByteForDebugger(uint address)
        {
            IAddressTranslator? translator = LogicalAccessWatch.Without(_state.Translator);
            if (translator != null)
            {
                int fc = _state.SupervisorFlag != 0 ? 5 : 1; // supervisor / user DATA space
                if (translator.TranslateAtContext(address, AccessKind.Read, fc, -1,
                                                  out uint pa, out int space, out _))
                {
                    // A peek, not ReadPhysical: no device read side effect, no streamer record,
                    // and no unmapped handler (on the Sun-3 that latches the bus-error register
                    // or throws a bus error out of the debugger's read).
                    return _state.PhysicalBus!.PeekPhysical(pa, space);
                }
                return 0xFF; // unmapped — sentinel, never throw (flat bus is meaningless here)
            }

            // No translator: the CPU's own MMU (68030 and later; the Mac IIci), and with that off the
            // address itself. A peek, so devices are not changed by being looked at.
            return MmuTranslator.TryLook(ref _state, address, isProgram: false, out uint own)
                ? _state.Bus.ReadMemory(own, ReadFlags.Debugger)
                : (byte)0xFF;
        }

        /// <summary>
        /// Cold-path debugger write (see <see cref="CpuBase.WriteByteForDebugger"/>): the
        /// write counterpart of <see cref="ReadByteForDebugger"/>. Translates the LOGICAL
        /// address through the active Option-E translator and writes the physical byte; an
        /// unmapped address drops the write (never throws). Goes through the CPU's own MMU when
        /// no translator is installed. Uses the COLD verb
        /// <see cref="IAddressTranslator.TranslateAtContext"/> (no ref/mod/ATC mutation),
        /// the current data-space function code, and the current context — honouring the
        /// <see cref="CpuBase.WriteByteForDebugger"/> override contract.
        /// </summary>
        /// <param name="address">Logical (CPU-visible) address to write.</param>
        /// <param name="value">The byte to store; dropped when the address is unmapped.</param>
        public override void WriteByteForDebugger(uint address, byte value)
        {
            IAddressTranslator? translator = LogicalAccessWatch.Without(_state.Translator);
            if (translator != null)
            {
                int fc = _state.SupervisorFlag != 0 ? 5 : 1; // supervisor / user DATA space
                if (translator.TranslateAtContext(address, AccessKind.Write, fc, -1,
                                                  out uint pa, out int space, out _))
                {
                    _state.PhysicalBus!.WritePhysical(pa, space, value);
                }
                return; // unmapped — drop the write
            }

            if (MmuTranslator.TryLook(ref _state, address, isProgram: false, out uint own)) _state.Bus.WriteMemory(own, value);
        }

        /// <summary>
        /// Tells a debugger of the program's data accesses, by logical address.
        /// </summary>
        /// <remarks>
        /// Costs nothing while there is no handler: see <see cref="LogicalAccessWatch"/>. After the handler is taken
        /// away the CPU goes back to its own way to memory at its next instruction.
        /// </remarks>
        /// <param name="handler">
        /// Told of each byte, or null to end it.
        /// </param>
        /// <returns>
        /// True: every CPU of the family can.
        /// </returns>
        public override bool WatchLogicalAccesses(MemoryAccessedHandler? handler)
        {
            lock (_watchGate)
            {
                if (_state.Translator is LogicalAccessWatch watch) watch.SetHandler(handler);
                else if (handler != null) _state.Translator = new LogicalAccessWatch(_state.Translator, handler, _watchGate);
            }

            return true;
        }

        /// <summary>
        /// Step over treats JSR, BSR and TRAP as one step. Encodings and lengths: M68000 Family
        /// Programmer's Reference Manual.
        /// </summary>
        /// <param name="address">
        /// The address after the call; 0 when there is no call.
        /// </param>
        /// <returns>
        /// True when the next instruction is a call.
        /// </returns>
        public override bool TryGetStepOverTarget(out uint address)
        {
            uint pc = _state.PC;
            int opcode = (ReadByteForDebugger(pc & AddressMask) << 8) | ReadByteForDebugger((pc + 1) & AddressMask);
            uint length = CallLength(opcode, pc);
            address = length == 0 ? 0 : (pc + length) & AddressMask;
            return length != 0;
        }

        /// <inheritdoc/>
        public override bool TryGetStackPointer(out uint address)
        {
            address = RegisterAccess.GetA7(ref _state, _state.SupervisorFlag != 0);
            return true;
        }

        // Bytes of the call at pc, 0 when the opcode is not a call.
        private uint CallLength(int opcode, uint pc)
        {
            if ((opcode & 0xFFF0) == 0x4E40) return 2;          // TRAP #n
            if ((opcode & 0xFF00) == 0x6100)                    // BSR
            {
                int displacement = opcode & 0xFF;
                if (displacement == 0) return 4;
                return displacement == 0xFF && _state.Is020Plus != 0 ? 6u : 2u;
            }
            if ((opcode & 0xFFC0) != 0x4E80) return 0;          // not JSR

            switch (opcode & 0x3F)
            {
                case 0x38: return 4;                            // (xxx).W
                case 0x39: return 6;                            // (xxx).L
                case 0x3A: return 4;                            // (d16,PC)
                case 0x3B: return IndexedCallLength(pc);        // (d8,PC,Xn)
            }
            switch ((opcode >> 3) & 7)
            {
                case 2: return 2;                               // (An)
                case 5: return 4;                               // (d16,An)
                case 6: return IndexedCallLength(pc);           // (d8,An,Xn)
                default: return 0;
            }
        }

        // The 68020 can put up to four more words behind the extension word (bit 8 set): base
        // displacement size in bits 5-4, outer displacement size in bits 1-0 (2 = word, 3 = long).
        private uint IndexedCallLength(uint pc)
        {
            int extension = (ReadByteForDebugger((pc + 2) & AddressMask) << 8) | ReadByteForDebugger((pc + 3) & AddressMask);
            if (_state.Is020Plus == 0 || (extension & 0x100) == 0) return 4;

            uint length = 4;
            int baseSize = (extension >> 4) & 3;
            int outerSize = extension & 3;
            if (baseSize >= 2) length += baseSize == 2 ? 2u : 4u;
            if (outerSize >= 2) length += outerSize == 2 ? 2u : 4u;
            return length;
        }

        /// <summary>
        /// Create a new MC68K CPU emulator without a bus (for testing only).
        /// </summary>
        public MC68KCpu()
            : base(null!)
        {
            // Endian flows automatically from [CpuDescription] in CpuBase ctor.
            _level = CpuLevel.M68000;
            Timings = TimingsOf(_level);
            _state = default;
            _state.Owner = this;
            _state.AddressMask = 0x00FFFFFF;
            _state.SupervisorFlag = 1;
            _state.HasFunctionCodeOverride = 0;
            unsafe { _routines = RoutineTable.For(_level); }

            _regs = new MC68KRegisters(this);
            CpuRegisters = _regs;
            AddressMask = _state.AddressMask;
        }

        /// <summary>
        /// Reset the CPU: reads SSP from vector 0 and PC from vector 4 via the bus.
        /// Sets supervisor mode, clears trace, sets interrupt mask to 7.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            if (_state.Bus == null)
                return;

            // Enter supervisor mode, disable trace, mask all interrupts
            _state.SupervisorFlag = 1;
            _state.TraceFlag = 0;
            _state.TraceFlagT0 = 0;
            _state.MasterFlag = 0;
            _state.InterruptMask = 7;
            _state.StopFlag = 0;
            _state.HaltedFlag = 0;

            // Drop any cached MMU translations so a warm reset can't reuse a stale mapping from
            // the previous run (the one PLOAD brought in and all others).
            _state.AtcValid = 0;
            MmuTranslator.FlushTlb(ref _state);
            // Reset also turns translation off: the MC68030 User's Manual (section 9, the
            // translation control register) says the E bit of TC is cleared by a reset, so the
            // processor runs untranslated until the operating system enables the MMU again. The
            // reset vectors below are fetched untranslated for the same reason. Found 2026-11-02:
            // a warm reset of a Mac IIci whose ROM had enabled the MMU walked the old page tables
            // for the reset vector and took a bus error at address 0.
            _state.TC &= 0x7FFFFFFFu;
            _state.MmuEnabled = 0;
            if (_state.Is040Plus != 0) Mc68040Mmu.Reset(ref _state);
            // A reset clears EDEBUG, DFP and ESS: the floating point unit of a 68060 is on again (M68060 User's
            // Manual, section 3.2.2.5).
            if (_state.Is060 != 0) Instructions.WriteConfiguration060(ref _state, 0);
            _state.LineFFrame = 0;
            _pipeline040?.Reset();
            if (_state.Fpu.FpuEnabled != 0) MC68881.ResetFpu(ref _state);

            // A reset empties the instruction cache and switches it off (MC68020 User's Manual,
            // "Reset": the cache control register is cleared). A machine that puts its ROM at 0 for
            // the reset would otherwise run old instructions from the cache.
            _state.CACR = 0;
            const uint ClearCache = 8;
            MemoryAccess.UpdateInstructionCacheControl(ref _state, ClearCache);
            Mc68040Caches.UpdateEnabled(ref _state);

            // Read initial SSP ($0) and PC ($4) from the reset vector exactly as the 68000
            // reset sequence does: point PC at 0 and fetch both longs from the INSTRUCTION
            // STREAM. Musashi's m68k_pulse_reset is literally:
            //     m68ki_jump(0); REG_SP = m68ki_read_imm_32(); REG_PC = m68ki_read_imm_32();
            // i.e. the reset vectors are read as the very start of the program stream, in
            // supervisor PROGRAM space (FC=6) — NOT the supervisor-DATA path (FC=5) that
            // ordinary exception vector fetches use.
            //
            // FetchLong IS that instruction-stream read: it sets program-space FC
            // (SupervisorFlag ? 6 : 2 → 6 here, since reset already entered supervisor mode),
            // uses AccessKind.InstructionFetch, and routes through the active address
            // translator (Option-E MMU machines: _state.Translator + _state.PhysicalBus),
            // falling back to the flat bus when no translator is installed. So a machine
            // whose RAM/ROM lives in a physical memory space — e.g. the Atari ST, whose
            // decoder redirects $0-$7 to the TOS ROM header — maps the reset fetch the same
            // way it maps execution, while flat-bus machines behave byte-for-byte as before.
            // A reset takes no time here, so the clock is not told of these reads.
            RetroCore.Abstractions.Scheduling.ICpuAccessClock? clock = _state.AccessClock;
            _state.AccessClock = null;
            _state.PC = 0;
            _state.SSP = MemoryAccess.FetchLong(ref _state);   // SSP from $0 (PC advances to 4)
            _state.PC = MemoryAccess.FetchLong(ref _state);    // PC  from $4
            _state.AccessClock = clock;
            _state.BusCycleClocks = 0;
            _state.OverlapClocks = 0;
            _state.ReportedClocks = 0;
            _state.WaitClocks = 0;
            _state.ClocksInTable = 0;

            // Clear VBR (68010+), initialize SFC/DFC to UserDataSpace.
            // Motorola spec says SFC/DFC are "unaffected" by reset (undefined on power-up).
            // Match old Cpu68K behavior: DFC=SFC=1 (UserDataSpace) after reset.
            _state.VBR = 0;
            _state.SFC = 1;
            _state.DFC = 1;
            _state.HasFunctionCodeOverride = 0;

            // Reset cycle counters
            _state.Cycles = 0;
            _state.TotalCycles = 0;
        }

        #region Exception Hook

        /// <summary>
        /// Delegate for the exception observation hook.
        /// Fires when any CPU exception is processed (bus error, address error,
        /// illegal instruction, privilege violation, traps, etc.).
        /// This is a high-performance hook — keep implementations fast.
        /// </summary>
        /// <param name="vector">Exception vector number (2=bus error, 3=address error, etc.).</param>
        /// <param name="pc">PC at the time of the exception (faulting instruction).</param>
        /// <param name="accessAddress">Address that caused the fault (for bus/address errors), or 0.</param>
        /// <param name="isRead">True if the faulting access was a read (bus/address errors only).</param>
        public delegate void ExceptionHookHandler(byte vector, uint pc, uint accessAddress, bool isRead);

        /// <summary>
        /// Fires when any CPU exception is caught and about to be processed.
        /// External code can observe exceptions without affecting execution.
        /// Multiple subscribers are supported.
        /// </summary>
        public event ExceptionHookHandler? OnException;

        /// <summary>
        /// Invoke the exception hook if any subscribers are registered.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void FireExceptionHook(byte vector, uint pc, uint accessAddress, bool isRead)
        {
            OnException?.Invoke(vector, pc, accessAddress, isRead);
        }

        #endregion Exception Hook

        /// <summary>
        /// Pending interrupt level (0 = none, 1-7 = level).
        /// Set by external hardware to request an interrupt.
        /// </summary>
        public int PendingInterruptLevel { get; set; }

        /// <summary>
        /// Pending interrupt vector number (0 = use autovector 24+level, non-zero = use this vector).
        /// Set by external hardware during IACK cycle for vectored interrupts.
        /// </summary>
        public int PendingInterruptVector { get; set; }

        /// <summary>
        /// Delegate for the interrupt-acknowledged notification hook.
        /// Fires right after the CPU has processed an interrupt and auto-cleared
        /// the pending-interrupt registers, so external interrupt aggregators / chips
        /// can deassert their IRQ lines and re-evaluate the pending interrupt state.
        /// </summary>
        /// <param name="level">IPL level that was just acknowledged (1-7).</param>
        /// <param name="vector">Vector number that was used (autovector 24+level or vectored).</param>
        public delegate void InterruptAcknowledgedHandler(int level, int vector);

        /// <summary>
        /// Fires after the CPU has accepted and processed a pending interrupt,
        /// immediately after <see cref="PendingInterruptLevel"/> and
        /// <see cref="PendingInterruptVector"/> have been auto-cleared.
        /// </summary>
        /// <remarks>
        /// <para>This is the "IACK done" notification — subscribers can use it to
        /// drive chip-side <c>InterruptAck</c> methods (e.g. <c>Z8530SCC.InterruptAck</c>)
        /// or to re-arm an interrupt aggregator whose latched "last IPL driven"
        /// counter would otherwise miss the next assertion of the same IPL.
        /// </para>
        /// <para>Ported semantically from the legacy
        /// <c>Emulated.HW.Motorola.CPU.MC68K.Cpu68K.OnInterruptAck</c> hook
        /// (see <c>Emulated.Machines/Sun/Sun3/MachineSun3.cs:285</c> and
        /// <c>MachineSun3Memory.cs:2011-2061</c> for the legacy consumer wiring).
        /// </para>
        /// </remarks>
        public event InterruptAcknowledgedHandler? OnInterruptAcknowledged;

        // The clocks of one step in STOP: about those of an ordinary instruction, because the host works
        // out how many steps to ask for from the clocks a step takes.
        private const int MostClocksOfAWait = 16;
        private const int ClocksPerFetch = 4;

        /// <summary>
        /// Delegate for the interrupt acknowledge cycle: the hardware around the CPU is asked which
        /// vector the interrupt at <paramref name="level"/> uses, at the moment the CPU takes it.
        /// </summary>
        /// <param name="level">The interrupt level the CPU is taking (1-7).</param>
        /// <returns>
        /// The vector number to use (for example 24 for a spurious interrupt, 24 + level for an
        /// autovector, or the number a chip puts on the bus), or 0 to leave the vector as it is:
        /// <see cref="PendingInterruptVector"/> when that is set, otherwise the autovector.
        /// </returns>
        public delegate int InterruptVectorRequestHandler(int level);

        /// <summary>
        /// Asked once for every interrupt the CPU takes, after the CPU has decided to take it and
        /// before it enters the interrupt. <see langword="null"/> (the default) means nobody is asked.
        /// </summary>
        /// <remarks>
        /// <para>On the real 68000 the interrupting device names its vector during the interrupt
        /// acknowledge bus cycle, not when it raises its request. Hardware whose answer can change
        /// in between (a chip with several sources of its own, where a more urgent source may have
        /// turned up) sets this instead of writing <see cref="PendingInterruptVector"/> in advance.
        /// The handler may also lower its own request line here, as the device does on the real bus.
        /// </para>
        /// <para>Cost: one null check per interrupt taken, none per instruction.</para>
        /// </remarks>
        public InterruptVectorRequestHandler? InterruptVectorRequest { get; set; }

        /// <summary>
        /// Execute a single instruction.
        /// Returns the number of cycles consumed.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public unsafe int ExecuteOne()
        {
            // CPU halted (double bus fault): nothing runs
            // but the clock: the rest of the machine goes on.
            if (_state.HaltedFlag != 0)
            {
                _state.Cycles = 1;
                return EndWithoutInstruction();
            }

            // Breakpoint check at instruction boundary. Single null-check when no
            // debugger is attached (predicted-not-taken). When a DAP client has
            // set a breakpoint at the current PC, EnterStopMode(PAUSED) is raised
            // and ExecuteOne returns 0 cycles so the run loop yields cleanly.
            // Not while the CPU waits after STOP: PC then stands on the next
            // instruction, which runs only when an interrupt handler returns to it.
            if (_state.StopFlag == 0 && CheckBreakpointAndHaltIfHit()) return 0;

            _state.Cycles = 0;

            // Check for pending interrupts — must run BEFORE the StopFlag idle
            // check so an arriving IRQ wakes the CPU from a STOP. Mirrors legacy
            // Emulated.Machines/68K/Cpu680xx.cs:412-415 which clears StopFlag in
            // CheckAndFeedInterrupts before dispatching the IRQ.
            if (PendingInterruptLevel > 0 &&
                (PendingInterruptLevel > _state.InterruptMask || PendingInterruptLevel == 7))
            {
                _state.PPC = _state.PC;
                _state.StopFlag = 0;   // Wake from STOP (no-op if not stopped)

                int level = PendingInterruptLevel;
                int vector = PendingInterruptVector > 0 ? PendingInterruptVector : 24 + level;

                // Interrupt acknowledge cycle: hardware that names its vector only now is asked.
                // An answer of 0 leaves the vector as worked out above.
                InterruptVectorRequestHandler? vectorRequest = InterruptVectorRequest;
                if (vectorRequest != null)
                {
                    int answered = vectorRequest(level);
                    if (answered > 0) vector = answered;
                }

                PendingInterruptLevel = 0;
                PendingInterruptVector = 0;
                // Notify external aggregators / chips that this IPL has been
                // serviced so they can deassert their IRQ lines and re-evaluate.
                // Mirrors the legacy Cpu68K.OnInterruptAck hook consumed by
                // Emulated.Machines/Sun/Sun3/MachineSun3.cs:285 ->
                // MachineSun3Memory.InterruptAck (lines 2011-2061).
                // They are told before the stack is written: with an access clock the chips move
                // during those writes, and a request that comes then is a new one.
                OnInterruptAcknowledged?.Invoke(level, vector);
                bool onMasterStack = _state.MasterFlag != 0;
                _state.Cycles += ExceptionHandling.ProcessInterrupt(ref _state, level, vector);
                if (CountsTables)
                {
                    _state.Cycles = CountTableException(onMasterStack ? Mc68030Clocks.InterruptFromMasterStack : Mc68030Clocks.Interrupt);
                }
                return EndWithoutInstruction();
            }

            // Soft stop (STOP instruction was executed) — idle until next IRQ
            // wakes the CPU above. Mirrors legacy Cpu680xx.cs:189 which gates
            // ExecuteOneSafe on stopMode==NONE, and matches ExecuteMany's check
            // at MC68KCpu.cs:491. Without this, ExecuteOne would fetch the
            // instruction past STOP and run unintended code (SunOS idle loop
            // becomes a runaway spin).
            // The clock keeps running while the CPU waits.
            if (_state.StopFlag != 0)
            {
                _state.Cycles = _state.AccessClock != null ? WaitForInterrupt(_state.AccessClock) : 1;
                return EndWithoutInstruction(waited: true);
            }

            _state.PPC = _state.PC;

            // Remember trace state before instruction
            int traceT1Active = _state.TraceFlag;
            int traceT0Active = _state.TraceFlagT0;

            // Clear flow-change flag — instructions that change flow will set it
            _state.FlowChangeFlag = 0;

            // Fetch opcode
            uint preFetchPc = _state.PPC;
            ushort opcode = MemoryAccess.FetchWord(ref _state);
            _state.IR = opcode;

            // One field read and one branch that is never taken while tracing is off.
            if (TraceActive)
                DispatchTraced(preFetchPc, opcode);
            else
                _routines[opcode](ref _state, opcode);

            if (_state.PendingTrap != 0) return EnterTrap(_state.PendingTrap);
            if (_tableClocks != null) _state.Cycles = CountTableClocks(_tableClocks, opcode);
            else if (_pipeline040 != null) _state.Cycles = CountPipelineClocks(_pipeline040, opcode);

            // Handle trace exceptions after instruction
            // T1: trace every instruction
            // T0: trace only on flow change (instruction set FlowChangeFlag)
            bool doTrace = false;
            if (traceT1Active != 0 && _state.StopFlag == 0)
            {
                doTrace = true;
            }
            else if (traceT0Active != 0 && _state.StopFlag == 0 && _state.FlowChangeFlag != 0)
            {
                doTrace = true;
            }

            if (doTrace)
            {
                ExceptionHandling.ProcessException(ref _state, TrapVector.Trace);
                _state.Cycles += CountsTables ? CountTableException(Mc68030Clocks.Trace) : 34;
            }

            // Retire the instruction on the base counters. Without this the base
            // TotalInstructionsExecuted / TotalCycles stay 0 — the trace-ring header
            // and the DAP getCpuTraceRing report both read these, so an unaccounted
            // CPU reports "0 instructions executed" even while the PC advances.
            if (_state.AccessClock != null) ReportEndOfInstruction();
            AccountInstruction(_state.Cycles);

            _state.TotalCycles += _state.Cycles;
            return _state.Cycles;
        }

        /// <summary>
        /// Runs one fetched instruction with the attached tracer called before and after it.
        /// </summary>
        /// <remarks>
        /// A method of its own, so that <see cref="ExecuteOne"/> has no room for the trace record to
        /// clear on every instruction.
        /// </remarks>
        /// <param name="pc">Address of the instruction.</param>
        /// <param name="opcode">Its first word.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private unsafe void DispatchTraced(uint pc, ushort opcode)
        {
            // Instruction size: 2 bytes at least. The handlers fetch the extension words, so a tracer
            // that needs the real length reads PPC..PC after the instruction.
            CpuTraceEvent evt = new CpuTraceEvent(pc, opcode, 2, InstructionFlags.None, this);
            TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            _routines[opcode](ref _state, opcode);
            if (_state.PendingTrap == 0) TraceInstruction(in evt, CpuTraceStage.AfterExecution);
        }

        // The clocks of the instruction that has just run: its line of the manual's tables, less what it
        // overlapped of the one before.
        private int CountTableClocks(Mc68030Clocks.Line[] lines, ushort opcode)
        {
            Mc68030Clocks.Line line = lines[opcode];
            bool hasFullFormat = (_state.IndexWords & 0x01000100) != 0;
            if (line.Varies == Mc68030Clocks.Varies.Branches)
            {
                if (_state.FlowChangeFlag != 0) line = Mc68030Clocks.BranchTaken;
            }
            else if (line.Varies != Mc68030Clocks.Varies.No || hasFullFormat)
            {
                line = _level == CpuLevel.M68020
                    ? Mc68020Clocks.Find(opcode, _state.IndexWords, _state.InstructionDetail)
                    : Mc68030Clocks.Find(opcode, _state.IndexWords, _state.InstructionDetail);
            }
            _state.InstructionDetail = 0;
            _state.IndexWords = 0;
            int clocks = line.Clocks - Math.Min(line.Head, _tail);
            _tail = line.Tail;
            return clocks;
        }

        // The same for a 68040: its tables have other columns.
        private int CountPipelineClocks(Mc68040Pipeline pipeline, ushort opcode)
        {
            Mc68040Clocks.Line line = Mc68040Clocks.Lines[opcode];
            uint detail = _state.InstructionDetail;
            bool hasFullFormat = (_state.IndexWords & 0x01000100) != 0;
            if (line.Varies != Mc68030Clocks.Varies.No || hasFullFormat)
            {
                line = Mc68040Clocks.Find(opcode, _state.IndexWords, detail, _state.FlowChangeFlag != 0);
            }
            _state.InstructionDetail = 0;
            _state.IndexWords = 0;
            return pipeline.Count(in line, opcode, detail);
        }

        // The clocks of an exception that ended an instruction, after which nothing of it overlaps. The manual of the 68040
        // has one number for an interrupt, a trace and a fault.
        private int CountTableException(int clocks, int clocks040 = Mc68040Clocks.Exception)
        {
            _state.InstructionDetail = 0;
            _state.IndexWords = 0;
            _tail = 0;
            if (_pipeline040 != null) return _pipeline040.CountException(clocks040);
            return _level == CpuLevel.M68020 ? Mc68020Clocks.OfException(clocks) : clocks;
        }

        // M68000 User's Manual (M68000UM/AD, ninth edition), Table 8-14, "Exception Processing
        // Execution Times". It does not name line A and line F; they are taken as illegal
        // instructions. The later processors have other times; they are not built, and all their
        // traps take the 50 clocks they have always had here.
        private int TrapClocks(TrapVector vector)
        {
            if (CountsTables) return CountTableException(Mc68030Clocks.Trap(vector), Mc68040Clocks.Trap(vector));
            if (_state.Is010Plus != 0) return 50;
            switch (vector)
            {
                case TrapVector.ChkInstruction: return 40;
                case TrapVector.DivideByZero: return 38;
                default: return 34;
            }
        }

        /// <summary>
        /// Ends a step whose instruction trapped: enters the exception with the clocks of the entry.
        /// </summary>
        /// <param name="vector">The trap.</param>
        /// <returns>
        /// The clocks of the step.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int EnterTrap(TrapVector vector)
        {
            _state.PendingTrap = 0;
            _state.HasFunctionCodeOverride = 0;
            // The operand has been fetched when a division or CHK finds out that it must trap.
            bool hasOperand = vector == TrapVector.DivideByZero || vector == TrapVector.ChkInstruction;
            _state.Cycles = hasOperand && _state.Is010Plus == 0 ? _state.Cycles : 0;
            FireExceptionHook((byte)vector, _state.PPC, 0, true);

            try
            {
                ExceptionHandling.ProcessException(ref _state, vector);
            }
            catch (Exception)
            {
                // Double fault: the stack or the vector table could not be used.
                _state.HaltedFlag = 1;
                _state.StopFlag = 1;
            }

            _state.Cycles += TrapClocks(vector);
            return EndWithoutInstruction();
        }

        /// <summary>
        /// Execute a single instruction with exception handling.
        /// Traps bus/address errors instead of throwing.
        /// Returns the number of cycles consumed.
        ///
        /// On bus/address error, all D/A registers are rolled back to pre-instruction
        /// values before pushing the exception frame. This matches how the C emulator
        /// (and real 68010 hardware) ensures clean instruction restart after RTE.
        /// Without rollback, partially-executed instructions (MOVEM, post-increment,
        /// pre-decrement) leave corrupted registers that cause wrong behavior on restart.
        /// </summary>
        public int ExecuteOneSafe()
        {
            // Snapshot registers for rollback on bus/address error.
            SavedRegisters saved = SavedRegisters.Of(ref _state);
            // X and Z are read by the instructions that carry on a longer number (NEGX, ADDX, ABCD, ROXL), so
            // they too must be as before when the instruction runs again. The other flags are only written.
            int savedX = _state.XFlag, savedNotZ = _state.NotZFlag;

            try
            {
                return ExecuteOne();
            }
            catch (Cpu68KTrapException trap)
            {
                if (trap.Vector != TrapVector.BusError && trap.Vector != TrapVector.AddressError)
                {
                    return EnterTrap(trap.Vector);
                }

                _state.HasFunctionCodeOverride = 0;
                _state.Cycles = 0;
                FireExceptionHook((byte)trap.Vector, _state.PPC, trap.AccessAddress, trap.IsRead);

                try
                {
                    SavedRegisters.Of(ref _state) = saved;
                    _state.XFlag = savedX;
                    _state.NotZFlag = savedNotZ;
                    ExceptionHandling.ProcessBusAddressError(
                        ref _state, trap.Vector, trap.AccessAddress, trap.IsRead, _state.IR);
                }
                catch (Exception)
                {
                    // Double fault — let the adapter layer (Cpu680xx) handle logging
                    _state.HaltedFlag = 1;
                    _state.StopFlag = 1;
                }

                _state.Cycles += CountsTables ? CountTableException(Mc68030Clocks.BusFault) : 50;
                return EndWithoutInstruction();
            }
            catch (BusErrorException busError)
            {
                _state.HasFunctionCodeOverride = 0;
                _state.Cycles = 0;
                FireExceptionHook((byte)TrapVector.BusError, _state.PPC, busError.Address, busError.IsRead);

                try
                {
                    SavedRegisters.Of(ref _state) = saved;
                    _state.XFlag = savedX;
                    _state.NotZFlag = savedNotZ;
                    ExceptionHandling.ProcessBusAddressError(
                        ref _state, TrapVector.BusError, busError.Address, busError.IsRead, _state.IR);
                }
                catch (Exception)
                {
                    // Double fault during bus error — let the adapter layer handle logging
                    _state.HaltedFlag = 1;
                    _state.StopFlag = 1;
                }

                _state.Cycles += CountsTables ? CountTableException(Mc68030Clocks.BusFault) : 50;
                return EndWithoutInstruction();
            }
        }

        // Lets clocks pass from chip to chip until one asks for an interrupt that will be taken, so the
        // CPU wakes on the same clock as when it looks on every clock. The clocks are reported already.
        private int WaitForInterrupt(RetroCore.Abstractions.Scheduling.ICpuAccessClock clock)
        {
            int waited = 0;
            do
            {
                waited += clock.WhileWaiting(MostClocksOfAWait - waited);
            }
            while (waited < MostClocksOfAWait && PendingInterruptLevel <= _state.InterruptMask && PendingInterruptLevel != 7);
            _state.ReportedClocks = waited;
            return waited;
        }

        /// <summary>
        /// Ends a step that retired no instruction (interrupt entry, trap, waiting in STOP): its
        /// clocks count, so <see cref="CpuBase.TotalCycles"/> is always the sum of what was returned.
        /// </summary>
        /// <param name="waited">
        /// True when the step was only waiting for an interrupt: its clocks are clocks that passed, not
        /// a count from the 68000's tables.
        /// </param>
        /// <returns>
        /// The clocks of the step.
        /// </returns>
        private int EndWithoutInstruction(bool waited = false)
        {
            if (_state.AccessClock != null) ReportEnd(waited ? _state.Cycles : ClocksOfStep());
            AccountCycles(_state.Cycles);
            _state.TotalCycles += _state.Cycles;
            return _state.Cycles;
        }

        // The end of an instruction that ran to its end. The 68000 fetches the next word before the last
        // clocks it works without the bus, and it gets the bus in steps of four clocks, so what is left
        // over of such a step is counted after that fetch. A branch has its fetches last.
        // A 68020 fetches by longs, and all its clocks are in its table.
        private void ReportEndOfInstruction()
        {
            if (_state.Is020Plus != 0)
            {
                ReportEnd(ClocksOfStep());
                return;
            }

            int cycles = _state.Cycles + _state.OverlapClocks;
            if (_state.FlowChangeFlag != 0)
            {
                if (cycles - _state.BusCycleClocks >= ClocksPerFetch) MemoryAccess.ReportTargetFetch(ref _state);
                ReportEnd(ClocksOfStep());
                return;
            }

            int left = System.Math.Max(cycles - _state.BusCycleClocks, 0) % ClocksPerFetch;
            _state.OverlapClocks = left;
            ReportClocks(System.Math.Max(cycles, _state.BusCycleClocks) - left);
        }

        /// <summary>
        /// Gives the clock what is left of this step and adds the waits to its length. After it the
        /// clock and <see cref="CpuState.Cycles"/> agree.
        /// </summary>
        /// <param name="cycles">
        /// The length of the step without waits.
        /// </param>
        private void ReportEnd(int cycles)
        {
            _state.OverlapClocks = 0;
            ReportClocks(cycles);
        }

        private void ReportClocks(int cycles)
        {
            _state.AccessClock!.AfterInstruction(cycles - _state.ReportedClocks);
            _state.Cycles = cycles + _state.WaitClocks;
            _state.BusCycleClocks = 0;
            _state.ReportedClocks = 0;
            _state.WaitClocks = 0;
            _state.ClocksInTable = 0;
            _state.CacheUse = 0;
        }

        // The length of a step without waits, from the clock count in CpuState.Cycles: that of a 68000, or for a
        // 68020 that of its table.
        private int ClocksOfStep()
        {
            if (_state.Is020Plus == 0)
            {
                // A trap in the middle of an instruction starts its own count, and a wrong entry in the
                // cycle table can be too low: the bus cycles that were done are the least it can be.
                return System.Math.Max(_state.Cycles + _state.OverlapClocks, _state.BusCycleClocks);
            }

            // A step is never without clocks, or it would look like a stop at a breakpoint.
            return System.Math.Max(1, _state.BusCycleClocks + System.Math.Max(0, _state.Cycles - _state.ClocksInTable));
        }

        /// <summary>
        /// Makes the CPU report its clocks before each memory access and at the end of each
        /// instruction, or stops it when <paramref name="clock"/> is null.
        /// </summary>
        /// <remarks>
        /// On a 68000 or 68010 every long is two word bus cycles of four clocks. With an address translator
        /// each cycle is reported with its physical address. On a 68020 a bus cycle is three clocks, a long
        /// that lies right in 32-bit memory is one of them, and the time beside the accesses comes from the
        /// timing tables. A 68030 is reported like a 68020, with the bus cycles of two clocks that its tables assume
        /// (<see cref="Mc68030Clocks"/>). Slower memory asks for waits.
        /// The address is the physical one, after the processor's own translation. Reads of the translation tables and hits in
        /// its data cache are not reported.
        /// <para>A 68040 and a 68060 have bus cycles of two clocks, C1 and C2 (M68040 User's Manual, section 7.4.1), and the
        /// time beside them comes from the tables and the pipeline of the 68040 (<see cref="Mc68040Pipeline"/>).
        /// ASSUMPTION: the 68060 takes the clocks of the 68040, because its own tables are not built. It can do two
        /// instructions in a clock, so it runs slower here than the real one at the same crystal.</para>
        /// </remarks>
        /// <param name="clock">
        /// Receives the clocks. It moves the chips itself, so the machine's run loop must not.
        /// </param>
        /// <exception cref="System.NotSupportedException">
        /// Thrown for a 68020 or later with a translator outside the processor.
        /// </exception>
        public void AttachAccessClock(RetroCore.Abstractions.Scheduling.ICpuAccessClock? clock)
        {
            bool isTranslated020 = _state.Is020Plus != 0 && LogicalAccessWatch.Without(_state.Translator) != null;
            if (clock != null && isTranslated020)
            {
                throw new System.NotSupportedException(
                    "Reporting each access needs a 68000 or 68010, or a later processor without a translator outside the processor.");
            }
            _state.AccessClock = clock;
            _state.ClocksPerBusCycle = _level switch
            {
                CpuLevel.M68000 or CpuLevel.M68010 => 4,
                CpuLevel.M68020 => 3,
                _ => 2,
            };
            if (_level == CpuLevel.M68020) _tableClocks = clock != null ? Mc68020Clocks.Lines : null;
            if (_level == CpuLevel.M68030 && clock != null) _tableClocks = Mc68030Clocks.Lines;
            _pipeline040 = _level >= CpuLevel.M68040 && clock != null ? new Mc68040Pipeline() : null;
            _tail = 0;
            _state.FetchedAddress = CpuState.NothingFetched;
            _state.BusCycleClocks = 0;
            _state.OverlapClocks = 0;
            _state.ReportedClocks = 0;
            _state.WaitClocks = 0;
            _state.ClocksInTable = 0;
            _state.TableClocksPerCycle = _level >= CpuLevel.M68040 ? 0 : 2;
            _state.CacheUse = 0;
            Mc68040Caches.UpdateEnabled(ref _state);
        }

        /// <summary>
        /// Execute instructions until the specified number of cycles have been consumed.
        /// Returns the actual number of cycles consumed (may overshoot slightly).
        /// </summary>
        public int ExecuteMany(int targetCycles)
        {
            int consumed = 0;
            while (consumed < targetCycles)
            {
                if (_state.StopFlag != 0)
                {
                    // CPU is stopped — consume remaining cycles
                    consumed = targetCycles;
                    break;
                }

                consumed += ExecuteOneSafe();
            }
            return consumed;
        }
    }
}
