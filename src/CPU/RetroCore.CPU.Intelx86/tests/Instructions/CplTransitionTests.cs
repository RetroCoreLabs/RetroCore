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
    /// Phase C-9 (2026-05-18) — verifies CPL transitions on protected-
    /// mode INT delivery: software-INT DPL check, SS:ESP switch from
    /// TSS on inter-privilege transfer, old SS:SP push on the new
    /// stack, LTR populating the TR shadow descriptor.
    /// </summary>
    [TestFixture]
    public class CplTransitionTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00080000u;
        private const uint TssBase = 0x000C0000u;
        private const uint Ring0StackBase = 0x000D0000u;

        // GDT layout:
        //   0x08: code/DPL=0/present/readable, base 0xA0000
        //   0x10: data/DPL=0/present/writable, base 0xB0000 (kernel stack segment)
        //   0x18: code/DPL=3/present/readable, base 0xE0000 (user code)
        //   0x20: data/DPL=3/present/writable, base 0xF0000 (user data)
        //   0x28: TSS available, base TssBase, limit 0x67 (104 bytes)
        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0x000A0000, 0x9A, 0);    // ring-0 code
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0x000B0000, 0x92, 0);    // ring-0 data
            SeedSeg(bus, GdtBase + 0x18, 0xFFFF, 0x000E0000, 0xFA, 0);    // ring-3 code (DPL=3)
            SeedSeg(bus, GdtBase + 0x20, 0xFFFF, 0x000F0000, 0xF2, 0);    // ring-3 data (DPL=3)
            SeedSeg(bus, GdtBase + 0x28, 0x0067, TssBase,    0x89, 0);    // available 32-bit TSS

            // TSS: the stack layout follows the TSS type (80386 PRM Figure
            // 7-1 / 7-2). A 286 TSS (type 1 / 3) has SP0 at bytes 2..3 and
            // SS0 at bytes 4..5; a 386 TSS (type 9 / B, this one) has ESP0
            // at bytes 4..7 and SS0 at bytes 8..9. Until 2026-11-02 the
            // interrupt-delivery code read the 286 offsets whatever the type,
            // and this fixture seeded them to match; SCO Xenix 386 showed it
            // was wrong (its SS0 came out as the low word of ESP0).
            bus.Memory[TssBase + 4] = 0x00;
            bus.Memory[TssBase + 5] = 0x10;    // ESP0 = 0x00001000
            bus.Memory[TssBase + 6] = 0x00;
            bus.Memory[TssBase + 7] = 0x00;
            bus.Memory[TssBase + 8] = 0x10;
            bus.Memory[TssBase + 9] = 0x00;    // SS0 = 0x0010 (kernel data, GDT slot 2)

            // IDT gates:
            //   vec 0x80: ring-3 callable interrupt gate (DPL=3) → ring-0 code
            //   vec 0x81: ring-0 only gate (DPL=0) — same target
            SeedGate(bus, IdtBase + 0x80 * 8, offset: 0x1234, selector: 0x0008, access: 0xE6);  // P=1 DPL=3 type=0xE
            SeedGate(bus, IdtBase + 0x81 * 8, offset: 0x5678, selector: 0x0008, access: 0x86);  // P=1 DPL=0 type=0xE
            // #GP gate for the DPL-fail path:
            SeedGate(bus, IdtBase + 13 * 8, offset: 0xAABB, selector: 0x0008, access: 0x86);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            // Load TR pointing at our TSS (selector 0x28).
            cpu.Registers.State.TrSelector = 0x0028;
            cpu.Registers.State.TrBase = TssBase;
            cpu.Registers.State.TrLimit = 0x67;
            cpu.Registers.State.TrAccess = 0x89;

            return (cpu, bus);
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access, byte flags)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(((limit >> 16) & 0x0F) | ((uint)flags << 4));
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

        // ── DPL check on software INT ────────────────────────────────────

        [Test]
        public void SoftwareInt_GateDplLessThanCpl_RaisesGp()
        {
            // User-mode CPL=3 tries to INT through a DPL=0 gate (vector 0x81).
            // Real silicon raises #GP(vector*8 + 2).
            var (cpu, _) = MakeCpu386Pm();
            // User-mode: CS DPL=3 from GDT[3] selector 0x18 with RPL=3.
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);   // 0x18 | 3
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);   // 0x20 | 3
            cpu.Registers.SP = 0x0100;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x81);

            // #GP gate at vector 13, offset 0xAABB.
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB),
                "Software INT through gate with DPL < CPL must raise #GP");
        }

        [Test]
        public void SoftwareInt_GateDplLessThanCpl_SavesTheIntItself()
        {
            // The #GP is a fault on the INT: the saved CS:IP names the INT, so the handler can
            // look at it (i486 PRM 1992, section 9.1). Windows 3.11 in 386 enhanced mode runs
            // int 41h (AX=4Fh, "is a debugger there") from ring 3 through a privilege 0 gate
            // and emulates it in the #GP handler; it was handed the address after the INT
            // (traced 2026-11-09, 009F:C531). Run through ExecuteOne, where IP has moved past
            // the two INT bytes before the gate is checked.
            var (cpu, bus) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);   // ring 3 code, base E0000
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);   // ring 3 data, base F0000
            cpu.Registers.SP = 0x0100;
            cpu.Registers.IP = 0x0200;
            bus.Memory[0xE0200] = 0xCD;   // int 81
            bus.Memory[0xE0201] = 0x81;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB), "the #GP handler");
            // 16-bit interrupt gate, ring 0 stack 0010:1000 (base B0000): SS, SP, FLAGS, CS,
            // IP, error code pushed as words.
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x0FF4), "six words pushed");
            uint top = 0xB0000u + cpu.Registers.SP;
            int error = bus.Memory[top] | (bus.Memory[top + 1] << 8);
            int savedIp = bus.Memory[top + 2] | (bus.Memory[top + 3] << 8);
            Assert.That(error, Is.EqualTo(0x81 * 8 + 2), "error code: the IDT entry");
            Assert.That(savedIp, Is.EqualTo(0x0200), "the saved IP is the INT");
        }

        [Test]
        public void SoftwareInt_GateDplGreaterEqualCpl_Delivers()
        {
            // CPL=3 calling through DPL=3 gate (vector 0x80) — allowed.
            var (cpu, _) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);
            cpu.Registers.SP = 0x0100;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            // Gate target offset = 0x1234.
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x1234));
        }

        [Test]
        public void Fault_BypassesGateDplCheck()
        {
            // CPL=3 hitting a hardware fault (e.g., #GP) should reach
            // the gate even though gate DPL=0 < CPL=3 — fault entries
            // bypass the DPL check.
            var (cpu, _) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);
            cpu.Registers.SP = 0x0100;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseFault(
                ref cpu.Registers.State,
                RetroCore.CPU.Intelx86.Instructions.Instructions.VectorGeneralProtection,
                errorCode: 0, hasErrorCode: true);

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB),
                "Hardware fault delivery must bypass DPL check");
        }

        // ── SS:ESP switch from TSS on CPL transition ─────────────────────

        [Test]
        public void InterPrivilegeInt_SwitchesToRing0Stack()
        {
            // CPL=3 calling DPL=3 gate that targets DPL=0 code → privilege
            // transition CPL 3 → 0. Must switch SS:SP to TSS's SS0/SP0
            // (0x0010:0x1000).
            var (cpu, _) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);
            cpu.Registers.SP = 0x0F00;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            // SS must now be 0x10 (kernel data); SP must be 0x1000 minus
            // the 5 words pushed (oldSS, oldSP, FLAGS, CS, IP) = 0x1000 - 10 = 0xFF6.
            Assert.That(cpu.Registers.SS, Is.EqualTo((ushort)0x0010),
                "SS must be loaded from TSS.SS0 on CPL transition");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFF6),
                "SP must be (TSS.SP0 - 10 bytes) after pushing oldSS/oldSP/FLAGS/CS/IP");
        }

        [Test]
        public void InterPrivilegeInt_PushesOldSsSpOnNewStack()
        {
            var (cpu, bus) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);
            cpu.Registers.SP = 0x0F00;
            ushort oldSs = cpu.Registers.SS;
            ushort oldSp = cpu.Registers.SP;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x80);

            // Ring-0 stack base from GDT[2] = 0xB0000. Pushes from SP=0x1000
            // down: oldSS at 0xFFE, oldSP at 0xFFC, FLAGS at 0xFFA,
            // CS at 0xFF8, IP at 0xFF6. (Each push pre-decrements SP by 2.)
            ushort pushedOldSs = (ushort)(bus.Memory[0xB0FFE] | (bus.Memory[0xB0FFF] << 8));
            ushort pushedOldSp = (ushort)(bus.Memory[0xB0FFC] | (bus.Memory[0xB0FFD] << 8));
            Assert.That(pushedOldSs, Is.EqualTo(oldSs),
                "Old SS must be the first word pushed on the new stack");
            Assert.That(pushedOldSp, Is.EqualTo(oldSp),
                "Old SP must follow old SS on the new stack");
        }

        [Test]
        public void SameLevelInt_DoesNotSwitchStack()
        {
            // CPL=0 calling DPL=0 gate targeting DPL=0 code — no privilege
            // transition. Stack stays on CS=0x08 (ring 0 already), no
            // SS:SP switch, no old-SS/SP push.
            var (cpu, _) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0008);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);
            cpu.Registers.SP = 0x0100;
            ushort origSs = cpu.Registers.SS;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(
                ref cpu.Registers.State, 0x81);

            Assert.That(cpu.Registers.SS, Is.EqualTo(origSs),
                "Same-CPL INT does not switch SS");
            // Pushed FLAGS/CS/IP = 6 bytes; SP from 0x100 → 0xFA.
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFA),
                "Same-CPL INT only pushes 6 bytes (no SS:SP frame)");
        }

        // ── LTR populates TR shadow ──────────────────────────────────────

        [Test]
        public void Ltr_PopulatesTrShadowFromGdt()
        {
            // Fresh CPU + GDT, then call LTR with the TSS selector.
            var (cpu, _) = MakeCpu386Pm();
            cpu.Registers.State.TrSelector = 0;
            cpu.Registers.State.TrBase = 0;
            cpu.Registers.State.TrLimit = 0;
            cpu.Registers.State.TrAccess = 0;

            // CPL=0 to allow LTR. Set CS to 0x08 (DPL=0).
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0008);
            cpu.Registers.BX = 0x0028;     // TSS selector
            // LTR BX = 0F 00 DB (mod=11 reg=011=LTR rm=011=BX).
            cpu.Registers.State.Bus.WriteMemory(0xA0000, 0x0F);
            cpu.Registers.State.Bus.WriteMemory(0xA0001, 0x00);
            cpu.Registers.State.Bus.WriteMemory(0xA0002, 0xDB);
            cpu.Registers.IP = 0;
            cpu.Registers.State.CsBase = 0xA0000;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo((ushort)0x0028));
            Assert.That(cpu.Registers.State.TrBase, Is.EqualTo(TssBase),
                "LTR must populate TrBase from the GDT descriptor");
            Assert.That(cpu.Registers.State.TrLimit, Is.EqualTo(0x67u));
        }
    }
}
