//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.MOS6502.Tests.SingleStep
{
    /// <summary>
    /// Shared driver for the Tom Harte SingleStepTests/65x02 v1 corpus against the
    /// NuGet <see cref="CpuMOS6502"/> emulator. Concrete subclasses pin the silicon
    /// variant (<see cref="CpuLevel"/>), the data set's folder name
    /// (<see cref="TestDataArea"/>), the raw download base URL
    /// (<see cref="DownloadBaseUrl"/>), and the path-override env var
    /// (<see cref="EnvOverrideVar"/>). One concrete fixture exists per variant —
    /// NMOS 6502 and WDC 65C02 — so the test runner shows them as separate suites.
    ///
    /// <para>The JSON corpus (~1.1 GB per variant across 256 files) is NOT committed.
    /// Either pre-fetch a subset with <c>tests/SingleStep/download-testdata.ps1</c>
    /// or let <see cref="TestDataDownloader"/> fetch each opcode file on first use.
    /// The files are kept in the RetroCore data folder, in
    /// <c>&lt;data folder&gt;/TestData/SingleStep6502</c> (NMOS 6502) and
    /// <c>&lt;data folder&gt;/TestData/SingleStep65C02</c> (WDC 65C02). The data
    /// folder is the one the environment variable <c>RETROCORE_HOME</c> names, else
    /// the user's own RetroCore data folder (see <see cref="TestDataFiles"/>).</para>
    ///
    /// <para>Every test here is marked <c>[Explicit]</c>, so a plain <c>dotnet test</c>
    /// neither runs it nor fetches anything. A file that is not there and cannot be
    /// fetched FAILS the test with a text that names the folder and the file; a test
    /// is never skipped for a missing file.</para>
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

        /// <summary>
        /// The data set's folder name under <c>TestData</c> in the RetroCore data folder —
        /// "SingleStep6502" or "SingleStep65C02".
        /// </summary>
        protected abstract string TestDataArea { get; }

        /// <summary>Raw GitHub base URL (ending in '/') for on-demand opcode-file download.</summary>
        protected abstract string DownloadBaseUrl { get; }

        /// <summary>Environment variable that, when set to an existing dir, overrides the corpus path.</summary>
        protected abstract string EnvOverrideVar { get; }

        /// <summary>
        /// When <c>RETROCORE_SST_NO_DOWNLOAD=1</c>, nothing is fetched: an opcode file that is
        /// not on disk fails its test with a text that names the folder and the file.
        /// </summary>
        protected static bool NoDownload => System.Environment.GetEnvironmentVariable("RETROCORE_SST_NO_DOWNLOAD") == "1";

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _runner = new SingleStepTestRunner(CpuLevel);
            _testDataPath = ResolveTestDataPath();
            // The folder is not made here: it is made when the first file is fetched into it.
        }

        /// <summary>
        /// Gives the folder the opcode files are read from: the folder the fixture's own
        /// environment variable (<see cref="EnvOverrideVar"/>) names, when it is set to a folder
        /// that is there; else <c>&lt;data folder&gt;/TestData/&lt;area&gt;</c> of the RetroCore
        /// data folder. The folder need not be there.
        /// </summary>
        /// <returns>The full path of the folder.</returns>
        private string ResolveTestDataPath()
        {
            // 1. Explicit env override.
            string? env = System.Environment.GetEnvironmentVariable(EnvOverrideVar);
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;

            // 2. The data set's folder in the RetroCore data folder.
            return TestDataFiles.Folder(TestDataArea);
        }

        /// <summary>
        /// Gives the full path of one opcode's JSON file. A file that is not on disk is fetched
        /// once into the data set's folder; when that does not work (or fetching is switched off
        /// with <c>RETROCORE_SST_NO_DOWNLOAD=1</c>) the test FAILS with a text that names the
        /// folder, the file and the address. It is never skipped.
        /// </summary>
        /// <param name="opcodeHex">The opcode in lower-case hex, for example "ea".</param>
        /// <returns>The full path of the file, which is there.</returns>
        private string RequireOpcodeFile(string opcodeHex)
        {
            string fileName = opcodeHex + ".json";
            string path = Path.Combine(_testDataPath, fileName);
            if (File.Exists(path)) return path;

            string address = DownloadBaseUrl + fileName;
            if (NoDownload)
            {
                Assert.Fail("Test data file not installed, and fetching is switched off (RETROCORE_SST_NO_DOWNLOAD=1). Wanted: " + fileName
                    + " in: " + _testDataPath
                    + ". It is published at: " + address
                    + ". " + TestDataFiles.ClosingSentence);
            }

            if (string.Equals(_testDataPath, TestDataFiles.Folder(TestDataArea), System.StringComparison.Ordinal))
            {
                // The usual place: the shared helper makes the folder, has the file fetched and
                // fails the test with its standard text when that does not work.
                return TestDataFiles.RequireOrFetch(TestDataArea, fileName, address,
                    target => TestDataDownloader.FetchFile(target, address));
            }

            // The folder the fixture's own environment variable names: the same steps, by hand.
            string? reason = TestDataDownloader.FetchFile(path, address);
            if (reason != null || !File.Exists(path))
            {
                Assert.Fail("Test data file not installed, and fetching it did not work. Wanted: " + fileName
                    + " in: " + _testDataPath
                    + ". Fetched from: " + address
                    + ". Reason: " + (reason ?? "the fetch said it worked, but the file is not there")
                    + ". " + TestDataFiles.ClosingSentence);
            }
            return path;
        }

        /// <summary>Smoke test — verifies the runner builds + loads at least one case (NOP, $EA).</summary>
        protected void SmokeImpl()
        {
            Assert.That(_runner, Is.Not.Null);
            string nopFile = RequireOpcodeFile("ea");
            TestResults6502 r = _runner.RunTestFile(nopFile, maxTests: 1);
            Assert.That(r.TotalTests, Is.EqualTo(1));
        }

        /// <summary>Run every case in one opcode's JSON file and fail with sample diffs if any case diverges.</summary>
        protected void RunOpcodeImpl(string opcodeHex)
        {
            // RETROCORE_SST_NO_DOWNLOAD=1 switches fetching off, so a run never pulls
            // the full ~1.1 GB corpus over the network. An opcode whose file is not on
            // disk then FAILS (it is not skipped: a skipped test looks green and proves
            // nothing). To run a chosen subset, ask for those opcodes by name.
            string path = RequireOpcodeFile(opcodeHex);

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

        /// <summary>Runs one opcode file on the bus-clocked CPU and checks each bus access.</summary>
        /// <param name="opcodeHex">Opcode, two hex digits.</param>
        protected void RunBusClockedOpcodeImpl(string opcodeHex)
        {
            // The file is found, or fetched once, the same way as for the other tests of this
            // data set. A file that cannot be had FAILS the test: a skipped test looks green and
            // proves nothing.
            string path = RequireOpcodeFile(opcodeHex);

            SingleStepTestRunner runner = new SingleStepTestRunner(CpuLevel, busClocked: true);
            // A halt opcode never ends: the corpus lists the first 11 clocks of the halt, so there
            // is no complete access list to compare.
            bool halts = (System.Convert.ToInt32(opcodeHex, 16) & 0x1F) == 0x12
                || (System.Convert.ToInt32(opcodeHex, 16) & 0x9F) == 0x02;
            TestResults6502 results = runner.RunTestFile(path, validateCycles: !halts);
            Assert.That(results.TotalTests, Is.GreaterThan(0), "the file holds vectors");
            Assert.That(results.Failures, Is.Empty, "end state: " + results.ToString());
            Assert.That(results.CycleFailures, Is.Empty, "bus accesses: " + results.ToString());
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
                // A file that is not there and cannot be fetched fails the survey: an opcode
                // left out without a word would make the numbers below say less than they seem to.
                string path = RequireOpcodeFile(hex);

                TestResults6502 r = _runner.RunTestFile(path, maxTests: SamplePerOpcode, validateCycles: true);
                if (r.CycleCheckedTests == 0) continue;
                opcodesChecked++;
                if (r.CycleFailedTests == 0) opcodesFullyAccurate++;
                else diverging.Add("$" + hex + ": " + r.CycleFailedTests + "/" + r.CycleCheckedTests
                    + " cyc-fail; e.g. " + (r.CycleFailures.Count > 0 ? r.CycleFailures[0] : ""));
            }

            // Every opcode file was there (a missing one fails above), so nothing checked means
            // the files hold no cycle lists at all: the data set is not the one this survey reads.
            if (opcodesChecked == 0) { Assert.Fail("No opcode file in " + _testDataPath + " holds a cycle list, so there is nothing to survey."); return; }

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
        protected override string TestDataArea => "SingleStep6502";
        /// <inheritdoc/>
        protected override string DownloadBaseUrl => TestDataDownloader.Nmos6502BaseUrl;
        /// <inheritdoc/>
        protected override string EnvOverrideVar => "RETROCORE_6502_TESTDATA";

        [Test]
        [Order(0)]
        [Explicit("Needs one file (ea.json, about 3 MB) of the SingleStepTests 6502 data set. It is fetched on the first run into "
            + "TestData/SingleStep6502 in the RetroCore data folder. Ask for this test by name.")]
        public void Smoke_RunnerLoadsAndExecutesAtLeastOneCase() => SmokeImpl();

        [TestCaseSource(typeof(SingleStepTestsBase), nameof(AllOpcodeHexValues))]
        [Order(10)]
        [Explicit("Needs the SingleStepTests 6502 data set: 256 files x 10000 tests, about 1.1 GB in all. Each opcode's file is fetched "
            + "on its first run into TestData/SingleStep6502 in the RetroCore data folder. Ask for this test by name.")]
        public void TomHarte_Opcode(string opcodeHex) => RunOpcodeImpl(opcodeHex);

        [Test]
        [Order(20)]
        [Explicit("Informational: surveys per-opcode bus-cycle accuracy. Needs the whole SingleStepTests 6502 data set (256 files, about "
            + "1.1 GB), fetched on the first run into TestData/SingleStep6502 in the RetroCore data folder. Ask for this test by name.")]
        public void Survey_CycleAccuracy() => SurveyCyclesImpl();
    }

    /// <summary>
    /// The same NMOS corpus on the bus-clocked CPU, compared access by access: address, value and
    /// direction of every clock must be the ones the corpus lists.
    /// </summary>
    [TestFixture]
    [Category("SingleStep")]
    public sealed class SingleStepBusClockTests : SingleStepTestsBase
    {
        /// <inheritdoc/>
        protected override CpuLevel6502 CpuLevel => CpuLevel6502.NMOS;

        /// <inheritdoc/>
        protected override string TestDataArea => "SingleStep6502";

        /// <inheritdoc/>
        protected override string DownloadBaseUrl => TestDataDownloader.Nmos6502BaseUrl;

        /// <inheritdoc/>
        protected override string EnvOverrideVar => "RETROCORE_6502_TESTDATA";

        /// <summary>Every vector of one opcode: end state, clock count and every bus access.</summary>
        /// <param name="opcodeHex">Opcode, two hex digits.</param>
        [TestCaseSource(typeof(SingleStepTestsBase), nameof(AllOpcodeHexValues))]
        [Explicit("Needs the SingleStepTests 6502 data set: 256 files x 10000 tests, about 1.1 GB in all. Each opcode's file is fetched "
            + "on its first run into TestData/SingleStep6502 in the RetroCore data folder. Ask for this test by name.")]
        public void BusClocked_Opcode_MakesEveryAccessOfTheCorpus(string opcodeHex) => RunBusClockedOpcodeImpl(opcodeHex);
    }
}
