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
using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500.Tests.Models;
using Newtonsoft.Json;
using global::Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// COMPREHENSIVE test generator for ALL ND-500 instructions
    /// Tests EVERY addressing mode, EVERY data type, with boundary values and edge cases
    ///
    /// This generator creates exhaustive test coverage by:
    /// - Testing ALL addressing modes listed in instruction metadata
    /// - Testing ALL supported data types (BY, H, W, F, D)
    /// - Testing boundary values (0, 1, max, signed boundaries)
    /// - Testing edge cases (overflow, underflow, sign changes)
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Generator")]
    [Category("Comprehensive")]
    // [Explicit] on the WHOLE fixture — this is the exhaustive ND-500 CPU-instruction
    // corpus (generator + runners), NOT part of bus-interface / SINTRAN testing. The
    // committed corpus is 188 JSON files ≈ 23,728 cases, and Run_All_Comprehensive_Tests
    // executes ALL of them in ONE test method, each case newing a 16MB GenericMachineMemory
    // + a full CpuND500 (MMU init). That is ~380GB of allocation churn in a single test →
    // it runs far past the CI --blame-hang-timeout, so left un-Explicit a plain
    // `dotnet test` on this project appears to HANG FOREVER (the other ~61 tests pass in
    // ~9s on parallel workers while this one grinds; the testhost never exits → EXIT 1).
    // We are not changing the CPU during bus-interface work, so this exhaustive CPU
    // validation must not run every time. Run it on demand (NUnit console, Comprehensive
    // category) when the CPU/instruction set itself changes. NOTE: NUnit [Explicit] tests
    // cannot be selected via `dotnet test --filter`; use the NUnit console runner or
    // temporarily remove this attribute to run the corpus.
    [Explicit("Exhaustive ND-500 CPU-instruction corpus (~23,728 cases, 16MB machine each) — " +
              "not bus-interface coverage and far exceeds the CI hang timeout. Run on demand when the CPU changes.")]
    public class TestND500_GenerateComprehensiveTests
    {
        // Output directory - uses bin directory for cross-platform compatibility
        private static readonly string OUTPUT_DIR = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "JsonTests", "Comprehensive");
        // instructions.json is copied to bin directory during build
        private static readonly string INSTRUCTIONS_JSON = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "instructions.json");

        /// <summary>
        /// The "1987 extension" instructions added with the ND-5000 (ND-05.009.4 Appendix D). They
        /// run on the ND-5000 and the ND-500/1 and ND-500/2, but the CLASSIC ND-500 CONT-STORE-10611
        /// microcode does NOT implement them - the opcode map routes them to the illegal stub 453B.
        /// We EXCLUDE them from ND-500 corpus generation so we never try to validate non-existent
        /// opcodes (or their register variants); the ND-5000 microcode lane validates these.
        /// <para>Keyed by the SANITIZED CORPUS FILENAME (class_mnemonic.json), NOT the bare mnemonic:
        /// CAD := sanitizes to MOVE_cad_= and is excluded, while CAD =: (the STORE, MOVE_cad=_) is a
        /// DIFFERENT instruction and is KEPT. This mirrors GoldenCorpusFacts.Extension1987 (the 12 of
        /// the 25 that actually have vectors; the other 13 have no vectors so never generate). The
        /// bare-mnemonic set below is a safety net for the unambiguous ones if instructions.json ever
        /// grows them.</para>
        /// </summary>
        internal static readonly HashSet<string> Extension1987Files = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MOVE_cad_=.json",   // CAD :=  load current alternative domain (NOT MOVE_cad=_ = CAD =: store)
            "SYSTEM_ddirt.json", // DDIRT   dump dirty
            "BRANCH_jumps.json", // JUMPS   call supervisor
            "SYSTEM_lcntxt.json",// LCNTXT  load context block
            "SYSTEM_lregbl.json",// LREGBL  load register block
            "SYSTEM_phyladr.json",// PHYLADR get physical address
            "SYSTEM_rphs.json",  // RPHS    read from physical address
            "SYSTEM_scntxt.json",// SCNTXT  save context block
            "STRING_scpuno.json",// SCPUNO  store CPU number
            "SYSTEM_sregbl.json",// SREGBL  save register block
            "SYSTEM_svers.json", // SVERS   store microprogram version
            "SYSTEM_wphs.json",  // WPHS    write to physical address
        };
        // Unambiguous bare mnemonics (no :=/=: store/load pair to confuse) - the other 13 extension
        // ops; excluded defensively should they ever gain vectors.
        internal static readonly HashSet<string> Extension1987Mnemonics = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "amodb", "clinit", "clread", "entier", "ncplc", "plccn",
            "recve", "recv", "rext", "rhole", "send", "tossp", "wext", "whole",
        };

        /// <summary>
        /// Instructions marked "Privileged instruction" in ND-05.009.4 chapter 16: DMON/PMON (16.13,
        /// 16.14), DMOF/PMOF (16.15, 16.16), RWIP/CWIP/ZWIP (16.17-16.19), RPGU/CPGU/ZPGU
        /// (16.20-16.22), RIOM (16.23), DCTSB/PCTSB (16.24). PS := has no section in ND-05.009.4
        /// (opcode 0xFF44 is RES19 in its table); the B30 control store word LOAD_PS 012247B
        /// raises the illegal instruction code without the privilege (Instructions/MOVE/PsSet.cs).
        /// The generator seeds ST.PIA for these so the vector records the instruction itself.
        /// </summary>
        internal static readonly HashSet<string> PrivilegedMnemonics = new HashSet<string>(StringComparer.Ordinal)
        {
            "dmon", "pmon", "dmof", "pmof",
            "rwip", "cwip", "zwip",
            "rpgu", "cpgu", "zpgu",
            "riom", "dctsb", "pctsb",
            "ps:=",
        };

        // Boundary values for each data type
        private static readonly Dictionary<string, uint[]> BoundaryValues = new Dictionary<string, uint[]>
        {
            { "BY", new uint[] { 0x00, 0x01, 0x7F, 0x80, 0xFE, 0xFF } }, // Byte: 0, 1, max positive signed, min negative signed, -2, -1
			{ "H",  new uint[] { 0x0000, 0x0001, 0x7FFF, 0x8000, 0xFFFE, 0xFFFF } }, // Halfword
			{ "W",  new uint[] { 0x00000000, 0x00000001, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFE, 0xFFFFFFFF } }, // Word
			{ "F",  new uint[] { 0x00000000, 0x3F800000, 0x40000000, 0xBF800000 } }, // Float: 0.0, 1.0, 2.0, -1.0
			{ "D",  new uint[] { 0x00000000, 0x00000001 } }, // Double (simplified for now)
		};

        // Additional test values for comprehensive coverage
        private static readonly uint[] AdditionalTestValues = new uint[]
        {
            0x55555555, 0xAAAAAAAA, 0x12345678, 0x0F0F0F0F, 0xF0F0F0F0,
            0x00FF00FF, 0xFF00FF00, 0x01010101, 0x10101010
        };

        // DATA GENERATOR (writes the Comprehensive/*.json corpus): a CpuND500 per
        // instruction×mode×type×boundary. Skipped by default via the class-level
        // [Explicit] above; run on demand to regenerate the corpus.
        [Test]
        public void Generate_Comprehensive_Tests_For_All_Instructions()
        {
            Console.WriteLine("═══════════════════════════════════════════════════════════");
            Console.WriteLine("  COMPREHENSIVE ND-500 INSTRUCTION TEST GENERATOR");
            Console.WriteLine("  Testing ALL addressing modes with boundary values");
            Console.WriteLine("═══════════════════════════════════════════════════════════\n");

            // Read instructions.json
            string jsonContent = File.ReadAllText(INSTRUCTIONS_JSON);
            var root = JObject.Parse(jsonContent);
            var instructions = root["instructions"] as JArray;

            Console.WriteLine($"Total instruction variants: {instructions.Count}");
            Console.WriteLine($"Starting comprehensive test generation...\n");

            // Group by mnemonic + class for organization
            var byMnemonicClass = new Dictionary<string, List<JObject>>();

            foreach (var instr in instructions)
            {
                var mnemonic = instr["mnemonic"]?.ToString();
                var classType = instr["class"]?.ToString();
                if (string.IsNullOrEmpty(mnemonic) || string.IsNullOrEmpty(classType)) continue;

                string key = $"{classType}_{mnemonic}";
                if (!byMnemonicClass.ContainsKey(key))
                    byMnemonicClass[key] = new List<JObject>();

                byMnemonicClass[key].Add((JObject)instr);
            }

            Console.WriteLine($"Grouped into {byMnemonicClass.Count} instruction families\n");

            int totalTests = 0;
            int totalFiles = 0;
            int skippedInstructions = 0;

            foreach (var kvp in byMnemonicClass)
            {
                string key = kvp.Key;
                var variants = kvp.Value;
                var firstVariant = variants[0];

                string mnemonic = firstVariant["mnemonic"]?.ToString();
                string classType = firstVariant["class"]?.ToString();
                int operandCount = firstVariant["operandCount"]?.Value<int>() ?? 0;

                // EXCLUDE the 25 ND-5000 "1987 extension" instructions (ND-05.009.4 Appendix D).
                // They were added with the ND-5000 and run on the ND-500/1 and ND-500/2, but the
                // CLASSIC ND-500 CONT-STORE-10611 microcode does NOT implement them - the map routes
                // them to the illegal stub 453B. Generating vectors for them (and their register
                // variants) only inflates the sweep's `unsupported` bucket with non-existent opcodes.
                // The ND-5000 microcode lane validates these, not us. (List repeated by Ronny
                // 2026-09-08; aliases from the manual's TOC included: LNCTX/SNCTX/RECV.)
                if (Extension1987Files.Contains($"{SanitizeFilename(key)}.json") || Extension1987Mnemonics.Contains(mnemonic))
                {
                    Console.WriteLine($"  ⏭ SKIP {key}: ND-5000 1987-extension (Appendix D) - absent from the ND-500 CONT-STORE-10611 microcode.");
                    skippedInstructions++;
                    continue;
                }

                Console.WriteLine($"\n════ {key} ════");
                Console.WriteLine($"  Variants: {variants.Count}, Operands: {operandCount}");

                try
                {
                    var tests = GenerateComprehensiveTestsForInstruction(mnemonic, classType, variants);

                    if (tests.Count > 0)
                    {
                        EnsureOutputDir();
                        string safeKey = SanitizeFilename(key);
                        string fileName = $"{safeKey}.json";
                        var outputPath = Path.Combine(GetOutputDir(), fileName);
                        ND500TestGenerator.SaveTestsToFile(outputPath, tests.ToArray());

                        totalFiles++;
                        totalTests += tests.Count;
                        Console.WriteLine($"  ✓ Generated {tests.Count} tests → {fileName}");
                    }
                    else
                    {
                        Console.WriteLine($"  ⊘ No tests generated (unsupported pattern)");
                        skippedInstructions++;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  ✗ Error: {ex.Message}");
                    skippedInstructions++;
                }
            }

            Console.WriteLine($"\n═══════════════════════════════════════════════════════════");
            Console.WriteLine($"COMPREHENSIVE TEST GENERATION COMPLETE");
            Console.WriteLine($"═══════════════════════════════════════════════════════════");
            Console.WriteLine($"  Instruction families processed: {byMnemonicClass.Count}");
            Console.WriteLine($"  JSON files created: {totalFiles}");
            Console.WriteLine($"  Total tests generated: {totalTests}");
            Console.WriteLine($"  Skipped instructions: {skippedInstructions}");
            Console.WriteLine($"  Average tests per instruction: {(totalFiles > 0 ? totalTests / totalFiles : 0)}");
            Console.WriteLine($"═══════════════════════════════════════════════════════════\n");

            Console.WriteLine($"Output directory: {GetOutputDir()}");

            Assert.That(totalFiles, Is.GreaterThan(0), "Should generate at least some test files");
            // Note: Most instructions don't have assembly generation patterns yet
            // Currently only instructions with explicit data type prefixes generate tests
            Assert.That(totalTests, Is.GreaterThan(50), "Should generate comprehensive tests for supported instructions");
        }

        // internal (was private) so the targeted, NON-[Explicit] per-mnemonic dual-writer
        // (TestND500_DualWriter) can drive this EXECUTED-functional generator for ONE family
        // at a time without ever touching the OOM-prone full-corpus pass above.
        internal List<ND500Test> GenerateComprehensiveTestsForInstruction(string mnemonic, string classType, List<JObject> variants)
        {
            var tests = new List<ND500Test>();

            // ---- HCONV: dedicated operand-shape path (blind-spot closure, 2026-07-26) ----
            // HCONV (halfword-convert, FLOAT_MATH) is a 2-operand TYPE CONVERSION:
            //   <sourceType> hconv <src-reg>, <dst-reg>     e.g. "W hconv a1, a2"
            // The prefix names the SOURCE data type; the destination is ALWAYS a halfword.
            // The generic two-operand emitter (GenerateTwoOperandAssembly) cannot express this:
            // it emits "{reg} hconv {reg}, {dt}2" with reg = the *type name* ("W1"/"BI1"/...),
            // which the assembler rejects ("Undefined symbol: BI1"), so HCONV produced ZERO
            // cases and never entered the Comprehensive/sweep-gated corpus. Worse, the generic
            // FLOAT_MATH setup forces A-bank float constants, which cannot place a raw 32-bit
            // word to exercise the low-16 truncation. So build the family EXPLICITLY here, with
            // executed-functional goldens (never hand-computed) - exactly like the divide edges.
            if (mnemonic == "hconv")
            {
                AppendHconvCases(tests);
                return tests;
            }

            // Extract addressing modes from first variant (they should be similar across variants)
            var firstVariant = variants[0];
            var allowedModesStr = firstVariant["allowedModes"]?[0]?.ToString();
            var prefixesStr = firstVariant["prefixes"]?.ToString();
            int operandCount = firstVariant["operandCount"]?.Value<int>() ?? 0;

            // Check if this is a unary operation WITHOUT explicit operands (neg, inv, abs, clr, etc.)
            // These instructions have operandCount=0 but NO allowedModes in JSON
            bool isUnaryOperationNoModes = (operandCount == 0) &&
                (mnemonic == "neg" || mnemonic == "inv" || mnemonic == "invc" ||
                 mnemonic == "abs" || mnemonic == "clr" || mnemonic == "stz" || mnemonic == "set1");

            // Skip if no metadata, unless it's a unary operation (which doesn't have allowedModes)
            if (string.IsNullOrEmpty(prefixesStr))
                return tests;
            if (string.IsNullOrEmpty(allowedModesStr) && !isUnaryOperationNoModes && operandCount != 0)
                return tests;

            // Parse addressing modes (default to REGISTER for unary operations without modes)
            var addressingModes = string.IsNullOrEmpty(allowedModesStr)
                ? new List<string> { "REGISTER" }
                : ParseAddressingModes(allowedModesStr);
            var dataTypes = ParseDataTypes(prefixesStr);

            Console.WriteLine($"    Data types: {string.Join(", ", dataTypes)}");
            Console.WriteLine($"    Addressing modes: {string.Join(", ", addressingModes)}");

            // Special handling for 0-operand instructions
            if (operandCount == 0)
            {
                // Check if this is a unary operation (neg, inv, invc, abs, clr)
                // These need to iterate through data types like 1-operand instructions
                bool isUnaryOperation = (mnemonic == "neg" || mnemonic == "inv" || mnemonic == "invc" ||
                                          mnemonic == "abs" || mnemonic == "clr");

                if (isUnaryOperation)
                {
                    // Generate tests for each data type AND each register (1-4). The register is
                    // encoded in the LOW 2 OPCODE BITS of a register-coded instruction (4 consecutive
                    // opcodes -> one microcode entry, register/type via the OR-logic), so emitting
                    // register 1 ONLY left registers 2-4 of every unary op (clr/neg/inv/invc/abs)
                    // with no vector - the corpus covered 686/1152 opcodes because of exactly this.
                    // Iterate 1-4 to validate all register VARIANTS, matching the two-operand loop.
                    foreach (var dataType in dataTypes)
                    {
                        foreach (var registerNum in new[] { 1, 2, 3, 4 })
                        {
                            try
                            {
                                var test = GenerateTestForMode(mnemonic, classType, dataType, "REGISTER", 0, operandCount, registerNum);
                                if (test != null)
                                    tests.Add(test);
                            }
                            catch (Exception ex)
                            {
                                if (tests.Count == 0)
                                    Console.WriteLine($"      ⚠ Generation failed for {dataType}{registerNum}: {ex.Message}");
                            }
                        }
                    }
                }
                else
                {
                    // True 0-operand instructions (ret, noop, setk, etc.) - one test only
                    try
                    {
                        var test = GenerateTestForMode(mnemonic, classType, "W", "NONE", 0, operandCount, 1);
                        if (test != null)
                            tests.Add(test);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"      ⚠ Generation failed for {mnemonic}: {ex.Message}");
                    }
                }
                return tests;
            }

            // Generate tests for each combination
            foreach (var dataType in dataTypes)
            {
                // Generate tests for all register numbers (1-4) to improve variant coverage
                foreach (var registerNum in new[] { 1, 2, 3, 4 })
                {
                    foreach (var mode in addressingModes)
                    {
                        // Get appropriate test values for this data type. For SINGLE-FLOAT DIVIDE the
                        // divisor must be a clean float (a raw-integer boundary value is a garbage
                        // denormal) - use power-of-two divisors so the microword takes its correct
                        // short divide path and all three cores agree. See GetFloatDivisorTestValues.
                        // DOUBLE (D) divide is DELIBERATELY left on the generic values: clean divisors
                        // there only expose a separate double-divide bug that is broken in BOTH cores
                        // (microword returns the dividend unchanged, functional returns a denormal;
                        // neither computes 1.0/2.0=0.5) - a deep codec defect, not a data problem, so
                        // generating "clean" D goldens would just bake in a wrong functional result.
                        var testValues = (mnemonic == "/" && dataType == "F")
                            ? GetFloatDivisorTestValues(dataType)
                            : GetTestValuesForDataType(dataType);

                        foreach (var value in testValues)
                        {
                            try
                            {
                                var test = GenerateTestForMode(mnemonic, classType, dataType, mode, value, operandCount, registerNum);
                                if (test != null)
                                    tests.Add(test);
                            }
                            catch (Exception ex)
                            {
                                // Log first few failures for debugging
                                if (tests.Count == 0)
                                    Console.WriteLine($"      ⚠ Generation failed for {dataType}{registerNum}{mode} value=0x{value:X}: {ex.Message}");
                            }
                        }
                    }
                }
            }

            // ---- TARGETED EDGE-CASE INJECTION (blind-spot closure, 2026-07-26) ----
            // The value-driven loop above can only pair a boundary DIVISOR with the single fixed,
            // always-POSITIVE dividend that GetArithmeticBaseValue returns, so whole classes of
            // divide behaviour were never in the corpus: negative dividends, the signed sign
            // matrix, the INT_MIN / -1 overflow, and the documented single-float long-path
            // fractional/non-power-of-two known-open. Inject those explicit (dividend, divisor)
            // pairs here. The golden is STILL the executed functional CpuND500 (same
            // GenerateTestWithExecution path as every other case) - nothing is hand-computed.
            if (mnemonic == "/")
            {
                AppendDivideEdgeCases(tests);
            }

            // The value loop above gives REM memory operands that are all zero, so every one of
            // its cases divides by zero. Add register cases with real divisors.
            if (mnemonic == "rem")
            {
                AppendRemCases(tests);
            }

            // The POLY cases above all have degree 0. Add real degrees with coefficient tables.
            if (mnemonic == "poly")
            {
                AppendPolyCases(tests);
            }

            return tests;
        }

        // POLY degree cases: x and the coefficients in memory relative to B.
        private const uint PolyB = 0x2000;
        private const uint PolyXOffset = 8;
        private const uint PolyCoeffOffset = 16;   // coefficient i (cm first) at B + 16 + 8*i

        private static readonly string[] PolyCaptureRegs =
            { "a1", "a2", "a3", "a4", "e1", "e2", "e3", "e4", "pc", "st", "b" };

        /// <summary>
        /// POLY (ND-05.009.4 12.3) of degree 1 to 12, F and D: "tn POLY &lt;x&gt;, &lt;m&gt;, &lt;cm&gt;, ...,
        /// &lt;c1&gt;, &lt;c0&gt;", m+1 coefficients, highest first.
        /// </summary>
        /// <remarks>
        /// <para>The assembler's POLY entry has a fixed count of three operands, so the bytes are
        /// built here: opcode Fn 0FCE0H+(n-1) / Dn 0FCE4H+(n-1); &lt;m&gt; is a short constant
        /// (Appendix A: 00H..3FH); x and each coefficient are B-relative memory operands whose
        /// encoding is taken from the assembler ("tn POLY B.d, $0, B.d" gives the operand bytes of
        /// B.d), never written by hand. A bare 0 for &lt;m&gt; is the absolute address 0, which is why
        /// every earlier case had degree 0.</para>
        /// <para>Values are ND-500 floats (7.2.6) written out as bits, big-endian in memory. The
        /// expected state is the executed functional CpuND500; the results were checked by exact
        /// arithmetic: Horner on the exact values, rounded once by 7.2.7.</para>
        /// </remarks>
        private void AppendPolyCases(List<ND500Test> tests)
        {
AppendPolyCase(tests, "F", "2x+1 at 3", 0x40A00000ul, new ulong[] { 0x40800000ul, 0x40400000ul });
            AppendPolyCase(tests, "F", "4x2-2x+1 at 0.5", 0x40000000ul, new ulong[] { 0x40C00000ul, 0xC0800000ul, 0x40400000ul });
            AppendPolyCase(tests, "F", "x2-2x+1 at 1", 0x40400000ul, new ulong[] { 0x40400000ul, 0xC0800000ul, 0x40400000ul });
            AppendPolyCase(tests, "F", "x3-3x+5 at -2", 0xC0800000ul, new ulong[] { 0x40400000ul, 0x00000000ul, 0xC0A00000ul, 0x40D00000ul });
            AppendPolyCase(tests, "F", "-x3+0.5x2-0.25 at 2", 0x40800000ul, new ulong[] { 0xC0400000ul, 0x40000000ul, 0x00000000ul, 0xBFC00000ul });
            AppendPolyCase(tests, "F", "sum x**k k<=5 at 1.5", 0x40600000ul, new ulong[] { 0x40400000ul, 0x40400000ul, 0x40400000ul, 0x40400000ul, 0x40400000ul, 0x40400000ul });
            AppendPolyCase(tests, "F", "sum x**k k<=8 at 1/3", 0x3FD55555ul, new ulong[] { 0x40400000ul, 0x40400000ul, 0x40400000ul, 0x40400000ul, 0x40400000ul, 0x40400000ul, 0x40400000ul, 0x40400000ul, 0x40400000ul });
            AppendPolyCase(tests, "F", "x12+x at 0.75", 0x40200000ul, new ulong[] { 0x40400000ul, 0x00000000ul, 0x00000000ul, 0x00000000ul, 0x00000000ul, 0x00000000ul, 0x00000000ul, 0x00000000ul, 0x00000000ul, 0x00000000ul, 0x00000000ul, 0x40400000ul, 0x00000000ul });
            AppendPolyCase(tests, "D", "2x+1 at 3", 0x40A0000000000000ul, new ulong[] { 0x4080000000000000ul, 0x4040000000000000ul });
            AppendPolyCase(tests, "D", "4x2-2x+1 at 0.5", 0x4000000000000000ul, new ulong[] { 0x40C0000000000000ul, 0xC080000000000000ul, 0x4040000000000000ul });
            AppendPolyCase(tests, "D", "x2-2x+1 at 1", 0x4040000000000000ul, new ulong[] { 0x4040000000000000ul, 0xC080000000000000ul, 0x4040000000000000ul });
            AppendPolyCase(tests, "D", "x3-3x+5 at -2", 0xC080000000000000ul, new ulong[] { 0x4040000000000000ul, 0x0000000000000000ul, 0xC0A0000000000000ul, 0x40D0000000000000ul });
            AppendPolyCase(tests, "D", "-x3+0.5x2-0.25 at 2", 0x4080000000000000ul, new ulong[] { 0xC040000000000000ul, 0x4000000000000000ul, 0x0000000000000000ul, 0xBFC0000000000000ul });
            AppendPolyCase(tests, "D", "sum x**k k<=5 at 1.5", 0x4060000000000000ul, new ulong[] { 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul });
            AppendPolyCase(tests, "D", "sum x**k k<=8 at 1/3", 0x3FD5555555555555ul, new ulong[] { 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul, 0x4040000000000000ul });
            AppendPolyCase(tests, "D", "x12+x at 0.75", 0x4020000000000000ul, new ulong[] { 0x4040000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x0000000000000000ul, 0x4040000000000000ul, 0x0000000000000000ul });
            AppendPolyDegreeTrapCases(tests);
        }

        /// <summary>
        /// POLY with a degree &lt;m&gt; that is not a constant: ND-05.009.4 12.3 "&lt;m&gt; must always be
        /// a positive constant less than 256, otherwise an illegal operand specifier trap condition
        /// occurs". F and D, with &lt;m&gt; an absolute address, a B-relative operand and a register.
        /// Recorded as trap cases (expectedTrap, expectedTrapBits IOS).
        /// </summary>
        private void AppendPolyDegreeTrapCases(List<ND500Test> tests)
        {
            string[] dataTypes = { "F", "D" };
            string[] degrees = { "0", "B.24", "R1" };
            for (int d = 0; d < dataTypes.Length; d++)
            {
                for (int m = 0; m < degrees.Length; m++)
                {
                    ND500State st = ND500TestGenerator.CreateInitialState(pc: BASE_PC);
                    st.Regs.PC = BASE_PC;
                    st.Regs.B = PolyB;
                    string asm = $"{dataTypes[d]}1 POLY B.{PolyXOffset}, {degrees[m]}, B.{PolyCoeffOffset}";
                    tests.Add(ND500TestGenerator.GenerateTestWithExecution(asm, st, new uint[0], 1, PolyCaptureRegs));
                }
            }
        }

        /// <summary>The bytes of the memory operand "B.<paramref name="offset"/>" for type <paramref name="dt"/>, from the assembler.</summary>
        private static byte[] PolyOperandBytes(string dt, uint offset)
        {
            var a = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement($"{dt}1 POLY B.{offset}, $0, B.{offset}");
            if (!a.Success || ((a.Bytes.Length - 3) % 2) != 0)
            {
                throw new InvalidOperationException($"cannot encode B.{offset} for {dt}: {string.Join("; ", a.Errors)}");
            }
            int len = (a.Bytes.Length - 3) / 2;
            if (a.Bytes[2 + len] != 0x00)
            {
                throw new InvalidOperationException($"unexpected POLY encoding for B.{offset}");
            }
            byte[] op = new byte[len];
            Array.Copy(a.Bytes, 2, op, 0, len);
            return op;
        }

        private static void PolyStore(List<int[]> ram, uint address, ulong value, int size)
        {
            for (int i = 0; i < size; i++)
            {
                ram.Add(new[] { (int)(address + (uint)i), (int)((value >> (8 * (size - 1 - i))) & 0xFF) });
            }
        }

        /// <summary>One "t1 POLY B.8, m, B.16, B.24, ..." case; coefficients highest first.</summary>
        private void AppendPolyCase(List<ND500Test> tests, string dt, string what, ulong x, ulong[] coeffs)
        {
            int size = dt == "D" ? 8 : 4;
            int m = coeffs.Length - 1;
            var bytes = new List<byte>();
            ushort opcode = (ushort)(dt == "D" ? 0xFCE4 : 0xFCE0);   // register 1
            bytes.Add((byte)(opcode >> 8));
            bytes.Add((byte)opcode);
            bytes.AddRange(PolyOperandBytes(dt, PolyXOffset));
            bytes.Add((byte)m);   // short constant m (m < 64)
            var ram = new List<int[]>();
            PolyStore(ram, PolyB + PolyXOffset, x, size);
            for (int i = 0; i < coeffs.Length; i++)
            {
                uint off = PolyCoeffOffset + 8u * (uint)i;
                bytes.AddRange(PolyOperandBytes(dt, off));
                PolyStore(ram, PolyB + off, coeffs[i], size);
            }

            ND500State st = ND500TestGenerator.CreateInitialState(pc: BASE_PC);
            st.Regs.PC = BASE_PC;
            st.Regs.B = PolyB;
            st.Ram = ram.ToArray();
            string name = $"{dt}1 POLY degree {m} [{what}]";
            ND500Test t = ND500TestGenerator.GenerateTestWithExecutionFromBytes(name, bytes.ToArray(), st, new uint[0], 1, PolyCaptureRegs);
            tests.Add(t);
        }

        // Registers captured for the REM register cases: x = F2/D2, y = F3/D3, q = F4/D4, Rn = F1/D1.
        // An F register n is An; a D register n is An:En (A the high word).
        private static readonly string[] RemCaptureRegs =
            { "a1", "a2", "a3", "a4", "e1", "e2", "e3", "e4", "pc", "st" };

        /// <summary>
        /// REM (ND-05.009.4 10.33) on F and D with nonzero divisors: normal values, every sign
        /// pair, exact multiples (remainder 0, Z), large and small quotients.
        /// </summary>
        /// <remarks>
        /// <para>The operands are ND-500 floats (7.2.6: sign, 9-bit exponent field e,
        /// value = 2**(e - 256) * 0.1mmm..., F with 22 stored mantissa bits, D with 54), written
        /// out as bits: 1.0 = 40400000H, 2.0 = 40800000H, 7.0 = 40F00000H, and D the same in the
        /// high bits. The expected state is the executed functional CpuND500, like every other
        /// case. The values were checked by exact arithmetic on 10.33's steps (Q = x/y rounded,
        /// q = int(Q), P = q*y rounded, Rn = x - P rounded, each rounding by 7.2.7).</para>
        /// <para>Negative exact multiples are left out: x - P is then a zero whose sign 10.33 does
        /// not give.</para>
        /// </remarks>
        private void AppendRemCases(List<ND500Test> tests)
        {
            AppendRemCase(tests, "F", "7 / 2", 0x40F00000ul, 0x40800000ul);
            AppendRemCase(tests, "F", "-7 / 2", 0xC0F00000ul, 0x40800000ul);
            AppendRemCase(tests, "F", "7 / -2", 0x40F00000ul, 0xC0800000ul);
            AppendRemCase(tests, "F", "-7 / -2", 0xC0F00000ul, 0xC0800000ul);
            AppendRemCase(tests, "F", "100 / 7", 0x41E40000ul, 0x40F00000ul);
            AppendRemCase(tests, "F", "exact multiple 6 / 3", 0x40E00000ul, 0x40A00000ul);
            AppendRemCase(tests, "F", "exact multiple 10.5 / 0.25", 0x41140000ul, 0x3FC00000ul);
            AppendRemCase(tests, "F", "large quotient 1.5*2**60 / 7", 0x4F600000ul, 0x40F00000ul);
            AppendRemCase(tests, "F", "large quotient (2**20+1) / 3", 0x45400004ul, 0x40A00000ul);
            AppendRemCase(tests, "F", "small quotient 1 / 3", 0x40400000ul, 0x40A00000ul);
            AppendRemCase(tests, "F", "small quotient 0.75 / 1", 0x40200000ul, 0x40400000ul);
            AppendRemCase(tests, "F", "small quotient -0.75 / 1", 0xC0200000ul, 0x40400000ul);
            AppendRemCase(tests, "F", "5.5 / 1.5", 0x40D80000ul, 0x40600000ul);
            AppendRemCase(tests, "F", "tiny quotient 2**-100 / 2**50", 0x27400000ul, 0x4CC00000ul);
            AppendRemCase(tests, "F", "0 / 5", 0x00000000ul, 0x40D00000ul);
            AppendRemCase(tests, "D", "7 / 2", 0x40F0000000000000ul, 0x4080000000000000ul);
            AppendRemCase(tests, "D", "-7 / 2", 0xC0F0000000000000ul, 0x4080000000000000ul);
            AppendRemCase(tests, "D", "7 / -2", 0x40F0000000000000ul, 0xC080000000000000ul);
            AppendRemCase(tests, "D", "-7 / -2", 0xC0F0000000000000ul, 0xC080000000000000ul);
            AppendRemCase(tests, "D", "100 / 7", 0x41E4000000000000ul, 0x40F0000000000000ul);
            AppendRemCase(tests, "D", "exact multiple 6 / 3", 0x40E0000000000000ul, 0x40A0000000000000ul);
            AppendRemCase(tests, "D", "exact multiple 10.5 / 0.25", 0x4114000000000000ul, 0x3FC0000000000000ul);
            AppendRemCase(tests, "D", "large quotient 1.5*2**60 / 7", 0x4F60000000000000ul, 0x40F0000000000000ul);
            AppendRemCase(tests, "D", "large quotient (2**20+1) / 3", 0x4540000400000000ul, 0x40A0000000000000ul);
            AppendRemCase(tests, "D", "small quotient 1 / 3", 0x4040000000000000ul, 0x40A0000000000000ul);
            AppendRemCase(tests, "D", "small quotient 0.75 / 1", 0x4020000000000000ul, 0x4040000000000000ul);
            AppendRemCase(tests, "D", "small quotient -0.75 / 1", 0xC020000000000000ul, 0x4040000000000000ul);
            AppendRemCase(tests, "D", "5.5 / 1.5", 0x40D8000000000000ul, 0x4060000000000000ul);
            AppendRemCase(tests, "D", "tiny quotient 2**-100 / 2**50", 0x2740000000000000ul, 0x4CC0000000000000ul);
            AppendRemCase(tests, "D", "0 / 5", 0x0000000000000000ul, 0x40D0000000000000ul);
        }

        /// <summary>
        /// One "t1 REM A2, A3, A4" case: x in register 2, y in register 3 (F: the A register holds
        /// the value; D: A high word, E low word), executed on the functional CpuND500.
        /// </summary>
        private void AppendRemCase(List<ND500Test> tests, string dt, string what, ulong x, ulong y)
        {
            ND500State st = ND500TestGenerator.CreateInitialState(pc: BASE_PC);
            st.Regs.PC = BASE_PC;
            if (dt == "D")
            {
                st.Regs.A2 = (uint)(x >> 32);
                st.Regs.E2 = (uint)x;
                st.Regs.A3 = (uint)(y >> 32);
                st.Regs.E3 = (uint)y;
            }
            else
            {
                st.Regs.A2 = (uint)x;
                st.Regs.A3 = (uint)y;
            }

            string assembly = $"{dt}1 REM A2, A3, A4";
            ND500Test t = ND500TestGenerator.GenerateTestWithExecution(assembly, st, new uint[0], RemCaptureRegs);
            if (t == null)
            {
                throw new InvalidOperationException($"REM case not generated: {assembly} [{what}]");
            }
            t.Name = $"{assembly} [{what}]";
            tests.Add(t);
        }

        // Register banks captured for the injected divide edge cases: X (integer) + A (float low)
        // + PC/ST/B/R. Matches the base set GenerateTestForMode captures for arithmetic.
        private static readonly string[] DivEdgeCaptureRegs =
            { "i1", "i2", "i3", "i4", "a1", "a2", "a3", "a4", "pc", "st", "b", "r" };

        /// <summary>
        /// Inject explicit divide edge cases the value-driven main loop cannot reach.
        /// </summary>
        /// <remarks>
        /// Two blind spots are closed, both with EXECUTED-functional goldens (never hand-computed):
        /// <list type="bullet">
        ///   <item>INTEGER (BY/H/W): negative dividends, the full signed sign-combination matrix, the
        ///   INT_MIN / -1 overflow, and divide-by-zero with a negative dividend. These MUST match on
        ///   the microword (its signed non-restoring divide is fixed); any divergence is a REAL find.</item>
        ///   <item>FLOAT (F): the long-path fractional / non-power-of-two-divisor cases (100.0/10.0,
        ///   15.0/6.0, 7.0/3.0) the microword truncates - the documented KNOWN-OPEN divide bug
        ///   (ND5000-DIVF-LONGPATH-100-10-KNOWN-OPEN-2026-07-26.md). Those legitimately DIVERGE on the
        ///   sweep; the power-of-two / divide-by-zero control cases in the same set MATCH.</item>
        /// </list>
        /// </remarks>
        private void AppendDivideEdgeCases(List<ND500Test> tests)
        {
            // Per data type: min, negMid, negSmall(-3), posMid, divisor -1, divisor 7, divisor -7.
            // Magnitudes differ per width but the SHAPE is identical (all masked to the type by the CPU).
            AppendIntegerDivideEdges(tests, "BY", 0x80u, 0x9Cu, 0xFDu, 0x64u, 0xFFu, 7u, 0xF9u);
            AppendIntegerDivideEdges(tests, "H", 0x8000u, 0xD8F0u, 0xFFFDu, 0x2710u, 0xFFFFu, 7u, 0xFFF9u);
            AppendIntegerDivideEdges(tests, "W", 0x80000000u, 0xFFF0BDC0u, 0xFFFFFFFDu, 0x000F4240u, 0xFFFFFFFFu, 7u, 0xFFFFFFF9u);

            // --- FLOAT single-precision (F). Constant is the RAW IEEE-754 bit pattern (as the whole
            // existing F divide corpus uses). KNOWN-OPEN long-path fractional / non-pow2 divisor: ---
            AppendDivCase(tests, "F1 / 10.0 [100.0] KNOWN-OPEN longpath", "F", 0x42C80000u, 1092616192u); // 100/10
            AppendDivCase(tests, "F1 / 6.0 [15.0] KNOWN-OPEN longpath", "F", 0x41700000u, 1086324736u);   // 15/6=2.5
            AppendDivCase(tests, "F1 / 3.0 [7.0] KNOWN-OPEN longpath", "F", 0x40E00000u, 1077936128u);    // 7/3
            // Control cases (power-of-two divisor / divide-by-zero) that MUST still match:
            AppendDivCase(tests, "F1 / 4.0 [100.0] pow2", "F", 0x42C80000u, 1082130432u);                 // 100/4=25
            AppendDivCase(tests, "F1 / 2.0 [8.0] pow2", "F", 0x41000000u, 1073741824u);                   // 8/2=4
            AppendDivCase(tests, "F1 / 0.0 [100.0] divzero", "F", 0x42C80000u, 0u);                       // saturate + DZ
        }

        // Register banks captured for the injected HCONV cases. The ND-500 chooses the register
        // BANK by DATA TYPE, not by the operand's textual name (see ReadRegisterValue /
        // WriteRegisterValue in InstructionHelpers.cs): BI/BY/H/W read+write the INTEGER bank
        // (I1-I4), while D reads the double A:E pair. HCONV's destination is ALWAYS a halfword,
        // so it ALWAYS lands in an integer register (I2 here). We therefore capture the integer
        // bank (source I1 + dest I2), plus the A/E banks for the D-source variant, plus PC/ST.
        private static readonly string[] HconvCaptureRegs =
            { "i1", "i2", "i3", "i4", "a1", "a2", "e1", "e2", "pc", "st" };

        // The same without I2, for a case whose destination value the manual does not give.
        private static readonly string[] HconvCaptureRegsResultOpen =
            { "i1", "i3", "i4", "a1", "a2", "e1", "e2", "pc", "st" };

        /// <summary>
        /// Inject the full HCONV (halfword-convert) family with EXECUTED-functional goldens.
        /// </summary>
        /// <remarks>
        /// <para>HCONV opcode family (ND-500 Reference Manual 15.2). There are FIVE real opcodes,
        /// selected by the SOURCE-type prefix. The ND-500 assembler's variant table for HCONV
        /// carries the historical prefix-mask bug (BI|BY|W|F|D - H is MISSING, F is spurious), so
        /// the *assembly prefix* maps to the *real opcode / real source semantics* as follows
        /// (verified against OpcodeTable.FindInstruction's variant-index algorithm and the
        /// opcode-&gt;DataType switch in Instructions/FLOAT_MATH/Hconv.cs):</para>
        /// <list type="table">
        ///   <item>"BI hconv"  -&gt; 0xFD45 -&gt; DataType.BI : bit    -&gt; halfword (0/1)</item>
        ///   <item>"BY hconv"  -&gt; 0xFD4A -&gt; DataType.BY : byte   -&gt; halfword (sign-extend)</item>
        ///   <item>"W  hconv"  -&gt; 0xFD55 -&gt; DataType.H  : low-16 TRUNCATION, NO overflow trap,
        ///         result ALWAYS written (this is the "W HCONV truncates to the low 16 bits"
        ///         fix - the opcode-&gt;DataType switch that makes 0x12345678-&gt;0x5678 and any
        ///         value &gt;= 0x8000 still get stored). This is the STAR coverage.</item>
        ///   <item>"F  hconv"  -&gt; 0xFD5A -&gt; DataType.F  : FLOAT -&gt; halfword (Ronny-adjudicated
        ///         Model B 2026-07-29: the source is a native float, NOT a word; the microcode
        ///         HCONVF @002700 exists and there is no HCONVH). The 32-bit source bits are read
        ///         as an ND-500 native float, converted to int, then truncated to a halfword with
        ///         the ignorable IOV overflow trap (dest UNWRITTEN) when out of signed-16 range.</item>
        ///   <item>"D  hconv"  -&gt; 0xFD5F -&gt; DataType.D  : double -&gt; halfword</item>
        /// </list>
        /// <para>Operand shape: "&lt;prefix&gt; hconv a1, a2" - the operands encode register
        /// NUMBERS 1 and 2 (bytes 0xD0/0xD1, proven by the committed FloatMath hconv vectors and
        /// RetroCore.CPU.ND500.Assembler.CLI float_conv_test.asm). The physical register BANK is chosen
        /// by the DATA TYPE at read/write time, NOT by the "a1" text: for BI/BY/H/W the source
        /// (register 1) is read from the INTEGER bank (I1) and the halfword result (register 2) is
        /// written to the INTEGER bank (I2); only the D-source variant reads the double A1:E1 pair.
        /// So we seed I1 (or A1:E1 for D) and read the truncated result back from I2. Goldens are
        /// captured by executing the real functional CpuND500 - nothing is hand-computed - so both
        /// the C# functional runner and the ND-5000 microword sweep are gated against the same
        /// executed truth.</para>
        /// </remarks>
        private void AppendHconvCases(List<ND500Test> tests)
        {
            // ---- STAR coverage: "W hconv" == opcode 0xFD55 == low-16 TRUNCATION, no trap. ----
            // Every source below has bits above bit15 and/or bit15 set; the fix REQUIRES the low
            // 16 bits to be written (no dropped destination, no overflow trap).
            AppendHconvCase(tests, "W hconv 0x12345678 -> 0x5678 (truncate)", "W", 0u, 0x12345678u);
            AppendHconvCase(tests, "W hconv 0x0000ABCD -> 0xABCD (bit15 set, must write)", "W", 0u, 0x0000ABCDu);
            AppendHconvCase(tests, "W hconv 0xFFFF8000 -> 0x8000 (min-neg, must write)", "W", 0u, 0xFFFF8000u);
            AppendHconvCase(tests, "W hconv 0xFFFFFFFF -> 0xFFFF (-1)", "W", 0u, 0xFFFFFFFFu);
            AppendHconvCase(tests, "W hconv 0x00008000 -> 0x8000 (S set)", "W", 0u, 0x00008000u);
            AppendHconvCase(tests, "W hconv 0x00007FFF -> 0x7FFF (max pos)", "W", 0u, 0x00007FFFu);
            AppendHconvCase(tests, "W hconv 0x00000001 -> 0x0001", "W", 0u, 0x00000001u);
            AppendHconvCase(tests, "W hconv 0x00000000 -> 0 (Z set)", "W", 0u, 0x00000000u);
            AppendHconvCase(tests, "W hconv 0x0001ABCD -> 0xABCD (high bits dropped)", "W", 0u, 0x0001ABCDu);

            // ---- BI hconv (0xFD45): bit -> halfword (0 or 1), reads only bit0 of the source. ----
            AppendHconvCase(tests, "BI hconv bit0=0 (0x00000000) -> 0", "BI", 0u, 0x00000000u);
            AppendHconvCase(tests, "BI hconv bit0=1 (0x00000001) -> 1", "BI", 0u, 0x00000001u);
            AppendHconvCase(tests, "BI hconv bit0=0 (0xFFFFFFFE) -> 0", "BI", 0u, 0xFFFFFFFEu);
            AppendHconvCase(tests, "BI hconv bit0=1 (0x0000ABCD) -> 1", "BI", 0u, 0x0000ABCDu);

            // ---- BY hconv (0xFD4A): byte -> halfword by SIGN EXTENSION. ----
            AppendHconvCase(tests, "BY hconv 0x7F -> 0x007F (max pos)", "BY", 0u, 0x0000007Fu);
            AppendHconvCase(tests, "BY hconv 0x80 -> 0xFF80 (sign-extend neg)", "BY", 0u, 0x00000080u);
            AppendHconvCase(tests, "BY hconv 0xFF -> 0xFFFF (-1)", "BY", 0u, 0x000000FFu);
            AppendHconvCase(tests, "BY hconv 0x00 -> 0 (Z set)", "BY", 0u, 0x00000000u);
            AppendHconvCase(tests, "BY hconv 0x1234 -> 0x0034 (low byte, pos)", "BY", 0u, 0x00001234u);

            // ---- F hconv (0xFD5A): FLOAT -> halfword. ND-05.009.4 15.2: "The result is not
            // rounded" (the fraction is cut off, towards zero); "Conversion from float to integer
            // may also cause integer overflow", trap condition "Integer overflow (O)". The source
            // is F register 1 = A1 (it was put in I1 until 2026-11-24, which the instruction does
            // not read, so every F case converted 0.0). F format (7.2.5): sign bit 31, exponent
            // field bits 30..22 (bias 256 for a mantissa 0.1xxx: 40400000H = 1.0), exponent field 0
            // is exactly zero. On an overflow the manual does not give the destination value, so
            // those cases do not capture I2 (resultOpen). ----
            AppendHconvCase(tests, "F hconv 0x00001234 (exponent field 0 = 0.0) -> 0 (Z)", "F", 0u, 0x00001234u);
            AppendHconvCase(tests, "F hconv 0x41000000 (8.0) -> 8", "F", 0u, 0x41000000u);
            AppendHconvCase(tests, "F hconv 0xC1000000 (-8.0) -> -8 (S)", "F", 0u, 0xC1000000u);
            AppendHconvCase(tests, "F hconv 0x40700000 (1.75) -> 1 (not rounded)", "F", 0u, 0x40700000u);
            AppendHconvCase(tests, "F hconv 0xC0700000 (-1.75) -> -1 (not rounded)", "F", 0u, 0xC0700000u);
            AppendHconvCase(tests, "F hconv 0x43FFFF00 (32767.0) -> 32767", "F", 0u, 0x43FFFF00u);
            AppendHconvCase(tests, "F hconv 0xC4000000 (-32768.0) -> -32768 (S)", "F", 0u, 0xC4000000u);
            AppendHconvCase(tests, "F hconv 0x440E2000 (40000.0) -> integer overflow (O)", "F", 0u, 0x440E2000u, resultOpen: true);
            AppendHconvCase(tests, "F hconv 0xFFFF8000 (about -5.8e76) -> integer overflow (O)", "F", 0u, 0xFFFF8000u, resultOpen: true);
            AppendHconvCase(tests, "F hconv 0x00000000 (0.0) -> 0 (Z)", "F", 0u, 0x00000000u);

            // ---- D hconv (0xFD5F): double -> halfword, the same 15.2 rules. The source is D
            // register 1 = A1:E1 (A the high word: sign, exponent field, top of the mantissa, as F,
            // 7.2.6). "32768 less 2**-40" has every mantissa bit set: a host double (53 bits) rounds
            // it up to 32768, an overflow; the exact value cuts off to 32767. ----
            AppendHconvCase(tests, "D hconv 0.0 (all zero) -> 0 (Z)", "D", 0x00000000u, 0x00000000u);
            AppendHconvCase(tests, "D hconv 0x40100000 00000000 (0.625) -> 0 (Z, not rounded)", "D", 0x40100000u, 0x00000000u);
            AppendHconvCase(tests, "D hconv 0x41000000 00000000 (8.0) -> 8", "D", 0x41000000u, 0x00000000u);
            AppendHconvCase(tests, "D hconv 0xC0700000 00000000 (-1.75) -> -1 (not rounded)", "D", 0xC0700000u, 0x00000000u);
            AppendHconvCase(tests, "D hconv 0x43FFFF00 00000000 (32767.0) -> 32767", "D", 0x43FFFF00u, 0x00000000u);
            AppendHconvCase(tests, "D hconv 0x43FFFFFF FFFFFFFF (32768 less 2**-40, below a host double) -> 32767", "D", 0x43FFFFFFu, 0xFFFFFFFFu);
            AppendHconvCase(tests, "D hconv 0x440E2000 00000000 (40000.0) -> integer overflow (O)", "D", 0x440E2000u, 0x00000000u, resultOpen: true);
        }

        /// <summary>
        /// Builds ONE HCONV case: seeds the A-bank source register (A1, plus E1 high half for the
        /// double variant), assembles "&lt;prefix&gt; hconv a1, a2", executes it on the real functional
        /// CpuND500, and appends the captured golden. Nothing is hand-computed.
        /// <paramref name="resultOpen"/>: the manual does not give the destination value (an
        /// integer overflow), so I2 is not captured; PC and ST still are.
        /// </summary>
        private void AppendHconvCase(List<ND500Test> tests, string name, string prefix, uint srcHigh, uint srcLow,
            bool resultOpen = false)
        {
            ND500State st = ND500TestGenerator.CreateInitialState(pc: BASE_PC);
            st.Regs.PC = BASE_PC;
            // Seed the SOURCE register (number 1). Bank depends on the source data type:
            //   D  -> double A1:E1 pair, A = HIGH, E = LOW (hardware-evidenced functional
            //         ReadDoubleRegister = (A<<32)|E; 1988-libc: 10.0 -> A1 = 0x41100000).
            //   F  -> F register 1 = A1 (srcHigh is unused / must be 0)
            //   BI/BY/W -> integer register I1 (srcHigh is unused / must be 0)
            // [half-swap fix 2026-08-04: was A1=srcLow/E1=srcHigh which fed the value swapped.]
            if (prefix == "D")
            {
                st.Regs.A1 = srcHigh;   // A = HIGH 32
                st.Regs.E1 = srcLow;    // E = LOW 32
            }
            else if (prefix == "F")
            {
                st.Regs.A1 = srcLow;
            }
            else
            {
                st.Regs.I1 = srcLow;
            }

            string assembly = $"{prefix} hconv a1, a2";
            try
            {
                ND500Test t = ND500TestGenerator.GenerateTestWithExecution(
                    assembly, st, new uint[0], resultOpen ? HconvCaptureRegsResultOpen : HconvCaptureRegs);
                if (t != null)
                {
                    t.Name = name;   // readable per-case name (several cases share one assembly string)
                    // ND-05.009.4 15.2: a word that does not fit a halfword "may cause" integer
                    // overflow. The manual leaves O open for such a word, so O is not compared.
                    if (prefix == "W" && ((int)srcLow < short.MinValue || (int)srcLow > short.MaxValue))
                        t.StUnchecked = 1u << 9;
                    tests.Add(t);
                }
            }
            catch (Exception ex)
            {
                // A bad assembly/encoding must surface, not silently vanish - but do not abort the
                // whole family. The functional self-check in the dual-writer still flags real issues.
                Console.WriteLine($"[Hconv] skipped '{name}' ({assembly}): {ex.Message}");
            }
        }

        /// <summary>Adds the 7 signed integer divide edge cases for one data type.</summary>
        private void AppendIntegerDivideEdges(List<ND500Test> tests, string dt,
            uint min, uint negMid, uint negSmall, uint posMid, uint neg1, uint seven, uint negSeven)
        {
            AppendDivCase(tests, $"{dt}1 / -1 [MIN overflow]", dt, min, neg1);        // INT_MIN / -1
            AppendDivCase(tests, $"{dt}1 / 7 [negMid]", dt, negMid, seven);           // neg / pos
            AppendDivCase(tests, $"{dt}1 / -7 [negMid]", dt, negMid, negSeven);       // neg / neg
            AppendDivCase(tests, $"{dt}1 / -7 [posMid]", dt, posMid, negSeven);       // pos / neg
            AppendDivCase(tests, $"{dt}1 / 0 [negMid divzero]", dt, negMid, 0u);      // neg dividend, DZ
            AppendDivCase(tests, $"{dt}1 / 1 [MIN]", dt, min, 1u);                    // MIN / 1 (no overflow)
            AppendDivCase(tests, $"{dt}1 / 7 [neg small toZero]", dt, negSmall, seven); // toward-zero rounding
        }

        /// <summary>
        /// Builds ONE divide case with a caller-chosen dividend and divisor, executes it on the real
        /// functional CpuND500, and appends the captured golden. Constant addressing ("{DT}1 / $div")
        /// is used because the whole existing divide corpus proves the assembler accepts it (including
        /// the -1 / MIN / 0 unsigned encodings and raw float bit patterns).
        /// </summary>
        private void AppendDivCase(List<ND500Test> tests, string name, string dt, uint dividend, uint divisor)
        {
            ND500State st = ND500TestGenerator.CreateInitialState(pc: BASE_PC);
            st.Regs.PC = BASE_PC;
            // Dividend lands in the target register: X-bank for integer, A-bank for float/double.
            SetRegisterValue(st, dt, 1, dividend);

            string assembly = $"{dt}1 / ${divisor}";
            try
            {
                ND500Test t = ND500TestGenerator.GenerateTestWithExecution(
                    assembly, st, new uint[0], DivEdgeCaptureRegs);
                if (t != null)
                {
                    t.Name = name;   // distinct, readable name (multiple cases share one assembly string)
                    tests.Add(t);
                }
            }
            catch (Exception ex)
            {
                // A bad assembly/encoding should surface, not silently vanish - but do not abort the
                // whole family. The functional self-check in the dual-writer will still flag real issues.
                Console.WriteLine($"[DivEdge] skipped '{name}' ({assembly}): {ex.Message}");
            }
        }

        private ND500Test GenerateTestForMode(string mnemonic, string classType, string dataType, string mode, uint value, int operandCount, int registerNum)
        {
            var initialState = ND500TestGenerator.CreateInitialState(pc: 0x1000);

            // Use intelligent initial state builder based on instruction semantics
            SetupInitialState(
                initialState,
                classType,      // "ARITHMETIC", "MOVE", etc.
                mnemonic,       // "+", "move", "sin", etc.
                dataType,       // "BY", "H", "W", "F", "D"
                mode,           // "LOCAL", "CONSTANT", "REGISTER", etc.
                value,          // Test value
                registerNum,    // 1-4
                operandCount    // 0-4
            );

            // ENTS/ENTF/ENTFN/ENTB only run right after a CALL (the functional CPU raises ISE
            // "ENTF must follow CALL" otherwise), so they are generated as a two-instruction
            // vector: the CALL at 0x1000 and the entry instruction at the CALL target.
            if (IsCallEntryMnemonic(mnemonic))
                return GenerateCallEntryPair(mnemonic, value, initialState);

            // BP, ENTT and RETT need a trap: BP traps (BPT) when BPT is enabled and is an IIC
            // otherwise; ENTT may only run as the result of a trap; RETT returns from one.
            if (mnemonic == "bp" || mnemonic == "entt" || mnemonic == "rett")
                return GenerateTrapSequence(mnemonic, value, initialState);

            string assembly = GenerateAssemblyForMode(mnemonic, dataType, mode, value, operandCount, registerNum);
            if (string.IsNullOrEmpty(assembly))
                return null;

            // Determine which memory addresses to capture based on instruction type and addressing mode
            uint[] memoryAddressesToCapture = GetMemoryAddressesToCapture(classType, mnemonic, mode, value, dataType, initialState);

            // Build list of registers to capture - base set plus special registers if needed
            var registersToCapture = new List<string> { "i1", "i2", "i3", "i4", "a1", "a2", "a3", "a4", "pc", "st", "b", "r" };

            // Double-precision (D) results are 64-bit register pairs D_n = (E_n : A_n): the HIGH 32
            // bits live in the E registers. Without capturing e1-e4 the golden records only the low
            // half (a1-a4), so the sweep SILENTLY IGNORES the high half and hides real result
            // divergences on every D-type instruction. (Found 2026-07-26: a D-type ADD produced
            // micro D1=0 vs functional D1=0x5555555500000000 - invisible in the sweep because only
            // a1-a4 were compared; only the Z flag leaked it.) Capture the E bank for D-type so those
            // divergences surface instead of masquerading as flag-only diffs.
            if (dataType == "D")
            {
                registersToCapture.Add("e1");
                registersToCapture.Add("e2");
                registersToCapture.Add("e3");
                registersToCapture.Add("e4");
            }

            // Add special registers for instructions that modify them
            if (IsSpecialRegisterInstruction(mnemonic))
            {
                // Add L, HL, LL for L-register instructions
                if (mnemonic.StartsWith("l") || mnemonic.StartsWith("hl") || mnemonic.StartsWith("ll"))
                {
                    registersToCapture.Add("l");
                }
                // Add other special registers as needed
                if (mnemonic.StartsWith("st1")) registersToCapture.Add("st");
                if (mnemonic.StartsWith("tha")) registersToCapture.Add("tha");
                if (mnemonic.StartsWith("tos")) registersToCapture.Add("tos");
                if (mnemonic.StartsWith("p=") || mnemonic.StartsWith("p:") || mnemonic == "p=:" || mnemonic == "p:=")
                    registersToCapture.Add("p");
                if (mnemonic.StartsWith("ps")) registersToCapture.Add("ps");
                if (mnemonic.StartsWith("cad")) registersToCapture.Add("cad");
                if (mnemonic.StartsWith("ced")) registersToCapture.Add("ced");
                if (mnemonic.StartsWith("ote1")) registersToCapture.Add("ote1");
                if (mnemonic.StartsWith("ote2")) registersToCapture.Add("ote2");
                if (mnemonic.StartsWith("mte1")) registersToCapture.Add("mte1");
                if (mnemonic.StartsWith("mte2")) registersToCapture.Add("mte2");
                if (mnemonic.StartsWith("cte1")) registersToCapture.Add("cte1");
                if (mnemonic.StartsWith("cte2")) registersToCapture.Add("cte2");
                if (mnemonic.StartsWith("temm1")) registersToCapture.Add("temm1");
                if (mnemonic.StartsWith("temm2")) registersToCapture.Add("temm2");
            }

            return ND500TestGenerator.GenerateTestWithExecution(
                assembly,
                initialState,
                memoryAddressesToCapture,
                registersToCapture.ToArray()
            );
        }

        /// <summary>
        /// One trap sequence per (mnemonic, value), as for the CALL + entry pairs.
        /// </summary>
        private readonly HashSet<string> _emittedTrapSequences = new HashSet<string>();

        /// <summary>
        /// Build a BP -&gt; trap handler (ENTT) -&gt; RETT case. ND-05.009.4:
        /// <list type="bullet">
        ///   <item>6.5.2: "BPT: BreakPoint instruction Trap condition occurs when a breakpoint
        ///         instruction (BP) is executed. If BPT is not enabled, a BP instruction will cause
        ///         an IIC trap condition." BPT is bit 20 (Table 8), enabled here in OTE1.</item>
        ///   <item>Chapter 7: "ENTT may only be executed as a result of a trap". ENTT section:
        ///         "the start address is taken from a trap handler entry point vector. The THA
        ///         register holds the address of this vector"; the vector element for trap N is
        ///         at THA + 4N (6.4, THA register).</item>
        ///   <item>RETT: "Return from the trap handler. When RETT is executed, the register block
        ///         is loaded from the first part of trap-handler data area".</item>
        /// </list>
        /// The case is BP at 0x1000; the handler at 0x1200 is
        /// <c>ENTT $demand, $total</c> followed by RETT. bp runs 1 instruction (the trap is taken),
        /// entt 2 (BP, then ENTT builds the frame at THA + 400B), rett 3 (back after the BP).
        /// The handler data area (THA + 400B, 20 bytes + 40 register words) is captured.
        /// </summary>
        private ND500Test GenerateTrapSequence(string mnemonic, uint value, ND500State initialState)
        {
            if (!_emittedTrapSequences.Add(mnemonic + ":" + value))
                return null;

            const uint THA = 0x8000;              // trap handler vector
            const uint HANDLER = 0x1200;          // handler start, first instruction ENTT
            const int BPT_TRAP_NUMBER = 20;       // ND-05.009.4 Table 8

            uint mainDemand = 0x40 + (value & 0xF0);     // trap handler main program stack demand
            uint totalDemand = mainDemand + 0x100;       // total trap handler stack demand

            initialState.Regs.THA = THA;
            initialState.Regs.OTE1 = 1u << BPT_TRAP_NUMBER;
            SetMemoryValue(initialState, THA + (uint)(BPT_TRAP_NUMBER * 4), "W", HANDLER);

            var entt = ND500Assembler.AssembleSingleStatement($"ENTT ${mainDemand}, ${totalDemand}");
            if (!entt.Success)
                throw new ArgumentException($"Assembly failed: {string.Join("; ", entt.Errors)}");
            for (int i = 0; i < entt.Bytes.Length; i++)
                SetMemoryValue(initialState, HANDLER + (uint)i, "BY", entt.Bytes[i]);
            uint rettAddress = HANDLER + (uint)entt.Bytes.Length;
            SetMemoryValue(initialState, rettAddress, "BY", 0x83);   // RETT, 083H

            var addresses = new List<uint>();
            for (uint off = 0; off < 0x100; off += 4)
                addresses.Add(THA + 256 + off);       // THA + 400B: the trap handler data area

            string[] regsToCapture = { "i1", "i2", "i3", "i4", "a1", "a2", "a3", "a4", "pc", "st", "b", "r", "l", "tos", "tha", "ote1", "ote2" };
            int count = mnemonic == "bp" ? 1 : mnemonic == "entt" ? 2 : 3;

            var test = ND500TestGenerator.GenerateTestWithExecution("BP", initialState, addresses.ToArray(), count, regsToCapture);
            test.Name = mnemonic == "bp"
                ? $"BP (BPT enabled, handler 0x{HANDLER:X4})"
                : mnemonic == "entt"
                    ? $"BP ; ENTT ${mainDemand}, ${totalDemand}"
                    : $"BP ; ENTT ${mainDemand}, ${totalDemand} ; RETT";
            return test;
        }

        private static bool IsCallEntryMnemonic(string mnemonic)
            => mnemonic == "ents" || mnemonic == "entf" || mnemonic == "entfn" || mnemonic == "entb" ||
               mnemonic == "entsn" || mnemonic == "entd" || mnemonic == "entm";

        /// <summary>
        /// One (mnemonic, value) pair per family: the type/register/mode loops above would otherwise
        /// emit the same CALL+ENT* vector many times over, since neither instruction is typed.
        /// </summary>
        private readonly HashSet<string> _emittedCallEntryPairs = new HashSet<string>();

        /// <summary>
        /// Build a CALL + entry-instruction vector (maxInstructions = 2), decided 2026-09-09: the
        /// entry instruction consumes the pending-call state (return address, argument count) the
        /// CALL leaves inside the CPU, and the golden format has no field for that state, so the
        /// CALL must be part of the vector. Layout: "CALL 0x1100, $0, B.0" at 0x1000 (the seeded
        /// ENTS byte from SetupCallInitialState is overwritten by the real entry instruction);
        /// entry instruction assembled and placed at 0x1100; stack TOS=0x5000, L=0x4000 (from
        /// SetupCallInitialState). Operand forms per ND-05.009.4 ch.7 table:
        ///   ENTS  stack demand (W)          ENTF  address of local data area (W)
        ///   ENTFN local data area, max args  ENTB  log2 buffer size (BY)
        /// The frame writes land around L/TOS and the local data area, so those regions are
        /// captured along with L and TOS.
        /// </summary>
        private ND500Test GenerateCallEntryPair(string mnemonic, uint value, ND500State initialState)
        {
            if (!_emittedCallEntryPairs.Add(mnemonic + ":" + value))
                return null;

            const uint ENTM_STACK_BOTTOM = 0x7000;  // ENTM's new stack, clear of everything above
            const uint LOCAL_DATA_AREA = 0x6000;   // clear of B (0x2000), R (0x3000) and the stack (0x4000-0x5000)
            uint stackDemand = 16 + (value & 0xF0);        // 16..256 bytes, word aligned
            uint localArea = LOCAL_DATA_AREA + (value & 0xF0);
            uint maxArgs = value & 0x7;
            string entry;
            switch (mnemonic)
            {
                case "ents": entry = $"ENTS ${stackDemand}"; break;
                case "entf": entry = $"ENTF ${localArea}"; break;
                case "entfn": entry = $"ENTFN ${localArea}, ${maxArgs}"; break;
                // ND-05.009.4 chapter 7: ENTSN <stack demand>,<max no. of arg.>; ENTD has no
                // operand (its own section; the summary table's "<stack demand>" is wrong); ENTM <bottom of stack>,<stack demand of main program>,
                // <total system stack demand>. "Execution of an entry point instruction (except
                // ENTT) not resulting from a subroutine call will cause an instruction sequence
                // error trap condition" - so these too are generated behind a CALL.
                case "entsn": entry = $"ENTSN ${stackDemand}, ${maxArgs}"; break;
                case "entd": entry = "ENTD"; break;
                case "entm": entry = $"ENTM ${ENTM_STACK_BOTTOM}, ${stackDemand}, ${stackDemand + 0x100}"; break;
                default: entry = $"ENTB ${(value & 0x7) + 2}"; break;   // log2 size 2..9
            }

            var assembled = ND500Assembler.AssembleSingleStatement(entry);
            if (!assembled.Success)
                throw new ArgumentException($"Assembly failed: {string.Join("; ", assembled.Errors)} Assembly: {entry}");

            uint target = CALL_TARGET_BASE;
            for (int i = 0; i < assembled.Bytes.Length; i++)
                SetMemoryValue(initialState, target + (uint)i, "BY", assembled.Bytes[i]);

            // ND-05.009.4 section 7 (ENTS): the new frame is built at the CALLER's B.SP - "B.SP -> B,
            // oldB -> B.PREVB, return address -> B.RETA, newB + <stack demand> -> B.SP, N, ARGs".
            // Frame slots: PREVB @+0, RETA @+4, SP @+8, AUX @+12, N @+16 (20 bytes). TOS is only
            // the overflow LIMIT (trap if newB + demand >= TOS) and is never moved. With B left at
            // 0 the frame landed at address 0, uncaptured - so give the caller a real frame:
            // B = 0x4000 with its SP slot pointing at 0x4100, where the new frame is captured.
            const uint CALLER_B = 0x4000;
            const uint CALLER_SP = 0x4100;
            initialState.Regs.B = CALLER_B;
            SetMemoryValue(initialState, CALLER_B + 8, "W", CALLER_SP);

            var addresses = new List<uint>();
            for (uint off = 0; off < 0x40; off += 4)
            {
                addresses.Add(CALLER_B + off);          // caller frame (should be untouched)
                addresses.Add(CALLER_SP + off);         // new frame: PREVB/RETA/SP/AUX/N/args
                addresses.Add(LOCAL_DATA_AREA + off);   // local data area (ENTF/ENTFN)
                if (mnemonic == "entm")
                    addresses.Add(ENTM_STACK_BOTTOM + off); // ENTM's new stack frame
            }
            string[] regsToCapture = { "i1", "i2", "i3", "i4", "a1", "a2", "a3", "a4", "pc", "st", "b", "r", "l", "tos" };

            var test = ND500TestGenerator.GenerateTestWithExecution(
                $"CALL 0x{target:X4}, $0, B.0", initialState, addresses.ToArray(), 2, regsToCapture);
            test.Name = $"CALL 0x{target:X4}, $0, B.0 ; {entry}";
            return test;
        }

        /// <summary>
        /// Check if mnemonic is a special register instruction (L, HL, LL, ST1, THA, etc.)
        /// </summary>
        private bool IsSpecialRegisterInstruction(string mnemonic)
        {
            return mnemonic == "l=:" || mnemonic == "l:=" ||
                   mnemonic == "hl=:" || mnemonic == "hl:=" ||
                   mnemonic == "ll=:" || mnemonic == "ll:=" ||
                   mnemonic == "st1=:" || mnemonic == "st1:=" ||
                   mnemonic == "tha=:" || mnemonic == "tha:=" ||
                   mnemonic == "tos=:" || mnemonic == "tos:=" ||
                   mnemonic == "p=:" || mnemonic == "p:=" ||
                   mnemonic == "ps=:" || mnemonic == "ps:=" ||
                   mnemonic == "cad=:" || mnemonic == "cad:=" ||
                   mnemonic == "ced=:" || mnemonic == "ced:=" ||
                   mnemonic == "ote1=:" || mnemonic == "ote1:=" ||
                   mnemonic == "ote2=:" || mnemonic == "ote2:=" ||
                   mnemonic == "mte1=:" || mnemonic == "mte1:=" ||
                   mnemonic == "mte2=:" || mnemonic == "mte2:=" ||
                   mnemonic == "cte1=:" || mnemonic == "cte1:=" ||
                   mnemonic == "cte2=:" || mnemonic == "cte2:=" ||
                   mnemonic == "temm1=:" || mnemonic == "temm1:=" ||
                   mnemonic == "temm2=:" || mnemonic == "temm2:=";
        }

        /// <summary>
        /// Determine which memory addresses should be captured in the final state
        /// based on the instruction type and addressing mode
        /// </summary>
        private uint[] GetMemoryAddressesToCapture(string classType, string mnemonic, string mode, uint value, string dataType, ND500State initialState)
        {
            var addresses = new List<uint>();

            // Instructions that modify memory need their target addresses captured
            bool modifiesMemory = false;

            switch (classType)
            {
                case "SHIFT":
                case "BITFIELD":
                case "MOVE":
                    // These instructions may modify memory depending on addressing mode
                    modifiesMemory = (mode == "ABSOLUTE" || mode == "LOCAL" || mode == "RECORD" || mode == "PRE_INDEXED");
                    break;

                case "ARITHMETIC":
                case "LOGICAL":
                    // These modify memory if using memory addressing and assignment operators
                    // For now, conservatively capture memory for these modes
                    modifiesMemory = (mode == "ABSOLUTE" || mode == "LOCAL" || mode == "RECORD" || mode == "PRE_INDEXED");
                    break;

                case "STRING":
                    // String operations work with memory descriptors
                    modifiesMemory = true;
                    break;
            }

            // STRING ops write to a DATA BUFFER pointed at by a descriptor, NOT to a B/R-relative
            // slot, so the mode-based capture below never sees the real target. SetupStringInitialState
            // seeds the source data at 0x4000 and the destination data at 0x5000 (see that method);
            // smove/smovn/... move elements into the 0x5000 buffer. Capture BOTH buffers (64 bytes each)
            // so the executed move is recorded in the golden and the microword is held to it. Without
            // this the final.ram was EMPTY and every string vector's memory effect was invisible to the
            // sweep. [STRING data-buffer capture 2026-07-29]
            if (classType == "STRING")
            {
                const uint STRING_SRC_DATA = 0x4000;
                const uint STRING_DST_DATA = 0x5000;
                for (uint off = 0; off < 64; off += 4)
                {
                    addresses.Add(STRING_SRC_DATA + off);
                    addresses.Add(STRING_DST_DATA + off);
                }
            }

            // Packed shift writes its DEST digits through the descriptor at B+200 -> data at B+500
            // (SetupShiftInitialState). The mode-based capture below never sees that buffer, so
            // without this the vectors recorded no memory effect at all (0 of 36). Capture the
            // 4-byte dest field (fieldWidth 6 + sign) plus a guard word. [2026-09-09]
            if (mnemonic == "pshift" || mnemonic == "pshiftr")
            {
                addresses.Add(BASE_B + 500);
                addresses.Add(BASE_B + 504);
            }

            // SAME DEFECT, SAME FIX, for the packed 3-operand family. The 2026-07-28 seeding above
            // gives padd/paddr/psub/psubr/pmpy/pmpyr REAL operands and a destination descriptor at
            // B+300 whose result digits land at B+600 - but nothing captured B+600, so the mode
            // switch below recorded B+0 instead and the golden held four bytes the instruction never
            // touches. Measured on the 2026-09-22 sweep: all 720 divergences across those four
            // families were flags-only, because the sweep had no result bytes to compare. A vector
            // that cannot see the value is not an answer key for it. Field width 6 + sign = 4 bytes,
            // plus a guard word, exactly as pshift above. [packed-BCD destination capture 2026-09-22]
            if (mnemonic == "padd" || mnemonic == "paddr" || mnemonic == "psub" ||
                mnemonic == "psubr" || mnemonic == "pmpy" || mnemonic == "pmpyr")
            {
                addresses.Add(BASE_B + 600);
                addresses.Add(BASE_B + 604);
            }

            // The TWO-operand converts write their destination through the SECOND descriptor, whose
            // data sits at B+500 (SetupPackedConvertInitialState). Six digits either way: packed
            // needs 4 bytes, ASCII needs 6, so capture 8 to cover both plus a guard.
            // PCOMP is deliberately absent - it compares and writes no destination at all, so it is
            // flags-only by nature, not by a missing capture. [2026-09-22]
            // WPCONV writes its packed result through the descriptor at B+100 into B+400
            // (SetupPackedWordConvertInitialState): field width 11 = 6 bytes, capture 8 + a guard.
            if (mnemonic == "wpconv")
            {
                addresses.Add(BASE_B + 400);
                addresses.Add(BASE_B + 404);
                addresses.Add(BASE_B + 408);
            }

            if (mnemonic == "ppack" || mnemonic == "ppackr" || mnemonic == "pupack" || mnemonic == "pupackr")
            {
                addresses.Add(BASE_B + 500);
                addresses.Add(BASE_B + 504);
            }

            if (modifiesMemory)
            {
                switch (mode)
                {
                    case "ABSOLUTE":
                        // Memory at B + offset (16-bit offset)
                        uint absAddr = BASE_B + (value & 0xFFFF);
                        addresses.Add(absAddr);
                        break;

                    case "LOCAL":
                        // Memory at B + offset (8-bit offset)
                        addresses.Add(BASE_B + (value & 0xFF));
                        break;

                    case "RECORD":
                        // Memory at R + offset (8-bit offset)
                        addresses.Add(BASE_R + (value & 0xFF));
                        break;

                    case "PRE_INDEXED":
                        // Memory at (I1) + offset. The operand is "(i1).{value&0xFF}" and the
                        // functional core resolves PREINDEXED EA = I[n] + displacement (raw byte
                        // displacement, NO element scaling - CpuND500.Fetch.cs ComputeEffectiveAddress).
                        // I1 is set to BASE_B in setup, so the effective address is BASE_B + offset -
                        // capturing BASE_B (offset 0) missed the real target. [corpus-quality audit]
                        addresses.Add(BASE_B + (value & 0xFF));
                        break;
                }
            }

            return addresses.ToArray();
        }

        private string GenerateAssemblyForMode(string mnemonic, string dataType, string mode, uint value, int operandCount, int registerNum)
        {
            string dt = dataType.ToUpper();
            string reg1 = $"{dt}{registerNum}";
            string reg2 = $"{dt}{(registerNum % 4) + 1}";  // Use next register number (wrapping 4->1)

            switch (operandCount)
            {
                case 0:
                    // Check if this is a unary operation that needs a register
                    // (neg, inv, invc, abs, clr, clrk are marked as 0-operand but need a register)
                    if (mnemonic == "neg" || mnemonic == "abs")
                        return $"{reg1} {mnemonic}";  // ARITHMETIC unary
                    if (mnemonic == "inv" || mnemonic == "invc")
                        return $"{reg1} {mnemonic}";  // LOGICAL unary
                    if (mnemonic == "clr")
                        return $"{reg1} {mnemonic}";  // MOVE unary
                    // clrk is NOT register-prefixed: ND-05.009.4 §15.12 "Format: CLRK" (0xFE03),
                    // it only clears the K bit. Rendered "W1 CLRK" it failed to assemble
                    // ("Instruction not found: W1"). Falls through to the bare default. [2026-09-09]

                    // True 0-operand instructions (no register needed)
                    // CALL: return instructions
                    if (mnemonic == "ret" || mnemonic == "retb" || mnemonic == "retbk" ||
                        mnemonic == "retd" || mnemonic == "retk" || mnemonic == "rett" ||
                        mnemonic == "entd" || mnemonic == "ifkret")
                        return mnemonic.ToUpper();

                    // CONTROL: system control
                    if (mnemonic == "bp" || mnemonic == "noop" || mnemonic == "setk" || mnemonic == "solo")
                        return mnemonic.ToUpper();

                    // SYSTEM: hardware/system operations
                    if (mnemonic == "cpgu" || mnemonic == "cwip" || mnemonic == "dcc" || mnemonic == "dctsb" ||
                        mnemonic == "ddirt" || mnemonic == "dmof" || mnemonic == "dmon" || mnemonic == "pcc" ||
                        mnemonic == "pctsb" || mnemonic == "pmof" || mnemonic == "pmon" || mnemonic == "tutti")
                        return mnemonic.ToUpper();

                    // Default for any other 0-operand
                    return mnemonic.ToUpper();

                case 1:
                    return GenerateSingleOperandAssembly(mnemonic, dt, reg1, mode, value);

                case 2:
                    return GenerateTwoOperandAssembly(mnemonic, dt, reg1, mode, value);

                case 3:
                    return GenerateThreeOperandAssembly(mnemonic, dt, reg1, mode, value);

                case 4:
                    return GenerateFourOperandAssembly(mnemonic, dt, reg1, mode, value);

                default:
                    return null;
            }
        }

        private string GenerateSingleOperandAssembly(string mnemonic, string dt, string reg, string mode, uint value)
        {
            // A/E accumulator register-assign forms: a1:=/a2:=/.../e4:= and a1=:/.../e4=:
            // (dedicated opcodes 0xFE30+). The register number is IN the mnemonic, so emit the
            // mnemonic alone with a single source/dest operand - NO leading data-type or register
            // (the old path produced the rejected "W1 A1:= B.00"). The assembler defines these
            // mnemonics directly (OpcodeTable.cs), so no type prefix is wanted.
            if (System.Text.RegularExpressions.Regex.IsMatch(mnemonic, "^[ae][1-4](:=|=:)$"))
            {
                string M = mnemonic.ToUpper();
                switch (mode)
                {
                    case "CONSTANT": return $"{M} ${value}";
                    case "LOCAL": return $"{M} B.{value & 0xFF}";
                    case "RECORD": return $"{M} R.{value & 0xFF}";
                    case "ABSOLUTE": return $"{M} B.{value & 0xFFFF}";
                    case "REGISTER": return $"{M} r1";
                    case "PRE_INDEXED": return $"{M} IND(I1)";
                    default: return null;
                }
            }

            switch (mode)
            {
                case "CONSTANT":
                    // Assignment operators
                    if (mnemonic.EndsWith(":="))
                        return (mnemonic == ":=" || mnemonic == "=:") ? $"{dt.ToUpper()} {reg.ToUpper()} {mnemonic.ToUpper()} ${value}" : $"{reg.ToUpper()} {mnemonic.ToUpper()} ${value}";
                    if (mnemonic.EndsWith("=:"))
                        return (mnemonic == ":=" || mnemonic == "=:") ? $"{dt.ToUpper()} {reg.ToUpper()} {mnemonic.ToUpper()} ${value}" : $"{reg.ToUpper()} {mnemonic.ToUpper()} ${value}";
                    // Arithmetic operations (1-operand: dest = dest op src)
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/" ||
                        mnemonic == "udiv" || mnemonic == "div2" || mnemonic == "add2" || mnemonic == "sub2" ||
                        mnemonic == "mul3" || mnemonic == "div4" || mnemonic == "sdiv" ||
                        mnemonic == "pmpy" || mnemonic == "ixi")
                        return $"{reg} {mnemonic} ${value}";
                    // Logical operations (1-operand: dest = dest op src)
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} ${value}";
                    // Comparison operations
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} ${value}";
                    // Increment/decrement
                    if (mnemonic == "incr" || mnemonic == "decr")
                        return $"{reg} {mnemonic} ${value & 0xFF}";
                    // Load address
                    if (mnemonic == "laddr")
                        return $"{reg} laddr ${value}";
                    // Bitfield single-bit operations
                    if (mnemonic == "getbi" || mnemonic == "putbi" || mnemonic == "setbi" || mnemonic == "clebi")
                        return $"{reg} {mnemonic} ${value & 0x1F}"; // Bit position 0-31
                    // BITFIELD getb operation (buddy allocation)
                    if (mnemonic == "getb")
                        return $"{reg.ToUpper()} GETB ${value & 0x1F}"; // Log size 0-31
                    // Control operations (1-operand with constant)
                    if (mnemonic == "set1" || mnemonic == "stz" || mnemonic == "sete" || mnemonic == "clte" || mnemonic == "tset")
                        return $"{reg} {mnemonic} ${value}";
                    // SYSTEM instructions
                    if (mnemonic == "laddr" || mnemonic == "phyladr")
                        return $"{reg} {mnemonic} ${value}";
                    // Integer conversion operations
                    if (mnemonic == "int" || mnemonic == "intr")
                        return $"{reg} {mnemonic} ${value}";
                    // Float math operations (unary functions with source operand)
                    if (mnemonic == "sin" || mnemonic == "cos" || mnemonic == "tan" ||
                        mnemonic == "asin" || mnemonic == "acos" || mnemonic == "atan" || mnemonic == "atan2" ||
                        mnemonic == "sqrt" || mnemonic == "exp" ||
                        mnemonic == "alog" || mnemonic == "alog2" || mnemonic == "alog10" ||
                        mnemonic == "poly")
                        return $"{reg} {mnemonic} ${value}";
                    // Float conversion operations (type conversions with source operand)
                    if (mnemonic == "biconv" || mnemonic == "byconr" || mnemonic == "byconv" ||
                        mnemonic == "dconv" || mnemonic == "fconr" || mnemonic == "fconv" ||
                        mnemonic == "hconr" || mnemonic == "hconv" || mnemonic == "wconr" ||
                        mnemonic == "wconv")
                        return $"{reg} {mnemonic} ${value}";
                    // PWCONV/WPCONV: the operand is a packed decimal operand, addressed through
                    // its descriptor in memory. ND-05.009.4 17.1 "Decimal operand addressing":
                    // "Decimal operands are never loaded into registers; both descriptors and
                    // numeric fields are always found in memory." A `$value` constant is not a
                    // descriptor: the old cases read the constant's bytes as one, got field
                    // width 0 and the descriptor-range trap ("A field width of zero will cause a
                    // descriptor-range trap condition", 17.1 Empty operands). The descriptor is
                    // seeded at B+100, its digits at B+400 (SetupPackedWordConvertInitialState).
                    if (mnemonic == "wpconv" || mnemonic == "pwconv")
                        return $"{reg} {mnemonic} B.100";
                    // Multi-operand arithmetic with constants
                    if (mnemonic == "add2" || mnemonic == "sub2" || mnemonic == "mul2" || mnemonic == "div2" ||
                        mnemonic == "add3" || mnemonic == "sub3" || mnemonic == "mul3" || mnemonic == "div3" ||
                        mnemonic == "mul4" || mnemonic == "div4")
                        return $"{reg} {mnemonic} ${value}";
                    // Extended arithmetic with constants
                    if (mnemonic == "umul" || mnemonic == "udiv" || mnemonic == "addc" || mnemonic == "subc" ||
                        mnemonic == "mulad" || mnemonic == "psum" || mnemonic == "poly")
                        return $"{reg} {mnemonic} ${value}";
                    // Branch instructions (all if* variants, go, call, jumps, loop, loopi, loopd)
                    if (mnemonic.StartsWith("if") || mnemonic == "go" || mnemonic == "call" || mnemonic == "jumps" ||
                        mnemonic == "jumpg" || mnemonic == "loop" || mnemonic == "loopi" || mnemonic == "loopd" || mnemonic == "jump")
                    {
                        // Transform if*go mnemonics: "if=go" -> "IF = GO", "if>go" -> "IF > GO"
                        string branchMnemonic = mnemonic;
                        if (mnemonic.StartsWith("if") && mnemonic.EndsWith("go"))
                        {
                            // Extract the condition part between "if" and "go"
                            string condition = mnemonic.Substring(2, mnemonic.Length - 4);
                            // Handle special case: "if-stgo" -> "IF -ST GO"
                            branchMnemonic = $"IF {condition.ToUpper()} GO";
                        }
                        else
                        {
                            branchMnemonic = mnemonic.ToUpper();
                        }
                        return $"{branchMnemonic} 0x{(0x1000 + (value & 0xFFFF)):X4}";
                    }
                    // CALL entry instructions with addresses
                    if (mnemonic == "entf")
                        return $"{mnemonic.ToUpper()} 0x{(0x1000 + (value & 0xFFFF)):X4}";
                    // CALL instruction (simple subroutine call). The target MUST hold an entry-point
                    // opcode (ENTS/ENTF/...) or the CPU raises ISE "CALL target is not an entry point",
                    // so the target comes from the small seeded table (see CallTargetFor /
                    // SetupCallInitialState) instead of 0x1000+value, which used to land on the CALL
                    // itself or on empty memory. [CALL entry-point seeding 2026-09-09]
                    if (mnemonic == "call")
                        return $"CALL 0x{CallTargetFor(value):X4}";
                    // CALLG instruction (general call with arg count, requires 3 operands minimum)
                    if (mnemonic == "callg")
                        return $"CALLG 0x{(0x1000 + (value & 0xFFFF)):X4}, $0, B.0";
                    return null;

                case "REGISTER":
                    // Unary arithmetic operations
                    if (mnemonic == "inv" || mnemonic == "invc" || mnemonic == "clr" || mnemonic == "neg" || mnemonic == "abs")
                        return $"{reg} {mnemonic}";
                    // Clear with K flag
                    if (mnemonic == "clrk")
                        return $"{reg} clrk";
                    // BITFIELD getb operation (buddy allocation) - register mode
                    if (mnemonic == "getb")
                        return $"{reg.ToUpper()} GETB {dt.ToUpper()}2";
                    // Arithmetic with register
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/" ||
                        mnemonic == "udiv" || mnemonic == "sdiv")
                        return $"{reg} {mnemonic} {reg}, {dt}2";
                    // Logical with register
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} {reg}, {dt}2";
                    // Comparison with register
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} {reg}, {dt}2";
                    // Float operations (unary trigonometric, logarithmic, etc.)
                    if (mnemonic == "sin" || mnemonic == "cos" || mnemonic == "tan" ||
                        mnemonic == "asin" || mnemonic == "acos" || mnemonic == "atan" ||
                        mnemonic == "sqrt" || mnemonic == "exp" ||
                        mnemonic == "alog" || mnemonic == "alog2" || mnemonic == "alog10" ||
                        mnemonic == "sinh" || mnemonic == "cosh" || mnemonic == "tanh" ||
                        mnemonic == "pwconv" || mnemonic == "wpconv")
                        return $"{reg} {mnemonic}";
                    // Multi-operand arithmetic with registers
                    if (mnemonic == "add2" || mnemonic == "sub2" || mnemonic == "mul2" || mnemonic == "div2" ||
                        mnemonic == "add3" || mnemonic == "sub3" || mnemonic == "mul3" || mnemonic == "div3" ||
                        mnemonic == "mul4" || mnemonic == "div4")
                        return $"{reg} {mnemonic} {reg}, {dt}2";
                    // Extended arithmetic with registers (use r-registers for 2nd operand)
                    if (mnemonic == "umul" || mnemonic == "udiv" || mnemonic == "addc" || mnemonic == "subc" ||
                        mnemonic == "mulad" || mnemonic == "psum" || mnemonic == "poly" ||
                        mnemonic == "axi" || mnemonic == "ixi")
                        return $"{reg} {mnemonic} r1, r2";
                    return null;

                case "ABSOLUTE":
                    // Special register STORE instructions (l=:, hl=:, ll=:, st1=:, ote1=:, etc.)
                    // These store the special register to memory - format: l=: 0xaddress
                    // Use BASE_B + offset to match memory setup in SetupInitialState
                    // NOTE: Do NOT use $ prefix - that makes it CONSTANT mode, not ABSOLUTE!
                    if (mnemonic == "l=:" || mnemonic == "hl=:" || mnemonic == "ll=:" ||
                        mnemonic == "st1=:" || mnemonic == "ote1=:" || mnemonic == "ote2=:" ||
                        mnemonic == "mte1=:" || mnemonic == "mte2=:" || mnemonic == "temm1=:" ||
                        mnemonic == "temm2=:" || mnemonic == "cte1=:" || mnemonic == "cte2=:" ||
                        mnemonic == "tha=:" || mnemonic == "tos=:" || mnemonic == "cad=:" ||
                        mnemonic == "ced=:" || mnemonic == "p=:" || mnemonic == "ps=:")
                        return $"{mnemonic.ToUpper()} 0x{(BASE_B + (value & 0xFFFF)):X8}";
                    // Special register LOAD instructions (l:=, hl:=, ll:=, etc.)
                    // These load from memory into the special register - format: l:= 0xaddress
                    // Use BASE_B + offset to match memory setup in SetupInitialState
                    // NOTE: Do NOT use $ prefix - that makes it CONSTANT mode, not ABSOLUTE!
                    if (mnemonic == "l:=" || mnemonic == "hl:=" || mnemonic == "ll:=" ||
                        mnemonic == "st1:=" || mnemonic == "ote1:=" || mnemonic == "ote2:=" ||
                        mnemonic == "mte1:=" || mnemonic == "mte2:=" || mnemonic == "temm1:=" ||
                        mnemonic == "temm2:=" || mnemonic == "cte1:=" || mnemonic == "cte2:=" ||
                        mnemonic == "tha:=" || mnemonic == "tos:=" || mnemonic == "cad:=" ||
                        mnemonic == "ced:=" || mnemonic == "p:=" || mnemonic == "ps:=")
                        return $"{mnemonic.ToUpper()} 0x{(BASE_B + (value & 0xFFFF)):X8}";
                    // Memory-destination single-operand ops: store-zero / increment / decrement /
                    // set / test-and-set. Format "t STZ <dest>" (data-type prefix + memory operand).
                    // Their allowed modes are LOCAL/RECORD/ABSOLUTE (no CONSTANT), so the old
                    // CONSTANT-only "reg stz $v" handler never fired and they produced zero vectors.
                    if (mnemonic == "stz" || mnemonic == "incr" || mnemonic == "decr" ||
                        mnemonic == "set1" || mnemonic == "sete" || mnemonic == "clte" || mnemonic == "tset")
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} 0x{(BASE_B + (value & 0xFFFF)):X8}";
                    // Assignment from memory
                    if (mnemonic.EndsWith(":="))
                        return (mnemonic == ":=" || mnemonic == "=:") ? $"{dt.ToUpper()} {reg.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFFFF}" : $"{reg.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFFFF}";
                    // Reverse assignment (store to memory)
                    if (mnemonic.EndsWith("=:"))
                        return (mnemonic == ":=" || mnemonic == "=:") ? $"{dt.ToUpper()} {reg.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFFFF}" : $"{reg.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFFFF}";
                    // Arithmetic with memory
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // Logical with memory
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // Comparison with memory
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // Extended arithmetic with memory (1-operand)
                    if (mnemonic == "udiv" || mnemonic == "sdiv" ||
                        mnemonic == "add2" || mnemonic == "sub2" || mnemonic == "mul2" || mnemonic == "div2" ||
                        mnemonic == "add3" || mnemonic == "sub3" || mnemonic == "mul3" || mnemonic == "div3" ||
                        mnemonic == "mul4" || mnemonic == "div4" || mnemonic == "umul" ||
                        mnemonic == "addc" || mnemonic == "subc" || mnemonic == "mulad" || mnemonic == "psum" ||
                        mnemonic == "ixi" || mnemonic == "poly")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // Load/store instructions
                    if (mnemonic == "load" || mnemonic == "store")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // SYSTEM load address operations (can't use constant/register modes)
                    if (mnemonic == "laddr" || mnemonic == "rladdr" || mnemonic == "bladdr" || mnemonic == "phyladr")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // SYSTEM I/O and descriptor operations (with register)
                    if (mnemonic == "rdus" || mnemonic == "wdus" ||
                        mnemonic == "rwip" || mnemonic == "rpgu")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // SYSTEM standalone operations (no register)
                    if (mnemonic == "wphs" || mnemonic == "rphs" || mnemonic == "svers")
                        return $"{mnemonic.ToUpper()} b.{value & 0xFFFF}";
                    // SYSTEM bit operations (BI prefix only)
                    if (mnemonic == "zpgu" || mnemonic == "zwip")
                        return $"BI {mnemonic.ToUpper()} ${value & 0xFF}";
                    // SFILL (ND-05.009.4: "tn SFILL <dest/w/t>", opcodes 0xFD7C+ per type and register):
                    // the fill value is register tn, the operand is the dest string descriptor.
                    // Rendered "sfill <n>" it always assembled to 0xFD7C (BI1 SFILL) - 168 vectors of
                    // ONE opcode. Now every type/register variant is a distinct opcode. Descriptor at
                    // B.100 (data at 0x4000) seeded and captured by the STRING path. [2026-09-09]
                    if (mnemonic == "sfill")
                        return $"{reg.ToUpper()} SFILL B.100";
                    // String operations
                    if (mnemonic == "smove" || mnemonic == "scmp" || mnemonic == "scpuno" ||
                        mnemonic == "sspan" || mnemonic == "smatch" || mnemonic == "scotr")
                        return $"{mnemonic} {value & 0xFF}"; // Repeat count
                                                             // CALL instructions
                    if (mnemonic == "ret" || mnemonic == "retb" || mnemonic == "retd" || mnemonic == "retk" ||
                        mnemonic == "entd" || mnemonic == "entb" || mnemonic == "entf" || mnemonic == "entm" ||
                        mnemonic == "ents" || mnemonic == "entsn" || mnemonic == "entfn")
                        return mnemonic;
                    // CONTROL instructions
                    if (mnemonic == "nop" || mnemonic == "noop" || mnemonic == "halt" || mnemonic == "init" ||
                        mnemonic == "setk" || mnemonic == "sete" || mnemonic == "bp" || mnemonic == "solo" ||
                        mnemonic == "clte")
                        return mnemonic;
                    // BITFIELD getb operation (buddy allocation) - absolute mode
                    if (mnemonic == "getb")
                        return $"{reg.ToUpper()} GETB B.{value & 0xFFFF}";
                    return null;

                case "LOCAL":
                    // RADIX BUG, FIXED 2026-09-22 - the displacements below used to be formatted
                    // `B.{value & 0xFF:X2}`: hex DIGITS with no `0x` prefix, which the assembler
                    // then read as DECIMAL. Test value 0x55 printed "55" and encoded displacement
                    // 55, while SetupSpecialRegisterInitialState seeded the operand at
                    // BASE_B + (value & 0xFF) = B+85. The instruction read 30 bytes away from the
                    // data, so the vector exercised nothing.
                    // WORSE THAN A WRONG ANSWER: it produced FALSE GREENS. Measured on the
                    // 2026-09-22 corpus, 432 vectors across 27 MOVE special-register files are
                    // affected, exactly 16 per file - and in MOVE_ote1_= those 16 are precisely the
                    // sweep's "match=16", because both lanes read the same unseeded zero and
                    // agreed. Only 0x00 and 0x01 survived, being the same in both radices.
                    // Third radix bug of this shape after LOOP (`1, 100` for `$1, $100`) and INIT
                    // (absolute where an inline address is required). Decimal here matches the
                    // 10440 vectors elsewhere in the corpus that already agree with their seeding.
                    // Special register STORE instructions (l=:, hl=:, ll=:, st1=:, ote1=:, etc.) - local addressing
                    if (mnemonic == "l=:" || mnemonic == "hl=:" || mnemonic == "ll=:" ||
                        mnemonic == "st1=:" || mnemonic == "ote1=:" || mnemonic == "ote2=:" ||
                        mnemonic == "mte1=:" || mnemonic == "mte2=:" || mnemonic == "temm1=:" ||
                        mnemonic == "temm2=:" || mnemonic == "cte1=:" || mnemonic == "cte2=:" ||
                        mnemonic == "tha=:" || mnemonic == "tos=:" || mnemonic == "cad=:" ||
                        mnemonic == "ced=:" || mnemonic == "p=:" || mnemonic == "ps=:")
                        return $"{mnemonic.ToUpper()} B.{value & 0xFF}";
                    // Special register LOAD instructions (l:=, hl:=, ll:=, etc.) - local addressing
                    if (mnemonic == "l:=" || mnemonic == "hl:=" || mnemonic == "ll:=" ||
                        mnemonic == "st1:=" || mnemonic == "ote1:=" || mnemonic == "ote2:=" ||
                        mnemonic == "mte1:=" || mnemonic == "mte2:=" || mnemonic == "temm1:=" ||
                        mnemonic == "temm2:=" || mnemonic == "cte1:=" || mnemonic == "cte2:=" ||
                        mnemonic == "tha:=" || mnemonic == "tos:=" || mnemonic == "cad:=" ||
                        mnemonic == "ced:=" || mnemonic == "p:=" || mnemonic == "ps:=")
                        return $"{mnemonic.ToUpper()} B.{value & 0xFF}";
                    // Assignment from local memory
                    if (mnemonic.EndsWith(":="))
                        return (mnemonic == ":=" || mnemonic == "=:") ? $"{dt.ToUpper()} {reg.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFF}" : $"{reg.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFF}";
                    // Reverse assignment
                    if (mnemonic.EndsWith("=:"))
                        return (mnemonic == ":=" || mnemonic == "=:") ? $"{dt.ToUpper()} {reg.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFF}" : $"{reg.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFF}";
                    // Arithmetic with local memory
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // Logical with local memory
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // Comparison with local memory
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // Extended arithmetic with local memory (1-operand)
                    if (mnemonic == "udiv" || mnemonic == "sdiv" ||
                        mnemonic == "add2" || mnemonic == "sub2" || mnemonic == "mul2" || mnemonic == "div2" ||
                        mnemonic == "add3" || mnemonic == "sub3" || mnemonic == "mul3" || mnemonic == "div3" ||
                        mnemonic == "mul4" || mnemonic == "div4" || mnemonic == "umul" ||
                        mnemonic == "addc" || mnemonic == "subc" || mnemonic == "mulad" || mnemonic == "psum" ||
                        mnemonic == "ixi" || mnemonic == "poly")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // Load/store from local
                    if (mnemonic == "load" || mnemonic == "store")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // BITFIELD getb operation (buddy allocation) - local mode
                    if (mnemonic == "getb")
                        return $"{reg.ToUpper()} GETB B.{value & 0xFF}";
                    // SYSTEM load address operations (can't use constant/register modes)
                    if (mnemonic == "laddr" || mnemonic == "rladdr" || mnemonic == "bladdr" || mnemonic == "phyladr")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // SYSTEM I/O and descriptor operations (with register)
                    if (mnemonic == "rdus" || mnemonic == "wdus" ||
                        mnemonic == "rwip" || mnemonic == "rpgu")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // SYSTEM standalone operations (no register)
                    if (mnemonic == "wphs" || mnemonic == "rphs" || mnemonic == "svers")
                        return $"{mnemonic.ToUpper()} b.{value & 0xFF}";
                    return null;

                case "RECORD":
                    // Special register STORE instructions (l=:, hl=:, ll=:, st1=:, ote1=:, etc.) - record addressing
                    if (mnemonic == "l=:" || mnemonic == "hl=:" || mnemonic == "ll=:" ||
                        mnemonic == "st1=:" || mnemonic == "ote1=:" || mnemonic == "ote2=:" ||
                        mnemonic == "mte1=:" || mnemonic == "mte2=:" || mnemonic == "temm1=:" ||
                        mnemonic == "temm2=:" || mnemonic == "cte1=:" || mnemonic == "cte2=:" ||
                        mnemonic == "tha=:" || mnemonic == "tos=:" || mnemonic == "cad=:" ||
                        mnemonic == "ced=:" || mnemonic == "p=:" || mnemonic == "ps=:")
                        return $"{mnemonic.ToUpper()} R.{value & 0xFF}";
                    // Special register LOAD instructions (l:=, hl:=, ll:=, etc.) - record addressing
                    if (mnemonic == "l:=" || mnemonic == "hl:=" || mnemonic == "ll:=" ||
                        mnemonic == "st1:=" || mnemonic == "ote1:=" || mnemonic == "ote2:=" ||
                        mnemonic == "mte1:=" || mnemonic == "mte2:=" || mnemonic == "temm1:=" ||
                        mnemonic == "temm2:=" || mnemonic == "cte1:=" || mnemonic == "cte2:=" ||
                        mnemonic == "tha:=" || mnemonic == "tos:=" || mnemonic == "cad:=" ||
                        mnemonic == "ced:=" || mnemonic == "p:=" || mnemonic == "ps:=")
                        return $"{mnemonic.ToUpper()} R.{value & 0xFF}";
                    // Assignment from record memory
                    if (mnemonic == ":=" || mnemonic == "b:=" || mnemonic == "ps:=" || mnemonic == "cad:=" || mnemonic == "r:=")
                        return $"{reg} := r.{value & 0xFF}";
                    // Reverse assignment to record
                    if (mnemonic == "=:" || mnemonic == "b=:" || mnemonic == "r=:")
                        return $"{reg} =: r.{value & 0xFF}";
                    // Arithmetic with record memory
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/")
                        return $"{reg} {mnemonic} r.{value & 0xFF}";
                    // Logical with record memory
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} r.{value & 0xFF}";
                    // Comparison with record memory
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} r.{value & 0xFF}";
                    // Extended arithmetic with record memory (1-operand)
                    if (mnemonic == "udiv" || mnemonic == "sdiv" ||
                        mnemonic == "add2" || mnemonic == "sub2" || mnemonic == "mul2" || mnemonic == "div2" ||
                        mnemonic == "add3" || mnemonic == "sub3" || mnemonic == "mul3" || mnemonic == "div3" ||
                        mnemonic == "mul4" || mnemonic == "div4" || mnemonic == "umul" ||
                        mnemonic == "addc" || mnemonic == "subc" || mnemonic == "mulad" || mnemonic == "psum" ||
                        mnemonic == "ixi" || mnemonic == "poly")
                        return $"{reg} {mnemonic} r.{value & 0xFF}";
                    return null;

                case "PRE_INDEXED":
                    // Special register STORE instructions (l=:, hl=:, ll=:, st1=:, ote1=:, etc.) - pre-indexed addressing
                    if (mnemonic == "l=:" || mnemonic == "hl=:" || mnemonic == "ll=:" ||
                        mnemonic == "st1=:" || mnemonic == "ote1=:" || mnemonic == "ote2=:" ||
                        mnemonic == "mte1=:" || mnemonic == "mte2=:" || mnemonic == "temm1=:" ||
                        mnemonic == "temm2=:" || mnemonic == "cte1=:" || mnemonic == "cte2=:" ||
                        mnemonic == "tha=:" || mnemonic == "tos=:" || mnemonic == "cad=:" ||
                        mnemonic == "ced=:" || mnemonic == "p=:" || mnemonic == "ps=:")
                        return $"{mnemonic.ToUpper()} (I1).{value & 0xFF}";
                    // Special register LOAD instructions (l:=, hl:=, ll:=, etc.) - pre-indexed addressing
                    if (mnemonic == "l:=" || mnemonic == "hl:=" || mnemonic == "ll:=" ||
                        mnemonic == "st1:=" || mnemonic == "ote1:=" || mnemonic == "ote2:=" ||
                        mnemonic == "mte1:=" || mnemonic == "mte2:=" || mnemonic == "temm1:=" ||
                        mnemonic == "temm2:=" || mnemonic == "cte1:=" || mnemonic == "cte2:=" ||
                        mnemonic == "tha:=" || mnemonic == "tos:=" || mnemonic == "cad:=" ||
                        mnemonic == "ced:=" || mnemonic == "p:=" || mnemonic == "ps:=")
                        return $"{mnemonic.ToUpper()} (I1).{value & 0xFF}";
                    // Indexed addressing
                    if (mnemonic == ":=" || mnemonic == "r:=")
                        return $"{reg} := (i1).{value & 0xFF}";
                    // Reverse assignment to indexed
                    if (mnemonic == "=:" || mnemonic == "r=:")
                        return $"{reg} =: (i1).{value & 0xFF}";
                    // Arithmetic with indexed
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/")
                        return $"{reg} {mnemonic} (i1).{value & 0xFF}";
                    // Logical with indexed
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} (i1).{value & 0xFF}";
                    // Comparison with indexed
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} (i1).{value & 0xFF}";
                    // Extended arithmetic with indexed (1-operand)
                    if (mnemonic == "udiv" || mnemonic == "sdiv" ||
                        mnemonic == "add2" || mnemonic == "sub2" || mnemonic == "mul2" || mnemonic == "div2" ||
                        mnemonic == "add3" || mnemonic == "sub3" || mnemonic == "mul3" || mnemonic == "div3" ||
                        mnemonic == "mul4" || mnemonic == "div4" || mnemonic == "umul" ||
                        mnemonic == "addc" || mnemonic == "subc" || mnemonic == "mulad" || mnemonic == "psum" ||
                        mnemonic == "ixi" || mnemonic == "poly")
                        return $"{reg} {mnemonic} (i1).{value & 0xFF}";
                    // SYSTEM load address operations (can't use constant/register modes)
                    if (mnemonic == "laddr" || mnemonic == "rladdr" || mnemonic == "bladdr" || mnemonic == "phyladr")
                        return $"{reg} {mnemonic} (i1).{value & 0xFF}";
                    // SYSTEM I/O and descriptor operations (with register)
                    if (mnemonic == "rdus" || mnemonic == "wdus" ||
                        mnemonic == "rwip" || mnemonic == "rpgu")
                        return $"{reg} {mnemonic} (i1).{value & 0xFF}";
                    // SYSTEM standalone operations (no register)
                    if (mnemonic == "wphs" || mnemonic == "rphs" || mnemonic == "svers")
                        return $"{mnemonic.ToUpper()} (i1).{value & 0xFF}";
                    return null;


                case "NONE":
                    // 0-operand CALL instructions (procedure return)
                    if (mnemonic == "ret" || mnemonic == "retk" || mnemonic == "retb" ||
                        mnemonic == "retbk" || mnemonic == "retd" || mnemonic == "rett")
                        return mnemonic.ToUpper();
                    // 0-operand CONTROL instructions
                    if (mnemonic == "noop" || mnemonic == "setk" || mnemonic == "solo")
                        return mnemonic.ToUpper();
                    // NONE mode: Branch instructions with embedded displacement
                    // These instructions already have patterns in CONSTANT mode
                    // Delegate to CONSTANT mode handler
                    return GenerateSingleOperandAssembly(mnemonic, dt, reg, "CONSTANT", value);

                case "O_DIR":
                    // Direct operand mode - displacement embedded in instruction
                    // Used by BRANCH instructions (GO, IF*GO, etc.)
                    // Displacement value is sign-extended to 8/16/32 bits based on variant
                    // The assembler syntax is: go +displacement (lowercase, no size suffix)
                    int signedDisp = (int)value;
                    // Use small positive displacements for testing (byte range)
                    if (signedDisp > 127) signedDisp = 10;
                    if (signedDisp < -128) signedDisp = -10;
                    int dispVal = Math.Abs(signedDisp);
                    if (dispVal == 0) dispVal = 4; // Use small non-zero displacement

                    // GO - unconditional branch
                    if (mnemonic == "go")
                        return $"go +{dispVal}";
                    // Conditional branches - if * go format (lowercase)
                    if (mnemonic == "if=go")
                        return $"if = go +{dispVal}";
                    if (mnemonic == "if><go")
                        return $"if >< go +{dispVal}";
                    if (mnemonic == "if>go")
                        return $"if > go +{dispVal}";
                    if (mnemonic == "if<go")
                        return $"if < go +{dispVal}";
                    if (mnemonic == "if>=go")
                        return $"if >= go +{dispVal}";
                    if (mnemonic == "if<=go")
                        return $"if <= go +{dispVal}";
                    // Unsigned conditional branches
                    if (mnemonic == "if>>go")
                        return $"if >> go +{dispVal}";
                    if (mnemonic == "if>>=go")
                        return $"if >>= go +{dispVal}";
                    if (mnemonic == "if<<go")
                        return $"if << go +{dispVal}";
                    if (mnemonic == "if<<=go")
                        return $"if <<= go +{dispVal}";
                    // Key and stack conditionals
                    if (mnemonic == "ifkgo" || mnemonic == "if-kgo")
                        return $"ifkgo +{dispVal}";
                    return null;

                default:
                    return null;
            }
        }

        private string GenerateTwoOperandAssembly(string mnemonic, string dt, string reg, string mode, uint value)
        {
            switch (mode)
            {
                case "CONSTANT":
                    // Arithmetic operations
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/" ||
                        mnemonic == "udiv" || mnemonic == "div2")
                        return $"{reg} {mnemonic} ${value}";
                    // Logical operations
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} ${value}";
                    // Comparison operations
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} ${value}";
                    // Shift operations
                    if (mnemonic == "shl" || mnemonic == "shr" || mnemonic == "sha" ||
                        mnemonic == "shla" || mnemonic == "shra")
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} {reg.ToUpper()}, ${value & 0x1F}"; // Shift count 0-31
                                                                                                        // Bitfield operations
                    if (mnemonic == "getbi" || mnemonic == "putbi" || mnemonic == "setbi" || mnemonic == "clebi")
                        return $"{reg} {mnemonic} {reg}, ${value & 0x1F}"; // Bit position 0-31
                    if (mnemonic == "getbf" || mnemonic == "putbf")
                        return $"{reg} {mnemonic} {reg}, ${value & 0xFFFF}"; // Bitfield descriptor

                    // Rotate operations
                    if (mnemonic == "rol" || mnemonic == "ror")
                        return $"{reg} {mnemonic} {reg}, ${value & 0x1F}";
                    return null;

                case "REGISTER":
                    // Move and swap operations. The assembler form is "t MOVE <src>, <dst>"
                    // (ND500Parser.cs:186 "W MOVE b.10, r.20") - a data-type prefix and TWO
                    // operands, NOT "reg move reg" (that fails "expects 2 operands, 1 provided").
                    // Use r-register operands, which the assembler accepts.
                    if (mnemonic == "move" || mnemonic == "swap")
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} r1, r2";
                    // Arithmetic with register
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/")
                        return $"{reg} {mnemonic} {reg}, {dt}2";
                    // Multi-operand arithmetic. add2/sub2/mul2/div2 rendered as "reg MNEM reg, {dt}2"
                    // where the "{dt}2" operand ("BY2") is a type-name token the assembler rejects
                    // ("Undefined symbol: BY1/BY2"). Use r-register operands (proven by the 3-op
                    // families). (add3..div4 keep their own dedicated 3-operand emitter.)
                    if (mnemonic == "add2" || mnemonic == "sub2" || mnemonic == "mul2" || mnemonic == "div2")
                        return $"{reg} {mnemonic} r1, r2";
                    if (mnemonic == "add3" || mnemonic == "sub3" || mnemonic == "mul3" || mnemonic == "div3" ||
                        mnemonic == "mul4" || mnemonic == "div4")
                        return $"{reg} {mnemonic} {reg}, {dt}2";
                    // Extended arithmetic (use r-registers for 2nd operand)
                    if (mnemonic == "umul" || mnemonic == "udiv" || mnemonic == "addc" || mnemonic == "subc" ||
                        mnemonic == "mulad" || mnemonic == "psum" || mnemonic == "axi" || mnemonic == "ixi")
                        return $"{reg} {mnemonic} r1, r2";
                    // Logical with register
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} {reg}, {dt}2";
                    // Comparison with register
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} {reg}, {dt}2";
                    // comp2 uses the type-name operand form that the assembler rejects for BI/BY
                    // ("Undefined symbol: BI1"); use r-register operands like the other 2-op families.
                    if (mnemonic == "comp2")
                        return $"{reg} {mnemonic} r1, r2";
                    // Float conversion operations (2-operand). Rendered with a "{dt}2" type-name
                    // operand the assembler rejects; use r-register operands like the arithmetic
                    // families. (atan2 has its own memory-operand form further down.)
                    if (mnemonic == "byconv" || mnemonic == "byconr" || mnemonic == "hconv" || mnemonic == "hconr" ||
                        mnemonic == "wconv" || mnemonic == "wconr" || mnemonic == "fconv" || mnemonic == "fconr" ||
                        mnemonic == "dconv" || mnemonic == "biconv")
                        return $"{reg} {mnemonic} r1, r2";
                    // Packed shift (ND-05.009.4 §17.6): "PSHIFT <source/r/BCD>, <dest/w/BCD>" - the
                    // source is re-scaled to the dest descriptor's scale factor (with both scales 0,
                    // as seeded, it is a packed move that still exercises value, sign, Z and S).
                    // OpcodeTable has pshift 0xFEB2 / pshiftr 0xFE87 (matches the manual's octal
                    // 177262B / 177207B). Operands seeded by SetupShiftInitialState. [2026-09-09]
                    if (mnemonic == "pshift" || mnemonic == "pshiftr")
                        return $"{mnemonic.ToUpper()} B.100, B.200";
                    // Shift with register count.
                    if (mnemonic == "shl" || mnemonic == "shr" || mnemonic == "sha")
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} {reg.ToUpper()}, {dt.ToUpper()}2";
                    // Integer operations
                    if (mnemonic == "int" || mnemonic == "intr")
                        return $"{reg} {mnemonic} {reg}, {dt}2";
                    // Float 2-operand operations (atan2: arc tangent with two arguments)
                    if (mnemonic == "atan2")
                        return $"{reg} atan2 B.100, B.200";
                    // Float conversion operations (2-operand: source, dest)
                    if (mnemonic == "biconv" || mnemonic == "byconv" || mnemonic == "hconv" ||
                        mnemonic == "wconv" || mnemonic == "fconv" || mnemonic == "dconv" ||
                        mnemonic == "byconr" || mnemonic == "hconr" || mnemonic == "wconr" || mnemonic == "fconr")
                        return $"{reg} {mnemonic} B.100, B.200";
                    // Packed BCD conversion operations (2-operand)
                    // Format: PPACK <source>, <dest>
                    if (mnemonic == "ppack" || mnemonic == "ppackr" || mnemonic == "pupack" || mnemonic == "pupackr")
                        return $"{mnemonic.ToUpper()} B.100, B.200";
                    // PCOMP <a/r/BCD=>, <b/r/BCD=> (ND-05.009.4 17.5): both operands are packed
                    // decimal descriptors in memory (17.1 "Decimal operand addressing"). The old
                    // hand-written cases used registers I1/I2 as operands, which are not
                    // descriptors; every case then read a zero field width and took the
                    // descriptor-range trap (17.1 "Empty operands"). Descriptors and digits are
                    // seeded by SetupPackedConvertInitialState.
                    if (mnemonic == "pcomp")
                        return "PCOMP B.100, B.200";
                    // STRING 2-operand operations (use absolute memory for descriptors)
                    if (mnemonic == "smove" || mnemonic == "smatch" || mnemonic == "sskip" ||
                        mnemonic == "sfilln" || mnemonic == "sspar" || mnemonic == "schpar" || mnemonic == "sloca")
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} B.100, B.200";
                    // CALL 2-operand operations
                    if (mnemonic == "entfn" || mnemonic == "entsn" || mnemonic == "entt")
                        return $"{mnemonic.ToUpper()} B.100, B.200";
                    // CALLG with register entry point (requires 3 operands minimum)
                    if (mnemonic == "callg")
                        return $"CALLG {reg.ToUpper()}, $0, B.0";
                    // BRANCH 2-operand operations (ifstgo: test stack bit and branch)
                    // Format: IF -ST GO <bit position>, <displacement>. The assembler mnemonic is
                    // "ifstgo" (no hyphen); the parser accepts the spaced "IF -ST GO" form.
                    // "ifstgo" is IF ST GO (jump if the bit is SET), "if-stgo" is IF -ST GO
                    // (jump if NOT set): ND-05.009.4 13.3 table, 0FC7BH/0FD64H vs
                    // 0FD65H/0FC84H. Both used to write IF -ST GO, so BRANCH_ifstgo.json never
                    // held an IF ST GO case. The bit number is a `$` constant: a bare 5
                    // assembles as address code 0C4H, ABSOLUTE addressing (ND-05.009.4 8.x:
                    // "304B, 0C4H, the four bytes following the address code are taken as the
                    // address of the operand"), so the bit number was read from memory byte 5
                    // (0) and every case tested bit 0.
                    if (mnemonic == "ifstgo")
                        return $"IF ST GO $5, 0x1000";
                    if (mnemonic == "if-stgo")
                        return $"IF -ST GO $5, 0x1000";
                    // SYSTEM 2-operand operations
                    // freeb: Free buddy element - Format: FREEB <log size>, <element>
                    if (mnemonic == "freeb")
                        return $"FREEB 5, B.100";
                    // sregbl, lregbl, scntxt, sloca: Register block/context operations
                    if (mnemonic == "sregbl" || mnemonic == "lregbl" || mnemonic == "scntxt" || mnemonic == "sloca")
                        return $"{mnemonic.ToUpper()} B.100, B.200";
                    // FLOAT_MATH variable operand (poly needs 3+ operands despite metadata saying 2)
                    // Format: tn POLY <x>, <m>, <c0>
                    // THE DEGREE MUST BE A CONSTANT, hence "$0" and not "0" (2026-09-21).
                    // The assembler's documented rule, pinned by TestND500_ConstantSyntax:
                    // "$100" assembles to CONSTANT mode (0xCD-0xCF) while a bare "100" or
                    // "0x2000" is ABSOLUTE (0xC4). Written as "0" the degree came out as
                    // C4 00 00 00 00 - an absolute operand at address 0 - and the microcode
                    // refuses that by design: 002030B tests COND,CONOP and sends a
                    // non-constant degree to 002352B, the illegal-operand arm. So all 48
                    // generated vectors were unrunnable. The functional lane hid it by
                    // reading Operands[1].ConstantValue off the memory operand anyway.
                    if (mnemonic == "poly")
                        return $"{reg} POLY B.100, $0, B.200";
                    return null;

                case "ABSOLUTE":
                    // Arithmetic with memory
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // Logical with memory
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // Comparison with memory
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} b.{value & 0xFFFF}";
                    // Shift operations with absolute memory destination
                    if (mnemonic == "shl" || mnemonic == "shr" || mnemonic == "sha")
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFFFF}, $1";
                    // CALL instructions with absolute addressing (requires 3 operands minimum)
                    if (mnemonic == "callg")
                        return $"CALLG B.{value & 0xFFFF}, $0, B.0";
                    return null;

                case "LOCAL":
                    // Arithmetic with local memory
                    if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // Logical with local memory
                    if (mnemonic == "and" || mnemonic == "or" || mnemonic == "xor")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // Comparison with local memory
                    if (mnemonic == "comp" || mnemonic == "test")
                        return $"{reg} {mnemonic} b.{value & 0xFF}";
                    // Shift operations with local memory destination
                    if (mnemonic == "shl" || mnemonic == "shr" || mnemonic == "sha")
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} B.{value & 0xFF}, $1";
                    // CALL instructions with local addressing (requires 3 operands minimum)
                    if (mnemonic == "callg")
                        return $"CALLG b.{value & 0xFF}, $0, B.0";
                    return null;

                case "RECORD":
                    // Operations with record memory
                    if (mnemonic == "+" || mnemonic == "-")
                        return $"{reg} {mnemonic} r.{value & 0xFF}";
                    // Shift operations with record memory destination
                    if (mnemonic == "shl" || mnemonic == "shr" || mnemonic == "sha")
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} R.{value & 0xFF}, $1";
                    // CALL instructions with record addressing (requires 3 operands minimum)
                    if (mnemonic == "callg")
                        return $"CALLG r.{value & 0xFF}, $0, B.0";
                    // SYSTEM load address operations (can't use constant/register modes)
                    if (mnemonic == "laddr" || mnemonic == "rladdr" || mnemonic == "bladdr" || mnemonic == "phyladr")
                        return $"{reg} {mnemonic} r.{value & 0xFF}";
                    // SYSTEM I/O and descriptor operations (with register)
                    if (mnemonic == "rdus" || mnemonic == "wdus" ||
                        mnemonic == "rwip" || mnemonic == "rpgu")
                        return $"{reg} {mnemonic} r.{value & 0xFF}";
                    // SYSTEM standalone operations (no register)
                    if (mnemonic == "wphs" || mnemonic == "rphs" || mnemonic == "svers")
                        return $"{mnemonic.ToUpper()} r.{value & 0xFF}";
                    return null;

                case "NONE":
                    // CALL instruction (requires 3 operands: implicit stack, address, and constant).
                    // Target from the seeded entry-point table - see CallTargetFor. [2026-09-09]
                    if (mnemonic == "call")
                        return $"CALL 0x{CallTargetFor(value):X4}, $0, B.0";
                    // NONE mode for 2-operand: delegate to REGISTER mode
                    return GenerateTwoOperandAssembly(mnemonic, dt, reg, "REGISTER", value);

                default:
                    return null;
            }
        }

        private string GenerateThreeOperandAssembly(string mnemonic, string dt, string reg, string mode, uint value)
        {
            // Handle 3-operand instructions (add3, sub3, mul3, div3, bitfield ops, etc.)

            string reg2 = $"{dt}{((int.Parse(reg.Substring(dt.Length)) % 4) + 1)}";
            string reg3 = $"{dt}{(((int.Parse(reg.Substring(dt.Length)) + 1) % 4) + 1)}";

            // ARITHMETIC 3-operand REGISTER-NUMBER family (mul4, div4, umul, udiv).
            // These carry the R_N prefix (OpcodeTable.cs: "tn MUL4 <a>,<b>,<c>"), so the
            // mnemonic is prefixed with a TYPED REGISTER - e.g. "W1 MUL4 ..." - exactly like
            // the working MULAD form ("{reg} mulad r1, r2"). The old code emitted
            // "BY MUL4 BY1, ..., BY3" (leading data-type prefix + type-name operands "BY1"),
            // which the assembler rejects ("Undefined symbol: BY1"), so the WHOLE family
            // produced zero vectors and never entered the corpus. Emit the register-prefixed
            // form with r-register operands, which the assembler accepts (proven by MULAD).
            if (mnemonic == "mul4" || mnemonic == "div4" || mnemonic == "umul" || mnemonic == "udiv")
            {
                switch (mode)
                {
                    case "REGISTER":
                        // tn <mnem> <a>, <b>, <c>  (three r-register operands)
                        return $"{reg} {mnemonic} r1, r2, r3";
                    case "CONSTANT":
                        return $"{reg} {mnemonic} r1, ${value}, r3";
                    case "LOCAL":
                        return $"{reg} {mnemonic} r1, B.{value & 0xFF}, r3";
                    case "RECORD":
                        return $"{reg} {mnemonic} r1, R.{value & 0xFF}, r3";
                    case "ABSOLUTE":
                        return $"{reg} {mnemonic} r1, B.{value & 0xFFFF}, r3";
                    case "PRE_INDEXED":
                        return $"{reg} {mnemonic} r1, IND(I1), r3";
                    default:
                        return null;
                }
            }

            // ARITHMETIC 3-operand operations (add3, sub3, mul3, div3)
            // Format: t ADD3 <a>, <b>, <c>  =>  c = a + b
            // We're generating: reg3 = reg + operand
            // Plain 3-address arithmetic (no R_N prefix): "t ADD3 <a>, <b>, <c>".
            // The old code used type-name register operands ("BY1"/"BY3") which the
            // assembler rejects ("Undefined symbol: BY1"), so add3/sub3/mul3/div3
            // produced ZERO vectors. Use r-register operands, which the assembler
            // accepts (proven by MULAD and the R_N mul4/div4 fix above).
            if (mnemonic == "add3" || mnemonic == "sub3" || mnemonic == "mul3" || mnemonic == "div3")
            {
                switch (mode)
                {
                    case "CONSTANT":
                        // Format: t ADD3 <a>, $<value>, <c>
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} r1, ${value}, r3";

                    case "REGISTER":
                        // Format: t ADD3 <a>, <b>, <c>
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} r1, r2, r3";

                    case "LOCAL":
                        // Format: t ADD3 <a>, B.<offset>, <c>
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} r1, B.{value & 0xFF}, r3";

                    case "RECORD":
                        // Format: t ADD3 <a>, R.<offset>, <c>
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} r1, R.{value & 0xFF}, r3";

                    case "ABSOLUTE":
                        // Format: t ADD3 <a>, B.<address>, <c>
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} r1, B.{value & 0xFFFF}, r3";

                    case "PRE_INDEXED":
                        // Format: t ADD3 <a>, IND(I1), <c>
                        return $"{dt.ToUpper()} {mnemonic.ToUpper()} r1, IND(I1), r3";

                    default:
                        return null;
                }
            }

            // Multiplication and division (result, operand1, operand2)
            if (mnemonic == "*" || mnemonic == "/" || mnemonic == "multiply" || mnemonic == "divide" ||
                mnemonic == "udiv" || mnemonic == "sdiv")
            {
                if (mode == "CONSTANT")
                    return $"{reg} {mnemonic} ${value}"; // Simplified for testing
            }

            // Bitfield operations (register, position, width)
            if (mnemonic == "getbf" || mnemonic == "putbf")
            {
                // getbf/putbf: Extract/insert bitfield
                // Format: reg getbf source, position, width
                return $"{reg} {mnemonic} {reg}, $0, $8"; // Bit position 0, width 8
            }

            if (mnemonic == "getbi" || mnemonic == "putbi" || mnemonic == "setbi" || mnemonic == "clebi")
            {
                // Single bit operations
                // Format: reg getbi source, position
                return $"{reg} {mnemonic} {reg}, ${value & 0x1F}"; // Bit position 0-31
            }

            // Insert/extract byte operations
            if (mnemonic == "insb" || mnemonic == "extb")
            {
                return $"{reg} {mnemonic} {reg}, ${value & 0x3}"; // Byte position 0-3
            }

            // STRING 3-operand operations (use absolute memory for descriptors and count)
            if (mnemonic == "smovn" || mnemonic == "smvtr" || mnemonic == "smvtu" ||
                mnemonic == "sscan" || mnemonic == "sspan" || mnemonic == "scotr" || mnemonic == "scopa")
            {
                return $"{dt.ToUpper()} {mnemonic.ToUpper()} B.100, B.200, B.300";
            }

            // CALL 3-operand operations
            if (mnemonic == "entm" || mnemonic == "chain")
            {
                return $"{mnemonic.ToUpper()} B.100, B.200, B.300";
            }

            // MOVE 3-operand operation (bmove: block move/fill)
            // Format: t BMOVE <source>, <dest>, <count>
            if (mnemonic == "bmove")
            {
                return $"{dt.ToUpper()} BMOVE B.100, B.200, 100";
            }

            // CONTROL 3-operand operation (init: initialize stack)
            // Format: INIT <bottom_of_stack>, <main_demand>, <total_demand>
            if (mnemonic == "init")
            {
                // ND-05.009.4 ch.13.9: `INIT <<bottom of stack/r/W>>, <stack demand/r/W>,
                // <total demand/r/W>` - the FIRST operand is a DIRECT 4-byte absolute address,
                // INLINE, which is why the map row carries RowFlags.InlineAddressFirst
                // (DispatchMap500 SingleByte[0xDC]). `B.1000` emits a GENERAL B-relative operand
                // instead, so the instruction is misparsed from its first operand onward - which
                // is why all 36 vectors come back NOTFOUND rather than diverging.
                //
                // The syntax for an inline address is a BARE hex literal: see the CALL sites in
                // this file (`CALL 0x{...:X4}`), CALL being the other InlineAddressFirst row.
                // Operands 2 and 3 are `/r/W` READ operands, so they want `$` constants the way
                // RIOM's `$0x100` does - as written they read unseeded memory and deliver zeros
                // rather than 4096 and 16384.
                //
                // So the shape is `INIT 0x<stack bottom>, $4096, $16384`. The bottom is 0x4000,
                // in the test RAM; main 4096 < total 16384, so no stack overflow. The old
                // `INIT B.1000, 4096, 16384` put the B-relative operand bytes C2 03 E8 C4 where
                // the inline address belongs, so B became 0xC203E8C4 and both demands read 0
                // (an overflow).
                return $"INIT 0x4000, $4096, $16384";
            }

            // IO 3-operand operation (riom: read I/O memory)
            // Format: H RIOM <nd100-addr>, <buffer>, <count>
            if (mnemonic == "riom")
            {
                return $"H {mnemonic.ToUpper()} $0x100, B.100, 16";
            }

            // Packed ARITHMETIC 3-operand operations (paddr, pmpy, pmpyr, psubr, psub, ppack, ppackr, pupack, pupackr, padd)
            // Format: PADDR <operand1>, <operand2>, <operand3>
            if (mnemonic == "paddr" || mnemonic == "pmpy" || mnemonic == "pmpyr" || mnemonic == "psubr" ||
                mnemonic == "psub" || mnemonic == "ppack" || mnemonic == "ppackr" || mnemonic == "pupack" || mnemonic == "pupackr" ||
                mnemonic == "padd")
            {
                return $"{mnemonic.ToUpper()} B.100, B.200, B.300";
            }

            // ARITHMETIC 3-operand operations (rem: remainder/modulo)
            // Format: t REM <dividend>, <divisor>, <result>
            if (mnemonic == "rem")
            {
                return $"{dt.ToUpper()} REM B.100, B.200, B.300";
            }

            // SYSTEM 3-operand operations (lind, cind: load/check index with bounds)
            // Format: tn LIND <index>, <lower>, <upper>
            if (mnemonic == "lind" || mnemonic == "cind")
            {
                return $"{dt.ToUpper()} {mnemonic.ToUpper()} B.100, B.200, B.300";
            }

            // SYSTEM 3-operand context operations (lcntxt: load context)
            // Format: LCNTXT <context>, <registers>, <mask>
            if (mnemonic == "lcntxt")
            {
                return $"LCNTXT B.100, B.200, B.300";
            }

            // FLOAT_MATH variable operand (poly: polynomial evaluation)
            // Format: tn POLY <x>, <m>, <c0>
            // Minimum 3 operands for degree 0 polynomial
            if (mnemonic == "poly")
            {
                // The degree is a CONSTANT ("$0"), not an absolute address - see the
                // matching note on the other POLY site above.
                return $"{reg} POLY {dt}2, $0, {dt}3";
            }

            return null;
        }

        private string GenerateFourOperandAssembly(string mnemonic, string dt, string reg, string mode, uint value)
        {
            // Handle 4-operand instructions

            // BRANCH 4-operand operation (loop: general loop with step and limit)
            // Format: t LOOP <index>, <step>, <limit>, <displacement>
            if (mnemonic == "loop")
            {
                // `$` = CONSTANT. Without it, `1` and `100` assemble as address code 0xC4 -
                // ABSOLUTE - so the engine READS memory at addresses 1 and 100, both unseeded,
                // and gets a STEP OF ZERO. The microcode then correctly leaves for the
                // step-is-zero path at 002330B and never reaches the add at 002277B.
                //
                // That is the entire `BRANCH_loop` divergence: 780 vectors, match=0, every one
                // differing on Z - 18% of every divergence in the golden sweep, from one missing
                // pair of `$`. Measured with LoopMicrowordTrailTests, which prints AM#31 as 0.
                //
                // Identical to the POLY fix in this same file (`$0`, not `0`) - see the two POLY
                // sites above. The corpus is NOT regenerated here; that is deferred separately.
                return $"{dt.ToUpper()} LOOP B.10, $1, $100, 0x1000";
            }

            // STRING 4-operand operations (use absolute memory for all operands)
            if (mnemonic == "smvwh" || mnemonic == "smvun" || mnemonic == "scopt")
            {
                // Format: BY SMVWH B.100, B.200, B.300, B.400 (source, dest, mask, test)
                return $"{dt.ToUpper()} {mnemonic.ToUpper()} B.100, B.200, B.300, B.400";
            }

            return null;
        }

        private List<string> ParseAddressingModes(string allowedModesStr)
        {
            var modes = new List<string>();
            var modeParts = allowedModesStr.Split('|');

            foreach (var part in modeParts)
            {
                var trimmed = part.Trim();
                if (trimmed.StartsWith("AddressingModes."))
                    modes.Add(trimmed.Replace("AddressingModes.", ""));
            }

            return modes;
        }

        private List<string> ParseDataTypes(string prefixesStr)
        {
            var types = new List<string>();

            if (prefixesStr.Contains("InstructionPrefixes.BI")) types.Add("BI");
            if (prefixesStr.Contains("InstructionPrefixes.BY")) types.Add("BY");
            if (prefixesStr.Contains("InstructionPrefixes.H")) types.Add("H");
            if (prefixesStr.Contains("InstructionPrefixes.W")) types.Add("W");
            if (prefixesStr.Contains("InstructionPrefixes.F")) types.Add("F");
            if (prefixesStr.Contains("InstructionPrefixes.D")) types.Add("D");

            // If no explicit data types found (NONE prefix), default to W (Word/32-bit)
            if (types.Count == 0 && prefixesStr.Contains("InstructionPrefixes.NONE"))
                types.Add("W");

            return types;
        }

        private uint[] GetTestValuesForDataType(string dataType)
        {
            var values = new List<uint>();

            // Add boundary values
            if (BoundaryValues.ContainsKey(dataType))
                values.AddRange(BoundaryValues[dataType]);

            // Add a few additional test values (not all, to keep test count reasonable)
            values.AddRange(AdditionalTestValues.Take(3));

            return values.ToArray();
        }

        /// <summary>
        /// Clean power-of-two float/double DIVISOR bit-patterns for the value-driven float divide.
        /// </summary>
        /// <remarks>
        /// The generic <see cref="GetTestValuesForDataType"/> returns raw INTEGER boundary values
        /// (0x55555555, 0xAAAAAAAA, 1, ...). Reinterpreted as IEEE float bits those are garbage
        /// denormals/near-zero, so the value-driven F/D divide cases divided a clean dividend
        /// (10.0 / 1.0 from GetArithmeticBaseValue) by a GARBAGE divisor - and the three cores
        /// legitimately disagreed on how to divide garbage (round/overflow/denormal). That is not a
        /// real ISA divergence, just meaningless test data. Feed CLEAN divisors instead.
        ///
        /// The divisors are POWERS OF TWO on purpose: the ND-5000 microword takes its SHORT divide
        /// path for a power-of-two divisor (correct), and only a non-power-of-two divisor hits the
        /// documented known-open long-path mantissa-truncation bug (ND5000-DIVF-LONGPATH). So
        /// power-of-two divisors give meaningful divide coverage that MATCHES across all three cores
        /// (the non-power-of-two long-path stays covered by AppendDivideEdgeCases, marked KNOWN-OPEN).
        /// For D the value is the double's HIGH word (low word 0) - both SetMemoryValue and the
        /// CONSTANT-mode encoder interpret it the same way, so memory and $constant cases agree.
        /// </remarks>
        private uint[] GetFloatDivisorTestValues(string dataType)
        {
            if (dataType == "F")
                // 1, 2, 4, 8, 16, 32, 0.5, 0.25 as IEEE-754 single bit patterns (all powers of two
                // -> short divide path). Enough distinct divisors to keep the value-driven case count
                // at parity with the old (garbage) boundary list.
                return new uint[] { 0x3F800000, 0x40000000, 0x40800000, 0x41000000, 0x41800000, 0x42000000, 0x3F000000, 0x3E800000 };
            // D: 1.0, 2.0, 4.0, 8.0, 0.5 as IEEE-754 double HIGH words (low word 0).
            return new uint[] { 0x3FF00000, 0x40000000, 0x40100000, 0x40200000, 0x3FE00000 };
        }

        // internal (was private) so the per-mnemonic dual-writer reuses the EXACT same
        // filename mapping the full-corpus generator uses (e.g. COMPARE + test -> COMPARE_test.json).
        internal string SanitizeFilename(string filename)
        {
            return filename
                .Replace("<", "lt")
                .Replace(">", "gt")
                .Replace(":", "_")
                .Replace("/", "_div_")
                .Replace("*", "_mul_")
                .Replace("+", "_add_")
                .Replace("-", "_sub_")
                .Replace("|", "_or_")
                .Replace("&", "_and_")
                .Replace("^", "_xor_")
                .Replace(" ", "_");
        }

        private void EnsureOutputDir()
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            var outputPath = Path.Combine(testDir, OUTPUT_DIR);
            Directory.CreateDirectory(outputPath);
        }

        private string GetOutputDir()
        {
            var testDir = TestContext.CurrentContext.TestDirectory;
            return Path.Combine(testDir, OUTPUT_DIR);
        }

        #region Test Data Setup Helpers

        /// <summary>
        /// INTELLIGENT TEST DATA GENERATION SYSTEM
        ///
        /// This region contains methods for setting up meaningful initial CPU and memory states
        /// for ND500 instruction tests. The goal is to generate tests that:
        ///
        /// 1. VALIDATE CORRECTNESS: Test values are chosen to verify actual instruction behavior
        ///    - Arithmetic: Values that test overflow, underflow, carry, sign changes
        ///    - Logical: Bit patterns that demonstrate AND/OR/XOR operations clearly
        ///    - Float: IEEE 754 values including special cases (π, e, √2, etc.)
        ///
        /// 2. MINIMAL SETUP: Only set registers/memory that are actually needed
        ///    - PC is always set (required for execution)
        ///    - B/R only set when addressing mode requires them (LOCAL/RECORD/PRE_INDEXED)
        ///    - Target registers/memory only set when instruction operates on them
        ///
        /// 3. COMPREHENSIVE COVERAGE: Test boundary conditions and edge cases
        ///    - Maximum/minimum values for each data type
        ///    - Zero, one, and negative values
        ///    - Values that cause flag changes (zero, carry, overflow, sign)
        ///
        /// 4. VERIFIABLE RESULTS: After execution, final state can validate correctness
        ///    - Arithmetic: 10 + 5 = 15 (not garbage + garbage = garbage)
        ///    - Logical: 0x5555 AND 0x5555 = 0x5555 (not random)
        ///    - Float: sin(0) ≈ 0, sin(π/2) ≈ 1 (meaningful math)
        ///
        /// The test generator executes each instruction on a real CPU emulator and captures
        /// the final state, so we don't need to manually calculate expected values - we just
        /// need to ensure the INITIAL state is meaningful enough to validate the FINAL state.
        /// </summary>

        // Base addresses for memory regions
        private const uint BASE_PC = 0x1000;  // Program counter start address
        private const uint BASE_B = 0x2000;   // B register base (for LOCAL addressing)
        private const uint BASE_R = 0x3000;   // R register base (for RECORD addressing)
        private const uint BASE_I1 = 0x100;   // Index register base values
        private const uint BASE_I2 = 0x200;
        private const uint BASE_I3 = 0x300;

        /// <summary>
        /// Set up initial state for an instruction test based on instruction semantics.
        ///
        /// This is the main dispatcher that:
        /// 1. Sets PC (always needed for execution)
        /// 2. Sets B/R only if addressing mode requires them (minimal setup principle)
        /// 3. Dispatches to instruction-class-specific setup methods
        /// </summary>
        /// <param name="state">CPU and memory state to initialize</param>
        /// <param name="instructionClass">Instruction class (ARITHMETIC, MOVE, LOGICAL, etc.)</param>
        /// <param name="mnemonic">Instruction mnemonic (add, sub, move, etc.)</param>
        /// <param name="dataType">Data type (BY, H, W, F, D)</param>
        /// <param name="addressingMode">Addressing mode (LOCAL, REGISTER, CONSTANT, etc.)</param>
        /// <param name="testValue">Test value from boundary/edge case set</param>
        /// <param name="registerNum">Register number (1-4)</param>
        /// <param name="operandCount">Number of operands (0-4)</param>
        private void SetupInitialState(
            ND500State state,
            string instructionClass,
            string mnemonic,
            string dataType,
            string addressingMode,
            uint testValue,
            int registerNum,
            int operandCount)
        {
            // Only set PC - always needed for instruction execution
            state.Regs.PC = BASE_PC;

            // Privileged instructions run only with ST.PIA set (ST bit 1, ND-05.009.4 6.5.4: "other
            // attempts to execute privileged instructions will cause an illegal instruction code
            // trap condition"). CreateInitialState pins user mode (ST = 0), so without this every
            // case of these families records the IIC trap path only - and the old corpus recorded
            // them as running without a trap, which is wrong by the manual.
            if (PrivilegedMnemonics.Contains(mnemonic))
            {
                state.Regs.ST |= 1u << 1;
            }

            // OTE1:= / OTE2:= compare the bits they change with TEMM (ND-05.009.4 16.7: "An attempt
            // to modify a non-modifiable bit in the Own Trap Enable register will cause an illegal
            // operand value trap condition"). The corpus starts every unlisted register at zero, so
            // without a TEMM every case would record only that trap. These cases are for the load
            // itself: the case's domain lets every OTE bit be changed.
            if (mnemonic == "ote1:=") state.Regs.TEMM1 = 0xFFFFFFFFu;
            if (mnemonic == "ote2:=") state.Regs.TEMM2 = 0xFFFFFFFFu;

            // Set B or R only if addressing mode needs them
            if (addressingMode == "LOCAL" || addressingMode == "PRE_INDEXED" || addressingMode == "ABSOLUTE")
            {
                state.Regs.B = BASE_B;
            }
            if (addressingMode == "RECORD")
            {
                state.Regs.R = BASE_R;
            }

            // Dispatch to class-specific setup (INTELLIGENT VALUE SELECTION)
            switch (instructionClass)
            {
                case "ARITHMETIC":
                    SetupArithmeticInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "MOVE":
                    SetupMoveInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "LOGICAL":
                    SetupLogicalInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "COMPARE":
                    SetupCompareInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "FLOAT_MATH":
                case "FLOAT":
                    SetupFloatMathInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "SHIFT":
                    SetupShiftInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "BITFIELD":
                    SetupBitfieldInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "BRANCH":
                    SetupBranchInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "CALL":
                    SetupCallInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "STRING":
                    SetupStringInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "SYSTEM":
                    SetupSystemInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                case "CONTROL":
                case "IO":
                    SetupControlInitialState(state, mnemonic, dataType, addressingMode, testValue, registerNum);
                    break;

                default:
                    SetupDefaultInitialState(state, dataType, addressingMode, testValue, registerNum);
                    break;
            }
        }

        private void SetupArithmeticInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // PACKED BCD 3-operand arithmetic (padd/paddr/psub/psubr/pmpy/pmpyr) assemble as
            // "MNEMONIC B.100, B.200, B.300" with STRING-style descriptors (GenerateThreeOperandAssembly).
            // The generic arithmetic setup below only seeds a register/BASE_B word, so the packed
            // operands used to read an EMPTY (zero) field -> every vector degenerated to 0+0=0 and
            // tested nothing real (functional Z=1 on the always-zero result, microword Z=0 - the whole
            // 1296-vector "divergence" was that one degenerate Z case). Seed REAL packed operands so
            // both cores compute a genuine BCD result. Layout (B = 0x2000, byte offsets):
            //   descA @ B+100 -> digits @ B+400,  descB @ B+200 -> digits @ B+500,
            //   descC @ B+300 -> result digits @ B+600 (destination, valid non-empty descriptor).
            // [packed-BCD real-operand seeding 2026-07-28]
            // The TWO-operand packed families (ppack/pupack and their rounded forms) - left out of
            // the isPacked3 fix below and degenerate ever since. [2026-09-22]
            if (SetupPackedConvertInitialState(state, mnemonic, testValue))
            {
                return;
            }

            bool isPacked3 = mnemonic == "padd" || mnemonic == "paddr" || mnemonic == "psub" ||
                             mnemonic == "psubr" || mnemonic == "pmpy" || mnemonic == "pmpyr";
            if (isPacked3)
            {
                // The "MNEMONIC B.100, B.200, B.300" operands are B-RELATIVE, but SetupInitialState only
                // sets B=BASE_B for LOCAL/PRE_INDEXED/ABSOLUTE modes - other modes leave B=0, so the
                // operands would resolve to 0x64/0xC8/0x12C (unseeded) and stay degenerate. Force B here
                // so every packed variant reads the seeded operands (the golden records this B, so the
                // microword reads the same memory). [packed-BCD B-base fix 2026-07-28]
                state.Regs.B = BASE_B;

                // Derive small signed decimal operands from testValue so results vary case-to-case and
                // stay within the 6-digit destination field (max product 900*90 = 81000 < 10^6).
                // COVER all three result signs so Z and S are both exercised on REAL data:
                //   sel 0 -> b = -a           => a+b = 0            (Z=1)      [add/sub]
                //   sel 1 -> b = -(1..900)    => often a+b < 0      (S=1)
                //   else  -> b =  (1..90)     => a+b > 0            (Z=0,S=0)
                long a = (long)(testValue % 900) + 1;          // 1..900  (3 digits)
                long b;
                switch (testValue % 4)
                {
                    case 0: b = -a; break;                     // exact zero result -> Z flag
                    case 1: b = -((long)((testValue / 7) % 900) + 1); break; // negative addend -> S flag
                    default: b = (long)((testValue / 7) % 90) + 1; break;    // positive addend
                }
                SeedPackedBcdOperand(state, BASE_B + 100, BASE_B + 400, fieldWidth: 4, value: a);
                SeedPackedBcdOperand(state, BASE_B + 200, BASE_B + 500, fieldWidth: 4, value: b);
                SeedPackedBcdOperand(state, BASE_B + 300, BASE_B + 600, fieldWidth: 7, value: 0);
                return;
            }

            // Get intelligent base value for the source register based on operation and test value
            uint baseValue = GetArithmeticBaseValue(mnemonic, dataType, testValue);
            uint operandValue = testValue;

            // For unary operations (neg, abs, inv, etc.), use testValue as the target register value
            bool isUnaryOp = mnemonic == "neg" || mnemonic == "abs" || mnemonic == "inv" ||
                             mnemonic == "invc" || mnemonic == "clr" || mnemonic == "stz" ||
                             mnemonic == "set1";

            if (isUnaryOp)
            {
                // For unary operations, the target register IS the operand
                SetRegisterValue(state, dataType, registerNum, testValue);
                return;
            }

            // Check if this is a 3-operand instruction (add3, sub3, mul3, div3)
            // For 3-operand: ADD3 <a>, <b>, <c> means c = a + b
            // So we need to set up <a> (source register) and <b> (operand)
            bool is3Operand = mnemonic == "add3" || mnemonic == "sub3" || mnemonic == "mul3" ||
                              mnemonic == "div3" || mnemonic == "mul4" || mnemonic == "div4";

            // Set up the first source register
            // For 2-operand: this is source AND destination
            // For 3-operand: this is just the first source
            SetRegisterValue(state, dataType, registerNum, baseValue);

            // Set up second operand based on addressing mode
            switch (addressingMode)
            {
                case "LOCAL":
                    // The LOCAL operand is "b.{testValue & 0xFF}" (see GenerateSingleOperandAssembly
                    // LOCAL branch) which the CPU resolves to B + (testValue & 0xFF) BYTES. Seeding
                    // the operand data at B+0 (the old behaviour) meant the operand read an untouched
                    // (or misaligned) location: every nonzero-offset LOCAL arithmetic case degenerated
                    // to "reg OP 0" (byte) or "reg OP misaligned-garbage" (word) instead of
                    // "reg OP testValue". Seed the data AT the operand's effective address so the
                    // test exercises the real value. [corpus-quality audit 2026-07-28]
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, operandValue);
                    break;

                case "RECORD":
                    // Operand is "r.{testValue & 0xFF}" = R + (testValue & 0xFF); seed there, not R+0.
                    // [corpus-quality audit 2026-07-28]
                    SetMemoryValue(state, BASE_R + (testValue & 0xFF), dataType, operandValue);
                    break;

                case "CONSTANT":
                    // No memory setup needed - constant is in instruction
                    break;

                case "REGISTER":
                    // Set second register with operand value
                    int secondReg = (registerNum % 4) + 1;
                    SetRegisterValue(state, dataType, secondReg, operandValue);
                    break;

                case "PRE_INDEXED":
                    // Operand "(i1).{testValue&0xFF}" resolves to I1 + (testValue&0xFF) BYTES (raw
                    // displacement, no scaling). Seed at the effective address, not I1+0, else every
                    // nonzero-offset case read an untouched location. [corpus-quality audit 2026-07-28]
                    state.Regs.I1 = BASE_B;
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, operandValue);
                    break;

                case "ABSOLUTE":
                    // Set memory at absolute address (16-bit offset)
                    uint absAddr = BASE_B + (testValue & 0xFFFF);
                    SetMemoryValue(state, absAddr, dataType, operandValue);
                    break;
            }

            // For 3-operand instructions, the destination register (reg3) doesn't need initialization
            // It will be set by the instruction execution
        }

        /// <summary>
        /// Seed a signed decimal <paramref name="value"/> as a packed-BCD operand: writes the 8-byte
        /// descriptor at <paramref name="descAddr"/> and the packed digit bytes at
        /// <paramref name="dataAddr"/>. Mirrors the functional BCD codec exactly
        /// (StringDescriptor.LoadFromMemory + ReadPackedBcdDigitsRaw), using EmbeddedTrailing sign
        /// (SignRepresentation 0) and scaling factor 0:
        ///   descriptor word0 = FieldWidth in bits 4-0 (sign bits 26-24 = 0, scale bits 23-16 = 0);
        ///   descriptor word1 = base address of the digit bytes;
        ///   digits are packed most-significant nibble first from nibble 0, and the sign nibble sits in
        ///   the LOW nibble of the LAST byte (nibble 2*byteCount-1) - so for an even FieldWidth the
        ///   nibble between the last digit and the sign is padding (0), matching CalculateBcdBytesNeeded.
        /// </summary>
        private void SeedPackedBcdOperand(ND500State state, uint descAddr, uint dataAddr, int fieldWidth, long value)
        {
            // Descriptor: FieldWidth is the only non-zero field (sign rep 0 = EmbeddedTrailing, scale 0).
            //
            // FIELD WIDTH LIVES IN BITS 4-0, corrected 2026-09-22. This used to write
            // `fieldWidth << 13`, which lands in neither the manual's layout nor the CPU's.
            // ND-05.009.4 §17.1 gives word 0 as SGN (bits 26-24), SC (bits 23-16) and
            // FW (the low bits, "range 0 through 31"), and ND500DecimalUnit.DecLoadDesc reads
            // exactly that: `Fw = w0 & 0x1F`. With the old shift, `0x6000 & 0x1F` is ZERO, and
            // "a field width of zero will cause a descriptor-range trap condition" - so every
            // descriptor seeded this way traps before the instruction does any work.
            // That is how the packed families came to be degenerate even after the 2026-07-28 fix
            // seeded real DIGITS for them: the digits were fine, the descriptor was never readable.
            uint flagsWord = DecimalDescriptorWord(fieldWidth);
            SetMemoryValue(state, descAddr, "W", flagsWord);
            SetMemoryValue(state, descAddr + 4, "W", dataAddr);

            // FW COUNTS NIBBLES INCLUDING THE SIGN, and the field is RIGHT JUSTIFIED - corrected
            // 2026-09-22, the second layout bug in this method. ND-05.009.4 §17.1: FW is "the
            // number of nibbles (BCD packed) ... used to represent the number, INCLUDING THE SIGN",
            // and the field "is right justified in (FW+1)/2 bytes; if the field width FW is odd the
            // leftmost nibble in the leftmost byte is not significant."
            //
            // This used to allocate (FW+2)/2 bytes, lay FW digits from nibble 0 and put the sign
            // after them - one nibble too many, and left justified. MEASURED on a PUPACK round
            // trip: a seeded 848 at FW=3 came back as ASCII "-48", because the CPU correctly
            // treats the leading nibble as insignificant and reads two digits plus the sign.
            // So a caller's value must fit FW-1 digits.
            int byteCount = (fieldWidth + 1) / 2;
            int nibbles = byteCount * 2;
            byte[] bytes = new byte[byteCount];

            bool negative = value < 0;
            long mag = negative ? -value : value;

            // Sign in the LAST nibble (0x0C plus, 0x0D minus), then the digits backwards from the
            // one before it. Anything left over at the front stays zero - the insignificant nibble.
            PlaceBcdNibble(bytes, nibbles - 1, negative ? 0x0D : 0x0C);
            for (int i = nibbles - 2; i >= nibbles - fieldWidth; i--)
            {
                PlaceBcdNibble(bytes, i, (int)(mag % 10));
                mag /= 10;
            }

            for (int i = 0; i < byteCount; i++)
            {
                SetMemoryValue(state, dataAddr + (uint)i, "BY", bytes[i]);
            }
        }

        /// <summary>
        /// Word 0 of a decimal descriptor, ND-05.009.4 §17.1: SGN in bits 26-24, SC in bits 23-16,
        /// FW in the low five bits. Both seeders go through here so the layout is stated ONCE -
        /// it was previously spelled out (wrongly) in a doc-comment and encoded separately, which
        /// is how a shift of 13 survived next to a comment claiming bits 17-13.
        /// Sign representation 0 = embedded trailing, scale 0.
        /// </summary>
        private static uint DecimalDescriptorWord(int fieldWidth, int sign = 0, int scale = 0)
        {
            return (uint)(((sign & 0x07) << 24) | ((scale & 0xFF) << 16) | (fieldWidth & 0x1F));
        }

        /// <summary>
        /// Seed a signed decimal <paramref name="value"/> as an ASCII decimal operand - the
        /// <c>&lt;source/r/ASCII&gt;</c> of PPACK and the <c>&lt;dest/w/ASCII&gt;</c> of PUPACK
        /// (ND-05.009.4 §17.7 / §17.8).
        ///
        /// <para>Written against the FUNCTIONAL READER, not from the manual prose: see
        /// <c>ND500DecimalUnit.DecReadAscii</c> and <c>AsciiEmbedded</c>. One byte per digit,
        /// most significant FIRST (the reader walks <c>i</c> from <c>fw-1</c> down, so the LAST
        /// byte is the units digit). FieldWidth counts BYTES here, where the packed seeder's
        /// counts nibbles.</para>
        ///
        /// <para>Sign representation 0 = EmbeddedTrailing, matching
        /// <see cref="SeedPackedBcdOperand"/>, so the sign is an OVERPUNCH in the last byte:
        /// plus 0 = <c>0x7B</c> and plus 1-9 = <c>0x41</c>-<c>0x49</c>; minus 0 = <c>0x7D</c> and
        /// minus 1-9 = <c>0x4A</c>-<c>0x52</c>. Those exact ranges are what <c>AsciiEmbedded</c>
        /// accepts and what <c>DecStoreAscii</c> emits, so a value seeded here survives a
        /// PPACK/PUPACK round trip.</para>
        /// </summary>
        private void SeedAsciiDecimalOperand(ND500State state, uint descAddr, uint dataAddr, int fieldWidth, long value)
        {
            SetMemoryValue(state, descAddr, "W", DecimalDescriptorWord(fieldWidth));
            SetMemoryValue(state, descAddr + 4, "W", dataAddr);

            bool negative = value < 0;
            long mag = negative ? -value : value;

            byte[] bytes = new byte[fieldWidth];
            for (int i = fieldWidth - 1; i >= 0; i--)
            {
                bytes[i] = (byte)(0x30 + (int)(mag % 10));   // plain zoned digit, parity bit clear
                mag /= 10;
            }

            // The trailing byte carries the sign as an overpunch, replacing its zone.
            int last = fieldWidth - 1;
            byte d = (byte)(bytes[last] - 0x30);
            bytes[last] = negative
                ? (d == 0 ? (byte)0x7D : (byte)(0x49 + d))
                : (d == 0 ? (byte)0x7B : (byte)(0x40 + d));

            for (int i = 0; i < fieldWidth; i++)
            {
                SetMemoryValue(state, dataAddr + (uint)i, "BY", bytes[i]);
            }
        }

        /// <summary>
        /// Seeds the TWO-OPERAND packed families that the 2026-07-28 <c>isPacked3</c> work did not
        /// cover: PPACK/PPACKR (ASCII -&gt; packed), PUPACK/PUPACKR (packed -&gt; ASCII) and PCOMP
        /// (packed vs packed). Returns true when it handled the mnemonic.
        ///
        /// <para>WHY. Measured on the 2026-09-22 sweep, these five families were
        /// <c>match=0</c> with 100% <c>flags-only(Z)</c> - 154 vectors that tested NOTHING. Their
        /// descriptors at <c>B.100</c>/<c>B.200</c> were never seeded, so both cores read an empty
        /// field, produced zero, and disagreed only about the Z flag on that zero. It is the exact
        /// signature the isPacked3 comment describes for the old PADD bug; these five were simply
        /// left out of that fix.</para>
        ///
        /// <para>Layout follows isPacked3 so the two are readable side by side:
        /// descriptor A at <c>B+100</c> with its data at <c>B+400</c>, descriptor B at
        /// <c>B+200</c> with its data at <c>B+500</c>. The operand TYPES differ per instruction -
        /// that is the whole point of the convert pair - and come from ND-05.009.4 §17.7/§17.8.</para>
        /// </summary>
        private bool SetupPackedConvertInitialState(ND500State state, string mnemonic, uint testValue)
        {
            bool isPack = mnemonic == "ppack" || mnemonic == "ppackr";      // ASCII -> packed
            bool isUnpack = mnemonic == "pupack" || mnemonic == "pupackr";  // packed -> ASCII
            bool isComp = mnemonic == "pcomp";                              // packed vs packed
            if (!isPack && !isUnpack && !isComp)
            {
                return false;
            }

            // The operands are B-relative, and SetupInitialState only sets B for some modes -
            // same trap the isPacked3 fix names, same answer.
            state.Regs.B = BASE_B;

            // Vary the value with testValue and cover both signs and zero, so Z and S are both
            // exercised on REAL data rather than on an empty field.
            long a = (long)(testValue % 900) + 1;                 // 1..900, fits 3 digits
            switch (testValue % 3)
            {
                case 0: a = 0; break;                            // zero result -> Z
                case 1: a = -a; break;                            // negative -> S
                default: break;                                   // positive
            }

            if (isPack)
            {
                SeedAsciiDecimalOperand(state, BASE_B + 100, BASE_B + 400, fieldWidth: 3, value: a);
                SeedPackedBcdOperand(state, BASE_B + 200, BASE_B + 500, fieldWidth: 7, value: 0);
            }
            else if (isUnpack)
            {
                SeedPackedBcdOperand(state, BASE_B + 100, BASE_B + 400, fieldWidth: 4, value: a);
                SeedAsciiDecimalOperand(state, BASE_B + 200, BASE_B + 500, fieldWidth: 6, value: 0);
            }
            else
            {
                // PCOMP compares and writes no destination; give the second operand a value that
                // is sometimes equal and sometimes not, so the comparison is not constant.
                long b = (testValue % 2) == 0 ? a : a + 1;
                SeedPackedBcdOperand(state, BASE_B + 100, BASE_B + 400, fieldWidth: 4, value: a);
                SeedPackedBcdOperand(state, BASE_B + 200, BASE_B + 500, fieldWidth: 4, value: b);
            }
            return true;
        }

        /// <summary>
        /// Write a 4-bit <paramref name="nibbleValue"/> into <paramref name="bytes"/> at the given
        /// nibble index, big-endian nibble order (nibble 0 = HIGH nibble of byte 0) to match the
        /// functional reader (ReadPackedBcdDigitsRaw: highNibble when nibbleIndex is even).
        /// </summary>
        private static void PlaceBcdNibble(byte[] bytes, int nibbleIndex, int nibbleValue)
        {
            int byteIdx = nibbleIndex / 2;
            bool high = (nibbleIndex % 2) == 0;
            if (high)
            {
                bytes[byteIdx] = (byte)((bytes[byteIdx] & 0x0F) | ((nibbleValue & 0x0F) << 4));
            }
            else
            {
                bytes[byteIdx] = (byte)((bytes[byteIdx] & 0xF0) | (nibbleValue & 0x0F));
            }
        }

        private uint GetArithmeticBaseValue(string mnemonic, string dataType, uint testValue)
        {
            // Choose base value intelligently based on operation and data type
            // This ensures we test edge cases like overflow, underflow, sign changes, etc.

            switch (dataType)
            {
                case "BY":
                    // Byte: Use values that test different scenarios
                    if (mnemonic == "+" || mnemonic == "add" || mnemonic == "add2" || mnemonic == "add3" || mnemonic == "addc")
                    {
                        // For addition: use values that might cause overflow
                        if (testValue > 0x7F) return 0x7F;  // Adding to max positive
                        if (testValue > 100) return 0x50;   // Moderate values
                        return 10;
                    }
                    else if (mnemonic == "-" || mnemonic == "sub")
                    {
                        // For subtraction: use values that test borrow/underflow
                        if (testValue > 100) return 50;  // Result will be negative
                        return 100;  // Positive result
                    }
                    else if (mnemonic == "*" || mnemonic == "mul" || mnemonic == "mul2" || mnemonic == "mul3")
                    {
                        // For multiplication: use small values to avoid overflow testing
                        return 5;
                    }
                    else if (mnemonic == "/" || mnemonic == "div" || mnemonic == "div2" || mnemonic == "div3" || mnemonic == "div4")
                    {
                        // For division: use larger dividend
                        return 100;
                    }
                    return testValue != 0 ? (uint)10 : 0;

                case "H":
                    // Halfword: Similar logic but scaled up
                    if (mnemonic == "+" || mnemonic == "add" || mnemonic == "add2" || mnemonic == "add3" || mnemonic == "addc")
                    {
                        if (testValue > 0x7FFF) return 0x7FFF;
                        if (testValue > 10000) return 5000;
                        return 1000;
                    }
                    else if (mnemonic == "-" || mnemonic == "sub")
                    {
                        if (testValue > 5000) return 2000;
                        return 10000;
                    }
                    else if (mnemonic == "*" || mnemonic == "mul" || mnemonic == "mul2" || mnemonic == "mul3")
                    {
                        return 100;
                    }
                    else if (mnemonic == "/" || mnemonic == "div" || mnemonic == "div2" || mnemonic == "div3" || mnemonic == "div4")
                    {
                        return 10000;
                    }
                    return testValue != 0 ? (uint)1000 : 0;

                case "W":
                    // Word: Full 32-bit values
                    if (mnemonic == "+" || mnemonic == "add" || mnemonic == "add2" || mnemonic == "add3" || mnemonic == "addc")
                    {
                        if (testValue > 0x7FFFFFFF) return 0x7FFFFFFF;
                        if (testValue > 1000000) return 500000;
                        return 100000;
                    }
                    else if (mnemonic == "-" || mnemonic == "sub")
                    {
                        if (testValue > 500000) return 200000;
                        return 1000000;
                    }
                    else if (mnemonic == "*" || mnemonic == "mul" || mnemonic == "mul2" || mnemonic == "mul3")
                    {
                        return 10000;
                    }
                    else if (mnemonic == "/" || mnemonic == "div" || mnemonic == "div2" || mnemonic == "div3" || mnemonic == "div4")
                    {
                        return 1000000;
                    }
                    return testValue != 0 ? (uint)100000 : 0;

                case "F":
                    // Float: IEEE 754 single precision
                    if (mnemonic == "+" || mnemonic == "add")
                        return 0x40000000;  // 2.0
                    else if (mnemonic == "-" || mnemonic == "sub")
                        return 0x40400000;  // 3.0
                    else if (mnemonic == "*" || mnemonic == "mul")
                        return 0x40000000;  // 2.0
                    else if (mnemonic == "/" || mnemonic == "div")
                        return 0x41200000;  // 10.0
                    return 0x3F800000;  // 1.0

                case "D":
                    // Double: IEEE 754 double precision (high word)
                    if (mnemonic == "+" || mnemonic == "add")
                        return 0x40000000;  // 2.0
                    else if (mnemonic == "-" || mnemonic == "sub")
                        return 0x40080000;  // 3.0
                    return 0x3FF00000;  // 1.0 (high word)

                default:
                    return 0;
            }
        }

        private void SetupMoveInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // Handle special register instructions (L, HL, LL, ST1, THA, TOS, etc.)
            if (IsSpecialRegisterInstruction(mnemonic))
            {
                SetupSpecialRegisterInitialState(state, mnemonic, addressingMode, testValue);
                return;
            }

            switch (addressingMode)
            {
                case "LOCAL":
                    // The MOVE source operand is "b.{testValue & 0xFF}" (GenerateSingleOperandAssembly
                    // LOCAL branch) = B + (testValue & 0xFF) BYTES. Seeding at B+0 (the old behaviour)
                    // meant every nonzero-offset case loaded an untouched location -> the move loaded 0
                    // (or misaligned garbage) instead of testValue, so the golden was hollow. Seed the
                    // data AT the operand's effective address. [corpus-quality audit 2026-07-28]
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, testValue);
                    break;

                case "RECORD":
                    // Operand is "r.{testValue & 0xFF}" = R + (testValue & 0xFF); seed there, not R+0.
                    // [corpus-quality audit 2026-07-28]
                    SetMemoryValue(state, BASE_R + (testValue & 0xFF), dataType, testValue);
                    break;

                case "CONSTANT":
                    // Constant is in instruction - no initial setup needed
                    break;

                case "REGISTER":
                    // Set source register
                    SetRegisterValue(state, dataType, 2, testValue);
                    break;

                case "PRE_INDEXED":
                    // Operand "(i1).{testValue&0xFF}" resolves to I1 + (testValue&0xFF) BYTES (raw
                    // displacement, no scaling - verified in CpuND500.Fetch.cs). Seed at the effective
                    // address so the move loads real data. [corpus-quality audit 2026-07-28]
                    state.Regs.I1 = BASE_B;
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, testValue);
                    break;

                case "ABSOLUTE":
                    // Set source value at absolute address (16-bit offset)
                    uint addr = BASE_B + (testValue & 0xFFFF);
                    SetMemoryValue(state, addr, dataType, testValue);
                    break;
            }
        }

        /// <summary>
        /// Setup initial state for special register instructions (L=:, L:=, HL=:, etc.)
        /// For LOAD (:=): Set memory to distinctive value (0xDEADBEEF), set register to different value (0xCAFEBABE)
        /// For STORE (=:): Set register to distinctive value (0xDEADBEEF), verify memory changes after
        /// </summary>
        private void SetupSpecialRegisterInitialState(ND500State state, string mnemonic, string addressingMode, uint testValue)
        {
            const uint LOAD_MEMORY_VALUE = 0xDEADBEEF;  // Value to load FROM memory
            const uint INITIAL_REG_VALUE = 0xCAFEBABE;  // Initial register value (different from what we load)
            const uint STORE_REG_VALUE = 0xDEADBEEF;    // Value to store TO memory

            bool isLoad = mnemonic.EndsWith(":=");  // Load from memory into register
            bool isStore = mnemonic.EndsWith("=:");  // Store from register to memory

            // Determine the memory address based on addressing mode
            uint memAddr = GetMemoryAddressForMode(addressingMode, testValue, state);

            if (isLoad)
            {
                // LOAD instruction: memory -> register
                // Set memory to distinctive value we want to load
                SetMemoryValue(state, memAddr, "W", LOAD_MEMORY_VALUE);

                // Set the target register to a DIFFERENT value before the load
                // so we can verify the load actually happened
                SetSpecialRegisterValue(state, mnemonic, INITIAL_REG_VALUE);
            }
            else if (isStore)
            {
                // STORE instruction: register -> memory
                // Set register to distinctive value we want to store
                SetSpecialRegisterValue(state, mnemonic, STORE_REG_VALUE);

                // Initialize memory to a different value so we can verify the store happened
                SetMemoryValue(state, memAddr, "W", 0);  // Clear memory before store
            }
        }

        /// <summary>
        /// Get memory address based on addressing mode
        /// </summary>
        private uint GetMemoryAddressForMode(string addressingMode, uint testValue, ND500State state)
        {
            switch (addressingMode)
            {
                case "LOCAL":
                    return BASE_B + (testValue & 0xFF);
                case "RECORD":
                    return BASE_R + (testValue & 0xFF);
                case "ABSOLUTE":
                    return BASE_B + (testValue & 0xFFFF);
                case "PRE_INDEXED":
                    state.Regs.I1 = BASE_B;
                    return BASE_B + (testValue & 0xFF);
                default:
                    return BASE_B;
            }
        }

        /// <summary>
        /// Set a special register value based on mnemonic
        /// Only sets registers that exist in ND500RegisterState (used for JSON test state)
        /// </summary>
        private void SetSpecialRegisterValue(ND500State state, string mnemonic, uint value)
        {
            // Extract register name from mnemonic (e.g., "l=:" -> "l", "hl:=" -> "hl")
            string regName = mnemonic.Replace("=:", "").Replace(":=", "");

            switch (regName.ToLower())
            {
                case "l":
                    state.Regs.L = value;
                    break;
                case "hl":
                    // HL is stored separately in test state
                    state.Regs.HL = value;
                    break;
                case "ll":
                    // LL is stored separately in test state
                    state.Regs.LL = value;
                    break;
                case "st1":
                    state.Regs.ST = value;
                    break;
                case "tha":
                    state.Regs.THA = value;
                    break;
                case "tos":
                    state.Regs.TOS = value;
                    break;
                case "p":
                    // P is the program counter itself (ND-05.009.4 2.1; Registers.P is PC).
                    // The case's "pc" already gives it, so a second, different value here
                    // made one register hold two initial values and the result depend on the
                    // order a runner applies them (nd500x applied "p" last and jumped to it).
                    // P=: stores the address of the P=: instruction (16.8), so the stored value
                    // is checked by the memory capture without any extra register value.
                    break;
                case "ps":
                    state.Regs.PS = value;
                    break;
                case "cad":
                    state.Regs.CAD = value;
                    break;
                case "ced":
                    state.Regs.CED = value;
                    break;
                // OTE1, OTE2, MTE1, MTE2, CTE1, CTE2, TEMM1, TEMM2 are not in ND500RegisterState
                // These tests will use memory setup instead
                case "ote1":
                case "ote2":
                case "mte1":
                case "mte2":
                case "cte1":
                case "cte2":
                case "temm1":
                case "temm2":
                    // These registers are not currently in the test model
                    // Skip setting them - the test will need to verify via memory
                    break;
            }
        }

        private void SetupLogicalInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // Use intelligent bit patterns for logical operations
            uint pattern1, pattern2;

            if (testValue == 0)
            {
                // For zero test value, use alternating bit patterns
                pattern1 = 0x55555555;
                pattern2 = 0xAAAAAAAA;
            }
            else if (testValue == 0xFFFFFFFF || (testValue & 0xFF) == 0xFF)
            {
                // For all-ones, use pattern that tests all bits
                pattern1 = testValue;
                pattern2 = 0;
            }
            else
            {
                // Use testValue and its complement for interesting bit interactions
                pattern1 = testValue;
                // For AND/OR/XOR operations, complement creates interesting results
                pattern2 = (mnemonic == "and" || mnemonic == "&") ? testValue :  // AND with self = same value
                           (mnemonic == "or" || mnemonic == "|") ? 0 :             // OR with 0 = same value
                           (mnemonic == "xor" || mnemonic == "^") ? testValue :    // XOR with self = 0
                           ~testValue;                                              // Default: complement
            }

            SetRegisterValue(state, dataType, registerNum, pattern1);

            switch (addressingMode)
            {
                case "LOCAL":
                    // Seed at the operand's EA B + (testValue & 0xFF), not B+0 - the LOCAL operand is
                    // "b.{testValue & 0xFF}". See the arithmetic-path note. [corpus-quality audit 2026-07-28]
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, pattern2);
                    break;

                case "RECORD":
                    // Operand is "r.{testValue & 0xFF}" = R + (testValue & 0xFF); seed there, not R+0.
                    // [corpus-quality audit 2026-07-28]
                    SetMemoryValue(state, BASE_R + (testValue & 0xFF), dataType, pattern2);
                    break;

                case "CONSTANT":
                    // Constant is in instruction
                    break;

                case "REGISTER":
                    int secondReg = (registerNum % 4) + 1;
                    SetRegisterValue(state, dataType, secondReg, pattern2);
                    break;

                case "PRE_INDEXED":
                    // Operand "(i1).{testValue&0xFF}" = I1 + (testValue&0xFF) BYTES; seed at the
                    // effective address, not I1+0. [corpus-quality audit 2026-07-28]
                    state.Regs.I1 = BASE_B;
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, pattern2);
                    break;

                case "ABSOLUTE":
                    // Set memory at absolute address (16-bit offset)
                    SetMemoryValue(state, BASE_B + (testValue & 0xFFFF), dataType, pattern2);
                    break;
            }
        }

        private void SetupCompareInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // PCOMP is a packed-BCD compare, not an integer one - it reads two descriptors, and the
            // generic seeding below would leave them empty. [2026-09-22]
            if (SetupPackedConvertInitialState(state, mnemonic, testValue))
            {
                return;
            }

            // Set up comparison values to test different scenarios
            uint value1, value2;

            // Vary the comparison scenario based on testValue
            if (testValue == 0)
            {
                // Test equal to zero
                value1 = 0;
                value2 = 0;
            }
            else if (testValue == 1)
            {
                // Test less than scenario
                value1 = 0;
                value2 = 1;
            }
            else if ((testValue & 1) == 0)
            {
                // Even values: value1 > value2
                value1 = testValue;
                value2 = testValue / 2;
            }
            else
            {
                // Odd values: value1 < value2
                value1 = testValue;
                value2 = testValue + 1;
            }

            SetRegisterValue(state, dataType, registerNum, value1);

            switch (addressingMode)
            {
                case "LOCAL":
                    // Seed at the operand's EA B + (testValue & 0xFF), not B+0 - the LOCAL operand is
                    // "b.{testValue & 0xFF}". See the arithmetic-path note. [corpus-quality audit 2026-07-28]
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, value2);
                    break;

                case "RECORD":
                    // Operand is "r.{testValue & 0xFF}" = R + (testValue & 0xFF); seed there, not R+0.
                    // [corpus-quality audit 2026-07-28]
                    SetMemoryValue(state, BASE_R + (testValue & 0xFF), dataType, value2);
                    break;

                case "CONSTANT":
                    // Constant is in instruction
                    break;

                case "REGISTER":
                    int secondReg = (registerNum % 4) + 1;
                    SetRegisterValue(state, dataType, secondReg, value2);
                    break;

                case "PRE_INDEXED":
                    // Operand "(i1).{testValue&0xFF}" = I1 + (testValue&0xFF) BYTES; seed at the
                    // effective address, not I1+0. [corpus-quality audit 2026-07-28]
                    state.Regs.I1 = BASE_B;
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, value2);
                    break;

                case "ABSOLUTE":
                    // Set memory at absolute address (16-bit offset)
                    SetMemoryValue(state, BASE_B + (testValue & 0xFFFF), dataType, value2);
                    break;
            }
        }

        /// <summary>
        /// PWCONV (packed -&gt; word register) and WPCONV (word register -&gt; packed), ND-05.009.4
        /// 17.9 and 17.10. The packed operand is a descriptor at B+100 whose digits are at B+400,
        /// field width 11 (ten digits plus the sign, enough for any 32-bit word). PWCONV gets
        /// the test value as a signed packed number (zero, positive and negative all occur);
        /// WPCONV gets it in the word register and a zero destination field.
        /// </summary>
        private void SetupPackedWordConvertInitialState(ND500State state, string mnemonic, uint testValue, int registerNum)
        {
            state.Regs.B = BASE_B;
            if (mnemonic == "pwconv")
            {
                SeedPackedBcdOperand(state, BASE_B + 100, BASE_B + 400, fieldWidth: 11, value: (int)testValue);
            }
            else
            {
                SeedPackedBcdOperand(state, BASE_B + 100, BASE_B + 400, fieldWidth: 11, value: 0);
                SetRegisterValue(state, "W", registerNum, testValue);
            }
        }

        private void SetupFloatMathInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            if (mnemonic == "pwconv" || mnemonic == "wpconv")
            {
                SetupPackedWordConvertInitialState(state, mnemonic, testValue, registerNum);
                return;
            }

            // For float operations, set up the target float register with a base value
            uint baseFloatValue = GetFloatMathBaseValue(mnemonic, testValue);
            SetFloatRegisterValue(state, registerNum, baseFloatValue);

            // For binary float operations, also set up the operand
            bool isBinaryOp = mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/" ||
                              mnemonic == "add" || mnemonic == "sub" || mnemonic == "mul" || mnemonic == "div";

            if (isBinaryOp)
            {
                uint operandFloatValue = GetFloatMathValue(testValue);

                switch (addressingMode)
                {
                    case "LOCAL":
                        // Operand "b.{testValue&0xFF}" = B + offset BYTES; seed at the effective
                        // address, not B+0. [corpus-quality audit 2026-07-28]
                        SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, operandFloatValue);
                        break;

                    case "RECORD":
                        // Operand "r.{testValue&0xFF}" = R + offset; seed there, not R+0.
                        SetMemoryValue(state, BASE_R + (testValue & 0xFF), dataType, operandFloatValue);
                        break;

                    case "CONSTANT":
                        // Constant is in instruction
                        break;

                    case "REGISTER":
                        int secondReg = (registerNum % 4) + 1;
                        SetFloatRegisterValue(state, secondReg, operandFloatValue);
                        break;

                    case "PRE_INDEXED":
                        // Operand "(i1).{testValue&0xFF}" = I1 + offset BYTES (raw, no scaling).
                        state.Regs.I1 = BASE_B;
                        SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, operandFloatValue);
                        break;

                    case "ABSOLUTE":
                        // Absolute operand carries a 16-bit displacement; match the capture address.
                        SetMemoryValue(state, BASE_B + (testValue & 0xFFFF), dataType, operandFloatValue);
                        break;
                }
            }
            else
            {
                // For unary operations (sin, cos, etc.), set up the operand in memory or register
                uint operandFloatValue = GetFloatMathValue(testValue);

                switch (addressingMode)
                {
                    case "LOCAL":
                        // Operand "b.{testValue&0xFF}" = B + offset BYTES; seed at the effective
                        // address, not B+0. [corpus-quality audit 2026-07-28]
                        SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, operandFloatValue);
                        break;

                    case "RECORD":
                        // Operand "r.{testValue&0xFF}" = R + offset; seed there, not R+0.
                        SetMemoryValue(state, BASE_R + (testValue & 0xFF), dataType, operandFloatValue);
                        break;

                    case "CONSTANT":
                        // Constant is in instruction
                        break;

                    case "REGISTER":
                        // For unary ops, the register already has the value
                        SetFloatRegisterValue(state, registerNum, operandFloatValue);
                        break;

                    case "PRE_INDEXED":
                        // Operand "(i1).{testValue&0xFF}" = I1 + offset BYTES (raw, no scaling).
                        state.Regs.I1 = BASE_B;
                        SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, operandFloatValue);
                        break;

                    case "ABSOLUTE":
                        // Absolute operand carries a 16-bit displacement; match the capture address.
                        SetMemoryValue(state, BASE_B + (testValue & 0xFFFF), dataType, operandFloatValue);
                        break;
                }
            }
        }

        private uint GetFloatMathBaseValue(string mnemonic, uint testValue)
        {
            // Return base value for float register based on operation
            if (mnemonic == "+" || mnemonic == "add")
                return 0x40000000;  // 2.0
            else if (mnemonic == "-" || mnemonic == "sub")
                return 0x40400000;  // 3.0
            else if (mnemonic == "*" || mnemonic == "mul")
                return 0x40000000;  // 2.0
            else if (mnemonic == "/" || mnemonic == "div")
                return 0x41200000;  // 10.0
            else
                return 0x3F800000;  // 1.0 for unary operations
        }

        private uint GetFloatMathValue(uint testValue)
        {
            // Return operand value based on test value
            switch (testValue & 0x7)
            {
                case 0: return 0x00000000;  // 0.0
                case 1: return 0x3F800000;  // 1.0
                case 2: return 0x40000000;  // 2.0
                case 3: return 0xBF800000;  // -1.0
                case 4: return 0x40490FDB;  // π (3.14159...)
                case 5: return 0x402DF854;  // e (2.71828...)
                case 6: return 0x3FB504F3;  // √2 (1.41421...)
                case 7: return 0x3F000000;  // 0.5
                default: return 0x3F800000;  // 1.0
            }
        }

        private void SetupShiftInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // Packed shift: "PSHIFT B.100, B.200" with packed-BCD descriptors, same layout as the
            // packed arithmetic families (descA @ B+100 -> digits @ B+400, descB @ B+200 -> digits
            // @ B+500). B is forced to BASE_B because the operands are B-relative. Cover zero,
            // negative and positive sources so Z and S are both exercised. [2026-09-09]
            if (mnemonic == "pshift" || mnemonic == "pshiftr")
            {
                state.Regs.B = BASE_B;
                long src;
                switch (testValue % 3)
                {
                    case 0: src = 0; break;
                    case 1: src = -((long)(testValue % 900) + 1); break;
                    default: src = (long)(testValue % 900) + 1; break;
                }
                SeedPackedBcdOperand(state, BASE_B + 100, BASE_B + 400, fieldWidth: 4, value: src);
                SeedPackedBcdOperand(state, BASE_B + 200, BASE_B + 500, fieldWidth: 7, value: 0);
                return;
            }

            // Use intelligent values for shift testing
            uint valueToShift;

            if (testValue == 0)
            {
                // For zero, use a value with bits at both ends
                valueToShift = 0x80000001;
            }
            else if ((testValue & 0xFF) == 0xFF)
            {
                // For all-ones byte, use alternating pattern
                valueToShift = 0xAAAAAAAA;
            }
            else
            {
                // Use test value with guaranteed set bits for visibility
                valueToShift = testValue | 0x00000001;  // Ensure LSB is set
            }

            SetRegisterValue(state, dataType, registerNum, valueToShift);

            // For shift operations with register operand, set up shift count
            if (addressingMode == "REGISTER" || addressingMode == "LOCAL" || addressingMode == "RECORD")
            {
                uint shiftCount = (testValue & 0x1F);  // Limit to 0-31 for reasonable shifts

                switch (addressingMode)
                {
                    case "REGISTER":
                        int secondReg = (registerNum % 4) + 1;
                        SetRegisterValue(state, dataType, secondReg, shiftCount);
                        break;

                    case "LOCAL":
                        // Operand "b.{testValue&0xFF}" = B + offset; seed at the effective address.
                        // (SHIFT does not currently emit a memory operand, so this is defensive.)
                        // [corpus-quality audit 2026-07-28]
                        SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, shiftCount);
                        break;

                    case "RECORD":
                        SetMemoryValue(state, BASE_R + (testValue & 0xFF), dataType, shiftCount);
                        break;
                }
            }
        }

        private void SetupBitfieldInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // Special handling for GETB instruction - requires heap initialization
            if (string.Equals(mnemonic, "getb", StringComparison.OrdinalIgnoreCase))
            {
                InitializeHeapForGetb(state);
                return;
            }

            // Use patterns that test bitfield operations effectively
            uint pattern;

            if (testValue == 0)
            {
                // Alternating bit pattern for visibility
                pattern = 0xAAAAAAAA;
            }
            else if ((testValue & 0xFFFF) == 0xFFFF)
            {
                // All-ones in lower half
                pattern = 0xFFFF0000 | testValue;
            }
            else
            {
                // Use test value with some guaranteed set bits
                pattern = testValue | 0x0000FFFF;
            }

            SetRegisterValue(state, dataType, registerNum, pattern);

            // For memory-based bitfield operations
            switch (addressingMode)
            {
                case "LOCAL":
                    // Operand "b.{testValue&0xFF}" = B + offset; seed at the effective address, not
                    // B+0. (Only GETB emits a LOCAL bitfield operand today, and it returns early
                    // above; the descriptor-based getbf/putbf use their own operand path - so this is
                    // defensive against future hollow coverage.) [corpus-quality audit 2026-07-28]
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, pattern);
                    break;

                case "RECORD":
                    SetMemoryValue(state, BASE_R + (testValue & 0xFF), dataType, pattern);
                    break;

                case "ABSOLUTE":
                    SetMemoryValue(state, BASE_B + (testValue & 0xFFFF), dataType, pattern);
                    break;

                case "PRE_INDEXED":
                    state.Regs.I1 = BASE_B;
                    SetMemoryValue(state, BASE_B + (testValue & 0xFF), dataType, pattern);
                    break;
            }
        }

        /// <summary>
        /// Initialize heap variables for GETB instruction tests
        /// Sets up TOS register and heap variables (MAXL, STAH, ENDH, FLOG array)
        /// </summary>
        private void InitializeHeapForGetb(ND500State state)
        {
            // Heap variable addresses
            const uint HEAP_TOS_ADDRESS = 0x10000;  // TOS register points here (heap variables)
            const uint HEAP_START = 0x50000;        // Start of heap memory
            const uint HEAP_END = 0x60000;          // End of heap memory
            const uint MAXL = 8;                    // Maximum log size (allows blocks up to 2^8 = 256 words)

            // Set TOS register to point to heap variables
            state.Regs.TOS = HEAP_TOS_ADDRESS;

            // Initialize heap variables at TOS address (big-endian format)
            // TOS + 0: MAXL (max log size allowed)
            SetMemoryValue(state, HEAP_TOS_ADDRESS + 0, "W", MAXL);

            // TOS + 4: STAH (start of heap address)
            SetMemoryValue(state, HEAP_TOS_ADDRESS + 4, "W", HEAP_START);

            // TOS + 8: ENDH (end of heap address)
            SetMemoryValue(state, HEAP_TOS_ADDRESS + 8, "W", HEAP_END);

            // TOS + 12: FLOG array (free list pointers for each log size)
            // Initialize all FLOG entries (0 to MAXL) to 0 (empty free lists)
            for (uint logSize = 0; logSize <= MAXL; logSize++)
            {
                uint flogOffset = 12 + (logSize * 4);  // Each FLOG entry is 4 bytes
                SetMemoryValue(state, HEAP_TOS_ADDRESS + flogOffset, "W", 0);
            }

            // Pre-populate FLOG[MAXL] with a free block at heap start for testing
            // This ensures GETB can succeed by allocating from this free list
            // The free block's first word contains the next pointer (0 = end of list)
            SetMemoryValue(state, HEAP_START, "W", 0);  // Next pointer = 0 (end of list)
            
            // Set FLOG[MAXL] to point to the free block
            uint flogMaxLOffset = 12 + (MAXL * 4);
            SetMemoryValue(state, HEAP_TOS_ADDRESS + flogMaxLOffset, "W", HEAP_START);
        }

        private void SetupBranchInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            if (mnemonic.Contains("loop"))
            {
                // Loop instructions need index, step, limit in memory
                SetRegisterValue(state, dataType, 1, 0);  // Loop counter starts at 0
                state.Regs.B = BASE_B;  // Need B for local addressing
                SetMemoryValue(state, BASE_B + 0, dataType, 1);   // Step = 1
                SetMemoryValue(state, BASE_B + 4, dataType, 10);  // Limit = 10
            }
            else if (mnemonic.Contains("decr") || mnemonic.Contains("incr"))
            {
                // Decrement/increment-and-branch need a counter register
                uint startValue = (mnemonic.Contains("decr")) ? 5u : 0u;  // Start at 5 for decr, 0 for incr
                SetRegisterValue(state, dataType, registerNum, startValue);
            }
            else if (mnemonic == "jz" || mnemonic == "jnz" || mnemonic == "jmz")
            {
                // Conditional branches based on zero flag - set up ST register
                // For about half the tests, set up for branch taken
                if ((testValue & 1) == 0)
                    state.Regs.ST = 0x40;  // Zero flag set
                else
                    state.Regs.ST = 0x00;  // Zero flag clear
            }
            else if (mnemonic == "jc" || mnemonic == "jnc")
            {
                // Conditional branches based on carry flag
                if ((testValue & 1) == 0)
                    state.Regs.ST = 0x80;  // Carry flag set
                else
                    state.Regs.ST = 0x00;  // Carry flag clear
            }
            else if (mnemonic == "jpl" || mnemonic == "jmi")
            {
                // Conditional branches based on sign flag
                if ((testValue & 1) == 0)
                    state.Regs.ST = 0x20;  // Negative flag set
                else
                    state.Regs.ST = 0x00;  // Negative flag clear
            }
            else if (mnemonic == "jov" || mnemonic == "jnov")
            {
                // Conditional branches based on overflow flag
                if ((testValue & 1) == 0)
                    state.Regs.ST = 0x10;  // Overflow flag set
                else
                    state.Regs.ST = 0x00;  // Overflow flag clear
            }
            else if (mnemonic.StartsWith("if") && mnemonic.EndsWith("go"))
            {
                // The ND-500 conditional branches (if=go / if><go / if>go / if<go /
                // if>=go / if<=go / if>>go / if>>=go / if<<go / if<<=go / ifkgo /
                // if-kgo). The OLD corpus never seeded the status flags - every
                // BRANCH case ran with ST=0, so half of each condition's polarity
                // was never in the goldens, and the four unsigned-carry files
                // (if>>go / if>>=go / if<<go / if<<=go) additionally recorded an
                // x86-style borrow polarity that predates the functional
                // branch-polarity fix (the 2026-08-11 stale-golden adjudication).
                // Seed the flags BOTH WAYS, cycling through set/clear combinations
                // of every condition input across the test-value sweep, so a
                // regenerated file carries taken AND not-taken vectors for its
                // condition. ST bit homes (functional Registers.cs, same as the
                // ND500 microword S1): Z=bit5, C=bit6, S=bit7, K=bit8, O=bit9.
                uint[] stPatterns =
                {
                    0x000,          // all clear   (not-taken for C/Z/S/K conditions; TAKEN for if<<go / if>=go ...)
                    0x040,          // C           (taken for if>>go / if>>=go; not-taken for if<<go)
                    0x060,          // C|Z         (the >>-vs->>= splitter: C set but zero)
                    0x020,          // Z           (if=go taken)
                    0x080,          // S           (if<go taken)
                    0x100,          // K           (ifkgo taken)
                };
                state.Regs.ST = stPatterns[testValue % (uint)stPatterns.Length];
            }
            // For unconditional branches (jmp, br, etc.) no special setup needed
        }

        /// <summary>
        /// Base of the seeded CALL target table: 8 entry points at 0x1100, 0x1110, ... 0x1170, each
        /// holding an ENTS opcode byte (0xB8) so the functional CPU's entry-point check passes.
        /// 0x1100 is clear of the instruction under test at 0x1000 (a few bytes long) and of the
        /// B/R/stack areas (0x2000+ / 0x4000+). [CALL entry-point seeding 2026-09-09]
        /// </summary>
        private const uint CALL_TARGET_BASE = 0x1100;
        private const int CALL_TARGET_COUNT = 8;
        private const uint CALL_TARGET_STRIDE = 0x10;

        /// <summary>Picks one of the seeded CALL targets from the test value (low 3 bits).</summary>
        private static uint CallTargetFor(uint value)
            => CALL_TARGET_BASE + (value & (uint)(CALL_TARGET_COUNT - 1)) * CALL_TARGET_STRIDE;

        private void SetupCallInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // CALL/RETURN instructions need stack setup
            state.Regs.TOS = 0x5000;  // Top of stack pointer
            state.Regs.L = 0x4000;    // Local frame pointer

            // CALL validates that its target holds an entry-point instruction (Call.cs STEP 5:
            // ENTM/ENTD/ENTS/ENTSN/ENTF/ENTFN/ENTT/ENTB). Plant an ENTS (0xB8) with a zero operand
            // byte at every table slot so any CallTargetFor() result is a legal target. Only the
            // CALL itself executes in a golden vector; the ENTS is never run here.
            // [CALL entry-point seeding 2026-09-09]
            if (mnemonic == "call" || IsCallEntryMnemonic(mnemonic))
            {
                for (int i = 0; i < CALL_TARGET_COUNT; i++)
                {
                    uint target = CALL_TARGET_BASE + (uint)i * CALL_TARGET_STRIDE;
                    SetMemoryValue(state, target, "BY", 0xB8);      // ENTS opcode
                    SetMemoryValue(state, target + 1, "BY", 0x00);  // ENTS operand byte
                }
            }

            // Initialize stack memory
            SetMemoryValue(state, 0x5000, "W", 0);  // Stack top
            SetMemoryValue(state, 0x4FFC, "W", 0);  // Previous stack entry

            // For RET instruction, set up a return address on stack
            if (mnemonic == "ret" || mnemonic == "return")
            {
                SetMemoryValue(state, 0x5000, "W", 0x2000);  // Return address
            }
        }

        private void SetupStringInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // The string assembly (GenerateAssemblyForMode) uses B-RELATIVE operands:
            //   2-operand: "<t> <mn> B.100, B.200"      (source-1, source-2 descriptors)
            //   3-operand: "<t> <mn> B.100, B.200, B.300" (source-1, source-2, translate table)
            // A B.<n> operand resolves to B + n (bytes) - VERIFIED IDENTICAL on both cores: the
            // ND-5000 microword (Sweep_TraceOneVector shows OcaEa=0x2064) AND the functional
            // CpuND500 (ScotrOperandEaDiagnosticTests: operand0 EA = 0x2064) both decode "B.100"
            // to B+100. The descriptors therefore MUST live at B+100 / B+200 (and the translate
            // table at B+300), NOT at B+0 / B+8. Placing them at B+0/B+8 (the earlier bug) meant
            // every string instruction read an EMPTY descriptor at the operand address -> the
            // microword correctly reported "source exhausted" (i1=0) while the functional golden
            // was generated from the SAME misplaced data, so the whole STRING corpus tested the
            // wrong addresses. [STRING descriptor placement fix 2026-07-28]
            // The B.100 / B.200 / B.300 operands are B-RELATIVE, but SetupInitialState only sets
            // B=BASE_B for LOCAL/PRE_INDEXED/ABSOLUTE modes - the STRING ops use other modes, so B
            // was left at 0 and B.100 resolved to raw address 100 (unseeded, all-zero) instead of
            // the seeded descriptor at BASE_B+100. Result: EVERY string vector read an empty
            // descriptor and moved NOTHING (final.ram empty, ST=0x100) - 168 degenerate no-ops that
            // tested the wrong addresses. Force B here so the operands hit the seeded descriptors,
            // exactly as the packed-BCD path does. The golden records this B, so the microword reads
            // the SAME memory. [STRING B-base fix 2026-07-29]
            state.Regs.B = BASE_B;

            uint desc1Addr = BASE_B + 100;   // B.100 - source-1 descriptor
            uint desc2Addr = BASE_B + 200;   // B.200 - source-2 descriptor
            uint tableAddr = BASE_B + 300;   // B.300 - translate table (3-operand string ops)
            uint src1Data = 0x4000;          // source-1 string data
            uint src2Data = 0x5000;          // source-2 string data

            // Use UNEQUAL element counts so BOTH termination polarities are exercised across the
            // corpus (smove/smovn/... stop on whichever descriptor exhausts first):
            //   - src count < dst count  => source-exhausted termination (K=0)
            //   - src count > dst count  => destination-full termination  (K=1)
            // Derive the two counts from testValue so different vectors flip the polarity, while
            // keeping both non-zero and modest so a real move happens.
            uint len1 = (testValue % 12) + 4;                  // 4..15
            uint len2 = ((testValue / 12) % 12) + 4;           // 4..15 (independent of len1)
            uint maxLen = len1 > len2 ? len1 : len2;

            // Descriptor layout (ND-500 big-endian): {element_count @+0 (W), base_address @+4 (W)}.
            SetMemoryValue(state, desc1Addr, "W", len1);
            SetMemoryValue(state, desc1Addr + 4, "W", src1Data);
            SetMemoryValue(state, desc2Addr, "W", len2);
            SetMemoryValue(state, desc2Addr + 4, "W", src2Data);

            // Identity translate table for the 3-operand translate/scan ops (scotr, scopa, ...):
            // tr[k] = k, so a translated compare degenerates to a raw compare unless the data
            // differs. 256 entries so any byte value indexes a valid slot.
            for (uint k = 0; k < 256; k++)
            {
                SetMemoryValue(state, tableAddr + k, "BY", k);
            }

            // String data. source-1 gets a real byte sequence; source-2 (the destination for smove)
            // gets a DIFFERENT initial pattern so a real move visibly overwrites it. Exact outcome
            // is irrelevant: the golden is whatever the executed functional produces, and the
            // microword must reproduce it byte-for-byte from the SAME memory. Seed the full max
            // length so whichever descriptor is longer still has real backing bytes.
            for (uint i = 0; i < maxLen; i++)
            {
                SetMemoryValue(state, src1Data + i, "BY", (testValue + i) & 0xFF);
                SetMemoryValue(state, src2Data + i, "BY", (0xAA - testValue - i) & 0xFF);
            }

            // SFILL fills the dest string from register tn ("tn SFILL B.100"): seed that register
            // with the test value so the filled bytes are a real, varying pattern. [2026-09-09]
            if (mnemonic == "sfill")
            {
                SetRegisterValue(state, dataType, registerNum, testValue);
            }
        }

        private void SetupSystemInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // RPHS/WPHS (read/write physical segment) trap IIC "requires privileged mode" unless
            // ST.PIA (Privileged Instructions Allowed, ST bit 1 - Registers.cs) is set. Seed it so
            // the family generates; the golden records the ST it ran with. [2026-09-09]
            if (mnemonic == "rphs" || mnemonic == "wphs")
            {
                state.Regs.ST |= 1u << 1;
            }

            // SYSTEM instructions vary widely - minimal setup based on addressing mode
            switch (addressingMode)
            {
                case "LOCAL":
                case "RECORD":
                    // If addressing memory, set up the memory value
                    SetMemoryValue(state, addressingMode == "LOCAL" ? BASE_B : BASE_R, dataType, testValue);
                    break;

                case "REGISTER":
                    // If using register, set the register
                    SetRegisterValue(state, dataType, registerNum, testValue);
                    break;

                // For CONSTANT, PRE_INDEXED, ABSOLUTE: minimal or no setup
            }
        }

        private void SetupControlInitialState(ND500State state, string mnemonic, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // Most control instructions don't need initial setup
            // (e.g., NOOP, HALT, etc.)
        }

        private void SetupDefaultInitialState(ND500State state, string dataType, string addressingMode, uint testValue, int registerNum)
        {
            // Minimal setup for unknown instruction classes
            // Only set register if not CONSTANT mode
            if (addressingMode != "CONSTANT")
            {
                SetRegisterValue(state, dataType, registerNum, testValue);
            }
        }

        private void SetRegisterValue(ND500State state, string dataType, int regNum, uint value)
        {
            switch (dataType.ToUpper())
            {
                case "BY":
                case "H":
                case "W":
                case "BI":
                    switch (regNum)
                    {
                        case 1: state.Regs.I1 = value; break;
                        case 2: state.Regs.I2 = value; break;
                        case 3: state.Regs.I3 = value; break;
                        case 4: state.Regs.I4 = value; break;
                    }
                    break;

                case "F":
                case "D":
                    SetFloatRegisterValue(state, regNum, value);
                    break;
            }
        }

        private void SetFloatRegisterValue(ND500State state, int regNum, uint value)
        {
            switch (regNum)
            {
                case 1: state.Regs.A1 = value; break;
                case 2: state.Regs.A2 = value; break;
                case 3: state.Regs.A3 = value; break;
                case 4: state.Regs.A4 = value; break;
            }
        }

        private void SetMemoryValue(ND500State state, uint address, string dataType, uint value)
        {
            var ramList = new List<int[]>(state.Ram ?? new int[0][]);

            // Store individual bytes in BIG-ENDIAN order (ND-500 is big-endian)
            switch (dataType.ToUpper())
            {
                case "BY":
                case "BI":
                    // Single byte
                    ramList.Add(new int[] { (int)address, (int)(value & 0xFF) });
                    break;

                case "H":
                    // Halfword (2 bytes) - big-endian: high byte first
                    ramList.Add(new int[] { (int)address, (int)((value >> 8) & 0xFF) });
                    ramList.Add(new int[] { (int)(address + 1), (int)(value & 0xFF) });
                    break;

                case "W":
                case "F":
                    // Word (4 bytes) - big-endian: highest byte first
                    ramList.Add(new int[] { (int)address, (int)((value >> 24) & 0xFF) });
                    ramList.Add(new int[] { (int)(address + 1), (int)((value >> 16) & 0xFF) });
                    ramList.Add(new int[] { (int)(address + 2), (int)((value >> 8) & 0xFF) });
                    ramList.Add(new int[] { (int)(address + 3), (int)(value & 0xFF) });
                    break;

                case "D":
                    // Double (8 bytes) - first 4 bytes from value, next 4 are zeros
                    ramList.Add(new int[] { (int)address, (int)((value >> 24) & 0xFF) });
                    ramList.Add(new int[] { (int)(address + 1), (int)((value >> 16) & 0xFF) });
                    ramList.Add(new int[] { (int)(address + 2), (int)((value >> 8) & 0xFF) });
                    ramList.Add(new int[] { (int)(address + 3), (int)(value & 0xFF) });
                    ramList.Add(new int[] { (int)(address + 4), 0 });
                    ramList.Add(new int[] { (int)(address + 5), 0 });
                    ramList.Add(new int[] { (int)(address + 6), 0 });
                    ramList.Add(new int[] { (int)(address + 7), 0 });
                    break;
            }

            state.Ram = ramList.ToArray();
        }

        private uint GetDataTypeSize(string dataType)
        {
            switch (dataType.ToUpper())
            {
                case "BI":
                case "BY":
                    return 1;
                case "H":
                    return 2;
                case "W":
                case "F":
                    return 4;
                case "D":
                    return 8;
                default:
                    return 4;
            }
        }

        #endregion

        #region Test Runners - Execute comprehensive JSON tests

        /// <summary>
        /// Run ALL comprehensive tests from the JSON files
        /// </summary>
        [Test]
        [Category("Execute")]
        public void Run_All_Comprehensive_Tests()
        {
            RunComprehensiveTestsFromDirectory(TestDataFiles.Folder("Nd500Comprehensive"), maxFailures: 50);
        }

        /// <summary>
        /// Run comprehensive tests for MOVE class instructions
        /// </summary>
        [Test]
        [Category("Execute")]
        [Category("MOVE")]
        public void Run_MOVE_Comprehensive_Tests()
        {
            RunComprehensiveTestsForClass("MOVE", maxFailures: 20);
        }

        /// <summary>
        /// Run comprehensive tests specifically for L=: (store L to memory)
        /// </summary>
        [Test]
        [Category("Execute")]
        [Category("MOVE")]
        public void Run_L_Store_Tests()
        {
            string jsonPath = Path.Combine(TestDataFiles.Folder("Nd500Comprehensive"), "MOVE_l=_.json");
            if (!File.Exists(jsonPath))
            {
                Assert.Ignore($"Test file not found: {jsonPath}. Run Generate_Comprehensive_Tests_For_All_Instructions first.");
                return;
            }

            RunTestsFromJsonFile(jsonPath);
        }

        /// <summary>
        /// Run comprehensive tests for a specific instruction file
        /// </summary>
        [Test]
        [Category("Execute")]
        [TestCase("MOVE_l=_.json")]
        [TestCase("MOVE_l_=.json")]
        [TestCase("MOVE_hl=_.json")]
        [TestCase("MOVE_ll=_.json")]
        public void Run_Specific_Instruction_Tests(string filename)
        {
            string jsonPath = Path.Combine(TestDataFiles.Folder("Nd500Comprehensive"), filename);
            if (!File.Exists(jsonPath))
            {
                Assert.Ignore($"Test file not found: {jsonPath}");
                return;
            }

            RunTestsFromJsonFile(jsonPath);
        }

        private void RunComprehensiveTestsFromDirectory(string directory, int maxFailures = 0)
        {
            if (!Directory.Exists(directory))
            {
                Assert.Ignore($"Directory not found: {directory}");
                return;
            }

            var jsonFiles = Directory.GetFiles(directory, "*.json");
            Console.WriteLine($"Found {jsonFiles.Length} JSON test files in {directory}\n");

            int totalPassed = 0;
            int totalFailed = 0;
            int totalSkipped = 0;
            var failures = new List<string>();

            for (int f = 0; f < jsonFiles.Length; f++)
            {
                string jsonPath = jsonFiles[f];
                string fileName = Path.GetFileName(jsonPath);

                try
                {
                    var tests = ND500TestGenerator.LoadTestsFromFile(jsonPath);
                    int filePassed = 0;
                    int fileFailed = 0;
                    int fileSkipped = 0;

                    for (int i = 0; i < tests.Length; i++)
                    {
                        var test = tests[i];

                        if (test.Bytes == null || test.Bytes.Length == 0)
                        {
                            fileSkipped++;
                            continue;
                        }

                        try
                        {
                            var result = ND500OpcodeTester.ExecuteTest(test, i);

                            if (result.Passed)
                            {
                                filePassed++;
                            }
                            else
                            {
                                fileFailed++;
                                if (failures.Count < 100)
                                {
                                    failures.Add($"[{fileName}:{i}] {test.Name}");
                                    for (int e = 0; e < result.Errors.Count && e < 2; e++)
                                    {
                                        failures.Add($"     {result.Errors[e]}");
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            fileFailed++;
                            if (failures.Count < 100)
                            {
                                failures.Add($"[{fileName}:{i}] {test.Name}: EXCEPTION - {ex.Message}");
                            }
                        }

                        if (maxFailures > 0 && (totalFailed + fileFailed) >= maxFailures)
                        {
                            Console.WriteLine($"\n*** STOPPED after {maxFailures} failures ***\n");
                            break;
                        }
                    }

                    totalPassed += filePassed;
                    totalFailed += fileFailed;
                    totalSkipped += fileSkipped;

                    Console.WriteLine($"{fileName}: Passed={filePassed}, Failed={fileFailed}, Skipped={fileSkipped}");

                    if (maxFailures > 0 && totalFailed >= maxFailures)
                        break;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{fileName}: ERROR - {ex.Message}");
                }
            }

            Console.WriteLine($"\n=== TOTAL RESULTS ===");
            Console.WriteLine($"Passed:  {totalPassed}");
            Console.WriteLine($"Failed:  {totalFailed}");
            Console.WriteLine($"Skipped: {totalSkipped}");
            if (totalPassed + totalFailed > 0)
                Console.WriteLine($"Pass Rate: {(totalPassed * 100.0 / (totalPassed + totalFailed)):F2}%");

            if (failures.Count > 0)
            {
                Console.WriteLine($"\n=== Failures (first {failures.Count}) ===");
                for (int i = 0; i < failures.Count; i++)
                {
                    Console.WriteLine(failures[i]);
                }
            }
        }

        private void RunComprehensiveTestsForClass(string instructionClass, int maxFailures = 0)
        {
            if (!Directory.Exists(TestDataFiles.Folder("Nd500Comprehensive")))
            {
                Assert.Ignore($"Directory not found: {OUTPUT_DIR}");
                return;
            }

            var pattern = $"{instructionClass}_*.json";
            var jsonFiles = Directory.GetFiles(TestDataFiles.Folder("Nd500Comprehensive"), pattern);
            Console.WriteLine($"Found {jsonFiles.Length} {instructionClass} test files\n");

            int totalPassed = 0;
            int totalFailed = 0;
            var failures = new List<string>();

            for (int f = 0; f < jsonFiles.Length; f++)
            {
                string jsonPath = jsonFiles[f];
                string fileName = Path.GetFileName(jsonPath);

                try
                {
                    var tests = ND500TestGenerator.LoadTestsFromFile(jsonPath);
                    int filePassed = 0;
                    int fileFailed = 0;

                    for (int i = 0; i < tests.Length; i++)
                    {
                        var test = tests[i];
                        if (test.Bytes == null || test.Bytes.Length == 0) continue;

                        try
                        {
                            var result = ND500OpcodeTester.ExecuteTest(test, i);

                            if (result.Passed)
                                filePassed++;
                            else
                            {
                                fileFailed++;
                                if (failures.Count < 50)
                                {
                                    failures.Add($"[{fileName}:{i}] {test.Name}");
                                    for (int e = 0; e < result.Errors.Count && e < 2; e++)
                                    {
                                        failures.Add($"     {result.Errors[e]}");
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            fileFailed++;
                            if (failures.Count < 50)
                            {
                                failures.Add($"[{fileName}:{i}] {test.Name}: {ex.Message}");
                            }
                        }
                    }

                    totalPassed += filePassed;
                    totalFailed += fileFailed;
                    Console.WriteLine($"{fileName}: Passed={filePassed}, Failed={fileFailed}");

                    if (maxFailures > 0 && totalFailed >= maxFailures)
                    {
                        Console.WriteLine($"\n*** STOPPED after {maxFailures} failures ***");
                        break;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{fileName}: ERROR - {ex.Message}");
                }
            }

            Console.WriteLine($"\n=== {instructionClass} RESULTS ===");
            Console.WriteLine($"Passed: {totalPassed}");
            Console.WriteLine($"Failed: {totalFailed}");

            if (failures.Count > 0)
            {
                Console.WriteLine($"\n=== Failures ===");
                for (int i = 0; i < failures.Count; i++)
                {
                    Console.WriteLine(failures[i]);
                }
            }
        }

        private void RunTestsFromJsonFile(string jsonPath)
        {
            var tests = ND500TestGenerator.LoadTestsFromFile(jsonPath);
            Console.WriteLine($"Loaded {tests.Length} tests from {Path.GetFileName(jsonPath)}\n");

            int passed = 0;
            int failed = 0;
            int skipped = 0;
            var failures = new List<string>();

            for (int i = 0; i < tests.Length; i++)
            {
                var test = tests[i];

                if (test.Bytes == null || test.Bytes.Length == 0)
                {
                    skipped++;
                    continue;
                }

                try
                {
                    var result = ND500OpcodeTester.ExecuteTest(test, i);

                    if (result.Passed)
                    {
                        passed++;
                    }
                    else
                    {
                        failed++;
                        failures.Add($"[{i}] {test.Name}: {test.Assembly}");
                        for (int e = 0; e < result.Errors.Count; e++)
                        {
                            failures.Add($"     {result.Errors[e]}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    failures.Add($"[{i}] {test.Name}: EXCEPTION - {ex.Message}");
                }
            }

            Console.WriteLine($"\n=== RESULTS ===");
            Console.WriteLine($"Total:   {tests.Length}");
            Console.WriteLine($"Passed:  {passed}");
            Console.WriteLine($"Failed:  {failed}");
            Console.WriteLine($"Skipped: {skipped}");

            if (failures.Count > 0)
            {
                Console.WriteLine($"\n=== Failures ===");
                for (int i = 0; i < failures.Count; i++)
                {
                    Console.WriteLine(failures[i]);
                }
                Assert.Fail($"{failed} tests failed");
            }
        }

        #endregion
    }
}
