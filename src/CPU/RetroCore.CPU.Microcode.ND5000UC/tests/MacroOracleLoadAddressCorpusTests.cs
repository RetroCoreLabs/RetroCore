//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// LOAD-ADDRESS family bring-up notes + oracle scaffold (axis B). The W/F variants of RLADDR /
    /// BLADDR / LADDR resolve an operand's effective address and write it to a base register WITHOUT
    /// reading the operand's data (operation <c>addr(operand) -&gt; R</c>, ND-500 Reference Manual
    /// 15.5/15.6). The functional <see cref="RetroCore.CPU.ND500.CpuND500"/> implements these
    /// (Instructions/SYSTEM/Rladdr.cs, Bladdr.cs, Laddr.cs) and is the answer key.
    ///
    /// <para><b>Investigation (2026-07-23), from the JSON sweep "Data type 7 memory access" bucket -
    /// the single biggest UNSUPPORTED reason:</b></para>
    /// <list type="number">
    ///   <item>Opcode 0xBE (RLADDR) is BOTH the W and F variant (spec/instructions.md 5718-5719,
    ///   same hex); the reconstructed dispatch map left its data type -1, so the microword's TYP,DR
    ///   effective-address resolution fell through to <c>AccessWidth(7)</c> and threw. The natural
    ///   fix is a <c>dataType:0</c> (WORD) override in dispatch-map-b30.json (both W and F scale x4).</item>
    ///   <item>The RLADDR microcode (MICRO-5800-B30.md 000766/000767) is:
    ///   <c>766: LADDR ADACT AB=11</c> then <c>767: ALU,XOR A,SPEC,DACR B,SC14 D,DAC,LDRES ST,SAVA
    ///   G,OOPS</c>. So <c>A,SPEC,DACR</c> reads back the resolved ADACT effective address (== the
    ///   DAC address-output latch <c>LatchedEa</c>) - now implemented in OperandRouter and VERIFIED
    ///   to unblock the swapper's ENTS at 0o4257 (same LADDR-ADACT-then-DACR pattern).</item>
    ///   <item><b>OPEN:</b> the microword writes the resolved address to <c>D,DAC,LDRES</c>
    ///   (DacLdres), NOT to the architectural R register the functional CPU updates, and word 767's
    ///   <c>ST,SAVA</c> latches flags from <c>EA XOR SC14</c>. So RLADDR does not yet produce the
    ///   architectural result: the R-routing (via the <c>AB=11</c> ADACT output / DacLdres-&gt;R
    ///   relationship) is unresolved. Until that lands, the dataType:0 override is deliberately NOT
    ///   applied (it would trade a clean throw for a flag/R divergence), and this cross-check is
    ///   pending rather than asserting.</item>
    /// </list>
    ///
    /// <para><b>R observability:</b> the load-address result lands in R (or B), which the oracle
    /// state did not used to carry. R is now part of <see cref="MacroOracleState"/> and the
    /// functional bridge, so once the R-routing lands this file can flip to a hard assertion.</para>
    /// </summary>
    [TestFixture]
    public class MacroOracleLoadAddressCorpusTests
    {
        private sealed class Case
        {
            public string Label = "";
            public byte[] Code = Array.Empty<byte>();
            public uint B;   // base register B seeded into both engines (b-relative operands use it)
        }

        // Real bytes lifted verbatim from RetroCore.CPU.ND500.Tests/TestData/JsonTests/Comprehensive/
        // SYSTEM_rladdr.json (the functional-generated golden corpus). B=8192 in every vector.
        private static List<Case> BuildCorpus()
        {
            List<Case> c = new List<Case>();
            c.Add(new Case { Label = "W1 rladdr b.0", Code = new byte[] { 190, 64 }, B = 8192 });
            c.Add(new Case { Label = "W1 rladdr b.1", Code = new byte[] { 190, 193, 1 }, B = 8192 });
            c.Add(new Case { Label = "W1 rladdr b.255", Code = new byte[] { 190, 193, 255 }, B = 8192 });
            // W/F BLADDR (opcode 0xFD63): addr(b.disp) -> B. Bytes from SYSTEM_bladdr.json.
            c.Add(new Case { Label = "W1 bladdr b.1", Code = new byte[] { 253, 99, 193, 1 }, B = 8192 });
            c.Add(new Case { Label = "W1 bladdr b.255", Code = new byte[] { 253, 99, 193, 255 }, B = 8192 });
            // W/F LADDR (opcode 0xFD3C+(n-1)): addr(b.disp) -> Xn (integer register X1..X4). Bytes from
            // SYSTEM_laddr.json ("W1 laddr b.0" = {253,60,64} -> i1=8192, st=0). W2..W4 use the next three
            // opcodes with the same b.0 operand (0x40), targeting X2..X4. This exercises the D,ALU,REG37
            // (Dest 31) commit resolving through the OR,N pending-ORD,IN latch set by LADDRN @000761 - the
            // REG37 D-path that needed only the Rin dispatch metadata (rin=n-1) to route addr->Rn.
            c.Add(new Case { Label = "W1 laddr b.0", Code = new byte[] { 253, 60, 64 }, B = 8192 });
            c.Add(new Case { Label = "W2 laddr b.0", Code = new byte[] { 253, 61, 64 }, B = 8192 });
            c.Add(new Case { Label = "W3 laddr b.0", Code = new byte[] { 253, 62, 64 }, B = 8192 });
            c.Add(new Case { Label = "W4 laddr b.0", Code = new byte[] { 253, 63, 64 }, B = 8192 });
            // Non-zero displacement (b.1) so the address (and thus Z=0) is exercised distinctly per register.
            c.Add(new Case { Label = "W1 laddr b.1", Code = new byte[] { 253, 60, 193, 1 }, B = 8192 });
            c.Add(new Case { Label = "W2 laddr b.1", Code = new byte[] { 253, 61, 193, 1 }, B = 8192 });
            return c;
        }

        /// <summary>
        /// Diagnostic: reports, per load-address case, whether the microword throws (still-open
        /// blocker) or the micro-vs-functional diff. Never fails - it documents the current
        /// bring-up state for the next session. The strict assertion is deferred (see class notes).
        /// </summary>
        [Test]
        public void LoadAddressCorpus_ReportAll()
        {
            StringBuilder report = new StringBuilder();
            report.AppendLine("=== load-address family: functional answer key vs microword B30 (bring-up state) ===");
            foreach (Case cs in BuildCorpus())
            {
                string line;
                try
                {
                    MacroInstructionOracle.Result r =
                        MacroInstructionOracle.RunBoth(cs.Code, new MacroOracleState(), cs.B, null, null);
                    line = $"[{(r.Diff.Length == 0 ? "MATCH" : "DIFF")}] {cs.Label,-18} R: func=0x{r.Functional.R:X8} micro=0x{r.Micro.R:X8}  diff={(r.Diff.Length == 0 ? "-" : r.Diff)}";
                }
                catch (Exception ex)
                {
                    line = $"[BLOCKED] {cs.Label,-18} {ex.Message}";
                }
                report.AppendLine(line);
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// The microword load-address result (R + every architectural register/flag) must match the
        /// functional CpuND500. Unblocked once the datatype-0 override let RLADDR resolve its EA, the
        /// A,SPEC,DACR read returned that EA, and D,DAC,LDRES committed it to R (the LOADR commit
        /// path). All three parts landed 2026-07-23, so this is now a hard cross-check.
        /// </summary>
        [Test]
        public void LoadAddressCorpus_MicroMatchesFunctional()
        {
            foreach (Case cs in BuildCorpus())
            {
                MacroInstructionOracle.Result r =
                    MacroInstructionOracle.RunBoth(cs.Code, new MacroOracleState(), cs.B, null, null);
                Assert.That(r.Diff, Is.Empty,
                    $"'{cs.Label}' microword must agree with the functional CPU (R = the load-address result)");
            }
        }
    }
}
