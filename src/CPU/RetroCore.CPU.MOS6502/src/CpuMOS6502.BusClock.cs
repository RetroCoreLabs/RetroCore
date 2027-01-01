//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// The bus-clocked way of running the NMOS 6502: every clock is one bus access, and the CPU reports
    /// each of them before it is made, so the rest of the machine is one clock further by then.
    /// </summary>
    /// <remarks>
    /// The normal <see cref="ExecuteOne"/> does all bus accesses of an instruction at once and
    /// hands back a cycle count, so a chip register is read or written up to six clocks early. That
    /// is not good enough where a program counts clocks against a chip, such as a raster split on a
    /// C64.
    ///
    /// The 6502 has no idle bus clocks: it reads or writes in every one ("MCS6500 Family Hardware
    /// Manual", appendix A, lists the address on the bus for each clock of each instruction). The
    /// accesses the instruction has no use for are done here too, because a chip register that
    /// changes when read sees them.
    ///
    /// The instruction handlers are shared with the normal path. Only the order of the bus accesses,
    /// the RDY pin and the moment the interrupt lines are looked at live here.
    ///
    /// The CPU knows nothing of the machine or its chips. It reports its clocks to an
    /// <see cref="ICpuAccessClock"/>, and it has a RDY pin (<see cref="SetReady"/>) that the board wires to
    /// whatever holds the CPU, as it wires the interrupt lines. A wait that comes as a level on a pin can be
    /// followed clock by clock, which the interrupt lines need: they are looked at in every clock of a wait.
    /// </remarks>
    public partial class CpuMOS6502
    {
        // The bus of the data accesses: Bus, or while a debugger watches one in front of it that reports them.
        // Instruction fetches, and the accesses an instruction has no use for, go to Bus.
        private ISystemBus _dataBus;

        // Null while the machine uses the normal, instruction-stepped path.
        private ICpuAccessClock? _busClock;

        // The RDY pin: low holds the CPU in a read clock.
        private bool _ready = true;

        // Clocks spent since the current ExecuteOne call began, with the ones lost to RDY.
        private int _clocksThisStep;

        // True when RDY held the latest read for at least one clock. A few undocumented opcodes come
        // out different then.
        internal bool LastReadWasHeld;

        // The access of the current clock, for a machine that needs to know what is on the bus.
        private uint _clockAddress;
        private bool _clockWrites;
        private byte _clockWriteValue;
        private byte _lastBusByte;

        // The interrupt lines are looked at in every clock, and an instruction acts on what they
        // were in the clock BEFORE its last one. "Now" is the latest clock, "before" the one ahead
        // of it.
        private bool _irqNow;
        private bool _irqBefore;
        private bool _nmiNow;
        private bool _nmiBefore;

        // The NMI input reacts to the edge: once seen it stays until taken, whatever the line does.
        private bool _nmiEdge;

        /// <summary>
        /// The bits the undocumented opcode ANE ($8B) mixes into the accumulator: A = (A | this) AND
        /// X AND operand. They differ from chip to chip, so the machine says which it wants.
        /// </summary>
        public byte AneConstant { get; set; } = 0xEE;

        /// <summary>
        /// Switches the CPU to bus-clocked execution.
        /// </summary>
        /// <param name="clock">
        /// Gets <see cref="ICpuAccessClock.BeforeAccess"/> with one clock before the bus access of each clock,
        /// and <see cref="ICpuAccessClock.AfterInstruction"/> with 0 when an instruction is finished. Clocks
        /// it answers with are added as clocks in which the CPU was held.
        /// </param>
        /// <remarks>
        /// The machine must not advance its devices by the value <see cref="ExecuteOne"/> returns
        /// any more: they have already been advanced. The IRQ flag of the CPU is then the level of
        /// the IRQ pin, so the machine sets it while any chip asserts the line and clears it when
        /// the last one lets go.
        /// </remarks>
        /// <exception cref="NotSupportedException">
        /// Thrown for the 65C02, whose unused bus accesses differ and are not covered here.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <see cref="AttachAccessClock"/> is in use.
        /// </exception>
        public void AttachBusClock(ICpuAccessClock clock)
        {
            if (_cpuLevel != CpuLevel6502.NMOS)
            {
                throw new NotSupportedException("Bus-clocked execution covers the NMOS 6502 only.");
            }
            if (_accessClock != null)
            {
                throw new InvalidOperationException("The CPU already reports its clocks (AttachAccessClock).");
            }
            _busClock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        /// <summary>
        /// Sets the level of the RDY pin. Low stops the CPU in its next read clock, and it repeats that
        /// clock until the pin is high; a write clock is not stopped (MCS6500 Hardware Manual, 1.4.1.2.6
        /// "Ready"). Used in bus-clocked execution only.
        /// </summary>
        /// <param name="high">True for high: the CPU runs.</param>
        public void SetReady(bool high) => _ready = high;

        /// <inheritdoc/>
        public override void RaiseInterrupt(IrqType type)
        {
            if (type == IrqType.NMI && !_regs.ReadIrqFlag(IrqType.NMI))
            {
                _nmiEdge = true;
            }
            base.RaiseInterrupt(type);
        }

        /// <summary>Reads a byte of the program for an instruction handler, in its own clock when bus-clocked.</summary>
        /// <param name="address">Address to read.</param>
        /// <returns>The byte read.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte ReadBus(uint address)
        {
            return _busClock == null ? Bus.ReadMemory(address) : ClockedRead(address);
        }

        /// <summary>Reads a byte of data for an instruction handler, in its own clock when bus-clocked.</summary>
        /// <param name="address">Address to read.</param>
        /// <returns>The byte read.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte ReadData(uint address)
        {
            return _busClock == null ? _dataBus.ReadMemory(address) : ClockedDataRead(address);
        }

        /// <summary>Writes memory for an instruction handler, in its own clock when bus-clocked.</summary>
        /// <param name="address">Address to write.</param>
        /// <param name="value">Byte to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteBus(uint address, byte value)
        {
            if (_busClock == null)
            {
                _dataBus.WriteMemory(address, value);
            }
            else
            {
                ClockedWrite(address, value);
            }
        }

        /// <summary>
        /// Writes the byte an instruction like INC has read back to where it came from, in its own clock when
        /// bus-clocked.
        /// </summary>
        /// <remarks>
        /// A chip register sees this write, but it is not what the program writes, so a data breakpoint does not.
        /// </remarks>
        /// <param name="address">Address to write.</param>
        /// <param name="value">The byte read there.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteBackOldValue(uint address, byte value)
        {
            if (_busClock == null)
            {
                Bus.WriteMemory(address, value);
            }
            else
            {
                ClockedWriteBack(address, value);
            }
        }

        // A read of the program's bytes, or one the instruction has no use for.
        private byte ClockedRead(uint address)
        {
            ClockTheRead(address);
            return _lastBusByte = Bus.ReadMemory(address);
        }

        private byte ClockedDataRead(uint address)
        {
            ClockTheRead(address);
            return _lastBusByte = _dataBus.ReadMemory(address);
        }

        // RDY low stops the CPU in a read clock only; the read is done again until RDY is high
        // (MCS6500 Hardware Manual, 1.4.1.2.6 "Ready").
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ClockTheRead(uint address)
        {
            _clockAddress = address;
            _clockWrites = false;
            LastReadWasHeld = false;
            ICpuAccessClock clock = _busClock!;
            int waited = clock.BeforeAccess(1, address, false);
            while (!_ready)
            {
                LastReadWasHeld = true;
                _clocksThisStep++;
                SampleInterrupts();
                waited += clock.BeforeAccess(1, address, false);
            }
            _clocksThisStep += 1 + waited;
            SampleInterrupts();
        }

        private void ClockedWrite(uint address, byte value)
        {
            ClockTheWrite(address, value);
            _dataBus.WriteMemory(address, value);
        }

        private void ClockedWriteBack(uint address, byte value)
        {
            ClockTheWrite(address, value);
            Bus.WriteMemory(address, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ClockTheWrite(uint address, byte value)
        {
            _clockAddress = address;
            _clockWrites = true;
            _clockWriteValue = value;
            _clocksThisStep += 1 + _busClock!.BeforeAccess(1, address, true);
            SampleInterrupts();
            _lastBusByte = value;
        }

        // A clock with nothing on the bus that the machine could notice (halted CPU, host trap).
        private void IdleClock()
        {
            _clocksThisStep += 1 + _busClock!.BeforeAccess(1, _clockAddress, _clockWrites);
            SampleInterrupts();
        }

        // Runs before the access of its clock: an access that makes a chip let go of its line is too
        // late to hide the interrupt from that clock. Measured on real chips, see the tables of the
        // cia-int and irq-ack-vicii programs of the C64 test collection.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SampleInterrupts()
        {
            _irqBefore = _irqNow;
            _irqNow = !_regs.State.I && _regs.ReadIrqFlag(IrqType.IRQ);
            _nmiBefore = _nmiNow;
            _nmiNow = _nmiEdge;
        }

        /// <summary>
        /// The byte the access of the current clock has on the data bus: the data pins, for a chip that
        /// looks at them in its own clock, which runs before the access itself. It reads without
        /// side effects.
        /// </summary>
        /// <returns>The byte written, or the byte at the address being read.</returns>
        public byte PeekDataBus()
        {
            return _clockWrites ? _clockWriteValue : Bus.ReadMemory(_clockAddress, ReadFlags.Debugger);
        }

        /// <summary>
        /// The address of the access of the current clock: the address pins, while that clock is reported.
        /// </summary>
        public uint BusAddress => _clockAddress;

        /// <summary>
        /// Whether the access of the current clock is a write: the R/W pin, while that clock is reported.
        /// </summary>
        public bool IsBusWrite => _clockWrites;

        /// <summary>
        /// The byte the last finished access had on the data bus, in bus-clocked execution. It is what a read
        /// of an address with no chip finds: the lines hold their level until something drives them.
        /// </summary>
        public byte LastBusByte => _lastBusByte;

        /// <summary>
        /// The instruction at the program counter. Reads without side effects; an interrupt that is waiting
        /// is not looked at.
        /// </summary>
        public MOS6502Instruction NextInstruction => _inst.Lookup(Bus.ReadMemory(_regs.State.PC, ReadFlags.Debugger))!;

        private byte ClockedFetch()
        {
            byte value = ClockedRead(_regs.State.PC);
            _regs.State.PC = (ushort)(_regs.State.PC + 1);
            return value;
        }

        private void ResetBusClock()
        {
            _irqNow = false;
            _irqBefore = false;
            _nmiNow = false;
            _nmiBefore = false;
            _nmiEdge = false;
        }

        // One instruction or one interrupt entry, with every bus access in its own clock.
        private int ExecuteOneClocked()
        {
            int clocks = RunOneClocked();
            // Every clock was reported before its access, so none is left.
            _busClock!.AfterInstruction(0);
            return clocks;
        }

        private int RunOneClocked()
        {
            _clocksThisStep = 0;

            if ((_regs.State.stopMode & (StopMode.STOP | StopMode.HALT | StopMode.CRASHED)) != 0)
            {
                IdleClock();
                return _clocksThisStep;
            }

            if (_regs.ReadIrqFlag(IrqType.RESET))
            {
                int resetClocks = _inst.CheckAndServiceInterrupt();
                for (int i = 0; i < resetClocks; i++)
                {
                    IdleClock();
                }
                AccountInstruction(_clocksThisStep);
                return _clocksThisStep;
            }

            if (_nmiBefore || _irqBefore)
            {
                ClockedRead(_regs.State.PC);
                ClockedRead(_regs.State.PC);
                EnterInterrupt(isBreak: false);
                AccountInstruction(_clocksThisStep);
                return _clocksThisStep;
            }

            uint currentPc = _regs.State.PC;
            if (_pcTrapMap != null && _pcTrapMap[(int)currentPc]
                && _pcTraps![(ushort)currentPc]())
            {
                IdleClock();
                IdleClock();
                AccountInstruction(_clocksThisStep);
                return _clocksThisStep;
            }

            byte opcode = ClockedFetch();
            // Every opcode of the NMOS table is filled in, the undocumented ones included.
            MOS6502Instruction instr = _inst.Lookup(opcode)!;
            _regs.CurrentInstruction = instr;

            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent(currentPc, opcode, 1, instr.Flags, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            RunClocked(instr, opcode);

            if (trace)
            {
                TraceInstruction(in evt, CpuTraceStage.AfterExecution);
            }

            _regs.State.Cycles = _clocksThisStep;
            AccountInstruction(_clocksThisStep);
            _regs.State.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return _clocksThisStep;
        }

        // The bus accesses after the opcode fetch, in the order of appendix A of the MCS6500
        // Hardware Manual.
        private void RunClocked(MOS6502Instruction instr, byte opcode)
        {
            byte low;
            byte pointer;
            ushort address;
            ushort indexed;

            switch (instr.AddressingMode)
            {
                case AddressingMode.Implicit:
                case AddressingMode.Accumulator:
                    RunClockedImplied(instr, opcode);
                    return;

                case AddressingMode.Immediate:
                    _regs.AddressAbsolute = (ushort)_regs.State.PC;
                    _regs.FetchedValue = ClockedFetch();
                    instr.Execute!.Invoke();
                    return;

                case AddressingMode.Relative:
                    RunClockedBranch(instr);
                    return;

                case AddressingMode.ZeroPage:
                    RunClockedOperand(instr, ClockedFetch());
                    return;

                case AddressingMode.ZeroPageX:
                case AddressingMode.ZeroPageY:
                    pointer = ClockedFetch();
                    ClockedRead(pointer);   // read while the index is added
                    RunClockedOperand(instr, (byte)(pointer
                        + (instr.AddressingMode == AddressingMode.ZeroPageX ? _regs.State.X : _regs.State.Y)));
                    return;

                case AddressingMode.Absolute:
                    low = ClockedFetch();
                    if (opcode == 0x20)
                    {
                        // JSR reads the high byte last, after the pushes; the handler does that.
                        ClockedRead(StackAddress);
                        _regs.State.PC = (ushort)(_regs.State.PC + 1);
                        _regs.AddressAbsolute = low;
                        instr.Execute!.Invoke();
                        return;
                    }
                    address = (ushort)(low | (ClockedFetch() << 8));
                    if (opcode == 0x4C)
                    {
                        _regs.AddressAbsolute = address;   // JMP
                        instr.Execute!.Invoke();
                        return;
                    }
                    RunClockedOperand(instr, address);
                    return;

                case AddressingMode.AbsoluteX:
                case AddressingMode.AbsoluteY:
                    low = ClockedFetch();
                    address = (ushort)(low | (ClockedFetch() << 8));
                    indexed = (ushort)(address
                        + (instr.AddressingMode == AddressingMode.AbsoluteX ? _regs.State.X : _regs.State.Y));
                    ReadBeforeCarry(instr, address, indexed);
                    RunClockedOperand(instr, indexed);
                    return;

                case AddressingMode.Indirect:
                    low = ClockedFetch();
                    address = (ushort)(low | (ClockedFetch() << 8));
                    low = ClockedDataRead(address);
                    // The pointer's high byte comes from the same page: there is no carry.
                    _regs.AddressAbsolute = (ushort)(low
                        | (ClockedDataRead((uint)((address & 0xFF00) | ((address + 1) & 0x00FF))) << 8));
                    instr.Execute!.Invoke();
                    return;

                case AddressingMode.IndirectX:
                    pointer = ClockedFetch();
                    ClockedRead(pointer);
                    pointer = (byte)(pointer + _regs.State.X);
                    low = ClockedDataRead(pointer);
                    RunClockedOperand(instr, (ushort)(low | (ClockedDataRead((byte)(pointer + 1)) << 8)));
                    return;

                case AddressingMode.IndirectY:
                    pointer = ClockedFetch();
                    low = ClockedDataRead(pointer);
                    address = (ushort)(low | (ClockedDataRead((byte)(pointer + 1)) << 8));
                    indexed = (ushort)(address + _regs.State.Y);
                    ReadBeforeCarry(instr, address, indexed);
                    RunClockedOperand(instr, indexed);
                    return;
            }
        }

        private uint StackAddress => (uint)(0x0100 | _regs.State.SP);

        // An indexed address is put on the bus before the carry into its high byte is added. A read
        // whose address needed no carry already has its data; everything else spends the clock.
        private void ReadBeforeCarry(MOS6502Instruction instr, ushort address, ushort indexed)
        {
            if (instr.WritesMemoryOperand || (address & 0xFF00) != (indexed & 0xFF00))
            {
                ClockedRead((uint)((address & 0xFF00) | (indexed & 0x00FF)));
            }
        }

        private void RunClockedOperand(MOS6502Instruction instr, ushort address)
        {
            _regs.AddressAbsolute = address;
            if (instr.IsReadModifyWrite || !instr.WritesMemoryOperand)
            {
                _regs.FetchedValue = ClockedDataRead(address);
            }
            // The handler's writes go through WriteBus, one clock each. A read-modify-write does
            // two: the value read is written back while the new one is worked out.
            instr.Execute!.Invoke();
        }

        private void RunClockedImplied(MOS6502Instruction instr, byte opcode)
        {
            if (opcode == 0x00)
            {
                ClockedFetch();   // BRK skips the byte after it
                EnterInterrupt(isBreak: true);
                return;
            }

            // The I flag changes at the start of the second clock, too late for the interrupt lines
            // to be looked at with the new value - unless RDY holds that clock. Then a CLI is felt at
            // once, and the held clocks of a SEI find the interrupt already shut out. Measured on
            // a real C64: programs 6 and 7 of the irqdma folder of the test collection.
            bool irqBeforeSei = _irqNow;
            if (opcode == 0x58)
            {
                _regs.State.I = false;
            }
            ClockedRead(_regs.State.PC);   // the byte after a one-byte instruction, not used
            if (opcode == 0x78)
            {
                _irqBefore = irqBeforeSei;
            }
            _regs.FetchedValue = instr.AddressingMode == AddressingMode.Accumulator ? _regs.State.A : (byte)0;
            switch (opcode)
            {
                case 0x28:   // PLP
                case 0x40:   // RTI
                case 0x60:   // RTS
                case 0x68:   // PLA
                    ClockedRead(StackAddress);   // read while the stack pointer is increased
                    break;
            }
            instr.Execute!.Invoke();
            if (opcode == 0x60)
            {
                ClockedRead((ushort)(_regs.State.PC - 1));   // RTS: read while PC is increased
            }
        }

        private void RunClockedBranch(MOS6502Instruction instr)
        {
            _regs.AddressRelative = (ushort)(sbyte)ClockedFetch();
            ushort next = (ushort)_regs.State.PC;
            instr.Execute!.Invoke();
            if (!BranchTaken)
            {
                return;
            }

            // A taken branch looks at the interrupt lines in its first clock, not in its second, so
            // an interrupt that came in the second clock waits for one more instruction unless the
            // branch crosses a page. Clocks in which RDY holds the third one do not count either
            // (measured on a real C64: program 5 of the irqdma folder of the test collection).
            bool irqInTime = _irqBefore;
            bool nmiInTime = _nmiBefore;
            ClockedRead(next);
            _irqBefore = irqInTime;
            _nmiBefore = nmiInTime;

            ushort target = (ushort)_regs.State.PC;
            if ((next & 0xFF00) != (target & 0xFF00))
            {
                ClockedRead((uint)((next & 0xFF00) | (target & 0x00FF)));
            }
        }

        // The last five clocks shared by BRK, IRQ and NMI: three pushes and the vector. Which vector
        // is used is decided after the pushes, so an NMI that arrives in time takes over a BRK or an
        // IRQ that has already begun.
        private void EnterInterrupt(bool isBreak)
        {
            uint returnPc = _regs.State.PC;
            _inst.Push16((ushort)returnPc);
            bool nmi = _nmiEdge;

            bool savedB = _regs.State.B;
            _regs.State.B = isBreak;
            _inst.Push(_regs.GetStatusRegister());
            _regs.State.B = isBreak && savedB;
            _regs.State.I = true;

            uint vector = nmi ? MOS6502Instructionset.VECTOR_NMI : MOS6502Instructionset.VECTOR_IRQ;
            if (nmi)
            {
                _nmiEdge = false;
            }
            byte low = ClockedDataRead(vector);
            uint target = (uint)(low | (ClockedDataRead(vector + 1) << 8));
            _regs.State.PC = (ushort)target;

            // The first instruction of a handler always runs: the lines are looked at again from its
            // first clock on.
            _irqNow = false;
            _irqBefore = false;
            _nmiNow = false;
            _nmiBefore = false;
            CallStack?.OnCall(callerPc: returnPc, targetPc: target, returnPc: returnPc);
        }
    }
}
