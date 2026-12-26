// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.MC68K.Tests.SingleStep
{
    /// <summary>
    /// NUnit test fixture for MC68K single-step processor tests.
    /// Uses TomHarte ProcessorTests format JSON data.
    /// </summary>
    /// <remarks>
    /// <para>The data set (the SingleStepTests/680x0 project's 68000 files, about 0.2 GB) is not
    /// kept in the source code. It is read from <c>&lt;data folder&gt;/TestData/SingleStep68000</c>
    /// in the RetroCore data folder: the folder the environment variable <c>RETROCORE_HOME</c>
    /// names, else the user's own RetroCore data folder (see <see cref="TestDataFiles"/>). A file
    /// that is not there is fetched once, on the first run of the test that needs it, by
    /// <see cref="TestDataDownloader"/>.</para>
    /// <para>The whole fixture is marked <c>[Explicit]</c>, so a plain <c>dotnet test</c> neither
    /// runs it nor fetches anything. A file that is not there and cannot be fetched FAILS the
    /// test with a text that names the folder and the file; a test is never skipped for a
    /// missing file.</para>
    /// </remarks>
    [TestFixture]
    [Timeout(600000)]
    [Explicit("Needs the SingleStepTests 68000 data set: one packed JSON file per instruction, about 0.2 GB in all. Each file is fetched "
        + "on its first run into TestData/SingleStep68000 in the RetroCore data folder. Ask for these tests by name.")]
    public class SingleStepTests
    {
        /// <summary>
        /// The folder name of this data set under <c>TestData</c> in the RetroCore data folder
        /// (<c>&lt;data folder&gt;/TestData/SingleStep68000/*.json.gz</c>).
        /// </summary>
        internal const string TestDataArea = "SingleStep68000";

        private SingleStepTestRunner _runner = null!;

        [OneTimeSetUp]
        public void Setup()
        {
            _runner = new SingleStepTestRunner();
            // The data folder is not looked for or made here: each test asks for the one file
            // it needs (RunTestFile), and the folder is made when the first file is fetched.
        }

        /// <summary>
        /// Gives the full path of one data file, fetching it once when it is not there. Fails
        /// the test, with a text that names the folder, the file and the address, when it is
        /// not there and cannot be fetched.
        /// </summary>
        /// <param name="fileName">The file's name, for example "NOP.json.gz".</param>
        /// <returns>The full path of the file, which is there.</returns>
        private static string GetTestFilePath(string fileName)
        {
            return TestDataFiles.RequireOrFetch(TestDataArea, fileName, TestDataDownloader.AddressOf(fileName),
                target => TestDataDownloader.Fetch(target));
        }

        private void RunTestFile(string fileName)
        {
            // Fetched on the first run when missing. FAILS (never skips) when that does not work.
            string path = GetTestFilePath(fileName);

            TestResults results = _runner.RunFile(path, silent: false);

            Assert.That(results.Total, Is.GreaterThan(0), $"No tests found in {fileName}");
            Assert.That(results.Failed, Is.EqualTo(0),
                $"{fileName}: {results.Failed} of {results.Total} tests failed ({results.Skipped} skipped)");
        }

        // ===== Individual instruction test cases =====

        [TestCase("NOP.json.gz")]
        public void Test_NOP(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVE.b.json.gz")]
        [TestCase("MOVE.w.json.gz")]
        [TestCase("MOVE.l.json.gz")]
        public void Test_MOVE(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ADD.b.json.gz")]
        [TestCase("ADD.w.json.gz")]
        [TestCase("ADD.l.json.gz")]
        public void Test_ADD(string file)
        {
            RunTestFile(file);
        }

        [TestCase("SUB.b.json.gz")]
        [TestCase("SUB.w.json.gz")]
        [TestCase("SUB.l.json.gz")]
        public void Test_SUB(string file)
        {
            RunTestFile(file);
        }

        [TestCase("CMP.b.json.gz")]
        [TestCase("CMP.w.json.gz")]
        [TestCase("CMP.l.json.gz")]
        public void Test_CMP(string file)
        {
            RunTestFile(file);
        }

        [TestCase("NEG.b.json.gz")]
        [TestCase("NEG.w.json.gz")]
        [TestCase("NEG.l.json.gz")]
        public void Test_NEG(string file)
        {
            RunTestFile(file);
        }

        [TestCase("CLR.b.json.gz")]
        [TestCase("CLR.w.json.gz")]
        [TestCase("CLR.l.json.gz")]
        public void Test_CLR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("EXT.w.json.gz")]
        [TestCase("EXT.l.json.gz")]
        public void Test_EXT(string file)
        {
            RunTestFile(file);
        }

        [TestCase("SWAP.json.gz")]
        public void Test_SWAP(string file)
        {
            RunTestFile(file);
        }

        [TestCase("EXG.json.gz")]
        public void Test_EXG(string file)
        {
            RunTestFile(file);
        }

        [TestCase("LEA.json.gz")]
        public void Test_LEA(string file)
        {
            RunTestFile(file);
        }

        [TestCase("PEA.json.gz")]
        public void Test_PEA(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVEQ.json.gz")]
        public void Test_MOVEQ(string file)
        {
            RunTestFile(file);
        }

        [TestCase("LINK.json.gz")]
        public void Test_LINK(string file)
        {
            RunTestFile(file);
        }

        [TestCase("UNLK.json.gz")]
        public void Test_UNLK(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MULU.w.json.gz")]
        [TestCase("MULS.w.json.gz")]
        public void Test_MUL(string file)
        {
            RunTestFile(file);
        }

        [TestCase("DIVU.w.json.gz")]
        [TestCase("DIVS.w.json.gz")]
        public void Test_DIV(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ADDI.b.json.gz")]
        [TestCase("ADDI.w.json.gz")]
        [TestCase("ADDI.l.json.gz")]
        public void Test_ADDI(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ADDQ.b.json.gz")]
        [TestCase("ADDQ.w.json.gz")]
        [TestCase("ADDQ.l.json.gz")]
        public void Test_ADDQ(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ADDA.w.json.gz")]
        [TestCase("ADDA.l.json.gz")]
        public void Test_ADDA(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ADDX.b.json.gz")]
        [TestCase("ADDX.w.json.gz")]
        [TestCase("ADDX.l.json.gz")]
        public void Test_ADDX(string file)
        {
            RunTestFile(file);
        }

        [TestCase("SUBI.b.json.gz")]
        [TestCase("SUBI.w.json.gz")]
        [TestCase("SUBI.l.json.gz")]
        public void Test_SUBI(string file)
        {
            RunTestFile(file);
        }

        [TestCase("SUBQ.b.json.gz")]
        [TestCase("SUBQ.w.json.gz")]
        [TestCase("SUBQ.l.json.gz")]
        public void Test_SUBQ(string file)
        {
            RunTestFile(file);
        }

        [TestCase("SUBA.w.json.gz")]
        [TestCase("SUBA.l.json.gz")]
        public void Test_SUBA(string file)
        {
            RunTestFile(file);
        }

        [TestCase("SUBX.b.json.gz")]
        [TestCase("SUBX.w.json.gz")]
        [TestCase("SUBX.l.json.gz")]
        public void Test_SUBX(string file)
        {
            RunTestFile(file);
        }

        [TestCase("CMPA.w.json.gz")]
        [TestCase("CMPA.l.json.gz")]
        public void Test_CMPA(string file)
        {
            RunTestFile(file);
        }

        [TestCase("CMPI.b.json.gz")]
        [TestCase("CMPI.w.json.gz")]
        [TestCase("CMPI.l.json.gz")]
        public void Test_CMPI(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVEM.w.json.gz")]
        [TestCase("MOVEM.l.json.gz")]
        public void Test_MOVEM(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVEP.w.json.gz")]
        [TestCase("MOVEP.l.json.gz")]
        public void Test_MOVEP(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVEtoCCR.json.gz")]
        public void Test_MOVE_ToCCR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVEfromSR.json.gz")]
        public void Test_MOVE_FromSR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVEtoSR.json.gz")]
        public void Test_MOVE_ToSR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVEtoUSP.json.gz")]
        public void Test_MOVE_ToUSP(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVEfromUSP.json.gz")]
        public void Test_MOVE_FromUSP(string file)
        {
            RunTestFile(file);
        }

        [TestCase("CMPM.b.json.gz")]
        [TestCase("CMPM.w.json.gz")]
        [TestCase("CMPM.l.json.gz")]
        public void Test_CMPM(string file)
        {
            RunTestFile(file);
        }

        [TestCase("NEGX.b.json.gz")]
        [TestCase("NEGX.w.json.gz")]
        [TestCase("NEGX.l.json.gz")]
        public void Test_NEGX(string file)
        {
            RunTestFile(file);
        }

        [TestCase("BRA.json.gz")]
        public void Test_BRA(string file)
        {
            RunTestFile(file);
        }

        [TestCase("BSR.json.gz")]
        public void Test_BSR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("Bcc.json.gz")]
        public void Test_Bcc(string file)
        {
            RunTestFile(file);
        }

        [TestCase("JMP.json.gz")]
        public void Test_JMP(string file)
        {
            RunTestFile(file);
        }

        [TestCase("JSR.json.gz")]
        public void Test_JSR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("RTS.json.gz")]
        public void Test_RTS(string file)
        {
            RunTestFile(file);
        }

        [TestCase("RTE.json.gz")]
        public void Test_RTE(string file)
        {
            RunTestFile(file);
        }

        [TestCase("RTR.json.gz")]
        public void Test_RTR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("AND.b.json.gz")]
        [TestCase("AND.w.json.gz")]
        [TestCase("AND.l.json.gz")]
        public void Test_AND(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ANDI.b.json.gz")]
        [TestCase("ANDI.w.json.gz")]
        [TestCase("ANDI.l.json.gz")]
        public void Test_ANDI(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ANDItoCCR.json.gz")]
        public void Test_ANDI_CCR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ANDItoSR.json.gz")]
        public void Test_ANDI_SR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("OR.b.json.gz")]
        [TestCase("OR.w.json.gz")]
        [TestCase("OR.l.json.gz")]
        public void Test_OR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ORI.b.json.gz")]
        [TestCase("ORI.w.json.gz")]
        [TestCase("ORI.l.json.gz")]
        public void Test_ORI(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ORItoCCR.json.gz")]
        public void Test_ORI_CCR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ORItoSR.json.gz")]
        public void Test_ORI_SR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("EOR.b.json.gz")]
        [TestCase("EOR.w.json.gz")]
        [TestCase("EOR.l.json.gz")]
        public void Test_EOR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("EORI.b.json.gz")]
        [TestCase("EORI.w.json.gz")]
        [TestCase("EORI.l.json.gz")]
        public void Test_EORI(string file)
        {
            RunTestFile(file);
        }

        [TestCase("EORItoCCR.json.gz")]
        public void Test_EORI_CCR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("EORItoSR.json.gz")]
        public void Test_EORI_SR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("NOT.b.json.gz")]
        [TestCase("NOT.w.json.gz")]
        [TestCase("NOT.l.json.gz")]
        public void Test_NOT(string file)
        {
            RunTestFile(file);
        }

        [TestCase("TST.b.json.gz")]
        [TestCase("TST.w.json.gz")]
        [TestCase("TST.l.json.gz")]
        public void Test_TST(string file)
        {
            RunTestFile(file);
        }

        [TestCase("Scc.json.gz")]
        public void Test_Scc(string file)
        {
            RunTestFile(file);
        }

        [TestCase("DBcc.json.gz")]
        public void Test_DBcc(string file)
        {
            RunTestFile(file);
        }

        [TestCase("BTST.json.gz")]
        public void Test_BTST(string file)
        {
            RunTestFile(file);
        }

        [TestCase("BCHG.json.gz")]
        public void Test_BCHG(string file)
        {
            RunTestFile(file);
        }

        [TestCase("BCLR.json.gz")]
        public void Test_BCLR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("BSET.json.gz")]
        public void Test_BSET(string file)
        {
            RunTestFile(file);
        }

        // ===== Shift/Rotate =====

        [TestCase("ASL.b.json.gz")]
        [TestCase("ASL.w.json.gz")]
        [TestCase("ASL.l.json.gz")]
        public void Test_ASL(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ASR.b.json.gz")]
        [TestCase("ASR.w.json.gz")]
        [TestCase("ASR.l.json.gz")]
        public void Test_ASR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("LSL.b.json.gz")]
        [TestCase("LSL.w.json.gz")]
        [TestCase("LSL.l.json.gz")]
        public void Test_LSL(string file)
        {
            RunTestFile(file);
        }

        [TestCase("LSR.b.json.gz")]
        [TestCase("LSR.w.json.gz")]
        [TestCase("LSR.l.json.gz")]
        public void Test_LSR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ROL.b.json.gz")]
        [TestCase("ROL.w.json.gz")]
        [TestCase("ROL.l.json.gz")]
        public void Test_ROL(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ROR.b.json.gz")]
        [TestCase("ROR.w.json.gz")]
        [TestCase("ROR.l.json.gz")]
        public void Test_ROR(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ROXL.b.json.gz")]
        [TestCase("ROXL.w.json.gz")]
        [TestCase("ROXL.l.json.gz")]
        public void Test_ROXL(string file)
        {
            RunTestFile(file);
        }

        [TestCase("ROXR.b.json.gz")]
        [TestCase("ROXR.w.json.gz")]
        [TestCase("ROXR.l.json.gz")]
        public void Test_ROXR(string file)
        {
            RunTestFile(file);
        }

        // ===== BCD =====

        [TestCase("ABCD.json.gz")]
        public void Test_ABCD(string file)
        {
            RunTestFile(file);
        }

        [TestCase("SBCD.json.gz")]
        public void Test_SBCD(string file)
        {
            RunTestFile(file);
        }

        [TestCase("NBCD.json.gz")]
        public void Test_NBCD(string file)
        {
            RunTestFile(file);
        }

        // ===== Misc =====

        [TestCase("CHK.json.gz")]
        public void Test_CHK(string file)
        {
            RunTestFile(file);
        }

        [TestCase("TAS.json.gz")]
        public void Test_TAS(string file)
        {
            RunTestFile(file);
        }

        [TestCase("RESET.json.gz")]
        public void Test_RESET(string file)
        {
            RunTestFile(file);
        }

        [TestCase("MOVEA.w.json.gz")]
        [TestCase("MOVEA.l.json.gz")]
        public void Test_MOVEA(string file)
        {
            RunTestFile(file);
        }

        [TestCase("TRAP.json.gz")]
        public void Test_TRAP(string file)
        {
            RunTestFile(file);
        }

        [TestCase("TRAPV.json.gz")]
        public void Test_TRAPV(string file)
        {
            RunTestFile(file);
        }

        [TestCase("STOP.json.gz")]
        public void Test_STOP(string file)
        {
            RunTestFile(file);
        }

        // ===== Debug helpers (Explicit -- only run when explicitly selected) =====

        [Test, Explicit("Run a single test by file name and index for debugging")]
        [TestCase("NOP.json.gz", 0)]
        [TestCase("ADD.b.json.gz", 0)]
        [TestCase("MOVE.b.json.gz", 0)]
        public void Test_SingleByIndex(string file, int index)
        {
            string path = GetTestFilePath(file);

            bool passed = _runner.RunSingle(path, index);
            Assert.That(passed, Is.True, $"Test {file}[{index}] failed");
        }

        [Test, Explicit("Run a range of tests from a file for debugging")]
        [TestCase("ADD.b.json.gz", 0, 99)]
        [TestCase("MOVE.b.json.gz", 0, 99)]
        public void Test_Range(string file, int start, int end)
        {
            string path = GetTestFilePath(file);

            TestResults results = _runner.RunRange(path, start, end);
            Assert.That(results.Failed, Is.EqualTo(0),
                $"{file}[{start}-{end}]: {results.Failed} tests failed");
        }

        [Test, Explicit("Scan all available test data files")]
        public void Test_All_Available()
        {
            // Every file that is in the folder now; nothing is fetched here. Fails, with the
            // folder's name, when the folder is not there or holds no such file.
            string[] files = TestDataFiles.RequireFiles(TestDataArea, "*.json.gz");
            int totalPassed = 0;
            int totalFailed = 0;
            int totalSkipped = 0;
            int filesProcessed = 0;

            for (int i = 0; i < files.Length; i++)
            {
                TestResults results = _runner.RunFile(files[i], silent: false);
                totalPassed += results.Passed;
                totalFailed += results.Failed;
                totalSkipped += results.Skipped;
                filesProcessed++;
            }

            Console.WriteLine($"\n=== SUMMARY ===");
            Console.WriteLine($"Files: {filesProcessed}");
            Console.WriteLine($"Passed: {totalPassed}");
            Console.WriteLine($"Failed: {totalFailed}");
            Console.WriteLine($"Skipped: {totalSkipped}");

            Assert.That(totalFailed, Is.EqualTo(0),
                $"Total: {totalFailed} tests failed across {filesProcessed} files");
        }
    }
}
