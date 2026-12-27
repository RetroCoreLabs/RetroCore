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
    /// Generates test scenarios for SHIFT class instructions
    /// Covers: shl (shift left logical), shr (shift right logical), sha (shift arithmetic)
    /// Format: W SHL I1, $count (4 bytes encoding)
    /// Positive count = left shift, Negative count = right shift
    /// </summary>
    public class ShiftGenerator : InstructionClassGenerator
    {
        public override string InstructionClass => "SHIFT";

        public override List<InstructionTestScenario> GenerateScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            switch (spec.Mnemonic.ToLower())
            {
                case "shl":
                    scenarios.AddRange(GenerateShlScenarios(spec));
                    break;
                case "shr":
                    scenarios.AddRange(GenerateShrScenarios(spec));
                    break;
                case "sha":
                    scenarios.AddRange(GenerateShaScenarios(spec));
                    break;
                case "pshift":
                    // PSHIFT is a more complex parallel shift - placeholder for now
                    break;
            }

            return scenarios;
        }

        #region SHL (Shift Left Logical) Scenarios

        private List<InstructionTestScenario> GenerateShlScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // Encoding: W SHL I1, $n => 4 bytes (AA FC D0 nn)
            // PC advances by 4 bytes

            // SHL by 1: 1 << 1 = 2
            scenarios.Add(CreateScenario(
                "SHL_ByOne",
                "Shift left by 1",
                "W", "REGISTER",
                "W SHL I1, $1",
                CreateInitialState(i1: 1),
                CreateFinalState(0x1004, i1: 2, st: 0)));

            // SHL by 4: 1 << 4 = 16
            scenarios.Add(CreateScenario(
                "SHL_ByFour",
                "Shift left by 4",
                "W", "REGISTER",
                "W SHL I1, $4",
                CreateInitialState(i1: 1),
                CreateFinalState(0x1004, i1: 16, st: 0)));

            // SHL zero by any amount - stays zero
            scenarios.Add(CreateScenario(
                "SHL_Zero",
                "Shift zero left (stays zero)",
                "W", "REGISTER",
                "W SHL I1, $8",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1004, i1: 0, st: TestValueSets.ST_ZERO)));

            // SHL by 0 - no change
            scenarios.Add(CreateScenario(
                "SHL_ByZero",
                "Shift left by 0 (no change)",
                "W", "REGISTER",
                "W SHL I1, $0",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1004, i1: 0x12345678, st: 0)));

            // SHL into sign bit: 0x40000000 << 1 = 0x80000000
            scenarios.Add(CreateScenario(
                "SHL_IntoSign",
                "Shift into sign bit",
                "W", "REGISTER",
                "W SHL I1, $1",
                CreateInitialState(i1: 0x40000000),
                CreateFinalState(0x1004, i1: 0x80000000, st: TestValueSets.ST_SIGN)));

            // SHL shift off high bits: 0x80000001 << 1 = 0x00000002
            scenarios.Add(CreateScenario(
                "SHL_Overflow",
                "Shift high bits out",
                "W", "REGISTER",
                "W SHL I1, $1",
                CreateInitialState(i1: 0x80000001),
                CreateFinalState(0x1004, i1: 0x00000002, st: 0)));

            return scenarios;
        }

        #endregion

        #region SHR (Shift Right Logical) Scenarios

        private List<InstructionTestScenario> GenerateShrScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // Encoding: W SHR I1, $n => 4 bytes (B0 FC D0 nn)
            // SHR: logical right shift, zeros fill in from left

            // SHR by 1: 2 >> 1 = 1
            scenarios.Add(CreateScenario(
                "SHR_ByOne",
                "Shift right by 1 (divide by 2)",
                "W", "REGISTER",
                "W SHR I1, $1",
                CreateInitialState(i1: 2),
                CreateFinalState(0x1004, i1: 1, st: 0)));

            // SHR by 4: 0x100 >> 4 = 0x10
            scenarios.Add(CreateScenario(
                "SHR_ByFour",
                "Shift right by 4",
                "W", "REGISTER",
                "W SHR I1, $4",
                CreateInitialState(i1: 0x100),
                CreateFinalState(0x1004, i1: 0x10, st: 0)));

            // SHR zero - stays zero
            scenarios.Add(CreateScenario(
                "SHR_Zero",
                "Shift zero right (stays zero)",
                "W", "REGISTER",
                "W SHR I1, $8",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1004, i1: 0, st: TestValueSets.ST_ZERO)));

            // SHR by 0 - no change
            scenarios.Add(CreateScenario(
                "SHR_ByZero",
                "Shift right by 0 (no change)",
                "W", "REGISTER",
                "W SHR I1, $0",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1004, i1: 0x12345678, st: 0)));

            // SHR high bit: 0x80000000 rotate right by 1 = 0x40000000
            // Bit 31 moves to bit 30, bit 0 (which is 0) wraps to bit 31
            scenarios.Add(CreateScenario(
                "SHR_HighBit",
                "Rotate high bit right (bit 0 wraps to MSB)",
                "W", "REGISTER",
                "W SHR I1, $1",
                CreateInitialState(i1: 0x80000000),
                CreateFinalState(0x1004, i1: 0x40000000, st: 0)));

            // SHR rotational: 1 rotate right by 1 = 0x80000000 (bit 0 wraps to bit 31)
            // Per ND-500 Reference Manual §10.26: SHR is ROTATIONAL shift, not logical
            scenarios.Add(CreateScenario(
                "SHR_RotateOne",
                "Rotate 1 right (bit wraps to MSB)",
                "W", "REGISTER",
                "W SHR I1, $1",
                CreateInitialState(i1: 1),
                CreateFinalState(0x1004, i1: 0x80000000, st: TestValueSets.ST_SIGN)));

            // SHR large rotation: 0x80000000 rotate right by 31 = 0x00000001
            // Bit 31 rotates 31 positions to bit 0
            // (Previously EMU-009: test incorrectly expected 0 but rotational shift preserves bits)
            scenarios.Add(CreateScenario(
                "SHR_LargeRotation",
                "Rotate MSB by 31 positions to LSB",
                "W", "REGISTER",
                "W SHR I1, $31",
                CreateInitialState(i1: 0x80000000),
                CreateFinalState(0x1004, i1: 0x00000001, st: 0)));

            // SHR multiple bits: 0x80000001 rotate right by 1 = 0xC0000000
            // Bit 0 (=1) wraps to bit 31, bit 31 (=1) moves to bit 30
            scenarios.Add(CreateScenario(
                "SHR_MultipleBits",
                "Rotate value with multiple bits set",
                "W", "REGISTER",
                "W SHR I1, $1",
                CreateInitialState(i1: 0x80000001),
                CreateFinalState(0x1004, i1: 0xC0000000, st: TestValueSets.ST_SIGN)));

            return scenarios;
        }

        #endregion

        #region SHA (Shift Arithmetic) Scenarios

        private List<InstructionTestScenario> GenerateShaScenarios(InstructionSpec spec)
        {
            var scenarios = new List<InstructionTestScenario>();

            // Encoding: W SHA I1, $n => 4 bytes (AD FC D0 nn)
            // SHA: arithmetic shift - preserves sign bit on right shift

            // SHA left by 1: 1 << 1 = 2
            scenarios.Add(CreateScenario(
                "SHA_LeftByOne",
                "Arithmetic shift left by 1",
                "W", "REGISTER",
                "W SHA I1, $1",
                CreateInitialState(i1: 1),
                CreateFinalState(0x1004, i1: 2, st: 0)));

            // SHA left by 4: 1 << 4 = 16
            scenarios.Add(CreateScenario(
                "SHA_LeftByFour",
                "Arithmetic shift left by 4",
                "W", "REGISTER",
                "W SHA I1, $4",
                CreateInitialState(i1: 1),
                CreateFinalState(0x1004, i1: 16, st: 0)));

            // SHA zero - stays zero
            scenarios.Add(CreateScenario(
                "SHA_Zero",
                "Arithmetic shift zero (stays zero)",
                "W", "REGISTER",
                "W SHA I1, $8",
                CreateInitialState(i1: 0),
                CreateFinalState(0x1004, i1: 0, st: TestValueSets.ST_ZERO)));

            // SHA by 0 - no change
            scenarios.Add(CreateScenario(
                "SHA_ByZero",
                "Arithmetic shift by 0 (no change)",
                "W", "REGISTER",
                "W SHA I1, $0",
                CreateInitialState(i1: 0x12345678),
                CreateFinalState(0x1004, i1: 0x12345678, st: 0)));

            // SHA negative left: keep sign, shift value
            // -100 (0xFFFFFF9C) << 1 = -200 (0xFFFFFF38)
            scenarios.Add(CreateScenario(
                "SHA_NegativeLeft",
                "Arithmetic shift negative left",
                "W", "REGISTER",
                "W SHA I1, $1",
                CreateInitialState(i1: 0xFFFFFF9C), // -100
                CreateFinalState(0x1004, i1: 0xFFFFFF38, st: TestValueSets.ST_SIGN))); // -200

            return scenarios;
        }

        #endregion
    }
}
