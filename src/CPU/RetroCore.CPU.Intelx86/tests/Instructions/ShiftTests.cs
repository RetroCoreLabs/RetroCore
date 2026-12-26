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
    /// Group-2 shift / rotate tests — ROL, ROR, RCL, RCR, SHL, SHR, SAR
    /// across both byte (<c>0xD0/0xD2</c>) and word (<c>0xD1/0xD3</c>) forms,
    /// with count=1 (immediate-1 encoding) and count from CL (8086 quirk: CL
    /// is NOT masked to 5 bits).
    /// </summary>
    [TestFixture]
    public class ShiftTests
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

        // ── ROL ──────────────────────────────────────────────────────────

        [Test]
        public void OpD0_RolByte_By1()
        {
            // ROL BL, 1 — opcode 0xD0, ModR/M=0xC3 (reg=0 ROL, rm=BL).
            // 0x81 ROL 1 → 0x03; CF = bit0 of result = 1.
            var (cpu, _) = MakeCpu(0xD0, 0xC3);
            cpu.Registers.BL = 0x81;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x03));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        [Test]
        public void OpD2_RolByte_ByCl_CountZero_PreservesFlags()
        {
            // ROL BL, CL with CL=0 — 8086 silicon: count=0 leaves flags unchanged.
            var (cpu, _) = MakeCpu(0xD2, 0xC3);
            cpu.Registers.BL = 0x81;
            cpu.Registers.CL = 0x00;
            cpu.Registers.CF = true;        // sentinel — must survive.
            cpu.Registers.OF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x81));
            Assert.That(cpu.Registers.CF, Is.True, "Count=0 must not touch CF.");
            Assert.That(cpu.Registers.OF, Is.True, "Count=0 must not touch OF.");
        }

        [Test]
        public void OpD1_RolWord_By1()
        {
            // ROL BX, 1 — 0xD1 ModR/M=0xC3.
            var (cpu, _) = MakeCpu(0xD1, 0xC3);
            cpu.Registers.BX = 0x8001;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x0003));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        // ── ROR ──────────────────────────────────────────────────────────

        [Test]
        public void OpD0_RorByte_By1()
        {
            // ROR BL, 1 — 0xD0 ModR/M=0xCB (reg=1 ROR).
            // 0x01 ROR 1 → 0x80; CF=1 (bit shifted out of LSB lands at MSB).
            var (cpu, _) = MakeCpu(0xD0, 0xCB);
            cpu.Registers.BL = 0x01;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x80));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        // ── RCL — 9-bit / 17-bit rotation through carry ──────────────────

        [Test]
        public void OpD0_RclByte_By1_IncludesCarry()
        {
            // RCL BL, 1 — 0xD0 ModR/M=0xD3 (reg=2 RCL).
            // BL=0x80, CF=1 → new BL = (0x80 << 1) | 1 = 0x01, new CF=1 (old bit7).
            var (cpu, _) = MakeCpu(0xD0, 0xD3);
            cpu.Registers.BL = 0x80;
            cpu.Registers.CF = true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x01));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        [Test]
        public void OpD2_RclByte_By9_FullCycle_NoChange()
        {
            // RCL BL, CL with CL=9 — full 9-bit cycle (8 data + 1 carry) → identity.
            var (cpu, _) = MakeCpu(0xD2, 0xD3);
            cpu.Registers.BL = 0xA5;
            cpu.Registers.CL = 9;
            cpu.Registers.CF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0xA5));
            Assert.That(cpu.Registers.CF, Is.False);
        }

        // ── RCR ──────────────────────────────────────────────────────────

        [Test]
        public void OpD0_RcrByte_By1()
        {
            // RCR BL, 1 — 0xD0 ModR/M=0xDB (reg=3 RCR).
            // BL=0x01, CF=0 → CF = bit0 of original = 1; new BL = (0x01 >> 1) | (oldCF<<7) = 0x00.
            var (cpu, _) = MakeCpu(0xD0, 0xDB);
            cpu.Registers.BL = 0x01;
            cpu.Registers.CF = false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x00));
            Assert.That(cpu.Registers.CF, Is.True);
        }

        // ── SHL / SAL ────────────────────────────────────────────────────

        [Test]
        public void OpD0_ShlByte_By1_ProducesCarry()
        {
            // SHL BL, 1 — 0xD0 ModR/M=0xE3 (reg=4 SHL).
            // 0x81 << 1 = 0x02, CF=1, OF = msb-of-result XOR CF = 0 XOR 1 = 1.
            var (cpu, _) = MakeCpu(0xD0, 0xE3);
            cpu.Registers.BL = 0x81;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x02));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.OF, Is.True);
        }

        [Test]
        public void OpD2_ShlByte_LargeCl_NotMasked_AllZero()
        {
            // SHL BL, CL with CL=8 — full byte shifts out → 0, CF = original bit0 (last bit out).
            // 8086 quirk: CL is NOT masked — count truly is 8.
            var (cpu, _) = MakeCpu(0xD2, 0xE3);
            cpu.Registers.BL = 0xFF;
            cpu.Registers.CL = 8;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x00));
            Assert.That(cpu.Registers.CF, Is.True, "Last bit shifted out from MSB = original bit0.");
        }

        [Test]
        public void OpD2_ShlByte_CountAboveWidth_ClearsCarry()
        {
            // SHL BL, CL with CL=9 — beyond byte width; result 0, CF=0 (everything shifted out).
            var (cpu, _) = MakeCpu(0xD2, 0xE3);
            cpu.Registers.BL = 0xFF;
            cpu.Registers.CL = 9;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x00));
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void OpD1_ShlWord_By1()
        {
            // SHL BX, 1 — 0xD1 ModR/M=0xE3.
            var (cpu, _) = MakeCpu(0xD1, 0xE3);
            cpu.Registers.BX = 0x4000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x8000));
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.OF, Is.True, "Sign flipped 0→1 → overflow.");
        }

        // ── SHR ──────────────────────────────────────────────────────────

        [Test]
        public void OpD0_ShrByte_By1()
        {
            // SHR BL, 1 — 0xD0 ModR/M=0xEB (reg=5 SHR). 0x81 >> 1 = 0x40, CF=1.
            var (cpu, _) = MakeCpu(0xD0, 0xEB);
            cpu.Registers.BL = 0x81;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x40));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.OF, Is.True, "SHR count=1 → OF = MSB of original = 1.");
        }

        [Test]
        public void OpD2_ShrByte_ByCl_Count2_OfCleared()
        {
            // SHR BL, CL with CL=2 — count > 1 → OF = 0 per legacy.
            var (cpu, _) = MakeCpu(0xD2, 0xEB);
            cpu.Registers.BL = 0x80;
            cpu.Registers.CL = 2;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x20));
            Assert.That(cpu.Registers.OF, Is.False);
        }

        // ── SAR ──────────────────────────────────────────────────────────

        [Test]
        public void OpD0_SarByte_PreservesSign()
        {
            // SAR BL, 1 — 0xD0 ModR/M=0xFB (reg=7 SAR). 0x80 sar 1 = 0xC0.
            var (cpu, _) = MakeCpu(0xD0, 0xFB);
            cpu.Registers.BL = 0x80;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0xC0));
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.OF, Is.False, "SAR never sets OF.");
        }

        [Test]
        public void OpD2_SarByte_ByCl_LargeCount_AllSign()
        {
            // SAR BL, CL with CL=15 — all bits become sign bit; CF = sign.
            var (cpu, _) = MakeCpu(0xD2, 0xFB);
            cpu.Registers.BL = 0x80;
            cpu.Registers.CL = 15;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0xFF));
            Assert.That(cpu.Registers.CF, Is.True, "SAR with count >= width: CF = sign bit.");
        }

        [Test]
        public void OpD1_SarWord_PreservesSign()
        {
            // SAR BX, 1 — 0xD1 ModR/M=0xFB.
            var (cpu, _) = MakeCpu(0xD1, 0xFB);
            cpu.Registers.BX = 0x8000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0xC000));
            Assert.That(cpu.Registers.SF, Is.True);
        }

        // ── SETMO (undocumented reg=6) ───────────────────────────────────

        [Test]
        public void OpD0_Setmo_By1_SetsAllOnes()
        {
            // SETMO BL — 0xD0 ModR/M=0xF3 (reg=6).
            var (cpu, _) = MakeCpu(0xD0, 0xF3);
            cpu.Registers.BL = 0x00;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0xFF));
            Assert.That(cpu.Registers.SF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cpu.Registers.OF, Is.False);
        }

        // ── Memory operand smoke ────────────────────────────────────────

        [Test]
        public void OpD0_RolByte_MemoryOperand()
        {
            // ROL byte [BX], 1 — 0xD0 ModR/M=0x07.
            var (cpu, bus) = MakeCpu(0xD0, 0x07);
            cpu.Registers.BX = 0x0100;
            bus.Memory[0x20100] = 0x80;
            cpu.ExecuteOne();
            Assert.That(bus.Memory[0x20100], Is.EqualTo(0x01));
            Assert.That(cpu.Registers.CF, Is.True);
        }
    }
}
