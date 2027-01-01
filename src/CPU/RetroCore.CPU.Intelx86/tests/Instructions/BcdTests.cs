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

        // ── DAA / DAS, every AL with every AF and CF ─────────────────────

        // iAPX 286 Programmer's Reference Manual (210498-001, 1983), page 8-34, word for word:
        // "1. If the lower 4 bits of AL are greater than nine, or if the auxiliary carry flag is 1,
        // then increment AL by 6, and set the auxiliary carry flag. Otherwise, reset the auxiliary
        // carry flag. 2. If AL is now greater than 9FH, or if the carry flag is set, then increment
        // AL by 60H, and set the carry flag. Otherwise, clear the carry flag."
        // AL is not cut to 8 bits between the steps (measured: FAh gives 60h with CF set).
        private static (int al, bool af, bool cf) DaaFromTheManual(int al, bool af, bool cf)
        {
            if (al % 16 > 9 || af) { al += 6; af = true; } else { af = false; }
            if (al > 0x9F || cf) { al += 0x60; cf = true; } else { cf = false; }
            return (al % 256, af, cf);
        }

        // Pentium Processor Family Developer's Manual, Volume 3 (241430-004, 1995), page 25-79, line
        // by line. AF is cleared when the first step is not taken ("cleared if there is no decimal
        // borrow"). The older manuals test AL after the first step; see OpDas_2F.
        private static (int al, bool af, bool cf) DasFromTheManual(int al, bool af, bool cf)
        {
            bool tmpCf = false;
            int tmpAl = al;
            bool newAf = false;
            if (tmpAl % 16 > 9 || af)
            {
                newAf = true;
                al -= 6;
                tmpCf = al < 0 || cf;
            }
            if (tmpAl > 0x99 || cf)
            {
                al -= 0x60;
                tmpCf = true;
            }
            return ((al + 512) % 256, newAf, tmpCf);
        }

        // Measured on the 8086/8088 (SingleStepTests/8088, files 27 and 2F): the second step when
        // (AL > 99h and not AF) or AL > 9Fh or CF, and CF is set by that step only.
        private static (int al, bool af, bool cf) Measured8086(int al, bool af, bool cf, int sign)
        {
            bool second = (al > 0x99 && !af) || al > 0x9F || cf;
            bool first = al % 16 > 9 || af;
            int result = al + (sign * ((first ? 6 : 0) + (second ? 0x60 : 0)));
            return ((result + 512) % 256, first, second);
        }

        [Test]
        public void DaaAndDas_EveryAl_EveryAfAndCf([Values] CpuLevel level, [Values] bool subtract)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            bus.Memory[CodeBase] = (byte)(subtract ? 0x2F : 0x27);
            for (int i = 0; i < 1024; i++)
            {
                int al = i & 0xFF;
                bool af = (i & 0x100) != 0;
                bool cf = (i & 0x200) != 0;
                (int al, bool af, bool cf) expected = level < CpuLevel.Intel80286
                    ? Measured8086(al, af, cf, subtract ? -1 : 1)
                    : subtract ? DasFromTheManual(al, af, cf) : DaaFromTheManual(al, af, cf);

                cpu.Registers.CS = 0x1000;
                cpu.Registers.IP = 0;
                cpu.Registers.AX = (ushort)(0x5A00 | al);
                cpu.Registers.AF = af;
                cpu.Registers.CF = cf;
                cpu.ExecuteOne();

                string what = $"{level} {(subtract ? "DAS" : "DAA")} AL={al:X2} AF={af} CF={cf}: ";
                Assert.That(cpu.Registers.AX, Is.EqualTo((ushort)(0x5A00 | expected.al)), what + "AX");
                Assert.That(cpu.Registers.AF, Is.EqualTo(expected.af), what + "AF");
                Assert.That(cpu.Registers.CF, Is.EqualTo(expected.cf), what + "CF");
                Assert.That(cpu.Registers.SF, Is.EqualTo(expected.al >= 0x80), what + "SF");
                Assert.That(cpu.Registers.ZF, Is.EqualTo(expected.al == 0), what + "ZF");
                Assert.That(cpu.Registers.PF, Is.EqualTo(System.Numerics.BitOperations.PopCount((uint)expected.al) % 2 == 0), what + "PF");
                // Undefined in the manuals; measured on the 8088, 80286 and 80386EX.
                bool topBefore = al >= 0x80;
                bool topAfter = expected.al >= 0x80;
                Assert.That(cpu.Registers.OF, Is.EqualTo(subtract ? topBefore && !topAfter : !topBefore && topAfter), what + "OF");
            }
        }

        // Three cases as the chips gave them (SingleStepTests/80286 and 80386, file 2F): AL = 9Ah
        // gives 34h with CF, where the 286, 386 and i486 manuals' own text gives 94h without.
        [TestCase(0x9A, false, 0x34, true)]
        [TestCase(0x9A, true, 0x34, true)]
        [TestCase(0x03, true, 0xFD, true)]
        public void Das_AsMeasuredOn80286And80386(int al, bool af, int expectedAl, bool expectedCf)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80286);
            cpu.Reset();
            bus.Memory[CodeBase] = 0x2F;
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0;
            cpu.Registers.AL = (byte)al;
            cpu.Registers.AF = af;
            cpu.Registers.CF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo((byte)expectedAl));
            Assert.That(cpu.Registers.CF, Is.EqualTo(expectedCf));
        }
    }
}
