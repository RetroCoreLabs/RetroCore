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
    /// Who may switch tasks with a far JMP, a far CALL or INT n: the privilege checks made before the switch.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The rule: "A procedure may not select a task gate descriptor unless the selector's RPL and the CPL of the
    /// procedure are numerically less than or equal to the DPL of the descriptor ... (Note that when a task gate is
    /// used, the DPL of the destination TSS descriptor is not used.)" (Intel 386 DX Microprocessor Programmer's
    /// Reference Manual, 1990, section 7.4, page 7-7), and "Data-access privilege rules apply to JMP and CALL
    /// instructions. The DPL of the TSS descriptor and the task gate must be greater than or equal to both the CPL
    /// and the RPL of the gate selector. Exceptions, interrupts, and IRET instructions are permitted to switch tasks
    /// regardless of the DPL of the destination task gate or TSS descriptor" (section 7.5, step 1, page 7-9).
    /// </para>
    /// <para>
    /// The fault. JMP, page 17-89: "Gate descriptor DPL must be >= CPL ELSE #GP(gate selector); Gate descriptor
    /// DPL must be >= gate selector RPL ELSE #GP(gate selector)" and "TSS DPL must be >= CPL ELSE #GP(TSS
    /// selector); TSS DPL must be >= TSS selector RPL ELSE #GP(TSS selector)". The 80286 prints #GP for JMP and for
    /// CALL (80286 and 80287 Programmer's Reference Manual, 1987, order number 210498-005, pages B-25, B-57 and
    /// B-58).
    /// </para>
    /// <para>
    /// For CALL the 386 manual does not agree with itself. Its CALL page (17-44) prints #TS for the same two
    /// checks; its chapter on exceptions gives the cases of #TS in Table 9-5, all of them a new TSS that is not
    /// valid and none of them a privilege rule, and lists "Violating privilege rules" under #GP (section 9.8.13).
    /// The tests here pin #GP for CALL on every processor: the 80286 page, the JMP page and the exception chapter
    /// say so, and only the CALL page says #TS. It is NOT measured on a real 386.
    /// </para>
    /// <para>
    /// Software interrupts, INT page 17-74: "IF software interrupt (* i.e. caused by INT n, INT 3, or INTO *) THEN
    /// IF gate descriptor DPL less than CPL THEN #GP(vector number * 8+2+EXT)", written before the split into
    /// interrupt, trap and task gates, so it holds for a task gate in the IDT too.
    /// </para>
    /// <para>
    /// Every refused switch is checked in four ways: the handler that was entered tells #GP from #TS, the error
    /// code on the handler's stack is the selector, the saved instruction pointer is the refused instruction
    /// (section 7.5, step 2: errors up to the present check "occur in the context of the current task" and the
    /// return address points to the instruction), and TR and the busy bit of the wanted TSS are as before.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchPrivilegeTests
    {
        // The switch was refused with #GP(selector) and nothing of the task state changed.
        private static void AssertRefused(Cpu8086 cpu, TestBus bus, bool fromRing3, ushort errorCode, ushort tssSelector, byte tssAccess)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(cpu.Registers.IP, Is.Not.EqualTo(TsHandler), "the fault is #GP, not #TS (see the class remarks)");
            Assert.That(cpu.Registers.IP, Is.EqualTo(GpHandler), "no #GP: the processor is not in the #GP handler");
            Assert.That(s.CS, Is.EqualTo(SelCode0));
            // 16-bit interrupt gate: the handler's stack holds, from the top, error code, IP, CS, FLAGS and,
            // coming from level 3, SP and SS.
            uint top = Ring0DataBase + cpu.Registers.SP;
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(Ring0StackTop - (fromRing3 ? 12 : 8))));
            Assert.That(ReadWord(bus, top), Is.EqualTo(errorCode), "error code = the selector that was refused");
            Assert.That(ReadWord(bus, top + 2), Is.EqualTo(CodeStart), "saved IP = the refused instruction, so it can be run again");
            Assert.That(ReadWord(bus, top + 4), Is.EqualTo(fromRing3 ? (ushort)(SelCode3 | 3) : SelCode0), "saved CS");
            Assert.That(s.TrSelector, Is.EqualTo(SelTssA), "TR still names the running task");
            Assert.That(bus.Memory[GdtBase + tssSelector + 5], Is.EqualTo(tssAccess), "the wanted TSS is not marked busy");
            Assert.That(s.Nt, Is.False, "NT is not set");
        }

        // ── Refused: the descriptor is more privileged than the program ──────────────────

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        [TestCase(CpuLevel.Intel80486, false)]
        [TestCase(CpuLevel.Intel80486, true)]
        public void Far_transfer_from_level_3_through_a_level_0_task_gate_is_GP_with_the_gate_selector(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceFar(cpu, bus, ring3: true, call, SelGate0);

            cpu.ExecuteOne();

            AssertRefused(cpu, bus, fromRing3: true, SelGate0, SelTssB, AvailableTss(level, 0));
        }

        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        [TestCase(CpuLevel.Intel80486, false)]
        [TestCase(CpuLevel.Intel80486, true)]
        public void Far_transfer_from_level_3_to_a_level_0_TSS_is_GP_with_the_TSS_selector(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceFar(cpu, bus, ring3: true, call, SelTssB);

            cpu.ExecuteOne();

            AssertRefused(cpu, bus, fromRing3: true, SelTssB, SelTssB, AvailableTss(level, 0));
        }

        // The RPL of the selector counts as well: level 0 code that uses a selector with RPL 3 is refused.
        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void Far_transfer_from_level_0_with_RPL_3_through_a_level_0_task_gate_is_GP(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceFar(cpu, bus, ring3: false, call, (ushort)(SelGate0 | 3));

            cpu.ExecuteOne();

            AssertRefused(cpu, bus, fromRing3: false, SelGate0, SelTssB, AvailableTss(level, 0));
        }

        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void Far_transfer_from_level_0_with_RPL_3_to_a_level_0_TSS_is_GP(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceFar(cpu, bus, ring3: false, call, (ushort)(SelTssB | 3));

            cpu.ExecuteOne();

            AssertRefused(cpu, bus, fromRing3: false, SelTssB, SelTssB, AvailableTss(level, 0));
        }

        // ── Allowed: the same transfers with enough privilege still switch ───────────────

        // "When a task gate is used, the DPL of the destination TSS descriptor is not used": level 3 code goes
        // through a level 3 gate to a task whose TSS descriptor has DPL 0.
        [TestCase(CpuLevel.Intel80286, false)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void Far_transfer_from_level_3_through_a_level_3_task_gate_switches_to_a_level_0_TSS(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceFar(cpu, bus, ring3: true, call, (ushort)(SelGate3 | 3));

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelTssB, nested: call);
        }

        [TestCase(CpuLevel.Intel80286, true)]
        [TestCase(CpuLevel.Intel80386, false)]
        [TestCase(CpuLevel.Intel80386, true)]
        public void Far_transfer_from_level_3_to_a_level_3_TSS_switches(CpuLevel level, bool call)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceFar(cpu, bus, ring3: true, call, (ushort)(SelTssC | 3));

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelTssC, nested: call);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Far_transfer_from_level_0_to_a_level_0_TSS_switches(bool call)
        {
            Cpu8086 cpu = MakeCpu(CpuLevel.Intel80386, out TestBus bus);
            PlaceFar(cpu, bus, ring3: false, call, SelTssB);

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelTssB, nested: call);
        }

        // ── A task gate in the IDT ───────────────────────────────────────────────────────

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void INT_n_from_level_3_through_a_level_0_task_gate_in_the_IDT_is_GP(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            PlaceCode(cpu, bus, ring3: true, 0xCD, IntGateDpl0, 0x90, 0x90, 0x90);      // INT 60h

            cpu.ExecuteOne();

            // Error code: vector number * 8 + 2 (the IDT bit), EXT clear for a software interrupt.
            AssertRefused(cpu, bus, fromRing3: true, (ushort)(IntGateDpl0 * 8 + 2), SelTssB, AvailableTss(level, 0));
        }

        [Test]
        public void INT_n_from_level_3_through_a_level_3_task_gate_in_the_IDT_switches()
        {
            Cpu8086 cpu = MakeCpu(CpuLevel.Intel80386, out TestBus bus);
            PlaceCode(cpu, bus, ring3: true, 0xCD, IntGateDpl3, 0x90, 0x90, 0x90);      // INT 61h

            cpu.ExecuteOne();

            AssertSwitched(cpu, SelTssB, nested: true);
        }

        // "Exceptions, interrupts, and IRET instructions are permitted to switch tasks regardless of the DPL of the
        // destination task gate or TSS descriptor": an interrupt from outside that arrives while level 3 code runs
        // goes through the level 0 task gate.
        [Test]
        public void An_external_interrupt_at_level_3_goes_through_a_level_0_task_gate_in_the_IDT()
        {
            Cpu8086 cpu = MakeCpu(CpuLevel.Intel80386, out TestBus bus);
            PlaceCode(cpu, bus, ring3: true, 0x90, 0x90, 0x90, 0x90, 0x90);

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseExternalInterrupt(ref cpu.Registers.State, IntGateDpl0);

            AssertSwitched(cpu, SelTssB, nested: true);
        }
    }
}
