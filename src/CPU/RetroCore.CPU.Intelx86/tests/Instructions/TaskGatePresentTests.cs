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
    /// A task gate, and the TSS descriptor it leads to, must be marked present before a task is switched.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The gate. "Task Gate must be present ELSE #NP(gate selector)" stands under TASK-GATE on the JMP page
    /// (17-89) and on the CALL page (17-44) of the Intel 386 DX Microprocessor Programmer's Reference Manual
    /// (1990), after the two privilege lines, so a gate that fails both checks gives the privilege fault. Section
    /// 9.9.11 (page 9-17) lists "While attempting to use a gate descriptor which is marked segment-not-present"
    /// among the causes of the segment-not-present fault. The 80286 has the same lines: "Task Gate must be
    /// PRESENT else #NP (gate selector)" (80286 and 80287 Programmer's Reference Manual, 1987, order number
    /// 210498-005, page B-25 for CALL, page B-57 for JMP).
    /// </para>
    /// <para>
    /// A task gate in the IDT: "Gate must be present, else #NP(vector number * 8+2+EXT)" (INT, page 17-74).
    /// </para>
    /// <para>
    /// The TSS descriptor: "Task State Segment must be present ELSE #NP(TSS selector)" (JMP page 17-89, CALL page
    /// 17-44, INT page 17-76), and step 1 of Table 7-1 (page 7-10): "TSS descriptor is present in memory", NP,
    /// error code "New Task's TSS".
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskGatePresentTests
    {
        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        [TestCase(CpuLevel.Intel80486, false)]
        [TestCase(CpuLevel.Intel80486, true)]
        public void Far_transfer_through_a_task_gate_that_is_not_present_is_NP_with_the_gate_selector(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedGate(bus, GdtBase + SelFree1, 0, SelTssB, 0x05);                 // task gate to B, DPL 0, P = 0
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, NpHandler, SelFree1);
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
            Assert.That(bus.Memory[GdtBase + SelTssB + 5], Is.EqualTo(AvailableTss(level, 0)), "the TSS behind the gate is not marked busy");
        }

        // The same gate, marked present, switches: the gate above is refused for its present bit and nothing else.
        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void The_same_task_gate_marked_present_switches(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedGate(bus, GdtBase + SelFree1, 0, SelTssB, 0x85);
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelTssB, nested: call);
        }

        // The privilege lines stand before the present line: a selector with RPL 3 for a level 0 gate that is
        // not present gives #GP, not #NP.
        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void A_task_gate_that_fails_the_privilege_check_and_is_not_present_is_GP(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedGate(bus, GdtBase + SelFree1, 0, SelTssB, 0x05);
            PlaceFar(cpu, bus, ring3: false, call, (ushort)(SelFree1 | 3));

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelFree1);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void INT_n_through_a_task_gate_in_the_IDT_that_is_not_present_is_NP_with_the_vector(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedGate(bus, IdtBase + (uint)IntFree * 8, 0, SelTssB, 0x05);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            // Error code: vector number * 8 + 2 (the IDT bit), EXT clear for a software interrupt.
            AssertFault(cpu, bus, NpHandler, (ushort)(IntFree * 8 + 2));
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
        }

        // ── The TSS descriptor is not present ────────────────────────────────────────────
        // Only the fault and its error code here; that the saved address is the instruction's is tested in
        // TaskSwitchFaultStageTests.

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void Far_transfer_to_a_TSS_that_is_not_present_is_NP_with_the_TSS_selector(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedSeg(bus, GdtBase + SelFree1, TssLimit(level), TssBaseB, (byte)(AvailableTss(level, 0) & 0x7F));
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, NpHandler, SelFree1);
        }

        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void Far_transfer_through_a_present_task_gate_to_a_TSS_that_is_not_present_is_NP_with_the_TSS_selector(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedSeg(bus, GdtBase + SelFree1, TssLimit(level), TssBaseB, (byte)(AvailableTss(level, 0) & 0x7F));
            SeedGate(bus, GdtBase + SelFree2, 0, SelFree1, 0x85);
            PlaceFar(cpu, bus, ring3: false, call, SelFree2);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, NpHandler, SelFree1);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void INT_n_through_a_task_gate_in_the_IDT_to_a_TSS_that_is_not_present_is_NP_with_the_TSS_selector(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedSeg(bus, GdtBase + SelFree1, TssLimit(level), TssBaseB, (byte)(AvailableTss(level, 0) & 0x7F));
            SeedGate(bus, IdtBase + (uint)IntFree * 8, 0, SelFree1, 0x85);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, NpHandler, SelFree1);
        }
    }
}
