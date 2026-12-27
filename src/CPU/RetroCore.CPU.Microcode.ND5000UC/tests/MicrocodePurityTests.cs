//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Keeps the ORACLE HONEST. The microword CpuND5000UC is the authority the functional CpuND500
    /// and nd500x are corrected against, so an answer it gives is only evidence when it actually
    /// came out of the control store image MICRO-5800-B30.DATA. Two things in the engine mean
    /// that is not always so:
    ///
    ///   1. TryHandleFrameOp - ten macro opcodes (the ENTER/RETURN stack-frame family) are
    ///      handled by C# that mirrors the functional CpuND500, not by microcode. An answer for
    ///      one of those cannot be used to correct the functional side; it IS the functional side.
    ///   2. Control-store addresses carrying a hard-coded special case ("State.Mpc == CsAddr.X"),
    ///      where the behaviour could not be derived from the microword fields.
    ///
    /// CpuND5000UC.Assists records both, per macro instruction. These tests make the record
    /// impossible to bypass: the address set is re-derived FROM THE SOURCE here, so adding a new
    /// special case without declaring it fails the build's test run rather than quietly widening
    /// the set of answers that only look like microcode.
    /// </summary>
    [TestFixture]
    public class MicrocodePurityTests
    {
        /// <summary>
        /// Walks up from the test binary to the package root so the source can be read. The engine
        /// source is the input to this test - that is the whole point, it checks code against code.
        /// </summary>
        private static string? EngineSourceDir()
        {
            DirectoryInfo? d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (d != null)
            {
                string candidate = Path.Combine(d.FullName, "src", "CpuND5000UC.cs");
                if (File.Exists(candidate)) { return Path.Combine(d.FullName, "src"); }
                d = d.Parent;
            }
            return null;
        }

        private static readonly Regex CsAddrRef = new Regex(@"CsAddr\.([A-Za-z0-9_]+)", RegexOptions.Compiled);

        /// <summary>
        /// Every control-store address the engine special-cases must be declared in
        /// CpuND5000UC.PatchedCsAddresses, so CpuND5000UC.Assists reports it. Re-derives the set from
        /// the source: any line (not a comment) that compares State.Mpc or CurrentCs against a
        /// CsAddr constant is a special case by definition.
        /// </summary>
        [Test]
        public void EveryAddressSpecialCase_IsDeclared_SoAssistsReportsIt()
        {
            string? dir = EngineSourceDir();
            if (dir == null) { Assert.Ignore("engine source not found next to the test binary"); return; }

            HashSet<string> found = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in new[] { "CpuND5000UC.cs", "Conditions.cs" })
            {
                string path = Path.Combine(dir, file);
                if (!File.Exists(path)) { continue; }
                foreach (string line in File.ReadAllLines(path))
                {
                    string trimmed = line.TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal)) { continue; }
                    if (!line.Contains("State.Mpc ==") && !line.Contains("State.Mpc is")
                        && !line.Contains("CurrentCs ==") && !line.Contains("CurrentCs is")) { continue; }
                    foreach (Match m in CsAddrRef.Matches(line)) { found.Add(m.Groups[1].Value); }
                }
            }

            Assert.That(found, Is.Not.Empty, "the scan found no address special cases at all - the "
                + "detection above has probably drifted from how the engine writes them");

            // The declared set, read back out of the source too, so the two cannot disagree
            // silently. Everything between the PatchedCsAddresses initialiser braces.
            string engine = File.ReadAllText(Path.Combine(dir, "CpuND5000UC.cs"));
            // Anchor on the DECLARATION, not the first mention - the name also appears in the
            // doc comment above it, and anchoring there read an unrelated brace region.
            int start = engine.IndexOf("HashSet<uint> PatchedCsAddresses", StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThan(0), "the PatchedCsAddresses declaration was not found "
                + "in CpuND5000UC.cs - if it was renamed or retyped, update this anchor");
            int open = engine.IndexOf('{', start);
            int close = engine.IndexOf("};", open, StringComparison.Ordinal);
            Assert.That(close, Is.GreaterThan(open), "PatchedCsAddresses initialiser not parsed");
            HashSet<string> declared = new HashSet<string>(
                CsAddrRef.Matches(engine.Substring(open, close - open)).Select(m => m.Groups[1].Value),
                StringComparer.Ordinal);

            string[] missing = found.Except(declared).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            string[] stale = declared.Except(found).OrderBy(x => x, StringComparer.Ordinal).ToArray();

            Assert.Multiple(() =>
            {
                Assert.That(missing, Is.Empty,
                    "These control-store addresses are special-cased in the engine but NOT declared in "
                    + "PatchedCsAddresses, so CpuND5000UC.Assists will not report them and an answer that "
                    + "relied on them would look like pure microcode: " + string.Join(", ", missing)
                    + ". Add them to PatchedCsAddresses.");
                Assert.That(stale, Is.Empty,
                    "These are declared in PatchedCsAddresses but no longer special-cased - remove them, "
                    + "or Assists over-reports and hides the ones that matter: " + string.Join(", ", stale));
            });
        }

        /// <summary>
        /// An instruction that runs entirely out of the control store reports NO assists, and one
        /// handled by the frame stand-in reports one. Without this, Assists could silently stop
        /// being wired up and every answer would read as microcode-derived.
        /// </summary>
        [Test]
        public void Assists_IsEmptyForMicrocode_AndRecordsTheFrameStandIn()
        {
            // W1 + $5 - plain integer add, no stand-in, no patched address on its path.
            MacroOracleState seed = new MacroOracleState();
            seed.X[0] = 7;
            MacroInstructionOracle.RunBoth(new byte[] { 0x6C, 0x06 }, seed);
            CpuND5000UC? adder = MacroInstructionOracle.LastMicroCpu;
            Assert.That(adder, Is.Not.Null, "the oracle did not expose the microword CPU");
            Assert.That(adder!.Assists, Is.Empty,
                "W1 MUL should be answered by the control store alone, but the engine reported: "
                + string.Join(", ", adder.Assists));

            // RET (0x80) is one of the ten opcodes TryHandleFrameOp answers in C#.
            MacroOracleState frameSeed = new MacroOracleState();
            frameSeed.B = 0x3000;
            MacroInstructionOracle.RunBoth(new byte[] { 0x80 }, frameSeed, 0x3000,
                new[]
                {
                    new MacroInstructionOracle.MemCell(0x3000, 4, 0x2F00),   // PREVB
                    new MacroInstructionOracle.MemCell(0x3004, 4, MacroInstructionOracle.Program),   // RETA:
                    // back into the written code, so the fetch after the return finds a real
                    // opcode instead of the zeros the dispatch map rejects.
                }, null);
            CpuND5000UC? returner = MacroInstructionOracle.LastMicroCpu;
            Assert.That(returner, Is.Not.Null);
            Assert.That(returner!.Assists, Does.Contain("frame-op:0x80"),
                "RET is handled by the C# stand-in TryHandleFrameOp and MUST say so - its answer "
                + "mirrors the functional CpuND500 and cannot be used as evidence against it. "
                + "Reported: " + string.Join(", ", returner.Assists));
        }
    }
}
