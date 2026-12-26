//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>MUL / IMUL / DIV / IDIV tests — byte + word forms via Group 3 reg=4..7.</summary>
    [TestFixture]
    public class MulDivTests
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

        // ── MUL ──────────────────────────────────────────────────────────

        [Test]
        public void OpF6_MulByte_SmallResult_ClearsCfOf()
        {
            // MUL BL — opcode 0xF6, ModR/M=0xE3 (reg=4 MUL, rm=BL).
            // AL=5, BL=4 → AX=20, upper half = 0 → CF=0, OF=0.
            var (cpu, _) = MakeCpu(0xF6, 0xE3);
            cpu.Registers.AL = 5;
            cpu.Registers.BL = 4;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(20));
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.OF, Is.False);
        }

        [Test]
        public void OpF6_MulByte_LargeResult_SetsCfOf()
        {
            var (cpu, _) = MakeCpu(0xF6, 0xE3);
            cpu.Registers.AL = 0x80;
            cpu.Registers.BL = 0x02;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x0100));
            Assert.That(cpu.Registers.CF, Is.True, "Upper half non-zero → CF=1.");
            Assert.That(cpu.Registers.OF, Is.True);
        }

        [Test]
        public void OpF7_MulWord_LargeResult()
        {
            // MUL BX — 0xF7 ModR/M=0xE3.
            var (cpu, _) = MakeCpu(0xF7, 0xE3);
            cpu.Registers.AX = 0x1000;
            cpu.Registers.BX = 0x0010;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x0000));
            Assert.That(cpu.Registers.DX, Is.EqualTo(0x0001));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        // ── IMUL ────────────────────────────────────────────────────────

        [Test]
        public void OpF6_ImulByte_NegativeOperand()
        {
            // IMUL BL — 0xF6 ModR/M=0xEB (reg=5 IMUL, rm=BL).
            // AL=-1 (0xFF), BL=2 → result = -2 (0xFFFE).
            var (cpu, _) = MakeCpu(0xF6, 0xEB);
            cpu.Registers.AL = 0xFF;
            cpu.Registers.BL = 0x02;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xFFFE));
            Assert.That(cpu.Registers.CF, Is.False, "AH is sign-extension of AL → no overflow.");
            Assert.That(cpu.Registers.OF, Is.False);
        }

        [Test]
        public void OpF6_ImulByte_OverflowsBeyondSignByte()
        {
            // IMUL BL with AL=64, BL=4 → 256 (0x0100). AH=0x01, AL=0x00.
            // AL signed = 0 → expected AH = 0; actual AH = 1 → overflow.
            var (cpu, _) = MakeCpu(0xF6, 0xEB);
            cpu.Registers.AL = 64;
            cpu.Registers.BL = 4;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x0100));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.OF, Is.True);
        }

        // ── DIV ──────────────────────────────────────────────────────────

        [Test]
        public void OpF6_DivByte_BasicQuotientAndRemainder()
        {
            // DIV BL — 0xF6 ModR/M=0xF3 (reg=6 DIV, rm=BL).
            var (cpu, _) = MakeCpu(0xF6, 0xF3);
            cpu.Registers.AX = 100;
            cpu.Registers.BL = 7;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(14), "100/7 = 14.");
            Assert.That(cpu.Registers.AH, Is.EqualTo(2), "100%7 = 2.");
        }

        [Test]
        public void OpF6_DivByte_DivideByZero_RaisesInt0()
        {
            // DIV BL with BL=0 — raises INT 0. Pre-seed IVT[0] so we can detect entry.
            var (cpu, bus) = MakeCpu(0xF6, 0xF3);
            cpu.Registers.AX = 100;
            cpu.Registers.BL = 0;
            bus.Memory[0] = 0x00;
            bus.Memory[1] = 0x10;
            bus.Memory[2] = 0x00;
            bus.Memory[3] = 0x80;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x1000));
            Assert.That(cpu.Registers.CS, Is.EqualTo(0x8000));
        }

        [Test]
        public void OpF6_DivByte_QuotientOverflow_RaisesInt0()
        {
            // DIV BL with AX=0x8000, BL=1 → quotient 0x8000 > 0xFF → fault.
            var (cpu, bus) = MakeCpu(0xF6, 0xF3);
            cpu.Registers.AX = 0x8000;
            cpu.Registers.BL = 0x01;
            bus.Memory[0] = 0x00;
            bus.Memory[1] = 0x10;
            bus.Memory[2] = 0x00;
            bus.Memory[3] = 0x80;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x1000));
        }

        [Test]
        public void OpF7_DivWord_BasicQuotientAndRemainder()
        {
            // DIV BX — 0xF7 ModR/M=0xF3.
            var (cpu, _) = MakeCpu(0xF7, 0xF3);
            cpu.Registers.DX = 0x0001;
            cpu.Registers.AX = 0x0000;       // dividend = 0x10000 = 65536.
            cpu.Registers.BX = 0x0010;       // 65536 / 16 = 4096.
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1000));
            Assert.That(cpu.Registers.DX, Is.EqualTo(0x0000));
        }

        // ── IDIV ─────────────────────────────────────────────────────────

        [Test]
        public void OpF6_IdivByte_NegativeDividend()
        {
            // IDIV BL — 0xF6 ModR/M=0xFB (reg=7 IDIV, rm=BL).
            // AX = -100 (0xFF9C), BL = 7 → -100/7 = -14 (0xF2), remainder -2 (0xFE).
            var (cpu, _) = MakeCpu(0xF6, 0xFB);
            cpu.Registers.AX = unchecked((ushort)-100);
            cpu.Registers.BL = 7;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(unchecked((byte)-14)));
            Assert.That(cpu.Registers.AH, Is.EqualTo(unchecked((byte)-2)));
        }

        [Test]
        public void OpF7_IdivWord_NegativeResult()
        {
            // IDIV BX — DX:AX = -1000, BX = 10 → quotient -100, remainder 0.
            var (cpu, _) = MakeCpu(0xF7, 0xFB);
            int dividend = -1000;
            cpu.Registers.DX = (ushort)((uint)dividend >> 16);
            cpu.Registers.AX = (ushort)(dividend & 0xFFFF);
            cpu.Registers.BX = 10;
            cpu.ExecuteOne();
            Assert.That((short)cpu.Registers.AX, Is.EqualTo(-100));
            Assert.That(cpu.Registers.DX, Is.EqualTo(0));
        }

        [Test]
        public void OpF6_IdivByte_DivideByZero_RaisesInt0()
        {
            var (cpu, bus) = MakeCpu(0xF6, 0xFB);
            cpu.Registers.AX = 100;
            cpu.Registers.BL = 0;
            bus.Memory[0] = 0x42;
            bus.Memory[1] = 0x00;
            bus.Memory[2] = 0x00;
            bus.Memory[3] = 0x80;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0042));
        }
    }
}
