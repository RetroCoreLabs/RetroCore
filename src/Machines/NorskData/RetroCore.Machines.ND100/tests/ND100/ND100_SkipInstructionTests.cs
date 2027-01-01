//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// SKP: the eight conditions and the registers. ND-06.014 chapter 3.2.2.4, ND-06.029.1 page 95,
    /// microcode ND-110 007400 - 007434.
    /// </summary>
    [TestFixture]
    public sealed class ND100_SkipInstructionTests
    {
        private const ushort OP_SKP = 0xC000; // 140000
        private const int A = 5;
        private const int D = 1;
        private const int P = 2;

        // (dr), (sr), and the skips of EQL GEQ GRE MGRE UEQ LSS LST MLST as eight digits
        [TestCase(5, 5, "11110000", TestName = "SKP_Equal")]
        [TestCase(7, 5, "01111000", TestName = "SKP_Greater")]
        [TestCase(5, 7, "00001111", TestName = "SKP_Less")]
        [TestCase(0xFFFF, 1, "00011110", TestName = "SKP_MinusOneAndOne")]
        [TestCase(1, 0xFFFF, "01101001", TestName = "SKP_OneAndMinusOne")]
        // Overflow: GEQ and LSS look at the sign of the difference alone, GRE and LST at sign and overflow
        [TestCase(0x7FFF, 0x8000, "00101101", TestName = "SKP_OverflowPositive")]
        [TestCase(0x8000, 0x7FFF, "01011010", TestName = "SKP_OverflowNegative")]
        public void Conditions(int destination, int source, string skips)
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            for (int condition = 0; condition < 8; condition++)
            {
                rig.R.A = (ushort)destination;
                rig.R.D = (ushort)source;
                rig.R.STS.WriteBits(0xFF);
                rig.Run((ushort)(OP_SKP | (condition << 8) | (D << 3) | A));

                bool skip = rig.R.P == ND100InstructionRig.Code + 2;
                Assert.That(skip, Is.EqualTo(skips[condition] == '1'), "condition " + condition + ", microcode ND-110 007400 and up");
                Assert.That(rig.R.STS.ReadBits(), Is.EqualTo(0xFF), "the status register is not changed, ND-06.029.1 page 95");
            }
        }

        [Test]
        public void RegisterFieldZeroIsTheValueZero()
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig.R.STS.WriteBits(0xFF);
            rig.R.A = 0;
            rig.Run((ushort)(OP_SKP | A));
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2), "SKP A EQL 0 skips, ND-06.029.1 page 95");

            rig.Run((ushort)(OP_SKP | (A << 3)));
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2), "SKP 0 EQL A skips, ND-06.029.1 page 95");
        }

        [Test]
        public void ProgramCounterIsTheAddressOfTheNextInstruction()
        {
            ND100InstructionRig rig = new ND100InstructionRig(CpuND100.CpuType.ND110CX);
            rig.R.A = ND100InstructionRig.Code + 1;
            rig.Run((ushort)(OP_SKP | (P << 3) | A));
            Assert.That(rig.R.P, Is.EqualTo(ND100InstructionRig.Code + 2), "P as source, ND-06.029.1 page 95");
        }
    }
}
