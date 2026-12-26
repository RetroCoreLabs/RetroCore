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
    /// Smoke tests for the 6809 disassembler. Deep formatting of indexed
    /// post-bytes and branch targets will be filled in once the
    /// disassembler formatter lands in full.
    /// </summary>
    [TestFixture]
    public class CpuMC6809DisassemblerTests : CpuMC6809TestFixture
    {
        [Test]
        public void DisassembleNop_ReturnsMnemonic()
        {
            bus.Memory[0x0400] = 0x12; // NOP
            string line = cpu.Disassembler.DisassembleSingleInstruction(0x0400);
            Assert.That(line, Is.EqualTo("NOP"));
        }

        [Test]
        public void DisassembleLdaImmediate_FormatsAsHex()
        {
            bus.Memory[0x0400] = 0x86; // LDA
            bus.Memory[0x0401] = 0x42;
            string line = cpu.Disassembler.DisassembleSingleInstruction(0x0400);
            Assert.That(line, Does.Contain("LDA"));
            Assert.That(line, Does.Contain("42"));
        }

        [Test]
        public void DisassembleJmpExtended_ShowsAddress()
        {
            bus.Memory[0x0400] = 0x7E; // JMP extended
            bus.Memory[0x0401] = 0x12;
            bus.Memory[0x0402] = 0x34;
            string line = cpu.Disassembler.DisassembleSingleInstruction(0x0400);
            Assert.That(line, Does.Contain("JMP"));
            Assert.That(line, Does.Contain("1234"));
        }

        [Test]
        public void DisassembleRange_WalksInstructionLengths()
        {
            // LDA #$10 ; NOP ; STA $2000
            bus.Memory[0x0400] = 0x86; bus.Memory[0x0401] = 0x10;
            bus.Memory[0x0402] = 0x12;
            bus.Memory[0x0403] = 0xB7; bus.Memory[0x0404] = 0x20; bus.Memory[0x0405] = 0x00;

            var result = cpu.Disassembler.Disassemble(0x0400, 0x0406);
            Assert.That(result, Contains.Key((uint)0x0400));
            Assert.That(result, Contains.Key((uint)0x0402));
            Assert.That(result, Contains.Key((uint)0x0403));
        }
    }
}
