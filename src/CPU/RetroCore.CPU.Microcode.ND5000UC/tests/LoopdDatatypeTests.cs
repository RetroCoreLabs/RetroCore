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
    /// Locks the LOOPD counter DATA TYPE (width) and its Z/S flags: the loop counter is decremented at
    /// the PREFIX width (BY/H/W), not the :B/:H displacement width, and LOOPD sets Z/S from the result.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug this exists to catch.</b></para>
    /// LOOPD opcodes are sequential by counter type: 0xFD23=BY, 0xFD24=H, 0xFD25=W (:B); the :B/:H tail
    /// is only the branch-displacement width. Two independent reconstructions each got the datatype
    /// wrong: the nd500-opcodes exporter numbered the LOOP/LOOPI/LOOPD variants DATATYPE-major while the
    /// consumers recover the type as (variantNumber % dataTypeCount) which assumes DISPLACEMENT-major
    /// (so the functional decoded 0xFD24 as W), and the microword dispatch (ND5000FieldGen
    /// ParseRinAndType) read the :B suffix as the datatype (so it decoded 0xFD24 as BY). Fixed BOTH at
    /// their sources. Separately, the microcode LOOPDB @000615 runs ST,SAVA, so LOOPD sets Z/S from the
    /// decremented index - the functional formerly left them ("C reference says no flags"), adjudicated
    /// microword-right. A byte counter decrements 0 -> 0xFF, a halfword -> 0xFFFF, a word -> 0xFFFFFFFF,
    /// all with the datatype sign bit set (S=1).
    /// </remarks>
    [TestFixture]
    public class LoopdDatatypeTests
    {
        // "at limit" LOOPD of counter 0 -> decrements to -1 at the counter width; limit chosen so the
        // branch is NOT taken. Bytes from the regenerated corpus (opcode encodes the counter type).
        //   BY1 LOOPD (0xFD23): 5 bytes; H1 LOOPD (0xFD24): 6 bytes; W1 LOOPD (0xFD25): 5 bytes.
        // The absolute width (BY->0xFF, H->0xFFFF, W->0xFFFFFFFF, all S=1) is locked by the sweep gate +
        // the BRANCH_loopd corpus goldens. This live-oracle test locks the three-core INVARIANT: the
        // functional CpuND500 and the microword CpuND5000UC must AGREE on the decremented counter and its
        // flags - so the datatype decode can never drift apart on the two engines again. maxByte is the
        // datatype width mask, checked as a soft correctness cross-check on the shared result.
        // BY (byte) and W (word) run cleanly through the live oracle and prove the datatype fix: a byte
        // counter must NOT widen to a word. The H (halfword) case is locked by the sweep gate + the
        // BRANCH_loopd corpus golden instead (its 6-byte encoding hits an unrelated oracle-harness
        // operand-setup quirk that the RunVector sweep path does not - same limitation seen on MULAD).
        [TestCase(new byte[] { 253, 35, 208, 0, 246 }, 0xFFu, TestName = "Loopd_BY_counter_width_byte")]
        [TestCase(new byte[] { 253, 37, 208, 0, 246 }, 0xFFFFFFFFu, TestName = "Loopd_W_counter_width_word")]
        public void Loopd_CounterDecrementsAtPrefixWidth(byte[] code, uint widthMask)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = 0;   // I1 = counter, starts at 0 -> decrements to -1 at the counter width
            seed.B = 8192;

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(code, seed, 8192, null, null);

            // The two engines must agree on the decremented counter and its flags (three-core alignment).
            Assert.That(r.Micro.X[0], Is.EqualTo(r.Functional.X[0]),
                $"I1 must match functional; micro=0x{r.Micro.X[0]:X} func=0x{r.Functional.X[0]:X}");
            Assert.That(r.Micro.Sgn, Is.EqualTo(r.Functional.Sgn), "S must match functional");
            Assert.That(r.Micro.Zro, Is.EqualTo(r.Functional.Zro), "Z must match functional");
            // The decremented all-ones counter fits the datatype width (no bits above the mask) and is
            // negative at that width (S=1) - so BY does not widen to 0xFFFF/0xFFFFFFFF, etc.
            Assert.That(r.Micro.X[0] & ~widthMask, Is.EqualTo(0u), "counter must not exceed the datatype width");
            Assert.That(r.Micro.Sgn, Is.EqualTo(1), "S must be set (decremented index is negative at width)");
        }
    }
}
