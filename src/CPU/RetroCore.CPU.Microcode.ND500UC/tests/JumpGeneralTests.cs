//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// JUMPG, the jump to the address in an operand (ND-05.009.4, 13.2), on the new fetch unit, also through a table.
    /// </summary>
    [TestFixture]
    public sealed class JumpGeneralTests
    {
        private const byte JumpGeneral = 0xB4;
        private const uint Local = 0x2000;
        private const uint Table = Local + 0x40;
        private const uint K = 1u << 8;
        private const uint DescriptorRange = 1u << 25;

        /// <summary>Before: B.8 = 5010H, R1 = 5020H, R3 = 1, and a table of three addresses at B.40H.</summary>
        /// <param name="code">The instruction.</param>
        /// <param name="target">P afterwards.</param>
        [TestCase(new byte[] { JumpGeneral, 0x42 }, 0x5010u, Description = "in memory")]
        [TestCase(new byte[] { JumpGeneral, 0xD0 }, 0x5020u, Description = "in a register")]
        [TestCase(new byte[] { JumpGeneral, 0xCF, 0x00, 0x00, 0x50, 0x30 }, 0x5030u, Description = "a constant")]
        [TestCase(new byte[] { JumpGeneral, 0xD6, 0x40 }, 0x5050u, Description = "indexed")]
        public void Target(byte[] code, uint target)
        {
            Assert.That(Run(code, 1, out _), Is.EqualTo(target));
        }

        /// <summary>
        /// JUMPG DESC(B.16)(R3), the manual's jump table. "If a descriptor range trap occurs, the next instruction to be executed is
        /// the one following the JUMPG instruction."
        /// </summary>
        /// <param name="index">R3.</param>
        /// <param name="target">P afterwards.</param>
        /// <param name="k">K afterwards.</param>
        /// <param name="outside">The descriptor range bit afterwards.</param>
        [TestCase(0, 0x5040u, false, false)]
        [TestCase(1, 0x5050u, false, false)]
        [TestCase(2, 0x5060u, true, false, Description = "the last one")]
        [TestCase(3, 0x5003u, true, true, Description = "after the table")]
        [TestCase(-1, 0x5003u, true, true, Description = "before the table")]
        public void Table_ThroughADescriptor(int index, uint target, bool k, bool outside)
        {
            uint p = Run([JumpGeneral, 0xF2, 0x44], index, out uint status);
            Assert.That((p, (status & K) != 0, (status & DescriptorRange) != 0), Is.EqualTo((target, k, outside)));
        }

        private static uint Run(byte[] code, int index, out uint status)
        {
            OracleState seed = new OracleState { B = Local };
            seed.X[0] = 0x5020;
            seed.X[2] = (uint)index;
            OracleRunner.MemCell[] memory =
            [
                new OracleRunner.MemCell(Local + 8, 4, 0x5010),
                new OracleRunner.MemCell(Local + 16, 4, 3),
                new OracleRunner.MemCell(Local + 20, 4, Table),
                new OracleRunner.MemCell(Table, 4, 0x5040),
                new OracleRunner.MemCell(Table + 4, 4, 0x5050),
                new OracleRunner.MemCell(Table + 8, 4, 0x5060),
            ];
            uint s1 = 0;
            long taken = 0;
            OracleState after = OracleRunner.RunMicroOnly(code, seed, memory, null, out _,
                microInspect: cpu =>
                {
                    s1 = cpu.Regs.S1;
                    taken = cpu.Prefetch.Board.OperandInstructionsTaken;
                });
            Assert.That(taken, Is.EqualTo(1), "instructions with an operand on the new unit");
            status = s1;
            return after.P;
        }
    }
}
