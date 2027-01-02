//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base.Cassette
{
    /// <summary>
    /// Quick load for <c>.cas</c> tapes on the Dragon and the Color Computer: does four tape routines of the BASIC ROM
    /// in one step each, against the same tape signal, without spending the machine time of their loops.
    /// </summary>
    /// <remarks>
    /// <para><b>What is done in one step</b></para>
    /// The routines and their listings are described in <see cref="CasRomRoutines"/>:
    ///  - The read of one bit.
    ///  - The read of one byte: eight bit reads and the instructions around them.
    ///  - The wait after the motor is switched on: the count is read from the direct page, never written.
    ///  - The search for the leader.
    /// <para><b>How</b></para>
    /// Each step carries out what the instructions of the routine do, in their order: the same reads of PIA1 port A
    /// (<c>$FF20</c>, bit 0 is the tape input) through the bus, the same reads and writes of the bytes in the direct
    /// page, the same return addresses on the stack, and the registers and condition codes the routine leaves. Two
    /// writes are left out because a later write of the same routine replaces them: the period counter is written
    /// once at the end of each wait and not at every count, and a return address that is pushed again and again with
    /// the same value is written once.
    ///
    /// The machine time of the instructions is not spent, which is the point. The tape moves with machine time, so
    /// the tape is moved on by the cycles each instruction takes (<see cref="CasTape.SkipAhead"/>) before each read
    /// of the input: the reads then fall on the same places of the tape as under the ROM. The cycle counts are from
    /// the instruction tables of the MC6809 data sheet (Motorola, MC6809, 1983): BSR 7, RTS 5, a short branch 3,
    /// LBRA 5; with a direct address CLR, TST, INC and DEC 6, LDA, LDB, STA and CMPB 4, LDX 5; LDB extended 5; LDA,
    /// CMPA, ADDA and SUBA immediate 2; RORA, RORB and DECB 2; LEAX -1,X 5 (4 and 1 for the offset).
    /// <para><b>When</b></para>
    /// Only when the tape plays (a tape that stands still never gives the level a routine waits for) and IRQ and FIRQ
    /// are masked, as every caller in the ROM has them; otherwise an interrupt could land between two reads, and the
    /// ROM runs the routine itself. A ROM whose bytes are not the bytes of the listing has no description, so nothing
    /// is done for it.
    /// <para><b>Debugging</b></para>
    /// While the debugger has a breakpoint or a register watch, or a tracer is switched on, nothing is stepped over:
    /// the ROM runs every instruction, so a breakpoint inside a routine stops the machine and a trace shows each
    /// instruction. A single step with no breakpoint set passes over a whole routine.
    /// <para><b>A tape that ends inside a routine</b></para>
    /// The tape is asked after every read of the input whether it still plays. When it does not, the step ends where
    /// the routine stands: the program counter is inside the ROM routine, the stack and the registers are as the
    /// instructions up to there leave them, and the ROM goes on by itself. Nothing waits for a signal that cannot
    /// come.
    /// </remarks>
    public sealed class CasRomQuickLoader
    {
        /// <summary>
        /// The name of the machine option that switches quick load.
        /// </summary>
        public const string OptionName = "quick-load";

        /// <summary>
        /// The text of the machine option, the same on every machine that has it.
        /// </summary>
        public const string OptionDescription =
            "Quick load of .cas tapes: the ROM's waiting for the tape motor, its search for the leader and its reading of bits and bytes are done in one step each, so a tape loads far faster than real speed. The program still gets every byte from the tape signal. A program with its own tape routines loads at real speed. Off by default.";

        // PIA1 data register A; bit 0 is the cassette input.
        private const uint Pia1DataA = 0xFF20;

        // CPU cycles, from the MC6809 data sheet (see the class remarks).
        private const int CyclesBsr = 7;
        private const int CyclesRts = 5;
        private const int CyclesBranch = 3;
        private const int CyclesLongBranch = 5;
        private const int CyclesModifyDirect = 6;
        private const int CyclesLoadDirect = 4;
        private const int CyclesLoadWordDirect = 5;
        private const int CyclesImmediate = 2;
        private const int CyclesInherent = 2;

        // One turn of the delay loop: LEAX -1,X (5) and BNE (3).
        private const int CyclesDelayTurn = 5 + CyclesBranch;

        // BSR to the read routine and its INC of the period counter, up to the LDB $FF20 that reads the input.
        private const int CyclesToRead = CyclesBsr + CyclesModifyDirect;

        // LDB $FF20 (5) ; RORB ; RTS ; BCC or BCS.
        private const int CyclesFromRead = 5 + CyclesInherent + CyclesRts + CyclesBranch;

        // MC6809 condition code bits.
        private const byte CcCarry = 0x01;
        private const byte CcOverflow = 0x02;
        private const byte CcZero = 0x04;
        private const byte CcNegative = 0x08;
        private const byte CcIrqMask = 0x10;
        private const byte CcHalfCarry = 0x20;
        private const byte CcFirqMask = 0x40;
        private const byte CcResult = CcNegative | CcZero | CcOverflow | CcCarry;

        private readonly CasTape _cassette;
        private readonly ISystemBus _bus;
        private readonly CpuBase _processor;

        private CasRomRoutines? _routines;

        // The addresses from _low to _low + _span hold the four entries. With no routines nothing lies in the range.
        private int _low = int.MaxValue;
        private uint _span;

        private CasRomSteps _steps = CasRomSteps.All;
        private bool _checkMemory;

        // Cycles of instructions done since the tape was last moved on.
        private int _pending;

        // The period counter while a step works.
        private int _timer;

        /// <summary>
        /// Creates the quick loader for one machine.
        /// </summary>
        /// <param name="cassette">
        /// The machine's tape recorder.
        /// </param>
        /// <param name="bus">
        /// The machine's bus: every read and write of a step goes through it, as the CPU's do.
        /// </param>
        /// <param name="processor">
        /// The machine's CPU, asked whether a debugger or a tracer looks at every instruction.
        /// </param>
        public CasRomQuickLoader(CasTape cassette, ISystemBus bus, CpuBase processor)
        {
            System.ArgumentNullException.ThrowIfNull(cassette);
            System.ArgumentNullException.ThrowIfNull(bus);
            System.ArgumentNullException.ThrowIfNull(processor);
            _cassette = cassette;
            _bus = bus;
            _processor = processor;
        }

        /// <summary>
        /// The routines of the BASIC ROM the CPU sees now, or null when there are none to step over.
        /// </summary>
        /// <remarks>
        /// A machine with more than one ROM, or with a map without ROM, sets this each time the map changes.
        /// </remarks>
        public CasRomRoutines? Routines
        {
            get => _routines;
            set
            {
                _routines = value;
                if (value == null)
                {
                    _low = int.MaxValue;
                    _span = 0;
                    return;
                }

                int low = value.BitIn;
                int high = value.BitIn;
                Widen(value.ByteIn, ref low, ref high);
                Widen(value.MotorDelay, ref low, ref high);
                Widen(value.LeaderSearch, ref low, ref high);
                _low = low;
                _span = (uint)(high - low);
            }
        }

        /// <summary>
        /// The step-overs in use; all four unless changed. The tests measure what each one gains.
        /// </summary>
        public CasRomSteps Steps
        {
            get => _steps;
            set => _steps = value;
        }

        /// <summary>
        /// True when the routines may run from RAM: the bytes of a routine are then compared with memory each time,
        /// before it is stepped over (<see cref="CasRomRoutines.IsInMemory"/>).
        /// </summary>
        public bool CheckMemory
        {
            get => _checkMemory;
            set => _checkMemory = value;
        }

        /// <summary>
        /// Reads the <c>--quick-load=true|false</c> switch.
        /// </summary>
        /// <param name="args">
        /// The option switches; may be null.
        /// </param>
        /// <param name="current">
        /// The value to keep when the switch is not given.
        /// </param>
        /// <returns>
        /// The quick load setting.
        /// </returns>
        /// <exception cref="System.ArgumentException">
        /// The value is neither true nor false.
        /// </exception>
        public static bool ParseQuickLoad(string[]? args, bool current)
        {
            if (args == null)
            {
                return current;
            }

            const string Prefix = "--" + OptionName + "=";
            bool result = current;
            for (int i = 0; i < args.Length; i++)
            {
                string? arg = args[i];
                if (arg == null || !arg.StartsWith(Prefix, System.StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string value = arg.Substring(Prefix.Length).Trim();
                if (string.Equals(value, "true", System.StringComparison.OrdinalIgnoreCase))
                {
                    result = true;
                }
                else if (string.Equals(value, "false", System.StringComparison.OrdinalIgnoreCase))
                {
                    result = false;
                }
                else
                {
                    throw new System.ArgumentException(OptionName + " must be true or false, not '" + value + "'.", nameof(args));
                }
            }

            return result;
        }

        /// <summary>
        /// Says in the log that a BASIC ROM gets no quick load, because its tape routines are not the known ones.
        /// </summary>
        /// <param name="rom">
        /// The name of the ROM, as the user knows it.
        /// </param>
        public static void LogUnknownRom(string rom)
        {
            RetroCore.Common.Logger.Log(
                "[Cassette] " + rom + ": the tape routines of this ROM are not the ones quick load knows, so its tapes load at real speed.",
                RetroCore.Common.Logger.LogLevel.Warning);
        }

        /// <summary>
        /// A quick test for the run loop: whether an address is near the entries of the routines.
        /// </summary>
        /// <param name="pc">
        /// The program counter.
        /// </param>
        /// <returns>
        /// False when <see cref="TryRun"/> would do nothing at this address for sure.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsNearEntry(int pc) => (uint)(pc - _low) <= _span;

        /// <summary>
        /// Does the routine the CPU stands at the first instruction of, in one step.
        /// </summary>
        /// <param name="cpu">
        /// The registers of the CPU. Changed only when the answer is true.
        /// </param>
        /// <returns>
        /// True when the routine was done, or done up to the place where the tape stopped: <paramref name="cpu"/> and
        /// memory are then as the instructions up to there leave them. False when nothing was changed and the ROM must
        /// run: the CPU is not at an entry, no tape plays, IRQ or FIRQ is not masked, a debugger or a tracer looks at
        /// every instruction, or the bytes of the routine are not in memory.
        /// </returns>
        public bool TryRun(ref CasRomCpu cpu)
        {
            CasRomRoutines? r = _routines;
            if (r == null || !_cassette.IsPlaying)
            {
                return false;
            }

            if ((cpu.CC & (CcIrqMask | CcFirqMask)) != (CcIrqMask | CcFirqMask))
            {
                return false;
            }

            CasRomSteps step;
            ushort pc = cpu.PC;
            if (pc == r.BitIn)
            {
                step = CasRomSteps.Bit;
            }
            else if (pc == r.ByteIn)
            {
                step = CasRomSteps.Byte;
            }
            else if (pc == r.LeaderSearch)
            {
                step = CasRomSteps.Leader;
            }
            else if (pc == r.MotorDelay)
            {
                step = CasRomSteps.MotorDelay;
            }
            else
            {
                return false;
            }

            if ((_steps & step) == 0 || _processor.BreakpointChecksArmed || _processor.TraceActive)
            {
                return false;
            }

            if (_checkMemory && !r.IsInMemory(_bus, step))
            {
                return false;
            }

            _pending = 0;
            uint page = (uint)cpu.DP << 8;
            bool done = step switch
            {
                CasRomSteps.Bit => BitIn(ref cpu, r, page),
                CasRomSteps.Byte => ByteIn(ref cpu, r, page),
                CasRomSteps.Leader => LeaderSearch(ref cpu, r, page),
                _ => MotorDelay(ref cpu, r, page),
            };
            if (done)
            {
                // The RTS of the routine.
                cpu.PC = (ushort)((_bus.ReadMemory(cpu.S) << 8) | _bus.ReadMemory((ushort)(cpu.S + 1)));
                cpu.S += 2;
                _pending += CyclesRts;
            }

            _cassette.SkipAhead(_pending);
            return true;
        }

        private static void Widen(int address, ref int low, ref int high)
        {
            if (address < low)
            {
                low = address;
            }

            if (address > high)
            {
                high = address;
            }
        }

        // N and Z from a value, V cleared, C kept: what LDA, LDB, LDX, STA and TST leave.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Loaded(byte cc, bool negative, bool zero)
        {
            cc = (byte)(cc & ~(CcNegative | CcZero | CcOverflow));
            if (negative)
            {
                cc |= CcNegative;
            }

            if (zero)
            {
                cc |= CcZero;
            }

            return cc;
        }

        // What CLR leaves: Z set; N, V and C cleared.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static byte Cleared(byte cc) => (byte)((cc & ~CcResult) | CcZero);

        // What a compare or a subtraction of two bytes leaves: N, Z, V and C (the borrow). H is kept.
        private static byte Subtracted(byte cc, byte left, byte right)
        {
            byte diff = (byte)(left - right);
            cc = (byte)(cc & ~CcResult);
            if ((diff & 0x80) != 0)
            {
                cc |= CcNegative;
            }

            if (diff == 0)
            {
                cc |= CcZero;
            }

            if (((left ^ right) & (left ^ diff) & 0x80) != 0)
            {
                cc |= CcOverflow;
            }

            if (left < right)
            {
                cc |= CcCarry;
            }

            return cc;
        }

        // What an addition of two bytes leaves: H, N, Z, V and C.
        private static byte Added(byte cc, byte left, byte right)
        {
            int sum = left + right;
            cc = (byte)(cc & ~(CcResult | CcHalfCarry));
            if (((left ^ right ^ sum) & 0x10) != 0)
            {
                cc |= CcHalfCarry;
            }

            if ((sum & 0x80) != 0)
            {
                cc |= CcNegative;
            }

            if ((sum & 0xFF) == 0)
            {
                cc |= CcZero;
            }

            if (((left ^ sum) & (right ^ sum) & 0x80) != 0)
            {
                cc |= CcOverflow;
            }

            if (sum > 0xFF)
            {
                cc |= CcCarry;
            }

            return cc;
        }

        // BSR: the return address goes on the stack, high byte at the lower address.
        private void Call(ref CasRomCpu cpu, int returnTo)
        {
            cpu.S -= 2;
            _bus.WriteMemory(cpu.S, (byte)(returnTo >> 8));
            _bus.WriteMemory((ushort)(cpu.S + 1), (byte)returnTo);
            _pending += CyclesBsr;
        }

        // RTS inside a step: the address that is taken off was put there by Call.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Return(ref CasRomCpu cpu)
        {
            cpu.S += 2;
            _pending += CyclesRts;
        }

        // One wait loop, "BSR read the input ; BCC or BCS back to the BSR": reads the input until it has the level
        // waited for. The read routine is INC period counter ; LDB $FF20 ; RORB ; RTS, so each read counts one, B is
        // the byte read rotated right through the carry, and the carry is the input.
        // False: the tape stopped; the CPU stands in the loop and the ROM goes on from there.
        private bool Wait(ref CasRomCpu cpu, CasRomRoutines r, uint page, ushort loop, bool forHigh)
        {
            // The return address of the BSR to the read routine, the same at every turn.
            int returnTo = loop + 2;
            _bus.WriteMemory((ushort)(cpu.S - 2), (byte)(returnTo >> 8));
            _bus.WriteMemory((ushort)(cpu.S - 1), (byte)returnTo);

            CasTape cassette = _cassette;
            ISystemBus bus = _bus;
            int timer = _timer;
            int pending = _pending;
            int carry = cpu.CC & CcCarry;
            int carryBefore;
            int value;
            bool high;
            bool playing;
            do
            {
                timer++;
                cassette.SkipAhead(pending + CyclesToRead);
                value = bus.ReadMemory(Pia1DataA);
                pending = CyclesFromRead;
                carryBefore = carry;
                carry = value & 1;
                high = carry != 0;
                playing = cassette.IsPlaying;
            }
            while (high != forHigh && playing);

            _pending = pending;
            _timer = timer & 0xFF;
            bus.WriteMemory(page | r.Timer, (byte)timer);

            byte b = (byte)((value >> 1) | (carryBefore << 7));
            cpu.B = b;
            cpu.CC = (byte)(Loaded(cpu.CC, carryBefore != 0, b == 0) & ~CcCarry | carry);
            if (playing)
            {
                return true;
            }

            // The branch back is taken while the level is not there; else the RTS after it comes next.
            cpu.PC = (ushort)(high != forHigh ? loop : loop + 4);
            return false;
        }

        // The two waits that time one cycle, entered with their return address on the stack. Ends with their RTS.
        private bool TwoWaits(ref CasRomCpu cpu, CasRomRoutines r, uint page, in CasRomRoutines.WaitPair pair)
        {
            if (pair.Nested)
            {
                // BSR to the first wait; its RTS leads to the second.
                Call(ref cpu, pair.Second);
                if (!Wait(ref cpu, r, page, pair.First, pair.FirstForHigh))
                {
                    return false;
                }

                Return(ref cpu);
            }
            else if (!Wait(ref cpu, r, page, pair.First, pair.FirstForHigh))
            {
                return false;
            }

            if (!Wait(ref cpu, r, page, pair.Second, !pair.FirstForHigh))
            {
                return false;
            }

            Return(ref cpu);
            return true;
        }

        // Bit in, without its RTS:
        //   BSR timing ; LDB period counter ; DECB ; CMPB middle
        //   timing: CLR period counter ; TST phase ; BNE ; the two waits in the order the phase asks for
        private bool BitIn(ref CasRomCpu cpu, CasRomRoutines r, uint page)
        {
            Call(ref cpu, r.BitIn + 2);
            _timer = 0;
            cpu.CC = Cleared(cpu.CC);
            _pending += CyclesModifyDirect + CyclesModifyDirect + CyclesBranch;
            bool highFirst = _bus.ReadMemory(page | r.Phase) != 0;
            if (!TwoWaits(ref cpu, r, page, highFirst ? r.HighThenLow : r.LowThenHigh))
            {
                return false;
            }

            byte b = (byte)(_timer - 1);
            cpu.B = b;
            cpu.CC = Subtracted(cpu.CC, b, _bus.ReadMemory(page | r.Middle));
            _pending += CyclesLoadDirect + CyclesInherent + CyclesLoadDirect;
            return true;
        }

        // Byte in, without its RTS:
        //   LDA #8 ; STA bit counter ; loop: BSR bit in ; RORA ; DEC bit counter ; BNE loop
        private bool ByteIn(ref CasRomCpu cpu, CasRomRoutines r, uint page)
        {
            cpu.A = 8;
            _bus.WriteMemory(page | r.Count, 8);
            _pending += CyclesImmediate + CyclesLoadDirect;
            for (; ; )
            {
                Call(ref cpu, r.ByteLoop + 2);
                if (!BitIn(ref cpu, r, page))
                {
                    return false;
                }

                Return(ref cpu);

                // RORA: the carry of bit in comes in at the top.
                byte a = (byte)((cpu.A >> 1) | ((cpu.CC & CcCarry) << 7));
                int carry = cpu.A & 1;
                cpu.A = a;

                // DEC bit counter: N and Z from the result, V when it was $80; the carry of RORA stays.
                byte left = (byte)(_bus.ReadMemory(page | r.Count) - 1);
                _bus.WriteMemory(page | r.Count, left);
                byte cc = (byte)(Loaded(cpu.CC, (left & 0x80) != 0, left == 0) & ~CcCarry | carry);
                if (left == 0x7F)
                {
                    cc |= CcOverflow;
                }

                cpu.CC = cc;
                _pending += CyclesInherent + CyclesModifyDirect + CyclesBranch;
                if (left == 0)
                {
                    return true;
                }
            }
        }

        // One of the two routines that time a half cycle for the leader search, entered with its return address on
        // the stack. Ends with its RTS:
        //   CLR period counter ; BSR wait loop ; (BRA) ; LDB period counter ; CMPB first limit ; BHI too long
        //   CMPB second limit ; RTS          too long: CLR counter ; RTS
        private bool Measure(ref CasRomCpu cpu, CasRomRoutines r, uint page, bool forHigh)
        {
            _timer = 0;
            cpu.CC = Cleared(cpu.CC);
            _pending += CyclesModifyDirect;
            int entry = forHigh ? r.MeasureHigh : r.MeasureLow;
            Call(ref cpu, entry + 4);
            if (!Wait(ref cpu, r, page, forHigh ? r.MeasureHighLoop : r.MeasureLowLoop, forHigh))
            {
                return false;
            }

            Return(ref cpu);
            if (forHigh != r.BranchAfterMeasureLow)
            {
                _pending += CyclesBranch;
            }

            byte b = (byte)_timer;
            cpu.B = b;
            byte firstLimit = _bus.ReadMemory(page | r.FirstLimit);
            _pending += CyclesLoadDirect + CyclesLoadDirect + CyclesBranch;
            if (b > firstLimit)
            {
                _bus.WriteMemory(page | r.Count, 0);
                cpu.CC = Cleared(cpu.CC);
                _pending += CyclesModifyDirect;
            }
            else
            {
                cpu.CC = Subtracted(cpu.CC, b, _bus.ReadMemory(page | r.SecondLimit));
                _pending += CyclesLoadDirect;
            }

            Return(ref cpu);
            return true;
        }

        // The loop of the leader search, up to its STA phase and without its RTS. The five calls are named in
        // CasRomRoutines; BHI branches when neither C nor Z is set, BCS when C is set.
        private bool LeaderSearch(ref CasRomCpu cpu, CasRomRoutines r, uint page)
        {
            // The first two waits count on from what the period counter holds.
            _timer = _bus.ReadMemory(page | r.Timer);
            int at = 0;
            for (; ; )
            {
                switch (at)
                {
                    case 0:
                        Call(ref cpu, r.LeaderSearch + 2);
                        if (!TwoWaits(ref cpu, r, page, r.LowThenHigh))
                        {
                            return false;
                        }

                        goto case 1;

                    case 1:
                        Call(ref cpu, r.Call1 + 2);
                        if (!Measure(ref cpu, r, page, false))
                        {
                            return false;
                        }

                        _pending += CyclesBranch;
                        at = (cpu.CC & (CcCarry | CcZero)) == 0 ? 3 : 2;
                        continue;

                    case 2:
                        Call(ref cpu, r.Call2 + 2);
                        if (!Measure(ref cpu, r, page, true))
                        {
                            return false;
                        }

                        _pending += CyclesBranch;
                        if ((cpu.CC & CcCarry) != 0)
                        {
                            at = 4;
                            continue;
                        }

                        // The first end: count, LDA counter, CMPA.
                        Count(ref cpu, r, page, r.FirstEndCountsUp);
                        cpu.CC = Subtracted(cpu.CC, cpu.A, r.FirstEndCompare);
                        _pending += CyclesImmediate + (r.BranchAfterFirstEnd ? CyclesBranch : 0);
                        break;

                    case 3:
                        Call(ref cpu, r.Call3 + 2);
                        if (!Measure(ref cpu, r, page, true))
                        {
                            return false;
                        }

                        _pending += CyclesBranch;
                        at = (cpu.CC & (CcCarry | CcZero)) == 0 ? 1 : 4;
                        continue;

                    default:
                        Call(ref cpu, r.Call4 + 2);
                        if (!Measure(ref cpu, r, page, false))
                        {
                            return false;
                        }

                        _pending += CyclesBranch;
                        if ((cpu.CC & CcCarry) != 0)
                        {
                            at = 2;
                            continue;
                        }

                        // The second end: count the other way, LDA counter, ADDA or SUBA.
                        Count(ref cpu, r, page, !r.FirstEndCountsUp);
                        if (r.SecondEndAdds)
                        {
                            cpu.CC = Added(cpu.CC, cpu.A, r.SecondEndValue);
                            cpu.A = (byte)(cpu.A + r.SecondEndValue);
                        }
                        else
                        {
                            cpu.CC = Subtracted(cpu.CC, cpu.A, r.SecondEndValue);
                            cpu.A = (byte)(cpu.A - r.SecondEndValue);
                        }

                        _pending += CyclesImmediate + (r.BranchAfterFirstEnd ? 0 : CyclesBranch);
                        break;
                }

                // BNE back to the start of the loop; else STA phase.
                _pending += CyclesBranch;
                if ((cpu.CC & CcZero) != 0)
                {
                    _bus.WriteMemory(page | r.Phase, cpu.A);
                    cpu.CC = Loaded(cpu.CC, (cpu.A & 0x80) != 0, cpu.A == 0);
                    _pending += CyclesLoadDirect;
                    return true;
                }

                at = 0;
            }
        }

        // INC or DEC of the counter, then LDA counter.
        private void Count(ref CasRomCpu cpu, CasRomRoutines r, uint page, bool up)
        {
            byte before = _bus.ReadMemory(page | r.Count);
            byte after = (byte)(up ? before + 1 : before - 1);
            _bus.WriteMemory(page | r.Count, after);
            cpu.A = _bus.ReadMemory(page | r.Count);

            // The V of INC and DEC is cleared by the LDA; N and Z are the same for both.
            cpu.CC = Loaded(cpu.CC, (cpu.A & 0x80) != 0, cpu.A == 0);
            _pending += CyclesModifyDirect + CyclesLoadDirect;
        }

        // The wait after motor on, without its RTS:
        //   LDX delay word ; (LBRA) ; loop: LEAX -1,X ; BNE loop
        // LEAX only changes Z, so N and V stay as the LDX left them. A count of zero goes round 65536 times.
        private bool MotorDelay(ref CasRomCpu cpu, CasRomRoutines r, uint page)
        {
            int count = (_bus.ReadMemory(page | r.DelayWord) << 8) | _bus.ReadMemory(page | (uint)(r.DelayWord + 1));
            cpu.CC = (byte)(Loaded(cpu.CC, (count & 0x8000) != 0, false) | CcZero);
            cpu.X = 0;
            int turns = count == 0 ? 0x10000 : count;
            _pending += CyclesLoadWordDirect + (r.LongBranchToDelay ? CyclesLongBranch : 0) + (turns * CyclesDelayTurn);
            return true;
        }
    }
}
