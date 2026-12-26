//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.SingleStep
{
    /// <summary>
    /// Shared driver for the Tom Harte SingleStepTests/65x02 v1 corpus against the
    /// NuGet <see cref="CpuMOS6502"/> emulator. Concrete subclasses pin the silicon
    /// variant (<see cref="CpuLevel"/>), the on-disk data sub-folder
    /// (<see cref="DataSubfolder"/>), the raw download base URL
    /// (<see cref="DownloadBaseUrl"/>), and the path-override env var
    /// (<see cref="EnvOverrideVar"/>). One concrete fixture exists per variant —
    /// NMOS 6502 and WDC 65C02 — so the test runner shows them as separate suites.
    ///
    /// <para>The JSON corpus (~1.1 GB per variant across 256 files) is NOT committed.
    /// Either pre-fetch a subset with <c>tests/SingleStep/download-testdata.ps1</c>
    /// or let <see cref="TestDataDownloader"/> fetch each opcode file on first use.
    /// Downloaded files are cached on disk under
    /// <c>tests/SingleStep/data/&lt;subfolder&gt;/</c>.</para>
    ///
    /// <para>Cases that hit an unimplemented opcode or a CPU divergence emit a
    /// failure with the first 20 sample diffs; the remaining cases in that opcode's
    /// file still run so the user gets a complete per-opcode picture.</para>
    /// </summary>
    public abstract class SingleStepTestsBase
    {
        private SingleStepTestRunner _runner = null!;
        private string _testDataPath = null!;

        /// <summary>Which silicon variant this fixture drives.</summary>
        protected abstract CpuLevel6502 CpuLevel { get; }

        /// <summary>Local data sub-folder under <c>tests/SingleStep/data/</c> — "6502" or "wdc65c02".</summary>
        protected abstract string DataSubfolder { get; }

        /// <summary>Raw GitHub base URL (ending in '/') for on-demand opcode-file download.</summary>
        protected abstract string DownloadBaseUrl { get; }

        /// <summary>Environment variable that, when set to an existing dir, overrides the corpus path.</summary>
        protected abstract string EnvOverrideVar { get; }

        /// <summary>When <c>RETROCORE_SST_NO_DOWNLOAD=1</c>, only run opcode files already cached on disk.</summary>
        protected static bool NoDownload => System.Environment.GetEnvironmentVariable("RETROCORE_SST_NO_DOWNLOAD") == "1";

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _runner = new SingleStepTestRunner(CpuLevel);
            _testDataPath = ResolveTestDataPath();
            if (!Directory.Exists(_testDataPath)) Directory.CreateDirectory(_testDataPath);
        }

        private string ResolveTestDataPath()
        {
            // 1. Explicit env override.
            string? env = System.Environment.GetEnvironmentVariable(EnvOverrideVar);
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;

            // 2. The package's own cache next to the built DLL:
            //    tests/SingleStep/data/<subfolder>/. Walk up to find tests/SingleStep.
            string testDir = TestContext.CurrentContext.TestDirectory;
            string? cursor = testDir;
            for (int i = 0; i < 10 && cursor != null; i++)
            {
                string candidate = Path.Combine(cursor, "tests", "SingleStep", "data", DataSubfolder);
                if (Directory.Exists(candidate)) return candidate;
                string ssCandidate = Path.Combine(cursor, "SingleStep", "data", DataSubfolder);
                if (Directory.Exists(ssCandidate)) return ssCandidate;
                cursor = Path.GetDirectoryName(cursor);
            }

            // 3. Fallback: a cache next to the built DLL (created if absent).
            return Path.Combine(testDir, "SingleStep", "data", DataSubfolder);
        }

        /// <summary>Smoke test — verifies the runner builds + loads at least one case (NOP, $EA).</summary>
        protected void SmokeImpl()
        {
            Assert.That(_runner, Is.Not.Null);
            string nopFile = Path.Combine(_testDataPath, "ea.json");
            bool have = File.Exists(nopFile)
                || TestDataDownloader.EnsureOpcodeTestFile(_testDataPath, "ea", DownloadBaseUrl);
            if (!have)
            {
                Assert.Ignore("Network unavailable and no cached EA test file — skipping smoke.");
                return;
            }
            TestResults6502 r = _runner.RunTestFile(nopFile, maxTests: 1);
            Assert.That(r.TotalTests, Is.EqualTo(1));
        }

        /// <summary>Run every case in one opcode's JSON file and fail with sample diffs if any case diverges.</summary>
        protected void RunOpcodeImpl(string opcodeHex)
        {
            string filename = opcodeHex + ".json";
            string path = Path.Combine(_testDataPath, filename);

            if (!File.Exists(path))
            {
                // RETROCORE_SST_NO_DOWNLOAD=1 makes the suite run ONLY the opcode
                // files already cached on disk (skipping — not failing — the rest).
                // Used to run a curated subset deterministically without pulling the
                // full ~1.1 GB corpus over the network.
                if (NoDownload)
                {
                    Assert.Ignore("Opcode $" + opcodeHex + " not cached and downloads are disabled (RETROCORE_SST_NO_DOWNLOAD=1).");
                    return;
                }
                bool ok = TestDataDownloader.EnsureOpcodeTestFile(_testDataPath, opcodeHex, DownloadBaseUrl);
                if (!ok)
                {
                    Assert.Ignore("Test data unavailable for opcode $" + opcodeHex
                        + " (download failed and no cached copy at " + path + ")");
                    return;
                }
            }

            // An empty cached file means the opcode has no upstream vectors — the SingleStepTests
            // corpus omits the halt instructions WAI ($CB) / STP ($DB) because a halting instruction
            // has no well-defined single-step "final state" (it stops the CPU). A prior download that
            // saved a 404 body would also land here. Skip such opcodes, don't fail on an empty parse.
            if (new FileInfo(path).Length == 0)
            {
                Assert.Ignore("Opcode $" + opcodeHex + " has no test vectors (empty corpus file — e.g. the WAI/STP halt opcodes).");
                return;
            }

            TestResults6502 results = _runner.RunTestFile(path);

            // Report counts in the test output regardless of outcome.
            TestContext.Out.WriteLine("Opcode $" + opcodeHex + ": " + results.ToString());

            if (results.FailedTests > 0)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.AppendLine("Opcode $" + opcodeHex + " — " + results.FailedTests + " failures out of " + results.TotalTests + ":");
                for (int i = 0; i < results.Failures.Count; i++)
                {
                    sb.AppendLine("  " + results.Failures[i]);
                }
                Assert.Fail(sb.ToString());
            }
        }

        /// <summary>Survey per-cycle BUS-TRACE accuracy across all 256 opcodes (informational, never a gate).</summary>
        protected void SurveyCyclesImpl()
        {
            const int SamplePerOpcode = 300;
            int opcodesChecked = 0, opcodesFullyAccurate = 0;
            System.Collections.Generic.List<string> diverging = new System.Collections.Generic.List<string>();

            for (int op = 0; op < 256; op++)
            {
                string hex = op.ToString("x2");
                string path = Path.Combine(_testDataPath, hex + ".json");
                if (!File.Exists(path) && !TestDataDownloader.EnsureOpcodeTestFile(_testDataPath, hex, DownloadBaseUrl)) continue;

                TestResults6502 r = _runner.RunTestFile(path, maxTests: SamplePerOpcode, validateCycles: true);
                if (r.CycleCheckedTests == 0) continue;
                opcodesChecked++;
                if (r.CycleFailedTests == 0) opcodesFullyAccurate++;
                else diverging.Add("$" + hex + ": " + r.CycleFailedTests + "/" + r.CycleCheckedTests
                    + " cyc-fail; e.g. " + (r.CycleFailures.Count > 0 ? r.CycleFailures[0] : ""));
            }

            if (opcodesChecked == 0) { Assert.Ignore("No Tom Harte data available — survey skipped."); return; }

            TestContext.Out.WriteLine("BUS-CYCLE ACCURACY SURVEY (" + SamplePerOpcode + " cases/opcode):");
            TestContext.Out.WriteLine("  opcodes checked        : " + opcodesChecked);
            TestContext.Out.WriteLine("  fully cycle-accurate   : " + opcodesFullyAccurate);
            TestContext.Out.WriteLine("  diverging              : " + diverging.Count);
            for (int i = 0; i < diverging.Count; i++) TestContext.Out.WriteLine("    " + diverging[i]);
        }

        /// <summary>All 256 opcodes as lowercase hex strings — feed for the per-opcode parameterised test.</summary>
        public static System.Collections.Generic.IEnumerable<string> AllOpcodeHexValues
        {
            get
            {
                for (int i = 0; i < 256; i++) yield return i.ToString("x2");
            }
        }
    }

    /// <summary>
    /// NMOS 6502 conformance suite — drives the SingleStepTests/65x02 <c>6502/v1</c>
    /// corpus against a <see cref="CpuLevel6502.NMOS"/> CPU. One generated test per
    /// opcode (256), each running all ~10000 vectors in that opcode's file.
    /// </summary>
    [TestFixture]
    [Category("SingleStep")]
    public sealed class SingleStepTests : SingleStepTestsBase
    {
        /// <inheritdoc/>
        protected override CpuLevel6502 CpuLevel => CpuLevel6502.NMOS;
        /// <inheritdoc/>
        protected override string DataSubfolder => "6502";
        /// <inheritdoc/>
        protected override string DownloadBaseUrl => TestDataDownloader.Nmos6502BaseUrl;
        /// <inheritdoc/>
        protected override string EnvOverrideVar => "RETROCORE_6502_TESTDATA";

        [Test]
        [Order(0)]
        public void Smoke_RunnerLoadsAndExecutesAtLeastOneCase() => SmokeImpl();

        [TestCaseSource(typeof(SingleStepTestsBase), nameof(AllOpcodeHexValues))]
        [Order(10)]
        [Explicit("Full Tom Harte corpus — 256 opcodes x 10000 vectors; on-demand download. Run explicitly, not in the default CI loop.")]
        public void TomHarte_Opcode(string opcodeHex) => RunOpcodeImpl(opcodeHex);

        [Test]
        [Order(20)]
        [Explicit("Informational — surveys per-opcode bus-cycle accuracy against the Tom Harte cycles array.")]
        public void Survey_CycleAccuracy() => SurveyCyclesImpl();
    }
}
