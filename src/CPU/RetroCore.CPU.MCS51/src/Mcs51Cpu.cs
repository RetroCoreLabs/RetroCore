//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Source for everything in this package: Intel, "MCS-51 Microcontroller Family User's
// Manual", order number 272383-002, February 1994. Copy read:
// https://ftp.mirrorservice.org/sites/www.bitsavers.org/components/intel/8051/MCS-51_Users_Manual_Feb94.pdf
// Page numbers in comments ("page 3-25") are the printed page numbers of that manual.
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// An Intel MCS-51 microcontroller core (8051, 8052, 80C51, 80C52).
    /// </summary>
    /// <remarks>
    /// <para><b>Memory.</b> The MCS-51 has three separate address spaces (manual pages 1-6 and 2-3):
    /// program memory (64 KB, read by fetch and MOVC), external data memory (64 KB, read and
    /// written by MOVX), and internal data memory (the 128 or 256 bytes of RAM plus the special
    /// function registers), which lives inside the chip. The first two go through the machine's
    /// <see cref="SystemBusType"/> as two named memory spaces: <see cref="CodeSpace"/> and
    /// <see cref="ExternalDataSpace"/>. Internal data memory is part of <see cref="CpuStateMcs51"/>.
    /// The internal program ROM is whatever the machine maps into the code space; the CPU only
    /// uses <see cref="Mcs51VariantProfile.InternalRomSize"/> and <see cref="ExternalAccessPinLow"/>
    /// to know when a fetch is external, because an external access writes FFh to the P0 latch
    /// (page 3-9).</para>
    ///
    /// <para><b>Time.</b> One machine cycle is 12 oscillator periods (pages 1-18 and 3-10).
    /// <see cref="ExecuteOne"/> returns machine cycles; the timers, the interrupt sampling and
    /// the serial port are stepped one machine cycle at a time inside it.</para>
    ///
    /// <para><b>Where one instruction's cycles go.</b> The hardware samples the interrupt flags
    /// at S5P2 of every machine cycle and the polling cycle at the end of an instruction looks
    /// at the samples of the cycle before (page 3-24). The core therefore steps the timers for
    /// all but the last cycle of an instruction, takes the interrupt sample, steps the last
    /// cycle, and then runs the instruction's effect on the registers, which lands at the end of
    /// its last cycle. The instruction's own writes to the interrupt flags are therefore seen by
    /// the next polling cycle, not by this one.</para>
    ///
    /// <para><b>What is not here.</b> Timer 2 of the 8052 family, and the cases the manual leaves
    /// undefined, throw <see cref="Mcs51NotModeledException"/>; Nuget/BUGS.md lists them.</para>
    /// </remarks>
    [CpuDescription(
        endian: "LittleEndian",
        addressBits: 16,
        numericPresentation: "Hex",
        callStackConvention: "StackBased")]
    public partial class Mcs51Cpu : CpuBase
    {
        /// <summary>
        /// The 256-entry dispatch table, shared by every core (the handlers are static).
        /// </summary>
        private static readonly Mcs51Instruction[] s_table = Mcs51Instructionset.BuildTable();

        /// <summary>
        /// The machine's bus, typed so the per-space reads are direct calls.
        /// </summary>
        private readonly SystemBusType _bus;

        /// <summary>
        /// The family member this core is.
        /// </summary>
        private readonly Mcs51VariantProfile _profile;

        /// <summary>
        /// The registers (hot state struct plus the debugger properties).
        /// </summary>
        private readonly Mcs51Registers _regs;

        /// <summary>
        /// The instruction set (the opcode table, for diagnostics and the disassembler).
        /// </summary>
        private readonly Mcs51Instructionset _inst;

        /// <summary>
        /// The disassembler.
        /// </summary>
        private readonly Mcs51Disassembler _disasm;

        /// <summary>
        /// Program fetches at or above this address are external (when EA is high).
        /// </summary>
        private readonly int _internalRomSize;

        /// <summary>
        /// Internal RAM size: indirect addresses at or above it hold no RAM.
        /// </summary>
        private readonly int _internalRamSize;

        /// <summary>
        /// Memory space index of program memory on the machine's bus.
        /// </summary>
        public const int CodeSpace = 0;

        /// <summary>
        /// Memory space index of external data memory (MOVX) on the machine's bus.
        /// </summary>
        public const int ExternalDataSpace = 1;

        /// <summary>
        /// Oscillator periods in one machine cycle (pages 1-18 and 3-10).
        /// </summary>
        public const int OscillatorPeriodsPerMachineCycle = 12;

        /// <summary>
        /// Raised when a port latch changes value.
        /// </summary>
        public event Mcs51PortLatchChangedHandler? PortLatchChanged;

        /// <summary>
        /// Raised when the serial port finishes sending a frame (when TI is set).
        /// </summary>
        public event Mcs51SerialTransmitHandler? SerialTransmitted;

        /// <summary>
        /// Build a core on <paramref name="bus"/>.
        /// </summary>
        /// <param name="bus">
        /// The machine's bus. It must have at least two memory spaces, index
        /// <see cref="CodeSpace"/> holding program memory and index <see cref="ExternalDataSpace"/>
        /// holding external data memory.
        /// </param>
        /// <param name="variant">
        /// The family member. Defaults to the 8051.
        /// </param>
        /// <param name="options">
        /// What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// When <paramref name="bus"/> is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// When the bus has fewer than two memory spaces.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// The options ask for a way of counting clocks the CPU does not have.
        /// </exception>
        public Mcs51Cpu(SystemBusType bus, Mcs51Variant variant = Mcs51Variant.I8051, CpuOptions? options = null)
            : base(bus ?? throw new ArgumentNullException(nameof(bus)), CpuTimings.Normal, options)
        {
            if (bus.MemorySpaces == null || bus.MemorySpaces.Count < 2)
            {
                throw new ArgumentException(
                    "The MCS-51 needs a bus with two memory spaces: " + CodeSpace + " program memory and "
                    + ExternalDataSpace + " external data memory (MOVX). Configure them with "
                    + "MachineBuilder.Memory().Space(...).", nameof(bus));
            }

            _bus = bus;
            _profile = Mcs51VariantProfile.Resolve(variant);
            _internalRomSize = _profile.InternalRomSize;
            _internalRamSize = _profile.InternalRamSize;
            _regs = new Mcs51Registers();
            CpuRegisters = _regs;
            AddressMask = 0xFFFF;
            _inst = new Mcs51Instructionset(s_table);
            _disasm = new Mcs51Disassembler(this, s_table);
        }

        /// <summary>
        /// The registers, typed.
        /// </summary>
        public Mcs51Registers Registers => _regs;

        /// <summary>
        /// The instruction set, typed.
        /// </summary>
        public Mcs51Instructionset Instructionset => _inst;

        /// <summary>
        /// The disassembler, typed.
        /// </summary>
        public Mcs51Disassembler Disassembler => _disasm;

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>
        /// The family member this core is.
        /// </summary>
        public Mcs51VariantProfile Profile => _profile;

        /// <summary>
        /// The machine's bus, typed.
        /// </summary>
        public SystemBusType SystemBus => _bus;

        /// <summary>
        /// The EA pin. False (EA high, the default) fetches the low <see cref="Mcs51VariantProfile.InternalRomSize"/>
        /// bytes from internal ROM; true (EA tied low, as on the ROMless 8031 and 8032) makes every
        /// program fetch external (page 3-9).
        /// </summary>
        public bool ExternalAccessPinLow { get; set; }

        /// <summary>
        /// The hot state, by reference, for the instruction handlers.
        /// </summary>
        internal ref CpuStateMcs51 S => ref _regs.State;

        /// <summary>
        /// Reset the core: every SFR to its reset value, internal RAM kept (page 3-26).
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            Span<byte> oldLatches = stackalloc byte[4];
            oldLatches[0] = _regs.State.P0;
            oldLatches[1] = _regs.State.P1;
            oldLatches[2] = _regs.State.P2;
            oldLatches[3] = _regs.State.P3;
            _regs.ResetRegs();

            // Reset writes FFh to the four port latches; tell the board about each one that changed.
            for (int port = 0; port < 4; port++)
            {
                if (oldLatches[port] != 0xFF)
                {
                    Mcs51PortLatchChangedHandler? handler = PortLatchChanged;
                    if (handler != null) handler(port, 0xFF);
                }
            }
        }

        /// <summary>
        /// Run one step: one instruction, or the hardware LCALL of an interrupt, or one machine
        /// cycle of Idle.
        /// </summary>
        /// <returns>
        /// Machine cycles used (multiply by <see cref="OscillatorPeriodsPerMachineCycle"/> for
        /// oscillator periods); 0 when a breakpoint stopped the core before the step.
        /// </returns>
        /// <exception cref="Mcs51NotModeledException">
        /// When the program reaches a case this core does not model.
        /// </exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            if (CheckBreakpointAndHaltIfHit()) return 0;

            ref CpuStateMcs51 s = ref _regs.State;

            // The polling cycle at the end of the previous step chose an interrupt: its
            // hardware LCALL is the next instruction (page 3-25).
            if (s.PendingVector != 0) return RunInterruptCall(ref s);

            // Idle or Power Down (CHMOS only, page 3-28).
            if (s.stopMode != StopMode.NONE) return RunPowerSavingCycle(ref s);

            ushort pc = s.PC;
            s.PrevPC = pc;
            byte opcode = FetchCodeByte();
            s.Opcode = opcode;
            Mcs51Instruction inst = s_table[opcode];
            int cycles = inst.Cycles;

            // All cycles but the last, the S5P2 sample the polling cycle reads, the last cycle.
            for (int i = 1; i < cycles; i++) StepMachineCycle(ref s);
            SampleInterruptRequests(ref s);
            StepMachineCycle(ref s);
            s.InterruptBlockedByInstruction = false;

            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent(pc, opcode, inst.Length, inst.Flags, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            inst.Handler(this, opcode);

            if (trace) TraceInstruction(in evt, CpuTraceStage.AfterExecution);

            PollInterrupts(ref s);

            s.Cycles = cycles;
            AccountInstruction(cycles);
            s.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return cycles;
        }

        /// <summary>
        /// Run steps until <paramref name="steps"/> have been taken or the core stops.
        /// </summary>
        /// <param name="steps">
        /// How many steps to run.
        /// </param>
        /// <returns>
        /// Machine cycles used.
        /// </returns>
        public long ExecuteMany(int steps)
        {
            long cycles = 0;
            for (int i = 0; i < steps; i++)
            {
                int used = ExecuteOne();
                if (used == 0) break;
                cycles += used;
            }
            return cycles;
        }

        /// <summary>
        /// Read a program memory byte for the debugger, with no side effect (no P0 write, no bus trace).
        /// </summary>
        /// <param name="address">
        /// Program memory address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public override byte ReadByteForDebugger(uint address)
        {
            return _bus.PeekPhysical(address & 0xFFFF, CodeSpace);
        }

        /// <summary>
        /// Write a program memory byte for the debugger. A ROM range in the code space ignores it.
        /// </summary>
        /// <param name="address">
        /// Program memory address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public override void WriteByteForDebugger(uint address, byte value)
        {
            _bus.WritePhysical(address & 0xFFFF, CodeSpace, value);
        }

        /// <summary>
        /// Read a program memory byte the way the disassembler wants: no side effect.
        /// </summary>
        /// <param name="address">
        /// Program memory address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte PeekCode(uint address) => _bus.PeekPhysical(address & 0xFFFF, CodeSpace);

        /// <summary>
        /// Fetch the byte at PC from program memory and step PC.
        /// </summary>
        /// <returns>
        /// The byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte FetchCodeByte()
        {
            ref CpuStateMcs51 s = ref _regs.State;
            ushort pc = s.PC;
            s.PC = (ushort)(pc + 1);
            return ReadCode(pc);
        }

        /// <summary>
        /// Read program memory (fetch and MOVC). An external fetch writes FFh to the P0 latch.
        /// </summary>
        /// <param name="address">
        /// Program memory address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte ReadCode(ushort address)
        {
            if (ExternalAccessPinLow || address >= _internalRomSize) ExternalBusCycle();
            return _bus.ReadPhysical(address, CodeSpace);
        }

        /// <summary>
        /// Read external data memory (MOVX).
        /// </summary>
        /// <param name="address">
        /// The 16-bit address the pins carry.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        internal byte ReadExternalData(ushort address)
        {
            ExternalBusCycle();
            return _bus.ReadPhysical(address, ExternalDataSpace);
        }

        /// <summary>
        /// Write external data memory (MOVX).
        /// </summary>
        /// <param name="address">
        /// The 16-bit address the pins carry.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        internal void WriteExternalData(ushort address, byte value)
        {
            ExternalBusCycle();
            _bus.WritePhysical(address, ExternalDataSpace, value);
        }

        /// <summary>
        /// The side effect every access to external memory has: "During any access to external
        /// memory, the CPU writes 0FFH to the Port 0 latch" (page 3-9).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ExternalBusCycle()
        {
            if (_regs.State.P0 != 0xFF) WritePortLatch(0, 0xFF);
        }

        /// <summary>
        /// Tell the call-stack tracker about a call (ACALL, LCALL, interrupt LCALL).
        /// </summary>
        /// <param name="callerPc">
        /// Address of the call instruction (for an interrupt, the address it interrupted).
        /// </param>
        /// <param name="targetPc">
        /// Where the call goes.
        /// </param>
        /// <param name="returnPc">
        /// The return address it pushed.
        /// </param>
        internal void NotifyCall(uint callerPc, uint targetPc, uint returnPc)
        {
            ICallStackTracker? tracker = CallStack;
            if (tracker != null) tracker.OnCall(callerPc, targetPc, returnPc);
        }

        /// <summary>
        /// Tell the call-stack tracker about a return (RET, RETI).
        /// </summary>
        /// <param name="toPc">
        /// The address popped.
        /// </param>
        internal void NotifyReturn(uint toPc)
        {
            ICallStackTracker? tracker = CallStack;
            if (tracker != null) tracker.OnReturn(toPc);
        }

        /// <summary>
        /// Build the "not modeled" exception for the instruction now executing.
        /// </summary>
        /// <param name="what">
        /// What was reached.
        /// </param>
        /// <returns>
        /// The exception, for the caller to throw.
        /// </returns>
        internal Mcs51NotModeledException NotModeled(string what)
        {
            return new Mcs51NotModeledException(what, _regs.State.PrevPC);
        }
    }
}
