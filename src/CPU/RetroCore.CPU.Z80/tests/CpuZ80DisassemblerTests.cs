//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Disassembler smoke tests — one per operand-kind so we prove the
    /// placeholder-substitution covers every Z80OperandKind variant.
    /// </summary>
    [TestFixture]
    public class CpuZ80DisassemblerTests : CpuZ80TestFixture
    {
        [Test]
        public void Disassemble_NOP_NoOperand()
        {
            Bus.Memory[0x0000] = 0x00;
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0), Is.EqualTo("NOP"));
        }

        [Test]
        public void Disassemble_LD_A_n_FormatsImmediate8()
        {
            Bus.Memory[0x0000] = 0x3E;
            Bus.Memory[0x0001] = 0x42;
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0), Is.EqualTo("LD A,$42"));
        }

        [Test]
        public void Disassemble_LD_BC_nn_FormatsImmediate16()
        {
            Bus.Memory[0x0000] = 0x01;
            Bus.Memory[0x0001] = 0x34;
            Bus.Memory[0x0002] = 0x12;
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0), Is.EqualTo("LD BC,$1234"));
        }

        [Test]
        public void Disassemble_JP_FormatsAddress16()
        {
            Bus.Memory[0x0000] = 0xC3;
            Bus.Memory[0x0001] = 0x00;
            Bus.Memory[0x0002] = 0x80;
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0), Is.EqualTo("JP $8000"));
        }

        [Test]
        public void Disassemble_JR_FormatsRelativeBranchTarget()
        {
            Bus.Memory[0x0010] = 0x18;
            Bus.Memory[0x0011] = 0x05; // JR +5 → target $17
            string s = Cpu.Disassembler.DisassembleSingleInstruction(0x0010);
            Assert.That(s, Is.EqualTo("JR $0017"));
        }

        [Test]
        public void Disassemble_WalkRange_YieldsSequentialEntries()
        {
            Bus.Memory[0x0000] = 0x00;            // NOP
            Bus.Memory[0x0001] = 0x3E;            // LD A,0x42
            Bus.Memory[0x0002] = 0x42;
            Bus.Memory[0x0003] = 0xC9;            // RET
            Dictionary<uint, string> map = Cpu.Disassembler.Disassemble(0x0000, 0x0004);
            Assert.That(map.Count, Is.EqualTo(3));
            Assert.That(map[0u], Is.EqualTo("NOP"));
            Assert.That(map[1u], Is.EqualTo("LD A,$42"));
            Assert.That(map[3u], Is.EqualTo("RET"));
        }
    }
}
