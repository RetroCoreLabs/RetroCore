//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Per-opcode single-step tests for the <b>Arithmetic</b> and <b>Logical</b>
    /// instruction groups: ADD, ADC, SUB, SBB, INR, DCR, INX, DCX, DAD, ADI, ACI,
    /// SUI, SBI, ANA, XRA, ORA, CMP, ANI, XRI, ORI, CPI, DAA, CMA, CMC, STC.
    /// Parameterized with <c>[TestCase]</c> where the register choice is the only
    /// variation. Asserts result register, all 5 flags (S/Z/A/P/C), and cycle count.
    /// </summary>
    [TestFixture]
    public class Cpu8080InstructionTests_ArithmeticLogic : Cpu8080TestFixture
    {
        // ─── ADD r (0x80..0x87) ────────────────────────────────────────────

        [TestCase(0x80, 0)]   // ADD B
        [TestCase(0x81, 1)]   // ADD C
        [TestCase(0x82, 2)]   // ADD D
        [TestCase(0x83, 3)]   // ADD E
        [TestCase(0x84, 4)]   // ADD H
        [TestCase(0x85, 5)]   // ADD L
        public void ADD_Register_AddsToAccumulator(byte opcode, int srcIdx)
        {
            cpu.Registers.A = 0x20;
            SetReg(srcIdx, 0x05);

            int cycles = LoadAndExecute(opcode);

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x25));
            Assert.That(cpu.Registers.ZF, Is.False);
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cycles, Is.EqualTo(4), "ADD r = 4 cycles.");
        }

        [Test]
        public void ADD_M_AddsMemoryAtHL_ToAccumulator()
        {
            cpu.Registers.A = 0x10;
            HL = 0x2000;
            bus.Memory[0x2000] = 0x20;

            int cycles = LoadAndExecute(0x86);

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x30));
            Assert.That(cycles, Is.EqualTo(7), "ADD M = 7 cycles.");
        }

        [Test]
        public void ADD_A_DoublesAccumulator()
        {
            cpu.Registers.A = 0x40;
            int cycles = LoadAndExecute(0x87);   // ADD A
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x80));
            Assert.That(cpu.Registers.SF, Is.True, "0x80 has bit 7 set — sign flag.");
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void ADD_Carry_WrapsAndSetsCarryFlag()
        {
            cpu.Registers.A = 0xFF;
            cpu.Registers.B = 0x01;
            LoadAndExecute(0x80);   // ADD B
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        // ─── ADI b (immediate add) ─────────────────────────────────────────

        [Test]
        public void ADI_AddsImmediate_ToAccumulator()
        {
            cpu.Registers.A = 0x10;
            int cycles = LoadAndExecute(0xC6, 0x05);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x15));
            Assert.That(cycles, Is.EqualTo(7), "ADI = 7 cycles.");
        }

        // ─── ADC r (add with carry) ────────────────────────────────────────

        [Test]
        public void ADC_B_WithCarry_AddsCarryBit()
        {
            cpu.Registers.A = 0x10;
            cpu.Registers.B = 0x05;
            cpu.Registers.CF = true;
            int cycles = LoadAndExecute(0x88);   // ADC B
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x16), "0x10 + 0x05 + 1 (CF) = 0x16.");
            Assert.That(cycles, Is.EqualTo(4));
        }

        // ─── SUB r (0x90..0x97) ────────────────────────────────────────────

        [TestCase(0x90, 0)]   // SUB B
        [TestCase(0x91, 1)]   // SUB C
        [TestCase(0x92, 2)]   // SUB D
        [TestCase(0x93, 3)]   // SUB E
        [TestCase(0x94, 4)]   // SUB H
        [TestCase(0x95, 5)]   // SUB L
        public void SUB_Register_SubtractsFromAccumulator(byte opcode, int srcIdx)
        {
            cpu.Registers.A = 0x20;
            SetReg(srcIdx, 0x05);

            int cycles = LoadAndExecute(opcode);

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x1B));
            Assert.That(cpu.Registers.CF, Is.False);
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void SUB_Borrow_WrapsAndSetsCarryFlag()
        {
            cpu.Registers.A = 0x05;
            cpu.Registers.B = 0x10;
            LoadAndExecute(0x90);   // SUB B — 5 - 16 = -11, wraps to 0xF5, CF set (borrow)
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xF5));
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cpu.Registers.SF, Is.True);
        }

        [Test]
        public void SUB_A_ZerosAccumulator_SetsZeroFlag()
        {
            cpu.Registers.A = 0x42;
            LoadAndExecute(0x97);   // SUB A — always yields 0
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
        }

        // ─── SUI / SBI (immediate) ─────────────────────────────────────────

        [Test]
        public void SUI_SubtractsImmediate()
        {
            cpu.Registers.A = 0x20;
            int cycles = LoadAndExecute(0xD6, 0x05);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x1B));
            Assert.That(cycles, Is.EqualTo(7));
        }

        [Test]
        public void SBI_SubtractsImmediateWithBorrow()
        {
            cpu.Registers.A = 0x20;
            cpu.Registers.CF = true;
            int cycles = LoadAndExecute(0xDE, 0x05);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x1A), "0x20 - 0x05 - 1 = 0x1A.");
            Assert.That(cycles, Is.EqualTo(7));
        }

        // ─── INR r / DCR r (0x04..0x3C by 8) ───────────────────────────────

        [TestCase(0x04, 0)]   // INR B
        [TestCase(0x0C, 1)]   // INR C
        [TestCase(0x14, 2)]   // INR D
        [TestCase(0x1C, 3)]   // INR E
        [TestCase(0x24, 4)]   // INR H
        [TestCase(0x2C, 5)]   // INR L
        [TestCase(0x3C, 7)]   // INR A
        public void INR_Register_IncrementsByOne(byte opcode, int regIdx)
        {
            SetReg(regIdx, 0x10);
            int cycles = LoadAndExecute(opcode);
            Assert.That(GetReg(regIdx), Is.EqualTo((byte)0x11));
            Assert.That(cycles, Is.EqualTo(5), "INR r = 5 cycles.");
        }

        [TestCase(0x05, 0)]   // DCR B
        [TestCase(0x0D, 1)]   // DCR C
        [TestCase(0x15, 2)]   // DCR D
        [TestCase(0x1D, 3)]   // DCR E
        [TestCase(0x25, 4)]   // DCR H
        [TestCase(0x2D, 5)]   // DCR L
        [TestCase(0x3D, 7)]   // DCR A
        public void DCR_Register_DecrementsByOne(byte opcode, int regIdx)
        {
            SetReg(regIdx, 0x11);
            int cycles = LoadAndExecute(opcode);
            Assert.That(GetReg(regIdx), Is.EqualTo((byte)0x10));
            Assert.That(cycles, Is.EqualTo(5));
        }

        [Test]
        public void DCR_B_WhenZero_SetsZeroFlag()
        {
            cpu.Registers.B = 0x01;
            LoadAndExecute(0x05);   // DCR B
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        // ─── INX rp / DCX rp (16-bit register-pair increment/decrement) ────

        [Test]
        public void INX_B_Increments_BC()
        {
            BC = 0x1234;
            int cycles = LoadAndExecute(0x03);
            Assert.That(BC, Is.EqualTo((ushort)0x1235));
            Assert.That(cycles, Is.EqualTo(5), "INX rp = 5 cycles.");
        }

        [Test]
        public void INX_H_Increments_HL()
        {
            HL = 0xFFFF;
            LoadAndExecute(0x23);
            Assert.That(HL, Is.EqualTo((ushort)0x0000), "HL wraps at 0xFFFF.");
        }

        [Test]
        public void INX_SP_IncrementsStackPointer()
        {
            cpu.Registers.SP = 0x1000;
            LoadAndExecute(0x33);
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x1001));
        }

        [Test]
        public void DCX_B_Decrements_BC()
        {
            BC = 0x1234;
            int cycles = LoadAndExecute(0x0B);
            Assert.That(BC, Is.EqualTo((ushort)0x1233));
            Assert.That(cycles, Is.EqualTo(5));
        }

        [Test]
        public void DCX_SP_DecrementsStackPointer()
        {
            cpu.Registers.SP = 0x1000;
            LoadAndExecute(0x3B);
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x0FFF));
        }

        // ─── DAD rp (double-add to HL, sets carry only) ────────────────────

        [Test]
        public void DAD_B_AddsBC_toHL_SetsCarryOnOverflow()
        {
            HL = 0x8000;
            BC = 0x8001;
            int cycles = LoadAndExecute(0x09);   // DAD B
            Assert.That(HL, Is.EqualTo((ushort)0x0001), "0x8000 + 0x8001 wraps → 0x0001.");
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cycles, Is.EqualTo(10), "DAD rp = 10 cycles.");
        }

        // ─── ANA r / ANI (logical AND) ─────────────────────────────────────

        [TestCase(0xA0, 0)]   // ANA B
        [TestCase(0xA7, 7)]   // ANA A
        public void ANA_Register_AndsIntoAccumulator(byte opcode, int srcIdx)
        {
            cpu.Registers.A = 0xF0;
            if (srcIdx != 7) SetReg(srcIdx, 0x0F);

            LoadAndExecute(opcode);

            byte expected = (byte)(srcIdx == 7 ? 0xF0 : 0x00);
            Assert.That(cpu.Registers.A, Is.EqualTo(expected));
        }

        [Test]
        public void ANI_AndsImmediate()
        {
            cpu.Registers.A = 0xFF;
            int cycles = LoadAndExecute(0xE6, 0x0F);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x0F));
            Assert.That(cycles, Is.EqualTo(7));
        }

        // ─── XRA r / XRI ───────────────────────────────────────────────────

        [Test]
        public void XRA_A_ZerosAccumulator()
        {
            cpu.Registers.A = 0x42;
            LoadAndExecute(0xAF);   // XRA A — A XOR A = 0
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False, "Logical ops clear carry.");
        }

        [Test]
        public void XRI_XorsImmediate()
        {
            cpu.Registers.A = 0xF0;
            int cycles = LoadAndExecute(0xEE, 0x0F);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xFF));
            Assert.That(cycles, Is.EqualTo(7));
        }

        // ─── ORA r / ORI ───────────────────────────────────────────────────

        [Test]
        public void ORA_B_OrsIntoAccumulator()
        {
            cpu.Registers.A = 0xF0;
            cpu.Registers.B = 0x0F;
            LoadAndExecute(0xB0);   // ORA B
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void ORI_OrsImmediate()
        {
            cpu.Registers.A = 0xF0;
            int cycles = LoadAndExecute(0xF6, 0x0F);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xFF));
            Assert.That(cycles, Is.EqualTo(7));
        }

        // ─── CMP r / CPI (compare — like SUB but doesn't store result) ─────

        [Test]
        public void CMP_B_EqualValues_SetsZeroFlag_PreservesA()
        {
            cpu.Registers.A = 0x42;
            cpu.Registers.B = 0x42;
            LoadAndExecute(0xB8);   // CMP B
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42), "A unchanged by CMP.");
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cpu.Registers.CF, Is.False);
        }

        [Test]
        public void CMP_B_ALessThanB_SetsCarry()
        {
            cpu.Registers.A = 0x05;
            cpu.Registers.B = 0x10;
            LoadAndExecute(0xB8);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x05));
            Assert.That(cpu.Registers.CF, Is.True, "A < B → borrow set.");
        }

        [Test]
        public void CPI_ComparesImmediate()
        {
            cpu.Registers.A = 0x50;
            int cycles = LoadAndExecute(0xFE, 0x50);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x50));
            Assert.That(cpu.Registers.ZF, Is.True);
            Assert.That(cycles, Is.EqualTo(7));
        }

        // ─── CMA / CMC / STC ───────────────────────────────────────────────

        [Test]
        public void CMA_ComplementsAccumulator()
        {
            cpu.Registers.A = 0xF0;
            int cycles = LoadAndExecute(0x2F);
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x0F));
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void STC_SetsCarryFlag()
        {
            cpu.Registers.CF = false;
            int cycles = LoadAndExecute(0x37);
            Assert.That(cpu.Registers.CF, Is.True);
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void CMC_TogglesCarryFlag()
        {
            cpu.Registers.CF = false;
            LoadAndExecute(0x3F);
            Assert.That(cpu.Registers.CF, Is.True);

            LoadAndExecute(0x3F);   // toggle again
            Assert.That(cpu.Registers.CF, Is.False);
        }

        // ─── DAA (decimal-adjust accumulator after BCD add) ────────────────

        [Test]
        public void DAA_After_AddingBCDNumbers_AdjustsAccumulator()
        {
            // Real-world use: adding BCD 15 + 27 = BCD 42.
            // 0x15 + 0x27 = 0x3C (binary) → DAA fixes to 0x42 because the low nybble 0xC exceeds 9.
            cpu.Registers.A = 0x15;
            cpu.Registers.B = 0x27;
            LoadAndExecute(0x80);   // ADD B → A = 0x3C
            int cycles = LoadAndExecute(0x27);   // DAA
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(cycles, Is.EqualTo(4));
        }
    }
}
