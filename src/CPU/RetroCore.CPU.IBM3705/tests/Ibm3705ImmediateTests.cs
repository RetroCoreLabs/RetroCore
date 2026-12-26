//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>The eight RI instructions (GC30-3004-6 pages 4-8 to 4-17). Register 3 is 18 bits; latches are 2 for C, 1 for Z.</summary>
    [TestFixture]
    public sealed class Ibm3705ImmediateTests
    {
        /// <summary>Run <paramref name="op"/> with register 3 = <paramref name="before"/>.</summary>
        [TestCase("LRI", 0x825A, 0x2FFFFu, 0x25AFFu, 2u)]
        [TestCase("LRI", 0x835A, 0x2FFFFu, 0x2FF5Au, 2u)]
        [TestCase("LRI", 0x8300, 0x2FFFFu, 0x2FF00u, 1u)]
        [TestCase("LRI", 0x83A5, 0x2FFFFu, 0x2FFA5u, 2u)]
        [TestCase("ARI", 0x9310, 0x100F0u, 0x10100u, 0u)]
        [TestCase("ARI", 0x93F0, 0x10020u, 0x10110u, 0u)]
        [TestCase("ARI", 0x9301, 0x1FFFFu, 0x20000u, 3u)]
        [TestCase("ARI", 0x9302, 0x3FFFFu, 0x00001u, 2u)]
        [TestCase("ARI", 0x9210, 0x1F0AAu, 0x200AAu, 3u)]
        [TestCase("ARI", 0x9211, 0x010AAu, 0x021AAu, 0u)]
        [TestCase("ARI", 0x9220, 0x1F0AAu, 0x210AAu, 2u)]
        [TestCase("SRI", 0xA301, 0x10100u, 0x100FFu, 0u)]
        [TestCase("SRI", 0xA305, 0x10005u, 0x10000u, 1u)]
        [TestCase("SRI", 0xA301, 0x10000u, 0x0FFFFu, 2u)]
        [TestCase("SRI", 0xA210, 0x10FAAu, 0x0FFAAu, 2u)]
        [TestCase("SRI", 0xA20F, 0x10FAAu, 0x100AAu, 1u)]
        [TestCase("CRI", 0xB312, 0x1AA12u, 0x1AA12u, 1u)]
        [TestCase("CRI", 0xB313, 0x1AA12u, 0x1AA12u, 2u)]
        [TestCase("CRI", 0xB311, 0x1AA12u, 0x1AA12u, 0u)]
        [TestCase("CRI", 0xB2AB, 0x1AA12u, 0x1AA12u, 2u)]
        [TestCase("XRI", 0xC30F, 0x1AA3Cu, 0x1AA33u, 2u)]
        [TestCase("XRI", 0xC2AA, 0x1AA3Cu, 0x1003Cu, 1u)]
        [TestCase("ORI", 0xD30F, 0x1AA30u, 0x1AA3Fu, 2u)]
        [TestCase("ORI", 0xD200, 0x100FFu, 0x100FFu, 1u)]
        [TestCase("ORI", 0xD3C3, 0x1AA5Au, 0x1AADBu, 2u)]
        [TestCase("NRI", 0xE30F, 0x1AA3Cu, 0x1AA0Cu, 2u)]
        [TestCase("NRI", 0xE255, 0x1AA3Cu, 0x1003Cu, 1u)]
        [TestCase("TRM", 0xF304, 0x1AA3Cu, 0x1AA3Cu, 2u)]
        [TestCase("TRM", 0xF255, 0x1AA3Cu, 0x1AA3Cu, 1u)]
        public void Immediate(string name, int op, uint before, uint after, uint latches)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Set(3, before);
            f.Cpu.Registers.FLAGS = latches ^ 3;
            f.Run(op);
            Assert.That(f.Cpu.Instructionset.Lookup((uint)op).OpCodeName, Is.EqualTo(name));
            Assert.That(f.Reg(3), Is.EqualTo(after), "register 3");
            Assert.That(f.Cz, Is.EqualTo(latches), "latches");
            Assert.That(f.Reg(0), Is.EqualTo(0x1002u));
        }

        /// <summary>The R field picks registers 1, 3, 5 and 7, the only ones with bytes.</summary>
        [TestCase(0x8111, 1u)]
        [TestCase(0x8311, 3u)]
        [TestCase(0x8511, 5u)]
        [TestCase(0x8711, 7u)]
        public void The_field_picks_an_odd_register(int op, uint register)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create();
            f.Run(op);
            for (uint i = 1; i < 8; i++) Assert.That(f.Reg(i), Is.EqualTo(i == register ? 0x11u : 0u), "register " + i);
        }
    }
}
