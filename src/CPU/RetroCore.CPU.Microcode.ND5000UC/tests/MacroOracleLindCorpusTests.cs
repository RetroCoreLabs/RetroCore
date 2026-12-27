//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// LIND (Load Index, with bounds check) oracle cross-check (axis B). LIND was the SINGLE
    /// LARGEST diverging family in the JSON differential sweep (~648 vectors, "SYSTEM_lind"),
    /// and every one of those diverges was the SAME thing: the microword <see cref="CpuND5000UC"/>
    /// set the Z (and, for negative indices, S) arithmetic flag while the functional
    /// <see cref="RetroCore.CPU.ND500.CpuND500"/> answer key left them untouched.
    ///
    /// <para><b>Root cause (2026-07-23):</b> the FUNCTIONAL CPU was the buggy side. The ND-500
    /// Reference Manual §15.8 ("LIND") lists the instruction's <b>Data status bits</b> as:
    /// <c>&lt;index&gt; = 0 -&gt; Z</c> and <c>&lt;index&gt;.signbit -&gt; S</c> (in addition to
    /// the bounds-driven K/IX). The microword's real B30 microcode (MICRO-5800-B30 @001576
    /// <c>LIND ... ST,SAVA</c>) faithfully latches those flags from the loaded index; the
    /// functional <c>Lind.cs</c> (and its nd500x C port) only set K/IX and NEVER touched Z/S. So
    /// the microword was CORRECT and the functional/golden vectors (all generated from the buggy
    /// functional, all use index=0 operands so all show st=0) were WRONG. Fix landed in
    /// <c>Emulated.HW/ND/CPU/ND500/Instructions/SYSTEM/Lind.cs</c>: LIND now sets Z=(index==0) and
    /// S=index.signbit. This test locks the agreement in.</para>
    ///
    /// <para>The golden corpus operands (B.100/B.200/B.300) all read uninitialised memory (index=0),
    /// so they only ever exercise the Z=1 case. This corpus additionally exercises a non-zero
    /// in-bounds index (Z=0,S=0), a negative index (S=1), and an out-of-bounds index (K path) with
    /// KNOWN operand addresses (b.0/b.4/b.8) so the Z/S semantics are covered at real values, not
    /// just the degenerate zero.</para>
    /// </summary>
    [TestFixture]
    public class MacroOracleLindCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public uint Index;
            public uint Lower;
            public uint Upper;
        }

        // W1 LIND b.0, b.4, b.8 : index@B+0, lower@B+4, upper@B+8 (opcode 0xAC=172).
        // Operand encodings match the load-address corpus: b.0 = 0x40, b.N = 0xC1,N.
        private static readonly byte[] W1LindB0B4B8 = new byte[] { 172, 64, 0xC1, 4, 0xC1, 8 };
        private const uint BaseB = 8192;

        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();
            // index=0 -> Z=1 (the only case the golden B.100 corpus reaches).
            c.Add(new Case { Label = "index=0 (Z=1)", Index = 0, Lower = 0, Upper = 10 });
            // Non-zero, positive, in-bounds -> Z=0, S=0, K=0.
            c.Add(new Case { Label = "index=5 in-bounds", Index = 5, Lower = 0, Upper = 10 });
            // Negative index (-1) -> S=1, in bounds (-16..10) so K=0.
            c.Add(new Case { Label = "index=-1 (S=1)", Index = 0xFFFFFFFF, Lower = 0xFFFFFFF0, Upper = 10 });
            // Out of bounds (20 > 10) -> K=1, Z=0, S=0.
            c.Add(new Case { Label = "index=20 out-of-bounds", Index = 20, Lower = 0, Upper = 10 });
            return c;
        }

        /// <summary>
        /// The microword LIND (Z/S data status bits + loaded register) must match the functional
        /// CpuND500 answer key across zero / non-zero / negative / out-of-bounds indices. This is
        /// the hard cross-check that the ND-500 Reference Manual §15.8 Z/S semantics are the same
        /// on both engines (functional fixed 2026-07-23; the microword already had them right).
        /// </summary>
        [Test]
        public void LindCorpus_MicroMatchesFunctional()
        {
            foreach (Case cs in BuildCorpus())
            {
                MacroInstructionOracle.MemCell[] memSeed = new MacroInstructionOracle.MemCell[]
                {
                    new MacroInstructionOracle.MemCell(BaseB + 0, 4, cs.Index),
                    new MacroInstructionOracle.MemCell(BaseB + 4, 4, cs.Lower),
                    new MacroInstructionOracle.MemCell(BaseB + 8, 4, cs.Upper),
                };

                MacroInstructionOracle.Result r =
                    MacroInstructionOracle.RunBoth(W1LindB0B4B8, new MacroOracleState(), BaseB, memSeed, null);

                Assert.That(r.Diff, Is.Empty,
                    $"LIND '{cs.Label}': microword must agree with the functional CPU on the loaded " +
                    $"register and the Z/S/C/O flags (ND-500 Ref. Manual §15.8: index=0 -> Z, index.signbit -> S)");
            }
        }
    }
}
