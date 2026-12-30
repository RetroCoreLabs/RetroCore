//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The hardware branch into the microprogram (sequencer 5106) and the microwords it runs for constants.
    /// </summary>
    [TestFixture]
    public sealed class HardwareBranchTests
    {
        // Any address outside the handlers: the word the microprogram would have gone to.
        private const ushort Interrupted = 0x0B6;

        /// <summary>
        /// Table 13 of the reference manual against gate 5E of the sequencer: the two are separate
        /// sources, and the gate wants the microprogram exactly where the table says something is done to
        /// a constant for a float or a double.
        /// </summary>
        /// <param name="bytes">Data bytes after the address code; 0 is the six bit constant.</param>
        /// <param name="single">Branch for a single float operand.</param>
        /// <param name="wide">Branch for a double float operand.</param>
        [TestCase(0, true, true)]
        [TestCase(1, true, true)]
        [TestCase(2, true, true)]
        [TestCase(4, false, true)]
        [TestCase(8, false, false)]
        public void Constants_ThatNeedTheMicroprogram(int bytes, bool single, bool wide)
        {
            Assert.That((Wanted(OperandType.Float, bytes), Wanted(OperandType.Double, bytes)), Is.EqualTo((single, wide)));
            Assert.That(Wanted(OperandType.Word, bytes) || Wanted(OperandType.Halfword, bytes)
                || Wanted(OperandType.Byte, bytes) || Wanted(OperandType.Bit, bytes), Is.False, "never for a whole number");
        }

        private static bool Wanted(OperandType type, int bytes)
        {
            return HardwareBranch.IsWantedForConstant(type, OperandSpecifier.TreatConstant(type, bytes));
        }

        /// <summary>HBRET (107B) goes to the saved address and leaves the stack alone.</summary>
        [Test]
        public void HbRet_GoesToTheSavedAddress()
        {
            CpuState s = new CpuState { Mpc = 0x16C, HardwareBranch = Interrupted, Stack1 = 0x11, Stack2 = 0x22 };
            Assert.That(Sequencer.Step(ref s, 0x47, 0x33), Is.EqualTo(Interrupted));
            Assert.That((s.Stack1, s.Stack2), Is.EqualTo(((ushort)0x11, (ushort)0x22)));
        }

        /// <summary>
        /// The words for an operand that is not the first one, run from the real control store: the
        /// constant is converted in the data-in and constant registers, and the microprogram goes on where
        /// it was.
        /// </summary>
        /// <param name="treatment">What is done to the constant.</param>
        /// <param name="constant">The constant in the data-in register.</param>
        /// <param name="most">The data-in register afterwards.</param>
        /// <param name="least">The constant register afterwards.</param>
        [TestCase(ConstantTreatment.ConvertToFloat, 0xFFFFFFFDu, 0xC0A00000u, 0x55555555u, TestName = "Handler: -3 to float")]
        [TestCase(ConstantTreatment.ConvertToDouble, 0xFFFFFFFDu, 0xC0A00000u, 0u, TestName = "Handler: -3 to double")]
        [TestCase(ConstantTreatment.ConvertToDouble, 256u, 0x42400000u, 0u, TestName = "Handler: 256 to double")]
        [TestCase(ConstantTreatment.LeastHalfZero, 0x40D00000u, 0x40D00000u, 0u, TestName = "Handler: float to double")]
        public void ConversionWords_ForALaterOperand(ConstantTreatment treatment, uint constant, uint most, uint least)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            cpu.Regs.MemData = constant;
            cpu.Regs.Constant = 0x55555555;
            cpu.State.HardwareBranch = Interrupted;
            cpu.State.Mpc = HardwareBranch.EntryForConstant(treatment, false);
            int words = 0;
            while (cpu.State.Mpc != Interrupted && words < 10)
            {
                cpu.Tick();
                words++;
            }

            Assert.That((cpu.State.Mpc, cpu.Regs.MemData, cpu.Regs.Constant), Is.EqualTo((Interrupted, most, least)), $"after {words} words");
        }
    }
}
