// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class BranchTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.MB86900);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    // Format 2 branch: op=00, a(1), cond(4), op2=010, disp22
    private static uint EncodeBicc(int cond, int disp22Words, int annul = 0)
    {
        uint a = (uint)(annul & 1) << 29;
        uint c = (uint)(cond & 0xF) << 25;
        uint op2 = 0x2u << 22;
        uint d = (uint)(disp22Words & 0x3FFFFF);
        return a | c | op2 | d;
    }

    // SETHI: op=00, rd, op2=100, imm22
    private static uint EncodeSETHI(int rd, uint imm22)
    {
        return (uint)((rd << 25) | (0x4 << 22) | (int)(imm22 & 0x3FFFFF));
    }

    [Test]
    public void BA_AlwaysBranches()
    {
        // BA +8 (2 words forward from PC)
        Execute(EncodeBicc(ConditionCodes.COND_A, 2));

        // After BA: PC should be old NPC (0x1004), NPC should be target (0x1000 + 8 = 0x1008)
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BN_NeverBranches()
    {
        // BN +8 (never taken)
        Execute(EncodeBicc(ConditionCodes.COND_N, 2));

        // Should advance normally: PC=NPC, NPC=NPC+4
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BE_BranchOnZero_Taken()
    {
        // Set Z flag
        _cpu.State.ICC_Z = 1;

        Execute(EncodeBicc(ConditionCodes.COND_E, 4));

        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u)); // 0x1000 + 16
    }

    [Test]
    public void BE_BranchOnZero_NotTaken()
    {
        // Clear Z flag
        _cpu.State.ICC_Z = 0;

        Execute(EncodeBicc(ConditionCodes.COND_E, 4));

        // Normal advance
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void BNE_BranchOnNotZero()
    {
        _cpu.State.ICC_Z = 0;
        Execute(EncodeBicc(ConditionCodes.COND_NE, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BranchWithAnnul_NotTaken_SkipsDelaySlot()
    {
        // BE,a +4 with Z=0 (not taken, annul=1)
        _cpu.State.ICC_Z = 0;
        Execute(EncodeBicc(ConditionCodes.COND_E, 4, annul: 1));

        // Annulled flag should be set
        Assert.That(_cpu.State.Annulled, Is.EqualTo(1));
    }

    [Test]
    public void SETHI_SetsHighBits()
    {
        // SETHI %hi(0xDEAD0000), %g1 => imm22 = 0xDEAD0000 >> 10 = 0x37AB40
        Execute(EncodeSETHI(1, 0x37AB40));
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(0xDEAD0000u));
    }

    [Test]
    public void NOP_DoesNothing()
    {
        // NOP = SETHI with rd=0, imm22=0
        uint pcBefore = _cpu.State.PC;
        Execute(EncodeSETHI(0, 0));

        // PC should advance normally
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
    }

    [Test]
    public void CALL_SavesPCAndBranches()
    {
        // CALL target (disp30 in words relative to PC)
        // op=01, disp30 = 0x100 (target = PC + 0x100*4 = 0x1000 + 0x400 = 0x1400)
        uint callInstr = (1u << 30) | 0x100;
        Execute(callInstr);

        // o7 should have old PC
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 15), Is.EqualTo(0x1000u));

        // PC should be old NPC (0x1004), NPC should be target
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1400u));
    }

    [Test]
    public void BL_LessThan_Taken()
    {
        // N=1, V=0 => N^V=1 => BL taken
        _cpu.State.ICC_N = 1;
        _cpu.State.ICC_V = 0;
        Execute(EncodeBicc(ConditionCodes.COND_L, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BGE_GreaterOrEqual_Taken()
    {
        // N=0, V=0 => N^V=0 => BGE taken
        _cpu.State.ICC_N = 0;
        _cpu.State.ICC_V = 0;
        Execute(EncodeBicc(ConditionCodes.COND_GE, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BCS_CarrySet_Taken()
    {
        _cpu.State.ICC_C = 1;
        Execute(EncodeBicc(ConditionCodes.COND_CS, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BCC_CarryClear_Taken()
    {
        _cpu.State.ICC_C = 0;
        Execute(EncodeBicc(ConditionCodes.COND_CC, 4));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }
}
