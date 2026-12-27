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
    /// CPU-STAT's heap-grow helper at 0x080040F1 (the routine that owns the `d4 + $1.0` of B31):
    /// each of its double-arithmetic instructions, run on the microword CPU against the
    /// functional CPU, from the exact register values the ND-5000 harness recorded.
    /// </summary>
    /// <remarks>
    /// B31 cause 3 (ND5000UC BUGS.md, 2026-09-27): once the 0xCC double constant decoded, CPU-STAT
    /// ran past 0x0800411B and SINTRAN answered "Illegal physical segment" 8 s into `run`. The
    /// boundary trace (RETROCORE_ND5000_UWWATCH=range, B-filtered) shows the helper entered with
    /// w1=0x800, w3=0x83A, computing w1 = (0x83A+3)>>2 = 0x20F and then
    /// <code>
    /// 0800410C: FD 57 D0 D0    w dconv  r1,r1     D1 := double(527)
    /// 08004110: FF AB D0       d4 alog2 r1        D4 := 2^D1
    /// 08004113: FE 64 D3       d1 int   r4        D1 := trunc(D4)
    /// 08004116: 3F D0          d4 comp  r1        compare D4 with D1
    /// 08004118: C5 00 0D       if = go  $0xD
    /// 0800411B: 5F CC 40 40 00 00 00 00 00 00  d4 + $1.0
    /// 08004125: FD CB D0       tha=:    r1
    /// </code>
    /// The result of that chain sets THA (top of heap), so a wrong double lands the heap outside
    /// the segment and the next touch page-faults into the swapper's EILPHSNO guard. Each step is
    /// checked separately so the FIRST diverging instruction is named, not the last symptom. The
    /// functional engine's result is the seed of the next step (answer-key chaining), so a
    /// divergence does not cascade into the later asserts.
    /// </remarks>
    [TestFixture]
    public class CpuStatHeapGrowSequenceTests
    {
        private static readonly (string name, byte[] op)[] Steps =
        {
            ("0800410C w dconv r1,r1", new byte[] { 0xFD, 0x57, 0xD0, 0xD0 }),
            ("08004110 d4 alog2 r1", new byte[] { 0xFF, 0xAB, 0xD0 }),
            ("08004113 d1 int r4", new byte[] { 0xFE, 0x64, 0xD3 }),
            ("08004116 d4 comp r1", new byte[] { 0x3F, 0xD0 }),
            ("0800411B d4 + $1.0", new byte[] { 0x5F, 0xCC, 0x40, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }),
        };

        private static MacroOracleState CopyOf(MacroOracleState s)
        {
            MacroOracleState c = new MacroOracleState { L = s.L, R = s.R, B = s.B, Zro = s.Zro, Sgn = s.Sgn, Cry = s.Cry, Ovfl = s.Ovfl, K = s.K, Pia = s.Pia };
            for (int i = 0; i < 4; i++) { c.X[i] = s.X[i]; c.A[i] = s.A[i]; c.E[i] = s.E[i]; }
            return c;
        }

        [Test]
        public void HeapGrowHelper_EveryDoubleStep_MatchesFunctional()
        {
            // The harness row at P=0x0800410E (the boundary before `w dconv`): w1=0x20F, w2=0x29,
            // w3=0x83A, w4=0x1F; B=0x1A4. Wn is the X bank (integer view); Dn is An:En - the
            // recorded W file shows dconv's result landing in Wrf[4] = A1, not in Wrf[0].
            MacroOracleState seed = new MacroOracleState { B = 0x1A4 };
            seed.X[0] = 0x20F; seed.X[1] = 0x29; seed.X[2] = 0x83A; seed.X[3] = 0x1F;

            for (int s = 0; s < Steps.Length; s++)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(Steps[s].op, CopyOf(seed), seed.B, (MacroInstructionOracle.MemCell[]?)null, null);
                TestContext.Out.WriteLine($"{Steps[s].name}: func D1={r.Functional.A[0]:X8}:{r.Functional.E[0]:X8} D4={r.Functional.A[3]:X8}:{r.Functional.E[3]:X8} Z={r.Functional.Zro} S={r.Functional.Sgn} O={r.Functional.Ovfl} | micro D1={r.Micro.A[0]:X8}:{r.Micro.E[0]:X8} D4={r.Micro.A[3]:X8}:{r.Micro.E[3]:X8} Z={r.Micro.Zro} S={r.Micro.Sgn} O={r.Micro.Ovfl} | diff: {r.Diff}");
                Assert.That(r.Match, Is.True, $"{Steps[s].name} diverges (functional!=micro): {r.Diff}");
                seed = CopyOf(r.Functional);
            }
        }
    }
}
