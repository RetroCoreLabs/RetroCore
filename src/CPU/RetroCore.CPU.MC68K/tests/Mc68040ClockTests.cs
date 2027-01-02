//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The clocks of the MC68040 against the examples and the tables of its manual: Motorola, "M68040 User's Manual",
    /// section 10. Every access is a hit in the caches, as the tables assume.
    /// </summary>
    [TestFixture]
    [Timeout(20000)]
    public sealed class Mc68040ClockTests
    {
        private const uint Program = 0x1000;

        // TRAPF, a single-clock instruction that does nothing (page 10-5).
        private const ushort OneClock = 0x51FC;
        private const ushort Abcd = 0xC300;                                  // ABCD D0,D1
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        // No waits; the bus cycles themselves are counted by the processor.
        private sealed class NoWaits : ICpuAccessClock
        {
            public int BeforeAccess(int clocks, uint address, bool isWrite) => 0;

            public void AfterInstruction(int clocks)
            {
            }

            public bool Is32BitsWide(uint address) => true;
        }

        /// <summary>
        /// A 68040 with both caches on and filled: pointers to memory in A0 to A6.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            for (uint vector = 0; vector < 64; vector++) _bus.WriteLong(vector * 4, 0x8000);
            _bus.WriteLong(0, 0x0000_5000);
            _bus.WriteLong(4, Program);
            _cpu = new MC68KCpu(_bus, CpuLevel.M68040);
            _cpu.AttachAccessClock(new NoWaits());
            _cpu.Reset();
            ref CpuState s = ref _cpu.State;
            Mc68040Mmu.WriteBlock(ref s, ref s.DTT0, 0x00FF_C020);           // all memory copyback
            s.CACR = 0x8000_8000;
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

        // Runs the instructions once to fill the caches, and then again between instructions of one clock. Gives the clocks
        // that the instructions make the stream longer.
        private int Clocks(params ushort[][] instructions)
        {
            return Clocks(0, instructions);
        }

        private int Clocks(int first, params ushort[][] instructions)
        {
            var words = new System.Collections.Generic.List<ushort> { OneClock, OneClock, OneClock };
            for (int i = 0; i < instructions.Length; i++) words.AddRange(instructions[i]);
            for (int i = 0; i < 4; i++) words.Add(OneClock);
            for (int i = 0; i < words.Count; i++) _bus.WriteWord(Program + (uint)i * 2, words[i]);

            CpuState before = _cpu.State;
            RunAll(0, instructions.Length);
            uint data7 = before.D7;
            before.DataCache = _cpu.State.DataCache;
            before.InstructionCache = _cpu.State.InstructionCache;
            _cpu.State = before;
            _cpu.State.D7 = data7;
            return RunAll(first, instructions.Length);
        }

        // The clocks from the end of the third TRAPF, or of a later instruction, to the end of the last TRAPF but one; the
        // three TRAPF behind are one clock each. What an instruction hides from the stream is seen in them.
        private int RunAll(int first, int count)
        {
            _cpu.State.PC = Program;
            for (int i = 0; i < 3 + first; i++) _cpu.ExecuteOne();
            int clocks = 0;
            for (int i = first; i < count + 3; i++) clocks += _cpu.ExecuteOne();
            return clocks - 3;
        }

        private static ushort[] Words(params ushort[] words) => words;

        // ── The examples of section 10.2 ────────────────────────────────

        /// <summary>
        /// Figure 10-1: MOVE.L $4000,D0 / ADDQ.L #1,D0 / MOVE.L D0,$4000 take a clock each.
        /// </summary>
        [Test]
        public void Figure_10_1_three_instructions_take_three_clocks()
        {
            int clocks = Clocks(Words(0x2038, 0x4000), Words(0x5280), Words(0x21C0, 0x4000));
            Assert.That(clocks, Is.EqualTo(3));
        }

        /// <summary>
        /// Figure 10-2: LEA $24(PC),A1 is 4 clocks in the first stage and "3L + 1" in the last, and ABCD D0,D1 is 1 and 3.
        /// The base time of the LEA is in C7 and the ABCD in C8 to C10, after the last instruction of one clock in C3.
        /// The text beside it says eight clocks; the figure has seven.
        /// </summary>
        [Test]
        public void Figure_10_2_lea_then_abcd()
        {
            Assert.That(Clocks(Words(0x43FA, 0x0024), Words(Abcd)), Is.EqualTo(7));
        }

        /// <summary>
        /// Figure 10-2 and its text: in the order ABCD, LEA the lead time of the LEA hides behind the ABCD, and the two take
        /// five clocks.
        /// </summary>
        [Test]
        public void Figure_10_2_abcd_then_lea()
        {
            Assert.That(Clocks(Words(Abcd), Words(0x43FA, 0x0024)), Is.EqualTo(5));
        }

        /// <summary>
        /// Figure 10-3: ABCD D0,D1 is in the last stage in C4 to C6 and ADD.L 4(A0,D3),D2, which the figure gives 5 clocks
        /// and "1L + 4", in C7 to C10; the next instruction follows in C11. Its table (page 10-13) has 3 and 3 for the brief
        /// format; 5 and "1L + 4" is the line with the PC, so that is run here.
        /// </summary>
        [Test]
        public void Figure_10_3_locked_stages()
        {
            _cpu.State.D3 = 0x3000;
            int clocks = Clocks(Words(Abcd), Words(0xD4BB, 0x3804));         // ADD.L 4(PC,D3.L),D2
            Assert.That(clocks, Is.EqualTo(3 + 4));
        }

        // ── One instruction at a time ───────────────────────────────────

        /// <summary>
        /// Single instructions between instructions of one clock, with what they make the stream longer, worked out by hand
        /// from the page that is named: the lead time and the clocks after it, or the clocks in the first stage when that is
        /// more.
        /// </summary>
        [TestCase("10-9 MOVE.L D1,D2", 1, 0x2401)]
        [TestCase("10-9 MOVE.L (A0),D2", 1, 0x2410)]
        [TestCase("10-9 MOVE.L (A0)+,(A1)+", 2, 0x22D8)]
        [TestCase("10-9 MOVE.L (A0),(A1)", 1, 0x2290)]
        [TestCase("10-9 MOVE.L (8,A0),(8,A1)", 2, 0x2368, 0x0008, 0x0008)]
        [TestCase("10-9 MOVE.L (4,PC),D2", 3, 0x243A, 0x0004)]
        [TestCase("10-9 MOVE.L #1,$4000", 2, 0x21FC, 0x0000, 0x0001, 0x4000)]
        [TestCase("10-9 MOVE.L (0,A0,D0),D2", 3, 0x2430, 0x0000)]
        [TestCase("10-9 MOVE.L ([A0]),D2", 10, 0x2430, 0x0151)]
        [TestCase("10-9 MOVE.L (4,A0,D0) in the full format,D2", 7, 0x2430, 0x0120, 0x0004)]
        [TestCase("10-10 MOVE.L (0,A0,D0),(0,A1,D0)", 8, 0x23B0, 0x0000, 0x0000)]
        [TestCase("10-10 MOVE.L D1,([A1])", 10, 0x2381, 0x0151)]
        [TestCase("10-11 MOVEQ #1,D1", 1, 0x7201)]
        [TestCase("10-11 ABCD D0,D1", 3, 0xC300)]
        [TestCase("10-11 ABCD -(A0),-(A1)", 4, 0xC308)]
        [TestCase("10-11 ADDX.L -(A0),-(A1)", 3, 0xD388)]
        [TestCase("10-11 EXG D0,D1", 1, 0xC141)]
        [TestCase("10-11 EXG A0,A1", 2, 0xC149)]
        [TestCase("10-11 EXT.W D0", 2, 0x4880)]
        [TestCase("10-11 EXT.L D0", 1, 0x48C0)]
        [TestCase("10-11 MOVE USP,A0", 3, 0x4E68)]
        [TestCase("10-11 MOVEC VBR,D0", 11, 0x4E7A, 0x0801)]
        [TestCase("10-11 NOP", 8, 0x4E71)]
        [TestCase("10-12 SWAP D0", 2, 0x4840)]
        [TestCase("10-12 TRAPV", 5, 0x4E76)]
        [TestCase("10-13 ADD.L D0,D1", 1, 0xD280)]
        [TestCase("10-13 ADDA.L D0,A1", 2, 0xD3C0)]
        [TestCase("10-13 ADDA.L A0,A1", 1, 0xD3C8)]
        [TestCase("10-13 ADD.L (A0)+,D1", 1, 0xD298)]
        [TestCase("10-13 ADDI.L #1,(A0)+", 2, 0x0698, 0x0000, 0x0001)]
        [TestCase("10-13 TST.L (A0)", 1, 0x4A90)]
        [TestCase("10-14 ADDQ.L #1,(A0)+", 2, 0x5298)]
        [TestCase("10-14 ASL.L #1,D0", 3, 0xE380)]
        [TestCase("10-14 ASL.L D1,D0", 4, 0xE3A0)]
        [TestCase("10-14 LSR.L #1,D0", 2, 0xE288)]
        [TestCase("10-14 LSR.L D1,D0", 3, 0xE2A8)]
        [TestCase("10-15 BSET #1,D0", 3, 0x08C0, 0x0001)]
        [TestCase("10-15 BSET D1,D0", 4, 0x03C0)]
        [TestCase("10-15 BFEXTU D0{0:8},D1", 4, 0xE9C0, 0x1008)]
        [TestCase("10-15 BFEXTU D0{D1:8},D1", 5, 0xE9C0, 0x1848)]
        [TestCase("10-15 BFEXTU (A0){0:8},D1", 9, 0xE9D0, 0x1008)]
        [TestCase("10-15 BFEXTU (A0){28:8},D1", 11, 0xE9D0, 0x1708)]
        [TestCase("10-17 BTST #1,D0", 1, 0x0800, 0x0001)]
        [TestCase("10-17 BTST D1,D0", 2, 0x0300)]
        [TestCase("10-19 CMPI.L #1,(A0)+", 2, 0x0C98, 0x0000, 0x0001)]
        [TestCase("10-20 DIVU.W #7,D0", 27, 0x80FC, 0x0007)]
        [TestCase("10-20 DIVU.L D1,D0", 44, 0x4C41, 0x0000)]
        [TestCase("10-21 LEA (A0),A1", 1, 0x43D0)]
        [TestCase("10-21 LEA (8,A0),A1", 2, 0x43E8, 0x0008)]
        [TestCase("10-22 MOVE SR,D0", 3, 0x40C0)]
        [TestCase("10-22 MOVE (A0),CCR", 2, 0x44D0)]
        [TestCase("10-23 MOVEA.W (A0),A1", 2, 0x3250)]
        [TestCase("10-23 MOVEM.L (A0),D0-D3", 1 + 2 + 4 + 1, 0x4CD0, 0x000F)]
        [TestCase("10-23 MOVEM.L D0-D3/A0-A1,-(A6)", 1 + 1 + 4 + 2, 0x48E6, 0xF0C0)]
        [TestCase("10-25 MULU.W D1,D0", 14, 0xC0C1)]
        [TestCase("10-25 MULS.W D1,D0", 16, 0xC1C1)]
        [TestCase("10-25 MULU.L D1,D0", 20, 0x4C01, 0x0000)]
        [TestCase("10-26 PEA (A0)", 2, 0x4850)]
        [TestCase("10-26 ROL.L #1,D0", 3, 0xE398)]
        [TestCase("10-27 ROXL.L #1,D0", 5, 0xE390)]
        [TestCase("10-27 SEQ D0", 2, 0x57C0)]
        [TestCase("10-29 FNOP", 6, 0xF280, 0x0000)]
        [TestCase("10-30 FADD FP0,FP1", 3, 0xF200, 0x00A2)]
        [TestCase("10-30 FMOVE.D (A0),FP1", 2, 0xF210, 0x5480)]
        public void An_instruction_makes_the_stream_longer_by(string page, int clocks, params int[] words)
        {
            _cpu.State.D1 = 4;
            _bus.WriteLong(0x4000, 0x4400);
            var instruction = new ushort[words.Length];
            for (int i = 0; i < words.Length; i++) instruction[i] = (ushort)words[i];
            Assert.That(Clocks(instruction), Is.EqualTo(clocks), page);
            Assert.That(_cpu.State.PC, Is.EqualTo(Program + 12 + (uint)words.Length * 2), "the instruction and no trap");
        }

        /// <summary>
        /// Page 10-11: MOVE16 (Ax)+,(Ay)+ is 6 clocks in the first stage and "1L + 7" in the last. It does not put its line
        /// into the cache, so it also has eight bus cycles of two clocks each time.
        /// </summary>
        [Test]
        public void Move16_takes_8_clocks_and_two_lines_of_bus_cycles()
        {
            Assert.That(Clocks(Words(0xF620, 0x9000)), Is.EqualTo(8 + 8 * 2));
        }

        /// <summary>
        /// Page 10-12, note d: a MOVE16 right behind another has eight clocks more in both stages. One with another
        /// instruction between has not.
        /// </summary>
        [Test]
        public void Move16_behind_another_takes_8_clocks_more()
        {
            // The lead clock of "1L + 7" is hidden behind the one before, so the next one takes 7 clocks and the 8 more.
            int one = Clocks(Words(0xF620, 0x9000));
            const int Next = 7 + 8 + (8 * 2);
            Assert.That(Clocks(Words(0xF620, 0x9000), Words(0xF620, 0x9000)), Is.EqualTo(one + Next), "two");
            Assert.That(Clocks(Words(0xF620, 0x9000), Words(0xF620, 0x9000), Words(0xF620, 0x9000)), Is.EqualTo(one + (2 * Next)), "three");

            int apart = Clocks(Words(0xF620, 0x9000), Words(OneClock), Words(0xF620, 0x9000));
            Assert.That(apart, Is.EqualTo(one + 1 + 7 + (8 * 2)), "one clock between");
        }

        /// <summary>
        /// Page 10-11: a branch that is taken has 2 clocks and one that is not has 3; DBcc has 3 when it branches and 4 when
        /// not.
        /// </summary>
        [TestCase(0x6602, true, 2)]                                          // BNE
        [TestCase(0x6602, false, 3)]
        [TestCase(0x6002, false, 2)]                                         // BRA
        public void A_branch_that_is_taken_is_shorter(int opcode, bool isTaken, int clocks)
        {
            // Zero clear for BNE taken.
            _cpu.State.NotZFlag = isTaken ? 1 : 0;
            Assert.That(Clocks(Words((ushort)opcode, OneClock)), Is.EqualTo(clocks));
        }

        /// <summary>
        /// Page 10-11, DBcc: 3 clocks while it branches, 4 when the counter has run out or the condition is true.
        /// </summary>
        [TestCase(0x51C8, 1u, 3)]
        [TestCase(0x51C8, 0u, 4)]
        [TestCase(0x50C8, 1u, 4)]
        public void Dbcc_takes_by_how_it_ends(int opcode, uint counter, int clocks)
        {
            _cpu.State.D0 = counter;
            Assert.That(Clocks(Words((ushort)opcode, 0x0002)), Is.EqualTo(clocks));
        }

        /// <summary>
        /// Page 10-25 and section 10.1: MULU.W has one clock in the first stage and 14 in the last, so the long lead time of
        /// JMP (4,PC), "5L + 1", hides behind it.
        /// </summary>
        [Test]
        public void A_lead_time_hides_behind_a_long_multiply()
        {
            Assert.That(Clocks(Words(0xC0C1), Words(0x4EFA, 0x0002)), Is.EqualTo(14 + 1));
        }

        /// <summary>
        /// Section 10.3: CINVA takes 9 clocks, CINVP 266 and CPUSHL of a line that is not there 6.
        /// </summary>
        [TestCase(0xF4D8, 9)]
        [TestCase(0xF4D0, 266)]
        [TestCase(0xF468, 6)]
        public void Cache_instructions_take_the_times_of_tables_10_3_and_10_4(int opcode, int clocks)
        {
            WriteAndRun((ushort)opcode, out int counted);
            // The instruction itself comes from memory once more, because the cache may be empty: only its own step counts.
            Assert.That(counted, Is.EqualTo(clocks));
        }

        private void WriteAndRun(ushort opcode, out int clocks)
        {
            _bus.WriteWord(Program, OneClock);
            _bus.WriteWord(Program + 2, OneClock);
            _bus.WriteWord(Program + 4, opcode);
            _cpu.State.A0 = 0x4F00;
            _cpu.State.PC = Program;
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            clocks = _cpu.ExecuteOne();
        }

        // ── Exceptions ──────────────────────────────────────────────────

        /// <summary>
        /// Page 10-12: TRAP #n takes 16 clocks, and RTE of its frame (format 0) 13 in the last stage.
        /// </summary>
        [Test]
        public void Trap_takes_16_clocks_besides_its_bus_cycles_and_rte_13()
        {
            _bus.WriteWord(0x8000, 0x4E73);
            _bus.WriteWord(Program, 0x4E40);
            _cpu.State.PC = Program;
            _cpu.ExecuteOne();                                               // both parts of the caches are filled
            _cpu.ExecuteOne();
            _cpu.State.PC = Program;
            int trap = _cpu.ExecuteOne();
            int back = _cpu.ExecuteOne();
            // The stack is in the cache after the RTE; the vector is not, and is one bus cycle of two clocks.
            Assert.That(trap, Is.EqualTo(16 + 2));
            Assert.That(back, Is.EqualTo(13));
        }

        // ── The floating point unit ─────────────────────────────────────

        /// <summary>
        /// Section 10.7.3: FADD has 3 clocks in each of the stages, so a row of them takes 3 clocks each.
        /// </summary>
        [Test]
        public void Additions_of_other_registers_follow_every_three_clocks()
        {
            ushort[] first = Words(0xF200, 0x00A2);                          // FADD FP0,FP1
            ushort[] second = Words(0xF200, 0x0122);                         // FADD FP0,FP2
            ushort[] third = Words(0xF200, 0x01A2);                          // FADD FP0,FP3
            int two = Clocks(first, second);
            int three = Clocks(first, second, third);
            Assert.That(three - two, Is.EqualTo(3));
        }

        /// <summary>
        /// Section 9.1: instructions overlap as long as they do not need each other's registers. The second FADD needs the
        /// sum of the first and waits for all its stages: 2, 3 and 2 clocks.
        /// </summary>
        [Test]
        public void An_addition_that_needs_the_last_sum_waits_for_it()
        {
            ushort[] first = Words(0xF200, 0x00A2);                          // FADD FP0,FP1
            ushort[] second = Words(0xF200, 0x0522);                         // FADD FP1,FP2
            Assert.That(Clocks(first, second) - Clocks(first), Is.EqualTo(7));
        }

        /// <summary>
        /// Section 9.1: the integer unit works while the floating point unit divides. FDIV is long in its execution stage
        /// (37.5 clocks), and ten instructions of one clock hide behind it.
        /// </summary>
        [Test]
        public void Integer_instructions_hide_behind_a_division()
        {
            ushort[] divide = Words(0xF200, 0x00A0);                         // FDIV FP0,FP1
            ushort[] after = Words(0xF200, 0x0522);                          // FADD FP1,FP2
            ushort[] tenWords = new ushort[10];
            Array.Fill(tenWords, OneClock);
            _cpu.State.Fpu.WriteFP(0, 2.0);
            int alone = Clocks(divide, after);
            var ten = new ushort[12][];
            ten[0] = divide;
            for (int i = 1; i <= 10; i++) ten[i] = Words(OneClock);
            ten[11] = after;
            Assert.That(Clocks(ten), Is.EqualTo(alone));
            Assert.That(alone, Is.GreaterThan(38));
        }
    }
}
