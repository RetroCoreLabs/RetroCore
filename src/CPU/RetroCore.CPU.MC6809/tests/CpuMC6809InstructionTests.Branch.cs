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
    /// Single-step tests for 6809 branch, jump, and subroutine-call
    /// instructions. Validates that branch targets are computed
    /// PC-relative and that <c>JSR</c> / <c>BSR</c> / <c>RTS</c> /
    /// <c>RTI</c> manipulate the system stack correctly.
    /// </summary>
    [TestFixture]
    public class CpuMC6809InstructionTests_Branch : CpuMC6809TestFixture
    {
        [Test]
        public void BRA_AlwaysBranches()
        {
            // BRA +5 ($20 $05) — target = PC + 2 + 5 = 0x0407.
            LoadAndExecute(0x20, 0x05);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0407));
        }

        [Test]
        public void BRA_NegativeOffsetGoesBackward()
        {
            // BRA -2 ($20 $FE) — target = 0x0402 + (-2) = 0x0400.
            LoadAndExecute(0x20, 0xFE);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0400));
        }

        [Test]
        public void BRN_NeverBranches_PCAdvancesByOperandLength()
        {
            // BRN — always not-taken.
            LoadAndExecute(0x21, 0x20);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0402));
        }

        [Test]
        public void BEQ_BranchesWhenZSet()
        {
            cpu.Registers.CC_Z = true;
            LoadAndExecute(0x27, 0x10); // BEQ +16
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0412));
        }

        [Test]
        public void BEQ_DoesNotBranchWhenZClear()
        {
            cpu.Registers.CC_Z = false;
            LoadAndExecute(0x27, 0x10);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0402));
        }

        [Test]
        public void BNE_BranchesWhenZClear()
        {
            cpu.Registers.CC_Z = false;
            LoadAndExecute(0x26, 0x05);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0407));
        }

        [Test]
        public void BCC_BranchesWhenCClear()
        {
            cpu.Registers.CC_C = false;
            LoadAndExecute(0x24, 0x05);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0407));
        }

        [Test]
        public void BCS_BranchesWhenCSet()
        {
            cpu.Registers.CC_C = true;
            LoadAndExecute(0x25, 0x05);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0407));
        }

        [Test]
        public void BMI_BranchesWhenNSet()
        {
            cpu.Registers.CC_N = true;
            LoadAndExecute(0x2B, 0x10);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0412));
        }

        [Test]
        public void BPL_BranchesWhenNClear()
        {
            cpu.Registers.CC_N = false;
            LoadAndExecute(0x2A, 0x10);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0412));
        }

        [Test]
        public void LBRA_LongBranchWith16BitOffset()
        {
            // LBRA $0600 — from 0x0400: 0x16 0x01 0xFD → +0x01FD, PC advances 3, so target = 0x0403 + 0x01FD = 0x0600.
            LoadAndExecute(0x16, 0x01, 0xFD);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0600));
        }

        [Test]
        public void LBEQ_LongBranchFromPrefixTable()
        {
            cpu.Registers.CC_Z = true;
            // LBEQ +0x100 (bytes: 0x10 0x27 0x00 0xFC) — target = 0x0404 + 0xFC = 0x0500. Actually PC = 0x0400 initially, instr = 4 bytes, so after PC = 0x0404; +0xFC = 0x0500.
            LoadAndExecute(0x10, 0x27, 0x00, 0xFC);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0500));
        }

        [Test]
        public void JMP_Extended_SetsPC()
        {
            // JMP $1234 — 3-byte extended.
            LoadAndExecute(0x7E, 0x12, 0x34);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x1234));
        }

        [Test]
        public void JSR_PushesReturnAddressAndJumps()
        {
            ushort s0 = cpu.Registers.S;
            LoadAndExecute(0xBD, 0x12, 0x34); // JSR $1234
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x1234));
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)(s0 - 2)));
            // The return address pushed is the instruction AFTER JSR (0x0403).
            ushort returned = (ushort)((bus.Memory[cpu.Registers.S] << 8) | bus.Memory[cpu.Registers.S + 1]);
            Assert.That(returned, Is.EqualTo((ushort)0x0403));
        }

        [Test]
        public void RTS_PullsPCFromStack()
        {
            // Pre-push 0x0ABC onto S.
            cpu.Registers.S = 0xFF00;
            bus.Memory[0xFEFE] = 0x0A; // high byte
            bus.Memory[0xFEFF] = 0xBC; // low byte
            cpu.Registers.S = 0xFEFE;
            LoadAndExecute(0x39); // RTS
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0ABC));
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)0xFF00));
        }

        [Test]
        public void BSR_PushesAndJumps()
        {
            LoadAndExecute(0x8D, 0x10); // BSR +0x10 — from 0x0400: PC after fetch = 0x0402, target = 0x0412.
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0412));
            ushort returned = (ushort)((bus.Memory[cpu.Registers.S] << 8) | bus.Memory[cpu.Registers.S + 1]);
            Assert.That(returned, Is.EqualTo((ushort)0x0402));
        }

        [Test]
        public void PSHS_PushesCC_ThenA()
        {
            cpu.Registers.CC = CCFlags.Z | CCFlags.I;
            cpu.Registers.A = 0x42;
            cpu.Registers.S = 0xFF00;
            // PSHS CC,A — post byte bit 0 (CC) + bit 1 (A) = 0x03. Pushed in PC-first order, so CC pushed last (lowest address), A in the middle.
            // Push order: PC, U, Y, X, DP, B, A, CC — but only bits set. So: A first, then CC.
            LoadAndExecute(0x34, 0x03);
            // After push: S -= 2, top byte is CC, next is A.
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)0xFEFE));
            Assert.That(bus.Memory[0xFEFE], Is.EqualTo((byte)(CCFlags.Z | CCFlags.I)));
            Assert.That(bus.Memory[0xFEFF], Is.EqualTo((byte)0x42));
        }

        [Test]
        public void PULS_PopsInReverseOrder()
        {
            cpu.Registers.S = 0xFEFE;
            bus.Memory[0xFEFE] = 0x05; // CC
            bus.Memory[0xFEFF] = 0x99; // A
            LoadAndExecute(0x35, 0x03); // PULS CC,A
            Assert.That(cpu.Registers.CC, Is.EqualTo((CCFlags)0x05));
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x99));
            Assert.That(cpu.Registers.S, Is.EqualTo((ushort)0xFF00));
        }
    }
}
