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
    /// Phase C-8 (2026-05-18) — verifies real fault delivery for the
    /// previously log+continue shortcuts: LMSW cannot clear PE, CPL!=0
    /// system instructions raise #GP, SegmentLoader out-of-range and
    /// null-CS raise #GP, page-fault → #PF via the translator-fault
    /// bridge, double-fault detection.
    /// </summary>
    [TestFixture]
    public class FaultDeliveryTests
    {
        private const uint IdtBase = 0x00080000u;
        private const uint GdtBase = 0x00020000u;
        private const uint TssBase = 0x000C0000u;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;

            // Seed a code descriptor at GDT[1] (sel 0x0008): base 0xA0000, limit 0xFFFF.
            SeedSeg(bus, GdtBase + 0x08, limit: 0xFFFF, baseAddr: 0x000A0000, access: 0x9A);
            // Seed gates for #GP (vec 13), #PF (vec 14), #DF (vec 8).
            // All 32-bit interrupt gates → selector 0x0008, offset 0xAABB / 0xCCDD / 0xEEFF.
            SeedGate(bus, IdtBase + 13 * 8, offset: 0xAABB, selector: 0x0008, access: 0x86);
            SeedGate(bus, IdtBase + 14 * 8, offset: 0xCCDD, selector: 0x0008, access: 0x86);
            SeedGate(bus, IdtBase + 8 * 8,  offset: 0xEEFF, selector: 0x0008, access: 0x86);

            // A level-0 stack in a 386 TSS, for the tests that fault at CPL 3 into the
            // level-0 handlers above. The 80386 Programmer's Reference Manual, INT
            // "INTERRUPT-TO-INNER-PRIVILEGE", says "Check selector and descriptor for new
            // stack in current TSS" and "Load new SS and eSP value from TSS", so such a
            // fault needs one. Until
            // 2026-11-07 the processor model skipped the stack switch when no TSS was loaded,
            // and this fixture had none.
            //   GDT 0x10: level-0 data, base 0x40000 (the handler's stack).
            //   GDT 0x28: a 386 TSS at 0xC0000 with SS0:ESP0 = 0x0010:0x00001000.
            SeedSeg(bus, GdtBase + 0x10, limit: 0xFFFF, baseAddr: 0x00040000, access: 0x92);
            SeedSeg(bus, GdtBase + 0x28, limit: 0x0067, baseAddr: TssBase, access: 0x89);
            bus.Memory[TssBase + 4] = 0x00;
            bus.Memory[TssBase + 5] = 0x10;    // ESP0 = 0x00001000
            bus.Memory[TssBase + 8] = 0x10;    // SS0 = 0x0010

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            cpu.Registers.State.TrSelector = 0x0028;
            cpu.Registers.State.TrBase = TssBase;
            cpu.Registers.State.TrLimit = 0x67;
            cpu.Registers.State.TrAccess = 0x89;

            // Prime CS / SS shadows. CsBase matches the seeded GDT[1]
            // descriptor (0xA0000) so the test can write instruction
            // bytes at 0xA0000 and have them fetched correctly.
            cpu.Registers.State.CsBase = 0x000A0000u;
            cpu.Registers.State.CsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.CsAccess = 0x93;
            cpu.Registers.State.SsBase = 0x00030000u;
            cpu.Registers.State.SsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.SsAccess = 0x93;
            cpu.Registers.State.InterruptInhibit = false;
            return (cpu, bus);
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)((limit >> 16) & 0x0F);
            bus.Memory[addr + 7] = (byte)(baseAddr >> 24);
        }

        private static void SeedGate(TestBus bus, uint addr, uint offset, ushort selector, byte access)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = 0;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(offset >> 16);
            bus.Memory[addr + 7] = (byte)(offset >> 24);
        }

        // ── LMSW: PE cannot be cleared ───────────────────────────────────

        [Test]
        public void Lmsw_CannotClearPe()
        {
            // Set PE=1 first, then attempt LMSW with PE=0 — PE must remain set.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0;
            cpu.Registers.State.CR0 |= 0x1u;  // PE = 1
            cpu.OnCr0Changed();
            cpu.Registers.BX = 0x000E;        // MP=EM=TS set, PE bit cleared

            // LMSW BX = 0F 01 F3 (mod=11 reg=110=LMSW rm=011=BX)
            bus.Memory[0x10000] = 0x0F;
            bus.Memory[0x10001] = 0x01;
            bus.Memory[0x10002] = 0xF3;
            // Need IP=0 and CS<<4 = 0x10000 to be where memory is. Use CS=0x1000.
            // The test relies on real-mode flat-bus shortcut after we flip CR0.
            // BUT we set PE=1 — protected-mode fetch needs CS shadow. Prime it.
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1000);
            // Override shadow to point at our CS base.
            cpu.Registers.State.CsBase = 0x00010000u;
            cpu.Registers.State.CsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.CsAccess = 0x93;
            // CPL is 0 (CS.RPL = 0).

            cpu.ExecuteOne();

            Assert.That((cpu.Registers.State.CR0 & 0x1u), Is.EqualTo(1u),
                "LMSW must NOT clear PE per Intel SDM Vol 2A");
            Assert.That((cpu.Registers.State.CR0 & 0xEu), Is.EqualTo(0xEu),
                "LMSW must update bits 1..3 (MP/EM/TS)");
        }

        // ── CPL guard on privileged instructions ────────────────────────

        [Test]
        public void Lgdt_CplNonZero_RaisesGp()
        {
            var (cpu, _) = MakeCpu386Pm();
            // Force CPL=3 by setting CS.RPL = 3.
            cpu.Registers.State.CS = (ushort)(cpu.Registers.State.CS | 0x3);

            // LGDT [BX] = 0F 01 17, BX=any. Place at CS:0.
            cpu.Registers.State.Bus.WriteMemory(0xA0000, 0x0F);
            cpu.Registers.State.Bus.WriteMemory(0xA0001, 0x01);
            cpu.Registers.State.Bus.WriteMemory(0xA0002, 0x17);
            // Need IP=0 with CsBase=0xA0000 in protected mode → fetch from 0xA0000.
            cpu.Registers.IP = 0;
            cpu.Registers.BX = 0x0400;

            byte faultDepthBefore = cpu.Registers.State.FaultDepth;
            cpu.ExecuteOne();

            // #GP delivered → CS/IP land on the #GP gate's target.
            Assert.That(cpu.Registers.State.FaultDepth, Is.GreaterThan(faultDepthBefore),
                "CPL!=0 LGDT must increment fault depth (delivered #GP)");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB),
                "Control transferred to #GP gate's offset");
        }

        [Test]
        public void Clts_CplNonZero_RaisesGp()
        {
            var (cpu, _) = MakeCpu386Pm();
            cpu.Registers.State.CS = (ushort)(cpu.Registers.State.CS | 0x3);
            cpu.Registers.State.Bus.WriteMemory(0xA0000, 0x0F);
            cpu.Registers.State.Bus.WriteMemory(0xA0001, 0x06);
            cpu.Registers.IP = 0;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB),
                "CPL!=0 CLTS must deliver #GP");
        }

        // ── SegmentLoader fault delivery ─────────────────────────────────

        [Test]
        public void SegmentLoader_OutOfRangeSelector_WithIdt_DeliversGp()
        {
            var (cpu, _) = MakeCpu386Pm();
            // GdtrLimit allows selectors up to 0xFFF8; load 0x8000 → out of range.
            cpu.Registers.State.GdtrLimit = 0x000F;     // only 2 entries fit
            SegmentLoader.Load(ref cpu.Registers.State, 3, 0x0018);
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB),
                "Out-of-range selector with IDT wired must deliver #GP");
        }

        [Test]
        public void SegmentLoader_NullCs_WithIdt_DeliversGp()
        {
            var (cpu, _) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0000);
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB),
                "Null CS load in PE mode delivers #GP");
        }

        [Test]
        public void SegmentLoader_NullDs_DoesNotFault()
        {
            var (cpu, _) = MakeCpu386Pm();
            ushort ipBefore = cpu.Registers.IP;
            SegmentLoader.Load(ref cpu.Registers.State, 3, 0x0000);
            Assert.That(cpu.Registers.IP, Is.EqualTo(ipBefore),
                "Null DS load is legal — segment becomes not-present, no fault");
            Assert.That(cpu.Registers.DS, Is.EqualTo((ushort)0));
            Assert.That(cpu.Registers.State.DsAccess, Is.EqualTo((ushort)0),
                "DS shadow Access cleared for not-present segment");
        }

        // ── Page fault delivery via translator-fault bridge ──────────────

        [Test]
        public void PageFault_DeliversPfWithErrorCode_AndSetsCr2()
        {
            // This test verifies the translator-fault → #PF bridge in
            // isolation. Going through MemoryAccess.ReadByte and the
            // full delivery would cascade-fault because the stack
            // pushes also go through translation against unmapped page
            // tables. We invoke the segmenter directly and then verify
            // the RaiseFault path through a manual call.
            var (cpu, _) = MakeCpu386Pm();
            cpu.Registers.State.CR3 = 0x00100000;
            cpu.Registers.State.CR0 |= 0x80000000u;     // PG=1
            cpu.OnCr3Changed();
            cpu.Registers.State.DS = 0x0010;
            cpu.Registers.State.DsBase = 0x00010000u;
            cpu.Registers.State.DsLimit = 0xFFFFFFFFu;
            cpu.Registers.State.DsAccess = 0x93;

            var pms = (ProtectedModeSegmenter)cpu.Registers.State.Translator!;
            bool ok = pms.Translate(
                virtualAddr: 0x100,
                kind: RetroCore.Abstractions.Cpu.AccessKind.Read,
                sideChannel: 0x0010,
                out _, out _,
                out RetroCore.Abstractions.Cpu.TranslationFault fault);

            Assert.That(ok, Is.False);
            Assert.That(fault, Is.EqualTo(RetroCore.Abstractions.Cpu.TranslationFault.PageFault));
            Assert.That(cpu.Registers.State.CR2, Is.EqualTo(0x00010100u),
                "CR2 must hold the faulting linear address");

            // Now disable PG so the #PF delivery itself doesn't cascade
            // through the unmapped page tables. Then trigger the
            // delivery via the translator-fault bridge in MemoryAccess.
            cpu.Registers.State.CR0 &= ~0x80000000u;
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseFault(
                ref cpu.Registers.State,
                RetroCore.CPU.Intelx86.Instructions.Instructions.VectorPageFault,
                errorCode: 0x4, hasErrorCode: true);

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xCCDD),
                "#PF delivers through IDT[14] gate at offset 0xCCDD");
        }

        // ── Double-fault detection ───────────────────────────────────────

        // Until 2026-11-02 these two tests pinned a "handler-nesting" rule: a
        // fault raised inside a fault handler (after the first delivery had
        // finished) became #DF, and one inside a #DF handler shut the CPU
        // down. The Intel manuals have no such rule: #DF is a second
        // exception raised WHILE THE PROCESSOR IS DELIVERING the first (80386
        // Programmer's Reference Manual, interrupt 8; Intel SDM Vol 3A §6.15
        // Table 6-5), and shutdown is a fault while delivering #DF. Those
        // during-delivery chains are pinned by IdtFaultEscalationTests. SCO
        // Xenix 386 and QNX 4 showed the rule wrong: an ordinary page fault
        // in user code, after the kernel had left an earlier handler without
        // an IRET, was promoted to #DF and then to shutdown. The tests now
        // pin the manual's behaviour for the same two situations.

        [Test]
        public void SecondFault_AfterTheFirstWasDelivered_IsDeliveredAsItself()
        {
            var (cpu, _) = MakeCpu386Pm();
            // First fault — delivers #GP via the IDT gate.
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseFault(
                ref cpu.Registers.State,
                RetroCore.CPU.Intelx86.Instructions.Instructions.VectorGeneralProtection,
                errorCode: 0, hasErrorCode: true);
            Assert.That(cpu.Registers.State.FaultDepth, Is.EqualTo((byte)1));
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB));

            // Second fault, raised inside the #GP handler: an ordinary #PF.
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseFault(
                ref cpu.Registers.State,
                RetroCore.CPU.Intelx86.Instructions.Instructions.VectorPageFault,
                errorCode: 0, hasErrorCode: true);
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xCCDD),
                "A fault inside a handler goes to its own gate (#PF), not to #DF");
            Assert.That(cpu.Registers.State.Halted, Is.False);
        }

        [Test]
        public void Fault_inside_a_double_fault_handler_is_delivered_as_itself()
        {
            var (cpu, _) = MakeCpu386Pm();
            cpu.Registers.State.FaultDepth = 2;     // as if inside a #DF handler

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseFault(
                ref cpu.Registers.State,
                RetroCore.CPU.Intelx86.Instructions.Instructions.VectorGeneralProtection,
                errorCode: 0, hasErrorCode: true);
            Assert.That(cpu.Registers.State.Halted, Is.False,
                "Only a fault WHILE DELIVERING #DF shuts the CPU down");
            Assert.That(cpu.Registers.State.Shutdown, Is.False);
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB), "#GP through its own gate");
        }

        // ── IRET decrements FaultDepth ───────────────────────────────────

        [Test]
        public void Iret_DecrementsFaultDepth()
        {
            var (cpu, bus) = MakeCpu386Pm();
            // The fault is taken in the seeded code segment 08h, so the IRET returns to a real
            // code descriptor. The fixture's CS of 1000h names GDT entry 200h, which is empty,
            // and an IRET to it is "#GP(Return selector)" ("AR byte must indicate code segment",
            // i486 Programmer's Reference Manual (1992), IRET, 486prm.txt line 29445). The
            // return-selector checks made since 2026-11-10 raise exactly that.
            cpu.Registers.State.CS = 0x0008;
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseFault(
                ref cpu.Registers.State,
                RetroCore.CPU.Intelx86.Instructions.Instructions.VectorGeneralProtection,
                errorCode: 0, hasErrorCode: true);
            Assert.That(cpu.Registers.State.FaultDepth, Is.EqualTo((byte)1));

            // Plant IRET (0xCF) at the gate's destination — but we don't
            // actually need to fetch+execute it; just invoke directly.
            // Construct a synthetic 3-word return frame on the stack:
            // pushed IP, CS, FLAGS already there from RaiseFault + error code.
            // Easier: pop the error code first, then call OpIret directly.
            RetroCore.CPU.Intelx86.Instructions.Instructions.PopWord(
                ref cpu.Registers.State);    // discard error code
            RetroCore.CPU.Intelx86.Instructions.Instructions.OpIret_CF(
                ref cpu.Registers.State);

            Assert.That(cpu.Registers.State.FaultDepth, Is.EqualTo((byte)0),
                "IRET must decrement FaultDepth on return from fault handler");
        }
    }
}
