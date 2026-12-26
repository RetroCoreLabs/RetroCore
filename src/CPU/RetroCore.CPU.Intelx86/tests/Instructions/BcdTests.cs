//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>BCD / ASCII adjust tests — AAA, AAS, AAM, AAD, DAA, DAS.</summary>
    [TestFixture]
    public class BcdTests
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
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── AAA ──────────────────────────────────────────────────────────

        [Test]
        public void Op37_Aaa_NoAdjust_LowerNibbleSmall()
        {
            // AAA — AL = 0x05, AF=0 → no adjust; AL stays 5, AH stays 0; CF=0, AF=0.
            var (cpu, _) = MakeCpu(0x37);
            cpu.Registers.AX = 0x0005;
            cpu.Registers.AF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x05));
            Assert.That(cpu.Registers.AH, Is.EqualTo(0x00));
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.AF, Is.False);
        }

        [Test]
        public void Op37_Aaa_Adjust_LowerNibbleAboveNine()
        {
            // AAA — AL = 0x0F → adjust: AL = (0x0F + 6) & 0x0F = 5; AH += 1; CF/AF set.
            var (cpu, _) = MakeCpu(0x37);
            cpu.Registers.AX = 0x000F;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x05));
            Assert.That(cpu.Registers.AH, Is.EqualTo(0x01));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.AF, Is.True);
        }

        [Test]
        public void Op37_Aaa_Adjust_OnAfSet()
        {
            // AAA — AL=0x05 but AF=1 → still adjust.
            var (cpu, _) = MakeCpu(0x37);
            cpu.Registers.AX = 0x0005;
            cpu.Registers.AF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x0B & 0x0F));   // (5+6)&0xF = 0xB.
            Assert.That(cpu.Registers.CF, Is.True);
        }

        // ── AAS ──────────────────────────────────────────────────────────

        [Test]
        public void Op3F_Aas_NoAdjust()
        {
            var (cpu, _) = MakeCpu(0x3F);
            cpu.Registers.AX = 0x0005;
            cpu.Registers.AF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x05));
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void Op3F_Aas_Adjust()
        {
            // AAS — AL=0x0F → AL = (0x0F-6) & 0x0F = 9; AH -= 1.
            var (cpu, _) = MakeCpu(0x3F);
            cpu.Registers.AX = 0x000F;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x09));
            Assert.That(cpu.Registers.AH, Is.EqualTo(0xFF));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.AF, Is.True);
        }

        // ── AAM ──────────────────────────────────────────────────────────

        [Test]
        public void OpD4_Aam_Base10()
        {
            // AAM 0x0A — AL=37 → AH=3, AL=7.
            var (cpu, _) = MakeCpu(0xD4, 0x0A);
            cpu.Registers.AX = 0x0025;       // AL=37, AH=0
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AH, Is.EqualTo(3));
            Assert.That(cpu.Registers.AL, Is.EqualTo(7));
            Assert.That(cpu.Registers.ZF, Is.False);
        }

        [Test]
        public void OpD4_Aam_DivByZero_RaisesInt0()
        {
            var (cpu, bus) = MakeCpu(0xD4, 0x00);
            cpu.Registers.AX = 0x0025;
            bus.Memory[0] = 0x00;
            bus.Memory[1] = 0x10;
            bus.Memory[2] = 0x00;
            bus.Memory[3] = 0x80;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x1000));
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x8000));
        }

        [Test]
        public void OpD4_Aam_CustomBase()
        {
            // AAM 0x10 (base 16) — AL=0x42 → AH=4, AL=2.
            var (cpu, _) = MakeCpu(0xD4, 0x10);
            cpu.Registers.AX = 0x0042;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AH, Is.EqualTo(4));
            Assert.That(cpu.Registers.AL, Is.EqualTo(2));
        }

        // ── AAD ──────────────────────────────────────────────────────────

        [Test]
        public void OpD5_Aad_Base10()
        {
            // AAD 0x0A — AH=3, AL=7 → AL = 3*10 + 7 = 37 = 0x25; AH=0.
            var (cpu, _) = MakeCpu(0xD5, 0x0A);
            cpu.Registers.AX = 0x0307;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x0025));
        }

        [Test]
        public void OpD5_Aad_CustomBase()
        {
            // AAD 0x10 — AH=4, AL=2 → AL = 4*16+2 = 0x42; AH=0.
            var (cpu, _) = MakeCpu(0xD5, 0x10);
            cpu.Registers.AX = 0x0402;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x0042));
        }

        // ── DAA ──────────────────────────────────────────────────────────

        [Test]
        public void Op27_Daa_LowerNibbleAdjust()
        {
            // DAA — AL = 0x0F → (0xF+6) = 0x15; high nibble (oldAL=0x0F) not > 0x99 → CF stays 0.
            var (cpu, _) = MakeCpu(0x27);
            cpu.Registers.AL = 0x0F;
            cpu.Registers.CF = false;
            cpu.Registers.AF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x15));
            Assert.That(cpu.Registers.AF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void Op27_Daa_BothNibblesAdjust()
        {
            // DAA — AL = 0x9F → +6 = 0xA5; oldAL 0x9F > 0x99 → +0x60 = 0x05, CF=1.
            var (cpu, _) = MakeCpu(0x27);
            cpu.Registers.AL = 0x9F;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x05));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        // ── DAS ──────────────────────────────────────────────────────────

        [Test]
        public void Op2F_Das_NoAdjust()
        {
            var (cpu, _) = MakeCpu(0x2F);
            cpu.Registers.AL = 0x09;
            cpu.Registers.CF = false;
            cpu.Registers.AF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x09));
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void Op2F_Das_LowerNibbleAdjust()
        {
            // DAS — AL=0x0F → (0xF-6)=0x09, AF=1.
            var (cpu, _) = MakeCpu(0x2F);
            cpu.Registers.AL = 0x0F;
            cpu.Registers.CF = false;
            cpu.Registers.AF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x09));
            Assert.That(cpu.Registers.AF, Is.True);
        }
    }
}
