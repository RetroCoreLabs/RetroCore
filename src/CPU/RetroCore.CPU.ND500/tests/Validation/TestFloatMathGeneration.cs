//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Validation.Generators;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    /// <summary>
    /// Regression tests for the FLOAT_MATH generation pipeline.
    ///
    /// Background (2026-07-09 C-emulator alignment audit): the entire FLOAT_MATH
    /// class (SQRT/SIN/COS/FCONV/WCONR/POLY/...) silently vanished from
    /// the conformance corpus because the variant->datatype mapping treated the
    /// register-encoded variant number as a global BY/H/W/F/D index, so every
    /// F/D-guarded scenario builder returned an empty list. These tests pin the
    /// generator so that can never happen silently again.
    /// </summary>
    [TestFixture]
    [Category("Export")]
    public class TestFloatMathGeneration
    {
        private static readonly string InstructionsJsonPath =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "instructions.json");

        private ComprehensiveTestOrchestrator CreateOrchestrator()
        {
            if (!File.Exists(InstructionsJsonPath))
                Assert.Ignore($"Instructions JSON not found: {InstructionsJsonPath}");

            var orchestrator = new ComprehensiveTestOrchestrator(InstructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveFloatGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveArithmeticGenerator());
            return orchestrator;
        }

        [Test]
        public void Sqrt_GeneratesScenarios_ForFAndD()
        {
            ComprehensiveTestOrchestrator orchestrator = CreateOrchestrator();
            List<ComprehensiveTestScenario> scenarios = orchestrator.GenerateScenariosForMnemonic("sqrt");

            Console.WriteLine($"sqrt scenarios: {scenarios.Count}");
            for (int i = 0; i < Math.Min(scenarios.Count, 10); i++)
                Console.WriteLine($"  {scenarios[i].Name}: {scenarios[i].Assembly} (dt={scenarios[i].DataType})");

            Assert.That(scenarios.Count, Is.GreaterThan(0), "SQRT must generate scenarios (F and D variants)");

            bool hasF = false, hasD = false;
            for (int i = 0; i < scenarios.Count; i++)
            {
                if (scenarios[i].DataType == "F") hasF = true;
                if (scenarios[i].DataType == "D") hasD = true;
            }
            Assert.That(hasF, Is.True, "SQRT must generate F scenarios");
            Assert.That(hasD, Is.True, "SQRT must generate D scenarios");
        }

        [Test]
        public void FloatMathClass_GeneratesBeyondPwconv()
        {
            ComprehensiveTestOrchestrator orchestrator = CreateOrchestrator();
            List<ComprehensiveTestScenario> scenarios = orchestrator.GenerateScenariosForClass("FLOAT_MATH");

            var byMnemonic = new Dictionary<string, int>();
            var mnemonicOrder = new List<string>();
            for (int i = 0; i < scenarios.Count; i++)
            {
                string m = scenarios[i].Mnemonic ?? "(null)";
                if (!byMnemonic.TryGetValue(m, out int n))
                    mnemonicOrder.Add(m);
                byMnemonic[m] = n + 1;
            }

            Console.WriteLine($"FLOAT_MATH scenarios: {scenarios.Count}");
            for (int i = 0; i < mnemonicOrder.Count; i++)
                Console.WriteLine($"  {mnemonicOrder[i]}: {byMnemonic[mnemonicOrder[i]]}");

            // The historical failure mode: only pwconv/wpconv survived
            Assert.That(byMnemonic.ContainsKey("sqrt"), Is.True, "FLOAT_MATH class must include sqrt scenarios");
            Assert.That(byMnemonic.ContainsKey("fconv"), Is.True, "FLOAT_MATH class must include fconv scenarios");
        }

        [Test]
        public void Rem_GeneratesFloatOnlyScenarios()
        {
            ComprehensiveTestOrchestrator orchestrator = CreateOrchestrator();
            List<ComprehensiveTestScenario> scenarios = orchestrator.GenerateScenariosForMnemonic("rem");

            Console.WriteLine($"rem scenarios: {scenarios.Count}");
            for (int i = 0; i < Math.Min(scenarios.Count, 10); i++)
                Console.WriteLine($"  {scenarios[i].Name}: {scenarios[i].Assembly} (dt={scenarios[i].DataType})");

            Assert.That(scenarios.Count, Is.GreaterThan(0), "REM must generate scenarios");
            for (int i = 0; i < scenarios.Count; i++)
            {
                // Manual section 10.33: REM is float-only -- F and D, never BY/H/W
                Assert.That(scenarios[i].DataType, Is.EqualTo("F").Or.EqualTo("D"),
                    $"REM scenario {scenarios[i].Name} must be F or D, got {scenarios[i].DataType}");
            }
        }
    }
}
