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
    /// The checks of the LDT selector and of the segment selectors that a task switch loads from the new TSS, and
    /// the task in which their faults are taken.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Intel 386 DX Microprocessor Programmer's Reference Manual (1990), Table 7-1 (page 7-10), after the line
    /// "Registers are loaded from the values in the TSS": 5 "LDT selector of new task is valid", TS; 6 "Code segment
    /// DPL matches selector RPL", TS; 7 "SS selector is valid", TS; 8 "Stack segment is present in memory", SF; 9
    /// "Stack segment DPL matches CPL", TS; 10 "LDT of new task is present in memory", TS; 11 "CS selector is
    /// valid", TS; 12 "Code segment is present in memory", NP; 13 "Stack segment DPL matches selector RPL", TS; 14
    /// "DS, ES, FS, and GS selectors are valid", TS; 15 "... are readable", TS; 16 "... are present in memory", NP;
    /// 17 "... DPL greater than or equal to CPL (unless these are conforming segments)", TS. Its note 2: "A selector
    /// is valid if it is in the compatible type of table (e.g., an LDT selector may not be in any table except the
    /// GDT), occupies an address within the table's segment limit, and refers to a compatible type of descriptor".
    /// Table 9-4 (page 9-17) adds "Stack segment is not writable" and "Code segment is not executable" as causes
    /// of #TS. The error code is the selector that failed; for the LDT the tests ask for the LDT selector, as Table
    /// 9-4 ("LDT segment") and the 80286 manual have it, where Table 7-1 prints "New Task's TSS".
    /// </para>
    /// <para>
    /// The 80286 (80286 and 80287 Programmer's Reference Manual, 1987, order number 210498-005, Table 8-1, page
    /// 8-6) has other faults for some of them: 4 "LDT selector of incoming TSS is valid" and 5 "LDT of incoming TSS
    /// is present", Invalid TSS, LDT selector; 6 "CS selector is valid", Invalid TSS; 7 "Code segment is present",
    /// NP; 8 "Code segment DPL matches CS RPL", Invalid TSS; 9 "Stack segment is valid", SF; 10 "Stack segment is
    /// writable data segment", GP; 11 "Stack segment is present", SF; 12 "Stack segment DPL = CPL", SF; 13 "DS/ES
    /// selectors are valid", GP; 14 "DS/ES segments are readable", GP; 15 "DS/ES segments are present", NP; 16
    /// "DS/ES segment DPL >= CPL if not conform", GP.
    /// </para>
    /// <para>
    /// Where the fault is taken: "Load the new task's state from its TSS and continue execution ... Any errors
    /// detected in this step occur in the context of the new task. To an exception handler, the first instruction
    /// of the new task appears not to have executed" (386 manual, section 7.5, step 5, page 7-9). Section 9.9.10
    /// (page 9-17): "Once the existence of the new TSS is verified, the task switch is considered complete; i.e.,
    /// the TR register is loaded with a selector for the new TSS and, if the switch is due to a CALL or interrupt,
    /// the Link field of the new TSS references the old TSS. Any errors discovered by the processor after this
    /// point are handled in the context of the new task." Section 9.9.11 (page 9-18): "During a task switch, the
    /// processor first loads all the segment registers, then checks their contents for validity."
    /// </para>
    /// <para>
    /// The order in which the registers are checked is not the same in the two tables, and step 6 of Table 7-1
    /// cannot come before step 11 (the DPL of a code segment cannot be read before its selector is found valid).
    /// Intel's manual of 1997 (243192-001, page 6-13) says of its own copy of the table: "The exact order is model
    /// specific". Each test here has one thing wrong, so no test depends on the order.
    /// </para>
    /// <para>
    /// The new task is a level 3 task. A fault in it enters the handler through an interrupt gate on the level 0
    /// stack named by the NEW task's TSS, so the handler can run even when the new task's own stack segment was
    /// never checked. Each test then runs one instruction of the handler.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchLoadedStateTests
    {
        private const ushort PastGdt = 0x0068;         // the first selector past the GDT limit a test sets
        private const ushort ShortGdtLimit = 0x0067;
        private const ushort NewCs = SelCode3 | 3;

        // What is wrong with the selector a test puts into the new TSS.
        public enum Wrong
        {
            PastTheTable,
            WrongType,
            NotPresent,
            PrivilegeLevel,
        }

        private static bool Is386(CpuLevel level)
        {
            return level >= CpuLevel.Intel80386;
        }

        private static void AssertHandlerRuns(Cpu8086 cpu)
        {
            ushort handler = cpu.Registers.IP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)(handler + 1)), "the handler runs: its first instruction was executed");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode0));
        }

        // FIXTURE control: task B as the tests make it, with nothing wrong, is switched to and runs at level 3.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void The_level_3_task_with_nothing_wrong_is_switched_to(CpuLevel level)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Ds, SelData3 | 3, 0, 0);

            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.TrSelector, Is.EqualTo(SelTssB));
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp));
            Assert.That(s.CS, Is.EqualTo(NewCs));
            Assert.That(s.SS, Is.EqualTo((ushort)(SelData3 | 3)));
            Assert.That(cpu.Registers.SP, Is.EqualTo(NewTaskSp));
            Assert.That(RetroCore.CPU.Intelx86.Instructions.Instructions.CurrentCpl(ref s), Is.EqualTo(3));
        }

        // ── The LDT selector ─────────────────────────────────────────────────────────────

        [TestCase(CpuLevel.Intel80286, Wrong.PastTheTable)]
        [TestCase(CpuLevel.Intel80286, Wrong.WrongType)]
        [TestCase(CpuLevel.Intel80286, Wrong.NotPresent)]
        [TestCase(CpuLevel.Intel80386, Wrong.PastTheTable)]
        [TestCase(CpuLevel.Intel80386, Wrong.WrongType)]
        [TestCase(CpuLevel.Intel80386, Wrong.NotPresent)]
        [TestCase(CpuLevel.Intel80486, Wrong.NotPresent)]
        public void An_LDT_selector_that_cannot_be_used_is_TS_with_the_LDT_selector_in_the_new_task(CpuLevel level, Wrong wrong)
        {
            ushort selector = wrong switch
            {
                Wrong.PastTheTable => PastGdt,
                Wrong.WrongType => SelData0,               // a data segment, not an LDT
                _ => SelFree1,
            };
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Ldt, selector, wrong == Wrong.NotPresent ? (byte)0x02 : (byte)0, 0);

            AssertFaultInNewTask(cpu, bus, TsHandler, selector, SelTssB, NewCs);
            AssertHandlerRuns(cpu);
        }

        // "An LDT selector may not be in any table except the GDT" (note 2 of Table 7-1): the LDT selector of the
        // new task has its local bit set and names a good LDT descriptor's copy in the old task's LDT.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void An_LDT_selector_with_the_local_bit_set_is_TS_in_the_new_task(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            MakeRing3Task(bus, TssBaseB, Is386(level));
            SeedSeg(bus, LdtBase + 0x10, 0x00FF, LdtBase, 0x82);                // an LDT descriptor, but in the LDT
            SetTssField(bus, TssBaseB, Is386(level), TssField.Ldt, 0x0014);
            bus.Memory[Ring0CodeBase + TsHandler] = 0x90;
            PlaceFar(cpu, bus, ring3: false, call: false, SelTssB);

            cpu.ExecuteOne();

            AssertFaultInNewTask(cpu, bus, TsHandler, 0x0014, SelTssB, NewCs);
            AssertHandlerRuns(cpu);
        }

        // Makes the machine with task B as a level 3 task, changes one field of B's TSS, puts the descriptor a test
        // needs into the free GDT slot (access 0 = leave the slot empty), cuts the GDT off after that slot, and
        // runs a far JMP (or CALL) from the running level 0 task to B.
        private static Cpu8086 MakeAndSwitchWithSeed(CpuLevel level, out TestBus bus, TssField field, ushort value, byte access, uint baseAddr, bool call = false)
        {
            Cpu8086 cpu = MakeCpu(level, out bus);
            MakeRing3Task(bus, TssBaseB, Is386(level));
            SetTssField(bus, TssBaseB, Is386(level), field, value);
            if (access != 0)
            {
                SeedSeg(bus, GdtBase + SelFree1, 0xFFFF, baseAddr, access);
            }
            cpu.Registers.State.GdtrLimit = ShortGdtLimit;
            bus.Memory[Ring0CodeBase + TsHandler] = 0x90;
            bus.Memory[Ring0CodeBase + NpHandler] = 0x90;
            bus.Memory[Ring0CodeBase + SsHandler] = 0x90;
            bus.Memory[Ring0CodeBase + GpHandler] = 0x90;
            PlaceFar(cpu, bus, ring3: false, call, SelTssB);
            cpu.ExecuteOne();
            return cpu;
        }

        // ── The code segment ─────────────────────────────────────────────────────────────
        // Every selector here has RPL 3, so the fault enters the handler from level 3 on the new task's level 0
        // stack.

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void A_CS_selector_past_the_GDT_is_TS_with_the_CS_selector_in_the_new_task(CpuLevel level)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Cs, PastGdt | 3, 0, 0);

            AssertFaultInNewTask(cpu, bus, TsHandler, PastGdt, SelTssB, PastGdt | 3);
            Assert.That(cpu.Registers.State.DS, Is.EqualTo((ushort)(SelData3 | 3)), "DS holds the selector from the new TSS: the selectors are loaded before they are checked");
            Assert.That(ReadWord(bus, Ring0DataBase + cpu.Registers.SP + 10u), Is.EqualTo((ushort)(SelData3 | 3)), "saved SS = the selector from the new TSS");
            AssertHandlerRuns(cpu);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void A_CS_selector_that_names_a_data_segment_is_TS_in_the_new_task(CpuLevel level)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Cs, SelData3 | 3, 0, 0);

            AssertFaultInNewTask(cpu, bus, TsHandler, SelData3, SelTssB, SelData3 | 3);
            AssertHandlerRuns(cpu);
        }

        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void A_code_segment_that_is_not_present_is_NP_with_the_CS_selector_in_the_new_task(CpuLevel level)
        {
            // Level 3 code segment, readable, present bit clear.
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Cs, SelFree1 | 3, 0x7A, Ring3CodeBase);

            AssertFaultInNewTask(cpu, bus, NpHandler, SelFree1, SelTssB, SelFree1 | 3);
            AssertHandlerRuns(cpu);
        }

        // "Code segment DPL matches selector RPL": a level 0 code segment named with RPL 3. Table 9-4: "Non-conforming
        // code segment DPL not equal to CPL".
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void A_code_segment_whose_DPL_is_not_the_RPL_of_its_selector_is_TS_in_the_new_task(CpuLevel level)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Cs, SelCode0 | 3, 0, 0);

            AssertFaultInNewTask(cpu, bus, TsHandler, SelCode0, SelTssB, SelCode0 | 3);
            AssertHandlerRuns(cpu);
        }

        // A null CS selector names no code segment: #TS with error code 0. The new task would run at level 0 (the
        // RPL of the null selector), so an interrupt gate would push onto the new task's own stack, which was
        // never checked. The manual's advice is followed instead: "To ensure a TSS is available to process the
        // exception, the handler for an invalid-TSS exception must be a task called using a task gate" (section
        // 9.9.10, page 9-17). The handler is task C; it is nested in task B, the task with the null CS.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void A_null_CS_selector_is_TS_0_in_the_new_task_and_a_handler_task_runs(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            bool tss32 = Is386(level);
            SetTssField(bus, TssBaseB, tss32, TssField.Cs, 0);
            SeedGate(bus, IdtBase + 10 * 8, 0, SelTssC, 0x85);                   // #TS goes to task C
            bus.Memory[Ring0CodeBase + NewTaskIp] = 0x90;
            PlaceFar(cpu, bus, ring3: false, call: false, SelTssB);

            cpu.ExecuteOne();

            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.TrSelector, Is.EqualTo(SelTssC), "the #TS handler task runs");
            Assert.That(ReadWord(bus, TssBaseC), Is.EqualTo(SelTssB), "its back link names task B: the fault was taken in the new task");
            Assert.That(ReadWord(bus, TssBaseB + (tss32 ? 0x20u : 0x0Eu)), Is.EqualTo(NewTaskIp),
                "the address saved for task B is its first instruction");
            // The error code is on the handler task's stack: a doubleword in a 32-bit task, a word in a 16-bit one.
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(NewTaskSp - (tss32 ? 4 : 2))));
            Assert.That(ReadWord(bus, Ring0DataBase + cpu.Registers.SP), Is.EqualTo(0), "error code 0: the null selector");
            AssertHandlerRuns(cpu);
        }

        // ── The stack segment ────────────────────────────────────────────────────────────

        // 80386: "SS selector is valid", TS. 80286: "Stack segment is valid", SF.
        [TestCase(CpuLevel.Intel80286, SsHandler)]
        [TestCase(CpuLevel.Intel80386, TsHandler)]
        [TestCase(CpuLevel.Intel80486, TsHandler)]
        public void An_SS_selector_past_the_GDT_faults_with_the_SS_selector_in_the_new_task(CpuLevel level, ushort handler)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Ss, PastGdt | 3, 0, 0);

            AssertFaultInNewTask(cpu, bus, handler, PastGdt, SelTssB, NewCs);
            AssertHandlerRuns(cpu);
        }

        // 80386: Table 9-4, "Stack segment is not writable", TS. 80286: "Stack segment is writable data segment", GP.
        [TestCase(CpuLevel.Intel80286, GpHandler)]
        [TestCase(CpuLevel.Intel80386, TsHandler)]
        public void A_stack_segment_that_is_not_writable_faults_in_the_new_task(CpuLevel level, ushort handler)
        {
            // Level 3 data segment, read only.
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Ss, SelFree1 | 3, 0xF0, 0x000F0000);

            AssertFaultInNewTask(cpu, bus, handler, SelFree1, SelTssB, NewCs);
            AssertHandlerRuns(cpu);
        }

        // "Stack segment is present in memory", SF, on both. Section 9.9.12 (page 9-18): "in the case of a stack
        // exception from loading a not-present stack-segment descriptor during a task switch, the indicated
        // instruction is the first instruction of the new task."
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void A_stack_segment_that_is_not_present_is_SS_with_the_SS_selector_in_the_new_task(CpuLevel level)
        {
            // Level 3 data segment, writable, present bit clear.
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Ss, SelFree1 | 3, 0x72, 0x000F0000);

            AssertFaultInNewTask(cpu, bus, SsHandler, SelFree1, SelTssB, NewCs);
            AssertHandlerRuns(cpu);
        }

        // 80386: "Stack segment DPL matches CPL", TS. 80286: "Stack segment DPL = CPL", SF. A level 0 data segment
        // for a level 3 task.
        [TestCase(CpuLevel.Intel80286, SsHandler)]
        [TestCase(CpuLevel.Intel80386, TsHandler)]
        public void A_stack_segment_whose_DPL_is_not_the_CPL_faults_in_the_new_task(CpuLevel level, ushort handler)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Ss, SelData0 | 3, 0, 0);

            AssertFaultInNewTask(cpu, bus, handler, SelData0, SelTssB, NewCs);
            AssertHandlerRuns(cpu);
        }

        // 80386 only: "Stack segment DPL matches selector RPL", TS (step 13). The 80286 table has no such line.
        // The level 3 stack segment named with RPL 0.
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void A_stack_selector_whose_RPL_is_not_the_DPL_is_TS_in_the_new_task(CpuLevel level)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Ss, SelData3, 0, 0);

            AssertFaultInNewTask(cpu, bus, TsHandler, SelData3, SelTssB, NewCs);
            AssertHandlerRuns(cpu);
        }

        // ── DS, ES, FS and GS ────────────────────────────────────────────────────────────

        private static ushort DataHandler(CpuLevel level, Wrong wrong)
        {
            if (wrong == Wrong.NotPresent)
            {
                return NpHandler;
            }
            return Is386(level) ? TsHandler : GpHandler;
        }

        [TestCase(CpuLevel.Intel80286, TssField.Ds, Wrong.PastTheTable)]
        [TestCase(CpuLevel.Intel80286, TssField.Ds, Wrong.WrongType)]
        [TestCase(CpuLevel.Intel80286, TssField.Ds, Wrong.NotPresent)]
        [TestCase(CpuLevel.Intel80286, TssField.Ds, Wrong.PrivilegeLevel)]
        [TestCase(CpuLevel.Intel80286, TssField.Es, Wrong.PastTheTable)]
        [TestCase(CpuLevel.Intel80286, TssField.Es, Wrong.NotPresent)]
        [TestCase(CpuLevel.Intel80386, TssField.Ds, Wrong.PastTheTable)]
        [TestCase(CpuLevel.Intel80386, TssField.Ds, Wrong.WrongType)]
        [TestCase(CpuLevel.Intel80386, TssField.Ds, Wrong.NotPresent)]
        [TestCase(CpuLevel.Intel80386, TssField.Ds, Wrong.PrivilegeLevel)]
        [TestCase(CpuLevel.Intel80386, TssField.Es, Wrong.PastTheTable)]
        [TestCase(CpuLevel.Intel80386, TssField.Es, Wrong.WrongType)]
        [TestCase(CpuLevel.Intel80386, TssField.Fs, Wrong.PastTheTable)]
        [TestCase(CpuLevel.Intel80386, TssField.Fs, Wrong.NotPresent)]
        [TestCase(CpuLevel.Intel80386, TssField.Gs, Wrong.PastTheTable)]
        [TestCase(CpuLevel.Intel80386, TssField.Gs, Wrong.PrivilegeLevel)]
        [TestCase(CpuLevel.Intel80486, TssField.Ds, Wrong.PastTheTable)]
        [TestCase(CpuLevel.Intel80486, TssField.Gs, Wrong.WrongType)]
        public void A_data_segment_selector_that_cannot_be_used_faults_with_that_selector_in_the_new_task(CpuLevel level, TssField field, Wrong wrong)
        {
            ushort selector;
            byte access = 0;
            uint baseAddr = 0x000F0000;
            switch (wrong)
            {
                case Wrong.PastTheTable:
                    selector = PastGdt | 3;
                    break;
                case Wrong.WrongType:
                    selector = SelFree1 | 3;
                    access = 0xF8;                      // level 3 code segment, execute only: not readable
                    baseAddr = Ring3CodeBase;
                    break;
                case Wrong.NotPresent:
                    selector = SelFree1 | 3;
                    access = 0x72;                      // level 3 data segment, present bit clear
                    break;
                default:
                    selector = SelData0 | 3;            // a level 0 data segment for a level 3 task
                    break;
            }
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, field, selector, access, baseAddr);

            AssertFaultInNewTask(cpu, bus, DataHandler(level, wrong), (ushort)(selector & 0xFFFC), SelTssB, NewCs);
            ref CpuState8086 s = ref cpu.Registers.State;
            ushort loaded = field switch
            {
                TssField.Ds => s.DS,
                TssField.Es => s.ES,
                TssField.Fs => s.FS,
                _ => s.GS,
            };
            Assert.That(loaded, Is.EqualTo(selector), "the register holds the selector from the new TSS");
            // The state of the task that was left is in its TSS: the address after the far JMP (5 bytes).
            Assert.That(ReadWord(bus, TssBaseA + (Is386(level) ? 0x20u : 0x0Eu)), Is.EqualTo((ushort)(CodeStart + 5)),
                "the old task's state was saved before the new one was loaded");
            AssertHandlerRuns(cpu);
        }

        // A null selector in DS, ES, FS or GS is allowed: the task is switched to.
        [TestCase(CpuLevel.Intel80286, TssField.Ds)]
        [TestCase(CpuLevel.Intel80386, TssField.Es)]
        [TestCase(CpuLevel.Intel80386, TssField.Gs)]
        public void A_null_data_segment_selector_is_allowed(CpuLevel level, TssField field)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, field, 0, 0, 0);

            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssB));
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp), "the new task runs");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(NewCs));
        }

        // A readable code segment may be loaded into a data segment register ("DS, ES, FS, and GS segments are
        // readable" is the whole type rule), and a conforming one is not checked against the CPL ("unless these are
        // conforming segments"): a level 0 conforming readable code segment in DS of a level 3 task.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void A_conforming_readable_code_segment_of_level_0_is_allowed_in_DS_of_a_level_3_task(CpuLevel level)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Ds, SelFree1 | 3, 0x9E, Ring0CodeBase);

            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssB));
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp), "the new task runs");
            Assert.That(cpu.Registers.State.DS, Is.EqualTo((ushort)(SelFree1 | 3)));
        }

        // ── A far CALL: the new task is nested when the fault is taken ───────────────────

        // "if the switch is due to a CALL or interrupt, the Link field of the new TSS references the old TSS"
        // (section 9.9.10). NT is set in the new task, so the flags saved for the handler have it.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void After_a_far_CALL_the_back_link_and_NT_are_those_of_the_new_task_when_the_fault_is_taken(CpuLevel level)
        {
            Cpu8086 cpu = MakeAndSwitchWithSeed(level, out TestBus bus, TssField.Ds, PastGdt | 3, 0, 0, call: true);

            AssertFaultInNewTask(cpu, bus, DataHandler(level, Wrong.PastTheTable), PastGdt, SelTssB, NewCs);
            Assert.That(ReadWord(bus, TssBaseB), Is.EqualTo(SelTssA), "the back link of the new TSS names the old task");
            Assert.That(ReadWord(bus, Ring0DataBase + cpu.Registers.SP + 6u) & 0x4000, Is.EqualTo(0x4000),
                "NT is set in the flags saved for the handler");
            AssertHandlerRuns(cpu);
        }

        // ── The entry point ──────────────────────────────────────────────────────────────

        // "IP must be in code segment limit ELSE #GP(0)" stands after SWITCH-TASKS on the JMP page (17-89); the
        // 80286: "Validate the IP field of the new TSS and then start executing the new task" (section 8.3, page
        // 8-5) and "IP must be in code segment limit else #GP(0)" (page B-58). Table 7-1 has no line for it. The
        // new task's code segment has limit 00FF and its IP is 1234. The fault may be raised by the JMP or by the
        // fetch of the new task's first instruction; either way it is #GP(0) in the new task with the entry point
        // as saved address, so the test lets the processor take one more step if it is not in a handler yet.
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void An_entry_point_past_the_limit_of_the_new_code_segment_is_GP_0_in_the_new_task(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            MakeRing3Task(bus, TssBaseB, Is386(level));
            SeedSeg(bus, GdtBase + SelFree1, 0x00FF, Ring3CodeBase, 0xFA);
            SetTssField(bus, TssBaseB, Is386(level), TssField.Cs, SelFree1 | 3);
            bus.Memory[Ring0CodeBase + GpHandler] = 0x90;
            PlaceFar(cpu, bus, ring3: false, call: false, SelTssB);
            cpu.ExecuteOne();
            if (cpu.Registers.IP == NewTaskIp)
            {
                cpu.ExecuteOne();
            }

            AssertFaultInNewTask(cpu, bus, GpHandler, 0, SelTssB, SelFree1 | 3);
            AssertHandlerRuns(cpu);
        }
    }
}
