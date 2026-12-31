//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The block of registers a bus error puts back is exactly D0-D7, A0-A6, USP, SSP and MSP.
    /// </summary>
    [TestFixture]
    public sealed class SavedRegistersTests
    {
        /// <summary>
        /// Every one of the 18 comes back, and the fields beside the block are not touched. Fails when a field is
        /// put between them or the runtime lays them out in another order.
        /// </summary>
        [Test]
        public void TheBlock_IsTheEighteenRegisters_AndNothingElse()
        {
            CpuState cpu = default;
            Fill(ref cpu, 100);
            cpu.PC = 1;
            cpu.PPC = 2;
            SavedRegisters saved = SavedRegisters.Of(ref cpu);
            Fill(ref cpu, 200);
            cpu.PC = 3;
            cpu.PPC = 4;

            SavedRegisters.Of(ref cpu) = saved;

            Assert.That(Registers(ref cpu), Is.EqualTo(new uint[] { 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114, 115, 116, 117 }));
            Assert.That(cpu.PC, Is.EqualTo(3u));
            Assert.That(cpu.PPC, Is.EqualTo(4u));
        }

        private static void Fill(ref CpuState s, uint first)
        {
            s.D0 = first; s.D1 = first + 1; s.D2 = first + 2; s.D3 = first + 3;
            s.D4 = first + 4; s.D5 = first + 5; s.D6 = first + 6; s.D7 = first + 7;
            s.A0 = first + 8; s.A1 = first + 9; s.A2 = first + 10; s.A3 = first + 11;
            s.A4 = first + 12; s.A5 = first + 13; s.A6 = first + 14;
            s.USP = first + 15; s.SSP = first + 16; s.MSP = first + 17;
        }

        private static uint[] Registers(ref CpuState s)
            => new uint[] { s.D0, s.D1, s.D2, s.D3, s.D4, s.D5, s.D6, s.D7, s.A0, s.A1, s.A2, s.A3, s.A4, s.A5, s.A6, s.USP, s.SSP, s.MSP };
    }
}
