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
    /// The selector of the new task's TSS - in a task gate, in the operand of a far JMP or CALL, or in the back
    /// link that IRET follows - must name a TSS descriptor in the GDT.
    /// </summary>
    /// <remarks>
    /// <para>
    /// "TSS descriptors only may reside in the GDT. An attempt to access a TSS using a selector with a set TI bit
    /// (which indicates the current LDT) generates an exception" (Intel 386 DX Microprocessor Programmer's
    /// Reference Manual, 1990, section 7.2, page 7-4). That sentence does not name the exception; the pages of the
    /// instructions do, and they do not agree with each other. For the selector in a task gate the manual prints
    /// three checks, in this order: "Must specify global in the local/global bit", "Index must be within GDT
    /// limits" and a check of the descriptor's type. The fault it prints for all three:
    /// </para>
    /// <para>
    ///  - JMP (page 17-89): #GP(TSS selector).
    ///  - CALL (page 17-44): #TS(TSS selector).
    ///  - INT and an interrupt or exception through a task gate in the IDT (page 17-76): #TS(TSS selector).
    ///  - IRET with NT set, for the back link (page 17-79): #TS(new TSS selector).
    ///  - 80286 (80286 and 80287 Programmer's Reference Manual, 1987, order number 210498-005): #GP (TSS
    ///    selector) for CALL (page B-25), JMP (page B-57) and INT (page B-49); #TS (new TSS selector) for IRET
    ///    (page B-51).
    /// </para>
    /// <para>
    /// What the tests pin: the fault printed on the page of the instruction, with one exception. For CALL on the
    /// 80386 and the i486 the tests pin #GP, not the #TS of the CALL page: the privilege check of the same CALL
    /// is #GP in this package (see TaskSwitchPrivilegeTests), and the two are kept the same until the owner
    /// decides what the CALL page means. It is NOT measured on a real 386.
    /// </para>
    /// <para>
    /// A far JMP or CALL straight to a TSS selector with the local bit set: the JMP and CALL pages have no line
    /// for it under TASK-STATE-SEGMENT. Section 7.2 says it is an exception; #GP with the selector is pinned, the
    /// same as through a gate. NOT measured.
    /// </para>
    /// <para>
    /// The error code is the selector with its local bit, so the handler can see which table was named (section
    /// 9.8, page 9-12, gives the TI bit of an error code this meaning).
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskGateTssSelectorTests
    {
        private const ushort BeyondGdt = 0x0068;       // the first selector past the GDT limit the tests set
        private const ushort GdtLimitForTest = 0x0067;

        // The fault the page of the instruction prints for a TSS selector that cannot be used (see the class
        // remarks).
        private static ushort HandlerForInt(CpuLevel level)
        {
            return level >= CpuLevel.Intel80386 ? TsHandler : GpHandler;
        }

        private static void AssertNothingSwitched(Cpu8086 cpu, TestBus bus, CpuLevel level)
        {
            AssertInOldTaskOnInstruction(cpu, bus, level >= CpuLevel.Intel80386);
            Assert.That(bus.Memory[LdtBase + (SelLocalTss & 0xFFF8) + 5] & 0x02, Is.EqualTo(0), "the TSS descriptor in the LDT is not marked busy");
        }

        // FIXTURE control: the descriptor in the LDT is a TSS that can be switched to. With the same descriptor
        // copied into the GDT the switch happens, so the refusals below are for the local bit and nothing else.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void The_same_TSS_descriptor_in_the_GDT_is_switched_to(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            for (uint i = 0; i < 8; i++)
            {
                bus.Memory[GdtBase + SelFree2 + i] = bus.Memory[LdtBase + (SelLocalTss & 0xFFF8u) + i];
            }
            SeedGate(bus, GdtBase + SelFree1, 0, SelFree2, 0x85);
            PlaceFar(cpu, bus, ring3: false, call: false, SelFree1);

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelFree2, nested: false);
        }

        // ── The local bit ────────────────────────────────────────────────────────────────

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        [TestCase(CpuLevel.Intel80486, false)]
        [TestCase(CpuLevel.Intel80486, true)]
        public void Far_transfer_through_a_task_gate_whose_TSS_selector_is_local_is_GP_with_the_TSS_selector(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedGate(bus, GdtBase + SelFree1, 0, SelLocalTss, 0x85);
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelLocalTss);
            AssertNothingSwitched(cpu, bus, level);
        }

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void Far_transfer_to_a_local_TSS_selector_is_GP_with_the_TSS_selector(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceFar(cpu, bus, ring3: false, call, SelLocalTss);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelLocalTss);
            AssertNothingSwitched(cpu, bus, level);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void INT_n_through_a_task_gate_whose_TSS_selector_is_local_is_the_fault_of_the_INT_page(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedGate(bus, IdtBase + (uint)IntFree * 8, 0, SelLocalTss, 0x85);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, HandlerForInt(level), SelLocalTss);
            AssertNothingSwitched(cpu, bus, level);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void IRET_with_NT_set_and_a_local_back_link_is_TS_with_the_back_link(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            // Busy, as a task to return to must be: only the local bit is wrong.
            bus.Memory[LdtBase + (SelLocalTss & 0xFFF8) + 5] |= 0x02;
            PlaceTaskReturn(cpu, bus, SelLocalTss);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, TsHandler, SelLocalTss);
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssA), "TR still names the running task");
        }

        // ── The index is past the end of the GDT ─────────────────────────────────────────

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void Far_transfer_through_a_task_gate_whose_TSS_selector_is_past_the_GDT_is_GP(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            cpu.Registers.State.GdtrLimit = GdtLimitForTest;
            SeedGate(bus, GdtBase + SelFree1, 0, BeyondGdt, 0x85);
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, BeyondGdt);
            AssertNothingSwitched(cpu, bus, level);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void INT_n_through_a_task_gate_whose_TSS_selector_is_past_the_GDT_is_the_fault_of_the_INT_page(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            cpu.Registers.State.GdtrLimit = GdtLimitForTest;
            SeedGate(bus, IdtBase + (uint)IntFree * 8, 0, BeyondGdt, 0x85);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, HandlerForInt(level), BeyondGdt);
            AssertNothingSwitched(cpu, bus, level);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void IRET_with_NT_set_and_a_back_link_past_the_GDT_is_TS(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            cpu.Registers.State.GdtrLimit = GdtLimitForTest;
            PlaceTaskReturn(cpu, bus, BeyondGdt);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, TsHandler, BeyondGdt);
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssA), "TR still names the running task");
        }

        // ── The descriptor is not a TSS ──────────────────────────────────────────────────
        // JMP: "Descriptor AR byte must specify available TSS (bottom bits 00001) ELSE #GP(TSS selector)"; INT:
        // "AR byte must specify available TSS (bottom bits 00001), else #TS(TSS selector"; IRET: "AR byte must
        // specify TSS, else #TS(new TSS selector)".
        // The data segment used is the stack segment of the running program, so its accessed bit is set and its
        // type field reads 3, the same four bits as a busy 16-bit TSS: only bit 4 of the access byte (set in a
        // code or data segment, clear in a system descriptor) tells the two apart.

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void Far_transfer_through_a_task_gate_that_names_a_data_segment_is_GP(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedGate(bus, GdtBase + SelFree1, 0, SelData0, 0x85);
            PlaceFar(cpu, bus, ring3: false, call, SelFree1);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, GpHandler, SelData0);
            AssertNothingSwitched(cpu, bus, level);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void INT_n_through_a_task_gate_that_names_a_data_segment_is_the_fault_of_the_INT_page(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            SeedGate(bus, IdtBase + (uint)IntFree * 8, 0, SelData0, 0x85);
            PlaceCode(cpu, bus, ring3: false, 0xCD, IntFree, 0x90, 0x90, 0x90);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, HandlerForInt(level), SelData0);
            AssertNothingSwitched(cpu, bus, level);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void IRET_with_NT_set_and_a_back_link_that_names_a_data_segment_is_TS(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceTaskReturn(cpu, bus, SelData0);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, TsHandler, SelData0);
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssA), "TR still names the running task");
        }
    }
}
