//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RetroCore.CPU.SPARC;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Diagnostic: run OpenBIOS for N instructions, sample PC every K
    /// instructions, bucket samples by the symbol they fall into (from
    /// openbios-builtin.syms), print the top-N hot symbols. Tells us which
    /// function the boot is spending time in without needing per-instruction
    /// disassembly.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not a regression gate — falls Inconclusive when either the symbol
    /// file or the OpenBIOS PROM is missing. Run locally when investigating
    /// where boot stalls.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class Sun4mPcHistogramTests
    {
        private const uint Sun4mPromBase = 0xFFD0_0000u;

        private static string ResolveRomsRoot()
        {
            string? env = Environment.GetEnvironmentVariable("SUN4M_ROMS_ROOT");
            if (!string.IsNullOrEmpty(env)) return env;
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Path.Combine(docs, "RetroCore", "Machines", "Sun4m");
        }

        /// <summary>Path to the symboled OpenBIOS .syms file. Set <c>SUN4M_SYMS</c> env var to override.</summary>
        private static string ResolveSymsPath()
        {
            string? env = Environment.GetEnvironmentVariable("SUN4M_SYMS");
            if (!string.IsNullOrEmpty(env)) return env;
            return @"E:\Dev\Emulators\Sparc\openbios\output\openbios-builtin.syms";
        }

        [Test]
        public void SS5_PcHistogram_TopSymbols()
        {
            string romsRoot = ResolveRomsRoot();
            string romsSubdir = Path.Combine(romsRoot, "Roms");
            if (!Directory.Exists(romsSubdir))
            {
                Assert.Inconclusive($"PROM not in {romsSubdir} — get the openbios-sparc32 image.");
                return;
            }

            string symsPath = ResolveSymsPath();
            if (!File.Exists(symsPath))
            {
                Assert.Inconclusive($"Symbol file not found: {symsPath}. Set SUN4M_SYMS env var or rebuild OpenBIOS with the no-strip output.");
                return;
            }

            // Parse the .syms file. Format: "<hex-addr> <type-letter> <name>" per line.
            (uint addr, string name)[] symbols = ParseSyms(symsPath);
            TestContext.Out.WriteLine($"[histogram] loaded {symbols.Length} symbols from {symsPath}");

            // OpenBIOS by NAME: the symbol file and the hot PCs are OpenBIOS's, and with the real
            // Sun PROM (ss5.bin) in the Roms folder FromRomDirectory would load that instead.
            string loadedPath = Path.Combine(romsRoot, "Roms", "openbios-sparc32");
            if (!File.Exists(loadedPath))
            {
                Assert.Inconclusive($"OpenBIOS PROM not at {loadedPath}.");
                return;
            }
            Sun4mMachine machine = new Sun4mMachine("ss5", File.ReadAllBytes(loadedPath));

            machine.Reset();
            // Sun4mMachine.Reset() now seeds PC/NPC/TBR/ET — no extra setup
            // needed here. Same path the retrocore-cli runner takes.

            // Bucket: symbol-name -> sample count. Sample every K instructions.
            // Tracing OFF for speed — we just need PC samples.
            const int InstructionBudget = 100_000_000;
            const int SampleInterval = 1_000;
            Dictionary<string, int> buckets = new Dictionary<string, int>(2048);
            int samples = 0;
            int executed = 0;
            for (int i = 0; i < InstructionBudget; i++)
            {
                if (machine.Sparc.State.HaltedFlag != 0) break;
                machine.Step();
                executed++;
                if ((i & (SampleInterval - 1)) == 0)
                {
                    uint pc = machine.Sparc.State.PC;
                    string sym = LookupSymbol(symbols, pc);
                    if (buckets.TryGetValue(sym, out int c))
                        buckets[sym] = c + 1;
                    else
                        buckets[sym] = 1;
                    samples++;
                }
            }

            // Sort by count desc, take top 30.
            List<KeyValuePair<string, int>> top = new List<KeyValuePair<string, int>>(buckets);
            top.Sort((a, b) => b.Value.CompareTo(a.Value));

            TestContext.Out.WriteLine($"[histogram] {executed:N0} instructions retired, {samples:N0} PC samples");
            TestContext.Out.WriteLine($"[histogram] final PC: 0x{machine.Sparc.State.PC:X8}, halted: {machine.Sparc.State.HaltedFlag != 0}");
            TestContext.Out.WriteLine($"[histogram] top hot symbols:");
            int show = top.Count < 30 ? top.Count : 30;
            for (int i = 0; i < show; i++)
            {
                double pct = 100.0 * top[i].Value / samples;
                TestContext.Out.WriteLine($"  {pct,6:F2}%  {top[i].Value,8:N0}  {top[i].Key}");
            }

            Assert.That(executed, Is.GreaterThan(0));
        }

        /// <summary>
        /// Finer-grained variant: bucket PC samples by raw address (rounded
        /// to 4-byte boundary) instead of by symbol. The previous test
        /// shows arch_init dominates, but arch_init covers 0xFFD014F8 to
        /// 0xFFD02128 — 780 instructions. This test surfaces the specific
        /// addresses where the boot is spending time, which we can then
        /// cross-reference against the OpenBIOS disassembly.
        /// </summary>
        [Test]
        public void SS5_PcHistogram_RawAddresses()
        {
            string romsRoot = ResolveRomsRoot();
            string romsSubdir = Path.Combine(romsRoot, "Roms");
            if (!Directory.Exists(romsSubdir))
            {
                Assert.Inconclusive($"PROM not in {romsSubdir}.");
                return;
            }

            // OpenBIOS by NAME: the symbol file and the hot PCs are OpenBIOS's, and with the real
            // Sun PROM (ss5.bin) in the Roms folder FromRomDirectory would load that instead.
            string loadedPath = Path.Combine(romsRoot, "Roms", "openbios-sparc32");
            if (!File.Exists(loadedPath))
            {
                Assert.Inconclusive($"OpenBIOS PROM not at {loadedPath}.");
                return;
            }
            Sun4mMachine machine = new Sun4mMachine("ss5", File.ReadAllBytes(loadedPath));

            machine.Reset();
            // Sun4mMachine.Reset() now seeds PC/NPC/TBR/ET — no extra setup
            // needed here. Same path the retrocore-cli runner takes.

            // Capture ttya too — if anything emits, we want to know.
            System.Text.StringBuilder ttya = new System.Text.StringBuilder();
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if (b >= 0x20 && b < 0x7F) ttya.Append((char)b);
                else if (b == (byte)'\n' || b == (byte)'\r' || b == (byte)'\t') ttya.Append((char)b);
                else ttya.Append($"\\x{b:X2}");
            };

            const int InstructionBudget = 2_000_000_000;
            const int SampleInterval = 1024;
            Dictionary<uint, int> buckets = new Dictionary<uint, int>(8192);
            int samples = 0;
            int executed = 0;
            for (int i = 0; i < InstructionBudget; i++)
            {
                if (machine.Sparc.State.HaltedFlag != 0) break;
                machine.Step();
                executed++;
                if ((i & (SampleInterval - 1)) == 0)
                {
                    uint pc = machine.Sparc.State.PC & ~3u;
                    if (buckets.TryGetValue(pc, out int c))
                        buckets[pc] = c + 1;
                    else
                        buckets[pc] = 1;
                    samples++;
                }
            }

            List<KeyValuePair<uint, int>> top = new List<KeyValuePair<uint, int>>(buckets);
            top.Sort((a, b) => b.Value.CompareTo(a.Value));

            TestContext.Out.WriteLine($"[raw-hist] {executed:N0} instructions, {samples:N0} samples, {buckets.Count:N0} unique PCs");
            TestContext.Out.WriteLine($"[raw-hist] final PC: 0x{machine.Sparc.State.PC:X8}, halted: {machine.Sparc.State.HaltedFlag != 0}");
            TestContext.Out.WriteLine($"[raw-hist] ttya ({ttya.Length} bytes): {ttya}");
            TestContext.Out.WriteLine($"[raw-hist] top 50 hot PCs:");
            int show = top.Count < 50 ? top.Count : 50;
            for (int i = 0; i < show; i++)
            {
                double pct = 100.0 * top[i].Value / samples;
                TestContext.Out.WriteLine($"  {pct,6:F2}%  {top[i].Value,8:N0}  0x{top[i].Key:X8}");
            }

            Assert.That(executed, Is.GreaterThan(0));
        }

        // ── Symbol table parsing ─────────────────────────────────────────

        private static (uint addr, string name)[] ParseSyms(string path)
        {
            List<(uint, string)> list = new List<(uint, string)>(8192);
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                int sp1 = line.IndexOf(' ');
                if (sp1 <= 0) continue;
                int sp2 = line.IndexOf(' ', sp1 + 1);
                if (sp2 <= 0) continue;
                string hex = line.Substring(0, sp1);
                string name = line.Substring(sp2 + 1).Trim();
                if (uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint addr))
                {
                    list.Add((addr, name));
                }
            }
            (uint, string)[] arr = list.ToArray();
            Array.Sort(arr, (a, b) => a.Item1.CompareTo(b.Item1));
            return arr;
        }

        /// <summary>Binary search for the symbol covering <paramref name="pc"/> — returns the symbol whose address is the greatest one ≤ pc.</summary>
        private static string LookupSymbol((uint addr, string name)[] symbols, uint pc)
        {
            if (symbols.Length == 0) return "<no-syms>";
            int lo = 0, hi = symbols.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (symbols[mid].addr <= pc) lo = mid;
                else hi = mid - 1;
            }
            return symbols[lo].name;
        }
    }
}
