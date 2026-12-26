// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class DisassemblerTests
{
    [Test]
    public void NOP()
    {
        string result = InstructionFormatter.Disassemble(0x1000, 0x01000000);
        Assert.That(result, Is.EqualTo("nop"));
    }

    [Test]
    public void SETHI()
    {
        // SETHI %hi(0x12345000), %g1 => imm22 = 0x12345000 >> 10 = 0x48D14
        // op=00, rd=1, op2=100, imm22=0x48D14
        uint instr = (0u << 30) | (1u << 25) | (4u << 22) | 0x48D14u;
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Does.Contain("sethi"));
        Assert.That(result, Does.Contain("%g1"));
    }

    [Test]
    public void BA()
    {
        // BA (always branch): op=00, a=0, cond=1000, op2=010, disp22
        uint instr = (0u << 30) | (0u << 29) | (8u << 25) | (2u << 22) | 4u;
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Does.StartWith("ba"));
    }

    [Test]
    public void BA_Annul()
    {
        uint instr = (0u << 30) | (1u << 29) | (8u << 25) | (2u << 22) | 4u;
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Does.Contain(",a"));
    }

    [Test]
    public void CALL()
    {
        // CALL: op=01, disp30=0x100 => target = 0x1000 + 0x400 = 0x1400
        uint instr = (1u << 30) | 0x100u;
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Does.StartWith("call"));
        Assert.That(result, Does.Contain("1400"));
    }

    [Test]
    public void ADD_Register()
    {
        // ADD %g1, %g2, %g3: op=10, rd=3, op3=000000, rs1=1, i=0, rs2=2
        uint instr = (2u << 30) | (3u << 25) | (0u << 19) | (1u << 14) | 2u;
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Is.EqualTo("add %g1, %g2, %g3"));
    }

    [Test]
    public void ADD_Immediate()
    {
        // ADD %g1, 10, %g2: op=10, rd=2, op3=000000, rs1=1, i=1, simm13=10
        uint instr = (2u << 30) | (2u << 25) | (0u << 19) | (1u << 14) | (1u << 13) | 10u;
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Is.EqualTo("add %g1, 0xA, %g2"));
    }

    [Test]
    public void JMPL()
    {
        // JMPL %g1 + %g2, %o7: op=10, rd=15, op3=111000, rs1=1, i=0, rs2=2
        uint instr = (2u << 30) | (15u << 25) | (0x38u << 19) | (1u << 14) | 2u;
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Does.StartWith("jmpl"));
        Assert.That(result, Does.Contain("%o7"));
    }

    [Test]
    public void LD_Displacement()
    {
        // LD [%g1 + 8], %g2: op=11, rd=2, op3=000000, rs1=1, i=1, simm13=8
        uint instr = (3u << 30) | (2u << 25) | (0u << 19) | (1u << 14) | (1u << 13) | 8u;
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Does.StartWith("ld"));
        Assert.That(result, Does.Contain("%g1 + 0x8"));
    }

    [Test]
    public void ST_ZeroOffset()
    {
        // ST %g2, [%g1]: op=11, rd=2, op3=000100, rs1=1, i=1, simm13=0
        uint instr = (3u << 30) | (2u << 25) | (4u << 19) | (1u << 14) | (1u << 13) | 0u;
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Does.StartWith("st"));
        Assert.That(result, Does.Contain("%g1"));
    }

    [Test]
    public void SAVE()
    {
        // SAVE %sp, -96, %sp: op=10, rd=14(sp), op3=111100, rs1=14(sp), i=1, simm13=-96
        uint instr = (2u << 30) | (14u << 25) | (0x3Cu << 19) | (14u << 14) | (1u << 13) | (unchecked((uint)-96) & 0x1FFFu);
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Does.StartWith("save"));
        Assert.That(result, Does.Contain("%sp"));
    }

    [Test]
    public void RDY()
    {
        // RD %y, %g1: op=10, rd=1, op3=101000, rs1=0
        uint instr = (2u << 30) | (1u << 25) | (0x28u << 19);
        string result = InstructionFormatter.Disassemble(0x1000, instr);
        Assert.That(result, Does.Contain("%y"));
        Assert.That(result, Does.Contain("%g1"));
    }
}
