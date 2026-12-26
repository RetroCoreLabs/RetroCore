// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    [TestFixture]
    [Timeout(5000)]
    public class FlagHelpersTests
    {
        [Test]
        public void NFlag8_Bit7Set_ReturnsNonZeroBit7()
        {
            int n = FlagHelpers.NFlag8(0x80);
            Assert.That(n & 0x80, Is.Not.EqualTo(0));
        }

        [Test]
        public void NFlag8_Bit7Clear_ReturnsClearBit7()
        {
            int n = FlagHelpers.NFlag8(0x7F);
            Assert.That(n & 0x80, Is.EqualTo(0));
        }

        [Test]
        public void NFlag16_Bit15Set_ReturnsNonZeroBit7()
        {
            int n = FlagHelpers.NFlag16(0x8000);
            Assert.That(n & 0x80, Is.Not.EqualTo(0));
        }

        [Test]
        public void NFlag32_Bit31Set_ReturnsNonZeroBit7()
        {
            int n = FlagHelpers.NFlag32(0x80000000);
            Assert.That(n & 0x80, Is.Not.EqualTo(0));
        }

        [Test]
        public void ZFlag8_Zero_ReturnsZero()
        {
            Assert.That(FlagHelpers.ZFlag8(0), Is.EqualTo(0));
        }

        [Test]
        public void ZFlag8_NonZero_ReturnsNonZero()
        {
            Assert.That(FlagHelpers.ZFlag8(1), Is.Not.EqualTo(0));
        }

        [Test]
        public void ZFlag16_OnlyHighBitsSet_ReturnsZero()
        {
            // Value 0x10000 has bit 16 set but low 16 bits are 0
            Assert.That(FlagHelpers.ZFlag16(0x10000), Is.EqualTo(0));
        }

        [Test]
        public void VFlagAdd8_PositiveOverflow()
        {
            // 0x70 + 0x70 = 0xE0 — positive overflow (both positive, result negative)
            int v = FlagHelpers.VFlagAdd8(0x70, 0x70, 0xE0);
            Assert.That(v & 0x80, Is.Not.EqualTo(0), "Should detect positive overflow");
        }

        [Test]
        public void VFlagAdd8_NoOverflow()
        {
            // 0x10 + 0x20 = 0x30 — no overflow
            int v = FlagHelpers.VFlagAdd8(0x10, 0x20, 0x30);
            Assert.That(v & 0x80, Is.EqualTo(0));
        }

        [Test]
        public void VFlagSub8_Overflow()
        {
            // 0x80 - 0x01 = 0x7F — negative underflow (negative - positive = positive)
            int v = FlagHelpers.VFlagSub8(0x01, 0x80, 0x7F);
            Assert.That(v & 0x80, Is.Not.EqualTo(0));
        }

        [Test]
        public void CFlagAdd32_CarryDetected()
        {
            // 0xFFFFFFFF + 1 = 0x00000000 with carry
            int c = FlagHelpers.CFlagAdd32(0xFFFFFFFF, 1, 0);
            Assert.That(c & 0x100, Is.Not.EqualTo(0), "Should detect carry");
        }

        [Test]
        public void CFlagAdd32_NoCarry()
        {
            int c = FlagHelpers.CFlagAdd32(1, 2, 3);
            Assert.That(c & 0x100, Is.EqualTo(0));
        }

        [Test]
        public void SetFlagsLogic_ZeroResult()
        {
            CpuState cpu = default;
            cpu.VFlag = 0x80; // pre-set
            cpu.CFlag = 0x100; // pre-set

            FlagHelpers.SetFlagsLogic(ref cpu, 0, OperationSize.Byte);

            Assert.That(cpu.NotZFlag, Is.EqualTo(0), "Z should be set for zero");
            Assert.That(cpu.NFlag & 0x80, Is.EqualTo(0), "N should be clear for zero");
            Assert.That(cpu.VFlag, Is.EqualTo(0), "V should be cleared by logic op");
            Assert.That(cpu.CFlag, Is.EqualTo(0), "C should be cleared by logic op");
        }

        [Test]
        public void SetFlagsLogic_NegativeByteResult()
        {
            CpuState cpu = default;
            FlagHelpers.SetFlagsLogic(ref cpu, 0xFF, OperationSize.Byte);

            Assert.That(cpu.NFlag & 0x80, Is.Not.EqualTo(0), "N should be set for 0xFF byte");
            Assert.That(cpu.NotZFlag, Is.Not.EqualTo(0), "Z should be clear for non-zero");
        }

        [Test]
        public void SignExtend8_Negative()
        {
            Assert.That(FlagHelpers.SignExtend8(0x80), Is.EqualTo(0xFFFFFF80u));
        }

        [Test]
        public void SignExtend8_Positive()
        {
            Assert.That(FlagHelpers.SignExtend8(0x7F), Is.EqualTo(0x0000007Fu));
        }

        [Test]
        public void SignExtend16_Negative()
        {
            Assert.That(FlagHelpers.SignExtend16(0x8000), Is.EqualTo(0xFFFF8000u));
        }

        [Test]
        public void SignExtend16_Positive()
        {
            Assert.That(FlagHelpers.SignExtend16(0x7FFF), Is.EqualTo(0x00007FFFu));
        }

        [Test]
        public void XFlagAs1_Set()
        {
            CpuState cpu = default;
            cpu.XFlag = 0x100;
            Assert.That(FlagHelpers.XFlagAs1(ref cpu), Is.EqualTo(1));
        }

        [Test]
        public void XFlagAs1_Clear()
        {
            CpuState cpu = default;
            cpu.XFlag = 0;
            Assert.That(FlagHelpers.XFlagAs1(ref cpu), Is.EqualTo(0));
        }

        [Test]
        public void MsbMask_CorrectForAllSizes()
        {
            Assert.That(FlagHelpers.MsbMask(OperationSize.Byte), Is.EqualTo(0x80u));
            Assert.That(FlagHelpers.MsbMask(OperationSize.Word), Is.EqualTo(0x8000u));
            Assert.That(FlagHelpers.MsbMask(OperationSize.Long), Is.EqualTo(0x80000000u));
        }
    }
}
