//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for ARITHMETIC instruction class
    /// Generates tests for ALL variants with ALL edge cases
    /// Target: ~2,000 scenarios for 37 mnemonics, ~300 variants
    /// </summary>
    public class ComprehensiveArithmeticGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "ARITHMETIC";

        // Instruction size estimates for PC calculation
        private const int SIZE_SMALL_CONST = 2;  // Constant 0-63
        private const int SIZE_CD_CONST = 3;     // Constant 64-255 (CD prefix)
        private const int SIZE_CE_CONST = 4;     // Constant 256-65535 (CE prefix)
        private const int SIZE_CF_CONST = 6;     // Constant 65536+ (CF prefix)
        private const int SIZE_REGISTER = 2;     // Register operand
        private const int SIZE_UNARY = 1;        // Unary instruction (NEG, INV)
        private const int SIZE_UNARY_2BYTE = 2;  // 2-byte unary (ABS, INVC)

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                // Binary arithmetic with constant
                case "+":
                    scenarios.AddRange(GenerateAddScenarios(variant, dataType));
                    break;
                case "-":
                    scenarios.AddRange(GenerateSubScenarios(variant, dataType));
                    break;
                case "*":
                    scenarios.AddRange(GenerateMulScenarios(variant, dataType));
                    break;
                case "/":
                    scenarios.AddRange(GenerateDivScenarios(variant, dataType));
                    break;

                // Two-operand arithmetic (result in different register)
                case "add2":
                    scenarios.AddRange(GenerateAdd2Scenarios(variant, dataType));
                    break;
                case "sub2":
                    scenarios.AddRange(GenerateSub2Scenarios(variant, dataType));
                    break;
                case "mul2":
                    scenarios.AddRange(GenerateMul2Scenarios(variant, dataType));
                    break;
                case "div2":
                    scenarios.AddRange(GenerateDiv2Scenarios(variant, dataType));
                    break;

                // Three-operand arithmetic
                case "add3":
                    scenarios.AddRange(GenerateAdd3Scenarios(variant, dataType));
                    break;
                case "sub3":
                    scenarios.AddRange(GenerateSub3Scenarios(variant, dataType));
                    break;
                case "mul3":
                    scenarios.AddRange(GenerateMul3Scenarios(variant, dataType));
                    break;
                case "div3":
                    scenarios.AddRange(GenerateDiv3Scenarios(variant, dataType));
                    break;

                // Extended multiply/divide (double width result)
                case "mul4":
                    scenarios.AddRange(GenerateMul4Scenarios(variant, dataType));
                    break;
                case "div4":
                    scenarios.AddRange(GenerateDiv4Scenarios(variant, dataType));
                    break;

                // Unsigned multiply/divide
                case "umul":
                    scenarios.AddRange(GenerateUmulScenarios(variant, dataType));
                    break;
                case "udiv":
                    scenarios.AddRange(GenerateUdivScenarios(variant, dataType));
                    break;

                // Add/Subtract with carry
                case "addc":
                    scenarios.AddRange(GenerateAddcScenarios(variant, dataType));
                    break;
                case "subc":
                    scenarios.AddRange(GenerateSubcScenarios(variant, dataType));
                    break;

                // Remainder: NOT here -- REM is float-only (F/D) and is routed
                // directly from GenerateForMnemonic with its own variant mapping.

                // Unary arithmetic
                case "neg":
                    scenarios.AddRange(GenerateNegScenarios(variant, dataType));
                    break;
                case "abs":
                    scenarios.AddRange(GenerateAbsScenarios(variant, dataType));
                    break;
                case "inv":
                    scenarios.AddRange(GenerateInvScenarios(variant, dataType));
                    break;
                case "invc":
                    scenarios.AddRange(GenerateInvcScenarios(variant, dataType));
                    break;

                // Increment/Decrement
                case "incr":
                    scenarios.AddRange(GenerateIncrScenarios(variant, dataType));
                    break;
                case "decr":
                    scenarios.AddRange(GenerateDecrScenarios(variant, dataType));
                    break;

                // Integer conversion (float to int)
                case "int":
                    scenarios.AddRange(GenerateIntScenarios(variant, dataType));
                    break;
                case "intr":
                    scenarios.AddRange(GenerateIntrScenarios(variant, dataType));
                    break;

                // Power functions (float)
                case "axi":
                    scenarios.AddRange(GenerateAxiScenarios(variant, dataType));
                    break;

                // Index calculations
                case "ixi":
                    scenarios.AddRange(GenerateIxiScenarios(variant, dataType));
                    break;

                // Multiply-add
                case "mulad":
                    scenarios.AddRange(GenerateMuladScenarios(variant, dataType));
                    break;

                // Packed BCD arithmetic - handled by ComprehensiveBcdGenerator
                // These instructions require BCD descriptors in memory, not register operands
                // Removing from ArithmeticGenerator to avoid invalid tests
                case "padd":
                case "paddr":
                case "psub":
                case "psubr":
                case "pmpy":
                case "pmpyr":
                case "ppack":
                case "ppackr":
                case "pupack":
                case "pupackr":
                case "psum":
                    // Skip - BCD operations require proper descriptor setup
                    break;
            }

            // Add POST-INDEXED addressing mode tests for binary arithmetic operations
            // Tests loading operands from memory using indexed addressing
            if (mnemonic == "+" || mnemonic == "-" || mnemonic == "*" || mnemonic == "/")
            {
                scenarios.AddRange(GenerateAddressingModeArithmeticScenarios(variant, dataType, mnemonic));
            }

            return scenarios;
        }

        #region ADD (+) Scenarios

        private List<ComprehensiveTestScenario> GenerateAddScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string prefix = dataType.ToLowerInvariant();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test each edge case value as initial register value with various constants
            for (int i = 0; i < edgeCases.Length; i++)
            {
                uint initialValue = edgeCases[i];

                // Add zero (identity)
                scenarios.Add(CreateAddScenario(variant, dataType, initialValue, 0, "AddZero"));

                // Add one
                scenarios.Add(CreateAddScenario(variant, dataType, initialValue, 1, "AddOne"));

                // Add small constant (2-byte encoding)
                scenarios.Add(CreateAddScenario(variant, dataType, initialValue, 50, "AddSmall"));

                // Add CD-range constant (3-byte encoding, 64-255)
                scenarios.Add(CreateAddScenario(variant, dataType, initialValue, 100, "AddCD"));

                // Add CE-range constant (4-byte encoding, 256-65535) - only for H and W
                if (dataType != "BY")
                {
                    scenarios.Add(CreateAddScenario(variant, dataType, initialValue, 1000, "AddCE"));
                }

                // Add CF-range constant (6-byte encoding, 65536+) - only for W
                if (dataType == "W")
                {
                    scenarios.Add(CreateAddScenario(variant, dataType, initialValue, 100000, "AddCF"));
                }
            }

            // Pairwise edge case combinations - tests ALL combinations of edge cases
            // This dramatically increases test coverage for boundary value analysis
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int j = 0; j < edgeCases.Length; j++)
                {
                    uint val1 = edgeCases[i];
                    uint val2 = edgeCases[j];
                    // Only include val2 if it fits in constant encoding for this data type
                    uint maskedVal2 = EdgeCaseValues.MaskToSize(val2, dataType);
                    if (maskedVal2 <= 63) // 2-byte encoding limit
                    {
                        scenarios.Add(CreateAddScenario(variant, dataType, val1, maskedVal2, $"AddPair_{i}_{j}"));
                    }
                }
            }

            // Additional boundary constants for thorough encoding coverage
            uint[] additionalConstants = { 2, 3, 7, 15, 31, 62, 63, 64, 127, 128, 200, 255 };
            for (int i = 0; i < edgeCases.Length; i++)
            {
                uint initialValue = edgeCases[i];
                for (int c = 0; c < additionalConstants.Length; c++)
                {
                    uint constant = additionalConstants[c];
                    // Skip if constant too large for data type
                    if (dataType == "BY" && constant > 255) continue;
                    scenarios.Add(CreateAddScenario(variant, dataType, initialValue, constant, $"AddBoundary_{constant}"));
                }
            }

            // Overflow scenarios
            uint maxPos = EdgeCaseValues.GetMaxPositive(dataType);
            scenarios.Add(CreateAddScenario(variant, dataType, maxPos, 1, "AddOverflow_MaxPlusOne"));
            scenarios.Add(CreateAddScenario(variant, dataType, maxPos, maxPos, "AddOverflow_MaxPlusMax"));

            // Carry scenarios (unsigned overflow)
            uint maxUns = EdgeCaseValues.GetMaxUnsigned(dataType);
            scenarios.Add(CreateAddScenario(variant, dataType, maxUns, 1, "AddCarry_MaxPlusOne"));

            // Result zero scenarios
            scenarios.Add(CreateAddScenario(variant, dataType, 0, 0, "AddResultZero"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAddScenario(InstructionSpec variant, string dataType, uint initialValue, uint constant, string category)
        {
            string prefix = dataType.ToLowerInvariant();
            uint result = EdgeCaseValues.MaskToSize(initialValue + constant, dataType);
            uint flags = FlagCalculator.ForAdd(initialValue, constant, dataType);
            int instrSize = GetConstantInstructionSize(constant);
            uint nextPC = DefaultPC + (uint)instrSize;

            string assembly = $"{prefix}1 + ${constant}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Add_{category}_{initialValue:X}",
                Category = category,
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "+",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("add");
            scenario.Tags.Add(category.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SUB (-) Scenarios

        private List<ComprehensiveTestScenario> GenerateSubScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length; i++)
            {
                uint initialValue = edgeCases[i];

                // Subtract zero
                scenarios.Add(CreateSubScenario(variant, dataType, initialValue, 0, "SubZero"));

                // Subtract one
                scenarios.Add(CreateSubScenario(variant, dataType, initialValue, 1, "SubOne"));

                // Subtract small constant
                scenarios.Add(CreateSubScenario(variant, dataType, initialValue, 30, "SubSmall"));

                // Subtract equal (result zero)
                uint maskedInit = EdgeCaseValues.MaskToSize(initialValue, dataType);
                if (maskedInit <= 63) // Must fit in 2-byte encoding
                {
                    scenarios.Add(CreateSubScenario(variant, dataType, initialValue, maskedInit, "SubEqual"));
                }
            }

            // Pairwise edge case combinations for comprehensive coverage
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int j = 0; j < edgeCases.Length; j++)
                {
                    uint val1 = edgeCases[i];
                    uint val2 = edgeCases[j];
                    uint maskedVal2 = EdgeCaseValues.MaskToSize(val2, dataType);
                    if (maskedVal2 <= 63) // 2-byte encoding limit
                    {
                        scenarios.Add(CreateSubScenario(variant, dataType, val1, maskedVal2, $"SubPair_{i}_{j}"));
                    }
                }
            }

            // Additional boundary constants
            uint[] additionalConstants = { 2, 3, 7, 15, 31, 62, 63, 64, 127, 128, 200, 255 };
            for (int i = 0; i < edgeCases.Length; i++)
            {
                uint initialValue = edgeCases[i];
                for (int c = 0; c < additionalConstants.Length; c++)
                {
                    uint constant = additionalConstants[c];
                    if (dataType == "BY" && constant > 255) continue;
                    scenarios.Add(CreateSubScenario(variant, dataType, initialValue, constant, $"SubBoundary_{constant}"));
                }
            }

            // Negative result scenarios
            scenarios.Add(CreateSubScenario(variant, dataType, 50, 100, "SubNegativeResult"));

            // Borrow scenarios
            scenarios.Add(CreateSubScenario(variant, dataType, 0, 1, "SubBorrow_ZeroMinusOne"));

            // Overflow scenarios
            uint minNeg = EdgeCaseValues.GetMinNegative(dataType);
            scenarios.Add(CreateSubScenario(variant, dataType, minNeg, 1, "SubOverflow_MinMinusOne"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSubScenario(InstructionSpec variant, string dataType, uint initialValue, uint constant, string category)
        {
            string prefix = dataType.ToLowerInvariant();
            uint result = EdgeCaseValues.MaskToSize(initialValue - constant, dataType);
            uint flags = FlagCalculator.ForSub(initialValue, constant, dataType);
            int instrSize = GetConstantInstructionSize(constant);
            uint nextPC = DefaultPC + (uint)instrSize;

            string assembly = $"{prefix}1 - ${constant}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sub_{category}_{initialValue:X}",
                Category = category,
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "-",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("sub");
            scenario.Tags.Add(category.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region MUL (*) Scenarios

        private List<ComprehensiveTestScenario> GenerateMulScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Basic multiplication scenarios
            scenarios.Add(CreateMulScenario(variant, dataType, 0, 5, "MulZero"));
            scenarios.Add(CreateMulScenario(variant, dataType, 1, 5, "MulOne"));
            scenarios.Add(CreateMulScenario(variant, dataType, 5, 0, "MulByZero"));
            scenarios.Add(CreateMulScenario(variant, dataType, 5, 1, "MulByOne"));
            scenarios.Add(CreateMulScenario(variant, dataType, 3, 4, "MulSmall"));
            scenarios.Add(CreateMulScenario(variant, dataType, 10, 10, "MulSquare"));

            // Comprehensive edge case * small constant tests
            uint[] mulConstants = { 0, 1, 2, 3, 5, 7, 10, 15, 16, 31, 32, 63 };
            for (int i = 0; i < edgeCases.Length; i++)
            {
                uint initialValue = edgeCases[i];
                for (int c = 0; c < mulConstants.Length; c++)
                {
                    uint constant = mulConstants[c];
                    scenarios.Add(CreateMulScenario(variant, dataType, initialValue, constant, $"MulEdge_{i}_by_{constant}"));
                }
            }

            // Pairwise edge case combinations (subset for multiplication)
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int j = 0; j < edgeCases.Length; j++)
                {
                    uint val1 = edgeCases[i];
                    uint val2 = edgeCases[j];
                    uint maskedVal2 = EdgeCaseValues.MaskToSize(val2, dataType);
                    if (maskedVal2 <= 63) // 2-byte encoding limit
                    {
                        scenarios.Add(CreateMulScenario(variant, dataType, val1, maskedVal2, $"MulPair_{i}_{j}"));
                    }
                }
            }

            // Overflow scenarios. The name carries the data type and the variant: without them
            // every type and variant produced the same name "Mul_MulOverflow_1000" for different
            // cases, so no case could be found by its name.
            scenarios.Add(CreateMulScenario(variant, dataType, 0x1000, 0x1000, $"MulOverflow_{dataType}_V{variant.VariantNumber}"));
            uint maxPos = EdgeCaseValues.GetMaxPositive(dataType);
            scenarios.Add(CreateMulScenario(variant, dataType, maxPos, 2, "MulMaxPosBy2"));
            scenarios.Add(CreateMulScenario(variant, dataType, maxPos, maxPos, "MulMaxPosSquared"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateMulScenario(InstructionSpec variant, string dataType, uint initialValue, uint constant, string category)
        {
            string prefix = dataType.ToLowerInvariant();
            // Mask operands to data type first (CPU does this)
            uint maskedInit = EdgeCaseValues.MaskToSize(initialValue, dataType);
            uint maskedConst = EdgeCaseValues.MaskToSize(constant, dataType);
            ulong fullResult = (ulong)maskedInit * maskedConst;
            uint result = EdgeCaseValues.MaskToSize((uint)fullResult, dataType);
            uint flags = FlagCalculator.ForMul(initialValue, constant, dataType);
            int instrSize = GetConstantInstructionSize(constant);
            uint nextPC = DefaultPC + (uint)instrSize;

            string assembly = $"{prefix}1 * ${constant}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Mul_{category}_{initialValue:X}",
                Category = category,
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "*",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("mul");

            // ND-05.009.4 Table 13 (treatment of constants as operands): a constant wider than the
            // operand type is an illegal operand specifier (IOS, trap condition bit 34) - BY with a
            // :H or :W constant, H with a :W constant. The assembler picks the constant's size from
            // its value (GetConstantInstructionSize), so "BY1 * $4096" is a :H constant and traps;
            // it is not the byte multiply the masked result above describes. The instruction is
            // aborted, P stays on it and I1 is not written.
            if (ConstantIsIllegalForType(constant, dataType))
            {
                scenario.ExpectedTrap = TrapType.IllegalOperandSpecifier;
                scenario.ExpectedTrapBits = 1UL << 34;   // IOS
                scenario.ValidateNoTrap = false;
                scenario.ExpectedFlags = 0;
                scenario.ExpectedRegisters["pc"] = DefaultPC;
                scenario.ExpectedRegisters["i1"] = initialValue;
                scenario.ExpectedRegisters["st"] = 0;
            }

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// True when ND-05.009.4 Table 13 makes the constant an illegal operand specifier for an
        /// integer operand of <paramref name="dataType"/>: BI with anything but a short constant,
        /// BY with :H or :W as this generator sizes it (the assembler writes both as :W for BY), H with :W. The constant size is the one the assembler chooses
        /// (<see cref="GetConstantInstructionSize"/>): 0..63 short, up to 255 :B, up to 65535 :H, else :W.
        /// </summary>
        private bool ConstantIsIllegalForType(uint constant, string dataType)
        {
            int size = GetConstantInstructionSize(constant);
            switch (dataType)
            {
                case "BI": return size != SIZE_SMALL_CONST;
                // GetConstantInstructionSize says :H for 256..65535, but the ND-500 assembler writes
                // a BY constant above 255 as :W (AddressingModeEncoder.EncodeConstantValue). Both are IOS.
                case "BY": return size == SIZE_CE_CONST || size == SIZE_CF_CONST;
                case "H": return size == SIZE_CF_CONST;
                default: return false;
            }
        }

        #endregion

        #region DIV (/) Scenarios

        private List<ComprehensiveTestScenario> GenerateDivScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Normal division
            scenarios.Add(CreateDivScenario(variant, dataType, 100, 10, "DivNormal", TrapType.None));
            scenarios.Add(CreateDivScenario(variant, dataType, 100, 3, "DivWithRemainder", TrapType.None));
            scenarios.Add(CreateDivScenario(variant, dataType, 0, 5, "DivZeroByN", TrapType.None));
            scenarios.Add(CreateDivScenario(variant, dataType, 5, 1, "DivByOne", TrapType.None));
            scenarios.Add(CreateDivScenario(variant, dataType, 50, 50, "DivEqual", TrapType.None));

            // Comprehensive edge case / divisor tests
            uint[] divConstants = { 1, 2, 3, 5, 7, 10, 16, 32, 63 };
            for (int i = 0; i < edgeCases.Length; i++)
            {
                uint initialValue = edgeCases[i];
                for (int c = 0; c < divConstants.Length; c++)
                {
                    uint constant = divConstants[c];
                    scenarios.Add(CreateDivScenario(variant, dataType, initialValue, constant, $"DivEdge_{i}_by_{constant}", TrapType.None));
                }
            }

            // Pairwise edge case combinations (non-zero divisors)
            for (int i = 0; i < edgeCases.Length; i++)
            {
                for (int j = 0; j < edgeCases.Length; j++)
                {
                    uint val1 = edgeCases[i];
                    uint val2 = edgeCases[j];
                    uint maskedVal2 = EdgeCaseValues.MaskToSize(val2, dataType);
                    if (maskedVal2 > 0 && maskedVal2 <= 63) // Non-zero, 2-byte encoding limit
                    {
                        scenarios.Add(CreateDivScenario(variant, dataType, val1, maskedVal2, $"DivPair_{i}_{j}", TrapType.None));
                    }
                }
            }

            // Division by zero - TRAP expected (test with multiple dividends)
            scenarios.Add(CreateDivScenario(variant, dataType, 100, 0, "DivByZero_TRAP", TrapType.DivisionByZero));
            scenarios.Add(CreateDivScenario(variant, dataType, 0, 0, "DivZeroByZero_TRAP", TrapType.DivisionByZero));
            for (int i = 0; i < edgeCases.Length; i++)
            {
                scenarios.Add(CreateDivScenario(variant, dataType, edgeCases[i], 0, $"DivByZero_Edge{i}_TRAP", TrapType.DivisionByZero));
            }

            // Documented: integer overflow (O). ND-500 Reference Manual 11.4:
            // "Integer overflow occurs if and only if the largest possible negative
            // integer is divided by -1."
            //
            // W only. The divisor here is a CONSTANT, and -1 as a byte or halfword
            // constant would depend on how the assembler sign-extends a 0xFF / 0xFFFF
            // immediate into the instruction's data type - which is not something to
            // assume when the whole point of the case is the sign. DIV2 and DIV3
            // cover the same condition for BY and H, where the divisor is a register
            // and there is no encoding question.
            //
            // This case also cannot go through CreateDivScenario: that path computes
            // the expected quotient with C# signed division, and int.MinValue / -1
            // THROWS OverflowException - generation would die rather than emit a test.
            if (string.Equals(dataType, "W", StringComparison.OrdinalIgnoreCase))
            {
                scenarios.Add(CreateDocumentedConditionScenario(
                    variant, dataType, "/", "w1 / $4294967295",
                    SignedMin(dataType), 0u, 0u, 1,
                    TrapType.IntegerOverflow, 1UL << 9, "minDividedByMinusOne"));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateDivScenario(InstructionSpec variant, string dataType, uint initialValue, uint constant, string category, TrapType expectedTrap)
        {
            string prefix = dataType.ToLowerInvariant();
            uint result = 0;
            uint flags = 0;

            // DivisionByZero is an IGNORABLE trap in ND-500 architecture
            // It only sets the DZ status bit (bit 12 = 0x1000), doesn't stop execution
            // Reference: ND-500 Reference Manual Chapter 6 - Trap System
            bool isDivByZero = (constant == 0);

            if (!isDivByZero)
            {
                // ND-500 DIV uses SIGNED division - sign extend operands first
                int signedDividend, signedDivisor;
                switch (dataType.ToUpperInvariant())
                {
                    case "BY":
                        signedDividend = (sbyte)(initialValue & 0xFF);
                        signedDivisor = (sbyte)(constant & 0xFF);
                        break;
                    case "H":
                        signedDividend = (short)(initialValue & 0xFFFF);
                        signedDivisor = (short)(constant & 0xFFFF);
                        break;
                    case "W":
                    default:
                        signedDividend = (int)initialValue;
                        signedDivisor = (int)constant;
                        break;
                }
                int signedResult = signedDividend / signedDivisor;
                result = EdgeCaseValues.MaskToSize((uint)signedResult, dataType);
                flags = FlagCalculator.ForResult(result, dataType);
            }
            else
            {
                result = IntegerDivideByZero(dataType, initialValue, out flags);
            }

            int instrSize = GetConstantInstructionSize(constant);
            uint nextPC = DefaultPC + (uint)instrSize;

            string assembly = $"{prefix}1 / ${constant}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Div_{category}_{initialValue:X}",
                Category = category,
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "/",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = expectedTrap,
                ValidateNoTrap = (expectedTrap == TrapType.None),
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            // Always set expected registers - PC advances, result depends on div by zero
            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("div");
            if (isDivByZero)
                scenario.Tags.Add("divbyzero");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region NEG Scenarios

        private List<ComprehensiveTestScenario> GenerateNegScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length; i++)
            {
                scenarios.Add(CreateNegScenario(variant, dataType, edgeCases[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateNegScenario(InstructionSpec variant, string dataType, uint initialValue)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize((~initialValue) + 1, dataType);
            uint flags = FlagCalculator.ForNegate(initialValue, dataType);
            uint nextPC = DefaultPC + SIZE_UNARY;

            string assembly = $"{prefix}1 NEG";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Neg_{initialValue:X8}",
                Category = "Negate",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "neg",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("neg");
            scenario.Tags.Add("unary");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region ABS Scenarios

        private List<ComprehensiveTestScenario> GenerateAbsScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length; i++)
            {
                scenarios.Add(CreateAbsScenario(variant, dataType, edgeCases[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAbsScenario(InstructionSpec variant, string dataType, uint initialValue)
        {
            string prefix = dataType.ToUpperInvariant();
            uint masked = EdgeCaseValues.MaskToSize(initialValue, dataType);
            uint result;

            if (EdgeCaseValues.IsNegative(masked, dataType))
            {
                result = EdgeCaseValues.MaskToSize((~masked) + 1, dataType);
            }
            else
            {
                result = masked;
            }

            uint flags = FlagCalculator.ForAbs(initialValue, dataType);
            uint nextPC = DefaultPC + SIZE_UNARY_2BYTE;

            string assembly = $"{prefix}1 ABS";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Abs_{initialValue:X8}",
                Category = "Absolute",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "abs",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("abs");
            scenario.Tags.Add("unary");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region INV Scenarios

        private List<ComprehensiveTestScenario> GenerateInvScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length; i++)
            {
                scenarios.Add(CreateInvScenario(variant, dataType, edgeCases[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateInvScenario(InstructionSpec variant, string dataType, uint initialValue)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize(~initialValue, dataType);
            uint flags = FlagCalculator.ForInvert(initialValue, dataType);
            uint nextPC = DefaultPC + SIZE_UNARY;

            string assembly = $"{prefix}1 INV";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Inv_{initialValue:X8}",
                Category = "Invert",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "inv",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("inv");
            scenario.Tags.Add("unary");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region INVC Scenarios

        private List<ComprehensiveTestScenario> GenerateInvcScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length; i++)
            {
                // Test with carry clear
                scenarios.Add(CreateInvcScenario(variant, dataType, edgeCases[i], false));
                // Test with carry set
                scenarios.Add(CreateInvcScenario(variant, dataType, edgeCases[i], true));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateInvcScenario(InstructionSpec variant, string dataType, uint initialValue, bool carrySet)
        {
            string prefix = dataType.ToUpperInvariant();
            uint carryAdd = carrySet ? 1u : 0u;
            uint result = EdgeCaseValues.MaskToSize((~initialValue) + carryAdd, dataType);
            uint flags = FlagCalculator.ForResult(result, dataType);
            uint nextPC = DefaultPC + SIZE_UNARY_2BYTE;

            string assembly = $"{prefix}1 INVC";
            string carryLabel = carrySet ? "CarrySet" : "CarryClear";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Invc_{carryLabel}_{initialValue:X8}",
                Category = "InvertWithCarry",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "invc",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = carrySet ? FlagCalculator.ST_CARRY : 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("invc");
            scenario.Tags.Add("unary");
            scenario.Tags.Add(carryLabel.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region INCR Scenarios

        private List<ComprehensiveTestScenario> GenerateIncrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length; i++)
            {
                scenarios.Add(CreateIncrScenario(variant, dataType, edgeCases[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateIncrScenario(InstructionSpec variant, string dataType, uint initialValue)
        {
            string prefix = dataType.ToUpperInvariant();
            var (result, flags) = FlagCalculator.ForIncrement(initialValue, dataType);
            uint nextPC = DefaultPC + SIZE_REGISTER;

            string assembly = $"{prefix} INCR I1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Incr_{initialValue:X8}",
                Category = "Increment",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "incr",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("incr");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region DECR Scenarios

        private List<ComprehensiveTestScenario> GenerateDecrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length; i++)
            {
                scenarios.Add(CreateDecrScenario(variant, dataType, edgeCases[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateDecrScenario(InstructionSpec variant, string dataType, uint initialValue)
        {
            string prefix = dataType.ToUpperInvariant();
            var (result, flags) = FlagCalculator.ForDecrement(initialValue, dataType);
            uint nextPC = DefaultPC + SIZE_REGISTER;

            string assembly = $"{prefix} DECR I1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Decr_{initialValue:X8}",
                Category = "Decrement",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "decr",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("decr");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Documented trap conditions

        // ═══════════════════════════════════════════════════════════════════════
        // DOCUMENTED TRAP CONDITIONS
        //
        // Cases that exist purely to provoke a condition the ND-500 Reference
        // Manual documents for the instruction, measured by
        // TestND500_TrapCoverage against TrapConditionSpec.
        //
        // These assert the CONDITION AND NOTHING ELSE - no expected result
        // register, no expected ST. That is deliberate:
        //
        //   The manual states WHICH conditions each instruction raises. It does
        //   not state what the register is left holding when the result does not
        //   fit, and neither of the two emulators is an authority on that yet.
        //   Asserting a wrapped value here would be inventing an expectation and
        //   then testing that the code agrees with the invention.
        //
        //   The existing paths cannot be reused for these values either. Both
        //   CreateDiv2Scenario and CreateDiv3Scenario compute the expected result
        //   with UNSIGNED division (val1 / val2) while the one-operand "/" path
        //   uses signed. Feeding the greatest negative integer and -1 through them
        //   would produce a confidently wrong expectation (0), not a trap case.
        //   That inconsistency is left alone here - it is a separate defect and
        //   fixing it belongs with a microcode ruling on signed DIV2/DIV3.
        //
        // Registers unset in the scenario are omitted from the JSON entirely
        // (ND500RegisterState uses nullable fields with NullValueHandling.Ignore),
        // so the runner compares only the trap condition.
        // ═══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// The quotient and status an integer divide by zero leaves, from the B30 routine DIV_INT
        /// (used by / DIV2 DIV3 DIV4): ST,SAVA @024130 resets Z S C O; a positive dividend gives
        /// the greatest positive value (@024133-@024135, OR BM14 = DZ), a negative one the
        /// greatest negative value (INTDN @024136-@024140, DZ + S), a zero one zero (INTDZRO
        /// @024141-@024143, DZ + Z). Manual 6.5.1 says the same: "the largest possible value in
        /// the destination with the sign of the dividend ... Zero divided by zero gives a result
        /// of zero."
        /// </summary>
        internal static uint IntegerDivideByZero(string dataType, uint dividend, out uint flags)
        {
            uint min = SignedMin(dataType);
            dividend &= min | SignedMax(dataType);
            flags = 0x1000;
            if (dividend == 0) { flags |= 0x20; return 0; }
            if ((dividend & min) != 0) { flags |= 0x80; return min; }
            return SignedMax(dataType);
        }

        /// <summary>Greatest positive signed value for a data type (e.g. 0x7FFFFFFF for W).</summary>
        private static uint SignedMax(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BI":
                case "BY": return 0x0000007Fu;
                case "H":  return 0x00007FFFu;
                default:   return 0x7FFFFFFFu;
            }
        }

        /// <summary>Greatest negative signed value for a data type (e.g. 0x80000000 for W).</summary>
        private static uint SignedMin(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BI":
                case "BY": return 0x00000080u;
                case "H":  return 0x00008000u;
                default:   return 0x80000000u;
            }
        }

        /// <summary>All-ones for a data type, i.e. -1 in two's complement.</summary>
        private static uint MinusOne(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BI":
                case "BY": return 0x000000FFu;
                case "H":  return 0x0000FFFFu;
                default:   return 0xFFFFFFFFu;
            }
        }

        /// <summary>
        /// Build a case that provokes one documented condition and asserts only that.
        /// </summary>
        /// <param name="why">
        /// The manual's own words for why this input traps - kept in the test name so
        /// a failure says which documented sentence it came from.
        /// </param>
        private ComprehensiveTestScenario CreateDocumentedConditionScenario(
            InstructionSpec variant, string dataType, string mnemonic, string assembly,
            uint i1, uint i2, uint i3, int operandCount,
            TrapType trap, ulong trapBits, string why)
        {
            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{dataType}_documented_{why}",
                Category = "DocumentedTrap",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedTrap = trap,
                ExpectedTrapBits = trapBits,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["i1"] = i1;
            if (operandCount >= 2)
                scenario.InitialRegisters["i2"] = i2;
            if (operandCount >= 3)
                scenario.InitialRegisters["i3"] = i3;

            // No ExpectedRegisters on purpose - see the block comment above.

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("documented-trap");
            scenario.Tags.Add(mnemonic);

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region ADD2/SUB2/MUL2/DIV2 Scenarios (Two-operand)

        private List<ComprehensiveTestScenario> GenerateAdd2Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test with pairs of edge case values
            for (int i = 0; i < edgeCases.Length && i < 5; i++)
            {
                for (int j = 0; j < edgeCases.Length && j < 5; j++)
                {
                    scenarios.Add(CreateAdd2Scenario(variant, dataType, edgeCases[i], edgeCases[j]));
                }
            }

            // Documented: integer overflow (O). The "i < 5" caps above truncate the
            // edge-case list before it reaches the extremes, so no pair generated
            // here can overflow - which is why ADD2 had no O(9) coverage at all
            // while the one-operand "+" (whose loops are not capped) did.
            scenarios.Add(CreateDocumentedConditionScenario(
                variant, dataType, "add2", $"{dataType.ToUpperInvariant()} ADD2 I1,I2",
                SignedMax(dataType), 1u, 0u, 2,
                TrapType.IntegerOverflow, 1UL << 9, "maxplus1"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAdd2Scenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize(val1 + val2, dataType);
            uint flags = FlagCalculator.ForAdd(val1, val2, dataType);

            string assembly = $"{prefix} ADD2 I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Add2_{val1:X}_{val2:X}",
                Category = "Add2",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "add2",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("add2");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateSub2Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length && i < 5; i++)
            {
                for (int j = 0; j < edgeCases.Length && j < 5; j++)
                {
                    scenarios.Add(CreateSub2Scenario(variant, dataType, edgeCases[i], edgeCases[j]));
                }
            }
            return scenarios;
        }

        private ComprehensiveTestScenario CreateSub2Scenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize(val1 - val2, dataType);
            uint flags = FlagCalculator.ForSub(val1, val2, dataType);

            string assembly = $"{prefix} SUB2 I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sub2_{val1:X}_{val2:X}",
                Category = "Sub2",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "sub2",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("sub2");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateMul2Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Basic multiplication test cases
            scenarios.Add(CreateMul2Scenario(variant, dataType, 0, 5));
            scenarios.Add(CreateMul2Scenario(variant, dataType, 5, 0));
            scenarios.Add(CreateMul2Scenario(variant, dataType, 1, 100));
            scenarios.Add(CreateMul2Scenario(variant, dataType, 3, 4));
            scenarios.Add(CreateMul2Scenario(variant, dataType, 10, 10));

            // Documented: integer overflow (O). The five hand-picked pairs above are
            // all small positives, so none of them can overflow.
            scenarios.Add(CreateDocumentedConditionScenario(
                variant, dataType, "mul2", $"{dataType.ToUpperInvariant()} MUL2 I1,I2",
                SignedMin(dataType), 2u, 0u, 2,
                TrapType.IntegerOverflow, 1UL << 9, "minTimesTwo"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateMul2Scenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            ulong fullResult = (ulong)val1 * val2;
            uint result = EdgeCaseValues.MaskToSize((uint)fullResult, dataType);
            // MUL sets Z, S, O flags - use ForMul for proper overflow detection
            uint flags = FlagCalculator.ForMul(val1, val2, dataType);

            string assembly = $"{prefix} MUL2 I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Mul2_{val1:X}_{val2:X}",
                Category = "Mul2",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "mul2",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("mul2");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateDiv2Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Normal division
            scenarios.Add(CreateDiv2Scenario(variant, dataType, 100, 10, TrapType.None));
            scenarios.Add(CreateDiv2Scenario(variant, dataType, 100, 3, TrapType.None));
            scenarios.Add(CreateDiv2Scenario(variant, dataType, 0, 5, TrapType.None));

            // Division by zero - trap expected
            scenarios.Add(CreateDiv2Scenario(variant, dataType, 100, 0, TrapType.DivisionByZero));

            // Documented: integer overflow (O). ND-500 Reference Manual 11.4 states
            // it exactly: "Integer overflow occurs if and only if the largest
            // possible negative integer is divided by -1." So this is the ONE input
            // that must raise it, and DIV2 had no case for it.
            scenarios.Add(CreateDocumentedConditionScenario(
                variant, dataType, "div2", $"{dataType.ToUpperInvariant()} DIV2 I1,I2",
                SignedMin(dataType), MinusOne(dataType), 0u, 2,
                TrapType.IntegerOverflow, 1UL << 9, "minDividedByMinusOne"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateDiv2Scenario(InstructionSpec variant, string dataType, uint val1, uint val2, TrapType expectedTrap)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = 0;
            uint flags = 0;

            // DivisionByZero is an IGNORABLE trap - only sets DZ status bit
            bool isDivByZero = (val2 == 0);

            if (!isDivByZero)
            {
                result = val1 / val2;
                result = EdgeCaseValues.MaskToSize(result, dataType);
                flags = FlagCalculator.ForResult(result, dataType);
            }
            else
            {
                result = IntegerDivideByZero(dataType, val1, out flags);
            }

            string assembly = $"{prefix} DIV2 I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Div2_{val1:X}_{val2:X}",
                Category = "Div2",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "div2",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = expectedTrap,
                ValidateNoTrap = (expectedTrap == TrapType.None),
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("div2");
            if (isDivByZero)
                scenario.Tags.Add("divbyzero");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region ADD3/SUB3/MUL3/DIV3 Scenarios (Three-operand)

        private List<ComprehensiveTestScenario> GenerateAdd3Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Basic test cases - I3 = I1 + I2
            scenarios.Add(CreateAdd3Scenario(variant, dataType, 10, 20));
            scenarios.Add(CreateAdd3Scenario(variant, dataType, 0, 0));
            scenarios.Add(CreateAdd3Scenario(variant, dataType, 100, 1));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAdd3Scenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize(val1 + val2, dataType);
            uint flags = FlagCalculator.ForAdd(val1, val2, dataType);

            string assembly = $"{prefix} ADD3 I1,I2,I3";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Add3_{val1:X}_{val2:X}",
                Category = "Add3",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "add3",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["i3"] = 0;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i3"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("add3");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateSub3Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            scenarios.Add(CreateSub3Scenario(variant, dataType, 100, 30));
            scenarios.Add(CreateSub3Scenario(variant, dataType, 50, 50));
            scenarios.Add(CreateSub3Scenario(variant, dataType, 30, 100));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSub3Scenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = EdgeCaseValues.MaskToSize(val1 - val2, dataType);
            uint flags = FlagCalculator.ForSub(val1, val2, dataType);

            string assembly = $"{prefix} SUB3 I1,I2,I3";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sub3_{val1:X}_{val2:X}",
                Category = "Sub3",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "sub3",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["i3"] = 0;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i3"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("sub3");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateMul3Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            scenarios.Add(CreateMul3Scenario(variant, dataType, 3, 4));
            scenarios.Add(CreateMul3Scenario(variant, dataType, 10, 10));
            scenarios.Add(CreateMul3Scenario(variant, dataType, 0, 100));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateMul3Scenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            ulong fullResult = (ulong)val1 * val2;
            uint result = EdgeCaseValues.MaskToSize((uint)fullResult, dataType);
            // MUL sets Z, S, O flags - use ForMul for proper overflow detection
            uint flags = FlagCalculator.ForMul(val1, val2, dataType);

            string assembly = $"{prefix} MUL3 I1,I2,I3";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Mul3_{val1:X}_{val2:X}",
                Category = "Mul3",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "mul3",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["i3"] = 0;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i3"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("mul3");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateDiv3Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            scenarios.Add(CreateDiv3Scenario(variant, dataType, 100, 10, TrapType.None));
            scenarios.Add(CreateDiv3Scenario(variant, dataType, 100, 3, TrapType.None));
            scenarios.Add(CreateDiv3Scenario(variant, dataType, 100, 0, TrapType.DivisionByZero));

            // Documented: integer overflow (O) - same single input as DIV2, see there.
            scenarios.Add(CreateDocumentedConditionScenario(
                variant, dataType, "div3", $"{dataType.ToUpperInvariant()} DIV3 I1,I2,I3",
                SignedMin(dataType), MinusOne(dataType), 0u, 3,
                TrapType.IntegerOverflow, 1UL << 9, "minDividedByMinusOne"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateDiv3Scenario(InstructionSpec variant, string dataType, uint val1, uint val2, TrapType expectedTrap)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = 0;
            uint flags = 0;

            // DivisionByZero is an IGNORABLE trap - only sets DZ status bit
            bool isDivByZero = (val2 == 0);

            if (!isDivByZero)
            {
                result = val1 / val2;
                result = EdgeCaseValues.MaskToSize(result, dataType);
                flags = FlagCalculator.ForResult(result, dataType);
            }
            else
            {
                result = IntegerDivideByZero(dataType, val1, out flags);
            }

            string assembly = $"{prefix} DIV3 I1,I2,I3";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Div3_{val1:X}_{val2:X}",
                Category = "Div3",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "div3",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = expectedTrap,
                ValidateNoTrap = (expectedTrap == TrapType.None),
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["i3"] = 0;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i3"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("div3");
            if (isDivByZero)
                scenario.Tags.Add("divbyzero");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region MUL4/DIV4 Scenarios (Extended precision)

        private List<ComprehensiveTestScenario> GenerateMul4Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // MUL4 produces double-width result (I1:I2 = I3 * I4)
            scenarios.Add(CreateMul4Scenario(variant, dataType, 0x10000, 0x10000)); // Large multiply
            scenarios.Add(CreateMul4Scenario(variant, dataType, 100, 100));
            scenarios.Add(CreateMul4Scenario(variant, dataType, 0xFFFFFFFF, 2));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateMul4Scenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();

            // MUL4 extracts data-type-sized portion and performs signed multiplication
            // Result is double-width: lower part to destination, upper part to Rn
            long signedA, signedB;
            long fullProduct;
            uint resultHigh, resultLow;

            switch (dataType.ToUpperInvariant())
            {
                case "BY":
                    signedA = (sbyte)(val1 & 0xFF);
                    signedB = (sbyte)(val2 & 0xFF);
                    fullProduct = signedA * signedB;
                    resultLow = (uint)(fullProduct & 0xFF);
                    resultHigh = (uint)((fullProduct >> 8) & 0xFF);
                    break;
                case "H":
                    signedA = (short)(val1 & 0xFFFF);
                    signedB = (short)(val2 & 0xFFFF);
                    fullProduct = signedA * signedB;
                    resultLow = (uint)(fullProduct & 0xFFFF);
                    resultHigh = (uint)((fullProduct >> 16) & 0xFFFF);
                    break;
                case "W":
                default:
                    signedA = (int)val1;
                    signedB = (int)val2;
                    fullProduct = signedA * signedB;
                    resultLow = (uint)(fullProduct & 0xFFFFFFFF);
                    resultHigh = (uint)((fullProduct >> 32) & 0xFFFFFFFF);
                    break;
            }

            // Calculate overflow: product doesn't fit in signed data type
            bool overflow = false;
            switch (dataType.ToUpperInvariant())
            {
                case "BY":
                    overflow = (fullProduct < sbyte.MinValue || fullProduct > sbyte.MaxValue);
                    break;
                case "H":
                    overflow = (fullProduct < short.MinValue || fullProduct > short.MaxValue);
                    break;
                case "W":
                    overflow = (fullProduct < int.MinValue || fullProduct > int.MaxValue);
                    break;
            }

            uint flags = FlagCalculator.ForResult(resultLow, dataType);
            // MUL4 overflow sets O (bit 9) and nothing else; execution continues.
            // This used to add IVO (bit 11) as well, from the days when integer
            // overflow was reported as an Invalid Operation trap. That is a
            // different condition - ND-05.009.4 6.5.3.1 reserves IVO for operand
            // values outside the legal range - and it matters on real hardware:
            // NDIX arms bit 11 and not bit 9, so the wrong bit turned a condition
            // the guest ignores into a trap it services.
            if (overflow)
            {
                flags |= 0x0200; // O flag (bit 9 = integer overflow)
            }

            // Format: tn MUL4 <a>,<b>,<c> (3 operands) - a*b->c, overflow->Rn
            string assembly = $"{prefix.ToLowerInvariant()}1 mul4 I2,I3,I4";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Mul4_{val1:X}_{val2:X}",
                Category = "Mul4",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "mul4",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,  // Overflow is ignorable
                ValidateNoTrap = true,
            };

            // MUL4 format: tn MUL4 <a>,<b>,<c> -> a*b->c, overflow->Rn
            // Assembly: by1 mul4 I2,I3,I4 means I2*I3->I4, overflow->I1
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i2"] = val1;  // First operand
            scenario.InitialRegisters["i3"] = val2;  // Second operand
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 5; // 3-operand instruction
            scenario.ExpectedRegisters["i1"] = resultHigh;  // Overflow -> Rn (I1)
            scenario.ExpectedRegisters["i4"] = resultLow;   // Result -> destination operand
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("mul4");
            scenario.Tags.Add("extended");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateDiv4Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // DIV4: I1:I2 / I3 = I4 remainder I2
            scenarios.Add(CreateDiv4Scenario(variant, dataType, 0, 1000, 10, TrapType.None));
            scenarios.Add(CreateDiv4Scenario(variant, dataType, 0, 100, 3, TrapType.None));
            scenarios.Add(CreateDiv4Scenario(variant, dataType, 0, 100, 0, TrapType.DivisionByZero));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateDiv4Scenario(InstructionSpec variant, string dataType, uint valHigh, uint valLow, uint divisor, TrapType expectedTrap)
        {
            string prefix = dataType.ToUpperInvariant();
            uint quotient = 0;
            uint remainder = 0;
            uint flags = 0;

            // DivisionByZero is an IGNORABLE trap - only sets DZ status bit
            bool isDivByZero = (divisor == 0);

            if (!isDivByZero)
            {
                // DIV4 extracts data-type-sized portion and performs signed division
                int signedDividend, signedDivisor;

                switch (dataType.ToUpperInvariant())
                {
                    case "BY":
                        signedDividend = (sbyte)(valLow & 0xFF);
                        signedDivisor = (sbyte)(divisor & 0xFF);
                        break;
                    case "H":
                        signedDividend = (short)(valLow & 0xFFFF);
                        signedDivisor = (short)(divisor & 0xFFFF);
                        break;
                    case "W":
                    default:
                        signedDividend = (int)valLow;
                        signedDivisor = (int)divisor;
                        break;
                }

                if (signedDivisor != 0)
                {
                    int signedQuotient = signedDividend / signedDivisor;
                    int signedRemainder = signedDividend % signedDivisor;
                    // Quotient and remainder are both masked to the data type. The manual
                    // (ND-05.009.4, DATA TYPES chapter): "When using the integer registers
                    // for BIt, BYte and Halfword, the unused upper part of the register is
                    // always zero-filled rather than sign-extended". The B30 microcode agrees
                    // (DIV4BY @002553 -> DIV4_COMM @027474): -24/10 leaves I1 = 0x000000FC.
                    switch (dataType.ToUpperInvariant())
                    {
                        case "BY":
                            quotient = (uint)(signedQuotient & 0xFF);
                            remainder = (uint)(signedRemainder & 0xFF);
                            break;
                        case "H":
                            quotient = (uint)(signedQuotient & 0xFFFF);
                            remainder = (uint)(signedRemainder & 0xFFFF);
                            break;
                        case "W":
                        default:
                            quotient = (uint)signedQuotient;
                            remainder = (uint)signedRemainder;
                            break;
                    }
                }
                flags = FlagCalculator.ForResult(quotient, dataType);
            }
            else
            {
                // DIV4_COMM @027476-@027500 stores the DIV_INT quotient and a zero remainder.
                quotient = IntegerDivideByZero(dataType, valLow, out flags);
                remainder = 0;
            }

            // Format: tn DIV4 <a>,<b>,<c> (3 operands) - a/b->c, remainder->Rn
            string assembly = $"{prefix.ToLowerInvariant()}1 div4 I2,I3,I4";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Div4_{valHigh:X}_{valLow:X}_{divisor:X}",
                Category = "Div4",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "div4",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = expectedTrap,
                ValidateNoTrap = (expectedTrap == TrapType.None),
            };

            // DIV4 format: tn DIV4 <a>,<b>,<c> -> a/b->c, remainder->Rn
            // Assembly: by1 div4 I2,I3,I4 means I2/I3->I4, remainder->I1
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i2"] = valLow;   // Dividend (single-width)
            scenario.InitialRegisters["i3"] = divisor;  // Divisor
            scenario.InitialRegisters["i4"] = 0;        // Quotient destination
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 5; // 3-operand instruction
            scenario.ExpectedRegisters["i4"] = quotient;
            scenario.ExpectedRegisters["i1"] = remainder;  // Remainder goes to Rn (I1)
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("div4");
            scenario.Tags.Add("extended");
            if (isDivByZero)
                scenario.Tags.Add("divbyzero");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region UMUL/UDIV Scenarios (Unsigned)

        private List<ComprehensiveTestScenario> GenerateUmulScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            scenarios.Add(CreateUmulScenario(variant, dataType, 100, 100));
            scenarios.Add(CreateUmulScenario(variant, dataType, 0xFFFFFFFF, 2));
            scenarios.Add(CreateUmulScenario(variant, dataType, 0, 100));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateUmulScenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            ulong fullResult = (ulong)val1 * val2;
            uint result = (uint)(fullResult & 0xFFFFFFFF);
            // UMUL sets Z, S, O flags - overflow when upper 32 bits != 0
            uint flags = FlagCalculator.ForUMul(val1, val2, dataType);

            string assembly = $"{prefix} UMUL I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Umul_{val1:X}_{val2:X}",
                Category = "Umul",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "umul",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("umul");
            scenario.Tags.Add("unsigned");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateUdivScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            scenarios.Add(CreateUdivScenario(variant, dataType, 100, 10, TrapType.None));
            scenarios.Add(CreateUdivScenario(variant, dataType, 0xFFFFFFFF, 2, TrapType.None));
            scenarios.Add(CreateUdivScenario(variant, dataType, 100, 0, TrapType.DivisionByZero));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateUdivScenario(InstructionSpec variant, string dataType, uint val1, uint val2, TrapType expectedTrap)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = 0;
            uint flags = 0;

            // DivisionByZero is an IGNORABLE trap - only sets DZ status bit
            bool isDivByZero = (val2 == 0);

            if (!isDivByZero)
            {
                result = val1 / val2;
                flags = FlagCalculator.ForResult(result, dataType);
            }
            else
            {
                result = IntegerDivideByZero(dataType, val1, out flags);
            }

            string assembly = $"{prefix} UDIV I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Udiv_{val1:X}_{val2:X}",
                Category = "Udiv",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "udiv",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = expectedTrap,
                ValidateNoTrap = (expectedTrap == TrapType.None),
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("udiv");
            scenario.Tags.Add("unsigned");
            if (isDivByZero)
                scenario.Tags.Add("divbyzero");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region ADDC/SUBC Scenarios (With Carry)

        private List<ComprehensiveTestScenario> GenerateAddcScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // ADDC format: Wn ADDC <addend/r/t> - adds addend + carry to Rn
            // Test various initial register values with different addend constants
            for (int i = 0; i < edgeCases.Length && i < 5; i++)
            {
                uint initialValue = edgeCases[i];

                // Test with carry clear
                scenarios.Add(CreateAddcScenario(variant, dataType, initialValue, 0, false, "AddZero"));
                scenarios.Add(CreateAddcScenario(variant, dataType, initialValue, 1, false, "AddOne"));
                scenarios.Add(CreateAddcScenario(variant, dataType, initialValue, 50, false, "AddSmall"));

                // Test with carry set
                scenarios.Add(CreateAddcScenario(variant, dataType, initialValue, 0, true, "AddZero"));
                scenarios.Add(CreateAddcScenario(variant, dataType, initialValue, 1, true, "AddOne"));
                scenarios.Add(CreateAddcScenario(variant, dataType, initialValue, 50, true, "AddSmall"));
            }

            // Overflow scenarios
            uint maxPos = EdgeCaseValues.GetMaxPositive(dataType);
            scenarios.Add(CreateAddcScenario(variant, dataType, maxPos, 1, false, "Overflow"));
            scenarios.Add(CreateAddcScenario(variant, dataType, maxPos, 0, true, "OverflowCarry"));
            scenarios.Add(CreateAddcScenario(variant, dataType, 0, maxPos, true, "AddLargestCarry"));
            scenarios.Add(CreateAddcScenario(variant, dataType, 0xFFFFFFFF, 0xFFFFFFFF, true, "AddMinusOneCarry"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAddcScenario(InstructionSpec variant, string dataType, uint initialValue, uint addend, bool carryIn, string category)
        {
            string prefix = dataType.ToLowerInvariant();
            uint carryAdd = carryIn ? 1u : 0u;
            ulong sum = (ulong)initialValue + addend + carryAdd;
            uint result = EdgeCaseValues.MaskToSize((uint)sum, dataType);

            // Calculate flags: Z, S, O, C
            uint flags = 0;
            if (result == 0) flags |= FlagCalculator.ST_ZERO;
            if (EdgeCaseValues.IsNegative(result, dataType)) flags |= FlagCalculator.ST_SIGN;

            // Carry: unsigned overflow
            if (sum > EdgeCaseValues.GetMaxUnsigned(dataType)) flags |= FlagCalculator.ST_CARRY;

            // Overflow: signed overflow (both operands same sign, result different sign)
            bool initSign = EdgeCaseValues.IsNegative(initialValue, dataType);
            // The carry in is not a part of the addend: 0 + 7FFFFFFF + 1 overflows (Norsk Data's test program, module SIARITH).
            bool addSign = EdgeCaseValues.IsNegative(addend, dataType);
            bool resultSign = EdgeCaseValues.IsNegative(result, dataType);
            if (initSign == addSign && resultSign != initSign) flags |= FlagCalculator.ST_OVERFLOW;

            int instrSize = GetConstantInstructionSize(addend);
            uint nextPC = DefaultPC + (uint)instrSize;

            // Correct assembly format: Wn ADDC <addend>
            string assembly = $"{prefix}1 ADDC ${addend}";
            string carryLabel = carryIn ? "CarrySet" : "CarryClear";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Addc_{category}_{carryLabel}_{initialValue:X}",
                Category = $"Addc_{category}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "addc",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = carryIn ? FlagCalculator.ST_CARRY : 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("addc");
            scenario.Tags.Add("carry");
            scenario.Tags.Add(carryLabel.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateSubcScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // SUBC format: Wn SUBC <subtrahend/r/t>
            // Operation: Rn + C - <subtrahend> - 1 -> Rn (used for multi-precision subtraction)
            for (int i = 0; i < edgeCases.Length && i < 5; i++)
            {
                uint initialValue = edgeCases[i];

                // Test with carry clear (C=0, so result = Rn + 0 - subtrahend - 1 = Rn - subtrahend - 1)
                scenarios.Add(CreateSubcScenario(variant, dataType, initialValue, 0, false, "SubZero"));
                scenarios.Add(CreateSubcScenario(variant, dataType, initialValue, 1, false, "SubOne"));
                scenarios.Add(CreateSubcScenario(variant, dataType, initialValue, 50, false, "SubSmall"));

                // Test with carry set (C=1, so result = Rn + 1 - subtrahend - 1 = Rn - subtrahend)
                scenarios.Add(CreateSubcScenario(variant, dataType, initialValue, 0, true, "SubZero"));
                scenarios.Add(CreateSubcScenario(variant, dataType, initialValue, 1, true, "SubOne"));
                scenarios.Add(CreateSubcScenario(variant, dataType, initialValue, 50, true, "SubSmall"));
            }

            // Underflow scenarios
            scenarios.Add(CreateSubcScenario(variant, dataType, 0, 1, false, "Underflow"));
            scenarios.Add(CreateSubcScenario(variant, dataType, 0, 0, false, "ZeroMinusOne"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSubcScenario(InstructionSpec variant, string dataType, uint initialValue, uint subtrahend, bool carryIn, string category)
        {
            string prefix = dataType.ToLowerInvariant();
            uint carryVal = carryIn ? 1u : 0u;

            // SUBC operation: Rn + C - subtrahend - 1
            // This is equivalent to: Rn - subtrahend - (1 - C)
            // When C=0: Rn - subtrahend - 1 (borrow needed from previous operation)
            // When C=1: Rn - subtrahend (no borrow from previous operation)
            long diff = (long)initialValue + carryVal - subtrahend - 1;
            uint result = EdgeCaseValues.MaskToSize((uint)diff, dataType);

            // Calculate flags: Z, S, O, C
            uint flags = 0;
            if (result == 0) flags |= FlagCalculator.ST_ZERO;
            if (EdgeCaseValues.IsNegative(result, dataType)) flags |= FlagCalculator.ST_SIGN;

            // Carry (borrow): set if no borrow was needed (result >= 0 in unsigned sense)
            ulong unsignedResult = (ulong)initialValue + carryVal + (~subtrahend & EdgeCaseValues.GetMaxUnsigned(dataType)) + 1 - 1;
            if (unsignedResult > EdgeCaseValues.GetMaxUnsigned(dataType)) flags |= FlagCalculator.ST_CARRY;

            // Overflow: signed overflow
            bool initSign = EdgeCaseValues.IsNegative(initialValue, dataType);
            bool subSign = EdgeCaseValues.IsNegative(subtrahend, dataType);
            bool resultSign = EdgeCaseValues.IsNegative(result, dataType);
            if (initSign != subSign && resultSign != initSign) flags |= FlagCalculator.ST_OVERFLOW;

            int instrSize = GetConstantInstructionSize(subtrahend);
            uint nextPC = DefaultPC + (uint)instrSize;

            // Correct assembly format: Wn SUBC <subtrahend>
            string assembly = $"{prefix}1 SUBC ${subtrahend}";
            string carryLabel = carryIn ? "CarrySet" : "CarryClear";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Subc_{category}_{carryLabel}_{initialValue:X}",
                Category = $"Subc_{category}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "subc",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = carryIn ? FlagCalculator.ST_CARRY : 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("subc");
            scenario.Tags.Add("carry");
            scenario.Tags.Add(carryLabel.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region REM Scenarios (Floating point remainder, manual section 10.33)

        /// <summary>
        /// REM is float-only: Fn REM (0xFE58-5B) / Dn REM (0xFE5C-5F), 3 operands.
        /// q = int(x/y) in float format -> third operand; remainder x - q*y -> float
        /// register n (An for F, An:En for D), n = opcode low 2 bits + 1.
        /// The old generator produced integer-modulo tests ("BY REM I1,I2") that do
        /// not exist on the ND-500 and never assembled.
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateRemScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Exactly-representable values so both emulators (host IEEE, truncating)
            // agree bit-for-bit on q and remainder
            scenarios.Add(CreateFloatRemScenario(variant, dataType, 7.0, 2.0));    // q=3, rem=1
            scenarios.Add(CreateFloatRemScenario(variant, dataType, 100.0, 10.0)); // q=10, rem=0 (Z)
            scenarios.Add(CreateFloatRemScenario(variant, dataType, -7.0, 2.0));   // q=-3, rem=-1 (S)
            scenarios.Add(CreateFloatRemScenario(variant, dataType, 2.5, 1.0));    // q=2, rem=0.5 (fractional)

            // A divisor of zero (6.5.1, DZ): the largest value with the sign of the dividend goes to <q>, zero when the dividend is
            // zero too. The register gets zero and Z, as the microprogram of the ND-500 has it (002072B and 002112B).
            bool isDouble = dataType == "D";
            ulong seven = isDouble ? 0x40F0000000000000ul : 0x40F00000ul;
            ulong minusSeven = seven | (isDouble ? 0x8000000000000000ul : 0x80000000ul);
            ulong largest = isDouble ? 0x7FFFFFFFFFFFFFFFul : 0x7FFFFFFFul;
            ulong smallest = isDouble ? 0x0040000000000000ul : 0x00400000ul;
            const uint zero = 0x20, divideByZero = 1u << 12, floatingOverflow = 1u << 14;
            scenarios.Add(CreateFloatRemBitsScenario(variant, dataType, "DivisorZero", seven, 0, largest, 0, zero | divideByZero, TrapType.DivisionByZero));
            scenarios.Add(CreateFloatRemBitsScenario(variant, dataType, "DivisorZeroNegative", minusSeven, 0, ND500ExactFloat.Largest(true, isDouble), 0, zero | divideByZero, TrapType.DivisionByZero));
            scenarios.Add(CreateFloatRemBitsScenario(variant, dataType, "ZeroByZero", 0, 0, 0, 0, zero | divideByZero, TrapType.DivisionByZero));

            // A quotient that is too large (6.5.1, FO): the largest value is stored and the steps of 10.33 go on with it. The largest
            // value times the smallest is below the dividend by one part in 2**23 (2**55), which the subtraction gives exactly.
            ulong product = ND500ExactFloat.Op('*', largest, smallest, isDouble, out _);
            ulong rest = ND500ExactFloat.Op('-', largest, product, isDouble, out _);
            bool restIsZero = (rest & (isDouble ? 0x7FFFFFFFFFFFFFFFul : 0x7FFFFFFFul)) == 0;
            scenarios.Add(CreateFloatRemBitsScenario(variant, dataType, "QuotientTooLarge", largest, smallest, largest, rest,
                (restIsZero ? zero : 0) | floatingOverflow, TrapType.FloatingOverflow));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateFloatRemScenario(InstructionSpec variant, string dataType, double x, double y)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "d" : "f";

            // n (remainder target) comes from the opcode low 2 bits + 1;
            // pick x/y/q registers as the OTHER three A-registers so nothing collides
            int n = (variant.GetOpcodeValue() & 0x03) + 1;
            int xReg = (n % 4) + 1;
            int yReg = (xReg % 4) + 1;
            int qReg = (yReg % 4) + 1;

            // Register operands: e.g. "f1 rem a2,a3,a4" => x=A2, y=A3, q->A4, rem->A1
            string assembly = $"{prefix}{n} rem a{xReg},a{yReg},a{qReg}";

            // Mirror the emulator algorithm: q = trunc(x/y); rem = x - q*y
            double quotient = Math.Truncate(x / y);
            double remainder = x - quotient * y;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Rem_{dataType}_R{n}_{x}_{y}".Replace('-', 'm').Replace('.', 'p'),
                Category = "Rem",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "rem",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false, // may trap on FPU corner cases
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                ulong xBits = ND500Double.FromIeee754Double(x).Bits;
                ulong yBits = ND500Double.FromIeee754Double(y).Bits;
                ulong qBits = ND500Double.FromIeee754Double(quotient).Bits;
                ulong remBits = ND500Double.FromIeee754Double(remainder).Bits;

                // Double register pair convention: An = HIGH 32 bits, En = LOW 32
                // bits (Registers.cs). The comment here used to say the opposite and
                // the code followed it, so every D-type REM case was unsatisfiable.
                scenario.InitialRegisters[$"a{xReg}"] = (uint)(xBits >> 32);
                scenario.InitialRegisters[$"e{xReg}"] = (uint)(xBits & 0xFFFFFFFF);
                scenario.InitialRegisters[$"a{yReg}"] = (uint)(yBits >> 32);
                scenario.InitialRegisters[$"e{yReg}"] = (uint)(yBits & 0xFFFFFFFF);

                scenario.ExpectedRegisters[$"a{qReg}"] = (uint)(qBits >> 32);
                scenario.ExpectedRegisters[$"e{qReg}"] = (uint)(qBits & 0xFFFFFFFF);
                scenario.ExpectedRegisters[$"a{n}"] = (uint)(remBits >> 32);
                scenario.ExpectedRegisters[$"e{n}"] = (uint)(remBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters[$"a{xReg}"] = ND500Float.FromIeee754Single((float)x).Bits;
                scenario.InitialRegisters[$"a{yReg}"] = ND500Float.FromIeee754Single((float)y).Bits;

                scenario.ExpectedRegisters[$"a{qReg}"] = ND500Float.FromIeee754Single((float)quotient).Bits;
                scenario.ExpectedRegisters[$"a{n}"] = ND500Float.FromIeee754Single((float)remainder).Bits;
            }

            // Instruction size: 2-byte opcode + 3 register operand descriptors = 5 bytes
            scenario.ExpectedRegisters["pc"] = DefaultPC + 5;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("rem");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        // A remainder case given as the bits of the operands and of the results.
        private ComprehensiveTestScenario CreateFloatRemBitsScenario(InstructionSpec variant, string dataType, string what, ulong xBits, ulong yBits,
            ulong qBits, ulong remBits, uint status, TrapType trap)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "d" : "f";
            int n = (variant.GetOpcodeValue() & 0x03) + 1;
            int xReg = (n % 4) + 1;
            int yReg = (xReg % 4) + 1;
            int qReg = (yReg % 4) + 1;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Rem_{dataType}_R{n}_{what}",
                Category = "Rem",
                Assembly = $"{prefix}{n} rem a{xReg},a{yReg},a{qReg}",
                DataType = dataType,
                Mnemonic = "rem",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = status,
                ExpectedTrap = trap,
                ExpectedTrapBits = trap == TrapType.DivisionByZero ? 1u << 12 : 1u << 14,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // The register that gets the remainder and the one that gets the quotient start with something in them.
            scenario.InitialRegisters[$"a{n}"] = 0x40800000;
            scenario.InitialRegisters[$"a{qReg}"] = 0x12345678;
            if (isDouble)
            {
                scenario.InitialRegisters[$"e{n}"] = 1;
                scenario.InitialRegisters[$"e{qReg}"] = 0x12345678;
                scenario.InitialRegisters[$"a{xReg}"] = (uint)(xBits >> 32);
                scenario.InitialRegisters[$"e{xReg}"] = (uint)(xBits & 0xFFFFFFFF);
                scenario.InitialRegisters[$"a{yReg}"] = (uint)(yBits >> 32);
                scenario.InitialRegisters[$"e{yReg}"] = (uint)(yBits & 0xFFFFFFFF);
                scenario.ExpectedRegisters[$"a{qReg}"] = (uint)(qBits >> 32);
                scenario.ExpectedRegisters[$"e{qReg}"] = (uint)(qBits & 0xFFFFFFFF);
                scenario.ExpectedRegisters[$"a{n}"] = (uint)(remBits >> 32);
                scenario.ExpectedRegisters[$"e{n}"] = (uint)(remBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters[$"a{xReg}"] = (uint)xBits;
                scenario.InitialRegisters[$"a{yReg}"] = (uint)yBits;
                scenario.ExpectedRegisters[$"a{qReg}"] = (uint)qBits;
                scenario.ExpectedRegisters[$"a{n}"] = (uint)remBits;
            }

            scenario.ExpectedRegisters["st"] = status;
            scenario.ExpectedRegisters["pc"] = DefaultPC + 5;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("rem");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region INT/INTR Scenarios (Integer Conversion from Float)

        private List<ComprehensiveTestScenario> GenerateIntScenarios(InstructionSpec variant, string dataType)
        {
            // INT converts float to integer with truncation
            var scenarios = new List<ComprehensiveTestScenario>();

            // These would require float representation, simplified for now
            scenarios.Add(CreateIntScenario(variant, dataType, 0));  // Zero
            scenarios.Add(CreateIntScenario(variant, dataType, 1));  // Small positive

            return scenarios;
        }

        private ComprehensiveTestScenario CreateIntScenario(InstructionSpec variant, string dataType, uint floatBits)
        {
            string prefix = dataType.ToUpperInvariant();
            // For now, simplified - actual implementation would need float-to-int conversion
            uint result = floatBits;  // Placeholder
            uint flags = FlagCalculator.ForResult(result, dataType);

            string assembly = $"{prefix} INT I1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Int_{floatBits:X}",
                Category = "Int",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "int",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = floatBits;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("int");
            scenario.Tags.Add("conversion");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateIntrScenarios(InstructionSpec variant, string dataType)
        {
            // INTR converts float to integer with rounding
            var scenarios = new List<ComprehensiveTestScenario>();

            scenarios.Add(CreateIntrScenario(variant, dataType, 0));
            scenarios.Add(CreateIntrScenario(variant, dataType, 1));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateIntrScenario(InstructionSpec variant, string dataType, uint floatBits)
        {
            string prefix = dataType.ToUpperInvariant();
            uint result = floatBits;  // Placeholder
            uint flags = FlagCalculator.ForResult(result, dataType);

            string assembly = $"{prefix} INTR I1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Intr_{floatBits:X}",
                Category = "Intr",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "intr",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = floatBits;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("intr");
            scenario.Tags.Add("conversion");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region AXI Scenarios (A to the I'th power - float)

        private List<ComprehensiveTestScenario> GenerateAxiScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // AXI format: Fn AXI <a/r/t>,<i/r/W>
            // Operation: a ** i -> Rn (a to the power of i)
            // Only valid for F (float) and D (double) data types
            if (dataType != "F" && dataType != "D") return scenarios;

            // Test cases: base^exponent
            scenarios.Add(CreateAxiScenario(variant, dataType, 2.0, 0, "PowerOfZero"));    // 2^0 = 1
            scenarios.Add(CreateAxiScenario(variant, dataType, 2.0, 1, "PowerOfOne"));     // 2^1 = 2
            scenarios.Add(CreateAxiScenario(variant, dataType, 2.0, 2, "PowerOfTwo"));     // 2^2 = 4
            scenarios.Add(CreateAxiScenario(variant, dataType, 2.0, 10, "PowerOfTen"));    // 2^10 = 1024
            scenarios.Add(CreateAxiScenario(variant, dataType, 10.0, 2, "TenSquared"));    // 10^2 = 100
            scenarios.Add(CreateAxiScenario(variant, dataType, 1.0, 100, "OneToAny"));     // 1^100 = 1
            scenarios.Add(CreateAxiScenario(variant, dataType, 0.0, 5, "ZeroToPositive")); // 0^5 = 0

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAxiScenario(InstructionSpec variant, string dataType, double baseVal, int exponent, string category)
        {
            string prefix = dataType.ToLowerInvariant();
            double result = Math.Pow(baseVal, exponent);

            // Convert to ND-500 float representation (simplified - actual would need proper conversion)
            uint baseBits = (uint)BitConverter.SingleToInt32Bits((float)baseVal);
            uint resultBits = (uint)BitConverter.SingleToInt32Bits((float)result);

            uint flags = 0;
            if (result == 0.0) flags |= FlagCalculator.ST_ZERO;
            if (result < 0.0) flags |= FlagCalculator.ST_SIGN;

            // AXI is a 2-operand instruction
            string assembly = $"{prefix}1 AXI ${(uint)BitConverter.SingleToInt32Bits((float)baseVal):X}, ${exponent}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Axi_{category}_{baseVal}_{exponent}",
                Category = $"Axi_{category}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "axi",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 4; // 2-operand instruction
            scenario.ExpectedRegisters["i1"] = resultBits;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("axi");
            scenario.Tags.Add("float");
            scenario.Tags.Add("power");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region IXI Scenarios (I to the J'th power - Integer Exponentiation)

        private List<ComprehensiveTestScenario> GenerateIxiScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // IXI: I to the J'th power (integer exponentiation)
            // i^j -> Rn (per ND-500 Reference Manual Chapter 12.2)
            scenarios.Add(CreateIxiScenario(variant, dataType, 0, 4, "ZeroPower"));    // 0^4 = 0
            scenarios.Add(CreateIxiScenario(variant, dataType, 1, 4, "OnePower"));     // 1^4 = 1
            scenarios.Add(CreateIxiScenario(variant, dataType, 2, 3, "TwoToThird"));   // 2^3 = 8
            scenarios.Add(CreateIxiScenario(variant, dataType, 3, 2, "ThreeSquared")); // 3^2 = 9
            scenarios.Add(CreateIxiScenario(variant, dataType, 5, 0, "AnyToZero"));    // 5^0 = 1

            return scenarios;
        }

        private ComprehensiveTestScenario CreateIxiScenario(InstructionSpec variant, string dataType, uint baseVal, uint exponent, string category)
        {
            string prefix = dataType.ToLowerInvariant();
            // IXI computes i^j (exponentiation)
            uint result = IntegerPower(baseVal, exponent);
            uint flags = FlagCalculator.ForResult(result, dataType);

            string assembly = $"{prefix}1 IXI ${baseVal}, ${exponent}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Ixi_{category}_{baseVal}_{exponent}",
                Category = $"Ixi_{category}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "ixi",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 4;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("ixi");
            scenario.Tags.Add("exponentiation");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Calculate integer power (base^exponent) for IXI instruction
        /// </summary>
        private uint IntegerPower(uint baseVal, uint exponent)
        {
            if (exponent == 0) return 1;
            uint result = 1;
            for (uint i = 0; i < exponent; i++)
            {
                result *= baseVal;
            }
            return result;
        }

        #endregion

        #region MULAD Scenarios (Multiply-Add)

        private List<ComprehensiveTestScenario> GenerateMuladScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // MULAD: Multiply-Add operation: result = a * b + c
            scenarios.Add(CreateMuladScenario(variant, dataType, 2, 3, 4, "Basic"));      // 2*3+4 = 10
            scenarios.Add(CreateMuladScenario(variant, dataType, 0, 5, 10, "MulZero"));   // 0*5+10 = 10
            scenarios.Add(CreateMuladScenario(variant, dataType, 5, 0, 10, "MulByZero")); // 5*0+10 = 10
            scenarios.Add(CreateMuladScenario(variant, dataType, 1, 1, 0, "AddZero"));    // 1*1+0 = 1
            scenarios.Add(CreateMuladScenario(variant, dataType, 10, 10, 1, "Large"));    // 10*10+1 = 101

            return scenarios;
        }

        private ComprehensiveTestScenario CreateMuladScenario(InstructionSpec variant, string dataType, uint a, uint b, uint c, string category)
        {
            string prefix = dataType.ToLowerInvariant();
            // MULAD format: tn MULAD <x>,<y> where Rn * x + y -> Rn
            // So: Rn(initial) = a, x = b, y = c, result = a * b + c
            uint result = EdgeCaseValues.MaskToSize(a * b + c, dataType);
            uint flags = FlagCalculator.ForResult(result, dataType);

            // 2 operands: x and y (Rn is implicit in the register prefix)
            string assembly = $"{prefix}1 mulad ${b}, ${c}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Mulad_{category}_{a}_{b}_{c}",
                Category = $"Mulad_{category}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "mulad",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = a;  // Initial value for Rn
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 5; // 2-operand instruction
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("mulad");
            scenario.Tags.Add("multiply-add");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Float/Double Extended Arithmetic (ADD3/SUB2/SUB3/MUL2/MUL3/DIV2/DIV3/MULAD)

        // ----------------------------------------------------------------------
        // Float/double paths for the extended two-/three-address arithmetic and
        // MULAD. Ground truth = nd500x (docs/SYNC-FLOAT-ARITHMETIC-FIXES.md):
        //   * ADD3/SUB2/SUB3/MUL2/MUL3/DIV2/DIV3 read operands as ND-500 NATIVE
        //     bias-256 floats (nd500_read_operand_as_ieee_float CONVERTS native bits
        //     via nd500_float_to_ieee754), compute in host double, and store the
        //     result back as NATIVE bits (nd500_write_operand_from_ieee_float ->
        //     nd500_float_from_ieee754). Flags come from nd500_float_finish: Z if
        //     magnitude==0, S if sign bit set, C and O CLEARED, FU/FO conditional,
        //     DIV also DZ on zero divisor. => expected register bits use the ND500Float/
        //     ND500Double native encoders, NOT BitConverter.
        //   * MULAD: target register Rn AND its x,y operands are all ND-500 NATIVE
        //     bias-256 (Rn via nd500_float_to/from_ieee754, x/y via the now-native
        //     read helper). Positive cases still validate FLAGS ONLY (Z/S are
        //     representation-invariant) and negatives are trap-only.
        //     Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
        //
        // Trap mapping (verified against test/test_instruction_validation.c): the
        // runner maps a newly-set FO bit (1<<14) to "FloatingOverflow", a newly-set
        // FU bit (1<<13) to "FloatingUnderflow" and the DZ bit (1<<12) to
        // "DivisionByZero" (one name per bit, ND-05.009.4 section 6.5.2).
        // For trap tests the runner skips register/flag validation once the trap
        // type matches, so those scenarios only need the initial state + the trap.
        // ----------------------------------------------------------------------

        private const uint ST_Z_FLT  = 0x20;    // Zero
        private const uint ST_S_FLT  = 0x80;    // Sign
        private const uint ST_DZ_FLT = 0x1000;  // Divide-by-zero
        private const uint ST_FU_FLT = 0x2000;  // Floating underflow
        private const uint ST_FO_FLT = 0x4000;  // Floating overflow

        /// <summary>
        /// Compute the ST flags nd500_float_finish would set for an IEEE result:
        /// Z if magnitude is zero (so -0.0 counts), S if the sign bit is set,
        /// C and O cleared, FU if a nonzero finite result is below 1e-38, FO if
        /// the result is infinity or NaN.
        /// </summary>
        private static uint FloatFinishFlags(double result)
        {
            uint st = 0;
            bool fo = double.IsInfinity(result) || double.IsNaN(result);
            bool fu = !fo && result != 0.0 && Math.Abs(result) < 1e-38;
            if (result == 0.0) st |= ST_Z_FLT;            // magnitude test (+0 and -0)
            if (double.IsNegative(result)) st |= ST_S_FLT; // sign bit (true for -0.0 too)
            if (fo) st |= ST_FO_FLT;
            if (fu) st |= ST_FU_FLT;
            return st;
        }

        // ND-500 NATIVE (bias-256) register encodings via the FULL-RANGE codec -- the
        // emulator reads/writes float operands with nd500_native_single/double_<->double,
        // which span the whole native range (+/-8.6e-78 .. +/-5.8e76), so trap operands
        // like 1e40 / 1e-40 encode correctly (FromIeee754Single would clamp them).
        // Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
        private static uint FloatBitsNative(double v) => ND500Float.FromDoubleNative(v, out _, out _).Bits;
        private static (uint lo, uint hi) DoubleBitsNative(double v)
        {
            ulong b = ND500Double.FromDoubleNative(v, out _, out _).Bits;
            return ((uint)(b & 0xFFFFFFFF), (uint)(b >> 32));
        }

        private static double ApplyFloatOp(string mnemonic, double a, double b)
        {
            switch (mnemonic)
            {
                case "add3": return a + b;
                case "sub2":
                case "sub3": return a - b;
                case "mul2":
                case "mul3": return a * b;
                case "div2":
                case "div3": return a / b;
                default: return 0.0;
            }
        }

        private List<ComprehensiveTestScenario> GenerateFloatExtendedArithmeticScenarios(
            InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            if (mnemonic == "mulad")
            {
                // Positive (flags-only): Rn * x + y
                scenarios.Add(CreateFloatMuladScenario(variant, dataType, 2.0, 3.0, 4.0, "Basic", TrapType.None));       // 10 -> st 0
                scenarios.Add(CreateFloatMuladScenario(variant, dataType, 0.0, 0.0, 0.0, "Zero", TrapType.None));        // 0  -> Z
                scenarios.Add(CreateFloatMuladScenario(variant, dataType, 1.0, -3.0, 0.0, "Negative", TrapType.None));   // -3 -> S
                // Negative/trap: drive the exceptional result through Rn*x (y=0), within
                // the loadable native range. 1e40*1e40 = 1e80 -> FO ; 1e-40*1e-40 = 1e-80 -> FU.
                scenarios.Add(CreateFloatMuladScenario(variant, dataType, 1e-40, 1e-40, 0.0, "Underflow", TrapType.FloatingUnderflow));
                scenarios.Add(CreateFloatMuladScenario(variant, dataType, 1e40, 1e40, 0.0, "Overflow", TrapType.FloatingOverflow));
                return scenarios;
            }

            // ---- Positive cases ----
            // Normal (distinct nonzero result), zero result (Z), negative result (S)
            switch (mnemonic)
            {
                case "add3":
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 1.5, 2.25, "Normal", TrapType.None));    // 3.75
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 2.0, -2.0, "Zero", TrapType.None));       // 0.0 -> Z
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, -1.0, -2.0, "Negative", TrapType.None));  // -3.0 -> S
                    break;
                case "sub2":
                case "sub3":
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 5.0, 1.25, "Normal", TrapType.None));    // 3.75
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 2.5, 2.5, "Zero", TrapType.None));       // 0.0 -> Z
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 1.0, 2.0, "Negative", TrapType.None));   // -1.0 -> S
                    break;
                case "mul2":
                case "mul3":
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 1.5, 2.0, "Normal", TrapType.None));     // 3.0
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 0.0, 5.0, "Zero", TrapType.None));       // 0.0 -> Z
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, -2.0, 3.0, "Negative", TrapType.None));  // -6.0 -> S
                    break;
                case "div2":
                case "div3":
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 7.5, 2.0, "Normal", TrapType.None));     // 3.75
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 0.0, 5.0, "Zero", TrapType.None));       // 0.0 -> Z
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, -6.0, 2.0, "Negative", TrapType.None));  // -3.0 -> S
                    break;
            }

            // ---- Negative / trap cases ----
            // FU/FO are defined by the NATIVE bias-256 exponent range (manual 2.5.1.4/
            // 2.5.3.6 + trap defs): magnitude range is ~[8.6e-78, 5.8e76]. A result
            // outside that range traps. Operands must be loadable (within that range),
            // so we drive the exceptional result through the arithmetic itself.
            //   Overflow  (|result| >= ~5.8e76): reachable for every op.
            //   Underflow (0 < |result| < ~8.6e-78): only cleanly reachable via a
            //     product/quotient (a sum/difference of loadable operands cannot fall
            //     below the minimum except by fragile near-cancellation), so ADD3/SUB
            //     get no underflow negative -- FU is covered by MUL/DIV.
            switch (mnemonic)
            {
                case "add3":
                    // 5e76 + 5e76 = 1e77 > 5.8e76 -> FO
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 5e76, 5e76, "Overflow", TrapType.FloatingOverflow));
                    break;
                case "sub2":
                case "sub3":
                    // 5e76 - (-5e76) = 1e77 > 5.8e76 -> FO
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 5e76, -5e76, "Overflow", TrapType.FloatingOverflow));
                    break;
                case "mul2":
                case "mul3":
                    // 1e40 * 1e40 = 1e80 -> FO ; 1e-40 * 1e-40 = 1e-80 -> FU
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 1e40, 1e40, "Overflow", TrapType.FloatingOverflow));
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 1e-40, 1e-40, "Underflow", TrapType.FloatingUnderflow));
                    break;
                case "div2":
                case "div3":
                    // 1e40 / 1e-40 = 1e80 -> FO ; 1e-40 / 1e40 = 1e-80 -> FU ; /0 -> DZ
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 1e40, 1e-40, "Overflow", TrapType.FloatingOverflow));
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 1e-40, 1e40, "Underflow", TrapType.FloatingUnderflow));
                    scenarios.Add(CreateFloatArithScenario(variant, dataType, mnemonic, 6.0, 0.0, "DivByZero", TrapType.DivisionByZero));
                    break;
            }

            return scenarios;
        }

        /// <summary>
        /// Build one ADD3/SUB2/SUB3/MUL2/MUL3/DIV2/DIV3 float or double scenario.
        /// Two-address forms (sub2/mul2/div2) write the destination into operand[0]
        /// (A1); three-address forms (add3/sub3/mul3/div3) write into operand[2]
        /// (A3). Registers hold ND-500 NATIVE bias-256 float/double bits.
        /// </summary>
        private ComprehensiveTestScenario CreateFloatArithScenario(
            InstructionSpec variant, string dataType, string mnemonic,
            double a, double b, string label, TrapType trap)
        {
            bool isDouble = dataType == "D";
            bool threeOp = mnemonic.EndsWith("3");
            int destReg = threeOp ? 3 : 1;
            string operands = threeOp ? "A1,A2,A3" : "A1,A2";
            string assembly = $"{dataType} {mnemonic.ToUpperInvariant()} {operands}";

            // The value the CPU actually sees (F narrows through single precision).
            double av = isDouble ? a : (double)(float)a;
            double bv = isDouble ? b : (double)(float)b;
            double result = ApplyFloatOp(mnemonic, av, bv);
            uint flags = FloatFinishFlags(result);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{Capitalize(mnemonic)}{dataType}_{label}",
                Category = $"{Capitalize(mnemonic)}Float",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = trap,
                ValidateNoTrap = (trap == TrapType.None),
                // ND-05.009.4 6.5.1 gives the value after a float divide by zero, not C and O:
                // those two bits are not compared.
                StUnchecked = trap == TrapType.DivisionByZero ? (1u << 6) | (1u << 9) : 0u,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                var (alo, ahi) = DoubleBitsNative(a);
                var (blo, bhi) = DoubleBitsNative(b);
                scenario.InitialRegisters["a1"] = ahi;
                scenario.InitialRegisters["e1"] = alo;
                scenario.InitialRegisters["a2"] = bhi;
                scenario.InitialRegisters["e2"] = blo;
                if (threeOp)
                {
                    scenario.InitialRegisters["a3"] = 0;
                    scenario.InitialRegisters["e3"] = 0;
                }
            }
            else
            {
                scenario.InitialRegisters["a1"] = FloatBitsNative(a);
                scenario.InitialRegisters["a2"] = FloatBitsNative(b);
                if (threeOp)
                    scenario.InitialRegisters["a3"] = 0;
            }

            if (trap == TrapType.None)
            {
                // Positive case: PC advances 2 bytes (same encoding as the integer
                // register form, e.g. "W ADD3 I1,I2,I3", which validates at +2).
                scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
                scenario.ExpectedRegisters["st"] = flags;
                if (isDouble)
                {
                    // An = HIGH half, En = LOW - as the initial-state blocks in this
                    // same file already do (see :2638 and :2731). This one was swapped.
                    var (rlo, rhi) = DoubleBitsNative(result);
                    scenario.ExpectedRegisters[$"a{destReg}"] = rhi;
                    scenario.ExpectedRegisters[$"e{destReg}"] = rlo;
                }
                else
                {
                    scenario.ExpectedRegisters[$"a{destReg}"] = FloatBitsNative(result);
                }
            }
            // Trap cases: the runner validates only the trap type; no expected
            // registers/flags are needed (and would be skipped anyway).

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add(mnemonic);
            scenario.Tags.Add(isDouble ? "double" : "single");
            if (trap != TrapType.None)
                scenario.Tags.Add("trap");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Build one MULAD float/double scenario (Rn = Rn*x + y). Flags-only for
        /// positive cases because the target register uses ND-500 native encoding;
        /// negatives put the exceptional value in y so the trap is independent of
        /// that conversion.
        /// </summary>
        private ComprehensiveTestScenario CreateFloatMuladScenario(
            InstructionSpec variant, string dataType, double rn, double x, double y,
            string label, TrapType trap)
        {
            bool isDouble = dataType == "D";
            // Target register 1: "F1 MULAD A2,A3" / "D1 MULAD A2,A3".
            string assembly = $"{dataType}1 MULAD A2,A3";

            double rnv = isDouble ? rn : (double)(float)rn;
            double xv = isDouble ? x : (double)(float)x;
            double yv = isDouble ? y : (double)(float)y;
            double result = rnv * xv + yv;
            uint flags = FloatFinishFlags(result);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"MuladF{(isDouble ? "D" : "")}_{label}",
                Category = "MuladFloat",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "mulad",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = trap,
                ValidateNoTrap = (trap == TrapType.None),
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // Rn (A1), x (A2), y (A3) are all ND-500 NATIVE bias-256 for MULAD.
            if (isDouble)
            {
                var (rlo, rhi) = DoubleBitsNative(rn);
                var (xlo, xhi) = DoubleBitsNative(x);
                var (ylo, yhi) = DoubleBitsNative(y);
                scenario.InitialRegisters["a1"] = rhi;
                scenario.InitialRegisters["e1"] = rlo;
                scenario.InitialRegisters["a2"] = xhi;
                scenario.InitialRegisters["e2"] = xlo;
                scenario.InitialRegisters["a3"] = yhi;
                scenario.InitialRegisters["e3"] = ylo;
            }
            else
            {
                scenario.InitialRegisters["a1"] = FloatBitsNative(rn);
                scenario.InitialRegisters["a2"] = FloatBitsNative(x);
                scenario.InitialRegisters["a3"] = FloatBitsNative(y);
            }

            if (trap == TrapType.None)
            {
                // Flags-only validation (Z/S are representation-invariant); the
                // result register and PC size are intentionally not asserted.
                scenario.ExpectedRegisters["st"] = flags;
            }

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("mulad");
            scenario.Tags.Add(isDouble ? "double" : "single");
            if (trap != TrapType.None)
                scenario.Tags.Add("trap");

            scenario.GenerateId();
            return scenario;
        }

        private static string Capitalize(string s) =>
            string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        #endregion

        #region Packed Arithmetic Scenarios

        // PADD - Packed Add
        private List<ComprehensiveTestScenario> GeneratePaddScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            // Packed operations work on multiple elements in parallel
            scenarios.Add(CreatePackedScenario(variant, dataType, "padd", 0x01020304, 0x01010101, 0x02030405, "Basic"));
            scenarios.Add(CreatePackedScenario(variant, dataType, "padd", 0, 0, 0, "Zero"));
            return scenarios;
        }

        // PADDR - Packed Add Reverse
        private List<ComprehensiveTestScenario> GeneratePaddrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            scenarios.Add(CreatePackedScenario(variant, dataType, "paddr", 0x01010101, 0x01020304, 0x02030405, "Basic"));
            return scenarios;
        }

        // PSUB - Packed Subtract
        private List<ComprehensiveTestScenario> GeneratePsubScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            scenarios.Add(CreatePackedScenario(variant, dataType, "psub", 0x05050505, 0x01010101, 0x04040404, "Basic"));
            scenarios.Add(CreatePackedScenario(variant, dataType, "psub", 0x10101010, 0x10101010, 0, "Equal"));
            return scenarios;
        }

        // PSUBR - Packed Subtract Reverse
        private List<ComprehensiveTestScenario> GeneratePsubrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            scenarios.Add(CreatePackedScenario(variant, dataType, "psubr", 0x01010101, 0x05050505, 0x04040404, "Basic"));
            return scenarios;
        }

        // PMPY - Packed Multiply
        private List<ComprehensiveTestScenario> GeneratePmpyScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            scenarios.Add(CreatePackedScenario(variant, dataType, "pmpy", 0x02020202, 0x03030303, 0x06060606, "Basic"));
            scenarios.Add(CreatePackedScenario(variant, dataType, "pmpy", 0x01010101, 0, 0, "MulZero"));
            return scenarios;
        }

        // PMPYR - Packed Multiply Reverse
        private List<ComprehensiveTestScenario> GeneratePmpyrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            scenarios.Add(CreatePackedScenario(variant, dataType, "pmpyr", 0x03030303, 0x02020202, 0x06060606, "Basic"));
            return scenarios;
        }

        // PPACK - Pack (2-operand: PPACK <src>, <dest>)
        private List<ComprehensiveTestScenario> GeneratePpackScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            scenarios.Add(CreatePacked2OpScenario(variant, "ppack", 0x00010002, 0x01020304, "Basic"));
            return scenarios;
        }

        // PPACKR - Pack Reverse (2-operand)
        private List<ComprehensiveTestScenario> GeneratePpackrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            scenarios.Add(CreatePacked2OpScenario(variant, "ppackr", 0x00030004, 0x01020304, "Basic"));
            return scenarios;
        }

        // PUPACK - Unpack (2-operand: PUPACK <src>, <dest>)
        private List<ComprehensiveTestScenario> GeneratePupackScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            scenarios.Add(CreatePacked2OpScenario(variant, "pupack", 0x01020304, 0x00010002, "Basic"));
            return scenarios;
        }

        // PUPACKR - Unpack Reverse (2-operand)
        private List<ComprehensiveTestScenario> GeneratePupackrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            scenarios.Add(CreatePacked2OpScenario(variant, "pupackr", 0x01020304, 0x00030004, "Basic"));
            return scenarios;
        }

        // PSUM - Sum of Products: x * y + Rn -> Rn
        private List<ComprehensiveTestScenario> GeneratePsumScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // PSUM is a multiply-add accumulator: x * y + Rn -> Rn
            // Test with various x, y, and initial Rn values
            scenarios.Add(CreatePsumScenario(variant, dataType, 2, 3, 0, "Basic"));     // 2*3 + 0 = 6
            scenarios.Add(CreatePsumScenario(variant, dataType, 2, 3, 10, "WithAcc")); // 2*3 + 10 = 16
            scenarios.Add(CreatePsumScenario(variant, dataType, 0, 5, 7, "MulZero"));  // 0*5 + 7 = 7
            scenarios.Add(CreatePsumScenario(variant, dataType, 1, 1, 0, "OneOne"));   // 1*1 + 0 = 1

            return scenarios;
        }

        private ComprehensiveTestScenario CreatePsumScenario(InstructionSpec variant, string dataType, uint x, uint y, uint initialRn, string category)
        {
            string prefix = dataType.ToLowerInvariant();
            uint result = EdgeCaseValues.MaskToSize(x * y + initialRn, dataType);
            uint flags = FlagCalculator.ForResult(result, dataType);

            string assembly = $"{prefix}1 PSUM ${x}, ${y}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Psum_{category}_{x}_{y}_{initialRn}",
                Category = $"Psum_{category}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "psum",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialRn;  // Initial accumulator value
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 4; // 2-operand instruction
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("psum");
            scenario.Tags.Add("multiply-add");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreatePackedScenario(InstructionSpec variant, string dataType, string mnemonic, uint operand1, uint operand2, uint expectedResult, string category)
        {
            uint flags = FlagCalculator.ForResult(expectedResult, "W"); // BCD uses word-sized flags

            // Packed BCD instructions (PADD, PSUB, PMPY, PPACK, PUPACK, etc.) do NOT use data type prefix
            // They are 3-operand instructions: <src1>, <src2>, <dest>
            // Use register operands I1, I2 as sources and I3 as destination
            string assembly = $"{mnemonic.ToUpperInvariant()} I1, I2, I3";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{category}_{operand1:X}_{operand2:X}",
                Category = $"{mnemonic}_{category}",
                Assembly = assembly,
                DataType = "W", // BCD instructions work on word-sized operands
                Mnemonic = mnemonic,
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = operand1;
            scenario.InitialRegisters["i2"] = operand2;
            scenario.InitialRegisters["i3"] = 0; // Destination register
            scenario.InitialRegisters["st"] = 0;

            // Instruction is 5 bytes: FE B0 D0 D1 D2 (opcode + 3 register operands)
            scenario.ExpectedRegisters["pc"] = DefaultPC + 5;
            scenario.ExpectedRegisters["i3"] = expectedResult; // Result goes to I3
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add(mnemonic);
            scenario.Tags.Add("packed");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreatePacked2OpScenario(InstructionSpec variant, string mnemonic, uint operand1, uint expectedResult, string category)
        {
            uint flags = FlagCalculator.ForResult(expectedResult, "W"); // BCD uses word-sized flags

            // 2-operand pack/unpack instructions: MNEMONIC <src>, <dest>
            string assembly = $"{mnemonic.ToUpperInvariant()} I1, I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{category}_{operand1:X}",
                Category = $"{mnemonic}_{category}",
                Assembly = assembly,
                DataType = "W", // BCD instructions work on word-sized operands
                Mnemonic = mnemonic,
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = operand1;
            scenario.InitialRegisters["i2"] = 0; // Destination register
            scenario.InitialRegisters["st"] = 0;

            // Instruction is 4 bytes: FE B5 D0 D1 (opcode + 2 register operands)
            scenario.ExpectedRegisters["pc"] = DefaultPC + 4;
            scenario.ExpectedRegisters["i2"] = expectedResult; // Result goes to I2
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add(mnemonic);
            scenario.Tags.Add("packed");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Helper Methods

        private int GetConstantInstructionSize(uint constant)
        {
            if (constant <= 63) return SIZE_SMALL_CONST;
            if (constant <= 255) return SIZE_CD_CONST;
            if (constant <= 65535) return SIZE_CE_CONST;
            return SIZE_CF_CONST;
        }

        #endregion

        #region Float/Double Arithmetic Support

        /// <summary>
        /// Override to include F (float) and D (double) data types for arithmetic operations.
        /// Variants are ordered by data type: first group is BY, then H, W, F, D.
        /// </summary>
        public override List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            if (variants.Count == 0)
                return scenarios;

            for (int v = 0; v < variants.Count; v++)
            {
                var variant = variants[v];

                // REM is float-only (manual section 10.33: 0xFE58-5B = Fn REM, 0xFE5C-5F = Dn REM,
                // NO integer variants) -- its VariantNumber indexes its own prefix list
                // (0=F, 1=D), not the global 0=BY..4=D table. The old path mapped
                // variant 0 to "BY" and generated integer-modulo tests that all failed
                // assembly, leaving REM with zero coverage (found 2026-07-09).
                if (mnemonic.ToLowerInvariant() == "rem")
                {
                    scenarios.AddRange(GenerateRemScenarios(variant, variant.VariantNumber == 0 ? "F" : "D"));
                    continue;
                }

                // Get data type from variant's VariantNumber field
                // JSON has correct mapping: 0=BY, 1=H, 2=W, 3=F, 4=D
                string dataType = DataTypeOf(variant);

                // Integer types - use normal generation
                if (IsIntegerDataType(dataType))
                {
                    scenarios.AddRange(GenerateForVariant(variant, dataType));
                }
                // Float/Double types - generate specialized tests for supported ops
                else if (dataType == "F" || dataType == "D")
                {
                    string mnemonicLower = mnemonic.ToLowerInvariant();
                    if (mnemonicLower == "+" || mnemonicLower == "-" ||
                        mnemonicLower == "*" || mnemonicLower == "/" ||
                        mnemonicLower == "abs" || mnemonicLower == "neg" ||
                        mnemonicLower == "incr" || mnemonicLower == "decr")
                    {
                        scenarios.AddRange(GenerateFloatArithmeticScenarios(variant, dataType, mnemonicLower));
                    }
                    // Float/double variants of the extended two-/three-address ops
                    // plus MULAD. These were DEFERRED silent no-ops in the emulator
                    // and had ZERO test coverage because this F/D branch never routed
                    // them (see docs/SYNC-FLOAT-ARITHMETIC-FIXES.md). They reach here
                    // only for VariantNumber 3 (F) and 4 (D), so exactly one F and one
                    // D scenario-set is produced per mnemonic.
                    else if (mnemonicLower == "add3" || mnemonicLower == "sub2" ||
                             mnemonicLower == "sub3" || mnemonicLower == "mul2" ||
                             mnemonicLower == "mul3" || mnemonicLower == "div2" ||
                             mnemonicLower == "div3" || mnemonicLower == "mulad")
                    {
                        scenarios.AddRange(GenerateFloatExtendedArithmeticScenarios(variant, dataType, mnemonicLower));
                    }
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Generate float/double arithmetic test scenarios
        /// Tests F1+, F1-, D1+, D1-, F INCR, D INCR, F DECR, D DECR
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateFloatArithmeticScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            bool isDouble = dataType == "D";
            string prefix = dataType;

            // IEEE 754 test values (as uint32 bit patterns)
            // Float: 0x3F800000 = 1.0, 0x40000000 = 2.0, 0x40400000 = 3.0
            // Float test values in ND-500 format (NOT IEEE 754!)
            // Use ND500Float.FromIeee754Single() to convert standard float values
            uint[] floatValues = {
                ND500Float.FromIeee754Single(0.0f).Bits,    // 0.0
                ND500Float.FromIeee754Single(1.0f).Bits,    // 1.0
                ND500Float.FromIeee754Single(2.0f).Bits,    // 2.0
                ND500Float.FromIeee754Single(3.0f).Bits,    // 3.0
                ND500Float.FromIeee754Single(10.0f).Bits,   // 10.0
                ND500Float.FromIeee754Single(100.0f).Bits,  // 100.0
                ND500Float.FromIeee754Single(-1.0f).Bits,   // -1.0
                ND500Float.FromIeee754Single(-10.0f).Bits,  // -10.0
            };

            // Double test values in ND-500 format (full 64-bit values)
            // Use ND500Double.FromIeee754Double() to convert standard double values
            ulong[] doubleValues = {
                ND500Double.FromIeee754Double(0.0).Bits,    // 0.0
                ND500Double.FromIeee754Double(1.0).Bits,    // 1.0
                ND500Double.FromIeee754Double(2.0).Bits,    // 2.0
                ND500Double.FromIeee754Double(3.0).Bits,    // 3.0
                ND500Double.FromIeee754Double(10.0).Bits,   // 10.0
                ND500Double.FromIeee754Double(100.0).Bits,  // 100.0
                ND500Double.FromIeee754Double(-1.0).Bits,   // -1.0
                ND500Double.FromIeee754Double(-10.0).Bits,  // -10.0
            };

            // Generate scenarios differently for floats vs doubles
            // Doubles use 64-bit values stored in memory with ABSOLUTE addressing
            // Floats use 32-bit immediate constants
            switch (mnemonic)
            {
                case "+":
                    if (isDouble)
                    {
                        for (int i = 0; i < doubleValues.Length; i++)
                            scenarios.Add(CreateDoubleAddScenario(variant, doubleValues[i], doubleValues[Math.Min(i + 1, doubleValues.Length - 1)], i));
                    }
                    else
                    {
                        for (int i = 0; i < floatValues.Length; i++)
                            scenarios.Add(CreateFloatAddScenario(variant, dataType, floatValues[i], floatValues[Math.Min(i + 1, floatValues.Length - 1)], i));
                    }
                    break;

                case "-":
                    if (isDouble)
                    {
                        for (int i = 0; i < doubleValues.Length; i++)
                            scenarios.Add(CreateDoubleSubScenario(variant, doubleValues[i], doubleValues[Math.Min(i + 1, doubleValues.Length - 1)], i));
                    }
                    else
                    {
                        for (int i = 0; i < floatValues.Length; i++)
                            scenarios.Add(CreateFloatSubScenario(variant, dataType, floatValues[i], floatValues[Math.Min(i + 1, floatValues.Length - 1)], i));
                    }
                    break;

                case "incr":
                    if (isDouble)
                    {
                        for (int i = 0; i < doubleValues.Length; i++)
                            scenarios.Add(CreateDoubleIncrScenario(variant, doubleValues[i], i));
                    }
                    else
                    {
                        for (int i = 0; i < floatValues.Length; i++)
                            scenarios.Add(CreateFloatIncrScenario(variant, dataType, floatValues[i], i));
                    }
                    break;

                case "decr":
                    if (isDouble)
                    {
                        for (int i = 0; i < doubleValues.Length; i++)
                            scenarios.Add(CreateDoubleDecrScenario(variant, doubleValues[i], i));
                    }
                    else
                    {
                        for (int i = 0; i < floatValues.Length; i++)
                            scenarios.Add(CreateFloatDecrScenario(variant, dataType, floatValues[i], i));
                    }
                    break;

                case "*":
                    if (isDouble)
                    {
                        for (int i = 0; i < doubleValues.Length; i++)
                            scenarios.Add(CreateDoubleMulScenario(variant, doubleValues[i], doubleValues[Math.Min(i + 1, doubleValues.Length - 1)], i));
                    }
                    else
                    {
                        for (int i = 0; i < floatValues.Length; i++)
                            scenarios.Add(CreateFloatMulScenario(variant, dataType, floatValues[i], floatValues[Math.Min(i + 1, floatValues.Length - 1)], i));
                    }
                    break;

                case "/":
                    if (isDouble)
                    {
                        for (int i = 0; i < doubleValues.Length; i++)
                        {
                            ulong operand = doubleValues[Math.Min(i + 1, doubleValues.Length - 1)];
                            if (operand != 0)
                                scenarios.Add(CreateDoubleDivScenario(variant, doubleValues[i], operand, i));
                        }
                    }
                    else
                    {
                        for (int i = 0; i < floatValues.Length; i++)
                        {
                            uint operand = floatValues[Math.Min(i + 1, floatValues.Length - 1)];
                            if (operand != 0)
                                scenarios.Add(CreateFloatDivScenario(variant, dataType, floatValues[i], operand, i));
                        }
                    }
                    break;

                case "abs":
                    // Note: nd500-as produces same opcode (0xFF0C) for both F and D ABS.
                    // The emulator treats this as F (32-bit). Skip D tests since they're
                    // indistinguishable from F at runtime.
                    if (!isDouble)
                    {
                        for (int i = 0; i < floatValues.Length; i++)
                            scenarios.Add(CreateFloatAbsScenario(variant, dataType, floatValues[i], i));
                    }
                    break;

                case "neg":
                    // Note: nd500-as produces same opcode (0x94) for both F and D NEG.
                    // The emulator treats this as F (32-bit). Skip D tests since they're
                    // indistinguishable from F at runtime.
                    if (!isDouble)
                    {
                        for (int i = 0; i < floatValues.Length; i++)
                            scenarios.Add(CreateFloatNegScenario(variant, dataType, floatValues[i], i));
                    }
                    break;
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateFloatAddScenario(InstructionSpec variant, string dataType, uint regValue, uint operandValue, int index)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "d" : "f";

            // Assembly: F1 + $0xoperand or D1 + $0xoperand ($ = immediate constant)
            string assembly = $"{prefix}1 + $0x{operandValue:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"FloatAdd_{dataType}_{index}_{regValue:X}",
                Category = "FloatAdd",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "+",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,  // Float ops typically only set Z/S
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,  // May trap on FPU errors
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            if (isDouble)
            {
                // DOUBLE REGISTER PAIR ORDER, corrected 2026-07-30: D1 = A1:E1 with A1 the
                // HIGH half and E1 the LOW half (Registers.cs: "LOW 32 bits of D1 when used
                // for double precision (D1 = A1:E1, An is the high half)"). This generator had
                // the halves SWAPPED - it put the high word in e1 - so every D-type scenario it
                // produced was unsatisfiable: RetroCore's own CPU failed the test file RetroCore
                // itself generated, at DoubleSub_D_0_0, and so did the nd500x C port, which
                // independently implements
                // A1 = high. Two independent CPUs plus the register model agreeing against one
                // generator is what settles the direction.
                scenario.InitialRegisters["a1"] = regValue;   // High 32 bits
                scenario.InitialRegisters["e1"] = 0;          // Low 32 bits

                // Calculate double result using ND-500 format conversion
                // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
                ulong resultBits = ND500ExactFloat.AddD((ulong)regValue << 32, (ulong)operandValue << 32);
                scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters["a1"] = regValue;

                // Calculate float result using ND-500 format conversion
                // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
                scenario.ExpectedRegisters["a1"] = ND500ExactFloat.Add(regValue, operandValue);
            }
            scenario.InitialRegisters["st"] = 0;

            // PC advances by instruction size (6 bytes for float ops with 32-bit constant operand)
            scenario.ExpectedRegisters["pc"] = DefaultPC + 6;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("add");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateFloatSubScenario(InstructionSpec variant, string dataType, uint regValue, uint operandValue, int index)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "d" : "f";

            string assembly = $"{prefix}1 - $0x{operandValue:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"FloatSub_{dataType}_{index}_{regValue:X}",
                Category = "FloatSub",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "-",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            if (isDouble)
            {
                scenario.InitialRegisters["a1"] = regValue;   // High 32 bits (D1 = A1:E1, A1 is the HIGH half)
                scenario.InitialRegisters["e1"] = 0;          // Low 32 bits

                // Calculate double result using ND-500 format conversion
                // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
                ulong resultBits = ND500ExactFloat.SubD((ulong)regValue << 32, (ulong)operandValue << 32);
                scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters["a1"] = regValue;

                // Calculate float result using ND-500 format conversion
                // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
                scenario.ExpectedRegisters["a1"] = ND500ExactFloat.Sub(regValue, operandValue);
            }
            scenario.InitialRegisters["st"] = 0;

            // PC advances by instruction size (6 bytes for float ops with 32-bit constant operand)
            scenario.ExpectedRegisters["pc"] = DefaultPC + 6;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("sub");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateFloatIncrScenario(InstructionSpec variant, string dataType, uint operandValue, int index)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "D" : "F";

            // F1 INCR or D1 INCR - increment register by 1 (manual 10.7: t INCR <operand>)
            string assembly = $"{prefix} INCR A1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"FloatIncr_{dataType}_{index}_{operandValue:X}",
                Category = "FloatIncr",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "incr",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                scenario.InitialRegisters["a1"] = operandValue;   // High 32 bits (D1 = A1:E1, A1 is the HIGH half)
                scenario.InitialRegisters["e1"] = 0;          // Low 32 bits

                // Calculate result: value + 1.0 using ND-500 format conversion
                ulong resultBits = ND500ExactFloat.AddD((ulong)operandValue << 32, ND500ExactFloat.DoubleOne);
                scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters["a1"] = operandValue;

                // Calculate result: value + 1.0 using ND-500 format conversion
                scenario.ExpectedRegisters["a1"] = ND500ExactFloat.Add(operandValue, ND500ExactFloat.SingleOne);
            }

            // PC advances
            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly).Bytes.Length;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("incr");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateFloatDecrScenario(InstructionSpec variant, string dataType, uint operandValue, int index)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "D" : "F";

            // F1 DECR or D1 DECR - decrement register by 1 (manual 10.7: t INCR <operand>)
            string assembly = $"{prefix} DECR A1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"FloatDecr_{dataType}_{index}_{operandValue:X}",
                Category = "FloatDecr",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "decr",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                scenario.InitialRegisters["a1"] = operandValue;   // High 32 bits (D1 = A1:E1, A1 is the HIGH half)
                scenario.InitialRegisters["e1"] = 0;          // Low 32 bits

                // Calculate result: value - 1.0 using ND-500 format conversion
                ulong resultBits = ND500ExactFloat.SubD((ulong)operandValue << 32, ND500ExactFloat.DoubleOne);
                scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters["a1"] = operandValue;

                // Calculate result: value - 1.0 using ND-500 format conversion
                scenario.ExpectedRegisters["a1"] = ND500ExactFloat.Sub(operandValue, ND500ExactFloat.SingleOne);
            }

            // PC advances
            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly).Bytes.Length;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("decr");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateFloatMulScenario(InstructionSpec variant, string dataType, uint regValue, uint operandValue, int index)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "d" : "f";

            string assembly = $"{prefix}1 * $0x{operandValue:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"FloatMul_{dataType}_{index}_{regValue:X}",
                Category = "FloatMul",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "*",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            if (isDouble)
            {
                scenario.InitialRegisters["a1"] = regValue;   // High 32 bits (D1 = A1:E1, A1 is the HIGH half)
                scenario.InitialRegisters["e1"] = 0;          // Low 32 bits

                // Calculate double result using ND-500 format conversion
                // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
                ulong resultBits = ND500ExactFloat.MulD((ulong)regValue << 32, (ulong)operandValue << 32);
                scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters["a1"] = regValue;

                // Calculate float result using ND-500 format conversion
                // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
                scenario.ExpectedRegisters["a1"] = ND500ExactFloat.Mul(regValue, operandValue);
            }
            scenario.InitialRegisters["st"] = 0;

            // PC advances by instruction size (6 bytes for float ops with 32-bit constant operand)
            scenario.ExpectedRegisters["pc"] = DefaultPC + 6;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("mul");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateFloatDivScenario(InstructionSpec variant, string dataType, uint regValue, uint operandValue, int index)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "d" : "f";

            string assembly = $"{prefix}1 / $0x{operandValue:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"FloatDiv_{dataType}_{index}_{regValue:X}",
                Category = "FloatDiv",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "/",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            if (isDouble)
            {
                scenario.InitialRegisters["a1"] = regValue;   // High 32 bits (D1 = A1:E1, A1 is the HIGH half)
                scenario.InitialRegisters["e1"] = 0;          // Low 32 bits

                // Calculate double result using ND-500 format conversion
                // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
                ulong resultBits = (((ulong)operandValue << 32) & 0x7FC0000000000000ul) == 0 ? 0ul : ND500ExactFloat.DivD((ulong)regValue << 32, (ulong)operandValue << 32);
                scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters["a1"] = regValue;

                // Calculate float result using ND-500 format conversion
                // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
                scenario.ExpectedRegisters["a1"] = (operandValue & 0x7FC00000u) == 0 ? 0u : ND500ExactFloat.Div(regValue, operandValue);
            }
            scenario.InitialRegisters["st"] = 0;

            // PC advances by instruction size (6 bytes for float ops with 32-bit constant operand)
            scenario.ExpectedRegisters["pc"] = DefaultPC + 6;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("div");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateFloatAbsScenario(InstructionSpec variant, string dataType, uint operandValue, int index)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "D" : "F";

            // F1 ABS or D1 ABS - absolute value (manual 10.7: t INCR <operand>)
            string assembly = $"{prefix}1 ABS";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"FloatAbs_{dataType}_{index}_{operandValue:X}",
                Category = "FloatAbs",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "abs",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                scenario.InitialRegisters["a1"] = operandValue;   // High 32 bits (D1 = A1:E1, A1 is the HIGH half)
                scenario.InitialRegisters["e1"] = 0;          // Low 32 bits

                // ABS just clears the sign bit - don't convert through IEEE 754
                // Per ND-500 manual: Float ABS clears the sign bit
                ulong fullValue = (ulong)operandValue << 32;
                ulong resultBits = fullValue & 0x7FFFFFFFFFFFFFFFUL;  // Clear sign bit
                scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters["a1"] = operandValue;

                // ABS just clears the sign bit - don't convert through IEEE 754
                // Per ND-500 manual: Float ABS clears the sign bit
                scenario.ExpectedRegisters["a1"] = operandValue & 0x7FFFFFFF;  // Clear sign bit
            }

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("abs");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateFloatNegScenario(InstructionSpec variant, string dataType, uint operandValue, int index)
        {
            bool isDouble = dataType == "D";
            string prefix = isDouble ? "D" : "F";

            // F1 NEG or D1 NEG - negate value (manual 10.7: t INCR <operand>)
            string assembly = $"{prefix}1 NEG";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"FloatNeg_{dataType}_{index}_{operandValue:X}",
                Category = "FloatNeg",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "neg",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                scenario.InitialRegisters["a1"] = operandValue;   // High 32 bits (D1 = A1:E1, A1 is the HIGH half)
                scenario.InitialRegisters["e1"] = 0;          // Low 32 bits

                // NEG flips the sign bit - don't convert through IEEE 754 - EXCEPT
                // that negating raw zero yields +0.0, not -0.0. Microcode NEG_F
                // @003244 forces zero when the operand is zero (COND,MZRO ->
                // FZRO); only a non-zero operand takes the XOR. Both CPUs
                // implement the guard; see Neg.cs [NEG zero +0.0 2026-07-25].
                ulong resultBits = (ulong)operandValue << 32;
                if (resultBits != 0)
                    resultBits ^= 0x8000000000000000UL;  // Flip sign bit
                scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);
            }
            else
            {
                scenario.InitialRegisters["a1"] = operandValue;

                // NEG flips the sign bit - EXCEPT that negating raw zero yields
                // +0.0, not -0.0 (microcode NEG_F @003244, COND,MZRO -> FZRO).
                // Both CPUs implement this guard; see Neg.cs.
                uint resultBits = operandValue == 0 ? 0u : (operandValue ^ 0x80000000);
                scenario.ExpectedRegisters["a1"] = resultBits;
            }

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("float");
            scenario.Tags.Add("neg");
            scenario.Tags.Add(dataType.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        // Memory address for storing double operands
        private const uint DOUBLE_OPERAND_ADDR = 0x2000;

        /// <summary>
        /// Helper to store a 64-bit double value in memory (big-endian).
        /// </summary>
        private void StoreDoubleInMemory(ComprehensiveTestScenario scenario, uint address, ulong value)
        {
            // ND-500 is big-endian: store high byte first
            scenario.InitialMemory[address + 0] = (uint)((value >> 56) & 0xFF);
            scenario.InitialMemory[address + 1] = (uint)((value >> 48) & 0xFF);
            scenario.InitialMemory[address + 2] = (uint)((value >> 40) & 0xFF);
            scenario.InitialMemory[address + 3] = (uint)((value >> 32) & 0xFF);
            scenario.InitialMemory[address + 4] = (uint)((value >> 24) & 0xFF);
            scenario.InitialMemory[address + 5] = (uint)((value >> 16) & 0xFF);
            scenario.InitialMemory[address + 6] = (uint)((value >> 8) & 0xFF);
            scenario.InitialMemory[address + 7] = (uint)(value & 0xFF);
        }

        private ComprehensiveTestScenario CreateDoubleAddScenario(InstructionSpec variant, ulong regValue, ulong operandValue, int index)
        {
            // Assembly: D1 + 0x2000 (ABSOLUTE addressing - operand in memory)
            string assembly = $"d1 + 0x{DOUBLE_OPERAND_ADDR:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"DoubleAdd_D_{index}_{regValue:X}",
                Category = "DoubleAdd",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "+",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // D1 = A1:E1 with A1 the HIGH half, E1 the LOW half (Registers.cs).
            // The 2026-07-30 correction fixed the isDouble branch above and missed
            // these builders, so every D scenario they emitted was unsatisfiable.
            scenario.InitialRegisters["a1"] = (uint)(regValue >> 32);
            scenario.InitialRegisters["e1"] = (uint)(regValue & 0xFFFFFFFF);
            scenario.InitialRegisters["st"] = 0;

            // Store operand in memory
            StoreDoubleInMemory(scenario, DOUBLE_OPERAND_ADDR, operandValue);

            // Calculate result
            // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
            ulong resultBits = ND500ExactFloat.AddD(regValue, operandValue);
            scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
            scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);

            // PC advances by 6 bytes (2 opcode + 4 address for ABSOLUTE mode)
            scenario.ExpectedRegisters["pc"] = DefaultPC + 6;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("double");
            scenario.Tags.Add("add");
            scenario.Tags.Add("d");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateDoubleSubScenario(InstructionSpec variant, ulong regValue, ulong operandValue, int index)
        {
            string assembly = $"d1 - 0x{DOUBLE_OPERAND_ADDR:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"DoubleSub_D_{index}_{regValue:X}",
                Category = "DoubleSub",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "-",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // D1 = A1:E1 with A1 the HIGH half, E1 the LOW half (Registers.cs).
            // The 2026-07-30 correction fixed the isDouble branch above and missed
            // these builders, so every D scenario they emitted was unsatisfiable.
            scenario.InitialRegisters["a1"] = (uint)(regValue >> 32);
            scenario.InitialRegisters["e1"] = (uint)(regValue & 0xFFFFFFFF);
            scenario.InitialRegisters["st"] = 0;

            StoreDoubleInMemory(scenario, DOUBLE_OPERAND_ADDR, operandValue);

            // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
            ulong resultBits = ND500ExactFloat.SubD(regValue, operandValue);
            scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
            scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);

            scenario.ExpectedRegisters["pc"] = DefaultPC + 6;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("double");
            scenario.Tags.Add("sub");
            scenario.Tags.Add("d");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateDoubleIncrScenario(InstructionSpec variant, ulong regValue, int index)
        {
            // D1 INCR - increment register by 1 (manual 10.7: t INCR <operand>)
            string assembly = "D INCR A1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"DoubleIncr_D_{index}_{regValue:X}",
                Category = "DoubleIncr",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "incr",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // D1 = A1:E1 with A1 the HIGH half, E1 the LOW half (Registers.cs).
            // The 2026-07-30 correction fixed the isDouble branch above and missed
            // these builders, so every D scenario they emitted was unsatisfiable.
            scenario.InitialRegisters["a1"] = (uint)(regValue >> 32);
            scenario.InitialRegisters["e1"] = (uint)(regValue & 0xFFFFFFFF);
            scenario.InitialRegisters["st"] = 0;

            ulong resultBits = ND500ExactFloat.AddD(regValue, ND500ExactFloat.DoubleOne);
            scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
            scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly).Bytes.Length;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("double");
            scenario.Tags.Add("incr");
            scenario.Tags.Add("d");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateDoubleDecrScenario(InstructionSpec variant, ulong regValue, int index)
        {
            // D1 DECR - decrement register by 1 (manual 10.7: t INCR <operand>)
            string assembly = "D DECR A1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"DoubleDecr_D_{index}_{regValue:X}",
                Category = "DoubleDecr",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "decr",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // D1 = A1:E1 with A1 the HIGH half, E1 the LOW half (Registers.cs).
            // The 2026-07-30 correction fixed the isDouble branch above and missed
            // these builders, so every D scenario they emitted was unsatisfiable.
            scenario.InitialRegisters["a1"] = (uint)(regValue >> 32);
            scenario.InitialRegisters["e1"] = (uint)(regValue & 0xFFFFFFFF);
            scenario.InitialRegisters["st"] = 0;

            ulong resultBits = ND500ExactFloat.SubD(regValue, ND500ExactFloat.DoubleOne);
            scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
            scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);

            scenario.ExpectedRegisters["pc"] = DefaultPC + (uint)RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly).Bytes.Length;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("double");
            scenario.Tags.Add("decr");
            scenario.Tags.Add("d");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateDoubleMulScenario(InstructionSpec variant, ulong regValue, ulong operandValue, int index)
        {
            string assembly = $"d1 * 0x{DOUBLE_OPERAND_ADDR:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"DoubleMul_D_{index}_{regValue:X}",
                Category = "DoubleMul",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "*",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // D1 = A1:E1 with A1 the HIGH half, E1 the LOW half (Registers.cs).
            // The 2026-07-30 correction fixed the isDouble branch above and missed
            // these builders, so every D scenario they emitted was unsatisfiable.
            scenario.InitialRegisters["a1"] = (uint)(regValue >> 32);
            scenario.InitialRegisters["e1"] = (uint)(regValue & 0xFFFFFFFF);
            scenario.InitialRegisters["st"] = 0;

            StoreDoubleInMemory(scenario, DOUBLE_OPERAND_ADDR, operandValue);

            // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
            ulong resultBits = ND500ExactFloat.MulD(regValue, operandValue);
            scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
            scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);

            scenario.ExpectedRegisters["pc"] = DefaultPC + 6;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("double");
            scenario.Tags.Add("mul");
            scenario.Tags.Add("d");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateDoubleDivScenario(InstructionSpec variant, ulong regValue, ulong operandValue, int index)
        {
            string assembly = $"d1 / 0x{DOUBLE_OPERAND_ADDR:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"DoubleDiv_D_{index}_{regValue:X}",
                Category = "DoubleDiv",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "/",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // D1 = A1:E1 with A1 the HIGH half, E1 the LOW half (Registers.cs).
            // The 2026-07-30 correction fixed the isDouble branch above and missed
            // these builders, so every D scenario they emitted was unsatisfiable.
            scenario.InitialRegisters["a1"] = (uint)(regValue >> 32);
            scenario.InitialRegisters["e1"] = (uint)(regValue & 0xFFFFFFFF);
            scenario.InitialRegisters["st"] = 0;

            StoreDoubleInMemory(scenario, DOUBLE_OPERAND_ADDR, operandValue);

            // Exact ND-500 arithmetic with the manual's rounding (7.2.7), not host IEEE.
            ulong resultBits = ((operandValue) & 0x7FC0000000000000ul) == 0 ? 0ul : ND500ExactFloat.DivD(regValue, operandValue);
            scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
            scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);

            scenario.ExpectedRegisters["pc"] = DefaultPC + 6;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("double");
            scenario.Tags.Add("div");
            scenario.Tags.Add("d");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateDoubleAbsScenario(InstructionSpec variant, ulong operandValue, int index)
        {
            // D1 ABS - absolute value (manual 10.7: t INCR <operand>)
            string assembly = "D1 ABS";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"DoubleAbs_D_{index}_{operandValue:X}",
                Category = "DoubleAbs",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "abs",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // D1 = A1:E1 with A1 the HIGH half, E1 the LOW half (Registers.cs).
            // The 2026-07-30 correction fixed the isDouble branch above and missed
            // these builders, so every D scenario they emitted was unsatisfiable.
            scenario.InitialRegisters["a1"] = (uint)(operandValue >> 32);
            scenario.InitialRegisters["e1"] = (uint)(operandValue & 0xFFFFFFFF);
            scenario.InitialRegisters["st"] = 0;

            // ABS just clears the sign bit - don't convert through IEEE 754
            // Per ND-500 manual: Float ABS clears the sign bit
            ulong resultBits = operandValue & 0x7FFFFFFFFFFFFFFFUL;  // Clear sign bit
            scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
            scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("double");
            scenario.Tags.Add("abs");
            scenario.Tags.Add("d");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateDoubleNegScenario(InstructionSpec variant, ulong operandValue, int index)
        {
            // D1 NEG - negate value (manual 10.7: t INCR <operand>)
            string assembly = "D1 NEG";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"DoubleNeg_D_{index}_{operandValue:X}",
                Category = "DoubleNeg",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "neg",
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // D1 = A1:E1 with A1 the HIGH half, E1 the LOW half (Registers.cs).
            // The 2026-07-30 correction fixed the isDouble branch above and missed
            // these builders, so every D scenario they emitted was unsatisfiable.
            scenario.InitialRegisters["a1"] = (uint)(operandValue >> 32);
            scenario.InitialRegisters["e1"] = (uint)(operandValue & 0xFFFFFFFF);
            scenario.InitialRegisters["st"] = 0;

            // NEG just flips the sign bit - don't convert through IEEE 754
            // Per ND-500 manual: "A floating point value is negated by inverting its sign bit"
            ulong resultBits = operandValue ^ 0x8000000000000000UL;  // Flip sign bit
            scenario.ExpectedRegisters["a1"] = (uint)(resultBits >> 32);
            scenario.ExpectedRegisters["e1"] = (uint)(resultBits & 0xFFFFFFFF);

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("double");
            scenario.Tags.Add("neg");
            scenario.Tags.Add("d");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region POST-INDEXED Addressing Mode Scenarios

        /// <summary>
        /// Generate test scenarios for arithmetic operations with POST-INDEXED addressing.
        /// These tests are critical for validating address calculation with index registers.
        /// Format: w1 op b.N(r2) -- reads operand from memory using indexed addressing
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateAddressingModeArithmeticScenarios(
            InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Get POST-INDEXED modes
            var postIndexedModes = AddressingModeTestMatrix.GetPostIndexedModes();

            foreach (var mode in postIndexedModes)
            {
                // Get displacement and index values to test
                var displacements = GetDisplacementsForTest(mode);
                var indexValues = GetIndexValuesForTest(dataType, mode);

                // Use stratified sampling - test representative combinations
                foreach (int disp in displacements.Take(2))
                {
                    foreach (int idx in indexValues.Take(3))
                    {
                        scenarios.Add(CreatePostIndexedArithmeticScenario(
                            variant, dataType, mnemonic, mode, (uint)disp, idx));
                    }
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Create a POST-INDEXED arithmetic scenario: w1 op mode(index)
        /// Tests that the operand is correctly loaded from the indexed memory location.
        /// </summary>
        private ComprehensiveTestScenario CreatePostIndexedArithmeticScenario(
            InstructionSpec variant,
            string dataType,
            string mnemonic,
            AddressingModeInfo mode,
            uint displacement,
            int indexValue)
        {
            string prefix = dataType.ToUpperInvariant();

            // Calculate effective address
            uint baseAddr = mode.Name.StartsWith("ABSOLUTE") ? DefaultAbsoluteAddress : DefaultBaseAddress;
            uint effectiveAddr = CalculateEffectiveAddress(mode, dataType, baseAddr, displacement, indexValue);

            // Test values: initial value in register, operand value in memory
            uint initialValue = 0x00001000;
            uint operandValue = 0x00000100;
            uint maskedInitial = EdgeCaseValues.MaskToSize(initialValue, dataType);
            uint maskedOperand = EdgeCaseValues.MaskToSize(operandValue, dataType);

            // Calculate expected result based on operation
            uint expectedResult;
            bool hasDivByZero = false;

            switch (mnemonic)
            {
                case "+":
                    expectedResult = maskedInitial + maskedOperand;
                    break;
                case "-":
                    expectedResult = maskedInitial - maskedOperand;
                    break;
                case "*":
                    expectedResult = maskedInitial * maskedOperand;
                    break;
                case "/":
                    if (maskedOperand == 0)
                    {
                        hasDivByZero = true;
                        expectedResult = 0;
                    }
                    else
                    {
                        expectedResult = maskedInitial / maskedOperand;
                    }
                    break;
                default:
                    expectedResult = maskedInitial;
                    break;
            }

            expectedResult = EdgeCaseValues.MaskToSize(expectedResult, dataType);

            // Calculate flags using operation-specific calculator (not just ForResult!)
            // ForResult only sets Z/S, but operations also affect C/O flags
            uint flags;
            switch (mnemonic)
            {
                case "+":
                    flags = FlagCalculator.ForAdd(maskedInitial, maskedOperand, dataType);
                    break;
                case "-":
                    flags = FlagCalculator.ForSub(maskedInitial, maskedOperand, dataType);
                    break;
                case "*":
                    flags = FlagCalculator.ForMul(maskedInitial, maskedOperand, dataType);
                    break;
                case "/":
                default:
                    flags = FlagCalculator.ForResult(expectedResult, dataType);
                    break;
            }

            // Generate assembly - use register 2 so register 1 can be the post-index register
            // POST-INDEXED addressing uses implicit register 1 (I1) for the index
            string operand = GenerateModeOperand(mode, displacement, 1, baseAddr, 0);
            string assembly = $"{prefix}2 {mnemonic} {operand}";

            string opName = mnemonic switch
            {
                "+" => "Add",
                "-" => "Sub",
                "*" => "Mul",
                "/" => "Div",
                _ => mnemonic
            };

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{opName}_{mode.Name}_Disp{displacement}_Idx{indexValue}",
                Category = $"{opName}_{mode.Name}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "ARITHMETIC",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = hasDivByZero ? 0 : flags,
                ExpectedTrap = hasDivByZero ? TrapType.DivisionByZero : TrapType.None,
                ValidateNoTrap = !hasDivByZero,
            };

            // Initial registers
            // For POST-INDEXED modes, I1 is the index register (encoded as D4-D7)
            // So we use I2 for the arithmetic value and I1 for the index
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = (uint)indexValue;  // Index register for post-indexing
            scenario.InitialRegisters["i2"] = maskedInitial;  // Value to operate on
            scenario.InitialRegisters["st"] = 0;

            SetupModeRegisters(scenario, mode, baseAddr, indexValue, 1);

            // Set up memory with operand value at effective address
            SetupMemoryForLoad(scenario, mode, dataType, baseAddr, displacement, indexValue, operandValue);

            // Expected results (if no trap)
            if (!hasDivByZero)
            {
                scenario.ExpectedRegisters["pc"] = DefaultPC + GetInstructionSizeForArithMode(mode, displacement);
                scenario.ExpectedRegisters["i2"] = expectedResult;  // Result in I2 (destination)
                scenario.ExpectedRegisters["st"] = flags;
            }

            scenario.Tags.Add("arithmetic");
            scenario.Tags.Add("post-indexed");
            scenario.Tags.Add(mode.Name.ToLowerInvariant());
            scenario.Tags.Add(opName.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Get instruction size for arithmetic operation with addressing mode
        /// </summary>
        private uint GetInstructionSizeForArithMode(AddressingModeInfo mode, uint displacement)
        {
            return mode.Name switch
            {
                "LOCAL_SHORT" or "RECORD_SHORT" => 2,
                "LOCAL" or "RECORD" => (uint)(displacement <= 127 ? 3 : displacement <= 32767 ? 4 : 6),
                "LOCAL_PI" => (uint)(2 + (displacement <= 127 ? 1 : displacement <= 32767 ? 2 : 4)),
                "ABSOLUTE" => 6,
                "ABSOLUTE_PI" => 6,
                "LOCAL_IND" => (uint)(displacement <= 127 ? 3 : displacement <= 32767 ? 4 : 6),
                "LOCAL_IND_PI" => (uint)(3 + (displacement <= 127 ? 0 : displacement <= 32767 ? 1 : 3)),
                _ => 4
            };
        }

        #endregion
    }
}
