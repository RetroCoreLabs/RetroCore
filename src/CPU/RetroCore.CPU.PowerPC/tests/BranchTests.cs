// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class BranchTests
{
    private TestBus _bus = null!;
    private PowerPCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x10000);
        _cpu = new PowerPCCpu(_bus);
        _cpu.State.PC = 0x1000;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    [Test]
    public void B_Forward()
    {
        // B +0x100 (relative)
        // opcode 18, LI=0x100, AA=0, LK=0
        Execute(0x48000100);
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1100u));
    }

    [Test]
    public void B_Backward()
    {
        // B -0x100 (relative)
        Execute(0x4BFFFF00); // b .-0x100
        Assert.That(_cpu.State.PC, Is.EqualTo(0x0F00u));
    }

    [Test]
    public void BL_SavesLR()
    {
        // BL +0x100
        Execute(0x48000101); // bl .+0x100
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1100u));
        Assert.That(_cpu.State.LR, Is.EqualTo(0x1004u)); // PC after the BL instruction
    }

    [Test]
    public void BCLR_ReturnToLR()
    {
        // blr = bclr 20,0 (unconditional branch to LR)
        _cpu.State.LR = 0x2000;
        // opcode 19, BO=20(0x14), BI=0, XO=16, LK=0
        Execute(0x4E800020); // blr
        Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u));
    }

    [Test]
    public void BC_Taken_WhenCR0_EQ_Set()
    {
        // Set CR0 EQ bit
        RegisterAccess.WriteCRField(ref _cpu.State, 0, ConditionCodes.CR_EQ);
        // beq .+0x20  →  BC 12,2,.+0x20  (BO=12: branch if CR[BI]=1, BI=2: CR0 EQ bit)
        Execute(0x41820020); // beq .+0x20
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1020u));
    }

    [Test]
    public void BC_NotTaken_WhenCR0_EQ_Clear()
    {
        // CR0 EQ is clear (default)
        Execute(0x41820020); // beq .+0x20
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u)); // Falls through
    }

    [Test]
    public void BC_BNE_Taken_WhenNotEqual()
    {
        // CR0 has LT set (not EQ)
        RegisterAccess.WriteCRField(ref _cpu.State, 0, ConditionCodes.CR_LT);
        // bne .+0x10  →  BC 4,2,.+0x10 (BO=4: branch if CR[BI]=0, BI=2: EQ bit)
        Execute(0x40820010); // bne .+0x10
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BC_BDNZ_DecrementsCTR()
    {
        // bdnz .+0x10  →  BC 16,0,.+0x10 (BO=16: dec CTR, branch if CTR!=0)
        _cpu.State.CTR = 3;
        Execute(0x42000010); // bdnz .+0x10
        Assert.That(_cpu.State.CTR, Is.EqualTo(2u));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1010u)); // Taken (CTR=2 != 0)
    }

    [Test]
    public void BC_BDNZ_NotTaken_WhenCTR_Reaches_Zero()
    {
        _cpu.State.CTR = 1;
        Execute(0x42000010); // bdnz .+0x10
        Assert.That(_cpu.State.CTR, Is.EqualTo(0u));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u)); // Not taken (CTR=0)
    }
}
