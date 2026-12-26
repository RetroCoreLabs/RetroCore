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
    /// Logical-family instruction tests — AND, OR, XOR, NOT, TEST and the
    /// Group-3 (<c>0xF6</c>/<c>0xF7</c>) entry-point dispatching to TEST imm
    /// / NOT / NEG. Logical-op flag semantics: CF and OF are cleared, SF /
    /// ZF / PF are set from the result; NOT touches no flags.
    /// </summary>
    [TestFixture]
    public class LogicalTests
    {
        private const int CodeBase = 0x10000;

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.ES = 0x4000;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── AND ──────────────────────────────────────────────────────────

        [Test]
        public void Op20_AndByte_ClearsCfAndOf()
        {
            // AND BL, AL — 0xF0 & 0x0F = 0x00. CF=0, OF=0, ZF=1.
            var (cpu, _) = MakeCpu(0x20, 0xC3);
            cpu.Registers.AL = 0x0F;
            cpu.Registers.BL = 0xF0;
            // Pre-set CF/OF to verify they get cleared.
            cpu.Registers.CF = true;
            cpu.Registers.OF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x00));
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.OF, Is.False);
        }

        [Test]
        public void Op21_AndWord_RegisterDirect()
        {
            // AND BX, AX — 0x1234 & 0xFF00 = 0x1200.
            var (cpu, _) = MakeCpu(0x21, 0xC3);
            cpu.Registers.AX = 0xFF00;
            cpu.Registers.BX = 0x1234;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1200));
            Assert.That(cpu.Registers.SF, Is.False);
        }

        [Test]
        public void Op24_AndAlImm_ParityHigh()
        {
            // AL = 0xFF & 0x03 = 0x03 — PF=1 (two set bits), ZF=0, SF=0.
            var (cpu, _) = MakeCpu(0x24, 0x03);
            cpu.Registers.AL = 0xFF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x03));
            Assert.That(cpu.Registers.PF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
        }

        // ── OR ───────────────────────────────────────────────────────────

        [Test]
        public void Op08_OrByte_SetsSf()
        {
            // OR BL, AL — 0x70 | 0x80 = 0xF0 (SF=1).
            var (cpu, _) = MakeCpu(0x08, 0xC3);
            cpu.Registers.AL = 0x80;
            cpu.Registers.BL = 0x70;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0xF0));
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void Op0D_OrAxImm()
        {
            var (cpu, _) = MakeCpu(0x0D, 0x00, 0x80);
            cpu.Registers.AX = 0x0001;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x8001));
            Assert.That(cpu.Registers.SF, Is.True);
        }

        // ── XOR ──────────────────────────────────────────────────────────

        [Test]
        public void Op30_XorByte_SelfZero()
        {
            // XOR BL, BL — zero out a register; ZF=1, CF=0, OF=0.
            var (cpu, _) = MakeCpu(0x30, 0xDB);
            cpu.Registers.BL = 0x42;
            cpu.Registers.CF = true;
            cpu.Registers.OF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x00));
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.OF, Is.False);
        }

        [Test]
        public void Op33_XorWord_FromMemory()
        {
            // XOR AX, [BX] — opcode 0x33 ModR/M=0x07.
            var (cpu, bus) = MakeCpu(0x33, 0x07);
            cpu.Registers.AX = 0xFF00;
            cpu.Registers.BX = 0x0100;
            bus.Memory[0x20100] = 0x55;
            bus.Memory[0x20101] = 0xAA;
            cpu.ExecuteOne();
            // mem little-endian 0x55 0xAA → 0xAA55; 0xFF00 ^ 0xAA55 = 0x5555.
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x5555));
        }

        // ── TEST ─────────────────────────────────────────────────────────

        [Test]
        public void Op84_TestByte_DoesNotWriteback()
        {
            // TEST BL, AL — flags only, BL preserved.
            var (cpu, _) = MakeCpu(0x84, 0xC3);
            cpu.Registers.AL = 0xFF;
            cpu.Registers.BL = 0x0F;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x0F), "TEST must not modify BL.");
            Assert.That(cpu.Registers.ZF, Is.False);
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void Op85_TestWord_ZeroSetsZf()
        {
            var (cpu, _) = MakeCpu(0x85, 0xC3);
            cpu.Registers.AX = 0x0000;
            cpu.Registers.BX = 0xFFFF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0xFFFF));
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void OpA8_TestAlImm_BitMask()
        {
            // TEST AL, 0x80 — AL=0x80 → ZF=0; AL=0x7F → ZF=1.
            {
                var (cpu, _) = MakeCpu(0xA8, 0x80);
                cpu.Registers.AL = 0x80;
                cpu.ExecuteOne();
                Assert.That(cpu.Registers.ZF, Is.False);
                Assert.That(cpu.Registers.SF, Is.True);
            }
            {
                var (cpu, _) = MakeCpu(0xA8, 0x80);
                cpu.Registers.AL = 0x7F;
                cpu.ExecuteOne();
                Assert.That(cpu.Registers.ZF, Is.True);
            }
        }

        [Test]
        public void OpA9_TestAxImm()
        {
            var (cpu, _) = MakeCpu(0xA9, 0x00, 0x80);
            cpu.Registers.AX = 0x8000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.ZF, Is.False);
        }

        // ── NOT (Group 3 reg=2) — NO flag effects ───────────────────────

        [Test]
        public void OpF6_NotByte_NoFlagsAffected()
        {
            // NOT BL — opcode 0xF6, ModR/M = 0xD3 (reg=2 NOT, rm=BL).
            var (cpu, _) = MakeCpu(0xF6, 0xD3);
            cpu.Registers.BL = 0x0F;
            // Pre-set every flag to verify NONE change.
            cpu.Registers.CF = true;
            cpu.Registers.PF = true;
            cpu.Registers.AF = true;
            cpu.Registers.ZF = true;
            cpu.Registers.SF = true;
            cpu.Registers.OF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0xF0));
            Assert.That(cpu.Registers.CF, Is.True, "NOT must not modify CF.");
            Assert.That(cpu.Registers.ZF, Is.True, "NOT must not modify ZF.");
            Assert.That(cpu.Registers.SF, Is.True, "NOT must not modify SF.");
            Assert.That(cpu.Registers.OF, Is.True, "NOT must not modify OF.");
            Assert.That(cpu.Registers.PF, Is.True);
            Assert.That(cpu.Registers.AF, Is.True);
        }

        [Test]
        public void OpF7_NotWord_NoFlagsAffected()
        {
            // NOT BX — opcode 0xF7, ModR/M = 0xD3.
            var (cpu, _) = MakeCpu(0xF7, 0xD3);
            cpu.Registers.BX = 0x1234;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0xEDCB));
        }

        // ── Group 3 TEST imm (reg=0) ─────────────────────────────────────

        [Test]
        public void OpF6_Group3_TestImmByte()
        {
            // TEST BL, 0x0F — opcode 0xF6, ModR/M = 0xC3 (reg=0), imm = 0x0F.
            var (cpu, _) = MakeCpu(0xF6, 0xC3, 0x0F);
            cpu.Registers.BL = 0xF0;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0xF0), "TEST imm does not write back.");
            Assert.That(cpu.Registers.ZF, Is.True, "0xF0 & 0x0F = 0x00.");
        }

        [Test]
        public void OpF7_Group3_TestImmWord()
        {
            // TEST BX, 0x0001 — opcode 0xF7, ModR/M = 0xC3, imm16 = 0x0001.
            var (cpu, _) = MakeCpu(0xF7, 0xC3, 0x01, 0x00);
            cpu.Registers.BX = 0x0001;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ZF, Is.False);
        }
    }
}
