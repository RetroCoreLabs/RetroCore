//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.ND500.Tests.Models;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Constants as operands of F (float) and D (double float) instructions, and floating
    /// divide by zero. Expected values come from ND-05.009.4 (see the header of
    /// TestData/JsonTests/Table13/generate_table13_cases.py), not from running the emulator.
    /// </summary>
    /// <remarks>
    /// Manual, "Table 13. Treatment of constants as operands" (section 8, operand specifiers):
    /// <code>
    /// Instruction operand type | c:S | c:B | c:H | c:W  | c:F  | c:D
    /// F                        | CF  | CF  | CF  | NC   | NC   | IOS
    /// D                        | CDF | CDF | CDF | 32LZ | 32LZ | NC
    /// </code>
    /// CF = convert to float, CDF = convert to double float, NC = no conversion,
    /// 32LZ = 32 least significant bits zero filled, IOS = illegal operand specifier trap.
    /// The manual says the hardware does these conversions automatically.
    /// <para>
    /// Section 6.5.1, DZ: "A division with zero will leave the largest possible value in the
    /// destination with the sign of the dividend, unless the dividend is also zero. Zero
    /// divided by zero gives a result of zero."
    /// </para>
    /// The data file is NOT part of the shared Comprehensive corpus: the ND500UC microword sweep
    /// reads every file in that directory and pins its counts, so these cases live next to it in
    /// TestData/JsonTests/Table13.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Table13")]
    public class TestND500_Table13Constants
    {
        private const string DATA_FILE = "Table13_float_double_constants.json";

        private static string DataPath()
        {
            return TestDataFiles.Require("Nd500Table13", DATA_FILE);
        }

        /// <summary>Build one single-instruction case from bytes and registers.</summary>
        private static ND500Test Case(string name, int[] bytes, Action<ND500RegisterState> initial,
            Action<ND500RegisterState> final)
        {
            var init = new ND500RegisterState { PC = 4096, ST = 0 };
            initial?.Invoke(init);
            var fin = new ND500RegisterState { PC = (uint)(4096 + bytes.Length) };
            final?.Invoke(fin);
            return new ND500Test
            {
                Name = name,
                Bytes = bytes,
                Initial = new ND500State { Regs = init, Ram = new int[0][] },
                Final = new ND500State { Regs = fin, Ram = new int[0][] },
                MaxInstructions = 1,
            };
        }

        private static void AssertPasses(ND500Test test)
        {
            TestResult result = ND500OpcodeTester.ExecuteTest(test);
            string detail = result.Errors.Count > 0 ? string.Join("; ", result.Errors) : "";
            Assert.That(result.Passed, Is.True, test.Name + ": " + detail);
        }

        // ---- the three errors, one readable test each. The numbers are from the manual's float
        // format: 1.0 is exponent field 257, mantissa 0 -> F 0x40400000, D 0x4040000000000000;
        // 10.0 is 0.625 * 2**4 -> exponent field 260, mantissa .01 -> D 0x4110000000000000.

        /// <summary>Error 1: a short constant used by an F instruction was taken as the integer.</summary>
        [Test]
        public void F_Move_ShortConstant_One_Gives_Float_One()
        {
            AssertPasses(Case("F MOVE $1, r2", new[] { 0x1B, 0x01, 0xD1 }, null,
                f => f.A2 = 0x40400000));
        }

        /// <summary>Error 1: a short constant used by a D instruction was taken as the integer.</summary>
        [Test]
        public void D_Move_ShortConstant_Ten_Gives_Double_Ten()
        {
            AssertPasses(Case("D MOVE $10, r2", new[] { 0x2C, 0x0A, 0xD1 }, null,
                f => { f.A2 = 0x41100000; f.E2 = 0; }));
        }

        /// <summary>
        /// Error 1 as the real PLANC compiler meets it: 1.0 * $10 is 10.0, where the integer
        /// reading made the constant a double with exponent field 0, which is exactly zero.
        /// </summary>
        [Test]
        public void D_Mul2_Register_By_ShortConstant_Ten_Is_Ten()
        {
            AssertPasses(Case("D MUL2 r1, $10 with r1 = 1.0", new[] { 0xFC, 0x61, 0xD0, 0x0A },
                i => { i.A1 = 0x40400000; i.E1 = 0; },
                f => { f.A1 = 0x41100000; f.E1 = 0; }));
        }

        /// <summary>Error 2: a longer constant. D with a word constant is 32LZ: the word is the high half.</summary>
        [Test]
        public void D_Move_WordConstant_Is_Zero_Filled_Below()
        {
            AssertPasses(Case("D MOVE $0x40400000 (word), r2",
                new[] { 0x2C, 0xCF, 0x40, 0x40, 0x00, 0x00, 0xD1 }, null,
                f => { f.A2 = 0x40400000; f.E2 = 0; }));
        }

        /// <summary>Error 2: a longer constant. D with a byte constant is CDF: -5 becomes -5.0.</summary>
        [Test]
        public void D_Move_ByteConstant_Minus_Five_Gives_Double_Minus_Five()
        {
            // -5.0: sign 1, 5.0 = 0.625 * 2**3 -> exponent field 259, mantissa .01
            AssertPasses(Case("D MOVE $0xFB (byte), r2", new[] { 0x2C, 0xCD, 0xFB, 0xD1 }, null,
                f => { f.A2 = 0xC0D00000; f.E2 = 0; }));
        }

        /// <summary>Error 3: floating divide by zero leaves the largest value with the dividend's sign.</summary>
        [Test]
        public void F_Div2_By_Zero_Negative_Dividend_Gives_Largest_Negative()
        {
            ND500Test test = Case("F DIV2 r1, $0 with r1 = -2.5", new[] { 0xFC, 0x65, 0xD0, 0x00 },
                i => i.A1 = 0xC0900000,           // -2.5: 0.625 * 2**2 -> exponent field 258, mantissa .01, sign 1
                f => f.A1 = 0xFFFFFFFF);          // exponent field 0x1FF, mantissa all ones, sign 1
            test.ExpectedTrap = "DivisionByZero";
            AssertPasses(test);
        }

        /// <summary>Error 3: zero divided by zero gives zero.</summary>
        [Test]
        public void D_Div2_Zero_By_Zero_Gives_Zero()
        {
            ND500Test test = Case("D DIV2 r1, $0 with r1 = 0.0", new[] { 0xFC, 0x66, 0xD0, 0x00 },
                i => { i.A1 = 0; i.E1 = 0; },
                f => { f.A1 = 0; f.E1 = 0; });
            test.ExpectedTrap = "DivisionByZero";
            AssertPasses(test);
        }

        // ---- integer rows of Table 13: a constant wider than the operand type is IOS
        // (BY with :W/:F/:D, H with :W/:F/:D, W with :D, BI with anything but :S).
        // BY with :H is NOT IOS: owner decision 2026-11-24, against the table (see below).
        // IOS is ND-05.009.4 trap condition bit 34 (illegal operand specifier).

        private const ulong IosBit = 1UL << 34;

        private static void AssertIos(string name, int[] bytes)
        {
            ND500Test test = Case(name, bytes, i => i.I1 = 0x7F, null);
            test.ExpectedTrap = "IllegalOperandSpecifier";
            test.ExpectedTrapBits = IosBit;
            test.Final.Regs.PC = null;
            AssertPasses(test);
        }

        /// <summary>BY1 + $0x12345678 (:W constant, 0CFH): Table 13 BY row, :W is IOS.</summary>
        [Test]
        public void By_Add_WordConstant_Is_Ios()
        {
            AssertIos("BY1 + $305419896", new[] { 0xFC, 0x34, 0xCF, 0x12, 0x34, 0x56, 0x78 });
        }

        /// <summary>
        /// BY1 + $0x1234 (:H constant, 0CEH). Table 13 says IOS; owner decision 2026-11-24, against
        /// the table: a BY instruction takes a :H constant and uses its low byte (0x34), because the
        /// real PLANC-500 G compiler writes such constants. 0x7F + 0x34 = 0xB3.
        /// </summary>
        [Test]
        public void By_Add_HalfwordConstant_Uses_Low_Byte()
        {
            AssertPasses(Case("BY1 + $4660:H", new[] { 0xFC, 0x34, 0xCE, 0x12, 0x34 },
                i => i.I1 = 0x7F, f => f.I1 = 0xB3));
        }

        /// <summary>
        /// The exact bytes the real PLANC-500 G compiler writes for BY := 128 (ABS of a set,
        /// nd-lang probe be/BE22): 06 CE 00 80, BY3 := halfword constant 128. I3 gets 128.
        /// </summary>
        [Test]
        public void By_Assign_HalfwordConstant_128_From_Real_Compiler()
        {
            AssertPasses(Case("BY3 := $128:H", new[] { 0x06, 0xCE, 0x00, 0x80 },
                null, f => f.I3 = 0x80));
        }

        /// <summary>H1 + $0x12345678 (:W constant): Table 13 H row, :W is IOS.</summary>
        [Test]
        public void H_Add_WordConstant_Is_Ios()
        {
            AssertIos("H1 + $305419896", new[] { 0xFC, 0x38, 0xCF, 0x12, 0x34, 0x56, 0x78 });
        }

        /// <summary>BY1 + $0x12 (:B constant, 0CDH): Table 13 BY row, :B is NC - no trap.</summary>
        [Test]
        public void By_Add_ByteConstant_Is_Accepted()
        {
            AssertPasses(Case("BY1 + $18:B", new[] { 0xFC, 0x34, 0xCD, 0x12 },
                i => i.I1 = 1, f => f.I1 = 0x13));
        }

        // ---- the whole data file

        /// <summary>
        /// Every case of Table13_float_double_constants.json: short constants 0..63 in F and D
        /// MOVE, ADD2, SUB2, MUL2, DIV2, the register 1 forms and COMP; every longer constant of
        /// Table 13; floating divide by zero for both dividend signs and a zero dividend.
        /// </summary>
        [Test]
        public void Table13_All_Cases_Pass()
        {
            string path = DataPath();
            Assert.That(File.Exists(path), Is.True, "data file missing: " + path);

            ND500Test[] tests = ND500TestGenerator.LoadTestsFromFile(path);
            Assert.That(tests.Length, Is.GreaterThan(3000), "the file should hold the full matrix");

            int failed = 0;
            var report = new StringBuilder();
            for (int i = 0; i < tests.Length; i++)
            {
                TestResult result = ND500OpcodeTester.ExecuteTest(tests[i], i);
                if (result.Passed)
                {
                    continue;
                }

                failed++;
                if (failed <= 25)
                {
                    report.Append("[").Append(i).Append("] ").Append(tests[i].Name).Append(": ");
                    int shown = result.Errors.Count < 2 ? result.Errors.Count : 2;
                    for (int e = 0; e < shown; e++)
                    {
                        report.Append(result.Errors[e]).Append(" | ");
                    }

                    report.AppendLine();
                }
            }

            Assert.That(failed, Is.EqualTo(0),
                failed + " of " + tests.Length + " cases failed; first ones:" + Environment.NewLine + report);
        }

        // ---- the shared Comprehensive corpus, run from the source tree

        /// <summary>
        /// Finds RetroCore.CPU.ND500.Tests/TestData/JsonTests/Comprehensive by walking up from the
        /// build output. The csproj copies no part of it, so the existing runner in
        /// TestND500_GenerateComprehensiveTests finds nothing in a net10 build output.
        /// </summary>
        private static string FindComprehensiveDirectory() => FindCorpusDirectory("Comprehensive");

        /// <summary>
        /// Finds RetroCore.CPU.ND500.Tests/TestData/JsonTests/(folder) by walking up from the build
        /// output.
        /// </summary>
        private static string FindCorpusDirectory(string folder)
        {
            // Here the cases are not in the code repository but in the test data folder.
            string cases = TestDataFiles.Folder("Nd500" + folder);
            return Directory.Exists(cases) ? cases : null;
        }

        /// <summary>
        /// Runs ALL cases of the shared Comprehensive corpus (about 38,000) and writes the
        /// name of every failing case to the file named by the environment variable
        /// ND500_CORPUS_REPORT (default: corpus-failures.txt in the output directory), so two
        /// runs can be compared line by line, each followed by what differed. It fails on any
        /// failing case and on any file that does not load.
        /// </summary>
        // In four parts, each taking every fourth file, so they can run side by side: each case gets a
        // new processor and a new memory, and in one test all of them take four minutes.
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [Category("CorpusRun")]
        public void Comprehensive_Corpus_Failure_List(int part)
        {
            RunCorpusFolder("Comprehensive", "corpus-failures-" + part + ".txt", part, 4);
        }

        /// <summary>
        /// Runs every case of TestData/JsonTests/FloatMath (the FLOAT_MATH family: conversions,
        /// square root, the trigonometric and logarithm instructions) the same way as the
        /// Comprehensive corpus. Until 2026-11-23 no test read this folder. Same rule: any
        /// failing case and any file that does not load fails it; no count, no skip list.
        /// </summary>
        [Test]
        [Category("CorpusRun")]
        public void FloatMath_Corpus_Failure_List()
        {
            RunCorpusFolder("FloatMath", "floatmath-corpus-failures.txt");
        }

        /// <summary>
        /// The files whose recorded answers are those of the ND-5000, where its microprogram and that of the
        /// ND-500 leave different status bits. These run on an ND-5000 processor. What the ND-500 leaves is
        /// tested in TestND500_PartialRegistersAndGeneration.
        /// </summary>
        private static readonly string[] FilesOfTheNd5000 =
        {
            "COMPARE_test.json",        // BI TEST: C
            "bitfield_getbf.json",      // a field of 32 bits, and Z, S, C, O
            "bitfield_putbf.json",      // S
            "FLOAT_MATH_biconv.json",   // S of a bit that is 1
        };

        /// <summary>
        /// Runs every case of every file in TestData/JsonTests/(folder) through CpuND500 and
        /// writes each failing case, followed by what differed, to the file named by
        /// ND500_CORPUS_REPORT (default: defaultReportName in the output directory).
        /// </summary>
        private static void RunCorpusFolder(string folder, string defaultReportName, int part = 0, int parts = 1)
        {
            string dir = FindCorpusDirectory(folder);
            Assert.That(dir, Is.Not.Null, folder + " corpus directory not found");

            string reportPath = Environment.GetEnvironmentVariable("ND500_CORPUS_REPORT");
            if (string.IsNullOrEmpty(reportPath))
            {
                reportPath = Path.Combine(AppContext.BaseDirectory, defaultReportName);
            }
            else if (parts > 1)
            {
                reportPath += "." + part;
            }

            string[] files = Directory.GetFiles(dir, "*.json");
            Array.Sort(files, StringComparer.Ordinal);
            int total = 0;
            int passed = 0;
            int failed = 0;
            int skipped = 0;
            int unloadable = 0;
            var lines = new List<string>();
            for (int f = part; f < files.Length; f += parts)
            {
                string fileName = Path.GetFileName(files[f]);
                ND500Test[] tests;
                try
                {
                    tests = ND500TestGenerator.LoadTestsFromFile(files[f]);
                }
                catch (Newtonsoft.Json.JsonSerializationException ex)
                {
                    // A file the model refuses to load (a RAM value over one byte) is reported
                    // by name, not skipped: it is a defect in that corpus file.
                    unloadable++;
                    lines.Add("UNLOADABLE " + fileName + ": " + ex.InnerException?.Message);
                    continue;
                }

                Servicer.Nd500Generation generation = Array.IndexOf(FilesOfTheNd5000, fileName) >= 0
                    ? Servicer.Nd500Generation.ND5000
                    : Servicer.Nd500Generation.ND500;
                for (int i = 0; i < tests.Length; i++)
                {
                    if (tests[i].Bytes == null || tests[i].Bytes.Length == 0)
                    {
                        skipped++;
                        continue;
                    }

                    total++;
                    TestResult result = ND500OpcodeTester.ExecuteTest(tests[i], i, generation);
                    if (result.Passed)
                    {
                        passed++;
                    }
                    else
                    {
                        failed++;
                        lines.Add(fileName + ":" + i + " " + tests[i].Name);
                        for (int e = 0; e < result.Errors.Count; e++)
                        {
                            lines.Add("    " + result.Errors[e].Replace("\n", " | "));
                        }
                    }
                }
            }

            lines.Insert(0, "files=" + files.Length + " total=" + total + " passed=" + passed
                + " failed=" + failed + " skipped=" + skipped + " unloadable_files=" + unloadable);
            File.WriteAllLines(reportPath, lines);
            TestContext.Out.WriteLine(lines[0]);
            TestContext.Out.WriteLine("failure list: " + reportPath);

            // Every failing case and every file that does not load fails this test. No count,
            // no tolerance, no skip list: the open groups are named in docs/CORPUS-FAILURES.md.
            Assert.That(unloadable, Is.EqualTo(0), "corpus files that do not load; see " + reportPath);
            Assert.That(failed, Is.EqualTo(0), "failing corpus cases; see " + reportPath);
        }
    }
}
