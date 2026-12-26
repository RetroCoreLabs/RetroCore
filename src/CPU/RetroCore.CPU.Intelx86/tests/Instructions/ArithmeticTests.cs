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
    /// Arithmetic-family instruction tests — ADD, ADC, SUB, SBB, CMP,
    /// INC, DEC, NEG, plus the Group-1 (<c>0x80..0x83</c>) and Group-4/5
    /// (<c>0xFE</c>/<c>0xFF</c>) sub-dispatch entry points landed in Phase 3.
    /// Each test follows the three-step setup / execute / assert pattern.
    /// </summary>
    [TestFixture]
    public class ArithmeticTests
    {
        private const int CodeBase = 0x10000;

        /// <summary>Build a CPU + bus pair with the bytes pre-loaded at CS:IP and SS/DS/ES wired to known segment values.</summary>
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

        // ── ADD ──────────────────────────────────────────────────────────

        [Test]
        public void Op00_AddByte_RegisterDirect_SetsFlags()
        {
            // ADD BL, AL — 0x00 ModR/M=0xC3 (reg=AL, rm=BL). BL = 0x10 + 0x05 = 0x15.
            var (cpu, _) = MakeCpu(0x00, 0xC3);
            cpu.Registers.AL = 0x05;
            cpu.Registers.BL = 0x10;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.BL, Is.EqualTo(0x15));
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.ZF, Is.False);
            Assert.That(cpu.Registers.SF, Is.False);
            Assert.That(cpu.Registers.OF, Is.False);
        }

        [Test]
        public void Op00_AddByte_CarryAndZero()
        {
            // ADD BL, AL — 0xFF + 0x01 = 0x100 → BL=0, CF=1, ZF=1, AF=1 (carry from bit 3).
            var (cpu, _) = MakeCpu(0x00, 0xC3);
            cpu.Registers.AL = 0x01;
            cpu.Registers.BL = 0xFF;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.BL, Is.EqualTo(0x00));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.AF, Is.True);
        }

        [Test]
        public void Op00_AddByte_SignedOverflow()
        {
            // ADD BL, AL — 0x7F + 0x01 = 0x80. OF=1 (positive → negative).
            var (cpu, _) = MakeCpu(0x00, 0xC3);
            cpu.Registers.AL = 0x01;
            cpu.Registers.BL = 0x7F;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.BL, Is.EqualTo(0x80));
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.OF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void Op01_AddWord_RegisterDirect()
        {
            // ADD BX, AX — 0x01 ModR/M=0xC3 (reg=AX, rm=BX).
            var (cpu, _) = MakeCpu(0x01, 0xC3);
            cpu.Registers.AX = 0x1234;
            cpu.Registers.BX = 0x0100;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1334));
        }

        [Test]
        public void Op03_AddWord_FromMemory()
        {
            // ADD AX, [BX] — 0x03 ModR/M=0x07.
            var (cpu, bus) = MakeCpu(0x03, 0x07);
            cpu.Registers.AX = 0x0100;
            cpu.Registers.BX = 0x0010;
            bus.Memory[0x20010] = 0x34;
            bus.Memory[0x20011] = 0x12;       // little-endian → 0x1234
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1334));
        }

        [Test]
        public void Op04_AddAlImm()
        {
            var (cpu, _) = MakeCpu(0x04, 0x10);
            cpu.Registers.AL = 0x05;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x15));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002));
        }

        [Test]
        public void Op05_AddAxImm()
        {
            var (cpu, _) = MakeCpu(0x05, 0x34, 0x12);
            cpu.Registers.AX = 0x0100;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1334));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0003));
        }

        // ── ADC ──────────────────────────────────────────────────────────

        [Test]
        public void Op10_AdcByte_UsesCarryIn()
        {
            // ADC BL, AL with CF=1 → BL=0x10+0x05+1=0x16.
            var (cpu, _) = MakeCpu(0x10, 0xC3);
            cpu.Registers.AL = 0x05;
            cpu.Registers.BL = 0x10;
            cpu.Registers.CF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x16));
        }

        [Test]
        public void Op14_AdcAlImm_NoCarryIn()
        {
            var (cpu, _) = MakeCpu(0x14, 0x10);
            cpu.Registers.AL = 0x05;
            cpu.Registers.CF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x15));
        }

        // ── SUB ──────────────────────────────────────────────────────────

        [Test]
        public void Op28_SubByte_RegisterDirect()
        {
            // SUB BL, AL — 0x10 - 0x05 = 0x0B.
            var (cpu, _) = MakeCpu(0x28, 0xC3);
            cpu.Registers.AL = 0x05;
            cpu.Registers.BL = 0x10;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x0B));
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.ZF, Is.False);
        }

        [Test]
        public void Op28_SubByte_Borrow()
        {
            // SUB BL, AL — 0x00 - 0x01 = 0xFF, CF=1, SF=1.
            var (cpu, _) = MakeCpu(0x28, 0xC3);
            cpu.Registers.AL = 0x01;
            cpu.Registers.BL = 0x00;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0xFF));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.AF, Is.True);
        }

        [Test]
        public void Op28_SubByte_Zero()
        {
            var (cpu, _) = MakeCpu(0x28, 0xC3);
            cpu.Registers.AL = 0x55;
            cpu.Registers.BL = 0x55;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x00));
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void Op2D_SubAxImm()
        {
            var (cpu, _) = MakeCpu(0x2D, 0x34, 0x12);
            cpu.Registers.AX = 0x1334;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x0100));
        }

        // ── SBB ──────────────────────────────────────────────────────────

        [Test]
        public void Op18_SbbByte_UsesBorrowIn()
        {
            // SBB BL, AL with CF=1 → 0x10 - 0x05 - 1 = 0x0A.
            var (cpu, _) = MakeCpu(0x18, 0xC3);
            cpu.Registers.AL = 0x05;
            cpu.Registers.BL = 0x10;
            cpu.Registers.CF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x0A));
        }

        // ── CMP — flags only, no writeback ──────────────────────────────

        [Test]
        public void Op38_CmpByte_DoesNotWriteback()
        {
            // CMP BL, AL — destination unchanged; flags reflect 0x10 - 0x05.
            var (cpu, _) = MakeCpu(0x38, 0xC3);
            cpu.Registers.AL = 0x05;
            cpu.Registers.BL = 0x10;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x10), "CMP must not modify the destination.");
            Assert.That(cpu.Registers.ZF, Is.False);
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.SF, Is.False);
        }

        [Test]
        public void Op3D_CmpAxImm_EqualSetsZf()
        {
            var (cpu, _) = MakeCpu(0x3D, 0x34, 0x12);
            cpu.Registers.AX = 0x1234;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1234));
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        // ── INC r16 — CF unchanged ──────────────────────────────────────

        [TestCase((byte)0x40)] // AX
        [TestCase((byte)0x41)] // CX
        [TestCase((byte)0x42)] // DX
        [TestCase((byte)0x43)] // BX
        [TestCase((byte)0x44)] // SP
        [TestCase((byte)0x45)] // BP
        [TestCase((byte)0x46)] // SI
        [TestCase((byte)0x47)] // DI
        public void Op40_IncReg16_Increments(byte opcode)
        {
            var (cpu, _) = MakeCpu(opcode);
            // Pre-set CF so we can verify it survives the INC.
            cpu.Registers.CF = true;
            int regIndex = opcode & 0x07;
            // Pre-load destination = 0x0010 so result = 0x0011.
            switch (regIndex)
            {
                case 0: cpu.Registers.AX = 0x0010; break;
                case 1: cpu.Registers.CX = 0x0010; break;
                case 2: cpu.Registers.DX = 0x0010; break;
                case 3: cpu.Registers.BX = 0x0010; break;
                case 4: cpu.Registers.SP = 0x0010; break;
                case 5: cpu.Registers.BP = 0x0010; break;
                case 6: cpu.Registers.SI = 0x0010; break;
                case 7: cpu.Registers.DI = 0x0010; break;
            }
            cpu.ExecuteOne();
            ushort actual = regIndex switch
            {
                0 => cpu.Registers.AX,
                1 => cpu.Registers.CX,
                2 => cpu.Registers.DX,
                3 => cpu.Registers.BX,
                4 => cpu.Registers.SP,
                5 => cpu.Registers.BP,
                6 => cpu.Registers.SI,
                _ => cpu.Registers.DI,
            };
            Assert.That(actual, Is.EqualTo(0x0011));
            Assert.That(cpu.Registers.CF, Is.True, "INC must not modify CF (8086 quirk).");
        }

        [Test]
        public void Op40_IncAx_Overflow_FromMaxPositive()
        {
            // AX=0x7FFF → 0x8000: OF=1, SF=1, AF=1 (low nibble was 0xF).
            var (cpu, _) = MakeCpu(0x40);
            cpu.Registers.AX = 0x7FFF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x8000));
            Assert.That(cpu.Registers.OF, Is.True);
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.AF, Is.True);
        }

        // ── DEC r16 — CF unchanged ──────────────────────────────────────

        [Test]
        public void Op48_DecCx_CfPreserved()
        {
            // DEC CX — 0x0001 → 0x0000, ZF=1, CF preserved.
            var (cpu, _) = MakeCpu(0x49);
            cpu.Registers.CX = 0x0001;
            cpu.Registers.CF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.CX, Is.EqualTo(0x0000));
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.CF, Is.True, "DEC must not modify CF (8086 quirk).");
        }

        [Test]
        public void Op48_DecAx_Underflow()
        {
            // DEC AX — 0x0000 → 0xFFFF, SF=1, no OF.
            var (cpu, _) = MakeCpu(0x48);
            cpu.Registers.AX = 0x0000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xFFFF));
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.OF, Is.False);
        }

        // ── Group 1 — sub-dispatch via ModR/M reg field ─────────────────

        [Test]
        public void Op80_Group1_AddSubOp()
        {
            // ADD BL, 0x10 — opcode 0x80, ModR/M = 0xC3 (reg=0 ADD, rm=BL), imm=0x10.
            var (cpu, _) = MakeCpu(0x80, 0xC3, 0x10);
            cpu.Registers.BL = 0x05;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x15));
        }

        [Test]
        public void Op80_Group1_SubSubOp()
        {
            // SUB BL, 0x05 — opcode 0x80, ModR/M = 0xEB (reg=5 SUB, rm=BL).
            var (cpu, _) = MakeCpu(0x80, 0xEB, 0x05);
            cpu.Registers.BL = 0x10;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x0B));
        }

        [Test]
        public void Op80_Group1_CmpSubOp_DoesNotWriteback()
        {
            // CMP BL, 0x10 — opcode 0x80, ModR/M = 0xFB (reg=7 CMP, rm=BL).
            var (cpu, _) = MakeCpu(0x80, 0xFB, 0x10);
            cpu.Registers.BL = 0x10;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x10), "CMP discards result.");
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void Op83_Group1_SignExtendsImm8ToWord()
        {
            // ADD AX, 0xFFFF (sign-extended from imm8 = 0xFF) — opcode 0x83 reg=0 rm=000(AX).
            var (cpu, _) = MakeCpu(0x83, 0xC0, 0xFF);
            cpu.Registers.AX = 0x0010;
            cpu.ExecuteOne();
            // 0x0010 + 0xFFFF = 0x0F (with CF=1).
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x000F));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        // ── Group 4 (0xFE) — INC/DEC r/m8 ──────────────────────────────

        [Test]
        public void OpFE_Group4_IncByteMemory()
        {
            // INC byte [BX] — opcode 0xFE, ModR/M = 0x07 (reg=0 INC, rm=111 [BX]).
            var (cpu, bus) = MakeCpu(0xFE, 0x07);
            cpu.Registers.BX = 0x0100;
            bus.Memory[0x20100] = 0x10;
            cpu.ExecuteOne();
            Assert.That(bus.Memory[0x20100], Is.EqualTo(0x11));
        }

        [Test]
        public void OpFE_Group4_DecByteRegister()
        {
            // DEC BL — opcode 0xFE, ModR/M = 0xCB (mod=11 reg=1 DEC rm=BL).
            var (cpu, _) = MakeCpu(0xFE, 0xCB);
            cpu.Registers.BL = 0x10;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x0F));
        }

        // ── Group 5 (0xFF) — INC/DEC r/m16 ──────────────────────────────

        [Test]
        public void OpFF_Group5_IncWordMemory()
        {
            // INC word [BX] — opcode 0xFF, ModR/M = 0x07.
            var (cpu, bus) = MakeCpu(0xFF, 0x07);
            cpu.Registers.BX = 0x0100;
            bus.Memory[0x20100] = 0xFE;
            bus.Memory[0x20101] = 0xFF;       // = 0xFFFE
            cpu.ExecuteOne();
            Assert.That(bus.Memory[0x20100], Is.EqualTo(0xFF));
            Assert.That(bus.Memory[0x20101], Is.EqualTo(0xFF));   // 0xFFFF
        }

        [Test]
        public void OpFF_Group5_DecWordRegister()
        {
            // DEC BX — opcode 0xFF, ModR/M = 0xCB (mod=11 reg=1 rm=BX).
            var (cpu, _) = MakeCpu(0xFF, 0xCB);
            cpu.Registers.BX = 0x0100;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x00FF));
        }

        // ── NEG (Group 3 reg=3) — wired in InstructionsLogical.cs ──────

        [Test]
        public void OpF6_NegByte_Positive()
        {
            // NEG BL — opcode 0xF6, ModR/M = 0xDB (reg=3 NEG, rm=BL).
            var (cpu, _) = MakeCpu(0xF6, 0xDB);
            cpu.Registers.BL = 0x05;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0xFB), "two's complement of 5.");
            Assert.That(cpu.Registers.CF, Is.True, "NEG of non-zero sets CF.");
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.OF, Is.False);
        }

        [Test]
        public void OpF6_NegByte_Zero()
        {
            var (cpu, _) = MakeCpu(0xF6, 0xDB);
            cpu.Registers.BL = 0x00;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x00));
            Assert.That(cpu.Registers.CF, Is.False, "NEG of zero clears CF.");
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void OpF6_NegByte_MostNegative_SetsOverflow()
        {
            // NEG 0x80 → 0x80 (still 0x80, the value is its own negation in 2's complement).
            var (cpu, _) = MakeCpu(0xF6, 0xDB);
            cpu.Registers.BL = 0x80;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x80));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.OF, Is.True, "0x80 byte → overflow on NEG.");
        }

        [Test]
        public void OpF7_NegWord_MostNegative()
        {
            var (cpu, _) = MakeCpu(0xF7, 0xDB);   // NEG BX
            cpu.Registers.BX = 0x8000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x8000));
            Assert.That(cpu.Registers.OF, Is.True);
        }
    }
}
