//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for BRANCH instruction class
    /// Generates BOTH-PATH testing: branch taken AND not taken scenarios
    ///
    /// Branch instructions:
    /// - go: Unconditional branch
    /// - jumpg: Jump with index (absolute address)
    /// - if=go: Branch if equal (ZERO flag set)
    /// - if><go: Branch if not equal (ZERO flag not set)
    /// - if>go: Branch if greater (positive non-zero)
    /// - if<go: Branch if less (SIGN flag set, ZERO not set)
    /// - if>=go: Branch if greater or equal (not negative)
    /// - if<=go: Branch if less or equal (negative or zero)
    /// - if>>go: Branch if unsigned greater (CARRY set, ZERO not set) - ND-500: CARRY=1 means no borrow
    /// - if>>=go: Branch if unsigned greater or equal (CARRY set)
    /// - if<<go: Branch if unsigned less (CARRY not set) - ND-500: CARRY=0 means borrow
    /// - if<<=go: Branch if unsigned less or equal (CARRY not set or ZERO set)
    /// - ifkgo: Branch if key (obsolete, minimal testing)
    /// - if-kgo: Branch if not key (obsolete, minimal testing)
    /// - ifstgo: Branch if status bits set
    /// - if-stgo: Branch if stack condition
    /// - loopi: Loop with increment (decr counter, branch if not zero)
    /// - loopd: Loop with decrement (decr counter, branch if not zero)
    /// </summary>
    public class ComprehensiveBranchGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "BRANCH";

        // Instruction sizes
        private const int SIZE_BRANCH = 2;      // Most branches are 2-byte
        private const int SIZE_BRANCH_LONG = 4; // Some branches with larger offset

        // Branch offsets for testing - avoid 0 as it's a no-op (no actual branch)
        // Displacements are relative to the FIRST byte of the branch instruction
        // (manual section 8.16.1) -- include negative offsets so backward branches (the
        // common loop case in real SINTRAN code) are covered too
        private static readonly int[] TestOffsets = { 4, 10, 20, 50, 100, -4, -20, -100 };

        /// <summary>
        /// Override to also process F and D data types for LOOP instructions.
        /// Variants are ordered by data type: first group is BY, then H, W, F, D.
        /// </summary>
        public override List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonicLower = mnemonic.ToLowerInvariant();
            bool isLoopInstruction = mnemonicLower == "loop" || mnemonicLower == "loopi" || mnemonicLower == "loopd";

            if (variants.Count == 0)
                return scenarios;

            for (int v = 0; v < variants.Count; v++)
            {
                var variant = variants[v];

                // Get data type from variant's VariantNumber field
                // JSON has correct mapping: 0=BY, 1=H, 2=W, 3=F, 4=D
                string dataType = DataTypeOf(variant);

                // For LOOP instructions, include all types (BY, H, W, F, D)
                if (isLoopInstruction)
                {
                    scenarios.AddRange(GenerateForVariant(variant, dataType));
                }
                else
                {
                    // For non-LOOP instructions, only use integer types
                    if (IsIntegerDataType(dataType))
                    {
                        scenarios.AddRange(GenerateForVariant(variant, dataType));
                    }
                }
            }

            return scenarios;
        }

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "go":
                    scenarios.AddRange(GenerateGoScenarios(variant, dataType));
                    break;
                case "jumpg":
                    scenarios.AddRange(GenerateJumpgScenarios(variant, dataType));
                    break;

                // Signed conditional branches
                case "if=go":
                    scenarios.AddRange(GenerateIfEqualGoScenarios(variant, dataType));
                    break;
                case "if><go":
                    scenarios.AddRange(GenerateIfNotEqualGoScenarios(variant, dataType));
                    break;
                case "if>go":
                    scenarios.AddRange(GenerateIfGreaterGoScenarios(variant, dataType));
                    break;
                case "if<go":
                    scenarios.AddRange(GenerateIfLessGoScenarios(variant, dataType));
                    break;
                case "if>=go":
                    scenarios.AddRange(GenerateIfGreaterEqualGoScenarios(variant, dataType));
                    break;
                case "if<=go":
                    scenarios.AddRange(GenerateIfLessEqualGoScenarios(variant, dataType));
                    break;

                // Unsigned conditional branches
                case "if>>go":
                    scenarios.AddRange(GenerateIfUnsignedGreaterGoScenarios(variant, dataType));
                    break;
                case "if>>=go":
                    scenarios.AddRange(GenerateIfUnsignedGreaterEqualGoScenarios(variant, dataType));
                    break;
                case "if<<go":
                    scenarios.AddRange(GenerateIfUnsignedLessGoScenarios(variant, dataType));
                    break;
                case "if<<=go":
                    scenarios.AddRange(GenerateIfUnsignedLessEqualGoScenarios(variant, dataType));
                    break;

                // Status-based branches
                case "ifstgo":
                    scenarios.AddRange(GenerateIfstgoScenarios(variant, dataType));
                    break;
                case "if-stgo":
                    scenarios.AddRange(GenerateIfStackGoScenarios(variant, dataType));
                    break;

                // Key-based branches (obsolete, minimal testing)
                case "ifkgo":
                case "if-kgo":
                    scenarios.AddRange(GenerateKeyBranchScenarios(variant, dataType, mnemonic));
                    break;

                // Loop instructions
                case "loopi":
                    scenarios.AddRange(GenerateLoopIScenarios(variant, dataType));
                    break;
                case "loopd":
                    scenarios.AddRange(GenerateLoopDScenarios(variant, dataType));
                    break;
                case "loop":
                    scenarios.AddRange(GenerateLoopScenarios(variant, dataType));
                    break;

                // Jump to supervisor
                case "jumps":
                    scenarios.AddRange(GenerateJumpsScenarios(variant, dataType));
                    break;
            }

            return scenarios;
        }

        #region GO (Unconditional Branch) Scenarios

        private List<ComprehensiveTestScenario> GenerateGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Test with various offsets
            for (int i = 0; i < TestOffsets.Length; i++)
            {
                int offset = TestOffsets[i];
                scenarios.Add(CreateGoScenario(variant, offset));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateGoScenario(InstructionSpec variant, int offset)
        {
            // GO is unconditional - PC = PC_start + displacement (relative to instruction START)
            uint expectedPC = DefaultPC + (uint)offset;

            string assembly = $"go ${offset}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Go_Offset{offset}",
                Category = "Go",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "go",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            // Add I1 register to validate preservation
            scenario.InitialRegisters["i1"] = 0x87654321;

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["st"] = 0;
            // I1 should be preserved (GO doesn't modify registers)
            scenario.ExpectedRegisters["i1"] = 0x87654321;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("unconditional");
            scenario.Tags.Add("taken"); // GO always branches

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region JUMPG Scenarios (Absolute Jump)

        private List<ComprehensiveTestScenario> GenerateJumpgScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // JUMPG uses ABSOLUTE addressing
            uint[] addresses = { 0x0004, 0x0100, 0x1000, 0x2000 };

            for (int i = 0; i < addresses.Length; i++)
            {
                scenarios.Add(CreateJumpgScenario(variant, addresses[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateJumpgScenario(InstructionSpec variant, uint targetAddress)
        {
            string assembly = $"jumpg ${targetAddress}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Jumpg_To{targetAddress:X}",
                Category = "Jumpg",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "jumpg",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = targetAddress;
            scenario.ExpectedRegisters["st"] = 0;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("absolute");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region IF=GO (Branch if Equal/Zero) Scenarios

        private List<ComprehensiveTestScenario> GenerateIfEqualGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // Branch TAKEN - ZERO flag is set
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if=go", offset,
                FlagCalculator.ST_ZERO,          // Initial ST: ZERO set
                FlagCalculator.ST_ZERO,          // Expected ST unchanged
                true,                             // Branch taken
                "Taken_ZeroSet"));

            // Branch NOT TAKEN - ZERO flag is NOT set
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if=go", offset,
                0,                                // Initial ST: ZERO not set
                0,                                // Expected ST unchanged
                false,                            // Branch not taken
                "NotTaken_ZeroClear"));

            // Additional: ZERO flag set with other flags
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if=go", offset,
                FlagCalculator.ST_ZERO | FlagCalculator.ST_CARRY,
                FlagCalculator.ST_ZERO | FlagCalculator.ST_CARRY,
                true,
                "Taken_ZeroAndCarry"));

            return scenarios;
        }

        #endregion

        #region IF><GO (Branch if Not Equal) Scenarios

        private List<ComprehensiveTestScenario> GenerateIfNotEqualGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // Branch TAKEN - ZERO flag is NOT set
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if><go", offset,
                0,                                // ZERO not set
                0,
                true,                             // Branch taken
                "Taken_ZeroClear"));

            // Branch NOT TAKEN - ZERO flag is set
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if><go", offset,
                FlagCalculator.ST_ZERO,           // ZERO set
                FlagCalculator.ST_ZERO,
                false,                            // Branch not taken
                "NotTaken_ZeroSet"));

            // Additional: Only SIGN set (not ZERO)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if><go", offset,
                FlagCalculator.ST_SIGN,           // Negative, but not zero
                FlagCalculator.ST_SIGN,
                true,                             // Branch taken
                "Taken_Negative"));

            return scenarios;
        }

        #endregion

        #region IF>GO (Branch if Greater Than) Scenarios

        private List<ComprehensiveTestScenario> GenerateIfGreaterGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // Branch TAKEN - Positive non-zero (neither ZERO nor SIGN set)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>go", offset,
                0,                                // Positive, non-zero
                0,
                true,
                "Taken_Positive"));

            // Branch NOT TAKEN - ZERO flag set
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>go", offset,
                FlagCalculator.ST_ZERO,
                FlagCalculator.ST_ZERO,
                false,
                "NotTaken_Zero"));

            // Branch NOT TAKEN - SIGN flag set (negative)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>go", offset,
                FlagCalculator.ST_SIGN,
                FlagCalculator.ST_SIGN,
                false,
                "NotTaken_Negative"));

            return scenarios;
        }

        #endregion

        #region IF<GO (Branch if Less Than) Scenarios

        private List<ComprehensiveTestScenario> GenerateIfLessGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // Branch TAKEN - SIGN flag set, ZERO not set (negative)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<go", offset,
                FlagCalculator.ST_SIGN,
                FlagCalculator.ST_SIGN,
                true,
                "Taken_Negative"));

            // Branch NOT TAKEN - neither SIGN nor ZERO set (positive)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<go", offset,
                0,
                0,
                false,
                "NotTaken_Positive"));

            // Branch NOT TAKEN - ZERO set
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<go", offset,
                FlagCalculator.ST_ZERO,
                FlagCalculator.ST_ZERO,
                false,
                "NotTaken_Zero"));

            return scenarios;
        }

        #endregion

        #region IF>=GO (Branch if Greater or Equal) Scenarios

        private List<ComprehensiveTestScenario> GenerateIfGreaterEqualGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // Branch TAKEN - Positive (SIGN not set)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>=go", offset,
                0,
                0,
                true,
                "Taken_Positive"));

            // Branch TAKEN - Zero (ZERO set, SIGN not set)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>=go", offset,
                FlagCalculator.ST_ZERO,
                FlagCalculator.ST_ZERO,
                true,
                "Taken_Zero"));

            // Branch NOT TAKEN - Negative (SIGN set)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>=go", offset,
                FlagCalculator.ST_SIGN,
                FlagCalculator.ST_SIGN,
                false,
                "NotTaken_Negative"));

            return scenarios;
        }

        #endregion

        #region IF<=GO (Branch if Less or Equal) Scenarios

        private List<ComprehensiveTestScenario> GenerateIfLessEqualGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // Branch TAKEN - ZERO set
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<=go", offset,
                FlagCalculator.ST_ZERO,
                FlagCalculator.ST_ZERO,
                true,
                "Taken_Zero"));

            // Branch TAKEN - SIGN set (negative)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<=go", offset,
                FlagCalculator.ST_SIGN,
                FlagCalculator.ST_SIGN,
                true,
                "Taken_Negative"));

            // Branch NOT TAKEN - Positive non-zero
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<=go", offset,
                0,
                0,
                false,
                "NotTaken_Positive"));

            return scenarios;
        }

        #endregion

        #region Unsigned Comparison Branches

        private List<ComprehensiveTestScenario> GenerateIfUnsignedGreaterGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // ND-500 CARRY convention: CARRY=1 means NO borrow (A >= B)
            // if>>go: unsigned greater - branch when CARRY=1 AND ZERO=0

            // Branch TAKEN - CARRY set (no borrow = A >= B), ZERO not set (A != B) => A > B
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>>go", offset,
                FlagCalculator.ST_CARRY,
                FlagCalculator.ST_CARRY,
                true,
                "Taken_CarrySet"));

            // Branch NOT TAKEN - CARRY not set (borrow = A < B)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>>go", offset,
                0,
                0,
                false,
                "NotTaken_CarryClear"));

            // Branch NOT TAKEN - ZERO set (A == B, not greater)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>>go", offset,
                FlagCalculator.ST_CARRY | FlagCalculator.ST_ZERO,
                FlagCalculator.ST_CARRY | FlagCalculator.ST_ZERO,
                false,
                "NotTaken_Equal"));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateIfUnsignedGreaterEqualGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // ND-500 CARRY convention: CARRY=1 means NO borrow (A >= B)
            // if>>=go: unsigned greater or equal - branch when CARRY=1

            // Branch TAKEN - CARRY set (no borrow = A >= B)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>>=go", offset,
                FlagCalculator.ST_CARRY,
                FlagCalculator.ST_CARRY,
                true,
                "Taken_CarrySet"));

            // Branch TAKEN - CARRY set, ZERO set (A == B)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>>=go", offset,
                FlagCalculator.ST_CARRY | FlagCalculator.ST_ZERO,
                FlagCalculator.ST_CARRY | FlagCalculator.ST_ZERO,
                true,
                "Taken_Equal"));

            // Branch NOT TAKEN - CARRY not set (borrow = A < B)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if>>=go", offset,
                0,
                0,
                false,
                "NotTaken_CarryClear"));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateIfUnsignedLessGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // ND-500 CARRY convention: CARRY=0 means borrow (A < B)
            // if<<go: unsigned less - branch when CARRY=0

            // Branch TAKEN - CARRY not set (borrow = A < B)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<<go", offset,
                0,
                0,
                true,
                "Taken_CarryClear"));

            // Branch NOT TAKEN - CARRY set (no borrow = A >= B)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<<go", offset,
                FlagCalculator.ST_CARRY,
                FlagCalculator.ST_CARRY,
                false,
                "NotTaken_CarrySet"));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateIfUnsignedLessEqualGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int offset = 4;

            // ND-500 CARRY convention: CARRY=0 means borrow (A < B)
            // if<<=go: unsigned less or equal - branch when CARRY=0 OR ZERO=1

            // Branch TAKEN - CARRY not set (borrow = A < B)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<<=go", offset,
                0,
                0,
                true,
                "Taken_CarryClear"));

            // Branch TAKEN - ZERO set (A == B)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<<=go", offset,
                FlagCalculator.ST_CARRY | FlagCalculator.ST_ZERO,
                FlagCalculator.ST_CARRY | FlagCalculator.ST_ZERO,
                true,
                "Taken_Equal"));

            // Branch NOT TAKEN - CARRY set AND ZERO not set (no borrow, not equal = A > B)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if<<=go", offset,
                FlagCalculator.ST_CARRY,
                FlagCalculator.ST_CARRY,
                false,
                "NotTaken_Greater"));

            return scenarios;
        }

        #endregion

        #region IFSTGO Scenarios (Branch on Status Bits)

        // IFSTGO instruction is 5 bytes
        private const int SIZE_IFSTGO = 5;
        // BT (Branch Trap) bit 18: per ND-500 Reference Manual section 6.5.2: "Branch Trap
        // condition occurs when the next instruction to be executed is other than the one
        // immediately following the last executed instruction". The bit is made new at the end
        // of every instruction and comes on only when the trap is enabled (drawing 5109, sheet 4),
        // so a taken branch leaves it off in the cases here, which enable no trap.

        private List<ComprehensiveTestScenario> GenerateIfstgoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // IFSTGO tests: Branch if status bit is SET
            // Format: IFSTGO <bit_number>, <displacement>
            // The instruction tests a single bit by number (0-29), NOT a mask

            // Bit 5 = ZERO flag (0x20)
            scenarios.Add(CreateIfstgoScenario(variant, 5, FlagCalculator.ST_ZERO, true, "ZeroBit_Taken"));
            scenarios.Add(CreateIfstgoScenario(variant, 5, 0, false, "ZeroBit_NotTaken"));

            // Bit 7 = SIGN flag (0x80)
            scenarios.Add(CreateIfstgoScenario(variant, 7, FlagCalculator.ST_SIGN, true, "SignBit_Taken"));
            scenarios.Add(CreateIfstgoScenario(variant, 7, 0, false, "SignBit_NotTaken"));

            // Bit 6 = CARRY flag (0x40)
            scenarios.Add(CreateIfstgoScenario(variant, 6, FlagCalculator.ST_CARRY, true, "CarryBit_Taken"));
            scenarios.Add(CreateIfstgoScenario(variant, 6, 0, false, "CarryBit_NotTaken"));

            // Bit 9 = OVERFLOW flag (0x200)
            scenarios.Add(CreateIfstgoScenario(variant, 9, FlagCalculator.ST_OVERFLOW, true, "OverflowBit_Taken"));
            scenarios.Add(CreateIfstgoScenario(variant, 9, 0, false, "OverflowBit_NotTaken"));

            // Documented: illegal operand value (IOV). The conditional-jump section
            // states the rule for the status-bit format outright: "<bit No.> has the
            // range 0 to 29 inclusive. Other values for <bit No.> will cause an
            // illegal operand value trap condition."
            //
            // 29 is the last legal value, so 30 is the case that separates a correct
            // ">= 30" check from an off-by-one ">= 31". 31 is generated too, as the
            // last bit that still fits the field.
            scenarios.Add(CreateIfstgoIllegalBitScenario(variant, 30));
            scenarios.Add(CreateIfstgoIllegalBitScenario(variant, 31));

            return scenarios;
        }

        /// <summary>
        /// IFSTGO naming a status bit outside the documented 0..29 range.
        /// </summary>
        /// <remarks>
        /// IOV(16): the manual uses the words "illegal operand value" for this
        /// exact input, which settles it. Compare JUMPG, whose
        /// section says "Illegal operand specifier" and means IOS(34).
        ///
        /// Asserts the condition only. The manual says no jump is performed for the
        /// ST form, but says nothing about the -ST form's behaviour on an illegal
        /// bit number, so the resulting PC is left unasserted.
        /// </remarks>
        private ComprehensiveTestScenario CreateIfstgoIllegalBitScenario(InstructionSpec variant, uint bitNumber)
        {
            int offset = 4;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Ifstgo_documented_IllegalBitNo_{bitNumber}",
                Category = "DocumentedTrap",
                Assembly = $"ifstgo ${bitNumber}, ${offset}",
                DataType = "W",
                Mnemonic = "ifstgo",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedTrap = TrapType.IllegalOperandValue,
                ExpectedTrapBits = 1UL << 16,   // IOV - see remarks
                ValidateNoTrap = false,
                Description = $"IFSTGO bit number {bitNumber} is outside the documented 0..29 range",
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("status");
            scenario.Tags.Add("documented-trap");
            scenario.Tags.Add("illegal_operand_value");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateIfstgoScenario(InstructionSpec variant, uint bitNumber, uint initialST, bool taken, string suffix)
        {
            int offset = 4;
            // PC calculation per ND-500 reference manual:
            // - Branch taken: PC_start + displacement (relative to instruction START)
            // - Branch not taken: PC_start + instruction_size (exporter will adjust)
            uint expectedPC = taken ? DefaultPC + (uint)offset : DefaultPC + SIZE_BRANCH;

            string assembly = $"ifstgo ${bitNumber}, ${offset}";

            // Per ND-500 Reference Manual:
            // - Data status bits: Unaffected (IFSTGO doesn't modify flags)
            // - BT (Branch Trap, bit 18) comes on only when it is enabled, which it is not here
            // So: initialST unchanged, taken or not
            uint expectedST = initialST;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Ifstgo_{suffix}",
                Category = "Ifstgo",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "ifstgo",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedST,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = initialST;
            // Add I1 register to validate preservation
            scenario.InitialRegisters["i1"] = 0xABCDEF00;

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["st"] = expectedST;
            // I1 should be preserved
            scenario.ExpectedRegisters["i1"] = 0xABCDEF00;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("conditional");
            scenario.Tags.Add("status");
            scenario.Tags.Add(taken ? "taken" : "not_taken");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region IF-STGO Scenarios (Stack Condition Branch)

        private List<ComprehensiveTestScenario> GenerateIfStackGoScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // IF-STGO branches based on stack condition
            // Minimal testing since stack setup is complex

            int offset = 4;

            // Basic scenario - branch not taken (default)
            scenarios.Add(CreateConditionalBranchScenario(
                variant, "if-stgo", offset,
                0,
                0,
                false,
                "Default_NotTaken"));

            return scenarios;
        }

        #endregion

        #region Key-based Branch Scenarios (Obsolete)

        private List<ComprehensiveTestScenario> GenerateKeyBranchScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // IFKGO and IF-KGO are obsolete key-based branches
            // Minimal testing - just verify PC advancement when not taken
            int offset = 4;

            // For NotTaken test:
            // - "ifkgo" (IF K GO): branches when K=1, so NotTaken needs K=0 (ST=0)
            // - "if-kgo" (IF -K GO): branches when K=0, so NotTaken needs K=1 (ST=0x100)
            uint initialST = mnemonic == "if-kgo" ? FlagCalculator.ST_K : 0;

            scenarios.Add(CreateConditionalBranchScenario(
                variant, mnemonic, offset,
                initialST,
                initialST,
                false,
                "KeyBranch_NotTaken"));

            return scenarios;
        }

        #endregion

        #region LOOPI Scenarios (Loop with Increment)

        // LOOPI - Loop with increment
        // Format: t LOOPI <index/rw/t>,<limit/r/t>,<<displacement>>
        // Operation: index+1 -> index; if index > limit then exit else branch
        private List<ComprehensiveTestScenario> GenerateLoopIScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int displacement = -10; // Negative displacement (branch back)

            // Check for float/double data types
            if (dataType.Equals("F", System.StringComparison.OrdinalIgnoreCase) ||
                dataType.Equals("D", System.StringComparison.OrdinalIgnoreCase))
            {
                return GenerateFloatLoopIScenarios(variant, dataType, displacement);
            }

            // Index = 0, limit = 10, after incr index=1 <= limit, branch taken
            scenarios.Add(CreateLoopIScenario(variant, dataType, 0, 10, 1, displacement, true, "Index0_Limit10_Taken"));

            // Index = 9, limit = 10, after incr index=10 <= limit, branch taken
            scenarios.Add(CreateLoopIScenario(variant, dataType, 9, 10, 10, displacement, true, "Index9_Limit10_Taken"));

            // Index = 10, limit = 10, after incr index=11 > limit, exit loop
            scenarios.Add(CreateLoopIScenario(variant, dataType, 10, 10, 11, displacement, false, "Index10_Limit10_Exit"));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateFloatLoopIScenarios(InstructionSpec variant, string dataType, int displacement)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            bool isDouble = dataType.Equals("D", System.StringComparison.OrdinalIgnoreCase);

            // Float LOOPI: increment by 1.0, compare <= limit
            // Index = 0.0, limit = 5.0, after incr index=1.0 <= 5.0, branch taken
            scenarios.Add(CreateFloatLoopIScenario(variant, dataType, 0.0, 5.0, 1.0, displacement, true, "Float_Index0_Limit5_Taken"));

            // Index = 4.0, limit = 5.0, after incr index=5.0 <= 5.0, branch taken
            scenarios.Add(CreateFloatLoopIScenario(variant, dataType, 4.0, 5.0, 5.0, displacement, true, "Float_Index4_Limit5_Taken"));

            // Index = 5.0, limit = 5.0, after incr index=6.0 > 5.0, exit loop
            scenarios.Add(CreateFloatLoopIScenario(variant, dataType, 5.0, 5.0, 6.0, displacement, false, "Float_Index5_Limit5_Exit"));

            // Negative float test
            scenarios.Add(CreateFloatLoopIScenario(variant, dataType, -3.0, 0.0, -2.0, displacement, true, "Float_IndexNeg3_Limit0_Taken"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateFloatLoopIScenario(InstructionSpec variant, string dataType,
            double initialIndex, double limit, double expectedIndex, int displacement, bool taken, string suffix)
        {
            string prefix = dataType.ToUpperInvariant();
            bool isDouble = prefix == "D";
            uint expectedPC = taken ? DefaultPC + (uint)displacement : DefaultPC + SIZE_BRANCH;

            // Use A1 register for float index
            string assembly = $"{prefix} LOOPI A1,${(int)limit},${displacement}";

            // Calculate expected flags based on float value
            uint expectedST = 0;
            // BT (bit 18) comes on only when it is enabled, which it is not here
            // Z flag if result is zero (including -0.0)
            if (System.Math.Abs(expectedIndex) < 1e-10)
                expectedST |= FlagCalculator.ST_ZERO;
            // S flag if result is negative
            if (expectedIndex < 0)
                expectedST |= FlagCalculator.ST_SIGN;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Loopi_{suffix}",
                Category = "Loopi",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "loopi",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedST,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // Set initial A1 (and E1 for double) with ND-500 NATIVE bias-256 float bits.
            // The LOOP float path now reads/writes the index as native (nd500_read/
            // write_operand_from_ieee_float convert native<->IEEE).
            // Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
            if (isDouble)
            {
                ulong bits = ND500Double.FromDoubleNative(initialIndex, out _, out _).Bits;
                // A1 is the HIGH half of D1, E1 the low - see Registers.cs.
                scenario.InitialRegisters["a1"] = (uint)((bits >> 32) & 0xFFFFFFFF);
                scenario.InitialRegisters["e1"] = (uint)(bits & 0xFFFFFFFF);

                ulong expectedBits = ND500Double.FromDoubleNative(expectedIndex, out _, out _).Bits;
                // A1 is the HIGH half of D1, E1 the low - see Registers.cs.
                scenario.ExpectedRegisters["a1"] = (uint)((expectedBits >> 32) & 0xFFFFFFFF);
                scenario.ExpectedRegisters["e1"] = (uint)(expectedBits & 0xFFFFFFFF);
            }
            else
            {
                uint bits = ND500Float.FromDoubleNative(initialIndex, out _, out _).Bits;
                scenario.InitialRegisters["a1"] = bits;

                uint expectedBits = ND500Float.FromDoubleNative(expectedIndex, out _, out _).Bits;
                scenario.ExpectedRegisters["a1"] = expectedBits;
            }

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["st"] = expectedST;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("loop");
            scenario.Tags.Add("float");
            scenario.Tags.Add(taken ? "taken" : "not_taken");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateLoopIScenario(InstructionSpec variant, string dataType,
            uint initialIndex, uint limit, uint expectedIndex, int displacement, bool taken, string suffix)
        {
            string prefix = dataType.ToUpperInvariant();
            // PC calculation per ND-500 reference manual:
            // - Branch taken: PC_start + displacement (relative to instruction START)
            // - Branch not taken: PC_start + instruction_size (advance past instruction)
            uint expectedPC = taken
                ? DefaultPC + (uint)displacement
                : DefaultPC + SIZE_BRANCH;

            // Format: t LOOPI <index>,<limit>,<displacement>
            string assembly = $"{prefix} LOOPI I1,${limit},${displacement}";

            // Z and S come from the MODIFIED index. The manual Sec 13.6 prose
            // "Data status bits: Unaffected" is wrong: the microcode LOOPDB
            // @000615 / LOOPDH @000621 run ST,SAVA on it, so Z = (index == 0 at
            // the datatype width) and S = its sign bit at that width. Both CPUs
            // implement this - see the adjudication note in RetroCore's own
            // Loopd.cs [LOOPD Z/S flags 2026-07-27] and nd500x's Loopd.c - and
            // these expectations were the last place following the prose.
            // BT is still not set here: it traps only on a target protection
            // violation, which these scenarios do not produce.
            uint expectedST = FlagCalculator.ForResult(expectedIndex, dataType);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Loopi_{suffix}",
                Category = "Loopi",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "loopi",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedST,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialIndex;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["i1"] = expectedIndex;
            scenario.ExpectedRegisters["st"] = expectedST;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("loop");
            scenario.Tags.Add(taken ? "taken" : "not_taken");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region LOOPD Scenarios (Loop with Decrement)

        // LOOPD - Loop with decrement
        // Format: t LOOPD <index/rw/t>,<limit/r/t>,<<displacement>>
        // Operation: index-1 -> index; if index < limit then exit else branch
        private List<ComprehensiveTestScenario> GenerateLoopDScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int displacement = -10;

            // Check for float/double data types
            if (dataType.Equals("F", System.StringComparison.OrdinalIgnoreCase) ||
                dataType.Equals("D", System.StringComparison.OrdinalIgnoreCase))
            {
                return GenerateFloatLoopDScenarios(variant, dataType, displacement);
            }

            // Index = 10, limit = 0, after decr index=9 >= limit, branch taken
            scenarios.Add(CreateLoopDScenario(variant, dataType, 10, 0, 9, displacement, true, "Index10_Limit0_Taken"));

            // Index = 1, limit = 0, after decr index=0 >= limit, branch taken
            scenarios.Add(CreateLoopDScenario(variant, dataType, 1, 0, 0, displacement, true, "Index1_Limit0_Taken"));

            // Index = 0, limit = 0, after decr index = -1 < limit, exit loop.
            //
            // The expected register value is WIDTH-DEPENDENT, not always 0xFFFFFFFF.
            // ND-05.009.4 line 2718: "When using the integer registers for BIt, BYte and
            // Halfword, the unused upper part of the register is always ZERO-FILLED rather
            // than sign-extended when data is loaded to the register." Corroborated at
            // line 4183 (load), 4680 (INV) and 4758 (ABS), all "the rest of the register
            // is cleared", and by the ND-5800-B30 microcode
            // (ND/5000/Decode/MICRO-5800-B30.LIST), whose LOOPD write-back path
            // contains no sign-extension micro-operation.
            //
            // So BY LOOPD 0 -> -1 leaves I1 = 0x000000FF and H LOOPD leaves I1 = 0x0000FFFF.
            // Hardcoding 0xFFFFFFFF asserted sign-extension and made nd500x fail two
            // otherwise-correct cases (Test 16429 BY, Test 16432 H).
            uint expectedAfterDecrement = dataType.ToUpperInvariant() switch
            {
                "BY" => 0x000000FFu,
                "H"  => 0x0000FFFFu,
                _    => 0xFFFFFFFFu,   // W
            };
            scenarios.Add(CreateLoopDScenario(variant, dataType, 0, 0, expectedAfterDecrement, displacement, false, "Index0_Limit0_Exit"));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateFloatLoopDScenarios(InstructionSpec variant, string dataType, int displacement)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Float LOOPD: decrement by 1.0, compare >= limit
            // Index = 5.0, limit = 0.0, after decr index=4.0 >= 0.0, branch taken
            scenarios.Add(CreateFloatLoopDScenario(variant, dataType, 5.0, 0.0, 4.0, displacement, true, "Float_Index5_Limit0_Taken"));

            // Index = 1.0, limit = 0.0, after decr index=0.0 >= 0.0, branch taken
            scenarios.Add(CreateFloatLoopDScenario(variant, dataType, 1.0, 0.0, 0.0, displacement, true, "Float_Index1_Limit0_Taken"));

            // Index = 0.0, limit = 0.0, after decr index=-1.0 < 0.0, exit loop
            scenarios.Add(CreateFloatLoopDScenario(variant, dataType, 0.0, 0.0, -1.0, displacement, false, "Float_Index0_Limit0_Exit"));

            // Positive limit test
            scenarios.Add(CreateFloatLoopDScenario(variant, dataType, 3.0, 2.0, 2.0, displacement, true, "Float_Index3_Limit2_Taken"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateFloatLoopDScenario(InstructionSpec variant, string dataType,
            double initialIndex, double limit, double expectedIndex, int displacement, bool taken, string suffix)
        {
            string prefix = dataType.ToUpperInvariant();
            bool isDouble = prefix == "D";
            uint expectedPC = taken ? DefaultPC + (uint)displacement : DefaultPC + SIZE_BRANCH;

            // Use A1 register for float index
            string assembly = $"{prefix} LOOPD A1,${(int)limit},${displacement}";

            // Calculate expected flags based on float value
            uint expectedST = 0;
            // BT (bit 18) comes on only when it is enabled, which it is not here
            // Z flag if result is zero (including -0.0)
            if (System.Math.Abs(expectedIndex) < 1e-10)
                expectedST |= FlagCalculator.ST_ZERO;
            // S flag if result is negative
            if (expectedIndex < 0)
                expectedST |= FlagCalculator.ST_SIGN;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Loopd_{suffix}",
                Category = "Loopd",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "loopd",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedST,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // Set initial A1 (and E1 for double) with ND-500 NATIVE bias-256 float bits.
            // The LOOP float path now reads/writes the index as native (nd500_read/
            // write_operand_from_ieee_float convert native<->IEEE).
            // Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
            if (isDouble)
            {
                ulong bits = ND500Double.FromDoubleNative(initialIndex, out _, out _).Bits;
                // A1 is the HIGH half of D1, E1 the low - see Registers.cs.
                scenario.InitialRegisters["a1"] = (uint)((bits >> 32) & 0xFFFFFFFF);
                scenario.InitialRegisters["e1"] = (uint)(bits & 0xFFFFFFFF);

                ulong expectedBits = ND500Double.FromDoubleNative(expectedIndex, out _, out _).Bits;
                // A1 is the HIGH half of D1, E1 the low - see Registers.cs.
                scenario.ExpectedRegisters["a1"] = (uint)((expectedBits >> 32) & 0xFFFFFFFF);
                scenario.ExpectedRegisters["e1"] = (uint)(expectedBits & 0xFFFFFFFF);
            }
            else
            {
                uint bits = ND500Float.FromDoubleNative(initialIndex, out _, out _).Bits;
                scenario.InitialRegisters["a1"] = bits;

                uint expectedBits = ND500Float.FromDoubleNative(expectedIndex, out _, out _).Bits;
                scenario.ExpectedRegisters["a1"] = expectedBits;
            }

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["st"] = expectedST;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("loop");
            scenario.Tags.Add("float");
            scenario.Tags.Add(taken ? "taken" : "not_taken");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateLoopDScenario(InstructionSpec variant, string dataType,
            uint initialIndex, uint limit, uint expectedIndex, int displacement, bool taken, string suffix)
        {
            string prefix = dataType.ToUpperInvariant();
            // PC calculation per ND-500 reference manual:
            // - Branch taken: PC_start + displacement (relative to instruction START)
            // - Branch not taken: PC_start + instruction_size (advance past instruction)
            uint expectedPC = taken
                ? DefaultPC + (uint)displacement
                : DefaultPC + SIZE_BRANCH;

            // Format: t LOOPD <index>,<limit>,<displacement>
            string assembly = $"{prefix} LOOPD I1,${limit},${displacement}";

            // Z and S come from the MODIFIED index. The manual Sec 13.6 prose
            // "Data status bits: Unaffected" is wrong: the microcode LOOPDB
            // @000615 / LOOPDH @000621 run ST,SAVA on it, so Z = (index == 0 at
            // the datatype width) and S = its sign bit at that width. Both CPUs
            // implement this - see the adjudication note in RetroCore's own
            // Loopd.cs [LOOPD Z/S flags 2026-07-27] and nd500x's Loopd.c - and
            // these expectations were the last place following the prose.
            // BT is still not set here: it traps only on a target protection
            // violation, which these scenarios do not produce.
            uint expectedST = FlagCalculator.ForResult(expectedIndex, dataType);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Loopd_{suffix}",
                Category = "Loopd",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "loopd",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedST,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialIndex;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["i1"] = expectedIndex;
            scenario.ExpectedRegisters["st"] = expectedST;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("loop");
            scenario.Tags.Add(taken ? "taken" : "not_taken");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region LOOP Scenarios (Generic Loop)

        // LOOP - General loop with custom step
        // Format: LOOP <index/rw/t>,<step/r/t>,<limit/r/t>,<displacement>
        // Operation: index+step -> index; if sign(index-limit) == sign(step) then exit else branch
        private List<ComprehensiveTestScenario> GenerateLoopScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int displacement = -10;

            // Check for float/double data types
            if (dataType.Equals("F", System.StringComparison.OrdinalIgnoreCase) ||
                dataType.Equals("D", System.StringComparison.OrdinalIgnoreCase))
            {
                return GenerateFloatLoopScenarios(variant, dataType, displacement);
            }

            // Index = 0, step = 1, limit = 10, after: index=1, not past limit, branch taken
            scenarios.Add(CreateGenericLoopScenario(variant, dataType, 0, 1, 10, 1, displacement, true, "Step1_Index0_Taken"));

            // Index = 10, step = 1, limit = 10, after: index=11 > limit, exit loop
            scenarios.Add(CreateGenericLoopScenario(variant, dataType, 10, 1, 10, 11, displacement, false, "Step1_Index10_Exit"));

            // Index = 10, step = -1, limit = 0, after: index=9 >= limit, branch taken
            // Note: step=-1 means 0xFFFFFFFF for word
            scenarios.Add(CreateGenericLoopScenario(variant, dataType, 10, 0xFFFFFFFF, 0, 9, displacement, true, "StepNeg1_Index10_Taken"));

            // NEGATIVE: step == 0 -> Illegal Operand Value (IOV) trap (manual 13.6).
            // Without the guard this is an infinite loop. Index is not modified.
            scenarios.Add(CreateLoopStepZeroTrapScenario(variant, dataType, displacement));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateFloatLoopScenarios(InstructionSpec variant, string dataType, int displacement)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Float LOOP: add step, compare <= limit
            // Index = 0.0, step = 2.0, limit = 10.0, after: index=2.0 <= 10.0, branch taken
            scenarios.Add(CreateFloatLoopScenario(variant, dataType, 0.0, 2.0, 10.0, 2.0, displacement, true, "Float_Step2_Index0_Taken"));

            // Index = 8.0, step = 2.0, limit = 10.0, after: index=10.0 <= 10.0, branch taken
            scenarios.Add(CreateFloatLoopScenario(variant, dataType, 8.0, 2.0, 10.0, 10.0, displacement, true, "Float_Step2_Index8_Taken"));

            // Index = 10.0, step = 2.0, limit = 10.0, after: index=12.0 > 10.0, exit loop
            scenarios.Add(CreateFloatLoopScenario(variant, dataType, 10.0, 2.0, 10.0, 12.0, displacement, false, "Float_Step2_Index10_Exit"));

            // Negative step: countdown
            scenarios.Add(CreateFloatLoopScenario(variant, dataType, 5.0, -1.0, 0.0, 4.0, displacement, true, "Float_StepNeg1_Index5_Taken"));

            // Note: Fractional step tests (e.g., step=0.5) are not possible with constant operands
            // because the assembly syntax $X only supports integers. The C emulator correctly
            // converts integer constants to floats, so $0 becomes 0.0, not 0.5.
            // Fractional step testing would require putting float values in memory.

            return scenarios;
        }

        private ComprehensiveTestScenario CreateFloatLoopScenario(InstructionSpec variant, string dataType,
            double initialIndex, double step, double limit, double expectedIndex, int displacement, bool taken, string suffix)
        {
            string prefix = dataType.ToUpperInvariant();
            bool isDouble = prefix == "D";
            uint expectedPC = taken ? DefaultPC + (uint)displacement : DefaultPC + SIZE_BRANCH;

            // Use A1 register for float index
            // Format: t LOOP <index>,<step>,<limit>,<displacement>
            string assembly = $"{prefix} LOOP A1,${(int)step},${(int)limit},${displacement}";

            // LOOP does not modify flags
            uint expectedST = 0;

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Loop_{suffix}",
                Category = "Loop",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "loop",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedST,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // Set initial A1 (and E1 for double) with ND-500 NATIVE bias-256 float bits.
            // The LOOP float path now reads/writes the index as native (nd500_read/
            // write_operand_from_ieee_float convert native<->IEEE).
            // Reference: ND-500 Reference Manual sections 2.5.1.4 / 2.5.3.6.
            if (isDouble)
            {
                ulong bits = ND500Double.FromDoubleNative(initialIndex, out _, out _).Bits;
                // A1 is the HIGH half of D1, E1 the low - see Registers.cs.
                scenario.InitialRegisters["a1"] = (uint)((bits >> 32) & 0xFFFFFFFF);
                scenario.InitialRegisters["e1"] = (uint)(bits & 0xFFFFFFFF);

                ulong expectedBits = ND500Double.FromDoubleNative(expectedIndex, out _, out _).Bits;
                // A1 is the HIGH half of D1, E1 the low - see Registers.cs.
                scenario.ExpectedRegisters["a1"] = (uint)((expectedBits >> 32) & 0xFFFFFFFF);
                scenario.ExpectedRegisters["e1"] = (uint)(expectedBits & 0xFFFFFFFF);
            }
            else
            {
                uint bits = ND500Float.FromDoubleNative(initialIndex, out _, out _).Bits;
                scenario.InitialRegisters["a1"] = bits;

                uint expectedBits = ND500Float.FromDoubleNative(expectedIndex, out _, out _).Bits;
                scenario.ExpectedRegisters["a1"] = expectedBits;
            }

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["st"] = expectedST;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("loop");
            scenario.Tags.Add("float");
            scenario.Tags.Add(taken ? "taken" : "not_taken");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateLoopStepZeroTrapScenario(InstructionSpec variant, string dataType, int displacement)
        {
            string prefix = dataType.ToUpperInvariant();
            // step operand is 0 -> IOV trap; index/limit/displacement values are irrelevant.
            string assembly = $"{prefix} LOOP I1,$0,$10,${displacement}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Loop_{dataType}_StepZero_IOV",
                Category = "Loop",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "loop",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.IllegalOperandValue,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = 5;
            scenario.InitialRegisters["st"] = 0;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("loop");
            scenario.Tags.Add("negative");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateGenericLoopScenario(InstructionSpec variant, string dataType,
            uint initialIndex, uint step, uint limit, uint expectedIndex, int displacement, bool taken, string suffix)
        {
            string prefix = dataType.ToUpperInvariant();
            // PC calculation per ND-500 reference manual:
            // - Branch taken: PC_start + displacement (relative to instruction START)
            // - Branch not taken: PC_start + instruction_size (advance past instruction)
            uint expectedPC = taken
                ? DefaultPC + (uint)displacement
                : DefaultPC + SIZE_BRANCH;

            // Format: t LOOP <index>,<step>,<limit>,<displacement>
            string assembly = $"{prefix} LOOP I1,${step},${limit},${displacement}";

            // Z and S come from the MODIFIED index. The manual Sec 13.6 prose
            // "Data status bits: Unaffected" is wrong: the microcode LOOPDB
            // @000615 / LOOPDH @000621 run ST,SAVA on it, so Z = (index == 0 at
            // the datatype width) and S = its sign bit at that width. Both CPUs
            // implement this - see the adjudication note in RetroCore's own
            // Loopd.cs [LOOPD Z/S flags 2026-07-27] and nd500x's Loopd.c - and
            // these expectations were the last place following the prose.
            // BT is still not set here: it traps only on a target protection
            // violation, which these scenarios do not produce.
            uint expectedST = FlagCalculator.ForResult(expectedIndex, dataType);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Loop_{suffix}",
                Category = "Loop",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "loop",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedST,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialIndex;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["i1"] = expectedIndex;
            scenario.ExpectedRegisters["st"] = expectedST;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("loop");
            scenario.Tags.Add(taken ? "taken" : "not_taken");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region JUMPS Scenarios (Jump to Supervisor)

        private List<ComprehensiveTestScenario> GenerateJumpsScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // JUMPS: Call supervisor - saves P and B, jumps to address, returns CPU number in W1
            // Format: JUMPS <address/r/W>
            uint[] addresses = { 0x1000, 0x2000, 0x4000 };

            for (int i = 0; i < addresses.Length; i++)
            {
                scenarios.Add(CreateJumpsScenario(variant, addresses[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateJumpsScenario(InstructionSpec variant, uint targetAddress)
        {
            string assembly = $"jumps ${targetAddress}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Jumps_To{targetAddress:X}",
                Category = "Jumps",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "jumps",
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;
            scenario.InitialRegisters["b"] = 0x8000; // Stack frame pointer

            scenario.ExpectedRegisters["pc"] = targetAddress;
            scenario.ExpectedRegisters["st"] = 0;
            // W1 returns CPU number (typically 0 for single CPU)
            scenario.ExpectedRegisters["i1"] = 0;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("absolute");  // JUMPS is an absolute jump like JUMPG
            scenario.Tags.Add("supervisor");
            scenario.Tags.Add("jumps");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Helper Methods

        private ComprehensiveTestScenario CreateConditionalBranchScenario(
            InstructionSpec variant,
            string mnemonic,
            int offset,
            uint initialST,
            uint expectedST,
            bool taken,
            string suffix)
        {
            // PC calculation per ND-500 reference manual:
            // - Branch taken: PC_start + displacement (relative to instruction START)
            // - Branch not taken: PC_start + instruction_size (advance past instruction)
            // Note: The instruction size is determined at runtime by the exporter based on assembled code
            uint expectedPC = taken
                ? DefaultPC + (uint)offset
                : DefaultPC + SIZE_BRANCH;

            string assembly = $"{mnemonic} ${offset}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic.Replace("=", "Eq").Replace("><", "Ne").Replace(">=", "Ge").Replace("<=", "Le").Replace(">", "Gt").Replace("<", "Lt")}_{suffix}",
                Category = mnemonic,
                Assembly = assembly,
                DataType = "W",
                Mnemonic = mnemonic,
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = expectedST,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = initialST;
            // Add I1 register to validate preservation (shows state was checked)
            scenario.InitialRegisters["i1"] = 0x12345678;

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["st"] = expectedST;
            // I1 should be preserved (branches don't modify general registers)
            scenario.ExpectedRegisters["i1"] = 0x12345678;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("conditional");
            scenario.Tags.Add(taken ? "taken" : "not_taken");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateLoopScenario(
            InstructionSpec variant,
            string mnemonic,
            uint initialCounter,
            uint expectedCounter,
            int offset,
            bool taken,
            string suffix)
        {
            // PC calculation per ND-500 reference manual:
            // - Branch taken: PC_start + displacement (relative to instruction START)
            // - Branch not taken: PC_start + instruction_size (advance past instruction)
            uint expectedPC = taken
                ? DefaultPC + (uint)offset
                : DefaultPC + SIZE_BRANCH;

            // Calculate flags based on expected counter value
            uint flags = 0;
            if (expectedCounter == 0)
                flags |= FlagCalculator.ST_ZERO;
            if ((expectedCounter & 0x80000000) != 0)
                flags |= FlagCalculator.ST_SIGN;

            string assembly = $"{mnemonic} ${offset}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{suffix}",
                Category = mnemonic,
                Assembly = assembly,
                DataType = "W",
                Mnemonic = mnemonic,
                InstructionClass = "BRANCH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialCounter;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = expectedPC;
            scenario.ExpectedRegisters["i1"] = expectedCounter;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("branch");
            scenario.Tags.Add("loop");
            scenario.Tags.Add(taken ? "taken" : "not_taken");

            scenario.GenerateId();
            return scenario;
        }

        #endregion
    }
}
