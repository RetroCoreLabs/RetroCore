//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Disassembler tests. The mnemonics, operand order and register names are those of
    /// Microchip's PIC16C5X data sheet DS30453D (2002), pages 28 and 51 to 60; column width and number
    /// format are this package's own.
    /// </summary>
    [TestFixture]
    public class Pic16C5xDisassemblerTests
    {
        private Pic16C5xCpu _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _cpu = new Pic16C5xCpu(new Pic16C5xTestFixture.NullBus());
        }

        private string Dis(ushort opcode)
        {
            _cpu.LoadProgram(new ushort[] { opcode });
            return _cpu.Disassembler.DisassembleSingleInstruction(0);
        }

        [Test]
        public void SystemOpcodes_RenderCorrectly()
        {
            Assert.That(Dis(0x000), Is.EqualTo("NOP"));
            Assert.That(Dis(0x002), Is.EqualTo("OPTION"));
            Assert.That(Dis(0x003), Is.EqualTo("SLEEP"));
            Assert.That(Dis(0x004), Is.EqualTo("CLRWDT"));
            Assert.That(Dis(0x005), Is.EqualTo("TRIS   PORTA"));
            Assert.That(Dis(0x006), Is.EqualTo("TRIS   PORTB"));
            Assert.That(Dis(0x007), Is.EqualTo("TRIS   PORTC"));
        }

        [Test]
        public void ByteOps_RenderFileAndDestination()
        {
            // ADDWF f=0x1F, d=1 → 0x1C0 | 0x20 | 0x1F = 0x1FF. GP register → 0x1f, dest F.
            Assert.That(Dis(0x1FF), Is.EqualTo("ADDWF  0x1f, F"));
            // MOVF f=0x05, d=0 → 0x200 | 0x05 = 0x205. SFR name PORTA, dest W.
            Assert.That(Dis(0x205), Is.EqualTo("MOVF   PORTA, W"));
            // MOVWF f=0x10 → 0x020 | 0x10 = 0x030. GP register.
            Assert.That(Dis(0x030), Is.EqualTo("MOVWF  0x10"));
            // CLRW → 0x040.
            Assert.That(Dis(0x040), Is.EqualTo("CLRW"));
        }

        [Test]
        public void BitOps_RenderFileAndBit()
        {
            // BCF f=0x05 (PORTA), b=3 → 0x400 | (3<<5) | 5 = 0x465. Port bit name RA3.
            Assert.That(Dis(0x465), Is.EqualTo("BCF    PORTA, RA3"));
            // BTFSS f=0x00 (INDF), b=7 → 0x700 | (7<<5) = 0x7E0. INDF has no named bits → 7.
            Assert.That(Dis(0x7E0), Is.EqualTo("BTFSS  INDF, 7"));
            // BTFSC STATUS, Z → 0x600 | (2<<5) | 3 = 0x643. STATUS bit 2 = Z.
            Assert.That(Dis(0x643), Is.EqualTo("BTFSC  STATUS, Z"));
        }

        [Test]
        public void LiteralAndControl_RenderHexAndAddress()
        {
            Assert.That(Dis(0xC42), Is.EqualTo("MOVLW  0x42"));     // MOVLW 0x42
            Assert.That(Dis(0xE0F), Is.EqualTo("ANDLW  0x0f"));     // ANDLW 0x0F
            Assert.That(Dis(0x950), Is.EqualTo("CALL   0x050"));    // CALL 0x50
            Assert.That(Dis(0xB23), Is.EqualTo("GOTO   0x123"));    // GOTO 0x123
            Assert.That(Dis(0x800), Is.EqualTo("RETLW  0x00"));     // RETLW 0
        }

        [Test]
        public void UnknownEncoding_RendersDataWord()
        {
            // 0x001 matches no instruction pattern.
            Assert.That(Dis(0x001), Is.EqualTo("DW 0x001"));
        }

        [Test]
        public void Radix_DrivesNumericPrefix()
        {
            // The 0x.. prefix comes from the radix (NumericPresentation), not a hard-coded
            // string. Switching to CmbHex must change every numeric operand to $..
            _cpu.Disassembler.Numbers = RetroCore.Common.Numeric.NumericPresentation.CmbHex;
            Assert.That(Dis(0xC42), Is.EqualTo("MOVLW  $42"));  // literal
            Assert.That(Dis(0xB23), Is.EqualTo("GOTO   $123")); // address
            Assert.That(Dis(0x030), Is.EqualTo("MOVWF  $10"));  // general-purpose register

            // Back to Hex → 0x..
            _cpu.Disassembler.Numbers = RetroCore.Common.Numeric.NumericPresentation.Hex;
            Assert.That(Dis(0xC42), Is.EqualTo("MOVLW  0x42"));
        }

        [Test]
        public void Radix_DefaultsFromCpuDescription_Hex()
        {
            // The PIC declares [CpuDescription(numericPresentation:"Hex")] → 0x.. by default.
            Assert.That(_cpu.Disassembler.Numbers, Is.EqualTo(RetroCore.Common.Numeric.NumericPresentation.Hex));
        }

        [Test]
        public void GetMnemonicOnly_ReturnsLeadingToken()
        {
            _cpu.LoadProgram(new ushort[] { 0x1FF }); // ADDWF ...
            Assert.That(_cpu.Disassembler.GetMnemonicOnly(0), Is.EqualTo("ADDWF"));
        }

        [Test]
        public void Instructionset_Exposes33Mnemonics()
        {
            // "Only 33 single word instructions to learn" (DS30453D, page 1); Table 10-2, page 50, lists them:
            // 18 for a byte of a file register, 4 for a bit and 11 with a number or for control. A word
            // that is none of them is not in the list.
            Assert.That(_cpu.Instructionset.InstructionCount, Is.EqualTo(33));
        }
    }
}
