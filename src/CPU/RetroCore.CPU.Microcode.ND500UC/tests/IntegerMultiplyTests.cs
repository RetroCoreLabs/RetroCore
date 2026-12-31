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
    /// The two microwords that fetch the halves of a 64-bit product are two whole multiplications. The first has the shift count 40B in its short argument
    /// (ND-05.012.01, 5.1: a multiply takes a shift count), the second none.
    /// </summary>
    [TestFixture]
    public class IntegerMultiplyTests
    {
        private const ushort LowHalfOfMul4 = 0x2E6;         // 001346B
        private const ushort MultiplyRegisters = 0xEBD;     // 007275B: AM#23 := AM#22 * AM#20

        private static readonly byte[] s_wMul4 = [0xFC, 0x28, 0xD1, 0xD2, 0xD3];

        /// <summary>
        /// A multiplication after the one that gave the high half multiplies its own operands. The unit holds nothing between two functions.
        /// </summary>
        [Test]
        public void TheWordAfterTheHighHalf_MultipliesItsOwnOperands()
        {
            bool seen = false;
            OracleState seed = new OracleState();
            seed.X[1] = 0x12345678;
            seed.X[2] = 0x9ABCDEF;
            OracleRunner.RunMicroOnly(s_wMul4, seed, null, null, out _, microPerTick: cpu =>
            {
                if (seen || cpu.State.Mpc != LowHalfOfMul4)
                {
                    return;
                }

                seen = true;
                uint a = cpu.Regs.Am[18];
                uint b = cpu.Regs.Am[16];
                uint old = cpu.Regs.Am[19];
                cpu.Regs.Am[18] = 6;
                cpu.Regs.Am[16] = 7;
                cpu.State.Mpc = MultiplyRegisters;
                cpu.Tick();
                Assert.That(cpu.Regs.Am[19], Is.EqualTo(42));

                // Back to the instruction, which has to end as if nothing had been between.
                cpu.Regs.Am[18] = a;
                cpu.Regs.Am[16] = b;
                cpu.Regs.Am[19] = old;
                cpu.State.Mpc = LowHalfOfMul4;
            });
            Assert.That(seen, Is.True);
        }

        /// <summary>
        /// Both halves of a product, signed (MUL4) and unsigned (UMUL).
        /// </summary>
        /// <param name="unsigned">
        /// True for UMUL.
        /// </param>
        /// <param name="a">
        /// The first factor.
        /// </param>
        /// <param name="b">
        /// The second factor.
        /// </param>
        [TestCase(false, 0x12345678u, 0x09ABCDEFu)]
        [TestCase(false, 0xFFFFFFFFu, 5u)]
        [TestCase(false, 0x80000000u, 0x80000000u)]
        [TestCase(true, 0xFFFFFFFFu, 0xFFFFFFFFu)]
        [TestCase(true, 0x80000000u, 2u)]
        public void BothHalves(bool unsigned, uint a, uint b)
        {
            ulong product = unsigned ? (ulong)a * b : (ulong)((long)(int)a * (int)b);
            OracleState seed = new OracleState();
            seed.X[1] = a;
            seed.X[2] = b;
            byte[] code = unsigned ? [0xFC, 0x80, 0xD1, 0xD2, 0xD3] : s_wMul4;
            OracleState end = OracleRunner.RunMicroOnly(code, seed, null, null, out _);
            Assert.That((end.X[0], end.X[3]), Is.EqualTo(((uint)(product >> 32), (uint)product)));
        }
    }
}
