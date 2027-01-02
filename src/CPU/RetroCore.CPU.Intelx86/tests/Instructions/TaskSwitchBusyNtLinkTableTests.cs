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
    /// Every cell of Intel's table of what a task switch does to the busy bit, the NT flag and the back link, for
    /// a jump, for a CALL or interrupt, and for IRET, on every processor type of the package that has tasks.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The table, with the same cells in each manual of the processors the package has:
    /// </para>
    /// <para>
    ///  - 80286: 80286 and 80287 Programmer's Reference Manual (1987, order number 210498-005), Table 8-2,
    ///    "Effect of a Task Switch on BUSY and NT Bits and the Link Word", page 8-7.
    ///  - 80386: Intel 386 DX Microprocessor Programmer's Reference Manual (1990), Table 7-2, "Effect of a Task
    ///    Switch on Busy, NT, and Link Fields", page 7-11; the 80386 manual of 1986 has the same Table 7-2.
    ///  - 80486: i486 Processor Programmer's Reference Manual (1990), Table 7-2, page 7-12.
    /// </para>
    /// <para>
    /// The cells, in the words of the 386 DX manual (the 80286 manual prints "Cleared", "Set" and "Unchanged"):
    /// </para>
    /// <para>
    ///  - Busy bit of new task: jump "Bit is set. Must have been clear before."; CALL or interrupt the same;
    ///    IRET "No change. Must be set."
    ///  - Busy bit of old task: jump "Bit is cleared."; CALL or interrupt "No change. Bit is currently set.";
    ///    IRET "Bit is cleared."
    ///  - NT flag of new task: jump "Flag is cleared."; CALL or interrupt "Flag is set."; IRET "No change."
    ///  - NT flag of old task: jump "No change."; CALL or interrupt "No change."; IRET "Flag is cleared."
    ///  - Link field of new task: jump "No change."; CALL or interrupt "Loaded with selector for old task's
    ///    TSS."; IRET "No change."
    ///  - Link field of old task: "No change." in all three.
    /// </para>
    /// <para>
    /// "NT flag of new task" is the flag the new task runs with. For a jump it is clear whatever the flags in
    /// the new TSS hold; for IRET it is what the new TSS holds. "NT flag of old task" is the flag in the flags
    /// saved into the old TSS. Until the jump cases were written a jump left the new task the NT flag of its
    /// TSS. Later manuals of Intel, for later processors, print "No change" in that one cell (Pentium Processor
    /// Family Developer's Manual, Volume 3, 1995, Table 13-2; the manual of 1997, 243192-001, Table 6-2, page
    /// 6-15); the package has none of those processors.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TaskSwitchBusyNtLinkTableTests
    {
        private const ushort Nt = 0x4000;
        private const ushort LinkMarker = 0x5A58;   // a value no switch writes

        // The state a test starts from: task A runs and is busy in the GDT; the flags in task B's TSS and the NT
        // flag of the running task are as asked; both back links hold a marker.
        private static Cpu8086 Arrange(CpuLevel level, bool oldNt, bool newTssNt, out TestBus bus)
        {
            Cpu8086 cpu = MakeCpu(level, out bus);
            bus.Memory[GdtBase + SelTssA + 5] |= 0x02;
            WriteWord(bus, TssBaseB + FlagsOffset(level), (ushort)(0x0002 | (newTssNt ? Nt : 0)));
            WriteWord(bus, TssBaseA, LinkMarker);
            WriteWord(bus, TssBaseB, LinkMarker);
            cpu.Registers.State.Nt = oldNt;
            return cpu;
        }

        private static uint FlagsOffset(CpuLevel level)
        {
            return level >= CpuLevel.Intel80386 ? 0x24u : 0x10u;
        }

        private static bool Busy(TestBus bus, ushort tssSelector)
        {
            return (bus.Memory[GdtBase + tssSelector + 5] & 0x02) != 0;
        }

        private static bool SavedNtOfOldTask(TestBus bus, CpuLevel level)
        {
            return (ReadWord(bus, TssBaseA + FlagsOffset(level)) & Nt) != 0;
        }

        private static void AssertInTaskB(Cpu8086 cpu)
        {
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssB), "FIXTURE BROKEN, not the code under test: the switch was not made");
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp));
        }

        // ── Jump ─────────────────────────────────────────────────────────────────────────

        [Test]
        public void A_jump_clears_NT_of_the_new_task_and_keeps_the_rest_of_the_column(
            [Values(CpuLevel.Intel80286, CpuLevel.Intel80386, CpuLevel.Intel80486, CpuLevel.Intel80486DX)] CpuLevel level,
            [Values(false, true)] bool oldNt,
            [Values(false, true)] bool newTssNt,
            [Values(false, true)] bool throughGate)
        {
            Cpu8086 cpu = Arrange(level, oldNt, newTssNt, out TestBus bus);
            PlaceFar(cpu, bus, ring3: false, call: false, throughGate ? SelGate0 : SelTssB);

            cpu.ExecuteOne();

            AssertInTaskB(cpu);
            Assert.That(cpu.Registers.State.Nt, Is.False, "NT flag of new task: flag is cleared");
            Assert.That(Busy(bus, SelTssB), Is.True, "busy bit of new task: bit is set");
            Assert.That(Busy(bus, SelTssA), Is.False, "busy bit of old task: bit is cleared");
            Assert.That(SavedNtOfOldTask(bus, level), Is.EqualTo(oldNt), "NT flag of old task: no change");
            Assert.That(ReadWord(bus, TssBaseB), Is.EqualTo(LinkMarker), "link field of new task: no change");
            Assert.That(ReadWord(bus, TssBaseA), Is.EqualTo(LinkMarker), "link field of old task: no change");
        }

        // ── CALL or interrupt ────────────────────────────────────────────────────────────

        // The three ways of the column: far CALL, INT n through a task gate, an interrupt from outside.
        public enum Nested
        {
            FarCall,
            IntN,
            InterruptFromOutside,
        }

        [Test]
        public void A_CALL_or_interrupt_sets_NT_of_the_new_task_and_writes_its_link(
            [Values(CpuLevel.Intel80286, CpuLevel.Intel80386, CpuLevel.Intel80486, CpuLevel.Intel80486DX)] CpuLevel level,
            [Values(false, true)] bool oldNt,
            [Values(false, true)] bool newTssNt,
            [Values(Nested.FarCall, Nested.IntN, Nested.InterruptFromOutside)] Nested way)
        {
            Cpu8086 cpu = Arrange(level, oldNt, newTssNt, out TestBus bus);
            switch (way)
            {
                case Nested.FarCall:
                    PlaceFar(cpu, bus, ring3: false, call: true, SelTssB);
                    cpu.ExecuteOne();
                    break;
                case Nested.IntN:
                    PlaceCode(cpu, bus, ring3: false, 0xCD, IntGateDpl0, 0x90, 0x90, 0x90);
                    cpu.ExecuteOne();
                    break;
                default:
                    PlaceCode(cpu, bus, ring3: false, 0x90, 0x90, 0x90, 0x90, 0x90);
                    RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseExternalInterrupt(ref cpu.Registers.State, IntGateDpl0);
                    break;
            }

            AssertInTaskB(cpu);
            Assert.That(cpu.Registers.State.Nt, Is.True, "NT flag of new task: flag is set");
            Assert.That(Busy(bus, SelTssB), Is.True, "busy bit of new task: bit is set");
            Assert.That(Busy(bus, SelTssA), Is.True, "busy bit of old task: no change, bit is currently set");
            Assert.That(SavedNtOfOldTask(bus, level), Is.EqualTo(oldNt), "NT flag of old task: no change");
            Assert.That(ReadWord(bus, TssBaseB), Is.EqualTo(SelTssA), "link field of new task: loaded with selector for old task's TSS");
            Assert.That(ReadWord(bus, TssBaseA), Is.EqualTo(LinkMarker), "link field of old task: no change");
        }

        // ── IRET ─────────────────────────────────────────────────────────────────────────

        [Test]
        public void An_IRET_keeps_NT_of_the_new_task_and_clears_NT_of_the_old_one(
            [Values(CpuLevel.Intel80286, CpuLevel.Intel80386, CpuLevel.Intel80486, CpuLevel.Intel80486DX)] CpuLevel level,
            [Values(false, true)] bool newTssNt)
        {
            Cpu8086 cpu = Arrange(level, oldNt: true, newTssNt, out TestBus bus);
            PlaceTaskReturn(cpu, bus, SelTssB);                 // NT set, the old task's link names task B
            bus.Memory[GdtBase + SelTssB + 5] |= 0x02;          // the task returned to is busy

            cpu.ExecuteOne();

            AssertInTaskB(cpu);
            Assert.That(cpu.Registers.State.Nt, Is.EqualTo(newTssNt), "NT flag of new task: no change, it is what the new TSS holds");
            Assert.That(Busy(bus, SelTssB), Is.True, "busy bit of new task: no change, must be set");
            Assert.That(Busy(bus, SelTssA), Is.False, "busy bit of old task: bit is cleared");
            Assert.That(SavedNtOfOldTask(bus, level), Is.False, "NT flag of old task: flag is cleared");
            Assert.That(ReadWord(bus, TssBaseB), Is.EqualTo(LinkMarker), "link field of new task: no change");
            Assert.That(ReadWord(bus, TssBaseA), Is.EqualTo(SelTssB), "link field of old task: no change");
        }
    }
}
