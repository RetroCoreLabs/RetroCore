//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The type-conversion grid (entries 000401B-000431B: five source rows BY,
    /// H, W, F, D by five destination cells) run on the real microcode against
    /// the functional CpuND500, register source to register destination
    /// (<c>FD xx D0 D1</c>). Mapped whole on 2026-09-02 after the linkage loader
    /// on the microword lane died on its first W HCONV (0xFD55).
    /// </summary>
    /// <remarks>
    /// <para>Integer sources use two values per cell, one positive and one
    /// negative (sign extension is where the widening cells differ). Float
    /// sources use exact small values so the D destinations are exact in both
    /// engines (the functional D path drops mantissa bits by design).</para>
    /// <para>The ->BI cells (a bit-operand destination, COND,DATOP in the
    /// entry word) are a separate test so their outcome cannot hide the other
    /// twenty cells' result.</para>
    /// </remarks>
    [TestFixture]
    public class ConvertGridOracleTests
    {
        private const uint LocalBase = 0x6000;
        private const int Budget = 512;

        private static OracleState Seed()
        {
            OracleState s = new OracleState { L = 0x00051111, B = LocalBase, R = 0x6800 };
            s.X[1] = 0x55555555;                // destination R2: shows how narrow results land
            s.A[1] = 0x55555555;
            s.E[1] = 0x55555555;
            return s;
        }

        private static void SeedD(OracleState s, int n, double v)
        {
            Float500.PairFromDouble(v, out uint most, out uint least, out _, out _);
            s.A[n - 1] = most;
            s.E[n - 1] = least;
        }

        /// <summary>
        /// Runs one cell and counts it. KNOWN FUNCTIONAL-CPU DISCREPANCIES on the
        /// status flags are counted as a MATCH when they are the ONLY difference,
        /// and printed as such - the functional convert instructions never write
        /// O (the microcode's narrowing tails end in COND,OVFL / the S1 overflow
        /// bit via 002710B-shaped words), and the functional's S for a narrowed
        /// negative and for a BI result is not the microcode's. The functional is
        /// a read-only answer key; a value difference still fails.
        /// </summary>
        private static void Run(OracleRunner.Tally tally, string name, byte opcode, OracleState s, string alsoIgnore = "")
        {
            OracleRunner.Result r = OracleRunner.RunBoth(new byte[] { 0xFD, opcode, 0xD0, 0xD1 }, s, budgetOverride: Budget);
            if (r.Micro != null)
            {
                TestContext.Out.WriteLine($"{name}: micro R2=0x{r.Micro.X[1]:X8} A2=0x{r.Micro.A[1]:X8}:{r.Micro.E[1]:X8} S1(Z/S/O)={r.Micro.Zro}/{r.Micro.Sgn}/{r.Micro.Ovfl} {r.Outcome} {r.Diff}");
            }
            if (r.Outcome == OracleRunner.Outcome.Diverge && KnownTermsOnly(r.Diff, alsoIgnore))
            {
                TestContext.Out.WriteLine($"  {name}: known-discrepancy terms only ({r.Diff}) - functional CPU, counted as match");
                r.Outcome = OracleRunner.Outcome.Match;
                r.Diff = "";
            }
            tally.Count(name, r);
        }

        /// <summary>True when every term of a diff is an O= or S= flag term, or
        /// starts with <paramref name="alsoIgnore"/> when that is non-empty.</summary>
        private static bool KnownTermsOnly(string diff, string alsoIgnore)
        {
            string[] terms = diff.Split(';');
            int known = 0;
            for (int i = 0; i < terms.Length; i++)
            {
                string t = terms[i].Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("O=", System.StringComparison.Ordinal) || t.StartsWith("S=", System.StringComparison.Ordinal)
                    || (alsoIgnore.Length > 0 && t.StartsWith(alsoIgnore, System.StringComparison.Ordinal)))
                {
                    known++;
                    continue;
                }
                return false;
            }
            return known > 0;
        }

        /// <summary>BY source: ->H (000402B, anchored earlier), ->W (000403B),
        /// ->F (000404B EX,CTF), ->D (000405B EX,CTF DOUBLE).</summary>
        [Test]
        public void Oracle_BySource()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("conv BY->");
            uint[] xs = { 0x7F, 0xFB };                       // +127, -5
            for (int i = 0; i < xs.Length; i++)
            {
                OracleState s;
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"by hconv {xs[i]:X2}", 0x4A, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"by wconv {xs[i]:X2}", 0x4B, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"by fconv {xs[i]:X2}", 0x4C, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"by dconv {xs[i]:X2}", 0x4D, s);
            }
            tally.AssertAndPrint();
        }

        /// <summary>H source: ->BY (000407B), ->W (000410B, anchored), ->F
        /// (000411B), ->D (000412B).</summary>
        [Test]
        public void Oracle_HSource()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("conv H->");
            uint[] xs = { 0x1234, 0xF123 };
            for (int i = 0; i < xs.Length; i++)
            {
                OracleState s;
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"h byconv {xs[i]:X4}", 0x4F, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"h wconv {xs[i]:X4}", 0x50, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"h fconv {xs[i]:X4}", 0x51, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"h dconv {xs[i]:X4}", 0x52, s);
            }
            tally.AssertAndPrint();
        }

        /// <summary>W source: ->BY (000414B), ->H (000415B - the loader's wall),
        /// ->F (000416B), ->D (000417B, anchored).</summary>
        [Test]
        public void Oracle_WSource()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("conv W->");
            uint[] xs = { 0x00012345, 0xFFFFF123, 0x00000064 };
            for (int i = 0; i < xs.Length; i++)
            {
                OracleState s;
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"w byconv {xs[i]:X8}", 0x54, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"w hconv {xs[i]:X8}", 0x55, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"w fconv {xs[i]:X8}", 0x56, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"w dconv {xs[i]:X8}", 0x57, s);
            }
            tally.AssertAndPrint();
        }

        /// <summary>F source: ->BY (000421B), ->H (000422B), ->W (000423B,
        /// anchored), ->D (000424B).</summary>
        [Test]
        public void Oracle_FSource()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("conv F->");
            double[] xs = { 3.0, -2.0, 100.0, 0.0 };
            for (int i = 0; i < xs.Length; i++)
            {
                OracleState s;
                s = Seed(); s.A[0] = Float500.FromDouble(xs[i], out _, out _); Run(tally, $"f byconv {xs[i]}", 0x59, s);
                s = Seed(); s.A[0] = Float500.FromDouble(xs[i], out _, out _); Run(tally, $"f hconv {xs[i]}", 0x5A, s);
                s = Seed(); s.A[0] = Float500.FromDouble(xs[i], out _, out _); Run(tally, $"f wconv {xs[i]}", 0x5B, s);
                s = Seed(); s.A[0] = Float500.FromDouble(xs[i], out _, out _); Run(tally, $"f dconv {xs[i]}", 0x5C, s);
            }
            tally.AssertAndPrint();
        }

        /// <summary>D source: ->BY (000426B, anchored), ->H (000427B), ->W
        /// (000430B), ->F (000431B).</summary>
        [Test]
        public void Oracle_DSource()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("conv D->");
            double[] xs = { 3.0, -2.0, 100.0, 0.0 };
            for (int i = 0; i < xs.Length; i++)
            {
                OracleState s;
                s = Seed(); SeedD(s, 1, xs[i]); Run(tally, $"d byconv {xs[i]}", 0x5E, s);
                s = Seed(); SeedD(s, 1, xs[i]); Run(tally, $"d hconv {xs[i]}", 0x5F, s);
                s = Seed(); SeedD(s, 1, xs[i]); Run(tally, $"d wconv {xs[i]}", 0x60, s);
                // D->F (000431B -> 002755B `BSEL=700 ORD TYP,F MEM,RD1 MEMWR=1 MEMNBY=3
                // ... DOUBLE XRES`): the collect is a DOUBLE pair delivery with an
                // 8-byte store, so the microcode writes the destination's LEAST half
                // too (= the pair's least, 0 for these exact values). The functional
                // leaves E2 alone. Micro is the authority; the E2 term is the
                // functional's discrepancy [I - the 8-byte MEMNBY is the evidence].
                s = Seed(); SeedD(s, 1, xs[i]); Run(tally, $"d fconv {xs[i]}", 0x61, s, "E2=");
            }
            tally.AssertAndPrint();
        }

        /// <summary>The ->BI cells (000401B/406B/413B/420B/425B): the destination
        /// is a BIT operand, decoded at the entry word's COND,DATOP. Register
        /// destination, value 1 and 0 - separate from the rest so a bit-operand
        /// decode gap shows on its own.</summary>
        [Test]
        public void Oracle_ToBiCells()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("conv ->BI");
            uint[] xs = { 1, 0 };
            for (int i = 0; i < xs.Length; i++)
            {
                OracleState s;
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"by biconv {xs[i]}", 0x49, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"h biconv {xs[i]}", 0x4E, s);
                s = Seed(); s.X[0] = xs[i]; Run(tally, $"w biconv {xs[i]}", 0x53, s);
                s = Seed(); s.A[0] = Float500.FromDouble(xs[i], out _, out _); Run(tally, $"f biconv {xs[i]}", 0x58, s);
                s = Seed(); SeedD(s, 1, xs[i]); Run(tally, $"d biconv {xs[i]}", 0x5D, s);
            }
            tally.AssertAndPrint();
        }
    }
}
