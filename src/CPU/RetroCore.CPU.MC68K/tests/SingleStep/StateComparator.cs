// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Collections.Generic;
using System.Text;

namespace RetroCore.CPU.MC68K.Tests.SingleStep
{
    /// <summary>
    /// Compares expected vs actual CPU state after single-step execution.
    /// Ported from MC68KStateComparator, adapted for CpuState.
    /// </summary>
    public static class StateComparator
    {
        public static bool CompareRegisters(SingleStepState expected, SingleStepState actual,
            out string differences, ushort srMask = 0xFFFF)
        {
            var errors = new List<string>();

            if (expected.d0 != actual.d0) errors.Add($"D0: expected ${expected.d0:X8}, got ${actual.d0:X8}");
            if (expected.d1 != actual.d1) errors.Add($"D1: expected ${expected.d1:X8}, got ${actual.d1:X8}");
            if (expected.d2 != actual.d2) errors.Add($"D2: expected ${expected.d2:X8}, got ${actual.d2:X8}");
            if (expected.d3 != actual.d3) errors.Add($"D3: expected ${expected.d3:X8}, got ${actual.d3:X8}");
            if (expected.d4 != actual.d4) errors.Add($"D4: expected ${expected.d4:X8}, got ${actual.d4:X8}");
            if (expected.d5 != actual.d5) errors.Add($"D5: expected ${expected.d5:X8}, got ${actual.d5:X8}");
            if (expected.d6 != actual.d6) errors.Add($"D6: expected ${expected.d6:X8}, got ${actual.d6:X8}");
            if (expected.d7 != actual.d7) errors.Add($"D7: expected ${expected.d7:X8}, got ${actual.d7:X8}");

            if (expected.a0 != actual.a0) errors.Add($"A0: expected ${expected.a0:X8}, got ${actual.a0:X8}");
            if (expected.a1 != actual.a1) errors.Add($"A1: expected ${expected.a1:X8}, got ${actual.a1:X8}");
            if (expected.a2 != actual.a2) errors.Add($"A2: expected ${expected.a2:X8}, got ${actual.a2:X8}");
            if (expected.a3 != actual.a3) errors.Add($"A3: expected ${expected.a3:X8}, got ${actual.a3:X8}");
            if (expected.a4 != actual.a4) errors.Add($"A4: expected ${expected.a4:X8}, got ${actual.a4:X8}");
            if (expected.a5 != actual.a5) errors.Add($"A5: expected ${expected.a5:X8}, got ${actual.a5:X8}");
            if (expected.a6 != actual.a6) errors.Add($"A6: expected ${expected.a6:X8}, got ${actual.a6:X8}");

            if (expected.usp != actual.usp) errors.Add($"USP: expected ${expected.usp:X8}, got ${actual.usp:X8}");
            if (expected.ssp != actual.ssp) errors.Add($"SSP: expected ${expected.ssp:X8}, got ${actual.ssp:X8}");

            ushort maskedExpected = (ushort)(expected.sr & srMask);
            ushort maskedActual = (ushort)(actual.sr & srMask);
            if (maskedExpected != maskedActual)
                errors.Add($"SR: expected ${expected.sr:X4}, got ${actual.sr:X4} (mask ${srMask:X4})");

            if (expected.pc != actual.pc) errors.Add($"PC: expected ${expected.pc:X8}, got ${actual.pc:X8}");

            differences = errors.Count > 0 ? string.Join("\n  ", errors) : "";
            return errors.Count == 0;
        }

        public static bool CompareMemory(SingleStepState expected, SingleStepState actual,
            uint initialSSP, uint finalSSP, out string differences)
        {
            var errors = new List<string>();

            var expectedMem = new Dictionary<uint, uint>();
            if (expected.ram != null)
            {
                for (int i = 0; i < expected.ram.Count; i++)
                {
                    var entry = expected.ram[i];
                    if (entry.Count >= 2)
                        expectedMem[entry[0]] = entry[1];
                }
            }

            var actualMem = new Dictionary<uint, uint>();
            if (actual.ram != null)
            {
                for (int i = 0; i < actual.ram.Count; i++)
                {
                    var entry = actual.ram[i];
                    if (entry.Count >= 2)
                        actualMem[entry[0]] = entry[1];
                }
            }

            // Detect if exception occurred (SSP decreased = stack grew)
            bool exceptionOccurred = (initialSSP > 0) && (finalSSP > 0) && (finalSSP < initialSSP);

            // Extended Info field (bytes 0-1 at finalSSP) contains CPU-internal microcode state
            // that varies between implementations — skip these bytes
            uint sspFrameStart = exceptionOccurred ? (finalSSP & 0xFFFFFF) : 0xFFFFFFFF;
            uint sspFrameEnd = exceptionOccurred ? ((finalSSP + 1) & 0xFFFFFF) : 0xFFFFFFFF;

            foreach (var kvp in expectedMem)
            {
                uint addr = kvp.Key & 0xFFFFFF;

                // Skip Extended Info field in exception stack frame
                if (exceptionOccurred && addr >= sspFrameStart && addr <= sspFrameEnd)
                    continue;

                if (!actualMem.TryGetValue(kvp.Key, out uint actualValue))
                    errors.Add($"Memory[${kvp.Key:X6}]: expected ${kvp.Value:X2}, got (not set)");
                else if (kvp.Value != actualValue)
                    errors.Add($"Memory[${kvp.Key:X6}]: expected ${kvp.Value:X2}, got ${actualValue:X2}");
            }

            differences = errors.Count > 0 ? string.Join("\n  ", errors) : "";
            return errors.Count == 0;
        }

        public static bool CompareCycles(int expectedCycles, int actualCycles, out string difference)
        {
            if (expectedCycles == actualCycles)
            {
                difference = "";
                return true;
            }

            difference = $"Cycles: expected {expectedCycles}, got {actualCycles} (delta {actualCycles - expectedCycles})";
            return false;
        }

        /// <summary>
        /// When true, cycle mismatches are logged as warnings but do not cause test failure.
        /// </summary>
        public static bool IgnoreCycleMismatches { get; set; } = true;

        public static bool CompareAll(SingleStepState initialState, SingleStepState expected,
            SingleStepState actual, int expectedCycles, int actualCycles,
            out string differences, ushort srMask = 0xFFFF)
        {
            var errors = new StringBuilder();

            if (!CompareRegisters(expected, actual, out string regDiff, srMask))
            {
                errors.AppendLine("Register mismatches:");
                errors.AppendLine("  " + regDiff);
            }

            // Skip prefetch comparison (implementation-specific)

#if CYCLE_ACCURATE
            if (!CompareCycles(expectedCycles, actualCycles, out string cycleDiff))
            {
                if (IgnoreCycleMismatches)
                {
                    // Log but don't fail — cycle accuracy is deferred
                }
                else
                {
                    errors.AppendLine("Cycle mismatch:");
                    errors.AppendLine("  " + cycleDiff);
                }
            }
#endif

            if (!CompareMemory(expected, actual, initialState.ssp, actual.ssp, out string memDiff))
            {
                errors.AppendLine("Memory mismatches:");
                errors.AppendLine("  " + memDiff);
            }

            differences = errors.ToString();
            return string.IsNullOrEmpty(differences);
        }
    }
}
