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
    /// The NT flag when IRET returns to the task in the back link: cleared in the task that is left, not touched
    /// in the task returned to.
    /// </summary>
    /// <remarks>
    /// Intel 386 DX Microprocessor Programmer's Reference Manual (1990), Table 7-2 (page 7-11), column "Effect of
    /// IRET Instruction": "NT flag of new task: No change", "NT flag of old task: Flag is cleared". The old task's
    /// flags are saved into its TSS by the switch (section 7.5, step 3, page 7-9), so the cleared flag is seen in
    /// the flags field of the old TSS; the new task's NT is the one in the flags field of its own TSS.
    /// </remarks>
    [TestFixture]
    public class TaskReturnNtFlagTests
    {
        private static Cpu8086 ReturnToTaskB(CpuLevel level, ushort flagsOfB, out TestBus bus)
        {
            Cpu8086 cpu = MakeCpu(level, out bus);
            bool tss32 = level >= CpuLevel.Intel80386;
            SetTssField(bus, TssBaseB, tss32, TssField.Flags, flagsOfB);
            bus.Memory[GdtBase + SelTssB + 5] |= 0x02;                           // B is busy: it waits for this return
            PlaceTaskReturn(cpu, bus, SelTssB);
            Assert.That(cpu.Registers.State.Nt, Is.True, "FIXTURE BROKEN, not the code under test: NT is not set before the IRET");
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssB), "FIXTURE BROKEN, not the code under test: the IRET did not return to task B");
            return cpu;
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void The_flags_saved_in_the_TSS_of_the_task_that_is_left_have_NT_clear(CpuLevel level)
        {
            ReturnToTaskB(level, 0x0002, out TestBus bus);

            ushort saved = ReadWord(bus, TssBaseA + (level >= CpuLevel.Intel80386 ? 0x24u : 0x10u));
            Assert.That(saved & 0x0002, Is.EqualTo(0x0002), "the flags were saved (bit 1 of the flags always reads 1)");
            Assert.That(saved & 0x4000, Is.EqualTo(0), "NT is clear in the flags saved for the task that was left");
        }

        [TestCase(CpuLevel.Intel80286, (ushort)0x4002, true)]
        [TestCase(CpuLevel.Intel80286, (ushort)0x0002, false)]
        [TestCase(CpuLevel.Intel80386, (ushort)0x4002, true)]
        [TestCase(CpuLevel.Intel80386, (ushort)0x0002, false)]
        [TestCase(CpuLevel.Intel80486, (ushort)0x4002, true)]
        public void The_task_returned_to_has_the_NT_flag_of_its_own_TSS(CpuLevel level, ushort flagsOfB, bool nt)
        {
            Cpu8086 cpu = ReturnToTaskB(level, flagsOfB, out TestBus _);

            Assert.That(cpu.Registers.State.Nt, Is.EqualTo(nt));
        }
    }
}
