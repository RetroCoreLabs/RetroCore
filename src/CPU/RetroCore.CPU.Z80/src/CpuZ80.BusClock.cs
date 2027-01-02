//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// The Z80 that tells a machine of every bus cycle before it begins, so hardware that holds the processor back
    /// can do so at the T-state where the real one is held.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The normal <see cref="ExecuteOne"/> does all bus accesses of an instruction at once and hands back a count of
    /// T-states. That is not enough where the hardware stops the clock of the processor in the middle of an
    /// instruction, as the ULA of a ZX Spectrum does: every later access of the instruction is then late, and the
    /// hardware has to see it at its true time.
    /// </para>
    /// <para>
    /// With an <see cref="IZ80BusClock"/> attached, the instruction is run cycle by cycle in the order of the real
    /// processor: each opcode fetch with its refresh part, each memory read and write, each T-state of a port cycle,
    /// the interrupt acknowledge, and each T-state in which the processor only works inside. The clock is told before
    /// each of them and answers with the T-states to wait. Nothing is taken from a table of instruction lengths here:
    /// the length of an instruction is the sum of the cycles that were run and of the waits.
    /// </para>
    /// <para>
    /// The instruction handlers are shared with the normal path. They move their data through a
    /// <see cref="Z80ClockedBus"/>, and they name their internal T-states in both paths; without a clock that is one
    /// test of a field.
    /// </para>
    /// <para>
    /// Lengths and order of the cycles: Zilog, "Z80 CPU User Manual", UM008011-0816, the "M Cycles / T States" line of
    /// each instruction (p. 70 to 313) and "Timing" (p. 7 to 15). Zilog gives the length of each machine cycle but not
    /// the address that stands on the bus in the T-states without a data move. Those are from Sinclair Wiki,
    /// "Contended memory", section "Instruction breakdown",
    /// https://sinclair.wiki.zxnet.co.uk/wiki/Contended_memory, where they were found by measuring the waits of a ZX
    /// Spectrum.
    /// </para>
    /// </remarks>
    public partial class CpuZ80
    {
        private const int FetchTStates = 2;
        private const int RefreshTStates = 2;
        private const int AcknowledgeTStates = 4;
        private const int MemoryReadTStates = 3;

        // Null while the machine uses the normal path.
        private IZ80BusClock? _busClock;

        // The bus of the data accesses without the clock: Bus, or while a debugger watches one in front of it.
        private ISystemBus _dataBus;

        // T-states of the instruction that is running, as far as its cycles have begun, with the waits.
        private int _tStates;

        // The last of them, which the clock has not been told of yet.
        private int _unreported;

        /// <inheritdoc/>
        protected override bool HasAccessClock => _busClock != null;

        /// <summary>
        /// Gets the address that stands on the bus in the refresh part of an opcode fetch and in the internal T-states
        /// right after it: I in the high byte, R in the low one.
        /// </summary>
        /// <remarks>
        /// Zilog p. 8: "the lower seven bits of the address bus contain a memory refresh address"; p. 3 for I in the
        /// upper byte. What bit 7 of the address bus carries is not said there; here it is bit 7 of R.
        /// </remarks>
        private ushort RefreshAddress => (ushort)((_regs.State.I << 8) | _regs.State.R);

        /// <summary>
        /// Makes the CPU tell a clock of every bus cycle before it begins, and wait as the clock says.
        /// </summary>
        /// <remarks>
        /// Only while the CPU stands still. The machine must then no longer move its chips by the value
        /// <see cref="ExecuteOne"/> returns: the clock has already had every T-state of it.
        /// </remarks>
        /// <param name="clock">
        /// Receives the cycles, or null to go back to the normal path.
        /// </param>
        public void AttachBusClock(IZ80BusClock? clock)
        {
            _busClock = clock;
            _inst.IsClocked = clock != null;
            UseDataBus();
        }

        // Puts the clocked bus in front of the data bus while a clock is attached.
        private void UseDataBus()
        {
            _inst.DataBus = _busClock == null ? _dataBus : new Z80ClockedBus(this, _dataBus);
        }

        /// <summary>
        /// Tells the clock that a cycle, or a part of one, begins, and counts its T-states and the wait.
        /// </summary>
        /// <param name="cycle">
        /// What begins.
        /// </param>
        /// <param name="address">
        /// The address on the bus.
        /// </param>
        /// <param name="tStates">
        /// Its length without a wait.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void StartCycle(Z80BusCycle cycle, ushort address, int tStates)
        {
            int wait = _busClock!.BeforeCycle(cycle, address, _unreported);
            _tStates += wait + tStates;
            _unreported = tStates;
        }

        /// <summary>
        /// Lets all T-states of the cycle that has begun pass.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void PassAll()
        {
            _busClock!.Pass(_unreported);
            _unreported = 0;
        }

        /// <summary>
        /// Lets the T-states of the cycle that has begun pass, but for the last ones.
        /// </summary>
        /// <param name="left">
        /// T-states of the cycle that come after the data move.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void PassAllBut(int left)
        {
            _busClock!.Pass(_unreported - left);
            _unreported = left;
        }

        /// <summary>
        /// Runs T-states in which the processor moves no data. Each one is told by itself, because hardware that stops
        /// the clock can stop it in any of them.
        /// </summary>
        /// <param name="address">
        /// The address that stands on the bus meanwhile.
        /// </param>
        /// <param name="tStates">
        /// How many.
        /// </param>
        internal void InternalTStates(ushort address, int tStates)
        {
            for (int i = 0; i < tStates; i++)
            {
                StartCycle(Z80BusCycle.Internal, address, 1);
            }
        }

        /// <summary>
        /// Reads a byte of the instruction for a handler that takes one itself, in a memory read cycle of its own
        /// when a clock is attached.
        /// </summary>
        /// <param name="address">
        /// Address of the byte.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte ReadProgramByte(uint address)
        {
            return _busClock == null ? Bus.ReadMemory(address) : ReadProgramByteClocked(address);
        }

        // A memory read cycle for a byte of the instruction that is not an opcode.
        private byte ReadProgramByteClocked(uint address)
        {
            StartCycle(Z80BusCycle.MemoryRead, (ushort)address, MemoryReadTStates);
            PassAll();
            return Bus.ReadMemory(address);
        }

        // An opcode fetch, M1: the byte is taken at the end of T2, then I and R stand on the bus for two T-states,
        // and R counts one up ("incremented after each instruction fetch", Zilog p. 3).
        private byte FetchOpcodeClocked(uint address)
        {
            StartCycle(Z80BusCycle.OpcodeFetch, (ushort)address, FetchTStates);
            PassAll();
            byte opcode = Bus.ReadMemory(address);
            StartCycle(Z80BusCycle.Refresh, RefreshAddress, RefreshTStates);
            CountRefresh(1);
            return opcode;
        }

        // The start of the cycle that accepts a maskable interrupt: T1, T2 and two wait states with the program
        // counter on the bus (Zilog p. 12 and figure 9). The device gives its byte after them.
        private void StartAcknowledgeClocked()
        {
            StartCycle(Z80BusCycle.InterruptAcknowledge, _regs.State.PC, AcknowledgeTStates);
            PassAll();
        }

        // The refresh part of the same cycle.
        private void EndAcknowledgeClocked()
        {
            StartCycle(Z80BusCycle.Refresh, RefreshAddress, RefreshTStates);
            CountRefresh(1);
        }

        // ExecuteOne with a clock attached. Same steps, but every cycle is run and told in its own time.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ExecuteOneClocked()
        {
            if (CheckBreakpointAndHaltIfHit()) return 0;

            _tStates = 0;
            _unreported = 0;

            // As in ExecuteOne: the interrupt lines count between two instructions.
            bool intHeld = _regs.State.IntHeldForOneInstruction;
            _regs.State.IntHeldForOneInstruction = false;
            if (_regs.State.NmiPending
                || ((_regs.State.IntPending || _regs.State.IntLineActive) && _regs.State.IFF1 && !intHeld))
            {
                _regs.State.Cycles = 0;
                CheckForInterrupt();
                return EndClocked();
            }

            uint currentPc = _regs.State.PC;
            Z80FetchedInstruction fetched = FetchInstructionClocked(currentPc);
            if (fetched.IsLostPrefix)
            {
                // Only the first prefix is used up, in its own fetch. The next one starts the instruction, and no
                // maskable interrupt comes between the two.
                _regs.State.PC = (ushort)((currentPc + 1) & AddressMask);
                _regs.State.IntHeldForOneInstruction = true;
                return EndClocked();
            }
            if (fetched.instruction == null)
            {
                // As in ExecuteOne. The T-states are those of the fetches that were done: two for an unknown ED
                // opcode, one else.
                int advance = 1;
                if (fetched.InstructionSize >= 2)
                {
                    advance = fetched.InstructionSize;
                }
                else
                {
                    Logger.Log($"[CPU Z80] Unimplemented opcode at {currentPc:X4} — treated as NOP", Logger.LogLevel.Error);
                }
                _regs.State.PC = (ushort)((currentPc + advance) & AddressMask);
                return EndClocked();
            }

            _regs.fetchedInstructionRef = fetched;
            Z80Instruction inst = fetched.Instruction!;

            // The handlers write the length of a taken jump or a repeat here. With a clock it is not used: the cycles
            // they run are counted.
            _regs.State.Cycles = inst.Cycles;

            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent(currentPc, fetched.OpCode, fetched.InstructionSize, inst.Flags, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            _regs.State.PC = (ushort)((currentPc + fetched.InstructionSize) & AddressMask);
            inst.Execute!.Invoke();

            if (trace)
            {
                TraceInstruction(in evt, CpuTraceStage.AfterExecution);
            }

            int cycles = EndClocked();
            _regs.State.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return cycles;
        }

        // Lets the rest of the last cycle pass and books the instruction.
        private int EndClocked()
        {
            _busClock!.EndInstruction(_unreported);
            _unreported = 0;
            _regs.State.Cycles = _tStates;
            AccountInstruction(_tStates);
            return _tStates;
        }

        // FetchInstruction with a clock attached: the same decoding, each byte in its own cycle.
        private Z80FetchedInstruction FetchInstructionClocked(uint address)
        {
            Z80FetchedInstruction di = _pooledFetched;
            di.Clear();
            di.StartAddress = address;

            byte first = FetchOpcodeClocked(address);
            di.InstructionSize = 1;

            switch (first)
            {
                case 0xCB:
                    di.HasPrefix = true;
                    di.OpCode = FetchOpcodeClocked(address + 1);
                    di.InstructionSize = 2;
                    di.instruction = _inst.CbTable[di.OpCode];
                    break;
                case 0xDD:
                    FetchDdOrFdClocked(di, address, isDD: true);
                    break;
                case 0xED:
                    di.HasPrefix = true;
                    di.OpCode = FetchOpcodeClocked(address + 1);
                    di.InstructionSize = 2;
                    di.instruction = _inst.EdTable[di.OpCode];
                    if (di.instruction != null) FetchOperandClocked(di, address);
                    break;
                case 0xFD:
                    FetchDdOrFdClocked(di, address, isDD: false);
                    break;
                default:
                    di.OpCode = first;
                    di.instruction = _inst.RootTable[first];
                    FetchOperandClocked(di, address);
                    break;
            }

            if (di.instruction == null && !di.IsLostPrefix)
            {
                Logger.Log($"[CPU Z80] Invalid opcode at {address:X4}, first byte = {first:X2}", Logger.LogLevel.Error);
            }

            return di;
        }

        // FetchDdOrFd with a clock attached.
        private void FetchDdOrFdClocked(Z80FetchedInstruction di, uint address, bool isDD)
        {
            di.HasPrefix = true;

            // A look at the next byte without a cycle, only to see whether this prefix is lost. If it is, the byte
            // belongs to the next instruction, which fetches it in its own cycle. If not, the fetch that follows
            // here reads it in its cycle.
            byte next = Bus.ReadMemory(address + 1);
            if (next == 0xDD || next == 0xFD || next == 0xED)
            {
                di.OpCode = isDD ? (ushort)0xDD : (ushort)0xFD;
                di.InstructionSize = 1;
                di.IsPrefixFallback = true;
                di.IsLostPrefix = true;
                return;
            }

            byte op2 = FetchOpcodeClocked(address + 1);
            di.InstructionSize = 2;

            if (op2 == 0xCB)
            {
                // The displacement and the opcode come in two memory read cycles, and the second one is two
                // T-states longer: Zilog gives (4, 4, 3, 5, ...) for RLC (IX+d), p. 217. The address in those two
                // T-states is that of the opcode byte (Sinclair Wiki, "Contended memory": pc+3:3, pc+3:1 x 2).
                di.DisplacementOperand = (sbyte)ReadProgramByteClocked(address + 2);
                byte op4 = ReadProgramByteClocked(address + 3);
                InternalTStates((ushort)(address + 3), 2);
                di.InstructionSize = 4;
                di.OpCode = op4;
                di.instruction = isDD ? _inst.DdcbTable[op4] : _inst.FdcbTable[op4];
                return;
            }

            di.OpCode = op2;
            Z80Instruction?[] primaryTable = isDD ? _inst.DdTable : _inst.FdTable;
            Z80Instruction? inst = primaryTable[op2];
            if (inst == null)
            {
                // The prefix did nothing but take its fetch; the byte after it runs from the root table.
                inst = _inst.RootTable[op2];
                di.IsPrefixFallback = true;
            }

            di.instruction = inst;
            FetchOperandClocked(di, address);
        }

        // FetchOperandAfterOpcode with a clock attached. First the T-states that make the opcode fetch of some
        // instructions longer, then the operand bytes, each in a memory read cycle, the low byte of a word first.
        private void FetchOperandClocked(Z80FetchedInstruction di, uint address)
        {
            Z80Instruction? inst = di.Instruction;
            if (inst == null) return;

            if (inst.IdleAfterFetch != 0) InternalTStates(RefreshAddress, inst.IdleAfterFetch);

            switch (inst.OperandKind)
            {
                case Z80OperandKind.None:
                    break;

                case Z80OperandKind.Immediate8:
                    di.OperandData = ReadProgramByteClocked(address + di.InstructionSize);
                    di.InstructionSize++;
                    break;

                case Z80OperandKind.Relative8:
                    sbyte rel = (sbyte)ReadProgramByteClocked(address + di.InstructionSize);
                    di.OperandData = (ushort)(byte)rel;
                    di.EffectiveAddress = (int)(ushort)((address + di.InstructionSize + 1) + rel);
                    di.IsEffectiveAddressCalculated = true;
                    di.InstructionSize++;
                    break;

                case Z80OperandKind.Displacement8:
                    di.DisplacementOperand = (sbyte)ReadProgramByteClocked(address + di.InstructionSize);
                    di.InstructionSize++;
                    break;

                case Z80OperandKind.Immediate16:
                    di.OperandData = ReadProgramWordClocked(address + di.InstructionSize);
                    di.InstructionSize += 2;
                    break;

                case Z80OperandKind.Address16:
                    di.OperandData = ReadProgramWordClocked(address + di.InstructionSize);
                    di.EffectiveAddress = di.OperandData;
                    di.IsEffectiveAddressCalculated = true;
                    di.InstructionSize += 2;
                    break;
            }
        }

        private ushort ReadProgramWordClocked(uint address)
        {
            byte low = ReadProgramByteClocked(address);
            return (ushort)(low | (ReadProgramByteClocked(address + 1) << 8));
        }
    }
}
