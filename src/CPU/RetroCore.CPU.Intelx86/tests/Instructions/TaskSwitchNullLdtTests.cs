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
    /// A new task whose TSS holds a null LDT selector has no local descriptor table: a selector with the local bit
    /// set cannot be used in it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No sentence of Intel's manuals says in these words what a null LDT selector in a TSS does. What they say:
    /// "The system also may be set up with no LDTs; all programs may use the GDT" (Intel 386 DX Microprocessor
    /// Programmer's Reference Manual, 1990, section 5.1, page 5-7); for the LDT register itself, "The selector
    /// operand can be 0; if so, the LDTR is marked invalid. All descriptor references (except by the LAR, VERR,
    /// VERW or LSL instructions) cause a #GP fault" (LLDT, page 17-102); and for the first task of an 80286
    /// system, "Load the LDTR selector from the task's GDT or 0000H (null) if an LDT is not needed" (80286 and
    /// 80287 Programmer's Reference Manual, 1987, order number 210498-005, section 10.4.2, page 10-7). The tests
    /// put these together: a task switch loads the LDT register from the TSS (section 7.5, step 5, page 7-9), a
    /// null selector there leaves the register marked invalid as LLDT with 0 does, and the task is switched to.
    /// </para>
    /// <para>
    /// The old task has an LDT with a good data segment in it. If the LDT register kept the old task's base and
    /// limit, the new task could load that segment.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchNullLdtTests
    {
        private const ushort LocalData = 0x0014;       // slot 2 of the old task's LDT, local bit set

        // Switches to task B (level 0) whose LDT field holds ldt, then runs MOV ES, AX (8E C0) in B with AX = a
        // local selector that is good in the OLD task's LDT.
        private static Cpu8086 SwitchThenLoadALocalSelector(CpuLevel level, ushort ldt, out TestBus bus)
        {
            Cpu8086 cpu = MakeCpu(level, out bus);
            bool tss32 = level >= CpuLevel.Intel80386;
            SeedSeg(bus, LdtBase + (LocalData & 0xFFF8u), 0xFFFF, 0x000F0000, 0x92);
            SetTssField(bus, TssBaseB, tss32, TssField.Ldt, ldt);
            bus.Memory[Ring0CodeBase + NewTaskIp] = 0x8E;
            bus.Memory[Ring0CodeBase + NewTaskIp + 1] = 0xC0;
            PlaceFar(cpu, bus, ring3: false, call: false, SelTssB);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssB), "the task with this LDT selector is switched to");
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp));
            cpu.Registers.AX = LocalData;
            cpu.ExecuteOne();
            return cpu;
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void In_a_task_with_a_null_LDT_selector_a_local_selector_is_GP(CpuLevel level)
        {
            Cpu8086 cpu = SwitchThenLoadALocalSelector(level, 0, out TestBus bus);

            Assert.That(HandlerName(cpu.Registers.IP), Is.EqualTo("#GP"), "loading a local selector without a local table");
            // Entered from level 0 on the new task's stack: error code, IP, CS, FLAGS.
            uint top = Ring0DataBase + cpu.Registers.SP;
            Assert.That(ReadWord(bus, top), Is.EqualTo(LocalData), "error code = the local selector");
            Assert.That(ReadWord(bus, top + 2), Is.EqualTo(NewTaskIp), "saved IP = the MOV");
            Assert.That(cpu.Registers.State.LdtrSelector, Is.EqualTo(0), "the LDT register holds the null selector");
        }

        // The same task with the old task's LDT selector in its TSS loads the segment: the fault above is for the
        // null LDT selector and nothing else.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void In_a_task_with_an_LDT_the_same_local_selector_is_loaded(CpuLevel level)
        {
            Cpu8086 cpu = SwitchThenLoadALocalSelector(level, SelLdt, out TestBus _);

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)(NewTaskIp + 2)), "the MOV ran");
            Assert.That(cpu.Registers.State.ES, Is.EqualTo(LocalData));
        }
    }
}
