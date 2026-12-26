//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>Miscellaneous opcode tests — XCHG, XLAT, LEA, LDS, LES, CBW, CWD, WAIT, ESC.</summary>
    [TestFixture]
    public class MiscTests
    {
        private const int CodeBase = 0x10000;
        private const int DsBase = 0x20000;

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
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── XCHG ────────────────────────────────────────────────────────

        [Test]
        public void Op86_XchgByte_Registers()
        {
            // XCHG BL, AL — opcode 0x86, ModR/M=0xC3 (reg=AL, rm=BL).
            var (cpu, _) = MakeCpu(0x86, 0xC3);
            cpu.Registers.AL = 0x11;
            cpu.Registers.BL = 0x22;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x22));
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x11));
        }

        [Test]
        public void Op87_XchgWord_RegisterAndMemory()
        {
            // XCHG [BX], AX — opcode 0x87, ModR/M=0x07 (mod=00 reg=AX rm=[BX]).
            var (cpu, bus) = MakeCpu(0x87, 0x07);
            cpu.Registers.AX = 0xAAAA;
            cpu.Registers.BX = 0x0100;
            bus.Memory[DsBase + 0x0100] = 0x34;
            bus.Memory[DsBase + 0x0101] = 0x12;       // memory = 0x1234
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1234));
            Assert.That(bus.Memory[DsBase + 0x0100], Is.EqualTo(0xAA));
            Assert.That(bus.Memory[DsBase + 0x0101], Is.EqualTo(0xAA));
        }

        [Test]
        public void Op93_XchgAxBx_SwapsRegisters()
        {
            // XCHG AX, BX — opcode 0x93 (low 3 bits = 3 → BX).
            var (cpu, _) = MakeCpu(0x93);
            cpu.Registers.AX = 0x1111;
            cpu.Registers.BX = 0x2222;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x2222));
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1111));
        }

        // ── XLAT ────────────────────────────────────────────────────────

        [Test]
        public void OpD7_Xlat_ReadsDsBxPlusAl()
        {
            // XLAT — AL = DS:[BX + AL].
            var (cpu, bus) = MakeCpu(0xD7);
            cpu.Registers.BX = 0x0100;
            cpu.Registers.AL = 0x05;
            bus.Memory[DsBase + 0x0105] = 0x42;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x42));
        }

        // ── LEA — does NOT dereference ──────────────────────────────────

        [Test]
        public void Op8D_Lea_LoadsEffectiveAddress_NoDereference()
        {
            // LEA AX, [BX + SI + 4] — opcode 0x8D, ModR/M = 0x40 (mod=01 reg=AX rm=000 [BX+SI]) + disp8=0x04.
            // BX=0x100, SI=0x10 → EA = 0x100+0x10+0x04 = 0x114.
            var (cpu, bus) = MakeCpu(0x8D, 0x40, 0x04);
            cpu.Registers.BX = 0x0100;
            cpu.Registers.SI = 0x0010;
            // Pre-populate the memory at that EA with a sentinel — LEA must NOT read it.
            bus.Memory[DsBase + 0x0114] = 0x77;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x0114));
        }

        // ── LDS / LES ───────────────────────────────────────────────────

        [Test]
        public void OpC5_Lds_LoadsRegisterAndDs()
        {
            // LDS BX, [SI] — opcode 0xC5, ModR/M=0x1C (mod=00 reg=BX rm=100 [SI]).
            var (cpu, bus) = MakeCpu(0xC5, 0x1C);
            cpu.Registers.SI = 0x0200;
            bus.Memory[DsBase + 0x0200] = 0x34;
            bus.Memory[DsBase + 0x0201] = 0x12;       // BX = 0x1234
            bus.Memory[DsBase + 0x0202] = 0x00;
            bus.Memory[DsBase + 0x0203] = 0x80;       // new DS = 0x8000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1234));
            Assert.That(cpu.Registers.DS, Is.EqualTo(0x8000));
        }

        [Test]
        public void OpC4_Les_LoadsRegisterAndEs()
        {
            // LES BX, [SI] — opcode 0xC4, ModR/M=0x1C.
            var (cpu, bus) = MakeCpu(0xC4, 0x1C);
            cpu.Registers.SI = 0x0200;
            bus.Memory[DsBase + 0x0200] = 0x78;
            bus.Memory[DsBase + 0x0201] = 0x56;       // BX = 0x5678
            bus.Memory[DsBase + 0x0202] = 0x00;
            bus.Memory[DsBase + 0x0203] = 0x90;       // new ES = 0x9000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0x5678));
            Assert.That(cpu.Registers.ES, Is.EqualTo(0x9000));
        }

        // ── CBW / CWD ───────────────────────────────────────────────────

        [Test]
        public void Op98_Cbw_PositiveAlClearsAh()
        {
            var (cpu, _) = MakeCpu(0x98);
            cpu.Registers.AL = 0x55;
            cpu.Registers.AH = 0xFF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x0055));
        }

        [Test]
        public void Op98_Cbw_NegativeAlSetsAh()
        {
            var (cpu, _) = MakeCpu(0x98);
            cpu.Registers.AL = 0x80;
            cpu.Registers.AH = 0x00;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xFF80));
        }

        [Test]
        public void Op99_Cwd_PositiveAxClearsDx()
        {
            var (cpu, _) = MakeCpu(0x99);
            cpu.Registers.AX = 0x1234;
            cpu.Registers.DX = 0xFFFF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.DX, Is.EqualTo(0x0000));
        }

        [Test]
        public void Op99_Cwd_NegativeAxSetsDx()
        {
            var (cpu, _) = MakeCpu(0x99);
            cpu.Registers.AX = 0x8000;
            cpu.Registers.DX = 0x0000;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.DX, Is.EqualTo(0xFFFF));
        }
    }
}
