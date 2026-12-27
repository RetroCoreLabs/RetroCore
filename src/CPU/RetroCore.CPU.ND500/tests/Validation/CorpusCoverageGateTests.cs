//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// SYNC-3: un-fakeable COVERAGE-GAP GATE for the conformance corpus.
//
// WHY THIS EXISTS: the microword CALLG-with-arguments bug (fixed 2026-08-10, commit 04215c62c)
// was invisible for one reason - the corpus had CALLG cases but ALL of them passed ZERO arguments
// and NONE asserted the return address. So the exact field the bug corrupted (the CALL/CALLG
// return address, in L) was checked by nothing. A value-level test (does L == X) only helps once
// the vector EXISTS. This gate sits one level up: it fails when the arg-passing return-address
// vectors are MISSING from the generator at all - the "0 vectors for this form" hole that a
// green test suite can hide. It generates the CALL-class scenarios in memory (no corpus file
// needed) so it is fast and CI-stable.
//
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.ND500.Tests.Validation.Generators;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Validation
{
    [TestFixture]
    public class CorpusCoverageGateTests
    {
        private static readonly string InstructionsJsonPath =
            Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "instructions.json");

        /// <summary>Build the CALL-class scenarios the generator would emit, in memory.</summary>
        private static List<ComprehensiveTestScenario> GenerateCallClassScenarios(string mnemonic)
        {
            var orchestrator = new ComprehensiveTestOrchestrator(InstructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveCallGenerator());
            orchestrator.LoadDatabase();
            return orchestrator.GenerateScenariosForMnemonic(mnemonic);
        }

        /// <summary>
        /// CALLG must have at least one ARGUMENT-PASSING vector that asserts the RETURN ADDRESS.
        /// This is the coverage that was missing when the microword CALLG-args bug shipped: every
        /// corpus CALLG case was zero-arg and asserted only PC. If someone removes the arg'd-CALLG
        /// vectors (CreateCallgOneArgScenario), this gate goes RED - the un-fakeable signal that the
        /// arg-passing return-address form is uncovered again.
        /// </summary>
        [Test]
        public void Corpus_Callg_HasArgumentPassingReturnAddressVector()
        {
            if (!File.Exists(InstructionsJsonPath))
                Assert.Ignore($"instructions.json not found next to the test binary: {InstructionsJsonPath}");

            List<ComprehensiveTestScenario> callg = GenerateCallClassScenarios("callg");
            Assert.That(callg, Is.Not.Empty, "the CALL generator produced no callg scenarios at all");

            // An arg-passing return-address vector = a CALLG scenario whose assembly passes at least
            // one MEMORY-operand argument (a `b.`/`r.` local/record operand, NOT `$0`) AND whose
            // expected end-state pins the return address (register 'l'). Both halves matter: without
            // the argument the return-address advance is trivial; without asserting 'l' the corpus
            // never checks the field the bug corrupts.
            int argVectors = 0;
            int argVectorsAssertingReturn = 0;
            for (int i = 0; i < callg.Count; i++)
            {
                ComprehensiveTestScenario s = callg[i];
                string asm = (s.Assembly ?? string.Empty).ToLowerInvariant();
                bool passesMemoryArg = asm.Contains("b.") || asm.Contains("r.");
                if (!passesMemoryArg) continue;
                argVectors++;
                if (s.ExpectedRegisters != null && s.ExpectedRegisters.ContainsKey("l"))
                    argVectorsAssertingReturn++;
            }

            Assert.That(argVectors, Is.GreaterThan(0),
                "COVERAGE GAP: no CALLG vector passes an argument. The microword CALLG-args bug "
                + "(fixed 04215c62c) was invisible for exactly this reason. Add an arg-passing "
                + "CALLG scenario in ComprehensiveCallGenerator (see CreateCallgOneArgScenario).");
            Assert.That(argVectorsAssertingReturn, Is.GreaterThan(0),
                "COVERAGE GAP: a CALLG vector passes an argument but NONE assert the return address "
                + "(expected register 'l'). The return address is the field the arg bug corrupts - "
                + "an arg'd CALLG vector that does not pin 'l' would not have caught it.");
        }
    }
}
