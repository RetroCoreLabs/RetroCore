//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Intelx86.Translation;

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
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00080000u;
        private const uint TssBaseA = 0x000C0000u;     // the running task
        private const uint TssBaseB = 0x000C1000u;     // the wanted task, descriptor DPL 0
        private const uint TssBaseC = 0x000C2000u;     // a wanted task whose descriptor has DPL 3
        private const uint Ring0DataBase = 0x000B0000u;
        private const uint Ring3CodeBase = 0x000E0000u;
        private const uint Ring0CodeBase = 0x000A0000u;

        private const ushort SelCode0 = 0x0008;
        private const ushort SelData0 = 0x0010;
        private const ushort SelCode3 = 0x0018;
        private const ushort SelData3 = 0x0020;
        private const ushort SelTssA = 0x0028;
        private const ushort SelTssB = 0x0030;         // TSS, DPL 0
        private const ushort SelGate0 = 0x0038;        // task gate to B, DPL 0
        private const ushort SelGate3 = 0x0040;        // task gate to B, DPL 3
        private const ushort SelTssC = 0x0048;         // TSS, DPL 3

        private const ushort GpHandler = 0xAABB;
        private const ushort TsHandler = 0xCCDD;
        private const ushort NewTaskIp = 0x1234;
        private const ushort CodeStart = 0x0200;
        private const ushort Ring0StackTop = 0x1000;

        private const byte IntGateDpl0 = 0x60;         // IDT task gate, DPL 0
        private const byte IntGateDpl3 = 0x61;         // IDT task gate, DPL 3

        // One fixture for the 80286 and the 80386: 16-bit code and 16-bit interrupt gates on both, and the TSS of the
        // processor (80286: type 1, the 44-byte layout of Figure 8-1 of its manual; 80386: type 9, 104 bytes).
        private static Cpu8086 MakeCpu(CpuLevel level, out TestBus bus)
        {
            bool tss32 = level >= CpuLevel.Intel80386;
            byte tssType = tss32 ? (byte)0x09 : (byte)0x01;
            uint tssLimit = tss32 ? 0x67u : 0x2Bu;

            bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            SeedSeg(bus, GdtBase + SelCode0, 0xFFFF, Ring0CodeBase, 0x9A);
            SeedSeg(bus, GdtBase + SelData0, 0xFFFF, Ring0DataBase, 0x92);
            SeedSeg(bus, GdtBase + SelCode3, 0xFFFF, Ring3CodeBase, 0xFA);
            SeedSeg(bus, GdtBase + SelData3, 0xFFFF, 0x000F0000, 0xF2);
            SeedSeg(bus, GdtBase + SelTssA, tssLimit, TssBaseA, (byte)(0x80 | tssType));
            SeedSeg(bus, GdtBase + SelTssB, tssLimit, TssBaseB, (byte)(0x80 | tssType));           // DPL 0
            SeedGate(bus, GdtBase + SelGate0, 0, SelTssB, 0x85);                                   // task gate, DPL 0
            SeedGate(bus, GdtBase + SelGate3, 0, SelTssB, 0xE5);                                   // task gate, DPL 3
            SeedSeg(bus, GdtBase + SelTssC, tssLimit, TssBaseC, (byte)(0xE0 | tssType));           // DPL 3

            // The stack of privilege level 0 in the running task's TSS, for the fault handler.
            if (tss32)
            {
                WriteDword(bus, TssBaseA + 0x04, Ring0StackTop);
                WriteWord(bus, TssBaseA + 0x08, SelData0);
            }
            else
            {
                WriteWord(bus, TssBaseA + 0x02, Ring0StackTop);
                WriteWord(bus, TssBaseA + 0x04, SelData0);
            }
            SeedTask(bus, TssBaseB, tss32);
            SeedTask(bus, TssBaseC, tss32);

            SeedGate(bus, IdtBase + 10 * 8, TsHandler, SelCode0, 0x86);                            // #TS, 16-bit interrupt gate
            SeedGate(bus, IdtBase + 13 * 8, GpHandler, SelCode0, 0x86);                            // #GP
            SeedGate(bus, IdtBase + (uint)IntGateDpl0 * 8, 0, SelTssB, 0x85);
            SeedGate(bus, IdtBase + (uint)IntGateDpl3 * 8, 0, SelTssB, 0xE5);

            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0xFFFF;
            s.IdtrBase = IdtBase;
            s.IdtrLimit = 0x07FF;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            s.TrSelector = SelTssA;
            s.TrBase = TssBaseA;
            s.TrLimit = tssLimit;
            s.TrAccess = (ushort)(0x80 | tssType | 0x02);
            return cpu;
        }

        // A task that can run: privilege level 0 code at NewTaskIp.
        private static void SeedTask(TestBus bus, uint tss, bool tss32)
        {
            if (tss32)
            {
                WriteDword(bus, tss + 0x20, NewTaskIp);
                WriteDword(bus, tss + 0x24, 0x00000002u);
                WriteDword(bus, tss + 0x38, 0x00004000u);
                WriteWord(bus, tss + 0x48, SelData0);
                WriteWord(bus, tss + 0x4C, SelCode0);
                WriteWord(bus, tss + 0x50, SelData0);
                WriteWord(bus, tss + 0x54, SelData0);
                return;
            }
            WriteWord(bus, tss + 0x0E, NewTaskIp);
            WriteWord(bus, tss + 0x10, 0x0002);
            WriteWord(bus, tss + 0x1A, 0x4000);
            WriteWord(bus, tss + 0x22, SelData0);
            WriteWord(bus, tss + 0x24, SelCode0);
            WriteWord(bus, tss + 0x26, SelData0);
            WriteWord(bus, tss + 0x28, SelData0);
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = 0;
            bus.Memory[addr + 7] = 0;
        }

        private static void SeedGate(TestBus bus, uint addr, ushort offset, ushort selector, byte access)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = 0;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = 0;
            bus.Memory[addr + 7] = 0;
        }

        private static void WriteWord(TestBus bus, uint addr, ushort v)
        {
            bus.Memory[addr] = (byte)v;
            bus.Memory[addr + 1] = (byte)(v >> 8);
        }

        private static void WriteDword(TestBus bus, uint addr, uint v)
        {
            WriteWord(bus, addr, (ushort)v);
            WriteWord(bus, addr + 2, (ushort)(v >> 16));
        }

        private static ushort ReadWord(TestBus bus, uint addr)
        {
            return (ushort)(bus.Memory[addr] | (bus.Memory[addr + 1] << 8));
        }

        // Puts the processor at privilege level 3 (or 0) at CodeStart and lays down one instruction there.
        private static void PlaceCode(Cpu8086 cpu, TestBus bus, bool ring3, byte b0, byte b1, byte b2, byte b3, byte b4)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            SegmentLoader.Load(ref s, 1, ring3 ? (ushort)(SelCode3 | 3) : SelCode0);
            SegmentLoader.Load(ref s, 2, ring3 ? (ushort)(SelData3 | 3) : SelData0);
            cpu.Registers.SP = ring3 ? (ushort)0x0100 : Ring0StackTop;
            cpu.Registers.IP = CodeStart;
            uint at = (ring3 ? Ring3CodeBase : Ring0CodeBase) + CodeStart;
            bus.Memory[at] = b0;
            bus.Memory[at + 1] = b1;
            bus.Memory[at + 2] = b2;
            bus.Memory[at + 3] = b3;
            bus.Memory[at + 4] = b4;
            // FIXTURE control: the checks under test compare with this level.
            Assert.That(RetroCore.CPU.Intelx86.Instructions.Instructions.CurrentCpl(ref s), Is.EqualTo(ring3 ? 3 : 0),
                "FIXTURE BROKEN, not the code under test: the privilege level is not the one the test needs");
        }

        private static void PlaceFar(Cpu8086 cpu, TestBus bus, bool ring3, bool call, ushort selector)
        {
            // JMP ptr16:16 is EA, CALL ptr16:16 is 9A; offset first, then the selector. The offset is not used
            // for a task.
            PlaceCode(cpu, bus, ring3, call ? (byte)0x9A : (byte)0xEA, 0x00, 0x00, (byte)selector, (byte)(selector >> 8));
        }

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

        private static void AssertSwitched(Cpu8086 cpu, ushort tssSelector, bool nested)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.TrSelector, Is.EqualTo(tssSelector), "TR names the new task");
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp), "the new task runs from the IP in its TSS");
            Assert.That(s.CS, Is.EqualTo(SelCode0));
            Assert.That(s.Nt, Is.EqualTo(nested));
        }

        private static byte AvailableTss(CpuLevel level, int dpl)
        {
            return (byte)(0x80 | (dpl << 5) | (level >= CpuLevel.Intel80386 ? 0x09 : 0x01));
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
