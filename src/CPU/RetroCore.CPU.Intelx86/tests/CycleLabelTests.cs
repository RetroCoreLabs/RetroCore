//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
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
        /// The counts of the 8086, typed from the page pictures a second time and not from the
        /// labels, so a misread digit in either one shows.
        /// </summary>
        /// <remarks>
        /// 8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21; the counts of memory forms are
        /// without the address cost ("+EA").
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="op">
        /// The opcode byte.
        /// </param>
        /// <param name="sub">
        /// The ModR/M reg field for a group opcode, or -1.
        /// </param>
        /// <param name="reg">
        /// The count with register operands or none; -1: not in this row.
        /// </param>
        /// <param name="mem">
        /// The count with a memory operand; -1: not in this row.
        /// </param>
        // page 2-52 ADC
        [TestCase(CpuLevel.Intel8086, 0x11, -1, 3, 16)]
        [TestCase(CpuLevel.Intel8086, 0x13, -1, 3, 9)]
        [TestCase(CpuLevel.Intel8086, 0x15, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0x81, 2, 4, 17)]
        // page 2-52 ADD
        [TestCase(CpuLevel.Intel8086, 0x01, -1, 3, 16)]
        [TestCase(CpuLevel.Intel8086, 0x03, -1, 3, 9)]
        [TestCase(CpuLevel.Intel8086, 0x04, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0x80, 0, 4, 17)]
        // page 2-52 AND
        [TestCase(CpuLevel.Intel8086, 0x20, -1, 3, 16)]
        [TestCase(CpuLevel.Intel8086, 0x22, -1, 3, 9)]
        [TestCase(CpuLevel.Intel8086, 0x24, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0x81, 4, 4, 17)]
        // page 2-52 CALL
        [TestCase(CpuLevel.Intel8086, 0xE8, -1, 19, -1)]
        [TestCase(CpuLevel.Intel8086, 0x9A, -1, 28, -1)]
        [TestCase(CpuLevel.Intel8086, 0xFF, 2, 16, 21)]
        [TestCase(CpuLevel.Intel8086, 0xFF, 3, -1, 37)]
        // page 2-52 CBW
        [TestCase(CpuLevel.Intel8086, 0x98, -1, 2, -1)]
        // page 2-53 CLC, CLD, CLI, CMC
        [TestCase(CpuLevel.Intel8086, 0xF8, -1, 2, -1)]
        [TestCase(CpuLevel.Intel8086, 0xFC, -1, 2, -1)]
        [TestCase(CpuLevel.Intel8086, 0xFA, -1, 2, -1)]
        [TestCase(CpuLevel.Intel8086, 0xF5, -1, 2, -1)]
        // page 2-53 CMP
        [TestCase(CpuLevel.Intel8086, 0x38, -1, 3, 9)]
        [TestCase(CpuLevel.Intel8086, 0x3B, -1, 3, 9)]
        [TestCase(CpuLevel.Intel8086, 0x3C, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0x83, 7, 4, 10)]
        // page 2-53 CMPS
        [TestCase(CpuLevel.Intel8086, 0xA6, -1, 22, -1)]
        // page 2-54 CWD, DAA, DAS
        [TestCase(CpuLevel.Intel8086, 0x99, -1, 5, -1)]
        [TestCase(CpuLevel.Intel8086, 0x27, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0x2F, -1, 4, -1)]
        // page 2-54 DEC
        [TestCase(CpuLevel.Intel8086, 0x48, -1, 2, -1)]
        [TestCase(CpuLevel.Intel8086, 0xFF, 1, 3, 15)]
        // page 2-54 DIV, low ends
        [TestCase(CpuLevel.Intel8086, 0xF6, 6, 80, 86)]
        [TestCase(CpuLevel.Intel8086, 0xF7, 6, 144, 150)]
        // page 2-55 HLT, IDIV, IMUL, low ends
        [TestCase(CpuLevel.Intel8086, 0xF4, -1, 2, -1)]
        [TestCase(CpuLevel.Intel8086, 0xF6, 7, 101, 107)]
        [TestCase(CpuLevel.Intel8086, 0xF7, 7, 165, 171)]
        [TestCase(CpuLevel.Intel8086, 0xF6, 5, 80, 86)]
        [TestCase(CpuLevel.Intel8086, 0xF7, 5, 128, 134)]
        // page 2-55 IN, INC
        [TestCase(CpuLevel.Intel8086, 0xE4, -1, 10, -1)]
        [TestCase(CpuLevel.Intel8086, 0xED, -1, 8, -1)]
        [TestCase(CpuLevel.Intel8086, 0x40, -1, 2, -1)]
        [TestCase(CpuLevel.Intel8086, 0xFE, -1, 3, 15)]   // INC and DEC have one label
        // page 2-58 JMP
        [TestCase(CpuLevel.Intel8086, 0xEB, -1, 15, -1)]
        [TestCase(CpuLevel.Intel8086, 0xE9, -1, 15, -1)]
        [TestCase(CpuLevel.Intel8086, 0xEA, -1, 15, -1)]
        [TestCase(CpuLevel.Intel8086, 0xFF, 4, 11, 18)]
        [TestCase(CpuLevel.Intel8086, 0xFF, 5, -1, 24)]
        // page 2-59 LAHF, LDS, LEA, LES
        [TestCase(CpuLevel.Intel8086, 0x9F, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0xC5, -1, -1, 16)]
        [TestCase(CpuLevel.Intel8086, 0x8D, -1, -1, 2)]
        [TestCase(CpuLevel.Intel8086, 0xC4, -1, -1, 16)]
        // page 2-60 LODS
        [TestCase(CpuLevel.Intel8086, 0xAD, -1, 12, -1)]
        // page 2-61 MOV
        [TestCase(CpuLevel.Intel8086, 0xA2, -1, 10, -1)]
        [TestCase(CpuLevel.Intel8086, 0xA1, -1, 10, -1)]
        [TestCase(CpuLevel.Intel8086, 0x8A, -1, 2, 8)]
        [TestCase(CpuLevel.Intel8086, 0x89, -1, 2, 9)]
        [TestCase(CpuLevel.Intel8086, 0xB1, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0xC6, -1, 4, 10)]
        [TestCase(CpuLevel.Intel8086, 0x8E, -1, 2, 8)]
        [TestCase(CpuLevel.Intel8086, 0x8C, -1, 2, 9)]
        // page 2-61 MOVS, MUL
        [TestCase(CpuLevel.Intel8086, 0xA4, -1, 18, -1)]
        [TestCase(CpuLevel.Intel8086, 0xF6, 4, 70, 76)]
        [TestCase(CpuLevel.Intel8086, 0xF7, 4, 118, 124)]
        // page 2-62 NEG, NOT, OR, OUT, POP
        [TestCase(CpuLevel.Intel8086, 0xF6, 3, 3, 16)]
        [TestCase(CpuLevel.Intel8086, 0xF7, 2, 3, 16)]
        [TestCase(CpuLevel.Intel8086, 0x09, -1, 3, 16)]
        [TestCase(CpuLevel.Intel8086, 0x0A, -1, 3, 9)]
        [TestCase(CpuLevel.Intel8086, 0x0D, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0xE7, -1, 10, -1)]
        [TestCase(CpuLevel.Intel8086, 0xEE, -1, 8, -1)]
        [TestCase(CpuLevel.Intel8086, 0x5A, -1, 8, -1)]
        [TestCase(CpuLevel.Intel8086, 0x1F, -1, 8, -1)]
        [TestCase(CpuLevel.Intel8086, 0x8F, -1, -1, 17)]
        // page 2-63 POPF, PUSH, PUSHF
        [TestCase(CpuLevel.Intel8086, 0x9D, -1, 8, -1)]
        [TestCase(CpuLevel.Intel8086, 0x56, -1, 11, -1)]
        [TestCase(CpuLevel.Intel8086, 0x06, -1, 10, -1)]
        [TestCase(CpuLevel.Intel8086, 0xFF, 6, 11, 16)]
        [TestCase(CpuLevel.Intel8086, 0x9C, -1, 10, -1)]
        // page 2-63 RCL, 2-64 ROL, by 1 and by CL
        [TestCase(CpuLevel.Intel8086, 0xD0, -1, 2, 15)]
        [TestCase(CpuLevel.Intel8086, 0xD1, -1, 2, 15)]
        [TestCase(CpuLevel.Intel8086, 0xD2, -1, 8, 20)]
        [TestCase(CpuLevel.Intel8086, 0xD3, -1, 8, 20)]
        // page 2-64 SAHF, 2-65 SBB, SCAS
        [TestCase(CpuLevel.Intel8086, 0x9E, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0x1B, -1, 3, 9)]
        [TestCase(CpuLevel.Intel8086, 0x19, -1, 3, 16)]
        [TestCase(CpuLevel.Intel8086, 0x1D, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0x80, 3, 4, 17)]
        [TestCase(CpuLevel.Intel8086, 0xAE, -1, 15, -1)]
        // page 2-66 STC, STD, STI, STOS
        [TestCase(CpuLevel.Intel8086, 0xF9, -1, 2, -1)]
        [TestCase(CpuLevel.Intel8086, 0xFD, -1, 2, -1)]
        [TestCase(CpuLevel.Intel8086, 0xFB, -1, 2, -1)]
        [TestCase(CpuLevel.Intel8086, 0xAA, -1, 11, -1)]
        // page 2-67 SUB, TEST, WAIT, XCHG, XLAT
        [TestCase(CpuLevel.Intel8086, 0x29, -1, 3, 16)]
        [TestCase(CpuLevel.Intel8086, 0x2B, -1, 3, 9)]
        [TestCase(CpuLevel.Intel8086, 0x2C, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0x81, 5, 4, 17)]
        [TestCase(CpuLevel.Intel8086, 0x85, -1, 3, 9)]
        [TestCase(CpuLevel.Intel8086, 0xA8, -1, 4, -1)]
        [TestCase(CpuLevel.Intel8086, 0xF7, 0, 5, 11)]
        [TestCase(CpuLevel.Intel8086, 0x9B, -1, 3, -1)]
        [TestCase(CpuLevel.Intel8086, 0x93, -1, 3, -1)]
        [TestCase(CpuLevel.Intel8086, 0x86, -1, 4, 17)]
        [TestCase(CpuLevel.Intel8086, 0xD7, -1, 11, -1)]
        // RET, User's Manual (210912-001, 1985) page 1-37
        [TestCase(CpuLevel.Intel8086, 0xC3, -1, 16, -1)]
        [TestCase(CpuLevel.Intel8086, 0xC2, -1, 20, -1)]
        [TestCase(CpuLevel.Intel8086, 0xCB, -1, 26, -1)]
        [TestCase(CpuLevel.Intel8086, 0xCA, -1, 25, -1)]
        public void The_8086_costs_read_off_the_page_a_second_time(CpuLevel level, int op, int sub, int reg, int mem)
        {
            DispatchTable t = new DispatchTable(level);
            Assert.That(t.IsGroup[op], Is.EqualTo(sub >= 0), op.ToString("X2") + " group");
            if (reg >= 0)
            {
                Assert.That(sub >= 0 ? t.GroupCostReg[op * 8 + sub] : t.CostReg[op], Is.EqualTo(reg), "register form");
            }
            if (mem >= 0)
            {
                Assert.That(sub >= 0 ? t.GroupCostMem[op * 8 + sub] : t.CostMem[op], Is.EqualTo(mem), "memory form");
            }
        }

        /// <summary>
        /// The counts of the 80186, typed from the page pictures a second time and not from the
        /// labels, so a misread digit in either one shows.
        /// </summary>
        /// <remarks>
        /// iAPX 186 data sheet (210451-002, Dec 1982), instruction set summary; the counts of memory
        /// forms have the address in them. Rows where another manual is followed (MOV accumulator,
        /// NEG and NOT memory) are left out here; their labels say which and why.
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="op">
        /// The opcode byte.
        /// </param>
        /// <param name="sub">
        /// The ModR/M reg field for a group opcode, or -1.
        /// </param>
        /// <param name="reg">
        /// The count with register operands or none; -1: not in this row.
        /// </param>
        /// <param name="mem">
        /// The count with a memory operand; -1: not in this row.
        /// </param>
        // page 48 MOV
        [TestCase(CpuLevel.Intel80186, 0x88, -1, 2, 12)]
        [TestCase(CpuLevel.Intel80186, 0x8B, -1, 2, 9)]
        [TestCase(CpuLevel.Intel80186, 0xC6, -1, 3, 12)]
        [TestCase(CpuLevel.Intel80186, 0xC7, -1, 4, 13)]
        [TestCase(CpuLevel.Intel80186, 0xB4, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80186, 0xBC, -1, 4, -1)]
        [TestCase(CpuLevel.Intel80186, 0x8E, -1, 2, 9)]
        [TestCase(CpuLevel.Intel80186, 0x8C, -1, 2, 11)]
        // page 48 PUSH, POP
        [TestCase(CpuLevel.Intel80186, 0xFF, 6, 10, 16)]
        [TestCase(CpuLevel.Intel80186, 0x50, -1, 10, -1)]
        [TestCase(CpuLevel.Intel80186, 0x0E, -1, 9, -1)]
        [TestCase(CpuLevel.Intel80186, 0x6A, -1, 10, -1)]
        [TestCase(CpuLevel.Intel80186, 0x60, -1, 36, -1)]
        [TestCase(CpuLevel.Intel80186, 0x8F, -1, -1, 20)]
        [TestCase(CpuLevel.Intel80186, 0x58, -1, 10, -1)]
        [TestCase(CpuLevel.Intel80186, 0x07, -1, 8, -1)]
        [TestCase(CpuLevel.Intel80186, 0x61, -1, 51, -1)]
        // page 48 XCHG, IN, OUT, XLAT
        [TestCase(CpuLevel.Intel80186, 0x87, -1, 4, 17)]
        [TestCase(CpuLevel.Intel80186, 0x91, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80186, 0xE5, -1, 10, -1)]
        [TestCase(CpuLevel.Intel80186, 0xEC, -1, 8, -1)]
        [TestCase(CpuLevel.Intel80186, 0xE6, -1, 9, -1)]
        [TestCase(CpuLevel.Intel80186, 0xEF, -1, 7, -1)]
        [TestCase(CpuLevel.Intel80186, 0xD7, -1, 11, -1)]
        // page 48 LEA, LDS, LES, flags
        [TestCase(CpuLevel.Intel80186, 0x8D, -1, -1, 6)]
        [TestCase(CpuLevel.Intel80186, 0xC5, -1, -1, 18)]
        [TestCase(CpuLevel.Intel80186, 0xC4, -1, -1, 18)]
        [TestCase(CpuLevel.Intel80186, 0x9F, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80186, 0x9E, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80186, 0x9C, -1, 9, -1)]
        [TestCase(CpuLevel.Intel80186, 0x9D, -1, 8, -1)]
        // page 49 ADD, ADC, INC, SUB, SBB, DEC
        [TestCase(CpuLevel.Intel80186, 0x00, -1, 3, 10)]
        [TestCase(CpuLevel.Intel80186, 0x81, 0, 4, 16)]
        [TestCase(CpuLevel.Intel80186, 0x04, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80186, 0x15, -1, 4, -1)]
        [TestCase(CpuLevel.Intel80186, 0xFE, -1, 3, 15)]   // INC and DEC have one label
        [TestCase(CpuLevel.Intel80186, 0x42, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80186, 0x2A, -1, 3, 10)]
        [TestCase(CpuLevel.Intel80186, 0x82, 5, 4, 16)]
        [TestCase(CpuLevel.Intel80186, 0x83, 3, 4, 16)]
        [TestCase(CpuLevel.Intel80186, 0xFF, 1, 3, 15)]
        // page 49 CMP, NEG register, adjusts
        [TestCase(CpuLevel.Intel80186, 0x3A, -1, 3, 10)]
        [TestCase(CpuLevel.Intel80186, 0x80, 7, 3, 10)]
        [TestCase(CpuLevel.Intel80186, 0x3D, -1, 4, -1)]
        [TestCase(CpuLevel.Intel80186, 0xF6, 3, 3, -1)]
        [TestCase(CpuLevel.Intel80186, 0x37, -1, 8, -1)]
        [TestCase(CpuLevel.Intel80186, 0x27, -1, 4, -1)]
        [TestCase(CpuLevel.Intel80186, 0x3F, -1, 7, -1)]
        [TestCase(CpuLevel.Intel80186, 0x2F, -1, 4, -1)]
        // page 49 MUL, IMUL, DIV, low ends
        [TestCase(CpuLevel.Intel80186, 0xF6, 4, 26, 32)]
        [TestCase(CpuLevel.Intel80186, 0xF7, 4, 35, 41)]
        [TestCase(CpuLevel.Intel80186, 0xF6, 5, 25, 31)]
        [TestCase(CpuLevel.Intel80186, 0xF7, 5, 34, 40)]
        [TestCase(CpuLevel.Intel80186, 0x6B, -1, 22, -1)]
        [TestCase(CpuLevel.Intel80186, 0x69, -1, 29, -1)]
        [TestCase(CpuLevel.Intel80186, 0xF6, 6, 29, 35)]
        [TestCase(CpuLevel.Intel80186, 0xF7, 6, 38, 44)]
        // page 50 IDIV, low ends, AAM, AAD, CBW, CWD
        [TestCase(CpuLevel.Intel80186, 0xF6, 7, 44, 50)]
        [TestCase(CpuLevel.Intel80186, 0xF7, 7, 53, 59)]
        [TestCase(CpuLevel.Intel80186, 0xD4, -1, 19, -1)]
        [TestCase(CpuLevel.Intel80186, 0xD5, -1, 15, -1)]
        [TestCase(CpuLevel.Intel80186, 0x98, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80186, 0x99, -1, 4, -1)]
        // page 50 shifts
        [TestCase(CpuLevel.Intel80186, 0xD1, -1, 2, 15)]
        [TestCase(CpuLevel.Intel80186, 0xD2, -1, 5, 17)]
        [TestCase(CpuLevel.Intel80186, 0xC1, -1, 5, 17)]
        // page 50 AND, TEST, OR, XOR, NOT register
        [TestCase(CpuLevel.Intel80186, 0x23, -1, 3, 10)]
        [TestCase(CpuLevel.Intel80186, 0x80, 4, 4, 16)]
        [TestCase(CpuLevel.Intel80186, 0x25, -1, 4, -1)]
        [TestCase(CpuLevel.Intel80186, 0x84, -1, 3, 10)]
        [TestCase(CpuLevel.Intel80186, 0xF6, 0, 4, 10)]
        [TestCase(CpuLevel.Intel80186, 0xA8, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80186, 0x09, -1, 3, 10)]
        [TestCase(CpuLevel.Intel80186, 0x81, 1, 4, 16)]
        [TestCase(CpuLevel.Intel80186, 0x0C, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80186, 0x31, -1, 3, 10)]
        [TestCase(CpuLevel.Intel80186, 0x80, 6, 4, 16)]
        [TestCase(CpuLevel.Intel80186, 0x35, -1, 4, -1)]
        [TestCase(CpuLevel.Intel80186, 0xF7, 2, 3, -1)]
        // page 50 strings
        [TestCase(CpuLevel.Intel80186, 0xA5, -1, 14, -1)]
        [TestCase(CpuLevel.Intel80186, 0xA7, -1, 22, -1)]
        [TestCase(CpuLevel.Intel80186, 0xAF, -1, 15, -1)]
        [TestCase(CpuLevel.Intel80186, 0xAC, -1, 12, -1)]
        [TestCase(CpuLevel.Intel80186, 0xAB, -1, 10, -1)]
        [TestCase(CpuLevel.Intel80186, 0x6C, -1, 14, -1)]
        [TestCase(CpuLevel.Intel80186, 0x6F, -1, 14, -1)]
        // page 51 CALL, JMP, RET
        [TestCase(CpuLevel.Intel80186, 0xE8, -1, 14, -1)]
        [TestCase(CpuLevel.Intel80186, 0xFF, 2, 13, 19)]
        [TestCase(CpuLevel.Intel80186, 0x9A, -1, 23, -1)]
        [TestCase(CpuLevel.Intel80186, 0xFF, 3, -1, 38)]
        [TestCase(CpuLevel.Intel80186, 0xEB, -1, 13, -1)]
        [TestCase(CpuLevel.Intel80186, 0xE9, -1, 13, -1)]
        [TestCase(CpuLevel.Intel80186, 0xFF, 4, 11, 17)]
        [TestCase(CpuLevel.Intel80186, 0xEA, -1, 13, -1)]
        [TestCase(CpuLevel.Intel80186, 0xFF, 5, -1, 26)]
        [TestCase(CpuLevel.Intel80186, 0xC3, -1, 16, -1)]
        [TestCase(CpuLevel.Intel80186, 0xC2, -1, 18, -1)]
        [TestCase(CpuLevel.Intel80186, 0xCB, -1, 22, -1)]
        [TestCase(CpuLevel.Intel80186, 0xCA, -1, 25, -1)]
        // page 52 ENTER L=0, LEAVE, IRET, BOUND low end
        [TestCase(CpuLevel.Intel80186, 0xC8, -1, 15, -1)]
        [TestCase(CpuLevel.Intel80186, 0xC9, -1, 8, -1)]
        [TestCase(CpuLevel.Intel80186, 0xCF, -1, 28, -1)]
        [TestCase(CpuLevel.Intel80186, 0x62, -1, -1, 33)]
        public void The_80186_costs_read_off_the_page_a_second_time(CpuLevel level, int op, int sub, int reg, int mem)
        {
            DispatchTable t = new DispatchTable(level);
            Assert.That(t.IsGroup[op], Is.EqualTo(sub >= 0), op.ToString("X2") + " group");
            if (reg >= 0)
            {
                Assert.That(sub >= 0 ? t.GroupCostReg[op * 8 + sub] : t.CostReg[op], Is.EqualTo(reg), "register form");
            }
            if (mem >= 0)
            {
                Assert.That(sub >= 0 ? t.GroupCostMem[op * 8 + sub] : t.CostMem[op], Is.EqualTo(mem), "memory form");
            }
        }

        /// <summary>
        /// The counts of the 80286, typed from the page pictures a second time and not from the
        /// labels, so a misread digit in either one shows.
        /// </summary>
        /// <remarks>
        /// 80286 data sheet in the iAPX 286 Programmer's Reference Manual (210498-001, 1983), real address
        /// mode, without the "m" of jumps. The labels were read from Appendix B of 210498-005 (1987).
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="op">
        /// The opcode byte.
        /// </param>
        /// <param name="sub">
        /// The ModR/M reg field for a group opcode, or -1.
        /// </param>
        /// <param name="reg">
        /// The count with register operands or none; -1: not in this row.
        /// </param>
        /// <param name="mem">
        /// The count with a memory operand; -1: not in this row.
        /// </param>
        // page C-44 MOV
        [TestCase(CpuLevel.Intel80286, 0x89, -1, 2, 3)]
        [TestCase(CpuLevel.Intel80286, 0x8A, -1, 2, 5)]
        [TestCase(CpuLevel.Intel80286, 0xC7, -1, 2, 3)]
        [TestCase(CpuLevel.Intel80286, 0xB8, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0xA0, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0xA3, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x8E, -1, 2, 5)]
        [TestCase(CpuLevel.Intel80286, 0x8C, -1, 2, 3)]
        // page C-44 PUSH, POP
        [TestCase(CpuLevel.Intel80286, 0xFF, 6, -1, 5)]
        [TestCase(CpuLevel.Intel80286, 0x53, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x1E, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x68, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x60, -1, 17, -1)]
        [TestCase(CpuLevel.Intel80286, 0x8F, -1, -1, 5)]
        [TestCase(CpuLevel.Intel80286, 0x5B, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0x17, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0x61, -1, 19, -1)]
        // page C-44 XCHG, IN, OUT, XLAT, LEA, LDS, LES, flags
        [TestCase(CpuLevel.Intel80286, 0x86, -1, 3, 5)]
        [TestCase(CpuLevel.Intel80286, 0x95, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0xE4, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0xED, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0xE7, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0xEE, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0xD7, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0x8D, -1, -1, 3)]
        [TestCase(CpuLevel.Intel80286, 0xC5, -1, -1, 7)]
        [TestCase(CpuLevel.Intel80286, 0xC4, -1, -1, 7)]
        [TestCase(CpuLevel.Intel80286, 0x9F, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0x9E, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0x9C, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x9D, -1, 5, -1)]
        // page C-45 ADD, ADC, INC, SUB, SBB, DEC
        [TestCase(CpuLevel.Intel80286, 0x02, -1, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0x80, 0, 3, 7)]
        [TestCase(CpuLevel.Intel80286, 0x05, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x11, -1, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0x83, 2, 3, 7)]
        [TestCase(CpuLevel.Intel80286, 0xFF, 0, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0x47, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0x28, -1, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0x82, 5, 3, 7)]
        [TestCase(CpuLevel.Intel80286, 0x1C, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0xFE, -1, 2, 7)]   // INC and DEC have one label
        [TestCase(CpuLevel.Intel80286, 0x4F, -1, 2, -1)]
        // page C-45 CMP, NEG, adjusts
        [TestCase(CpuLevel.Intel80286, 0x3B, -1, 2, 6)]
        [TestCase(CpuLevel.Intel80286, 0x39, -1, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0x81, 7, 3, 6)]
        [TestCase(CpuLevel.Intel80286, 0x3C, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0xF7, 3, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0x37, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x27, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x3F, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x2F, -1, 3, -1)]
        // page C-45 MUL, IMUL, DIV
        [TestCase(CpuLevel.Intel80286, 0xF6, 4, 13, 16)]
        [TestCase(CpuLevel.Intel80286, 0xF7, 4, 21, 24)]
        [TestCase(CpuLevel.Intel80286, 0xF6, 5, 13, 16)]
        [TestCase(CpuLevel.Intel80286, 0xF7, 5, 21, 24)]
        [TestCase(CpuLevel.Intel80286, 0x69, -1, 21, 24)]
        [TestCase(CpuLevel.Intel80286, 0x6B, -1, 21, 24)]
        [TestCase(CpuLevel.Intel80286, 0xF6, 6, 14, 17)]
        [TestCase(CpuLevel.Intel80286, 0xF7, 6, 22, 25)]
        // page C-46 IDIV, AAM, AAD, CBW, CWD, shifts
        [TestCase(CpuLevel.Intel80286, 0xF6, 7, 17, 20)]
        [TestCase(CpuLevel.Intel80286, 0xF7, 7, 25, 28)]
        [TestCase(CpuLevel.Intel80286, 0xD4, -1, 16, -1)]
        [TestCase(CpuLevel.Intel80286, 0xD5, -1, 14, -1)]
        [TestCase(CpuLevel.Intel80286, 0x98, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0x99, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0xD1, -1, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0xD3, -1, 5, 8)]
        [TestCase(CpuLevel.Intel80286, 0xC0, -1, 5, 8)]
        // page C-46 AND, TEST, OR, XOR, NOT
        [TestCase(CpuLevel.Intel80286, 0x22, -1, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0x80, 4, 3, 7)]
        [TestCase(CpuLevel.Intel80286, 0x24, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x85, -1, 2, 6)]
        [TestCase(CpuLevel.Intel80286, 0xF7, 0, 3, 6)]
        [TestCase(CpuLevel.Intel80286, 0xA9, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x0B, -1, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0x81, 1, 3, 7)]
        [TestCase(CpuLevel.Intel80286, 0x0D, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x30, -1, 2, 7)]
        [TestCase(CpuLevel.Intel80286, 0x80, 6, 3, 7)]
        [TestCase(CpuLevel.Intel80286, 0x34, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0xF6, 2, 2, 7)]
        // page C-46 strings
        [TestCase(CpuLevel.Intel80286, 0xA4, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0xA6, -1, 8, -1)]
        [TestCase(CpuLevel.Intel80286, 0xAE, -1, 7, -1)]
        [TestCase(CpuLevel.Intel80286, 0xAD, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0xAA, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0x6D, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0x6E, -1, 5, -1)]
        // page C-47 CALL, JMP, RET, real mode
        [TestCase(CpuLevel.Intel80286, 0xE8, -1, 7, -1)]
        [TestCase(CpuLevel.Intel80286, 0xFF, 2, 7, 11)]
        [TestCase(CpuLevel.Intel80286, 0x9A, -1, 13, -1)]
        [TestCase(CpuLevel.Intel80286, 0xFF, 3, -1, 16)]
        [TestCase(CpuLevel.Intel80286, 0xEB, -1, 7, -1)]
        [TestCase(CpuLevel.Intel80286, 0xE9, -1, 7, -1)]
        [TestCase(CpuLevel.Intel80286, 0xFF, 4, 7, 11)]
        [TestCase(CpuLevel.Intel80286, 0xEA, -1, 11, -1)]
        [TestCase(CpuLevel.Intel80286, 0xFF, 5, -1, 15)]
        [TestCase(CpuLevel.Intel80286, 0xC3, -1, 11, -1)]
        [TestCase(CpuLevel.Intel80286, 0xC2, -1, 11, -1)]
        [TestCase(CpuLevel.Intel80286, 0xCB, -1, 15, -1)]
        [TestCase(CpuLevel.Intel80286, 0xCA, -1, 15, -1)]
        // page C-48 ENTER L=0, LEAVE, IRET, BOUND
        [TestCase(CpuLevel.Intel80286, 0xC8, -1, 11, -1)]
        [TestCase(CpuLevel.Intel80286, 0xC9, -1, 5, -1)]
        [TestCase(CpuLevel.Intel80286, 0xCF, -1, 17, -1)]
        [TestCase(CpuLevel.Intel80286, 0x62, -1, -1, 13)]
        // page C-49 processor control
        [TestCase(CpuLevel.Intel80286, 0xF8, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0xF5, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0xF9, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0xFC, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0xFD, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0xFA, -1, 3, -1)]
        [TestCase(CpuLevel.Intel80286, 0xFB, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0xF4, -1, 2, -1)]
        [TestCase(CpuLevel.Intel80286, 0x9B, -1, 3, -1)]
        public void The_80286_costs_read_off_the_page_a_second_time(CpuLevel level, int op, int sub, int reg, int mem)
        {
            DispatchTable t = new DispatchTable(level);
            Assert.That(t.IsGroup[op], Is.EqualTo(sub >= 0), op.ToString("X2") + " group");
            if (reg >= 0)
            {
                Assert.That(sub >= 0 ? t.GroupCostReg[op * 8 + sub] : t.CostReg[op], Is.EqualTo(reg), "register form");
            }
            if (mem >= 0)
            {
                Assert.That(sub >= 0 ? t.GroupCostMem[op * 8 + sub] : t.CostMem[op], Is.EqualTo(mem), "memory form");
            }
        }

        /// <summary>
        /// The taken and not-taken counts of the short jumps and loops, read off the page a second
        /// time (the manuals of the three tests above).
        /// </summary>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="op">
        /// The opcode byte.
        /// </param>
        /// <param name="taken">
        /// The count when the jump is taken.
        /// </param>
        /// <param name="notTaken">
        /// The count when it is not.
        /// </param>
        // page 2-56 to 2-60
        [TestCase(CpuLevel.Intel8086, 0x74, 16, 4)]
        [TestCase(CpuLevel.Intel8086, 0x6F, 16, 4)]
        [TestCase(CpuLevel.Intel8086, 0xE3, 18, 6)]
        [TestCase(CpuLevel.Intel8086, 0xE2, 17, 5)]
        [TestCase(CpuLevel.Intel8086, 0xE1, 18, 6)]
        [TestCase(CpuLevel.Intel8086, 0xE0, 19, 5)]
        // page 52
        [TestCase(CpuLevel.Intel80186, 0x74, 13, 4)]
        [TestCase(CpuLevel.Intel80186, 0xE3, 16, 5)]
        [TestCase(CpuLevel.Intel80186, 0xE2, 15, 5)]
        [TestCase(CpuLevel.Intel80186, 0xE1, 16, 6)]
        [TestCase(CpuLevel.Intel80186, 0xE0, 16, 6)]
        // page C-48
        [TestCase(CpuLevel.Intel80286, 0x74, 7, 3)]
        [TestCase(CpuLevel.Intel80286, 0xE3, 8, 4)]
        [TestCase(CpuLevel.Intel80286, 0xE2, 8, 4)]
        [TestCase(CpuLevel.Intel80286, 0xE1, 8, 4)]
        [TestCase(CpuLevel.Intel80286, 0xE0, 8, 4)]
        public void The_jump_costs_read_off_the_page_a_second_time(CpuLevel level, int op, int taken, int notTaken)
        {
            DispatchTable t = new DispatchTable(level);
            Assert.That(t.CostTaken[op], Is.EqualTo(taken), "taken");
            Assert.That(t.CostReg[op], Is.EqualTo(notTaken), "not taken");
        }

        /// <summary>
        /// The start count and the count per repetition of the string instructions with a repeat
        /// prefix, read off the page a second time (the manuals of the three tests above).
        /// </summary>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="op">
        /// The opcode byte.
        /// </param>
        /// <param name="start">
        /// The start count.
        /// </param>
        /// <param name="each">
        /// The count of each repetition.
        /// </param>
        // page 2-53, 2-60, 2-61, 2-65, 2-66
        [TestCase(CpuLevel.Intel8086, 0xA6, 9, 22)]
        [TestCase(CpuLevel.Intel8086, 0xAC, 9, 13)]
        [TestCase(CpuLevel.Intel8086, 0xA4, 9, 17)]
        [TestCase(CpuLevel.Intel8086, 0xAF, 9, 15)]
        [TestCase(CpuLevel.Intel8086, 0xAB, 9, 10)]
        // page 51, and 3-80 and 3-126 of 210911-001 for INS and OUTS, which are too dark here
        [TestCase(CpuLevel.Intel80186, 0xA5, 8, 8)]
        [TestCase(CpuLevel.Intel80186, 0xA7, 5, 22)]
        [TestCase(CpuLevel.Intel80186, 0xAE, 5, 15)]
        [TestCase(CpuLevel.Intel80186, 0xAD, 6, 11)]
        [TestCase(CpuLevel.Intel80186, 0xAA, 6, 9)]
        [TestCase(CpuLevel.Intel80186, 0x6C, 8, 8)]
        [TestCase(CpuLevel.Intel80186, 0x6E, 8, 8)]
        // page C-47
        [TestCase(CpuLevel.Intel80286, 0xA4, 5, 4)]
        [TestCase(CpuLevel.Intel80286, 0xA7, 5, 9)]
        [TestCase(CpuLevel.Intel80286, 0xAE, 5, 8)]
        [TestCase(CpuLevel.Intel80286, 0xAC, 5, 4)]
        [TestCase(CpuLevel.Intel80286, 0xAB, 4, 3)]
        [TestCase(CpuLevel.Intel80286, 0x6D, 5, 4)]
        [TestCase(CpuLevel.Intel80286, 0x6F, 5, 4)]
        public void The_repeat_costs_read_off_the_page_a_second_time(CpuLevel level, int op, int start, int each)
        {
            DispatchTable t = new DispatchTable(level);
            Assert.That(t.RepeatStart[op], Is.EqualTo(start), "start");
            Assert.That(t.RepeatPer[op], Is.EqualTo(each), "each repetition");
        }

        /// <summary>
        /// The clocks for the address of a memory operand and for a segment prefix.
        /// </summary>
        /// <remarks>
        /// 8086: 9800722-03 Table 2-20 page 2-51 and SEGMENT on page 2-65. 80186: no address cost
        /// (210911-001 heads that table "8086,88 ONLY", page 3-41), prefix 2 (210451-002 page 48).
        /// 80286: one clock for base + index + displacement (210498-005 page 8-6), prefix 0
        /// (210498-001 page C-49).
        /// </remarks>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="prefix">
        /// The clocks of a segment prefix.
        /// </param>
        /// <param name="expected">
        /// The address clocks for mod 0, 1 and 2, rm 0 to 7 each.
        /// </param>
        [TestCase(CpuLevel.Intel8086, 2, new[] { 7, 8, 8, 7, 5, 5, 6, 5, 11, 12, 12, 11, 9, 9, 9, 9, 11, 12, 12, 11, 9, 9, 9, 9 })]
        [TestCase(CpuLevel.Intel8088, 2, new[] { 7, 8, 8, 7, 5, 5, 6, 5, 11, 12, 12, 11, 9, 9, 9, 9, 11, 12, 12, 11, 9, 9, 9, 9 })]
        [TestCase(CpuLevel.Intel80186, 2, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })]
        [TestCase(CpuLevel.Intel80286, 0, new[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 0, 0, 0, 0, 1, 1, 1, 1, 0, 0, 0, 0 })]
        public void The_address_and_prefix_clocks_are_the_manual_ones(CpuLevel level, int prefix, int[] expected)
        {
            Assert.That(CycleTables.OverrideCostFor(level), Is.EqualTo(prefix), "segment prefix");
            byte[] ea = CycleTables.EaFor(level);
            for (int i = 0; i < 32; i++)
            {
                Assert.That(ea[i], Is.EqualTo(i < 24 ? expected[i] : 0), "mod " + (i >> 3) + " rm " + (i & 7));
            }
        }

        /// <summary>
        /// Every label names where its counts come from, none is left to be done, and a label with
        /// no count or with a count of 0 says that the manual prints none.
        /// </summary>
        [Test]
        public void No_label_is_left_to_be_done_or_is_zero_without_a_reason()
        {
            List<string> wrong = new List<string>();
            int seen = 0;
            MethodInfo[] methods = typeof(Intelx86.Instructions.Instructions).GetMethods(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            for (int m = 0; m < methods.Length; m++)
            {
                object[] labels = methods[m].GetCustomAttributes(typeof(CyclesAttribute), false);
                for (int i = 0; i < labels.Length; i++)
                {
                    CyclesAttribute label = (CyclesAttribute)labels[i];
                    seen++;
                    string source = label.Source;
                    bool noCount = (label.Reg < 0 && label.Mem < 0) || label.Reg == 0 || label.Mem == 0 || label.Taken == 0
                        || label.Repeated == 0 || label.PerRepeat == 0;
                    if (string.IsNullOrWhiteSpace(source) || source == CycleSource.NotChecked
                        || source.Contains("TODO", StringComparison.OrdinalIgnoreCase)
                        || (noCount && !source.Contains("not printed", StringComparison.Ordinal)))
                    {
                        wrong.Add(methods[m].Name + " " + label.Cpu + " /" + label.SubOp + ": " + source);
                    }
                }
            }
            Assert.That(seen, Is.GreaterThan(1000), "the labels were found");
            Assert.That(wrong, Is.Empty, string.Join(Environment.NewLine, wrong));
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
    }
}
