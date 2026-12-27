//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.ND500;   // ND500Double - native-double seeding (answer-key format)
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// DOUBLE DIVIDE cross-check, the sibling of MacroOracleDoubleSubMulCorpusTests:
    ///   D1 / R2 = 0xE8 0xD1 -> DIVD (entry 1358, microcode 002516), D1 := D1 / D2
    ///
    /// <para><b>DISPATCH FIX (audit 2026-07-23):</b></para>
    /// Opcode 0xE8 ("/", variantNumber 4 = dataTypes[BY,H,W,F,D][4] = D) is the DOUBLE divide. The
    /// dispatch map previously mis-routed map[232-235] to DIVW (entry 1304, the 32-bit WORD divide),
    /// which truncated the 64-bit double operands to a word quotient. The correct routine is
    /// DIVD @002516 (=entry 1358, verified in MICRO-5800-B30.md), dataType D (=5). This mirrors the
    /// known 0x78 word-divide fix (commit 585010f16), where a divide opcode pointed at the wrong-width
    /// microcode routine.
    ///
    /// The double lives in the A:E register pair (A[n]=HIGH 32, E[n]=low 32 - the hardware-evidenced
    /// convention), same as the double ADD/SUB/MUL corpora. This test pins the microword B30 double
    /// quotient + status flags against the functional CpuND500 double answer key.
    /// </summary>
    [TestFixture]
    public class MacroOracleDoubleDivideCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public MacroOracleState Seed = new MacroOracleState();
        }

        private static ulong D(long v) => ND500Double.FromInt64(v).Bits;
        private static ulong DF(double v) => ND500Double.FromIeee754Double(v).Bits;

        // Seed a double value V into register pair n (0-based): A[n] = HIGH 32, E[n] = LOW 32.
        // A = HIGH matches the hardware-evidenced functional ReadDoubleRegister = (A<<32)|E
        // (1988-libc: 10.0 -> A = 0x41100000). Both engines use A=HIGH; DIVD itself migrated
        // to A=high on 2026-08-09 (see CpuND5000UC.OrOperandBank). [was A=low until then]
        private static void SetD(MacroOracleState s, int n, ulong nativeBits)
        {
            s.A[n] = (uint)(nativeBits >> 32);  // HIGH 32
            s.E[n] = (uint)nativeBits;          // LOW 32
        }

        private static MacroOracleState Seed(Action<MacroOracleState> setup)
        {
            MacroOracleState s = new MacroOracleState();
            setup(s);
            return s;
        }

        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();
            // D1 / R2 (0xE8 0xD1): D1 := D1 / D2 (order matters - not commutative).
            c.Add(new Case { Label = "D1 / R2 (10/2=5)", Code = new byte[] { 0xE8, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(10)); SetD(s, 1, D(2)); }) });
            c.Add(new Case { Label = "D1 / R2 (42/6=7)", Code = new byte[] { 0xE8, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(42)); SetD(s, 1, D(6)); }) });
            c.Add(new Case { Label = "D1 / R2 (7/2=3.5)", Code = new byte[] { 0xE8, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(7)); SetD(s, 1, D(2)); }) });
            c.Add(new Case { Label = "D1 / R2 (-12/3=-4)", Code = new byte[] { 0xE8, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(-12)); SetD(s, 1, D(3)); }) });
            c.Add(new Case { Label = "D1 / R2 (1/4=0.25)", Code = new byte[] { 0xE8, 0xD1 }, Seed = Seed(s => { SetD(s, 0, D(1)); SetD(s, 1, D(4)); }) });
            c.Add(new Case { Label = "D1 / R2 (2.5/0.5=5)", Code = new byte[] { 0xE8, 0xD1 }, Seed = Seed(s => { SetD(s, 0, DF(2.5)); SetD(s, 1, DF(0.5)); }) });
            c.Add(new Case { Label = "D1 / R2 (1.5/1.5=1)", Code = new byte[] { 0xE8, 0xD1 }, Seed = Seed(s => { SetD(s, 0, DF(1.5)); SetD(s, 1, DF(1.5)); }) });
            return c;
        }

        [Test]
        public void DoubleDivideCorpus_CrossCheck_ReportAll()
        {
            List<Case> corpus = BuildCorpus();
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== double DIVIDE oracle (functional ND-500 vs microword B30 DIVD 002516) ===");
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                report.AppendLine(r.Match
                    ? $"[MATCH ] {cs.Label,-26} D1=0x{r.Micro.A[0]:X8}{r.Micro.E[0]:X8}"
                    : $"[DIVERGE] {cs.Label,-26} -> {r.Diff}  (funcD1=0x{r.Functional.A[0]:X8}{r.Functional.E[0]:X8} microD1=0x{r.Micro.A[0]:X8}{r.Micro.E[0]:X8})");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// GUARD (rewritten 2026-08-09): double DIVIDE (0xE8) is GREEN on both cores. History of the
        /// two bugs this guard used to pin: (1) map[232-235] mis-routed to DIVW(1304) - fixed
        /// 2026-08-02 to DIVD(1358, dt5); (2) DIVD ran as an E=high half-order island while the
        /// harness/corpus seed A=high, so the dividend's high half read E1=0 and DIVD took its
        /// dividend==0 tail (or, seeded A=low here, "returned the dividend") - fixed 2026-08-09 by
        /// migrating DIVD's operand banks + result pair store to the engine-wide A=high convention
        /// (CpuND5000UC.OrOperandBank / ConvertAwareDestBank / OperandRouter case 31). The "broken
        /// functional double-divide key" recorded 2026-08-02 was this same seeding-convention
        /// mismatch, not a functional bug. Now both engines agree bit-exactly on the corpus above;
        /// this guard pins that agreement.
        /// </summary>
        [Test]
        public void DoubleDivide_BothCoresAgree()
        {
            List<Case> corpus = BuildCorpus();
            foreach (Case cs in corpus)
            {
                MacroInstructionOracle.Result r = MacroInstructionOracle.RunBoth(cs.Code, cs.Seed);
                Assert.That(r.Match, Is.True,
                    $"'{cs.Label}' diverged: {r.Diff} (funcD1=0x{r.Functional.A[0]:X8}{r.Functional.E[0]:X8} " +
                    $"microD1=0x{r.Micro.A[0]:X8}{r.Micro.E[0]:X8}) - double divide regressed " +
                    "(DIVD A=high migration 2026-08-09)");
            }
        }
    }
}
