//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Page-level protection on the 80386: the U/S and R/W bits of the page-directory and
    /// page-table entries, combined, checked for CPL 3 accesses, including on a TLB hit; the
    /// dirty bit; the #PF error code; and the processor's own pushes onto a ring-0 stack.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986) §6.4: "If CPL is 0, 1, or 2, the
    /// processor is executing at supervisor level" and then "all pages are both readable and
    /// writable"; at user level (CPL 3) only pages with U/S = 1 are addressable, and only those
    /// with R/W = 1 writable. §6.4.2: the page-directory entry's and the page-table entry's
    /// rights are combined (the stricter wins). §6.4.3: "Access to inner stack during
    /// ring-crossing CALL/INT" is checked as a privilege-level 0 reference even if CPL = 3.
    /// §9.8.14: the #PF error code has P (a rights violation, not a missing page), W/R and U/S.</para>
    /// <para>Before 2026-11-04 the emulator checked none of the rights at CPL 3, enforced R/W only
    /// when CR0.WP was set, skipped every check on a TLB hit, did not set the dirty bit on a
    /// write that hit an entry loaded by a read, and set error-code bit 4 on an instruction
    /// fetch.</para>
    /// </remarks>
    [TestFixture]
    public class PageProtection386Tests
    {
        private const uint GdtPhysical = 0x00090000u;
        private const uint IdtPhysical = 0x00091000u;
        private const uint TssPhysical = 0x00092000u;
        private const uint PageDir = 0x00080000u;
        private const uint LowTable = 0x00081000u;
        private const uint HighTable = 0x00082000u;
        private const uint DataLinear = 0x00400000u;   // mapped by HighTable entry 0
        private const uint DataPhysical = 0x000A0000u;   // the test bus holds 1 MB
        private const ushort SelCode0 = 0x0008;
        private const ushort SelData0 = 0x0010;
        private const ushort SelCode3 = 0x001B;
        private const ushort SelData3 = 0x0023;
        private const ushort SelTss = 0x0028;
        private const uint Ring0StackTop = 0x00071000u;   // page 0x70 is supervisor-only
        private const uint Ring3Stack = 0x00060000u;
        private const uint CodeAt = 0x00001000u;
        private const uint Int80Handler = 0x00003000u;
        private const uint PfHandler = 0x00003100u;
        private const uint UserRw = 0x7u;      // P, R/W, U/S
        private const uint UserRo = 0x5u;      // P, U/S
        private const uint SuperRw = 0x3u;     // P, R/W

        [Test]
        public void A_cpl3_read_of_a_supervisor_page_faults_with_p_and_u_set()
        {
            var (cpu, bus) = MakeRing3(pdeHigh: UserRw, pteData: SuperRw, 0xA0, 0x00, 0x00, 0x40, 0x00);   // MOV AL, [00400000]
            cpu.ExecuteOne();
            AssertPageFault(cpu, bus, errorCode: 0x5u);
        }

        [Test]
        public void A_cpl3_read_faults_when_only_the_directory_entry_is_supervisor()
        {
            var (cpu, bus) = MakeRing3(pdeHigh: SuperRw, pteData: UserRw, 0xA0, 0x00, 0x00, 0x40, 0x00);   // MOV AL, [00400000]
            cpu.ExecuteOne();
            AssertPageFault(cpu, bus, errorCode: 0x5u);
        }

        [Test]
        public void A_cpl3_write_to_a_read_only_page_faults_on_the_386_without_wp()
        {
            var (cpu, bus) = MakeRing3(pdeHigh: UserRw, pteData: UserRo, 0xC6, 0x05, 0x00, 0x00, 0x40, 0x00, 0xAA);   // MOV BYTE [00400000], AA
            Assert.That(cpu.Registers.State.CR0 & 0x10000u, Is.EqualTo(0u), "no CR0.WP");
            cpu.ExecuteOne();
            AssertPageFault(cpu, bus, errorCode: 0x7u);
            Assert.That(bus.Memory[DataPhysical], Is.EqualTo((byte)0), "the write did not happen");
        }

        [Test]
        public void A_cpl3_write_faults_when_only_the_directory_entry_is_read_only()
        {
            var (cpu, bus) = MakeRing3(pdeHigh: UserRo, pteData: UserRw, 0xC6, 0x05, 0x00, 0x00, 0x40, 0x00, 0xAA);   // MOV BYTE [00400000], AA
            cpu.ExecuteOne();
            AssertPageFault(cpu, bus, errorCode: 0x7u);
        }

        [Test]
        public void A_cpl3_write_to_a_writable_user_page_works_and_sets_dirty()
        {
            var (cpu, bus) = MakeRing3(pdeHigh: UserRw, pteData: UserRw, 0xC6, 0x05, 0x00, 0x00, 0x40, 0x00, 0xAA);   // MOV BYTE [00400000], AA
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(CodeAt + 7u));
            Assert.That(bus.Memory[DataPhysical], Is.EqualTo((byte)0xAA));
            Assert.That(ReadDword(bus, HighTable) & 0x60u, Is.EqualTo(0x60u), "accessed and dirty");
        }

        [Test]
        public void An_interrupt_from_cpl3_pushes_onto_a_supervisor_only_ring0_stack()
        {
            var (cpu, bus) = MakeRing3(pdeHigh: UserRw, pteData: UserRw, 0xCD, 0x80);   // INT 80h
            cpu.ExecuteOne();
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.CS, Is.EqualTo(SelCode0), "in the ring-0 handler");
            Assert.That(s.EIP, Is.EqualTo(Int80Handler));
            Assert.That(s.SS, Is.EqualTo(SelData0));
            Assert.That(s.ESP, Is.EqualTo(Ring0StackTop - 20u), "SS, ESP, EFLAGS, CS, EIP");
            Assert.That(ReadDword(bus, Ring0StackTop - 20u), Is.EqualTo(CodeAt + 2u), "return EIP");
            Assert.That(ReadDword(bus, Ring0StackTop - 16u), Is.EqualTo((uint)SelCode3), "return CS");
            Assert.That(ReadDword(bus, Ring0StackTop - 8u), Is.EqualTo(Ring3Stack), "ring-3 ESP");
            Assert.That(ReadDword(bus, Ring0StackTop - 4u), Is.EqualTo((uint)SelData3), "ring-3 SS");
            Assert.That(s.InnerStackCplPlusOne, Is.EqualTo((byte)0), "the inner-stack level is cleared after the pushes");
        }

        [Test]
        public void A_tlb_entry_loaded_at_cpl0_does_not_let_cpl3_into_a_supervisor_page()
        {
            var (cpu, _) = MakeRing3(pdeHigh: UserRw, pteData: SuperRw);
            ref CpuState8086 s = ref cpu.Registers.State;
            var pms = (ProtectedModeSegmenter)s.Translator!;
            SetCpl(ref s, 0);
            Assert.That(pms.Translate(0x00400000u, AccessKind.Read, s.DS, out uint pa, out _, out _), Is.True, "CPL 0 may read it");
            Assert.That(pa, Is.EqualTo(DataPhysical));
            SetCpl(ref s, 3);
            Assert.That(pms.Translate(0x00400000u, AccessKind.Read, s.DS, out _, out _, out TranslationFault f), Is.False, "the cached entry must not skip the U/S check");
            Assert.That(f, Is.EqualTo(TranslationFault.SupervisorViolation));
            Assert.That(s.CR2, Is.EqualTo(DataLinear));
        }

        [Test]
        public void A_write_that_hits_a_tlb_entry_loaded_by_a_read_sets_the_dirty_bit()
        {
            var (cpu, bus) = MakeRing3(pdeHigh: UserRw, pteData: UserRw);
            ref CpuState8086 s = ref cpu.Registers.State;
            var pms = (ProtectedModeSegmenter)s.Translator!;
            Assert.That(pms.Translate(0x00400000u, AccessKind.Read, s.DS, out _, out _, out _), Is.True);
            Assert.That(ReadDword(bus, HighTable) & 0x40u, Is.EqualTo(0u), "a read does not set dirty");
            Assert.That(pms.Translate(0x00400000u, AccessKind.Write, s.DS, out _, out _, out _), Is.True);
            Assert.That(ReadDword(bus, HighTable) & 0x40u, Is.EqualTo(0x40u), "the first write sets dirty");
        }

        [Test]
        public void A_cpl0_write_to_a_read_only_page_works_on_the_386()
        {
            var (cpu, bus) = MakeRing3(pdeHigh: UserRo, pteData: UserRo);
            ref CpuState8086 s = ref cpu.Registers.State;
            var pms = (ProtectedModeSegmenter)s.Translator!;
            SetCpl(ref s, 0);
            Assert.That(pms.Translate(0x00400000u, AccessKind.Write, s.DS, out uint pa, out _, out _), Is.True, "supervisor writes ignore R/W on the 80386");
            Assert.That(pa, Is.EqualTo(DataPhysical));
            Assert.That(ReadDword(bus, HighTable) & 0x40u, Is.EqualTo(0x40u), "dirty set");
        }

        [Test]
        public void A_cpl0_write_to_a_read_only_page_faults_on_the_486_with_wp()
        {
            var (cpu, _) = MakeRing3(pdeHigh: UserRw, pteData: UserRo, level: CpuLevel.Intel80486);
            ref CpuState8086 s = ref cpu.Registers.State;
            var pms = (ProtectedModeSegmenter)s.Translator!;
            SetCpl(ref s, 0);
            s.CR0 |= 0x10000u;   // WP
            Assert.That(pms.Translate(0x00400000u, AccessKind.Write, s.DS, out _, out _, out TranslationFault f), Is.False);
            Assert.That(f, Is.EqualTo(TranslationFault.WriteToReadOnly));
        }

        [Test]
        public void An_instruction_fetch_page_fault_has_no_bit_4_in_the_error_code()
        {
            // CPL 3 jumps into the supervisor-only data page: the fetch faults, P and U set,
            // W/R clear, and nothing in bit 4 (the 80386 error code has only P, W/R, U/S).
            var (cpu, bus) = MakeRing3(pdeHigh: UserRw, pteData: SuperRw, 0xE9, 0xFB, 0xEF, 0x3F, 0x00);   // JMP 00400000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(DataLinear), "the jump itself works");
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(PfHandler), "#PF on the fetch");
            Assert.That(ReadDword(bus, Ring0StackTop - 24u), Is.EqualTo(0x5u), "error code P | U, no bit 4");
            Assert.That(ReadDword(bus, Ring0StackTop - 20u), Is.EqualTo(DataLinear), "saved EIP = the address that could not be fetched");
        }

        [Test]
        public void A_push_that_faults_on_a_read_only_stack_page_saves_the_stack_pointer_from_before_the_push()
        {
            // The user stack sits on a read-only page - what a fork leaves behind for copy-on-
            // write. PUSH 0 faults on its write; the frame the #PF handler gets must name the
            // PUSH and the ESP it started with, so that IRET re-runs the PUSH on the same stack.
            // 80386 Programmer's Reference Manual (1986) §9.8: "The CS and EIP values saved when
            // a fault is reported point to the instruction causing the fault", and the handler
            // restarts it; §9.8.12: a stack fault is "restartable in all cases". SCO Xenix 386:
            // its shell lost 4 bytes of stack on every such fault after fork and popped the
            // wrong saved registers (traced 2026-11-04).
            var (cpu, bus) = MakeRing3(pdeHigh: UserRw, pteData: UserRo, 0x6A, 0x00);   // PUSH 0
            cpu.Registers.State.ESP = DataLinear + 0x100u;
            cpu.ExecuteOne();
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.EIP, Is.EqualTo(PfHandler), "#PF handler entered");
            Assert.That(s.CR2, Is.EqualTo(DataLinear + 0xFCu), "CR2 = the address the push wrote");
            Assert.That(ReadDword(bus, Ring0StackTop - 24u), Is.EqualTo(0x7u), "error code P | W | U");
            Assert.That(ReadDword(bus, Ring0StackTop - 20u), Is.EqualTo(CodeAt), "saved EIP = the PUSH");
            Assert.That(ReadDword(bus, Ring0StackTop - 8u), Is.EqualTo(DataLinear + 0x100u), "saved ring-3 ESP = the ESP before the PUSH");
        }

        [Test]
        public void A_call_that_faults_on_a_read_only_stack_page_saves_the_stack_pointer_from_before_the_call()
        {
            // Same rule for the return-address push of a near CALL: the faulting CALL is
            // restarted, so the saved ESP must be the one it started with (§9.8).
            var (cpu, bus) = MakeRing3(pdeHigh: UserRw, pteData: UserRo, 0xE8, 0x00, 0x00, 0x00, 0x00);   // CALL next
            cpu.Registers.State.ESP = DataLinear + 0x100u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(PfHandler), "#PF handler entered");
            Assert.That(ReadDword(bus, Ring0StackTop - 20u), Is.EqualTo(CodeAt), "saved EIP = the CALL");
            Assert.That(ReadDword(bus, Ring0StackTop - 8u), Is.EqualTo(DataLinear + 0x100u), "saved ring-3 ESP = the ESP before the CALL");
        }

        // The #PF handler was entered from CPL 3: error code, EIP, CS, EFLAGS, ESP, SS on the
        // ring-0 stack, CR2 = the data address, saved EIP = the faulting instruction.
        private static void AssertPageFault(Cpu8086 cpu, TestBus bus, uint errorCode)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.EIP, Is.EqualTo(PfHandler), "#PF handler entered");
            Assert.That(s.CR2, Is.EqualTo(DataLinear), "CR2");
            Assert.That(s.ESP, Is.EqualTo(Ring0StackTop - 24u));
            Assert.That(ReadDword(bus, Ring0StackTop - 24u), Is.EqualTo(errorCode), "error code");
            Assert.That(ReadDword(bus, Ring0StackTop - 20u), Is.EqualTo(CodeAt), "saved EIP = the faulting instruction");
        }

        // An 80386 (or 80486) in protected mode with paging, running at CPL 3: flat ring-0 and
        // ring-3 code and data segments, a 386 TSS whose SS0:ESP0 is SelData0:Ring0StackTop, an
        // IDT with INT 80h (DPL 3) and #PF gates to ring 0. Linear 0-4 MB is identity-mapped and
        // user read/write, except the page under the ring-0 stack, which is supervisor-only.
        // Linear DataLinear maps to DataPhysical through a directory entry with pdeHigh's rights
        // and a table entry with pteData's rights (accessed and dirty clear).
        private static (Cpu8086 cpu, TestBus bus) MakeRing3(uint pdeHigh, uint pteData, params byte[] code)
        {
            return MakeRing3(pdeHigh, pteData, CpuLevel.Intel80386, code);
        }

        private static (Cpu8086 cpu, TestBus bus) MakeRing3(uint pdeHigh, uint pteData, CpuLevel level, params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            Splat(bus, GdtPhysical + SelCode0, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelData0, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            Splat(bus, GdtPhysical + (SelCode3 & 0xFFF8u), 0xFF, 0xFF, 0x00, 0x00, 0x00, 0xFB, 0xCF, 0x00);
            Splat(bus, GdtPhysical + (SelData3 & 0xFFF8u), 0xFF, 0xFF, 0x00, 0x00, 0x00, 0xF3, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelTss, 0x67, 0x00, 0x00, 0x20, 0x09, 0x89, 0x00, 0x00);
            Gate(bus, 0x80, Int80Handler, 0xEE);
            Gate(bus, 14, PfHandler, 0x8E);
            WriteDword(bus, TssPhysical + 4u, Ring0StackTop);   // ESP0
            WriteDword(bus, TssPhysical + 8u, SelData0);         // SS0
            WriteDword(bus, PageDir, LowTable | UserRw);
            WriteDword(bus, PageDir + 4u, HighTable | pdeHigh);
            for (uint page = 0; page < 1024; page++)
            {
                WriteDword(bus, LowTable + page * 4u, (page << 12) | (page == 0x70u ? SuperRw : UserRw));
            }
            WriteDword(bus, HighTable, DataPhysical | pteData);
            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtPhysical;
            s.GdtrLimit = 0x00FF;
            s.IdtrBase = IdtPhysical;
            s.IdtrLimit = 0x07FF;
            s.TrSelector = SelTss;
            s.TrBase = TssPhysical;
            s.TrLimit = 0x67;
            s.TrAccess = 0x89;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            s.CR3 = PageDir;
            s.CR0 |= 0x80000000u;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            SegmentLoader.Load(ref s, 2, SelData3);
            SegmentLoader.Load(ref s, 3, SelData3);
            SegmentLoader.Load(ref s, 0, SelData3);
            SegmentLoader.Load(ref s, 1, SelCode3);
            s.InterruptInhibit = false;
            s.ESP = Ring3Stack;
            s.EIP = CodeAt;
            Splat(bus, CodeAt, code);
            return (cpu, bus);
        }

        // Give CS the RPL of the wanted level (the CPL is CS's RPL in protected mode).
        private static void SetCpl(ref CpuState8086 s, int cpl)
        {
            s.CS = (ushort)((cpl == 0 ? SelCode0 : SelCode3 & 0xFFFC) | cpl);
        }

        private static void Gate(TestBus bus, int vector, uint handler, byte access)
        {
            Splat(bus, IdtPhysical + (uint)(vector * 8), (byte)handler, (byte)(handler >> 8), (byte)SelCode0, 0x00, 0x00, access, (byte)(handler >> 16), (byte)(handler >> 24));
        }

        private static void Splat(TestBus bus, uint at, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[at + (uint)i] = bytes[i];
            }
        }

        private static void WriteDword(TestBus bus, uint at, uint value)
        {
            Splat(bus, at, (byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24));
        }

        private static uint ReadDword(TestBus bus, uint at)
        {
            return (uint)(bus.Memory[at] | (bus.Memory[at + 1u] << 8) | (bus.Memory[at + 2u] << 16) | (bus.Memory[at + 3u] << 24));
        }
    }
}
