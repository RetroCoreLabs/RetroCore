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
using Emulated.Debugger;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using ND110RemoteDebugger.Common;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.ND110
{
    /// <summary>
    /// Replays the ND-110/ND-120 instruction group test vectors against RetroCore's CPU, with no
    /// oracle on the wire. The vectors in <c>ND110\Vectors\*.vec</c> were written by the NDMicroCpu
    /// micro code CPU (RASK and DELILAH-L agree on all of them): for every case the state before,
    /// the ordered memory trace, the registers after and every memory word touched. One test per
    /// instruction; every case of the file runs and every difference is reported, not just the first.
    ///
    /// The file format is one line per fact, all numbers octal:
    /// instr / case / regs D P B L A T X STS / glob STBNK STSRT CMBUK / mem ADDR VALUE / words ..
    /// / after .. / trace R|W ADDR VALUE / memafter ADDR VALUE / ucode .. / end.
    /// </summary>
    [TestFixture]
    internal class ND110_GroupVectorTests
    {
        static string VectorDir => Path.Combine(TestContext.CurrentContext.TestDirectory, "ND110", "Vectors");

        public static IEnumerable<string> VectorFiles()
        {
            string[] files = Directory.Exists(VectorDir) ? Directory.GetFiles(VectorDir, "*.vec") : Array.Empty<string>();
            Array.Sort(files, StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++) yield return Path.GetFileNameWithoutExtension(files[i]);
        }

        [Test]
        public void VectorFilesArePresent()
        {
            int n = 0;
            IEnumerator<string> e = VectorFiles().GetEnumerator();
            while (e.MoveNext()) n++;
            Assert.That(n, Is.EqualTo(29), $"29 vector files expected in {VectorDir}");
        }

        [TestCaseSource(nameof(VectorFiles))]
        public void Replay(string instruction)
        {
            List<Vec> cases = ReadVectors(Path.Combine(VectorDir, instruction + ".vec"));
            Assert.That(cases.Count, Is.GreaterThan(0), "no cases in the file");

            ND100Machine machine = new ND100Machine(MachineEnvironment.Test, "ND-110-1");
            Assert.That(machine.SetCpuConfigValue("cpu", "ND110CX"), Is.True, "set cpu=ND110CX");
            Assert.That(machine.ApplyCpuConfig(), Is.True, "apply ND110CX config");
            CpuND100 cpu = (CpuND100)machine.cpu;
            Registers regs = (Registers)cpu.CpuRegisters;
            UnitTestHelperND100 helper = new UnitTestHelperND100();

            StringBuilder report = new StringBuilder();
            int failed = 0;
            for (int ci = 0; ci < cases.Count; ci++)
            {
                Vec v = cases[ci];

                // The micro code ran from zeroed memory: clear every word this case will see, then seed.
                for (int i = 0; i < v.MemAfter.Count; i++) cpu.WritePhysicalMemory(v.MemAfter[i].Address, 0);
                for (int i = 0; i < v.Seeds.Count; i++) cpu.WritePhysicalMemory(v.Seeds[i].Address, v.Seeds[i].Value);
                for (int i = 0; i < v.Words.Length; i++) cpu.WritePhysicalMemory((uint)(v.Before.P + i), v.Words[i]);

                regs.STBNK = v.Stbnk; regs.STSRT = v.Stsrt; regs.CMBUK = v.Cmbuk;
                regs.currentRegisters.D = v.Before.D; regs.currentRegisters.P = v.Before.P;
                regs.currentRegisters.B = v.Before.B; regs.currentRegisters.L = v.Before.L;
                regs.currentRegisters.A = v.Before.A; regs.currentRegisters.T = v.Before.T;
                regs.currentRegisters.X = v.Before.X;
                regs.currentRegisters.STS.WriteBits((byte)(v.Before.STS & 0xFF));

                List<MemAccess> trace = helper.StepLocalWithTrace(machine, v.Before.P);

                StringBuilder d = new StringBuilder();
                Reg(d, "D", regs.currentRegisters.D, v.After.D);
                Reg(d, "P", regs.currentRegisters.P, v.After.P);
                Reg(d, "B", regs.currentRegisters.B, v.After.B);
                Reg(d, "L", regs.currentRegisters.L, v.After.L);
                Reg(d, "A", regs.currentRegisters.A, v.After.A);
                Reg(d, "T", regs.currentRegisters.T, v.After.T);
                Reg(d, "X", regs.currentRegisters.X, v.After.X);
                // The flag byte (P G K Z Q O C M); the high byte holds the level and is not part of a vector.
                Reg(d, "STS flags", regs.currentRegisters.STS.ReadBits(), (ushort)(v.After.STS & 0xFF));

                // Memory after: every seeded or touched word must hold what the micro code left there.
                for (int i = 0; i < v.MemAfter.Count; i++)
                {
                    ushort local = (ushort)cpu.ReadPhysicalMemory(v.MemAfter[i].Address);
                    if (local != v.MemAfter[i].Value)
                        d.Append($"    memory {Numeric.Num2Str(v.MemAfter[i].Address)}: local {Numeric.Num2Str(local)}, micro code {Numeric.Num2Str(v.MemAfter[i].Value)}\n");
                }

                // Trace: the local accesses must appear in the micro code's trace in the same order
                // (the rule the live oracle comparison uses), and a write the micro code made must
                // appear locally too - a missing write would otherwise hide behind the subsequence rule.
                int li = 0;
                for (int ri = 0; ri < v.Trace.Count && li < trace.Count; ri++)
                {
                    if (trace[li].Address == v.Trace[ri].Address && trace[li].Value == v.Trace[ri].Value && trace[li].IsWrite == v.Trace[ri].IsWrite) li++;
                }
                int localWrites = 0, vectorWrites = 0;
                for (int i = 0; i < trace.Count; i++) if (trace[i].IsWrite) localWrites++;
                for (int i = 0; i < v.Trace.Count; i++) if (v.Trace[i].IsWrite) vectorWrites++;
                if (li != trace.Count || localWrites != vectorWrites)
                {
                    d.Append($"    trace: local {trace.Count} accesses ({localWrites} writes), micro code {v.Trace.Count} ({vectorWrites} writes); first local access not in the micro code trace: index {li}\n");
                    int max = Math.Max(trace.Count, v.Trace.Count);
                    for (int i = 0; i < max; i++)
                    {
                        string l = i < trace.Count ? $"{(trace[i].IsWrite ? "WR" : "RD")} {Numeric.Num2Str((uint)trace[i].Address)}={Numeric.Num2Str(trace[i].Value)}" : "--";
                        string r = i < v.Trace.Count ? $"{(v.Trace[i].IsWrite ? "WR" : "RD")} {Numeric.Num2Str(v.Trace[i].Address)}={Numeric.Num2Str(v.Trace[i].Value)}" : "--";
                        d.Append($"      [{i}] local {l,-28} micro code {r}\n");
                    }
                }

                if (d.Length > 0)
                {
                    failed++;
                    report.Append($"  {instruction}/{v.Name}:\n").Append(d);
                }
            }
            TestContext.Out.WriteLine($"{instruction}: {cases.Count} cases, {failed} differ from the micro code");
            Assert.That(failed, Is.EqualTo(0), $"{failed} of {cases.Count} {instruction} vectors differ from the micro code:\n{report}");
        }

        static void Reg(StringBuilder d, string name, ushort local, ushort expected)
        {
            if (local != expected) d.Append($"    {name}: local {Numeric.Num2Str(local)}, micro code {Numeric.Num2Str(expected)}\n");
        }

        #region Vector file reader

        internal struct Word { public uint Address; public ushort Value; }
        internal struct Access { public bool IsWrite; public uint Address; public ushort Value; }
        internal struct Regs8 { public ushort D, P, B, L, A, T, X, STS; }

        internal sealed class Vec
        {
            public string Name = "";
            public Regs8 Before, After;
            public ushort Stbnk, Stsrt, Cmbuk;
            public List<Word> Seeds = new List<Word>();
            public ushort[] Words = new ushort[1];
            public List<Access> Trace = new List<Access>();
            public List<Word> MemAfter = new List<Word>();
        }

        static List<Vec> ReadVectors(string path)
        {
            List<Vec> list = new List<Vec>();
            Vec v = null;
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                switch (f[0])
                {
                    case "instr": break;
                    case "case": v = new Vec { Name = f[1] }; list.Add(v); break;
                    case "regs": v.Before = ReadRegs(f); break;
                    case "glob": v.Stbnk = Oct16(f[1]); v.Stsrt = Oct16(f[2]); v.Cmbuk = Oct16(f[3]); break;
                    case "mem": v.Seeds.Add(new Word { Address = Oct(f[1]), Value = Oct16(f[2]) }); break;
                    case "words":
                        v.Words = new ushort[f.Length - 1];
                        for (int k = 1; k < f.Length; k++) v.Words[k - 1] = Oct16(f[k]);
                        break;
                    case "after": v.After = ReadRegs(f); break;
                    case "trace": v.Trace.Add(new Access { IsWrite = f[1] == "W", Address = Oct(f[2]), Value = Oct16(f[3]) }); break;
                    case "memafter": v.MemAfter.Add(new Word { Address = Oct(f[1]), Value = Oct16(f[2]) }); break;
                    case "ucode": break;   // micro addresses: the micro code's own business
                    case "end": v = null; break;
                    default: throw new FormatException($"{path} line {i + 1}: unknown key '{f[0]}'");
                }
            }
            return list;
        }

        static Regs8 ReadRegs(string[] f)
        {
            Regs8 r;
            r.D = Oct16(f[1]); r.P = Oct16(f[2]); r.B = Oct16(f[3]); r.L = Oct16(f[4]);
            r.A = Oct16(f[5]); r.T = Oct16(f[6]); r.X = Oct16(f[7]); r.STS = Oct16(f[8]);
            return r;
        }

        static uint Oct(string s) => Convert.ToUInt32(s, 8);
        static ushort Oct16(string s) => (ushort)Convert.ToUInt32(s, 8);

        #endregion Vector file reader
    }
}
