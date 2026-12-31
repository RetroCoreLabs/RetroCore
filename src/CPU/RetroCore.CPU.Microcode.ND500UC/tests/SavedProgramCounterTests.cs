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
    /// Saved P takes the old P on every clock of P, except in a word with bit 142 (ND-05.012.01, "SP (old program counter) clock inhibit").
    /// </summary>
    [TestFixture]
    public sealed class SavedProgramCounterTests
    {
        private const uint Program = OracleRunner.Program;

        /// <summary>After each instruction saved P is the one that ended.</summary>
        [Test]
        public void SavedP_IsTheInstructionBefore()
        {
            // W1 := 5 ; W2 := 6 ; W3 := 7
            (uint P, uint Saved) last = default;
            OracleRunner.RunMicroOnly([0x0C, 0x05, 0x0D, 0x06, 0x0E, 0x07], new OracleState(), null, null, out _, microCompletions: 2,
                microInspect: cpu => last = (cpu.Regs.P, cpu.Regs.Sp));
            Assert.That(last, Is.EqualTo((Program + 4, Program + 2)));
        }

        /// <summary>A word with bit 142 clocks P and leaves saved P: 002224B, and 002664B, the same word without the bit.</summary>
        /// <param name="address">The word.</param>
        /// <param name="saved">Saved P after it.</param>
        [TestCase(0x494, 0x111u)]
        [TestCase(0x5B3, 0x222u)]
        public void Bit142_HoldsSavedP(int address, uint saved)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            cpu.Regs.Sp = 0x111;
            cpu.Regs.P = 0x222;
            cpu.Regs.NpcLatch = 0x333;
            cpu.State.Mpc = (ushort)address;
            cpu.Tick();
            Assert.That((cpu.Regs.P, cpu.Regs.Sp), Is.EqualTo((0x333u, saved)));
        }

        /// <summary>A block move of no elements touches nothing, so a destination on a page that is not there gives no fault.</summary>
        /// <param name="count">The number of elements.</param>
        /// <param name="faults">The page is asked for.</param>
        [TestCase(0, false)]
        [TestCase(1, true)]
        public void BlockMoveToAMissingPage(byte count, bool faults)
        {
            // W BMOVE from B+8 to the absolute address 3800, which has no page
            CpuND500UC? engine = null;
            try
            {
                OracleRunner.RunBoth([0xFE, 0x79, 0x42, 0xC4, 0, 0, 0x38, 0, count], new OracleState { B = 0x2000 },
                    [new OracleRunner.MemCell(0x8008, 4, 1)], null, [new OracleRunner.MmuPage(4, 16)],
                    microSetup: cpu => engine = cpu);
            }
            catch (System.Exception) when (faults)
            {
                // Nobody brings the page.
            }

            Assert.That(engine!.Regs.Dmm.FaultWasWrite, Is.EqualTo(faults));
        }
    }
}
