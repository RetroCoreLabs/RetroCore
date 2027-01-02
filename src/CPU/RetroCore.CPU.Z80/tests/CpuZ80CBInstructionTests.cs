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
    /// Single-step tests for the Z80 CB-prefix group — rotates (RLC/RRC/RL/RR),
    /// shifts (SLA/SRA/SLL/SRL), bit-test (BIT), bit-reset (RES), bit-set (SET).
    /// Every test sets pre-values, executes a 2-byte CB instruction, and
    /// asserts the post-value in the register plus the full flag state.
    /// </summary>
    [TestFixture]
    public class CpuZ80CBInstructionTests : CpuZ80TestFixture
    {
        // ─── RLC / RRC / RL / RR ───────────────────────────────────────────

        [Test]
        public void CB_RLC_B_BitsOutHigh_IntoCarryAndBit0()
        {
            Cpu.Registers.B = 0x81;
            int cycles = LoadAndExecute(0xCB, 0x00); // RLC B
            Assert.That(Cpu.Registers.B, Is.EqualTo((byte)0x03));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.False);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.False);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.False);
            Assert.That(cycles, Is.EqualTo(8));
        }

        [Test]
        public void CB_RRC_A_BitOutLow_IntoCarryAndBit7()
        {
            Cpu.Registers.A = 0x01;
            LoadAndExecute(0xCB, 0x0F); // RRC A
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x80));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.S), Is.True);
        }

        [Test]
        public void CB_RL_D_UsesCarry_AsBit0()
        {
            Cpu.Registers.D = 0x80;
            Cpu.Registers.F = Z80Flags.C;
            LoadAndExecute(0xCB, 0x12); // RL D
            Assert.That(Cpu.Registers.D, Is.EqualTo((byte)0x01));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
        }

        [Test]
        public void CB_RR_L_UsesCarry_AsBit7()
        {
            Cpu.Registers.L = 0x01;
            Cpu.Registers.F = Z80Flags.C;
            LoadAndExecute(0xCB, 0x1D); // RR L
            Assert.That(Cpu.Registers.L, Is.EqualTo((byte)0x80));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.S), Is.True);
        }

        // ─── SLA / SRA / SLL / SRL ─────────────────────────────────────────

        [Test]
        public void CB_SLA_C_ShiftsLeft_Bit0Zero_Bit7ToC()
        {
            Cpu.Registers.C = 0x81;
            LoadAndExecute(0xCB, 0x21); // SLA C
            Assert.That(Cpu.Registers.C, Is.EqualTo((byte)0x02));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
        }

        [Test]
        public void CB_SRA_E_PreservesBit7()
        {
            Cpu.Registers.E = 0x81;
            LoadAndExecute(0xCB, 0x2B); // SRA E
            Assert.That(Cpu.Registers.E, Is.EqualTo((byte)0xC0), "bit 7 preserved, bit 0 → carry.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.S), Is.True);
        }

        [Test]
        public void CB_SLL_H_Undocumented_Bit0Always1()
        {
            Cpu.Registers.H = 0x00;
            LoadAndExecute(0xCB, 0x34); // SLL H
            Assert.That(Cpu.Registers.H, Is.EqualTo((byte)0x01), "SLL: bit 0 is always forced to 1.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.False);
        }

        [Test]
        public void CB_SRL_A_ShiftsRightLogical()
        {
            Cpu.Registers.A = 0x81;
            LoadAndExecute(0xCB, 0x3F); // SRL A
            Assert.That(Cpu.Registers.A, Is.EqualTo((byte)0x40));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.S), Is.False, "MSB is zero after SRL.");
        }

        // ─── (HL) variants ─────────────────────────────────────────────────

        [Test]
        public void CB_RLC_HL_ReadsWritesThroughBus_Costs15Cycles()
        {
            Cpu.Registers.HL = 0x4000;
            Bus.Memory[0x4000] = 0x80;
            int cycles = LoadAndExecute(0xCB, 0x06); // RLC (HL)
            Assert.That(Bus.Memory[0x4000], Is.EqualTo((byte)0x01));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(cycles, Is.EqualTo(15));
        }

        // ─── BIT b,r ───────────────────────────────────────────────────────

        [TestCase(0, (byte)0xFE, true,  TestName = "BIT_0_B_ZFlagSet_WhenBitClear")]
        [TestCase(0, (byte)0x01, false, TestName = "BIT_0_B_ZFlagClear_WhenBitSet")]
        [TestCase(7, (byte)0x7F, true,  TestName = "BIT_7_B_ZFlagSet_WhenBit7Clear")]
        [TestCase(7, (byte)0x80, false, TestName = "BIT_7_B_ZFlagClear_WhenBit7Set")]
        public void CB_BIT_b_B_SetsZFlag_InverseOfBit(int bit, byte value, bool expectZ)
        {
            Cpu.Registers.B = value;
            byte opcode = (byte)(0x40 | (bit << 3) | 0); // BIT b,B
            int cycles = LoadAndExecute(0xCB, opcode);
            Assert.That(Cpu.Registers.B, Is.EqualTo(value), "BIT never modifies the operand.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.EqualTo(expectZ));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.H), Is.True, "BIT always sets H.");
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.N), Is.False);
            Assert.That(cycles, Is.EqualTo(8));
        }

        [Test]
        public void CB_BIT_7_A_SetsSFlag_WhenBit7IsSet()
        {
            Cpu.Registers.A = 0x80;
            LoadAndExecute(0xCB, 0x7F); // BIT 7,A
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.S), Is.True);
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.False);
        }

        [Test]
        public void CB_BIT_b_HL_Costs12Cycles()
        {
            Cpu.Registers.HL = 0x4000;
            Bus.Memory[0x4000] = 0x02;
            int cycles = LoadAndExecute(0xCB, 0x4E); // BIT 1,(HL)
            Assert.That(cycles, Is.EqualTo(12));
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.Z), Is.False, "bit 1 is set — Z must be clear.");
        }

        [Test]
        public void CB_BIT_PreservesCarry()
        {
            Cpu.Registers.B = 0x00;
            Cpu.Registers.F = Z80Flags.C;
            LoadAndExecute(0xCB, 0x40); // BIT 0,B
            Assert.That(Cpu.Registers.F.HasFlag(Z80Flags.C), Is.True, "BIT preserves carry.");
        }

        // ─── RES / SET ─────────────────────────────────────────────────────

        [TestCase(0, (byte)0xFF, (byte)0xFE, TestName = "RES_0_A_ClearsBit0")]
        [TestCase(3, (byte)0xFF, (byte)0xF7, TestName = "RES_3_A_ClearsBit3")]
        [TestCase(7, (byte)0xFF, (byte)0x7F, TestName = "RES_7_A_ClearsBit7")]
        public void CB_RES_b_A_ClearsTargetBit(int bit, byte input, byte expected)
        {
            Cpu.Registers.A = input;
            byte opcode = (byte)(0x80 | (bit << 3) | 7); // RES b,A
            int cycles = LoadAndExecute(0xCB, opcode);
            Assert.That(Cpu.Registers.A, Is.EqualTo(expected));
            Assert.That(cycles, Is.EqualTo(8));
        }

        [TestCase(0, (byte)0x00, (byte)0x01, TestName = "SET_0_A")]
        [TestCase(4, (byte)0x00, (byte)0x10, TestName = "SET_4_A")]
        [TestCase(7, (byte)0x00, (byte)0x80, TestName = "SET_7_A")]
        public void CB_SET_b_A_SetsTargetBit(int bit, byte input, byte expected)
        {
            Cpu.Registers.A = input;
            byte opcode = (byte)(0xC0 | (bit << 3) | 7); // SET b,A
            int cycles = LoadAndExecute(0xCB, opcode);
            Assert.That(Cpu.Registers.A, Is.EqualTo(expected));
            Assert.That(cycles, Is.EqualTo(8));
        }

        [Test]
        public void CB_SET_b_HL_WritesBackToMemory()
        {
            Cpu.Registers.HL = 0x4000;
            Bus.Memory[0x4000] = 0x00;
            int cycles = LoadAndExecute(0xCB, 0xFE); // SET 7,(HL)
            Assert.That(Bus.Memory[0x4000], Is.EqualTo((byte)0x80));
            Assert.That(cycles, Is.EqualTo(15));
        }

        [Test]
        public void CB_RES_DoesNotTouchFlags()
        {
            Cpu.Registers.A = 0xFF;
            Cpu.Registers.F = Z80Flags.Z | Z80Flags.C | Z80Flags.S;
            LoadAndExecute(0xCB, 0x87); // RES 0,A
            Assert.That(Cpu.Registers.F, Is.EqualTo(Z80Flags.Z | Z80Flags.C | Z80Flags.S));
        }
    }
}
