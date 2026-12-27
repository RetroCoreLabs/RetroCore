//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.ND500.Tests.Models;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// TARGETED, PER-MNEMONIC DUAL-WRITER (the three-core corpus foundation).
    ///
    /// <para>Owner-approved design (2026-07-23): the CANONICAL expected state is the
    /// EXECUTED functional CpuND500, produced by
    /// <see cref="TestND500_GenerateComprehensiveTests.GenerateComprehensiveTestsForInstruction"/>
    /// (it assembles + sets up initial state + runs the real CpuND500 and captures the final
    /// state via ND500TestGenerator.GenerateTestWithExecution). We CONVERGE the two committed
    /// golden corpora onto that source ONE MNEMONIC AT A TIME, retiring the hand-computed
    /// FlagCalculator seeding incrementally (do NOT rip it out; just stop using it for
    /// regenerated mnemonics).</para>
    ///
    /// <para>This writer is deliberately DRIVEN BY A SINGLE MNEMONIC so it can NEVER trigger the
    /// OOM-prone full-corpus pass (TestND500_GenerateComprehensiveTests is [Explicit] for exactly
    /// that reason: 16MB machine per case x ~24k cases). One family newing one CpuND500 per case
    /// is cheap.</para>
    ///
    /// <para>It is NON-[Explicit] so it is selectable with `dotnet test --filter DualWrite_Mnemonic`,
    /// but it IGNORES itself when the ND500_REGEN_MNEMONIC environment variable is unset, so a plain
    /// `dotnet test` run never mutates the committed corpus.</para>
    ///
    /// <para>INVOKE (PowerShell):</para>
    /// <code>
    ///   $env:ND500_REGEN_MNEMONIC = "test"
    ///   dotnet test RetroCore.CPU.ND500.Tests --filter DualWrite_Mnemonic
    /// </code>
    /// It then:
    /// <list type="number">
    ///   <item>writes ARTIFACT A: the SOURCE-tree Comprehensive/&lt;CLASS&gt;_&lt;mnemonic&gt;.json
    ///         (the file the ND-5000 microword JsonVectorSweepTests reads directly, and the C#
    ///         functional runner reads);</item>
    ///   <item>writes a SCRATCH copy of only that mnemonic's cases (same schema) to
    ///         ND500_REGEN_SCRATCH (default %TEMP%\nd500_regen_&lt;mnemonic&gt;.json) for the nd500x
    ///         (Artifact B) merge step, which a pwsh/wsl script performs;</item>
    ///   <item>re-runs the generated cases through the functional runner and prints a real PASS
    ///         count (they are the functional core's own output, so this is a self-consistency
    ///         gate, not a tautology-free check of a second engine).</item>
    /// </list>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("DualWriter")]
    public class TestND500_DualWriter
    {
        // instructions.json is copied to the test bin directory during build (csproj Link).
        private static readonly string InstructionsJson =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "instructions.json");

        [Test]
        public void DualWrite_Mnemonic()
        {
            string mnemonic = Environment.GetEnvironmentVariable("ND500_REGEN_MNEMONIC");
            if (string.IsNullOrWhiteSpace(mnemonic))
            {
                Assert.Ignore("Set ND500_REGEN_MNEMONIC=<mnemonic> to regenerate one instruction family into both artifacts.");
                return;
            }
            mnemonic = mnemonic.Trim();

            if (!File.Exists(InstructionsJson))
            {
                Assert.Ignore($"instructions.json not found: {InstructionsJson}");
                return;
            }

            // ---- 1. Load instructions.json and filter to THIS mnemonic's variants only. ----
            string jsonContent = File.ReadAllText(InstructionsJson);
            JObject root = JObject.Parse(jsonContent);
            JArray instructions = root["instructions"] as JArray;
            Assert.That(instructions, Is.Not.Null, "instructions.json has no 'instructions' array");

            List<JObject> variants = new List<JObject>();
            string classType = null;
            for (int i = 0; i < instructions.Count; i++)
            {
                JObject instr = (JObject)instructions[i];
                string m = instr["mnemonic"]?.ToString();
                if (string.IsNullOrEmpty(m)) continue;
                // Exact, case-sensitive mnemonic match (instructions.json stores lowercase mnemonics).
                if (!string.Equals(m, mnemonic, StringComparison.Ordinal)) continue;
                variants.Add(instr);
                if (classType == null) classType = instr["class"]?.ToString();
            }

            Assert.That(variants.Count, Is.GreaterThan(0),
                $"No variants found for mnemonic '{mnemonic}' in instructions.json");
            Assert.That(string.IsNullOrEmpty(classType), Is.False,
                $"Variant(s) for '{mnemonic}' have no class");

            Console.WriteLine($"[DualWriter] mnemonic='{mnemonic}' class='{classType}' variants={variants.Count}");

            // ---- 2. EXECUTED-functional generation (canonical expected). ----
            // Reuse the exact same generator the full corpus uses, for ONE family only.
            TestND500_GenerateComprehensiveTests generator = new TestND500_GenerateComprehensiveTests();
            List<ND500Test> tests = generator.GenerateComprehensiveTestsForInstruction(mnemonic, classType, variants);
            Assert.That(tests.Count, Is.GreaterThan(0),
                $"Generator produced 0 executable tests for '{mnemonic}' (unsupported assembly pattern?)");
            Console.WriteLine($"[DualWriter] generated {tests.Count} executed-functional cases");

            // ---- 3. Write ARTIFACT A into the SOURCE tree. ----
            // The microword JsonVectorSweepTests resolves the corpus repo-relative (walks up to the
            // RetroCore.CPU.ND500.Tests SOURCE dir), NOT from bin - so we MUST write the source file, not
            // the bin copy, or the microword never sees the regen.
            string sourceComprehensiveDir = ResolveSourceComprehensiveDir();
            Assert.That(sourceComprehensiveDir, Is.Not.Null,
                "Could not resolve the source-tree Comprehensive directory");
            Directory.CreateDirectory(sourceComprehensiveDir);

            string key = $"{classType}_{mnemonic}";
            string fileName = generator.SanitizeFilename(key) + ".json";
            string artifactAPath = Path.Combine(sourceComprehensiveDir, fileName);

            // ND500_REGEN_ONLY_CASES="<name>|<name>|...": record again ONLY the named cases and keep
            // every other case of the existing file exactly as it is. For families where some recorded
            // values were shown wrong by ND-05.009.4 and the rest are not decided: writing the whole
            // family from today's CPU would also overwrite the undecided ones without proof. A named
            // case that the generator does not produce, or that is not in the existing file, fails.
            List<ND500Test> selfCheck = null;
            string onlyCases = Environment.GetEnvironmentVariable("ND500_REGEN_ONLY_CASES");
            if (!string.IsNullOrWhiteSpace(onlyCases))
            {
                List<ND500Test> fresh = tests;
                tests = MergeNamedCases(artifactAPath, fresh, onlyCases.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                selfCheck = new List<ND500Test>();
                for (int i = 0; i < tests.Count; i++)
                {
                    if (Array.IndexOf(onlyCases.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), tests[i].Name) >= 0) selfCheck.Add(tests[i]);
                }
            }

            ND500TestGenerator.SaveTestsToFile(artifactAPath, tests.ToArray());
            Console.WriteLine($"[DualWriter] ARTIFACT A written: {artifactAPath} ({tests.Count} cases)");

            // ---- 4. Write the SCRATCH copy for the nd500x (Artifact B) merge. ----
            // The nd500x nd500-conformance.json lives in WSL; the merge/replace is done by a pwsh+wsl
            // script that reads this scratch file (identical schema per the Step-0 equivalence),
            // deletes the OLD cases of this mnemonic, and appends these NEW ones.
            string scratch = Environment.GetEnvironmentVariable("ND500_REGEN_SCRATCH");
            if (string.IsNullOrWhiteSpace(scratch))
            {
                scratch = Path.Combine(Path.GetTempPath(), $"nd500_regen_{generator.SanitizeFilename(mnemonic)}.json");
            }
            ND500TestGenerator.SaveTestsToFile(scratch, tests.ToArray());
            Console.WriteLine($"[DualWriter] SCRATCH (for nd500x merge) written: {scratch}");

            // ---- 5. Functional self-consistency gate: re-run the generated cases. ----
            int passed = 0, failed = 0, skipped = 0;
            List<string> fails = new List<string>();
            selfCheck ??= tests;
            for (int i = 0; i < selfCheck.Count; i++)
            {
                ND500Test t = selfCheck[i];
                if (t.Bytes == null || t.Bytes.Length == 0) { skipped++; continue; }
                try
                {
                    TestResult r = ND500OpcodeTester.ExecuteTest(t, i);
                    if (r.Passed) passed++;
                    else
                    {
                        failed++;
                        if (fails.Count < 20) fails.Add($"[{i}] {t.Name}");
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    if (fails.Count < 20) fails.Add($"[{i}] {t.Name}: EX {ex.Message}");
                }
            }
            Console.WriteLine($"[DualWriter] FUNCTIONAL (C# CpuND500) self-check: passed={passed} failed={failed} skipped={skipped}");
            for (int i = 0; i < fails.Count; i++) Console.WriteLine($"    {fails[i]}");

            // The generated expected IS the functional core's own capture, so every executable
            // case must pass on it. A failure here means the runner and the capture disagree
            // (a real bug in one of them) - surface it hard.
            Assert.That(failed, Is.EqualTo(0),
                $"Functional runner disagreed with the executed-functional capture on {failed} '{mnemonic}' case(s)");
        }

        /// <summary>
        /// Writes the nd500x conformance file (test/nd500-conformance.json) from its generator,
        /// <see cref="Validation.ComprehensiveTestExporter.GenerateAndExportAll(string)"/>, into a
        /// scratch file, so selected cases of the nd500x file can be recorded again from generator
        /// output and never by hand.
        /// <list type="bullet">
        ///   <item>ND500_CONFORMANCE_OUT = path of the scratch file (required; the test ignores
        ///         itself when it is unset, so a plain run never writes anything).</item>
        ///   <item>ND500_CONFORMANCE_CASES = "name|name|..." (optional): write only these cases.
        ///         Each name must occur exactly once in the generated file, or the test fails.
        ///         Unset: the whole generated file is written (to compare with the nd500x file).</item>
        /// </list>
        /// The nd500x side, tools/conformance_replace_cases.py, replaces each case of the same name
        /// in test/nd500-conformance.json, in place, and fails when a name is not there exactly once.
        /// </summary>
        [Test]
        public void DualWrite_ConformanceCases()
        {
            string outPath = Environment.GetEnvironmentVariable("ND500_CONFORMANCE_OUT");
            if (string.IsNullOrWhiteSpace(outPath))
            {
                Assert.Ignore("Set ND500_CONFORMANCE_OUT=<path> (and optionally ND500_CONFORMANCE_CASES=<name>|<name>) to write nd500x conformance cases from the generator.");
                return;
            }

            string fullPath = outPath + ".full.json";
            int count = Validation.ComprehensiveTestExporter.GenerateAndExportAll(fullPath);
            Console.WriteLine($"[DualWriter] generated {count} conformance cases");

            string onlyCases = Environment.GetEnvironmentVariable("ND500_CONFORMANCE_CASES");
            if (string.IsNullOrWhiteSpace(onlyCases))
            {
                File.Move(fullPath, outPath, true);
                Console.WriteLine($"[DualWriter] whole generated file: {outPath}");
                return;
            }

            string[] names = onlyCases.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            JArray all = JArray.Parse(File.ReadAllText(fullPath));
            File.Delete(fullPath);
            var picked = new JArray();
            for (int n = 0; n < names.Length; n++)
            {
                // A name generated several times is allowed only when every copy is the same
                // case, byte for byte; one copy is written (the nd500x replace tool then
                // replaces every identical copy of that name).
                JToken found = null;
                int hits = 0;
                bool differ = false;
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i]["name"]?.ToString(), names[n], StringComparison.Ordinal))
                    {
                        if (found != null && !JToken.DeepEquals(found, all[i])) differ = true;
                        found = all[i];
                        hits++;
                    }
                }
                Assert.That(hits, Is.GreaterThan(0), $"case '{names[n]}' generated 0 times");
                Assert.That(differ, Is.False, $"case '{names[n]}' generated {hits} times and the copies differ");
                picked.Add(found);
                Console.WriteLine($"[DualWriter] picked: {names[n]}");
            }
            File.WriteAllText(outPath, picked.ToString(Newtonsoft.Json.Formatting.Indented));
            Console.WriteLine($"[DualWriter] {picked.Count} case(s) written: {outPath}");
        }

        /// <summary>
        /// The existing family file with only the cases named in <paramref name="names"/> replaced by
        /// the freshly generated case of the same name (same position in the file). Every name must be
        /// in both lists; a name that occurs more than once in either fails, so the replacement is
        /// never ambiguous.
        /// </summary>
        private static List<ND500Test> MergeNamedCases(string existingPath, List<ND500Test> generated, string[] names)
        {
            ND500Test[] existing = ND500TestGenerator.LoadTestsFromFile(existingPath);
            var merged = new List<ND500Test>(existing);
            for (int n = 0; n < names.Length; n++)
            {
                int oldIndex = -1, newIndex = -1, oldCount = 0, newCount = 0;
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i].Name == names[n]) { oldIndex = i; oldCount++; }
                }
                for (int i = 0; i < generated.Count; i++)
                {
                    if (generated[i].Name == names[n]) { newIndex = i; newCount++; }
                }
                Assert.That(oldCount, Is.EqualTo(1), $"case '{names[n]}' occurs {oldCount} times in {existingPath}");
                Assert.That(newCount, Is.EqualTo(1), $"case '{names[n]}' generated {newCount} times");
                merged[oldIndex] = generated[newIndex];
                Console.WriteLine($"[DualWriter] recorded again: {names[n]}");
            }
            return merged;
        }

        /// <summary>
        /// BATCH regenerate the WHOLE corpus in one run (gated by ND500_REGEN_ALL=1).
        /// For every distinct mnemonic in instructions.json (skipping the 25 ND-5000 1987
        /// extensions), generate its family with the macrocode CpuND500 as oracle, write ARTIFACT A
        /// into the SOURCE tree, and run the functional self-check. Nothing hard-fails per family -
        /// instead every family's result is collected and a SUMMARY is printed at the end:
        ///   - families written (with vector count),
        ///   - families that produced ZERO vectors (an emitter / assembler-syntax gap to fix),
        ///   - families whose macro self-check FAILED (a real macrocode-CPU bug: the runner and the
        ///     capture disagree).
        /// This is the "one sweep to cover all" macro-CPU validation pass. It is [Explicit]-free so
        /// dotnet test --filter can run it (the NUnit3 adapter cannot filter [Explicit]).
        /// </summary>
        [Test]
        public void DualWrite_AllMnemonics()
        {
            if (!string.Equals(Environment.GetEnvironmentVariable("ND500_REGEN_ALL"), "1", StringComparison.Ordinal))
            {
                Assert.Ignore("Set ND500_REGEN_ALL=1 to batch-regenerate the whole corpus (macro-CPU validation sweep).");
                return;
            }
            Assert.That(File.Exists(InstructionsJson), Is.True, $"instructions.json not found: {InstructionsJson}");

            JObject root = JObject.Parse(File.ReadAllText(InstructionsJson));
            JArray instructions = root["instructions"] as JArray;
            Assert.That(instructions, Is.Not.Null, "instructions.json has no 'instructions' array");

            // Group by mnemonic (its class is taken from the first variant), preserving order.
            Dictionary<string, List<JObject>> byMnemonic = new Dictionary<string, List<JObject>>(StringComparer.Ordinal);
            List<string> order = new List<string>();
            for (int i = 0; i < instructions.Count; i++)
            {
                JObject instr = (JObject)instructions[i];
                string m = instr["mnemonic"]?.ToString();
                if (string.IsNullOrEmpty(m)) continue;
                if (!byMnemonic.TryGetValue(m, out List<JObject> list))
                {
                    list = new List<JObject>();
                    byMnemonic[m] = list;
                    order.Add(m);
                }
                list.Add(instr);
            }

            TestND500_GenerateComprehensiveTests generator = new TestND500_GenerateComprehensiveTests();
            string sourceDir = ResolveSourceComprehensiveDir();
            Assert.That(sourceDir, Is.Not.Null, "Could not resolve the source-tree Comprehensive directory");
            Directory.CreateDirectory(sourceDir);

            // GAPS-ONLY: only generate families with no committed corpus file yet - never rewrite an
            // existing (curated) file, since a blind full-regen of existing families regresses the
            // microword sweep. New files cannot regress existing ones.
            bool gapsOnly = string.Equals(Environment.GetEnvironmentVariable("ND500_REGEN_GAPS_ONLY"), "1", StringComparison.Ordinal);

            int written = 0, totalVectors = 0;
            List<string> zeroVectorFamilies = new List<string>();   // emitter / syntax gaps
            List<string> skipped1987 = new List<string>();
            List<string> macroBugFamilies = new List<string>();     // functional self-check failures
            List<string> generatorThrew = new List<string>();

            for (int oi = 0; oi < order.Count; oi++)
            {
                string mnemonic = order[oi];
                List<JObject> variants = byMnemonic[mnemonic];
                string classType = variants[0]["class"]?.ToString();
                if (string.IsNullOrEmpty(classType)) continue;

                string key = $"{classType}_{mnemonic}";
                string safeKey = generator.SanitizeFilename(key);
                // Skip the 25 ND-5000 1987 extensions (absent from the classic ND-500 microcode).
                if (TestND500_GenerateComprehensiveTests.Extension1987Files.Contains($"{safeKey}.json")
                    || TestND500_GenerateComprehensiveTests.Extension1987Mnemonics.Contains(mnemonic))
                {
                    skipped1987.Add(key);
                    continue;
                }

                string existingPath = Path.Combine(sourceDir, safeKey + ".json");
                if (gapsOnly && File.Exists(existingPath))
                {
                    continue; // already covered - do not rewrite curated files
                }

                // HELD families: the rounding conversions byconr/hconr/wconr generate but are 100%
                // divergent on the microword (a real rounding-conversion difference to adjudicate),
                // so they are deliberately NOT in the committed corpus. Do not let a gaps-only run
                // re-add them (they have no file, so they look like a gap every time).
                if (safeKey == "FLOAT_MATH_byconr" || safeKey == "FLOAT_MATH_hconr" || safeKey == "FLOAT_MATH_wconr")
                {
                    zeroVectorFamilies.Add(key + " (HELD: 100% divergent rounding conversion)");
                    continue;
                }

                List<ND500Test> tests;
                try
                {
                    tests = generator.GenerateComprehensiveTestsForInstruction(mnemonic, classType, variants);
                }
                catch (Exception ex)
                {
                    generatorThrew.Add($"{key}: {ex.GetType().Name} {ex.Message}");
                    continue;
                }

                if (tests == null || tests.Count == 0)
                {
                    zeroVectorFamilies.Add(key);
                    continue;
                }

                // Write ARTIFACT A to source.
                string path = Path.Combine(sourceDir, safeKey + ".json");
                ND500TestGenerator.SaveTestsToFile(path, tests.ToArray());
                written++;
                totalVectors += tests.Count;

                // Macro-CPU self-check: the golden IS the functional capture, so every executable
                // case must re-pass on CpuND500. A disagreement is a real macrocode bug.
                int failed = 0; string firstFail = null;
                for (int i = 0; i < tests.Count; i++)
                {
                    ND500Test t = tests[i];
                    if (t.Bytes == null || t.Bytes.Length == 0) continue;
                    try
                    {
                        TestResult r = ND500OpcodeTester.ExecuteTest(t, i);
                        if (!r.Passed) { failed++; firstFail ??= t.Name; }
                    }
                    catch (Exception ex) { failed++; firstFail ??= $"{t.Name}: EX {ex.Message}"; }
                }
                if (failed > 0) macroBugFamilies.Add($"{key} ({failed} fail, first: {firstFail})");
            }

            Console.WriteLine("================ BATCH REGEN SUMMARY ================");
            Console.WriteLine($"families written : {written}  (total vectors {totalVectors})");
            Console.WriteLine($"1987 skipped     : {skipped1987.Count}");
            Console.WriteLine($"ZERO-vector families (emitter/syntax gaps): {zeroVectorFamilies.Count}");
            for (int i = 0; i < zeroVectorFamilies.Count; i++) Console.WriteLine($"    GAP  {zeroVectorFamilies[i]}");
            Console.WriteLine($"generator THREW  : {generatorThrew.Count}");
            for (int i = 0; i < generatorThrew.Count; i++) Console.WriteLine($"    THROW {generatorThrew[i]}");
            Console.WriteLine($"MACRO-CPU self-check failures (macrocode bugs): {macroBugFamilies.Count}");
            for (int i = 0; i < macroBugFamilies.Count; i++) Console.WriteLine($"    MACROBUG {macroBugFamilies[i]}");
            Console.WriteLine("====================================================");

            // The macro-CPU self-check is the hard gate: the functional core must agree with its own
            // capture on every family it produced. Emitter gaps (zero-vector families) are reported,
            // not failed - they are the todo list for the next emitter pass.
            Assert.That(macroBugFamilies.Count, Is.Zero,
                $"macrocode CpuND500 disagreed with its own capture on {macroBugFamilies.Count} families - see MACROBUG lines");
        }

        /// <summary>
        /// Walk up from the test bin directory to the repo and return the SOURCE-tree
        /// RetroCore.CPU.ND500.Tests/TestData/JsonTests/Comprehensive directory (same resolution the
        /// microword JsonVectorSweepTests uses), or null if not found.
        /// </summary>
        private static string ResolveSourceComprehensiveDir()
        {
            DirectoryInfo d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "RetroCore.CPU.ND500.Tests", "TestData", "JsonTests", "Comprehensive")))
            {
                d = d.Parent;
            }
            if (d == null) return null;
            return Path.Combine(d.FullName, "RetroCore.CPU.ND500.Tests", "TestData", "JsonTests", "Comprehensive");
        }
    }
}
