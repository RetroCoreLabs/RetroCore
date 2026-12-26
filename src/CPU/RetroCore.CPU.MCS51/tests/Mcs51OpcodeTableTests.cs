//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// Every opcode's length and machine-cycle count against Table 10 of the manual (pages 2-21
    /// to 2-24) and the opcode map (pages 2-25 to 2-27), typed in here row by row on their own so
    /// a mistake in the core's table shows up as a difference.
    /// </summary>
    [TestFixture]
    public class Mcs51OpcodeTableTests : Mcs51TestFixture
    {
        // Bytes, one row of the opcode map per line (low nibble 0 to F).
        private static readonly byte[] s_lengths =
        {
            1, 2, 3, 1, 1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x
            3, 2, 3, 1, 1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 1x
            3, 2, 1, 1, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 2x
            3, 2, 1, 1, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 3x
            2, 2, 2, 3, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 4x
            2, 2, 2, 3, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 5x
            2, 2, 2, 3, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 6x
            2, 2, 2, 1, 2, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, // 7x
            2, 2, 2, 1, 1, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, // 8x
            3, 2, 2, 1, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 9x
            2, 2, 2, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, // Ax (A5h reserved)
            2, 2, 2, 1, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, // Bx
            2, 2, 2, 1, 1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // Cx
            2, 2, 2, 1, 1, 3, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, // Dx
            1, 2, 1, 1, 1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // Ex
            1, 2, 1, 1, 1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // Fx
        };

        // Machine cycles (oscillator periods / 12), same layout.
        private static readonly byte[] s_cycles =
        {
            1, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x
            2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 1x
            2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 2x
            2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 3x
            2, 2, 1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 4x
            2, 2, 1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 5x
            2, 2, 1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 6x
            2, 2, 2, 2, 1, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 7x
            2, 2, 2, 2, 4, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, // 8x
            2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 9x
            2, 2, 1, 2, 4, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, // Ax
            2, 2, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, // Bx
            2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // Cx
            2, 2, 1, 1, 1, 2, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, // Dx
            2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // Ex
            2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // Fx
        };

        /// <summary>
        /// The table has all 256 opcodes.
        /// </summary>
        [Test]
        public void Table_HasAllOpcodes()
        {
            Assert.That(Cpu.Instructionset.InstructionCount, Is.EqualTo(256));
            for (int op = 0; op < 256; op++)
            {
                Assert.That(Cpu.Instructionset.Lookup((byte)op), Is.Not.Null, "opcode " + op.ToString("X2"));
            }
        }

        /// <summary>
        /// Lengths match Table 10.
        /// </summary>
        [Test]
        public void Lengths_MatchTable10()
        {
            for (int op = 0; op < 256; op++)
            {
                Assert.That(Cpu.Instructionset.Lookup((byte)op).Length, Is.EqualTo(s_lengths[op]), "opcode " + op.ToString("X2") + "h length");
            }
        }

        /// <summary>
        /// Cycle counts match Table 10.
        /// </summary>
        [Test]
        public void Cycles_MatchTable10()
        {
            for (int op = 0; op < 256; op++)
            {
                if (op == 0xA5) continue; // reserved: throws, no cycle count in the manual
                Assert.That((int)Cpu.Instructionset.Lookup((byte)op).Cycles, Is.EqualTo((int)s_cycles[op]), "opcode " + op.ToString("X2") + "h cycles");
            }
        }

        /// <summary>
        /// Running each opcode once uses the table's cycle count and, for every instruction that
        /// does not jump to an absolute address, leaves PC just past the instruction (the
        /// relative jumps are given an offset of 0, so taken or not they land there too).
        /// </summary>
        [Test]
        public void EveryOpcode_RunsForItsCyclesAndLength()
        {
            for (int op = 0; op < 256; op++)
            {
                if (op == 0xA5) continue;
                if (op == 0x84) continue; // DIV AB has its own test (B = 0 throws)
                bool absolute = (op & 0x1F) == 0x01 || (op & 0x1F) == 0x11 // AJMP, ACALL
                    || op == 0x02 || op == 0x12 || op == 0x22 || op == 0x32 || op == 0x73;
                // The 2-byte relative jumps (JC, JNC, JZ, JNZ, SJMP, DJNZ Rn) carry the offset in
                // operand byte 1; everything else gets 30h there (a RAM address, a RAM bit).
                bool relativeInByte1 = op == 0x40 || op == 0x50 || op == 0x60 || op == 0x70 || op == 0x80 || (op & 0xF8) == 0xD8;
                SetUpCore();
                LoadAt(0x0100, (byte)op, relativeInByte1 ? (byte)0x00 : (byte)0x30, 0x00);
                S.PC = 0x0100;
                R(0) = 0x30;
                R(1) = 0x31;
                S.SP = 0x50;
                S.B = 3;
                S.ACC = 0x12;

                int cycles = Step();

                Assert.That(cycles, Is.EqualTo((int)s_cycles[op]), "opcode " + op.ToString("X2") + "h cycles");
                if (!absolute)
                {
                    Assert.That(S.PC, Is.EqualTo((ushort)(0x0100 + s_lengths[op])), "opcode " + op.ToString("X2") + "h PC after");
                }
            }
        }

        /// <summary>
        /// Every step counts one retired instruction and its cycles on the base.
        /// </summary>
        [Test]
        public void Step_AccountsInstructionAndCycles()
        {
            Load(0x00, 0xA4); // NOP; MUL AB
            Step();
            Step();
            Assert.That(Cpu.TotalInstructionsExecuted, Is.EqualTo(2));
            Assert.That(Cpu.TotalCycles, Is.EqualTo(5));
        }
    }
}
