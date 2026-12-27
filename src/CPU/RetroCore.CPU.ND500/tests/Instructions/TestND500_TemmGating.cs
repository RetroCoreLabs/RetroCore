//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// SETE, CLTE, OTE1:= and OTE2:= against the trap enable modification mask (TEMM).
    /// ND-05.009.4 16.5 / 16.6: "If a bit in this mask is set, the corresponding bit in the local
    /// trap enable register is modifiable. An attempt to modify a non-modifiable bit will cause an
    /// illegal operand value trap condition." 16.7 says the same for loading OTE.
    /// IOV is ST bit 16; with OTE clear the trap is not taken, so the bit stays set in ST and the
    /// trap enable register keeps its old value.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public class TestND500_TemmGating
    {
        private const uint IovBit = 1u << 16;

        private static TestResult Run(int[] bytes, ND500RegisterState initial, ND500RegisterState final)
        {
            initial.PC = 0x1000;
            ND500Test test = new ND500Test
            {
                Name = "temm",
                Bytes = bytes,
                Initial = new ND500State { Regs = initial },
                Final = new ND500State { Regs = final },
            };
            return ND500OpcodeTester.ExecuteTest(test, 0);
        }

        [Test]
        public void Sete_BitNotInTemm_TrapsIov_OteUnchanged()
        {
            // FD 39 03 = SETE 3
            TestResult r = Run(new[] { 0xFD, 0x39, 0x03 },
                new ND500RegisterState { TEMM1 = 0xFFFFFFF7u, TEMM2 = 0xFFFFFFFFu },
                new ND500RegisterState { ST = IovBit, OTE1 = 0 });
            Assert.That(r.Passed, Is.True, r.ToString());
        }

        [Test]
        public void Sete_BitInTemm_SetsBit()
        {
            TestResult r = Run(new[] { 0xFD, 0x39, 0x03 },
                new ND500RegisterState { TEMM1 = 0x00000008u },
                new ND500RegisterState { ST = 0, OTE1 = 0x00000008u });
            Assert.That(r.Passed, Is.True, r.ToString());
        }

        [Test]
        public void Ote1Load_ChangedBitNotInTemm_TrapsIov_OteUnchanged()
        {
            // FD BB 40 = OTE1:= B.0; B.0 holds 0x00000001, TEMM1 allows nothing
            ND500RegisterState init = new ND500RegisterState { B = 0x2000 };
            ND500Test test = new ND500Test
            {
                Name = "ote1",
                Bytes = new[] { 0xFD, 0xBB, 0x40 },
                Initial = new ND500State { Regs = init, Ram = new[] { new[] { 0x2000, 0 }, new[] { 0x2001, 0 }, new[] { 0x2002, 0 }, new[] { 0x2003, 1 } } },
                Final = new ND500State { Regs = new ND500RegisterState { ST = IovBit, OTE1 = 0 } },
            };
            init.PC = 0x1000;
            TestResult r = ND500OpcodeTester.ExecuteTest(test, 0);
            Assert.That(r.Passed, Is.True, r.ToString());
        }
    }
}
