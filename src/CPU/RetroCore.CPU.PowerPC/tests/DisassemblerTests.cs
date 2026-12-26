// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

[TestFixture]
public class DisassemblerTests
{
    [Test]
    public void Disasm_LI()
    {
        // li r3, 42 = addi r3, r0, 42
        uint instr = PPCEncoder.D(14, 3, 0, 42);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("li r3,42"));
    }

    [Test]
    public void Disasm_ADDI()
    {
        uint instr = PPCEncoder.D(14, 4, 3, 10);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("addi r4,r3,10"));
    }

    [Test]
    public void Disasm_LIS()
    {
        uint instr = PPCEncoder.D(15, 3, 0, 0x1234);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("lis r3,0x1234"));
    }

    [Test]
    public void Disasm_LWZ()
    {
        uint instr = PPCEncoder.D(32, 4, 3, 16);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("lwz r4,16(r3)"));
    }

    [Test]
    public void Disasm_STW()
    {
        uint instr = PPCEncoder.D(36, 5, 1, -16);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("stw r5,-16(r1)"));
    }

    [Test]
    public void Disasm_ADD()
    {
        uint instr = PPCEncoder.XO(31, 5, 3, 4, 0, 266);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("add r5,r3,r4"));
    }

    [Test]
    public void Disasm_ADD_Dot()
    {
        uint instr = PPCEncoder.XO(31, 5, 3, 4, 0, 266, rc: 1);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("add. r5,r3,r4"));
    }

    [Test]
    public void Disasm_ADDO()
    {
        uint instr = PPCEncoder.XO(31, 5, 3, 4, 1, 266);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("addo r5,r3,r4"));
    }

    [Test]
    public void Disasm_OR_AsMR()
    {
        // or r4, r3, r3 → mr r4, r3
        uint instr = PPCEncoder.X(31, 3, 4, 3, 444);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("mr r4,r3"));
    }

    [Test]
    public void Disasm_B_Forward()
    {
        uint instr = PPCEncoder.I(18, 0x100, 0, 0);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0x1000);
        Assert.That(result, Is.EqualTo("b 0x1100"));
    }

    [Test]
    public void Disasm_BL()
    {
        uint instr = PPCEncoder.I(18, 0x200, 0, 1);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0x1000);
        Assert.That(result, Is.EqualTo("bl 0x1200"));
    }

    [Test]
    public void Disasm_BLR()
    {
        uint instr = PPCEncoder.XL(19, 20, 0, 0, 16);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("blr"));
    }

    [Test]
    public void Disasm_BCTR()
    {
        uint instr = PPCEncoder.XL(19, 20, 0, 0, 528);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("bctr"));
    }

    [Test]
    public void Disasm_MFLR()
    {
        uint instr = PPCEncoder.MFSPR(3, 8);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("mflr r3"));
    }

    [Test]
    public void Disasm_MTLR()
    {
        uint instr = PPCEncoder.MTSPR(8, 3);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("mtlr r3"));
    }

    [Test]
    public void Disasm_MFCTR()
    {
        uint instr = PPCEncoder.MFSPR(4, 9);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("mfctr r4"));
    }

    [Test]
    public void Disasm_RLWINM()
    {
        uint instr = PPCEncoder.M(21, 3, 4, 8, 0, 31);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("rlwinm r4,r3,8,0,31"));
    }

    [Test]
    public void Disasm_SC()
    {
        string result = PowerPCDisassembler.DisassembleInstruction(0x44000002, 0);
        Assert.That(result, Is.EqualTo("sc"));
    }

    [Test]
    public void Disasm_RFI()
    {
        uint instr = PPCEncoder.XL(19, 0, 0, 0, 50);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("rfi"));
    }

    [Test]
    public void Disasm_CMPWI()
    {
        uint instr = PPCEncoder.D(11, 0, 3, 10); // BF=0 is in RT bits 6-8
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Does.Contain("cmpwi"));
        Assert.That(result, Does.Contain("r3"));
        Assert.That(result, Does.Contain("10"));
    }

    [Test]
    public void Disasm_FADD()
    {
        uint instr = PPCEncoder.A(63, 3, 1, 2, 0, 21);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("fadd f3,f1,f2"));
    }

    [Test]
    public void Disasm_LFD()
    {
        uint instr = PPCEncoder.D(50, 1, 3, 0);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("lfd f1,0(r3)"));
    }

    [Test]
    public void Disasm_STFD()
    {
        uint instr = PPCEncoder.D(54, 2, 1, 8);
        string result = PowerPCDisassembler.DisassembleInstruction(instr, 0);
        Assert.That(result, Is.EqualTo("stfd f2,8(r1)"));
    }
}
