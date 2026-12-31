//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Sources for everything in this package (page numbers in comments are printed pages):
//  - IBM 3704 and 3705 Communications Controllers Principles of Operation, GC30-3004-6.
//  - IBM 3704/3705 Maintenance Library Manual, SY27-0107-6, volume 1 (chapter 6: CCU).
//  - IBM 3704 and 3705 Assembler Language, GC30-3003-2 (operand syntax).
//  - GA27-3093-2 and GA22-6864-5 (the two CRC polynomials).
// Written clean-room from those manuals; no other emulator's code was read or copied.
//

using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.IBM3705
{
    /// <summary>
    /// The central control unit of an IBM 3704 or 3705 communications controller.
    /// </summary>
    /// <remarks>
    /// <para><b>Program levels.</b> Five levels with their own condition latches and (levels 1
    /// and 2 together) their own group of eight registers, register 0 being the instruction
    /// address. Interrupts are taken between two instructions (GC30-3004-6 pages 2-3 to 2-5).</para>
    /// <para><b>Storage</b> is RAM on the shared bus, big-endian, from address 0.</para>
    /// <para><b>Initial program load</b>: <see cref="BeginIpl"/> does the general reset, copies
    /// the read-only storage the user supplied (<see cref="InstallBootstrap"/>) into storage by
    /// cycle steal and requests level 1 (GC30-3004-6 pages 5-6 and 5-7).</para>
    /// <para><b>Not built yet</b>: the scanners (the channel adapters are another package, see
    /// <see cref="Adapters"/>) and the parity and memory diagnostics. A program that reaches one
    /// of them, or an IPL without read-only storage, stops the processor, and the call throws
    /// <see cref="NotSupportedException"/>; no made-up value is given.</para>
    /// </remarks>
    [CpuDescription(
        endian: "BigEndian",
        addressBits: 20,
        numericPresentation: "Hex",
        callStackConvention: "linkRegister")]
    public sealed partial class Ibm3705Cpu : CpuBase
    {
        private readonly SystemBusType _bus;

        private readonly Ibm3705Registers _regs;

        private readonly Ibm3705Instructionset _inst;

        private readonly Ibm3705Disassembler _disasm;

        private readonly Ibm3705ModelProfile _profile;

        private readonly uint _addressMask;

        private readonly uint _storageSize;

        private readonly int _cycleNanoseconds;

        /// <summary>The read-only storage, or empty when none is installed.</summary>
        private byte[] _bootstrap = Array.Empty<byte>();

        /// <summary>The instruction now running started an IPL; it is done when the instruction ends.</summary>
        private bool _iplRequested;

        /// <summary>A request, mask or entered latch changed: choose the level again.</summary>
        private bool _levelsChanged;

        /// <summary>The instruction now running loads the lagging address register.</summary>
        private bool _loadsLaggingAddress;

        /// <summary>The instruction now running is the store at X'0010' that enters level 1.</summary>
        private bool _levelOneEntryStore;

        /// <summary>The interval timer requests level 3 about every 100 ms, from the power line (GC30-3004-6 pages 5-4 and 5-6).</summary>
        private const long TimerPeriodNanoseconds = 100_000_000;

        /// <summary>The bootstrap of a controller with one channel adapter is 512 bytes (GC30-3004-6 page 5-7).</summary>
        public const int BootstrapSize = 512;

        /// <summary>Build a processor in its reset state, waiting for the first request.</summary>
        /// <param name="bus">The bus with storage as RAM from address 0. It is set to big-endian here.</param>
        /// <param name="model">The model.</param>
        /// <param name="storageSize">Installed storage in bytes; see <see cref="Ibm3705ModelProfile.Create"/>.</param>
        /// <exception cref="ArgumentNullException">When <paramref name="bus"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">When the model was not made with that size.</exception>
        /// <param name="options">What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.</param>
        /// <exception cref="NotSupportedException">The options ask for a way of counting clocks the CPU does not have.</exception>
        public Ibm3705Cpu(SystemBusType bus, Ibm3705Model model, uint storageSize, CpuOptions? options = null)
            : base(bus ?? throw new ArgumentNullException(nameof(bus)), CpuTimings.Normal, options)
        {
            _bus = bus;
            _bus.SetEndian(Endian.BigEndian);
            _profile = Ibm3705ModelProfile.Create(model, storageSize);
            _addressMask = _profile.AddressMask;
            _storageSize = storageSize;
            _cycleNanoseconds = _profile.CycleNanoseconds;
            _regs = new Ibm3705Registers(_addressMask);
            CpuRegisters = _regs;
            Endian = Endian.BigEndian;
            AddressMask = _addressMask;
            _inst = new Ibm3705Instructionset(_profile);
            _disasm = new Ibm3705Disassembler(this, _inst);
            Reset();
        }

        /// <summary>Gets what the model is.</summary>
        public Ibm3705ModelProfile Profile => _profile;

        /// <summary>Gets the registers.</summary>
        public Ibm3705Registers Registers => _regs;

        /// <summary>Gets the instructions.</summary>
        public Ibm3705Instructionset Instructionset => _inst;

        /// <summary>Gets or sets the channel adapters and scanners; null means none.</summary>
        public IIbm3705Adapters? Adapters { get; set; }

        /// <summary>Gets a value indicating whether read-only storage is installed.</summary>
        public bool HasBootstrap => _bootstrap.Length != 0;

        /// <summary>Gets or sets the DIAGNOSTIC CONTROL switch.</summary>
        public Ibm3705DiagnosticControl DiagnosticControl { get; set; }

        /// <summary>Gets the IPL phase, 1 to 3 as the IPL PHASE lights show it; 0 when the lights are off.</summary>
        public int IplPhase => _regs.State.IplPhase;

        /// <summary>
        /// Gets the machine cycles until the interval timer requests level 3 while the processor
        /// has nothing to run; 0 when it has something to run or is stopped.
        /// </summary>
        public long IdleCycles
        {
            get
            {
                ref Ibm3705State s = ref _regs.State;
                if (_levelsChanged || s.Level != 0 || s.IplPhase == 2 || StopMode != StopMode.NONE) return 0;
                return ((s.TimerNanoseconds - 1) / _cycleNanoseconds) + 1;
            }
        }

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>The address is as wide as a register and storage wraps at it.</summary>
        internal uint Mask => _addressMask;

        /// <summary>Whether the general registers have a byte X.</summary>
        internal bool Extended => _addressMask > 0xFFFF;

        /// <summary>The running store is the one that enters level 1 and stores register 0 itself.</summary>
        internal bool StoresRegisterZero => _levelOneEntryStore;

        /// <summary>
        /// The general reset: IPL phase 1 without the load (GC30-3004-6 page 5-7; SY27-0107-6
        /// page 6-960). Levels 2 to 5 and the adapter level 1 requests are masked, so the
        /// processor waits until something requests level 1.
        /// </summary>
        /// <remarks>
        /// General registers, storage and the keys keep their values. The manual gives no key
        /// values at power on ("a random bit pattern", page 5-4); this core starts them at zero.
        /// </remarks>
        public override void Reset()
        {
            base.Reset();
            ClearStopMode();
            ref Ibm3705State s = ref _regs.State;
            s.Entered = 0;
            s.LevelOneEntry = false;
            s.Level = 0;
            s.GroupBase = 24;
            s.Masks = Ibm3705Requests.MaskAll;
            s.Requests7E = 0;
            s.Requests7F = 0;
            s.CheckRegister = 0;
            s.InterruptedLevel = 0;
            s.ProtectionEnabled = false;
            s.TestMode = true;
            s.BypassCheckStop = false;
            s.CheckStopMode = true;
            s.Load = true;
            s.IplPhase = 0;
            s.BootstrapAddress = 0;
            _iplRequested = false;
            s.TimerNanoseconds = TimerPeriodNanoseconds;
            Adapters?.GeneralReset();
            _levelsChanged = true;
        }

        /// <inheritdoc/>
        public override byte ReadByteForDebugger(uint address) => address < _storageSize ? _bus.PeekMemory(address) : (byte)0xFF;

        /// <inheritdoc/>
        public override void WriteByteForDebugger(uint address, byte value)
        {
            if (address < _storageSize) _bus.WriteMemory(address, value);
        }

        /// <summary>
        /// Run one instruction, or one idle cycle when there is nothing to run.
        /// </summary>
        /// <returns>Machine cycles used; 0 when stopped.</returns>
        public int ExecuteOne()
        {
            if (StopMode != StopMode.NONE) return 0;
            ref Ibm3705State s = ref _regs.State;
            if (s.IplPhase == 2) return LoadBootstrapHalfword();
            if (_levelsChanged) ChooseLevel();
            if (s.Level == 0)
            {
                // Level 5 masked and nothing requested: idle cycles (GC30-3004-6 page 2-4).
                AccountCycles(1);
                AdvanceTimer(1);
                return 1;
            }

            if (CheckBreakpointAndHaltIfHit()) return 0;
            uint pc = _regs.PC;
            if (!TryFetch(pc, out uint instruction))
            {
                // "An effective no-op is performed, and the IAR is not updated" (GC30-3004-6 page
                // 5-11). The lagging address register is not loaded either (figure 5-1).
                return Finish(1);
            }

            Ibm3705Instruction inst = _inst.Lookup(instruction);
            _loadsLaggingAddress = s.Level != 1;
            if (s.LevelOneEntry)
            {
                BeginLevelOne(instruction, inst);
            }
            else
            {
                s.General[s.GroupBase] = (pc + 2) & _addressMask;
            }

            if (TraceActive)
            {
                ExecuteTraced(pc, instruction, inst);
            }
            else
            {
                inst.Handler(this, instruction);
            }

            if (_levelOneEntryStore)
            {
                // I3D: X'0012' is forced (SY27-0107-6 pages 6-270 and 6-460).
                _levelOneEntryStore = false;
                s.General[0] = Ibm3705Registers.LevelOneStart + 2;
            }

            if (_loadsLaggingAddress) s.LaggingAddress = pc;
            AccountInstruction(0);
            return Finish(inst.MachineCycles);
        }

        /// <summary>The INTERRUPT push button: a level 3 request (GC30-3004-6 page B-42).</summary>
        public void PressInterrupt() => RaiseRequest7F(Ibm3705Requests.PanelL3);

        /// <summary>An address compare interrupt, for the panel's ADDRESS COMPARE INTERRUPT mode.</summary>
        public void RaiseAddressCompare() => RaiseRequest7E(Ibm3705Requests.AddressCompareL1);

        /// <summary>
        /// The end of IPL phase 2: the bootstrap is in storage and level 1 is requested, which
        /// starts phase 3 at X'0010' (GC30-3004-6 page 5-7).
        /// </summary>
        public void RaiseIplRequest()
        {
            _regs.State.IplPhase = 3;
            RaiseRequest7E(Ibm3705Requests.IplL1);
        }

        /// <summary>Install the read-only storage the user supplies.</summary>
        /// <param name="image">Its <see cref="BootstrapSize"/> bytes.</param>
        /// <exception cref="ArgumentException">When it has another size (1,024 bytes is for two channel adapters, which are not built).</exception>
        public void InstallBootstrap(ReadOnlySpan<byte> image)
        {
            if (image.Length != BootstrapSize)
            {
                throw new ArgumentException("A 3705 read-only storage image is " + BootstrapSize.ToString(CultureInfo.InvariantCulture)
                    + " bytes, not " + image.Length.ToString(CultureInfo.InvariantCulture) + ".", nameof(image));
            }

            _bootstrap = image.ToArray();
        }

        /// <summary>
        /// Start an IPL from outside an instruction (power on, the LOAD button, a channel's Write
        /// IPL): phase 1 is the general reset; phase 2 then copies the read-only storage to
        /// X'0000', a halfword in each <see cref="ExecuteOne"/> (GC30-3004-6 pages 5-6 and 5-7).
        /// </summary>
        /// <exception cref="NotSupportedException">
        /// When no read-only storage is installed: the processor stops in phase 2 with the Load
        /// light on.
        /// </exception>
        public void BeginIpl()
        {
            Reset();
            _regs.State.IplPhase = 2;
            if (_bootstrap.Length != 0) return;
            const string Text = "IBM 3705: IPL phase 2 cannot load the bootstrap: no read-only storage (ROS) image is installed.";
            EnterStopMode(StopMode.CRASHED, Text, _regs.PC);
            throw new NotSupportedException(Text);
        }

        /// <summary>Pass machine cycles in which there is nothing to run, as that many idle <see cref="ExecuteOne"/> calls would.</summary>
        /// <param name="cycles">At most <see cref="IdleCycles"/>.</param>
        /// <exception cref="ArgumentOutOfRangeException">When there are more, or the processor is not idle.</exception>
        public void SkipIdleCycles(long cycles)
        {
            if (cycles < 0 || cycles > IdleCycles || cycles > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(cycles));
            AccountCycles((int)cycles);
            AdvanceTimer((int)cycles);
        }

        /// <summary>Set the adapters' request words.</summary>
        /// <param name="levelOne">Input X'76': level 1 requests.</param>
        /// <param name="levelTwoThree">Input X'77': level 2 and 3 requests and the selected bits.</param>
        public void SetAdapterRequests(ushort levelOne, ushort levelTwoThree)
        {
            _regs.State.Requests76 = levelOne;
            _regs.State.Requests77 = levelTwoThree;
            _levelsChanged = true;
        }

        /// <summary>The ADDRESS/DATA switches A to E.</summary>
        /// <param name="value">Twenty bits, switch A first.</param>
        public void SetPanelSwitches(uint value) => _regs.State.PanelSwitches = value & 0xFFFFF;

        /// <summary>The DISPLAY/FUNCTION SELECT switch, as Input X'72' shows it.</summary>
        /// <param name="value">The bit of the position (GC30-3004-6 page B-38).</param>
        public void SetFunctionSelect(ushort value) => _regs.State.FunctionSelect = value;

        /// <summary>A cycle-steal read of a halfword by an adapter. Reads are not protected.</summary>
        /// <param name="address">The address; the low-order bit is ignored.</param>
        /// <param name="value">The halfword.</param>
        /// <returns>How it ended.</returns>
        public Ibm3705CycleStealResult CycleStealRead(uint address, out ushort value)
        {
            address &= _addressMask & ~1u;
            UseCycles(1);
            if (address >= _storageSize)
            {
                value = 0;
                return Ibm3705CycleStealResult.AddressException;
            }

            value = _bus.ReadMemory16(address);
            return Ibm3705CycleStealResult.Ok;
        }

        /// <summary>A cycle-steal write of a halfword by an adapter (GC30-3004-6 pages 5-3 and 5-11).</summary>
        /// <param name="address">The address; the low-order bit is ignored.</param>
        /// <param name="value">The halfword.</param>
        /// <param name="protectKeyUser">1 and 2 channel adapters 1 and 2, 4 the type 3 scanners; -1 an adapter without protection.</param>
        /// <returns>How it ended.</returns>
        public Ibm3705CycleStealResult CycleStealWrite(uint address, ushort value, int protectKeyUser)
        {
            address &= _addressMask & ~1u;
            UseCycles(1);
            if (address >= _storageSize) return Ibm3705CycleStealResult.AddressException;
            if (protectKeyUser >= 0 && !MayStore(address, _regs.State.ProtectKeys[protectKeyUser]))
            {
                return Ibm3705CycleStealResult.ProtectionException;
            }

            _bus.WriteMemory16(address, value);
            return Ibm3705CycleStealResult.Ok;
        }

        /// <summary>
        /// A cycle-steal write that stores one byte of a halfword and keeps the other: the odd
        /// byte at the start or the end of a channel transfer (SY27-0107-6 page 9-430).
        /// </summary>
        /// <param name="address">The address of the byte.</param>
        /// <param name="value">The byte.</param>
        /// <param name="protectKeyUser">As for <see cref="CycleStealWrite"/>.</param>
        /// <returns>How it ended.</returns>
        public Ibm3705CycleStealResult CycleStealWriteByte(uint address, byte value, int protectKeyUser)
        {
            address &= _addressMask;
            UseCycles(1);
            if (address >= _storageSize) return Ibm3705CycleStealResult.AddressException;
            if (protectKeyUser >= 0 && !MayStore(address, _regs.State.ProtectKeys[protectKeyUser]))
            {
                return Ibm3705CycleStealResult.ProtectionException;
            }

            _bus.WriteMemory(address, value);
            return Ibm3705CycleStealResult.Ok;
        }

        /// <summary>Put the processor at a level as if its interrupt had been taken; for the debugger and tests.</summary>
        /// <param name="level">1 to 5.</param>
        /// <param name="address">Where it goes on.</param>
        internal void ForceLevel(int level, uint address)
        {
            ref Ibm3705State s = ref _regs.State;
            s.Entered = level < 5 ? 1 << level : 0;
            if (level == 5) s.Masks = (ushort)(s.Masks & ~Ibm3705Requests.MaskL5);
            s.LevelOneEntry = false;
            s.Level = level;
            s.GroupBase = GroupOf(level);
            s.General[s.GroupBase] = address & _addressMask;
            _levelsChanged = true;
        }

        /// <summary>Read a register of the active group.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal uint GetReg(uint number)
        {
            ref Ibm3705State s = ref _regs.State;
            return s.General[s.GroupBase + (int)number];
        }

        /// <summary>Write a register of the active group; register 0 is a branch.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetReg(uint number, uint value)
        {
            ref Ibm3705State s = ref _regs.State;
            s.General[s.GroupBase + (int)number] = value & _addressMask;
        }

        /// <summary>Set the condition latches of the active level.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void SetCz(bool c, bool z)
        {
            ref Ibm3705State s = ref _regs.State;
            s.Conditions[s.Level] = (byte)((c ? Ibm3705State.ConditionC : 0) | (z ? Ibm3705State.ConditionZ : 0));
        }

        /// <summary>Fetch the second halfword of an RA instruction and step over it.</summary>
        internal bool TryFetchSecond(out uint halfword)
        {
            uint address = GetReg(0);
            if (!TryFetch(address, out halfword))
            {
                // An instruction fetch like the first: a no-op, and the address of this halfword
                // stays in the IAR (the manual speaks of the whole instruction; BUGS.md).
                _loadsLaggingAddress = false;
                return false;
            }

            SetReg(0, address + 2);
            return true;
        }

        /// <summary>Read a byte of data; loads are not protected.</summary>
        internal bool TryLoadByte(uint address, out uint value)
        {
            address &= _addressMask;
            if (address >= _storageSize)
            {
                value = 0;
                ProgramCheck(Ibm3705Requests.AddressExceptionL1);
                return false;
            }

            value = _bus.ReadMemory(address);
            return true;
        }

        /// <summary>Read a halfword of data; the low-order address bit is ignored.</summary>
        internal bool TryLoadHalf(uint address, out uint value)
        {
            address &= _addressMask & ~1u;
            if (address >= _storageSize)
            {
                value = 0;
                ProgramCheck(Ibm3705Requests.AddressExceptionL1);
                return false;
            }

            value = _bus.ReadMemory16(address);
            return true;
        }

        /// <summary>Store a byte.</summary>
        internal void StoreByte(uint address, uint value)
        {
            address &= _addressMask;
            if (CheckStore(address)) _bus.WriteMemory(address, (byte)value);
        }

        /// <summary>Store a halfword.</summary>
        internal void StoreHalf(uint address, uint value)
        {
            address &= _addressMask & ~1u;
            if (CheckStore(address)) _bus.WriteMemory16(address, (ushort)value);
        }

        /// <summary>Store the low-order bits of a halfword and keep the others.</summary>
        internal void StoreHalfUnderMask(uint address, uint value, uint mask)
        {
            address &= _addressMask & ~1u;
            if (!CheckStore(address)) return;
            uint old = _bus.ReadMemory16(address);
            _bus.WriteMemory16(address, (ushort)((old & ~mask) | (value & mask)));
        }

        /// <summary>LH loads the CRC remainder (GC30-3004-6 page 4-10).</summary>
        internal void LoadCrcRemainder(uint value) => _regs.State.CrcRemainder = (ushort)value;

        /// <summary>
        /// An instruction code that is none: suppressed (GC30-3004-6 page 5-11). Figure 5-1: the
        /// lagging address register keeps the address of the instruction before.
        /// </summary>
        internal void InvalidOperation()
        {
            _loadsLaggingAddress = false;
            ProgramCheck(Ibm3705Requests.InvalidOpL1);
        }

        /// <summary>EXIT: reset the entered latch of the level; at level 5 a supervisor call (GC30-3004-6 page 4-17).</summary>
        internal void Exit()
        {
            ref Ibm3705State s = ref _regs.State;
            if (s.Level == 5)
            {
                RaiseRequest7F(Ibm3705Requests.SvcL4);
                return;
            }

            s.Entered &= ~(1 << s.Level);
            _levelsChanged = true;

            // The register was frozen during level 1; leaving it for good loads it again.
            if (s.Level == 1 && !LevelOneRequested()) _loadsLaggingAddress = true;
        }

        /// <summary>The instruction now running starts an IPL: Output X'79' 0.2 or a CCU check.</summary>
        internal void RequestIpl() => _iplRequested = true;

        /// <summary>Stop for something this emulation does not have, loudly.</summary>
        /// <param name="what">What it is.</param>
        /// <exception cref="NotSupportedException">Always.</exception>
        public void NotBuilt(string what)
        {
            string text = "IBM 3705: " + what + " is not built.";
            EnterStopMode(StopMode.CRASHED, text, _regs.PC);
            throw new NotSupportedException(text);
        }

        /// <summary>The group of registers of a level.</summary>
        private static int GroupOf(int level) => level <= 2 ? 0 : (level - 2) * 8;

        private void ExecuteTraced(uint pc, uint instruction, Ibm3705Instruction inst)
        {
            CpuTraceEvent evt = new CpuTraceEvent(pc, instruction, inst.Length, inst.Flags, this);
            TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            inst.Handler(this, instruction);
            TraceInstruction(in evt, CpuTraceStage.AfterExecution);
        }

        /// <summary>
        /// The first instruction of level 1. Writing the IAR is blocked so that level 2's address
        /// survives; the manual requires a store with R and B zero there (SY27-0107-6 page 6-270)
        /// and does not say what any other instruction does.
        /// </summary>
        private void BeginLevelOne(uint instruction, Ibm3705Instruction inst)
        {
            _regs.State.LevelOneEntry = false;
            if ((instruction & 0xFF83) != 0x0082)
            {
                _regs.State.LevelOneEntry = true;
                NotBuilt("a first instruction of level 1 (X'" + instruction.ToString("X4", CultureInfo.InvariantCulture)
                    + "', " + inst.OpCodeName + ") that is not a store with R=0 and B=0");
            }

            _levelOneEntryStore = true;
        }

        /// <summary>
        /// One cycle of IPL phase 2 (SY27-0107-6 pages 6-961 and 6-962): a halfword of the
        /// read-only storage goes to the address in TAR by cycle steal, and TAR goes on by 2.
        /// After the last one level 1 is requested: phase 3.
        /// </summary>
        private int LoadBootstrapHalfword()
        {
            ref Ibm3705State s = ref _regs.State;
            uint address = s.BootstrapAddress;
            ushort halfword = (ushort)((_bootstrap[address] << 8) | _bootstrap[address + 1]);
            AccountCycles(1);
            CycleStealWrite(address, halfword, -1);
            s.BootstrapAddress = address + 2;
            if (s.BootstrapAddress == _bootstrap.Length) RaiseIplRequest();
            return 1;
        }

        private int Finish(int cycles)
        {
            AccountCycles(cycles);
            UseCycles(cycles);
            if (_iplRequested) BeginIpl();
            if (_levelsChanged && StopMode == StopMode.NONE) ChooseLevel();
            return cycles;
        }

        /// <summary>Count utilized cycles (instructions and cycle steals; GC30-3004-6 pages 5-1 and 5-2) and move the timer.</summary>
        private void UseCycles(int cycles)
        {
            _regs.State.UtilizedCycles += (uint)cycles;
            AdvanceTimer(cycles);
        }

        private void AdvanceTimer(int cycles)
        {
            ref Ibm3705State s = ref _regs.State;
            s.TimerNanoseconds -= (long)cycles * _cycleNanoseconds;
            if (s.TimerNanoseconds > 0) return;
            s.TimerNanoseconds += TimerPeriodNanoseconds;
            RaiseRequest7F(Ibm3705Requests.TimerL3);
        }

        private void RaiseRequest7E(ushort bits)
        {
            _regs.State.Requests7E |= bits;
            _levelsChanged = true;
        }

        private void RaiseRequest7F(ushort bits)
        {
            _regs.State.Requests7F |= bits;
            _levelsChanged = true;
        }

        /// <summary>Whether anything requests level 1; only the adapters can be masked.</summary>
        private bool LevelOneRequested()
        {
            ref Ibm3705State s = ref _regs.State;
            return s.Requests7E != 0 || (s.Requests76 != 0 && (s.Masks & Ibm3705Requests.MaskAdapterL1) == 0);
        }

        /// <summary>
        /// Choose the program level (GC30-3004-6 pages 2-3 to 2-5 and 5-3): the highest level that
        /// is entered or that is requested and not masked. A level already entered goes on even
        /// when it is masked.
        /// </summary>
        private void ChooseLevel()
        {
            _levelsChanged = false;
            ref Ibm3705State s = ref _regs.State;
            int last = s.Level;
            for (int level = 1; level <= 4; level++)
            {
                if ((s.Entered & (1 << level)) != 0)
                {
                    Activate(level);
                    return;
                }

                if (!Requested(level)) continue;
                s.Entered |= 1 << level;
                Activate(level);
                if (level == 1)
                {
                    s.LevelOneEntry = true;
                    s.InterruptedLevel = last == 1 ? (ushort)0 : InterruptedLevelBit();
                }
                else
                {
                    // X'0080', X'0100' and X'0180'.
                    s.General[s.GroupBase] = (uint)(level - 1) << 7;
                    if (level == 2 && Adapters is IIbm3705LevelTwoAdapters scanners) scanners.EnterLevelTwo();
                }

                return;
            }

            if ((s.Masks & Ibm3705Requests.MaskL5) != 0)
            {
                s.Level = 0;
                s.GroupBase = GroupOf(5);
                return;
            }

            Activate(5);
        }

        private void Activate(int level)
        {
            _regs.State.Level = level;
            _regs.State.GroupBase = GroupOf(level);
        }

        /// <summary>Input X'79' byte 1 bits 0-3: level 2, 3, 4, or 5 and wait, interrupted by level 1.</summary>
        private ushort InterruptedLevelBit()
        {
            int entered = _regs.State.Entered;
            if ((entered & (1 << 2)) != 0) return 0x0080;
            if ((entered & (1 << 3)) != 0) return 0x0040;
            return (ushort)((entered & (1 << 4)) != 0 ? 0x0020 : 0x0010);
        }

        private bool Requested(int level)
        {
            ref Ibm3705State s = ref _regs.State;
            switch (level)
            {
                case 1: return LevelOneRequested();
                case 2:
                    return (s.Masks & Ibm3705Requests.MaskL2) == 0
                        && ((s.Requests77 & Ibm3705Requests.ScannerL2) | (s.Requests7F & Ibm3705Requests.DiagnosticL2)) != 0;
                case 3:
                    return (s.Masks & Ibm3705Requests.MaskL3) == 0
                        && ((s.Requests77 & Ibm3705Requests.AdapterL3)
                            | (s.Requests7F & (Ibm3705Requests.PanelL3 | Ibm3705Requests.TimerL3 | Ibm3705Requests.PciL3))) != 0;
                default:
                    return (s.Masks & Ibm3705Requests.MaskL4) == 0
                        && (s.Requests7F & (Ibm3705Requests.PciL4 | Ibm3705Requests.SvcL4)) != 0;
            }
        }

        /// <summary>Fetch a halfword of an instruction.</summary>
        private bool TryFetch(uint address, out uint halfword)
        {
            address &= _addressMask & ~1u;
            if (address >= _storageSize)
            {
                halfword = 0;
                ProgramCheck(Ibm3705Requests.AddressExceptionL1);
                return false;
            }

            ref Ibm3705State s = ref _regs.State;
            if (s.ProtectionEnabled)
            {
                // To execute, the keys must be equal; levels 1 to 4 have key 0 (GC30-3004-6 page 5-3).
                byte protectKey = s.Level == 5 ? s.ProtectKeys[0] : (byte)0;
                if (s.StorageKeys[(int)(address >> 11)] != protectKey)
                {
                    halfword = 0;
                    ProgramCheck(Ibm3705Requests.ProtectionCheckL1);
                    return false;
                }
            }

            halfword = _bus.ReadMemory16(address);
            return true;
        }

        /// <summary>Address and protection of a store.</summary>
        private bool CheckStore(uint address)
        {
            if (address >= _storageSize)
            {
                ProgramCheck(Ibm3705Requests.AddressExceptionL1);
                return false;
            }

            // Levels 1 to 4 store with protect key 0, which fits every storage key.
            if (_regs.State.Level == 5 && !MayStore(address, _regs.State.ProtectKeys[0]))
            {
                ProgramCheck(Ibm3705Requests.ProtectionCheckL1);
                return false;
            }

            return true;
        }

        /// <summary>The keys of a store fit: equal, protect key 0 or storage key 7 (GC30-3004-6 page 5-3).</summary>
        private bool MayStore(uint address, byte protectKey)
        {
            ref Ibm3705State s = ref _regs.State;
            if (!s.ProtectionEnabled || protectKey == 0) return true;
            byte storageKey = s.StorageKeys[(int)(address >> 11)];
            return storageKey == protectKey || storageKey == 7;
        }

        /// <summary>
        /// A program check: a level 1 request, and in level 1 itself a CCU check too
        /// (GC30-3004-6 pages 5-10 and 5-11).
        /// </summary>
        private void ProgramCheck(ushort bit)
        {
            RaiseRequest7E(bit);
            if (_regs.State.Level == 1) CcuCheck(Ibm3705Requests.CheckProgramCheckInL1);
        }

        /// <summary>
        /// A CCU check (GC30-3004-6 pages 5-9 and 5-10): only the first is kept until it is reset.
        /// It starts an IPL, or in check stop mode (from IPL phase 1 until Output X'79' 1.0) stops
        /// the processor, or with the check stop bypassed lets it go on.
        /// </summary>
        private void CcuCheck(ushort bit)
        {
            ref Ibm3705State s = ref _regs.State;
            if (s.CheckRegister == 0) s.CheckRegister = bit;
            if (s.BypassCheckStop || DiagnosticControl == Ibm3705DiagnosticControl.BypassCcuCheckStop) return;
            if (s.CheckStopMode || s.Load || s.IplPhase != 0 || DiagnosticControl == Ibm3705DiagnosticControl.CcuCheckHardStop)
            {
                EnterStopMode(StopMode.STOP, "CCU check hard stop", _regs.PC);
                return;
            }

            RequestIpl();
        }
    }
}
