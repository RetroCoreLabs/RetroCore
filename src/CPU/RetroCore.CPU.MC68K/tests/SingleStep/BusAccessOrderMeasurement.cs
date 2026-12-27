// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.SingleStep
{
    /// <summary>
    /// Compares the memory accesses the 68000 core makes with the ones the single-step test data lists:
    /// which data accesses, in what order, and at which clock of the instruction. It measures and writes a
    /// table; it judges nothing.
    /// </summary>
    /// <remarks>
    /// Run by hand. The folder with the .json.gz files is given in the environment variable
    /// M68K_SINGLESTEP_DATA, the table file in M68K_ORDER_REPORT.
    /// Source of the data: github.com/SingleStepTests/680x0, folder 68000/v1. Its README says the tests are
    /// made by an implementation checked against the documents, not recorded from a real chip.
    ///
    /// Opcode and extension word fetches are counted but not put in order: the real chip fetches two words
    /// ahead and this core fetches each word when it needs it, so those always differ.
    /// </remarks>
    [TestFixture]
    [Explicit("Measurement, needs the single-step data folder")]
    public class BusAccessOrderMeasurement
    {
        // One word access of the 68000 takes four clocks when nothing makes it wait
        // (M68000 User's Manual, section on bus operation).
        private const int ClocksPerAccess = 4;

        /// <summary>
        /// Runs every data file and writes one line per file.
        /// </summary>
        [Test]
        public void MeasureDataAccessOrder()
        {
            string? folder = Environment.GetEnvironmentVariable("M68K_SINGLESTEP_DATA");
            string? report = Environment.GetEnvironmentVariable("M68K_ORDER_REPORT");
            Assert.That(folder, Is.Not.Null.And.Not.Empty, "M68K_SINGLESTEP_DATA is not set");
            Assert.That(report, Is.Not.Null.And.Not.Empty, "M68K_ORDER_REPORT is not set");

            string[] files = Directory.GetFiles(folder!, "*.json.gz");
            Array.Sort(files, StringComparer.Ordinal);
            Assert.That(files, Is.Not.Empty);

            FileResult[] results = new FileResult[files.Length];
            Parallel.For(0, files.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 },
                i => results[i] = MeasureFile(files[i]));

            StringBuilder text = new StringBuilder();
            text.AppendLine("file\ttests\texceptions\tcrashed\tsame\torder\tset\tcount\tcyclesWrong\tfetchesDiffer\tonTime\tearlyMax\tlateMax\texample");
            for (int i = 0; i < results.Length; i++)
            {
                FileResult r = results[i];
                text.AppendLine($"{Path.GetFileName(files[i])}\t{r.Tests}\t{r.Exceptions}\t{r.Crashed}\t{r.Same}\t{r.OrderDiffers}\t{r.AccessDiffers}\t{r.CountDiffers}\t{r.CyclesWrong}\t{r.FetchCountDiffers}\t{r.OnTime}\t{r.EarlyMax}\t{r.LateMax}\t{r.Example}");
            }

            File.WriteAllText(report!, text.ToString());
            TestContext.Out.WriteLine(text.ToString());
        }

        private static FileResult MeasureFile(string path)
        {
            List<SingleStepTest> tests;
            using (FileStream file = File.OpenRead(path))
            using (GZipStream gzip = new GZipStream(file, CompressionMode.Decompress))
            {
                tests = JsonSerializer.Deserialize<List<SingleStepTest>>(gzip)!;
            }

            TrackingSystemBus bus = new TrackingSystemBus(0x1000000);
            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
            List<RecordedBusAccess> log = new List<RecordedBusAccess>();
            List<RecordedBusAccess> coreData = new List<RecordedBusAccess>();
            List<int> coreStart = new List<int>();
            List<RecordedBusAccess> chipData = new List<RecordedBusAccess>();
            List<int> chipStart = new List<int>();
            FileResult result = default;
            result.Example = "";

            for (int i = 0; i < tests.Count; i++)
            {
                SingleStepTest test = tests[i];
                result.Tests++;

                // More than a return address on the supervisor stack: the instruction ended in an exception.
                // Those are left out, the interest is in normal instructions.
                if ((int)test.initial.ssp - (int)test.final.ssp > 4)
                {
                    result.Exceptions++;
                    continue;
                }

                LoadState(bus, cpu, test.initial);
                log.Clear();
                bus.AccessLog = log;
                bool crashed = false;
                try
                {
                    cpu.ExecuteOne();
                }
                catch (Cpu68KTrapException)
                {
                    crashed = true;
                }

                bus.AccessLog = null;
                int coreCycles = cpu.State.Cycles;
                int coreFetches = SplitCoreLog(log, test, coreData, coreStart);
                ClearTouched(bus, test.initial, log);
                if (crashed)
                {
                    result.Crashed++;
                    continue;
                }

                int chipFetches = SplitChipList(test, coreData, chipData, chipStart);
                if (coreCycles != test.length) result.CyclesWrong++;
                if (coreFetches != chipFetches) result.FetchCountDiffers++;

                string verdict = Compare(coreData, chipData);
                switch (verdict)
                {
                    case "same": result.Same++; break;
                    case "order": result.OrderDiffers++; break;
                    case "count": result.CountDiffers++; break;
                    default: result.AccessDiffers++; break;
                }

                if (verdict != "same")
                {
                    if (result.Example.Length == 0)
                        result.Example = $"{verdict}: {test.name} core {Show(coreData)} chip {Show(chipData)}";
                    continue;
                }

                // How far off each data access would be if the core reported four clocks per access as it
                // goes and the remaining clocks at the end of the instruction.
                bool onTime = true;
                for (int k = 0; k < coreData.Count; k++)
                {
                    int late = coreStart[k] - chipStart[k];
                    if (late != 0) onTime = false;
                    if (late > result.LateMax) result.LateMax = late;
                    if (-late > result.EarlyMax) result.EarlyMax = -late;
                }

                if (onTime) result.OnTime++;
            }

            return result;
        }

        // Splits what the core did into fetches (counted) and data accesses (listed with their start clock).
        // The core reads instruction words one after the other from PC, so a read at the next such address
        // is a fetch.
        private static int SplitCoreLog(List<RecordedBusAccess> log, SingleStepTest test,
            List<RecordedBusAccess> data, List<int> start)
        {
            data.Clear();
            start.Clear();
            int fetches = 0;
            uint next = test.initial.pc & 0xFFFFFF;
            for (int i = 0; i < log.Count; i++)
            {
                RecordedBusAccess access = log[i];
                if (!access.IsWrite && !access.IsByte && access.Address == next)
                {
                    fetches++;
                    next = (next + 2) & 0xFFFFFF;
                    continue;
                }

                data.Add(access);
                start.Add(i * ClocksPerAccess);
            }

            return fetches;
        }

        // The same split for the list in the test data: [kind, clocks, function code, address, size, value].
        // Program-space reads are fetches, except where the core made a data read of that very address:
        // PC-relative operands are read in program space too.
        private static int SplitChipList(SingleStepTest test, List<RecordedBusAccess> coreData,
            List<RecordedBusAccess> data, List<int> start)
        {
            data.Clear();
            start.Clear();
            int fetches = 0;
            int clock = 0;
            List<List<object>> list = test.transactions!;
            for (int i = 0; i < list.Count; i++)
            {
                List<object> entry = list[i];
                string kind = ((JsonElement)entry[0]).GetString()!;
                int clocks = ((JsonElement)entry[1]).GetInt32();
                if (kind != "n")
                {
                    int functionCode = ((JsonElement)entry[2]).GetInt32();
                    uint address = ((JsonElement)entry[3]).GetUInt32() & 0xFFFFFF;
                    bool isByte = ((JsonElement)entry[4]).GetString() == ".b";
                    ushort value = (ushort)((JsonElement)entry[5]).GetUInt32();
                    bool programRead = kind == "r" && (functionCode == 2 || functionCode == 6);
                    if (programRead && !HasRead(coreData, address))
                    {
                        fetches++;
                    }
                    else if (kind == "t")
                    {
                        // TAS: a read and a write in one bus cycle of ten clocks. The list holds only the
                        // written value; the write half starts six clocks in.
                        data.Add(new RecordedBusAccess(address, false, true, (ushort)(value & 0x7F)));
                        start.Add(clock);
                        data.Add(new RecordedBusAccess(address, true, true, value));
                        start.Add(clock + 6);
                    }
                    else
                    {
                        data.Add(new RecordedBusAccess(address, kind == "w", isByte, value));
                        start.Add(clock);
                    }
                }

                clock += clocks;
            }

            return fetches;
        }

        private static bool HasRead(List<RecordedBusAccess> list, uint address)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (!list[i].IsWrite && list[i].Address == address) return true;
            }

            return false;
        }

        // Values are not compared: the other single-step tests do that.
        private static bool IsSame(in RecordedBusAccess a, in RecordedBusAccess b)
        {
            return a.Address == b.Address && a.IsWrite == b.IsWrite && a.IsByte == b.IsByte;
        }

        private static string Compare(List<RecordedBusAccess> core, List<RecordedBusAccess> chip)
        {
            if (core.Count != chip.Count) return "count";
            bool same = true;
            for (int i = 0; i < core.Count && same; i++) same = IsSame(core[i], chip[i]);
            if (same) return "same";

            bool[] used = new bool[chip.Count];
            for (int i = 0; i < core.Count; i++)
            {
                bool found = false;
                for (int k = 0; k < chip.Count && !found; k++)
                {
                    if (used[k] || !IsSame(core[i], chip[k])) continue;
                    used[k] = true;
                    found = true;
                }

                if (!found) return "set";
            }

            return "order";
        }

        private static string Show(List<RecordedBusAccess> list)
        {
            StringBuilder text = new StringBuilder("[");
            for (int i = 0; i < list.Count && i < 8; i++)
            {
                if (i > 0) text.Append(' ');
                text.Append(list[i].IsWrite ? 'w' : 'r').Append(list[i].IsByte ? "b:" : "w:").Append(list[i].Address.ToString("X6"));
            }

            return text.Append(']').ToString();
        }

        private static void LoadState(TrackingSystemBus bus, MC68KCpu cpu, SingleStepState state)
        {
            for (int i = 0; i < state.ram!.Count; i++)
            {
                bus.Memory[state.ram[i][0] & 0xFFFFFF] = (byte)state.ram[i][1];
            }

            for (int i = 0; i < state.prefetch!.Count; i++)
            {
                uint address = (state.pc + (uint)(i * 2)) & 0xFFFFFF;
                bus.Memory[address] = (byte)(state.prefetch[i] >> 8);
                bus.Memory[address + 1] = (byte)state.prefetch[i];
            }

            ref CpuState s = ref cpu.State;
            s.D0 = state.d0; s.D1 = state.d1; s.D2 = state.d2; s.D3 = state.d3;
            s.D4 = state.d4; s.D5 = state.d5; s.D6 = state.d6; s.D7 = state.d7;
            s.A0 = state.a0; s.A1 = state.a1; s.A2 = state.a2; s.A3 = state.a3;
            s.A4 = state.a4; s.A5 = state.a5; s.A6 = state.a6;
            s.USP = state.usp;
            s.SSP = state.ssp;
            s.PC = state.pc;
            SRHelpers.SetSR(ref s, state.sr);
            s.StopFlag = 0;
            s.HaltedFlag = 0;
            s.Cycles = 0;
            cpu.PendingInterruptLevel = 0;
        }

        // Clearing 16 MB for each test would take most of the run, so only what was touched is cleared.
        private static void ClearTouched(TrackingSystemBus bus, SingleStepState state, List<RecordedBusAccess> log)
        {
            for (int i = 0; i < state.ram!.Count; i++) bus.Memory[state.ram[i][0] & 0xFFFFFF] = 0;
            for (uint i = 0; i < 4; i++) bus.Memory[(state.pc + i) & 0xFFFFFF] = 0;
            for (int i = 0; i < log.Count; i++)
            {
                bus.Memory[log[i].Address] = 0;
                bus.Memory[(log[i].Address + 1) & 0xFFFFFF] = 0;
            }
        }

        private struct FileResult
        {
            public int Tests;
            public int Exceptions;
            public int Crashed;
            public int Same;
            public int OrderDiffers;
            public int AccessDiffers;
            public int CountDiffers;
            public int CyclesWrong;
            public int FetchCountDiffers;
            public int OnTime;
            public int EarlyMax;
            public int LateMax;
            public string Example;
        }
    }
}
