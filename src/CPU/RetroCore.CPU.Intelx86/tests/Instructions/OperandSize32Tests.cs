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
    /// Operand-size-32 (the <c>0x66</c> prefix on 80386+) completeness tests
    /// for the instruction families that previously ignored the prefix and
    /// silently behaved as their 16-bit forms. These lock in the SingleStepTests
    /// 80386 conformance fixes for:
    ///  - segment PUSH/POP (ES/CS/SS/DS/FS/GS) pushing/popping a dword.
    ///  - CWDE / CDQ (the 32-bit forms of CBW / CWD).
    ///  - IN / OUT EAX (32-bit port access).
    ///  - XCHG r/m32, r32 (full 32-bit exchange).
    ///  - POP r/m32 (dword pop).
    ///  - INSD / OUTSD element width (dword + index step of 4).
    /// </summary>
    /// <remarks>
    /// Each test feeds the real <c>0x66</c> prefix byte ahead of the opcode so
    /// the prefix loop sets the 32-bit operand size exactly as it does in the
    /// corpus. The CPU is constructed at <see cref="CpuLevel.Intel80386"/> —
    /// on 8086..80286 the <c>0x66</c> byte is not an operand-size prefix.
    /// </remarks>
    [TestFixture]
    public class OperandSize32Tests
    {
        private const int CodeBase = 0x10000; // CS=0x1000 << 4 + IP=0.

        /// <summary>Build a 80386-level CPU + bus with code at CS:IP and known segments.</summary>
        private static (Cpu8086 cpu, TestBus bus) MakeCpu(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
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

        // ── Segment PUSH/POP op32 — decrement/increment ESP by 4 ─────────

        [Test]
        public void Op66_06_PushEs_Op32_DecrementsEspBy4()
        {
            // 66 06 — PUSH ES with a 32-bit operand size.
            var (cpu, bus) = MakeCpu(0x66, 0x06);
            cpu.Registers.ESP = 0x00000100;
            cpu.Registers.ES = 0xABCD;
            cpu.ExecuteOne();

            // ESP drops by 4 (a dword push), and the selector lands in the low
            // word with a zero high word at SS:ESP.
            Assert.That(cpu.Registers.ESP, Is.EqualTo(0x000000FCu));
            uint linear = (0x3000u << 4) + 0xFC;
            Assert.That(bus.Memory[linear] | (bus.Memory[linear + 1] << 8), Is.EqualTo(0xABCD));
            Assert.That(bus.Memory[linear + 2] | (bus.Memory[linear + 3] << 8), Is.EqualTo(0x0000));
        }

        [Test]
        public void Op66_1F_PopDs_Op32_IncrementsEspBy4()
        {
            // 66 1F — POP DS with a 32-bit operand size: pops a dword, keeps the
            // low selector word, advances ESP by 4.
            var (cpu, bus) = MakeCpu(0x66, 0x1F);
            cpu.Registers.ESP = 0x00000100;
            uint linear = (0x3000u << 4) + 0x100;
            bus.Memory[linear] = 0x34;       // selector low
            bus.Memory[linear + 1] = 0x12;   // selector high
            bus.Memory[linear + 2] = 0xFF;   // discarded high word
            bus.Memory[linear + 3] = 0xFF;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.ESP, Is.EqualTo(0x00000104u));
            Assert.That(cpu.Registers.DS, Is.EqualTo(0x1234));
        }

        // ── CWDE / CDQ ────────────────────────────────────────────────────

        [Test]
        public void Op66_98_Cwde_SignExtendsAxIntoEax()
        {
            // 66 98 — CWDE: AX=0x8001 (negative) sign-extends into EAX.
            var (cpu, _) = MakeCpu(0x66, 0x98);
            cpu.Registers.EAX = 0x12348001;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0xFFFF8001u));
        }

        [Test]
        public void Op66_99_Cdq_SignExtendsEaxIntoEdx()
        {
            // 66 99 — CDQ: EAX negative → EDX = 0xFFFFFFFF.
            var (cpu, _) = MakeCpu(0x66, 0x99);
            cpu.Registers.EAX = 0x80000000;
            cpu.Registers.EDX = 0x55555555;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EDX, Is.EqualTo(0xFFFFFFFFu));

            // Positive EAX → EDX cleared.
            var (cpu2, _) = MakeCpu(0x66, 0x99);
            cpu2.Registers.EAX = 0x00000001;
            cpu2.Registers.EDX = 0x55555555;
            cpu2.ExecuteOne();
            Assert.That(cpu2.Registers.EDX, Is.EqualTo(0x00000000u));
        }

        // ── IN / OUT EAX (dword port access) ─────────────────────────────

        [Test]
        public void Op66_ED_InEax_ReadsDwordPort()
        {
            // 66 ED — IN EAX, DX. An unmapped port returns 0xFFFF per word, so a
            // dword read of an unmapped port yields 0xFFFFFFFF (corpus model).
            var (cpu, _) = MakeCpu(0x66, 0xED);
            cpu.Registers.DX = 0x00FF;
            cpu.Registers.EAX = 0x11223344;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0xFFFFFFFFu));
        }

        // ── XCHG r/m32, r32 (full 32-bit exchange) ───────────────────────

        [Test]
        public void Op66_87_Xchg_ExchangesFull32Bits()
        {
            // 66 87 C1 — XCHG ECX, EAX (ModR/M C1: mod=11 reg=EAX rm=ECX).
            var (cpu, _) = MakeCpu(0x66, 0x87, 0xC1);
            cpu.Registers.EAX = 0xAABBCCDD;
            cpu.Registers.ECX = 0x11223344;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x11223344u));
            Assert.That(cpu.Registers.ECX, Is.EqualTo(0xAABBCCDDu));
        }

        // ── POP r/m32 ────────────────────────────────────────────────────

        [Test]
        public void Op66_8F_PopRm32_PopsDwordIntoRegister()
        {
            // 66 8F C1 — POP ECX (Group 1A reg=0, rm=ECX).
            var (cpu, bus) = MakeCpu(0x66, 0x8F, 0xC1);
            cpu.Registers.ESP = 0x00000100;
            uint linear = (0x3000u << 4) + 0x100;
            bus.Memory[linear] = 0x78;
            bus.Memory[linear + 1] = 0x56;
            bus.Memory[linear + 2] = 0x34;
            bus.Memory[linear + 3] = 0x12;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.ECX, Is.EqualTo(0x12345678u));
            Assert.That(cpu.Registers.ESP, Is.EqualTo(0x00000104u));
        }

        // ── INSD element width (dword + index step of 4) ─────────────────

        [Test]
        public void Op66_6D_Insd_AdvancesDiBy4()
        {
            // 66 6D — INSD: ES:[DI] ← dword from port DX, DI += 4 (DF=0).
            var (cpu, _) = MakeCpu(0x66, 0x6D);
            cpu.Registers.DX = 0x00FF; // unmapped → 0xFFFFFFFF
            cpu.Registers.DI = 0x0200;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.DI, Is.EqualTo(0x0204));
        }

        // ── XCHG EAX, r32 (single-byte 0x91..0x97) op32 ──────────────────

        [Test]
        public void Op66_91_XchgEaxEcx_Op32_SwapsFull32Bits()
        {
            // 66 91 — XCHG EAX, ECX with a 32-bit operand size.
            var (cpu, _) = MakeCpu(0x66, 0x91);
            cpu.Registers.EAX = 0x11223344;
            cpu.Registers.ECX = 0xAABBCCDD;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0xAABBCCDDu));
            Assert.That(cpu.Registers.ECX, Is.EqualTo(0x11223344u));
        }

        // ── MOV r32, Sreg (0x8C) op32 — selector zero-extended ───────────

        [Test]
        public void Op66_8C_MovReg32Sreg_ZeroExtendsSelector()
        {
            // 66 8C C3 — MOV EBX, ES (mod=11 reg=0=ES rm=3=EBX). The 16-bit
            // selector is zero-extended; the upper half of EBX is cleared.
            var (cpu, _) = MakeCpu(0x66, 0x8C, 0xC3);
            cpu.Registers.EBX = 0x1934AAAA;
            cpu.Registers.ES = 0x009F;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EBX, Is.EqualTo(0x0000009Fu));
        }

        // ── MOV EAX, moffs (0xA1) op32 ───────────────────────────────────

        [Test]
        public void Op66_A1_MovEaxMoffs_Op32_ReadsDword()
        {
            // 66 A1 <off16> — MOV EAX, [DS:off16] reading a dword.
            var (cpu, bus) = MakeCpu(0x66, 0xA1, 0x00, 0x02);
            uint linear = (0x2000u << 4) + 0x0200;
            bus.Memory[linear] = 0x78;
            bus.Memory[linear + 1] = 0x56;
            bus.Memory[linear + 2] = 0x34;
            bus.Memory[linear + 3] = 0x12;
            cpu.Registers.EAX = 0xFFFFFFFF;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x12345678u));
        }

        // ── MOV AL, moffs32 (0xA0) addr32 — 32-bit offset ────────────────

        [Test]
        public void Op67_A0_MovAlMoffs32_Addr32_Uses32BitOffset()
        {
            // 67 A0 <off32> — MOV AL, [DS:off32]. The displacement is a full
            // 32-bit offset (4 bytes) under the 0x67 address-size prefix. The
            // offset stays within the 64K real-mode segment limit (0x00008000).
            var (cpu, bus) = MakeCpu(0x67, 0xA0, 0x00, 0x80, 0x00, 0x00);
            uint linear = (0x2000u << 4) + 0x00008000;
            bus.Memory[linear] = 0xE1;
            cpu.Registers.EAX = 0x047ED600;
            cpu.ExecuteOne();
            Assert.That((byte)cpu.Registers.AL, Is.EqualTo(0xE1));
        }
    }
}
