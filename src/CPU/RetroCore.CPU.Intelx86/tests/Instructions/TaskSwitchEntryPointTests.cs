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
    /// A new task whose entry point lies past the limit of its code segment: a general protection fault with
    /// error code 0, taken in the new task, its first instruction not run.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Intel prints the check as the last line of a task switch, after SWITCH-TASKS. Intel 386 DX Microprocessor
    /// Programmer's Reference Manual (1990), JMP, page 17-89: "Instruction pointer must be within code-segment
    /// limit ELSE #GP(0)"; the pages of INT (17-76) and IRET (17-79) have the same check with #GP(0). 80286 and
    /// 80287 Programmer's Reference Manual (1987, order number 210498-005): "IP must be in code segment limit
    /// else #GP(0)" for CALL (page B-25) and JMP (pages B-57 and B-58).
    /// </para>
    /// <para>
    /// The CALL page of the 386 DX manual (17-44) alone prints another fault for the same line: "IP must be in
    /// code segment limit ELSE #TS(0)". The package raises #GP(0) for CALL too, the owner's decision, as for the
    /// other checks where only the CALL page prints #TS. The CALL cases on the 80386 pin that decision, not a
    /// sentence of the manual. NOT measured on a real 386.
    /// </para>
    /// <para>
    /// The switch itself is made: TR names the new task and the old task's state is saved. The fault comes when
    /// the first instruction of the new task is fetched, so a test runs two steps.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchEntryPointTests
    {
        private const uint SmallLimit = 0x0FFF;     // below NewTaskIp (0x1234)

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void An_entry_point_past_the_code_segment_limit_is_GP_0_in_the_new_task(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bool tss32 = level >= CpuLevel.Intel80386;
            SeedSeg(bus, GdtBase + SelFree1, SmallLimit, Ring0CodeBase, 0x9A);
            SetTssField(bus, TssBaseB, tss32, TssField.Cs, SelFree1);
            PlaceFar(cpu, bus, ring3: false, call, SelTssB);

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssB), "the switch itself is made");
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp));
            cpu.ExecuteOne();

            Assert.That(HandlerName(cpu.Registers.IP), Is.EqualTo(HandlerName(GpHandler)), "the fault that was raised");
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssB), "the fault is taken in the new task");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(NewTaskSp - 8)), "four words on the new task's stack");
            uint top = Ring0DataBase + cpu.Registers.SP;
            Assert.That(ReadWord(bus, top), Is.EqualTo(0), "error code 0");
            Assert.That(ReadWord(bus, top + 2), Is.EqualTo(NewTaskIp), "saved IP = the entry point: the first instruction did not run");
            Assert.That(ReadWord(bus, top + 4), Is.EqualTo(SelFree1), "saved CS = the new task's code segment");
        }

        // FIXTURE control: with the limit at the entry point the first instruction runs.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void An_entry_point_on_the_code_segment_limit_runs(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bool tss32 = level >= CpuLevel.Intel80386;
            SeedSeg(bus, GdtBase + SelFree1, NewTaskIp, Ring0CodeBase, 0x9A);
            SetTssField(bus, TssBaseB, tss32, TssField.Cs, SelFree1);
            bus.Memory[Ring0CodeBase + NewTaskIp] = 0x90;      // NOP, one byte: it ends on the limit
            PlaceFar(cpu, bus, ring3: false, call: false, SelTssB);

            cpu.ExecuteOne();
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)(NewTaskIp + 1)), "the NOP at the entry point ran");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelFree1));
        }
    }
}
