// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests that the disassembler produces correct output for each implemented instruction.
    /// Every new instruction MUST have disassembly tests added here.
    /// Uses InstructionFormatter directly with a MockSystemBus.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class DisassemblyTests
    {
        private MockSystemBus _bus;
        private const uint ADDR = 0x1000;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
        }

        /// <summary>
        /// Write an opcode and optional extension words at ADDR.
        /// Returns the formatted disassembly.
        /// </summary>
        private string Disasm(ushort opcode, params ushort[] extensionWords)
        {
            _bus.WriteMemory16(ADDR, opcode);
            for (int i = 0; i < extensionWords.Length; i++)
            {
                _bus.WriteMemory16(ADDR + 2 + (uint)(i * 2), extensionWords[i]);
            }

            string result = InstructionFormatter.Format(opcode, _bus, ADDR, CpuLevel.M68000, out int size);
            Assert.That(size, Is.EqualTo(2 + extensionWords.Length * 2),
                $"Instruction size mismatch for opcode 0x{opcode:X4}");
            return result;
        }

        /// <summary>
        /// Disassemble without strict size check (for instructions with EA-dependent sizes).
        /// </summary>
        private string DisasmNoSizeCheck(ushort opcode, params ushort[] extensionWords)
        {
            _bus.WriteMemory16(ADDR, opcode);
            for (int i = 0; i < extensionWords.Length; i++)
            {
                _bus.WriteMemory16(ADDR + 2 + (uint)(i * 2), extensionWords[i]);
            }

            return InstructionFormatter.Format(opcode, _bus, ADDR, CpuLevel.M68000, out _);
        }

        /// <summary>
        /// Helper to get mnemonic table for tests (replaces old GeneratedDispatch.GetMnemonics).
        /// </summary>
        private static string[] GetMnemonicsForTests(CpuLevel level)
        {
            DispatchTableBuilder.BuildTableAndMnemonics(level, out _, out var mnemonics);
            return mnemonics;
        }

        // ===== NOP =====

        [Test]
        public void Disasm_NOP()
        {
            Assert.That(Disasm(0x4E71), Is.EqualTo("NOP"));
        }

        // ===== RTS / RTE / RTR =====

        [Test]
        public void Disasm_RTS()
        {
            Assert.That(Disasm(0x4E75), Is.EqualTo("RTS"));
        }

        [Test]
        public void Disasm_RTE()
        {
            Assert.That(Disasm(0x4E73), Is.EqualTo("RTE"));
        }

        [Test]
        public void Disasm_RTR()
        {
            Assert.That(Disasm(0x4E77), Is.EqualTo("RTR"));
        }

        // ===== BRA =====

        [Test]
        public void Disasm_BRA_Byte_Positive()
        {
            // BRA.B +4 (from PC+2=0x1002, target=0x1006)
            string result = Disasm(0x6004);
            Assert.That(result, Is.EqualTo("BRA.B $00001006"));
        }

        [Test]
        public void Disasm_BRA_Byte_Negative()
        {
            // BRA.B -2 (0xFE = -2 signed, from PC+2=0x1002, target=0x1000)
            string result = Disasm(0x60FE);
            Assert.That(result, Is.EqualTo("BRA.B $00001000"));
        }

        [Test]
        public void Disasm_BRA_Word()
        {
            // BRA.W with 16-bit displacement 0x0100 (target = 0x1002 + 0x0100 = 0x1102)
            string result = Disasm(0x6000, 0x0100);
            Assert.That(result, Is.EqualTo("BRA.W $00001102"));
        }

        // ===== BSR =====

        [Test]
        public void Disasm_BSR_Byte()
        {
            // BSR.B +8 (target = 0x1002 + 8 = 0x100A)
            string result = Disasm(0x6108);
            Assert.That(result, Is.EqualTo("BSR.B $0000100A"));
        }

        [Test]
        public void Disasm_BSR_Word()
        {
            // BSR.W with displacement 0xFFF0 = -16 (target = 0x1002 + (-16) = 0x0FF2)
            string result = Disasm(0x6100, 0xFFF0);
            Assert.That(result, Is.EqualTo("BSR.W $00000FF2"));
        }

        // ===== Bcc =====

        [Test]
        public void Disasm_BEQ_Byte()
        {
            // BEQ.B +4 (condition 7 = EQ, target = 0x1006)
            string result = Disasm(0x6704);
            Assert.That(result, Is.EqualTo("BEQ.B $00001006"));
        }

        [Test]
        public void Disasm_BNE_Word()
        {
            // BNE.W displacement 0x0020 (condition 6 = NE, target = 0x1022)
            string result = Disasm(0x6600, 0x0020);
            Assert.That(result, Is.EqualTo("BNE.W $00001022"));
        }

        [Test]
        public void Disasm_BMI_Byte()
        {
            // BMI.B -4 (condition 0xB = MI, disp = 0xFC = -4, target = 0x0FFE)
            string result = Disasm(0x6BFC);
            Assert.That(result, Is.EqualTo("BMI.B $00000FFE"));
        }

        [Test]
        public void Disasm_BHI_Byte()
        {
            // BHI.B +10 (condition 2 = HI, target = 0x100C)
            string result = Disasm(0x620A);
            Assert.That(result, Is.EqualTo("BHI.B $0000100C"));
        }

        [Test]
        public void Disasm_BGE_Byte()
        {
            // BGE.B +2 (condition 0xC = GE, target = 0x1004)
            string result = Disasm(0x6C02);
            Assert.That(result, Is.EqualTo("BGE.B $00001004"));
        }

        // ===== JMP =====

        [Test]
        public void Disasm_JMP_AddrIndirect()
        {
            // JMP (A0) = 0x4ED0
            string result = DisasmNoSizeCheck(0x4ED0);
            Assert.That(result, Is.EqualTo("JMP (A0)"));
        }

        [Test]
        public void Disasm_JMP_AbsLong()
        {
            // JMP ($00001234).L = 0x4EF9 + 0x0000 + 0x1234
            string result = DisasmNoSizeCheck(0x4EF9, 0x0000, 0x1234);
            Assert.That(result, Is.EqualTo("JMP ($00001234).L"));
        }

        // ===== JSR =====

        [Test]
        public void Disasm_JSR_AddrIndirect()
        {
            // JSR (A2) = 0x4E92
            string result = DisasmNoSizeCheck(0x4E92);
            Assert.That(result, Is.EqualTo("JSR (A2)"));
        }

        [Test]
        public void Disasm_JSR_AbsShort()
        {
            // JSR ($1000).W = 0x4EB8 + 0x1000
            string result = DisasmNoSizeCheck(0x4EB8, 0x1000);
            Assert.That(result, Is.EqualTo("JSR ($1000).W"));
        }

        // ===== MOVEQ =====

        [Test]
        public void Disasm_MOVEQ()
        {
            // MOVEQ #0,D0 = 0x7000
            string result = Disasm(0x7000);
            Assert.That(result, Is.EqualTo("MOVEQ #0,D0"));
        }

        [Test]
        public void Disasm_MOVEQ_Negative()
        {
            // MOVEQ #-1,D3 = 0x76FF
            string result = Disasm(0x76FF);
            Assert.That(result, Is.EqualTo("MOVEQ #-1,D3"));
        }

        // ===== SWAP =====

        [Test]
        public void Disasm_SWAP()
        {
            // SWAP D2 = 0x4842
            string result = Disasm(0x4842);
            Assert.That(result, Is.EqualTo("SWAP D2"));
        }

        // ===== EXT =====

        [Test]
        public void Disasm_EXT_Word()
        {
            // EXT.W D1 = 0x4881
            string result = Disasm(0x4881);
            Assert.That(result, Is.EqualTo("EXT.W D1"));
        }

        [Test]
        public void Disasm_EXT_Long()
        {
            // EXT.L D5 = 0x48C5
            string result = Disasm(0x48C5);
            Assert.That(result, Is.EqualTo("EXT.L D5"));
        }

        // ===== UNLK =====

        [Test]
        public void Disasm_UNLK()
        {
            // UNLK A6 = 0x4E5E
            string result = Disasm(0x4E5E);
            Assert.That(result, Is.EqualTo("UNLK A6"));
        }

        // ===== LINK =====

        [Test]
        public void Disasm_LINK()
        {
            // LINK A6,#$FFF8 = 0x4E56 + 0xFFF8
            string result = Disasm(0x4E56, 0xFFF8);
            Assert.That(result, Is.EqualTo("LINK A6,#$FFF8"));
        }

        [Test]
        public void Disasm_LINKL()
        {
            // LINK.L A6,#$FFFFFF00 = 0x480E + 0xFFFF + 0xFF00 (32-bit displacement -256)
            // Need to use DisasmNoSizeCheck since the formatter handles size internally
            _bus.WriteMemory16(ADDR, 0x480E);
            _bus.WriteMemory16(ADDR + 2, 0xFFFF);
            _bus.WriteMemory16(ADDR + 4, 0xFF00);
            string result = InstructionFormatter.Format(0x480E, _bus, ADDR, CpuLevel.M68020, out int size);
            Assert.That(size, Is.EqualTo(6), "LINK.L should be 6 bytes");
            Assert.That(result, Is.EqualTo("LINK.L A6,#$FFFFFF00"));
        }

        [Test]
        public void Disasm_LINKL_A0()
        {
            // LINK.L A0,#$00000100 = 0x4808 + 0x0000 + 0x0100
            _bus.WriteMemory16(ADDR, 0x4808);
            _bus.WriteMemory16(ADDR + 2, 0x0000);
            _bus.WriteMemory16(ADDR + 4, 0x0100);
            string result = InstructionFormatter.Format(0x4808, _bus, ADDR, CpuLevel.M68020, out int size);
            Assert.That(size, Is.EqualTo(6), "LINK.L should be 6 bytes");
            Assert.That(result, Is.EqualTo("LINK.L A0,#$00000100"));
        }

        // ===== CLR =====

        [Test]
        public void Disasm_CLR_Byte_DataReg()
        {
            // CLR.B D0 = 0x4200
            string result = DisasmNoSizeCheck(0x4200);
            Assert.That(result, Is.EqualTo("CLR.B D0"));
        }

        [Test]
        public void Disasm_CLR_Word_AddrInd()
        {
            // CLR.W (A3) = 0x4253
            string result = DisasmNoSizeCheck(0x4253);
            Assert.That(result, Is.EqualTo("CLR.W (A3)"));
        }

        // ===== NEG =====

        [Test]
        public void Disasm_NEG_Long_DataReg()
        {
            // NEG.L D4 = 0x4484
            string result = DisasmNoSizeCheck(0x4484);
            Assert.That(result, Is.EqualTo("NEG.L D4"));
        }

        // ===== ADD =====

        [Test]
        public void Disasm_ADD_Byte_EAtoReg()
        {
            // ADD.B D1,D2 = opcode: Dn is source, D2 is dest
            // ADD.B (A0),D3 = 0xD610
            string result = DisasmNoSizeCheck(0xD610);
            Assert.That(result, Is.EqualTo("ADD.B (A0),D3"));
        }

        [Test]
        public void Disasm_ADD_Word_RegToEA()
        {
            // ADD.W D5,(A1) = 0xDB51
            string result = DisasmNoSizeCheck(0xDB51);
            Assert.That(result, Is.EqualTo("ADD.W D5,(A1)"));
        }

        // ===== SUB =====

        [Test]
        public void Disasm_SUB_Long_EAtoReg()
        {
            // SUB.L D0,D1 = 0x9280
            string result = DisasmNoSizeCheck(0x9280);
            Assert.That(result, Is.EqualTo("SUB.L D0,D1"));
        }

        // ===== CMP =====

        [Test]
        public void Disasm_CMP_Word()
        {
            // CMP.W D3,D0 = 0xB043
            string result = DisasmNoSizeCheck(0xB043);
            Assert.That(result, Is.EqualTo("CMP.W D3,D0"));
        }

        // ===== LEA =====

        [Test]
        public void Disasm_LEA_Displacement()
        {
            // LEA ($0010,A5),A0 = 0x41ED + 0x0010
            string result = DisasmNoSizeCheck(0x41ED, 0x0010);
            Assert.That(result, Is.EqualTo("LEA ($0010,A5),A0"));
        }

        // ===== EXG =====

        [Test]
        public void Disasm_EXG_DataData()
        {
            // EXG D0,D1 = 0xC141
            string result = Disasm(0xC141);
            Assert.That(result, Is.EqualTo("EXG D0,D1"));
        }

        [Test]
        public void Disasm_EXG_AddrAddr()
        {
            // EXG A0,A1 = 0xC149
            string result = Disasm(0xC149);
            Assert.That(result, Is.EqualTo("EXG A0,A1"));
        }

        [Test]
        public void Disasm_EXG_DataAddr()
        {
            // EXG D0,A0 = 0xC188
            string result = Disasm(0xC188);
            Assert.That(result, Is.EqualTo("EXG D0,A0"));
        }

        // ===== PEA =====

        [Test]
        public void Disasm_PEA_AddrIndirect()
        {
            // PEA (A2) = 0x4852
            string result = DisasmNoSizeCheck(0x4852);
            Assert.That(result, Is.EqualTo("PEA (A2)"));
        }

        // ===== MUL / DIV =====

        [Test]
        public void Disasm_MULU()
        {
            // MULU.W D0,D1 = 0xC2C0
            string result = DisasmNoSizeCheck(0xC2C0);
            Assert.That(result, Is.EqualTo("MULU.W D0,D1"));
        }

        [Test]
        public void Disasm_DIVS()
        {
            // DIVS.W D2,D3 = 0x87C2
            string result = DisasmNoSizeCheck(0x87C2);
            Assert.That(result, Is.EqualTo("DIVS.W D2,D3"));
        }

        // ===== Verify mnemonic table lookup works for known opcodes =====

        [Test]
        public void MnemonicTable_NOP_IsNOP()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            Assert.That(mnemonics[0x4E71], Is.EqualTo("NOP"));
        }

        [Test]
        public void MnemonicTable_RTS_IsRTS()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            Assert.That(mnemonics[0x4E75], Is.EqualTo("RTS"));
        }

        [Test]
        public void MnemonicTable_BRA_IsBRA()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            Assert.That(mnemonics[0x6004], Is.EqualTo("BRA"));
        }

        [Test]
        public void MnemonicTable_Bcc_IsBcc()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            // BEQ.B +4 = 0x6704 — should be Bcc (not BRA or BSR)
            Assert.That(mnemonics[0x6704], Is.EqualTo("Bcc"));
        }

        [Test]
        public void MnemonicTable_BSR_IsBSR()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            Assert.That(mnemonics[0x6108], Is.EqualTo("BSR"));
        }

        [Test]
        public void MnemonicTable_InvalidEA_IsILLEGAL()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            // CLR.B A0 (0x4208) should be ILLEGAL due to ValidEA filtering
            Assert.That(mnemonics[0x4208], Is.EqualTo("ILLEGAL"));
        }

        // ===== AND =====

        [Test]
        public void Disasm_AND_Byte_EAtoReg()
        {
            // AND.B (A0),D3 = 0xC610
            string result = DisasmNoSizeCheck(0xC610);
            Assert.That(result, Is.EqualTo("AND.B (A0),D3"));
        }

        [Test]
        public void Disasm_AND_Word_RegToEA()
        {
            // AND.W D5,(A1) = 0xCB51
            string result = DisasmNoSizeCheck(0xCB51);
            Assert.That(result, Is.EqualTo("AND.W D5,(A1)"));
        }

        // ===== OR =====

        [Test]
        public void Disasm_OR_Long_EAtoReg()
        {
            // OR.L D0,D1 = 0x8280
            string result = DisasmNoSizeCheck(0x8280);
            Assert.That(result, Is.EqualTo("OR.L D0,D1"));
        }

        [Test]
        public void Disasm_OR_Byte_RegToEA()
        {
            // OR.B D2,(A3) = 0x8513
            string result = DisasmNoSizeCheck(0x8513);
            Assert.That(result, Is.EqualTo("OR.B D2,(A3)"));
        }

        // ===== EOR =====

        [Test]
        public void Disasm_EOR_Word_DnToEA()
        {
            // EOR.W D4,D0 = 0xB940 (Dn to Dn)
            string result = DisasmNoSizeCheck(0xB940);
            Assert.That(result, Is.EqualTo("EOR.W D4,D0"));
        }

        [Test]
        public void Disasm_EOR_Long_DnToMem()
        {
            // EOR.L D1,(A2) = 0xB392
            string result = DisasmNoSizeCheck(0xB392);
            Assert.That(result, Is.EqualTo("EOR.L D1,(A2)"));
        }

        // ===== NOT =====

        [Test]
        public void Disasm_NOT_Byte_DataReg()
        {
            // NOT.B D5 = 0x4605
            string result = DisasmNoSizeCheck(0x4605);
            Assert.That(result, Is.EqualTo("NOT.B D5"));
        }

        [Test]
        public void Disasm_NOT_Word_AddrInd()
        {
            // NOT.W (A0) = 0x4650
            string result = DisasmNoSizeCheck(0x4650);
            Assert.That(result, Is.EqualTo("NOT.W (A0)"));
        }

        // ===== ANDI =====

        [Test]
        public void Disasm_ANDI_Byte()
        {
            // ANDI.B #$0F,D3 = 0x0203 + 0x000F
            string result = DisasmNoSizeCheck(0x0203, 0x000F);
            Assert.That(result, Is.EqualTo("ANDI.B #$0F,D3"));
        }

        // ===== ORI =====

        [Test]
        public void Disasm_ORI_Word()
        {
            // ORI.W #$FF00,D0 = 0x0040 + 0xFF00
            string result = DisasmNoSizeCheck(0x0040, 0xFF00);
            Assert.That(result, Is.EqualTo("ORI.W #$FF00,D0"));
        }

        // ===== EORI =====

        [Test]
        public void Disasm_EORI_Long()
        {
            // EORI.L #$12345678,D2 = 0x0A82 + 0x1234 + 0x5678
            string result = DisasmNoSizeCheck(0x0A82, 0x1234, 0x5678);
            Assert.That(result, Is.EqualTo("EORI.L #$12345678,D2"));
        }

        // ===== ANDI/ORI/EORI to CCR =====

        [Test]
        public void Disasm_ANDI_CCR()
        {
            // ANDI #$1F,CCR = 0x023C + 0x001F
            string result = Disasm(0x023C, 0x001F);
            Assert.That(result, Is.EqualTo("ANDI #$1F,CCR"));
        }

        [Test]
        public void Disasm_ORI_CCR()
        {
            // ORI #$10,CCR = 0x003C + 0x0010
            string result = Disasm(0x003C, 0x0010);
            Assert.That(result, Is.EqualTo("ORI #$10,CCR"));
        }

        [Test]
        public void Disasm_EORI_CCR()
        {
            // EORI #$04,CCR = 0x0A3C + 0x0004
            string result = Disasm(0x0A3C, 0x0004);
            Assert.That(result, Is.EqualTo("EORI #$04,CCR"));
        }

        // ===== ANDI/ORI/EORI to SR =====

        [Test]
        public void Disasm_ANDI_SR()
        {
            // ANDI #$F8FF,SR = 0x027C + 0xF8FF
            string result = Disasm(0x027C, 0xF8FF);
            Assert.That(result, Is.EqualTo("ANDI #$F8FF,SR"));
        }

        [Test]
        public void Disasm_ORI_SR()
        {
            // ORI #$0700,SR = 0x007C + 0x0700
            string result = Disasm(0x007C, 0x0700);
            Assert.That(result, Is.EqualTo("ORI #$0700,SR"));
        }

        [Test]
        public void Disasm_EORI_SR()
        {
            // EORI #$2000,SR = 0x0A7C + 0x2000
            string result = Disasm(0x0A7C, 0x2000);
            Assert.That(result, Is.EqualTo("EORI #$2000,SR"));
        }

        // ===== Mnemonic table: AND/OR/EOR ValidEA filtering =====

        [Test]
        public void MnemonicTable_AND_Byte_An_IsILLEGAL()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            // AND.B A0,D0 (0xC008) should be ILLEGAL — byte AND does not allow An source
            Assert.That(mnemonics[0xC008], Is.EqualTo("ILLEGAL"));
        }

        [Test]
        public void MnemonicTable_NOT_An_IsILLEGAL()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            // NOT.B A0 (0x4608) should be ILLEGAL — NOT only allows DataAlterable
            Assert.That(mnemonics[0x4608], Is.EqualTo("ILLEGAL"));
        }

        // ===== TST =====

        [Test]
        public void Disasm_TST_Byte_DataReg()
        {
            // TST.B D0 = 0x4A00
            string result = DisasmNoSizeCheck(0x4A00);
            Assert.That(result, Is.EqualTo("TST.B D0"));
        }

        [Test]
        public void Disasm_TST_Word_AddrInd()
        {
            // TST.W (A3) = 0x4A53
            string result = DisasmNoSizeCheck(0x4A53);
            Assert.That(result, Is.EqualTo("TST.W (A3)"));
        }

        [Test]
        public void Disasm_TST_Long_DataReg()
        {
            // TST.L D4 = 0x4A84
            string result = DisasmNoSizeCheck(0x4A84);
            Assert.That(result, Is.EqualTo("TST.L D4"));
        }

        [Test]
        public void MnemonicTable_TST_An_IsILLEGAL()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            // TST.B A0 (0x4A08) should be ILLEGAL — TST uses DataAlterable (no An)
            Assert.That(mnemonics[0x4A08], Is.EqualTo("ILLEGAL"));
        }

        // ===== Scc =====

        [Test]
        public void Disasm_ST_DataReg()
        {
            // ST D0 (condition T=0x0): 0101_0000_11_000_000 = 0x50C0
            string result = DisasmNoSizeCheck(0x50C0);
            Assert.That(result, Is.EqualTo("ST D0"));
        }

        [Test]
        public void Disasm_SF_DataReg()
        {
            // SF D3 (condition F=0x1): 0101_0001_11_000_011 = 0x51C3
            string result = DisasmNoSizeCheck(0x51C3);
            Assert.That(result, Is.EqualTo("SF D3"));
        }

        [Test]
        public void Disasm_SNE_AddrInd()
        {
            // SNE (A0) (condition NE=0x6): 0101_0110_11_010_000 = 0x56D0
            string result = DisasmNoSizeCheck(0x56D0);
            Assert.That(result, Is.EqualTo("SNE (A0)"));
        }

        [Test]
        public void Disasm_SEQ_DataReg()
        {
            // SEQ D2 (condition EQ=0x7): 0101_0111_11_000_010 = 0x57C2
            string result = DisasmNoSizeCheck(0x57C2);
            Assert.That(result, Is.EqualTo("SEQ D2"));
        }

        [Test]
        public void MnemonicTable_Scc_IsScc()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            // ST D0 = 0x50C0
            Assert.That(mnemonics[0x50C0], Is.EqualTo("Scc"));
        }

        // ===== DBcc =====

        [Test]
        public void Disasm_DBF_Positive()
        {
            // DBF D0 (condition F=0x1): 0101_0001_11001_000 = 0x51C8
            // displacement +0x0010, target = 0x1002 + 0x10 = 0x1012
            string result = Disasm(0x51C8, 0x0010);
            Assert.That(result, Is.EqualTo("DBF D0,$00001012"));
        }

        [Test]
        public void Disasm_DBNE_Negative()
        {
            // DBNE D3 (condition NE=0x6): 0101_0110_11001_011 = 0x56CB
            // displacement 0xFFF0 = -16, target = 0x1002 + (-16) = 0x0FF2
            string result = Disasm(0x56CB, 0xFFF0);
            Assert.That(result, Is.EqualTo("DBNE D3,$00000FF2"));
        }

        [Test]
        public void Disasm_DBEQ()
        {
            // DBEQ D7 (condition EQ=0x7): 0101_0111_11001_111 = 0x57CF
            // displacement +4, target = 0x1002 + 4 = 0x1006
            string result = Disasm(0x57CF, 0x0004);
            Assert.That(result, Is.EqualTo("DBEQ D7,$00001006"));
        }

        [Test]
        public void MnemonicTable_DBcc_IsDBcc()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            // DBF D0 = 0x51C8
            Assert.That(mnemonics[0x51C8], Is.EqualTo("DBcc"));
        }

        // ===== BTST =====

        [Test]
        public void Disasm_BTST_Dynamic_DataReg()
        {
            // BTST D0,D3 (dynamic): 0000 000 100 000 011 = 0x0103
            string result = DisasmNoSizeCheck(0x0103);
            Assert.That(result, Is.EqualTo("BTST D0,D3"));
        }

        [Test]
        public void Disasm_BTST_Dynamic_AddrInd()
        {
            // BTST D2,(A0) (dynamic): 0000 010 100 010 000 = 0x0510
            string result = DisasmNoSizeCheck(0x0510);
            Assert.That(result, Is.EqualTo("BTST D2,(A0)"));
        }

        [Test]
        public void Disasm_BTST_Static_DataReg()
        {
            // BTST #5,D0 (static): 0000 1000 00 000 000 = 0x0800 + ext 0x0005
            string result = Disasm(0x0800, 0x0005);
            Assert.That(result, Is.EqualTo("BTST #5,D0"));
        }

        [Test]
        public void Disasm_BTST_Static_AddrInd()
        {
            // BTST #3,(A1) (static): 0000 1000 00 010 001 = 0x0811 + ext 0x0003
            string result = Disasm(0x0811, 0x0003);
            Assert.That(result, Is.EqualTo("BTST #3,(A1)"));
        }

        [Test]
        public void MnemonicTable_BTST_Dynamic_IsBTST()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            Assert.That(mnemonics[0x0103], Is.EqualTo("BTST"));
        }

        [Test]
        public void MnemonicTable_BTST_Static_IsBTST()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            Assert.That(mnemonics[0x0800], Is.EqualTo("BTST"));
        }

        // ===== BCHG =====

        [Test]
        public void Disasm_BCHG_Dynamic_DataReg()
        {
            // BCHG D1,D5 (dynamic): 0000 001 101 000 101 = 0x0345
            string result = DisasmNoSizeCheck(0x0345);
            Assert.That(result, Is.EqualTo("BCHG D1,D5"));
        }

        [Test]
        public void Disasm_BCHG_Static_DataReg()
        {
            // BCHG #7,D2 (static): 0000 1000 01 000 010 = 0x0842 + ext 0x0007
            string result = Disasm(0x0842, 0x0007);
            Assert.That(result, Is.EqualTo("BCHG #7,D2"));
        }

        // ===== BCLR =====

        [Test]
        public void Disasm_BCLR_Dynamic_AddrInd()
        {
            // BCLR D3,(A2) (dynamic): 0000 011 110 010 010 = 0x0792
            string result = DisasmNoSizeCheck(0x0792);
            Assert.That(result, Is.EqualTo("BCLR D3,(A2)"));
        }

        [Test]
        public void Disasm_BCLR_Static_DataReg()
        {
            // BCLR #0,D4 (static): 0000 1000 10 000 100 = 0x0884 + ext 0x0000
            string result = Disasm(0x0884, 0x0000);
            Assert.That(result, Is.EqualTo("BCLR #0,D4"));
        }

        // ===== BSET =====

        [Test]
        public void Disasm_BSET_Dynamic_DataReg()
        {
            // BSET D4,D6 (dynamic): 0000 100 111 000 110 = 0x09C6
            string result = DisasmNoSizeCheck(0x09C6);
            Assert.That(result, Is.EqualTo("BSET D4,D6"));
        }

        [Test]
        public void Disasm_BSET_Static_AddrInd()
        {
            // BSET #2,(A0) (static): 0000 1000 11 010 000 = 0x08D0 + ext 0x0002
            string result = Disasm(0x08D0, 0x0002);
            Assert.That(result, Is.EqualTo("BSET #2,(A0)"));
        }

        // ===== ASL =====

        [Test]
        public void Disasm_ASL_Byte_Imm()
        {
            // ASL.B #3,D2: 1110 011 0 00 0 00 010 = 0xE702
            string result = Disasm(0xE702);
            Assert.That(result, Is.EqualTo("ASL.B #3,D2"));
        }

        [Test]
        public void Disasm_ASL_Byte_Imm_Count8()
        {
            // ASL.B #8,D0 (count 0 means 8): 1110 000 0 00 0 00 000 = 0xE100
            string result = Disasm(0xE100);
            Assert.That(result, Is.EqualTo("ASL.B #8,D0"));
        }

        [Test]
        public void Disasm_ASL_Word_Imm()
        {
            // ASL.W #5,D4: 1110 101 0 01 0 00 100 = 0xEB44
            string result = Disasm(0xEB44);
            Assert.That(result, Is.EqualTo("ASL.W #5,D4"));
        }

        [Test]
        public void Disasm_ASL_Long_Imm()
        {
            // ASL.L #1,D7: 1110 001 0 10 0 00 111 = 0xE387
            string result = Disasm(0xE387);
            Assert.That(result, Is.EqualTo("ASL.L #1,D7"));
        }

        [Test]
        public void Disasm_ASL_Byte_Reg()
        {
            // ASL.B D3,D1: 1110 011 0 00 1 00 001 = 0xE721
            string result = Disasm(0xE721);
            Assert.That(result, Is.EqualTo("ASL.B D3,D1"));
        }

        [Test]
        public void Disasm_ASL_Word_Reg()
        {
            // ASL.W D0,D5: 1110 000 0 01 1 00 101 = 0xE165
            string result = Disasm(0xE165);
            Assert.That(result, Is.EqualTo("ASL.W D0,D5"));
        }

        [Test]
        public void Disasm_ASL_Long_Reg()
        {
            // ASL.L D7,D3: 1110 111 0 10 1 00 011 = 0xEFA3
            string result = Disasm(0xEFA3);
            Assert.That(result, Is.EqualTo("ASL.L D7,D3"));
        }

        [Test]
        public void Disasm_ASL_Mem_AddrInd()
        {
            // ASL.W (A2): 1110 000 1 11 010 010 = 0xE1D2
            string result = Disasm(0xE1D2);
            Assert.That(result, Is.EqualTo("ASL.W (A2)"));
        }

        [Test]
        public void Disasm_ASL_Mem_PostInc()
        {
            // ASL.W (A3)+: 1110 000 1 11 011 011 = 0xE1DB
            string result = Disasm(0xE1DB);
            Assert.That(result, Is.EqualTo("ASL.W (A3)+"));
        }

        [Test]
        public void Disasm_ASL_Mem_AbsShort()
        {
            // ASL.W ($1234).W: 1110 000 1 11 111 000 = 0xE1F8 + ext 0x1234
            string result = Disasm(0xE1F8, 0x1234);
            Assert.That(result, Is.EqualTo("ASL.W ($1234).W"));
        }

        // ===== TRAP =====

        [Test]
        public void Disasm_TRAP_0()
        {
            // TRAP #0: 0100 1110 0100 0000 = 0x4E40
            string result = Disasm(0x4E40);
            Assert.That(result, Is.EqualTo("TRAP #0"));
        }

        [Test]
        public void Disasm_TRAP_15()
        {
            // TRAP #15: 0100 1110 0100 1111 = 0x4E4F
            string result = Disasm(0x4E4F);
            Assert.That(result, Is.EqualTo("TRAP #15"));
        }

        // ===== TRAPV =====

        [Test]
        public void Disasm_TRAPV()
        {
            // TRAPV: 0100 1110 0111 0110 = 0x4E76
            string result = Disasm(0x4E76);
            Assert.That(result, Is.EqualTo("TRAPV"));
        }

        // ===== STOP =====

        [Test]
        public void Disasm_STOP()
        {
            // STOP #$2700: 0100 1110 0111 0010 = 0x4E72 + ext 0x2700
            string result = Disasm(0x4E72, 0x2700);
            Assert.That(result, Is.EqualTo("STOP #$2700"));
        }

        // ===== MOVESR (MOVE from/to SR, to CCR) =====

        [Test]
        public void Disasm_MOVE_FromSR_Dn()
        {
            // MOVE.W SR,D0: 0100 0000 1100 0000 = 0x40C0
            string result = DisasmNoSizeCheck(0x40C0);
            Assert.That(result, Is.EqualTo("MOVE.W SR,D0"));
        }

        [Test]
        public void Disasm_MOVE_ToCCR_Imm()
        {
            // MOVE.W #$00FF,CCR: 0x44FC + ext 0x00FF
            string result = DisasmNoSizeCheck(0x44FC, 0x00FF);
            Assert.That(result, Is.EqualTo("MOVE.W #$00FF,CCR"));
        }

        [Test]
        public void Disasm_MOVE_ToSR_Dn()
        {
            // MOVE.W D0,SR: 0100 0110 1100 0000 = 0x46C0
            string result = DisasmNoSizeCheck(0x46C0);
            Assert.That(result, Is.EqualTo("MOVE.W D0,SR"));
        }

        // ===== MOVE_USP =====

        [Test]
        public void Disasm_MOVE_ToUSP()
        {
            // MOVE A3,USP: 0100 1110 0110 0011 = 0x4E63
            string result = Disasm(0x4E63);
            Assert.That(result, Is.EqualTo("MOVE.L A3,USP"));
        }

        [Test]
        public void Disasm_MOVE_FromUSP()
        {
            // MOVE USP,A5: 0100 1110 0110 1101 = 0x4E6D
            string result = Disasm(0x4E6D);
            Assert.That(result, Is.EqualTo("MOVE.L USP,A5"));
        }

        // ===== 68010+ Instructions =====

        /// <summary>
        /// Disassemble at 68010 level without strict size check.
        /// </summary>
        private string Disasm010(ushort opcode, params ushort[] extensionWords)
        {
            _bus.WriteMemory16(ADDR, opcode);
            for (int i = 0; i < extensionWords.Length; i++)
            {
                _bus.WriteMemory16(ADDR + 2 + (uint)(i * 2), extensionWords[i]);
            }
            return InstructionFormatter.Format(opcode, _bus, ADDR, CpuLevel.M68010, out _);
        }

        // ===== MOVEC =====

        [Test]
        public void Disasm_MOVEC_VBR_ToD0()
        {
            // MOVEC VBR,D0: 0x4E7A + ext word (D0=reg 0, VBR=0x801)
            // ext word = (0 << 12) | 0x801 = 0x0801
            string result = Disasm010(0x4E7A, 0x0801);
            Assert.That(result, Is.EqualTo("MOVEC VBR,D0"));
        }

        [Test]
        public void Disasm_MOVEC_A3_ToVBR()
        {
            // MOVEC A3,VBR: 0x4E7B + ext word (A3=reg 11, VBR=0x801)
            // ext word = (11 << 12) | 0x801 = 0xB801
            string result = Disasm010(0x4E7B, 0xB801);
            Assert.That(result, Is.EqualTo("MOVEC A3,VBR"));
        }

        [Test]
        public void Disasm_MOVEC_SFC_ToD2()
        {
            // MOVEC SFC,D2: 0x4E7A + ext word (D2=reg 2, SFC=0x000)
            // ext word = (2 << 12) | 0x000 = 0x2000
            string result = Disasm010(0x4E7A, 0x2000);
            Assert.That(result, Is.EqualTo("MOVEC SFC,D2"));
        }

        [Test]
        public void Disasm_MOVEC_D5_ToDFC()
        {
            // MOVEC D5,DFC: 0x4E7B + ext word (D5=reg 5, DFC=0x001)
            // ext word = (5 << 12) | 0x001 = 0x5001
            string result = Disasm010(0x4E7B, 0x5001);
            Assert.That(result, Is.EqualTo("MOVEC D5,DFC"));
        }

        // ===== RTD =====

        [Test]
        public void Disasm_RTD_Positive()
        {
            // RTD #8: 0x4E74 + ext 0x0008
            string result = Disasm010(0x4E74, 0x0008);
            Assert.That(result, Is.EqualTo("RTD #8"));
        }

        [Test]
        public void Disasm_RTD_Negative()
        {
            // RTD #-4: 0x4E74 + ext 0xFFFC
            string result = Disasm010(0x4E74, 0xFFFC);
            Assert.That(result, Is.EqualTo("RTD #-4"));
        }

        // ===== BKPT =====

        [Test]
        public void Disasm_BKPT_0()
        {
            // BKPT #0: 0100 1000 0100 1000 = 0x4848
            string result = Disasm010(0x4848);
            Assert.That(result, Is.EqualTo("BKPT #0"));
        }

        [Test]
        public void Disasm_BKPT_7()
        {
            // BKPT #7: 0100 1000 0100 1111 = 0x484F
            string result = Disasm010(0x484F);
            Assert.That(result, Is.EqualTo("BKPT #7"));
        }

        // ===== Mnemonic Table Checks for 68010+ =====

        [Test]
        public void MnemonicTable_68010_HasMOVEC()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68010);
            Assert.That(mnemonics[0x4E7A], Is.EqualTo("MOVEC"));
            Assert.That(mnemonics[0x4E7B], Is.EqualTo("MOVEC"));
        }

        [Test]
        public void MnemonicTable_68010_HasRTD()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68010);
            Assert.That(mnemonics[0x4E74], Is.EqualTo("RTD"));
        }

        [Test]
        public void MnemonicTable_68010_HasBKPT()
        {
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68010);
            Assert.That(mnemonics[0x4848], Is.EqualTo("BKPT"));
        }

        [Test]
        public void MnemonicTable_68000_NoMOVEC()
        {
            // MOVEC should be ILLEGAL on 68000
            string[] mnemonics = GetMnemonicsForTests(CpuLevel.M68000);
            Assert.That(mnemonics[0x4E7A], Is.EqualTo("ILLEGAL"));
            Assert.That(mnemonics[0x4E7B], Is.EqualTo("ILLEGAL"));
        }

        [Test]
        public void MnemonicTable_68010_InheritsAll68000Instructions()
        {
            // 68010 should have all 68000 instructions
            string[] mnemonics000 = GetMnemonicsForTests(CpuLevel.M68000);
            string[] mnemonics010 = GetMnemonicsForTests(CpuLevel.M68010);

            // NOP, RTS, TRAP should still be there
            Assert.That(mnemonics010[0x4E71], Is.EqualTo("NOP"));
            Assert.That(mnemonics010[0x4E75], Is.EqualTo("RTS"));
            Assert.That(mnemonics010[0x4E40], Is.EqualTo("TRAP"));

            // ADD, MOVE, etc. should be inherited
            Assert.That(mnemonics010[0xD000], Is.EqualTo(mnemonics000[0xD000])); // ADD
        }
    }
}
