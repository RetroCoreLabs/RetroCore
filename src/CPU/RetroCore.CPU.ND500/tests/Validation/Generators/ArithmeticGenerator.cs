//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND500.Tests.Models;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Generates test scenarios for ARITHMETIC class instructions
    /// Covers: +, -, *, /, neg, abs, incr, decr, add2-3, sub2-3, mul2-4, div2-4, etc.
    /// </summary>
    public class ArithmeticGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "ARITHMETIC";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "+":
                    scenarios.AddRange(GenerateAddScenarios(spec));
                    break;
                case "-":
                    scenarios.AddRange(GenerateSubScenarios(spec));
                    break;
                case "*":
                    scenarios.AddRange(GenerateMulScenarios(spec));
                    break;
                case "/":
                    scenarios.AddRange(GenerateDivScenarios(spec));
                    break;
                case "neg":
                    scenarios.AddRange(GenerateNegScenarios(spec));
                    break;
                case "abs":
                    scenarios.AddRange(GenerateAbsScenarios(spec));
                    break;
                case "incr":
                    scenarios.AddRange(GenerateIncrScenarios(spec));
                    break;
                case "decr":
                    scenarios.AddRange(GenerateDecrScenarios(spec));
                    break;
                case "add2":
                case "add3":
                    scenarios.AddRange(GenerateAddNScenarios(spec));
                    break;
                case "sub2":
                case "sub3":
                    scenarios.AddRange(GenerateSubNScenarios(spec));
                    break;
                case "mul2":
                case "mul3":
                case "mul4":
                    scenarios.AddRange(GenerateMulNScenarios(spec));
                    break;
                case "div2":
                case "div3":
                case "div4":
                    scenarios.AddRange(GenerateDivNScenarios(spec));
                    break;
                default:
                    // Placeholder for other arithmetic instructions
                    break;
            }

            return scenarios;
        }

        #region ADD (+) Scenarios

        private List<InstructionTestScenario> GenerateAddScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // ADD with positive constant - Basic test (small constant = 2 bytes)
            scenarios.Add(CreateScenario(
                "ADD_Positive",
                "Add positive constant to register",
                "W", "CONSTANT",
                "w1 + $50",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 150, st: 0)));

            // ADD resulting in zero (constant >= 100 = 3 bytes, CD prefix)
            // Note: $100 = decimal 100, 0xFFFFFF9C + 100 = 0
            scenarios.Add(CreateScenario(
                "ADD_ToZero",
                "Add that results in zero (negative + positive)",
                "W", "CONSTANT",
                "w1 + $100",
                CreateInitialState(i1: 0xFFFFFF9C), // -100
                CreateFinalState(0x1003, i1: 0, st: TestValueSets.ST_ZERO | TestValueSets.ST_CARRY)));

            // ADD with zero (small constant = 2 bytes)
            scenarios.Add(CreateScenario(
                "ADD_Zero",
                "Add zero to register (no change)",
                "W", "CONSTANT",
                "w1 + $0",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 100, st: 0)));

            // ADD large values (constant >= 256 = 4 bytes, CE prefix)
            // $10000 = decimal 10000 = 0x2710, 0x10000 + 0x2710 = 0x12710
            scenarios.Add(CreateScenario(
                "ADD_Large",
                "Add large values",
                "W", "CONSTANT",
                "w1 + $10000",
                CreateInitialState(i1: 0x10000),
                CreateFinalState(0x1004, i1: 0x12710, st: 0)));

            // ADD negative result (two's complement) - small constant = 2 bytes
            scenarios.Add(CreateScenario(
                "ADD_NegativeResult",
                "Add resulting in negative value",
                "W", "CONSTANT",
                "w1 + $1",
                CreateInitialState(i1: 0x7FFFFFFF), // Max positive
                CreateFinalState(0x1002, i1: 0x80000000, st: TestValueSets.ST_SIGN | TestValueSets.ST_OVERFLOW)));

            return scenarios;
        }

        #endregion

        #region SUB (-) Scenarios

        private List<InstructionTestScenario> GenerateSubScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // SUB basic positive (small constant < 100 = 2 bytes)
            scenarios.Add(CreateScenario(
                "SUB_Positive",
                "Subtract positive constant from register",
                "W", "CONSTANT",
                "w1 - $30",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 70, st: 0)));

            // SUB resulting in zero (constant >= 100 = 3 bytes)
            scenarios.Add(CreateScenario(
                "SUB_ToZero",
                "Subtract resulting in zero",
                "W", "CONSTANT",
                "w1 - $100",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1003, i1: 0, st: TestValueSets.ST_ZERO)));

            // SUB resulting in negative (constant >= 100 = 3 bytes)
            // 100 - 150 = -50 = 0xFFFFFFCE with SIGN flag
            scenarios.Add(CreateScenario(
                "SUB_Negative",
                "Subtract resulting in negative value",
                "W", "CONSTANT",
                "w1 - $150",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1003, i1: 0xFFFFFFCE, st: TestValueSets.ST_SIGN | TestValueSets.ST_CARRY)));

            // SUB zero (small constant = 2 bytes)
            scenarios.Add(CreateScenario(
                "SUB_Zero",
                "Subtract zero (no change)",
                "W", "CONSTANT",
                "w1 - $0",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 100, st: 0)));

            return scenarios;
        }

        #endregion

        #region MUL (*) Scenarios

        private List<InstructionTestScenario> GenerateMulScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // MUL basic (small constant = 2 bytes)
            scenarios.Add(CreateScenario(
                "MUL_Basic",
                "Multiply two small positive numbers",
                "W", "CONSTANT",
                "w1 * $10",
                CreateInitialState(i1: 5),
                CreateFinalState(0x1002, i1: 50, st: 0)));

            // MUL by zero (small constant = 2 bytes)
            scenarios.Add(CreateScenario(
                "MUL_ByZero",
                "Multiply by zero",
                "W", "CONSTANT",
                "w1 * $0",
                CreateInitialState(i1: 12345),
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO)));

            // MUL by one (small constant = 2 bytes)
            scenarios.Add(CreateScenario(
                "MUL_ByOne",
                "Multiply by one (identity)",
                "W", "CONSTANT",
                "w1 * $1",
                CreateInitialState(i1: 12345),
                CreateFinalState(0x1002, i1: 12345, st: 0)));

            // MUL larger values (constant >= 100 = 3 bytes)
            // $100 = decimal 100, 100 * 100 = 10000
            scenarios.Add(CreateScenario(
                "MUL_Large",
                "Multiply larger values",
                "W", "CONSTANT",
                "w1 * $100",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1003, i1: 10000, st: 0)));

            return scenarios;
        }

        #endregion

        #region DIV (/) Scenarios

        private List<InstructionTestScenario> GenerateDivScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // DIV basic
            scenarios.Add(CreateScenario(
                "DIV_Basic",
                "Divide evenly",
                "W", "CONSTANT",
                "w1 / $5",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 20, st: 0)));

            // DIV with remainder (truncates)
            scenarios.Add(CreateScenario(
                "DIV_WithRemainder",
                "Divide with remainder (truncates)",
                "W", "CONSTANT",
                "w1 / $3",
                CreateInitialState(i1: 10),
                CreateFinalState(0x1002, i1: 3, st: 0)));

            // DIV by one (identity)
            scenarios.Add(CreateScenario(
                "DIV_ByOne",
                "Divide by one (identity)",
                "W", "CONSTANT",
                "w1 / $1",
                CreateInitialState(i1: 12345),
                CreateFinalState(0x1002, i1: 12345, st: 0)));

            // DIV zero by non-zero
            scenarios.Add(CreateScenario(
                "DIV_ZeroByNonZero",
                "Divide zero by non-zero",
                "W", "CONSTANT",
                "w1 / $5",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO)));

            return scenarios;
        }

        #endregion

        #region NEG Scenarios

        private List<InstructionTestScenario> GenerateNegScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // NEG positive becomes negative
            scenarios.Add(CreateScenario(
                "NEG_Positive",
                "Negate positive number",
                "W", "REGISTER",
                "W1 NEG",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1001, i1: 0xFFFFFF9C, st: TestValueSets.ST_SIGN))); // -100

            // NEG negative becomes positive
            scenarios.Add(CreateScenario(
                "NEG_Negative",
                "Negate negative number",
                "W", "REGISTER",
                "W1 NEG",
                CreateInitialState(i1: 0xFFFFFF9C), // -100
                CreateFinalState(0x1001, i1: 100, st: 0)));

            // NEG zero stays zero
            // NEG(0) = ~0 + 1 = 0xFFFFFFFF + 1 = 0 with carry
            scenarios.Add(CreateScenario(
                "NEG_Zero",
                "Negate zero",
                "W", "REGISTER",
                "W1 NEG",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1001, i1: 0, st: TestValueSets.ST_ZERO | TestValueSets.ST_CARRY)));

            // NEG min value (overflow case)
            scenarios.Add(CreateScenario(
                "NEG_MinValue",
                "Negate minimum value (overflow)",
                "W", "REGISTER",
                "W1 NEG",
                CreateInitialState(i1: 0x80000000), // -2147483648
                CreateFinalState(0x1001, i1: 0x80000000, st: TestValueSets.ST_SIGN | TestValueSets.ST_OVERFLOW)));

            return scenarios;
        }

        #endregion

        #region ABS Scenarios

        private List<InstructionTestScenario> GenerateAbsScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // Encoding: W1 ABS => 08 FF (2 bytes)

            // ABS positive (no change) - 2 bytes
            scenarios.Add(CreateScenario(
                "ABS_Positive",
                "Absolute value of positive (no change)",
                "W", "REGISTER",
                "W1 ABS",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 100, st: 0)));

            // ABS negative becomes positive - 2 bytes
            scenarios.Add(CreateScenario(
                "ABS_Negative",
                "Absolute value of negative",
                "W", "REGISTER",
                "W1 ABS",
                CreateInitialState(i1: 0xFFFFFF9C), // -100
                CreateFinalState(0x1002, i1: 100, st: 0)));

            // ABS zero stays zero - 2 bytes
            scenarios.Add(CreateScenario(
                "ABS_Zero",
                "Absolute value of zero",
                "W", "REGISTER",
                "W1 ABS",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO)));

            // ABS min value (special case - overflow)
            scenarios.Add(CreateScenario(
                "ABS_MinValue",
                "Absolute value of min negative (overflow)",
                "W", "REGISTER",
                "W1 ABS",
                CreateInitialState(i1: 0x80000000), // -2147483648
                CreateFinalState(0x1002, i1: 0x80000000, st: TestValueSets.ST_SIGN | TestValueSets.ST_OVERFLOW)));

            return scenarios;
        }

        #endregion

        #region INCR Scenarios

        private List<InstructionTestScenario> GenerateIncrScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // INCR basic
            scenarios.Add(CreateScenario(
                "INCR_Basic",
                "Increment by 1",
                "W", "REGISTER",
                "W INCR I1",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 101, st: 0)));

            // INCR from zero
            scenarios.Add(CreateScenario(
                "INCR_FromZero",
                "Increment from zero",
                "W", "REGISTER",
                "W INCR I1",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1002, i1: 1, st: 0)));

            // INCR to zero (from -1)
            scenarios.Add(CreateScenario(
                "INCR_ToZero",
                "Increment from -1 to zero",
                "W", "REGISTER",
                "W INCR I1",
                CreateInitialState(i1: 0xFFFFFFFF), // -1
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO | TestValueSets.ST_CARRY)));

            // INCR overflow
            scenarios.Add(CreateScenario(
                "INCR_Overflow",
                "Increment max positive (overflow)",
                "W", "REGISTER",
                "W INCR I1",
                CreateInitialState(i1: 0x7FFFFFFF),
                CreateFinalState(0x1002, i1: 0x80000000, st: TestValueSets.ST_SIGN | TestValueSets.ST_OVERFLOW)));

            return scenarios;
        }

        #endregion

        #region DECR Scenarios

        private List<InstructionTestScenario> GenerateDecrScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // ND-500 carry convention on DECR/SUB/COMP: C=1 means NO borrow (value >= 1),
            // C=0 only when the decrement wraps below zero. Validated against the shared
            // cross-emulator corpus (49 Decr cases) and ND-500 Reference Manual page 2040 -
            // see the comment block in Instructions\ARITHMETIC\Decr.cs. The previous
            // Intel-style expectations here were inverted.

            // DECR basic (100 -> 99: no borrow -> C set)
            scenarios.Add(CreateScenario(
                "DECR_Basic",
                "Decrement by 1",
                "W", "REGISTER",
                "W DECR I1",
                CreateInitialState(i1: 100),
                CreateFinalState(0x1002, i1: 99, st: TestValueSets.ST_CARRY)));

            // DECR to zero (1 -> 0: no borrow -> C set, result zero -> Z set)
            scenarios.Add(CreateScenario(
                "DECR_ToZero",
                "Decrement to zero",
                "W", "REGISTER",
                "W DECR I1",
                CreateInitialState(i1: 1),
                CreateFinalState(0x1002, i1: 0, st: TestValueSets.ST_ZERO | TestValueSets.ST_CARRY)));

            // DECR from zero (0 -> 0xFFFFFFFF: wraps -> BORROW -> C clear, sign set)
            scenarios.Add(CreateScenario(
                "DECR_FromZero",
                "Decrement from zero (underflow)",
                "W", "REGISTER",
                "W DECR I1",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1002, i1: 0xFFFFFFFF, st: TestValueSets.ST_SIGN)));

            // DECR from min negative (0x80000000 -> 0x7FFFFFFF: signed overflow;
            // unsigned value >= 1 -> no borrow -> C set)
            scenarios.Add(CreateScenario(
                "DECR_Underflow",
                "Decrement min negative (overflow)",
                "W", "REGISTER",
                "W DECR I1",
                CreateInitialState(i1: 0x80000000),
                CreateFinalState(0x1002, i1: 0x7FFFFFFF, st: TestValueSets.ST_OVERFLOW | TestValueSets.ST_CARRY)));

            return scenarios;
        }

        #endregion

        #region Multi-operand Arithmetic Placeholders

        private List<InstructionTestScenario> GenerateAddNScenarios(InstructionSpec spec)
        {
            // Placeholder for ADD2, ADD3 - requires different assembly format
            return new List<InstructionTestScenario>();
        }

        private List<InstructionTestScenario> GenerateSubNScenarios(InstructionSpec spec)
        {
            // Placeholder for SUB2, SUB3 - requires different assembly format
            return new List<InstructionTestScenario>();
        }

        private List<InstructionTestScenario> GenerateMulNScenarios(InstructionSpec spec)
        {
            // Placeholder for MUL2, MUL3, MUL4 - requires different assembly format
            return new List<InstructionTestScenario>();
        }

        private List<InstructionTestScenario> GenerateDivNScenarios(InstructionSpec spec)
        {
            // Placeholder for DIV2, DIV3, DIV4 - requires different assembly format
            return new List<InstructionTestScenario>();
        }

        #endregion
    }
}
