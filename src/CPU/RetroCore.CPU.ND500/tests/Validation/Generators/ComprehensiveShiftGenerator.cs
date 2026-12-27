//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for SHIFT instruction class
    /// SHL = Logical shift left
    /// SHR = Rotational shift right (circular, bits wrap around)
    /// SHA = Arithmetic shift (preserves sign on right shift)
    /// </summary>
    public class ComprehensiveShiftGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "SHIFT";

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "shl":
                    scenarios.AddRange(GenerateShlScenarios(variant, dataType));
                    break;
                case "shr":
                    scenarios.AddRange(GenerateShrScenarios(variant, dataType));
                    break;
                case "sha":
                    scenarios.AddRange(GenerateShaScenarios(variant, dataType));
                    break;
                // pshift, pshiftr: owned by ComprehensiveBcdGenerator, registered for SHIFT too.
            }

            return scenarios;
        }

        private int GetBitWidth(string dataType)
        {
            switch (dataType.ToUpperInvariant())
            {
                case "BY": return 8;
                case "H": return 16;
                case "W": return 32;
                default: return 32;
            }
        }

        #region SHL Scenarios (Logical Shift Left)

        private List<ComprehensiveTestScenario> GenerateShlScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);
            int bitWidth = GetBitWidth(dataType);

            // Various shift counts
            int[] shiftCounts = { 0, 1, 4, 7, 8, 15, 16, 31 };

            for (int i = 0; i < edgeCases.Length && i < 4; i++)
            {
                for (int s = 0; s < shiftCounts.Length; s++)
                {
                    if (shiftCounts[s] < bitWidth)
                    {
                        scenarios.Add(CreateShlScenario(variant, dataType, edgeCases[i], shiftCounts[s]));
                    }
                }
            }

            // Specific patterns
            scenarios.Add(CreateShlScenario(variant, dataType, 1, 0));  // No shift
            scenarios.Add(CreateShlScenario(variant, dataType, 1, 1));  // 1 << 1 = 2
            scenarios.Add(CreateShlScenario(variant, dataType, 0x80, 1)); // Overflow test

            return scenarios;
        }

        private ComprehensiveTestScenario CreateShlScenario(InstructionSpec variant, string dataType, uint value, int shiftCount)
        {
            string prefix = dataType.ToUpperInvariant();
            int bitWidth = GetBitWidth(dataType);

            // SHL is logical shift - bits shifted out are lost
            uint result = EdgeCaseValues.MaskToSize(value << shiftCount, dataType);
            uint flags = FlagCalculator.ForResult(result, dataType);

            string assembly = $"{prefix} SHL I1,${shiftCount}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Shl_{value:X}_{shiftCount}",
                Category = "Shl",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "shl",
                InstructionClass = "SHIFT",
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
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("shift");
            scenario.Tags.Add("shl");
            scenario.Tags.Add("logical");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SHR Scenarios (Rotational Shift Right - Circular)

        private List<ComprehensiveTestScenario> GenerateShrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);
            int bitWidth = GetBitWidth(dataType);

            int[] shiftCounts = { 0, 1, 4, 7, 8, 15, 16, 31 };

            for (int i = 0; i < edgeCases.Length && i < 4; i++)
            {
                for (int s = 0; s < shiftCounts.Length; s++)
                {
                    if (shiftCounts[s] < bitWidth)
                    {
                        scenarios.Add(CreateShrScenario(variant, dataType, edgeCases[i], shiftCounts[s]));
                    }
                }
            }

            // Specific rotational tests (only if shift count is valid for data type)
            if (bitWidth > 31)
            {
                scenarios.Add(CreateShrScenario(variant, dataType, 0x80000000, 31)); // High bit to low (W only)
            }
            scenarios.Add(CreateShrScenario(variant, dataType, 1, 1));            // Low bit wraps to high
            scenarios.Add(CreateShrScenario(variant, dataType, 0xFF, 4));         // Multiple bits wrap

            return scenarios;
        }

        private ComprehensiveTestScenario CreateShrScenario(InstructionSpec variant, string dataType, uint value, int shiftCount)
        {
            string prefix = dataType.ToUpperInvariant();
            int bitWidth = GetBitWidth(dataType);
            uint mask = EdgeCaseValues.GetMaxUnsigned(dataType);

            // SHR is ROTATIONAL - bits wrap around. Per microcode/manual: POSITIVE
            // count rotates LEFT, negative rotates RIGHT (was reversed here before).
            value = EdgeCaseValues.MaskToSize(value, dataType);
            int effectiveShift = shiftCount % bitWidth;

            uint result;
            if (effectiveShift == 0)
            {
                result = value;
            }
            else if (effectiveShift > 0)
            {
                // Rotate left: (value << n) | (value >> (width - n))
                uint leftPart = value << effectiveShift;
                uint rightPart = value >> (bitWidth - effectiveShift);
                result = EdgeCaseValues.MaskToSize(leftPart | rightPart, dataType);
            }
            else
            {
                // Negative count -> rotate right by |n|
                int n = -effectiveShift;
                uint rightPart = value >> n;
                uint leftPart = value << (bitWidth - n);
                result = EdgeCaseValues.MaskToSize(rightPart | leftPart, dataType);
            }

            uint flags = FlagCalculator.ForResult(result, dataType);

            string assembly = $"{prefix} SHR I1,${shiftCount}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Shr_{value:X}_{shiftCount}",
                Category = "Shr",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "shr",
                InstructionClass = "SHIFT",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = EdgeCaseValues.MaskToSize(value, dataType);
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("shift");
            scenario.Tags.Add("shr");
            scenario.Tags.Add("rotational");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SHA Scenarios (Arithmetic Shift)

        private List<ComprehensiveTestScenario> GenerateShaScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);
            int bitWidth = GetBitWidth(dataType);

            int[] shiftCounts = { 0, 1, 4, 7, 8, 15, 16, 31 };

            for (int i = 0; i < edgeCases.Length && i < 4; i++)
            {
                for (int s = 0; s < shiftCounts.Length; s++)
                {
                    if (shiftCounts[s] < bitWidth)
                    {
                        // Positive shift counts = right shift (preserve sign)
                        scenarios.Add(CreateShaScenario(variant, dataType, edgeCases[i], shiftCounts[s]));
                    }
                }
            }

            // Sign extension tests
            scenarios.Add(CreateShaScenario(variant, dataType, 0x80000000, 1)); // Negative value
            scenarios.Add(CreateShaScenario(variant, dataType, 0x7FFFFFFF, 1)); // Max positive

            return scenarios;
        }

        private ComprehensiveTestScenario CreateShaScenario(InstructionSpec variant, string dataType, uint value, int shiftCount)
        {
            string prefix = dataType.ToUpperInvariant();
            int bitWidth = GetBitWidth(dataType);

            // SHA is arithmetic shift:
            // - Positive shift count: shift LEFT (same as logical shift left)
            // - Negative shift count: shift RIGHT with sign extension
            value = EdgeCaseValues.MaskToSize(value, dataType);

            uint result;
            if (shiftCount >= 0)
            {
                // Positive count = LEFT shift
                result = EdgeCaseValues.MaskToSize(value << shiftCount, dataType);
            }
            else
            {
                // Negative count = RIGHT shift with sign extension
                int absShift = -shiftCount;
                switch (dataType.ToUpperInvariant())
                {
                    case "BY":
                        {
                            sbyte signedValue = (sbyte)(value & 0xFF);
                            result = (uint)(byte)(signedValue >> absShift);
                            break;
                        }
                    case "H":
                        {
                            short signedValue = (short)(value & 0xFFFF);
                            result = (uint)(ushort)(signedValue >> absShift);
                            break;
                        }
                    case "W":
                    default:
                        {
                            int signedValue = (int)(value & 0xFFFFFFFF);
                            result = (uint)(signedValue >> absShift);
                            break;
                        }
                }
            }

            uint flags = FlagCalculator.ForResult(result, dataType);

            string assembly = $"{prefix} SHA I1,${shiftCount}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sha_{value:X}_{shiftCount}",
                Category = "Sha",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "sha",
                InstructionClass = "SHIFT",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = EdgeCaseValues.MaskToSize(value, dataType);
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + 2;
            scenario.ExpectedRegisters["i1"] = result;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("shift");
            scenario.Tags.Add("sha");
            scenario.Tags.Add("arithmetic");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

    }
}
