//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>Disassembler tests — one canonical encoding per format.</summary>
[TestFixture]
public class CpuRiscVDisassemblerTests : CpuRiscVTestFixture
{
    [Test]
    public void Disasm_Add()
    {
        uint instr = EncR(0b0110011, 7, 0b000, 5, 6, 0);
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, instr),
                    Is.EqualTo("add t2, t0, t1"));
    }

    [Test]
    public void Disasm_Sub()
    {
        uint instr = EncR(0b0110011, 7, 0b000, 5, 6, 0b0100000);
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, instr),
                    Is.EqualTo("sub t2, t0, t1"));
    }

    [Test]
    public void Disasm_Addi()
    {
        uint instr = EncI(0b0010011, 6, 0b000, 5, 42);
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, instr),
                    Is.EqualTo("addi t1, t0, 42"));
    }

    [Test]
    public void Disasm_Lw()
    {
        uint instr = EncI(0b0000011, 6, 0b010, 5, 8);
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, instr),
                    Is.EqualTo("lw t1, 8(t0)"));
    }

    [Test]
    public void Disasm_Sw()
    {
        uint instr = EncS(0b0100011, 0b010, 5, 6, 8);
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, instr),
                    Is.EqualTo("sw t1, 8(t0)"));
    }

    [Test]
    public void Disasm_Beq()
    {
        uint instr = EncB(0b1100011, 0b000, 5, 6, 16);
        string s = _cpu.Disassembler.DisassembleSingleInstruction(0, instr);
        Assert.That(s, Does.StartWith("beq t0, t1, "));
    }

    [Test]
    public void Disasm_Jal()
    {
        uint instr = EncJ(0b1101111, 1, 16);
        string s = _cpu.Disassembler.DisassembleSingleInstruction(0, instr);
        Assert.That(s, Does.StartWith("jal ra, "));
    }

    [Test]
    public void Disasm_Lui()
    {
        uint instr = EncU(0b0110111, 5, 0x12345000);
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, instr),
                    Is.EqualTo("lui t0, 0x12345"));
    }

    [Test]
    public void Disasm_Ecall()
    {
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, 0x73u),
                    Is.EqualTo("ecall"));
    }

    [Test]
    public void Disasm_Mret()
    {
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, 0x30200073u),
                    Is.EqualTo("mret"));
    }

    [Test]
    public void Disasm_RangeReturnsDictionary()
    {
        _bus.WriteMemory32(0, EncR(0b0110011, 7, 0b000, 5, 6, 0));
        _bus.WriteMemory32(4, EncI(0b0010011, 6, 0b000, 5, 1));
        var dict = _cpu.Disassemble(0, 8);
        Assert.That(dict, Has.Count.EqualTo(2));
        Assert.That(dict[0], Is.EqualTo("add t2, t0, t1"));
    }
}
