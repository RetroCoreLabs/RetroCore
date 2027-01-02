//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using static RetroCore.CPU.Intelx86.Tests.Instructions.TaskSwitchBench;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The EXT bit (bit 0) of the error code of a fault that is found while a processor exception is being
    /// delivered: on the 80286 the single step, the math unit protection fault (9) and the math fault (16) count
    /// as events from outside the program, the other exceptions do not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 80286 and 80287 Programmer's Reference Manual (1987, order number 210498-005), INT, page B-50: "EXT is 1
    /// if an external event (i.e., a single step, an external interrupt, an MF exception, or an MP exception)
    /// caused the interrupt; 0 if not (i.e., an INT instruction or other exceptions)." Section 9.4, page 9-5:
    /// "EXT equals 1 when an event external to the program is involved; 0 otherwise. External events are
    /// maskable or non-maskable interrupts, single step interrupt, processor extension segment overrun
    /// interrupt, numeric processor not-present exception or numeric processor error. The EXT bit signals that
    /// the interrupt or exception is not related to the instruction at CS:IP." The names: #MP is vector 9,
    /// "Math Unit Protection Fault", #MF is vector 16, "Math Fault", #NM is vector 7, "No Math Unit Available"
    /// (Table B-2, page B-8).
    /// </para>
    /// <para>
    /// The two places agree on the single step, vector 9 and vector 16, and those are tested. They do not agree
    /// on vector 7: page 9-5 lists the "numeric processor not-present exception" as external, page B-50 does not
    /// list it, so it falls under "other exceptions". Vector 7 is NOT pinned; the package leaves the bit clear.
    /// </para>
    /// <para>
    /// The 80386 and later: their manuals have no such list. "The processor sets the EXT bit if an event
    /// external to the program caused the exception" (Intel 386 DX Microprocessor Programmer's Reference Manual,
    /// 1990, section 9.8, page 9-12) is all the 386 manual says, and Intel's manual of 1997 (243192-001, page
    /// 5-34) names "an external event (NMI or INTR)". What a 386 does for the single step and vector 16 is not
    /// known; the package leaves the bit clear there and no test pins it. A fault of the program's own
    /// instruction is not an event external to the program on any of them, and that is pinned for all.
    /// </para>
    /// <para>
    /// How the tests see the bit: the gate of the exception in the IDT is a task gate to a TSS that is not
    /// present, which is a segment-not-present fault with the TSS selector; or the gate has a type that is no
    /// gate of the IDT, which is a general protection fault with the vector number times 8, plus 2.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class ExtBitOfProcessorExceptions286Tests
    {
        private const byte VectorSingleStep = 1;
        private const byte VectorInvalidOpcode = 6;
        private const ushort Ext = 0x0001;

        // The gate of the vector is a task gate to a TSS that is marked not present.
        private static Cpu8086 MakeCpuWithTaskGateToAbsentTss(CpuLevel level, byte vector, out TestBus bus)
        {
            Cpu8086 cpu = MakeCpu(level, out bus);
            SeedSeg(bus, GdtBase + SelFree1, TssLimit(level), TssBaseB, (byte)(AvailableTss(level, 0) & 0x7F));
            SeedGate(bus, IdtBase + (uint)vector * 8, 0, SelFree1, 0x85);
            return cpu;
        }

        [Test]
        public void A_single_step_on_the_80286_through_a_task_gate_to_an_absent_TSS_has_the_EXT_bit()
        {
            Cpu8086 cpu = MakeCpuWithTaskGateToAbsentTss(CpuLevel.Intel80286, VectorSingleStep, out TestBus bus);
            PlaceCode(cpu, bus, ring3: false, 0x90, 0x90, 0x90, 0x90, 0x90);
            cpu.Registers.TF = true;

            cpu.ExecuteOne();

            AssertFault(cpu, bus, NpHandler, (ushort)(SelFree1 | Ext));
            Assert.That(ReadWord(bus, Ring0DataBase + cpu.Registers.SP + 2u), Is.EqualTo((ushort)(CodeStart + 1)),
                "saved IP = the instruction after the one that was stepped");
        }

        [Test]
        public void A_single_step_on_the_80286_through_a_gate_of_a_wrong_type_has_the_EXT_bit()
        {
            Cpu8086 cpu = MakeCpu(CpuLevel.Intel80286, out TestBus bus);
            SeedGate(bus, IdtBase + (uint)VectorSingleStep * 8, 0, SelCode0, 0x84);     // a call gate: no gate of the IDT
            PlaceCode(cpu, bus, ring3: false, 0x90, 0x90, 0x90, 0x90, 0x90);
            cpu.Registers.TF = true;

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, (ushort)(VectorSingleStep * 8 + 2 + Ext));
        }

        // Vector 9 and vector 16 are raised the way the math unit code of this package raises them.
        [TestCase((byte)9)]
        [TestCase((byte)16)]
        public void A_math_unit_exception_on_the_80286_through_a_task_gate_to_an_absent_TSS_has_the_EXT_bit(byte vector)
        {
            Cpu8086 cpu = MakeCpuWithTaskGateToAbsentTss(CpuLevel.Intel80286, vector, out TestBus bus);
            PlaceCode(cpu, bus, ring3: false, 0x90, 0x90, 0x90, 0x90, 0x90);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseFault(ref cpu.Registers.State, vector, 0, hasErrorCode: false);

            AssertFault(cpu, bus, NpHandler, (ushort)(SelFree1 | Ext));
        }

        // "0 if not (i.e., an INT instruction or other exceptions)": a fault of the program's own instruction.
        // The invalid opcode is used because it is a benign fault: the segment-not-present fault that follows
        // it arrives as itself, with its own error code, and not as a double fault.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void An_invalid_opcode_through_a_task_gate_to_an_absent_TSS_has_the_EXT_bit_clear(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpuWithTaskGateToAbsentTss(level, VectorInvalidOpcode, out TestBus bus);
            PlaceCode(cpu, bus, ring3: false, 0x0F, 0xFF, 0x90, 0x90, 0x90);    // no instruction has this code

            cpu.ExecuteOne();

            AssertFault(cpu, bus, NpHandler, SelFree1);
        }
    }
}
