//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Shared scaffolding for the MOO-format SingleStepTests conformance harnesses
// (80286 + 80386). Owns the file walk, gzip handling, environment knobs,
// per-opcode reporting, and the register/RAM comparison helpers. Each concrete
// fixture supplies only the CPU-level-specific per-test runner.
//

using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using RetroCore.CPU.Intelx86.Tests.Functional.Moo;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Abstract base for the MOO conformance fixtures. Concrete subclasses
    /// (80286 / 80386) declare the data sub-folder and CPU identity and
    /// implement <see cref="RunCase"/>; this base resolves the corpus, walks
    /// every <c>.MOO</c> / <c>.MOO.gz</c> file, runs each test, and fails the
    /// fixture if ANY case diverges from the captured silicon result.
    /// </summary>
    /// <remarks>
    /// The fixture is marked <c>[Explicit]</c>: each corpus is hundreds of
    /// thousands to millions of single-step vectors — far too slow for the
    /// standard CI loop — so an operator runs it on demand. It is NOT
    /// informational: any mismatch calls <c>Assert.Fail</c>, so a green run is
    /// a real 100%-conformance gate. Environment knobs:
    ///  - <c>SSTEST_MAX_CASES</c> — cap cases per opcode file (0 / unset = all).
    ///  - <c>SSTEST_OPCODE_FILTER</c> — regex on the file stem (e.g. "90", "0F").
    ///  - <c>SSTEST_REPORT_FILE</c> — absolute path to also write the report to.
    ///  - <c>SSTEST_FIRST_FAIL_DETAIL</c> — "1" to print the first failure per file.
    /// </remarks>
    public abstract class MooHarnessBase
    {
        /// <summary>
        /// FLAGS / EFLAGS bits this core actually models, used to scope the
        /// flag comparison: CF, reserved-1, PF, AF, ZF, SF, TF, IF, DF, OF.
        /// Bits 3 / 5 (reserved-0), 12–13 (IOPL), 14 (NT), 15 (reserved) and
        /// the 80386 upper-EFLAGS bits are NOT modelled and are excluded from
        /// the gate — the same honest treatment as the prefetch instruction
        /// pointer.
        /// </summary>
        protected const ushort ModeledFlagsMask = 0x0FD7;

        /// <summary>
        /// The start of the folder name of a MOO data set under <c>TestData</c> in the RetroCore
        /// data folder; the processor's number follows it: <c>TestData/Moo80286</c>,
        /// <c>TestData/Moo80386</c>.
        /// </summary>
        internal const string TestDataAreaPrefix = "Moo";

        /// <summary>
        /// The processor's number, which names the data set: <c>"80286"</c> or <c>"80386"</c>. The
        /// files are in <c>&lt;data folder&gt;/TestData/Moo80286</c> (or <c>Moo80386</c>) of the
        /// RetroCore data folder.
        /// </summary>
        protected abstract string CpuFolderName { get; }

        /// <summary>Human-readable suite name for report headers.</summary>
        protected abstract string SuiteName { get; }

        /// <summary>
        /// Run one MOO test against a freshly-reset CPU of the concrete
        /// fixture's silicon level.
        /// </summary>
        /// <remarks>
        /// The return value gates ONLY the architectural state that an emulator
        /// can reproduce without a BIU prefetch-queue model — general-purpose
        /// registers, segments, flags, control registers, memory, and exception
        /// delivery. The instruction pointer is reported separately via
        /// <paramref name="ipMatched"/>: dbalsom's 286/386 captures snapshot the
        /// BIU's IP register (which leads the logical IP by the prefetch-queue
        /// contents), so a non-prefetching core diverges on IP/EIP by design.
        /// That divergence is counted, not failed.
        /// </remarks>
        /// <param name="file">The owning MOO file (for the file-level default undefined-bit mask).</param>
        /// <param name="test">The test vector to run.</param>
        /// <param name="ipMatched">Receives whether IP / EIP also matched the capture.</param>
        /// <param name="reason">Receives a short divergence description when the result is <c>false</c>.</param>
        /// <returns><c>true</c> when every gated (non-IP) field matched the captured final state (modulo undefined bits).</returns>
        protected abstract bool RunCase(MooFile file, MooTest test, out bool ipMatched, out string reason);

        /// <summary>
        /// Walk the corpus and assert 100% conformance. FAILS, with a text that
        /// names the folder, when the data set is not in the RetroCore data folder
        /// (<c>tests/SingleStep/download-testdata.ps1</c> fetches it there). It is
        /// never skipped for missing data: a skipped run looks green and proves
        /// nothing.
        /// </summary>
        protected void RunCorpus()
        {
            string folder = TestDataFiles.Folder(TestDataAreaPrefix + CpuFolderName);

            int maxCases = ReadIntEnv("SSTEST_MAX_CASES", 0);
            string? filter = Environment.GetEnvironmentVariable("SSTEST_OPCODE_FILTER");
            System.Text.RegularExpressions.Regex? rx = string.IsNullOrEmpty(filter)
                ? null
                : new System.Text.RegularExpressions.Regex(filter, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string? reportFile = Environment.GetEnvironmentVariable("SSTEST_REPORT_FILE");
            bool firstFailDetail = Environment.GetEnvironmentVariable("SSTEST_FIRST_FAIL_DETAIL") == "1";
            int.TryParse(Environment.GetEnvironmentVariable("SSTEST_FAIL_SAMPLES"), out int failSamples);

            // Accept both compressed (.MOO.gz) and plain (.MOO). A single
            // "*.MOO*" glob covers both forms without the Windows 3-char
            // wildcard quirk that makes "*.MOO" also match "*.MOO.gz" (which
            // would double-count every gzipped file).
            string[] files = RequireDataFiles(CpuFolderName);

            StringBuilder report = new StringBuilder();
            report.AppendLine($"{SuiteName} conformance — {files.Length} files in {folder}");

            long totalPass = 0;
            long totalFail = 0;
            long totalIpDiverge = 0;
            int filesWithFailures = 0;

            for (int fi = 0; fi < files.Length; fi++)
            {
                string file = files[fi];
                string stem = StemOf(file);
                if (rx != null && !rx.IsMatch(stem)) continue;

                MooFile parsed;
                try
                {
                    byte[] bytes = LoadMooBytes(file);
                    parsed = MooReader.Parse(bytes);
                }
                catch (Exception ex)
                {
                    string line = $"  {stem}: LOAD FAILED — {ex.GetType().Name}: {ex.Message}";
                    TestContext.Out.WriteLine(line);
                    report.AppendLine(line);
                    totalFail++;
                    filesWithFailures++;
                    continue;
                }

                int pass = 0;
                int fail = 0;
                int ipDiverge = 0;
                string firstFail = string.Empty;
                System.Collections.Generic.List<string> sampleLines = new System.Collections.Generic.List<string>();

                int limit = parsed.TestCount;
                if (maxCases > 0 && maxCases < limit) limit = maxCases;

                for (int i = 0; i < limit; i++)
                {
                    MooTest test = parsed.Tests[i];
                    bool ok;
                    bool ipMatched;
                    string reason;
                    try
                    {
                        ok = RunCase(parsed, test, out ipMatched, out reason);
                    }
                    catch (Exception ex)
                    {
                        // A per-case exception (bad decode, index range, etc.)
                        // is a failure for that case — never an abort of the
                        // whole corpus. Without this guard one bad opcode file
                        // would kill the entire run before the report is written.
                        ok = false;
                        ipMatched = false;
                        reason = $"threw {ex.GetType().Name}: {ex.Message}";
                    }
                    if (ok)
                    {
                        pass++;
                        if (!ipMatched) ipDiverge++;
                    }
                    else
                    {
                        fail++;
                        if (firstFail.Length == 0)
                        {
                            string excInfo = test.Exception.Present
                                ? $" exc=#{test.Exception.Number}"
                                : " exc=none";
                            firstFail = $"#{test.Index} '{test.Name}' bytes=[{HexBytes(test.Bytes, test.ByteCount)}] {reason}{excInfo}{InitRegs(test)}{FinalRegs(test)}";
                        }
                        // Optional multi-sample diagnostic (SSTEST_FAIL_SAMPLES=N):
                        // dump the first N failing cases' init/expected state so a
                        // pattern in spec-undefined flags can be reverse-engineered.
                        if (failSamples > 0 && sampleLines.Count < failSamples)
                        {
                            string excI = test.Exception.Present ? $" exc=#{test.Exception.Number}" : " exc=none";
                            sampleLines.Add($"    SAMPLE #{test.Index} '{test.Name}' {reason}{excI}{InitRegs(test)}{FinalRegs(test)}");
                        }
                    }
                }

                totalPass += pass;
                totalFail += fail;
                totalIpDiverge += ipDiverge;
                if (fail > 0) filesWithFailures++;

                string row = $"  {stem}: pass={pass} fail={fail} ip-diverge={ipDiverge}"
                    + (firstFailDetail && firstFail.Length > 0 ? $"  firstFail={firstFail}" : string.Empty);
                TestContext.Out.WriteLine(row);
                report.AppendLine(row);
                for (int s = 0; s < sampleLines.Count; s++)
                {
                    TestContext.Out.WriteLine(sampleLines[s]);
                    report.AppendLine(sampleLines[s]);
                }
            }

            // ip-diverge counts cases that matched all gated state but whose
            // IP/EIP differed from the capture — the expected prefetch-queue
            // effect, reported for visibility but NOT a gate failure.
            string total = $"{SuiteName} totals: pass={totalPass} fail={totalFail} ip-diverge={totalIpDiverge} files-with-failures={filesWithFailures}";
            TestContext.Out.WriteLine(total);
            report.AppendLine(total);

            if (!string.IsNullOrEmpty(reportFile))
            {
                try { File.WriteAllText(reportFile, report.ToString()); } catch { /* best-effort side report */ }
            }

            if (totalFail > 0)
            {
                Assert.Fail(total + " — see test output for per-opcode rows (set SSTEST_FIRST_FAIL_DETAIL=1 for first-failure detail).");
            }
        }

        // ── Shared comparison helpers (used by concrete runners) ────────

        /// <summary>
        /// Load a test's initial RAM cells into the flat bus.
        /// </summary>
        /// <param name="bus">Target harness bus.</param>
        /// <param name="state">The state whose <c>RAM </c> cells to write.</param>
        protected static void LoadRam(MooFlatBus bus, MooState state)
        {
            for (int i = 0; i < state.RamCount; i++)
            {
                MooRamEntry e = state.Ram[i];
                bus.LoadCell(e.Address, e.Value);
            }
        }

        /// <summary>
        /// Compare every final RAM cell against the bus, masking the pushed
        /// FLAGS word's undefined bits when the test raised an exception.
        /// </summary>
        /// <param name="bus">Harness bus holding the post-execution memory.</param>
        /// <param name="finalState">The expected final state.</param>
        /// <param name="exc">The test's exception record (for the flags-on-stack address).</param>
        /// <param name="flagsIgnoreMask">Bits to ignore in the stacked FLAGS word (low 16 bits used): the undefined and/or unmodelled flag bits.</param>
        /// <param name="reason">Receives a description of the first mismatching cell.</param>
        /// <returns><c>true</c> when every final RAM cell matches.</returns>
        protected static bool CompareRam(MooFlatBus bus, MooState finalState, MooException exc, uint flagsIgnoreMask, out string reason)
        {
            int len = bus.Memory.Length;
            for (int i = 0; i < finalState.RamCount; i++)
            {
                MooRamEntry e = finalState.Ram[i];
                byte actual = bus.Memory[e.Address % (uint)len];
                byte expected = e.Value;

                byte mask = 0;
                if (exc.Present)
                {
                    // The pushed FLAGS word occupies [FlagsAddressOnStack, +1];
                    // ignore its undefined / unmodelled bits on compare.
                    if (e.Address == exc.FlagsAddressOnStack) mask = (byte)(flagsIgnoreMask & 0xFF);
                    else if (e.Address == exc.FlagsAddressOnStack + 1) mask = (byte)((flagsIgnoreMask >> 8) & 0xFF);
                }

                byte keep = (byte)~mask;
                if ((actual & keep) != (expected & keep))
                {
                    reason = $"mem[{e.Address:X6}] exp={expected:X2} got={actual:X2}";
                    return false;
                }
            }
            reason = string.Empty;
            return true;
        }

        /// <summary>
        /// Resolve the FLAGS-register DEFINED-bit validity mask for a test: a
        /// set bit marks a flag the suite considers defined and to be compared.
        /// Uses the final state's per-register mask if present, else the
        /// file-level default, else all-defined (<c>0xFFFFFFFF</c>) when the
        /// test carries no mask.
        /// </summary>
        /// <param name="file">The owning MOO file.</param>
        /// <param name="test">The test vector.</param>
        /// <param name="flagsIndex">Canonical register index of FLAGS / EFLAGS.</param>
        /// <returns>The defined-bit mask; <c>0xFFFFFFFF</c> when no mask applies.</returns>
        protected static uint ResolveFlagsDefinedMask(MooFile file, MooTest test, int flagsIndex)
        {
            if (test.Final.Registers.TryGetMask(flagsIndex, out uint m)) return m;
            if (file.DefaultMask != null && file.DefaultMask.TryGetMask(flagsIndex, out uint dm)) return dm;
            return 0xFFFFFFFFu;
        }

        /// <summary>
        /// Compute the expected value of a register: the final snapshot's value
        /// if it changed, otherwise the initial snapshot's value (MOO final
        /// states are sparse — only changed registers are listed).
        /// </summary>
        /// <param name="initial">Initial register snapshot.</param>
        /// <param name="final">Final (sparse) register snapshot.</param>
        /// <param name="index">Canonical register index.</param>
        /// <returns>The expected post-execution register value.</returns>
        protected static uint ExpectedReg(MooRegisterSet initial, MooRegisterSet final, int index)
        {
            if (final.TryGetValue(index, out uint fv)) return fv;
            if (initial.TryGetValue(index, out uint iv)) return iv;
            return 0;
        }

        // ── File / path helpers ─────────────────────────────────────────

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
            // Strip ".MOO.gz" or ".MOO" to leave the opcode stem.
            if (name.EndsWith(".MOO.gz", StringComparison.OrdinalIgnoreCase))
            {
                return name.Substring(0, name.Length - 7);
            }
            if (name.EndsWith(".MOO", StringComparison.OrdinalIgnoreCase))
            {
                return name.Substring(0, name.Length - 4);
            }
            return name;
        }

        private static int ReadIntEnv(string name, int fallback)
        {
            string? s = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrEmpty(s) && int.TryParse(s, out int v)) return v;
            return fallback;
        }

        /// <summary>
        /// Diagnostic dump of a few initial 16-bit registers from a test's
        /// pre-state — appended to the first-failure line so a divergence can
        /// be correlated with the effective-address inputs (SI / BP / DI /
        /// BX) and segment bases without re-parsing the MOO file by hand.
        /// </summary>
        /// <param name="test">The failing test vector.</param>
        /// <returns>A space-prefixed register dump string.</returns>
        private static string InitRegs(MooTest test)
        {
            MooRegisterSet r = test.Initial.Registers;
            r.TryGetValue(Moo.MooRegIndex.Ax, out uint ax);
            r.TryGetValue(Moo.MooRegIndex.Flags, out uint fl);
            r.TryGetValue(Moo.MooRegIndex.Bx, out uint bx);
            r.TryGetValue(Moo.MooRegIndex.Si, out uint si);
            r.TryGetValue(Moo.MooRegIndex.Di, out uint di);
            r.TryGetValue(Moo.MooRegIndex.Bp, out uint bp);
            r.TryGetValue(Moo.MooRegIndex.Sp, out uint sp);
            r.TryGetValue(Moo.MooRegIndex.Ds, out uint ds);
            r.TryGetValue(Moo.MooRegIndex.Ss, out uint ss);
            // 32-bit register layout (RG32) values — present only for the 80386
            // corpus; absent (0) for the 16-bit 80286 set. Printed alongside so
            // the diagnostic shows the true ESP/EAX/etc. the harness loaded.
            r.TryGetValue(Moo.MooRegIndex.Eax, out uint eax);
            r.TryGetValue(Moo.MooRegIndex.Ecx, out uint ecx);
            r.TryGetValue(Moo.MooRegIndex.Ebp, out uint ebp);
            r.TryGetValue(Moo.MooRegIndex.Esp, out uint esp);
            r.TryGetValue(Moo.MooRegIndex.Esi, out uint esi);
            r.TryGetValue(Moo.MooRegIndex.Edi, out uint edi);
            r.TryGetValue(Moo.MooRegIndex.Eflags, out uint efl);
            return $" [AX={ax:X4} FL={fl:X4} BX={bx:X4} SI={si:X4} DI={di:X4} BP={bp:X4} SP={sp:X4} DS={ds:X4} SS={ss:X4}" +
                   $" | EAX={eax:X8} ECX={ecx:X8} EBP={ebp:X8} ESP={esp:X8} ESI={esi:X8} EDI={edi:X8} EFL={efl:X8}]";
        }

        /// <summary>
        /// Diagnostic dump of the EXPECTED final SI / DI / SP / IP / CS for a
        /// failing test (final state is sparse, so absent values fall back to
        /// the initial snapshot). Appended to the first-failure line to expose
        /// how a fault updated the index / stack pointers vs the captured
        /// silicon result.
        /// </summary>
        /// <param name="test">The failing test vector.</param>
        /// <returns>A space-prefixed expected-final dump.</returns>
        private static string FinalRegs(MooTest test)
        {
            MooRegisterSet i = test.Initial.Registers;
            MooRegisterSet f = test.Final.Registers;
            uint si = ExpectedReg(i, f, Moo.MooRegIndex.Si);
            uint di = ExpectedReg(i, f, Moo.MooRegIndex.Di);
            uint sp = ExpectedReg(i, f, Moo.MooRegIndex.Sp);
            uint ip = ExpectedReg(i, f, Moo.MooRegIndex.Ip);
            uint cs = ExpectedReg(i, f, Moo.MooRegIndex.Cs);
            // Expected 32-bit results (RG32) — 80386 corpus only.
            uint eax = ExpectedReg(i, f, Moo.MooRegIndex.Eax);
            uint ecx = ExpectedReg(i, f, Moo.MooRegIndex.Ecx);
            uint ebp = ExpectedReg(i, f, Moo.MooRegIndex.Ebp);
            uint esp = ExpectedReg(i, f, Moo.MooRegIndex.Esp);
            uint efl = ExpectedReg(i, f, Moo.MooRegIndex.Eflags);
            return $" fin[SI={si:X4} DI={di:X4} SP={sp:X4} IP={ip:X4} CS={cs:X4}" +
                   $" | EAX={eax:X8} ECX={ecx:X8} EBP={ebp:X8} ESP={esp:X8} EFL={efl:X8}]";
        }

        private static string HexBytes(byte[] bytes, int count)
        {
            StringBuilder sb = new StringBuilder(count * 3);
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(bytes[i].ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Gives every MOO file (<c>.MOO</c> and <c>.MOO.gz</c>) of one processor's data set,
        /// sorted by name, from <c>&lt;data folder&gt;/TestData/Moo&lt;cpuFolder&gt;</c> of the
        /// RetroCore data folder. Fails the test, with a text that names the folder, when the
        /// folder is not there or holds no MOO file.
        /// </summary>
        /// <param name="cpuFolder">The processor's number (e.g. "80286").</param>
        /// <returns>The full paths of the MOO files; never empty.</returns>
        internal static string[] RequireDataFiles(string cpuFolder)
        {
            return TestDataFiles.RequireFiles(TestDataAreaPrefix + cpuFolder, "*.MOO*");
        }
    }
}
