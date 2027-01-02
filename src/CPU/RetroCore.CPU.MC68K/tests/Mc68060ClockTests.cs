//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The clocks of the MC68060 against the tables and the examples of its manual: Motorola, "M68060 User's Manual",
    /// section 10. Every access is a hit in the caches, as the tables assume.
    /// </summary>
    [TestFixture]
    [Timeout(20000)]
    public sealed class Mc68060ClockTests
    {
        private const uint Program = 0x1000;

        // SWAP D7: one clock, and always alone ("pOEP-only"), so what comes after it starts a clock.
        private const ushort Alone = 0x4847;
        private const uint BothCaches = 0x8000_8000;
        private const uint BranchCache = 0x0080_0000;
        private const uint TwoAtATime = 1;
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        private sealed class NoWaits : ICpuAccessClock
        {
            public int BeforeAccess(int clocks, uint address, bool isWrite) => 0;

            public void AfterInstruction(int clocks)
            {
            }

            public bool Is32BitsWide(uint address) => true;
        }

        /// <summary>
        /// A 68060 with its three caches on and two instructions at a time: pointers to memory in A0 to A6.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            for (uint vector = 0; vector < 64; vector++) _bus.WriteLong(vector * 4, 0x8000);
            _bus.WriteLong(0, 0x0000_5000);
            _bus.WriteLong(4, Program);
            _cpu = new MC68KCpu(_bus, CpuLevel.M68060);
            _cpu.AttachAccessClock(new NoWaits());
            _cpu.Reset();
            ref CpuState s = ref _cpu.State;
            Mc68040Mmu.WriteBlock(ref s, ref s.DTT0, 0x00FF_C020);           // all memory copyback
            s.CACR = BothCaches | BranchCache;
            s.PCR |= TwoAtATime;
            Mc68040Caches.UpdateEnabled(ref s);
            s.A0 = 0x4000;
            s.A1 = 0x4100;
            s.A2 = 0x4200;
            s.A3 = 0x4300;
            s.A4 = 0x4400;
            s.A5 = 0x4500;
            s.A6 = 0x4600;
            for (uint address = 0x3F00; address < 0x5000; address += 4) _bus.WriteLong(address, 0x4400);
        }

        private static ushort[] Words(params ushort[] words) => words;

        // Runs the instructions once to fill the caches and once more. Gives the clocks of each in the second run.
        private int[] Steps(params ushort[][] instructions)
        {
            var words = new List<ushort> { Alone, Alone, Alone, Alone };
            for (int i = 0; i < instructions.Length; i++) words.AddRange(instructions[i]);
            words.Add(Alone);
            words.Add(Alone);
            for (int i = 0; i < words.Count; i++) _bus.WriteWord(Program + (uint)i * 2, words[i]);

            CpuState before = _cpu.State;
            var steps = new int[instructions.Length];
            for (int run = 0; run < 2; run++)
            {
                before.DataCache = _cpu.State.DataCache;
                before.InstructionCache = _cpu.State.InstructionCache;
                _cpu.State = before;
                _cpu.State.PC = Program;
                for (int i = 0; i < 4; i++) _cpu.ExecuteOne();
                for (int i = 0; i < steps.Length; i++) steps[i] = _cpu.ExecuteOne();
            }
            return steps;
        }

        private static int Sum(int[] steps)
        {
            int sum = 0;
            for (int i = 0; i < steps.Length; i++) sum += steps[i];
            return sum;
        }

        // ── Two at a time (section 10.1) ────────────────────────────────

        /// <summary>
        /// The pairs that the text of sections 10.1.5 and 10.1.6 gives, and one for each of the other tests.
        /// </summary>
        [TestCase("10.1.5 ADD.L #1,A0 / MOVE.L (A0),D0", false, new int[] { 0xD1FC, 0, 1 }, new int[] { 0x2010 })]
        [TestCase("10.1.5 ADD.L D1,D0 / LEA (A1,D0.L),A0", false, new int[] { 0xD081 }, new int[] { 0x41F1, 0x0800 })]
        [TestCase("10.1.6 ASL.L #1,D0 / ADD.L D0,D1", false, new int[] { 0xE380 }, new int[] { 0xD280 })]
        [TestCase("10.1.6 ADD.L (A0),D1 / SUB.L D0,D1", false, new int[] { 0xD290 }, new int[] { 0x9280 })]
        [TestCase("10.1.6 MOVE.L (A0),D0 / ADD.L D0,D1", true, new int[] { 0x2010 }, new int[] { 0xD280 })]
        [TestCase("10.1.6 ADD.L D1,D0 / MOVE.L D0,(A0)", true, new int[] { 0xD081 }, new int[] { 0x2080 })]
        [TestCase("10.1.6 ADD.W D1,D0 / MOVE.L D0,(A0)", false, new int[] { 0xD041 }, new int[] { 0x2080 })]
        [TestCase("10-2 ADD.L D0,D1 / ADD.L D2,D3", true, new int[] { 0xD280 }, new int[] { 0xD682 })]
        [TestCase("10-2 ADD.L D0,D1 / SWAP D2", false, new int[] { 0xD280 }, new int[] { 0x4842 })]
        [TestCase("10-2 SWAP D0 / ADD.L D2,D3", false, new int[] { 0x4840 }, new int[] { 0xD682 })]
        [TestCase("10-2 MOVE.L (A0),(A1) / ADD.L D2,D3", true, new int[] { 0x2290 }, new int[] { 0xD682 })]
        [TestCase("10-2 ADD.L D2,D3 / MOVE.L (A0),(A1)", false, new int[] { 0xD682 }, new int[] { 0x2290 })]
        [TestCase("10-2 SEQ D0 / ADD.L D2,D3", true, new int[] { 0x57C0 }, new int[] { 0xD682 })]
        [TestCase("10-2 ADDI.L #1,(8,A0) / ADD.L D2,D3", true, new int[] { 0x06A8, 0, 1, 8 }, new int[] { 0xD682 })]
        [TestCase("10-4 FADD FP0,FP1 / ADD.L D2,D3", true, new int[] { 0xF200, 0x00A2 }, new int[] { 0xD682 })]
        [TestCase("10-4 FADD.S D0,FP1 / ADD.L D2,D3", false, new int[] { 0xF200, 0x44A2 }, new int[] { 0xD682 })]
        [TestCase("10-4 FADD.D (A0),FP1 / ADD.L D2,D3", true, new int[] { 0xF210, 0x54A2 }, new int[] { 0xD682 })]
        [TestCase("10.1.3 ADD.L D2,D3 / MOVE.L (4,PC),D0", false, new int[] { 0xD682 }, new int[] { 0x203A, 0x0004 })]
        [TestCase("10.1.3 ADD.L D2,D3 / MOVE.L (4,A0,D0) in the full format,D1", false, new int[] { 0xD682 }, new int[] { 0x2230, 0x0120, 4 })]
        [TestCase("10.1.3 ADD.L D2,D3 / MOVE.L (4,A0,D0),D1", true, new int[] { 0xD682 }, new int[] { 0x2230, 0x0804 })]
        [TestCase("10.1.4 MOVE.L (A0),D0 / MOVE.L (A1),D1", false, new int[] { 0x2010 }, new int[] { 0x2211 })]
        [TestCase("10.1.4 MOVE.L (A0),D0 / LEA (8,A1),A2", true, new int[] { 0x2010 }, new int[] { 0x45E9, 8 })]
        public void Two_instructions_run_at_the_same_time_when_the_tests_allow_it(string name, bool isPair, int[] first, int[] second)
        {
            int[] steps = Steps(ToWords(first), ToWords(second));
            Assert.That(steps[1] == 0, Is.EqualTo(isPair), name);
        }

        private static ushort[] ToWords(int[] words)
        {
            var result = new ushort[words.Length];
            for (int i = 0; i < words.Length; i++) result[i] = (ushort)words[i];
            return result;
        }

        /// <summary>
        /// Never more than two: eight additions that do not need each other take four clocks.
        /// </summary>
        [Test]
        public void Eight_additions_take_four_clocks()
        {
            int[] steps = Steps(
                Words(0x5280), Words(0x5281), Words(0x5282), Words(0x5283), Words(0x5284), Words(0x5285), Words(0x5280), Words(0x5281));
            Assert.That(steps, Is.EqualTo(new int[] { 1, 0, 1, 0, 1, 0, 1, 0 }));
        }

        /// <summary>
        /// Section 11.1.2.1.1: after a reset only one instruction runs at a time, until the program sets bit 0 of PCR.
        /// </summary>
        [Test]
        public void One_at_a_time_until_the_program_switches_it_on()
        {
            _cpu.State.PCR &= ~TwoAtATime;
            Assert.That(Steps(Words(0x5280), Words(0x5281)), Is.EqualTo(new int[] { 1, 1 }));
        }

        // ── Waiting for a register (section 10.2, assumption 3) ─────────

        /// <summary>
        /// The text's own example, MULS.L and an index times 4, waits two clocks; the others follow its list.
        /// </summary>
        [TestCase("MULU.L #3,D0 / MOVE.L (A0,D0.L*4),D1", 2, new int[] { 0x4C3C, 0x0000, 0, 3 }, new int[] { 0x2230, 0x0C00 })]
        [TestCase("ADD.L D1,D0 / MOVE.L (A0,D0.L*2),D1", 3, new int[] { 0xD081 }, new int[] { 0x2230, 0x0A00 })]
        [TestCase("ADD.L D1,D0 / MOVE.L (A0,D0.W),D1", 3, new int[] { 0xD081 }, new int[] { 0x2230, 0x0000 })]
        [TestCase("ADDA.L D1,A0 / MOVE.L (A0),D1", 2, new int[] { 0xD1C1 }, new int[] { 0x2210 })]
        [TestCase("MOVEA.L (A1),A0 / MOVE.L (A0),D1", 1, new int[] { 0x2051 }, new int[] { 0x2210 })]
        [TestCase("LEA (8,A1),A0 / MOVE.L (A0),D1", 0, new int[] { 0x41E9, 8 }, new int[] { 0x2210 })]
        [TestCase("MOVE.L (A0)+,D2 / MOVE.L (A0),D1", 0, new int[] { 0x2418 }, new int[] { 0x2210 })]
        [TestCase("MOVEQ #0,D0 / MOVE.L (A0,D0.L),D1", 0, new int[] { 0x7000 }, new int[] { 0x2230, 0x0800 })]
        [TestCase("MOVEQ #0,D0 / MOVE.L (A0,D0.W),D1", 3, new int[] { 0x7000 }, new int[] { 0x2230, 0x0000 })]
        public void An_address_waits_for_a_register_that_was_just_changed(string name, int wait, int[] first, int[] second)
        {
            int[] steps = Steps(ToWords(first), ToWords(second));
            Assert.That(steps[1], Is.EqualTo(1 + wait), name);
        }

        // ── The tables ──────────────────────────────────────────────────

        /// <summary>
        /// Single instructions, each with the number of the table that is named.
        /// </summary>
        [TestCase("10-7 MOVE.L D1,D2", 1, 0x2401)]
        [TestCase("10-7 MOVE.L (A0),(A1)", 2, 0x2290)]
        [TestCase("10-7 MOVE.L (4,A0,D0) in the full format,D2", 2, 0x2430, 0x0120, 0x0004)]
        [TestCase("10-7 MOVE.L ([A0]),D2", 4, 0x2430, 0x0151)]
        [TestCase("10-7 MOVE.L #1,(A0)", 1, 0x20BC, 0, 1)]
        [TestCase("10-7 MOVE.L #1,(8,A0)", 2, 0x217C, 0, 1, 8)]
        [TestCase("10-9 ADD.L (A0),D1", 1, 0xD290)]
        [TestCase("10-9 ADD.L D1,(A0)", 1, 0xD390)]
        [TestCase("10-9 ADDA.L (A0)+,A0", 2, 0xD1D8)]
        [TestCase("10-9 MULU.W D1,D0", 2, 0xC0C1)]
        [TestCase("10-9 MULU.L D1,D0", 2, 0x4C01, 0x0000)]
        [TestCase("10-9 DIVU.W D1,D0", 22, 0x80C1)]
        [TestCase("10-9 DIVU.L D1,D0", 38, 0x4C41, 0x0000)]
        [TestCase("10-9 DIVU.L $4000,D0", 39, 0x4C78, 0x0000, 0x4000)]
        [TestCase("10-10 ADDI.L #1,(8,A0)", 2, 0x06A8, 0, 1, 8)]
        [TestCase("10-10 ADDQ.L #1,(8,A0)", 1, 0x52A8, 8)]
        [TestCase("10-11 NEG.L (A0)", 1, 0x4490)]
        [TestCase("10-11 TAS (A0)", 17, 0x4AD0)]
        [TestCase("10-11 CAS.L D3,D2,(A0)", 19, 0x0ED0, 0x0083)]
        [TestCase("10-13 ROXL.L #1,D0", 1, 0xE390)]
        [TestCase("10-15 BSET #1,(8,A0)", 2, 0x08E8, 1, 8)]
        [TestCase("10-16 BFEXTU (A0){0:8},D1", 6, 0xE9D0, 0x1008)]
        [TestCase("10-16 BFFFO (8,A0){0:8},D1", 9, 0xEDE8, 0x1008, 8)]
        [TestCase("10-16 BFCHG (A0){4:32}", 12, 0xEAD0, 0x0100)]
        [TestCase("10-20 LEA (8,A0),A1", 1, 0x43E8, 8)]
        [TestCase("10-20 PEA (8,A0)", 2, 0x4868, 8)]
        [TestCase("10-20 MOVEM.L (A0),D0-D3", 4, 0x4CD0, 0x000F)]
        [TestCase("10-20 MOVEM.L D0-D3,$4000", 5, 0x48F8, 0x000F, 0x4000)]
        [TestCase("10-21 ADDX.L -(A0),-(A1)", 2, 0xD388)]
        [TestCase("10-22 MOVE SR,D0", 1, 0x40C0)]
        [TestCase("10-24 MOVE.W D0,CCR", 1, 0x44C0)]
        [TestCase("10-24 LINK A6,#-4", 2, 0x4E56, 0xFFFC)]
        [TestCase("10-24 MOVEC VBR,D0", 11, 0x4E7A, 0x0801)]
        [TestCase("10-24 MOVEC CACR,D0", 14, 0x4E7A, 0x0002)]
        [TestCase("10-24 NOP", 9, 0x4E71)]
        [TestCase("10-25 FMOVE.X FP0,FP1", 1, 0xF200, 0x0080)]
        [TestCase("10-25 FMOVE.L D0,FP1", 6, 0xF200, 0x4080)]
        [TestCase("10-25 FMOVE.D FP1,(A0)", 1, 0xF210, 0x7480)]
        [TestCase("10-25 FMOVEM.X (A0),FP0-FP1", 7, 0xF210, 0xD0C0)]
        public void An_instruction_takes_the_clocks_of_its_table(string name, int clocks, params int[] words)
        {
            _cpu.State.D1 = 4;
            _cpu.State.D2 = 0x4400;                                          // what CAS finds and writes
            _cpu.State.D3 = 0x4400;
            Assert.That(Steps(ToWords(words)), Is.EqualTo(new int[] { clocks }), name);
            Assert.That(_cpu.State.PC, Is.EqualTo(Program + 8 + (uint)words.Length * 2), "the instruction and no trap");
        }

        /// <summary>
        /// Table 10-25: a division of 37 clocks leaves the integer pipelines free. The next floating point instruction waits
        /// for what is left of it.
        /// </summary>
        [Test]
        public void Integer_instructions_run_beside_a_division()
        {
            _cpu.State.Fpu.WriteFP(0, 2.0);
            int[] steps = Steps(Words(0xF200, 0x00A0), Words(Alone), Words(Alone), Words(Alone), Words(0xF200, 0x0522));
            Assert.That(steps, Is.EqualTo(new int[] { 1, 1, 1, 1, 37 - 4 + 1 }));
            Assert.That(Sum(steps), Is.EqualTo(37 + 1));
        }

        /// <summary>
        /// Section 10.2, assumption 5: one clock more for a read that is not aligned, two for a write or for a read and
        /// write of one operand. A double is aligned at an address that divides by eight, an extended by four.
        /// </summary>
        [TestCase("MOVE.L (A0),D0", 0x4004u, 1, 0x2010)]
        [TestCase("MOVE.L (A0),D0", 0x4002u, 1 + 1, 0x2010)]
        [TestCase("MOVE.L (A0),D0", 0x4001u, 1 + 1, 0x2010)]
        [TestCase("MOVE.W (A0),D0", 0x4002u, 1, 0x3010)]
        [TestCase("MOVE.W (A0),D0", 0x4001u, 1 + 1, 0x3010)]
        [TestCase("MOVE.W (A0),D0", 0x4003u, 1 + 1, 0x3010)]
        [TestCase("MOVE.B (A0),D0", 0x4003u, 1, 0x1010)]
        [TestCase("MOVE.L D0,(A0)", 0x4002u, 1 + 2, 0x2080)]
        [TestCase("MOVE.L D0,(A0)", 0x4003u, 1 + 2, 0x2080)]
        [TestCase("MOVE.W D0,(A0)", 0x4001u, 1 + 2, 0x3080)]
        [TestCase("ADD.L D1,(A0)", 0x4002u, 1 + 2, 0xD390)]
        [TestCase("ADD.L D1,(A0)", 0x4001u, 1 + 2, 0xD390)]
        [TestCase("MOVE.L (A0),(A1)", 0x4002u, 2 + 1, 0x2290)]
        [TestCase("MOVEM.L (A0),D0-D3", 0x4002u, 4 + 4, 0x4CD0, 0x000F)]
        [TestCase("FMOVE.D (A0),FP1", 0x4008u, 1, 0xF210, 0x5480)]
        [TestCase("FMOVE.D (A0),FP1", 0x4004u, 1 + 1, 0xF210, 0x5480)]
        [TestCase("FMOVE.D (A0),FP1", 0x4002u, 1 + 1, 0xF210, 0x5480)]
        [TestCase("FMOVE.X (A0),FP1", 0x4004u, 3, 0xF210, 0x4880)]
        [TestCase("FMOVE.X (A0),FP1", 0x4002u, 3 + 1, 0xF210, 0x4880)]
        [TestCase("FMOVE.D FP1,(A0)", 0x4004u, 1 + 2, 0xF210, 0x7480)]
        public void An_operand_that_is_not_aligned_takes_longer(string name, uint address, int clocks, params int[] words)
        {
            _cpu.State.A0 = address;
            Assert.That(Steps(ToWords(words)), Is.EqualTo(new int[] { clocks }), name);
        }

        /// <summary>
        /// The manual gives those clocks for cached pages. In a page that is not cached the operand has its bus cycles: two
        /// of two clocks here.
        /// </summary>
        [Test]
        public void An_operand_that_is_not_cached_has_only_its_bus_cycles()
        {
            Mc68040Mmu.WriteBlock(ref _cpu.State, ref _cpu.State.DTT0, 0x00FF_C040);
            _cpu.State.A0 = 0x4002;
            Assert.That(Steps(Words(0x2010)), Is.EqualTo(new int[] { 1 + (2 * 2) }));
        }

        // ── Branches (table 10-17) ──────────────────────────────────────

        /// <summary>
        /// A branch backward takes 3 clocks the first time it is taken, none when the branch cache predicts it, and 7 when
        /// the loop ends against the prediction.
        /// </summary>
        [Test]
        public void A_loop_costs_no_clock_for_its_branch_until_it_ends()
        {
            // SUBQ.L #1,D0 / BNE back to it
            int[] branches = Loop(Words(0x5380), 0x66FC, 4);
            Assert.That(branches, Is.EqualTo(new int[] { 3, 0, 0, 7 }));
        }

        /// <summary>
        /// Without the branch cache each of them takes what table 10-17 has for "not predicted, backward".
        /// </summary>
        [Test]
        public void Without_the_branch_cache_a_loop_takes_3_clocks_for_each_branch()
        {
            _cpu.State.CACR &= ~BranchCache;
            Assert.That(Loop(Words(0x5380), 0x66FC, 4), Is.EqualTo(new int[] { 3, 3, 3, 7 }));
        }

        /// <summary>
        /// CABC, bit 22 of CACR, takes all branches out of the cache.
        /// </summary>
        [Test]
        public void Clearing_the_branch_cache_forgets_the_loop()
        {
            Loop(Words(0x5380), 0x66FC, 4);
            _bus.WriteWord(0x2000, 0x4E7B);
            _bus.WriteWord(0x2002, 0x1002);                                  // MOVEC D1,CACR
            _cpu.State.D1 = BothCaches | BranchCache | 0x0040_0000;
            _cpu.State.PC = 0x2000;
            _cpu.ExecuteOne();
            Assert.That(Loop(Words(0x5380), 0x66FC, 4)[0], Is.EqualTo(3));
        }

        /// <summary>
        /// Figure 5-5 and its text: the two bits that clear the branch cache always read 0, the others come back.
        /// </summary>
        [Test]
        public void The_bits_that_clear_the_branch_cache_read_0()
        {
            _bus.WriteWord(Program, 0x4E7B);
            _bus.WriteWord(Program + 2, 0x1002);                             // MOVEC D1,CACR
            _bus.WriteWord(Program + 4, 0x4E7A);
            _bus.WriteWord(Program + 6, 0x2002);                             // MOVEC CACR,D2
            _cpu.State.D1 = BothCaches | BranchCache | 0x0060_0000;
            _cpu.State.PC = Program;
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            Assert.That(_cpu.State.D2, Is.EqualTo(BothCaches | BranchCache));
        }

        /// <summary>
        /// A branch to itself cannot stand still: the clock has to go on, or no interrupt would ever come.
        /// </summary>
        [Test]
        public void A_branch_to_itself_takes_time()
        {
            _bus.WriteWord(Program, 0x60FE);
            _cpu.State.PC = Program;
            int clocks = 0;
            for (int i = 0; i < 1000; i++) clocks += _cpu.ExecuteOne();
            Assert.That(clocks, Is.GreaterThanOrEqualTo(500));
        }

        // Runs a loop with D0 as its counter. Gives the clocks of its branch in each round.
        private int[] Loop(ushort[] body, ushort branch, uint rounds)
        {
            for (int i = 0; i < body.Length; i++) _bus.WriteWord(Program + (uint)i * 2, body[i]);
            _bus.WriteWord(Program + (uint)body.Length * 2, branch);
            Read(Program);
            _cpu.State.D0 = rounds;
            _cpu.State.PC = Program;
            var clocks = new int[rounds];
            for (int i = 0; i < rounds; i++)
            {
                _cpu.ExecuteOne();
                clocks[i] = _cpu.ExecuteOne();
            }
            return clocks;
        }

        // Puts the line of the loop in the instruction cache: two instructions that run alone, in the same line.
        private void Read(uint line)
        {
            _bus.WriteWord(line + 12, Alone);
            _cpu.State.PC = line + 12;
            _cpu.ExecuteOne();
        }

        // ── Exceptions (table 10-26) ────────────────────────────────────

        /// <summary>
        /// TRAP takes 19 clocks beside its bus cycles, a division by zero 20.
        /// </summary>
        [TestCase(0x4E40, 19)]
        [TestCase(0x80C2, 20)]                                               // DIVU.W D2,D0 with D2 = 0
        public void An_exception_takes_the_clocks_of_table_10_26(int opcode, int clocks)
        {
            _bus.WriteWord(0x8000, 0x4E73);
            _bus.WriteWord(Program, (ushort)opcode);
            _cpu.State.D2 = 0;
            _cpu.State.PC = Program;
            _cpu.ExecuteOne();                                               // both caches are filled
            _cpu.ExecuteOne();
            _cpu.State.PC = Program;
            // The vector is not in the cache again: see the reads of the exception in the 68040's test.
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(clocks + 2));
        }
    }
}
