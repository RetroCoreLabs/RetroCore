//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Cycle costs of the microSPARC-II: its integer unit and the waits on its floating-point queue.
/// </summary>
/// <remarks>
/// <para><b>Source</b></para>
/// microSPARC-II User's Manual, revision 1.1, July 1994, printed page numbers: Table 5 "Cycles per
/// Instruction" (page 36), 2.1.1 to 2.1.6 branches, multicycle instructions, interlocks and
/// floating point (pages 24 to 30), 3.5 and 3.6 multiply and divide (page 40), 3.7 control
/// transfers (pages 41 and 42), Table 7 FPU cycle counts (page 60).
/// <para><b>Costs, with caches that hit</b></para>
///  - single loads and stores 1; double ones 2; every floating-point load and store 1.
///  - alternate-space loads and stores 2, a store that flushes 3; FLUSH 3; LDSTUB and SWAP 2.
///  - JMPL and RETT 2; CALL 1; a taken trap 3.
///  - multiply 22, or 19 when none of the three instructions before it wrote an integer
///    register; divide 42 or 39 in the same way, 6 when it overflows.
///  - an integer branch that is folded 0 when taken, 1 when not; any other branch 1, or 2 when
///    it is not taken and the instruction behind its delay slot is not in the queue.
///  - all others 1.
/// <para><b>Waits</b></para>
/// One clock when an instruction uses the register just loaded, r15 after a CALL, or the result
/// of a read of Y, PSR, WIM or TBR. The seven floating-point waits of page 28.
/// <para><b>Assumptions</b></para>
///  - The floating-point operations take the typical count of Table 7 whatever their operands
///    are; page 61 says that 90 % of them do. A multiply starts every 3 clocks and its result is
///    there after 5 (page 28).
///  - What is in the instruction queue: page 26 says that a branch cannot be folded when it is
///    the target of a control transfer, nor when it follows a target at an odd word. The
///    instruction behind an untaken branch and its delay slot is treated as such a target, as
///    the queue followed the branch. Anywhere else the queue holds what is needed.
///  - A write to PSR, WIM, TBR or Y stops the folding of the next three instructions, the ones
///    decoded while it is in the D, E and W stages (page 26).
///  - Page 25 has an unfolded, untaken branch one clock slower in its text than in its table;
///    the table is used, as page 42 agrees with it.
///  - After a load double only a use of the odd register waits: it is written last (page 37).
///  - Floating-point load followed by a store of the same register "modulo 2" (page 28) is read
///    as: both odd or both even. A double takes both.
///  - Every trap entry costs the taken trap's 3.
/// <para><b>Not modelled</b></para>
/// The clock for an annulled SAVE or RESTORE behind a folded branch, cache misses, the four write
/// buffers and the page hits of the memory.
/// </remarks>
internal sealed class MicroSparc2Timing
{
    /// <summary>
    /// Cycles for a trap entry: Table 5 "Taken Trap".
    /// </summary>
    internal const int TrapEntryCycles = 3;

    private const int MultiplyCycles = 22;
    private const int DivideCycles = 42;
    private const int DivideOverflowCycles = 6;

    // What a multiply or divide saves when no write of an integer register is under way.
    private const int NoWriteUnderWay = 3;

    private const int FlushCycles = 3;
    private const int FirstLineFlushAsi = 0x10;
    private const int LastLineFlushAsi = 0x14;

    // op3 values.
    private const int OpMulStart = 0x0A;
    private const int OpDivStart = 0x0E;
    private const int OpJmpl = 0x38;
    private const int OpRett = 0x39;
    private const int OpTicc = 0x3A;
    private const int OpFlush = 0x3B;
    private const int OpFPop1 = 0x34;
    private const int OpFPop2 = 0x35;
    private const int OpLdf = 0x20;
    private const int OpLdfsr = 0x21;
    private const int OpLddf = 0x23;
    private const int OpStf = 0x24;
    private const int OpStfsr = 0x25;
    private const int OpStdfq = 0x26;
    private const int OpStdf = 0x27;

    // The instructions behind a WRspec that cannot fold.
    private const int StagesAfterDecode = 3;

    // The three-entry floating-point queue (page 28).
    private const int QueueEntries = 3;
    private const int MultiplyInterval = 3;
    private const int MultiplyLatency = 5;

    private static readonly byte[] s_memoryCycles = BuildMemoryCycles();
    private static readonly FpTiming[] s_fpTimings = BuildFpTimings();

    // ── Integer pipeline ─────────────────────────────────────────────
    private uint _lastPc;
    private uint _behindDelaySlot;
    private bool _behindDelaySlotValid;

    // Instructions since the queue was started again, 0 for the first one; 2 stands for "more".
    private int _sinceTarget;
    private bool _targetIsOddWord;
    private bool _lastWasMulticycle;
    private bool _lastWasTransfer;
    private int _specialWriteStages;

    // One bit for each of the last three instructions that wrote an integer register.
    private int _integerWrites;

    // ── Floating-point queue ─────────────────────────────────────────
    // When each operation starts and when its result is written, in the CPU's clocks; -1 is long ago.
    private readonly long[] _started = new long[QueueEntries];
    private readonly long[] _written = new long[QueueEntries];
    private readonly uint[] _registers = new uint[QueueEntries];
    private readonly long[] _registerWritten = new long[32];
    private int _oldest;
    private long _lastWritten;
    private long _adderFree;
    private long _multiplierFree;
    private long _conditionWritten;
    private long _lastClock;
    private uint _lastFpLoad;
    private bool _lastWasFsrLoadOrQueueStore;

    internal MicroSparc2Timing()
    {
        Clear();
    }

    /// <summary>
    /// Whether branches may be folded: bit 21 (BF) of the processor control register. No folding
    /// without it.
    /// </summary>
    internal SPARCCpu.BranchFoldingRead? BranchFolding { get; set; }

    /// <summary>
    /// Forgets the instructions before.
    /// </summary>
    internal void Clear()
    {
        _behindDelaySlotValid = false;
        _sinceTarget = 0;
        _targetIsOddWord = true;
        _lastWasMulticycle = false;
        _lastWasTransfer = false;
        _specialWriteStages = 0;
        _integerWrites = 0;
        Array.Fill(_started, -1L);
        Array.Fill(_written, -1L);
        Array.Clear(_registers);
        Array.Fill(_registerWritten, -1L);
        _oldest = 0;
        _lastWritten = -1;
        _adderFree = -1;
        _multiplierFree = -1;
        _conditionWritten = -1;
        _lastClock = -1;
        _lastFpLoad = 0;
        _lastWasFsrLoadOrQueueStore = false;
    }

    /// <summary>
    /// The clocks the instruction just executed took.
    /// </summary>
    /// <param name="cpu">
    /// CPU state after the instruction ran; <c>TotalCycles</c> is the clock it began at.
    /// </param>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    /// <param name="pc">
    /// Its address.
    /// </param>
    /// <returns>
    /// Processor clocks; 0 for a folded taken branch, which runs in the clock of its delay slot.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The instruction ran without a trap but the table has no cost for it.
    /// </exception>
    internal int Cost(ref CpuState cpu, uint instr, uint pc)
    {
        int interlock = cpu.LoadUseReg;
        cpu.LoadUseReg = 0;
        if (cpu.TotalCycles < _lastClock)
        {
            Clear();     // the clock was set back: a reset
        }
        _lastClock = cpu.TotalCycles;

        FollowQueue(pc);

        if (cpu.TrapEntered != 0)
        {
            NextInstruction(multicycle: true, transfer: true, writesInteger: false);
            return TrapEntryCycles;
        }
        // Error mode (SPARC V8 7.3): the instruction did not complete; charged like every
        // halted step, one clock (ExecuteOne).
        if (cpu.HaltedFlag != 0)
        {
            return 1;
        }

        switch (instr >> 30)
        {
            case 0:
                return FormatTwo(ref cpu, instr, pc);

            case 1:
                cpu.LoadUseReg = 15;
                NextInstruction(multicycle: false, transfer: true, writesInteger: true);
                return 1;

            case 2:
                return Operate(ref cpu, instr, interlock);

            default:
                return Memory(ref cpu, instr, interlock);
        }
    }

    // Follows what the instruction queue holds: it starts again at every target.
    private void FollowQueue(uint pc)
    {
        if (pc != _lastPc + 4 || (_behindDelaySlotValid && pc == _behindDelaySlot))
        {
            _sinceTarget = 0;
            _targetIsOddWord = (pc & 4) != 0;
        }
        else if (_sinceTarget < 2)
        {
            _sinceTarget++;
        }
        if (_behindDelaySlotValid && pc != _behindDelaySlot - 4)
        {
            _behindDelaySlotValid = false;
        }
        _lastPc = pc;
    }

    // The queue holds the branch, its delay slot and the instruction behind it (pages 25 and 26).
    private bool QueueHoldsTheBranch => _sinceTarget > 1 || (_sinceTarget == 1 && !_targetIsOddWord);

    private int FormatTwo(ref CpuState cpu, uint instr, uint pc)
    {
        int op2 = FieldExtract.Op2(instr);
        if (op2 != 2 && op2 != 6)
        {
            // SETHI; UNIMP and CBccc trapped.
            NextInstruction(multicycle: false, transfer: false, writesInteger: FieldExtract.RD(instr) != 0);
            return 1;
        }

        // A branch does not change the condition codes, so they still say whether it was taken.
        int condition = FieldExtract.Cond(instr);
        bool inQueue = QueueHoldsTheBranch;
        bool taken;
        bool folded = false;
        int wait = 0;
        if (op2 == 2)
        {
            taken = ConditionCodes.EvaluateICC(ref cpu, condition);
            folded = inQueue && !_lastWasMulticycle && !_lastWasTransfer && _specialWriteStages == 0
                     && BranchFolding != null && BranchFolding();
        }
        else
        {
            taken = ConditionCodes.EvaluateFCC(ref cpu, condition);
            wait = WaitUntil(_conditionWritten, cpu.TotalCycles);     // wait 7
        }

        _behindDelaySlot = pc + 8;
        _behindDelaySlotValid = true;
        NextInstruction(multicycle: false, transfer: true, writesInteger: false);
        if (folded)
        {
            return taken ? 0 : 1;
        }
        return wait + (taken || inQueue ? 1 : 2);
    }

    private int Operate(ref CpuState cpu, uint instr, int interlock)
    {
        int op3 = FieldExtract.Op3(instr);
        if (op3 == OpFPop1 || op3 == OpFPop2)
        {
            int waits = Enqueue(cpu.TotalCycles, instr);
            NextInstruction(multicycle: false, transfer: false, writesInteger: false);
            return 1 + waits;
        }

        int cycles = 1;
        bool transfer = false;
        bool writes = FieldExtract.RD(instr) != 0;
        if (op3 == OpJmpl)
        {
            cycles = 2;
            transfer = true;
        }
        else if (op3 == OpRett)
        {
            cycles = 2;
            transfer = true;
            writes = false;
        }
        else if (op3 == OpFlush)
        {
            cycles = FlushCycles;
            writes = false;
        }
        else if ((op3 & 0x2E) == OpMulStart)
        {
            cycles = MultiplyCycles - (_integerWrites == 0 ? NoWriteUnderWay : 0);
        }
        else if ((op3 & 0x2E) == OpDivStart)
        {
            cycles = cpu.DivideOverflowed != 0
                ? DivideOverflowCycles
                : DivideCycles - (_integerWrites == 0 ? NoWriteUnderWay : 0);
        }
        else if (op3 >= 0x28 && op3 <= 0x2B)
        {
            // RDY, RDPSR, RDWIM, RDTBR.
            cpu.LoadUseReg = FieldExtract.RD(instr);
        }
        else if (op3 == OpTicc)
        {
            writes = false;     // an untaken one; a taken one trapped
        }

        bool special = op3 >= 0x30 && op3 <= 0x33;
        NextInstruction(multicycle: cycles > 1, transfer, writes && !special);
        if (special)
        {
            _specialWriteStages = StagesAfterDecode;
        }
        if (interlock != 0 && L64801Timing.ReadsRs(op3) && L64801Timing.UsesRegister(instr, interlock))
        {
            cycles++;
        }
        return cycles;
    }

    private int Memory(ref CpuState cpu, uint instr, int interlock)
    {
        int op3 = FieldExtract.Op3(instr);
        int cycles = s_memoryCycles[op3];
        if (cycles == 0)
        {
            throw new InvalidOperationException(
                $"microSPARC-II timing: no cycle count for memory op3 0x{op3:X2} (instruction 0x{instr:X8})");
        }
        int dest = FieldExtract.RD(instr);
        bool store = L64801Timing.IsIntegerStore(op3);
        if (store && op3 >= 0x10)
        {
            int asi = (int)(instr >> 5) & 0xFF;
            if (asi >= FirstLineFlushAsi && asi <= LastLineFlushAsi)
            {
                cycles = FlushCycles;
            }
        }

        int waits = 0;
        if (interlock != 0)
        {
            bool used = L64801Timing.UsesRegister(instr, interlock)
                || (store && (dest == interlock || (L64801Timing.IsDoubleStore(op3) && (dest | 1) == interlock)));
            if (used)
            {
                waits = 1;
            }
        }

        if (op3 >= OpLdf)
        {
            waits += FloatingPointMemoryWait(cpu.TotalCycles + waits, op3, dest);
        }
        else
        {
            _lastFpLoad = 0;
            _lastWasFsrLoadOrQueueStore = false;
        }

        NextInstruction(multicycle: cycles > 1, transfer: false, writesInteger: op3 < OpLdf && !store && dest != 0, keepFpLoad: true);
        if (L64801Timing.IsSingleIntegerLoad(op3))
        {
            cpu.LoadUseReg = dest;
        }
        else if (op3 == 0x03 || op3 == 0x13)
        {
            cpu.LoadUseReg = dest | 1;
        }
        return cycles + waits;
    }

    private void NextInstruction(bool multicycle, bool transfer, bool writesInteger, bool keepFpLoad = false)
    {
        _lastWasMulticycle = multicycle;
        _lastWasTransfer = transfer;
        _integerWrites = ((_integerWrites << 1) | (writesInteger ? 1 : 0)) & 7;
        if (_specialWriteStages > 0)
        {
            _specialWriteStages--;
        }
        if (!keepFpLoad)
        {
            _lastFpLoad = 0;
            _lastWasFsrLoadOrQueueStore = false;
        }
    }

    private static int WaitUntil(long clock, long now) => clock > now ? (int)(clock - now) : 0;

    // A new operation in the queue. Returns the clocks the integer unit waits for a free entry.
    private int Enqueue(long now, uint instr)
    {
        long enter = now;
        if (_lastWasFsrLoadOrQueueStore)
        {
            enter++;                                       // wait 5
        }
        enter = Math.Max(enter, _written[_oldest]);        // wait 1

        int opf = (int)(instr >> 5) & 0x1FF;
        FpTiming timing = s_fpTimings[opf];
        uint sources = RegisterMask(FieldExtract.RS2(instr), timing.SourceIsDouble);
        if (timing.UsesRs1)
        {
            sources |= RegisterMask(FieldExtract.RS1(instr), timing.SourceIsDouble);
        }
        uint result = timing.IsCompare ? 0 : RegisterMask(FieldExtract.RD(instr), timing.ResultIsDouble);

        // It starts when its unit is free and its registers are written, one start in a clock. The
        // result register counts too: page 30 has a multiply wait for an earlier one to the same
        // register (example 6, second half, where the add's x+11 is read as x+10: the table has
        // two results written in one clock, which page 28 rules out).
        long start = Math.Max(enter, timing.IsMultiply ? _multiplierFree : _adderFree);
        for (uint left = sources | result; left != 0; left &= left - 1)
        {
            start = Math.Max(start, _registerWritten[System.Numerics.BitOperations.TrailingZeroCount(left)]);
        }
        while (start == _started[0] || start == _started[1] || start == _started[2])
        {
            start++;
        }

        // The results are written in order, one in a clock.
        long written = Math.Max(start + (timing.IsMultiply ? MultiplyLatency : timing.Cycles), _lastWritten + 1);
        if (timing.IsMultiply)
        {
            // The next multiply waits until this one is the oldest in the queue (page 30, example 8).
            _multiplierFree = Math.Max(start + MultiplyInterval, _lastWritten + 1);
        }
        else
        {
            _adderFree = written;
        }
        _lastWritten = written;
        if (timing.IsCompare)
        {
            _conditionWritten = written;
        }
        for (uint left = result; left != 0; left &= left - 1)
        {
            _registerWritten[System.Numerics.BitOperations.TrailingZeroCount(left)] = written;
        }

        _started[_oldest] = start;
        _written[_oldest] = written;
        _registers[_oldest] = sources | result;
        _oldest = (_oldest + 1) % QueueEntries;
        return (int)(enter - now);
    }

    // The waits of a floating-point load or store.
    private int FloatingPointMemoryWait(long now, int op3, int dest)
    {
        bool isDouble = op3 == OpLddf || op3 == OpStdf;
        uint mask = RegisterMask(dest, isDouble);
        int single = _lastWasFsrLoadOrQueueStore ? 1 : 0;       // wait 5
        int wait = 0;
        bool load = false;
        switch (op3)
        {
            case OpLdf:
            case OpLddf:
                load = true;
                for (int i = 0; i < QueueEntries; i++)
                {
                    if ((_registers[i] & mask) != 0)
                    {
                        wait = Math.Max(wait, WaitUntil(_written[i], now));     // wait 3
                    }
                }
                break;

            case OpStf:
            case OpStdf:
                wait = Math.Max(WaitUntil(_registerWritten[dest & (isDouble ? ~1 : ~0)], now),
                                isDouble ? WaitUntil(_registerWritten[dest | 1], now) : 0);     // wait 2
                if ((OddAndEven(_lastFpLoad) & OddAndEven(mask)) != 0)
                {
                    single = 1;                                                 // wait 4
                }
                break;

            case OpLdfsr:
            case OpStfsr:
            case OpStdfq:
                wait = WaitUntil(_lastWritten, now);                            // wait 6
                break;
        }
        _lastFpLoad = load ? mask : 0;
        _lastWasFsrLoadOrQueueStore = op3 == OpLdfsr || op3 == OpStdfq;
        return Math.Max(wait, single);
    }

    private static uint RegisterMask(int register, bool isDouble)
    {
        return isDouble ? 3u << (register & ~1) : 1u << register;
    }

    // Bit 0 when an even register is in the mask, bit 1 when an odd one is.
    private static int OddAndEven(uint mask)
    {
        return ((mask & 0x5555_5555u) != 0 ? 1 : 0) | ((mask & 0xAAAA_AAAAu) != 0 ? 2 : 0);
    }

    private static byte[] BuildMemoryCycles()
    {
        byte[] t = new byte[64];
        for (int alternate = 0; alternate <= 0x10; alternate += 0x10)
        {
            byte single = (byte)(alternate == 0 ? 1 : 2);
            t[0x00 + alternate] = single;   // LD
            t[0x01 + alternate] = single;   // LDUB
            t[0x02 + alternate] = single;   // LDUH
            t[0x03 + alternate] = 2;        // LDD
            t[0x04 + alternate] = single;   // ST
            t[0x05 + alternate] = single;   // STB
            t[0x06 + alternate] = single;   // STH
            t[0x07 + alternate] = 2;        // STD
            t[0x09 + alternate] = single;   // LDSB
            t[0x0A + alternate] = single;   // LDSH
            t[0x0D + alternate] = 2;        // LDSTUB
            t[0x0F + alternate] = 2;        // SWAP
        }
        t[OpLdf] = 1;
        t[OpLdfsr] = 1;
        t[OpLddf] = 1;
        t[OpStf] = 1;
        t[OpStfsr] = 1;
        t[OpStdfq] = 1;
        t[OpStdf] = 1;
        return t;
    }

    // Table 7, the typical counts. An operation that is not in it is unimplemented: 3.
    private static FpTiming[] BuildFpTimings()
    {
        FpTiming[] t = new FpTiming[512];
        Array.Fill(t, new FpTiming(3, false, false, false));
        t[0x01] = new FpTiming(2, false, false, false);                           // FMOVs
        t[0x05] = new FpTiming(2, false, false, false);                           // FNEGs
        t[0x09] = new FpTiming(2, false, false, false);                           // FABSs
        t[0x29] = new FpTiming(37, false, false, false);                          // FSQRTs
        t[0x2A] = new FpTiming(65, false, true, true);                            // FSQRTd
        t[0x41] = new FpTiming(5, true, false, false);                            // FADDs
        t[0x42] = new FpTiming(5, true, true, true);                              // FADDd
        t[0x45] = new FpTiming(5, true, false, false);                            // FSUBs
        t[0x46] = new FpTiming(5, true, true, true);                              // FSUBd
        t[0x49] = new FpTiming(3, true, false, false) { IsMultiply = true };      // FMULs
        t[0x4A] = new FpTiming(3, true, true, true) { IsMultiply = true };        // FMULd
        t[0x4D] = new FpTiming(20, true, false, false);                           // FDIVs
        t[0x4E] = new FpTiming(35, true, true, true);                             // FDIVd
        t[0x51] = new FpTiming(5, true, false, false) { IsCompare = true };       // FCMPs
        t[0x52] = new FpTiming(5, true, true, false) { IsCompare = true };        // FCMPd
        t[0x55] = new FpTiming(5, true, false, false) { IsCompare = true };       // FCMPEs
        t[0x56] = new FpTiming(5, true, true, false) { IsCompare = true };        // FCMPEd
        t[0x69] = new FpTiming(3, true, false, true) { IsMultiply = true };       // FsMULd
        t[0xC4] = new FpTiming(6, false, false, false);                           // FiTOs
        t[0xC6] = new FpTiming(3, false, true, false);                            // FdTOs
        t[0xC8] = new FpTiming(6, false, false, true);                            // FiTOd
        t[0xC9] = new FpTiming(2, false, false, true);                            // FsTOd
        t[0xD1] = new FpTiming(6, false, false, false);                           // FsTOi
        t[0xD2] = new FpTiming(7, false, true, false);                            // FdTOi
        return t;
    }

    /// <summary>
    /// One row of Table 7 and the registers the operation uses.
    /// </summary>
    private readonly struct FpTiming
    {
        internal FpTiming(int cycles, bool usesRs1, bool sourceIsDouble, bool resultIsDouble)
        {
            Cycles = cycles;
            UsesRs1 = usesRs1;
            SourceIsDouble = sourceIsDouble;
            ResultIsDouble = resultIsDouble;
        }

        internal int Cycles { get; }

        internal bool UsesRs1 { get; }

        internal bool SourceIsDouble { get; }

        internal bool ResultIsDouble { get; }

        internal bool IsMultiply { get; init; }

        internal bool IsCompare { get; init; }
    }
}
