//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using static RetroCore.CPU.MC68K.Mc68060Clocks;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Counts the clocks of a stream of instructions through the two pipelines of the MC68060.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> M68060 User's Manual, sections 10.1, 10.2 and 10.11.</para>
    /// <para><b>Two at a time</b></para>
    /// An instruction runs beside the one before it, and takes no clock of its own, when it passes these tests:
    ///  - The program has switched this on, with bit 0 of PCR. It is off after a reset.
    ///  - The classes of the two allow it, and the one before has nothing beside it yet.
    ///  - Its address is not one of the kinds that the second pipeline cannot calculate.
    ///  - Only one of the two has an operand in memory.
    ///  - It does not need a register that the one before changes, but for the two exceptions of MOVE.L.
    /// The first test of the manual, that its words are there, fails here when the instruction was fetched from memory and not
    /// from the cache.
    /// <para><b>Waiting for a register</b></para>
    /// An address that starts from a register changed just before waits up to two clocks, and one with an index up to three.
    /// <para><b>Branches</b></para>
    /// A branch that the branch cache predicts as taken, and that is taken, costs no clock: "one or two instructions" run
    /// at the same time as it. So at most three instructions end in one clock here, and a branch to such a branch takes a
    /// clock. ASSUMPTION: the instruction at the target starts in the next clock, beside nothing.
    /// <para><b>The floating point unit</b></para>
    /// It works while the integer pipelines go on. They wait when the next floating point instruction comes before it has
    /// ended.
    /// <para><b>Not known</b>: the direction of a branch that is not taken, when its displacement is in words of its own
    /// and it is not in the branch cache; it is counted as a forward one.</para>
    /// </remarks>
    internal sealed class Mc68060Pipeline : Mc68KPipeline
    {
        // CACR: the branch cache on, and two bits that clear it (figure 5-5).
        private const uint EnableBranchCache = 0x0080_0000;
        private const uint ClearBranchCache = 0x0040_0000;
        private const uint ClearUserBranches = 0x0020_0000;

        /// <summary>
        /// The bits of CACR that clear the branch cache. They act when they are written and always read 0 (M68060
        /// User's Manual, figure 5-5).
        /// </summary>
        internal const uint ClearBranches = ClearBranchCache | ClearUserBranches;

        private const int CacheControlRegister = 0x002;
        private const uint EnableTwoAtATime = 1;                             // ESS of PCR
        private const ushort WriteControlRegister = 0x4E7B;
        private const int Registers = 16;

        private readonly Line[] _lines = Lines;
        private readonly Mc68060BranchCache _branches = new Mc68060BranchCache();

        // The clock in which each register can be used for a base or an index times 1 or 4, and for another index.
        private readonly long[] _baseReady = new long[Registers];
        private readonly long[] _indexReady = new long[Registers];

        // The clocks since the start. The next instruction that runs alone starts in this clock.
        private long _now;

        // The clock in which the floating point unit has ended its work.
        private long _floatReady;

        // The instruction that the next one could run beside.
        private Line _first;
        private bool _isPlaceFree;
        private bool _isAfterFold;

        /// <inheritdoc/>
        public override void Reset()
        {
            _branches.Clear(onlyUser: false);
            Array.Clear(_baseReady);
            Array.Clear(_indexReady);
            _now = 0;
            _floatReady = 0;
            _isPlaceFree = false;
            _isAfterFold = false;
        }

        /// <inheritdoc/>
        public override int CountException(TrapVector vector)
        {
            int clocks = Exception(vector);
            _now += clocks;
            _isPlaceFree = false;
            _isAfterFold = false;
            return clocks;
        }

        /// <inheritdoc/>
        public override int Count(ref CpuState cpu, ushort opcode)
        {
            ref readonly Line known = ref _lines[opcode];
            Line line = (known.Traits & Traits.Varies) == 0 ? known : Find(opcode, cpu.InstructionDetail);

            int clocks = line.Clocks;
            bool canStand = (line.Traits & Traits.MayBeSecond) != 0;
            if (cpu.IndexWords != 0)
            {
                int more = ForIndex(cpu.IndexWords & 0xFFFF);
                if (cpu.IndexWords > 0xFFFF) more += ForIndex(cpu.IndexWords >> 16);
                clocks += more;
                if (more != 0) canStand = false;                             // test 3
            }

            long ready = AddressReady(in line, cpu.IndexWords);
            bool wasFetched = (line.Traits & Traits.UsesMemory) == 0 && cpu.BusCycleClocks != 0;
            if (canStand && _isPlaceFree && !wasFetched && ready < _now && StandsBesideFirst(in line, cpu.IndexWords))
            {
                _isPlaceFree = false;
                _isAfterFold = false;
                int longer = TakeMisaligned(ref cpu);
                _now += longer;
                Leave(in line);
                _now += cpu.BusCycleClocks;
                return longer;
            }

            int wait = (int)Math.Max(ready - _now, 0);
            bool allowsSecond = (line.Traits & Traits.AllowsSecond) != 0;
            bool isFolded = false;
            if ((line.Traits & Traits.IsFloatingPoint) != 0) wait = (int)Math.Max(wait, _floatReady - _now);
            if ((line.Traits & Traits.Branches) != 0)
            {
                clocks = ClocksOfBranch(ref cpu, opcode, out allowsSecond);
                isFolded = clocks == 0;
                if (isFolded && (_isAfterFold || wait != 0)) clocks = 1;
            }

            clocks += TakeMisaligned(ref cpu);
            _now += wait + clocks;
            if ((line.Traits & Traits.IsFloatingPoint) != 0) _floatReady = _now + FloatingPointUnit(opcode, cpu.InstructionDetail);
            Leave(in line);
            _now += cpu.BusCycleClocks;
            _first = line;
            _isPlaceFree = allowsSecond && (cpu.PCR & EnableTwoAtATime) != 0;
            _isAfterFold = isFolded;
            LookForClearedBranches(ref cpu, opcode);
            return wait + clocks;
        }

        // What MemoryAccess counted for operands that are not aligned.
        private static int TakeMisaligned(ref CpuState cpu)
        {
            int clocks = cpu.MisalignedClocks;
            cpu.MisalignedClocks = 0;
            cpu.MisalignedBytes = 0;
            return clocks;
        }

        // ── Registers ───────────────────────────────────────────────────

        // The register of an index word (bits 15-12).
        private static int IndexOf(uint extension) => (int)(extension >> 12) & 0xF;

        // Whether an index word says a long times 1 or 4, which is ready a clock sooner.
        private static bool IsQuickIndex(uint extension) => (extension & 0x0800) != 0 && (extension & 0x0200) == 0;

        // Whether the full format leaves the index out.
        private static bool HasIndex(uint extension) => (extension & 0x0140) != 0x0140;

        private long AddressReady(in Line line, uint indexWords)
        {
            long ready = 0;
            if (line.Base != None) ready = _baseReady[line.Base];
            if (line.SecondBase != None) ready = Math.Max(ready, _baseReady[line.SecondBase]);
            if ((line.Traits & Traits.HasIndex) == 0) return ready;
            ready = Math.Max(ready, IndexReady(indexWords & 0xFFFF));
            return indexWords > 0xFFFF ? Math.Max(ready, IndexReady(indexWords >> 16)) : ready;
        }

        private long IndexReady(uint extension)
        {
            if (!HasIndex(extension)) return 0;
            int register = IndexOf(extension);
            return IsQuickIndex(extension) ? _baseReady[register] : _indexReady[register];
        }

        // Notes when the registers that an instruction changes can be used for an address (section 10.2, assumption 3).
        private void Leave(in Line line)
        {
            const int SlowIndex = 3;
            if (line.Stepped != None)
            {
                _baseReady[line.Stepped] = _now;
                _indexReady[line.Stepped] = _now + SlowIndex;
            }
            if (line.Result == None) return;
            int wait = (line.Traits & Traits.ResultIsEarly) != 0 ? 0 : (line.Traits & Traits.LoadsAddress) != 0 ? 1 : 2;
            _baseReady[line.Result] = _now + wait;
            _indexReady[line.Result] = _now + SlowIndex;
        }

        // ── Two at a time ───────────────────────────────────────────────

        // Tests 4 to 6 of section 10.1.
        private bool StandsBesideFirst(in Line line, uint indexWords)
        {
            if ((line.Traits & _first.Traits & Traits.UsesMemory) != 0) return false;

            byte result = _first.Result;
            byte stepped = _first.Stepped;
            if (line.Base != None && (line.Base == result || line.Base == stepped)) return false;
            if ((line.Traits & Traits.HasIndex) != 0)
            {
                int index = IndexOf(indexWords);
                if (index == result || index == stepped) return false;
            }

            if (result == None || (line.First != result && line.Second != result)) return true;
            if ((_first.Traits & Traits.LoadsLong) != 0) return true;
            return (line.Traits & Traits.StoresLong) != 0 && (_first.Traits & Traits.IsLong) != 0;
        }

        // ── Branches (tables 10-17 and 10-18) ───────────────────────────

        private int ClocksOfBranch(ref CpuState cpu, ushort opcode, out bool allowsSecond)
        {
            allowsSecond = false;
            bool isTaken = cpu.FlowChangeFlag != 0;
            bool isForward = isTaken ? cpu.PC > cpu.PPC : (sbyte)opcode >= 0 || (byte)opcode == 0xFF;
            var prediction = Mc68060BranchCache.Prediction.None;
            if ((cpu.CACR & EnableBranchCache) != 0)
            {
                prediction = _branches.Predict(cpu.PPC, cpu.SupervisorFlag != 0, isTaken);
            }
            bool isKnown = prediction != Mc68060BranchCache.Prediction.None;
            bool isRight = (prediction == Mc68060BranchCache.Prediction.Taken) == isTaken;

            switch (opcode >> 12)
            {
                case 0x5:                                                    // DBcc, and DBF which is called DBRA
                {
                    bool isSimple = ((opcode >> 8) & 0xF) == 1;
                    int wrong = isSimple ? 7 : 8;
                    if (isKnown) return !isRight ? wrong : isSimple ? 1 : 2;
                    return isTaken ? 3 : wrong;
                }
                case 0xF:                                                    // FBcc
                    if (isKnown) return isRight ? 2 : 8;
                    return isTaken ? 8 : 2;
                case 0x6 when ((opcode >> 8) & 0xF) > 1:                     // Bcc
                    allowsSecond = !isTaken && (isKnown ? isRight : isForward);
                    if (isKnown) return !isRight ? 7 : isTaken ? 0 : 1;
                    if (isForward) return isTaken ? 7 : 1;
                    return isTaken ? 3 : 7;
                default:
                {
                    // BRA, BSR, JMP and JSR: always taken. Those that leave an address on the stack take a clock.
                    bool isCall = opcode >> 12 == 0x6 ? (opcode & 0x0100) != 0 : (opcode & 0x40) == 0;
                    if (!isKnown) return 3;
                    return isCall ? 1 : 0;
                }
            }
        }

        // CABC and CUBC of CACR, and CINV or CPUSH of the instruction cache.
        private void LookForClearedBranches(ref CpuState cpu, ushort opcode)
        {
            if (opcode == WriteControlRegister && (cpu.InstructionDetail & 0xFFF) == CacheControlRegister)
            {
                if ((cpu.InstructionDetail & ClearBranchCache) != 0) _branches.Clear(onlyUser: false);
                else if ((cpu.InstructionDetail & ClearUserBranches) != 0) _branches.Clear(onlyUser: true);
            }
            else if ((opcode & 0xFF80) == 0xF480)
            {
                _branches.Clear(onlyUser: false);
            }
        }
    }
}
