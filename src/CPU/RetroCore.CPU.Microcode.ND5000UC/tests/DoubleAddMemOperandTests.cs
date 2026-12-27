//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Locks the D-type (double-precision float) ADD with a MEMORY operand: the microword must feed
    /// the memory double into the AAP, not read an empty register.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug this exists to catch</b></para>
    /// D-type is double-precision FLOAT and D_n = (A_n : E_n) with A = HIGH. The double-AAP feed used a net-effect
    /// model that reads BOTH operands from the register file - correct for register operands, but a
    /// MEMORY operand's value was never loaded into Wrf[OcaReg], so opVal read 0 and the AAP computed
    /// 0. Concretely "D1 + &lt;mem double 0x5555555500000000&gt;" produced micro D1=0 (Z=1) while the
    /// functional produced D1=0x5555555500000000 (Z=0, the small addend lost to FP rounding). The
    /// divergence was invisible in the sweep because the golden recorded only a1-a4, never e1-e4 - the
    /// high half where it lived. Fixed by sourcing the OCA operand from memory (OcaEa, big-endian
    /// high:low) when OcaKind==3. See CpuND5000UC double-AAP block and the e1-e4 generator capture.
    /// <para>LIVE oracle case (functional CpuND500 vs microword CpuND5000UC): asserts the FULL 64-bit
    /// D1 (E1:A1) agrees, so the high-half divergence this bug produced cannot hide.</para>
    /// </remarks>
    [TestFixture]
    public class DoubleAddMemOperandTests
    {
        // D1 CHAIN... no: D1-type ADD with a B-relative memory operand: 5C C2 55 55 (the corpus form).
        private static readonly byte[] DtypeAddMemOperand = { 0x5C, 0xC2, 0x55, 0x55 };

        [Test]
        public void DoubleAdd_MemoryOperand_FullResultMatchesFunctional()
        {
            MacroOracleState seed = new MacroOracleState();
            // A = HIGH, E = LOW (hardware-evidenced functional convention). Seed D1 = 0.0 by leaving
            // the HIGH (A) word zero -> exponent field 0 -> decodes to 0.0; the nonzero filler lives
            // in the LOW (E) word and does not affect the value. [half-swap fix 2026-08-04]
            seed.A[0] = 0x00000000; // A1 = HIGH half of D1 (exponent 0 -> 0.0)
            seed.E[0] = 0x40000000; // E1 = LOW half (irrelevant to the value)
            seed.B = 8192;

            MacroInstructionOracle.MemCell[] mem =
            {
                // big-endian double at B(0x2000)+0x5555 = 30037: 55 55 55 55 00 00 00 00
                new MacroInstructionOracle.MemCell(30037, 4, 0x55555555),
                new MacroInstructionOracle.MemCell(30041, 4, 0x00000000),
            };

            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(DtypeAddMemOperand, seed, 8192, mem, null);

            ulong microD1 = ((ulong)r.Micro.A[0] << 32) | r.Micro.E[0];      // A = HIGH, E = LOW
            ulong funcD1 = ((ulong)r.Functional.A[0] << 32) | r.Functional.E[0];

            // The microword must now feed the memory operand into the AAP: full 64-bit D1 must agree
            // with the functional, AND be non-zero (the pre-fix bug produced 0).
            Assert.That(microD1, Is.EqualTo(funcD1),
                $"D-type ADD full D1 (E1:A1) must match functional; micro=0x{microD1:X16} func=0x{funcD1:X16}");
            Assert.That(microD1, Is.Not.Zero,
                "the memory operand must reach the AAP (pre-fix bug produced 0)");
            // Z must reflect the full (non-zero) result.
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "Z=0 for a non-zero double result");
            Assert.That(r.Micro.Zro, Is.EqualTo(r.Functional.Zro), "Z must match the functional");
        }
    }
}
