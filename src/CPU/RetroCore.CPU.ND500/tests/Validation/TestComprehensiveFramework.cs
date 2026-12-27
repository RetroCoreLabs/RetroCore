//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.ND500.Tests.Validation;
using RetroCore.CPU.ND500.Tests.Validation.Generators;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for the comprehensive test generation framework
    /// </summary>
    [TestFixture]
    public class TestComprehensiveFramework
    {
        private string _instructionsJsonPath;

        [SetUp]
        public void Setup()
        {
            _instructionsJsonPath = @"E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\ND500\Instructions\instructions.json";
        }

        [Test]
        public void EdgeCaseValues_ByteComprehensive_HasExpectedCount()
        {
            Assert.That(EdgeCaseValues.ByteComprehensive.Length, Is.GreaterThanOrEqualTo(10),
                "Byte edge cases should have at least 10 values");
        }

        [Test]
        public void EdgeCaseValues_WordComprehensive_IncludesEncodingBoundaries()
        {
            var values = EdgeCaseValues.WordComprehensive;

            // Check critical encoding boundaries
            Assert.That(values, Does.Contain(0x0000003Fu), "Should have max 6-bit (63)");
            Assert.That(values, Does.Contain(0x00000040u), "Should have min CD prefix (64)");
            Assert.That(values, Does.Contain(0x000000FFu), "Should have max CD prefix (255)");
            Assert.That(values, Does.Contain(0x00000100u), "Should have min CE prefix (256)");
            Assert.That(values, Does.Contain(0x0000FFFFu), "Should have max CE prefix (65535)");
            Assert.That(values, Does.Contain(0x00010000u), "Should have min CF prefix (65536)");
        }

        [Test]
        public void FlagCalculator_ForAdd_Zero_SetsZeroFlag()
        {
            uint flags = FlagCalculator.ForAdd(0, 0, "W");
            Assert.That(flags & FlagCalculator.ST_ZERO, Is.EqualTo(FlagCalculator.ST_ZERO),
                "0 + 0 should set ZERO flag");
        }

        [Test]
        public void FlagCalculator_ForAdd_Negative_SetsSignFlag()
        {
            // 0x80000000 + 0 = 0x80000000 (negative)
            uint flags = FlagCalculator.ForAdd(0x80000000, 0, "W");
            Assert.That(flags & FlagCalculator.ST_SIGN, Is.EqualTo(FlagCalculator.ST_SIGN),
                "Negative result should set SIGN flag");
        }

        [Test]
        public void FlagCalculator_ForAdd_Overflow_SetsOverflowFlag()
        {
            // 0x7FFFFFFF + 1 = overflow (positive + positive = negative)
            uint flags = FlagCalculator.ForAdd(0x7FFFFFFF, 1, "W");
            Assert.That(flags & FlagCalculator.ST_OVERFLOW, Is.EqualTo(FlagCalculator.ST_OVERFLOW),
                "Max positive + 1 should set OVERFLOW flag");
        }

        [Test]
        public void FlagCalculator_ForAdd_Carry_SetsCarryFlag()
        {
            // 0xFFFFFFFF + 1 = carry (unsigned overflow)
            uint flags = FlagCalculator.ForAdd(0xFFFFFFFF, 1, "W");
            Assert.That(flags & FlagCalculator.ST_CARRY, Is.EqualTo(FlagCalculator.ST_CARRY),
                "Max unsigned + 1 should set CARRY flag");
        }

        [Test]
        public void FlagCalculator_ForSub_Borrow_ClearsCarryFlag()
        {
            // ND-500 convention: C=1 means NO borrow (a >= b), C=0 means borrow (a < b)
            // 0 - 1 = borrow (0 < 1), so CARRY should be CLEARED
            uint flags = FlagCalculator.ForSub(0, 1, "W");
            Assert.That(flags & FlagCalculator.ST_CARRY, Is.EqualTo(0u),
                "0 - 1 should clear CARRY (borrow occurred) - ND-500 convention");
        }

        [Test]
        public void FlagCalculator_ForSub_NoBorrow_SetsCarryFlag()
        {
            // ND-500 convention: C=1 means NO borrow (a >= b), C=0 means borrow (a < b)
            // 1 - 0 = no borrow (1 >= 0), so CARRY should be SET
            uint flags = FlagCalculator.ForSub(1, 0, "W");
            Assert.That(flags & FlagCalculator.ST_CARRY, Is.EqualTo(FlagCalculator.ST_CARRY),
                "1 - 0 should set CARRY (no borrow) - ND-500 convention");
        }

        [Test]
        public void FlagCalculator_ForNegate_Zero_SetsZeroFlag()
        {
            uint flags = FlagCalculator.ForNegate(0, "W");
            Assert.That(flags & FlagCalculator.ST_ZERO, Is.EqualTo(FlagCalculator.ST_ZERO),
                "NEG(0) should set ZERO flag");
        }

        [Test]
        public void ComprehensiveArithmeticGenerator_GeneratesScenarios()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var db = InstructionSpecLoader.Load(_instructionsJsonPath);
            var generator = new ComprehensiveArithmeticGenerator();

            // Get ADD instruction variants
            var addVariants = InstructionSpecLoader.GetInstructionsByMnemonic(db, "+");
            Assert.That(addVariants.Count, Is.GreaterThan(0), "Should find ADD (+) variants");

            var scenarios = generator.GenerateForMnemonic("+", addVariants);
            Assert.That(scenarios.Count, Is.GreaterThan(50),
                $"ADD should generate many scenarios, got {scenarios.Count}");

            // Verify scenario structure
            var firstScenario = scenarios[0];
            Assert.That(firstScenario.Assembly, Is.Not.Null.And.Not.Empty, "Assembly should be set");
            Assert.That(firstScenario.InitialRegisters.ContainsKey("i1"), Is.True, "Should have initial I1");
            Assert.That(firstScenario.ExpectedRegisters.ContainsKey("i1"), Is.True, "Should have expected I1");
            Assert.That(firstScenario.ExpectedRegisters.ContainsKey("st"), Is.True, "Should have expected ST flags");
        }

        [Test]
        public void ComprehensiveArithmeticGenerator_DivByZero_ExpectsTrap()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var db = InstructionSpecLoader.Load(_instructionsJsonPath);
            var generator = new ComprehensiveArithmeticGenerator();

            var divVariants = InstructionSpecLoader.GetInstructionsByMnemonic(db, "/");
            if (divVariants.Count == 0)
            {
                Assert.Ignore("No DIV (/) variants found");
                return;
            }

            var scenarios = generator.GenerateForMnemonic("/", divVariants);

            // Find division by zero scenario
            ComprehensiveTestScenario divByZeroScenario = null;
            for (int i = 0; i < scenarios.Count; i++)
            {
                if (scenarios[i].ExpectedTrap == TrapType.DivisionByZero)
                {
                    divByZeroScenario = scenarios[i];
                    break;
                }
            }

            Assert.That(divByZeroScenario, Is.Not.Null, "Should have a division by zero trap scenario");
            Assert.That(divByZeroScenario.ValidateNoTrap, Is.False,
                "Trap scenario should not validate 'no trap'");
        }

        [Test]
        public void Orchestrator_LoadsDatabase()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(_instructionsJsonPath);
            orchestrator.LoadDatabase();

            Assert.That(orchestrator.Stats.TotalVariants, Is.EqualTo(1078),
                "Should have 1078 total variants");
            Assert.That(orchestrator.Stats.UniqueMnemonics, Is.EqualTo(241),
                "Should have 241 unique mnemonics");
        }

        [Test]
        public void Orchestrator_GeneratesArithmeticScenarios()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(_instructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveArithmeticGenerator());

            var scenarios = orchestrator.GenerateScenariosForClass("ARITHMETIC");

            Console.WriteLine($"Generated {scenarios.Count} ARITHMETIC scenarios");
            Assert.That(scenarios.Count, Is.GreaterThan(500),
                $"ARITHMETIC class should generate many scenarios, got {scenarios.Count}");

            Console.WriteLine(orchestrator.GetSummaryReport());
        }

        [Test]
        public void Orchestrator_GeneratesLogicalScenarios()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(_instructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveLogicalGenerator());

            var scenarios = orchestrator.GenerateScenariosForClass("LOGICAL");

            Console.WriteLine($"Generated {scenarios.Count} LOGICAL scenarios");
            Assert.That(scenarios.Count, Is.GreaterThan(100),
                $"LOGICAL class should generate many scenarios, got {scenarios.Count}");
        }

        [Test]
        public void Orchestrator_GeneratesShiftScenarios()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(_instructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveShiftGenerator());

            var scenarios = orchestrator.GenerateScenariosForClass("SHIFT");

            Console.WriteLine($"Generated {scenarios.Count} SHIFT scenarios");
            Assert.That(scenarios.Count, Is.GreaterThan(50),
                $"SHIFT class should generate scenarios, got {scenarios.Count}");
        }

        [Test]
        public void Orchestrator_GeneratesBranchScenarios()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(_instructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveBranchGenerator());

            var scenarios = orchestrator.GenerateScenariosForClass("BRANCH");

            Console.WriteLine($"Generated {scenarios.Count} BRANCH scenarios");
            Assert.That(scenarios.Count, Is.GreaterThan(50),
                $"BRANCH class should generate scenarios, got {scenarios.Count}");

            // Verify both-path testing (should have both taken and not-taken scenarios)
            int takenCount = 0;
            int notTakenCount = 0;
            for (int i = 0; i < scenarios.Count; i++)
            {
                if (scenarios[i].Tags.Contains("taken"))
                    takenCount++;
                if (scenarios[i].Tags.Contains("not_taken"))
                    notTakenCount++;
            }

            Console.WriteLine($"Branch taken scenarios: {takenCount}");
            Console.WriteLine($"Branch not taken scenarios: {notTakenCount}");
            Assert.That(takenCount, Is.GreaterThan(0), "Should have branch taken scenarios");
            Assert.That(notTakenCount, Is.GreaterThan(0), "Should have branch not taken scenarios");
        }

        [Test]
        public void Orchestrator_GeneratesMoveScenarios()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(_instructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveMoveGenerator());

            var scenarios = orchestrator.GenerateScenariosForClass("MOVE");

            Console.WriteLine($"Generated {scenarios.Count} MOVE scenarios");
            Assert.That(scenarios.Count, Is.GreaterThan(50),
                $"MOVE class should generate scenarios, got {scenarios.Count}");
        }

        [Test]
        public void Orchestrator_GeneratesCallScenarios()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(_instructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveCallGenerator());

            var scenarios = orchestrator.GenerateScenariosForClass("CALL");

            Console.WriteLine($"Generated {scenarios.Count} CALL scenarios");
            Assert.That(scenarios.Count, Is.GreaterThan(10),
                $"CALL class should generate scenarios, got {scenarios.Count}");
        }

        [Test]
        public void Orchestrator_GeneratesControlScenarios()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(_instructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveControlGenerator());

            var scenarios = orchestrator.GenerateScenariosForClass("CONTROL");

            Console.WriteLine($"Generated {scenarios.Count} CONTROL scenarios");
            Assert.That(scenarios.Count, Is.GreaterThan(5),
                $"CONTROL class should generate scenarios, got {scenarios.Count}");
        }

        [Test]
        public void Orchestrator_GeneratesAllRegisteredClasses()
        {
            if (!File.Exists(_instructionsJsonPath))
            {
                Assert.Ignore($"Instructions JSON not found at: {_instructionsJsonPath}");
                return;
            }

            var orchestrator = new ComprehensiveTestOrchestrator(_instructionsJsonPath);
            orchestrator.RegisterGenerator(new ComprehensiveArithmeticGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveLogicalGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveShiftGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveCompareGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveBranchGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveMoveGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveCallGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveControlGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveBitfieldGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveStringGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveFloatGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveIOGenerator());
            orchestrator.RegisterGenerator(new ComprehensiveSystemGenerator());

            var scenarios = orchestrator.GenerateAllScenarios();

            Console.WriteLine($"Generated {scenarios.Count} TOTAL scenarios from all registered classes");
            Assert.That(scenarios.Count, Is.GreaterThan(1000),
                $"Total scenarios should exceed 1000, got {scenarios.Count}");

            Console.WriteLine(orchestrator.GetSummaryReport());
        }
    }
}
