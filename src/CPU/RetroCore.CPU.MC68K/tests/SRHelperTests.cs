// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    [TestFixture]
    [Timeout(5000)]
    public class SRHelperTests
    {
        private CpuState _cpu;

        [SetUp]
        public void SetUp()
        {
            _cpu = default;
            _cpu.AddressMask = 0x00FFFFFF;
        }

        [Test]
        public void GetSR_AllFlagsClear_ReturnsZero()
        {
            // NotZFlag != 0 means Z=0 in SR
            _cpu.NotZFlag = 1; // Z clear

            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr, Is.EqualTo(0));
        }

        [Test]
        public void GetSR_CarrySet_ReturnsBit0()
        {
            _cpu.NotZFlag = 1;
            _cpu.CFlag = 0x100;

            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr & 0x01, Is.EqualTo(1), "C flag should be bit 0");
        }

        [Test]
        public void GetSR_OverflowSet_ReturnsBit1()
        {
            _cpu.NotZFlag = 1;
            _cpu.VFlag = 0x80;

            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr & 0x02, Is.EqualTo(2), "V flag should be bit 1");
        }

        [Test]
        public void GetSR_ZeroSet_ReturnsBit2()
        {
            _cpu.NotZFlag = 0; // NotZFlag=0 means Z=1

            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr & 0x04, Is.EqualTo(4), "Z flag should be bit 2");
        }

        [Test]
        public void GetSR_NegativeSet_ReturnsBit3()
        {
            _cpu.NotZFlag = 1;
            _cpu.NFlag = 0x80;

            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr & 0x08, Is.EqualTo(8), "N flag should be bit 3");
        }

        [Test]
        public void GetSR_ExtendSet_ReturnsBit4()
        {
            _cpu.NotZFlag = 1;
            _cpu.XFlag = 0x100;

            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr & 0x10, Is.EqualTo(0x10), "X flag should be bit 4");
        }

        [Test]
        public void GetSR_SupervisorSet_ReturnsBit13()
        {
            _cpu.NotZFlag = 1;
            _cpu.SupervisorFlag = 1;

            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr & 0x2000, Is.EqualTo(0x2000), "S flag should be bit 13");
        }

        [Test]
        public void GetSR_InterruptMask_ReturnsBits10to8()
        {
            _cpu.NotZFlag = 1;
            _cpu.InterruptMask = 5;

            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That((sr >> 8) & 7, Is.EqualTo(5), "Interrupt mask should be in bits 10:8");
        }

        [Test]
        public void RoundTrip_SR_AllBits()
        {
            // 68000 SR mask: T1=1, S=1, I=7, X=1, N=1, Z=1, V=1, C=1
            // That's 0xA71F
            _cpu.SupervisorFlag = 1; // Need supervisor mode before SetSR
            SRHelpers.SetSR(ref _cpu, 0xA71F);
            ushort result = SRHelpers.GetSR(ref _cpu);
            Assert.That(result, Is.EqualTo(0xA71F), "SR round-trip should preserve all 68000 bits");
        }

        [Test]
        public void RoundTrip_SR_Zero()
        {
            _cpu.SupervisorFlag = 1;
            SRHelpers.SetSR(ref _cpu, 0x0000);
            ushort result = SRHelpers.GetSR(ref _cpu);
            Assert.That(result, Is.EqualTo(0x0000), "SR round-trip of zero should return zero");
        }

        [Test]
        public void RoundTrip_SR_CCROnly()
        {
            _cpu.SupervisorFlag = 1;
            SRHelpers.SetSR(ref _cpu, 0x001F);
            ushort result = SRHelpers.GetSR(ref _cpu);
            Assert.That(result & 0x1F, Is.EqualTo(0x1F), "All CCR bits should round-trip");
        }

        [Test]
        public void SetSR_SupervisorToUser_PreservesSSP()
        {
            _cpu.SupervisorFlag = 1;
            _cpu.SSP = 0x10000;
            _cpu.USP = 0x20000;

            // Switch to user mode by clearing supervisor bit
            SRHelpers.SetSR(ref _cpu, 0x0000);

            Assert.That(_cpu.SupervisorFlag, Is.EqualTo(0), "Should be in user mode");
            Assert.That(_cpu.SSP, Is.EqualTo(0x10000u), "SSP should be preserved");
        }

        [Test]
        public void GetCCR_ReturnsLower5Bits()
        {
            _cpu.CFlag = 0x100;
            _cpu.VFlag = 0x80;
            _cpu.NotZFlag = 0;
            _cpu.NFlag = 0x80;
            _cpu.XFlag = 0x100;

            byte ccr = SRHelpers.GetCCR(ref _cpu);
            Assert.That(ccr, Is.EqualTo(0x1F), "All 5 CCR bits should be set");
        }

        [Test]
        public void SetCCR_DoesNotAffectSystemByte()
        {
            _cpu.SupervisorFlag = 1;
            _cpu.InterruptMask = 7;
            _cpu.TraceFlag = 1;

            SRHelpers.SetCCR(ref _cpu, 0x1F);

            Assert.That(_cpu.SupervisorFlag, Is.EqualTo(1), "Supervisor flag should not change");
            Assert.That(_cpu.InterruptMask, Is.EqualTo(7), "Interrupt mask should not change");
            Assert.That(_cpu.TraceFlag, Is.EqualTo(1), "Trace flag should not change");
        }

        [Test]
        public void NotZFlag_Inversion_ZeroResult_MeansZFlagSet()
        {
            _cpu.NotZFlag = 0; // Result was zero
            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr & 0x04, Is.EqualTo(4), "Z flag should be SET when NotZFlag is 0");
        }

        [Test]
        public void NotZFlag_Inversion_NonZeroResult_MeansZFlagClear()
        {
            _cpu.NotZFlag = 42; // Any non-zero result
            ushort sr = SRHelpers.GetSR(ref _cpu);
            Assert.That(sr & 0x04, Is.EqualTo(0), "Z flag should be CLEAR when NotZFlag is non-zero");
        }
    }
}
