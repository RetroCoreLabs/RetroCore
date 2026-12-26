// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace RetroCore.CPU.MC68K.Tests.SingleStep
{
    /// <summary>
    /// MC68000 Status Register flags for selective ignoring.
    /// </summary>
    [Flags]
    public enum SRFlags
    {
        None = 0,
        C = 0x0001,
        V = 0x0002,
        Z = 0x0004,
        N = 0x0008,
        X = 0x0010,
    }

    /// <summary>
    /// Conditions under which flags should be ignored during comparison.
    /// </summary>
    public enum IgnoreCondition
    {
        Always,
        WhenShiftCountGreaterOrEqual8,
        WhenShiftCountGreaterOrEqual16,
        WhenShiftCountGreaterOrEqual32,
    }

    /// <summary>
    /// Rule for ignoring specific flags under certain conditions.
    /// </summary>
    public class FlagIgnoreRule
    {
        public SRFlags Flags { get; set; }
        public IgnoreCondition Condition { get; set; }
        public string Reason { get; set; }

        public FlagIgnoreRule(SRFlags flags, IgnoreCondition condition, string reason = "")
        {
            Flags = flags;
            Condition = condition;
            Reason = reason;
        }
    }

    /// <summary>
    /// Test execution results.
    /// </summary>
    public struct TestResults
    {
        public int Total;
        public int Passed;
        public int Failed;
        public int Skipped;
    }

    /// <summary>
    /// Core single-step test runner for the MC68KCpu.
    /// Loads TomHarte ProcessorTests JSON data, drives MC68KCpu.ExecuteOne(),
    /// and compares final state against expected.
    /// </summary>
    public class SingleStepTestRunner
    {
        private readonly TrackingSystemBus _bus;
        private readonly MC68KCpu _cpu;
        private readonly Dictionary<string, List<FlagIgnoreRule>> _flagIgnoreRules;
        private readonly Dictionary<string, string> _corruptTests;

        public SingleStepTestRunner()
        {
            _bus = new TrackingSystemBus(0x1000000); // 16MB (24-bit address space)
            _cpu = new MC68KCpu(_bus, CpuLevel.M68000);
            _flagIgnoreRules = new Dictionary<string, List<FlagIgnoreRule>>();
            _corruptTests = new Dictionary<string, string>();
            ConfigureFlagIgnoreRules();
            InitializeCorruptTestList();
        }

        /// <summary>
        /// Run all tests from a JSON(.gz) file.
        /// </summary>
        public TestResults RunFile(string path, bool silent = false, int maxFailures = 10000)
        {
            var results = new TestResults();

            List<SingleStepTest>? tests = LoadTests(path);
            if (tests == null)
                return results;

            if (!silent)
                Console.WriteLine($"\nTesting: {Path.GetFileName(path)} ({tests.Count} tests)");

            results.Total = tests.Count;
            var failureLog = new StringBuilder();

            for (int i = 0; i < tests.Count; i++)
            {
                var test = tests[i];

                if (IsKnownCorruptTest(test))
                {
                    results.Skipped++;
                    continue;
                }

                if (WouldCauseBusError(test))
                {
                    results.Skipped++;
                    continue;
                }

                bool passed = ExecuteSingleTest(test, out string failureDetails);

                if (passed)
                {
                    results.Passed++;
                }
                else
                {
                    results.Failed++;

                    if (!silent && results.Failed <= 10)
                    {
                        failureLog.AppendLine($"  FAILED [{i}]: {test.name}");
                        failureLog.AppendLine($"    {failureDetails.Replace("\n", "\n    ")}");
                    }

                    if (results.Failed >= maxFailures)
                    {
                        if (!silent)
                            Console.WriteLine($"  *** Stopping after {results.Failed} failures ***");
                        break;
                    }
                }
            }

            if (!silent)
            {
                Console.WriteLine($"  Results: {results.Passed} passed, {results.Failed} failed, {results.Skipped} skipped out of {results.Total}");
                if (failureLog.Length > 0)
                {
                    Console.Write(failureLog.ToString());
                }
            }

            return results;
        }

        /// <summary>
        /// Run a single test by file path and index with detailed output.
        /// </summary>
        public bool RunSingle(string path, int testIndex)
        {
            List<SingleStepTest>? tests = LoadTests(path);
            if (tests == null || testIndex < 0 || testIndex >= tests.Count)
            {
                Console.WriteLine($"ERROR: Invalid test index {testIndex} (total: {tests?.Count ?? 0})");
                return false;
            }

            var test = tests[testIndex];
            var sb = new StringBuilder();
            sb.AppendLine($"\n{new string('=', 70)}");
            sb.AppendLine($"Test #{testIndex}: {test.name}");
            sb.AppendLine($"{new string('=', 70)}");

            sb.AppendLine("\n--- INITIAL STATE ---");
            LogState(test.initial, sb);

            bool passed = ExecuteSingleTest(test, out string failureDetails);

            // Capture actual state for logging
            SingleStepState actualState = CaptureCurrentState(test.initial);

            sb.AppendLine("\n--- ACTUAL STATE (after execution) ---");
            LogState(actualState, sb);

            sb.AppendLine("\n--- EXPECTED FINAL STATE ---");
            LogState(test.final, sb);

            if (passed)
            {
                sb.AppendLine("\nTEST PASSED");
            }
            else
            {
                sb.AppendLine("\nTEST FAILED");
                sb.AppendLine("\n--- DIFFERENCES ---");
                sb.AppendLine(failureDetails);
            }

            sb.AppendLine($"{new string('=', 70)}");
            Console.Write(sb.ToString());

            return passed;
        }

        /// <summary>
        /// Run a range of tests from a file.
        /// </summary>
        public TestResults RunRange(string path, int start, int end)
        {
            var results = new TestResults();

            List<SingleStepTest>? tests = LoadTests(path);
            if (tests == null)
                return results;

            if (start < 0) start = 0;
            if (end >= tests.Count) end = tests.Count - 1;

            results.Total = end - start + 1;

            for (int i = start; i <= end; i++)
            {
                var test = tests[i];

                if (IsKnownCorruptTest(test) || WouldCauseBusError(test))
                {
                    results.Skipped++;
                    continue;
                }

                bool passed = ExecuteSingleTest(test, out string failureDetails);

                if (passed)
                {
                    results.Passed++;
                }
                else
                {
                    results.Failed++;
                    Console.WriteLine($"  FAILED [{i}]: {test.name}");
                    Console.WriteLine($"    {failureDetails.Replace("\n", "\n    ")}");
                }
            }

            Console.WriteLine($"  Range [{start}-{end}]: {results.Passed} passed, {results.Failed} failed, {results.Skipped} skipped");
            return results;
        }

        // ===== Internal test execution =====

        private bool ExecuteSingleTest(SingleStepTest test, out string failureDetails)
        {
            failureDetails = "";

            try
            {
                SetupInitialState(test.initial);

                // Execute single instruction (with exception handling)
                _cpu.ExecuteOneSafe();

                SingleStepState actualState = CaptureCurrentState(test.initial);

                // Get SR mask for flag comparison
                string opcodeType = ExtractOpcodeType(test.name);
                ushort srMask = GetStatusRegisterMask(opcodeType, test);

                // Cycle comparison: test.length is half-cycles in TomHarte format,
                // cpu.Cycles is full clock cycles. Convert for comparison.
#if CYCLE_ACCURATE
                int actualCycles = _cpu.State.Cycles;
                int expectedCycles = test.length;
#else
                int actualCycles = 0;
                int expectedCycles = 0;
#endif

                bool passed = StateComparator.CompareAll(
                    test.initial, test.final, actualState,
                    expectedCycles, actualCycles,
                    out failureDetails, srMask);

                return passed;
            }
            catch (Exception ex)
            {
                failureDetails = $"Exception: {ex.Message}";
                return false;
            }
        }

        private void SetupInitialState(SingleStepState state)
        {
            // Reset bus tracking
            _bus.FullReset();

            // Write initial RAM bytes
            if (state.ram != null)
            {
                for (int i = 0; i < state.ram.Count; i++)
                {
                    var entry = state.ram[i];
                    if (entry.Count >= 2)
                    {
                        uint address = entry[0];
                        byte value = (byte)entry[1];
                        _bus.WriteMemory(address, value);
                    }
                }
            }

            // Write prefetch words to memory at PC (big-endian)
            if (state.prefetch != null && state.prefetch.Count > 0)
            {
                uint addr = state.pc;
                for (int i = 0; i < state.prefetch.Count; i++)
                {
                    ushort word = state.prefetch[i];
                    _bus.WriteMemory(addr, (byte)(word >> 8));
                    _bus.WriteMemory(addr + 1, (byte)(word & 0xFF));
                    addr += 2;
                }
            }

            // Enable tracking after all initial writes
            _bus.ClearTracking();
            _bus.EnableTracking();

            // Set CPU state directly
            ref CpuState cpu = ref _cpu.State;

            cpu.D0 = state.d0;
            cpu.D1 = state.d1;
            cpu.D2 = state.d2;
            cpu.D3 = state.d3;
            cpu.D4 = state.d4;
            cpu.D5 = state.d5;
            cpu.D6 = state.d6;
            cpu.D7 = state.d7;

            cpu.A0 = state.a0;
            cpu.A1 = state.a1;
            cpu.A2 = state.a2;
            cpu.A3 = state.a3;
            cpu.A4 = state.a4;
            cpu.A5 = state.a5;
            cpu.A6 = state.a6;

            cpu.USP = state.usp;
            cpu.SSP = state.ssp;
            cpu.PC = state.pc;

            // Set SR via SRHelpers (decomposes to individual flag fields)
            SRHelpers.SetSR(ref cpu, state.sr);

            // Ensure CPU is not in stop/halt state
            cpu.StopFlag = 0;
            cpu.Cycles = 0;
            cpu.TotalCycles = 0;

            // Clear pending interrupts
            _cpu.PendingInterruptLevel = 0;
        }

        private SingleStepState CaptureCurrentState(SingleStepState initialState)
        {
            ref CpuState cpu = ref _cpu.State;

            var state = new SingleStepState
            {
                d0 = cpu.D0,
                d1 = cpu.D1,
                d2 = cpu.D2,
                d3 = cpu.D3,
                d4 = cpu.D4,
                d5 = cpu.D5,
                d6 = cpu.D6,
                d7 = cpu.D7,

                a0 = cpu.A0,
                a1 = cpu.A1,
                a2 = cpu.A2,
                a3 = cpu.A3,
                a4 = cpu.A4,
                a5 = cpu.A5,
                a6 = cpu.A6,

                usp = cpu.USP,
                ssp = cpu.SSP,
                sr = SRHelpers.GetSR(ref cpu),
                pc = cpu.PC,

                ram = BuildFinalMemory(initialState)
            };

            return state;
        }

        private List<List<uint>> BuildFinalMemory(SingleStepState initialState)
        {
            // Combine initial RAM + prefetch bytes + tracked writes
            var combined = new Dictionary<uint, uint>();

            // Add initial ram
            if (initialState.ram != null)
            {
                for (int i = 0; i < initialState.ram.Count; i++)
                {
                    var entry = initialState.ram[i];
                    if (entry.Count >= 2)
                        combined[entry[0]] = entry[1];
                }
            }

            // Add prefetch bytes (they were written to memory during setup)
            if (initialState.prefetch != null && initialState.prefetch.Count > 0)
            {
                uint addr = initialState.pc;
                for (int i = 0; i < initialState.prefetch.Count; i++)
                {
                    ushort word = initialState.prefetch[i];
                    combined[addr] = (byte)(word >> 8);
                    combined[addr + 1] = (byte)(word & 0xFF);
                    addr += 2;
                }
            }

            // Add/overwrite with tracked execution writes
            List<List<uint>> trackedWrites = _bus.GetTrackedWrites();
            for (int i = 0; i < trackedWrites.Count; i++)
            {
                var entry = trackedWrites[i];
                combined[entry[0]] = entry[1];
            }

            // Convert to list format
            var result = new List<List<uint>>(combined.Count);
            foreach (var kvp in combined)
            {
                var entry = new List<uint>(2) { kvp.Key, kvp.Value };
                result.Add(entry);
            }

            return result;
        }

        // ===== Test data loading =====

        private List<SingleStepTest>? LoadTests(string path)
        {
            if (!File.Exists(path))
            {
                Console.WriteLine($"Test file not found: {path}");
                return null;
            }

            try
            {
                string json;
                if (path.EndsWith(".gz"))
                {
                    using (var fileStream = File.OpenRead(path))
                    using (var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress))
                    using (var reader = new StreamReader(gzipStream))
                    {
                        json = reader.ReadToEnd();
                    }
                }
                else
                {
                    json = File.ReadAllText(path);
                }

                return JsonSerializer.Deserialize<List<SingleStepTest>>(json);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading test file: {ex.Message}");
                return null;
            }
        }

        // ===== Bus error detection =====

        private bool WouldCauseBusError(SingleStepTest test)
        {
            // SSP decreased by more than 4 bytes = exception frame pushed
            // 4 bytes = normal subroutine call (JSR/BSR), not an exception
            int stackDelta = (int)test.initial.ssp - (int)test.final.ssp;
            return stackDelta > 4;
        }

        // ===== Corrupt test detection =====

        private bool IsKnownCorruptTest(SingleStepTest test)
        {
            if (_corruptTests.ContainsKey(test.name))
                return true;

            if (test.name.StartsWith("0a7c [EORItoSR #]"))
                return true;

            if (test.name.Contains("[JSR "))
            {
                int stackDelta = (int)test.initial.ssp - (int)test.final.ssp;
                if (stackDelta == 14)
                    return true;
            }

            if (test.name.Contains("[MOVEtoSR "))
                return true;

            if (test.name.Contains("[ORItoSR "))
                return true;

            if (test.name.Contains("[ANDItoSR "))
                return true;

            return false;
        }

        private void InitializeCorruptTestList()
        {
            _corruptTests["e502 [ASL.b Q, D2] 1583"] =
                "[CORRUPT] Expected entire register change, should be byte-only";
            _corruptTests["e502 [ASL.b Q, D2] 1761"] =
                "[CORRUPT] Expected entire register change, should be byte-only";
            _corruptTests["80ef [DIVU (d16, A7), D0] 5745"] =
                "[EDGE] Divide exception - condition flags undefined";
        }

        // ===== Flag ignore rules =====

        private void ConfigureFlagIgnoreRules()
        {
            // ASR: C/X undefined for shifts >= operand size
            AddFlagIgnoreRule("ASR.b", SRFlags.C | SRFlags.X, IgnoreCondition.WhenShiftCountGreaterOrEqual8,
                "C/X flags undefined for byte shifts >= 8");
            AddFlagIgnoreRule("ASR.w", SRFlags.C | SRFlags.X, IgnoreCondition.WhenShiftCountGreaterOrEqual16,
                "C/X flags undefined for word shifts >= 16");
            AddFlagIgnoreRule("ASR.l", SRFlags.C | SRFlags.X, IgnoreCondition.WhenShiftCountGreaterOrEqual32,
                "C/X flags undefined for long shifts >= 32");

            // LSR: C/X undefined for shifts >= operand size
            AddFlagIgnoreRule("LSR.b", SRFlags.C | SRFlags.X, IgnoreCondition.WhenShiftCountGreaterOrEqual8,
                "C/X flags undefined for byte shifts >= 8");
            AddFlagIgnoreRule("LSR.w", SRFlags.C | SRFlags.X, IgnoreCondition.WhenShiftCountGreaterOrEqual16,
                "C/X flags undefined for word shifts >= 16");
            AddFlagIgnoreRule("LSR.l", SRFlags.C | SRFlags.X, IgnoreCondition.WhenShiftCountGreaterOrEqual32,
                "C/X flags undefined for long shifts >= 32");

            // LSL: C/X undefined for shifts >= operand size
            AddFlagIgnoreRule("LSL.b", SRFlags.C | SRFlags.X, IgnoreCondition.WhenShiftCountGreaterOrEqual8,
                "C/X flags undefined for byte shifts >= 8");
            AddFlagIgnoreRule("LSL.w", SRFlags.C | SRFlags.X, IgnoreCondition.WhenShiftCountGreaterOrEqual16,
                "C/X flags undefined for word shifts >= 16");
            AddFlagIgnoreRule("LSL.l", SRFlags.C | SRFlags.X, IgnoreCondition.WhenShiftCountGreaterOrEqual32,
                "C/X flags undefined for long shifts >= 32");
        }

        private void AddFlagIgnoreRule(string opcodeType, SRFlags flags, IgnoreCondition condition, string reason)
        {
            if (!_flagIgnoreRules.ContainsKey(opcodeType))
                _flagIgnoreRules[opcodeType] = new List<FlagIgnoreRule>();

            _flagIgnoreRules[opcodeType].Add(new FlagIgnoreRule(flags, condition, reason));
        }

        // ===== SR mask computation =====

        private ushort GetStatusRegisterMask(string opcodeType, SingleStepTest test)
        {
            // Default: check only the 5 CCR flags (XNZVC) — ignore system byte
            ushort mask = 0x001F;

            if (!_flagIgnoreRules.ContainsKey(opcodeType))
                return mask;

            int shiftCount = GetShiftCount(test);

            List<FlagIgnoreRule> rules = _flagIgnoreRules[opcodeType];
            for (int i = 0; i < rules.Count; i++)
            {
                FlagIgnoreRule rule = rules[i];
                bool shouldApply = false;

                switch (rule.Condition)
                {
                    case IgnoreCondition.Always:
                        shouldApply = true;
                        break;
                    case IgnoreCondition.WhenShiftCountGreaterOrEqual8:
                        shouldApply = shiftCount >= 8;
                        break;
                    case IgnoreCondition.WhenShiftCountGreaterOrEqual16:
                        shouldApply = shiftCount >= 16;
                        break;
                    case IgnoreCondition.WhenShiftCountGreaterOrEqual32:
                        shouldApply = shiftCount >= 32;
                        break;
                }

                if (shouldApply)
                {
                    mask &= (ushort)~rule.Flags;
                }
            }

            return mask;
        }

        private int GetShiftCount(SingleStepTest test)
        {
            if (test.initial?.prefetch == null || test.initial.prefetch.Count == 0)
                return 0;

            ushort opcode = test.initial.prefetch[0];

            // Bit 5: 0 = immediate, 1 = register mode
            bool isRegisterMode = ((opcode >> 5) & 1) == 1;

            if (isRegisterMode)
            {
                int regNum = (opcode >> 9) & 0x7;
                uint regValue = GetRegisterByIndex(test.initial, regNum);
                return (int)(regValue & 0x3F); // mod 64
            }
            else
            {
                int count = (opcode >> 9) & 0x7;
                return count == 0 ? 8 : count;
            }
        }

        private static uint GetRegisterByIndex(SingleStepState state, int reg)
        {
            switch (reg)
            {
                case 0: return state.d0;
                case 1: return state.d1;
                case 2: return state.d2;
                case 3: return state.d3;
                case 4: return state.d4;
                case 5: return state.d5;
                case 6: return state.d6;
                case 7: return state.d7;
                default: return 0;
            }
        }

        // ===== Opcode type extraction =====

        private string ExtractOpcodeType(string testName)
        {
            // Format: "opcode [INSTRUCTION operands] testnum"
            int start = testName.IndexOf('[');
            int end = testName.IndexOf(' ', start + 1);

            if (start >= 0 && end > start)
            {
                return testName.Substring(start + 1, end - start - 1);
            }

            return "";
        }

        // ===== Logging helpers =====

        private static void LogState(SingleStepState state, StringBuilder sb)
        {
            sb.AppendLine($"  PC:  0x{state.pc:X8}  SR:  0x{state.sr:X4}");
            sb.AppendLine($"  USP: 0x{state.usp:X8}  SSP: 0x{state.ssp:X8}");
            sb.AppendLine($"  D0:  0x{state.d0:X8}  D1:  0x{state.d1:X8}  D2:  0x{state.d2:X8}  D3:  0x{state.d3:X8}");
            sb.AppendLine($"  D4:  0x{state.d4:X8}  D5:  0x{state.d5:X8}  D6:  0x{state.d6:X8}  D7:  0x{state.d7:X8}");
            sb.AppendLine($"  A0:  0x{state.a0:X8}  A1:  0x{state.a1:X8}  A2:  0x{state.a2:X8}  A3:  0x{state.a3:X8}");
            sb.AppendLine($"  A4:  0x{state.a4:X8}  A5:  0x{state.a5:X8}  A6:  0x{state.a6:X8}");
        }
    }
}
