//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Translation;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The remembered page translations (the TLB) are thrown away by a processor reset and by a write to CR0 that
    /// changes PG or PE.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reset: "Data and Code Cache, TLBs: Invalid", in the column of the Intel486 processor as in those of the
    /// later ones (Intel Architecture Software Developer's Manual, Volume 3: System Programming Guide, 1997, order
    /// number 243192-001, Table 8-1, page 8-4), and "the TLBs and BTB are invalidated as with a hardware reset"
    /// (section 8.1, page 8-2).
    /// </para>
    /// <para>
    /// CR0: "The following operations invalidate all TLB entries, irrespective of the setting of the G flag: ...
    /// Writing to control register CR0 to modify the PG or PE flag" (the same manual, section 9.9, page 9-16; the
    /// entries of that list that hold for one family only are marked so, and this one is not). The chapter is
    /// about "the P6 family, Pentium, and Intel486 processors" (section 9.1, page 9-1).
    /// </para>
    /// <para>
    /// The 80386: its own manuals say only that "The TLB is flushed when the CR3 register is loaded" (386 DX
    /// Programmer's Reference Manual, 1990, section 5.3.5, page 5-22) and are silent about a reset and about a
    /// write to CR0; the 1997 manual has no column for it. CHOSEN, not read in a manual: the 80386 of this package
    /// does as the 80486. An emptied TLB only makes the processor read the page tables again.
    /// </para>
    /// <para>
    /// How the tests see the TLB: a page that is remembered keeps its old frame when the page table entry in
    /// memory is changed without a flush; a page that is not remembered is looked up again and shows the new
    /// frame. Each test first proves that the page IS remembered, so a test cannot pass only because nothing was
    /// ever remembered. The physical ADDRESS is compared, not a byte read through it.
    /// </para>
    /// <para>
    /// The test program (MOV CR0, EAX twice) lies IN the watched page. The 80386 of this package remembers one
    /// page only, so a program in another page would push the watched page out by being fetched, and the test
    /// would pass without any flush. The program bytes are in the old frame, in the new frame, and at the
    /// physical address equal to the linear one, where the processor fetches while paging is off.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TlbEmptiedByResetAndCr0Tests
    {
        private const uint PageDirBase = 0x0000_1000u;
        internal const uint PageTblBase = 0x0000_2000u;
        internal const uint DataPage = 0x0Au;              // the linear page the tests watch, and run in (below 64 KB: the code segment is a 16-bit one)
        internal const uint CodeOffset = 0x200u;           // where in that page the test program starts
        internal const uint OldFrame = 0x0003_0000u;
        internal const uint NewFrame = 0x0004_0000u;
        internal const uint Offset = 0x123u;
        internal const uint PgAndPe = 0x8000_0001u;

        internal static Cpu8086 MakeCpu(CpuLevel level, out TestBus bus)
        {
            bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            SetUpPaging(cpu, bus, OldFrame);
            cpu.Registers.State.CR0 |= PgAndPe;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            return cpu;
        }

        // The page tables, flat code and data segments and CR3. CR0 is left as it is.
        private static void SetUpPaging(Cpu8086 cpu, TestBus bus, uint frame)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            WriteDword(bus, PageDirBase, PageTblBase | 0x7u);
            WriteDword(bus, PageTblBase + DataPage * 4, frame | 0x3u);
            WriteProgram(bus, DataPage << 12);
            WriteProgram(bus, OldFrame);
            WriteProgram(bus, NewFrame);
            s.CS = 0x0008;
            s.CsBase = 0u;
            s.CsLimit = 0xFFFFFFFFu;
            s.CsAccess = 0x9B;
            s.CsShadowSelector = 0x0008;    // the base above belongs to this CS, also after PE is cleared
            s.DS = 0x0010;
            s.DsBase = 0u;
            s.DsLimit = 0xFFFFFFFFu;
            s.DsAccess = 0x93;
            s.ActiveSegment = 0x0010;
            s.CR3 = PageDirBase;
        }

        // Where a read of the watched page goes, asked of the protected-mode translator itself.
        private static uint PhysicalOfDataPage(Cpu8086 cpu)
        {
            bool ok = cpu.ProtectedSegmenter.Translate((DataPage << 12) | Offset, AccessKind.Read, 0x0010, out uint physical, out _, out TranslationFault fault);
            Assert.That(ok, Is.True, "FIXTURE BROKEN, not the code under test: the watched page cannot be translated: " + fault);
            return physical;
        }

        // Reads the page (so it is remembered), points the page table entry at the new frame WITHOUT a flush, and
        // proves that the old frame is still used.
        private static void RememberThenChangeTheTable(Cpu8086 cpu, TestBus bus)
        {
            Assert.That(PhysicalOfDataPage(cpu), Is.EqualTo(OldFrame | Offset));
            WriteDword(bus, PageTblBase + DataPage * 4, NewFrame | 0x3u);
            Assert.That(PhysicalOfDataPage(cpu), Is.EqualTo(OldFrame | Offset),
                "FIXTURE BROKEN, not the code under test: the page is not remembered, so the test would prove nothing");
        }

        // The test program: MOV CR0, EAX (0F 22 C0) three times.
        private static void WriteProgram(TestBus bus, uint pageBase)
        {
            for (uint i = 0; i < 3; i++)
            {
                uint at = pageBase + CodeOffset + i * 3;
                bus.Memory[at] = 0x0F;
                bus.Memory[at + 1] = 0x22;
                bus.Memory[at + 2] = 0xC0;
            }
        }

        // Runs the next MOV CR0, EAX of the test program with EAX = value.
        internal static void MovCr0(Cpu8086 cpu, uint value)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            uint at = s.EIP;
            s.EAX = value;
            cpu.ExecuteOne();
            Assert.That(s.EIP, Is.EqualTo(at + 3), "FIXTURE BROKEN, not the code under test: MOV CR0, EAX did not run");
            Assert.That(s.CR0 & PgAndPe, Is.EqualTo(value & PgAndPe), "FIXTURE BROKEN, not the code under test: CR0 was not written");
        }

        internal static void WriteDword(TestBus bus, uint addr, uint value)
        {
            bus.Memory[addr] = (byte)value;
            bus.Memory[addr + 1] = (byte)(value >> 8);
            bus.Memory[addr + 2] = (byte)(value >> 16);
            bus.Memory[addr + 3] = (byte)(value >> 24);
        }

        // ── Reset ────────────────────────────────────────────────────────────────────────

        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        [TestCase(CpuLevel.Intel80486DX)]
        public void Reset_empties_the_TLB(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            RememberThenChangeTheTable(cpu, bus);

            cpu.Reset();

            // Paging is set up again, to the new frame. CR0 and CR3 are put in place directly, with none of the
            // calls that empty the TLB themselves, so only the reset can have emptied it.
            SetUpPaging(cpu, bus, NewFrame);
            cpu.Registers.State.CR0 |= PgAndPe;
            Assert.That(PhysicalOfDataPage(cpu), Is.EqualTo(NewFrame | Offset),
                "a translation from before the reset was used; got 0x" + PhysicalOfDataPage(cpu).ToString("X8"));
        }

        // A processor object that was never reset has nothing remembered either: its first look at linear page 0
        // reads the page tables.
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void A_new_processor_has_an_empty_TLB(CpuLevel level)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            SetUpPaging(cpu, bus, OldFrame);
            WriteDword(bus, PageTblBase, NewFrame | 0x3u);      // linear page 0
            cpu.Registers.State.CR0 |= PgAndPe;

            bool ok = cpu.ProtectedSegmenter.Translate(Offset, AccessKind.Read, 0x0010, out uint physical, out _, out TranslationFault fault);

            Assert.That(ok, Is.True, "translate: " + fault);
            Assert.That(physical, Is.EqualTo(NewFrame | Offset), "got 0x" + physical.ToString("X8"));
        }

        // ── A write to CR0 ───────────────────────────────────────────────────────────────

        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        [TestCase(CpuLevel.Intel80486DX)]
        public void Clearing_and_setting_PG_empties_the_TLB(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            cpu.Registers.State.EIP = (DataPage << 12) | CodeOffset;
            RememberThenChangeTheTable(cpu, bus);
            uint cr0 = cpu.Registers.State.CR0;

            MovCr0(cpu, cr0 & ~0x8000_0000u);      // paging off, still protected mode
            MovCr0(cpu, cr0);                      // paging on again, CR3 not loaded

            Assert.That(cpu.Registers.State.CR0 & PgAndPe, Is.EqualTo(PgAndPe));
            Assert.That(PhysicalOfDataPage(cpu), Is.EqualTo(NewFrame | Offset),
                "a translation from before the CR0 writes was used; got 0x" + PhysicalOfDataPage(cpu).ToString("X8"));
        }

        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void Clearing_and_setting_PG_and_PE_together_empties_the_TLB(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            cpu.Registers.State.EIP = (DataPage << 12) | CodeOffset;
            RememberThenChangeTheTable(cpu, bus);
            uint cr0 = cpu.Registers.State.CR0;

            MovCr0(cpu, cr0 & ~PgAndPe);           // back to real-address mode
            MovCr0(cpu, cr0);

            Assert.That(cpu.Registers.State.CR0 & PgAndPe, Is.EqualTo(PgAndPe));
            Assert.That(PhysicalOfDataPage(cpu), Is.EqualTo(NewFrame | Offset),
                "a translation from before the CR0 writes was used; got 0x" + PhysicalOfDataPage(cpu).ToString("X8"));
        }

        // "to modify the PG or PE flag": a write that changes another bit (here TS, bit 3) leaves the TLB alone.
        [TestCase(CpuLevel.Intel80386)]
        [TestCase(CpuLevel.Intel80486)]
        public void A_CR0_write_that_changes_neither_PG_nor_PE_keeps_the_TLB(CpuLevel level)
        {
            Cpu8086 cpu = MakeCpu(level, out TestBus bus);
            cpu.Registers.State.EIP = (DataPage << 12) | CodeOffset;
            RememberThenChangeTheTable(cpu, bus);
            uint cr0 = cpu.Registers.State.CR0;

            MovCr0(cpu, cr0 ^ 0x8u);
            MovCr0(cpu, cr0);

            Assert.That(PhysicalOfDataPage(cpu), Is.EqualTo(OldFrame | Offset), "the page is still remembered");
        }
    }
}
