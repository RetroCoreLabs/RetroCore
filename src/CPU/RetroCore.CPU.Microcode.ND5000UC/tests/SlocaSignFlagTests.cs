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
    /// Locks the SLOCA (string-locate-element) main-status S/Sgn flag against the REAL B30
    /// microcode: SLOCA ALWAYS ends with S = 0 — it never sets S = 1 on any exit.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug this exists to catch</b></para>
    /// The functional CpuND500 (Sloca.cs) and nd500x used to force <c>S = 1</c> whenever the scan
    /// reached the end of the string without a match (and on the empty / outside-source early exits),
    /// following the manual's prose "The S bit is set to 1 if the end of the string is reached".
    /// That is wrong. In the real B30 microcode SLOCA leaves the Sign bit at 0 on every exit:
    /// <list type="bullet">
    ///   <item>Match path F02 @010133 does <c>ST,SAVA</c> on <c>A,BM00 = 1&lt;&lt;0 = 1</c> (positive)
    ///         so it latches Sgn=0.</item>
    ///   <item>The empty / descriptor-range exit routes through SOUR_RANGE @010134 and likewise ends
    ///         with Sgn=0 — verified EMPIRICALLY here: the microword produces S=0 even when S is
    ///         SEEDED to 1, i.e. it actively clears rather than merely leaving it.</item>
    ///   <item>SLOCA's own terminating-conditions table lists only K and Z — never S.</item>
    /// </list>
    /// So the functional cores over-set S=1, diverging on every SYSTEM_sloca vector (golden S=1 !=
    /// microword S=0). The corpus seeds ST=0, so the fix (clear S=0) matches the microword there;
    /// this test additionally seeds S=1 to prove the clear is active, not incidental.
    /// <para>These are LIVE oracle cases (functional CpuND500 vs microword CpuND5000UC). Reference:
    /// ND-500 Reference Manual chapter 14.15 (SLOCA), B30 microcode SLOCABI/SOUR_RANGE.</para>
    /// </remarks>
    [TestFixture]
    public class SlocaSignFlagTests
    {
        // BI SLOCA B.100, B.200 — the exact form the golden corpus exercises: FD AF 59 72.
        // With no descriptor memory seeded the source descriptor reads count=0 (no match), which is
        // precisely the path where the functional cores used to over-set S.
        private static readonly byte[] BiSlocaSourceTest = { 0xFD, 0xAF, 0x59, 0x72 };

        [TestCase(0, TestName = "sloca_nomatch_ends_S0_when_seeded_0")]
        [TestCase(1, TestName = "sloca_nomatch_ends_S0_when_seeded_1")]
        public void Sloca_EndsWithSignClear_MatchesMicroword(int seedSgn)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.Sgn = seedSgn; // seeding 1 proves the clear is ACTIVE, not merely leaving S alone
            seed.B = 0;

            // No descriptor memory -> element_count = 0 -> no-match exit (the divergent path).
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(BiSlocaSourceTest, seed, 0, null, null);

            // Microword truth: SLOCA always ends S=0 (clears even a seeded 1).
            Assert.That(r.Micro.Sgn, Is.EqualTo(0),
                "microword: SLOCA ends with S=0 (match F02 ST,SAVA A,BM00 -> Sgn=0; empty/range via SOUR_RANGE also 0)");
            // The functional answer key must now agree (it used to force S=1 on end-of-string).
            Assert.That(r.Functional.Sgn, Is.EqualTo(0),
                "functional: SLOCA must end S=0; the manual's 'S=1 at end of string' is not what the microcode does");
        }
    }
}
