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
    /// Comprehensive test generator for MOVE instruction class
    ///
    /// MOVE instructions include:
    /// - := (Assign To) - Load constant/register to destination
    /// - =: (Assign From) - Store value to memory (including F1=:, D1=: for float/double)
    /// - b:=, r:= - Assign base/record register
    /// - b=:, r=: - Store to base/record register
    /// - move - Move data between operands
    /// - swap - Swap two operands
    /// - clr - Clear register/memory
    /// - stz - Store zero
    /// - bmove - Block move
    /// - clrk - Clear with key
    /// - Special register ops: l:=, hl:=, ll:=, st1:=, ote1:=, ote2:=, tos:=, tha:=
    /// - Special register gets: l=:, hl=:, ll=:, st1=:, ote1=:, ote2=:, mte1=:, mte2=:
    /// </summary>
    public class ComprehensiveMoveGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "MOVE";

        // Float/double mnemonics that need special handling
        private static readonly HashSet<string> FloatMnemonics = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "=:"  // AssignFrom supports F1=:, D1=: for storing float/double registers
        };

        // Instruction sizes
        private const int SIZE_SMALL_CONST = 2;  // Constant 0-63
        private const int SIZE_CD_CONST = 3;     // Constant 64-255 (CD prefix)
        private const int SIZE_CE_CONST = 4;     // Constant 256-65535 (CE prefix)
        private const int SIZE_CF_CONST = 6;     // Constant 65536+ (CF prefix)
        private const int SIZE_REGISTER = 2;     // Register operand

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                // Assignment operators
                case ":=":
                    scenarios.AddRange(GenerateAssignToScenarios(variant, dataType));
                    break;
                case "=:":
                    scenarios.AddRange(GenerateAssignFromScenarios(variant, dataType));
                    break;
                case "b:=":
                case "r:=":
                    scenarios.AddRange(GenerateSpecialAssignScenarios(variant, dataType, mnemonic));
                    break;
                case "b=:":
                case "r=:":
                    scenarios.AddRange(GenerateSpecialStoreScenarios(variant, dataType, mnemonic));
                    break;

                // Move operations
                case "move":
                    scenarios.AddRange(GenerateMoveScenarios(variant, dataType));
                    break;
                case "swap":
                    scenarios.AddRange(GenerateSwapScenarios(variant, dataType));
                    break;
                case "bmove":
                    scenarios.AddRange(GenerateBmoveScenarios(variant, dataType));
                    break;

                // Clear operations
                case "clr":
                    scenarios.AddRange(GenerateClrScenarios(variant, dataType));
                    break;
                case "stz":
                    scenarios.AddRange(GenerateStzScenarios(variant, dataType));
                    break;
                case "clrk":
                    scenarios.AddRange(GenerateClrkScenarios(variant, dataType));
                    break;

                // Special register operations
                case "l:=":
                case "hl:=":
                case "ll:=":
                case "st1:=":
                case "ote1:=":
                case "ote2:=":
                case "tos:=":
                case "tha:=":
                    scenarios.AddRange(GenerateSpecialRegSetScenarios(variant, dataType, mnemonic));
                    break;

                // En load - dedicated high/low-distinguishing coverage (the E register is
                // the HIGH 32 bits of the Dn pair; a bug that writes the low half aliases An).
                case "e1:=":
                case "e2:=":
                case "e3:=":
                case "e4:=":
                    scenarios.AddRange(GenerateEnSetScenarios(variant, dataType, mnemonic));
                    break;

                case "l=:":
                case "hl=:":
                case "ll=:":
                case "st1=:":
                case "ote1=:":
                case "ote2=:":
                case "mte1=:":
                case "mte2=:":
                    scenarios.AddRange(GenerateSpecialRegGetScenarios(variant, dataType, mnemonic));
                    break;

                // En store - dedicated high/low-distinguishing coverage.
                case "e1=:":
                case "e2=:":
                case "e3=:":
                case "e4=:":
                    scenarios.AddRange(GenerateEnGetScenarios(variant, dataType, mnemonic));
                    break;
            }

            // Add POST-INDEXED addressing mode tests for load/store operations
            // These test all 14 addressing modes, especially POST-INDEXED variants
            if (mnemonic == ":=" || mnemonic == "=:")
            {
                scenarios.AddRange(GenerateAddressingModeScenarios(variant, dataType, mnemonic));
            }

            return scenarios;
        }

        /// <summary>
        /// Override to include F (float) and D (double) data types for supported mnemonics.
        /// Variants are ordered by data type: first group is BY, then H, W, F, D.
        /// </summary>
        public override List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonicLower = mnemonic.ToLowerInvariant();

            if (variants.Count == 0)
                return scenarios;

            for (int v = 0; v < variants.Count; v++)
            {
                var variant = variants[v];

                // Get data type from variant's VariantNumber field
                // JSON has correct mapping: 0=BY, 1=H, 2=W, 3=F, 4=D
                string dataType = DataTypeOf(variant);

                // Integer types - use normal generation
                if (IsIntegerDataType(dataType))
                {
                    scenarios.AddRange(GenerateForVariant(variant, dataType));
                }
                // Float/Double types - generate specialized tests for supported mnemonics
                else if ((dataType == "F" || dataType == "D") && FloatMnemonics.Contains(mnemonicLower))
                {
                    scenarios.AddRange(GenerateFloatScenariosForMnemonic(variant, dataType));
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Generate float/double test scenarios for a specific mnemonic
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateFloatScenariosForMnemonic(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                case "=:":
                    scenarios.AddRange(GenerateFloatAssignFromScenarios(variant, dataType));
                    break;
            }

            return scenarios;
        }

        #region := (Assign To) Scenarios

        private List<ComprehensiveTestScenario> GenerateAssignToScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string prefix = dataType.ToLowerInvariant();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test each edge case value
            for (int i = 0; i < edgeCases.Length; i++)
            {
                scenarios.Add(CreateAssignToScenario(variant, dataType, edgeCases[i]));
            }

            // Encoding boundary tests
            scenarios.Add(CreateAssignToScenario(variant, dataType, 0));    // Zero (2 byte)
            scenarios.Add(CreateAssignToScenario(variant, dataType, 63));   // Max 6-bit (2 byte)
            scenarios.Add(CreateAssignToScenario(variant, dataType, 64));   // Min CD (3 byte)
            scenarios.Add(CreateAssignToScenario(variant, dataType, 255));  // Max CD (3 byte)

            if (dataType != "BY")
            {
                scenarios.Add(CreateAssignToScenario(variant, dataType, 256));   // Min CE (4 byte)
                scenarios.Add(CreateAssignToScenario(variant, dataType, 65535)); // Max CE (4 byte)
            }

            if (dataType == "W")
            {
                scenarios.Add(CreateAssignToScenario(variant, dataType, 65536));     // Min CF (6 byte)
                scenarios.Add(CreateAssignToScenario(variant, dataType, 0xFFFFFFFF)); // Max value
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAssignToScenario(InstructionSpec variant, string dataType, uint value)
        {
            string prefix = dataType.ToLowerInvariant();
            uint maskedValue = EdgeCaseValues.MaskToSize(value, dataType);
            uint flags = FlagCalculator.ForResult(maskedValue, dataType);
            int instrSize = GetConstantInstructionSize(value);
            uint nextPC = DefaultPC + (uint)instrSize;

            // Assembly format: w1 := $value (for word), h1 := $value (for half), by1 := $value (for byte)
            string assembly = $"{prefix}1 := ${value}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"AssignTo_{value:X}",
                Category = "AssignTo",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = ":=",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = 0xDEADBEEF; // Will be overwritten
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = nextPC;
            scenario.ExpectedRegisters["i1"] = maskedValue;
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("move");
            scenario.Tags.Add("assign");
            scenario.Tags.Add("load");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region =: (Assign From) Scenarios

        private List<ComprehensiveTestScenario> GenerateAssignFromScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Test storing various values
            for (int i = 0; i < edgeCases.Length && i < 5; i++)
            {
                scenarios.Add(CreateAssignFromScenario(variant, dataType, edgeCases[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAssignFromScenario(InstructionSpec variant, string dataType, uint value)
        {
            string prefix = dataType.ToUpperInvariant();
            uint maskedValue = EdgeCaseValues.MaskToSize(value, dataType);
            uint flags = FlagCalculator.ForResult(maskedValue, dataType);

            // Use base-relative addressing b.N for store to memory
            // b.0 means B + 0 (first word at base address)
            const uint baseAddress = 0x10000;
            const uint localOffset = 0; // Offset from B in words (0-63 for LOCAL_SHORT)
            string assembly = $"{prefix}1 =: b.{localOffset}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"AssignFrom_{value:X}",
                Category = "AssignFrom",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "=:",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = baseAddress;
            scenario.InitialRegisters["i1"] = maskedValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;
            scenario.ExpectedRegisters["b"] = baseAddress; // Unchanged
            scenario.ExpectedRegisters["i1"] = maskedValue; // Unchanged
            scenario.ExpectedRegisters["st"] = flags;

            // MEMORY VALIDATION: Setup initial memory with DEADBEEF pattern
            // This allows detection of incorrect byte count writes (e.g., W writing 4 bytes when H should write 2)
            SetupInitialMemoryPattern(scenario, baseAddress, dataType);

            // MEMORY VALIDATION: Setup expected memory after store
            // Only the bytes for this data type should change; rest must remain DEADBEEF
            SetupExpectedMemoryStore(scenario, baseAddress, maskedValue, dataType);

            scenario.Tags.Add("move");
            scenario.Tags.Add("assign");
            scenario.Tags.Add("store");
            scenario.Tags.Add("memory_write");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region =: (Assign From) Float/Double Scenarios

        /// <summary>
        /// IEEE 754 float test values (stored as uint32 bit patterns)
        /// These match the values used in ComprehensiveArithmeticGenerator
        /// </summary>
        private static readonly uint[] FloatTestValues = new uint[]
        {
            0x00000000,  // +0.0
            0x80000000,  // -0.0
            0x3F800000,  // 1.0
            0xBF800000,  // -1.0
            0x40000000,  // 2.0
            0xC0000000,  // -2.0
            0x40490FDB,  // Pi (3.14159...)
            0x402DF854,  // e (2.71828...)
            0x7F7FFFFF,  // Max normal float
            0xFF7FFFFF,  // Min normal float (most negative)
            0x00800000,  // Min positive normal
            0x00000001,  // Min positive denormal
            0x7F800000,  // +Infinity
            0xFF800000,  // -Infinity
            0x42C80000,  // 100.0
            0xC2C80000,  // -100.0
        };

        /// <summary>
        /// IEEE 754 double test values (stored as uint64 bit patterns)
        /// </summary>
        private static readonly ulong[] DoubleTestValues = new ulong[]
        {
            0x0000000000000000,  // +0.0
            0x8000000000000000,  // -0.0
            0x3FF0000000000000,  // 1.0
            0xBFF0000000000000,  // -1.0
            0x4000000000000000,  // 2.0
            0xC000000000000000,  // -2.0
            0x400921FB54442D18,  // Pi
            0x4005BF0A8B145769,  // e
            0x7FEFFFFFFFFFFFFF,  // Max normal double
            0xFFEFFFFFFFFFFFFF,  // Min normal double (most negative)
            0x0010000000000000,  // Min positive normal
            0x0000000000000001,  // Min positive denormal
            0x7FF0000000000000,  // +Infinity
            0xFFF0000000000000,  // -Infinity
            0x4059000000000000,  // 100.0
            0xC059000000000000,  // -100.0
        };

        /// <summary>
        /// Generate float/double AssignFrom test scenarios (F1=:, D1=:)
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateFloatAssignFromScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            bool isDouble = dataType.Equals("D", StringComparison.OrdinalIgnoreCase);

            if (isDouble)
            {
                // Double: test with 64-bit values
                for (int i = 0; i < DoubleTestValues.Length && i < 8; i++)
                {
                    scenarios.Add(CreateFloatAssignFromScenario(variant, dataType, 0, DoubleTestValues[i]));
                }
            }
            else
            {
                // Float: test with 32-bit values
                for (int i = 0; i < FloatTestValues.Length && i < 8; i++)
                {
                    scenarios.Add(CreateFloatAssignFromScenario(variant, dataType, FloatTestValues[i], 0));
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Create a single float/double AssignFrom test scenario
        /// </summary>
        private ComprehensiveTestScenario CreateFloatAssignFromScenario(InstructionSpec variant, string dataType, uint floatBits, ulong doubleBits)
        {
            bool isDouble = dataType.Equals("D", StringComparison.OrdinalIgnoreCase);
            string prefix = dataType.ToUpperInvariant();

            // Use base-relative addressing b.N for store to memory
            const uint baseAddress = 0x10000;
            const uint localOffset = 0;
            string assembly = $"{prefix}1 =: b.{localOffset}";

            // Determine flags based on float/double sign and zero
            uint flags = 0;
            if (isDouble)
            {
                // Check sign bit (bit 63)
                if ((doubleBits & 0x8000000000000000UL) != 0)
                    flags |= FlagCalculator.ST_SIGN;
                // Manual 10.4: "datatype-dependent part of register = 0 -> Z" is the bit
                // pattern, so -0 (sign bit only) stores with Z=0 S=1. The B30 microword
                // engine gives the same (nd500x corpus sweep, Float_AssignFrom_8000000000000000).
                if (doubleBits == 0)
                    flags |= FlagCalculator.ST_ZERO;
            }
            else
            {
                // Check sign bit (bit 31)
                if ((floatBits & 0x80000000) != 0)
                    flags |= FlagCalculator.ST_SIGN;
                // Bit pattern, as for D above: -0 stores with Z=0 S=1.
                if (floatBits == 0)
                    flags |= FlagCalculator.ST_ZERO;
            }

            string valueName = isDouble ? $"{doubleBits:X16}" : $"{floatBits:X8}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Float_AssignFrom_{valueName}",
                Category = "FloatAssignFrom",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "=:",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = baseAddress;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                // D1 = A1:E1 with A1 the HIGH half and E1 the LOW half (Registers.cs).
                // This comment used to say the opposite and the code followed it, so
                // every double Float_AssignFrom case was unsatisfiable - the last site
                // missed by the 2026-07-30 correction.
                uint lowBits = (uint)(doubleBits & 0xFFFFFFFF);
                uint highBits = (uint)((doubleBits >> 32) & 0xFFFFFFFF);
                scenario.InitialRegisters["a1"] = highBits;
                scenario.InitialRegisters["e1"] = lowBits;
            }
            else
            {
                // Float uses A1 only
                scenario.InitialRegisters["a1"] = floatBits;
            }

            // PC advances by 2 for LOCAL_SHORT addressing
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;
            scenario.ExpectedRegisters["b"] = baseAddress;
            scenario.ExpectedRegisters["st"] = flags;

            // MEMORY VALIDATION: Setup initial memory with DEADBEEF pattern
            // Doubles need 8 bytes, floats need 4 bytes
            int dataSize = isDouble ? 8 : 4;
            for (int i = 0; i < dataSize + 4; i++)
            {
                // Fill with alternating DEADBEEF pattern
                byte patternByte = (byte)(0xDE + (i % 4) * 0x31); // DE, 0F, 40, 71...
                if (i % 4 == 0) patternByte = 0xDE;
                if (i % 4 == 1) patternByte = 0xAD;
                if (i % 4 == 2) patternByte = 0xBE;
                if (i % 4 == 3) patternByte = 0xEF;
                scenario.InitialMemory[baseAddress + (uint)i] = patternByte;
            }

            // MEMORY VALIDATION: Setup expected memory after store (big-endian)
            if (isDouble)
            {
                // Double: 8 bytes, big-endian (MSB first)
                scenario.ExpectedMemory[baseAddress + 0] = (uint)((doubleBits >> 56) & 0xFF);
                scenario.ExpectedMemory[baseAddress + 1] = (uint)((doubleBits >> 48) & 0xFF);
                scenario.ExpectedMemory[baseAddress + 2] = (uint)((doubleBits >> 40) & 0xFF);
                scenario.ExpectedMemory[baseAddress + 3] = (uint)((doubleBits >> 32) & 0xFF);
                scenario.ExpectedMemory[baseAddress + 4] = (uint)((doubleBits >> 24) & 0xFF);
                scenario.ExpectedMemory[baseAddress + 5] = (uint)((doubleBits >> 16) & 0xFF);
                scenario.ExpectedMemory[baseAddress + 6] = (uint)((doubleBits >> 8) & 0xFF);
                scenario.ExpectedMemory[baseAddress + 7] = (uint)(doubleBits & 0xFF);
            }
            else
            {
                // Float: 4 bytes, big-endian (MSB first)
                scenario.ExpectedMemory[baseAddress + 0] = (floatBits >> 24) & 0xFF;
                scenario.ExpectedMemory[baseAddress + 1] = (floatBits >> 16) & 0xFF;
                scenario.ExpectedMemory[baseAddress + 2] = (floatBits >> 8) & 0xFF;
                scenario.ExpectedMemory[baseAddress + 3] = floatBits & 0xFF;
            }

            scenario.Tags.Add("move");
            scenario.Tags.Add("assign");
            scenario.Tags.Add("store");
            scenario.Tags.Add("memory_write");
            scenario.Tags.Add("float");
            if (isDouble)
                scenario.Tags.Add("double");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Move Scenarios

        private List<ComprehensiveTestScenario> GenerateMoveScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            uint[] edgeCases = EdgeCaseValues.GetEdgeCasesForDataType(dataType);

            // Move from one register to another
            for (int i = 0; i < edgeCases.Length && i < 5; i++)
            {
                scenarios.Add(CreateMoveScenario(variant, dataType, edgeCases[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateMoveScenario(InstructionSpec variant, string dataType, uint value)
        {
            string prefix = dataType.ToUpperInvariant();
            uint maskedValue = EdgeCaseValues.MaskToSize(value, dataType);
            uint flags = FlagCalculator.ForResult(maskedValue, dataType);

            string assembly = $"{prefix} MOVE I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Move_{value:X}",
                Category = "Move",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "move",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = maskedValue;
            scenario.InitialRegisters["i2"] = 0;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;
            scenario.ExpectedRegisters["i1"] = maskedValue;
            scenario.ExpectedRegisters["i2"] = maskedValue; // Copied from I1
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("move");
            scenario.Tags.Add("copy");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Swap Scenarios

        private List<ComprehensiveTestScenario> GenerateSwapScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Test swapping different value pairs
            scenarios.Add(CreateSwapScenario(variant, dataType, 0x12345678, 0x87654321));
            scenarios.Add(CreateSwapScenario(variant, dataType, 0, 0xFFFFFFFF));
            scenarios.Add(CreateSwapScenario(variant, dataType, 100, 200));
            scenarios.Add(CreateSwapScenario(variant, dataType, 0x55555555, 0xAAAAAAAA));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSwapScenario(InstructionSpec variant, string dataType, uint val1, uint val2)
        {
            string prefix = dataType.ToUpperInvariant();
            uint masked1 = EdgeCaseValues.MaskToSize(val1, dataType);
            uint masked2 = EdgeCaseValues.MaskToSize(val2, dataType);
            uint flags = FlagCalculator.ForResult(masked1, dataType); // Flags from ORIGINAL I1 value (per ND-500 spec)

            string assembly = $"{prefix} SWAP I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Swap_{val1:X}_{val2:X}",
                Category = "Swap",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "swap",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = masked1;
            scenario.InitialRegisters["i2"] = masked2;
            scenario.InitialRegisters["st"] = 0;

            // After swap, I1 has old I2 value and vice versa
            // Flags are based on ORIGINAL contents of op1 (masked1), not the new value
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;
            scenario.ExpectedRegisters["i1"] = masked2;
            scenario.ExpectedRegisters["i2"] = masked1;
            scenario.ExpectedRegisters["st"] = FlagCalculator.ForResult(masked1, dataType);

            scenario.Tags.Add("move");
            scenario.Tags.Add("swap");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region CLR Scenarios

        private List<ComprehensiveTestScenario> GenerateClrScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Clear with different initial values
            uint[] initialValues = { 0, 0x12345678, 0xFFFFFFFF, 0x80000000, 0x7FFFFFFF };

            for (int i = 0; i < initialValues.Length; i++)
            {
                scenarios.Add(CreateClrScenario(variant, dataType, initialValues[i]));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateClrScenario(InstructionSpec variant, string dataType, uint initialValue)
        {
            string prefix = dataType.ToUpperInvariant();

            string assembly = $"{prefix} CLR I1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Clr_{initialValue:X}",
                Category = "Clr",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "clr",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = FlagCalculator.ST_ZERO, // Result is always zero
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = initialValue;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;
            scenario.ExpectedRegisters["i1"] = 0;
            scenario.ExpectedRegisters["st"] = FlagCalculator.ST_ZERO;

            scenario.Tags.Add("move");
            scenario.Tags.Add("clear");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region STZ (Store Zero) Scenarios

        private List<ComprehensiveTestScenario> GenerateStzScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // STZ stores zero to memory location
            scenarios.Add(CreateStzScenario(variant, dataType));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateStzScenario(InstructionSpec variant, string dataType)
        {
            string prefix = dataType.ToUpperInvariant();

            // Use base-relative addressing b.N for store to memory
            // b.0 means B + 0 (first word at base address)
            const uint baseAddress = 0x10000;
            string assembly = $"{prefix} STZ b.0";

            var scenario = new ComprehensiveTestScenario
            {
                Name = "Stz_StoreZero",
                Category = "Stz",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "stz",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = FlagCalculator.ST_ZERO,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["b"] = baseAddress;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;
            scenario.ExpectedRegisters["b"] = baseAddress;
            scenario.ExpectedRegisters["st"] = FlagCalculator.ST_ZERO;

            // MEMORY VALIDATION: Setup initial memory with DEADBEEF pattern
            SetupInitialMemoryPattern(scenario, baseAddress, dataType);

            // MEMORY VALIDATION: STZ writes zero - only bytes for this data type should change
            SetupExpectedMemoryStore(scenario, baseAddress, 0, dataType);

            scenario.Tags.Add("move");
            scenario.Tags.Add("clear");
            scenario.Tags.Add("store");
            scenario.Tags.Add("memory_write");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region BMOVE (Block Move) Scenarios

        private List<ComprehensiveTestScenario> GenerateBmoveScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // BMOVE: t BMOVE <source>,<dest>,<count>
            // Block move with different sizes
            scenarios.Add(CreateBmoveScenario(variant, dataType, 1, "Size1"));
            scenarios.Add(CreateBmoveScenario(variant, dataType, 4, "Size4"));
            scenarios.Add(CreateBmoveScenario(variant, dataType, 16, "Size16"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateBmoveScenario(InstructionSpec variant, string dataType, uint blockSize, string suffix)
        {
            string prefix = dataType.ToUpperInvariant();

            // BMOVE syntax: t BMOVE <source>,<dest>,<count>
            // Using register addressing for source (fill mode), local for dest
            // I1 = source value, (B)+0 = dest, I3 = count
            string assembly = $"{prefix} BMOVE I1,(B)+0,I3";
            uint fillValue = 0x12345678;
            uint destAddr = 0x10000;

            // Determine element size in bytes based on data type
            int elementSize = dataType switch
            {
                "BY" => 1,
                "H" => 2,
                _ => 4  // W, F, D default to 4 bytes per element
            };

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Bmove_{suffix}",
                Category = "Bmove",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "bmove",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0, // All flags cleared per manual
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = fillValue;  // Source value (fill value)
            scenario.InitialRegisters["b"] = destAddr;    // Base address for destination
            scenario.InitialRegisters["i3"] = blockSize;  // Count of elements
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;
            scenario.ExpectedRegisters["st"] = 0; // All flags cleared

            // MEMORY VALIDATION: Set up initial memory with different pattern
            uint totalBytes = blockSize * (uint)elementSize;
            for (uint i = 0; i < totalBytes + 4; i++)
            {
                scenario.InitialMemory[destAddr + i] = 0xCC; // Fill with different pattern
            }

            // MEMORY VALIDATION: Expected memory after BMOVE (fill mode fills destination with source value)
            uint maskedFill = EdgeCaseValues.MaskToSize(fillValue, dataType);
            for (uint elem = 0; elem < blockSize; elem++)
            {
                uint baseOffset = elem * (uint)elementSize;
                if (dataType == "BY")
                {
                    scenario.ExpectedMemory[destAddr + baseOffset] = maskedFill & 0xFF;
                }
                else if (dataType == "H")
                {
                    scenario.ExpectedMemory[destAddr + baseOffset] = (maskedFill >> 8) & 0xFF;
                    scenario.ExpectedMemory[destAddr + baseOffset + 1] = maskedFill & 0xFF;
                }
                else
                {
                    // W - 4 bytes big-endian
                    scenario.ExpectedMemory[destAddr + baseOffset] = (maskedFill >> 24) & 0xFF;
                    scenario.ExpectedMemory[destAddr + baseOffset + 1] = (maskedFill >> 16) & 0xFF;
                    scenario.ExpectedMemory[destAddr + baseOffset + 2] = (maskedFill >> 8) & 0xFF;
                    scenario.ExpectedMemory[destAddr + baseOffset + 3] = maskedFill & 0xFF;
                }
            }

            scenario.Tags.Add("move");
            scenario.Tags.Add("block");
            scenario.Tags.Add("memory_write");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region CLRK (Clear with Key) Scenarios

        private List<ComprehensiveTestScenario> GenerateClrkScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // CLRK clears memory with key
            scenarios.Add(CreateClrkScenario(variant, dataType));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateClrkScenario(InstructionSpec variant, string dataType)
        {
            string prefix = dataType.ToUpperInvariant();

            string assembly = $"CLRK";

            var scenario = new ComprehensiveTestScenario
            {
                Name = "Clrk_Default",
                Category = "Clrk",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "clrk",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;

            scenario.Tags.Add("move");
            scenario.Tags.Add("clear");
            scenario.Tags.Add("key");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Special Register Operations

        private List<ComprehensiveTestScenario> GenerateSpecialAssignScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Basic scenario for special register assignment
            scenarios.Add(CreateSpecialAssignScenario(variant, dataType, mnemonic, 0x1000));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSpecialAssignScenario(InstructionSpec variant, string dataType, string mnemonic, uint value)
        {
            string assembly = $"{mnemonic} I1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic.Replace(":", "_").Replace("=", "Eq")}_{value:X}",
                Category = mnemonic,
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = value;
            scenario.InitialRegisters["st"] = 0;

            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;

            // Validate that the target register was actually set!
            // b:= sets B register, r:= sets R register
            string targetReg = GetTargetRegisterForAssignMnemonic(mnemonic);
            if (!string.IsNullOrEmpty(targetReg))
            {
                scenario.ExpectedRegisters[targetReg] = value;
            }

            scenario.Tags.Add("move");
            scenario.Tags.Add("special");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Map assign mnemonic to target register name
        /// </summary>
        // En load (en:=): writes the source into the En register, which is the HIGH 32
        // bits of the Dn pair. Guards the paired An (low half) with a distinct value and
        // asserts BOTH that En == source AND that An is UNCHANGED. Fails if the impl
        // writes the low (A) half instead of En (the bug fixed 2026-07-19).
        private List<ComprehensiveTestScenario> GenerateEnSetScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int n = mnemonic[1] - '0';           // "e1:=" -> 1
            string eReg = $"e{n}";
            string aReg = $"a{n}";
            const uint aGuard = 0xAAAAAAAA;      // distinct value parked in the LOW (A) half
            uint[] srcValues = { 0x1234ABCD, 0x00000000, 0x80000000 };

            foreach (uint src in srcValues)
            {
                uint flags = 0;
                if (src == 0) flags |= FlagCalculator.ST_ZERO;
                if ((src & 0x80000000) != 0) flags |= FlagCalculator.ST_SIGN;

                var s = new ComprehensiveTestScenario
                {
                    Name = $"En_{eReg}_Set_{src:X8}_LowGuarded",
                    Category = mnemonic,
                    Assembly = $"{mnemonic} I1",
                    DataType = dataType,
                    Mnemonic = mnemonic,
                    InstructionClass = "MOVE",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = flags,
                    ExpectedTrap = TrapType.None,
                    ValidateNoTrap = true,
                };
                s.InitialRegisters["pc"] = DefaultPC;
                s.InitialRegisters["st"] = 0;
                s.InitialRegisters["i1"] = src;
                s.InitialRegisters[eReg] = 0;        // high half starts clear
                s.InitialRegisters[aReg] = aGuard;   // low half parked with a guard value

                s.ExpectedRegisters["pc"] = DefaultPC + SIZE_REGISTER;
                s.ExpectedRegisters[eReg] = src;     // HIGH half set to source
                s.ExpectedRegisters[aReg] = aGuard;  // LOW half UNCHANGED (fails if impl wrote A)
                s.ExpectedRegisters["st"] = flags;
                s.Tags.Add("move"); s.Tags.Add("en"); s.Tags.Add("high_low");
                s.GenerateId();
                scenarios.Add(s);
            }
            return scenarios;
        }

        // En store (en=:): reads the En register (HIGH half). Sets En and the paired An to
        // DIFFERENT values and asserts the stored word equals En, so reading the low (A)
        // half instead would store the wrong value.
        private List<ComprehensiveTestScenario> GenerateEnGetScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            int n = mnemonic[1] - '0';           // "e1=:" -> 1
            string eReg = $"e{n}";
            string aReg = $"a{n}";
            const uint aDecoy = 0xAAAAAAAA;      // decoy value in the LOW (A) half
            uint targetAddress = 0x00010000;
            uint[] eValues = { 0x1234ABCD, 0xDEADBEEF, 0x00000000 };

            for (int i = 0; i < eValues.Length; i++)
            {
                uint eVal = eValues[i];
                uint addr = targetAddress + (uint)(i * 4);

                var s = new ComprehensiveTestScenario
                {
                    Name = $"En_{eReg}_Get_{eVal:X8}_NotLow",
                    Category = mnemonic,
                    Assembly = $"{mnemonic} @0x{addr:X8}",
                    DataType = dataType,
                    Mnemonic = mnemonic,
                    InstructionClass = "MOVE",
                    VariantNumber = variant.VariantNumber,
                    Opcode = variant.Opcode,
                    ExpectedFlags = FlagCalculator.ForResult(eVal, dataType),
                    ExpectedTrap = TrapType.None,
                    ValidateNoTrap = true,
                };
                s.InitialRegisters["pc"] = DefaultPC;
                s.InitialRegisters["st"] = 0;
                s.InitialRegisters[eReg] = eVal;     // HIGH half = value that must be stored
                s.InitialRegisters[aReg] = aDecoy;   // LOW half = decoy that must NOT be stored

                // Detect wrong write size / value with a known initial pattern.
                s.InitialMemory[addr + 0] = 0xDE;
                s.InitialMemory[addr + 1] = 0xAD;
                s.InitialMemory[addr + 2] = 0xBE;
                s.InitialMemory[addr + 3] = 0xEF;

                s.ExpectedRegisters["pc"] = DefaultPC + 6;  // ABSOLUTE operand (C4) => 6-byte instr
                // Stored word == En value (big-endian ND-500). Would be aDecoy if impl read A.
                s.ExpectedMemory[addr + 0] = (eVal >> 24) & 0xFF;
                s.ExpectedMemory[addr + 1] = (eVal >> 16) & 0xFF;
                s.ExpectedMemory[addr + 2] = (eVal >> 8) & 0xFF;
                s.ExpectedMemory[addr + 3] = eVal & 0xFF;
                s.Tags.Add("move"); s.Tags.Add("en"); s.Tags.Add("high_low");
                s.GenerateId();
                scenarios.Add(s);
            }
            return scenarios;
        }

        private string GetTargetRegisterForAssignMnemonic(string mnemonic)
        {
            return mnemonic switch
            {
                "b:=" => "b",
                "r:=" => "r",
                "l:=" => "l",
                "hl:=" => "hl",
                "ll:=" => "ll",
                "tos:=" => "tos",
                "tha:=" => "tha",
                "e1:=" => "e1",
                "e2:=" => "e2",
                "e3:=" => "e3",
                "e4:=" => "e4",
                _ => ""
            };
        }

        private List<ComprehensiveTestScenario> GenerateSpecialStoreScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Basic scenario for special register store
            scenarios.Add(CreateSpecialAssignScenario(variant, dataType, mnemonic, 0x2000));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateSpecialRegSetScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Set special register from general register
            scenarios.Add(CreateSpecialAssignScenario(variant, dataType, mnemonic, 0x3000));

            return scenarios;
        }

        private List<ComprehensiveTestScenario> GenerateSpecialRegGetScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Store special register to memory - l=:, hl=:, ll=:, etc.
            // These store the register value TO memory, so we need to:
            // 1. Set up the source register with a known value
            // 2. Write to a known memory address
            // 3. Verify the memory contains the expected value

            // Only generate memory store tests for registers supported in test infrastructure
            // Supported: l, hl, ll (in ND500RegisterState)
            // NOT supported: st1, ote1, ote2, mte1, mte2, temm1, temm2, cte1, cte2
            string sourceReg = GetSourceRegisterForMnemonic(mnemonic);
            if (!IsRegisterSupportedInTestModel(sourceReg))
            {
                // Skip unsupported registers - they can't be set up in the test JSON
                return scenarios;
            }

            // Test with different values
            uint[] testValues = { 0x12345678, 0xDEADBEEF, 0x00000000, 0xFFFFFFFF };
            uint targetAddress = 0x00010000;  // Safe test address

            for (int i = 0; i < testValues.Length; i++)
            {
                scenarios.Add(CreateSpecialRegStoreScenario(variant, dataType, mnemonic, testValues[i], targetAddress + (uint)(i * 4)));
            }

            return scenarios;
        }

        /// <summary>
        /// Check if a register is supported in the test model (ND500RegisterState)
        /// </summary>
        private bool IsRegisterSupportedInTestModel(string regName)
        {
            // Registers that exist in ND500RegisterState
            string[] supportedRegisters = {
                "i1", "i2", "i3", "i4",       // Integer registers
                "a1", "a2", "a3", "a4",       // Float accumulators
                "e1", "e2", "e3", "e4",       // Float extensions
                "pc", "p", "l", "b", "r",     // Addressing registers
                "st", "tos", "ll", "hl",      // Status and control
                "tha", "ced", "cad", "ps"     // Additional control
            };

            string lowerReg = regName.ToLowerInvariant();
            for (int i = 0; i < supportedRegisters.Length; i++)
            {
                if (supportedRegisters[i] == lowerReg)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Create test scenario for storing a special register to memory (l=:, hl=:, ll=:, etc.)
        /// </summary>
        private ComprehensiveTestScenario CreateSpecialRegStoreScenario(InstructionSpec variant, string dataType, string mnemonic, uint testValue, uint targetAddress)
        {
            // Assembly format: l=: @address (store L register to absolute address)
            // NOTE: $ prefix = CONSTANT (not writable), @ prefix = ABSOLUTE (writable memory)
            string assembly = $"{mnemonic} @0x{targetAddress:X8}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic.Replace(":", "_").Replace("=", "Eq")}_Store_{testValue:X8}_To_{targetAddress:X8}",
                Category = mnemonic,
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = mnemonic,
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = FlagCalculator.ForResult(testValue, dataType),
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            // Set up the source register based on mnemonic
            string sourceReg = GetSourceRegisterForMnemonic(mnemonic);
            if (!string.IsNullOrEmpty(sourceReg))
            {
                scenario.InitialRegisters[sourceReg] = testValue;
            }

            // LL and HL guard an area of the data: above LL, up to and with HL; when HL is below LL, 0 to HL and everything above LL. The other of the
            // two is 0 here. A store into it sets the address trap write condition, bit 23, which is not enabled here (ND-05.009.4, 6.5.3: "unsigned
            // greater than the LL register and less than or equal to the HL register"). Until 2027-01-01 this had LL in and HL out.
            if ((sourceReg == "hl" && targetAddress != 0 && targetAddress <= testValue)
                || (sourceReg == "ll" && testValue != 0 && (targetAddress > testValue || targetAddress == 0)))
            {
                scenario.ExpectedFlags |= 1u << 23;
            }

            // Setup initial memory with DEADBEEF pattern to detect correct write size
            scenario.InitialMemory[targetAddress + 0] = 0xDE;
            scenario.InitialMemory[targetAddress + 1] = 0xAD;
            scenario.InitialMemory[targetAddress + 2] = 0xBE;
            scenario.InitialMemory[targetAddress + 3] = 0xEF;

            // For absolute addressing with C4 (ABSOLUTE), instruction size is 6 bytes
            scenario.ExpectedRegisters["pc"] = DefaultPC + 6;

            // CRITICAL: Verify the value was written to memory!
            // The test framework validates memory byte-by-byte, so we need to add
            // individual byte entries for the 32-bit value (big-endian ND-500)
            scenario.ExpectedMemory[targetAddress + 0] = (testValue >> 24) & 0xFF;  // MSB first (big-endian)
            scenario.ExpectedMemory[targetAddress + 1] = (testValue >> 16) & 0xFF;
            scenario.ExpectedMemory[targetAddress + 2] = (testValue >> 8) & 0xFF;
            scenario.ExpectedMemory[targetAddress + 3] = testValue & 0xFF;           // LSB last

            scenario.Tags.Add("move");
            scenario.Tags.Add("special");
            scenario.Tags.Add("memory_write");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Map mnemonic to the source register name for test setup
        /// </summary>
        private string GetSourceRegisterForMnemonic(string mnemonic)
        {
            return mnemonic switch
            {
                "l=:" => "l",
                "hl=:" => "hl",
                "ll=:" => "ll",
                "st1=:" => "st1",
                "ote1=:" => "ote1",
                "ote2=:" => "ote2",
                "mte1=:" => "mte1",
                "mte2=:" => "mte2",
                "temm1=:" => "temm1",
                "temm2=:" => "temm2",
                "cte1=:" => "cte1",
                "cte2=:" => "cte2",
                "e1=:" => "e1",
                "e2=:" => "e2",
                "e3=:" => "e3",
                "e4=:" => "e4",
                _ => ""
            };
        }

        #endregion

        #region POST-INDEXED and Addressing Mode Scenarios

        /// <summary>
        /// Generate test scenarios for all applicable addressing modes.
        /// This includes POST-INDEXED modes which are critical for testing
        /// the correct address calculation with index registers.
        /// </summary>
        private List<ComprehensiveTestScenario> GenerateAddressingModeScenarios(
            InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Get POST-INDEXED modes - these are critical
            var postIndexedModes = AddressingModeTestMatrix.GetPostIndexedModes();

            foreach (var mode in postIndexedModes)
            {
                // Get displacement values to test
                var displacements = GetDisplacementsForTest(mode);
                // Get index values to test
                var indexValues = GetIndexValuesForTest(dataType, mode);

                // Use stratified sampling - test representative combinations
                foreach (int disp in displacements.Take(3))
                {
                    foreach (int idx in indexValues.Take(5))
                    {
                        if (mnemonic == ":=")
                        {
                            // Load test: w1 := b.N(rX)
                            scenarios.Add(CreatePostIndexedLoadScenario(
                                variant, dataType, mode, (uint)disp, idx));
                        }
                        else if (mnemonic == "=:")
                        {
                            // Store test: w1 =: b.N(rX)
                            scenarios.Add(CreatePostIndexedStoreScenario(
                                variant, dataType, mode, (uint)disp, idx));
                        }
                    }
                }
            }

            return scenarios;
        }

        /// <summary>
        /// Create a POST-INDEXED load scenario: tn := mode(index)
        /// Tests that the correct memory location is read based on:
        /// - Base address (B or absolute)
        /// - Displacement
        /// - Index value * scale factor (based on data type)
        /// </summary>
        private ComprehensiveTestScenario CreatePostIndexedLoadScenario(
            InstructionSpec variant,
            string dataType,
            AddressingModeInfo mode,
            uint displacement,
            int indexValue)
        {
            string prefix = dataType.ToUpperInvariant();

            // Calculate effective address
            uint baseAddr = mode.Name.StartsWith("ABSOLUTE") ? DefaultAbsoluteAddress : DefaultBaseAddress;
            uint effectiveAddr = CalculateEffectiveAddress(mode, dataType, baseAddr, displacement, indexValue);

            // Value to load
            uint testValue = 0x12345678;
            uint maskedValue = EdgeCaseValues.MaskToSize(testValue, dataType);
            uint flags = FlagCalculator.ForResult(maskedValue, dataType);

            // Generate assembly - use register 2 so register 1 can be the post-index register
            // POST-INDEXED addressing uses implicit register 1 (I1) for the index
            string operand = GenerateModeOperand(mode, displacement, 1, baseAddr, 0);
            string assembly = $"{prefix}2 := {operand}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Load_{mode.Name}_Disp{displacement}_Idx{indexValue}",
                Category = $"Load_{mode.Name}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = ":=",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            // For POST-INDEXED modes, I1 is the index register (encoded as D4-D7)
            // So we use I2 for the destination and I1 for the index
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = (uint)indexValue;  // Index register for post-indexing
            scenario.InitialRegisters["i2"] = 0xDEADBEEF;  // Will be overwritten
            scenario.InitialRegisters["st"] = 0;

            SetupModeRegisters(scenario, mode, baseAddr, indexValue, 1);

            // Set up memory at effective address
            SetupMemoryForLoad(scenario, mode, dataType, baseAddr, displacement, indexValue, testValue);

            // Expected results
            scenario.ExpectedRegisters["pc"] = DefaultPC + GetInstructionSizeForMode(mode, displacement);
            scenario.ExpectedRegisters["i2"] = maskedValue;  // Result in I2 (destination)
            scenario.ExpectedRegisters["st"] = flags;

            scenario.Tags.Add("move");
            scenario.Tags.Add("load");
            scenario.Tags.Add("post-indexed");
            scenario.Tags.Add(mode.Name.ToLowerInvariant());

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Create a POST-INDEXED store scenario: tn =: mode(index)
        /// Tests that the value is written to the correct memory location.
        /// </summary>
        private ComprehensiveTestScenario CreatePostIndexedStoreScenario(
            InstructionSpec variant,
            string dataType,
            AddressingModeInfo mode,
            uint displacement,
            int indexValue)
        {
            string prefix = dataType.ToUpperInvariant();

            // Calculate effective address
            uint baseAddr = mode.Name.StartsWith("ABSOLUTE") ? DefaultAbsoluteAddress : DefaultBaseAddress;
            uint effectiveAddr = CalculateEffectiveAddress(mode, dataType, baseAddr, displacement, indexValue);

            // Value to store
            uint testValue = 0xCAFEBABE;
            uint maskedValue = EdgeCaseValues.MaskToSize(testValue, dataType);
            uint flags = FlagCalculator.ForResult(maskedValue, dataType);

            // Generate assembly - use register 2 so register 1 can be the post-index register
            // POST-INDEXED addressing uses implicit register 1 (I1) for the index
            string operand = GenerateModeOperand(mode, displacement, 1, baseAddr, 0);
            string assembly = $"{prefix}2 =: {operand}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Store_{mode.Name}_Disp{displacement}_Idx{indexValue}",
                Category = $"Store_{mode.Name}",
                Assembly = assembly,
                DataType = dataType,
                Mnemonic = "=:",
                InstructionClass = "MOVE",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = flags,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            // Initial registers
            // For POST-INDEXED modes, I1 is the index register (encoded as D4-D7)
            // So we use I2 for the source value and I1 for the index
            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = (uint)indexValue;  // Index register for post-indexing
            scenario.InitialRegisters["i2"] = maskedValue;  // Value to store
            scenario.InitialRegisters["st"] = 0;

            SetupModeRegisters(scenario, mode, baseAddr, indexValue, 1);

            // For indirect modes, set up the pointer at base+displacement
            // The pointer should point to DefaultAbsoluteAddress (before indexing)
            if (mode.IsIndirect)
            {
                uint pointerAddr = baseAddr + displacement;
                // Store pointer to base address (index is added after loading pointer)
                SetupInitialMemoryValue(scenario, pointerAddr, DefaultAbsoluteAddress, "W");
            }

            // Set up initial memory with pattern at the effective address
            SetupInitialMemoryPattern(scenario, effectiveAddr, dataType);

            // Expected results
            scenario.ExpectedRegisters["pc"] = DefaultPC + GetInstructionSizeForMode(mode, displacement);
            scenario.ExpectedRegisters["i2"] = maskedValue;  // Unchanged (in I2)
            scenario.ExpectedRegisters["st"] = flags;

            // Expected memory after store
            SetupExpectedMemoryStore(scenario, effectiveAddr, maskedValue, dataType);

            scenario.Tags.Add("move");
            scenario.Tags.Add("store");
            scenario.Tags.Add("post-indexed");
            scenario.Tags.Add(mode.Name.ToLowerInvariant());
            scenario.Tags.Add("memory_write");

            scenario.GenerateId();
            return scenario;
        }

        /// <summary>
        /// Get instruction size based on addressing mode and displacement
        /// </summary>
        private uint GetInstructionSizeForMode(AddressingModeInfo mode, uint displacement)
        {
            // Base sizes for different modes
            return mode.Name switch
            {
                "LOCAL_SHORT" or "RECORD_SHORT" => 2,
                "LOCAL" or "RECORD" => (uint)(displacement <= 127 ? 3 : displacement <= 32767 ? 4 : 6),
                "LOCAL_PI" => (uint)(2 + (displacement <= 127 ? 1 : displacement <= 32767 ? 2 : 4)),
                "ABSOLUTE" => 6,
                "ABSOLUTE_PI" => 6,  // C4 prefix + 4 byte address
                "LOCAL_IND" => (uint)(displacement <= 127 ? 3 : displacement <= 32767 ? 4 : 6),
                "LOCAL_IND_PI" => (uint)(3 + (displacement <= 127 ? 0 : displacement <= 32767 ? 1 : 3)),
                _ => 4  // Default estimate
            };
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
    }
}
