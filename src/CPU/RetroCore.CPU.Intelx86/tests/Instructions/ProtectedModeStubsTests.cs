//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase C-2 (2026-05-18) — verifies that the Phase B stubs for
    /// SGDT / SIDT / LGDT / LIDT / SMSW / LMSW / CLTS / LLDT / LTR /
    /// MOV r,CR / MOV CR,r / MOV r,DR / MOV DR,r now actually load and
    /// store the new CpuState protected-mode fields (rather than the
    /// log+discard / hardcoded-return-value behaviour of Phase B).
    /// </summary>
    /// <remarks>
    /// The pinned legacy behaviours (SLDT returning 0 when LdtrSelector
    /// is zero, STR returning the placeholder 0x08, VERR/VERW/LAR/LSL/
    /// ARPL using simplified ZF semantics) are still verified by the
    /// existing System80286Tests and X386Tests fixtures and are NOT
    /// regressed by Phase C-2.
    /// </remarks>
    [TestFixture]
    public class ProtectedModeStubsTests
    {
        private const int CodeBase = 0x10000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu386(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            // Phase C-5 (2026-05-18): the segment-register property setters
            // above bypass SegmentLoader. Prime the shadow descriptors
            // explicitly so tests that flip CR0.PE mid-execution see a
            // consistent CsBase / DsBase / SsBase when the protected-mode
            // segmenter takes over. Harmless for tests that stay in real
            // mode — the flat-bus shortcut ignores shadows.
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 1, 0x1000);
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 3, 0x2000);
            Translation.SegmentLoader.Load(ref cpu.Registers.State, 2, 0x3000);
            cpu.Registers.State.InterruptInhibit = false;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── LGDT → SGDT round-trip ────────────────────────────────────

        [Test]
        public void Lgdt_StoresIntoGdtrFields_AndSgdtReadsThemBack()
        {
            // Plant pseudo-descriptor at DS:0x100: limit=0x07FF, base=0x00100000.
            // LGDT [BX] = 0F 01 17 (mod=00 reg=010=LGDT rm=111=[BX]).
            var (cpu, bus) = MakeCpu386(0x0F, 0x01, 0x17);
            cpu.Registers.BX = 0x0100;
            bus.Memory[0x20100] = 0xFF; bus.Memory[0x20101] = 0x07;  // limit
            bus.Memory[0x20102] = 0x00; bus.Memory[0x20103] = 0x00;  // base low 16
            bus.Memory[0x20104] = 0x10; bus.Memory[0x20105] = 0x00;  // base high 16
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.GdtrLimit, Is.EqualTo((ushort)0x07FF));
            Assert.That(cpu.Registers.State.GdtrBase, Is.EqualTo(0x00100000u));

            // Now SGDT [SI] should round-trip into a different memory area.
            // SGDT [SI] = 0F 01 06 + 16-bit disp? Use SGDT [BX+0x10] instead:
            // 0F 01 47 10 (mod=01 reg=000 rm=111 disp8=0x10) → DS:BX+0x10 = 0x20110.
            cpu.Registers.IP = 0x0010;
            bus.Memory[CodeBase + 0x10] = 0x0F;
            bus.Memory[CodeBase + 0x11] = 0x01;
            bus.Memory[CodeBase + 0x12] = 0x47;
            bus.Memory[CodeBase + 0x13] = 0x10;
            cpu.ExecuteOne();
            Assert.That(bus.Memory[0x20110], Is.EqualTo(0xFF));
            Assert.That(bus.Memory[0x20111], Is.EqualTo(0x07));
            Assert.That(bus.Memory[0x20112], Is.EqualTo(0x00));
            Assert.That(bus.Memory[0x20113], Is.EqualTo(0x00));
            Assert.That(bus.Memory[0x20114], Is.EqualTo(0x10));
            Assert.That(bus.Memory[0x20115], Is.EqualTo(0x00));
        }

        // ── LIDT → SIDT round-trip ────────────────────────────────────

        [Test]
        public void Lidt_StoresIntoIdtrFields_AndSidtReadsThemBack()
        {
            // LIDT [BX] = 0F 01 1F (reg=011=LIDT)
            var (cpu, bus) = MakeCpu386(0x0F, 0x01, 0x1F);
            cpu.Registers.BX = 0x0200;
            bus.Memory[0x20200] = 0xFF; bus.Memory[0x20201] = 0x03;  // limit 0x03FF (256 entries)
            bus.Memory[0x20202] = 0x00; bus.Memory[0x20203] = 0x00;
            bus.Memory[0x20204] = 0x40; bus.Memory[0x20205] = 0x00;  // base 0x00400000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.IdtrLimit, Is.EqualTo((ushort)0x03FF));
            Assert.That(cpu.Registers.State.IdtrBase, Is.EqualTo(0x00400000u));
        }

        // ── LMSW writes low 4 bits of CR0; upper bits preserved ───────

        [Test]
        public void Lmsw_WritesLow4BitsOfCr0_PreservesUpperBits()
        {
            // LMSW BX — 0F 01 F3
            var (cpu, _) = MakeCpu386(0x0F, 0x01, 0xF3);
            // Pre-seed CR0 with a recognisable upper bit pattern that LMSW
            // must NOT touch.
            cpu.Registers.State.CR0 = 0xDEAD_F0F0u;
            cpu.Registers.BX = 0x000F;       // request all four MSW bits set
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CR0, Is.EqualTo(0xDEAD_F0FFu),
                "LMSW writes only bits 0..3 and preserves bits 4..31 of CR0");
        }

        // ── SMSW reads the actual CR0 low-16 ──────────────────────────

        [Test]
        public void Smsw_ReturnsCr0Low16_AfterCustomCr0()
        {
            // SMSW AX — 0F 01 E0 (reg=100, rm=000=AX, mod=11)
            var (cpu, _) = MakeCpu386(0x0F, 0x01, 0xE0);
            cpu.Registers.State.CR0 = 0x1234_5678u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)0x5678),
                "SMSW returns the low 16 bits of CR0");
        }

        // ── CLTS clears CR0.TS (bit 3) ────────────────────────────────

        [Test]
        public void Clts_0F06_ClearsTsBitOnly()
        {
            // CLTS — 0F 06
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            bus.Memory[CodeBase + 0] = 0x0F;
            bus.Memory[CodeBase + 1] = 0x06;
            // Set all four MSW bits including TS (bit 3).
            cpu.Registers.State.CR0 = 0xDEAD_F0FFu;
            cpu.ExecuteOne();
            // TS (bit 3) cleared; PE/MP/EM (bits 0/1/2) untouched; upper bits intact.
            Assert.That(cpu.Registers.State.CR0, Is.EqualTo(0xDEAD_F0F7u));
        }

        // ── MOV CR0, r → MOV r, CR0 round-trip ────────────────────────

        [Test]
        public void MovCr0_RoundTripsThroughCpuState()
        {
            // MOV CR0, EAX — 0F 22 C0
            var (cpu, bus) = MakeCpu386(0x0F, 0x22, 0xC0);
            cpu.Registers.EAX = 0x6000_0011u;     // CD=NW=ET=PE=1 (silicon-typical post-boot CR0)
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CR0, Is.EqualTo(0x6000_0011u));

            // MOV EBX, CR0 — 0F 20 C3 (reg=000=CR0 rm=011=EBX)
            cpu.Registers.IP = 0x0010;
            bus.Memory[CodeBase + 0x10] = 0x0F;
            bus.Memory[CodeBase + 0x11] = 0x20;
            bus.Memory[CodeBase + 0x12] = 0xC3;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EBX, Is.EqualTo(0x6000_0011u));
        }

        // ── MOV CR3, r → MOV r, CR3 round-trip (page directory base) ──

        [Test]
        public void MovCr3_RoundTripsThroughCpuState()
        {
            // MOV CR3, EAX — 0F 22 D8 (reg=011=CR3 rm=000=EAX)
            var (cpu, bus) = MakeCpu386(0x0F, 0x22, 0xD8);
            cpu.Registers.EAX = 0x0010_0000u;     // 4 KB-aligned page-directory base
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CR3, Is.EqualTo(0x0010_0000u));

            // MOV ECX, CR3 — 0F 20 D9 (reg=011=CR3 rm=001=ECX)
            cpu.Registers.IP = 0x0010;
            bus.Memory[CodeBase + 0x10] = 0x0F;
            bus.Memory[CodeBase + 0x11] = 0x20;
            bus.Memory[CodeBase + 0x12] = 0xD9;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ECX, Is.EqualTo(0x0010_0000u));
        }

        // ── MOV DR0, r → MOV r, DR0 round-trip ────────────────────────

        [Test]
        public void MovDr0_RoundTripsThroughCpuState()
        {
            // MOV DR0, EAX — 0F 23 C0
            var (cpu, bus) = MakeCpu386(0x0F, 0x23, 0xC0);
            cpu.Registers.EAX = 0xAABBCCDDu;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.DR0, Is.EqualTo(0xAABBCCDDu));

            // MOV EDX, DR0 — 0F 21 C2
            cpu.Registers.IP = 0x0010;
            bus.Memory[CodeBase + 0x10] = 0x0F;
            bus.Memory[CodeBase + 0x11] = 0x21;
            bus.Memory[CodeBase + 0x12] = 0xC2;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EDX, Is.EqualTo(0xAABBCCDDu));
        }

        // ── DR6/DR7 reset values readable via MOV r,DR ────────────────

        [Test]
        public void MovRegFromDr6_ReturnsSiliconResetValue()
        {
            // MOV EAX, DR6 — 0F 21 F0 (reg=110=DR6 rm=000=EAX)
            var (cpu, _) = MakeCpu386(0x0F, 0x21, 0xF0);
            cpu.Registers.EAX = 0;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0xFFFF0FF0u),
                "DR6 reset value per Intel SDM Vol 3B §17.2.4");
        }

        [Test]
        public void MovRegFromDr7_ReturnsSiliconResetValue()
        {
            // MOV EAX, DR7 — 0F 21 F8 (reg=111=DR7 rm=000=EAX)
            var (cpu, _) = MakeCpu386(0x0F, 0x21, 0xF8);
            cpu.Registers.EAX = 0;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x00000400u),
                "DR7 reset value per Intel SDM Vol 3B §17.2.4");
        }

        // ── LLDT writes LdtrSelector; SLDT reads it back ──────────────

        [Test]
        public void Lldt_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; LLDT is not recognized in Real Address Mode" (286prm.txt line 12113).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            bus.Memory[CodeBase + 0] = 0x0F;
            bus.Memory[CodeBase + 1] = 0x00;
            bus.Memory[CodeBase + 2] = 0xD3;   // LLDT BX
            cpu.Registers.BX = 0x0048;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "LLDT");
            Assert.That(cpu.Registers.State.LdtrSelector, Is.EqualTo((ushort)0), "LDTR not loaded");
        }

        // ── LTR with non-null selector stores TrSelector ──────────────

        [Test]
        public void Ltr_InRealMode_IsAnInvalidOpcode()
        {
            // 80286 Programmer's Reference Manual, Real Address Mode Exceptions:
            // "Interrupt 6; LTR is not recognized in Real Address Mode" (286prm.txt line 12325).
            // Until 2026-11-10 this test expected the instruction to run in real mode.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            bus.Memory[CodeBase + 0] = 0x0F;
            bus.Memory[CodeBase + 1] = 0x00;
            bus.Memory[CodeBase + 2] = 0xDB;   // LTR BX
            cpu.Registers.BX = 0x0028;
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "LTR");
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo((ushort)0), "TR not loaded");
        }
    }
}
