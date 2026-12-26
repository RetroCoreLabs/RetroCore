//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Intelx86.CycleTiming;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
{
    /// <summary>
    /// The cycle labels on the instruction handlers (<see cref="CyclesAttribute"/>) and the flat
    /// cost arrays built from them when the CPU is created.
    /// </summary>
    [TestFixture]
    public class CycleLabelTests
    {
        /// <summary>
        /// The labels hold the same numbers as the per-form tables the core used before them
        /// (<see cref="CycleTables"/>), opcode by opcode, on the 8086, 8088, 80186 and 80286.
        /// </summary>
        /// <remarks>
        /// One correction is expected: before the labels, 0x80, 0x82 and 0x83 were charged the
        /// word-immediate form and 0xF7 the byte forms of TEST, NOT, NEG, MUL, IMUL, DIV and IDIV;
        /// the labels carry the form each opcode really is (byte immediate, sign-extended
        /// immediate, word). An opcode the old tables had no form for is not compared: until
        /// 2026-11-11 it cost <see cref="CycleLabels.FallbackCycles"/>, and its label now holds the
        /// count Intel prints, pinned by The_8086_80186_80286_costs_added_from_the_manuals.
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        [TestCase(CpuLevel.Intel8086)]
        [TestCase(CpuLevel.Intel8088)]
        [TestCase(CpuLevel.Intel80186)]
        [TestCase(CpuLevel.Intel80286)]
        public void Labels_hold_the_numbers_of_the_old_tables(CpuLevel level)
        {
            DispatchTable t = new DispatchTable(level);
            byte[] timing = CycleTables.For(level);
            StringBuilder diff = new StringBuilder();
            for (int b = 0; b < 256; b++)
            {
                if (b == 0x0F)
                {
                    continue;
                }
                byte g = CycleTables.OpGroup[b];
                if (g != 0)
                {
                    Assert.That(t.IsGroup[b], Is.True, "0x" + b.ToString("X2") + " is a group opcode");
                    for (int r = 0; r < 8; r++)
                    {
                        Check(diff, b, r, "reg", t.GroupCostReg[b * 8 + r], Old(timing, Fix(b, CycleTables.GroupSlotReg[g - 1][r])));
                        Check(diff, b, r, "mem", t.GroupCostMem[b * 8 + r], Old(timing, Fix(b, CycleTables.GroupSlotMem[g - 1][r])));
                    }
                    continue;
                }
                Assert.That(t.IsGroup[b], Is.False, "0x" + b.ToString("X2") + " is not a group opcode");
                Check(diff, b, -1, "reg", t.CostReg[b], Old(timing, t.OpReg[b]));
                Check(diff, b, -1, "mem", t.CostMem[b], Old(timing, t.OpMem[b]));
            }
            Assert.That(diff.ToString(), Is.Empty, "costs that differ from the old tables on " + level);
        }

        /// <summary>
        /// On the 80386 and 80486 an instruction costs the count Intel's manual prints for it,
        /// read from the handler's label, for the register and the memory form.
        /// </summary>
        /// <remarks>
        /// Every row was read off the printed page: 80386 Programmer's Reference Manual (1986)
        /// chapter 17, i486 Programmer's Reference Manual (1992) chapter 26 and Appendix E. The
        /// OR r8,r/m8 row (0x0A) is 2/7 on the 386 page, the reverse of ADD, and is pinned as
        /// printed. A range ("9-14/12-17" for MUL) is charged its low end until the run-time parts
        /// of a count are charged (BUGS.md "Intel x86, the run-time parts of a cycle count are not
        /// charged").
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="twoByte">
        /// True for a 0x0F two-byte opcode.
        /// </param>
        /// <param name="op">
        /// The opcode byte (the second byte for a two-byte opcode).
        /// </param>
        /// <param name="sub">
        /// The ModR/M reg field for a group opcode, or -1.
        /// </param>
        /// <param name="reg">
        /// The count with register operands.
        /// </param>
        /// <param name="mem">
        /// The count with a memory operand, address included.
        /// </param>
        [TestCase(CpuLevel.Intel80386, false, 0x00, -1, 2, 7)]    // ADD r/m8,r8, 386INTEL.PT2 line 2961
        [TestCase(CpuLevel.Intel80386, false, 0x02, -1, 2, 6)]    // ADD r8,r/m8, line 2964
        [TestCase(CpuLevel.Intel80386, false, 0x0A, -1, 2, 7)]    // OR r8,r/m8 as printed, line 7415
        [TestCase(CpuLevel.Intel80386, false, 0xD0, 4, 3, 7)]     // SAL r/m8,1, line 8604
        [TestCase(CpuLevel.Intel80386, false, 0xD0, 2, 9, 10)]    // RCL r/m8,1, line 8038
        [TestCase(CpuLevel.Intel80386, false, 0xF6, 4, 9, 12)]    // MUL r/m8, 9-14/12-17, line 7209
        [TestCase(CpuLevel.Intel80386, true, 0x01, 2, 11, 11)]    // LGDT m16 and 32, a two-byte group
        [TestCase(CpuLevel.Intel80486, false, 0x00, -1, 1, 3)]    // ADD r/m8,r8, 486prm ch26 / App E
        [TestCase(CpuLevel.Intel80486, false, 0xD0, 2, 3, 4)]     // RCL r/m8,1, ch26 page 26-240
        [TestCase(CpuLevel.Intel80486, false, 0xD0, 4, 3, 4)]     // SAL r/m8,1
        [TestCase(CpuLevel.Intel80486, false, 0xF6, 4, 13, 13)]   // MUL r/m8, 13-18
        public void The_386_and_486_costs_are_the_manual_ones(CpuLevel level, bool twoByte, int op, int sub, int reg, int mem)
        {
            DispatchTable t = new DispatchTable(level);
            int actualReg;
            int actualMem;
            if (twoByte)
            {
                Assert.That(t.SecondaryIsGroup[op], Is.EqualTo(sub >= 0), "0F " + op.ToString("X2") + " group");
                actualReg = sub >= 0 ? t.SecondaryGroupCostReg[op * 8 + sub] : t.SecondaryCostReg[op];
                actualMem = sub >= 0 ? t.SecondaryGroupCostMem[op * 8 + sub] : t.SecondaryCostMem[op];
            }
            else
            {
                Assert.That(t.IsGroup[op], Is.EqualTo(sub >= 0), op.ToString("X2") + " group");
                actualReg = sub >= 0 ? t.GroupCostReg[op * 8 + sub] : t.CostReg[op];
                actualMem = sub >= 0 ? t.GroupCostMem[op * 8 + sub] : t.CostMem[op];
            }
            Assert.That(actualReg, Is.EqualTo(reg), "register form");
            Assert.That(actualMem, Is.EqualTo(mem), "memory form");
        }

        /// <summary>
        /// On the 80386 and 80486 the instruction loop adds nothing to a label: no fetch cost, no
        /// address cost and no prefix cost, because those manuals print the count whole and as
        /// if the instruction were already fetched (80386 PRM 17.2.2.3, i486 PRM 26.2.2.3).
        /// </summary>
        /// <param name="level">
        /// The CPU.
        /// </param>
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void The_386_and_486_loop_adds_nothing_to_a_label(CpuLevel level)
        {
            DispatchTable t = new DispatchTable(level);
            Assert.That(t.PrefetchBase, Is.Zero, "fetch cost per instruction");
            Assert.That(t.PrefetchPerByte, Is.Zero, "fetch cost per byte");
            Assert.That(t.OverrideCost, Is.Zero, "segment prefix");
            byte[] ea = CycleTables.EaFor(level);
            for (int i = 0; i < ea.Length; i++)
            {
                Assert.That(ea[i], Is.Zero, "address cost of ModR/M form " + i);
            }
        }

        /// <summary>
        /// The 80286 keeps one cost for every shift (its manual gives them all the same count) and
        /// its address table (one clock for base + index + displacement), and charges no fixed
        /// fetch cost: the 80286 manual's counts are whole (210498-005, chapter 8 "Clocks").
        /// </summary>
        [Test]
        public void The_286_keeps_one_shift_cost_and_its_address_table_and_has_no_fetch_cost()
        {
            DispatchTable t = new DispatchTable(CpuLevel.Intel80286);
            Assert.That(t.IsGroup[0xD0], Is.False, "D0 is one cost on the 286");
            Assert.That(t.CostReg[0xD0], Is.EqualTo(2));
            Assert.That(t.CostMem[0xD0], Is.EqualTo(7));
            Assert.That(t.PrefetchBase, Is.Zero, "fetch cost per instruction");
            Assert.That(t.PrefetchPerByte, Is.Zero, "fetch cost per byte");
            Assert.That(CycleTables.EaFor(CpuLevel.Intel80286), Is.SameAs(CycleTables.Ea286));
        }

        /// <summary>
        /// A conditional jump, JCXZ, LOOP, LOOPE or INTO costs its taken count when it goes to its
        /// target (or raises its interrupt) and its not-taken count when it falls through.
        /// </summary>
        /// <remarks>
        /// The counts are the manuals' (80286 PRM 1987 pages B-48, B-54 and B-70; 80386 PRM 1986;
        /// i486 PRM 1992), as written on the handlers' labels. The 80286, 80386 and 80486 charge
        /// no fetch cost and these instructions have no memory operand, so the cost of one
        /// instruction is the count alone. Before the taken cost was charged, every case here
        /// cost its not-taken count.
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="code">
        /// The instruction bytes, in hex.
        /// </param>
        /// <param name="cx">
        /// CX before the instruction.
        /// </param>
        /// <param name="zf">
        /// ZF before the instruction.
        /// </param>
        /// <param name="of">
        /// OF before the instruction.
        /// </param>
        /// <param name="expected">
        /// The cycles the instruction must cost.
        /// </param>
        // JE rel8: taken with ZF = 1.
        [TestCase(CpuLevel.Intel80286, "7402", 0, true, false, 7)]
        [TestCase(CpuLevel.Intel80286, "7402", 0, false, false, 3)]
        [TestCase(CpuLevel.Intel80386, "7402", 0, true, false, 7)]
        [TestCase(CpuLevel.Intel80386, "7402", 0, false, false, 3)]
        [TestCase(CpuLevel.Intel80486, "7402", 0, true, false, 3)]
        [TestCase(CpuLevel.Intel80486, "7402", 0, false, false, 1)]
        // LOOP: taken when CX is not zero after the decrement.
        [TestCase(CpuLevel.Intel80286, "E2FE", 2, false, false, 8)]
        [TestCase(CpuLevel.Intel80286, "E2FE", 1, false, false, 4)]
        [TestCase(CpuLevel.Intel80386, "E2FE", 2, false, false, 11)]
        [TestCase(CpuLevel.Intel80386, "E2FE", 1, false, false, 11)]
        [TestCase(CpuLevel.Intel80486, "E2FE", 2, false, false, 7)]
        [TestCase(CpuLevel.Intel80486, "E2FE", 1, false, false, 6)]
        // LOOPE: taken when CX is not zero after the decrement and ZF = 1.
        [TestCase(CpuLevel.Intel80286, "E1FE", 2, true, false, 8)]
        [TestCase(CpuLevel.Intel80286, "E1FE", 2, false, false, 4)]
        [TestCase(CpuLevel.Intel80486, "E1FE", 2, true, false, 9)]
        [TestCase(CpuLevel.Intel80486, "E1FE", 2, false, false, 6)]
        // JCXZ: taken when CX is zero.
        [TestCase(CpuLevel.Intel80286, "E302", 0, false, false, 8)]
        [TestCase(CpuLevel.Intel80286, "E302", 1, false, false, 4)]
        [TestCase(CpuLevel.Intel80386, "E302", 0, false, false, 9)]
        [TestCase(CpuLevel.Intel80386, "E302", 1, false, false, 5)]
        [TestCase(CpuLevel.Intel80486, "E302", 0, false, false, 8)]
        [TestCase(CpuLevel.Intel80486, "E302", 1, false, false, 5)]
        // JE rel16 (0F 84): taken with ZF = 1.
        [TestCase(CpuLevel.Intel80386, "0F840200", 0, true, false, 7)]
        [TestCase(CpuLevel.Intel80386, "0F840200", 0, false, false, 3)]
        [TestCase(CpuLevel.Intel80486, "0F840200", 0, true, false, 3)]
        [TestCase(CpuLevel.Intel80486, "0F840200", 0, false, false, 1)]
        // INTO: raises interrupt 4 with OF = 1 (real mode).
        [TestCase(CpuLevel.Intel80286, "CE", 0, false, true, 24)]
        [TestCase(CpuLevel.Intel80286, "CE", 0, false, false, 3)]
        [TestCase(CpuLevel.Intel80386, "CE", 0, false, true, 35)]
        [TestCase(CpuLevel.Intel80386, "CE", 0, false, false, 3)]
        [TestCase(CpuLevel.Intel80486, "CE", 0, false, true, 28)]
        [TestCase(CpuLevel.Intel80486, "CE", 0, false, false, 3)]
        public void A_taken_branch_costs_its_taken_count(CpuLevel level, string code, int cx, bool zf, bool of, int expected)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            byte[] bytes = Convert.FromHexString(code);
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[0x10000 + i] = bytes[i];
            }
            cpu.Registers.CX = (ushort)cx;
            cpu.Registers.ZF = zf;
            cpu.Registers.OF = of;
            Assert.That(cpu.ExecuteOne(), Is.EqualTo(expected));
        }

        /// <summary>
        /// A REP-prefixed string instruction costs its start count plus its count per
        /// repetition times the repetitions it did, and a plain one its plain count.
        /// </summary>
        /// <remarks>
        /// The counts are the manuals' (80286 PRM 1987 page B-92; 80386 PRM 1986, REP; i486 PRM
        /// 1992 Appendix E pages E-10 and E-15). Memory is all zero and AL is zero, so REPE CMPS
        /// and REPE SCAS run the whole count and REPNE CMPS stops after one repetition. Before
        /// the REP cost was charged, every case here cost the plain count once.
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="code">
        /// The instruction bytes, in hex.
        /// </param>
        /// <param name="cx">
        /// CX before the instruction.
        /// </param>
        /// <param name="expected">
        /// The cycles the instruction must cost.
        /// </param>
        // REP MOVSB: 5+4*CX on the 286 and 386; 5, 13, then 12+3c on the 486.
        [TestCase(CpuLevel.Intel80286, "F3A4", 3, 17)]
        [TestCase(CpuLevel.Intel80286, "F3A4", 0, 5)]
        [TestCase(CpuLevel.Intel80386, "F3A4", 3, 17)]
        [TestCase(CpuLevel.Intel80386, "F3A4", 1, 9)]
        [TestCase(CpuLevel.Intel80486, "F3A4", 3, 21)]
        [TestCase(CpuLevel.Intel80486, "F3A4", 1, 13)]
        [TestCase(CpuLevel.Intel80486, "F3A4", 0, 5)]
        // REP STOSB: 4+3*CX, 5+5*(E)CX, 5 then 7+4c.
        [TestCase(CpuLevel.Intel80286, "F3AA", 3, 13)]
        [TestCase(CpuLevel.Intel80386, "F3AA", 3, 20)]
        [TestCase(CpuLevel.Intel80486, "F3AA", 3, 19)]
        [TestCase(CpuLevel.Intel80486, "F3AA", 0, 5)]
        // REPE CMPSB runs all 3: 5+9*N, 5+9*N, 7+7c.
        [TestCase(CpuLevel.Intel80286, "F3A6", 3, 32)]
        [TestCase(CpuLevel.Intel80386, "F3A6", 3, 32)]
        [TestCase(CpuLevel.Intel80486, "F3A6", 3, 28)]
        // REPNE CMPSB stops after 1 (the bytes match): N = 1.
        [TestCase(CpuLevel.Intel80286, "F2A6", 3, 14)]
        [TestCase(CpuLevel.Intel80486, "F2A6", 3, 14)]
        // REPE SCASB runs all 3: 5+8*N, 5+8*N, 7+5c.
        [TestCase(CpuLevel.Intel80286, "F3AE", 3, 29)]
        [TestCase(CpuLevel.Intel80386, "F3AE", 3, 29)]
        [TestCase(CpuLevel.Intel80486, "F3AE", 3, 22)]
        // REP LODSB on the 486: 7+4c.
        [TestCase(CpuLevel.Intel80486, "F3AC", 3, 19)]
        // REP INSB: 5+4*CX, 13+6*(E)CX, 16+8c (real mode).
        [TestCase(CpuLevel.Intel80286, "F36C", 2, 13)]
        [TestCase(CpuLevel.Intel80386, "F36C", 2, 25)]
        [TestCase(CpuLevel.Intel80486, "F36C", 2, 32)]
        // REP OUTSB: 5+4*CX, 5+12*(E)CX, 17+5c (real mode).
        [TestCase(CpuLevel.Intel80286, "F36E", 2, 13)]
        [TestCase(CpuLevel.Intel80386, "F36E", 2, 29)]
        [TestCase(CpuLevel.Intel80486, "F36E", 2, 27)]
        // MOVSB without REP keeps its plain count.
        [TestCase(CpuLevel.Intel80286, "A4", 3, 5)]
        [TestCase(CpuLevel.Intel80386, "A4", 3, 7)]
        [TestCase(CpuLevel.Intel80486, "A4", 3, 7)]
        public void A_repeated_string_instruction_costs_its_start_plus_each_repetition(CpuLevel level, string code, int cx, int expected)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.ES = 0x2800;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            byte[] bytes = Convert.FromHexString(code);
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[0x10000 + i] = bytes[i];
            }
            cpu.Registers.CX = (ushort)cx;
            Assert.That(RepTestRun.RunWhole(cpu), Is.EqualTo(expected));
        }

        /// <summary>
        /// An instruction whose label holds no count, because Intel prints none, costs the fixed
        /// fallback, and the CPU names it in its list of what it charges the fallback for.
        /// </summary>
        /// <remarks>
        /// SALC (0xD6) on the 80186 is the case: the 80C186 User's Manual (272164-001, 1992)
        /// Table C.2, page C-14, lists D6 as "(not used)", and no real-chip recording of the
        /// 80186 has been published. Until 2026-11-11 this test used INT imm8, which then had no
        /// label at all, and then SALC on the 8086, which now has the counts measured on a real
        /// 8086 (<see cref="SALC_costs_the_counts_measured_on_the_real_chips"/>).
        /// </remarks>
        [Test]
        public void An_instruction_whose_label_holds_no_count_costs_the_fallback_and_is_listed()
        {
            DispatchTable t = new DispatchTable(CpuLevel.Intel80186);
            Assert.That(CycleLabels.FallbackCycles, Is.GreaterThan(1));
            Assert.That(t.CostReg[0xD6], Is.EqualTo(CycleLabels.FallbackCycles));
            Assert.That(Array.IndexOf(t.MissingCycleLabels, "OpSalc_D6"), Is.GreaterThanOrEqualTo(0),
                "the CPU lists what it charges the fallback for; missing: " + string.Join(", ", t.MissingCycleLabels));
        }

        /// <summary>
        /// SALC (0xD6) costs what the real chips take, which depends on the carry flag.
        /// </summary>
        /// <remarks>
        /// No Intel manual prints a count for SALC. The counts are measured from the
        /// SingleStepTests hardware recordings (a real 8086, 8088 and 80286 clocked through each
        /// instruction): on the 8086 and 8088 SALC takes 3 clocks with carry clear and 4 with
        /// carry set; on the 80286 4 with carry clear and 3 with carry set. NOP and CLC in the
        /// same recordings take the 3 and 2 clocks Intel prints for them, which is what the
        /// measurement was calibrated on. Before 2026-11-11 SALC cost the fallback, 3, on every
        /// CPU and whatever the carry.
        /// <para>The loop adds a fixed fetch cost per instruction byte on the 8086, so the test
        /// runs a NOP (0x90, one byte, 3 clocks on both CPUs: 8086 Family User's Manual Table
        /// 2-21, 80286 PRM page B-78) first and checks SALC against it.</para>
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="carry">
        /// The carry flag before the instruction.
        /// </param>
        /// <param name="expected">
        /// The cycles the instruction must cost.
        /// </param>
        [TestCase(CpuLevel.Intel8086, false, 3)]
        [TestCase(CpuLevel.Intel8086, true, 4)]
        [TestCase(CpuLevel.Intel80286, false, 4)]
        [TestCase(CpuLevel.Intel80286, true, 3)]
        public void SALC_costs_the_counts_measured_on_the_real_chips(CpuLevel level, bool carry, int expected)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            bus.Memory[0x10000] = 0x90;
            bus.Memory[0x10001] = 0xD6;
            cpu.Registers.CF = carry;
            int nop = cpu.ExecuteOne();
            int salc = cpu.ExecuteOne();
            Assert.That(salc - nop, Is.EqualTo(expected - 3), "SALC " + salc + " against NOP " + nop);
            Assert.That(cpu.Registers.AL, Is.EqualTo(carry ? (byte)0xFF : (byte)0x00), "AL after SALC");
        }

        /// <summary>
        /// The counts added on 2026-11-11 for the 8086, 80186 and 80286 instructions that had no
        /// label: each is the figure Intel prints, read off the page image, except the 80286 ESC,
        /// which no Intel page prints and which was measured on a real 80286 (SingleStepTests
        /// hardware recordings, every address form, calibrated on MOV and TEST of the same length).
        /// NOP on the 8086 and 80186 was labelled 2 without a source until 2026-11-11; both
        /// manuals print 3, and a real 8086 measures 3.
        /// </summary>
        /// <remarks>
        /// Sources: 8086 Family User's Manual (9800722-03, Oct 1979) Table 2-21 pages 2-54 and
        /// 2-56; iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) pages 3-82 and 3-83
        /// and the 80186/80188 data sheet (272430-002) page 31; 80286 Programmer's Reference Manual
        /// (210498-005, 1987) Appendix B. The 8086 memory forms are printed as count+EA; the
        /// label holds the count and the loop adds the address cost.
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="twoByte">
        /// True for a 0x0F two-byte opcode.
        /// </param>
        /// <param name="op">
        /// The opcode byte (the second byte for a two-byte opcode).
        /// </param>
        /// <param name="sub">
        /// The ModR/M reg field for a group opcode, or -1.
        /// </param>
        /// <param name="reg">
        /// The count with register operands.
        /// </param>
        /// <param name="mem">
        /// The count with a memory operand.
        /// </param>
        [TestCase(CpuLevel.Intel8086, false, 0xD8, -1, 2, 8)]      // ESC, page 2-54, 2 and 8+EA
        [TestCase(CpuLevel.Intel8086, false, 0x90, -1, 3, 3)]      // NOP, page 2-62
        [TestCase(CpuLevel.Intel80186, false, 0x90, -1, 3, 3)]     // NOP, page 3-121, 3(3)
        [TestCase(CpuLevel.Intel8086, false, 0xCC, -1, 52, 52)]    // INT 3, page 2-56
        [TestCase(CpuLevel.Intel8086, false, 0xCD, -1, 51, 51)]    // INT imm8, page 2-56
        [TestCase(CpuLevel.Intel8086, false, 0xCE, -1, 4, 4)]      // INTO not taken, page 2-56 (53 taken)
        [TestCase(CpuLevel.Intel80186, false, 0xCC, -1, 45, 45)]   // INT 3, page 3-82, 52(45)
        [TestCase(CpuLevel.Intel80186, false, 0xCD, -1, 47, 47)]   // INT imm8, page 3-82, 51(47)
        [TestCase(CpuLevel.Intel80186, false, 0xCE, -1, 4, 4)]     // INTO not taken, page 3-83 (48 taken)
        [TestCase(CpuLevel.Intel80286, false, 0xCD, -1, 23, 23)]   // INT imm8 real mode, page B-48
        [TestCase(CpuLevel.Intel80286, false, 0x63, -1, 10, 11)]   // ARPL, page B-21
        [TestCase(CpuLevel.Intel80286, true, 0x02, -1, 14, 16)]    // LAR, page B-60
        [TestCase(CpuLevel.Intel80286, true, 0x03, -1, 14, 16)]    // LSL, page B-71
        [TestCase(CpuLevel.Intel80286, true, 0x06, -1, 2, 2)]      // CLTS, page B-31
        [TestCase(CpuLevel.Intel80286, true, 0x00, 2, 17, 19)]     // LLDT, page B-66
        [TestCase(CpuLevel.Intel80286, true, 0x01, 6, 3, 6)]       // LMSW, page B-67
        [TestCase(CpuLevel.Intel80286, false, 0xD8, -1, 15, 28)]   // ESC, measured on a real 80286 (no page prints it)
        public void The_8086_80186_80286_costs_added_from_the_manuals(CpuLevel level, bool twoByte, int op, int sub, int reg, int mem)
        {
            DispatchTable t = new DispatchTable(level);
            int actualReg;
            int actualMem;
            if (twoByte)
            {
                Assert.That(t.SecondaryIsGroup[op], Is.EqualTo(sub >= 0), "0F " + op.ToString("X2") + " group");
                actualReg = sub >= 0 ? t.SecondaryGroupCostReg[op * 8 + sub] : t.SecondaryCostReg[op];
                actualMem = sub >= 0 ? t.SecondaryGroupCostMem[op * 8 + sub] : t.SecondaryCostMem[op];
            }
            else
            {
                Assert.That(t.IsGroup[op], Is.EqualTo(sub >= 0), op.ToString("X2") + " group");
                actualReg = sub >= 0 ? t.GroupCostReg[op * 8 + sub] : t.CostReg[op];
                actualMem = sub >= 0 ? t.GroupCostMem[op * 8 + sub] : t.CostMem[op];
            }
            Assert.That(actualReg, Is.EqualTo(reg), "register form");
            Assert.That(actualMem, Is.EqualTo(mem), "memory form");
        }

        /// <summary>
        /// Every instruction the CPU has carries a cycle label written for that CPU. Red until
        /// every count is in: BUGS.md "Intel x86, instructions without a cycle label of their own".
        /// </summary>
        /// <param name="level">
        /// The CPU.
        /// </param>
        [TestCase(CpuLevel.Intel8086)]
        [TestCase(CpuLevel.Intel80186)]
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void Every_instruction_has_its_own_cycle_label(CpuLevel level)
        {
            DispatchTable t = new DispatchTable(level);
            SortedSet<string> without = new SortedSet<string>(StringComparer.Ordinal);
            for (int b = 0; b < 256; b++)
            {
                Collect(without, t.Primary[b], level);
                if (level >= CpuLevel.Intel80286)
                {
                    Collect(without, t.Secondary[b], level);
                }
            }
            Assert.That(without.Count, Is.Zero,
                without.Count + " instructions have no cycle label of their own for " + level + ": " + string.Join(", ", without));
        }

        private static void Collect(SortedSet<string> without, OpHandler h, CpuLevel level)
        {
            string name = h.Method.Name;
            if (name == "OpInvalid" || name == "OpTwoByteEscape" || CycleLabels.HasOwnLabel(h, level))
            {
                return;
            }
            without.Add(name);
        }

        // The old tables' cost, or -1 for an opcode they had no form for: that opcode's label
        // holds the count Intel prints (pinned by The_8086_80186_80286_costs_added_from_the_manuals)
        // or none, so there is nothing old to compare it with.
        private static int Old(byte[] timing, CycleSlot slot)
        {
            return slot == CycleTables.Unmapped ? -1 : timing[(int)slot];
        }

        private static void Check(StringBuilder diff, int op, int sub, string form, int actual, int expected)
        {
            if (expected >= 0 && actual != expected)
            {
                diff.Append("0x").Append(op.ToString("X2")).Append(sub >= 0 ? " /" + sub : "").Append(' ').Append(form)
                    .Append(": ").Append(actual).Append(" instead of ").Append(expected).Append('\n');
            }
        }

        // The form each group opcode really is (see the remarks of the first test).
        private static CycleSlot Fix(int b, CycleSlot x)
        {
            if (b == 0x80 || b == 0x82)
            {
                if (x == CycleSlot.AluRI16) return CycleSlot.AluRI8;
                if (x == CycleSlot.AluMI16) return CycleSlot.AluMI8;
                if (x == CycleSlot.AluMI16Ro) return CycleSlot.AluMI8Ro;
            }
            if (b == 0x83)
            {
                if (x == CycleSlot.AluRI16) return CycleSlot.AluR16I8;
                if (x == CycleSlot.AluMI16) return CycleSlot.AluM16I8;
                if (x == CycleSlot.AluMI16Ro) return CycleSlot.AluM16I8Ro;
            }
            if (b == 0xF7)
            {
                switch (x)
                {
                    case CycleSlot.AluRI8: return CycleSlot.AluRI16;
                    case CycleSlot.AluMI8Ro: return CycleSlot.AluMI16Ro;
                    case CycleSlot.NegNotR8: return CycleSlot.NegNotR16;
                    case CycleSlot.NegNotM8: return CycleSlot.NegNotM16;
                    case CycleSlot.MulR8: return CycleSlot.MulR16;
                    case CycleSlot.MulM8: return CycleSlot.MulM16;
                    case CycleSlot.ImulR8: return CycleSlot.ImulR16;
                    case CycleSlot.ImulM8: return CycleSlot.ImulM16;
                    case CycleSlot.DivR8: return CycleSlot.DivR16;
                    case CycleSlot.DivM8: return CycleSlot.DivM16;
                    case CycleSlot.IdivR8: return CycleSlot.IdivR16;
                    case CycleSlot.IdivM8: return CycleSlot.IdivM16;
                }
            }
            return x;
        }
    }
}
