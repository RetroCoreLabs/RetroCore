//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Cpu;
using static RetroCore.CPU.Intelx86.Tests.Instructions.TlbEmptiedByResetAndCr0Tests;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// A change of CR0.WP on the 80486 counts at once, also for a page whose translation is already remembered in
    /// the TLB.
    /// </summary>
    /// <remarks>
    /// <para>
    /// "WP Write Protect (bit 16 of CR0). Inhibits supervisor-level procedures from writing into user-level
    /// read-only pages when set; allows supervisor-level procedures to write into user-level read-only pages when
    /// clear" (Intel Architecture Software Developer's Manual, Volume 3, 1997, order number 243192-001, section
    /// 2.5, page 2-13). The sentence has no condition about the TLB, and a write to CR0 that changes WP is not in
    /// the list of what empties the TLB: "Writing to control register CR0 to modify the PG or PE flag" is (section
    /// 9.9, page 9-16). So the bit must be looked at on every write and not be remembered with the page.
    /// </para>
    /// <para>
    /// The danger these tests guard against: a TLB entry that remembers "a supervisor write is allowed here",
    /// worked out while WP was clear, would let the write through after WP is set, until the entry is pushed out.
    /// The TLB of this package remembers the R/W and U/S bits of the page and reads WP at the write, so the tests
    /// were green when written; they pin it. Each test first proves the page IS remembered (the page table
    /// entry in memory is pointed at another frame without a flush, and the old frame is still used).
    /// </para>
    /// <para>
    /// Whether the write to CR0 that changes only WP empties the TLB is not pinned: the list on page 9-16 does
    /// not name it, and a program cannot rely on an entry staying either.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class WriteProtectBitAndTlbTests
    {
        private const uint Wp = 0x0001_0000u;
        private const uint UserReadOnly = 0x5u;     // present, read-only, user
        private const uint Linear = (DataPage << 12) | Offset;

        private static Cpu8086 MakeCpuWithReadOnlyUserPage(CpuLevel level, bool wp, out TestBus bus)
        {
            Cpu8086 cpu = MakeCpu(level, out bus);
            WriteDword(bus, PageTblBase + DataPage * 4, OldFrame | UserReadOnly);
            if (wp)
            {
                cpu.Registers.State.CR0 |= Wp;
            }
            cpu.Registers.State.EIP = (DataPage << 12) | CodeOffset;
            return cpu;
        }

        private static bool Translate(Cpu8086 cpu, AccessKind kind, out uint physical, out TranslationFault fault)
        {
            return cpu.ProtectedSegmenter.Translate(Linear, kind, 0x0010, out physical, out _, out fault);
        }

        // Points the page table entry at the new frame WITHOUT a flush and proves the old frame is still used.
        private static void ProveThePageIsRemembered(Cpu8086 cpu, TestBus bus, AccessKind kind)
        {
            WriteDword(bus, PageTblBase + DataPage * 4, NewFrame | UserReadOnly);
            bool ok = Translate(cpu, kind, out uint physical, out TranslationFault fault);
            Assert.That(ok, Is.True, "FIXTURE BROKEN, not the code under test: " + fault);
            Assert.That(physical, Is.EqualTo(OldFrame | Offset),
                "FIXTURE BROKEN, not the code under test: the page is not remembered, so the test would prove nothing");
        }

        [TestCase(CpuLevel.Intel80486)]
        [TestCase(CpuLevel.Intel80486DX)]
        public void Setting_WP_stops_a_supervisor_write_to_a_remembered_read_only_page(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpuWithReadOnlyUserPage(level, wp: false, out TestBus bus);
            bool before = Translate(cpu, AccessKind.Write, out uint physical, out TranslationFault faultBefore);
            Assert.That(before, Is.True, "with WP clear a supervisor write to a read-only page is allowed: " + faultBefore);
            Assert.That(physical, Is.EqualTo(OldFrame | Offset));
            ProveThePageIsRemembered(cpu, bus, AccessKind.Write);

            MovCr0(cpu, cpu.Registers.State.CR0 | Wp);

            bool after = Translate(cpu, AccessKind.Write, out _, out TranslationFault fault);
            Assert.That(after, Is.False, "the write went through after WP was set");
            Assert.That(fault, Is.EqualTo(TranslationFault.WriteToReadOnly));
            Assert.That(cpu.Registers.State.CR2, Is.EqualTo(Linear), "CR2 holds the address of the refused write");
        }

        [TestCase(CpuLevel.Intel80486)]
        [TestCase(CpuLevel.Intel80486DX)]
        public void Clearing_WP_allows_a_supervisor_write_to_a_remembered_read_only_page(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpuWithReadOnlyUserPage(level, wp: true, out TestBus bus);
            bool read = Translate(cpu, AccessKind.Read, out _, out TranslationFault faultRead);
            Assert.That(read, Is.True, "FIXTURE BROKEN, not the code under test: " + faultRead);
            bool before = Translate(cpu, AccessKind.Write, out _, out TranslationFault faultBefore);
            Assert.That(before, Is.False, "with WP set a supervisor write to a read-only page is refused");
            Assert.That(faultBefore, Is.EqualTo(TranslationFault.WriteToReadOnly));
            ProveThePageIsRemembered(cpu, bus, AccessKind.Read);

            MovCr0(cpu, cpu.Registers.State.CR0 & ~Wp);

            bool after = Translate(cpu, AccessKind.Write, out _, out TranslationFault fault);
            Assert.That(after, Is.True, "the write is still refused after WP was cleared: " + fault);
        }

        // A read is never stopped by WP, before or after the change.
        [TestCase(CpuLevel.Intel80486, false)]
        [TestCase(CpuLevel.Intel80486, true)]
        public void A_supervisor_read_of_the_read_only_page_is_allowed_with_WP_clear_and_set(CpuLevel level, bool wp)
        {
            Cpu8086 cpu = MakeCpuWithReadOnlyUserPage(level, wp, out TestBus _);

            bool ok = Translate(cpu, AccessKind.Read, out uint physical, out TranslationFault fault);

            Assert.That(ok, Is.True, "read: " + fault);
            Assert.That(physical, Is.EqualTo(OldFrame | Offset));
        }
    }
}
