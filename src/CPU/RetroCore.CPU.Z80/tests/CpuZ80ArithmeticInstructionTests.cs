//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Single-step tests for the Z80 arithmetic / logic / rotate group.
    /// Asserts result register + full flag state (S/Z/H/P or V/N/C/X/U)
    /// + cycle count after one instruction executed against pre-set state.
    /// </summary>
    [TestFixture]
    public class CpuZ80ArithmeticInstructionTests : CpuZ80TestFixture
    {
        // ─── ADD ───────────────────────────────────────────────────────────

        [Test]
        public void ADD_A_B_Adds_AndSetsFlags()
        {
            Cpu.Registers.A = 0x20;
            Cpu.Registers.B = 0x05;
            int cycles = LoadAndExecute(0x80);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x25));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.False, "ADD clears N.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.False);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.False);
            Assert.That(cycles, Is.EqualTo(4));
        }

        [Test]
        public void ADD_A_WrapsToZero_SetsZeroAndCarry()
        {
            Cpu.Registers.A = 0xFF;
            Cpu.Registers.B = 0x01;
            LoadAndExecute(0x80);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.True, "0x0F + 0x01 overflows bit 3.");
        }

        [Test]
        public void ADD_A_SignedOverflow_SetsPV()
        {
            // 0x7F + 0x01 = 0x80 — crosses signed boundary, overflow set.
            Cpu.Registers.A = 0x7F;
            Cpu.Registers.B = 0x01;
            LoadAndExecute(0x80);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x80));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.P), Is.True, "Signed overflow sets P/V.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.S), Is.True);
        }

        [Test]
        public void ADC_A_B_AddsWithCarry()
        {
            Cpu.Registers.A = 0x10;
            Cpu.Registers.B = 0x20;
            Cpu.Registers.F = Z80Flags.C;
            LoadAndExecute(0x88);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x31), "0x10 + 0x20 + 1 (carry) = 0x31.");
        }

        // ─── SUB / CP ──────────────────────────────────────────────────────

        [Test]
        public void SUB_B_SubtractsAndSetsNFlag()
        {
            Cpu.Registers.A = 0x20;
            Cpu.Registers.B = 0x05;
            LoadAndExecute(0x90);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x1B));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.True, "SUB sets N.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.False);
        }

        [Test]
        public void SUB_BorrowSetsC()
        {
            Cpu.Registers.A = 0x05;
            Cpu.Registers.B = 0x10;
            LoadAndExecute(0x90);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0xF5));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.S), Is.True);
        }

        [Test]
        public void CP_EqualValues_SetZ_PreservesA()
        {
            Cpu.Registers.A = 0x42;
            Cpu.Registers.B = 0x42;
            LoadAndExecute(0xB8);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x42), "CP preserves A.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.True);
        }

        // ─── AND / OR / XOR ────────────────────────────────────────────────

        [Test]
        public void AND_B_SetsHFlag_ClearsC()
        {
            Cpu.Registers.A = 0xF0;
            Cpu.Registers.B = 0x0F;
            LoadAndExecute(0xA0);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.True, "AND always sets H.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.False);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
        }

        [Test]
        public void OR_B_ClearsCandH()
        {
            Cpu.Registers.A = 0xF0;
            Cpu.Registers.B = 0x0F;
            Cpu.Registers.F = Z80Flags.C | Z80Flags.H;
            LoadAndExecute(0xB0);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0xFF));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.False);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.False);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.S), Is.True);
        }

        [Test]
        public void XOR_A_ZerosAccumulator()
        {
            Cpu.Registers.A = 0x42;
            LoadAndExecute(0xAF);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.P), Is.True, "Parity of zero is even.");
        }

        // ─── Immediate forms ───────────────────────────────────────────────

        [Test]
        public void ADD_A_n_Immediate()
        {
            Cpu.Registers.A = 0x10;
            int cycles = LoadAndExecute(0xC6, 0x05);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x15));
            Assert.That(cycles, Is.EqualTo(7));
        }

        [Test]
        public void CP_n_SetsFlagsOnly()
        {
            Cpu.Registers.A = 0x50;
            LoadAndExecute(0xFE, 0x50);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x50));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
        }

        // ─── INC / DEC ─────────────────────────────────────────────────────

        [TestCase(0x04, 0)] // INC B
        [TestCase(0x0C, 1)] // INC C
        [TestCase(0x14, 2)] // INC D
        [TestCase(0x1C, 3)] // INC E
        [TestCase(0x24, 4)] // INC H
        [TestCase(0x2C, 5)] // INC L
        [TestCase(0x3C, 7)] // INC A
        public void INC_r_IncrementsAndUpdatesFlags(byte opcode, int regIdx)
        {
            SetReg(regIdx, 0x10);
            Cpu.Registers.F = Z80Flags.C; // carry must be preserved
            LoadAndExecute(opcode);
            Assert.That(GetReg(regIdx), Is.EqualTo((byte)0x11));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.False);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True, "INC preserves C.");
        }

        [Test]
        public void INC_r_FromFF_WrapsToZero_SetsHalfCarry()
        {
            Cpu.Registers.B = 0xFF;
            LoadAndExecute(0x04);
            Assert.That(Cpu.Registers.B, Is.EqualTo((byte)0x00));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.True);
        }

        [Test]
        public void DEC_r_From01_ToZero_SetsZeroFlag()
        {
            Cpu.Registers.B = 0x01;
            LoadAndExecute(0x05);
            Assert.That(Cpu.Registers.B, Is.EqualTo((byte)0x00));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.True);
        }

        // ─── INC / DEC rp ──────────────────────────────────────────────────

        [Test]
        public void INC_BC_Doesnt_TouchFlags()
        {
            Cpu.Registers.BC = 0x1234;
            Cpu.Registers.F = Z80Flags.Z | Z80Flags.C | Z80Flags.S;
            int cycles = LoadAndExecute(0x03);
            Assert.That(Cpu.Registers.BC, Is.EqualTo((ushort)0x1235));
            Assert.That(Cpu.Registers.F, Is.EqualTo(Z80Flags.Z | Z80Flags.C | Z80Flags.S), "16-bit INC rp doesn't update any flag.");
            Assert.That(cycles, Is.EqualTo(6));
        }

        [Test]
        public void DEC_HL_WrapsAt0()
        {
            Cpu.Registers.HL = 0x0000;
            LoadAndExecute(0x2B);
            Assert.That(Cpu.Registers.HL, Is.EqualTo((ushort)0xFFFF));
        }

        // ─── ADD HL,rp ─────────────────────────────────────────────────────

        [Test]
        public void ADD_HL_BC_16BitAdd_SetsCarry()
        {
            Cpu.Registers.HL = 0x8000;
            Cpu.Registers.BC = 0x8001;
            int cycles = LoadAndExecute(0x09);
            Assert.That(Cpu.Registers.HL, Is.EqualTo((ushort)0x0001), "wraps past 0xFFFF.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.False);
            Assert.That(cycles, Is.EqualTo(11));
        }

        // ─── Rotate-A ──────────────────────────────────────────────────────

        [Test]
        public void RLCA_RotatesHighBit_IntoCarry_AndBit0()
        {
            Cpu.Registers.A = 0x81;
            LoadAndExecute(0x07);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x03));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.False);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.False);
        }

        [Test]
        public void RRCA_RotatesLowBit_IntoCarry_AndBit7()
        {
            Cpu.Registers.A = 0x81;
            LoadAndExecute(0x0F);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0xC0));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
        }

        [Test]
        public void RLA_UsesCarry_AsBit0()
        {
            Cpu.Registers.A = 0x80;
            Cpu.Registers.F = Z80Flags.C;
            LoadAndExecute(0x17);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x01));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True, "Bit 7 went to carry.");
        }

        [Test]
        public void RRA_UsesCarry_AsBit7()
        {
            Cpu.Registers.A = 0x01;
            Cpu.Registers.F = Z80Flags.C;
            LoadAndExecute(0x1F);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x80));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
        }

        // ─── CPL / SCF / CCF ───────────────────────────────────────────────

        [Test]
        public void CPL_ComplementsA_SetsHandN_PreservesSzpc()
        {
            Cpu.Registers.A = 0xF0;
            Cpu.Registers.F = Z80Flags.S | Z80Flags.Z | Z80Flags.P | Z80Flags.C;
            LoadAndExecute(0x2F);
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x0F));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.S), Is.True, "Preserved.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True, "Preserved.");
        }

        [Test]
        public void SCF_SetsCarry_ClearsNandH()
        {
            Cpu.Registers.F = Z80Flags.N | Z80Flags.H;
            LoadAndExecute(0x37);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.False);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.False);
        }

        [Test]
        public void CCF_TogglesCarry_CopiesOldCintoH()
        {
            Cpu.Registers.F = Z80Flags.C;
            LoadAndExecute(0x3F);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.False, "Carry toggled off.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.True, "H = old C.");
        }

        // ─── DAA ───────────────────────────────────────────────────────────

        [Test]
        public void DAA_After_BCD_Addition_AdjustsCorrectly()
        {
            // 0x15 + 0x27 = 0x3C binary; DAA should produce 0x42 (BCD).
            Cpu.Registers.A = 0x15;
            Cpu.Registers.B = 0x27;
            LoadAndExecute(0x80); // ADD A,B → 0x3C
            LoadAndExecute(0x27); // DAA → 0x42
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x42));
        }

        /// <summary>
        /// Every value of A with every state of C, H and N, against the three tables of "The Undocumented Z80
        /// Documented" (Sean Young), section 4.7.
        /// </summary>
        /// <remarks>
        /// The amount and the new C depend on C, H and the two digits only, not on N. N only chooses between adding and
        /// subtracting. S, Z, bit 5, bit 3 and the parity follow the result; N stays.
        /// </remarks>
        [Test]
        public void DAA_EveryInput_FollowsTheTables()
        {
            int wrong = 0;
            string first = "";
            for (int value = 0; value < 256; value++)
            {
                for (int state = 0; state < 8; state++)
                {
                    bool carry = (state & 1) != 0;
                    bool half = (state & 2) != 0;
                    bool subtract = (state & 4) != 0;
                    Z80Flags before = (carry ? Z80Flags.C : 0) | (half ? Z80Flags.H : 0) | (subtract ? Z80Flags.N : 0);
                    Cpu.Registers.A = (byte)value;
                    Cpu.Registers.F = before;
                    LoadAndExecute(0x27);

                    int amount = DaaAmountFromTable(value >> 4, value & 0x0F, carry, half);
                    byte result = (byte)(subtract ? value - amount : value + amount);
                    Z80Flags flags = DaaFlagsFromTables(result, value >> 4, value & 0x0F, carry, half, subtract);
                    if (Cpu.Registers.A != result || Cpu.Registers.F != flags)
                    {
                        if (wrong++ == 0)
                        {
                            first = $"A={value:X2} F=({before}): expected {result:X2} ({flags}), found {Cpu.Registers.A:X2} ({Cpu.Registers.F})";
                        }
                    }
                }
            }

            Assert.That(wrong, Is.Zero, $"{wrong} of 2048 inputs are wrong. The first: {first}");
        }

        /// <summary>
        /// CP sets the flags as SUB does, but bit 5 and bit 3 of F come from the operand, not from the
        /// result, which is thrown away ("The Undocumented Z80 Documented", section 8, the note on CP).
        /// </summary>
        /// <param name="immediate">
        /// True for CP n, false for CP B.
        /// </param>
        [Test]
        public void CP_EveryOperand_TakesBits5And3FromTheOperand([Values] bool immediate)
        {
            const Z80Flags CopiedFlags = Z80Flags.U | Z80Flags.X;
            for (int a = 0; a < 256; a++)
            {
                for (int operand = 0; operand < 256; operand++)
                {
                    Cpu.Registers.A = (byte)a;
                    Cpu.Registers.B = (byte)operand;
                    LoadAndExecute(0x90); // SUB B
                    Z80Flags subtracted = Cpu.Registers.F;

                    Cpu.Registers.A = (byte)a;
                    if (immediate) LoadAndExecute(0xFE, (byte)operand); // CP n
                    else LoadAndExecute(0xB8); // CP B
                    Z80Flags expected = (subtracted & ~CopiedFlags) | ((Z80Flags)operand & CopiedFlags);
                    if (Cpu.Registers.F != expected || Cpu.Registers.A != a)
                    {
                        Assert.Fail($"A={a:X2} operand={operand:X2}: expected ({expected}) with A kept, found ({Cpu.Registers.F}), A={Cpu.Registers.A:X2}");
                    }
                }
            }
        }

        /// <summary>
        /// The table "diff" of section 4.7, row by row.
        /// </summary>
        /// <param name="high">
        /// The high digit of A.
        /// </param>
        /// <param name="low">
        /// The low digit of A.
        /// </param>
        /// <param name="carry">
        /// C before the instruction.
        /// </param>
        /// <param name="half">
        /// H before the instruction.
        /// </param>
        /// <returns>
        /// The amount to add or subtract.
        /// </returns>
        private static int DaaAmountFromTable(int high, int low, bool carry, bool half)
        {
            bool lowIsDecimal = low <= 9;
            if (carry)
            {
                return lowIsDecimal && !half ? 0x60 : 0x66;
            }

            if (lowIsDecimal)
            {
                if (high <= 9)
                {
                    return half ? 0x06 : 0x00;
                }

                return half ? 0x66 : 0x60;
            }

            return high <= 8 ? 0x06 : 0x66;
        }

        /// <summary>
        /// The tables of the new C and the new H of section 4.7, and the flags that follow the result.
        /// </summary>
        /// <param name="result">
        /// A after the instruction.
        /// </param>
        /// <param name="high">
        /// The high digit of A before it.
        /// </param>
        /// <param name="low">
        /// The low digit of A before it.
        /// </param>
        /// <param name="carry">
        /// C before the instruction.
        /// </param>
        /// <param name="half">
        /// H before the instruction.
        /// </param>
        /// <param name="subtract">
        /// N, before and after the instruction.
        /// </param>
        /// <returns>
        /// The flags after the instruction.
        /// </returns>
        private static Z80Flags DaaFlagsFromTables(byte result, int high, int low, bool carry, bool half, bool subtract)
        {
            Z80Flags flags = (Z80Flags)result & (Z80Flags.S | Z80Flags.U | Z80Flags.X);
            int ones = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                ones += (result >> bit) & 1;
            }

            if (result == 0) flags |= Z80Flags.Z;
            if ((ones & 1) == 0) flags |= Z80Flags.P;
            if (subtract) flags |= Z80Flags.N;
            if (carry || high >= (low <= 9 ? 10 : 9)) flags |= Z80Flags.C;
            if (subtract ? half && low <= 5 : low >= 10) flags |= Z80Flags.H;
            return flags;
        }
    }
}
