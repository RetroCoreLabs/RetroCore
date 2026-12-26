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
    /// Single-step tests for 6809 8-bit and 16-bit accumulator instructions
    /// (<c>LDA/LDB/LDD/STA/STB/STD/ADDA/SUBA/CMPA/ANDA/ORA/EORA</c> and
    /// friends). Each test loads opcode + operand bytes, executes one
    /// instruction, and asserts register / flag / memory / cycle state.
    /// </summary>
    [TestFixture]
    public class CpuMC6809InstructionTests_Accumulator : CpuMC6809TestFixture
    {
        [Test]
        public void NOP_Advances_PC_By_One()
        {
            int cycles = LoadAndExecute(0x12); // NOP
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0401));
            Assert.That(cycles, Is.EqualTo(2));
        }

        [Test]
        public void LDA_Immediate_LoadsValue()
        {
            int cycles = LoadAndExecute(0x86, 0x42); // LDA #$42
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(cpu.Registers.CC_N, Is.False);
            Assert.That(cpu.Registers.CC_Z, Is.False);
            Assert.That(cpu.Registers.CC_V, Is.False);
            Assert.That(cycles, Is.EqualTo(2));
        }

        [Test]
        public void LDA_Immediate_Zero_SetsZFlag()
        {
            LoadAndExecute(0x86, 0x00);
            Assert.That(cpu.Registers.CC_Z, Is.True);
            Assert.That(cpu.Registers.CC_N, Is.False);
        }

        [Test]
        public void LDA_Immediate_Negative_SetsNFlag()
        {
            LoadAndExecute(0x86, 0x80);
            Assert.That(cpu.Registers.CC_N, Is.True);
            Assert.That(cpu.Registers.CC_Z, Is.False);
        }

        [Test]
        public void NEGB_Of80_SetsNVandC_AndKeepsValue()
        {
            // MC6809 datasheet, NEG: V set when the operand was $80, C set unless the operand was 0, N and Z from
            // the result ($80). Start with C, N and V clear and Z set so stale flags would show.
            cpu.Registers.B = 0x80;
            cpu.Registers.CC_C = false;
            cpu.Registers.CC_N = false;
            cpu.Registers.CC_V = false;
            cpu.Registers.CC_Z = true;
            LoadAndExecute(0x50); // NEGB
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0x80));
            Assert.That(cpu.Registers.CC_C, Is.True, "a borrow: the operand was not 0");
            Assert.That(cpu.Registers.CC_V, Is.True);
            Assert.That(cpu.Registers.CC_N, Is.True);
            Assert.That(cpu.Registers.CC_Z, Is.False);
        }

        [Test]
        public void NEGB_ThenSBCA_GivesBytesLeftInSector()
        {
            // The NitrOS-9 RBF sequence: CLRA; LDB offset; NEGB; SBCA #$FF gives D = 256 - offset.
            // Offset $80 must give $0080.
            cpu.Registers.A = 0x00;
            cpu.Registers.B = 0x80;
            cpu.Registers.CC_C = false;
            LoadAndExecute(0x50, 0x82, 0xFF); // NEGB ; SBCA #$FF
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.D, Is.EqualTo((ushort)0x0080));
        }

        [Test]
        public void NEGA_OfZero_ClearsCarry_SetsZ()
        {
            cpu.Registers.A = 0x00;
            cpu.Registers.CC_C = true;
            LoadAndExecute(0x40); // NEGA
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.CC_C, Is.False);
            Assert.That(cpu.Registers.CC_Z, Is.True);
            Assert.That(cpu.Registers.CC_V, Is.False);
        }

        [Test]
        public void LDB_Immediate_LoadsValue()
        {
            int cycles = LoadAndExecute(0xC6, 0x7F);
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0x7F));
            Assert.That(cycles, Is.EqualTo(2));
        }

        [Test]
        public void LDD_ImmediateW_LoadsBigEndian()
        {
            // 6809 is big-endian — operand 0x12 0x34 => D = 0x1234.
            LoadAndExecute(0xCC, 0x12, 0x34);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x12));
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0x34));
            Assert.That(cpu.Registers.D, Is.EqualTo((ushort)0x1234));
        }

        [Test]
        public void STA_Extended_WritesToMemory()
        {
            cpu.Registers.A = 0xAA;
            // STA $2000 — big-endian address on the wire.
            LoadAndExecute(0xB7, 0x20, 0x00);
            Assert.That(bus.Memory[0x2000], Is.EqualTo((byte)0xAA));
        }

        [Test]
        public void STD_Extended_WritesBigEndian()
        {
            cpu.Registers.D = 0xCAFE;
            LoadAndExecute(0xFD, 0x20, 0x00);
            Assert.That(bus.Memory[0x2000], Is.EqualTo((byte)0xCA));
            Assert.That(bus.Memory[0x2001], Is.EqualTo((byte)0xFE));
        }

        [Test]
        public void ADDA_Immediate_PerformsAddition()
        {
            cpu.Registers.A = 0x10;
            LoadAndExecute(0x8B, 0x05); // ADDA #$05
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x15));
            Assert.That(cpu.Registers.CC_C, Is.False);
            Assert.That(cpu.Registers.CC_V, Is.False);
        }

        [Test]
        public void ADDA_Immediate_SetsCarryOnOverflow()
        {
            cpu.Registers.A = 0xFF;
            LoadAndExecute(0x8B, 0x02);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x01));
            Assert.That(cpu.Registers.CC_C, Is.True, "Carry should set when 8-bit addition overflows.");
        }

        [Test]
        public void ADDA_Immediate_SetsVFlagOnSignedOverflow()
        {
            cpu.Registers.A = 0x7F;
            LoadAndExecute(0x8B, 0x01);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x80));
            Assert.That(cpu.Registers.CC_V, Is.True);
            Assert.That(cpu.Registers.CC_N, Is.True);
        }

        [Test]
        public void SUBA_Immediate_PerformsSubtraction()
        {
            cpu.Registers.A = 0x10;
            LoadAndExecute(0x80, 0x05); // SUBA #$05
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x0B));
            Assert.That(cpu.Registers.CC_C, Is.False);
        }

        [Test]
        public void SUBA_Immediate_BorrowSetsCarry()
        {
            cpu.Registers.A = 0x00;
            LoadAndExecute(0x80, 0x01);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.CC_C, Is.True);
            Assert.That(cpu.Registers.CC_N, Is.True);
        }

        [Test]
        public void CMPA_Immediate_DoesNotModifyA_ButSetsFlags()
        {
            cpu.Registers.A = 0x30;
            LoadAndExecute(0x81, 0x30); // CMPA #$30 — equal, Z=1
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x30));
            Assert.That(cpu.Registers.CC_Z, Is.True);
            Assert.That(cpu.Registers.CC_C, Is.False);
        }

        [Test]
        public void ANDA_Immediate_PerformsBitwiseAnd()
        {
            cpu.Registers.A = 0xF0;
            LoadAndExecute(0x84, 0x0F);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.CC_Z, Is.True);
            Assert.That(cpu.Registers.CC_V, Is.False);
        }

        [Test]
        public void ORA_Immediate_PerformsBitwiseOr()
        {
            cpu.Registers.A = 0xF0;
            LoadAndExecute(0x8A, 0x0F);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.CC_N, Is.True);
            Assert.That(cpu.Registers.CC_V, Is.False);
        }

        [Test]
        public void EORA_Immediate_PerformsBitwiseXor()
        {
            cpu.Registers.A = 0xFF;
            LoadAndExecute(0x88, 0xFF);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.CC_Z, Is.True);
        }

        [Test]
        public void CLRA_SetsZeroFlag()
        {
            cpu.Registers.A = 0xFF;
            LoadAndExecute(0x4F);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.CC_Z, Is.True);
            Assert.That(cpu.Registers.CC_N, Is.False);
            Assert.That(cpu.Registers.CC_V, Is.False);
            Assert.That(cpu.Registers.CC_C, Is.False);
        }

        [Test]
        public void COMA_OnesComplementsA()
        {
            cpu.Registers.A = 0x55;
            LoadAndExecute(0x43);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAA));
            Assert.That(cpu.Registers.CC_C, Is.True, "COM always sets C.");
        }

        [Test]
        public void INCA_IncrementsA()
        {
            cpu.Registers.A = 0x10;
            LoadAndExecute(0x4C);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x11));
            Assert.That(cpu.Registers.CC_V, Is.False);
        }

        [Test]
        public void INCA_FromSevenF_SetsVFlag()
        {
            cpu.Registers.A = 0x7F;
            LoadAndExecute(0x4C);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x80));
            Assert.That(cpu.Registers.CC_V, Is.True, "V set when A was 0x7F → 0x80.");
            Assert.That(cpu.Registers.CC_N, Is.True);
        }

        [Test]
        public void DECA_DecrementsA()
        {
            cpu.Registers.A = 0x01;
            LoadAndExecute(0x4A);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.CC_Z, Is.True);
        }

        [Test]
        public void DECA_FromEightZero_SetsVFlag()
        {
            cpu.Registers.A = 0x80;
            LoadAndExecute(0x4A);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x7F));
            Assert.That(cpu.Registers.CC_V, Is.True);
        }

        [Test]
        public void NEGA_TwoComplementsA()
        {
            cpu.Registers.A = 0x01;
            LoadAndExecute(0x40);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.CC_C, Is.True);
            Assert.That(cpu.Registers.CC_N, Is.True);
        }

        [Test]
        public void NEGA_OfZero_ClearsCarry()
        {
            cpu.Registers.A = 0x00;
            LoadAndExecute(0x40);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.CC_C, Is.False);
            Assert.That(cpu.Registers.CC_Z, Is.True);
        }

        [Test]
        public void LSLA_ShiftsLeftWithCarryOut()
        {
            cpu.Registers.A = 0x81;
            LoadAndExecute(0x48);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x02));
            Assert.That(cpu.Registers.CC_C, Is.True);
        }

        [Test]
        public void LSRA_ShiftsRightWithCarryOut()
        {
            cpu.Registers.A = 0x03;
            LoadAndExecute(0x44);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x01));
            Assert.That(cpu.Registers.CC_C, Is.True);
        }

        [Test]
        public void ASRA_PreservesSignBit()
        {
            cpu.Registers.A = 0x81;
            LoadAndExecute(0x47);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xC0));
            Assert.That(cpu.Registers.CC_C, Is.True);
            Assert.That(cpu.Registers.CC_N, Is.True);
        }

        [Test]
        public void ROLA_RotatesLeftThroughCarry()
        {
            cpu.Registers.A = 0x80;
            cpu.Registers.CC_C = true;
            LoadAndExecute(0x49);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x01));
            Assert.That(cpu.Registers.CC_C, Is.True);
        }

        [Test]
        public void RORA_RotatesRightThroughCarry()
        {
            cpu.Registers.A = 0x01;
            cpu.Registers.CC_C = true;
            LoadAndExecute(0x46);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x80));
            Assert.That(cpu.Registers.CC_C, Is.True);
        }

        [Test]
        public void MUL_UnsignedMultiplyIntoD()
        {
            cpu.Registers.A = 0x10;
            cpu.Registers.B = 0x20;
            LoadAndExecute(0x3D);
            Assert.That(cpu.Registers.D, Is.EqualTo((ushort)0x0200));
        }

        [Test]
        public void ADDD_ImmediateW_PerformsAddition()
        {
            cpu.Registers.D = 0x1000;
            LoadAndExecute(0xC3, 0x00, 0x34);
            Assert.That(cpu.Registers.D, Is.EqualTo((ushort)0x1034));
        }

        [Test]
        public void SUBD_ImmediateW_PerformsSubtraction()
        {
            cpu.Registers.D = 0x1234;
            LoadAndExecute(0x83, 0x00, 0x34);
            Assert.That(cpu.Registers.D, Is.EqualTo((ushort)0x1200));
        }

        [Test]
        public void SEX_SignExtendsBIntoAD()
        {
            cpu.Registers.B = 0x80;
            LoadAndExecute(0x1D);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.D, Is.EqualTo((ushort)0xFF80));
            Assert.That(cpu.Registers.CC_N, Is.True);
        }

        [Test]
        public void ABX_AddsBToXUnsigned()
        {
            cpu.Registers.X = 0x1000;
            cpu.Registers.B = 0x80;
            LoadAndExecute(0x3A);
            Assert.That(cpu.Registers.X, Is.EqualTo((ushort)0x1080));
        }

        [Test]
        public void LDX_ImmediateW_LoadsBigEndian()
        {
            LoadAndExecute(0x8E, 0xDE, 0xAD);
            Assert.That(cpu.Registers.X, Is.EqualTo((ushort)0xDEAD));
        }

        [Test]
        public void LEAX_Indexed_LoadsEffectiveAddress()
        {
            cpu.Registers.Y = 0x2000;
            // LEAX 5,Y — postbyte 0x25 = reg Y (01), 5-bit offset 0x05.
            // Actually postbyte for Y + 5-bit +5: bit7=0 (5-bit mode), bits 6-5 = 01 (Y), low 5 bits = 0x05 → 0x25.
            LoadAndExecute(0x30, 0x25);
            Assert.That(cpu.Registers.X, Is.EqualTo((ushort)0x2005));
        }

        [Test]
        public void LEAX_FiveBitOffset_TakesFiveCycles()
        {
            // MC6809 datasheet: LEAX indexed base 4 cycles, 5-bit offset adds 1.
            cpu.Registers.X = 0x0010;
            int cycles = LoadAndExecute(0x30, 0x1F);   // LEAX -1,X
            Assert.That(cpu.Registers.X, Is.EqualTo((ushort)0x000F));
            Assert.That(cycles, Is.EqualTo(5));
        }

        [Test]
        public void TFR_CopiesDToX()
        {
            cpu.Registers.D = 0xBEEF;
            cpu.Registers.X = 0x0000;
            // TFR D,X — source D(0), dest X(1). Post byte = 0x01.
            LoadAndExecute(0x1F, 0x01);
            Assert.That(cpu.Registers.X, Is.EqualTo((ushort)0xBEEF));
        }

        [Test]
        public void EXG_SwapsXAndY()
        {
            cpu.Registers.X = 0x1111;
            cpu.Registers.Y = 0x2222;
            // EXG X,Y — source X(1), dest Y(2). Post byte = 0x12.
            LoadAndExecute(0x1E, 0x12);
            Assert.That(cpu.Registers.X, Is.EqualTo((ushort)0x2222));
            Assert.That(cpu.Registers.Y, Is.EqualTo((ushort)0x1111));
        }
    }
}
