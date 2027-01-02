//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using RetroCore.CPU.ND500;
using RetroCore.SystemBus;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Runs every recorded case on both ND-500 processors, the one that runs the microprogram and the one with its instructions written in C#
    /// (<see cref="CpuND500"/>), from the same start, and names each thing that differs.
    /// </summary>
    /// <remarks>
    /// The recorded result is not used. It comes from <see cref="CpuND500"/> and holds only some of the registers. Here all registers a program
    /// can see, all status bits, the trap, and the whole memory are compared, whether the case is about them or not.
    /// </remarks>
    [TestFixture]
    public sealed class BothProcessorsTests
    {
        // The microprogram keeps the process here: its registers, the trap enable registers and what the trap routine saves.
        private const int ProcessBlock = 0x100;

        // Bits of S1 that no recorded case can compare: 0 is not used, 1 to 4 come with the process, 10 is not used.
        private const uint StatusBits = 0xFFFFFBE0;

        // The microprogram keeps in its register for PS also whether memory management is on: for data (010545B) and for the program (010554B).
        // The other processor has them apart, and here they are compared apart: as the change from the start of the case. A case can put any
        // value in PS, and only here does that turn memory management on before the instruction.
        private const int DataManagementBit = 19;           // BM#23
        private const int ProgramManagementBit = 27;        // BM#33
        private const uint ManagementBits = (1u << DataManagementBit) | (1u << ProgramManagementBit);

        // One kind of difference: which register, bit or part it is, how often, and the first case.
        private sealed class Kind
        {
            public int Count;
            public string First = "";
        }

        private static readonly string[] Names =
        {
            "I1", "I2", "I3", "I4", "A1", "A2", "A3", "A4", "E1", "E2", "E3", "E4", "P", "L", "B", "R",
            "TOS", "LL", "HL", "THA", "CED", "CAD", "PS", "OTE1", "OTE2", "CTE1", "CTE2", "MTE1", "MTE2", "TEMM1", "TEMM2",
            "data memory management", "program memory management",
        };

        // Takes the two bits out of PS on both sides, and makes the states of the microprogram's processor changes from the start, as those of the
        // other one are, which starts with memory management off.
        private static void CompareManagementApart(uint processAtStart, Span<uint> micro, Span<uint> ordinary)
        {
            micro[22] &= ~ManagementBits;
            ordinary[22] &= ~ManagementBits;
            micro[31] ^= processAtStart >> DataManagementBit & 1;
            micro[32] ^= processAtStart >> ProgramManagementBit & 1;
        }

        private static void ReadMicro(CpuND500UC cpu, ArrayMicroMemory memory, uint p, Span<uint> to)
        {
            Registers r = cpu.Regs;
            for (int i = 0; i < 4; i++)
            {
                to[i] = r.X[i];
                to[i + 4] = r.Am[i];
                to[i + 8] = r.Al[i];
            }

            to[12] = p;
            to[13] = r.L;
            to[14] = r.B;
            to[15] = r.R;
            to[16] = r.Am[7];
            to[17] = r.Ll;
            to[18] = r.Hl;
            to[19] = r.Al[7];
            to[20] = r.Am[13];
            to[21] = r.Am[12];
            to[22] = r.Al[15];
            to[31] = r.Al[15] >> DataManagementBit & 1;
            to[32] = r.Al[15] >> ProgramManagementBit & 1;
            for (uint i = 0; i < 8; i++)
            {
                to[(int)(23 + i)] = memory.Read(0x74 + i * 4, 4);
            }
        }

        private static void ReadOrdinary(CpuND500 cpu, Span<uint> to)
        {
            RetroCore.CPU.ND500.Registers r = cpu.regs;
            ReadOnlySpan<uint> all =
            [
                r.I1, r.I2, r.I3, r.I4, r.A1, r.A2, r.A3, r.A4, r.E1, r.E2, r.E3, r.E4, r.PC, r.L, r.B, r.R,
                r.TOS, r.LL, r.HL, r.THA, r.CED, r.CAD, r.PS, cpu.OwnTrapEnables1, cpu.OwnTrapEnables2, r.CTE1, r.CTE2, r.MTE1, r.MTE2, r.TEMM1, r.TEMM2,
                cpu.IsDataMMUEnabled() ? 1u : 0, cpu.IsProgramMMUEnabled() ? 1u : 0,
            ];
            all.CopyTo(to);
        }

        private static uint Seed(JsonElement registers, string name) => registers.TryGetProperty(name, out JsonElement value) ? unchecked((uint)value.GetInt64()) : 0;

        // The pages that are marked as used or written at the start of the case.
        private static void LoadPageMarks(JsonElement v, CpuND500 cpu)
        {
            JsonElement start = v.GetProperty("initial");
            if (start.TryGetProperty("pgu", out JsonElement used))
            {
                for (int i = 0; i < used.GetArrayLength(); i++)
                {
                    if (used[i][1].GetInt32() != 0)
                    {
                        cpu.SetPGUBit(used[i][0].GetUInt32());
                    }
                }
            }

            if (start.TryGetProperty("wip", out JsonElement written))
            {
                for (int i = 0; i < written.GetArrayLength(); i++)
                {
                    if (written[i][1].GetInt32() != 0)
                    {
                        cpu.SetWIPBit(written[i][0].GetUInt32());
                    }
                }
            }
        }

        /// <summary>
        /// Runs the case on the ordinary processor, from the memory the other one started with.
        /// </summary>
        /// <param name="v">
        /// The recorded case.
        /// </param>
        /// <param name="bench">
        /// The bench with the processor and its memory.
        /// </param>
        /// <param name="privileged">
        /// Whether privileged instructions are allowed.
        /// </param>
        /// <param name="trap">
        /// The traps of the instruction (XSE, IIC, IOS, ISE) that came.
        /// </param>
        /// <returns>
        /// The processor after the case.
        /// </returns>
        internal static CpuND500 RunOrdinary(JsonElement v, Bench bench, bool privileged, out uint trap)
        {
            // A new processor for every case. It keeps more than its registers: the table of the domains has a mark for "inside a trap handler", and a case that
            // ends in a handler left that mark for the next one, so that cases 2 to 9 of CALL_entt did nothing on it. Making one takes longer than running a
            // case, and all 226 files take about 80 seconds more this way.
            CpuND500 cpu = bench.Ordinary = new CpuND500(new RetroCore.CPU.ND500.Registers(), bench.Bus);
            RetroCore.CPU.ND500.Registers r = cpu.regs;
            r.Clear();
            JsonElement start = v.GetProperty("initial").GetProperty("regs");
            r.I1 = Seed(start, "i1");
            r.I2 = Seed(start, "i2");
            r.I3 = Seed(start, "i3");
            r.I4 = Seed(start, "i4");
            r.A1 = Seed(start, "a1");
            r.A2 = Seed(start, "a2");
            r.A3 = Seed(start, "a3");
            r.A4 = Seed(start, "a4");
            r.E1 = Seed(start, "e1");
            r.E2 = Seed(start, "e2");
            r.E3 = Seed(start, "e3");
            r.E4 = Seed(start, "e4");
            r.L = Seed(start, "l");
            r.B = Seed(start, "b");
            r.R = Seed(start, "r");
            r.ST.WriteBits(Seed(start, "st") | (privileged ? 2u : 0));
            r.TOS = Seed(start, "tos");
            r.LL = Seed(start, "ll");
            r.HL = Seed(start, "hl");
            r.THA = Seed(start, "tha");
            r.CED = Seed(start, "ced");
            r.CAD = Seed(start, "cad");
            r.PS = Seed(start, "ps");
            r.OTE1 = Seed(start, "ote1");
            r.OTE2 = Seed(start, "ote2");
            r.CTE1 = Seed(start, "cte1");
            r.CTE2 = Seed(start, "cte2");
            r.MTE1 = Seed(start, "mte1");
            r.MTE2 = Seed(start, "mte2");
            r.TEMM1 = Seed(start, "temm1");
            r.TEMM2 = Seed(start, "temm2");
            r.PC = Seed(start, "pc");
            cpu.ClearAllPGUBits();
            cpu.ClearAllWIPBits();
            LoadPageMarks(v, cpu);
            trap = 0;
            int instructions = Math.Max(1, v.GetProperty("maxInstructions").GetInt32());
            try
            {
                for (int i = 0; i < instructions; i++)
                {
                    cpu.ExecuteOne();
                }
            }
            catch (CPUException e)
            {
                trap = (uint)((ulong)e.TrapCondition >> 32) & GoldenVectorSweepTests.InstructionTraps;
                bench.Ordinary = null;
            }

            if (cpu.StopMode != RetroCore.CPU.Base.StopMode.NONE)
            {
                bench.Ordinary = null;
            }

            return cpu;
        }

        /// <summary>
        /// The microprogram's processor in IDLE, and the two memories. One for each thread.
        /// </summary>
        internal sealed class Bench
        {
            public readonly CpuND500UC Micro = new CpuND500UC(TestImage.LoadStore());
            public readonly CpuState Idle;
            public readonly ArrayMicroMemory Memory = new ArrayMicroMemory(GoldenVectorSweepTests.MemBytes);
            public readonly byte[] Other = new byte[GoldenVectorSweepTests.MemBytes];
            public readonly RetroCore.SystemBus.SystemBus Bus;
            public CpuND500? Ordinary;

            public Bench()
            {
                Micro.Reset();
                Assert.That(Micro.RunUntil(GoldenVectorSweepTests.IdleLow, GoldenVectorSweepTests.IdleHigh, 200), Is.True, "the microprogram did not reach IDLE");
                Micro.Run(10);
                Micro.IoSink = new GoldenVectorSweepTests.RecordingTagSink();
                Idle = Micro.State;
                Bus = new MachineBuilder().Memory().Ram(0, (uint)Other.Length - 1, Other, "RAM").Build();
            }
        }

        /// <summary>
        /// Runs the cases of one file.
        /// </summary>
        /// <param name="path">
        /// The file. Its name says which instruction it is.
        /// </param>
        /// <param name="json">
        /// The cases.
        /// </param>
        /// <param name="bench">
        /// The processors.
        /// </param>
        /// <param name="cases">
        /// The number of cases in it.
        /// </param>
        /// <param name="same">
        /// The number of cases in which both processors did the same.
        /// </param>
        /// <returns>
        /// The differences, one line for each register, bit or part.
        /// </returns>
        internal static string CompareFile(string path, string json, Bench bench, out int cases, out int same)
        {
            string file = Path.GetFileName(path);
            bool privileged = GoldenVectorSweepTests.IsPrivilegedFamily(file);
            SortedDictionary<string, Kind> kinds = new SortedDictionary<string, Kind>(StringComparer.Ordinal);
            Span<uint> a = stackalloc uint[Names.Length];
            Span<uint> b = stackalloc uint[Names.Length];
            bench.Ordinary = null;
            using JsonDocument document = JsonDocument.Parse(json);
            cases = document.RootElement.GetArrayLength();
            same = 0;
            for (int n = 0; n < cases; n++)
            {
                JsonElement v = document.RootElement[n];
                string name = $"{n} {v.GetProperty("name").GetString()}";
                string? stopped = GoldenVectorSweepTests.RunCase(v, bench.Micro, bench.Memory, in bench.Idle, privileged, out uint p);
                if (stopped != null)
                {
                    Add(kinds, "does not run on the microprogram", $"{name}: {stopped}");
                    continue;
                }

                GoldenVectorSweepTests.LoadMemory(v, bench.Other);
                CpuND500 other = RunOrdinary(v, bench, privileged, out uint trap);
                RetroCore.CPU.ND500.Registers ordinary = other.regs;
                ReadMicro(bench.Micro, bench.Memory, p, a);
                ReadOrdinary(other, b);
                CompareManagementApart(Seed(v.GetProperty("initial").GetProperty("regs"), "ps"), a, b);
                bool differs = false;
                for (int i = 0; i < a.Length; i++)
                {
                    if (a[i] != b[i])
                    {
                        Add(kinds, Names[i], $"{name}: {a[i]:X8}, ordinary {b[i]:X8}");
                        differs = true;
                    }
                }

                uint trapHere = bench.Micro.Regs.S2 & GoldenVectorSweepTests.InstructionTraps;
                if (trapHere != trap)
                {
                    Add(kinds, "trap", $"{name}: {GoldenVectorSweepTests.TrapName(trapHere)}, ordinary {GoldenVectorSweepTests.TrapName(trap)}");
                    differs = true;
                }

                uint status = (bench.Micro.Regs.S1 ^ ordinary.ST1) & StatusBits;
                for (int bit = 0; status != 0; bit++, status >>= 1)
                {
                    if ((status & 1) != 0)
                    {
                        Add(kinds, $"bit {GoldenVectorSweepTests.StatusBitNames[bit]}", $"{name}: {bench.Micro.Regs.S1 >> bit & 1}, ordinary {ordinary.ST1 >> bit & 1}");
                        differs = true;
                    }
                }

                int at = bench.Memory.Bytes.AsSpan(ProcessBlock).CommonPrefixLength(bench.Other.AsSpan(ProcessBlock)) + ProcessBlock;
                if (at < bench.Other.Length)
                {
                    Add(kinds, "memory", $"{name}: at {at:X} {bench.Memory.Bytes[at]:X2}, ordinary {bench.Other[at]:X2}");
                    differs = true;
                }

                if (!differs)
                {
                    same++;
                }
            }

            if (kinds.Count == 0)
            {
                return "";
            }

            StringBuilder report = new StringBuilder();
            report.AppendLine($"{file}: {cases - same} of {cases}");
            foreach (KeyValuePair<string, Kind> kind in kinds)
            {
                report.AppendLine($"    {kind.Key} x{kind.Value.Count}, first {kind.Value.First}");
            }

            return report.ToString();
        }

        // The differences of each file, by its name. Empty when there are none.
        private readonly Dictionary<string, string> _reports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Runs all files, shared out over some threads. The tests look at what came out of it.
        /// </summary>
        [OneTimeSetUp]
        public void RunAll()
        {
            string[] files = RetroCore.Testing.TestDataFiles.RequireFiles("Nd500Comprehensive", "*.json");
            string[] reports = new string[files.Length];
            int cases = 0;
            int same = 0;

            // Each thread has its own processors and memories.
            ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
            Parallel.For(0, files.Length, options, () => new Bench(), (f, _, bench) =>
            {
                reports[f] = "";
                if (!GoldenVectorSweepTests.IsReservedOpcode(Path.GetFileName(files[f])))
                {
                    reports[f] = CompareFile(files[f], File.ReadAllText(files[f]), bench, out int casesHere, out int sameHere);
                    Interlocked.Add(ref cases, casesHere);
                    Interlocked.Add(ref same, sameHere);
                }

                return bench;
            }, _ => { });

            for (int f = 0; f < files.Length; f++)
            {
                _reports[Path.GetFileNameWithoutExtension(files[f])] = reports[f];
            }

            TestContext.Progress.WriteLine($"both the same in {same} of {cases} cases");
        }

        // The names of the files. Without the test data there is one name, so that the test fails and says what is missing.
        private static string[] Files()
        {
            string folder = RetroCore.Testing.TestDataFiles.Folder("Nd500Comprehensive");
            string[] files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json") : [];
            if (files.Length == 0)
            {
                return ["Nd500Comprehensive"];
            }

            for (int i = 0; i < files.Length; i++)
            {
                files[i] = Path.GetFileNameWithoutExtension(files[i]);
            }

            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files;
        }

        /// <summary>
        /// Both processors do the same in every case of the file.
        /// </summary>
        /// <param name="file">
        /// The name of the file.
        /// </param>
        [TestCaseSource(nameof(Files))]
        public void EveryCaseOf(string file) => Assert.That(_reports[file], Is.Empty);

        private static void Add(SortedDictionary<string, Kind> kinds, string what, string first)
        {
            if (!kinds.TryGetValue(what, out Kind? kind))
            {
                kind = new Kind { First = first };
                kinds.Add(what, kind);
            }

            kind.Count++;
        }
    }
}
