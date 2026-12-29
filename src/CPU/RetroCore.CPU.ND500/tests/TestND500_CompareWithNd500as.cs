//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using global::Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Compare our assembler output with nd500-as for validation
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Assembler")]
    [Category("Validation")]
    public class TestND500_CompareWithNd500as
    {
        private const string JSON_DIR = "Instructions/JsonTests";
        private const string OUTPUT_DIR = "nd500as_compare";

        [OneTimeSetUp]
        public void Setup()
        {
            var outputPath = Path.Combine(TestContext.CurrentContext.TestDirectory, OUTPUT_DIR);
            Directory.CreateDirectory(outputPath);
        }

        [Test]
        public void CompareAllTestsWithNd500as()
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            var jsonDir = Path.Combine(testDir, JSON_DIR);
            var outputDir = Path.Combine(testDir, OUTPUT_DIR);

            var results = new List<string>();
            int totalTests = 0;
            int successfulCompiles = 0;
            int failedCompiles = 0;
            int binaryMatches = 0;
            int binaryMismatches = 0;

            Console.WriteLine("ND-500 Assembler Comparison with nd500-as");
            Console.WriteLine("==========================================\n");

            // Process each JSON file
            var jsonFiles = new[] {
                "move_load_immediate.json",
                "move_load_memory.json",
                "move_store_memory.json",
                "arithmetic_add_immediate.json",
                "arithmetic_add_memory.json",
                "arithmetic_sub_immediate.json"
            };

            // Pass 1 writes every case as a .s file, pass 2 assembles them all with ONE WSL process,
            // pass 3 compares. The earlier form started one "wsl nd500-as" process per case, one
            // after the other, and gave each a fixed 5 s WaitForExit. Starting a WSL process while
            // other WSL jobs load the machine can take longer than that on its own, and the case was
            // then counted as a failed compile ("T"). One process pays the WSL start once.
            var cases = new List<CompareCase>();
            for (int f = 0; f < jsonFiles.Length; f++)
            {
                var jsonFile = jsonFiles[f];
                var jsonPath = Path.Combine(jsonDir, jsonFile);
                if (!File.Exists(jsonPath))
                {
                    Console.WriteLine($"Skipping {jsonFile} - not found");
                    continue;
                }

                var jsonText = File.ReadAllText(jsonPath);
                var tests = JsonConvert.DeserializeObject<JArray>(jsonText);

                for (int t = 0; t < tests.Count; t++)
                {
                    var test = tests[t];
                    totalTests++;
                    int testIndex = t + 1;

                    var name = test["name"]?.ToString() ?? $"test_{testIndex}";
                    var expectedBytes = test["bytes"]?.ToObject<int[]>();

                    if (expectedBytes == null || expectedBytes.Length == 0)
                    {
                        results.Add($"SKIP: {name} - no bytes");
                        continue;
                    }

                    // Clean name for filename
                    var safeName = name
                        .Replace(" ", "_")
                        .Replace(":", "")
                        .Replace("$", "")
                        .Replace("0x", "")
                        .Replace("=", "eq");

                    var fileBase = $"{Path.GetFileNameWithoutExtension(jsonFile)}_{testIndex:D3}_{safeName}";
                    var asmFile = Path.Combine(outputDir, $"{fileBase}.s");
                    var binFile = Path.Combine(outputDir, $"{fileBase}.bin");

                    // Create .s file (nd500-as requires lowercase register names)
                    var asmInstruction = name.ToLowerInvariant();
                    var asmContent = $".text\ntest_{testIndex}:\n\t{asmInstruction}\n\tret\n";
                    File.WriteAllText(asmFile, asmContent);
                    if (File.Exists(binFile))
                    {
                        // A .bin left from an earlier run must not count as this run's output.
                        File.Delete(binFile);
                    }

                    cases.Add(new CompareCase { Name = name, ExpectedBytes = expectedBytes, AsmFile = asmFile, BinFile = binFile });
                }
            }

            Console.WriteLine($"Assembling {cases.Count} files with nd500-as in one WSL process...");
            int[] exitCodes = AssembleAllInOneWslProcess(cases, outputDir);

            for (int c = 0; c < cases.Count; c++)
            {
                var name = cases[c].Name;
                var expectedBytes = cases[c].ExpectedBytes;
                var binFile = cases[c].BinFile;
                int exitCode = exitCodes[c];

                if (exitCode != 0 || !File.Exists(binFile))
                {
                    failedCompiles++;
                    results.Add($"FAIL_COMPILE: {name}");
                    results.Add($"  Assembly: {name}");
                    results.Add($"  Exit code: {exitCode}");
                    Console.Write("F");
                    continue;
                }

                successfulCompiles++;

                // Read compiled binary (nd500-as produces object file with 32-byte header)
                var compiledBytes = File.ReadAllBytes(binFile);
                const int ND500_OBJECT_HEADER_SIZE = 32; // 0x20 bytes
                var instructionSize = expectedBytes.Length;

                if (compiledBytes.Length < ND500_OBJECT_HEADER_SIZE + instructionSize)
                {
                    binaryMismatches++;
                    results.Add($"MISMATCH: {name}");
                    results.Add($"  Expected ({expectedBytes.Length} bytes): {string.Join(" ", expectedBytes.Select(b => $"{b:X2}"))}");
                    results.Add($"  Got ({compiledBytes.Length} bytes):      {string.Join(" ", compiledBytes.Select(b => $"{b:X2}"))} (too short)");
                    Console.Write("M");
                    continue;
                }

                bool match = true;
                for (int i = 0; i < instructionSize; i++)
                {
                    if (compiledBytes[ND500_OBJECT_HEADER_SIZE + i] != (byte)expectedBytes[i])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    binaryMatches++;
                    Console.Write(".");
                }
                else
                {
                    var actualBytes = compiledBytes.Skip(ND500_OBJECT_HEADER_SIZE).Take(instructionSize).ToArray();
                    binaryMismatches++;
                    results.Add($"MISMATCH: {name}");
                    results.Add($"  Expected: {string.Join(" ", expectedBytes.Select(b => $"{b:X2}"))}");
                    results.Add($"  Got:      {string.Join(" ", actualBytes.Select(b => $"{b:X2}"))}");
                    Console.Write("M");
                }
            }

            Console.WriteLine();

            // Print summary
            Console.WriteLine("\n==========================================");
            Console.WriteLine("COMPARISON RESULTS");
            Console.WriteLine("==========================================");
            Console.WriteLine($"Total tests:          {totalTests}");
            Console.WriteLine($"Successful compiles:  {successfulCompiles}");
            Console.WriteLine($"Failed compiles:      {failedCompiles}");
            Console.WriteLine($"Binary matches:       {binaryMatches}");
            Console.WriteLine($"Binary mismatches:    {binaryMismatches}");
            Console.WriteLine($"Success rate:         {(totalTests > 0 ? (binaryMatches * 100.0 / totalTests) : 0):F1}%");
            Console.WriteLine("==========================================");

            // Write detailed results
            var resultsFile = Path.Combine(testDir, "nd500as_comparison_results.txt");
            File.WriteAllLines(resultsFile, results);
            Console.WriteLine($"\nDetailed results: {resultsFile}");

            // Assert
            if (binaryMismatches > 0)
            {
                Assert.Fail($"{binaryMismatches} tests had binary mismatches with nd500-as");
            }

            if (failedCompiles > 0)
            {
                Assert.Fail($"{failedCompiles} tests failed to compile with nd500-as");
            }

            Assert.Pass($"All {binaryMatches} tests match nd500-as output!");
        }

        private sealed class CompareCase
        {
            public string Name;
            public int[] ExpectedBytes;
            public string AsmFile;
            public string BinFile;
        }

        /// <summary>
        /// Assembles every case with nd500-as inside ONE WSL process: a shell script runs nd500-as
        /// on each file in turn and prints "RC index exitcode" for each. Returns the exit code of
        /// each case, or -1 when the script printed none for it.
        /// </summary>
        /// <remarks>
        /// The process is waited for until it exits. Its stdout and stderr are read while it runs,
        /// so a full pipe cannot stop it. The only limit is a hang guard of 10 minutes for the
        /// whole run, far above its normal length of a few seconds; reaching it fails the test by
        /// name instead of counting cases as failed compiles.
        /// </remarks>
        private static int[] AssembleAllInOneWslProcess(List<CompareCase> cases, string outputDir)
        {
            int[] exitCodes = new int[cases.Count];
            Array.Fill(exitCodes, -1);
            if (cases.Count == 0)
            {
                return exitCodes;
            }

            var script = new System.Text.StringBuilder();
            for (int i = 0; i < cases.Count; i++)
            {
                script.Append("nd500-as -o '").Append(ConvertToWslPath(cases[i].BinFile)).Append("' '")
                      .Append(ConvertToWslPath(cases[i].AsmFile)).Append("' >/dev/null 2>&1; echo \"RC ")
                      .Append(i).Append(" $?\"\n");
            }
            var scriptFile = Path.Combine(outputDir, "assemble-all.sh");
            File.WriteAllText(scriptFile, script.ToString());

            var psi = new ProcessStartInfo
            {
                FileName = "wsl",
                Arguments = $"sh {ConvertToWslPath(scriptFile)}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            var stderrTask = process.StandardError.ReadToEndAsync();
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            const int HangGuardMs = 10 * 60 * 1000;
            if (!process.WaitForExit(HangGuardMs))
            {
                process.Kill(true);
                Assert.Fail($"nd500-as through WSL did not finish in {HangGuardMs / 60000} minutes ({cases.Count} files)");
            }
            process.WaitForExit();   // also waits for the redirected output to be read to the end
            string stdout = stdoutTask.Result;
            string stderr = stderrTask.Result;

            var lines = stdout.Split('\n');
            for (int l = 0; l < lines.Length; l++)
            {
                var parts = lines[l].Trim().Split(' ');
                if (parts.Length == 3 && parts[0] == "RC" &&
                    int.TryParse(parts[1], out int index) && int.TryParse(parts[2], out int rc) &&
                    index >= 0 && index < exitCodes.Length)
                {
                    exitCodes[index] = rc;
                }
            }
            if (process.ExitCode != 0)
            {
                Console.WriteLine($"wsl exit code {process.ExitCode}: {stderr.Trim()}");
            }
            return exitCodes;
        }

        private static string ConvertToWslPath(string windowsPath)
        {
            var path = windowsPath.Replace("\\", "/");
            if (path.Length >= 2 && path[1] == ':')
            {
                var drive = char.ToLower(path[0]);
                path = "/mnt/" + drive + path.Substring(2);
            }
            return path;
        }
    }
}
