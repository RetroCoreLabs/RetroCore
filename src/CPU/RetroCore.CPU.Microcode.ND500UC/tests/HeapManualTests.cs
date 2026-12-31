//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using CpuND500 = RetroCore.CPU.ND500.CpuND500;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// GETB and FREEB on both processors: the status bits, and the stack overflow trap when there is no element to give (ND-05.009.4, 3.3, 15.13 and 15.14), and the trap for ENTB (13.10).
    /// </summary>
    /// <remarks>
    /// The microprogram tests the enable bit of the trap in word 002635B, sets the status bit in 002636B and goes to the trap entry 000627B.
    /// </remarks>
    [TestFixture]
    public sealed class HeapManualTests
    {
        private const int TrapEntry = 0x197;                // 000627B
        private const uint HeapVariables = 0xF000;
        private const uint Lists = HeapVariables + 12;
        private const uint Element = 0xA000;
        private const uint StackOverflow = 1u << 27;
        private const uint Before = 0x77777703;
        private const uint Vectors = 0x8000;
        private const uint Handler = 0x9000;

        /// <summary>
        /// The status bits stay as they are, and of a register with the size only the lowest byte counts.
        /// </summary>
        /// <param name="name">
        /// The case, for the report.
        /// </param>
        /// <param name="code">
        /// The bytes of the instruction.
        /// </param>
        /// <param name="listOfThree">
        /// The first element of 8 words, or 0.
        /// </param>
        /// <param name="listOfFour">
        /// The first element of 16 words, or 0.
        /// </param>
        /// <param name="register">
        /// The first register afterwards.
        /// </param>
        /// <param name="listOfThreeAfter">
        /// The first element of 8 words afterwards.
        /// </param>
        [TestCase("GETB of a constant", "FE 4C 03", Element, 0u, Element, 0xA100u)]
        [TestCase("GETB of a register", "FE 4C D0", Element, 0u, Element, 0xA100u)]
        [TestCase("GETB that splits", "FE 4C 03", 0u, Element, Element, Element + 0x20)]
        [TestCase("FREEB", "FD B6 03 C4 00 00 A2 00", Element, 0u, Before, 0xA200u)]
        [TestCase("FREEB with the size in a register", "FD B6 D0 C4 00 00 A2 00", Element, 0u, Before, 0xA200u)]
        public void StatusBitsStay(string name, string code, uint listOfThree, uint listOfFour, uint register, uint listOfThreeAfter)
        {
            byte[] bytes = Convert.FromHexString(code.Replace(" ", ""));
            OracleRunner.MemCell[] memory = Memory(4, listOfThree, listOfFour);
            OracleRunner.MemCell[] check = [new OracleRunner.MemCell(Lists + 12, 4, 0)];
            for (int status = 0; status < 2; status++)
            {
                OracleState seed = Seed(status);
                string expected = $"{register:X8} {listOfThreeAfter:X} {status}{status}{status}{status}{status}";
                OracleState micro = OracleRunner.RunMicroOnly(bytes, seed, memory, check, out uint[] microList, budgetOverride: 5000);
                Assert.That(Text(micro, microList), Is.EqualTo(expected), $"{name} on the microcode");
                OracleState ordinary = OracleRunner.RunFunctionalOnly(bytes, seed, memory, check, out uint[] ordinaryList);
                Assert.That(Text(ordinary, ordinaryList), Is.EqualTo(expected), $"{name} on the ordinary processor");
            }
        }

        /// <summary>
        /// No element of the size or a larger one, or a size above MAXL: a stack overflow trap, and the register keeps what it had.
        /// </summary>
        /// <param name="instruction">
        /// The bytes: GETB, or a call of a subroutine that starts with ENTB.
        /// </param>
        /// <param name="instructions">
        /// The number of instructions in it.
        /// </param>
        /// <param name="largest">
        /// The largest size that is allowed, MAXL.
        /// </param>
        /// <param name="listOfFour">
        /// The first element of 16 words, or 0.
        /// </param>
        [TestCase("FE 4C 03", 1, 4u, 0u, Description = "GETB, all lists are empty")]
        [TestCase("FE 4C 03", 1, 2u, Element, Description = "GETB, larger than MAXL")]
        [TestCase("C3 00 00 50 06 00 BD 03", 2, 4u, 0u, Description = "ENTB, all lists are empty")]
        [TestCase("C3 00 00 50 06 00 BD 03", 2, 2u, Element, Description = "ENTB, larger than MAXL")]
        public void NothingToGive_Traps(string instruction, int instructions, uint largest, uint listOfFour)
        {
            byte[] code = Convert.FromHexString(instruction.Replace(" ", ""));
            OracleRunner.MemCell[] memory = Memory(largest, 0, listOfFour);
            bool enabled = false;
            bool trapped = false;
            uint register = 0;
            uint status = 0;
            try
            {
                OracleRunner.RunMicroOnly(code, Seed(0), memory, null, out _, budgetOverride: 2000, microPerTick: cpu =>
                {
                    if (!enabled)
                    {
                        enabled = true;
                        cpu.Regs.Te = StackOverflow;
                    }

                    if (!trapped && cpu.ExecCount[TrapEntry] != 0)
                    {
                        trapped = true;
                        register = cpu.Regs.X[0];
                        status = cpu.Regs.S1;
                    }
                });
            }
            catch (Exception) when (trapped)
            {
                // The trap has no handler here, and there is no ND-100 to tell.
            }

            Assert.That((trapped, register, status & StackOverflow), Is.EqualTo((true, Before, StackOverflow)), "microcode");

            // The ordinary processor goes to the handler that the trap handler vector names. A handler starts with ENTT.
            CpuND500? processor = null;
            OracleState seed = Seed(0);
            seed.Tha = Vectors;
            OracleRunner.RunFunctionalOnly(code, seed, [.. memory, new OracleRunner.MemCell(Vectors + 4 * 27, 4, Handler), new OracleRunner.MemCell(Handler, 4, 0xBC102003)], null, out _, instructions, functionalSetup: cpu =>
            {
                processor = cpu;
                cpu.regs.OTE1 = StackOverflow;
            });
            Assert.That((processor!.regs.PC, processor.regs.I1, processor.regs.ST.STO), Is.EqualTo((Handler, Before, true)), "ordinary processor");
        }

        private static OracleRunner.MemCell[] Memory(uint largest, uint listOfThree, uint listOfFour)
            =>
            [
                new OracleRunner.MemCell(HeapVariables, 4, largest), new OracleRunner.MemCell(Lists + 12, 4, listOfThree), new OracleRunner.MemCell(Lists + 16, 4, listOfFour),
                new OracleRunner.MemCell(Element, 4, listOfThree != 0 ? 0xA100u : 0),
            ];

        private static OracleState Seed(int status)
        {
            OracleState seed = new OracleState { Tos = HeapVariables, K = status, Zro = status, Cry = status, Sgn = status, Ovfl = status };
            seed.X[0] = Before;
            return seed;
        }

        private static string Text(OracleState end, uint[] list) => $"{end.X[0]:X8} {list[0]:X} {end.K}{end.Zro}{end.Cry}{end.Sgn}{end.Ovfl}";
    }
}
