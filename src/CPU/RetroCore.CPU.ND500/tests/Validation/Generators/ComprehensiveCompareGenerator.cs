//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for COMPARE instruction class
    ///
    /// Instructions covered:
    /// - COMP  = Compare register with operand (Rn - operand, flags only)
    /// - COMP2 = Compare two operands (op1 - op2, flags only)
    /// - TEST  = Test if value is zero/non-zero
    ///
    /// ND-500 Carry Flag Convention for Subtraction:
    /// =============================================
    /// For A - B:
    ///   C = 1  when A >= B (unsigned) - NO borrow occurred
    ///   C = 0  when A <  B (unsigned) - borrow occurred
    ///
    /// This is OPPOSITE to Intel convention!
    /// Reference: ND-500 Reference Manual Page 194 (SUBC instruction)
    ///
    /// Flag Summary for COMP/COMP2:
    /// - Z = 1 if result is zero (A == B)
    /// - S = sign_bit XOR overflow (for signed comparison)
    /// - C = 1 if A >= B unsigned (no borrow)
    ///
    /// Branch conditions after COMP:
    /// - IF=GO   branches when Z=1 (equal)
    /// - IF><GO  branches when Z=0 (not equal)
    /// - IF>GO   branches when S=0 AND Z=0 (greater, signed)
    /// - IF<GO   branches when S=1 (less, signed)
    /// - IF>=GO  branches when S=0 (greater or equal, signed)
    /// - IF<=GO  branches when S=1 OR Z=1 (less or equal, signed)
    /// - IF>>=GO branches when C=1 (greater or equal, unsigned)
    /// - IF<<GO  branches when C=0 (less, unsigned)
    /// - IF>>GO  branches when C=1 AND Z=0 (greater, unsigned)
    /// - IF<<=GO branches when C=0 OR Z=1 (less or equal, unsigned)
    /// </summary>
    public class ComprehensiveCompareGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "COMPARE";

        // Memory address for addressing mode tests
        private const uint MemoryBase = 0x2000;

        /// <summary>
        /// The base driver skips non-integer (F/D) types, so F TEST / D TEST never
        /// reached GenerateForVariant and had ZERO coverage. F/D TEST run the
        /// microcode ST,SAVF Z/S path (Z if the value is zero, S if the sign bit is
        /// set); float TEST does NOT set C, and O is cleared (see Test.c and
        /// docs/SYNC-FLOAT-ARITHMETIC-FIXES.md). Emit F and D TEST once (the data
        /// type comes from the assembly prefix, not the VariantNumber).
        /// </summary>
        public override List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            var scenarios = base.GenerateForMnemonic(mnemonic, variants);

            if (mnemonic.ToLowerInvariant() == "test" && variants.Count > 0)
            {
                foreach (string dt in new[] { "F", "D" })
                {
                    scenarios.Add(CreateFloatTestScenario(variants[0], dt, 0.0, 0, "PosZero"));       // +0.0 -> Z
                    scenarios.Add(CreateFloatTestScenario(variants[0], dt, -0.0, 0, "NegZero"));      // -0.0 -> Z only (exponent 0 is exactly zero, manual 7.2.5)
                    scenarios.Add(CreateFloatTestScenario(variants[0], dt, 2.0, 0, "Positive"));      // 2.0  -> (no flag)
                    scenarios.Add(CreateFloatTestScenario(variants[0], dt, -2.0, 0, "Negative"));     // -2.0 -> S
                    scenarios.Add(CreateFloatTestScenario(variants[0], dt, 1.0, FlagCalculator.ST_CARRY, "CarryCleared"));   // C set before, cleared after
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Build one F/D TEST scenario. The operand holds RAW IEEE-754 bits and is
        /// NOT modified. Z is set when the value is zero (magnitude test, so -0.0
        /// counts), S when the sign bit is set (so -0.0 sets S too); C is left
        /// UNCHANGED and O stays cleared.
        /// </summary>
        private ComprehensiveTestScenario CreateFloatTestScenario(InstructionSpec variant, string dataType, double value, uint initialSt, string label)
        {
            bool isDouble = dataType == "D";
            string assembly = $"{dataType} TEST A1";

            // Z and S come from the value; C and O are cleared because float TEST's list names
            // neither (ND-05.009.4 6.5.1: "All data status bits not mentioned are reset"; the
            // manual's "1 -> C" is for integer TEST only). K is not a data status bit - kept.
            uint expectedSt = initialSt & ~(FlagCalculator.ST_ZERO | FlagCalculator.ST_SIGN
                                          | FlagCalculator.ST_CARRY | FlagCalculator.ST_OVERFLOW);
            if (value == 0.0) expectedSt |= FlagCalculator.ST_ZERO;          // -0.0 == 0.0 in double compare
            // TEST computes operand - 0, and an operand with exponent 0 "is treated as exactly
            // zero, with no respect to the sign" (manual 7.2.5): -0.0 gives Z=1 S=0, as the
            // B30 microword engine does (Test_F_NegZero).
            if (value < 0.0) expectedSt |= FlagCalculator.ST_SIGN;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Test_{dataType}_{label}",
                Category = "TestFloat",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "test",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedSt,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = initialSt;

            if (isDouble)
            {
                ulong bits = (ulong)BitConverter.DoubleToInt64Bits(value);
                uint lo = (uint)(bits & 0xFFFFFFFF);
                uint hi = (uint)(bits >> 32);
                // A1 is the HIGH half of D1, E1 the low (Registers.cs).
                scenario.InitialRegisters["a1"] = hi;
                scenario.InitialRegisters["e1"] = lo;
                scenario.ExpectedRegisters["a1"] = hi; // operand unchanged
                scenario.ExpectedRegisters["e1"] = lo;
            }
            else
            {
                uint bits = (uint)BitConverter.SingleToInt32Bits((float)value);
                scenario.InitialRegisters["a1"] = bits;
                scenario.ExpectedRegisters["a1"] = bits; // operand unchanged
            }

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["st"] = expectedSt;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("test");
            scenario.Tags.Add("float");
            scenario.Tags.Add(isDouble ? "double" : "single");

            scenario.GenerateId();
            return scenario;
        }

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "comp":
                    scenarios.AddRange(GenerateCompScenarios(variant, dataType));
                    break;
                case "comp2":
                    scenarios.AddRange(GenerateComp2Scenarios(variant, dataType));
                    break;
                case "test":
                    scenarios.AddRange(GenerateTestScenarios(variant, dataType));
                    break;
                // pcomp: owned by ComprehensiveBcdGenerator, registered for COMPARE too.
                case "scomp":
                    scenarios.AddRange(GenerateScompScenarios(variant, dataType));
                    break;
            }

            // Add POST-INDEXED addressing mode tests for compare operations
            if (mnemonic == "comp" || mnemonic == "comp2" || mnemonic == "test")
            {
                scenarios.AddRange(GenerateAddressingModeCompareScenarios(variant, dataType, mnemonic));
            }

            // Add BI (bit) POST-INDEXED TEST scenarios - CRITICAL for bit position bug detection
            // Only generate once (for first variant) to avoid duplicates
            if (mnemonic == "test" && variant.VariantNumber == 0)
            {
                scenarios.AddRange(GenerateBiPostIndexedTestScenarios(variant));
            }

            return scenarios;
        }

        #region COMP Scenarios

        private List<ComprehensiveTestScenario> GenerateCompScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // =========================================================
            // 1. ALL FLAG COMBINATIONS - Signed and Unsigned outcomes
            // =========================================================
            scenarios.AddRange(GenerateCompFlagCombinations(variant, dataType));

            // =========================================================
            // 2. CARRY FLAG SPECIFIC TESTS (the bug we found)
            // =========================================================
            scenarios.AddRange(GenerateCompCarryFlagTests(variant, dataType));

            // =========================================================
            // 3. EDGE CASE VALUES
            // =========================================================
            scenarios.AddRange(GenerateCompEdgeCases(variant, dataType));

            // =========================================================
            // 4. ADDRESSING MODE VARIATIONS
            // =========================================================
            scenarios.AddRange(GenerateCompAddressingModes(variant, dataType));

            // =========================================================
            // 5. OVERFLOW EDGE CASES (S = sign XOR overflow)
            // These test "true comparison" where S bit is corrected for overflow
            // =========================================================
            scenarios.AddRange(GenerateCompOverflowEdgeCases(variant, dataType));

            return scenarios;
        }

        /// <summary>
        /// Generate tests for overflow edge cases in comparison.
        /// Per ND-500 Reference Manual: COMP uses "true comparison" where S = sign_bit XOR overflow.
        /// This ensures correct signed comparison even when subtraction causes overflow.
        ///
        /// Example: 0x7FFFFFFF COMP 0x80000001 (MAX_POS vs MIN_NEG+1)
        ///   Result = 0x7FFFFFFF - 0x80000001 = -2 (underflow)
        ///   Raw sign bit = 1 (negative result)
        ///   Overflow = 1 (positive - negative = negative is overflow)
        ///   S = sign XOR overflow = 1 XOR 1 = 0 (correctly indicates MAX_POS > MIN_NEG+1)
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateCompOverflowEdgeCases(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            uint maxPositive = EdgeCaseValues.GetMaxPositive(dataType);
            uint minNegative = EdgeCaseValues.GetMinNegative(dataType);

            // Case 1: MAX_POS - MIN_NEG = overflow (result wraps negative)
            // MAX_POS (0x7FFFFFFF) is greater than MIN_NEG (0x80000000), so S should be 0
            scenarios.Add(CreateCompRegisterScenario(variant, dataType,
                maxPositive, minNegative, "Overflow_MaxPos_MinNeg"));

            // Case 2: MAX_POS - (MIN_NEG + 1) = overflow
            // 0x7FFFFFFF - 0x80000001 = 0xFFFFFFFE (wraps to -2)
            // S = sign(1) XOR overflow(1) = 0 (correctly shows MAX_POS > MIN_NEG+1)
            scenarios.Add(CreateCompRegisterScenario(variant, dataType,
                maxPositive, minNegative + 1, "Overflow_MaxPos_MinNegPlus1"));

            // Case 3: MIN_NEG - MAX_POS = underflow (result wraps positive)
            // MIN_NEG (0x80000000) is less than MAX_POS (0x7FFFFFFF), so S should be 1
            scenarios.Add(CreateCompRegisterScenario(variant, dataType,
                minNegative, maxPositive, "Overflow_MinNeg_MaxPos"));

            // Case 4: (MIN_NEG + 1) - MAX_POS = underflow
            // 0x80000001 - 0x7FFFFFFF = 0x00000002 (wraps to +2)
            // S = sign(0) XOR overflow(1) = 1 (correctly shows MIN_NEG+1 < MAX_POS)
            scenarios.Add(CreateCompRegisterScenario(variant, dataType,
                minNegative + 1, maxPositive, "Overflow_MinNegPlus1_MaxPos"));

            // Case 5: MAX_POS - (-1) = overflow
            // 0x7FFFFFFF - 0xFFFFFFFF = 0x80000000 (wraps to MIN_NEG)
            // S = sign(1) XOR overflow(1) = 0 (correctly shows MAX_POS > -1)
            uint maxUnsigned = EdgeCaseValues.GetMaxUnsigned(dataType);
            scenarios.Add(CreateCompRegisterScenario(variant, dataType,
                maxPositive, maxUnsigned, "Overflow_MaxPos_MinusOne"));

            // Case 6: (-1) - MAX_POS = no overflow (both negative result and operands OK)
            // 0xFFFFFFFF - 0x7FFFFFFF = 0x80000000 (MIN_NEG, no wrap)
            // No overflow: negative - positive = negative is expected
            scenarios.Add(CreateCompRegisterScenario(variant, dataType,
                maxUnsigned, maxPositive, "NoOverflow_MinusOne_MaxPos"));

            // Case 7: MIN_NEG - 1 = overflow (wraps to MAX_POS)
            // 0x80000000 - 1 = 0x7FFFFFFF (wraps to MAX_POS)
            // S = sign(0) XOR overflow(1) = 1 (correctly shows MIN_NEG < 1)
            scenarios.Add(CreateCompRegisterScenario(variant, dataType,
                minNegative, 1, "Overflow_MinNeg_One"));

            return scenarios;
        }

        /// <summary>
        /// Generate tests for all comparison flag combinations
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateCompFlagCombinations(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string prefix = dataType.ToUpperInvariant();

            // Get boundary values for this data type
            uint maxUnsigned = EdgeCaseValues.GetMaxUnsigned(dataType);
            uint maxPositive = EdgeCaseValues.GetMaxPositive(dataType);
            uint minNegative = EdgeCaseValues.GetMinNegative(dataType);

            // ========================
            // EQUALITY (Z=1)
            // ========================
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0, 0, "Equal_Zero"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 1, 1, "Equal_One"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 100, 100, "Equal_Positive"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, maxPositive, maxPositive, "Equal_MaxPositive"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, minNegative, minNegative, "Equal_MinNegative"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, maxUnsigned, maxUnsigned, "Equal_MaxUnsigned"));

            // ========================
            // SIGNED GREATER (S=0, Z=0)
            // ========================
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 100, 50, "SignedGreater_Positive"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 1, 0, "SignedGreater_OneZero"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, maxPositive, 0, "SignedGreater_MaxPos_Zero"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0, minNegative, "SignedGreater_Zero_MinNeg"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, maxPositive, minNegative, "SignedGreater_MaxPos_MinNeg"));

            // ========================
            // SIGNED LESS (S=1, Z=0)
            // ========================
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 50, 100, "SignedLess_Positive"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0, 1, "SignedLess_ZeroOne"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0, maxPositive, "SignedLess_Zero_MaxPos"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, minNegative, 0, "SignedLess_MinNeg_Zero"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, minNegative, maxPositive, "SignedLess_MinNeg_MaxPos"));

            // ========================
            // UNSIGNED GREATER (C=1, Z=0)
            // These test the carry flag convention: C=1 when A >= B
            // ========================
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, maxUnsigned, 0, "UnsignedGreater_Max_Zero"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, maxUnsigned, 1, "UnsignedGreater_Max_One"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0x80, 0x7F, "UnsignedGreater_HighBit"));

            // ========================
            // UNSIGNED LESS (C=0, Z=0)
            // These test the carry flag convention: C=0 when A < B
            // ========================
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0, maxUnsigned, "UnsignedLess_Zero_Max"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 1, maxUnsigned, "UnsignedLess_One_Max"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0x7F, 0x80, "UnsignedLess_LowBit"));

            return scenarios;
        }

        /// <summary>
        /// Generate specific tests for the carry flag bug we found
        /// These verify C=1 when A >= B (no borrow), C=0 when A < B (borrow)
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateCompCarryFlagTests(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string prefix = dataType.ToUpperInvariant();

            // These are the exact patterns from the trace analysis that revealed the bug
            // CRITICAL: These tests verify the ND-500 carry convention

            // C=1 expected (A >= B, no borrow)
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0, 0, "CarrySet_Equal"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0x100, 0x100, "CarrySet_Equal_0x100"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0xFF, 0x00, "CarrySet_FF_00"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0x0900, 0x0000, "CarrySet_0900_0000"));

            // C=0 expected (A < B, borrow)
            // This is the exact case from the trace: 0x0000 COMP 0x0900 should set C=0
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0x0000, 0x0900, "CarryClear_0000_0900"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0x00, 0xFF, "CarryClear_00_FF"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0x01, 0x02, "CarryClear_01_02"));
            scenarios.Add(CreateCompRegisterScenario(variant, dataType, 0x7F, 0xFF, "CarryClear_7F_FF"));

            return scenarios;
        }

        /// <summary>
        /// Generate edge case tests for boundary values
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateCompEdgeCases(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test edge cases against each other (limited to avoid explosion)
            for (int i = 0; i < edgeCases.Length && i < 8; i++)
            {
                for (int j = 0; j < edgeCases.Length && j < 8; j++)
                {
                    scenarios.Add(CreateCompRegisterScenario(variant, dataType,
                        edgeCases[i], edgeCases[j], $"Edge_{i}_{j}"));
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Generate tests for different addressing modes
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateCompAddressingModes(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string prefix = dataType.ToUpperInvariant();

            // Test values for addressing mode tests
            uint val1 = 100;
            uint val2 = 50;
            uint flags = FlagCalculator.ForCompare(val1, val2, dataType);

            // 1. Register vs Register (baseline - already tested above)
            // scenarios.Add(CreateCompRegisterScenario(variant, dataType, val1, val2, "AddrMode_RegReg"));

            // 2. Register vs Immediate Constant
            scenarios.Add(CreateCompImmediateScenario(variant, dataType, val1, val2, "AddrMode_RegImm"));

            // 3. Register vs Local Variable (B-relative)
            scenarios.Add(CreateCompLocalScenario(variant, dataType, val1, val2, "AddrMode_RegLocal"));

            // 4. Register vs Absolute Memory
            scenarios.Add(CreateCompAbsoluteScenario(variant, dataType, val1, val2, "AddrMode_RegAbsolute"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateCompRegisterScenario(InstructionSpec variant, string dataType, uint val1, uint val2, string testName)
        {
            string prefix = dataType.ToUpperInvariant();

            // Mask values to data type size
            val1 = EdgeCaseValues.MaskToSize(val1, dataType);
            val2 = EdgeCaseValues.MaskToSize(val2, dataType);

            // COMP sets flags based on val1 - val2, but doesn't store result
            uint flags = FlagCalculator.ForCompare(val1, val2, dataType);

            // Use register target for COMP (Rn COMP operand)
            // For COMP, we compare the target register with the operand
            string assembly = $"{prefix}1 COMP I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Comp_Flags",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "comp",
                InstructionClass = "COMPARE",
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

            // COMP doesn't modify operands, only flags
            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = val1; // Unchanged
            scenario.ExpectedRegisters["i2"] = val2; // Unchanged
            scenario.ExpectedRegisters["st"] = flags;

            // Add descriptive tags based on flag expectations
            scenario.Tags.Add("compare");
            scenario.Tags.Add("comp");
            scenario.Tags.Add("flags");

            // Tag by comparison outcome
            if ((flags & FlagCalculator.ST_ZERO) != 0)
                scenario.Tags.Add("equal");
            else if ((flags & FlagCalculator.ST_SIGN) != 0)
                scenario.Tags.Add("signed_less");
            else
                scenario.Tags.Add("signed_greater");

            if ((flags & FlagCalculator.ST_CARRY) != 0)
                scenario.Tags.Add("unsigned_ge");
            else
                scenario.Tags.Add("unsigned_lt");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateCompImmediateScenario(InstructionSpec variant, string dataType, uint val1, uint val2, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            val1 = EdgeCaseValues.MaskToSize(val1, dataType);
            val2 = EdgeCaseValues.MaskToSize(val2, dataType);
            uint flags = FlagCalculator.ForCompare(val1, val2, dataType);

            // COMP with immediate constant operand
            // Syntax: $N for immediate constant (0xCC-0xCF)
            // Note: # is a comment marker in ND-500 assembly, NOT an immediate prefix!
            string assembly = $"{prefix}1 COMP $0x{val2:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Comp_AddrMode",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "comp",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["i1"] = val1;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("comp");
            scenario.Tags.Add("addressing_mode");
            scenario.Tags.Add("immediate");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateCompLocalScenario(InstructionSpec variant, string dataType, uint val1, uint val2, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            val1 = EdgeCaseValues.MaskToSize(val1, dataType);
            val2 = EdgeCaseValues.MaskToSize(val2, dataType);
            uint flags = FlagCalculator.ForCompare(val1, val2, dataType);

            // COMP with local variable (B-relative) operand
            // Syntax: b.N where N is numeric offset (no $ prefix after b.)
            uint offset = 0x10;
            string assembly = $"{prefix}1 COMP B.0x{offset:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Comp_AddrMode",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "comp",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["b"] = MemoryBase;
            scenario.InitialRegisters["st"] = 0;

            // Setup memory with val2 at B+offset
            SetupInitialMemoryValue(scenario, MemoryBase + offset, val2, dataType);

            scenario.ExpectedRegisters["i1"] = val1;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("comp");
            scenario.Tags.Add("addressing_mode");
            scenario.Tags.Add("local");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateCompAbsoluteScenario(InstructionSpec variant, string dataType, uint val1, uint val2, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            val1 = EdgeCaseValues.MaskToSize(val1, dataType);
            val2 = EdgeCaseValues.MaskToSize(val2, dataType);
            uint flags = FlagCalculator.ForCompare(val1, val2, dataType);

            // COMP with absolute memory operand
            // Syntax: bare number without $ prefix for absolute addressing (0xC4)
            // Using $N would create a CONSTANT (immediate value), not memory access
            string assembly = $"{prefix}1 COMP 0x{MemoryBase:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Comp_AddrMode",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "comp",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["st"] = 0;

            // Setup memory with val2 at absolute address
            SetupInitialMemoryValue(scenario, MemoryBase, val2, dataType);

            scenario.ExpectedRegisters["i1"] = val1;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("comp");
            scenario.Tags.Add("addressing_mode");
            scenario.Tags.Add("absolute");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region COMP2 Scenarios

        private List<ComprehensiveTestScenario> GenerateComp2Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // =========================================================
            // 1. ALL FLAG COMBINATIONS - Signed and Unsigned outcomes
            // =========================================================
            scenarios.AddRange(GenerateComp2FlagCombinations(variant, dataType));

            // =========================================================
            // 2. CARRY FLAG SPECIFIC TESTS
            // =========================================================
            scenarios.AddRange(GenerateComp2CarryFlagTests(variant, dataType));

            // =========================================================
            // 3. EDGE CASE VALUES
            // =========================================================
            scenarios.AddRange(GenerateComp2EdgeCases(variant, dataType));

            // =========================================================
            // 4. ADDRESSING MODE VARIATIONS
            // =========================================================
            scenarios.AddRange(GenerateComp2AddressingModes(variant, dataType));

            // =========================================================
            // 5. OVERFLOW EDGE CASES (S = sign XOR overflow)
            // Same as COMP - ensures "true comparison" behavior
            // =========================================================
            scenarios.AddRange(GenerateComp2OverflowEdgeCases(variant, dataType));

            // =========================================================
            // 6. WIDTH / OPERAND-EXTENSION REGRESSION TESTS
            // Guards against the nd500x Comp2 bug that the 39,803-test corpus
            // originally FAILED to catch (found only later by a PC-level trace
            // diff of the NC compiler): a HALFWORD memory operand holding 0xFFFF
            // was ZERO-extended while the immediate -1 was SIGN-extended to full
            // 64 bits, so 0x000000000000FFFF - 0xFFFFFFFFFFFFFFFF != 0 wrongly
            // CLEARED Z on two operands that are EQUAL at the datatype width.
            //
            // These cases pair a partial-width operand (register or memory,
            // zero-extended) against a NEGATIVE immediate constant that is equal
            // to it in the low <width> bits. Any emulator that sign-extends the
            // constant to full 64 bits before the subtract (the nd500x bug) will
            // get Z wrong; a width-correct emulator sets Z=1. Both Z=1 (equal)
            // and Z=0 (not-equal) companions are asserted so the outcome is
            // pinned in both directions.
            // =========================================================
            scenarios.AddRange(GenerateComp2WidthExtensionTests(variant, dataType));

            return scenarios;
        }

        /// <summary>
        /// Generate width/operand-extension regression tests for COMP2.
        ///
        /// The trigger is: a partial-width operand (BY/H/W) that is ZERO-extended
        /// (memory read or clean integer register) compared against a NEGATIVE
        /// immediate constant whose value equals it in the low &lt;width&gt; bits.
        ///
        /// EXPECTED VALUES ARE DERIVED FROM ND-500 SEMANTICS, not the emulator:
        /// per Comp2.cs XML docs (ND-500 Reference Manual Ch. 10.10) the compare
        /// subtracts the two operands AT THE DATATYPE WIDTH and sets Z when the
        /// width-bounded result is zero. FlagCalculator.ForCompare masks both
        /// operands to the datatype width before comparing, so it is an
        /// independent oracle: 0xFFFF (mem/reg, zero-extended) - 0xFFFF (constant
        /// -1, sign-extended WITHIN the type then zero-extended) = 0 -&gt; Z=1.
        ///
        /// Only integer types BY/H/W are meaningful here: BI has max value 1 (no
        /// sign-extension distinction) and F/D are not reached (GenerateForMnemonic
        /// skips non-integer types).
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateComp2WidthExtensionTests(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // BI has max value 1, so a "negative" constant collapses to 1 and there
            // is no zero-extend vs sign-extend distinction to exercise. Skip it.
            string upper = dataType.ToUpperInvariant();
            if (upper != "BY" && upper != "H" && upper != "W")
                return scenarios;

            // maxUnsigned is the all-ones pattern at this width == the constant -1
            // (sign bit set). maxUnsigned-1 == the constant -2.
            uint minusOne = EdgeCaseValues.GetMaxUnsigned(dataType);   // 0xFF / 0xFFFF / 0xFFFFFFFF
            uint minusTwo = minusOne - 1;                              // 0xFE / 0xFFFE / 0xFFFFFFFE

            // ---- REGISTER operand vs NEGATIVE immediate constant ----
            // Register read (clean, upper bits zero-filled by write semantics) is
            // zero-extended to the low <width> bits; the constant is the -1/-2 case.

            // EQUAL at width: reg == -1  -> Z=1, C=1 (a>=b), S=0
            scenarios.Add(CreateComp2RegVsConstScenario(variant, dataType, minusOne, minusOne,
                "WidthExt_RegEq_MinusOne"));

            // EQUAL at width: reg == -2  -> Z=1 (second negative value)
            scenarios.Add(CreateComp2RegVsConstScenario(variant, dataType, minusTwo, minusTwo,
                "WidthExt_RegEq_MinusTwo"));

            // NOT EQUAL companion: reg (-2) vs const (-1) -> Z=0, and a<b so C=0
            scenarios.Add(CreateComp2RegVsConstScenario(variant, dataType, minusTwo, minusOne,
                "WidthExt_RegNe_MinusTwo_MinusOne"));

            // ---- MEMORY operand vs NEGATIVE immediate constant ----
            // Closest reproduction of the real bug (memory halfword 0xFFFF vs $-1).
            // Memory read zero-extends the <width> bytes; constant is -1/-2.

            // EQUAL at width: mem == -1  -> Z=1
            scenarios.Add(CreateComp2MemVsConstScenario(variant, dataType, minusOne, minusOne,
                "WidthExt_MemEq_MinusOne"));

            // NOT EQUAL companion: mem (-2) vs const (-1) -> Z=0
            scenarios.Add(CreateComp2MemVsConstScenario(variant, dataType, minusTwo, minusOne,
                "WidthExt_MemNe_MinusTwo_MinusOne"));

            return scenarios;
        }

        /// <summary>
        /// COMP2 with register operand-1 and a raw immediate constant operand-2.
        /// Unlike CreateComp2ImmediateScenario (which only used small positive
        /// values), this lets the caller pass a NEGATIVE-at-width constant so the
        /// zero-extend vs sign-extend behavior of the constant is exercised.
        /// </summary>
        private ComprehensiveTestScenario CreateComp2RegVsConstScenario(InstructionSpec variant, string dataType,
            uint regValue, uint constValue, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            regValue = EdgeCaseValues.MaskToSize(regValue, dataType);
            constValue = EdgeCaseValues.MaskToSize(constValue, dataType);

            // Independent oracle: subtract at datatype width, Z when width result is 0.
            uint flags = FlagCalculator.ForCompare(regValue, constValue, dataType);

            // Constant printed as a positive hex literal of the masked (width) value;
            // e.g. H -1 -> $0xFFFF. The emulator sign-extends WITHIN the type width
            // then zero-extends to 64 bits, matching the zero-extended register.
            string assembly = $"{prefix} COMP2 I1,$0x{constValue:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Comp2_WidthExtension",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "comp2",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = regValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["i1"] = regValue; // Unchanged
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("comp2");
            scenario.Tags.Add("immediate");
            scenario.Tags.Add("width_extension");
            scenario.Tags.Add("negative_constant");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// COMP2 with a MEMORY operand-1 (local, B-relative) and a raw immediate
        /// constant operand-2. This is the closest reproduction of the real nd500x
        /// bug: a partial-width memory value compared against a negative immediate.
        /// </summary>
        private ComprehensiveTestScenario CreateComp2MemVsConstScenario(InstructionSpec variant, string dataType,
            uint memValue, uint constValue, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            memValue = EdgeCaseValues.MaskToSize(memValue, dataType);
            constValue = EdgeCaseValues.MaskToSize(constValue, dataType);

            // Independent oracle (width-bounded subtract).
            uint flags = FlagCalculator.ForCompare(memValue, constValue, dataType);

            uint offset = 0x10;
            string assembly = $"{prefix} COMP2 B.0x{offset:X},$0x{constValue:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Comp2_WidthExtension",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "comp2",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = MemoryBase;
            scenario.InitialRegisters["st"] = 0;

            // Memory operand-1 holds the partial-width value (zero-extended on read).
            SetupInitialMemoryValue(scenario, MemoryBase + offset, memValue, dataType);

            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("comp2");
            scenario.Tags.Add("local");
            scenario.Tags.Add("width_extension");
            scenario.Tags.Add("negative_constant");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Generate overflow edge case tests for COMP2.
        /// Same logic as COMP overflow tests - S = sign XOR overflow for true comparison.
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateComp2OverflowEdgeCases(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            uint maxPositive = EdgeCaseValues.GetMaxPositive(dataType);
            uint minNegative = EdgeCaseValues.GetMinNegative(dataType);
            uint maxUnsigned = EdgeCaseValues.GetMaxUnsigned(dataType);

            // Test the same overflow cases as COMP
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType,
                maxPositive, minNegative, "Overflow_MaxPos_MinNeg"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType,
                maxPositive, minNegative + 1, "Overflow_MaxPos_MinNegPlus1"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType,
                minNegative, maxPositive, "Overflow_MinNeg_MaxPos"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType,
                minNegative + 1, maxPositive, "Overflow_MinNegPlus1_MaxPos"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType,
                maxPositive, maxUnsigned, "Overflow_MaxPos_MinusOne"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType,
                maxUnsigned, maxPositive, "NoOverflow_MinusOne_MaxPos"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType,
                minNegative, 1, "Overflow_MinNeg_One"));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateComp2FlagCombinations(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            uint maxUnsigned = EdgeCaseValues.GetMaxUnsigned(dataType);
            uint maxPositive = EdgeCaseValues.GetMaxPositive(dataType);
            uint minNegative = EdgeCaseValues.GetMinNegative(dataType);

            // EQUALITY
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0, 0, "Equal_Zero"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 100, 100, "Equal_Positive"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, maxUnsigned, maxUnsigned, "Equal_Max"));

            // SIGNED GREATER
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 100, 50, "SignedGreater"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, maxPositive, 0, "SignedGreater_MaxPos"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0, minNegative, "SignedGreater_Zero_MinNeg"));

            // SIGNED LESS
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 50, 100, "SignedLess"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0, maxPositive, "SignedLess_Zero_MaxPos"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, minNegative, 0, "SignedLess_MinNeg_Zero"));

            // UNSIGNED GREATER (C=1, Z=0)
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, maxUnsigned, 0, "UnsignedGreater"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, minNegative, maxPositive, "UnsignedGreater_MSB"));

            // UNSIGNED LESS (C=0, Z=0)
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0, maxUnsigned, "UnsignedLess"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, maxPositive, minNegative, "UnsignedLess_MSB"));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateComp2CarryFlagTests(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // C=1 expected (A >= B, no borrow)
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0, 0, "CarrySet_Equal"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0xFF, 0x00, "CarrySet_FF_00"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0x0900, 0x0000, "CarrySet_0900_0000"));

            // C=0 expected (A < B, borrow)
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0x0000, 0x0900, "CarryClear_0000_0900"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0x00, 0xFF, "CarryClear_00_FF"));
            scenarios.Add(CreateComp2RegisterScenario(variant, dataType, 0x01, 0x02, "CarryClear_01_02"));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateComp2EdgeCases(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            for (int i = 0; i < edgeCases.Length && i < 8; i++)
            {
                for (int j = 0; j < edgeCases.Length && j < 8; j++)
                {
                    scenarios.Add(CreateComp2RegisterScenario(variant, dataType,
                        edgeCases[i], edgeCases[j], $"Edge_{i}_{j}"));
                }
            }

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateComp2AddressingModes(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string prefix = dataType.ToUpperInvariant();

            uint val1 = 100;
            uint val2 = 50;

            // Register vs Immediate
            scenarios.Add(CreateComp2ImmediateScenario(variant, dataType, val1, val2, "AddrMode_RegImm"));

            // Local vs Register
            scenarios.Add(CreateComp2LocalScenario(variant, dataType, val1, val2, "AddrMode_LocalReg"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateComp2RegisterScenario(InstructionSpec variant, string dataType, uint val1, uint val2, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            val1 = EdgeCaseValues.MaskToSize(val1, dataType);
            val2 = EdgeCaseValues.MaskToSize(val2, dataType);
            uint flags = FlagCalculator.ForCompare(val1, val2, dataType);

            string assembly = $"{prefix} COMP2 I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Comp2_Flags",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "comp2",
                InstructionClass = "COMPARE",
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
            scenario.ExpectedRegisters["i1"] = val1;
            scenario.ExpectedRegisters["i2"] = val2;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("comp2");

            if ((flags & FlagCalculator.ST_CARRY) != 0)
                scenario.Tags.Add("unsigned_ge");
            else
                scenario.Tags.Add("unsigned_lt");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateComp2ImmediateScenario(InstructionSpec variant, string dataType, uint val1, uint val2, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            val1 = EdgeCaseValues.MaskToSize(val1, dataType);
            val2 = EdgeCaseValues.MaskToSize(val2, dataType);
            uint flags = FlagCalculator.ForCompare(val1, val2, dataType);

            // Syntax: $N for immediate constant (# is a comment marker, not immediate prefix!)
            string assembly = $"{prefix} COMP2 I1,$0x{val2:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Comp2_AddrMode",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "comp2",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = val1;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["i1"] = val1;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("comp2");
            scenario.Tags.Add("immediate");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateComp2LocalScenario(InstructionSpec variant, string dataType, uint val1, uint val2, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            val1 = EdgeCaseValues.MaskToSize(val1, dataType);
            val2 = EdgeCaseValues.MaskToSize(val2, dataType);
            uint flags = FlagCalculator.ForCompare(val1, val2, dataType);

            // Syntax: b.N where N is numeric offset (no $ prefix after b.)
            uint offset = 0x10;
            string assembly = $"{prefix} COMP2 B.0x{offset:X},I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Comp2_AddrMode",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "comp2",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = MemoryBase;
            scenario.InitialRegisters["i2"] = val2;
            scenario.InitialRegisters["st"] = 0;

            SetupInitialMemoryValue(scenario, MemoryBase + offset, val1, dataType);

            scenario.ExpectedRegisters["i2"] = val2;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("comp2");
            scenario.Tags.Add("local");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region TEST Scenarios

        private List<ComprehensiveTestScenario> GenerateTestScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // =========================================================
            // 1. ALL FLAG COMBINATIONS for TEST
            // =========================================================
            scenarios.AddRange(GenerateTestFlagCombinations(variant, dataType));

            // =========================================================
            // 2. EDGE CASE VALUES
            // =========================================================
            scenarios.AddRange(GenerateTestEdgeCases(variant, dataType));

            // =========================================================
            // 3. ADDRESSING MODE VARIATIONS
            // =========================================================
            scenarios.AddRange(GenerateTestAddressingModes(variant, dataType));

            // =========================================================
            // 4. FLOAT C FLAG PRESERVATION TESTS
            // For F/D types, C flag should be unchanged (not set to 1)
            // =========================================================
            if (dataType.ToUpperInvariant() == "F" || dataType.ToUpperInvariant() == "D")
            {
                scenarios.AddRange(GenerateTestFloatCFlagTests(variant, dataType));
            }

            return scenarios;
        }

        /// <summary>
        /// Generate tests to verify C flag is UNCHANGED for float/double TEST.
        /// Per ND-500 Reference Manual: For integer types, C=1 after TEST.
        /// For float types, C flag is unchanged (preserved from before instruction).
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateTestFloatCFlagTests(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string prefix = dataType.ToUpperInvariant();

            // Test with C=0 initially - should remain C=0
            scenarios.Add(CreateTestFloatCFlagScenario(variant, dataType, 0, 0, "CFlag_Zero_PresetC0"));
            scenarios.Add(CreateTestFloatCFlagScenario(variant, dataType, 0x3F800000, 0, "CFlag_Positive_PresetC0")); // 1.0f

            // Test with C=1 initially - should remain C=1
            scenarios.Add(CreateTestFloatCFlagScenario(variant, dataType, 0, FlagCalculator.ST_CARRY, "CFlag_Zero_PresetC1"));
            scenarios.Add(CreateTestFloatCFlagScenario(variant, dataType, 0x3F800000, FlagCalculator.ST_CARRY, "CFlag_Positive_PresetC1"));
            scenarios.Add(CreateTestFloatCFlagScenario(variant, dataType, 0xBF800000, FlagCalculator.ST_CARRY, "CFlag_Negative_PresetC1")); // -1.0f

            return scenarios;
        }

        private ComprehensiveTestScenario CreateTestFloatCFlagScenario(InstructionSpec variant, string dataType,
            uint floatBits, uint initialFlags, string testName)
        {
            string prefix = dataType.ToUpperInvariant();

            // For float TEST, Z and S are set based on value, but C is UNCHANGED
            bool isZero = floatBits == 0;
            bool isNegative = (floatBits & 0x80000000) != 0 && !isZero;

            uint expectedFlags = initialFlags; // Start with initial flags (preserving C)
            if (isZero)
                expectedFlags |= FlagCalculator.ST_ZERO;
            else
                expectedFlags &= ~FlagCalculator.ST_ZERO;
            if (isNegative)
                expectedFlags |= FlagCalculator.ST_SIGN;
            else
                expectedFlags &= ~FlagCalculator.ST_SIGN;
            // Note: V flag is cleared for TEST
            expectedFlags &= ~FlagCalculator.ST_OVERFLOW;

            string assembly = $"{prefix} TEST A1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Test_FloatCFlag",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "test",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["a1"] = floatBits;
            scenario.InitialRegisters["st"] = initialFlags;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["a1"] = floatBits;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("test");
            scenario.Tags.Add("float");
            scenario.Tags.Add("c_flag_preservation");

            scenario.GenerateId();
            return scenario;
        }

        private List<ComprehensiveTestScenario> GenerateTestFlagCombinations(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            uint maxUnsigned = EdgeCaseValues.GetMaxUnsigned(dataType);
            uint maxPositive = EdgeCaseValues.GetMaxPositive(dataType);
            uint minNegative = EdgeCaseValues.GetMinNegative(dataType);

            // ZERO (Z=1, S=0, C=1)
            scenarios.Add(CreateTestRegisterScenario(variant, dataType, 0, "Zero"));

            // POSITIVE (Z=0, S=0, C=1)
            scenarios.Add(CreateTestRegisterScenario(variant, dataType, 1, "Positive_One"));
            scenarios.Add(CreateTestRegisterScenario(variant, dataType, 100, "Positive_100"));
            scenarios.Add(CreateTestRegisterScenario(variant, dataType, maxPositive, "Positive_Max"));

            // NEGATIVE (Z=0, S=1, C=1)
            scenarios.Add(CreateTestRegisterScenario(variant, dataType, minNegative, "Negative_Min"));
            scenarios.Add(CreateTestRegisterScenario(variant, dataType, maxUnsigned, "Negative_Max"));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateTestEdgeCases(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            foreach (var value in edgeCases)
            {
                scenarios.Add(CreateTestRegisterScenario(variant, dataType, value, $"Edge_{value:X}"));
            }

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateTestAddressingModes(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            uint value = 100;

            // Immediate constant
            scenarios.Add(CreateTestImmediateScenario(variant, dataType, value, "AddrMode_Imm"));

            // Local variable
            scenarios.Add(CreateTestLocalScenario(variant, dataType, value, "AddrMode_Local"));

            // Absolute memory
            scenarios.Add(CreateTestAbsoluteScenario(variant, dataType, value, "AddrMode_Absolute"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateTestRegisterScenario(InstructionSpec variant, string dataType, uint value, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            value = EdgeCaseValues.MaskToSize(value, dataType);

            // TEST sets Z flag if value is zero, S flag if negative
            // For integer types, C flag is always set to 1
            uint flags = FlagCalculator.ForResult(value, dataType);
            if (prefix != "F" && prefix != "D")
            {
                flags |= FlagCalculator.ST_CARRY;
            }

            string assembly = $"{prefix} TEST I1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Test_Flags",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "test",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = value;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = value; // Unchanged
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("test");

            if ((flags & FlagCalculator.ST_ZERO) != 0)
                scenario.Tags.Add("zero");
            if ((flags & FlagCalculator.ST_SIGN) != 0)
                scenario.Tags.Add("negative");
            else
                scenario.Tags.Add("positive");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateTestImmediateScenario(InstructionSpec variant, string dataType, uint value, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            value = EdgeCaseValues.MaskToSize(value, dataType);

            uint flags = FlagCalculator.ForResult(value, dataType);
            if (prefix != "F" && prefix != "D")
            {
                flags |= FlagCalculator.ST_CARRY;
            }

            // Syntax: $N for immediate constant (# is a comment marker, not immediate prefix!)
            string assembly = $"{prefix} TEST $0x{value:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Test_AddrMode",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "test",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("test");
            scenario.Tags.Add("immediate");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateTestLocalScenario(InstructionSpec variant, string dataType, uint value, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            value = EdgeCaseValues.MaskToSize(value, dataType);

            uint flags = FlagCalculator.ForResult(value, dataType);
            if (prefix != "F" && prefix != "D")
            {
                flags |= FlagCalculator.ST_CARRY;
            }

            // Syntax: b.N where N is numeric offset (no $ prefix after b.)
            uint offset = 0x10;
            string assembly = $"{prefix} TEST B.0x{offset:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Test_AddrMode",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "test",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = MemoryBase;
            scenario.InitialRegisters["st"] = 0;

            SetupInitialMemoryValue(scenario, MemoryBase + offset, value, dataType);

            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("test");
            scenario.Tags.Add("local");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateTestAbsoluteScenario(InstructionSpec variant, string dataType, uint value, string testName)
        {
            string prefix = dataType.ToUpperInvariant();
            value = EdgeCaseValues.MaskToSize(value, dataType);

            uint flags = FlagCalculator.ForResult(value, dataType);
            if (prefix != "F" && prefix != "D")
            {
                flags |= FlagCalculator.ST_CARRY;
            }

            // Syntax: bare number without $ prefix for absolute addressing (0xC4)
            // Using $N would create a CONSTANT (immediate value), not memory access
            string assembly = $"{prefix} TEST 0x{MemoryBase:X}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Test_AddrMode",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "test",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            SetupInitialMemoryValue(scenario, MemoryBase, value, dataType);

            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("test");
            scenario.Tags.Add("absolute");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SCOMP Scenarios (String Compare)

        /// <summary>
        /// Generate comprehensive SCOMP (String Compare) tests.
        /// Per ND-500 Reference Manual Section 14.10, there are 6 termination conditions:
        ///
        /// | Condition                      | K | Z | S | I1, I2              |
        /// |--------------------------------|---|---|---|---------------------|
        /// | both operands outside string   | 0 | 1 | 0 | unmodified, DR trap |
        /// | exact match                    | 0 | 1 | 0 | next element        |
        /// | source-1 longer                | 0 | 0 | 0 | next element        |
        /// | source-2 longer                | 0 | 0 | 1 | next element        |
        /// | smaller byte in source-1       | 1 | 0 | 0 | differing elements  |
        /// | greater byte in source-1       | 1 | 0 | 1 | differing elements  |
        ///
        /// C and O flags are ALWAYS cleared for string operations.
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateScompScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // =========================================================
            // 1. EXACT MATCH CASES (K=0, Z=1, S=0)
            // =========================================================
            scenarios.Add(CreateScompScenario(variant, "ABC", "ABC", "ExactMatch_ABC"));
            scenarios.Add(CreateScompScenario(variant, "", "", "ExactMatch_Empty"));
            scenarios.Add(CreateScompScenario(variant, "X", "X", "ExactMatch_SingleChar"));
            scenarios.Add(CreateScompScenario(variant, "HELLO", "HELLO", "ExactMatch_Word"));

            // =========================================================
            // 2. SOURCE-1 LONGER (K=0, Z=0, S=0)
            // =========================================================
            scenarios.Add(CreateScompScenario(variant, "ABCD", "ABC", "Source1Longer_ABC"));
            scenarios.Add(CreateScompScenario(variant, "AB", "A", "Source1Longer_Single"));
            scenarios.Add(CreateScompScenario(variant, "HELLO!", "HELLO", "Source1Longer_ExtraBang"));

            // =========================================================
            // 3. SOURCE-2 LONGER (K=0, Z=0, S=1)
            // =========================================================
            scenarios.Add(CreateScompScenario(variant, "ABC", "ABCD", "Source2Longer_ABC"));
            scenarios.Add(CreateScompScenario(variant, "A", "AB", "Source2Longer_Single"));
            scenarios.Add(CreateScompScenario(variant, "HELLO", "HELLO!", "Source2Longer_ExtraBang"));

            // =========================================================
            // 4. BYTE DIFFERENCE - SOURCE-1 SMALLER (K=1, Z=0, S=0)
            // =========================================================
            scenarios.Add(CreateScompScenario(variant, "ABC", "ABD", "ByteDiff_S1Smaller_ABC"));
            scenarios.Add(CreateScompScenario(variant, "A", "B", "ByteDiff_S1Smaller_Single"));
            scenarios.Add(CreateScompScenario(variant, "HELLO", "HELLP", "ByteDiff_S1Smaller_OP"));

            // =========================================================
            // 5. BYTE DIFFERENCE - SOURCE-1 GREATER (K=1, Z=0, S=1)
            // =========================================================
            scenarios.Add(CreateScompScenario(variant, "ABD", "ABC", "ByteDiff_S1Greater_ABD"));
            scenarios.Add(CreateScompScenario(variant, "B", "A", "ByteDiff_S1Greater_Single"));
            scenarios.Add(CreateScompScenario(variant, "HELLP", "HELLO", "ByteDiff_S1Greater_PO"));

            // =========================================================
            // 6. UNSIGNED BYTE COMPARISON (0x00 < 0xFF)
            // =========================================================
            scenarios.Add(CreateScompBinaryScenario(variant, new byte[] { 0x00 }, new byte[] { 0xFF },
                "UnsignedByte_00_FF"));
            scenarios.Add(CreateScompBinaryScenario(variant, new byte[] { 0xFF }, new byte[] { 0x00 },
                "UnsignedByte_FF_00"));
            scenarios.Add(CreateScompBinaryScenario(variant, new byte[] { 0x7F }, new byte[] { 0x80 },
                "UnsignedByte_7F_80"));
            scenarios.Add(CreateScompBinaryScenario(variant, new byte[] { 0x80 }, new byte[] { 0x7F },
                "UnsignedByte_80_7F"));

            // =========================================================
            // 7. C AND O FLAGS CLEARING
            // Verify C and O are cleared regardless of initial values
            // =========================================================
            scenarios.Add(CreateScompFlagClearingScenario(variant, "ABC", "ABC",
                FlagCalculator.ST_CARRY | FlagCalculator.ST_OVERFLOW, "FlagClearing_CO"));

            // =========================================================
            // 8. NON-ZERO STARTING INDICES
            // Test with I1 and I2 starting mid-string
            // =========================================================
            scenarios.Add(CreateScompNonZeroIndexScenario(variant, "ABCDE", "XYCDE", 2, 2,
                "NonZeroIndex_Match"));
            scenarios.Add(CreateScompNonZeroIndexScenario(variant, "ABCDE", "XYZDE", 2, 2,
                "NonZeroIndex_S1Smaller"));

            return scenarios;
        }

        /// <summary>
        /// Create SCOMP scenario with ASCII strings.
        /// String descriptor format (8 bytes):
        ///   [0-3]: Element count (big-endian 32-bit)
        ///   [4-7]: Base address (big-endian 32-bit)
        /// </summary>
        private ComprehensiveTestScenario CreateScompScenario(InstructionSpec variant, string str1, string str2, string testName)
        {
            byte[] bytes1 = System.Text.Encoding.ASCII.GetBytes(str1);
            byte[] bytes2 = System.Text.Encoding.ASCII.GetBytes(str2);
            return CreateScompBinaryScenario(variant, bytes1, bytes2, testName);
        }

        /// <summary>
        /// Create SCOMP scenario with binary byte arrays.
        /// </summary>
        private ComprehensiveTestScenario CreateScompBinaryScenario(InstructionSpec variant, byte[] bytes1, byte[] bytes2, string testName)
        {
            // Memory layout:
            // 0x2000: Descriptor 1 (8 bytes)
            // 0x2008: Descriptor 2 (8 bytes)
            // 0x2100: String 1 data
            // 0x2200: String 2 data

            uint desc1Addr = 0x2000;
            uint desc2Addr = 0x2008;
            uint str1Addr = 0x2100;
            uint str2Addr = 0x2200;

            // Calculate expected flags and final indices
            uint expectedFlags = 0;
            uint finalI1 = 0;
            uint finalI2 = 0;

            // Compare strings byte by byte
            bool byteDiffFound = false;
            bool source1Greater = false;
            int minLen = System.Math.Min(bytes1.Length, bytes2.Length);

            for (int i = 0; i < minLen; i++)
            {
                if (bytes1[i] != bytes2[i])
                {
                    byteDiffFound = true;
                    source1Greater = bytes1[i] > bytes2[i];
                    finalI1 = (uint)i;
                    finalI2 = (uint)i;
                    break;
                }
            }

            if (!byteDiffFound)
            {
                // No byte difference found - compare by length
                finalI1 = (uint)minLen;
                finalI2 = (uint)minLen;

                if (bytes1.Length == bytes2.Length)
                {
                    // Exact match: K=0, Z=1, S=0
                    expectedFlags = FlagCalculator.ST_ZERO;
                }
                else if (bytes1.Length > bytes2.Length)
                {
                    // Source-1 longer: K=0, Z=0, S=0
                    expectedFlags = 0;
                }
                else
                {
                    // Source-2 longer: K=0, Z=0, S=1
                    expectedFlags = FlagCalculator.ST_SIGN;
                }
            }
            else
            {
                // Byte difference found. Per ND-500 Reference Manual §14.10 p254: S=1 <=>
                // source-1 < source-2 (matches COMP/COMP2/PCOMP). Corrected 2026-07-14 - the
                // old code had S inverted here (S=1 for the GREATER source-1 byte).
                if (source1Greater)
                {
                    // Greater byte in source-1 (source-1 > source-2): K=1, Z=0, S=0
                    expectedFlags = FlagCalculator.ST_K;
                }
                else
                {
                    // Smaller byte in source-1 (source-1 < source-2): K=1, Z=0, S=1
                    expectedFlags = FlagCalculator.ST_K | FlagCalculator.ST_SIGN;
                }
            }

            // C and O are always cleared for string operations
            expectedFlags &= ~(FlagCalculator.ST_CARRY | FlagCalculator.ST_OVERFLOW);

            string assembly = "BY SCOMP 0x2000,0x2008";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Scomp_Comprehensive",
                Assembly = assembly,
                DataType = "BY",
                Mnemonic = "scomp",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = 0;  // Starting index for string 1
            scenario.InitialRegisters["i2"] = 0;  // Starting index for string 2
            scenario.InitialRegisters["st"] = 0;

            // Setup memory: descriptors and string data
            // IMPORTANT: String descriptors are 8-byte structures in big-endian format:
            //   [0-3]: element_count (32-bit big-endian)
            //   [4-7]: base_address (32-bit big-endian)
            // We must store each byte explicitly because the SplitValueToBytes function
            // stores small values (<=255) as single bytes, not 32-bit words.

            // Descriptor 1: element count (4 bytes, big-endian)
            uint len1 = (uint)bytes1.Length;
            scenario.InitialMemory[desc1Addr + 0] = (len1 >> 24) & 0xFF;
            scenario.InitialMemory[desc1Addr + 1] = (len1 >> 16) & 0xFF;
            scenario.InitialMemory[desc1Addr + 2] = (len1 >> 8) & 0xFF;
            scenario.InitialMemory[desc1Addr + 3] = len1 & 0xFF;
            // Descriptor 1: base address (4 bytes, big-endian)
            scenario.InitialMemory[desc1Addr + 4] = (str1Addr >> 24) & 0xFF;
            scenario.InitialMemory[desc1Addr + 5] = (str1Addr >> 16) & 0xFF;
            scenario.InitialMemory[desc1Addr + 6] = (str1Addr >> 8) & 0xFF;
            scenario.InitialMemory[desc1Addr + 7] = str1Addr & 0xFF;

            // Descriptor 2: element count (4 bytes, big-endian)
            uint len2 = (uint)bytes2.Length;
            scenario.InitialMemory[desc2Addr + 0] = (len2 >> 24) & 0xFF;
            scenario.InitialMemory[desc2Addr + 1] = (len2 >> 16) & 0xFF;
            scenario.InitialMemory[desc2Addr + 2] = (len2 >> 8) & 0xFF;
            scenario.InitialMemory[desc2Addr + 3] = len2 & 0xFF;
            // Descriptor 2: base address (4 bytes, big-endian)
            scenario.InitialMemory[desc2Addr + 4] = (str2Addr >> 24) & 0xFF;
            scenario.InitialMemory[desc2Addr + 5] = (str2Addr >> 16) & 0xFF;
            scenario.InitialMemory[desc2Addr + 6] = (str2Addr >> 8) & 0xFF;
            scenario.InitialMemory[desc2Addr + 7] = str2Addr & 0xFF;

            // String 1 data (byte by byte)
            for (int i = 0; i < bytes1.Length; i++)
            {
                scenario.InitialMemory[str1Addr + (uint)i] = bytes1[i];
            }

            // String 2 data
            for (int i = 0; i < bytes2.Length; i++)
            {
                scenario.InitialMemory[str2Addr + (uint)i] = bytes2[i];
            }

            // Expected final state
            scenario.ExpectedRegisters["i1"] = finalI1;
            scenario.ExpectedRegisters["i2"] = finalI2;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            // Tags for filtering
            scenario.Tags.Add("compare");
            scenario.Tags.Add("scomp");
            scenario.Tags.Add("string");

            if ((expectedFlags & FlagCalculator.ST_ZERO) != 0)
                scenario.Tags.Add("equal");
            if ((expectedFlags & FlagCalculator.ST_K) != 0)
                scenario.Tags.Add("byte_diff");
            if ((expectedFlags & FlagCalculator.ST_SIGN) != 0)
                scenario.Tags.Add("source2_greater");
            else if ((expectedFlags & FlagCalculator.ST_ZERO) == 0 && (expectedFlags & FlagCalculator.ST_K) == 0)
                scenario.Tags.Add("source1_longer");

            // ND-05.009.4 14.1 ADDRESSING OUTSIDE STRINGS: "Addressing a string of length zero will
            // always be outside the string", and a pointer outside the string at the start is a
            // descriptor-range trap condition (DR, ST1 bit 25) with I1 and I2 unmodified. Both
            // indices start at 0 here, so a zero-length source is outside. The flags that 14.10
            // gives for the outside rows are not seen by the runner once the trap is taken, so the
            // case asserts the trap and the unmodified indices only.
            if (bytes1.Length == 0 || bytes2.Length == 0)
            {
                scenario.ExpectedTrap = TrapType.DescriptorRange;
                scenario.ExpectedTrapBits = 1UL << 25;
                scenario.ValidateNoTrap = false;
                scenario.ExpectedRegisters.Clear();
                scenario.ExpectedRegisters["i1"] = 0;
                scenario.ExpectedRegisters["i2"] = 0;
            }

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Create SCOMP scenario that verifies C and O flags are cleared.
        /// </summary>
        private ComprehensiveTestScenario CreateScompFlagClearingScenario(InstructionSpec variant,
            string str1, string str2, uint initialFlags, string testName)
        {
            var scenario = CreateScompScenario(variant, str1, str2, testName);

            // Override initial flags to include C and/or O
            scenario.InitialRegisters["st"] = initialFlags;

            // Expected flags should have C and O cleared, regardless of initial values
            uint expectedSt = scenario.ExpectedRegisters["st"];
            expectedSt &= ~(FlagCalculator.ST_CARRY | FlagCalculator.ST_OVERFLOW);
            scenario.ExpectedRegisters["st"] = expectedSt;

            scenario.Tags.Add("flag_clearing");
            scenario.GenerateId();

            return scenario;
        }

        /// <summary>
        /// Create SCOMP scenario with non-zero starting indices.
        /// </summary>
        private ComprehensiveTestScenario CreateScompNonZeroIndexScenario(InstructionSpec variant,
            string str1, string str2, uint startI1, uint startI2, string testName)
        {
            byte[] bytes1 = System.Text.Encoding.ASCII.GetBytes(str1);
            byte[] bytes2 = System.Text.Encoding.ASCII.GetBytes(str2);

            uint desc1Addr = 0x2000;
            uint desc2Addr = 0x2008;
            uint str1Addr = 0x2100;
            uint str2Addr = 0x2200;

            // Compare from starting indices
            uint expectedFlags = 0;
            uint finalI1 = startI1;
            uint finalI2 = startI2;

            bool byteDiffFound = false;
            bool source1Greater = false;

            while (finalI1 < bytes1.Length && finalI2 < bytes2.Length)
            {
                if (bytes1[finalI1] != bytes2[finalI2])
                {
                    byteDiffFound = true;
                    source1Greater = bytes1[finalI1] > bytes2[finalI2];
                    break;
                }
                finalI1++;
                finalI2++;
            }

            if (!byteDiffFound)
            {
                bool str1Ended = finalI1 >= bytes1.Length;
                bool str2Ended = finalI2 >= bytes2.Length;

                if (str1Ended && str2Ended)
                {
                    expectedFlags = FlagCalculator.ST_ZERO; // Exact match
                }
                else if (!str1Ended)
                {
                    expectedFlags = 0; // Source-1 longer
                }
                else
                {
                    expectedFlags = FlagCalculator.ST_SIGN; // Source-2 longer
                }
            }
            else
            {
                // S=1 <=> source-1 < source-2 per ND-500 Ref Manual §14.10 p254 (corrected 2026-07-14).
                if (source1Greater)
                    expectedFlags = FlagCalculator.ST_K;                        // source-1 > source-2: S=0
                else
                    expectedFlags = FlagCalculator.ST_K | FlagCalculator.ST_SIGN; // source-1 < source-2: S=1
            }

            string assembly = "BY SCOMP 0x2000,0x2008";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "Scomp_NonZeroIndex",
                Assembly = assembly,
                DataType = "BY",
                Mnemonic = "scomp",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = startI1;
            scenario.InitialRegisters["i2"] = startI2;
            scenario.InitialRegisters["st"] = 0;

            // Setup descriptors and data (explicit big-endian byte storage)
            // Descriptor 1: element count (4 bytes, big-endian)
            uint len1 = (uint)bytes1.Length;
            scenario.InitialMemory[desc1Addr + 0] = (len1 >> 24) & 0xFF;
            scenario.InitialMemory[desc1Addr + 1] = (len1 >> 16) & 0xFF;
            scenario.InitialMemory[desc1Addr + 2] = (len1 >> 8) & 0xFF;
            scenario.InitialMemory[desc1Addr + 3] = len1 & 0xFF;
            // Descriptor 1: base address (4 bytes, big-endian)
            scenario.InitialMemory[desc1Addr + 4] = (str1Addr >> 24) & 0xFF;
            scenario.InitialMemory[desc1Addr + 5] = (str1Addr >> 16) & 0xFF;
            scenario.InitialMemory[desc1Addr + 6] = (str1Addr >> 8) & 0xFF;
            scenario.InitialMemory[desc1Addr + 7] = str1Addr & 0xFF;
            // Descriptor 2: element count (4 bytes, big-endian)
            uint len2 = (uint)bytes2.Length;
            scenario.InitialMemory[desc2Addr + 0] = (len2 >> 24) & 0xFF;
            scenario.InitialMemory[desc2Addr + 1] = (len2 >> 16) & 0xFF;
            scenario.InitialMemory[desc2Addr + 2] = (len2 >> 8) & 0xFF;
            scenario.InitialMemory[desc2Addr + 3] = len2 & 0xFF;
            // Descriptor 2: base address (4 bytes, big-endian)
            scenario.InitialMemory[desc2Addr + 4] = (str2Addr >> 24) & 0xFF;
            scenario.InitialMemory[desc2Addr + 5] = (str2Addr >> 16) & 0xFF;
            scenario.InitialMemory[desc2Addr + 6] = (str2Addr >> 8) & 0xFF;
            scenario.InitialMemory[desc2Addr + 7] = str2Addr & 0xFF;

            for (int i = 0; i < bytes1.Length; i++)
                scenario.InitialMemory[str1Addr + (uint)i] = bytes1[i];
            for (int i = 0; i < bytes2.Length; i++)
                scenario.InitialMemory[str2Addr + (uint)i] = bytes2[i];

            scenario.ExpectedRegisters["i1"] = finalI1;
            scenario.ExpectedRegisters["i2"] = finalI2;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("scomp");
            scenario.Tags.Add("string");
            scenario.Tags.Add("non_zero_index");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region POST-INDEXED Addressing Mode Scenarios

        /// <summary>
        /// Generate test scenarios for compare operations with POST-INDEXED addressing.
        /// Format: w1 op b.N(r2) -- reads operand from memory using indexed addressing
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateAddressingModeCompareScenarios(
            InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Get POST-INDEXED modes
            var postIndexedModes = AddressingModeTestMatrix.GetPostIndexedModes();

            foreach (var mode in postIndexedModes)
            {
                // Get test values using stratified sampling
                var displacements = GetDisplacementsForTest(mode);
                var indexValues = GetIndexValuesForTest(dataType, mode);

                foreach (int disp in displacements.Take(2))
                {
                    foreach (int idx in indexValues.Take(3))
                    {
                        scenarios.Add(CreatePostIndexedCompareScenario(
                            variant, dataType, mnemonic, mode, (uint)disp, idx));
                    }
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Create a POST-INDEXED compare scenario: w1 comp mode(index)
        /// </summary>
        private ComprehensiveTestScenario CreatePostIndexedCompareScenario(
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

            // Test values - use values that produce interesting flag combinations
            uint registerValue = 0x1000;  // Value in register
            uint memoryValue = 0x0800;    // Value in memory (smaller for interesting flags)
            uint maskedReg = EdgeCaseValues.MaskToSize(registerValue, dataType);
            uint maskedMem = EdgeCaseValues.MaskToSize(memoryValue, dataType);

            // Calculate expected flags based on operation
            uint expectedFlags;
            if (mnemonic == "test")
            {
                // TEST: flags based on value itself, C=1 for integer types
                expectedFlags = FlagCalculator.ForTest(maskedMem, dataType);
            }
            else
            {
                // COMP/COMP2: flags based on register - memory comparison
                expectedFlags = FlagCalculator.ForCompare(maskedReg, maskedMem, dataType);
            }

            // Generate assembly - use register 2 so register 1 can be the post-index register
            // POST-INDEXED addressing uses implicit register 1 (I1) for the index
            string operand = GenerateModeOperand(mode, displacement, 1, baseAddr, 0);
            // COMP is "tn COMP <operand>"; COMP2 has no register and takes both values as
            // operands, "t COMP2 <op1>,<op2>", so the register goes first.
            string assembly = mnemonic == "test"
                ? $"{prefix} TEST {operand}"
                : mnemonic == "comp2"
                    ? $"{prefix} COMP2 I2,{operand}"
                    : $"{prefix}2 {mnemonic.ToUpperInvariant()} {operand}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{mode.Name}_Disp{displacement}_Idx{indexValue}",
                Category = $"{mnemonic}_{mode.Name}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            // For POST-INDEXED modes, I1 is the index register (encoded as D4-D7)
            // So we use I2 for the compare value and I1 for the index
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = (uint)indexValue;  // Index register for post-indexing
            scenario.InitialRegisters["i2"] = maskedReg;  // Value to compare
            scenario.InitialRegisters["st"] = 0;

            SetupModeRegisters(scenario, mode, baseAddr, indexValue, 1);

            // Set up memory with operand value
            SetupMemoryForLoad(scenario, mode, dataType, baseAddr, displacement, indexValue, memoryValue);

            // Expected results - compare doesn't modify register, only flags
            uint instrSize = GetInstructionSizeForCompareMode(mode, displacement);
            if (mnemonic == "comp2")
            {
                var assembled = RetroCore.CPU.ND500.Assembler.ND500Assembler.AssembleSingleStatement(assembly);
                if (assembled.Success && assembled.Bytes != null) instrSize = (uint)assembled.Bytes.Length;
            }
            scenario.ExpectedRegisters["pc"] = DefaultPC + instrSize;
            scenario.ExpectedRegisters["i2"] = maskedReg;  // Unchanged (in I2)
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("post-indexed");
            scenario.Tags.Add(mode.Name.ToLowerInvariant());
            scenario.Tags.Add(mnemonic);

            scenario.GenerateId();
            return scenario;
        }

        private uint GetInstructionSizeForCompareMode(AddressingModeInfo mode, uint displacement)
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

        #region BI (Bit) POST-INDEXED TEST Scenarios

        /// <summary>
        /// Generate BI POST-INDEXED TEST scenarios.
        /// These are CRITICAL for detecting the bit position bug:
        ///   bit_position = 7 - (index % 8)
        ///   byte_offset = index / 8
        ///
        /// Per ND-500 Reference Manual page 133-134:
        /// "Post indexing always counts the data elements from the left"
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateBiPostIndexedTestScenarios(InstructionSpec variant)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Test index values that exercise all bit positions (0-7) and byte boundaries
            int[] testIndices = new int[]
            {
                0,   // bit 7 (MSB) of byte 0
                1,   // bit 6 of byte 0
                2,   // bit 5 of byte 0
                3,   // bit 4 of byte 0
                4,   // bit 3 of byte 0
                5,   // bit 2 of byte 0
                6,   // bit 1 of byte 0
                7,   // bit 0 (LSB) of byte 0
                8,   // bit 7 of byte 1 (boundary crossing)
                9,   // bit 6 of byte 1
                15,  // bit 0 of byte 1
                16,  // bit 7 of byte 2
                31,  // bit 0 of byte 3
                32,  // bit 7 of byte 4
                63,  // bit 0 of byte 7
                64,  // bit 7 of byte 8
            };

            // LOCAL_PI mode: b.0+
            foreach (int idx in testIndices)
            {
                // Test with bit SET (Z=0)
                scenarios.Add(CreateBiPostIndexedTestScenario(variant, idx, true,
                    $"BiTest_LOCAL_PI_BitSet_Idx{idx}"));

                // Test with bit CLEAR (Z=1)
                scenarios.Add(CreateBiPostIndexedTestScenario(variant, idx, false,
                    $"BiTest_LOCAL_PI_BitClear_Idx{idx}"));
            }

            return scenarios;
        }

        /// <summary>
        /// Create a BI POST-INDEXED TEST scenario.
        /// Assembly: bi1 test b.0+
        /// Formula: byte_addr = B + disp + (index / 8), bit_pos = 7 - (index % 8)
        /// </summary>
        private ComprehensiveTestScenario CreateBiPostIndexedTestScenario(
            InstructionSpec variant,
            int indexValue,
            bool bitIsSet,
            string testName)
        {
            const uint baseAddr = 0x10000;
            const uint displacement = 0;

            // Calculate expected byte address and bit position
            // Per ND-500 Reference Manual: post-indexing counts from the left (MSB)
            int byteOffset = indexValue / 8;
            int bitPos = 7 - (indexValue % 8);
            uint byteAddr = baseAddr + displacement + (uint)byteOffset;

            // Create memory pattern: set the specific bit
            byte memoryValue = bitIsSet ? (byte)(1 << bitPos) : (byte)0;

            // BI TEST: Z flag = 1 if bit is 0, Z flag = 0 if bit is 1.
            //
            // CARRY: TEST on the BI (single-bit) data type CLEARS C (C=0). This is the
            // ADJUDICATED value, NOT C=1. The earlier "C is always 1 for integer TEST"
            // rule is correct for BY/H/W register TEST but is WRONG for BI TEST:
            //   - Real B30 microcode clears C for TEST-BI at control-store word CS 003243.
            //   - The functional CpuND500 was corrected to emit C=0 (RetroCore commit 361b95990).
            //   - nd500x was ported to match (commit 0902cdd "TEST-BI clears C (microcode
            //     CS 003243); COMP-BI unchanged"); its C emulator now yields ST1=0x00 for a set
            //     bit and 0x20 (Z only) for a clear bit.
            // The prior hard-coded C=1 here re-seeded the WRONG golden (st=0x40 set / 0x60 clear),
            // which is exactly why nd500x's BiTest_LOCAL_PI_* cases fail against the conformance corpus.
            // Seeding C=0 makes all three cores agree. NOTE: only the BI data type clears C here;
            // the BY/H/W integer TEST paths (CreateTestRegisterScenario/CreateTestImmediateScenario)
            // still (correctly) set C=1 and are unchanged.
            uint expectedFlags = 0;  // C=0 for BI TEST (adjudicated; CS 003243)
            if (!bitIsSet)
            {
                expectedFlags |= FlagCalculator.ST_ZERO;  // Z=1 if bit is 0
            }

            // Assembly: bi1 test b.0+ (trailing + indicates post-indexed)
            string assembly = $"bi1 test b.{displacement}+";

            var scenario = new ComprehensiveTestScenario
            {
                Name = testName,
                Category = "BiTestPostIndexed",
                Assembly = assembly,
                DataType = "BI",
                Mnemonic = "test",
                InstructionClass = "COMPARE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedFlags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = baseAddr;
            scenario.InitialRegisters["i1"] = (uint)indexValue;  // Index register for post-indexing
            scenario.InitialRegisters["st"] = 0;

            // Initial memory - place test byte at calculated address
            SetupInitialMemoryValue(scenario, byteAddr, memoryValue, "BY");

            // Expected registers
            // bi1 test b.0+ with D4 encoding: opcode=0x41, prefix not needed, D4=00 => 3 bytes
            scenario.ExpectedRegisters["pc"] = DefaultPC + 3;
            scenario.ExpectedRegisters["st"] = expectedFlags;

            scenario.Tags.Add("compare");
            scenario.Tags.Add("test");
            scenario.Tags.Add("bit");
            scenario.Tags.Add("post-indexed");
            scenario.Tags.Add("bit-position-critical");

            scenario.GenerateId();
            return scenario;
        }

        #endregion
    }
}
