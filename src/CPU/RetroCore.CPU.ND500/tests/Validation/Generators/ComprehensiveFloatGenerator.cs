//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.ND500.Tests.Validation.Generators
{
    /// <summary>
    /// Comprehensive test generator for FLOAT_MATH instruction class
    ///
    /// Transcendental functions (F/D prefix, 1 operand):
    /// - sin, cos, tan, asin, acos, atan - Trigonometric
    /// - atan2 - Two-argument arctangent
    /// - exp, alog, alog2, alog10 - Exponential/logarithm
    /// - sqrt - Square root
    /// - poly - Polynomial evaluation
    ///
    /// Conversion functions (source type prefix, 2 operands):
    /// - biconv, byconv, hconv, wconv, fconv, dconv - Type conversion
    /// - byconr, hconr, wconr, fconr - Rounded conversion
    /// - pwconv, wpconv - Packed word conversion
    ///
    /// Result registers:
    /// - F (single precision): result in A1
    /// - D (double precision): result in A1 (HIGH 32-bit) + E1 (LOW 32-bit)
    /// </summary>
    public class ComprehensiveFloatGenerator : VariantDrivenGenerator
    {
        public override string InstructionClass => "FLOAT_MATH";

        private const int SIZE_FLOAT = 2;

        #region ND-500 Format Helpers

        /// <summary>
        /// Convert a host float to ND-500 single precision bits.
        /// </summary>
        /// <remarks>
        /// The CPU's A-registers hold ND-500 format (sign + 9-bit bias-256 exponent +
        /// 22-bit mantissa), NOT IEEE 754. The original helper returned raw IEEE bit
        /// patterns, so every scenario built with it carried wrong register values --
        /// unnoticed while the whole FLOAT_MATH class was dropped from the export,
        /// exposed the moment the scenarios started executing (2026-07-09).
        /// </remarks>
        /// <param name="value">
        /// The host float value.
        /// </param>
        /// <returns>
        /// The value encoded as ND-500 single precision bits.
        /// </returns>
        private static uint FloatToBits(float value)
        {
            return ND500Float.FromIeee754Single(value).Bits;
        }

        /// <summary>
        /// Convert ND-500 single precision bits back to a host float.
        /// </summary>
        /// <param name="bits">
        /// ND-500 single precision bit pattern.
        /// </param>
        /// <returns>
        /// The host float value.
        /// </returns>
        private static float BitsToFloat(uint bits)
        {
            return new ND500Float(bits).ToIeee754Single();
        }

        /// <summary>
        /// Convert a host double to ND-500 double precision bits, split into the
        /// register pair halves. Note An holds the HIGH half and En the LOW half.
        /// </summary>
        /// <param name="value">
        /// The host double value.
        /// </param>
        /// <returns>
        /// The ND-500 double precision bits as (low word, high word).
        /// </returns>
        private static (uint low, uint high) DoubleToBits(double value)
        {
            ulong bits = ND500Double.FromIeee754Double(value).Bits;
            return ((uint)(bits & 0xFFFFFFFF), (uint)(bits >> 32));
        }

        /// <summary>
        /// Convert an integer to ND-500 single precision float bits.
        /// </summary>
        /// <param name="value">
        /// The integer value.
        /// </param>
        /// <returns>
        /// The value encoded as ND-500 single precision bits.
        /// </returns>
        private static uint IntToFloatBits(int value)
        {
            return FloatToBits((float)value);
        }

        /// <summary>
        /// Convert an integer to ND-500 double precision bits (low/high halves).
        /// </summary>
        /// <param name="value">
        /// The integer value.
        /// </param>
        /// <returns>
        /// The ND-500 double precision bits as (low word, high word).
        /// </returns>
        private static (uint low, uint high) IntToDoubleBits(int value)
        {
            return DoubleToBits((double)value);
        }

        #endregion

        /// <summary>
        /// Override to handle float data types (F, D) which base class skips.
        ///
        /// IMPORTANT: for FLOAT_MATH instructions the VariantNumber indexes into the
        /// instruction's OWN ordered prefix list, NOT the global 0=BY..4=D table.
        /// E.g. SQRT (prefixes F|D) has variant 0=F, 1=D; FCONV (prefixes
        /// BI|BY|H|W|D) has variant 0=BI..4=D. Using GetDataTypeFromVariant here
        /// mapped SQRT variant 0 to "BY", so every F/D-guarded scenario generator
        /// returned empty and the ENTIRE float-math class silently vanished from
        /// the export (found 2026-07-09 via the C-emulator alignment audit).
        /// </summary>
        public override List<ComprehensiveTestScenario> GenerateForMnemonic(string mnemonic, List<InstructionSpec> variants)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            if (variants.Count == 0)
                return scenarios;

            for (int v = 0; v < variants.Count; v++)
            {
                var variant = variants[v];

                // The explicit dataType is exactly the variant's own ordered prefix list
                // indexed by VariantNumber - the rule this override introduced.
                string dataType = DataTypeOf(variant);

                // For float/conversion instructions, generate tests for this variant's data type
                scenarios.AddRange(GenerateForVariant(variant, dataType));
            }

            return scenarios;
        }

        protected override List<ComprehensiveTestScenario> GenerateForVariant(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();
            string mnemonic = variant.Mnemonic.ToLowerInvariant();

            switch (mnemonic)
            {
                // Transcendental - 1 operand with F/D prefix
                case "sin":
                case "cos":
                case "tan":
                case "asin":
                case "acos":
                case "atan":
                    scenarios.AddRange(GenerateTrigScenarios(variant, dataType, mnemonic));
                    break;
                case "atan2":
                    scenarios.AddRange(GenerateAtan2Scenarios(variant, dataType));
                    break;
                case "exp":
                case "alog":
                case "alog2":
                case "alog10":
                    scenarios.AddRange(GenerateExpLogScenarios(variant, dataType, mnemonic));
                    break;
                case "sqrt":
                    scenarios.AddRange(GenerateSqrtScenarios(variant, dataType));
                    break;
                case "poly":
                    scenarios.AddRange(GeneratePolyScenarios(variant, dataType));
                    break;

                // Conversion - 2 operands with source type prefix
                case "biconv":
                case "byconv":
                case "hconv":
                case "wconv":
                case "fconv":
                case "dconv":
                    scenarios.AddRange(GenerateConvScenarios(variant, dataType, mnemonic));
                    break;

                // Rounded conversion - 2 operands
                case "byconr":
                case "hconr":
                case "wconr":
                case "fconr":
                    scenarios.AddRange(GenerateConrScenarios(variant, dataType, mnemonic));
                    break;

                // Packed BCD mnemonics live in class FLOAT_MATH but are OWNED by
                // ComprehensiveBcdGenerator (registered for the same class) --
                // return nothing here so the two generators stay disjoint
                case "pwconv":
                case "wpconv":
                case "padd":
                case "paddr":
                case "psub":
                case "psubr":
                case "pmpy":
                case "pmpyr":
                case "pcomp":
                case "ppack":
                case "ppackr":
                case "pupack":
                case "pupackr":
                case "pshift":
                case "pshiftr":
                case "psum":
                    break;

                default:
                    scenarios.Add(CreateGenericFloatScenario(variant, dataType, mnemonic));
                    break;
            }

            return scenarios;
        }

        #region POLY Scenarios

        private List<ComprehensiveTestScenario> GeneratePolyScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Only generate for F and D data types
            if (dataType != "F" && dataType != "D")
                return scenarios;

            // POLY evaluates polynomial - generate only for the matching data type
            scenarios.Add(CreatePolyScenario(variant, dataType));

            return scenarios;
        }

        private ComprehensiveTestScenario CreatePolyScenario(InstructionSpec variant, string prefix)
        {
            // POLY is a variable-operand instruction (manual: tn POLY <x>,<m>,<cm>..<c0>):
            // degree m (constant), then m+1 coefficients, Horner evaluation -> Rn.
            // The old "F POLY A1" single-operand form never assembled, so POLY had
            // zero exported coverage. Use degree 0 with the single coefficient c0 in
            // a REGISTER: result = c0 regardless of x, deterministic for both F and D
            // (a register coefficient carries full D precision, unlike a 32-bit
            // constant whose widening to D is implementation-defined).
            bool isDouble = prefix == "D";
            int n = (variant.GetOpcodeValue() & 0x03) + 1; // result register from opcode
            int xReg = (n % 4) + 1;                        // x in a different A-register
            int cReg = (xReg % 4) + 1;                     // c0 register, distinct from n and xReg

            string assembly = $"{prefix.ToLowerInvariant()}{n} poly a{xReg},$0,a{cReg}";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Poly_{prefix}_R{n}",
                Category = "Poly",
                Assembly = assembly,
                DataType = prefix,
                Mnemonic = "poly",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false, // May trap due to FPU not fully implemented
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                // x = 2.0 (irrelevant for degree 0), c0 = 1.25 in the D pair
                ulong xBits = ND500Double.FromIeee754Double(2.0).Bits;
                ulong c0Bits = ND500Double.FromIeee754Double(1.25).Bits;

                scenario.InitialRegisters[$"a{xReg}"] = (uint)(xBits >> 32);
                scenario.InitialRegisters[$"e{xReg}"] = (uint)(xBits & 0xFFFFFFFF);
                scenario.InitialRegisters[$"a{cReg}"] = (uint)(c0Bits >> 32);
                scenario.InitialRegisters[$"e{cReg}"] = (uint)(c0Bits & 0xFFFFFFFF);

                // degree 0 => Rn = c0 exactly. An = HIGH word, En = LOW word
                // (Registers.cs) - this block had the halves the other way round.
                scenario.ExpectedRegisters[$"a{n}"] = (uint)(c0Bits >> 32);
                scenario.ExpectedRegisters[$"e{n}"] = (uint)(c0Bits & 0xFFFFFFFF);
            }
            else
            {
                uint xBits = ND500Float.FromIeee754Single(2.0f).Bits;
                uint c0Bits = ND500Float.FromIeee754Single(1.25f).Bits;

                scenario.InitialRegisters[$"a{xReg}"] = xBits;
                scenario.InitialRegisters[$"a{cReg}"] = c0Bits;

                // degree 0 => Rn = c0 exactly
                scenario.ExpectedRegisters[$"a{n}"] = c0Bits;
            }

            // Expected: PC advances past opcode(2) + x reg(1) + $0 const(1) + c0 reg(1) = 5 bytes
            // (verified against the assembler output for this exact form)
            scenario.ExpectedRegisters["pc"] = DefaultPC + 5;

            scenario.Tags.Add("float");
            scenario.Tags.Add("polynomial");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region SQRT Scenarios

        private List<ComprehensiveTestScenario> GenerateSqrtScenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // SQRT takes F/D prefix and 1 operand - result in A1 (F) or A1+E1 (D)
            // Only generate for F and D data types, and use values where input != output
            if (dataType == "F")
            {
                scenarios.Add(CreateSqrtScenarioWithResult(variant, "F", 4.0f, 2.0f, "4.0"));   // sqrt(4.0) = 2.0
                scenarios.Add(CreateSqrtScenarioWithResult(variant, "F", 9.0f, 3.0f, "9.0"));   // sqrt(9.0) = 3.0
                scenarios.Add(CreateSqrtScenarioWithResult(variant, "F", 16.0f, 4.0f, "16.0")); // sqrt(16.0) = 4.0
                scenarios.Add(CreateSqrtScenarioWithResult(variant, "F", 25.0f, 5.0f, "25.0")); // sqrt(25.0) = 5.0
            }
            else if (dataType == "D")
            {
                scenarios.Add(CreateSqrtScenarioDouble(variant, 4.0, 2.0, "D_4.0"));
                scenarios.Add(CreateSqrtScenarioDouble(variant, 9.0, 3.0, "D_9.0"));
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateSqrtScenarioWithResult(InstructionSpec variant, string prefix, float input, float expected, string valueName)
        {
            // Format: F SQRT A1 - operates on A1, result in A1
            string assembly = $"{prefix} SQRT A1";
            uint inputBits = FloatToBits(input);
            uint expectedBits = FloatToBits(expected);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sqrt_{prefix}_{valueName}",
                Category = "Sqrt",
                Assembly = assembly,
                DataType = prefix,
                Mnemonic = "sqrt",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["a1"] = inputBits;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, A1 contains result
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["a1"] = expectedBits;

            scenario.Tags.Add("float");
            scenario.Tags.Add("sqrt");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateSqrtScenarioDouble(InstructionSpec variant, double input, double expected, string valueName)
        {
            // Format: D SQRT A1 - operates on A1+E1 pair
            string assembly = "D SQRT A1";
            var (inputLow, inputHigh) = DoubleToBits(input);
            var (expectedLow, expectedHigh) = DoubleToBits(expected);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Sqrt_D_{valueName}",
                Category = "Sqrt",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "sqrt",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // Dn = An:En with An the HIGH half and En the LOW half (see
            // InstructionHelpers.ReadDoubleRegister for the 1988 evidence).
            scenario.InitialRegisters["a1"] = inputHigh;
            scenario.InitialRegisters["e1"] = inputLow;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, A1+E1 contains result
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["a1"] = expectedHigh;
            scenario.ExpectedRegisters["e1"] = expectedLow;

            scenario.Tags.Add("float");
            scenario.Tags.Add("sqrt");
            scenario.Tags.Add("double");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Trig Scenarios

        private List<ComprehensiveTestScenario> GenerateTrigScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Only generate for F and D data types (trig functions only work on floats)
            if (dataType != "F" && dataType != "D")
                return scenarios;

            // Trig functions use F/D prefix and operate on A registers.
            // Inputs chosen so input != output; the EXPECTED value is the microcode's
            // own algorithm (see CreateUnaryMathScenario), never assumed to be the
            // ideal mathematical result.
            switch (mnemonic)
            {
                case "sin":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, Math.PI / 2.0, "piOver2"));
                    break;
                case "cos":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, 0.0, "zero"));
                    break;
                case "tan":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, Math.PI / 4.0, "piOver4"));
                    break;
                case "asin":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, 1.0, "one"));
                    break;
                case "acos":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, 0.0, "zero"));
                    break;
                case "atan":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, 1.0, "one"));
                    break;
            }

            return scenarios;
        }

        /// <summary>A one-argument F or D function as the B30 microcode computes it (raw bits, F in the low 32).</summary>
        private static ulong UnaryMath(string mnemonic, ulong bits, bool isDouble)
        {
            switch (mnemonic)
            {
                case "sin": return ND500FloatMath.SinCos(bits, false, isDouble, out _);
                case "cos": return ND500FloatMath.SinCos(bits, true, isDouble, out _);
                case "tan": return ND500FloatMath.Tan(bits, isDouble, out _);
                case "asin": return ND500FloatMath.AsinAcos(bits, false, isDouble, out _);
                case "acos": return ND500FloatMath.AsinAcos(bits, true, isDouble, out _);
                case "atan": return ND500FloatMath.Atan2(bits, ND500FloatMath.OneBits(isDouble), isDouble, out _);
                case "exp": return ND500FloatMath.Exp(bits, isDouble, out _);
                case "alog": return ND500FloatMath.Alog(bits, 0, isDouble, out _);
                case "alog2": return ND500FloatMath.Alog(bits, 2, isDouble, out _);
                case "alog10": return ND500FloatMath.Alog(bits, 10, isDouble, out _);
                case "sqrt": return ND500ExactFloat.Sqrt(bits, isDouble);
                default: return bits;
            }
        }

        /// <summary>
        /// Build a scenario for a one-operand FLOAT_MATH instruction (trig, sqrt,
        /// exp/log).
        /// </summary>
        /// <remarks>
        /// The input is the host value rounded to ND F or D; the expected result is the B30
        /// microcode's own algorithm on those bits (<see cref="ND500FloatMath"/>), never host
        /// maths. A D value is the An:En pair (An = HIGH 32 bits, En = LOW 32 bits).
        /// </remarks>
        private ComprehensiveTestScenario CreateUnaryMathScenario(InstructionSpec variant, string prefix, string mnemonic, double input, string valueName)
        {
            // Format: F SIN A1 - operates on A1, result in A1 (n=1 from opcode)
            string assembly = $"{prefix} {mnemonic.ToUpperInvariant()} A1";
            bool isDouble = prefix == "D";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_{prefix}_{valueName}",
                Category = mnemonic,
                Assembly = assembly,
                DataType = prefix,
                Mnemonic = mnemonic,
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                // The microcode's own algorithm (ND500FloatMath), not host maths.
                ulong inBits = ND500Double.FromIeee754Double(input).Bits;
                ulong outBits = UnaryMath(mnemonic, inBits, true);

                scenario.InitialRegisters["a1"] = (uint)(inBits >> 32);          // HIGH word -> An
                scenario.InitialRegisters["e1"] = (uint)(inBits & 0xFFFFFFFF);   // LOW word  -> En
                scenario.ExpectedRegisters["a1"] = (uint)(outBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(outBits & 0xFFFFFFFF);
            }
            else
            {
                // The microcode's own algorithm (ND500FloatMath), not host maths.
                uint inBits = ND500Float.FromIeee754Single((float)input).Bits;
                uint outBits = (uint)UnaryMath(mnemonic, inBits, false);

                scenario.InitialRegisters["a1"] = inBits;
                scenario.ExpectedRegisters["a1"] = outBits;
            }

            // Expected: PC advances past the instruction
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;

            scenario.Tags.Add("float");
            scenario.Tags.Add("trig");
            scenario.Tags.Add(mnemonic);

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region ATAN2 Scenarios

        private List<ComprehensiveTestScenario> GenerateAtan2Scenarios(InstructionSpec variant, string dataType)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Only generate for F and D data types
            if (dataType != "F" && dataType != "D")
                return scenarios;

            // ATAN2 takes 2 operands (y, x) - result is atan2(y,x)
            // atan2(1, 0) = pi/2 (inputs 1.0 and 0.0, output ~1.571 - all different)
            scenarios.Add(CreateAtan2ScenarioWithResult(variant, dataType, 1.0, 0.0, "one_zero"));

            return scenarios;
        }

        private ComprehensiveTestScenario CreateAtan2ScenarioWithResult(InstructionSpec variant, string prefix, double y, double x, string valueName)
        {
            // Format: F ATAN2 A1,A2 - y in A1, x in A2, result in A1
            // Expected value: the microcode's own algorithm (like CreateUnaryMathScenario)
            string assembly = $"{prefix} ATAN2 A1,A2";
            bool isDouble = prefix == "D";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"Atan2_{prefix}_{valueName}",
                Category = "Atan2",
                Assembly = assembly,
                DataType = prefix,
                Mnemonic = "atan2",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["st"] = 0;

            if (isDouble)
            {
                ulong yBits = ND500Double.FromIeee754Double(y).Bits;
                ulong xBits = ND500Double.FromIeee754Double(x).Bits;
                ulong outBits = ND500FloatMath.Atan2(yBits, xBits, true, out _);

                scenario.InitialRegisters["a1"] = (uint)(yBits >> 32);           // An = HIGH half
                scenario.InitialRegisters["e1"] = (uint)(yBits & 0xFFFFFFFF);    // En = LOW half
                scenario.InitialRegisters["a2"] = (uint)(xBits >> 32);
                scenario.InitialRegisters["e2"] = (uint)(xBits & 0xFFFFFFFF);
                scenario.ExpectedRegisters["a1"] = (uint)(outBits >> 32);
                scenario.ExpectedRegisters["e1"] = (uint)(outBits & 0xFFFFFFFF);
            }
            else
            {
                uint yBits = ND500Float.FromIeee754Single((float)y).Bits;
                uint xBits = ND500Float.FromIeee754Single((float)x).Bits;
                uint outBits = ND500FloatMath.Atan2(yBits, xBits, out _);

                scenario.InitialRegisters["a1"] = yBits;
                scenario.InitialRegisters["a2"] = xBits;
                scenario.ExpectedRegisters["a1"] = outBits;
            }

            // Expected: PC advances past the instruction
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;

            scenario.Tags.Add("float");
            scenario.Tags.Add("trig");
            scenario.Tags.Add("atan2");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Exp/Log Scenarios

        private List<ComprehensiveTestScenario> GenerateExpLogScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Only generate for F and D data types
            if (dataType != "F" && dataType != "D")
                return scenarios;

            // Inputs chosen so input != output; the expected value is derived by
            // replaying the emulator's exact math path in CreateUnaryMathScenario:
            // exp(0) = 1, ln(e) = 1, log2(2) = 1, log10(10) = 1
            switch (mnemonic)
            {
                case "exp":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, 0.0, "zero"));
                    break;
                case "alog":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, Math.E, "e"));
                    break;
                case "alog2":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, 2.0, "two"));
                    break;
                case "alog10":
                    scenarios.Add(CreateUnaryMathScenario(variant, dataType, mnemonic, 10.0, "ten"));
                    break;
            }

            return scenarios;
        }

        #endregion

        #region Conversion Scenarios

        private List<ComprehensiveTestScenario> GenerateConvScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Conversion format depends on source and destination types
            // Only generate for the appropriate source data type

            switch (mnemonic)
            {
                case "fconv":
                    // W FCONV: word to float - only generate for W data type
                    if (dataType == "W")
                    {
                        // Use values where word bits != float bits (100 is good, 0 is bad since both are 0x00000000)
                        scenarios.Add(CreateWToFConvScenario(variant, 100, 100.0f, "hundred"));
                        scenarios.Add(CreateWToFConvScenario(variant, 42, 42.0f, "fortytwo"));
                        scenarios.Add(CreateWToFConvScenario(variant, -1, -1.0f, "minus_one"));
                    }
                    break;
                case "wconv":
                    // F WCONV: float to word - only generate for F data type
                    if (dataType == "F")
                    {
                        scenarios.Add(CreateFToWConvScenario(variant, 100.0f, 100, "hundred"));
                        scenarios.Add(CreateFToWConvScenario(variant, 42.0f, 42, "fortytwo"));
                        scenarios.Add(CreateFToWConvScenario(variant, -1.0f, -1, "minus_one"));
                    }
                    break;
                case "dconv":
                    // W DCONV: word to double - only generate for W data type
                    if (dataType == "W")
                    {
                        scenarios.Add(CreateWToDConvScenario(variant, 100, 100.0, "hundred"));
                        scenarios.Add(CreateWToDConvScenario(variant, 42, 42.0, "fortytwo"));
                    }
                    break;
                case "hconv":
                    // W HCONV: word to halfword - only generate for W data type
                    if (dataType == "W")
                    {
                        scenarios.Add(CreateWToHConvScenario(variant, 0x12345678, 0x5678, "truncated"));
                        scenarios.Add(CreateWToHConvScenario(variant, 0xABCD, 0xABCD, "small"));
                    }
                    break;
                case "byconv":
                    // W BYCONV: word to byte - only generate for W data type
                    if (dataType == "W")
                    {
                        scenarios.Add(CreateWToByConvScenario(variant, 0x12345678, 0x78, "truncated"));
                        scenarios.Add(CreateWToByConvScenario(variant, 0xAB, 0xAB, "small"));
                    }
                    break;
                case "biconv":
                    // W BICONV: word to bit - only generate for W data type
                    if (dataType == "W")
                    {
                        // 100 -> 1 (nonzero becomes 1)
                        scenarios.Add(CreateWToBiConvScenario(variant, 100, 1, "nonzero"));
                        scenarios.Add(CreateWToBiConvScenario(variant, 0xFF, 1, "allones"));
                    }
                    break;
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateWToFConvScenario(InstructionSpec variant, int input, float expected, string valueName)
        {
            // W FCONV I1,A1 - convert word in I1 to float in A1
            string assembly = "W FCONV I1,A1";
            uint expectedBits = FloatToBits(expected);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"fconv_W_{valueName}",
                Category = "fconv",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "fconv",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = (uint)input;
            scenario.InitialRegisters["a1"] = 0;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, A1 contains float result, I1 preserved
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["a1"] = expectedBits;
            scenario.ExpectedRegisters["i1"] = (uint)input; // I1 preserved

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("fconv");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateFToWConvScenario(InstructionSpec variant, float input, int expected, string valueName)
        {
            // F WCONV A1,I1 - convert float in A1 to word in I1
            string assembly = "F WCONV A1,I1";
            uint inputBits = FloatToBits(input);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"wconv_F_{valueName}",
                Category = "wconv",
                Assembly = assembly,
                DataType = "F",
                Mnemonic = "wconv",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["a1"] = inputBits;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, I1 contains word result, A1 is consumed (cleared or unchanged)
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["i1"] = (uint)expected;
            scenario.ExpectedRegisters["a1"] = inputBits; // A1 preserved (input consumed but register unchanged)

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("wconv");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateWToDConvScenario(InstructionSpec variant, int input, double expected, string valueName)
        {
            // W DCONV I1,A1 - convert word in I1 to double in A1+E1
            string assembly = "W DCONV I1,A1";
            var (expectedLow, expectedHigh) = DoubleToBits(expected);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"dconv_W_{valueName}",
                Category = "dconv",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "dconv",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = (uint)input;
            scenario.InitialRegisters["a1"] = 0;
            scenario.InitialRegisters["e1"] = 0;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, A1+E1 contains double result
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["a1"] = expectedHigh;   // An = HIGH half
            scenario.ExpectedRegisters["e1"] = expectedLow;    // En = LOW half

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("dconv");
            scenario.Tags.Add("double");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateWToHConvScenario(InstructionSpec variant, uint input, uint expected, string valueName)
        {
            // W HCONV I1,I2 - convert word to halfword
            string assembly = "W HCONV I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"hconv_W_{valueName}",
                Category = "hconv",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "hconv",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = input;
            scenario.InitialRegisters["i2"] = 0;
            scenario.InitialRegisters["a1"] = 0x12345678; // Set a float register to verify preservation
            scenario.InitialRegisters["st"] = 0;

            // ND-05.009.4 15.2: a word that does not fit a halfword "may cause" integer
            // overflow - the manual leaves O open, so O is not compared for such a word.
            int word = (int)input;
            if (word < short.MinValue || word > short.MaxValue)
                scenario.StUnchecked = 1u << 9;

            // Expected: PC advances, I2 contains halfword result, A1 preserved
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["i2"] = expected & 0xFFFF;
            scenario.ExpectedRegisters["a1"] = 0x12345678; // A1 preserved (not used by hconv)

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("hconv");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateWToByConvScenario(InstructionSpec variant, uint input, uint expected, string valueName)
        {
            // W BYCONV I1,I2 - convert word to byte
            string assembly = "W BYCONV I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"byconv_W_{valueName}",
                Category = "byconv",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "byconv",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = input;
            scenario.InitialRegisters["i2"] = 0;
            scenario.InitialRegisters["a1"] = 0xABCDEF01; // Set a float register to verify preservation
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, I2 contains byte result, A1 preserved
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["i2"] = expected & 0xFF;
            scenario.ExpectedRegisters["a1"] = 0xABCDEF01; // A1 preserved (not used by byconv)

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("byconv");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateWToBiConvScenario(InstructionSpec variant, uint input, uint expected, string valueName)
        {
            // W BICONV I1,I2 - convert word to bit (0 or 1)
            string assembly = "W BICONV I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"biconv_W_{valueName}",
                Category = "biconv",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "biconv",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = input;
            scenario.InitialRegisters["i2"] = 0;
            scenario.InitialRegisters["a1"] = 0xFEDCBA98; // Set a float register to verify preservation
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, I2 contains bit result (0 or 1), A1 preserved
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["i2"] = expected;
            scenario.ExpectedRegisters["a1"] = 0xFEDCBA98; // A1 preserved (not used by biconv)

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("biconv");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Rounded Conversion Scenarios

        private List<ComprehensiveTestScenario> GenerateConrScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // Rounded conversions: BYCONR, HCONR, WCONR, FCONR
            // These convert float to integer with rounding
            // Only generate for F data type (source is float), except FCONR which uses D

            switch (mnemonic)
            {
                case "wconr":
                    // F WCONR: float to word with rounding - only for F data type
                    if (dataType == "F")
                    {
                        // Use values where float bits != word bits
                        scenarios.Add(CreateWconrScenario(variant, 42.0f, 42, "fortytwo"));
                        scenarios.Add(CreateWconrScenario(variant, 100.0f, 100, "hundred"));
                    }
                    break;
                case "hconr":
                    // F HCONR: float to halfword with rounding - only for F data type
                    if (dataType == "F")
                    {
                        scenarios.Add(CreateHconrScenario(variant, 42.0f, 42, "fortytwo"));
                        scenarios.Add(CreateHconrScenario(variant, 100.0f, 100, "hundred"));
                    }
                    break;
                case "byconr":
                    // F BYCONR: float to byte with rounding - only for F data type
                    if (dataType == "F")
                    {
                        scenarios.Add(CreateByconrScenario(variant, 42.0f, 42, "fortytwo"));
                        scenarios.Add(CreateByconrScenario(variant, 100.0f, 100, "hundred"));
                    }
                    break;
                case "fconr":
                    // D FCONR: double to float with rounding - only for D data type
                    if (dataType == "D")
                    {
                        // Use values where double bits != float bits
                        scenarios.Add(CreateFconrScenario(variant, 42.0, 42.0f, "fortytwo"));
                        scenarios.Add(CreateFconrScenario(variant, 100.0, 100.0f, "hundred"));
                    }
                    break;
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreateWconrScenario(InstructionSpec variant, float input, int expected, string valueName)
        {
            // F WCONR A1,I1 - convert float in A1 to word in I1 with rounding
            string assembly = "F WCONR A1,I1";
            uint inputBits = FloatToBits(input);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"wconr_F_{valueName}",
                Category = "wconr",
                Assembly = assembly,
                DataType = "F",
                Mnemonic = "wconr",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["a1"] = inputBits;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, I1 contains rounded word result
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["i1"] = (uint)expected;

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("rounded");
            scenario.Tags.Add("wconr");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateHconrScenario(InstructionSpec variant, float input, int expected, string valueName)
        {
            // F HCONR A1,I1 - convert float to halfword with rounding
            string assembly = "F HCONR A1,I1";
            uint inputBits = FloatToBits(input);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"hconr_F_{valueName}",
                Category = "hconr",
                Assembly = assembly,
                DataType = "F",
                Mnemonic = "hconr",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["a1"] = inputBits;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, I1 contains rounded halfword result
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["i1"] = (uint)(expected & 0xFFFF);

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("rounded");
            scenario.Tags.Add("hconr");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateByconrScenario(InstructionSpec variant, float input, int expected, string valueName)
        {
            // F BYCONR A1,I1 - convert float to byte with rounding
            string assembly = "F BYCONR A1,I1";
            uint inputBits = FloatToBits(input);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"byconr_F_{valueName}",
                Category = "byconr",
                Assembly = assembly,
                DataType = "F",
                Mnemonic = "byconr",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["a1"] = inputBits;
            scenario.InitialRegisters["i1"] = 0;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, I1 contains rounded byte result
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["i1"] = (uint)(expected & 0xFF);

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("rounded");
            scenario.Tags.Add("byconr");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateFconrScenario(InstructionSpec variant, double input, float expected, string valueName)
        {
            // D FCONR A1,A2 - convert double in A1+E1 to float in A2 with rounding
            string assembly = "D FCONR A1,A2";
            var (inputLow, inputHigh) = DoubleToBits(input);
            uint expectedBits = FloatToBits(expected);

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"fconr_D_{valueName}",
                Category = "fconr",
                Assembly = assembly,
                DataType = "D",
                Mnemonic = "fconr",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            // D1 = A1:E1 with A1 the HIGH half and E1 the LOW half (Registers.cs).
            scenario.InitialRegisters["a1"] = inputHigh;
            scenario.InitialRegisters["e1"] = inputLow;
            scenario.InitialRegisters["a2"] = 0;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, A2 contains rounded float result
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["a2"] = expectedBits;

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("rounded");
            scenario.Tags.Add("fconr");
            scenario.Tags.Add("double");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Packed Word Conversion Scenarios

        private List<ComprehensiveTestScenario> GeneratePwconvScenarios(InstructionSpec variant, string dataType, string mnemonic)
        {
            var scenarios = new List<ComprehensiveTestScenario>();

            // PWCONV/WPCONV - only generate for W data type
            if (dataType != "W")
                return scenarios;

            // PWCONV: convert packed BCD to word (integer)
            // WPCONV: convert word to packed BCD
            // Use values where input != output (avoid 0 since 0x00 = 0)
            switch (mnemonic)
            {
                case "pwconv":
                    // Packed BCD 0x12 -> integer 12 (different representations)
                    // Packed BCD 0x42 -> integer 42
                    scenarios.Add(CreatePwconvScenarioWithResult(variant, 0x12, 12, "twelve"));
                    scenarios.Add(CreatePwconvScenarioWithResult(variant, 0x42, 42, "fortytwo"));
                    break;
                case "wpconv":
                    // Integer 12 -> Packed BCD 0x12 (different representations)
                    // Integer 42 -> Packed BCD 0x42
                    scenarios.Add(CreateWpconvScenarioWithResult(variant, 12, 0x12, "twelve"));
                    scenarios.Add(CreateWpconvScenarioWithResult(variant, 42, 0x42, "fortytwo"));
                    break;
            }

            return scenarios;
        }

        private ComprehensiveTestScenario CreatePwconvScenarioWithResult(InstructionSpec variant, uint packedInput, uint expectedWord, string valueName)
        {
            // W PWCONV I1,I2 - convert packed BCD in I1 to word in I2
            string assembly = "W PWCONV I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"pwconv_{valueName}",
                Category = "pwconv",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "pwconv",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = packedInput;
            scenario.InitialRegisters["i2"] = 0;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, I2 contains converted word
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["i2"] = expectedWord;

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("packed");
            scenario.Tags.Add("pwconv");

            scenario.GenerateId();
            return scenario;
        }

        private ComprehensiveTestScenario CreateWpconvScenarioWithResult(InstructionSpec variant, uint wordInput, uint expectedPacked, string valueName)
        {
            // W WPCONV I1,I2 - convert word in I1 to packed BCD in I2
            string assembly = "W WPCONV I1,I2";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"wpconv_{valueName}",
                Category = "wpconv",
                Assembly = assembly,
                DataType = "W",
                Mnemonic = "wpconv",
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = true,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["i1"] = wordInput;
            scenario.InitialRegisters["i2"] = 0;
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances, I2 contains packed BCD
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;
            scenario.ExpectedRegisters["i2"] = expectedPacked;

            scenario.Tags.Add("float");
            scenario.Tags.Add("conversion");
            scenario.Tags.Add("packed");
            scenario.Tags.Add("wpconv");

            scenario.GenerateId();
            return scenario;
        }

        #endregion

        #region Helper

        private ComprehensiveTestScenario CreateGenericFloatScenario(InstructionSpec variant, string dataType, string mnemonic)
        {
            // Fallback for unknown float instructions - at minimum validate PC
            string assembly = $"F {mnemonic.ToUpperInvariant()} A1";

            var scenario = new ComprehensiveTestScenario
            {
                Name = $"{mnemonic}_Default",
                Category = mnemonic,
                Assembly = assembly,
                DataType = "F",
                Mnemonic = mnemonic,
                InstructionClass = "FLOAT_MATH",
                VariantNumber = variant.VariantNumber,
                Opcode = variant.Opcode,
                ExpectedFlags = 0,
                ExpectedTrap = TrapType.None,
                ValidateNoTrap = false,
            };

            scenario.InitialRegisters["pc"] = DefaultPC;
            scenario.InitialRegisters["a1"] = FloatToBits(0.0f);
            scenario.InitialRegisters["st"] = 0;

            // Expected: PC advances (minimal validation for unknown instructions)
            scenario.ExpectedRegisters["pc"] = DefaultPC + SIZE_FLOAT;

            scenario.Tags.Add("float");
            scenario.Tags.Add("generic");

            scenario.GenerateId();
            return scenario;
        }

        #endregion
    }
}
