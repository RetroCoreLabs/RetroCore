//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// Disassembler formatting tests — verify each addressing mode produces the
    /// canonical 6502 mnemonic + operand representation.
    /// </summary>
    [TestFixture]
    public class Cpu6502DisassemblerTests : Cpu6502TestFixture
    {
        [Test]
        public void Implicit_EmitsMnemonicOnly()
        {
            Bus.Load(0x8000, 0xEA);   // NOP
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("NOP"));
        }

        /// <summary>
        /// A window of lines that starts near the top of memory ends at $FFFF. It used to begin again at $0000 and
        /// never ended, which hung the program when a debugger looked at a machine that stood there.
        /// </summary>
        [Test]
        public void RangeOverTheTopOfMemory_EndsThere()
        {
            System.Threading.Tasks.Task<Dictionary<uint, string>> lines = System.Threading.Tasks.Task.Run(() => Cpu.Disassembler.Disassemble(0xFFF0, 0x10060));
            Assert.That(lines.Wait(10000), Is.True, "it does not end");
            foreach (uint address in lines.Result.Keys) Assert.That(address, Is.InRange(0xFFF0u, 0xFFFFu));
        }

        [Test]
        public void Accumulator_EmitsA()
        {
            Bus.Load(0x8000, 0x0A);   // ASL A
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("ASL A"));
        }

        [Test]
        public void Immediate_EmitsHashDollarByte()
        {
            Bus.Load(0x8000, 0xA9, 0x42);   // LDA #$42
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("LDA #$42"));
        }

        [Test]
        public void GetMnemonicOnly_ReturnsBareMnemonic()
        {
            // 6502 OpCodeName is already the bare mnemonic — no operands attached.
            Bus.Load(0x8000, 0xA9, 0x42);   // LDA #$42
            Assert.That(Cpu.Disassembler.GetMnemonicOnly(0x8000), Is.EqualTo("LDA"));

            Bus.Load(0x8000, 0xEA);         // NOP
            Assert.That(Cpu.Disassembler.GetMnemonicOnly(0x8000), Is.EqualTo("NOP"));
        }

        [Test]
        public void ZeroPage_EmitsDollarByte()
        {
            Bus.Load(0x8000, 0xA5, 0x80);   // LDA $80
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("LDA $80"));
        }

        [Test]
        public void ZeroPageX_EmitsIndexedByte()
        {
            Bus.Load(0x8000, 0xB5, 0x10);   // LDA $10,X
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("LDA $10,X"));
        }

        [Test]
        public void Absolute_EmitsDollarWord()
        {
            Bus.Load(0x8000, 0xAD, 0x34, 0x12);   // LDA $1234
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("LDA $1234"));
        }

        [Test]
        public void AbsoluteY_EmitsIndexedWord()
        {
            Bus.Load(0x8000, 0xB9, 0x00, 0x20);   // LDA $2000,Y
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("LDA $2000,Y"));
        }

        [Test]
        public void Relative_EmitsTargetAddress()
        {
            // BEQ +4 at $8000 → target $8006 ($8000 + 2 + 4).
            Bus.Load(0x8000, 0xF0, 0x04);
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("BEQ $8006"));
        }

        [Test]
        public void Relative_NegativeOffset_WrapsTarget()
        {
            // BEQ -4 at $8000 → target $7FFE ($8000 + 2 - 4).
            Bus.Load(0x8000, 0xF0, 0xFC);
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("BEQ $7FFE"));
        }

        [Test]
        public void Indirect_EmitsParenthesisedWord()
        {
            Bus.Load(0x8000, 0x6C, 0x00, 0x30);   // JMP ($3000)
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("JMP ($3000)"));
        }

        [Test]
        public void IndirectX_EmitsZpCommaXInParens()
        {
            Bus.Load(0x8000, 0xA1, 0x10);   // LDA ($10,X)
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("LDA ($10,X)"));
        }

        [Test]
        public void IndirectY_EmitsParenthesisedZpCommaY()
        {
            Bus.Load(0x8000, 0xB1, 0x10);   // LDA ($10),Y
            Assert.That(Cpu.Disassembler.DisassembleSingleInstruction(0x8000), Is.EqualTo("LDA ($10),Y"));
        }

        [Test]
        public void DisassembleRange_WalksInstructions()
        {
            // LDA #$42 ; STA $80 ; NOP
            Bus.Load(0x8000, 0xA9, 0x42, 0x85, 0x80, 0xEA);
            Dictionary<uint, string> results = Cpu.Disassembler.Disassemble(0x8000, 0x8005);

            Assert.That(results.Count, Is.EqualTo(3));
            Assert.That(results[0x8000], Is.EqualTo("LDA #$42"));
            Assert.That(results[0x8002], Is.EqualTo("STA $80"));
            Assert.That(results[0x8004], Is.EqualTo("NOP"));
        }
    }
}
