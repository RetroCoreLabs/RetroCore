//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Page faults on the processor's own table reads (the GDT and the IDT at linear
    /// addresses that the page tables map somewhere else) and on ordinary data reads and writes.
    /// </summary>
    /// <remarks>
    /// <para>GDTR, IDTR, LDTR and TR hold LINEAR base addresses (Intel SDM Vol 3A §3.5.1,
    /// §6.10, §7.2.1), so with CR0.PG = 1 the processor's own descriptor and gate reads go
    /// through the page tables. Those reads are supervisor-level whatever the CPL
    /// (§4.6), so a page fault on one has U/S = 0 in its error code.</para>
    /// <para>Found 2026-11-02 on SCO Xenix 386 2.3.4: right after turning paging on, the
    /// kernel loads a GDT at a paged address and far-jumps. The emulator read the
    /// descriptor from the PHYSICAL address with the same number, got a wrong one, and the
    /// machine triple-faulted. In each test below the physical page at the table's linear
    /// address holds a different (decoy) table, so reading it physically gives the wrong
    /// answer.</para>
    /// </remarks>
    [TestFixture]
    public class SystemTablesThroughPagingTests
    {
        // Physical layout. Page tables identity-map the first 1 MB, except the pages below.
        private const uint PageDir = 0x00070000u;
        private const uint PageTable = 0x00071000u;
        private const uint GdtLinear = 0x00050000u;     // mapped to GdtPhysical
        private const uint GdtPhysical = 0x00090000u;
        private const uint IdtLinear = 0x00058000u;     // mapped to IdtPhysical
        private const uint IdtPhysical = 0x00098000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelData32 = 0x0010;
        private const ushort SelProbe = 0x0018;
        private const uint CodeAt = 0x00001000u;
        private const uint PfHandler = 0x00002000u;
        private const uint AbsentData = 0x00060000u;    // a data page the data tests mark not present

        [Test]
        public void Mov_ds_reads_the_descriptor_through_the_page_tables()
        {
            var (cpu, bus) = MakePaged(0x8E, 0xD8);   // MOV DS, AX
            // The real table (physical 0x90000): selector 0x18 is a data segment at base 0x00123000.
            Splat(bus, GdtPhysical + SelProbe, 0xFF, 0xFF, 0x00, 0x30, 0x12, 0x93, 0xCF, 0x00);
            // The decoy at physical 0x50000: selector 0x18 is a data segment at base 0x00000000.
            Splat(bus, GdtLinear + SelProbe, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            cpu.Registers.State.EAX = SelProbe;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.DS, Is.EqualTo(SelProbe));
            Assert.That(cpu.Registers.State.DsBase, Is.EqualTo(0x00123000u), "base from the mapped page, not the decoy");
            // The accessed bit is written back to the mapped page too.
            Assert.That(bus.Memory[GdtPhysical + SelProbe + 5] & 0x01, Is.EqualTo(1), "accessed bit set in the mapped table");
        }

        [Test]
        public void Far_jmp_reads_the_code_descriptor_through_the_page_tables()
        {
            // JMP FAR 0018:00003000 (32-bit operand size in a 32-bit code segment).
            var (cpu, bus) = MakePaged(0xEA, 0x00, 0x30, 0x00, 0x00, 0x18, 0x00);
            // Real: selector 0x18 is a flat 32-bit code segment. Decoy: not present.
            Splat(bus, GdtPhysical + SelProbe, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtLinear + SelProbe, 0, 0, 0, 0, 0, 0, 0, 0);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelProbe));
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00003000u));
            Assert.That(cpu.Registers.State.CsBase, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.FaultDepth, Is.EqualTo(0), "no fault");
        }

        [Test]
        public void Descriptor_on_a_page_that_is_not_present_raises_a_supervisor_page_fault()
        {
            var (cpu, bus) = MakePaged(0x8E, 0xD8);   // MOV DS, AX
            // Selector 0x1018 sits on the GDT's second page (linear 0x51018), which is not
            // present. The first page (code and data descriptors the #PF handler needs) is.
            const ushort selFar = 0x1018;
            WriteDword(bus, PageTable + (((GdtLinear + 0x1000u) >> 12) << 2), 0u);
            cpu.Registers.State.GdtrLimit = 0x1FFF;
            cpu.OnCr3Changed();
            uint espBefore = cpu.Registers.State.ESP;
            cpu.Registers.State.EAX = selFar;
            cpu.ExecuteOne();
            // CR2 is the linear address of the byte the walk faulted on. Which of the eight
            // descriptor bytes the 80386 touches first is not documented in the manuals here
            // (the descriptor loader reads the access byte first), so only the range is pinned.
            Assert.That(cpu.Registers.State.CR2, Is.InRange(GdtLinear + selFar, GdtLinear + selFar + 7u), "CR2 inside the descriptor");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(PfHandler), "the #PF handler runs, reached through the remapped IDT");
            Assert.That(cpu.Registers.State.DS, Is.EqualTo(SelData32), "DS is not loaded");
            // 32-bit interrupt gate, same privilege: error code, EIP, CS, EFLAGS.
            uint esp = cpu.Registers.State.ESP;
            Assert.That(esp, Is.EqualTo(espBefore - 16u));
            Assert.That(ReadDword(bus, esp), Is.EqualTo(0u), "error code: not present, read, supervisor");
            Assert.That(ReadDword(bus, esp + 4u), Is.EqualTo(CodeAt), "saved EIP = the faulting MOV");
        }

        // ── A data access on a page that is not present ──────────────────────
        // A fault is reported BEFORE the instruction that caused it finishes, and the
        // instruction is restarted from its first byte when the handler returns (Intel
        // SDM Vol 3A §6.5). So a dword read that faults on its first byte delivers ONE
        // #PF and touches nothing more. Found 2026-11-03 on SCO Xenix 386: the emulator
        // delivered the fault in the middle of the read and then read the other three
        // bytes with the handler's segments, which faulted three more times, nested.

        [Test]
        public void Dword_read_from_a_page_that_is_not_present_raises_one_page_fault()
        {
            var (cpu, bus) = MakePaged(0x8B, 0x45, 0x08);   // MOV EAX, [EBP+8]
            WriteDword(bus, PageTable + ((AbsentData >> 12) << 2), 0u);
            cpu.OnCr3Changed();
            cpu.Registers.State.EBP = AbsentData;
            cpu.Registers.State.EAX = 0x11223344u;
            uint espBefore = cpu.Registers.State.ESP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CR2, Is.EqualTo(AbsentData + 8u), "CR2 = the first byte of the read");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(PfHandler), "the #PF handler is about to run");
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(espBefore - 16u), "exactly one fault frame");
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x11223344u), "EAX not loaded");
            uint esp = cpu.Registers.State.ESP;
            Assert.That(ReadDword(bus, esp), Is.EqualTo(0u), "error code: not present, read, supervisor");
            Assert.That(ReadDword(bus, esp + 4u), Is.EqualTo(CodeAt), "saved EIP = the faulting MOV, so it restarts");
        }

        [Test]
        public void Dword_write_to_a_page_that_is_not_present_raises_one_page_fault()
        {
            var (cpu, bus) = MakePaged(0x89, 0x45, 0x08);   // MOV [EBP+8], EAX
            WriteDword(bus, PageTable + ((AbsentData >> 12) << 2), 0u);
            cpu.OnCr3Changed();
            cpu.Registers.State.EBP = AbsentData;
            uint espBefore = cpu.Registers.State.ESP;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CR2, Is.EqualTo(AbsentData + 8u), "CR2 = the first byte of the write");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(PfHandler));
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(espBefore - 16u), "exactly one fault frame");
            uint esp = cpu.Registers.State.ESP;
            Assert.That(ReadDword(bus, esp), Is.EqualTo(2u), "error code: not present, write, supervisor");
            Assert.That(ReadDword(bus, esp + 4u), Is.EqualTo(CodeAt));
        }

        [Test]
        public void Page_fault_at_cpl_1_reports_supervisor_level()
        {
            // CPL 0, 1 and 2 are all supervisor level for paging; only CPL 3 is user
            // (Intel SDM Vol 3A §4.6), so the U/S bit of the #PF error code is 0 at CPL 1.
            // Found 2026-11-03 on QNX 4.0, whose Proc runs at ring 1: its fault message
            // read "fault e+6" (user, write) where the processor gives e+2.
            var (cpu, bus) = MakePaged(0x8B, 0x45, 0x08);   // MOV EAX, [EBP+8]
            // Flat 32-bit ring-1 code (selector 0x21) and data (0x29) segments.
            Splat(bus, GdtPhysical + 0x20u, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0xBB, 0xCF, 0x00);
            Splat(bus, GdtPhysical + 0x28u, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0xB3, 0xCF, 0x00);
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0021);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0029);
            // A 386 TSS at linear 0x3000 (identity mapped) whose ring-0 stack is 0010:00009000.
            const uint tss = 0x00003000u;
            WriteDword(bus, tss + 4u, 0x00009000u);
            WriteDword(bus, tss + 8u, SelData32);
            cpu.Registers.State.TrSelector = 0x0030;
            cpu.Registers.State.TrBase = tss;
            cpu.Registers.State.TrLimit = 0x67;
            cpu.Registers.State.TrAccess = 0x8B;
            WriteDword(bus, PageTable + ((AbsentData >> 12) << 2), 0u);
            cpu.OnCr3Changed();
            cpu.Registers.State.EBP = AbsentData;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(PfHandler), "the #PF handler runs");
            // Ring 1 -> ring 0 through a 32-bit gate: SS, ESP, EFLAGS, CS, EIP, error code.
            uint esp = cpu.Registers.State.ESP;
            Assert.That(esp, Is.EqualTo(0x00009000u - 24u), "inner stack from the TSS, six dwords pushed");
            Assert.That(ReadDword(bus, esp + 8u) & 0xFFFFu, Is.EqualTo(0x0021u), "saved CS = the ring-1 code");
            Assert.That(ReadDword(bus, esp), Is.EqualTo(0u), "error code: not present, read, SUPERVISOR");
        }

        // An 80386 in protected mode with paging on. CS a flat 32-bit code segment, DS / ES /
        // SS flat 32-bit data, code at linear 0x1000, stack at 0x8000. GDT and IDT at
        // GdtLinear / IdtLinear, which the page table maps to GdtPhysical / IdtPhysical.
        // The IDT has one gate: #PF (vector 14) to PfHandler.
        private static (Cpu8086 cpu, TestBus bus) MakePaged(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            Splat(bus, GdtPhysical + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelData32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            // 32-bit interrupt gate: offset 0x00002000, selector 0x0008, P=1 DPL=0 type 0xE.
            Splat(bus, IdtPhysical + 14u * 8u, 0x00, 0x20, 0x08, 0x00, 0x00, 0x8E, 0x00, 0x00);

            WriteDword(bus, PageDir, PageTable | 0x3u);
            for (uint page = 0; page < 0x100u; page++)
            {
                WriteDword(bus, PageTable + (page << 2), (page << 12) | 0x3u);
            }
            WriteDword(bus, PageTable + ((GdtLinear >> 12) << 2), GdtPhysical | 0x3u);
            WriteDword(bus, PageTable + ((IdtLinear >> 12) << 2), IdtPhysical | 0x3u);

            // Load the segments with paging still off (GDT read at its physical address),
            // then point GDTR / IDTR at the linear addresses and turn paging on.
            cpu.Registers.State.GdtrBase = GdtPhysical;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 0, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 2, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 1, SelCode32);
            cpu.Registers.State.GdtrBase = GdtLinear;
            cpu.Registers.State.IdtrBase = IdtLinear;
            cpu.Registers.State.IdtrLimit = 0x00FF;
            cpu.Registers.State.CR3 = PageDir;
            cpu.Registers.State.CR0 |= 0x80000000u;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.ESP = 0x00008000u;
            cpu.Registers.State.EIP = CodeAt;
            Splat(bus, CodeAt, code);
            return (cpu, bus);
        }

        private static void Splat(TestBus bus, uint physical, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[physical + (uint)i] = bytes[i];
            }
        }

        private static void WriteDword(TestBus bus, uint physical, uint value)
        {
            bus.Memory[physical] = (byte)value;
            bus.Memory[physical + 1] = (byte)(value >> 8);
            bus.Memory[physical + 2] = (byte)(value >> 16);
            bus.Memory[physical + 3] = (byte)(value >> 24);
        }

        private static uint ReadDword(TestBus bus, uint physical)
        {
            return (uint)(bus.Memory[physical] | (bus.Memory[physical + 1] << 8)
                | (bus.Memory[physical + 2] << 16) | (bus.Memory[physical + 3] << 24));
        }
    }
}
