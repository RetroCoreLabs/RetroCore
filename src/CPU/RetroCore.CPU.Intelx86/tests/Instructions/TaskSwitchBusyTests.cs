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
    /// The busy bit of the new task's TSS descriptor: clear for a far JMP, a far CALL and an interrupt, set for
    /// the task that IRET returns to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Table 7-2 of the Intel 386 DX Microprocessor Programmer's Reference Manual (1990, page 7-11), row "Busy bit
    /// of new task": for a jump "Bit is set. Must have been clear before", for a CALL instruction or interrupt "Bit
    /// is set. Must have been clear before", for an IRET instruction "No change. Must be set".
    /// </para>
    /// <para>
    /// Busy when it must be clear is #GP with the TSS selector: "When switching to a task, the processor generates
    /// a general-protection exception if the Busy bit of the new task already is set" (section 7.6.1, page 7-12);
    /// step 2 of Table 7-1 (page 7-10), "TSS descriptor is not busy", GP, error code "New Task's TSS"; "Switching
    /// to a busy task" in the list of section 9.9.13 (page 9-19); JMP page 17-89, "TSS descriptor AR byte must
    /// specify available TSS ELSE #GP(TSS selector)". The 80286: step 2 of its Table 8-1, "Incoming TSS is idle",
    /// GP (80286 and 80287 Programmer's Reference Manual, 1987, order number 210498-005, page 8-6), and its JMP
    /// page B-57.
    /// The CALL page (17-44) prints #TS for a busy TSS behind a task gate and #GP for a busy TSS named directly,
    /// and the INT page (17-76) prints #TS. The tests pin #GP for all three ways, as section 7.6.1, Table 7-1 and
    /// section 9.9.13 say without naming the instruction. NOT measured on a real 386.
    /// </para>
    /// <para>
    /// Clear when it must be set is #TS with the selector from the back link: "New TSS must be busy, else #TS(new
    /// TSS selector)" (IRET, TASK-RETURN, page 17-79; 80286 manual, page B-51). The check stands before
    /// "SWITCH-TASKS" and "Mark the task just abandoned as NOT BUSY", so the fault leaves the running task busy
    /// and its NT flag set.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchBusyTests
    {
        private static byte BusyTss(CpuLevel level)
        {
            return (byte)(AvailableTss(level, 0) | 0x02);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void Far_JMP_to_a_busy_TSS_is_GP_with_the_TSS_selector(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bus.Memory[GdtBase + SelTssB + 5] = BusyTss(level);
            PlaceFar(cpu, bus, ring3: false, call: false, SelTssB);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelTssB);
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void Far_JMP_through_a_task_gate_to_a_busy_TSS_is_GP_with_the_TSS_selector(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bus.Memory[GdtBase + SelTssB + 5] = BusyTss(level);
            PlaceFar(cpu, bus, ring3: false, call: false, SelGate0);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelTssB);
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
        }

        // "In this way, the processor prevents a task from switching to itself" (section 7.6.1): the running
        // task's own TSS is busy.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void Far_JMP_to_the_running_task_itself_is_GP(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bus.Memory[GdtBase + SelTssA + 5] = BusyTss(level);
            PlaceFar(cpu, bus, ring3: false, call: false, SelTssA);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelTssA);
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
            Assert.That(bus.Memory[GdtBase + SelTssA + 5], Is.EqualTo(BusyTss(level)), "the running task is still busy");
        }

        [TestCase(CpuLevel.Intel80286, SelTssB)]
        [TestCase(CpuLevel.Intel80386, SelTssB)]
        [TestCase(CpuLevel.Intel80386, SelGate0)]
        public void Far_CALL_to_a_busy_TSS_is_GP_with_the_TSS_selector(CpuLevel level, ushort operand)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bus.Memory[GdtBase + SelTssB + 5] = BusyTss(level);
            PlaceFar(cpu, bus, ring3: false, call: true, operand);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelTssB);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void INT_n_through_a_task_gate_to_a_busy_TSS_is_GP_with_the_TSS_selector(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bus.Memory[GdtBase + SelTssB + 5] = BusyTss(level);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntGateDpl0, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelTssB);
        }

        // ── IRET with NT set ─────────────────────────────────────────────────────────────

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void IRET_with_NT_set_to_a_TSS_that_is_not_busy_is_TS_with_the_back_link(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceTaskReturn(cpu, bus, SelTssB);                                  // B is available, not busy

            cpu.ExecuteOne();

            AssertFault(cpu, bus, TsHandler, SelTssB);
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
            Assert.That(bus.Memory[GdtBase + SelTssA + 5], Is.EqualTo(BusyTss(level)), "the running task is still marked busy");
            // The fourth word on the handler's stack is the FLAGS image of the interrupted program.
            Assert.That(ReadWord(bus, Ring0DataBase + cpu.Registers.SP + 6u) & 0x4000, Is.EqualTo(0x4000),
                "NT is still set in the flags saved for the handler");
            Assert.That(bus.Memory[GdtBase + SelTssB + 5], Is.EqualTo(AvailableTss(level, 0)), "the wanted TSS is as it was");
        }

        // The same IRET with the back link's TSS busy returns to that task: the refusal above is for the busy bit
        // and nothing else. "Busy bit of old task: Bit is cleared" and "Busy bit of new task: No change" (Table
        // 7-2, column IRET).
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void IRET_with_NT_set_to_a_busy_TSS_returns_to_that_task(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bus.Memory[GdtBase + SelTssB + 5] = BusyTss(level);
            PlaceTaskReturn(cpu, bus, SelTssB);

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelTssB, nested: false);
            Assert.That(bus.Memory[GdtBase + SelTssA + 5], Is.EqualTo(AvailableTss(level, 0)), "the task that was left is no longer busy");
            Assert.That(bus.Memory[GdtBase + SelTssB + 5], Is.EqualTo(BusyTss(level)), "the task returned to stays busy");
        }
    }
}
