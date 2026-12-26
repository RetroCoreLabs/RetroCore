//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Smoke
{
    /// <summary>
    /// Translation correctness for <see cref="RealModeSegmenter"/> — covers
    /// the common-case (seg shifted left 4) plus off computation, the high-
    /// end wrap-to-zero behaviour at the 1 MB mark, the zero-segment IVT
    /// region, and the never-fault contract.
    /// </summary>
    [TestFixture]
    public class RealModeSegmenterTests
    {
        [TestCase((ushort)0x0000, (ushort)0x0000, 0x00000u)]
        [TestCase((ushort)0x0000, (ushort)0x1000, 0x01000u)]
        [TestCase((ushort)0x1000, (ushort)0x0000, 0x10000u)]
        [TestCase((ushort)0x1000, (ushort)0x1234, 0x11234u)]
        [TestCase((ushort)0xF000, (ushort)0xFFF0, 0xFFFF0u)]     // 8086 reset vector
        [TestCase((ushort)0xFFFF, (ushort)0x0010, 0x00000u)]     // wrap past 1 MB
        public void Translate_ComputesShiftPlusOffsetWrappedTo20Bits(ushort seg, ushort off, uint expected)
        {
            var segmenter = new RealModeSegmenter();

            bool ok = segmenter.Translate(off, AccessKind.Read, seg,
                out uint pa, out int space, out TranslationFault fault);

            Assert.That(ok, Is.True);
            Assert.That(pa, Is.EqualTo(expected));
            Assert.That(space, Is.EqualTo(0));
            Assert.That(fault, Is.EqualTo(TranslationFault.None));
        }

        [Test]
        public void Translate_RealMode_NeverReturnsFalse()
        {
            var segmenter = new RealModeSegmenter();
            for (uint off = 0; off <= 0xFFFF; off += 0x101)
            {
                bool ok = segmenter.Translate(off, AccessKind.Write, 0x1234,
                    out _, out _, out TranslationFault fault);
                Assert.That(ok, Is.True);
                Assert.That(fault, Is.EqualTo(TranslationFault.None));
            }
        }

        [Test]
        public void TestAddress_IsSideEffectFree_AndProducesSameResultAsTranslate()
        {
            var segmenter = new RealModeSegmenter();

            segmenter.Translate(0x1234, AccessKind.Read, 0x4000,
                out uint paTranslate, out _, out _);
            segmenter.TestAddress(0x1234, AccessKind.Read, 0x4000,
                out uint paTest, out _, out _);

            Assert.That(paTest, Is.EqualTo(paTranslate));
        }
    }
}
