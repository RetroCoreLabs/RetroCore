// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    [TestFixture]
    [Timeout(5000)]
    public class ConditionCodeTests
    {
        private CpuState _state;

        [SetUp]
        public void SetUp()
        {
            _state = default;
        }

        [Test]
        public void CC_True_AlwaysReturns_True()
        {
            Assert.That(ConditionCodes.Evaluate(ref _state, 0), Is.True);
        }

        [Test]
        public void CC_False_AlwaysReturns_False()
        {
            Assert.That(ConditionCodes.Evaluate(ref _state, 1), Is.False);
        }

        [Test]
        public void CC_NE_WhenNotZero()
        {
            _state.NotZFlag = 1; // Not zero → NE is true
            Assert.That(ConditionCodes.Evaluate(ref _state, 6), Is.True);

            _state.NotZFlag = 0; // Zero → NE is false
            Assert.That(ConditionCodes.Evaluate(ref _state, 6), Is.False);
        }

        [Test]
        public void CC_EQ_WhenZero()
        {
            _state.NotZFlag = 0; // Zero → EQ is true
            Assert.That(ConditionCodes.Evaluate(ref _state, 7), Is.True);

            _state.NotZFlag = 1; // Not zero → EQ is false
            Assert.That(ConditionCodes.Evaluate(ref _state, 7), Is.False);
        }

        [Test]
        public void CC_HI_ClearAndNotZero()
        {
            _state.CFlag = 0;
            _state.NotZFlag = 1;
            Assert.That(ConditionCodes.Evaluate(ref _state, 2), Is.True); // HI: C=0 AND Z=0

            _state.CFlag = 0x100; // Carry set
            Assert.That(ConditionCodes.Evaluate(ref _state, 2), Is.False);
        }

        [Test]
        public void CC_LS_CarryOrZero()
        {
            _state.CFlag = 0x100;
            _state.NotZFlag = 1;
            Assert.That(ConditionCodes.Evaluate(ref _state, 3), Is.True); // LS: C=1

            _state.CFlag = 0;
            _state.NotZFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 3), Is.True); // LS: Z=1

            _state.CFlag = 0;
            _state.NotZFlag = 1;
            Assert.That(ConditionCodes.Evaluate(ref _state, 3), Is.False); // LS: C=0 AND Z=0
        }

        [Test]
        public void CC_CC_CarryClear()
        {
            _state.CFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 4), Is.True);

            _state.CFlag = 0x100;
            Assert.That(ConditionCodes.Evaluate(ref _state, 4), Is.False);
        }

        [Test]
        public void CC_CS_CarrySet()
        {
            _state.CFlag = 0x100;
            Assert.That(ConditionCodes.Evaluate(ref _state, 5), Is.True);

            _state.CFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 5), Is.False);
        }

        [Test]
        public void CC_VC_OverflowClear()
        {
            _state.VFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 8), Is.True);

            _state.VFlag = 0x80;
            Assert.That(ConditionCodes.Evaluate(ref _state, 8), Is.False);
        }

        [Test]
        public void CC_VS_OverflowSet()
        {
            _state.VFlag = 0x80;
            Assert.That(ConditionCodes.Evaluate(ref _state, 9), Is.True);

            _state.VFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 9), Is.False);
        }

        [Test]
        public void CC_PL_Positive()
        {
            _state.NFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xA), Is.True);

            _state.NFlag = 0x80;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xA), Is.False);
        }

        [Test]
        public void CC_MI_Negative()
        {
            _state.NFlag = 0x80;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xB), Is.True);

            _state.NFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xB), Is.False);
        }

        [Test]
        public void CC_GE_NEqualsV()
        {
            // N=0, V=0 → GE true
            _state.NFlag = 0;
            _state.VFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xC), Is.True);

            // N=1, V=1 → GE true
            _state.NFlag = 0x80;
            _state.VFlag = 0x80;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xC), Is.True);

            // N=1, V=0 → GE false
            _state.NFlag = 0x80;
            _state.VFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xC), Is.False);
        }

        [Test]
        public void CC_LT_NNotEqualsV()
        {
            _state.NFlag = 0x80;
            _state.VFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xD), Is.True);

            _state.NFlag = 0;
            _state.VFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xD), Is.False);
        }

        [Test]
        public void CC_GT_NEqualsVAndNotZero()
        {
            _state.NFlag = 0;
            _state.VFlag = 0;
            _state.NotZFlag = 1;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xE), Is.True);

            _state.NotZFlag = 0; // Zero → GT false
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xE), Is.False);
        }

        [Test]
        public void CC_LE_NNotEqualsVOrZero()
        {
            _state.NFlag = 0x80;
            _state.VFlag = 0;
            _state.NotZFlag = 1;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xF), Is.True); // N!=V

            _state.NFlag = 0;
            _state.VFlag = 0;
            _state.NotZFlag = 0;
            Assert.That(ConditionCodes.Evaluate(ref _state, 0xF), Is.True); // Z=1
        }

        [Test]
        public void GetMnemonic_ReturnsCorrectStrings()
        {
            Assert.That(ConditionCodes.GetMnemonic(0), Is.EqualTo("T"));
            Assert.That(ConditionCodes.GetMnemonic(1), Is.EqualTo("F"));
            Assert.That(ConditionCodes.GetMnemonic(2), Is.EqualTo("HI"));
            Assert.That(ConditionCodes.GetMnemonic(6), Is.EqualTo("NE"));
            Assert.That(ConditionCodes.GetMnemonic(7), Is.EqualTo("EQ"));
            Assert.That(ConditionCodes.GetMnemonic(0xF), Is.EqualTo("LE"));
        }
    }
}
