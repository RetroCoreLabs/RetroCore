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
    /// Single-step tests for the Z80 control-flow group — JP cc / JR cc /
    /// DJNZ / CALL / CALL cc / RET / RET cc / RST n. Pays special attention
    /// to the Z80's condition-dependent cycle counts (taken vs not-taken)
    /// which are the source of most cycle-accuracy bugs.
    /// </summary>
    [TestFixture]
    public class CpuZ80InstructionTests_Control : CpuZ80TestFixture
    {
        // ─── JP cc,nn ──────────────────────────────────────────────────────
        // All JP cc,nn variants are 10 T-states whether taken or not.

        [Test]
        public void JP_NZ_nn_Taken_WhenZClear()
        {
            cpu.Registers.F = Z80Flags.None;
            int cycles = LoadAndExecute(0xC2, 0x34, 0x12);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x1234));
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void JP_NZ_nn_NotTaken_WhenZSet()
        {
            cpu.Registers.F = Z80Flags.Z;
            int cycles = LoadAndExecute(0xC2, 0x34, 0x12);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0003), "PC advances past the 3-byte instruction.");
            Assert.That(cycles, Is.EqualTo(10));
        }

        [TestCase((byte)0xCA, Z80Flags.Z,  true,  TestName = "JP_Z_Taken")]
        [TestCase((byte)0xCA, Z80Flags.None, false, TestName = "JP_Z_NotTaken")]
        [TestCase((byte)0xD2, Z80Flags.None, true,  TestName = "JP_NC_Taken")]
        [TestCase((byte)0xD2, Z80Flags.C,   false, TestName = "JP_NC_NotTaken")]
        [TestCase((byte)0xDA, Z80Flags.C,   true,  TestName = "JP_C_Taken")]
        [TestCase((byte)0xDA, Z80Flags.None, false, TestName = "JP_C_NotTaken")]
        [TestCase((byte)0xE2, Z80Flags.None, true,  TestName = "JP_PO_Taken")]
        [TestCase((byte)0xE2, Z80Flags.P,   false, TestName = "JP_PO_NotTaken")]
        [TestCase((byte)0xEA, Z80Flags.P,   true,  TestName = "JP_PE_Taken")]
        [TestCase((byte)0xF2, Z80Flags.None, true,  TestName = "JP_P_Taken_WhenSClear")]
        [TestCase((byte)0xF2, Z80Flags.S,   false, TestName = "JP_P_NotTaken_WhenSSet")]
        [TestCase((byte)0xFA, Z80Flags.S,   true,  TestName = "JP_M_Taken_WhenSSet")]
        public void JP_cc_BranchesPerFlag(byte opcode, Z80Flags flags, bool shouldTake)
        {
            cpu.Registers.F = flags;
            int cycles = LoadAndExecute(opcode, 0xAA, 0x55);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)(shouldTake ? 0x55AA : 0x0003)));
            Assert.That(cycles, Is.EqualTo(10));
        }

        // ─── JR cc,e ───────────────────────────────────────────────────────
        // Relative branches: 12 T-states taken, 7 not taken.

        [Test]
        public void JR_NZ_e_Taken_ForwardBranch()
        {
            cpu.Registers.F = Z80Flags.None;
            // JR NZ,+5 → PC after = 0+2+5 = 7
            int cycles = LoadAndExecute(0x20, 0x05);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0007));
            Assert.That(cycles, Is.EqualTo(12));
        }

        [Test]
        public void JR_NZ_e_NotTaken_WhenZSet()
        {
            cpu.Registers.F = Z80Flags.Z;
            int cycles = LoadAndExecute(0x20, 0x05);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0002));
            Assert.That(cycles, Is.EqualTo(7));
        }

        [Test]
        public void JR_Z_e_Taken_BackwardBranch()
        {
            cpu.Registers.F = Z80Flags.Z;
            cpu.Registers.PC = 0x0100;
            bus.Memory[0x0100] = 0x28;          // JR Z,-3
            bus.Memory[0x0101] = 0xFD;          // displacement -3
            int cycles = cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x00FF), "0x100 + 2 + (-3) = 0xFF.");
            Assert.That(cycles, Is.EqualTo(12));
        }

        // ─── DJNZ ──────────────────────────────────────────────────────────

        [Test]
        public void DJNZ_DecrementsB_TakesBranch_WhenStillNonZero()
        {
            cpu.Registers.B = 0x05;
            int cycles = LoadAndExecute(0x10, 0x03); // DJNZ +3
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0x04));
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0005), "0 + 2 + 3 = 5.");
            Assert.That(cycles, Is.EqualTo(13));
        }

        [Test]
        public void DJNZ_NoTake_WhenBReachesZero()
        {
            cpu.Registers.B = 0x01;
            int cycles = LoadAndExecute(0x10, 0x03);
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0002));
            Assert.That(cycles, Is.EqualTo(8));
        }

        [Test]
        public void DJNZ_FromZero_Wraps_And_Takes()
        {
            // Classic DJNZ quirk: B = 0 decrements to 0xFF, so the branch is
            // taken (the loop runs 256 times instead of what you expected).
            cpu.Registers.B = 0x00;
            int cycles = LoadAndExecute(0x10, 0x03);
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0xFF));
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0005));
            Assert.That(cycles, Is.EqualTo(13));
        }

        // ─── CALL nn / RET ────────────────────────────────────────────────

        [Test]
        public void CALL_nn_PushesReturnAddress_SetsPc()
        {
            cpu.Registers.SP = 0xFF00;
            int cycles = LoadAndExecute(0xCD, 0x00, 0x80);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x8000));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFEFE), "Stack decremented by 2.");
            ushort pushed = (ushort)((bus.Memory[0xFEFF] << 8) | bus.Memory[0xFEFE]);
            Assert.That(pushed, Is.EqualTo((ushort)0x0003), "Pushed PC = 3 (past the CALL).");
            Assert.That(cycles, Is.EqualTo(17));
        }

        [Test]
        public void RET_PopsAddress_AndJumps()
        {
            cpu.Registers.SP = 0xFFFE;
            bus.Memory[0xFFFE] = 0x78;
            bus.Memory[0xFFFF] = 0x56;
            int cycles = LoadAndExecute(0xC9);
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x5678));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x0000), "0xFFFE + 2 = 0x10000 wraps to 0.");
            Assert.That(cycles, Is.EqualTo(10));
        }

        [Test]
        public void CALL_and_RET_RoundTrip()
        {
            // CALL 0x0100 at PC=0, then RET at 0x0100 → PC = 3, SP restored.
            cpu.Registers.SP = 0xFF00;
            bus.Memory[0x0000] = 0xCD; bus.Memory[0x0001] = 0x00; bus.Memory[0x0002] = 0x01;
            bus.Memory[0x0100] = 0xC9;
            cpu.ExecuteOne(); // CALL
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0100));
            cpu.ExecuteOne(); // RET
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)0x0003));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFF00));
        }

        [TestCase((byte)0xC4, Z80Flags.None, true,  TestName = "CALL_NZ_Taken")]
        [TestCase((byte)0xC4, Z80Flags.Z,   false, TestName = "CALL_NZ_NotTaken")]
        [TestCase((byte)0xCC, Z80Flags.Z,   true,  TestName = "CALL_Z_Taken")]
        [TestCase((byte)0xD4, Z80Flags.None, true,  TestName = "CALL_NC_Taken")]
        [TestCase((byte)0xDC, Z80Flags.C,   true,  TestName = "CALL_C_Taken")]
        [TestCase((byte)0xEC, Z80Flags.P,   true,  TestName = "CALL_PE_Taken")]
        [TestCase((byte)0xF4, Z80Flags.None, true,  TestName = "CALL_P_Taken")]
        [TestCase((byte)0xFC, Z80Flags.S,   true,  TestName = "CALL_M_Taken")]
        public void CALL_cc_CyclesMatch_TakenOrNot(byte opcode, Z80Flags flags, bool shouldTake)
        {
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.F = flags;
            int cycles = LoadAndExecute(opcode, 0x00, 0x80);
            Assert.That(cycles, Is.EqualTo(shouldTake ? 17 : 10));
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)(shouldTake ? 0x8000 : 0x0003)));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(shouldTake ? 0xFEFE : 0xFF00)));
        }

        [TestCase((byte)0xC0, Z80Flags.None, true,  TestName = "RET_NZ_Taken")]
        [TestCase((byte)0xC0, Z80Flags.Z,   false, TestName = "RET_NZ_NotTaken")]
        [TestCase((byte)0xC8, Z80Flags.Z,   true,  TestName = "RET_Z_Taken")]
        [TestCase((byte)0xD0, Z80Flags.None, true,  TestName = "RET_NC_Taken")]
        [TestCase((byte)0xD8, Z80Flags.C,   true,  TestName = "RET_C_Taken")]
        [TestCase((byte)0xE8, Z80Flags.P,   true,  TestName = "RET_PE_Taken")]
        [TestCase((byte)0xF0, Z80Flags.None, true,  TestName = "RET_P_Taken")]
        [TestCase((byte)0xF8, Z80Flags.S,   true,  TestName = "RET_M_Taken")]
        public void RET_cc_CyclesMatch_TakenOrNot(byte opcode, Z80Flags flags, bool shouldTake)
        {
            cpu.Registers.SP = 0xFFFE;
            bus.Memory[0xFFFE] = 0x78;
            bus.Memory[0xFFFF] = 0x56;
            cpu.Registers.F = flags;
            int cycles = LoadAndExecute(opcode);
            Assert.That(cycles, Is.EqualTo(shouldTake ? 11 : 5));
            Assert.That(cpu.Registers.PC, Is.EqualTo((ushort)(shouldTake ? 0x5678 : 0x0001)));
        }

        // ─── RST n ─────────────────────────────────────────────────────────

        [TestCase((byte)0xC7, (ushort)0x0000, TestName = "RST_00")]
        [TestCase((byte)0xCF, (ushort)0x0008, TestName = "RST_08")]
        [TestCase((byte)0xD7, (ushort)0x0010, TestName = "RST_10")]
        [TestCase((byte)0xDF, (ushort)0x0018, TestName = "RST_18")]
        [TestCase((byte)0xE7, (ushort)0x0020, TestName = "RST_20")]
        [TestCase((byte)0xEF, (ushort)0x0028, TestName = "RST_28")]
        [TestCase((byte)0xF7, (ushort)0x0030, TestName = "RST_30")]
        [TestCase((byte)0xFF, (ushort)0x0038, TestName = "RST_38")]
        public void RST_n_PushesPc_JumpsToVector(byte opcode, ushort expectedVector)
        {
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.PC = 0x1234;
            bus.Memory[0x1234] = opcode;
            int cycles = cpu.ExecuteOne();
            Assert.That(cpu.Registers.PC, Is.EqualTo(expectedVector));
            ushort pushed = (ushort)((bus.Memory[0xFEFF] << 8) | bus.Memory[0xFEFE]);
            Assert.That(pushed, Is.EqualTo((ushort)0x1235), "Return address = PC past RST.");
            Assert.That(cycles, Is.EqualTo(11));
        }
    }
}
