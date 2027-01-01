//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text.Json;

namespace RetroCore.CPU.MOS6502.Tests.SingleStep
{
    /// <summary>
    /// Single-step test runner — loads one opcode's JSON, drives the NuGet
    /// <see cref="CpuMOS6502"/> through each test case, compares final state.
    ///
    /// Differences from the legacy <c>OpcodeTester6502</c>:
    /// <list type="bullet">
    /// <item><description>Uses the canonical NuGet 6502 (`CpuMOS6502`) + the shared `TestBus6502` flat-RAM bus.</description></item>
    /// <item><description><c>System.Text.Json</c> instead of Newtonsoft.</description></item>
    /// <item><description><see cref="CpuBase.IDebuggerHost"/> stays null — zero hot-path BP overhead while the corpus runs.</description></item>
    /// </list>
    /// </summary>
    public sealed class SingleStepTestRunner
    {
        private readonly TestBus6502 _bus;
        private readonly CpuMOS6502 _cpu;
        private readonly MOS6502Registers _regs;

        /// <summary>
        /// Construct a runner with its own bus + CPU for the given silicon variant.
        /// Each test case resets memory + registers via the test data, so a single
        /// instance is reusable across hundreds of thousands of cases.
        /// </summary>
        /// <param name="cpuLevel">
        /// Which 6502 variant to drive — <see cref="CpuLevel6502.NMOS"/> for the
        /// SingleStepTests/65x02 <c>6502/v1</c> corpus, <see cref="CpuLevel6502.CMOS_65C02"/>
        /// for the <c>wdc65c02/v1</c> corpus. The variant selects the dispatch table
        /// (so e.g. opcode $89 BIT #imm is a real instruction on CMOS, a NOP on NMOS)
        /// and the decimal-mode flag semantics.
        /// </param>
        /// <param name="busClocked">
        /// True to run the CPU bus-clocked (<see cref="CpuMOS6502.AttachBusClock"/>), with a clock
        /// that never holds RDY low.
        /// </param>
        public SingleStepTestRunner(CpuLevel6502 cpuLevel = CpuLevel6502.NMOS, bool busClocked = false)
        {
            _bus = new TestBus6502();
            _cpu = new CpuMOS6502(_bus, cpuLevel);
            if (busClocked)
            {
                _cpu.AttachBusClock(new TestBusClock());
            }
            _regs = _cpu.Registers;
        }

        /// <summary>Run every case in <paramref name="filePath"/>, returning aggregate stats.</summary>
        /// <param name="filePath">Path to a Tom Harte opcode JSON (e.g. <c>a9.json</c>).</param>
        /// <param name="maxTests">Cap on cases to run — defaults to all (~10000 per file).</param>
        /// <param name="validateCycles">When true, also compare each case's per-cycle bus trace against the JSON <c>cycles</c> array (recorded counts go into the cycle-specific counters).</param>
        public TestResults6502 RunTestFile(string filePath, int maxTests = int.MaxValue, bool validateCycles = false)
        {
            TestResults6502 results = new TestResults6502();
            if (!File.Exists(filePath)) return results;

            string json = File.ReadAllText(filePath);
            SingleStepTest6502[]? cases = JsonSerializer.Deserialize<SingleStepTest6502[]>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (cases == null || cases.Length == 0) return results;

            int count = Math.Min(cases.Length, maxTests);
            results.TotalTests = count;
            for (int i = 0; i < count; i++)
            {
                SingleStepTest6502 t = cases[i];
                string? err = RunSingleTest(t, validateCycles, out string? cycleErr);
                if (err == null) results.RecordPass();
                else results.AddFailure(t.Name, err);

                if (validateCycles)
                {
                    if (cycleErr == null) results.RecordCyclePass();
                    else results.AddCycleFailure(t.Name, cycleErr);
                }
            }
            return results;
        }

        /// <summary>Run a single case (state only). Returns <see langword="null"/> on pass; an error message on fail.</summary>
        public string? RunSingleTest(SingleStepTest6502 test) => RunSingleTest(test, false, out _);

        /// <summary>
        /// Run a single case. Returns <see langword="null"/> on state-pass; an error
        /// message on state-fail. When <paramref name="validateCycles"/> is true,
        /// <paramref name="cycleError"/> is set to <see langword="null"/> when the
        /// per-cycle bus trace matches the JSON <c>cycles</c> array, or a description
        /// of the first divergence otherwise.
        /// </summary>
        public string? RunSingleTest(SingleStepTest6502 test, bool validateCycles, out string? cycleError)
        {
            cycleError = null;
            try
            {
                // Wipe RAM. 64 KB Array.Clear is microseconds; cheaper than
                // tracking dirty addresses per test.
                Array.Clear(_bus.Memory, 0, _bus.Memory.Length);
                _regs.ResetRegs();

                SetupInitialState(test.Initial);
                _cpu.ClearStopMode();

                // Record the per-cycle bus activity while the instruction runs so we
                // can compare it to the reference "cycles" array.
                if (validateCycles)
                {
                    _bus.Trace.Clear();
                    _bus.Recording = true;
                }

                int reportedCycles = _cpu.ExecuteOne();

                if (validateCycles)
                {
                    _bus.Recording = false;
                    cycleError = ValidateCycles(test);
                }

                // The cycle count the CPU reports is what every machine's clock runs on, so it
                // must equal the number of bus cycles the reference records for the instruction.
                // A JAM opcode never finishes: the chip hangs, and the reference simply stops
                // recording after 11 cycles of the hang, so there is no length to compare.
                bool jammed = (_regs.State.stopMode & (RetroCore.CPU.Base.StopMode.STOP | RetroCore.CPU.Base.StopMode.CRASHED)) != 0;
                if (!jammed && reportedCycles != test.Cycles.Count)
                {
                    return "reported cycles: expected " + test.Cycles.Count + ", the CPU said " + reportedCycles;
                }

                return ValidateFinalState(test.Final);
            }
            catch (Exception ex)
            {
                _bus.Recording = false;
                return "Exception: " + ex.Message;
            }
        }

        // Compare the recorded byte-level bus trace against the Tom Harte "cycles"
        // array. Each reference entry is [address, value, "read"|"write"]. Returns
        // null on an exact match, else a description of the first divergence.
        private string? ValidateCycles(SingleStepTest6502 test)
        {
            System.Collections.Generic.List<System.Collections.Generic.List<System.Text.Json.JsonElement>> expected = test.Cycles;
            System.Collections.Generic.List<TestBus6502.BusAccess> actual = _bus.Trace;

            if (actual.Count != expected.Count)
                return "cycle count: expected " + expected.Count + ", got " + actual.Count
                    + " [" + DescribeTrace(actual) + "]";

            for (int i = 0; i < expected.Count; i++)
            {
                System.Collections.Generic.List<System.Text.Json.JsonElement> e = expected[i];
                if (e.Count < 3) continue;   // malformed entry — skip defensively
                int eAddr = e[0].GetInt32();
                int eVal = e[1].GetInt32();
                string eType = e[2].GetString() ?? string.Empty;
                bool eWrite = string.Equals(eType, "write", StringComparison.OrdinalIgnoreCase);

                TestBus6502.BusAccess a = actual[i];
                if (a.Address != eAddr || a.Value != eVal || a.IsWrite != eWrite)
                {
                    return "cycle " + i + ": expected ["
                        + eAddr.ToString("X4") + "," + eVal.ToString("X2") + "," + eType
                        + "], got [" + a.Address.ToString("X4") + "," + a.Value.ToString("X2")
                        + "," + (a.IsWrite ? "write" : "read") + "]";
                }
            }
            return null;
        }

        private static string DescribeTrace(System.Collections.Generic.List<TestBus6502.BusAccess> trace)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < trace.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(trace[i].Address.ToString("X4")).Append(trace[i].IsWrite ? "w" : "r");
            }
            return sb.ToString();
        }

        private void SetupInitialState(CpuState6502 state)
        {
            _regs.State.PC = (ushort)state.PC;
            _regs.State.SP = (byte)state.S;
            _regs.State.A = (byte)state.A;
            _regs.State.X = (byte)state.X;
            _regs.State.Y = (byte)state.Y;
            ApplyStatusByte((byte)state.P);

            for (int i = 0; i < state.Ram.Count; i++)
            {
                System.Collections.Generic.List<int> entry = state.Ram[i];
                if (entry.Count < 2) continue;
                _bus.Memory[entry[0] & 0xFFFF] = (byte)(entry[1] & 0xFF);
            }
        }

        private string? ValidateFinalState(CpuState6502 expected)
        {
            if (_regs.State.PC != (ushort)expected.PC)
                return "PC mismatch: expected $" + expected.PC.ToString("X4") + ", got $" + ((int)_regs.State.PC).ToString("X4");
            if (_regs.State.SP != (byte)expected.S)
                return "SP mismatch: expected $" + expected.S.ToString("X2") + ", got $" + ((int)_regs.State.SP).ToString("X2");
            if (_regs.State.A != (byte)expected.A)
                return "A mismatch: expected $" + expected.A.ToString("X2") + ", got $" + ((int)_regs.State.A).ToString("X2");
            if (_regs.State.X != (byte)expected.X)
                return "X mismatch: expected $" + expected.X.ToString("X2") + ", got $" + ((int)_regs.State.X).ToString("X2");
            if (_regs.State.Y != (byte)expected.Y)
                return "Y mismatch: expected $" + expected.Y.ToString("X2") + ", got $" + ((int)_regs.State.Y).ToString("X2");

            // Mask bit 5 (unused / always-1) when comparing P, per the 6502
            // reference. Bit 4 (B) is also masked because B is not a true
            // hardware latch — it only exists in pushed status bytes; tests
            // sometimes leave it set, sometimes clear.
            byte actualP = (byte)(GetStatusByte() & 0xCF);
            byte expectedP = (byte)(expected.P & 0xCF);
            if (actualP != expectedP)
                return "P mismatch: expected $" + expectedP.ToString("X2") + ", got $" + actualP.ToString("X2");

            for (int i = 0; i < expected.Ram.Count; i++)
            {
                System.Collections.Generic.List<int> entry = expected.Ram[i];
                if (entry.Count < 2) continue;
                ushort addr = (ushort)(entry[0] & 0xFFFF);
                byte expectedValue = (byte)(entry[1] & 0xFF);
                byte actualValue = _bus.Memory[addr];
                if (actualValue != expectedValue)
                    return "Memory[$" + addr.ToString("X4") + "] mismatch: expected $"
                        + expectedValue.ToString("X2") + ", got $" + actualValue.ToString("X2");
            }
            return null;
        }

        private void ApplyStatusByte(byte p)
        {
            _regs.State.N = (p & 0x80) != 0;
            _regs.State.V = (p & 0x40) != 0;
            // bit 5 reserved
            _regs.State.B = (p & 0x10) != 0;
            _regs.State.D = (p & 0x08) != 0;
            _regs.State.I = (p & 0x04) != 0;
            _regs.State.Z = (p & 0x02) != 0;
            _regs.State.C = (p & 0x01) != 0;
        }

        private byte GetStatusByte()
        {
            byte p = 0x20; // bit 5 always set
            if (_regs.State.N) p |= 0x80;
            if (_regs.State.V) p |= 0x40;
            if (_regs.State.B) p |= 0x10;
            if (_regs.State.D) p |= 0x08;
            if (_regs.State.I) p |= 0x04;
            if (_regs.State.Z) p |= 0x02;
            if (_regs.State.C) p |= 0x01;
            return p;
        }
    }
}
