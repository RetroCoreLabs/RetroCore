//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The clocks of the MC68030 against the tables and the worked examples of its manual: Motorola,
    /// "MC68030 Enhanced 32-Bit Microprocessor User's Manual", third edition 1990, section 11.
    /// </summary>
    [TestFixture]
    [Timeout(20000)]
    public sealed class Mc68030ClockTests
    {
        private const uint Program = 0x1000;
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        /// <summary>
        /// A 68030 that counts its own clocks, with pointers to memory in A0 to A6 and small numbers in the
        /// data registers.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            for (uint vector = 0; vector < 64; vector++) _bus.WriteLong(vector * 4, 0x8000);
            _bus.WriteLong(0, 0x00010000);
            _bus.WriteLong(4, Program);
            _cpu = new MC68KCpu(_bus, CpuLevel.M68030) { CountsMc68030Clocks = true };
            _cpu.Reset();
            ref CpuState s = ref _cpu.State;
            s.A0 = 0x4000;
            s.A1 = 0x4100;
            s.A2 = 0x4200;
            s.A3 = 0x4300;
            s.A4 = 0x4400;
            s.A5 = 0x4500;
            s.A6 = 0x4600;
            for (uint address = 0x4000; address < 0x4800; address += 4) _bus.WriteLong(address, 0x4400);
            s.D1 = 4;
            s.D2 = 2;
            s.D7 = 3;
        }

        // Writes a program and runs a number of its instructions; gives the clocks of all of them.
        private int Run(int instructions, params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++) _bus.WriteWord(Program + (uint)i * 2, words[i]);
            _cpu.State.PC = Program;
            int clocks = 0;
            for (int i = 0; i < instructions; i++) clocks += _cpu.ExecuteOne();
            return clocks;
        }

        /// <summary>
        /// The example of page 11-13: ADD.L -(A1),D1 / AND.L D1,([A2]) / MOVE.L (A6),(8,A1) / TAS (A3)+ /
        /// NEG D3 take 40 clocks.
        /// </summary>
        [Test]
        public void Example_of_page_11_13_takes_40_clocks()
        {
            Assert.That(Run(5, 0xD2A1, 0xC3B2, 0x0151, 0x2356, 0x0008, 0x4ADB, 0x4443), Is.EqualTo(40));
            Assert.That(_cpu.State.PC, Is.EqualTo(Program + 14), "the five instructions and no trap");
        }

        /// <summary>
        /// The example of page 11-14: EORI.W #$400,-(A1) / ADDI.L #$6000FF,D1 take 12 clocks. The head of the
        /// second runs on into its operation.
        /// </summary>
        [Test]
        public void Example_of_page_11_14_takes_12_clocks()
        {
            Assert.That(Run(2, 0x0A61, 0x0400, 0x0681, 0x0060, 0x00FF), Is.EqualTo(12));
        }

        /// <summary>
        /// The example of page 11-15: MULU.L D7,D1:D2 / BFCLR $6000{0:8} / DIVS.L #$10000,D3:D4 take 160
        /// clocks.
        /// </summary>
        [Test]
        public void Example_of_page_11_15_takes_160_clocks()
        {
            Assert.That(Run(3, 0x4C07, 0x2401, 0xECF8, 0x0008, 0x6000, 0x4C7C, 0x4803, 0x0001, 0x0000), Is.EqualTo(160));
            Assert.That(_cpu.State.PC, Is.EqualTo(Program + 18));
        }

        /// <summary>
        /// Instructions of every table, one at a time after a NOP (which has no tail): the head, tail and
        /// clocks of the address and the operation together, worked out by hand from the page that is named.
        /// </summary>
        // MOVE (11-37, 11-38) with the fetch of the source (11-26, 11-27).
        [TestCase("11-37 MOVE.L D1,D2", 2, 0, 2, 0x2401)]
        [TestCase("11-37 MOVEA.L A1,A2", 2, 0, 2, 0x2449)]
        [TestCase("11-37 MOVE.L (A0),D2", 1, 0, 5, 0x2410)]
        [TestCase("11-37 MOVE.L (A0)+,D2", 0, 0, 5, 0x2418)]
        [TestCase("11-37 MOVE.L D1,(A0)", 0, 1, 3, 0x2081)]
        [TestCase("11-37 MOVE.L D1,(A0)+", 0, 1, 3, 0x20C1)]
        [TestCase("11-37 MOVE.L D1,-(A0)", 0, 2, 4, 0x2101)]
        [TestCase("11-37 MOVE.L D1,(8,A0)", 2, 0, 4, 0x2141, 0x0008)]
        [TestCase("11-37 MOVE.L D1,$4000.L", 0, 0, 6, 0x23C1, 0x0000, 0x4000)]
        [TestCase("11-37 MOVE.L (A0)+,(A1)+", 0, 0, 6, 0x22D8)]
        [TestCase("11-37 MOVE.L (8,A0),(8,A1)", 2, 0, 6, 0x2368, 0x0008, 0x0008)]
        [TestCase("11-26 MOVE.W #1,D2", 2, 0, 4, 0x343C, 0x0001)]
        [TestCase("11-26 MOVE.L #1,D2", 4, 0, 6, 0x243C, 0x0000, 0x0001)]
        [TestCase("11-37 MOVE.L (4,A0,D2.L),(4,A1,D2.L)", 4, 0, 10, 0x23B0, 0x2804, 0x2804)]
        [TestCase("11-27 MOVE.L ([4,A0],D2.L),D3", 2, 0, 12, 0x2630, 0x2925, 0x0004)]
        [TestCase("11-38 MOVE.L D1,([A0])", 4, 0, 10, 0x2181, 0x0151)]
        [TestCase("11-38 MOVE.L (4,A0,D2.L),([A1])", 4, 0, 14, 0x23B0, 0x2804, 0x0151)]
        [TestCase("11-38 MOVE.L ([A0]),(4,A1,D2.L)", 4, 0, 16, 0x23B0, 0x0151, 0x2804)]
        // Special moves (11-39) with the calculation of the address and its second word (11-33).
        [TestCase("11-39 EXG D1,D2", 4, 0, 4, 0xC342)]
        [TestCase("11-39 SWAP D1", 4, 0, 4, 0x4841)]
        [TestCase("11-39 MOVEC VBR,D1", 6, 0, 6, 0x4E7A, 0x1801)]
        [TestCase("11-39 MOVEC D1,CACR", 4, 0, 12, 0x4E7B, 0x1002)]
        [TestCase("11-39 MOVEC D1,VBR", 6, 0, 6, 0x4E7B, 0x4801)]
        [TestCase("11-39 MOVE SR,D1", 2, 0, 4, 0x40C1)]
        [TestCase("11-39 MOVE D1,CCR", 4, 0, 4, 0x44C1)]
        [TestCase("11-39 MOVEM.L (A0)+,3 registers", 2, 0, 24, 0x4CD8, 0x0700)]
        [TestCase("11-39 MOVEM.L 5 registers,-(A0)", 4, 0, 16, 0x48E0, 0xF800)]
        [TestCase("11-39 MOVEP.L D1,(8,A0)", 4, 0, 14, 0x03C8, 0x0008)]
        [TestCase("11-39 MOVEP.W (8,A0),D1", 2, 0, 10, 0x0308, 0x0008)]
        // Arithmetic (11-40, 11-41) and immediates (11-42).
        [TestCase("11-40 ADD.L D1,D2", 2, 0, 2, 0xD481)]
        [TestCase("11-40 ADDA.W D1,A2", 4, 0, 4, 0xD4C1)]
        [TestCase("11-40 ADDA.L D1,A2", 2, 0, 2, 0xD5C1)]
        [TestCase("11-40 ADD.L D1,(A0)", 1, 1, 6, 0xD390)]
        [TestCase("11-41 CMPA.L A1,A2", 4, 0, 4, 0xB5C9)]
        [TestCase("11-41 CMP.W (A0)+,D1", 0, 0, 5, 0xB258)]
        [TestCase("11-41 MULU.W D1,D2", 2, 0, 28, 0xC4C1)]
        [TestCase("11-41 DIVU.W D1,D2", 2, 0, 44, 0x84C1)]
        [TestCase("11-41 DIVS.W D1,D2", 2, 0, 56, 0x85C1)]
        [TestCase("11-42 MOVEQ #1,D2", 2, 0, 2, 0x7401)]
        [TestCase("11-42 ADDQ.L #1,D2", 2, 0, 2, 0x5282)]
        [TestCase("11-42 SUBQ.L #1,(A0)", 1, 1, 6, 0x5390)]
        [TestCase("11-42 ANDI.W #1,D2", 4, 0, 4, 0x0242, 0x0001)]
        [TestCase("11-42 CMPI.L #1,(8,A0)", 4, 0, 8, 0x0CA8, 0x0000, 0x0001, 0x0008)]
        // Decimal and extended (11-43), single operands (11-44).
        [TestCase("11-43 ABCD -(A1),-(A2)", 2, 1, 13, 0xC509)]
        [TestCase("11-43 ADDX.L D1,D2", 2, 0, 2, 0xD581)]
        [TestCase("11-43 SUBX.L -(A1),-(A2)", 2, 1, 9, 0x9589)]
        [TestCase("11-43 CMPM.B (A1)+,(A2)+", 0, 0, 8, 0xB509)]
        [TestCase("11-43 PACK D1,D2,#0", 6, 0, 6, 0x8541, 0x0000)]
        [TestCase("11-43 UNPK D1,D2,#0", 8, 0, 8, 0x8581, 0x0000)]
        [TestCase("11-44 CLR.L D1", 2, 0, 2, 0x4281)]
        [TestCase("11-44 CLR.L (A0)", 2, 1, 5, 0x4290)]
        [TestCase("11-44 EXT.L D1", 4, 0, 4, 0x48C1)]
        [TestCase("11-44 EXTB.L D1", 4, 0, 4, 0x49C1)]
        [TestCase("11-44 SEQ D1", 4, 0, 4, 0x57C1)]
        [TestCase("11-44 TST.L D1", 0, 0, 2, 0x4A81)]
        [TestCase("11-44 TST.B (A0)", 1, 0, 5, 0x4A10)]
        // Shifts (11-45), bits (11-46), bit fields (11-47).
        [TestCase("11-45 LSL.L #4,D1", 4, 0, 4, 0xE989)]
        [TestCase("11-45 LSR.L D2,D1", 6, 0, 6, 0xE4A9)]
        [TestCase("11-45 ASL.L #4,D1", 2, 0, 6, 0xE981)]
        [TestCase("11-45 ASL.L D2,D1", 4, 0, 8, 0xE5A1)]
        [TestCase("11-45 ROL.L #4,D1", 4, 0, 6, 0xE999)]
        [TestCase("11-45 ROXL.L #4,D1", 10, 0, 12, 0xE991)]
        [TestCase("11-45 ROL.W (A0)", 1, 0, 9, 0xE7D0)]
        [TestCase("11-46 BTST #1,D1", 4, 0, 4, 0x0801, 0x0001)]
        [TestCase("11-46 BSET #1,(A0)", 1, 0, 9, 0x08D0, 0x0001)]
        [TestCase("11-46 BTST D1,(A0)", 1, 0, 7, 0x0310)]
        [TestCase("11-47 BFEXTU D1{0:8},D2", 10, 0, 10, 0xE9C1, 0x2008)]
        [TestCase("11-47 BFEXTU (A0){0:8},D2", 8, 0, 14, 0xE9D0, 0x2008)]
        [TestCase("11-47 BFEXTU (A0){4:32},D2", 8, 0, 20, 0xE9D0, 0x2100)]
        // Control (11-49).
        [TestCase("11-49 LEA (8,A0),A1", 4, 0, 4, 0x43E8, 0x0008)]
        [TestCase("11-49 PEA (A0)", 2, 2, 6, 0x4850)]
        [TestCase("11-49 JMP (A0)", 6, 0, 6, 0x4ED0)]
        [TestCase("11-49 JSR $4000.L", 2, 0, 6, 0x4EB9, 0x0000, 0x4000)]
        [TestCase("11-49 BSR", 2, 0, 6, 0x6102)]
        [TestCase("11-49 LINK A1,#-4", 0, 0, 4, 0x4E51, 0xFFFC)]
        [TestCase("11-49 UNLK A1", 0, 0, 5, 0x4E59)]
        [TestCase("11-49 RTS", 1, 0, 9, 0x4E75)]
        [TestCase("11-49 NOP", 0, 0, 2, 0x4E71)]
        [TestCase("11-49 ANDI #0,CCR", 4, 0, 12, 0x023C, 0x0000)]
        // The memory management unit (11-60).
        [TestCase("11-60 PFLUSHA", 0, 0, 12, 0xF000, 0x2400)]
        [TestCase("11-60 PMOVE TT0,(A0)", 2, 0, 10, 0xF010, 0x0A00)]
        [TestCase("11-60 PMOVE (A0),TT0", 2, 0, 14, 0xF010, 0x0800)]
        public void Instruction_takes_the_clocks_of_its_page(string name, int head, int tail, int clocks, params int[] words)
        {
            ushort[] program = new ushort[words.Length + 1];
            program[0] = 0x4E71;
            for (int i = 0; i < words.Length; i++) program[i + 1] = (ushort)words[i];
            Run(1, program);
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(clocks), name);

            // After an instruction with a tail of 2 (MOVE.L D1,-(A6)) the head shows, up to 2 clocks of it.
            SetUp();
            program[0] = 0x2D01;
            Run(1, program);
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(clocks - Math.Min(head, 2)), name + ", the head");

            // The tail shows in an instruction with a head of 2 or more that runs next (MOVEQ).
            uint next = _cpu.State.PC;
            _bus.WriteWord(next, 0x7001);
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(2 - Math.Min(tail, 2)), name + ", the tail");
        }

        /// <summary>
        /// Branches (page 11-48): 6 clocks taken; not taken 4 with a byte and 6 with a word displacement. DBcc
        /// 6, and 10 when the counter has run out.
        /// </summary>
        [Test]
        public void Branch_clocks_depend_on_whether_it_is_taken()
        {
            _cpu.State.NotZFlag = 0;
            Assert.That(Run(1, 0x6702), Is.EqualTo(6), "BEQ.B taken");
            Assert.That(Run(1, 0x6602), Is.EqualTo(4), "BNE.B not taken");
            Assert.That(Run(1, 0x6600, 0x0004), Is.EqualTo(6), "BNE.W not taken");
            Assert.That(Run(1, 0x6002), Is.EqualTo(6), "BRA");
            _cpu.State.D1 = 1;
            Assert.That(Run(1, 0x51C9, 0xFFFE), Is.EqualTo(6), "DBF, counter not expired");
            Assert.That(Run(1, 0x51C9, 0xFFFE), Is.EqualTo(10), "DBF, counter expired");
            Assert.That(Run(1, 0x57C9, 0xFFFE), Is.EqualTo(6), "DBEQ, condition true");
        }

        /// <summary>
        /// Shifts by a register (page 11-45): longer when the count is greater than the size of the operand.
        /// </summary>
        /// <param name="opcode">The shift of D1 by D2.</param>
        /// <param name="count">The count.</param>
        /// <param name="clocks">The clocks.</param>
        [TestCase(0xE4A1, 32, 6)]     // ASR.L
        [TestCase(0xE4A1, 33, 10)]
        [TestCase(0xE469, 16, 6)]     // LSR.W
        [TestCase(0xE469, 17, 8)]
        [TestCase(0xE529, 8, 6)]      // LSL.B
        [TestCase(0xE529, 9, 8)]
        [TestCase(0xE529, 0, 6)]
        public void Shift_past_the_operand_takes_longer(int opcode, int count, int clocks)
        {
            _cpu.State.D2 = (uint)count;
            Assert.That(Run(1, (ushort)opcode), Is.EqualTo(clocks));
        }

        /// <summary>
        /// CAS (page 11-49): 13 clocks when it swaps and 11 when it does not, after 2 for the address.
        /// </summary>
        [Test]
        public void Compare_and_swap_that_fails_is_shorter()
        {
            _cpu.State.D1 = 0x4400;
            Assert.That(Run(1, 0x0ED0, 0x0081), Is.EqualTo(15), "CAS.L D1,D2,(A0), equal");
            Assert.That(Run(1, 0x0ED0, 0x0081), Is.EqualTo(13), "not equal any more");
        }

        /// <summary>
        /// Exceptions (pages 11-50 and 11-51): TRAP 18, an interrupt 23, RTE from their four-word frame 18.
        /// </summary>
        [Test]
        public void Exceptions_take_the_clocks_of_their_table()
        {
            _bus.WriteWord(0x8000, 0x4E73);
            Assert.That(Run(1, 0x4E40), Is.EqualTo(18), "TRAP #0");
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(18), "RTE");
            Assert.That(_cpu.State.PC, Is.EqualTo(Program + 2));

            _cpu.State.InterruptMask = 0;
            _cpu.PendingInterruptLevel = 2;
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(23), "interrupt");

            _cpu.PendingInterruptLevel = 0;
            _cpu.State.TraceFlag = 1;
            Assert.That(Run(1, 0x4E71), Is.EqualTo(2 + 22), "NOP and its trace exception");
        }

        /// <summary>
        /// Every first word that the 68030 has an instruction for has clocks, but for the ones that always trap.
        /// </summary>
        [Test]
        public void Every_instruction_has_clocks()
        {
            DispatchTableBuilder.BuildTableAndMnemonics(CpuLevel.M68030, out _, out string[] mnemonics);
            for (int opcode = 0; opcode < 0x10000; opcode++)
            {
                string name = mnemonics[opcode];
                // CALLM and RTM are the 68020's alone.
                if (name == "ILLEGAL" || name == "TRAP" || name == "CALLM" || name == "RTM") continue;
                Assert.That((int)Mc68030Clocks.Lines[opcode].Clocks, Is.GreaterThan(0), opcode.ToString("X4") + " " + name);
            }
        }

        /// <summary>
        /// Another processor has no such clocks, and the 68030 returns them only when asked.
        /// </summary>
        [Test]
        public void Only_a_68030_that_is_asked_counts_them()
        {
            var other = new MC68KCpu(_bus, CpuLevel.M68020);
            Assert.Throws<NotSupportedException>(() => other.CountsMc68030Clocks = true);
            Assert.That(new MC68KCpu(_bus, CpuLevel.M68030).CountsMc68030Clocks, Is.False);
        }
    }
}
