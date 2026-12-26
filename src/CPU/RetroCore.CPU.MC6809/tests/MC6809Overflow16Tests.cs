//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests
{
    /// <summary>
    /// Locks in the 16-bit signed-overflow (V) flag for the double-byte
    /// add/subtract/compare instructions (ADDD, SUBD, and CMPD — which shares the
    /// DoCMPW path with CMPX/CMPY/CMPU/CMPS).
    ///
    /// Regression guard: these previously masked bit 7 (`& 0x0080`) or shifted by
    /// 8 (`>> 8`) — an 8-bit-overflow test applied to a 16-bit result — so V was
    /// wrong for a large fraction of operand pairs. That silently broke EVERY
    /// signed 16-bit branch (BGT/BLE/BGE/BLT and their long forms) that follows a
    /// CMPD/CMPX/CMPY/CMPU/CMPS/SUBD, which NitrOS-9 uses pervasively for pointer
    /// and range comparisons. Expected V values below were cross-checked against
    /// the MAME 6809 overflow formula. Correct form is the bit-15 carry-chain
    /// (a^b^result^(result>>1)) & 0x8000, matching the 8-bit handlers.
    /// </summary>
    [TestFixture]
    public class MC6809Overflow16Tests : CpuMC6809TestFixture
    {
        private void SetD(ushort d)
        {
            cpu.Registers.A = (byte)(d >> 8);
            cpu.Registers.B = (byte)(d & 0xFF);
        }

        // ── SUBD #imm (0x83): V on signed 16-bit subtract D - imm ────────────
        [TestCase((ushort)0x0000, (ushort)0x0001, false)] // 0 - 1 = -1, in range
        [TestCase((ushort)0x0000, (ushort)0x0000, false)] // 0 - 0
        [TestCase((ushort)0x7FFF, (ushort)0x0001, false)] // 32766, in range
        [TestCase((ushort)0x8000, (ushort)0x0001, true)]  // -32768 - 1 → overflow
        [TestCase((ushort)0x7FFF, (ushort)0xFFFF, true)]  // 32767 - (-1) → overflow
        [TestCase((ushort)0x4000, (ushort)0xC000, true)]  // 16384 - (-16384) → overflow
        public void Subd_OverflowFlag(ushort d, ushort imm, bool expectedV)
        {
            SetD(d);
            LoadAndExecuteAt(0x0400, 0x83, (byte)(imm >> 8), (byte)(imm & 0xFF));
            Assert.That(cpu.Registers.CC_V, Is.EqualTo(expectedV));
        }

        // ── CMPD #imm (0x10 0x83): same V as SUBD, register unchanged ────────
        [TestCase((ushort)0x0000, (ushort)0x0001, false)]
        [TestCase((ushort)0x8000, (ushort)0x0001, true)]
        [TestCase((ushort)0x7FFF, (ushort)0xFFFF, true)]
        [TestCase((ushort)0x4000, (ushort)0xC000, true)]
        public void Cmpd_OverflowFlag(ushort d, ushort imm, bool expectedV)
        {
            SetD(d);
            LoadAndExecuteAt(0x0400, 0x10, 0x83, (byte)(imm >> 8), (byte)(imm & 0xFF));
            Assert.That(cpu.Registers.CC_V, Is.EqualTo(expectedV));
        }

        // ── ADDD #imm (0xC3): V on signed 16-bit add D + imm ─────────────────
        [TestCase((ushort)0x0001, (ushort)0x0001, false)] // 2, in range
        [TestCase((ushort)0xFFFF, (ushort)0x0001, false)] // -1 + 1 = 0
        [TestCase((ushort)0x7FFF, (ushort)0x0001, true)]  // 32767 + 1 → overflow
        [TestCase((ushort)0x8000, (ushort)0xFFFF, true)]  // -32768 + -1 → overflow
        [TestCase((ushort)0x4000, (ushort)0x4000, true)]  // 16384 + 16384 → overflow
        public void Addd_OverflowFlag(ushort d, ushort imm, bool expectedV)
        {
            SetD(d);
            LoadAndExecuteAt(0x0400, 0xC3, (byte)(imm >> 8), (byte)(imm & 0xFF));
            Assert.That(cpu.Registers.CC_V, Is.EqualTo(expectedV));
        }

        // ── End-to-end signed-branch check: CMPX then BGT must agree ─────────
        // X=0x4000 (16384), CMPX #$C000 (-16384): 16384 - (-16384) = 32768, which
        // overflows 16-bit signed → V=1, result=0x8000 → N=1, so N^V=0, Z=0, and
        // BGT (= !(Z | (N^V))) IS taken (16384 > -16384 signed is true). With the
        // old broken V (=0) we'd get N^V=1 → BGT NOT taken (wrong path). This is
        // the exact failure mode that derailed control flow. CMPX #imm=0x8C, BGT=0x2E.
        [Test]
        public void Cmpx_ThenBgt_TakesSignedBranchCorrectly()
        {
            cpu.Registers.X = 0x4000;
            bus.Memory[0x0400] = 0x8C; bus.Memory[0x0401] = 0xC0; bus.Memory[0x0402] = 0x00; // CMPX #$C000
            bus.Memory[0x0403] = 0x2E; bus.Memory[0x0404] = 0x04;                              // BGT -> 0x0409
            cpu.Registers.PC = 0x0400;
            cpu.ExecuteOne(); // CMPX
            Assert.That(cpu.Registers.CC_V, Is.True, "16384 - (-16384) = 32768 overflows 16-bit signed → V=1.");
            cpu.ExecuteOne(); // BGT
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0409), "BGT must be taken: signed 0x4000 > 0xC000.");
        }
    }
}
