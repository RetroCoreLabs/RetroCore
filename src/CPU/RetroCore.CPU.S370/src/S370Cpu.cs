//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Sources for everything in this package (page numbers in comments are printed pages):
//  - IBM System/360 Principles of Operation, GA22-6821-8, November 1970.
//  - IBM System/370 Principles of Operation, GA22-7000-4, September 1975.
//  - IBM System/370 Reference Summary, GX20-1850-3, November 1976.
// Written from those manuals. The host TCP/IP instruction, which no IBM machine has, comes from
// another emulator: see S370HostTcpIp.cs.
//

using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// An IBM System/360 or System/370 central processing unit.
    /// </summary>
    /// <remarks>
    /// <para><b>One core, several models.</b> The model decides which instruction groups exist,
    /// whether there are control registers, the power-on values and (for real models, later)
    /// the instruction times. See <see cref="S370ModelProfile"/>.</para>
    /// <para><b>Storage.</b> Main storage is RAM on the shared system bus, which this CPU sets
    /// to big-endian (the byte with the lowest address is the most significant, GA22-6821-8
    /// "Information Formats"). Addresses are 24 bits. Storage installed is
    /// <see cref="StorageSize"/> bytes from address 0; an access at or beyond it is an
    /// addressing exception, checked here before the bus is touched.</para>
    /// <para><b>Interruptions.</b> Program, supervisor-call, external, I/O and restart
    /// interruptions are taken as on the real machine: the old PSW is stored and the new PSW
    /// loaded at their fixed locations, BC or EC format. <see cref="LastProgramInterruption"/>
    /// keeps the last program interruption code for the debugger. External sources built: the
    /// interrupt key (<see cref="PressInterruptKey"/>) and external signals 2-7
    /// (<see cref="RaiseExternalSignal"/>); emergency signal and external call from a SIGNAL
    /// PROCESSOR this CPU sends itself; clock comparator and CPU timer (see <see cref="TodClock"/>);
    /// restart by <see cref="Restart"/>; the interval timer at location 80 (see
    /// <see cref="IntervalTimerSource"/>). Not modeled: malfunction alert and TOD-clock sync
    /// check (they need a second CPU or clock). Machine checks: see
    /// <see cref="MachineCheckSources"/>; this core has no source of one.</para>
    /// <para><b>Program-event recording</b>: see <see cref="ProgramEventRecordingArmed"/> and
    /// the remarks on the PER part of this class.</para>
    /// <para><b>Prefixing</b> (multiprocessing feature): see <see cref="RealToAbsolute"/>.</para>
    /// <para><b>Timing.</b> The general models have no timing manual, so each instruction
    /// counts as one unit in <see cref="CpuBase.TotalCycles"/>: an instruction count, not a
    /// time.</para>
    /// </remarks>
    [CpuDescription(
        endian: "BigEndian",
        addressBits: 24,
        numericPresentation: "Hex",
        callStackConvention: "linkRegister")]
    public sealed partial class S370Cpu : CpuBase
    {
        /// <summary>Supervisor-call old PSW location (GA22-7000-4 "Assigned Storage Locations").</summary>
        private const uint SupervisorCallOldPsw = 32;

        /// <summary>Program old PSW location.</summary>
        private const uint ProgramOldPsw = 40;

        /// <summary>Supervisor-call new PSW location.</summary>
        private const uint SupervisorCallNewPsw = 96;

        /// <summary>Program new PSW location.</summary>
        private const uint ProgramNewPsw = 104;

        /// <summary>I/O old PSW (GA22-7000-4 page 88).</summary>
        private const uint IoOldPsw = 56;

        /// <summary>I/O new PSW.</summary>
        private const uint IoNewPsw = 120;

        /// <summary>External old PSW (GA22-7000-4 page 85; GA22-6821-8 "Permanent Storage Assignment").</summary>
        private const uint ExternalOldPsw = 24;

        /// <summary>External new PSW.</summary>
        private const uint ExternalNewPsw = 88;

        /// <summary>
        /// EC mode: the processor address goes to 132-133 (zeros for the interrupt key and the
        /// external signals) and the external-interruption code to 134-135 (GA22-7000-4 page 90).
        /// This is the address of byte 132.
        /// </summary>
        private const uint ExternalCodeArea = 132;

        /// <summary>Restart old PSW (GA22-7000-4 page 88, "Restart").</summary>
        private const uint RestartOldPsw = 8;

        /// <summary>Restart new PSW.</summary>
        private const uint RestartNewPsw = 0;

        /// <summary>
        /// Interrupt-key bit in the external-interruption code: bit 9 of the 16-bit code
        /// (GA22-7000-4 page 86), bit 25 of a BC PSW (GA22-6821-8 Figure 17).
        /// </summary>
        public const int ExternalCodeInterruptKey = 0x0040;

        /// <summary>External-signal 2 bit (code bit 10); signal n is <c>0x0020 &gt;&gt; (n - 2)</c>, signal 7 is bit 15.</summary>
        public const int ExternalCodeSignal2 = 0x0020;

        /// <summary>
        /// Bytes one unit of operation of MVCL or CLCL covers at most in this core, and how often
        /// they look for a pending interruption. The manual leaves the size to the model
        /// (GA22-7000-4 page 74, "Interruptible Instructions"); 2,048 is the storage-key block
        /// and the smaller page size, so one unit never spans two blocks or two pages.
        /// </summary>
        internal const uint UnitOfOperationBytes = 2048;

        /// <summary>Channel status word, stored on an I/O interruption.</summary>
        private const uint ChannelStatusWord = 64;

        /// <summary>EC-mode I/O address area: zero at 185, the address at 186-187.</summary>
        private const uint IoAddressArea = 185;

        /// <summary>
        /// EC mode: the supervisor-call interruption code goes to 138-139, its instruction-length
        /// code into bits 5-6 of byte 137, and byte 136 is zero (GA22-7000-4 page 84). This is
        /// the address of byte 136.
        /// </summary>
        private const uint SupervisorCallCodeArea = 136;

        /// <summary>
        /// EC mode: the program interruption code goes to 142-143, its instruction-length code
        /// into bits 5-6 of byte 141, and byte 140 is zero (GA22-7000-4 "Program Interruption").
        /// This is the address of byte 140.
        /// </summary>
        private const uint ProgramCodeArea = 140;

        /// <summary>
        /// True when the PSW that an interruption just loaded is invalid (early exception
        /// recognition). The specification-exception interruption it causes is taken at the
        /// start of the next <see cref="ExecuteOne"/>, never inside the interruption that loaded
        /// it, so an invalid program new PSW repeats once per step instead of recursing. The
        /// manual says such a PSW causes "a series of interruptions"; the debugger can stop it.
        /// </summary>
        private ref bool _invalidPswPending => ref _pending.InvalidPsw;

        /// <summary>
        /// Pending external-interruption requests in the layout of the 16-bit interruption code
        /// (interrupt key 0x0040, external signals 2-7 0x0020-0x0001). Each stays pending until
        /// an interruption takes it or a CPU reset clears it (GA22-7000-4 page 86). Bit 0x0080 is
        /// the interval timer (page 86; System/360 PSW bit 24, A22-6821-7 page 81).
        /// </summary>
        private ref int _externalPending => ref _pending.External;

        /// <summary>True when the operator restart key (or a machine) asked for a restart interruption.</summary>
        private ref bool _restartPending => ref _pending.Restart;

        /// <summary>Everything that has to be looked at between two instructions, in one place.</summary>
        private PendingWork _pending;

        /// <summary>The channels, see <see cref="Channels"/>.</summary>
        private IS370Channels? _channels;

        /// <summary>Raised while the channels may have an interruption to give.</summary>
        private S370InterruptionSignal _channelSignal = s_neverRaised;

        /// <summary>The signal of no channels.</summary>
        private static readonly S370InterruptionSignal s_neverRaised = new S370InterruptionSignal();

        /// <summary>The signal of channels that keep none.</summary>
        private static readonly S370InterruptionSignal s_alwaysRaised = new S370InterruptionSignal { Raised = true };

        /// <summary>The machine's tick, see <see cref="NoteTick"/>; the largest number when no machine tells it.</summary>
        private long _tickNow = long.MaxValue;

        /// <summary>The last step was an enabled wait with nothing to take (see <see cref="TakeIdleWait"/>).</summary>
        private bool _idleWait;

        /// <summary>
        /// The bus main storage sits on.
        /// </summary>
        private readonly SystemBusType _bus;

        /// <summary>
        /// The model description. Replaced only by <see cref="ConfigureOptionalFacilities"/>
        /// (the OFF-by-default extension groups and emulator-only extras); the model itself
        /// never changes.
        /// </summary>
        private S370ModelProfile _profile;

        /// <summary>
        /// The storage keys.
        /// </summary>
        private S370StorageKeys _keys;

        /// <summary>
        /// The registers.
        /// </summary>
        private readonly S370Registers _regs;

        /// <summary>
        /// The model's instruction tables, built again by <see cref="ConfigureOptionalFacilities"/>.
        /// </summary>
        private S370Instructionset _inst;

        /// <summary>
        /// The disassembler, built again with the tables by <see cref="ConfigureOptionalFacilities"/>.
        /// </summary>
        private S370Disassembler _disasm;

        /// <summary>
        /// Installed main storage in bytes.
        /// </summary>
        private uint _storageSize;

        /// <summary>
        /// True when unprivileged operands may sit on any byte (byte-oriented-operand feature,
        /// standard on System/370, absent from this System/360 profile).
        /// </summary>
        private readonly bool _byteOriented;

        /// <summary>
        /// True when the model has the dynamic-address-translation facility.
        /// </summary>
        private readonly bool _datInstalled;

        /// <summary>
        /// True when the model has program-event recording: part of the translation feature
        /// (GA22-7000-4 Appendix A, page 249) and available only in EC mode (page 40).
        /// </summary>
        private readonly bool _perInstalled;

        /// <summary>
        /// The table entry of the instruction now running (for stop messages).
        /// </summary>
        private S370Instruction? _current
        {
            get => _currentKnown ? _inst.Lookup(_currentCode) : null;
            set
            {
                _currentKnown = value != null;
            }
        }

        /// <summary>The instruction now running, left-justified in 48 bits.</summary>
        private ulong _currentCode;

        /// <summary>True while <see cref="_currentCode"/> is the instruction now running.</summary>
        private bool _currentKnown;

        /// <summary>
        /// Address a relative branch counts from: the instruction's own address, or the subject's
        /// address when the instruction is the subject of EXECUTE or EXECUTE RELATIVE LONG.
        /// </summary>
        private uint _branchBase;

        /// <summary>
        /// Mask for 24-bit addresses.
        /// </summary>
        public const uint AddressMask24 = 0x00FFFFFF;

        /// <summary>
        /// Bytes in one storage-key block (GA22-6821-8 "Protection Features").
        /// </summary>
        public const int StorageBlockSize = 2048;

        /// <summary>
        /// Build a core for <paramref name="model"/> on <paramref name="bus"/>, in its power-on state.
        /// </summary>
        /// <param name="bus">
        /// The bus with main storage mapped as RAM from address 0. It is set to big-endian here.
        /// </param>
        /// <param name="model">
        /// The model the core behaves as.
        /// </param>
        /// <param name="storageSize">
        /// Installed main storage in bytes: a whole number of 2,048-byte blocks, at most 16 MB.
        /// </param>
        /// <param name="options">
        /// What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// When <paramref name="bus"/> is null.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// When <paramref name="storageSize"/> is not a whole number of blocks in range.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The options ask for a way of counting clocks the CPU does not have.
        /// </exception>
        public S370Cpu(SystemBusType bus, S370Model model, uint storageSize, CpuOptions? options = null)
            : this(bus, model, storageSize, S370CpuIdentity.Generic, options)
        {
        }

        /// <summary>
        /// Build a CPU with the identity STORE CPU ID reports (for a known model use
        /// <see cref="S370CpuIdentity.ForModel"/>; for every field use the
        /// <see cref="S370CpuIdentity"/> constructor).
        /// </summary>
        /// <param name="bus">The bus holding main storage.</param>
        /// <param name="model">The model the core behaves as.</param>
        /// <param name="storageSize">Installed main storage in bytes: a whole number of 2,048-byte blocks, at most 16 MB.</param>
        /// <param name="identity">What STIDP stores.</param>
        /// <exception cref="ArgumentNullException">When <paramref name="bus"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">When <paramref name="storageSize"/> is not a whole number of blocks in range.</exception>
        /// <param name="options">What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.</param>
        /// <exception cref="NotSupportedException">The options ask for a way of counting clocks the CPU does not have.</exception>
        public S370Cpu(SystemBusType bus, S370Model model, uint storageSize, S370CpuIdentity identity, CpuOptions? options = null)
            : this(bus, S370ModelProfile.Resolve(model), storageSize, identity, options)
        {
        }

        /// <summary>
        /// Build a CPU from a model profile, for a machine that sets which optional features are
        /// installed (see <see cref="S370ModelProfile.Without"/>; for example a System/370
        /// without the multiprocessing feature, where SIGP, SPX, STPX and STAP are operation
        /// exceptions).
        /// </summary>
        /// <param name="bus">The bus holding main storage.</param>
        /// <param name="profile">The model and its installed groups.</param>
        /// <param name="storageSize">Installed main storage in bytes: a whole number of 2,048-byte blocks, at most 16 MB.</param>
        /// <param name="identity">What STIDP stores.</param>
        /// <exception cref="ArgumentNullException">When <paramref name="bus"/> or <paramref name="profile"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">When <paramref name="storageSize"/> is not a whole number of blocks in range.</exception>
        /// <param name="options">What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.</param>
        /// <exception cref="NotSupportedException">The options ask for a way of counting clocks the CPU does not have.</exception>
        public S370Cpu(SystemBusType bus, S370ModelProfile profile, uint storageSize, S370CpuIdentity identity, CpuOptions? options = null)
            : base(bus ?? throw new ArgumentNullException(nameof(bus)), CpuTimings.Fast, options)
        {
            Identity = identity;
            CheckStorageSize(storageSize);
            _bus = bus;
            _bus.SetEndian(Endian.BigEndian);
            _storageSize = storageSize;
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            _byteOriented = _profile.Has(S370Facility.System370Standard);
            _datInstalled = _profile.Has(S370Facility.Translation);
            _perInstalled = _profile.Has(S370Facility.Translation | S370Facility.ExtendedControl);
            _keys = new S370StorageKeys(storageSize, _profile.Has(S370Facility.Translation));
            _regs = new S370Registers();
            _regs.ExtendedControlInstalled = _profile.Has(S370Facility.ExtendedControl);
            CpuRegisters = _regs;
            Endian = Endian.BigEndian;
            AddressMask = AddressMask24;
            _inst = new S370Instructionset(_profile);
            _disasm = new S370Disassembler(this, _inst);
            Reset();
        }

        /// <summary>
        /// The model description.
        /// </summary>
        public S370ModelProfile Model => _profile;

        /// <summary>
        /// Gets the storage keys, one per 2,048-byte block, all zero at the start. A reset does
        /// not change them; a machine clears them on a system-clear reset or sets its own.
        /// </summary>
        public S370StorageKeys StorageKeys => _keys;

        /// <summary>
        /// Gets or sets what STORE CPU ID reports. Starts as <see cref="S370CpuIdentity.Generic"/>;
        /// a machine that is a real model sets its own. Not changed by a reset.
        /// </summary>
        public S370CpuIdentity Identity { get; set; } = S370CpuIdentity.Generic;

        /// <summary>
        /// Gets or sets the channels that can request I/O interruptions; null (the default)
        /// means none are attached. Set by the machine.
        /// </summary>
        public IS370Channels? Channels
        {
            get => _channels;
            set
            {
                _channels = value;

                // Channels that keep no signal are asked between every two instructions.
                _channelSignal = value == null ? s_neverRaised
                    : value is IS370InterruptionSignal signal ? signal.InterruptionSignal : s_alwaysRaised;
            }
        }

        /// <summary>
        /// Gets or sets the equipment on the direct-control lines (READ DIRECT and WRITE DIRECT);
        /// null (the default) means nothing is cabled. Set by the machine.
        /// </summary>
        public IS370DirectControl? DirectControl { get; set; }

        /// <summary>
        /// Gets or sets the processor address STORE CPU ADDRESS stores (GA22-7000-4 page 112).
        /// Starts at 0; a machine that is part of a multiprocessing configuration sets its own.
        /// Not changed by a reset.
        /// </summary>
        public ushort CpuAddress { get; set; }

        /// <summary>
        /// Gets the prefix register: bits 8-19 of an address, the rest zero (GA22-7000-4
        /// "Prefixing", pages 95-96). An initial CPU reset sets it to 0 (page 51) and SET PREFIX
        /// loads it; every real address the CPU uses goes through
        /// <see cref="RealToAbsolute"/>. Zero on a CPU without the multiprocessing feature,
        /// where SET PREFIX does not exist.
        /// </summary>
        public uint Prefix => _regs.State.Prefix;

        /// <summary>
        /// Gets the pending external-interruption requests in the layout of the interruption
        /// code (<see cref="ExternalCodeInterruptKey"/>, <see cref="ExternalCodeSignal2"/> and the
        /// signals after it); 0 when none. For the debugger and tests.
        /// </summary>
        public int ExternalInterruptionsPending => _externalPending;

        /// <summary>Gets a value indicating whether a restart interruption is waiting to be taken.</summary>
        public bool RestartPending => _restartPending;

        /// <summary>
        /// The registers.
        /// </summary>
        public S370Registers Registers => _regs;

        /// <summary>
        /// The model's instruction tables.
        /// </summary>
        public S370Instructionset Instructionset => _inst;

        /// <summary>
        /// The disassembler.
        /// </summary>
        public S370Disassembler Disassembler => _disasm;

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>
        /// Installed main storage in bytes.
        /// </summary>
        public uint StorageSize => _storageSize;

        /// <summary>
        /// Change the installed main storage, for a machine whose storage size is a setting.
        /// Addresses at or above the new size give an addressing exception (GA22-7000-4
        /// "Addressing Exception"). The storage keys are made again for the new size, all zero,
        /// as after a system-clear reset. The bus must already serve at least this many bytes.
        /// </summary>
        /// <param name="storageSize">Installed main storage in bytes: a whole number of 2,048-byte blocks, at most 16 MB.</param>
        /// <exception cref="ArgumentOutOfRangeException">When <paramref name="storageSize"/> is not a whole number of blocks in range.</exception>
        public void ConfigureStorage(uint storageSize)
        {
            CheckStorageSize(storageSize);
            _storageSize = storageSize;
            _keys = new S370StorageKeys(storageSize, _profile.Has(S370Facility.Translation));
            PurgeTlb();
        }

        /// <summary>
        /// The bus main storage sits on.
        /// </summary>
        public SystemBusType SystemBus => _bus;

        /// <summary>
        /// The last program interruption taken, or <see cref="S370ProgramInterruption.None"/>; kept for the debugger.
        /// </summary>
        public S370ProgramInterruption LastProgramInterruption { get; private set; }

        /// <summary>
        /// Gets a value indicating whether decimal results get the USASCII-8 sign and zone codes:
        /// PSW bit 12 on a System/360 (A22-6821-7 page 71, "ASCII (A)"). Always false on a
        /// System/370, where bit 12 means EC mode and the USASCII-8 mode was removed (GA22-7000-4
        /// Appendix B, page 251).
        /// </summary>
        public bool UsAscii8 => _regs.State.PswBit12 && !_byteOriented;

        /// <summary>
        /// Direct reference to the hot state.
        /// </summary>
        internal ref CpuStateS370 S => ref _regs.State;

        /// <summary>
        /// Power-on reset: every register to the model's power-on value.
        /// </summary>
        /// <remarks>
        /// Storage is not touched. See <see cref="S370ModelProfile.ApplyPowerOnReset"/> for the
        /// values and where each one comes from.
        /// </remarks>
        public override void Reset()
        {
            base.Reset();
            _profile.ApplyPowerOnReset(ref _regs.State);

            // The floating-point-control register is zero after a reset (SA22-7832-13, initial
            // CPU reset, item 4; power-on reset includes initial CPU reset).
            _regs.State.FPC = 0;
            _invalidPswPending = false;

            // CPU reset clears pending external requests (GA22-7000-4 page 86) and the restart.
            _externalPending = 0;
            _emergencySignalPending = false;
            _externalCallPending = false;
            _stopRequested = false;
            _restartPending = false;

            // Power-on: the clock comparator and the CPU timer are zero (pages 48-49), and the
            // CPU timer counts (the base reset left the stopped state without ClearStopMode).
            _cpuTimerRunning = true;
            ClearTimingRegisters();
            LastProgramInterruption = S370ProgramInterruption.None;
            _current = null;
            _perRecording = false;
            _storeStatusOnStop = false;
            RecomputePer();
            PurgeTlb();
            RestartIntervalTimer();
        }

        /// <summary>
        /// The operator pressed the interrupt key: an external-interruption request with code
        /// bit 9 (GA22-7000-4 page 86; System/360: code bit 25 of the PSW, GA22-6821-8 page 16).
        /// It stays pending until the CPU is enabled for it (PSW bit 7 and, on System/370,
        /// control register 0 bit 25) and takes it, or until a CPU reset.
        /// </summary>
        public void PressInterruptKey() => RequestExternal(ExternalCodeInterruptKey);

        /// <summary>
        /// A pulse arrived on signal-in line <paramref name="line"/> (external signals 2-7, part
        /// of the direct-control feature): an external-interruption request with code bit
        /// <c>8 + line</c>, masked on System/370 by control register 0 bit 26 (GA22-7000-4
        /// page 86).
        /// </summary>
        /// <param name="line">The external signal, 2 to 7.</param>
        /// <exception cref="ArgumentOutOfRangeException">When <paramref name="line"/> is not 2-7.</exception>
        /// <exception cref="InvalidOperationException">When the model has no direct-control feature.</exception>
        public void RaiseExternalSignal(int line)
        {
            if (line < 2 || line > 7) throw new ArgumentOutOfRangeException(nameof(line), line, "External signals are numbered 2 to 7.");
            if (!_profile.Has(S370Facility.DirectControl))
            {
                throw new InvalidOperationException("This model has no external-signal facility (part of direct control).");
            }

            RequestExternal(ExternalCodeSignal2 >> (line - 2));
        }

        /// <summary>
        /// The operator pressed the restart key: a restart interruption, old PSW to 8, new PSW
        /// from 0 (GA22-7000-4 page 88). It cannot be masked. It is taken at the end of the
        /// current unit of operation, after every pending interruption the CPU is enabled for.
        /// A CPU in the wait state takes it at once.
        /// </summary>
        /// <exception cref="InvalidOperationException">On System/360, which has no restart interruption (locations 8-15 hold the IPL CCW there, GA22-6821-8).</exception>
        public void Restart()
        {
            if (!_profile.Has(S370Facility.System370Standard))
            {
                throw new InvalidOperationException("System/360 has no restart interruption (GA22-6821-8).");
            }

            _restartPending = true;
            WakeFromWait();

            // The restart interruption is taken in the stopped state too and makes the CPU
            // operating (GA22-7000-4 pages 30-31).
            Start();
        }

        /// <summary>
        /// Run one instruction.
        /// </summary>
        /// <returns>
        /// 1 when an instruction ran (or raised its program interruption), 0 when the CPU did
        /// not run (stopped, or halted at a breakpoint).
        /// </returns>
        /// <remarks>
        /// <para>Fetch (GA22-6821-8 "Sequential Instruction Execution"): the instruction address
        /// must be even, else a specification exception; each halfword fetched must be in
        /// installed storage, else an addressing exception. Bits 0-1 of the operation code give
        /// the length. The PSW address is moved past the instruction BEFORE the handler runs, so
        /// a program interruption leaves it pointing at the next instruction, which is what the
        /// old PSW holds for a suppressed instruction (page 156).</para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            if (StopMode != StopMode.NONE) return 0;
            if (CheckBreakpointAndHaltIfHit()) return 0;
            // The registers may have changed from outside since the last instruction.
            SelectSpace();
            return Step();
        }

        /// <summary>
        /// Run up to <paramref name="count"/> steps, as <see cref="ExecuteOne"/> does one, for a
        /// machine's run loop: it ends early when the CPU stops, and after the step that found an
        /// enabled wait with nothing to take (<see cref="TakeIdleWait"/>).
        /// </summary>
        /// <param name="count">Most steps to run, 1 or more.</param>
        /// <returns>Steps run.</returns>
        /// <remarks>
        /// While nobody debugs (<see cref="CpuBase.IsObserved"/>) the steps after the first do not
        /// ask for breakpoints. Nothing outside the CPU changes the machine's time or its requests
        /// during the call, except an instruction the CPU runs itself.
        /// </remarks>
        public int ExecuteBatch(int count)
        {
            if (ExecuteOne() == 0) return 0;
            int done = 1;
            while (done < count && !_idleWait)
            {
                // Looked at for each step: a breakpoint may be set from another thread meanwhile.
                int ran = IsObserved ? ExecuteOne() : StopMode == StopMode.NONE ? Step() : 0;
                if (ran == 0) break;
                done++;
            }
            return done;
        }

        /// <summary>
        /// One step: what is pending between two instructions, then one instruction.
        /// </summary>
        /// <returns>0 when the CPU entered the stopped state, else 1.</returns>
        private int Step()
        {
            ref CpuStateS370 s = ref _regs.State;

            // The usual case: nothing between this instruction and the one before it.
            if (_pending.Any || (_pending.External != 0 && EnabledExternalCode() != 0) || s.WaitState || _tickNow >= _intervalTimerLookTick
                || (_tickNow >= _timerLookTick && TimerInterruptionsEnabled()) || _channelSignal.Raised)
            {
                int taken = BetweenInstructions(ref s);
                if (taken >= 0) return taken;
            }

            uint ia = s.InstructionAddress;
            s.CurrentInstructionAddress = ia;

            // The usual case: the instruction lies in the block the last one came from, or in one
            // the translation buffer gives, and its key lets it be fetched.
            if ((ia & BlockMask) <= 0x7F8u && (ia & 1) == 0
                && (_fetchTag == ((ia >> S370StorageKeys.BlockShift) | _space) || KeepFetchBlock(ia))
                && _keys.CheckAndRecordBlock(_fetchBase, s.ProtectionKey, false))
            {
                // One halfword after the other, only as many as the instruction has.
                uint at = _fetchBase | (ia & BlockMask);
                uint h0 = _bus.ReadMemory16(at);
                int length = S370Instruction.LengthFromOpcode((byte)(h0 >> 8));
                ulong instruction = (ulong)h0 << 32;
                if (length > 2) instruction |= (ulong)_bus.ReadMemory16(at + 2) << 16;
                if (length == 6) instruction |= _bus.ReadMemory16(at + 4);
                return Execute(ref s, instruction, ia, length);
            }

            return StepChecked(ref s, ia);
        }

        /// <summary>
        /// What is pending before the next instruction: the timers, the interruptions, the stop
        /// function, the wait state and the instruction step.
        /// </summary>
        /// <param name="s">The hot state.</param>
        /// <returns>-1 to go on with the instruction; else the step is over and this is its result.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int BetweenInstructions(ref CpuStateS370 s)
        {
            // The interval timer is updated between instructions, in the wait state too
            // (GA22-7000-4 page 49). Only with a time source attached.
            if (_intervalTimerSource != null) StepIntervalTimer();

            if (_invalidPswPending)
            {
                // Early exception recognition for a PSW loaded by an interruption: the
                // interruption happens before any instruction, with ILC 0 (page 34).
                _invalidPswPending = false;
                _current = null;
                s.CurrentInstructionAddress = s.InstructionAddress;
                s.InstructionLengthCode = 0;
                ProgramInterruption(S370ProgramInterruption.Specification);
                AccountInstruction(1);
                return 1;
            }

            // Pending external interruption: higher priority than I/O (GA22-7000-4 page 89).
            // The interval-timer / interrupt-key / external-signal set ranks above emergency
            // signal and external call (page 86).
            if (_externalPending != 0 && TakeExternalInterruption())
            {
                return 1;
            }

            if ((_emergencySignalPending || _externalCallPending) && TakeSignalInterruption())
            {
                return 1;
            }

            // Clock comparator, then CPU timer: last in the external priority list (page 86).
            // The time is only read while the external mask and a timer submask are on.
            if (TimerInterruptionsEnabled() && TakeTimerInterruption())
            {
                return 1;
            }

            // Pending I/O interruption from an enabled channel: taken between instructions
            // and in the wait state (GA22-7000-4 pages 88 and 70).
            IS370Channels? channels = Channels;
            if (channels != null)
            {
                uint enabled = EnabledChannels();
                if (enabled != 0 && channels.TryTakeInterruption(enabled, out ushort ioAddress, out ulong csw))
                {
                    IoInterruption(ioAddress, csw);
                    return 1;
                }
            }

            // Restart: lowest priority, never masked (page 89).
            if (_restartPending)
            {
                RestartInterruption();
                return 1;
            }

            // A stop order accepted (SIGNAL PROCESSOR, the stop key, or the end of an
            // instruction step): the pending interruptions the CPU is enabled for have been
            // taken above, one per step; now it enters the stopped state, in the wait state too
            // (GA22-7000-4 pages 30-31).
            if (_stopRequested)
            {
                _stopRequested = false;
                EnterStopMode(StopMode.STOP, _stopReason, s.InstructionAddress);

                // Stop and store status: the stop function, followed by the store-status
                // function (GA22-7000-4 page 98).
                if (_storeStatusOnStop)
                {
                    _storeStatusOnStop = false;
                    StoreStatusFunction();
                }

                return 0;
            }

            // Enabled wait: no instructions run until an interruption arrives. With the rate
            // control at INSTRUCTION STEP no instruction is executed, the pending allowed
            // interruptions have been taken above, and the CPU returns to the stopped state
            // (GA22-7000-4 page 246).
            if (s.WaitState)
            {
                if (_instructionStep) RequestStepStop();
                else _idleWait = !BreakpointChecksArmed;
                return 1;
            }

            // INSTRUCTION STEP: this instruction is the one the start key runs; at its end the
            // stop function starts (page 30, third way the stop function is initiated), so the
            // next step takes the pending allowed interruptions and then stops (page 246).
            if (_instructionStep) RequestStepStop();
            return -1;
        }

        /// <summary>
        /// The instruction fetch with every check, one halfword after the other.
        /// </summary>
        /// <param name="s">The hot state.</param>
        /// <param name="ia">The instruction address.</param>
        /// <returns>1.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int StepChecked(ref CpuStateS370 s, uint ia)
        {
            if ((ia & 1) != 0)
            {
                FetchException(S370ProgramInterruption.Specification);
                return 1;
            }

            if (!FetchHalfword(ia, out ushort h0, out uint real0))
            {
                return 1;
            }

            uint real1 = 0;
            uint real2 = 0;

            int op = h0 >> 8;
            ulong instruction = (ulong)h0 << 32;
            int length = S370Instruction.LengthFromOpcode((byte)op);
            if (length > 2)
            {
                uint next = (ia + 2) & AddressMask24;
                ushort h1;
                if ((ia & 0x7FFu) <= 0x7FCu)
                {
                    // The same 2K block, the smallest page, as the first halfword: the same
                    // translation and the same prefixing, so the tables are not walked again.
                    real1 = real0 + 2;
                    if (!FetchInBlock(real1, out h1)) return 1;
                }
                else if (!FetchHalfword(next, out h1, out real1))
                {
                    return 1;
                }

                instruction |= (ulong)h1 << 16;
                if (length == 6)
                {
                    ushort h2;
                    if ((ia & 0x7FFu) <= 0x7FAu)
                    {
                        real2 = real0 + 4;
                        if (!FetchInBlock(real2, out h2)) return 1;
                    }
                    else if (!FetchHalfword((next + 2) & AddressMask24, out h2, out real2))
                    {
                        return 1;
                    }

                    instruction |= h2;
                }
            }

            // Looked up once the whole instruction is in: the 6-byte E3, EB, EC and ED groups
            // carry the rest of their operation code in the last byte.
            _currentCode = instruction;
            _currentKnown = true;
            _branchBase = ia;

            s.InstructionAddress = (ia + (uint)length) & AddressMask24;
            s.InstructionLengthCode = length >> 1;

            // With translation or a nonzero prefix the halfwords may sit in different absolute
            // blocks: check each one at its absolute address (keys belong to absolute storage,
            // GA22-7000-4 page 96).
            bool perHalfword = TranslationActive || s.Prefix != 0;
            if (perHalfword
                && (!_keys.CheckAndRecord(RealToAbsolute(real0), 2, s.ProtectionKey, false)
                    || (length > 2 && !_keys.CheckAndRecord(RealToAbsolute(real1), 2, s.ProtectionKey, false))
                    || (length == 6 && !_keys.CheckAndRecord(RealToAbsolute(real2), 2, s.ProtectionKey, false))))
            {
                ProgramInterruption(S370ProgramInterruption.Protection);
                AccountInstruction(1);
                return 1;
            }


            // Instruction fetch is a fetch under key-controlled protection and is recorded as
            // a reference (GA22-7000-4 pages 37 and 65). On a protection exception the address
            // has been updated by the instruction length and the ILC says by how much, one of
            // the values page 34 allows.
            if (!perHalfword && !_keys.CheckAndRecord(ia, (uint)length, s.ProtectionKey, false))
            {
                ProgramInterruption(S370ProgramInterruption.Protection);
                AccountInstruction(1);
                return 1;
            }

            KeepFetchBlock(ia);
            return Execute(ref s, instruction, ia, length);
        }

        /// <summary>Remember the block an instruction was fetched from, for the next ones.</summary>
        /// <param name="ia">The instruction address.</param>
        /// <returns>False when the address cannot be used.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool KeepFetchBlock(uint ia)
        {
            if (!TryTranslate(ia, out uint absolute)) return false;
            _fetchTag = (ia >> S370StorageKeys.BlockShift) | _space;
            _fetchBase = absolute & ~BlockMask;
            return true;
        }

        /// <summary>Run a fetched instruction.</summary>
        /// <param name="s">The hot state.</param>
        /// <param name="instruction">The instruction, left-justified in 48 bits.</param>
        /// <param name="ia">Its address.</param>
        /// <param name="length">Its length in bytes.</param>
        /// <returns>1.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int Execute(ref CpuStateS370 s, ulong instruction, uint ia, int length)
        {
            S370Instruction inst = _inst.Lookup(instruction);
            _currentCode = instruction;
            _currentKnown = true;
            _branchBase = ia;
            s.InstructionAddress = (ia + (uint)length) & AddressMask24;
            s.InstructionLengthCode = length >> 1;

            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent(ia, inst.OpCode, (byte)length, inst.Flags, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            // Program-event recording: the one test the instruction pays while PER is off.
            if (_perArmed)
            {
                ExecuteWithPer(inst, instruction, ia);
            }
            else if (inst.Privileged && s.ProblemState)
            {
                ProgramInterruption(S370ProgramInterruption.PrivilegedOperation);
            }
            else
            {
                inst.Handler(this, instruction);
            }

            if (trace) TraceInstruction(in evt, CpuTraceStage.AfterExecution);

            AccountInstruction(1);
            s.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return 1;
        }

        /// <summary>
        /// Tells whether the last step was an enabled wait with nothing to take, and forgets it.
        /// Until a device, a timer event (<see cref="NanosecondsToTimerEvent"/>) or the operator
        /// gives the CPU something, further steps would do nothing at all, so the machine may let
        /// machine time go by without them. Never said while breakpoints or watches are armed or
        /// the rate control is at INSTRUCTION STEP.
        /// </summary>
        /// <returns>True once for each such step.</returns>
        public bool TakeIdleWait()
        {
            if (!_idleWait) return false;
            _idleWait = false;
            return true;
        }

        /// <summary>
        /// Run up to <paramref name="steps"/> instructions, stopping early when the CPU stops.
        /// </summary>
        /// <param name="steps">
        /// Most instructions to run.
        /// </param>
        /// <returns>
        /// Instructions run.
        /// </returns>
        public long ExecuteMany(long steps)
        {
            long done = 0;
            for (long i = 0; i < steps; i++)
            {
                if (ExecuteOne() == 0) break;
                done++;
            }

            return done;
        }

        /// <summary>
        /// True when <paramref name="length"/> bytes from <paramref name="address"/> are installed.
        /// </summary>
        /// <param name="address">
        /// First byte, already 24 bits.
        /// </param>
        /// <param name="length">
        /// Number of bytes, 1 or more.
        /// </param>
        /// <returns>
        /// False when any byte is outside installed storage.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsInStorage(uint address, uint length) => (ulong)address + length <= _storageSize;

        /// <inheritdoc/>
        /// <remarks>The address is absolute: no translation and no prefixing.</remarks>
        public override byte ReadByteForDebugger(uint address)
        {
            address &= AddressMask24;
            return address < _storageSize ? _bus.PeekMemory(address) : (byte)0xFF;
        }

        /// <inheritdoc/>
        public override void WriteByteForDebugger(uint address, byte value)
        {
            address &= AddressMask24;
            if (address < _storageSize) _bus.WriteMemory(address, value);
        }

        /// <summary>
        /// Raise a program interruption for the instruction now running.
        /// </summary>
        /// <param name="code">
        /// The interruption code.
        /// </param>
        /// <remarks>
        /// Program interruptions cannot be masked off as a class (GA22-7000-4 "Program
        /// Interruption"; the program mask only decides beforehand whether four of the causes
        /// are recognised at all, which the handlers check). The interruption code goes into
        /// PSW bits 16-31 and the instruction-length code already holds the length of this
        /// instruction; then the PSW is stored as the program old PSW at 40 and the program new
        /// PSW is loaded from 104 (<see cref="SwapPsw"/>).
        /// <see cref="LastProgramInterruption"/> keeps the code for the debugger.
        /// </remarks>
        public void ProgramInterruption(S370ProgramInterruption code)
        {
            // An instruction running with PER indicates its events with the interruption
            // (GA22-7000-4 page 41).
            int value = _perRecording ? PerWithProgramInterruption((int)code) : (int)code;
            _regs.State.InterruptionCode = value;
            LastProgramInterruption = (S370ProgramInterruption)value;
            SwapPsw(ProgramOldPsw, ProgramNewPsw, ProgramCodeArea, "program");
        }

        /// <summary>
        /// The channels this PSW and control register 2 enable for I/O interruptions, in the
        /// layout of control register 2 (bit <c>0x80000000 &gt;&gt; n</c> for channel n).
        /// </summary>
        /// <returns>The enabled channels; 0 when none.</returns>
        /// <remarks>
        /// GA22-7000-4 page 88. EC mode: I/O mask (PSW bit 6) and the channel's bit in control
        /// register 2. BC mode: channels 0-5 by PSW bits 0-5; channels 6 and up by the I/O mask
        /// (PSW bit 6) together with their control-register-2 bit. System/360 (GA22-6821-8, no
        /// control registers): PSW bits 0-6 are the masks of channels 0-6.
        /// </remarks>
        public uint EnabledChannels()
        {
            ref CpuStateS370 s = ref _regs.State;
            uint mask = (uint)s.SystemMask & 0xFF;
            if (!_byteOriented) return (mask & 0xFE) << 24;
            bool ioMask = (mask & 0x02) != 0;
            if (s.PswBit12 && _regs.ExtendedControlInstalled) return ioMask ? s.CR2 : 0;
            uint enabled = (mask & 0xFC) << 24;
            if (ioMask) enabled |= s.CR2 & 0x03FFFFFFu;
            return enabled;
        }

        /// <summary>
        /// I/O interruption (GA22-7000-4 page 88): channel status word to 64, old PSW to 56, new
        /// PSW from 120. BC mode: the I/O address is the interruption code in the old PSW, ILC
        /// unpredictable (this core stores 0). EC mode: zero at 185, the I/O address at 186-187;
        /// location 184 is not assigned and is left alone.
        /// </summary>
        /// <param name="ioAddress">Channel and device address.</param>
        /// <param name="csw">The channel status word.</param>
        internal void IoInterruption(ushort ioAddress, ulong csw)
        {
            ref CpuStateS370 s = ref _regs.State;
            // Assigned locations are real addresses: prefixed (GA22-7000-4 page 96).
            uint cswAbsolute = RealToAbsolute(ChannelStatusWord);
            _bus.WriteMemory32(cswAbsolute, (uint)(csw >> 32));
            _bus.WriteMemory32(cswAbsolute + 4, (uint)csw);

            // The current PSW is stored as it is, wait bit included (GA22-7000-4 page 88); the
            // new PSW ends the wait.
            s.InstructionLengthCode = 0;
            s.InterruptionCode = ioAddress;
            if (s.PswBit12 && _regs.ExtendedControlInstalled)
            {
                _bus.WriteMemory(RealToAbsolute(IoAddressArea), 0);
                _bus.WriteMemory16(RealToAbsolute(IoAddressArea + 1), ioAddress);
            }

            SwapPsw(IoOldPsw, IoNewPsw, 0, "I/O");
        }

        /// <summary>
        /// Supervisor-call interruption (SVC): the code is the I field of the instruction.
        /// Old PSW at 32, new PSW from 96 (GA22-7000-4 "Supervisor-Call Interruption").
        /// </summary>
        /// <param name="code">
        /// The I field, 0-255.
        /// </param>
        internal void SupervisorCallInterruption(int code)
        {
            _regs.State.InterruptionCode = code & 0xFF;
            SwapPsw(SupervisorCallOldPsw, SupervisorCallNewPsw, SupervisorCallCodeArea, "supervisor-call");
        }

        /// <summary>
        /// The interruption action common to every class: store the current PSW (BC format,
        /// with its interruption code and instruction-length code) as the old PSW, then load
        /// the new PSW (GA22-7000-4 "Interruptions", GA22-6821-8 "Interruption Action").
        /// </summary>
        /// <param name="oldAddress">
        /// Fixed location of the old PSW for this class.
        /// </param>
        /// <param name="newAddress">
        /// Fixed location of the new PSW for this class.
        /// </param>
        /// <param name="codeArea">
        /// Where the interruption code and instruction-length code go when the old PSW is in EC
        /// mode (a word: zero byte, ILC byte, two code bytes).
        /// </param>
        /// <param name="kind">
        /// Class name, for a stop message.
        /// </param>
        /// <remarks>
        /// <para>The old PSW is stored without key-controlled protection: interruption stores
        /// to the fixed locations are not subject to it. The fixed locations are below 128, so
        /// they are always inside installed storage.</para>
        /// <para>The new PSW goes through <see cref="PswIntroduced"/>: an invalid one causes a
        /// specification exception before the next instruction, a wait PSW puts the CPU in the
        /// wait state. A new PSW with an odd instruction address is accepted here; the next
        /// fetch raises the specification exception (late recognition), as on the real
        /// machine, and this can repeat forever, which the real machine also does.</para>
        /// </remarks>
        private void SwapPsw(uint oldAddress, uint newAddress, uint codeArea, string kind)
        {
            S370Registers r = _regs;
            ref CpuStateS370 s = ref r.State;

            // The fixed locations are real addresses 0-4095, so they go through prefixing
            // (GA22-7000-4 page 96: the new prefix "is used for any interruptions following").
            // SET PREFIX only accepts a block that exists; a later smaller ConfigureStorage
            // could still leave it outside storage, and the machine then "hangs up"
            // (GA22-7000-6 page 10-10): the CPU stops here, and a reset ends that.
            if (s.Prefix != 0 && !IsInStorage(s.Prefix, PrefixBlockSize))
            {
                EnterStopMode(StopMode.CRASHED,
                    "The CPU hangs: " + kind + " interruption with the prefix block "
                    + s.Prefix.ToString("X6", CultureInfo.InvariantCulture) + " outside storage (GA22-7000-6 page 10-10)",
                    s.CurrentInstructionAddress);
                return;
            }

            ulong old = r.Psw;
            uint oldAbsolute = RealToAbsolute(oldAddress);
            _bus.WriteMemory32(oldAbsolute, (uint)(old >> 32));
            _bus.WriteMemory32(oldAbsolute + 4, (uint)old);

            // Not protected, but recorded (GA22-7000-4 pages 38 and 65). All fixed locations
            // are in real block 0, the absolute block the prefix names.
            _keys.Record(oldAbsolute, true);
            if (codeArea != 0 && s.PswBit12 && r.ExtendedControlInstalled)
            {
                // EC-mode old PSW: the codes live in storage, not in the PSW.
                _bus.WriteMemory32(RealToAbsolute(codeArea), ((uint)(s.InstructionLengthCode & 3) << 17) | (uint)(s.InterruptionCode & 0xFFFF));
            }

            // The code and ILC of this interruption, read before the new PSW replaces them.
            int code = s.InterruptionCode;
            int ilc = s.InstructionLengthCode;
            uint newAbsolute = RealToAbsolute(newAddress);
            uint high = _bus.ReadMemory32(newAbsolute);
            uint low = _bus.ReadMemory32(newAbsolute + 4);
            r.Psw = ((ulong)high << 32) | low;
            if (S370Log.IsOn(S370LogCategory.Cpu)) LogInterruption(kind, old, oldAddress, r.Psw, code, ilc);
            PswIntroduced(0, true, InterruptionName(kind));
        }

        /// <summary>
        /// Check a PSW that has just become current (GA22-7000-4 "Exceptions Associated with
        /// the PSW", page 34) and act on it.
        /// </summary>
        /// <param name="ilc">
        /// Instruction-length code to report if the PSW is invalid: 0 for LPSW and
        /// interruptions, 2 for SSM (and later STOSM).
        /// </param>
        /// <param name="byInterruption">
        /// True when an interruption loaded it: the specification exception is then taken at
        /// the start of the next step (see <see cref="_invalidPswPending"/>).
        /// </param>
        /// <param name="by">
        /// What introduced it, for a stop message.
        /// </param>
        /// <remarks>
        /// <para>Early recognition, a specification exception right after the PSW becomes
        /// active, "regardless of whether the wait state is specified": an EC-mode PSW with a one
        /// in bit 0, 2, 3, 4, 16, 17 or 24-39; or bit 12 on a System/370 without the
        /// extended-control facility. The invalid PSW is stored unmodified as the old PSW.</para>
        /// <para>Not modeled yet, so the CPU stops with a message rather than running on
        /// wrongly: dynamic address translation (EC bit 5), program-event recording (EC bit 1),
        /// and USASCII-8 mode (bit 12 on a System/360).</para>
        /// </remarks>
        internal void PswIntroduced(int ilc, bool byInterruption, string by)
        {
            S370Registers r = _regs;
            ref CpuStateS370 s = ref r.State;
            RecomputePer();
            bool invalid = PswFormatError(by, out bool stopped);
            if (stopped) return;

            if (invalid)
            {
                if (byInterruption)
                {
                    _invalidPswPending = true;
                    return;
                }

                s.InstructionLengthCode = ilc;
                ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            if (s.WaitState && S370Log.IsOn(S370LogCategory.Cpu))
            {
                LogRepeatsEnd();
                S370Log.Write(S370LogCategory.Cpu, "wait state entered: PSW " + r.Psw.ToString("X16", CultureInfo.InvariantCulture) + " introduced by " + by
                    + ", I/O channels enabled " + EnabledChannels().ToString("X8", CultureInfo.InvariantCulture));
            }

            // A wait the CPU can leave (attached channels it is enabled for) keeps running idle
            // steps; any other wait stops, since nothing can end it (this core has no
            // machine-check source, see MachineCheckSources). An enabled clock comparator, CPU
            // timer or interval timer that can still come due keeps it running too.
            // A pending external request it is enabled for, or a pending restart, also ends it
            // at the next step. Otherwise the CPU stops in WAIT; a later interrupt key, external
            // signal or restart that can end the wait clears that stop (WakeFromWait).
            if (s.WaitState && (Channels == null || EnabledChannels() == 0)
                && EnabledExternalCode() == 0 && EnabledSignalCode() == 0 && !_restartPending && !TimerCanEndWait()
                && !IntervalTimerCanEndWait())
            {
                EnterWaitState("Wait state: PSW " + r.Psw.ToString("X16", CultureInfo.InvariantCulture)
                    + " introduced by " + by + " (no interruption is pending that can end it)", s.InstructionAddress);
            }
        }

        /// <summary>
        /// A point between two units of operation of an interruptible instruction (MVCL, CLCL):
        /// take a pending external, I/O or restart interruption the CPU is enabled for, with
        /// the old PSW designating the interrupted instruction so it resumes (GA22-7000-4
        /// pages 73-74). The caller has already stored its partial results in the registers.
        /// </summary>
        /// <returns>True when an interruption was taken; the instruction must then return.</returns>
        internal bool InterruptionBetweenUnits()
        {
            ref CpuStateS370 s = ref _regs.State;
            uint next = s.InstructionAddress;
            s.InstructionAddress = s.CurrentInstructionAddress;

            // A recognized program event is indicated first (GA22-7000-4 page 41).
            if (PerAtUnitBoundary()) return true;
            if (_externalPending != 0 && TakeExternalInterruption()) return true;
            if ((_emergencySignalPending || _externalCallPending) && TakeSignalInterruption()) return true;
            if (TimerInterruptionsEnabled() && TakeTimerInterruption()) return true;
            IS370Channels? channels = Channels;
            if (channels != null)
            {
                uint enabled = EnabledChannels();
                if (enabled != 0 && channels.TryTakeInterruption(enabled, out ushort ioAddress, out ulong csw))
                {
                    IoInterruption(ioAddress, csw);
                    return true;
                }
            }

            if (_restartPending)
            {
                RestartInterruption();
                return true;
            }

            s.InstructionAddress = next;
            return false;
        }

        /// <summary>
        /// The pending external requests the current PSW and control register 0 enable.
        /// </summary>
        /// <returns>The code bits that would be presented; 0 when none.</returns>
        /// <remarks>
        /// PSW bit 7 is the external mask. System/370 adds a submask per source in control
        /// register 0: bit 24 the interval timer, bit 25 the interrupt key, bit 26 all six
        /// external signals (GA22-7000-4 page 86). System/360 has no control registers: bit 7 alone (GA22-6821-8 page 16).
        /// </remarks>
        private int EnabledExternalCode()
        {
            ref CpuStateS370 s = ref _regs.State;
            if ((s.SystemMask & 0x01) == 0) return 0;
            if (!_profile.HasControlRegisters) return _externalPending;
            int submask = ((s.CR0 & 0x80u) != 0 ? ExternalCodeIntervalTimer : 0)
                | ((s.CR0 & 0x40u) != 0 ? ExternalCodeInterruptKey : 0) | ((s.CR0 & 0x20u) != 0 ? 0x3F : 0);
            return _externalPending & submask;
        }

        /// <summary>
        /// Take an external interruption if one is pending and enabled: every enabled request of
        /// the interval-timer / interrupt-key / external-signal set is shown at once in the code
        /// and cleared; disabled ones stay pending (GA22-7000-4 pages 85-86). BC mode: the code
        /// goes in PSW bits 16-31, ILC unpredictable (this core stores 0). EC mode: zeros at
        /// 132-133, the code at 134-135. Old PSW 24, new PSW 88.
        /// </summary>
        /// <returns>True when the interruption was taken.</returns>
        private bool TakeExternalInterruption()
        {
            int code = EnabledExternalCode();
            if (code == 0) return false;
            ref CpuStateS370 s = ref _regs.State;
            _externalPending &= ~code;
            s.InstructionLengthCode = 0;
            s.InterruptionCode = code;
            SwapPsw(ExternalOldPsw, ExternalNewPsw, ExternalCodeArea, "external");
            return true;
        }

        /// <summary>
        /// Restart interruption (GA22-7000-4 page 88): old PSW to 8, new PSW from 0. BC mode:
        /// zeros in the interruption-code field, ILC unpredictable (this core stores 0). EC
        /// mode: no codes are stored.
        /// </summary>
        private void RestartInterruption()
        {
            ref CpuStateS370 s = ref _regs.State;
            _restartPending = false;
            s.InstructionLengthCode = 0;
            s.InterruptionCode = 0;
            SwapPsw(RestartOldPsw, RestartNewPsw, 0, "restart");
        }

        /// <summary>
        /// Record an external request and, when it can end a wait the CPU stopped in, let the
        /// CPU run again so the next step takes it.
        /// </summary>
        /// <param name="codeBit">The request's bit in the interruption code.</param>
        private void RequestExternal(int codeBit)
        {
            _externalPending |= codeBit;
            if (EnabledExternalCode() != 0) WakeFromWait();
        }

        /// <summary>
        /// Clear the WAIT stop that <see cref="PswIntroduced"/> entered for a wait nothing could
        /// end, now that something can. Any other stop (breakpoint, not modeled) is left alone.
        /// </summary>
        private void WakeFromWait()
        {
            if (StopMode == StopMode.WAIT && _regs.State.WaitState) ClearStopMode();
        }

        /// <summary>
        /// Stop because the running instruction has no handler yet.
        /// </summary>
        internal void StopNotModeled()
        {
            ref CpuStateS370 s = ref _regs.State;
            string name = _current == null ? "?" : _current.OpCodeName;
            EnterStopMode(StopMode.CRASHED,
                "Instruction not modeled yet: " + name + " at "
                + s.CurrentInstructionAddress.ToString("X6", CultureInfo.InvariantCulture),
                s.CurrentInstructionAddress);
        }

        /// <summary>
        /// Stop because an instruction would cause an interruption other than a program
        /// interruption (supervisor call, and later I/O and external), which is not modeled yet.
        /// </summary>
        /// <param name="what">
        /// What would have interrupted, for the stop message.
        /// </param>
        internal void StopInterruptNotModeled(string what)
        {
            ref CpuStateS370 s = ref _regs.State;
            EnterStopMode(StopMode.CRASHED,
                "Interruption not modeled yet: " + what + " at "
                + s.CurrentInstructionAddress.ToString("X6", CultureInfo.InvariantCulture),
                s.CurrentInstructionAddress);
        }

        /// <summary>
        /// Stop because the program asked for a mode or feature this CPU does not model yet
        /// (for example the extended-control PSW). Never pretend: the CPU stops with a message.
        /// </summary>
        /// <param name="what">
        /// What is not modeled, for the stop message.
        /// </param>
        internal void StopFeatureNotModeled(string what)
        {
            ref CpuStateS370 s = ref _regs.State;
            EnterStopMode(StopMode.CRASHED,
                "Not modeled yet: " + what + " at "
                + s.CurrentInstructionAddress.ToString("X6", CultureInfo.InvariantCulture),
                s.CurrentInstructionAddress);
        }

        /// <summary>
        /// Enter the wait state (PSW bit 14). Instruction execution stops until an
        /// interruption ends the wait.
        /// </summary>
        /// <param name="reason">
        /// The message shown with the stop.
        /// </param>
        /// <param name="address">
        /// The instruction address in the PSW.
        /// </param>
        internal void EnterWaitState(string reason, uint address)
        {
            EnterStopMode(StopMode.WAIT, reason, address);
        }

        /// <summary>
        /// Run the subject instruction of EXECUTE.
        /// </summary>
        /// <param name="address">
        /// Address of the subject instruction.
        /// </param>
        /// <param name="orByte">
        /// Byte ORed into bits 8-15 of the subject; 0 when R1 of EXECUTE is 0.
        /// </param>
        /// <remarks>
        /// GA22-7000-4 page 129: the subject runs as if fetched in sequence, except that the
        /// instruction address is already past EXECUTE and the instruction-length code is 2,
        /// the length of EXECUTE, for link information and interruptions. An odd subject address
        /// is a specification exception; a subject that is itself EXECUTE is an execute
        /// exception and is suppressed. The OR changes neither R1 nor storage.
        /// </remarks>
        internal void ExecuteSubject(uint address, byte orByte)
        {
            if ((address & 1) != 0)
            {
                ProgramInterruption(S370ProgramInterruption.Specification);
                return;
            }

            // With translation the subject is reached through the tables like any fetch
            // (GA22-7000-4 page 62: instruction addresses are logical).
            // A nonzero prefix takes the same checked path: the halfwords may sit in different
            // absolute blocks (GA22-7000-4 page 96).
            bool translated = TranslationActive || _regs.State.Prefix != 0;
            if (translated ? !CheckOperand(address, 2, 1, false) : !IsInStorage(address, 2))
            {
                if (!translated) ProgramInterruption(S370ProgramInterruption.Addressing);
                return;
            }

            ushort h0 = translated ? Read16(address) : _bus.ReadMemory16(address);

            // The subject's first byte was fetched: an instruction-fetching event when it is in
            // the PER area (GA22-7000-4 page 42).
            if (_perRecording) PerFetched(address);
            int op = h0 >> 8;
            if (op == 0x44 || (op == 0xC6 && (h0 & 0x0F) == 0 && _profile.Has(S370Facility.InstructionExtension)))
            {
                // The subject may be neither EXECUTE nor EXECUTE RELATIVE LONG (SA22-7832-13
                // page 7-259); C6x0 is only EXECUTE RELATIVE LONG when the extension is on.
                ProgramInterruption(S370ProgramInterruption.Execute);
                return;
            }

            h0 |= orByte;
            ulong instruction = (ulong)h0 << 32;
            int length = S370Instruction.LengthFromOpcode((byte)op);
            if (length > 2)
            {
                uint next = (address + 2) & AddressMask24;
                if (translated ? !CheckOperand(next, (uint)(length - 2), 1, false) : !IsInStorage(next, (uint)(length - 2)))
                {
                    if (!translated) ProgramInterruption(S370ProgramInterruption.Addressing);
                    return;
                }

                instruction |= (ulong)(translated ? Read16(next) : _bus.ReadMemory16(next)) << 16;
                if (length == 6)
                {
                    uint third = (next + 2) & AddressMask24;
                    instruction |= translated ? Read16(third) : _bus.ReadMemory16(third);
                }
            }

            // The subject is fetched as an instruction: protected and recorded like one (with
            // translation, CheckOperand above has already done that on the real blocks).
            if (!translated && !_keys.CheckAndRecord(address, (uint)length, _regs.State.ProtectionKey, false))
            {
                ProgramInterruption(S370ProgramInterruption.Protection);
                return;
            }

            S370Instruction inst = _inst.Lookup(instruction);
            _currentCode = instruction;
            _currentKnown = true;

            // A relative branch run by EXECUTE counts from the subject's address (SA22-7832-13
            // page 5-12, "Branch-Address Generation"); relative operand addresses keep counting
            // from the execute-type instruction (page 5-11), the current instruction address.
            _branchBase = address;
            if (inst.Privileged && _regs.State.ProblemState)
            {
                ProgramInterruption(S370ProgramInterruption.PrivilegedOperation);
                return;
            }

            inst.Handler(this, instruction);
        }

        /// <summary>
        /// Fetch a later halfword of an instruction from the same 2K block as its first one.
        /// </summary>
        /// <param name="real">Its real address.</param>
        /// <param name="value">The halfword.</param>
        /// <returns>False after an addressing exception.</returns>
        private bool FetchInBlock(uint real, out ushort value)
        {
            uint absolute = RealToAbsolute(real);
            if (IsInStorage(absolute, 2))
            {
                value = _bus.ReadMemory16(absolute);
                return true;
            }

            value = 0;
            FetchException(S370ProgramInterruption.Addressing);
            return false;
        }

        /// <summary>
        /// Fetch one instruction halfword: translated when translation is on, then checked to be
        /// inside storage. On a fault raises the interruption and returns false.
        /// </summary>
        /// <param name="logical">Logical address of the halfword.</param>
        /// <param name="value">The halfword.</param>
        /// <param name="real">Its real address.</param>
        /// <returns>False after an interruption.</returns>
        /// <remarks>
        /// A segment- or page-translation exception nullifies: the old PSW points at the
        /// instruction, the ILC is "1, 2 or 3, unpredictable" and this core stores 1. A
        /// translation-specification exception suppresses with the instruction address updated
        /// by the ILC (GA22-7000-4 page 79); this core uses ILC 1 and adds 2.
        /// </remarks>
        private bool FetchHalfword(uint logical, out ushort value, out uint real)
        {
            value = 0;
            real = logical;
            if (TranslationActive)
            {
                S370ProgramInterruption code = Walk(logical, out real, out _);
                if (code == S370ProgramInterruption.Addressing)
                {
                    FetchException(code);
                    return false;
                }

                if (code != S370ProgramInterruption.None)
                {
                    ref CpuStateS370 s = ref _regs.State;
                    _current = null;
                    s.InstructionLengthCode = 1;
                    s.InstructionAddress = (s.CurrentInstructionAddress + 2) & AddressMask24;
                    TranslationException(code, logical);
                    return false;
                }
            }

            // Even address: the halfword never crosses a 4K block, so one absolute address.
            uint absolute = RealToAbsolute(real);
            if (!IsInStorage(absolute, 2))
            {
                FetchException(S370ProgramInterruption.Addressing);
                return false;
            }

            value = _bus.ReadMemory16(absolute);
            return true;
        }

        /// <summary>
        /// Raise a program interruption found while fetching, before the length is known.
        /// </summary>
        /// <param name="code">
        /// Specification (odd address) or addressing.
        /// </param>
        /// <remarks>
        /// The instruction address is left unchanged. The instruction-length code: GA22-6821-8
        /// page 156 allows 0, 1, 2 or 3 for an addressing exception and 1, 2 or 3 for a
        /// specification exception, without saying which for a fetch fault. This core stores 0
        /// for addressing ("not available") and 1 for specification; both are values the
        /// manual allows, and the choice is this core's.
        /// </remarks>
        private void FetchException(S370ProgramInterruption code)
        {
            _current = null;
            _regs.State.InstructionLengthCode = code == S370ProgramInterruption.Specification ? 1 : 0;
            ProgramInterruption(code);
        }

        /// <summary>
        /// Throw unless <paramref name="storageSize"/> is a whole number of 2,048-byte blocks
        /// from one block to 16 MB (the 24-bit address limit).
        /// </summary>
        /// <param name="storageSize">The size to check.</param>
        private static void CheckStorageSize(uint storageSize)
        {
            if (storageSize < StorageBlockSize || storageSize > AddressMask24 + 1 || (storageSize % StorageBlockSize) != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(storageSize), storageSize,
                    "Main storage must be a multiple of 2,048 bytes, from 2,048 to 16,777,216.");
            }
        }

        /// <summary>The requests and modes that make the CPU look around between two instructions.</summary>
        [StructLayout(LayoutKind.Explicit)]
        private struct PendingWork
        {
            /// <summary>The external-interruption requests.</summary>
            [FieldOffset(0)]
            public int External;

            /// <summary>An invalid PSW was loaded by an interruption.</summary>
            [FieldOffset(4)]
            public bool InvalidPsw;

            /// <summary>An emergency signal is pending.</summary>
            [FieldOffset(5)]
            public bool EmergencySignal;

            /// <summary>An external call is pending.</summary>
            [FieldOffset(6)]
            public bool ExternalCall;

            /// <summary>A restart is pending.</summary>
            [FieldOffset(7)]
            public bool Restart;

            /// <summary>The stop function was started.</summary>
            [FieldOffset(8)]
            public bool StopRequested;

            /// <summary>The rate control is at INSTRUCTION STEP.</summary>
            [FieldOffset(9)]
            public bool InstructionStep;

            /// <summary>The four bytes after the external requests.</summary>
            [FieldOffset(4)]
            private uint _requests;

            /// <summary>The bytes after them.</summary>
            [FieldOffset(8)]
            private ushort _modes;

            /// <summary>
            /// Gets a value indicating whether anything but <see cref="External"/> is on. An
            /// external request may stay pending for as long as the program keeps it masked
            /// (GA22-7000-4 page 85), so the caller asks whether one is enabled.
            /// </summary>
            public readonly bool Any
            {
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                get => (_requests | _modes) != 0;
            }
        }
    }
}
