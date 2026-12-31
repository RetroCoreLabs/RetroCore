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
using System.Threading.Tasks;
using NUnit.Framework;
using RetroCore.CPU.ND500;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Runs the instructions that the ordinary ND-500 processor wrote to a file during a real program again on the microprogram, and names those that end differently.
    /// </summary>
    /// <remarks>
    /// The file comes from a run with the environment variable <c>ND500_STEP_RECORD</c> set to its name; the same variable tells this test where it is.
    /// </remarks>
    [TestFixture]
    public sealed class RecordedStepsTests
    {
        private const uint StatusBits = 0xFFFFFBE0;     // as in BothProcessorsTests
        private const int DispatchEntry = 0x12FF;       // 011377B
        private const int IllegalSpinEntry = 0x12B;     // 000453B
        private const int MostTicks = 200_000;

        private static readonly string[] Names =
        {
            "I1", "I2", "I3", "I4", "A1", "A2", "A3", "A4", "E1", "E2", "E3", "E4", "P", "L", "B", "R",
            "TOS", "LL", "HL", "THA", "CED", "CAD", "PS", "OTE1", "ST1",
        };

        private sealed class Step
        {
            public readonly uint[] Before = new uint[CpuND500.RecordedRegisters];
            public readonly uint[] After = new uint[CpuND500.RecordedRegisters];
            public byte[] Code = [];
            public (uint Address, uint Value, byte Width)[] Accesses = [];
        }

        /// <summary>
        /// Memory of single bytes: those that the instruction read, and what is written now. Any other address is noted.
        /// </summary>
        private sealed class StepMemory : IMicroMemory
        {
            public readonly Dictionary<uint, byte> Bytes = new Dictionary<uint, byte>();
            public readonly HashSet<uint> Written = new HashSet<uint>();
            public uint ReadElsewhere;

            public uint Read(uint byteAddress, int byteWidth)
            {
                uint value = 0;
                for (uint i = 0; i < byteWidth; i++)
                {
                    if (!Bytes.TryGetValue(byteAddress + i, out byte b) && ReadElsewhere == 0)
                    {
                        ReadElsewhere = byteAddress;
                    }

                    value = value << 8 | b;
                }

                return value;
            }

            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                for (int i = byteWidth - 1; i >= 0; i--)
                {
                    Bytes[byteAddress + (uint)i] = (byte)value;
                    Written.Add(byteAddress + (uint)i);
                    value >>= 8;
                }
            }
        }

        // brokenOff gets a line for each instruction that a page fault broke off after it had changed a register.
        private static List<Step> ReadFile(string path, StringBuilder brokenOff)
        {
            List<Step> steps = new List<Step>();
            using BinaryReader file = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16));
            try
            {
                while (true)
                {
                    uint mark = file.ReadUInt32();
                    Assert.That(mark, Is.EqualTo(CpuND500.RecordedStepMark).Or.EqualTo(CpuND500.BrokenOffStepMark), "mark");
                    Step s = new Step();
                    for (int i = 0; i < Names.Length; i++)
                    {
                        s.Before[i] = file.ReadUInt32();
                        s.After[i] = file.ReadUInt32();
                    }

                    if (mark == CpuND500.BrokenOffStepMark)
                    {
                        brokenOff.Append($"broken off at {s.Before[12]:X8}:");
                        for (int i = 0; i < Names.Length; i++)
                        {
                            if (s.Before[i] != s.After[i])
                            {
                                brokenOff.Append($" {Names[i]} {s.Before[i]:X8} to {s.After[i]:X8}");
                            }
                        }

                        brokenOff.AppendLine();
                        continue;
                    }

                    s.Code = file.ReadBytes(file.ReadInt32());
                    s.Accesses = new (uint, uint, byte)[file.ReadInt32()];
                    for (int i = 0; i < s.Accesses.Length; i++)
                    {
                        s.Accesses[i] = (file.ReadUInt32(), file.ReadUInt32(), file.ReadByte());
                    }

                    steps.Add(s);
                }
            }
            catch (EndOfStreamException)
            {
                // the program was stopped in the middle of the last one
            }

            return steps;
        }

        // Runs one instruction. Returns what differs, or an empty text.
        private static string Compare(Step s, CpuND500UC cpu, in CpuState idle)
        {
            StepMemory memory = new StepMemory();
            Dictionary<uint, byte> expected = new Dictionary<uint, byte>();
            for (int i = 0; i < s.Accesses.Length; i++)
            {
                (uint address, uint value, byte width) = s.Accesses[i];
                int bytes = width & 0x7F;
                for (int b = 0; b < bytes; b++)
                {
                    uint at = address + (uint)b;
                    byte v = (byte)(value >> (bytes - 1 - b) * 8);
                    if ((width & 0x80) != 0)
                    {
                        expected[at] = v;
                    }
                    else if (!expected.ContainsKey(at))
                    {
                        memory.Bytes[at] = v;
                    }
                }
            }

            for (uint i = 0; i < s.Code.Length; i++)
            {
                if (memory.Bytes.ContainsKey(s.Before[12] + i) || expected.ContainsKey(s.Before[12] + i))
                {
                    return "";                          // program and data at the same address: one memory cannot hold both
                }
            }

            for (uint i = 0; i < 64; i++)
            {
                memory.Bytes.TryAdd(s.Before[12] + i, i < s.Code.Length ? s.Code[i] : (byte)0x03);
            }

            cpu.State = idle;
            cpu.Regs.ResetMemDataTracking();
            cpu.Regs.Imm.Procc = 0;
            cpu.Regs.Dmm.Procc = 0;
            cpu.Regs.Mmod = 0;
            cpu.Regs.Fpu.FZ = false;
            cpu.Regs.Fpu.FS = false;
            cpu.Regs.Fpu.FO = false;
            cpu.Regs.Fpu.FU = false;
            cpu.Regs.Fpu.Dz = false;
            cpu.Memory = memory;
            cpu.Prefetch.Clear();
            Registers r = cpu.Regs;
            r.S2 = 0;
            r.TrapOnOff = 1;
            r.TrapLatched = false;
            r.EnabledAddressTrapMet = false;
            r.AddressBitsAreOld = false;
            r.DataAtZero = (s.Before[24] & (1u << 24)) != 0;      // or the address zero bit goes off by itself at the next clock
            r.ProgramAtZero = false;
            r.FetchedInArea = false;
            r.FetchedAtZero = false;
            r.SwitchOffCycles = 0;
            r.WatchesOutsideLimits = false;
            for (int i = 0; i < 4; i++)
            {
                r.X[i] = s.Before[i];
                r.Am[i] = s.Before[4 + i];
                r.Al[i] = s.Before[8 + i];
            }

            r.P = s.Before[12];
            r.L = s.Before[13];
            r.B = s.Before[14];
            r.R = s.Before[15];
            r.Am[7] = s.Before[16];
            r.Ll = s.Before[17];
            r.Hl = s.Before[18];
            r.Al[7] = s.Before[19];
            r.Am[13] = s.Before[20];
            r.Am[12] = s.Before[21];
            r.Al[15] = 0;
            r.S1 = s.Before[24];
            r.Te = 0;                                   // the status bits are compared, not the trap routine
            uint p;
            try
            {
                long target = cpu.Prefetch.InstructionsCompleted + 1;
                cpu.State.Mpc = DispatchEntry;
                cpu.Tick();
                cpu.Tick();
                cpu.Tick();
                int ticks = 0;
                bool handedOver = false;
                while (cpu.Prefetch.InstructionsCompleted < target && !handedOver)
                {
                    ref readonly Microword word = ref cpu.Cache.Words[cpu.State.Mpc];
                    bool handsOver = word.SeqTrue == Sequencer.CodeJmpMap && word.Prf == 7;
                    cpu.Tick();
                    handedOver = handsOver && !cpu.State.JmpmapStalled;
                    if (cpu.State.Mpc == IllegalSpinEntry && cpu.Prefetch.InstructionsCompleted < target)
                    {
                        return "illegal instruction";
                    }

                    if (++ticks > MostTicks)
                    {
                        return $"does not end, at {Convert.ToString(cpu.State.Mpc, 8)}B";
                    }
                }

                p = r.P;
            }
            catch (Exception e) when (e is InvalidOperationException or NotImplementedException)
            {
                return "stopped: " + e.Message;
            }

            StringBuilder text = new StringBuilder();
            Span<uint> now =
            [
                r.X[0], r.X[1], r.X[2], r.X[3], r.Am[0], r.Am[1], r.Am[2], r.Am[3], r.Al[0], r.Al[1], r.Al[2], r.Al[3], p, r.L, r.B, r.R,
                r.Am[7], r.Ll, r.Hl, r.Al[7],
            ];
            for (int i = 0; i < now.Length; i++)
            {
                if (now[i] != s.After[i])
                {
                    text.Append($"{Names[i]} {now[i]:X8} ordinary {s.After[i]:X8}; ");
                }
            }

            uint status = (r.S1 ^ s.After[24]) & StatusBits;
            for (int bit = 0; bit < 32; bit++)
            {
                if ((status >> bit & 1) != 0)
                {
                    text.Append($"{GoldenVectorSweepTests.StatusBitNames[bit]} {r.S1 >> bit & 1}; ");
                }
            }

            foreach (KeyValuePair<uint, byte> b in expected)
            {
                if (!memory.Written.Contains(b.Key) || memory.Bytes[b.Key] != b.Value)
                {
                    text.Append($"memory {b.Key:X8} ordinary writes {b.Value:X2}, here {(memory.Written.Contains(b.Key) ? memory.Bytes[b.Key].ToString("X2") : "nothing")}; ");
                    break;
                }
            }

            foreach (uint at in memory.Written)
            {
                if (!expected.ContainsKey(at))
                {
                    text.Append($"memory {at:X8} written only here; ");
                    break;
                }
            }

            if (text.Length != 0 && memory.ReadElsewhere != 0)
            {
                text.Append($"read elsewhere {memory.ReadElsewhere:X8}; ");
            }

            return text.ToString();
        }

        /// <summary>
        /// Every recorded instruction ends on the microprogram as it did in the program.
        /// </summary>
        [Test]
        [Explicit("needs a file recorded during a run of a program")]
        public void EveryRecordedInstruction_EndsTheSame()
        {
            string path = Environment.GetEnvironmentVariable("ND500_STEP_RECORD") ?? "";
            Assert.That(File.Exists(path), Is.True, "ND500_STEP_RECORD names the file");
            StringBuilder report = new StringBuilder();
            List<Step> steps = ReadFile(path, report);
            Assert.That(steps, Is.Not.Empty, "no instruction in the file");
            string[] answers = new string[steps.Count];
            Parallel.For(0, steps.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, () =>
            {
                CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
                cpu.Reset();
                Assert.That(cpu.RunUntil(GoldenVectorSweepTests.IdleLow, GoldenVectorSweepTests.IdleHigh, 200), Is.True, "IDLE");
                cpu.Run(10);
                cpu.IoSink = new GoldenVectorSweepTests.RecordingTagSink();
                return (cpu, cpu.State);
            }, (i, _, bench) =>
            {
                answers[i] = Compare(steps[i], bench.cpu, in bench.State);
                return bench;
            }, _ => { });

            SortedDictionary<string, (int Count, string First)> kinds = new SortedDictionary<string, (int, string)>(StringComparer.Ordinal);
            int same = 0;
            for (int i = 0; i < answers.Length; i++)
            {
                if (answers[i].Length == 0)
                {
                    same++;
                    continue;
                }

                // One kind: the first byte or two of the code, and which parts differ.
                Step s = steps[i];
                string code = Convert.ToHexString(s.Code);
                StringBuilder kind = new StringBuilder(code.AsSpan(0, Math.Min(code.Length, s.Code[0] >= 0xFC ? 4 : 2)).ToString());
                string[] parts = answers[i].Split("; ", StringSplitOptions.RemoveEmptyEntries);
                for (int p = 0; p < parts.Length; p++)
                {
                    int blank = parts[p].IndexOf(' ');
                    kind.Append(' ').Append(blank < 0 ? parts[p] : parts[p].AsSpan(0, blank).ToString());
                }

                string key = kind.ToString();
                kinds.TryGetValue(key, out (int Count, string First) k);
                k.First ??= $"at {s.Before[12]:X8} {code} I {s.Before[0]:X} {s.Before[1]:X} {s.Before[2]:X} {s.Before[3]:X} B {s.Before[14]:X} R {s.Before[15]:X} ST {s.Before[24]:X}: {answers[i]}";
                kinds[key] = (k.Count + 1, k.First);
            }

            foreach (KeyValuePair<string, (int Count, string First)> kind in kinds)
            {
                report.AppendLine($"{kind.Key} x{kind.Value.Count}: {kind.Value.First}");
            }

            TestContext.Out.WriteLine($"{same} of {steps.Count} the same");
            Assert.That(report.ToString(), Is.Empty);
        }
    }
}
