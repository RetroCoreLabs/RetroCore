//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Shared logic for the per-CPU cycle-accuracy DELTA reports (80286 / 80386).
//
// Unlike MooCycleReadout (which only reads the captured silicon cycle counts),
// these fixtures EXECUTE each test on the Cpu8086 at the concrete subclass's
// CpuLevel, read the per-instruction cycle accumulator that ExecuteOne returns
// (the "good-enough" timing model), and compare it against the captured CYCL
// total. They report, per opcode file, how far our cycle count is from silicon
// — exact-match %, mean signed delta (cpu - silicon), mean absolute delta, and
// the single worst case — sorted worst-first so the instructions most in need
// of timing work float to the top.
//
// NOTE: the timing model has no BIU / prefetch-queue beyond the cheap
// length-based "floor" and does not (yet) cost exception delivery, so opcodes
// that raise a fault still show larger deltas — that is expected and itself a
// useful signal.
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Tests.Functional.Moo;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Abstract base for the per-CPU cycle-accuracy delta reports. A concrete
    /// subclass supplies the corpus sub-folder and the <see cref="CpuLevel"/> to
    /// execute at; this base walks the corpus, executes each test, and emits the
    /// per-opcode delta report. A measurement tool, not a gate.
    /// </summary>
    /// <remarks>
    /// Environment knobs:
    ///  - <c>SSTEST_OPCODE_FILTER</c> — regex on the file stem (e.g. "00", "F7").
    ///  - <c>SSTEST_MAX_CASES</c> — cap cases per file (0 / unset = all).
    ///  - <c>SSTEST_REPORT_FILE</c> — absolute path to write the Markdown report.
    /// </remarks>
    public abstract class MooCycleAccuracyBase
    {
        /// <summary>Corpus sub-folder under <c>tests/SingleStep/data/</c> — e.g. <c>"80286"</c>.</summary>
        protected abstract string CpuFolder { get; }

        /// <summary>Silicon level to execute the corpus at.</summary>
        protected abstract CpuLevel Level { get; }

        private sealed class FileStat
        {
            public string Stem = string.Empty;
            public int N;
            public int Exact;
            public int Within1;
            public int Within2;
            public long SilSum;
            public long CpuSum;
            public long DeltaSum;
            public long AbsSum;
            public int MaxAbs;
            public int MaxAbsCpu;
            public int MaxAbsSil;
            public string MaxAbsName = string.Empty;
            public int MinSil = int.MaxValue;   // lowest captured total — closest to pure EU (least prefetch stall)
        }

        /// <summary>
        /// Walk the corpus, execute each test, and emit a per-opcode cycle delta
        /// report (worst mean-absolute-delta first) plus an overall summary.
        /// </summary>
        protected void RunReport()
        {
            string? folder = ResolveDataFolder(CpuFolder);
            if (folder == null)
            {
                Assert.Ignore($"{CpuFolder} MOO corpus not found under tests/SingleStep/data/{CpuFolder}.");
                return;
            }

            string? filter = Environment.GetEnvironmentVariable("SSTEST_OPCODE_FILTER");
            System.Text.RegularExpressions.Regex? rx = string.IsNullOrEmpty(filter)
                ? null
                : new System.Text.RegularExpressions.Regex(filter, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            int maxCases = 0;
            string? mc = Environment.GetEnvironmentVariable("SSTEST_MAX_CASES");
            if (!string.IsNullOrEmpty(mc) && int.TryParse(mc, out int v)) maxCases = v;

            string[] files = Directory.GetFiles(folder, "*.MOO*");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            MooFlatBus bus = new MooFlatBus();
            List<FileStat> stats = new List<FileStat>();

            long gN = 0, gExact = 0, gWithin1 = 0, gWithin2 = 0, gAbs = 0, gDelta = 0, gSil = 0, gCpu = 0;

            for (int fi = 0; fi < files.Length; fi++)
            {
                string file = files[fi];
                string stem = StemOf(file);
                if (rx != null && !rx.IsMatch(stem)) continue;

                MooFile parsed;
                try { parsed = MooReader.Parse(LoadMooBytes(file)); }
                catch { continue; }

                int limit = parsed.TestCount;
                if (maxCases > 0 && maxCases < limit) limit = maxCases;

                FileStat st = new FileStat { Stem = stem };

                for (int i = 0; i < limit; i++)
                {
                    MooTest test = parsed.Tests[i];
                    int sil = test.CycleCount;
                    if (sil <= 0) continue;     // no CYCL data for this test

                    int cpuCycles;
                    try { cpuCycles = ExecuteForCycles(bus, test); }
                    catch { continue; }          // skip cases that throw outright

                    int delta = cpuCycles - sil;
                    int ad = delta < 0 ? -delta : delta;

                    st.N++;
                    if (sil < st.MinSil) st.MinSil = sil;
                    st.SilSum += sil;
                    st.CpuSum += cpuCycles;
                    st.DeltaSum += delta;
                    st.AbsSum += ad;
                    if (delta == 0) st.Exact++;
                    if (ad <= 1) st.Within1++;
                    if (ad <= 2) st.Within2++;
                    if (ad > st.MaxAbs)
                    {
                        st.MaxAbs = ad;
                        st.MaxAbsCpu = cpuCycles;
                        st.MaxAbsSil = sil;
                        st.MaxAbsName = test.Name;
                    }
                }

                if (st.N == 0) continue;
                stats.Add(st);
                gN += st.N; gExact += st.Exact; gWithin1 += st.Within1; gWithin2 += st.Within2;
                gAbs += st.AbsSum; gDelta += st.DeltaSum; gSil += st.SilSum; gCpu += st.CpuSum;
            }

            // Worst mean-absolute-delta first.
            stats.Sort((a, b) =>
            {
                double ma = a.N > 0 ? (double)a.AbsSum / a.N : 0;
                double mb = b.N > 0 ? (double)b.AbsSum / b.N : 0;
                return mb.CompareTo(ma);
            });

            string text = BuildReport(CpuFolder,
                CycleTiming.CycleTables.PrefetchBaseFor(Level),
                CycleTiming.CycleTables.PrefetchPerByteFor(Level),
                stats, gN, gExact, gWithin1, gWithin2, gAbs, gDelta, gSil, gCpu);
            TestContext.Out.WriteLine(text);

            string? reportFile = Environment.GetEnvironmentVariable("SSTEST_REPORT_FILE");
            if (!string.IsNullOrEmpty(reportFile))
            {
                try { File.WriteAllText(reportFile, text); } catch { /* best-effort */ }
            }

            Assert.That(gN, Is.GreaterThan(0), $"No executable cycle-bearing {CpuFolder} tests found.");
        }

        // ── Execute one test, return our cycle count ────────────────────

        private int ExecuteForCycles(MooFlatBus bus, MooTest test)
        {
            bus.ResetDirty();
            Cpu8086 cpu = new Cpu8086(bus, Level);
            cpu.Reset();

            MooRegisterSet ir = test.Initial.Registers;
            if (ir.Is32Bit)
            {
                // 80386 corpus — 32-bit RG32 layout. Load the full 32-bit GPRs
                // and the segment / EIP / EFLAGS from their 32-bit indices.
                cpu.Registers.State.EAX = Val(ir, MooRegIndex.Eax);
                cpu.Registers.State.EBX = Val(ir, MooRegIndex.Ebx);
                cpu.Registers.State.ECX = Val(ir, MooRegIndex.Ecx);
                cpu.Registers.State.EDX = Val(ir, MooRegIndex.Edx);
                cpu.Registers.State.ESI = Val(ir, MooRegIndex.Esi);
                cpu.Registers.State.EDI = Val(ir, MooRegIndex.Edi);
                cpu.Registers.State.EBP = Val(ir, MooRegIndex.Ebp);
                cpu.Registers.State.ESP = Val(ir, MooRegIndex.Esp);
                cpu.Registers.State.CS = (ushort)Val(ir, MooRegIndex.Cs32);
                cpu.Registers.State.DS = (ushort)Val(ir, MooRegIndex.Ds32);
                cpu.Registers.State.ES = (ushort)Val(ir, MooRegIndex.Es32);
                cpu.Registers.State.SS = (ushort)Val(ir, MooRegIndex.Ss32);
                cpu.Registers.State.FS = (ushort)Val(ir, MooRegIndex.Fs32);
                cpu.Registers.State.GS = (ushort)Val(ir, MooRegIndex.Gs32);
                cpu.Registers.State.EIP = Val(ir, MooRegIndex.Eip);
                FlagCompute.UnpackFlags(ref cpu.Registers.State, (ushort)Val(ir, MooRegIndex.Eflags));
            }
            else
            {
                // 16-bit REGS layout (80286 corpus).
                cpu.Registers.State.AX = (ushort)Val(ir, MooRegIndex.Ax);
                cpu.Registers.State.BX = (ushort)Val(ir, MooRegIndex.Bx);
                cpu.Registers.State.CX = (ushort)Val(ir, MooRegIndex.Cx);
                cpu.Registers.State.DX = (ushort)Val(ir, MooRegIndex.Dx);
                cpu.Registers.State.CS = (ushort)Val(ir, MooRegIndex.Cs);
                cpu.Registers.State.SS = (ushort)Val(ir, MooRegIndex.Ss);
                cpu.Registers.State.DS = (ushort)Val(ir, MooRegIndex.Ds);
                cpu.Registers.State.ES = (ushort)Val(ir, MooRegIndex.Es);
                cpu.Registers.State.SP = (ushort)Val(ir, MooRegIndex.Sp);
                cpu.Registers.State.BP = (ushort)Val(ir, MooRegIndex.Bp);
                cpu.Registers.State.SI = (ushort)Val(ir, MooRegIndex.Si);
                cpu.Registers.State.DI = (ushort)Val(ir, MooRegIndex.Di);
                cpu.Registers.State.IP = (ushort)Val(ir, MooRegIndex.Ip);
                FlagCompute.UnpackFlags(ref cpu.Registers.State, (ushort)Val(ir, MooRegIndex.Flags));
            }

            for (int i = 0; i < test.Initial.RamCount; i++)
            {
                MooRamEntry e = test.Initial.Ram[i];
                bus.LoadCell(e.Address, e.Value);
            }

            // The whole instruction's clocks, also for a REP string instruction done over several calls.
            return RepTestRun.RunWhole(cpu);
        }

        private static uint Val(MooRegisterSet set, int index)
        {
            set.TryGetValue(index, out uint x);
            return x;
        }

        // ── Report formatting (Markdown) ────────────────────────────────

        private static string BuildReport(string cpuFolder, int prefetchBase, int prefetchPerByte,
            List<FileStat> stats,
            long gN, long gExact, long gWithin1, long gWithin2,
            long gAbs, long gDelta, long gSil, long gCpu)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"# {cpuFolder} cycle-accuracy delta report");
            sb.AppendLine();
            sb.AppendLine("Per-opcode comparison of this core's per-instruction cycle count");
            sb.AppendLine("(the \"good-enough\" timing model) against the captured silicon CYCL total.");
            sb.AppendLine("Delta = cpu - silicon (positive = we over-count, negative = we under-count).");
            sb.AppendLine("Exception-raising opcodes show large deltas because fault-delivery cycles");
            sb.AppendLine("and the full BIU/prefetch queue are not modelled. Sorted worst mean-|delta| first.");
            sb.AppendLine();

            double oExactPct = gN > 0 ? 100.0 * gExact / gN : 0;
            double oW1 = gN > 0 ? 100.0 * gWithin1 / gN : 0;
            double oW2 = gN > 0 ? 100.0 * gWithin2 / gN : 0;
            double oMeanAbs = gN > 0 ? (double)gAbs / gN : 0;
            double oMeanDelta = gN > 0 ? (double)gDelta / gN : 0;
            double oMeanSil = gN > 0 ? (double)gSil / gN : 0;
            double oMeanCpu = gN > 0 ? (double)gCpu / gN : 0;

            sb.AppendLine("## Overall");
            sb.AppendLine();
            sb.AppendLine($"- tests compared: {gN}");
            sb.AppendLine($"- exact match: {oExactPct:F2}%  (within +/-1: {oW1:F2}%, within +/-2: {oW2:F2}%)");
            sb.AppendLine($"- mean silicon cycles: {oMeanSil:F2}, mean cpu cycles: {oMeanCpu:F2}");
            sb.AppendLine($"- mean signed delta: {oMeanDelta:+0.00;-0.00;0.00}, mean |delta|: {oMeanAbs:F2}");
            sb.AppendLine();

            // The "derived EU" column is the corpus-implied execution cost:
            // min(captured) minus the model's fetch floor for a representative
            // 3-byte encoding. It is a DERIVATION GUIDE for wiring an opcode's
            // timing slot from the silicon captures (especially the otherwise-
            // unwired 0F two-byte opcodes) — read it, sanity-check it, and bake
            // it into the per-CPU slot value.
            int floor3 = prefetchBase + 3 * prefetchPerByte;

            sb.AppendLine("## Per-opcode (worst first)");
            sb.AppendLine();
            sb.AppendLine($"Derived-EU guide = min(sil) − floor(3-byte) where floor(3-byte) = {floor3}.");
            sb.AppendLine();
            sb.AppendLine("| opcode | n | exact% | +/-1% | mean sil | min sil | derived EU | mean cpu | mean d | mean |d| | max |d| | worst case |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
            for (int i = 0; i < stats.Count; i++)
            {
                FileStat s = stats[i];
                double exactPct = 100.0 * s.Exact / s.N;
                double w1 = 100.0 * s.Within1 / s.N;
                double meanSil = (double)s.SilSum / s.N;
                double meanCpu = (double)s.CpuSum / s.N;
                double meanDelta = (double)s.DeltaSum / s.N;
                double meanAbs = (double)s.AbsSum / s.N;
                int minSil = s.MinSil == int.MaxValue ? 0 : s.MinSil;
                int derivedEu = minSil - floor3;
                if (derivedEu < 1) derivedEu = 1;
                sb.AppendLine(
                    $"| {s.Stem} | {s.N} | {exactPct:F1} | {w1:F1} | {meanSil:F1} | {minSil} | {derivedEu} | {meanCpu:F1} | "
                    + $"{meanDelta:+0.0;-0.0;0.0} | {meanAbs:F2} | {s.MaxAbs} ({s.MaxAbsCpu}v{s.MaxAbsSil}) | {s.MaxAbsName} |");
            }
            return sb.ToString();
        }

        // ── File helpers ────────────────────────────────────────────────

        private static byte[] LoadMooBytes(string path)
        {
            if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                using FileStream fs = File.OpenRead(path);
                using GZipStream gz = new GZipStream(fs, CompressionMode.Decompress);
                using MemoryStream ms = new MemoryStream();
                gz.CopyTo(ms);
                return ms.ToArray();
            }
            return File.ReadAllBytes(path);
        }

        private static string StemOf(string path)
        {
            string name = Path.GetFileName(path);
            if (name.EndsWith(".MOO.gz", StringComparison.OrdinalIgnoreCase)) return name.Substring(0, name.Length - 7);
            if (name.EndsWith(".MOO", StringComparison.OrdinalIgnoreCase)) return name.Substring(0, name.Length - 4);
            return name;
        }

        private static string? ResolveDataFolder(string cpuFolder)
        {
            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "tests", "SingleStep", "data", cpuFolder);
                if (Directory.Exists(candidate)) return candidate;
                dir = dir.Parent;
            }
            return null;
        }
    }
}
