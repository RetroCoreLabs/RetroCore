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
    /// Phase O3: exercises the cross-engine oracle DRIVER (<see cref="MacroInstructionOracle"/>).
    /// These are DIAGNOSTIC first: they run an instruction through both engines and surface the
    /// register/flag diff. Where the two engines are confirmed to agree the test asserts a match;
    /// where a divergence is a known finding it is logged, not silently swallowed.
    /// </summary>
    [TestFixture]
    public class MacroInstructionOracleTests
    {
        /// <summary>
        /// Driver plumbing: the microword side of the oracle must reproduce the known-good
        /// MacroStepTests result - <c>1 CLR</c> (0x84) clears X1 - proving RunBoth drives and
        /// snapshots the microword engine correctly, independent of the functional side.
        /// </summary>
        [Test]
        public void Clr_MicroSide_ClearsX1()
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = 0xAAAA5555;   // X1 nonzero -> 1 CLR must zero it

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(new byte[] { 0x84 }, seed);

            Assert.That(r.Micro.X[0], Is.EqualTo(0u), "microword 1 CLR must clear X1");
        }

        /// <summary>
        /// The cross-check itself on <c>1 CLR</c>. Logs both engines' post-state and the diff.
        /// If they agree, that is real evidence the ND-5000 macro byte 0x84 decodes to the same
        /// architectural effect on the functional ND-500 - the compatibility the oracle rests on.
        /// A divergence here is a FINDING (opcode-map or flag mismatch) to adjudicate, so it is
        /// reported rather than asserted-away.
        /// </summary>
        [Test]
        public void Clr_CrossCheck_RegistersAndFlagsAgree()
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = 0xAAAA5555;

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(new byte[] { 0x84 }, seed);

            TestContext.Out.WriteLine("=== 1 CLR (0x84) cross-check ===");
            TestContext.Out.WriteLine($"micro     : X1={r.Micro.X[0]:X8} P={r.Micro.P:X8} Z={r.Micro.Zro} C={r.Micro.Cry} S={r.Micro.Sgn} O={r.Micro.Ovfl}");
            TestContext.Out.WriteLine($"functional: X1={r.Functional.X[0]:X8} P={r.Functional.P:X8} Z={r.Functional.Zro} C={r.Functional.Cry} S={r.Functional.Sgn} O={r.Functional.Ovfl}");
            TestContext.Out.WriteLine($"full diff : {(r.DiffWithP.Length == 0 ? "<identical incl P>" : r.DiffWithP)}");

            // VERIFIED 2026-07-21: the microword B30 CPU and the functional ND-500 agree on every
            // architectural register AND every flag for 1 CLR - real evidence the ND-5000 macro
            // byte 0x84 has the same architectural effect on both engines.
            Assert.That(r.Match, Is.True, $"registers+flags must agree; got {r.Diff}");
            AssertPrefetchOnlyPDiff(r);
        }

        /// <summary>
        /// Cross-check on <c>W2 INV</c> (0x99): complement X2. Registers + flags must agree.
        /// </summary>
        [Test]
        public void Inv_CrossCheck_RegistersAndFlagsAgree()
        {
            MacroOracleState seed = new MacroOracleState();
            seed.X[1] = 0x0F0F0F0F;   // X2 -> ~X2 = 0xF0F0F0F0

            MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(new byte[] { 0x99 }, seed);

            TestContext.Out.WriteLine("=== W2 INV (0x99) cross-check ===");
            TestContext.Out.WriteLine($"micro     : X2={r.Micro.X[1]:X8} P={r.Micro.P:X8} Z={r.Micro.Zro} C={r.Micro.Cry} S={r.Micro.Sgn} O={r.Micro.Ovfl}");
            TestContext.Out.WriteLine($"functional: X2={r.Functional.X[1]:X8} P={r.Functional.P:X8} Z={r.Functional.Zro} C={r.Functional.Cry} S={r.Functional.Sgn} O={r.Functional.Ovfl}");
            TestContext.Out.WriteLine($"full diff : {(r.DiffWithP.Length == 0 ? "<identical incl P>" : r.DiffWithP)}");

            Assert.That(r.Micro.X[1], Is.EqualTo(0xF0F0F0F0u), "microword W2 INV must complement X2");
            Assert.That(r.Match, Is.True, $"registers+flags must agree; got {r.Diff}");
            AssertPrefetchOnlyPDiff(r);
        }

        /// <summary>
        /// Confirms the ONLY architectural difference between the two engines after a single
        /// non-branch instruction is P, and that the microword P is exactly one NOOP-terminator
        /// (1 byte) ahead of the functional PC - the documented StepOneMacroInstruction prefetch
        /// boundary, not a semantic divergence.
        /// </summary>
        private static void AssertPrefetchOnlyPDiff(MacroInstructionOracle.Result r)
        {
            Assert.That(r.Micro.P, Is.EqualTo(r.Functional.P + 1),
                "microword P must be exactly one prefetched terminator byte ahead of functional PC");
        }
    }
}
