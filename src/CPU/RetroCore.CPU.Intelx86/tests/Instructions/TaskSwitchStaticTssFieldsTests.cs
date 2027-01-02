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
    /// A task switch does not write the static fields of the TSS of the task that is left: the LDT selector, the
    /// stacks of levels 0 to 2, CR3, and the word with the T bit and the I/O map base.
    /// </summary>
    /// <remarks>
    /// <para>
    /// "Static fields the processor reads, but does not change. These fields are set up when a task is created.
    /// These fields store: The selector for the task's LDT. The logical address of the stacks for privilege
    /// levels 0, 1, and 2. The T-bit (debug trap bit) ... The base address for the I/O permission bit map"
    /// (Intel 386 DX Microprocessor Programmer's Reference Manual, 1990, section 7.1, page 7-2). The LLDT
    /// instruction changes the LDT register only: "The LDT field in the task state segment does not change"
    /// (LLDT, page 17-102). CR3 is not in the list of what is saved: "The processor registers are copied into
    /// the current TSS (the EAX, ECX, EDX, EBX, ESP, EBP, ESI, EDI, ES, CS, SS, DS, FS, GS, and EFLAGS
    /// registers)" (section 7.5, step 3, page 7-9).
    /// </para>
    /// <para>
    /// How the tests see it: the fields of the running task's TSS hold marker values that differ from the
    /// registers; after the switch the markers are still there. Until these tests were written the 32-bit TSS got
    /// the LDT register's selector written into its LDT field, so a task whose system had loaded another LDT with
    /// LLDT came back with that LDT for good.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchStaticTssFieldsTests
    {
        private const ushort Marker = 0x5A5A;

        // Offsets of the static fields: 32-bit TSS from Figure 7-1 of the 386 DX manual of 1990 (page 7-3),
        // 16-bit TSS from Figure 8-1 of the 80286 manual of 1987.
        private static readonly uint[] Static32 = { 0x04, 0x08, 0x0C, 0x10, 0x14, 0x18, 0x1C, 0x60, 0x64, 0x66 };
        private static readonly uint[] Static16 = { 0x02, 0x04, 0x06, 0x08, 0x0A, 0x0C, 0x2A };

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        [TestCase(CpuLevel.Intel80486, false)]
        public void The_static_fields_of_the_old_TSS_are_not_written(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            uint[] fields = level >= CpuLevel.Intel80386 ? Static32 : Static16;
            foreach (uint offset in fields)
            {
                WriteWord(bus, TssBaseA + offset, Marker);
            }
            PlaceFar(cpu, bus, ring3: false, call, SelTssB);
            // FIXTURE control: the LDT register holds another value than the marker.
            Assert.That(cpu.Registers.State.LdtrSelector, Is.EqualTo(SelLdt));

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelTssB, nested: call);
            foreach (uint offset in fields)
            {
                Assert.That(ReadWord(bus, TssBaseA + offset), Is.EqualTo(Marker), "old TSS, offset 0x" + offset.ToString("X2"));
            }
        }

        // FIXTURE control: the dynamic fields ARE written, so the test above looks at a TSS that was saved into.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void The_instruction_pointer_of_the_old_task_is_saved(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceFar(cpu, bus, ring3: false, call: false, SelTssB);

            cpu.ExecuteOne();

            uint ipOffset = level >= CpuLevel.Intel80386 ? 0x20u : 0x0Eu;
            Assert.That(ReadWord(bus, TssBaseA + ipOffset), Is.EqualTo((ushort)(CodeStart + 5)), "the address after the far JMP");
        }
    }
}
