//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// WHY DOES <c>OTE1:=</c> BEHAVE AS IF IT READ ZERO? Plan item T4.6.
    ///
    /// <para><b>The observation.</b> The 2026-09-22 golden sweep has <c>MOVE_ote1_=</c> and
    /// <c>MOVE_ote2_=</c> at 60 of 76 diverging and <c>MOVE_st1_=</c> at 76 of 76, all
    /// <c>flags-only</c>. The vectors seed <c>0xDEADBEEF</c> in memory; the functional lane's
    /// recorded <c>final.ote1</c> IS <c>0xDEADBEEF</c> with <c>st=0x80</c> (S, for a negative
    /// value), while the microword lane answers <c>Z=1 S=0</c> - which is what reading zero looks
    /// like. The sweep does not compare <c>ote1</c>, so only the flag consequence is visible and
    /// "failed to load", "loaded from the wrong address" and "loaded but set no flags" are all
    /// still open.</para>
    ///
    /// <para><b>The candidate cause, from the carve rather than from guessing.</b>
    /// <c>DispatchMap500.cs:1544</c> says it outright: "a load may only change the bits TEMM
    /// permits, which is why <c>ote1:=</c> is not a plain register write". Entry <c>000464B</c>
    /// reaches worker <c>012503B</c>, which reads context offset <c>214B</c> (TEMM1) BEFORE
    /// <c>164B</c> (OTE1) and merges. With no SINTRAN to patch the control store, the context base
    /// in <c>007773B</c> is whatever the raw image holds, so an unseeded TEMM1 is a zero mask - and
    /// a zero mask lets no bits through, which would produce exactly the zero the flags report.
    /// If that is the cause then the MICROWORD lane is faithful and the corpus, which records a
    /// functional CPU that writes the value verbatim, is the side that is wrong.</para>
    ///
    /// <para><b>MEASURED 2026-09-22, and it settles T4.6: the mask is the cause and the MICROWORD
    /// LANE IS RIGHT.</b> Same instruction, same operand, only the TEMM1 cell varied:</para>
    /// <code>
    /// TEMM1 (0x8C = 214B) = 0x00000000  ->  OTE1 (0x74 = 164B) = 0x00000000
    /// TEMM1 (0x8C = 214B) = 0xFFFFFFFF  ->  OTE1 (0x74 = 164B) = 0xDEADBEEF
    /// </code>
    /// <para>With the mask open the engine delivers precisely the value the corpus expects. So it
    /// does not fail to load, does not read the wrong address and does set the flags - it applies
    /// the TEMM1 merge the microcode specifies, and the vectors never seed TEMM1. The functional
    /// CPU writes the register verbatim, so the corpus records the unmasked behaviour and the
    /// divergence is the corpus's, not the engine's.</para>
    ///
    /// <para><b>A second thing came out of this for free.</b> The context offsets 164B/214B and a
    /// context block based at 0 in the oracle harness were previously taken from the pcb layout
    /// and graded <c>FamilyInferred</c>. They are now MEASURED: writing 0x8C changes what the
    /// instruction produces at 0x74, which no amount of pcb-order reasoning could establish.</para>
    ///
    /// <para><b>This fixture does not assume where the context block is.</b> It finds the cells by
    /// measurement. Naming an address from a control-store constant that SINTRAN patches at load
    /// time would be exactly the kind of assumption that has cost this project retractions.</para>
    /// </summary>
    [TestFixture]
    public sealed class OteLoadIsTemmMaskedTests
    {
        private const uint Base = 0x2000;                    // B register / operand base
        private const uint Operand = 0xDEADBEEF;             // what the corpus seeds and expects

        /// <summary><c>OTE1:= B.0</c> - opcode 176673B = 0xFDBB, then the short local operand
        /// byte 0x40 ("B." with displacement 0), the same three bytes the corpus emits.</summary>
        private static byte[] Ote1LoadProgram()
        {
            return new byte[] { 0xFD, 0xBB, 0x40 };
        }

        private static OracleState Seed()
        {
            return new OracleState { B = Base };
        }

        /// <summary>The operand itself, big-endian at B+0, exactly as the vector's initial ram
        /// lays it out (0xDE 0xAD 0xBE 0xEF at 8192..8195).</summary>
        private static List<OracleRunner.MemCell> OperandSeed()
        {
            return new List<OracleRunner.MemCell> { new OracleRunner.MemCell(Base, 4, Operand) };
        }

        /// <summary>Every 4-byte word in the first 512 bytes - wide enough to cover a context
        /// block based at 0, and cheap.</summary>
        private static OracleRunner.MemCell[] LowMemoryProbe()
        {
            var cells = new List<OracleRunner.MemCell>();
            for (uint a = 0; a < 0x200; a += 4)
            {
                cells.Add(new OracleRunner.MemCell(a, 4, 0));
            }
            return cells.ToArray();
        }

        /// <summary>
        /// Runs <c>OTE1:= B.0</c> and prints every low-memory word left non-zero, plus the flags.
        /// With a zero TEMM1 mask the merge should let nothing through.
        /// </summary>
        [Test]
        public void Ote1_load_with_an_unseeded_mask_writes_nothing_and_reports_zero()
        {
            OracleRunner.MemCell[] probe = LowMemoryProbe();
            OracleState after = OracleRunner.RunMicroOnly(
                Ote1LoadProgram(), Seed(), OperandSeed().ToArray(), probe, out uint[] vals,
                microCompletions: 1);

            TestContext.Out.WriteLine($"after OTE1:= B.0  (operand 0x{Operand:X8})");
            TestContext.Out.WriteLine($"  P = 0x{after.P:X8}");
            int changed = 0;
            for (int i = 0; i < probe.Length; i++)
            {
                if (vals[i] != 0)
                {
                    changed++;
                    TestContext.Out.WriteLine(
                        $"  low memory 0x{probe[i].Addr:X4} (offset {Convert.ToString(probe[i].Addr, 8)}B)"
                        + $" = 0x{vals[i]:X8}");
                }
            }
            if (changed == 0)
            {
                TestContext.Out.WriteLine(
                    "  nothing in the first 512 bytes is non-zero - the masked merge wrote nothing, "
                    + "which is the zero the sweep's Z flag is reporting. (The context block IS "
                    + "based at 0 here: the sister test moves 0x74 by writing 0x8C.)");
            }

            // A zero mask must let NOTHING through. This is the half of the story the sweep sees -
            // the engine reporting Z because the merge produced zero - and it is asserted so that
            // an engine change which started writing the register regardless of TEMM would fail
            // here rather than quietly agree with the corpus for the wrong reason.
            Assert.That(changed, Is.Zero,
                "with TEMM1 unseeded (a zero mask) the OTE1 load must write nothing, but "
                + $"{changed} low-memory word(s) came back non-zero");
        }

        /// <summary>
        /// THE DISCRIMINATOR. Same instruction, same operand, run twice - once with the candidate
        /// TEMM1 cell left at zero and once with it all ones. If the TEMM mask is what suppresses
        /// the load, the second run must let the operand through and the first must not. If both
        /// runs answer the same, the mask is NOT the cause and T4.6 needs a different hypothesis.
        /// </summary>
        [Test]
        public void Ote1_load_result_depends_on_the_temm1_mask()
        {
            // Context offsets from DispatchMap500.cs:1528-1529, taken as CANDIDATES to be tested,
            // not as established addresses: 164B = OTE1, 214B = TEMM1.
            const uint Ote1Cell = 0x74;                      // 164B
            const uint Temm1Cell = 0x8C;                     // 214B

            var results = new uint[2];
            var masks = new uint[] { 0x00000000u, 0xFFFFFFFFu };

            for (int m = 0; m < masks.Length; m++)
            {
                List<OracleRunner.MemCell> seed = OperandSeed();
                seed.Add(new OracleRunner.MemCell(Temm1Cell, 4, masks[m]));
                OracleRunner.MemCell[] check = { new OracleRunner.MemCell(Ote1Cell, 4, 0) };

                // BUDGET. At the default 64 microwords the all-ones mask does not retire: it takes
                // a visibly longer path (the trap-enable recompute 011575B-011603B, which fetches
                // OTE1/OTE2/MTE1) that the zero mask never enters. That difference is itself the
                // first evidence the cell is read; give it room so the run can be READ rather than
                // just seen to be longer.
                OracleState after = OracleRunner.RunMicroOnly(
                    Ote1LoadProgram(), Seed(), seed.ToArray(), check, out uint[] vals,
                    microCompletions: 1, budgetOverride: 4096);
                results[m] = vals[0];
                TestContext.Out.WriteLine(
                    $"TEMM1 (0x{Temm1Cell:X2} = 214B) = 0x{masks[m]:X8}  ->  "
                    + $"OTE1 (0x{Ote1Cell:X2} = 164B) = 0x{vals[0]:X8}   P = 0x{after.P:X8}");
            }

            TestContext.Out.WriteLine(
                results[0] != results[1]
                    ? "  => the result DEPENDS on TEMM1: the masked merge is real and is what the "
                      + "sweep is seeing. The corpus records a functional CPU that ignores the mask."
                    : "  => the result does NOT depend on TEMM1 at these offsets: either the context "
                      + "block is elsewhere in this image, or the mask is not the cause. T4.6 stays open.");

            // MEASURED 2026-09-22. Both directions are asserted, because either one failing means
            // something different and both are worth catching.
            Assert.That(results[0], Is.Zero,
                "a CLOSED TEMM1 mask must let nothing through - OTE1 should be untouched");
            Assert.That(results[1], Is.EqualTo(Operand),
                "an OPEN TEMM1 mask must deliver the operand verbatim. This is the value the "
                + "corpus expects, and getting it here is what shows the engine can load, "
                + "addresses the right cell and is only obeying the mask the corpus never seeds.");
        }
    }
}
