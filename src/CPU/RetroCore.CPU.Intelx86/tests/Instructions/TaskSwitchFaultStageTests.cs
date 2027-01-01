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
    /// In which task, and with which saved address, a fault found by the checks of a task switch is taken.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The Intel 386 DX Microprocessor Programmer's Reference Manual (1990), section 7.5 (page 7-9), gives a task
    /// switch in steps. Step 1 is the privilege check. Step 2: "Check that the TSS descriptor of the new task is
    /// marked present and has a valid limit (greater than or equal to 67H). Any errors up to this point occur in
    /// the context of the current task. These errors restore any changes made in the processor state when an
    /// attempt is made to execute the error-generating instruction. This lets the return address for the exception
    /// handler point to the error-generating instruction, rather than the instruction following the
    /// error-generating instruction." Step 3 saves the state of the current task, step 4 loads TR and sets the
    /// busy bit, step 5 loads the new task's state: "Any errors detected in this step occur in the context of the
    /// new task." Table 7-1 (page 7-10) has the same split: steps 1 to 3 (present, NP; not busy, GP; limit, TS)
    /// stand before "Registers are loaded from the values in the TSS". Section 9.9.10 (page 9-17): "Until the
    /// processor has completely verified the presence of the new TSS, the exception occurs in the context of the
    /// original task."
    /// </para>
    /// <para>
    /// The 80286: "Incoming TSS descriptor is present" (NP), "Incoming TSS is idle" (GP) and "Limit of incoming
    /// TSS greater than 43" (Invalid TSS) are the first three tests of its Table 8-1 (80286 and 80287 Programmer's
    /// Reference Manual, 1987, order number 210498-005, page 8-6).
    /// </para>
    /// <para>
    /// So for every check made before the state is saved the tests ask: the saved address is the address of the
    /// JMP, CALL, INT n or IRET; TR still names the old task; nothing was written into the old task's TSS. An
    /// interrupt from outside is not an instruction: the saved address is the address of the instruction that
    /// would have run next, as for every interrupt.
    /// </para>
    /// <para>
    /// The checks made AFTER the new task's state is loaded (steps 5 to 17 of Table 7-1) are not in this package
    /// and have no tests here.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchFaultStageTests
    {
        private static byte NotPresentTss(CpuLevel level)
        {
            return (byte)(AvailableTss(level, 0) & 0x7F);
        }

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        [TestCase(CpuLevel.Intel80486, false)]
        [TestCase(CpuLevel.Intel80486, true)]
        public void NP_for_a_TSS_that_is_not_present_is_taken_in_the_old_task_on_the_instruction(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedSeg(bus, GdtBase + SelFree1, TssLimit(level), TssBaseB, NotPresentTss(level));
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, NpHandler, SelFree1);
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
        }

        // "TSS segment limit greater than or equal to 103", TS, error code "New Task's TSS" (Table 7-1, step 3);
        // 43 on the 80286.
        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        [TestCase(CpuLevel.Intel80486, false)]
        [TestCase(CpuLevel.Intel80486, true)]
        public void TS_for_a_TSS_with_a_limit_one_too_small_is_taken_in_the_old_task_on_the_instruction(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedSeg(bus, GdtBase + SelFree1, TssLimit(level) - 1, TssBaseB, AvailableTss(level, 0));
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, TsHandler, SelFree1);
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
            Assert.That(bus.Memory[GdtBase + SelFree1 + 5], Is.EqualTo(AvailableTss(level, 0)), "the wanted TSS is not marked busy");
        }

        // The same descriptor with the smallest allowed limit switches: the refusal above is for the limit.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void A_TSS_with_the_smallest_allowed_limit_is_switched_to(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedSeg(bus, GdtBase + SelFree1, TssLimit(level), TssBaseB, AvailableTss(level, 0));
            PlaceFar(cpu, bus, ring3: false, call: false, SelFree1);

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelFree1, nested: false);
        }

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void GP_for_a_busy_TSS_is_taken_in_the_old_task_on_the_instruction(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bus.Memory[GdtBase + SelTssB + 5] |= 0x02;
            PlaceFar(cpu, bus, ring3: false, call, SelGate0);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelTssB);
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void NP_for_a_TSS_that_is_not_present_behind_INT_n_is_taken_on_the_INT(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedSeg(bus, GdtBase + SelFree1, TssLimit(level), TssBaseB, NotPresentTss(level));
            SeedGate(bus, IdtBase + (uint)IntFree * 8, 0, SelFree1, 0x85);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, NpHandler, SelFree1);
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
        }

        // An interrupt from outside arrives between two instructions. The program has run one NOP at CodeStart;
        // the address saved for the handler is the next instruction, CodeStart + 1, and not the NOP.
        // The error code is not looked at: for an event from outside the manual sets the EXT bit of an error code
        // (section 9.8, page 9-12), which this package does not do for a fault inside a task switch.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void NP_for_a_TSS_that_is_not_present_behind_an_interrupt_from_outside_saves_the_next_instruction(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedSeg(bus, GdtBase + SelFree1, TssLimit(level), TssBaseB, NotPresentTss(level));
            SeedGate(bus, IdtBase + (uint)IntFree * 8, 0, SelFree1, 0x85);
            PlaceCode(cpu, bus, ring3: false, 0x90, 0x90, 0x90, 0x90, 0x90);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)(CodeStart + 1)),
                "FIXTURE BROKEN, not the code under test: the NOP did not run");

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseExternalInterrupt(ref cpu.Registers.State, IntFree);

            Assert.That(HandlerName(cpu.Registers.IP), Is.EqualTo("#NP"), "the fault that was raised");
            uint top = Ring0DataBase + cpu.Registers.SP;
            Assert.That(ReadWord(bus, top + 2), Is.EqualTo((ushort)(CodeStart + 1)), "saved IP = the instruction that would have run next");
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssA), "TR still names the running task");
        }
    }
}
