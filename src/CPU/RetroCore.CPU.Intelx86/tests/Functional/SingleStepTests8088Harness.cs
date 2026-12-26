//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// SingleStepTests/8088 conformance harness (v2 JSON format).
//
// Source of truth: https://github.com/SingleStepTests/8088
// Test data set:   <data folder>/TestData/SingleStep8088/*.json  (323 files,
//                  about 8.2 GB, 10000 tests per opcode, hardware-generated
//                  against a real AMD D8088 in maximum mode). The files are
//                  not kept in the source code: they are the unpacked v2 files
//                  of the project above, put into that folder of the RetroCore
//                  data folder by hand. Nothing here fetches them. (Before the
//                  move to this repository they sat in the old repository's
//                  Emulated.Tests/I8088/SingleStepTests folder.)
//
// The harness is marked [Explicit] for two reasons:
//   1. The scaffolded Cpu8086 in this drop has the ExecuteOne pipeline wired
//      but no opcode handlers beyond NOP, so the executed-instruction
//      validation cannot pass yet. Running this fixture today produces
//      ~all-fail; once the per-opcode handlers land in subsequent commits
//      the pass rate climbs.
//   2. Even fully-implemented, the suite is 3.24 M tests per full run — far
//      too long for the standard CI loop. Operators kick it on demand for
//      regression-pass validation.
//
// Pass-rate methodology: each test asserts (in order) bytes loaded, single
// ExecuteOne retired, every register field matches "final", and every
// memory cell from "final.ram" matches. Any mismatch counts as one failure
// for that opcode group; the harness emits a TestContext summary of pass /
// fail counts per group at the end.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// SingleStepTests/8088 v2 conformance harness — runs the official
    /// 10000-test-per-opcode JSON suite against this package's Cpu8086.
    /// Marked <c>[Explicit]</c>; operators invoke it on demand once the
    /// per-opcode handlers are wired.
    /// </summary>
    [TestFixture]
    [Category("Functional")]
    [Category("SingleStepTests")]
    [Explicit("Needs the SingleStepTests/8088 v2 data set: 323 JSON files, about 8.2 GB unpacked, 3.24 million tests. "
        + "The files are not fetched: put them in TestData/SingleStep8088 in the RetroCore data folder, then ask for this test by name.")]
    public class SingleStepTests8088Harness
    {
        /// <summary>
        /// The folder name of this data set under <c>TestData</c> in the RetroCore data folder
        /// (<c>&lt;data folder&gt;/TestData/SingleStep8088/*.json</c>, one file per opcode group).
        /// </summary>
        internal const string TestDataArea = "SingleStep8088";

        // -----------------------------------------------------------------
        // Per-opcode "officially undefined flag" suppression & pass-rate
        // thresholds. Ported VERBATIM from the legacy harness at
        // Emulated.Tests/I8088/OpcodeTester.cs + TestAllOpcodes.cs so the
        // new SST gate has the SAME accept criteria the legacy CPU was
        // measured against. Rationale: Intel 8086 spec marks several flags
        // as "undefined" for MUL/IMUL/DIV/IDIV/AAM/AAD/AAA/AAS/DAA/DAS and
        // for shift count > 0/1. Real silicon produces values the spec
        // doesn't pin down; SST/8088 was captured from one specific AMD
        // D8088 part and locks in *that part's* values. Matching them in
        // a portable emulator is research work tracked separately in
        // TODO.md (see "Officially-undefined flag conformance backlog").
        // -----------------------------------------------------------------

        /// <summary>
        /// Bit positions of the six FLAGS register fields whose post-instruction
        /// value Intel marks as undefined for certain opcodes. Values are
        /// flag-register bit masks (CF=bit0, PF=bit2, AF=bit4, ZF=bit6, SF=bit7,
        /// OF=bit11) so a single bitwise-OR forms the suppression mask we apply
        /// to both <c>expected</c> and <c>actual</c> before comparing.
        /// </summary>
        [Flags]
        public enum UndefinedFlags : ushort
        {
            None = 0,
            CF = 0x0001,
            PF = 0x0004,
            AF = 0x0010,
            ZF = 0x0040,
            SF = 0x0080,
            OF = 0x0800,
        }

        /// <summary>
        /// When an ignore rule applies. Some flags are undefined only when
        /// the shift count is non-zero (8086 silicon leaves the previous
        /// AF intact when count == 0) or greater than one (OF on
        /// multi-bit shifts).
        /// </summary>
        public enum IgnoreCondition
        {
            Always,
            WhenCountGreaterZero,
            WhenCountGreaterOne,
        }

        private readonly struct IgnoreRule
        {
            public readonly UndefinedFlags Flags;
            public readonly IgnoreCondition Condition;
            public IgnoreRule(UndefinedFlags flags, IgnoreCondition condition)
            {
                Flags = flags;
                Condition = condition;
            }
        }

        // Per-opcode rule store. Keyed by SST filename stem ("F6.4", "D2.7", "27", etc.).
        private readonly Dictionary<string, List<IgnoreRule>> _ignoreRules = new();
        private readonly Dictionary<string, double> _passThresholds = new();

        /// <summary>
        /// Register all per-opcode ignore rules + pass-rate thresholds. Ported
        /// VERBATIM from the legacy <c>Emulated.Tests/I8088/TestAllOpcodes.cs</c>
        /// <c>ConfigureUndefinedFlagRules()</c> method so the new gate has the
        /// SAME tolerance the legacy gate had — any new failure here is a
        /// genuine regression, not a stricter comparison.
        /// </summary>
        private void ConfigureUndefinedFlagRules()
        {
            // D0.x — Shift/Rotate by 1 (8-bit): AF undefined when count > 0.
            // (D0/D1 shifts always have count = 1 so this is "Always" in practice,
            // but kept "WhenCountGreaterZero" to mirror legacy wording.)
            AddIgnore(UndefinedFlags.AF, "D0.4", IgnoreCondition.WhenCountGreaterZero); // SHL byte, 1
            AddIgnore(UndefinedFlags.AF, "D0.5", IgnoreCondition.WhenCountGreaterZero); // SHR byte, 1
            AddIgnore(UndefinedFlags.AF, "D0.7", IgnoreCondition.WhenCountGreaterZero); // SAR byte, 1

            // D1.x — Shift/Rotate by 1 (16-bit).
            AddIgnore(UndefinedFlags.AF, "D1.4", IgnoreCondition.WhenCountGreaterZero); // SHL word, 1
            AddIgnore(UndefinedFlags.AF, "D1.5", IgnoreCondition.WhenCountGreaterZero); // SHR word, 1
            AddIgnore(UndefinedFlags.AF, "D1.7", IgnoreCondition.WhenCountGreaterZero); // SAR word, 1

            // D2.x — Shift/Rotate by CL (8-bit): AF undefined for any count > 0,
            // OF undefined when count > 1 (since OF is only spec-defined for 1-bit shifts).
            AddIgnore(UndefinedFlags.AF, "D2.4", IgnoreCondition.WhenCountGreaterZero); // SHL byte, CL
            AddIgnore(UndefinedFlags.OF, "D2.4", IgnoreCondition.WhenCountGreaterOne);
            AddIgnore(UndefinedFlags.AF, "D2.5", IgnoreCondition.WhenCountGreaterZero); // SHR byte, CL
            AddIgnore(UndefinedFlags.OF, "D2.5", IgnoreCondition.WhenCountGreaterOne);
            AddIgnore(UndefinedFlags.AF, "D2.7", IgnoreCondition.WhenCountGreaterZero); // SAR byte, CL
            AddIgnore(UndefinedFlags.OF, "D2.7", IgnoreCondition.WhenCountGreaterOne);

            // D3.x — Shift/Rotate by CL (16-bit).
            AddIgnore(UndefinedFlags.AF, "D3.4", IgnoreCondition.WhenCountGreaterZero); // SHL word, CL
            AddIgnore(UndefinedFlags.OF, "D3.4", IgnoreCondition.WhenCountGreaterOne);
            AddIgnore(UndefinedFlags.AF, "D3.5", IgnoreCondition.WhenCountGreaterZero); // SHR word, CL
            AddIgnore(UndefinedFlags.OF, "D3.5", IgnoreCondition.WhenCountGreaterOne);
            AddIgnore(UndefinedFlags.AF, "D3.7", IgnoreCondition.WhenCountGreaterZero); // SAR word, CL
            AddIgnore(UndefinedFlags.OF, "D3.7", IgnoreCondition.WhenCountGreaterOne);

            // D4 / D5 — AAM / AAD: OF/AF/CF undefined per Intel 8086 spec.
            AddIgnore(UndefinedFlags.OF | UndefinedFlags.AF | UndefinedFlags.CF, "D4", IgnoreCondition.Always);
            AddIgnore(UndefinedFlags.OF | UndefinedFlags.AF | UndefinedFlags.CF, "D5", IgnoreCondition.Always);

            // F6.4 / F7.4 — MUL byte / word: SF, ZF, AF, PF officially UNDEFINED.
            AddIgnore(UndefinedFlags.SF | UndefinedFlags.ZF | UndefinedFlags.AF | UndefinedFlags.PF, "F6.4", IgnoreCondition.Always);
            AddIgnore(UndefinedFlags.SF | UndefinedFlags.ZF | UndefinedFlags.AF | UndefinedFlags.PF, "F7.4", IgnoreCondition.Always);

            // F6.5 / F7.5 — IMUL byte / word: SF, ZF, AF, PF officially UNDEFINED.
            AddIgnore(UndefinedFlags.SF | UndefinedFlags.ZF | UndefinedFlags.AF | UndefinedFlags.PF, "F6.5", IgnoreCondition.Always);
            AddIgnore(UndefinedFlags.SF | UndefinedFlags.ZF | UndefinedFlags.AF | UndefinedFlags.PF, "F7.5", IgnoreCondition.Always);

            // F6.6 / F7.6 — DIV byte / word: ALL six arithmetic flags UNDEFINED
            // (Intel spec leaves all flags undefined after #DE; even success paths
            // have unspecified flags per the 8086 manual).
            UndefinedFlags allDivIdiv = UndefinedFlags.CF | UndefinedFlags.PF | UndefinedFlags.AF
                                      | UndefinedFlags.ZF | UndefinedFlags.SF | UndefinedFlags.OF;
            AddIgnore(allDivIdiv, "F6.6", IgnoreCondition.Always);
            AddIgnore(allDivIdiv, "F7.6", IgnoreCondition.Always);

            // F6.7 / F7.7 — IDIV byte / word: same — ALL six flags UNDEFINED.
            AddIgnore(allDivIdiv, "F6.7", IgnoreCondition.Always);
            AddIgnore(allDivIdiv, "F7.7", IgnoreCondition.Always);

            // 27 / 2F — DAA / DAS: OF is officially UNDEFINED per Intel 8086 spec.
            AddIgnore(UndefinedFlags.OF, "27", IgnoreCondition.Always);
            AddIgnore(UndefinedFlags.OF, "2F", IgnoreCondition.Always);

            // 37 / 3F — AAA / AAS: OF, SF, ZF, PF officially UNDEFINED; only AF/CF defined.
            AddIgnore(UndefinedFlags.OF | UndefinedFlags.SF | UndefinedFlags.ZF | UndefinedFlags.PF, "37", IgnoreCondition.Always);
            AddIgnore(UndefinedFlags.OF | UndefinedFlags.SF | UndefinedFlags.ZF | UndefinedFlags.PF, "3F", IgnoreCondition.Always);

            // Pass-rate thresholds (legacy values, see Emulated.Tests/I8088/TestAllOpcodes.cs:74-80).
            // DIV ~55.4% / IDIV ~39.3% measured on the legacy CPU; the thresholds here
            // are intentionally lower so the gate doesn't false-fail on real-but-known
            // undefined-flag divergences. The TRUE pass rate (with all flags ignored
            // per the rules above) determines whether we meet the threshold.
            _passThresholds["F6.6"] = 0.50;
            _passThresholds["F7.6"] = 0.50;
            _passThresholds["F6.7"] = 0.35;
            _passThresholds["F7.7"] = 0.35;
        }

        private void AddIgnore(UndefinedFlags flags, string opcode, IgnoreCondition cond)
        {
            if (!_ignoreRules.TryGetValue(opcode, out List<IgnoreRule>? list))
            {
                list = new List<IgnoreRule>();
                _ignoreRules[opcode] = list;
            }
            list.Add(new IgnoreRule(flags, cond));
        }

        /// <summary>
        /// Compute the flag-mask to apply to both expected and actual FLAGS for this
        /// (opcode, test-case) pair. Returns <c>0xFFFF</c> when no rules apply (all
        /// flags checked); clears bits for every flag whose ignore rule fires.
        /// </summary>
        private ushort GetFlagMask(string opcodeGroup, TestCaseDoc tc)
        {
            ushort mask = 0xFFFF;
            if (!_ignoreRules.TryGetValue(opcodeGroup, out List<IgnoreRule>? rules)) return mask;

            int shiftCount = GetShiftCount(tc);
            for (int i = 0; i < rules.Count; i++)
            {
                IgnoreRule rule = rules[i];
                bool apply = rule.Condition switch
                {
                    IgnoreCondition.Always => true,
                    IgnoreCondition.WhenCountGreaterZero => shiftCount > 0,
                    IgnoreCondition.WhenCountGreaterOne => shiftCount > 1,
                    _ => false,
                };
                if (apply) mask &= (ushort)~(ushort)rule.Flags;
            }
            return mask;
        }

        /// <summary>
        /// Decode the shift count from a test case's bytes — needed for the
        /// <see cref="IgnoreCondition.WhenCountGreaterZero"/> /
        /// <see cref="IgnoreCondition.WhenCountGreaterOne"/> conditions on D2/D3 (shift by CL).
        /// Ported VERBATIM from legacy <c>OpcodeTester.GetShiftCount</c>.
        /// </summary>
        private static int GetShiftCount(TestCaseDoc tc)
        {
            if (tc.bytes == null || tc.bytes.Count == 0) return 0;

            // Skip prefixes (segment overrides 0x26/0x2E/0x36/0x3E, FS/GS 0x64/0x65,
            // and LOCK/REPNE/REP 0xF0/0xF2/0xF3) to find the real opcode.
            byte opcode = 0;
            for (int i = 0; i < tc.bytes.Count; i++)
            {
                byte b = (byte)tc.bytes[i];
                if (b == 0x26 || b == 0x2E || b == 0x36 || b == 0x3E
                    || b == 0x64 || b == 0x65
                    || b == 0xF0 || b == 0xF2 || b == 0xF3) continue;
                opcode = b;
                break;
            }

            // D0/D1 — shift by 1 (immediate baked into opcode).
            if (opcode == 0xD0 || opcode == 0xD1) return 1;

            // D2/D3 — shift by CL.
            if (opcode == 0xD2 || opcode == 0xD3)
            {
                return (tc.initial?.regs?.cx ?? 0) & 0xFF;
            }

            // C0/C1 — shift by imm8 (80186+). Legacy used "last byte = immediate"
            // heuristic; we match it verbatim because none of our current
            // ignore rules target C0/C1 (so this branch is dormant). Kept for
            // forward parity with legacy.
            if (opcode == 0xC0 || opcode == 0xC1)
            {
                if (tc.bytes.Count > 2) return tc.bytes[tc.bytes.Count - 1];
            }

            return 0;
        }

        /// <summary>
        /// Per-test JSON record (v2 schema) — only the fields the harness
        /// needs. Bytes / RAM cells encode each entry as a 2-element array
        /// of integers.
        /// </summary>
        private sealed class TestCaseDoc
        {
            public string? name { get; set; }
            public List<int>? bytes { get; set; }
            public StateDoc? initial { get; set; }
            public StateDoc? final { get; set; }
        }

        private sealed class StateDoc
        {
            public RegsDoc? regs { get; set; }
            public List<List<int>>? ram { get; set; }
        }

        // NB: SingleStepTests v2 final.regs ONLY lists the fields that
        // CHANGED between initial and final. Missing fields must inherit
        // the initial value, so every field is nullable here; the harness
        // overlays `final` onto `initial` before comparison.
        private sealed class RegsDoc
        {
            public int? ax { get; set; }
            public int? bx { get; set; }
            public int? cx { get; set; }
            public int? dx { get; set; }
            public int? sp { get; set; }
            public int? bp { get; set; }
            public int? si { get; set; }
            public int? di { get; set; }
            public int? cs { get; set; }
            public int? ds { get; set; }
            public int? es { get; set; }
            public int? ss { get; set; }
            public int? ip { get; set; }
            public int? flags { get; set; }
        }

        /// <summary>
        /// Gives every SingleStepTests/8088 v2 JSON file, sorted by name. The files are in
        /// <c>&lt;data folder&gt;/TestData/SingleStep8088</c> of the RetroCore data folder (the
        /// folder the environment variable <c>RETROCORE_HOME</c> names, else the user's own
        /// RetroCore data folder). When the folder is not there or holds no JSON file the test
        /// FAILS with a text that names the folder; it is never skipped.
        /// </summary>
        /// <returns>The full paths of the JSON files; never empty.</returns>
        private static string[] RequireTestDataFiles()
        {
            return TestDataFiles.RequireFiles(TestDataArea, "*.json");
        }

        /// <summary>
        /// Optional environment knobs (read at fixture run):
        /// <list type="bullet">
        ///   <item><description><c>SSTEST_MAX_CASES</c> — int; cap the cases-per-opcode (e.g. 200 for quick passes); 0 / unset means run all 10000.</description></item>
        ///   <item><description><c>SSTEST_OPCODE_FILTER</c> — regex; only run files whose name (e.g. "90", "FE.0") matches.</description></item>
        ///   <item><description><c>SSTEST_REPORT_FILE</c> — absolute path; if set, the per-group + first-failure report is appended here in addition to TestContext.</description></item>
        ///   <item><description><c>SSTEST_FIRST_FAIL_DETAIL</c> — "1" to emit the first-failure detail per group.</description></item>
        /// </list>
        /// </summary>
        [Test]
        public void RunAllOpcodes_ReportPassFailRate()
        {
            // Fails here, with the folder's name, when the data set is not installed. The
            // files are published at https://github.com/SingleStepTests/8088 (v2 folder,
            // packed with gzip; this harness reads them unpacked).
            string[] files = RequireTestDataFiles();

            int maxCases = 0;
            string? maxCasesStr = Environment.GetEnvironmentVariable("SSTEST_MAX_CASES");
            if (!string.IsNullOrEmpty(maxCasesStr) && int.TryParse(maxCasesStr, out int mc)) maxCases = mc;

            string? filter = Environment.GetEnvironmentVariable("SSTEST_OPCODE_FILTER");
            System.Text.RegularExpressions.Regex? rx = string.IsNullOrEmpty(filter)
                ? null
                : new System.Text.RegularExpressions.Regex(filter, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            string? reportFile = Environment.GetEnvironmentVariable("SSTEST_REPORT_FILE");
            bool firstFailDetail = Environment.GetEnvironmentVariable("SSTEST_FIRST_FAIL_DETAIL") == "1";

            // Install legacy parity ignore-rules + thresholds (mirror of
            // Emulated.Tests/I8088/TestAllOpcodes.cs:CreateTester).
            _ignoreRules.Clear();
            _passThresholds.Clear();
            ConfigureUndefinedFlagRules();

            var report = new System.Text.StringBuilder();

            int totalPass = 0;
            int totalFail = 0;
            int totalIgnoredOpcode = 0;
            int totalThresholdMet = 0;
            int totalThresholdMiss = 0;

            foreach (string file in files)
            {
                string opcodeGroup = Path.GetFileNameWithoutExtension(file);
                if (rx != null && !rx.IsMatch(opcodeGroup)) continue;

                int pass = 0, fail = 0;
                string firstFail = string.Empty;
                List<TestCaseDoc>? cases;
                try
                {
                    string json = File.ReadAllText(file);
                    cases = JsonSerializer.Deserialize<List<TestCaseDoc>>(json,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                }
                catch (Exception ex)
                {
                    string line = $"[{opcodeGroup}] load failed: {ex.Message}";
                    TestContext.Out.WriteLine(line);
                    report.AppendLine(line);
                    continue;
                }
                if (cases == null) continue;

                int seen = 0;
                foreach (var tc in cases)
                {
                    if (tc.bytes == null || tc.initial == null || tc.final == null) continue;
                    if (maxCases > 0 && seen >= maxCases) break;
                    seen++;
                    ushort flagMask = GetFlagMask(opcodeGroup, tc);
                    bool ok = RunSingleCase(tc, flagMask, out string reason);
                    if (ok)
                    {
                        pass++;
                    }
                    else
                    {
                        fail++;
                        if (firstFail.Length == 0) firstFail = $"#{seen} '{tc.name}' bytes=[{string.Join(",", tc.bytes)}] reason={reason}";
                    }
                }

                totalPass += pass;
                totalFail += fail;
                if (pass == 0 && fail > 0) totalIgnoredOpcode++;

                // Threshold annotation (legacy parity — Emulated.Tests/I8088/OpcodeTester.cs:177-197).
                // A threshold of 0.50 on F6.6 means "we accept that DIV's pass rate
                // is at least 50%"; below threshold = real regression vs legacy.
                string thresholdNote = string.Empty;
                if (_passThresholds.TryGetValue(opcodeGroup, out double threshold))
                {
                    double rate = (pass + fail) > 0 ? (double)pass / (pass + fail) : 0.0;
                    bool met = rate >= threshold;
                    if (met) totalThresholdMet++; else totalThresholdMiss++;
                    thresholdNote = $"  threshold={threshold:P0} rate={rate:P1} {(met ? "MET" : "MISS")}";
                }
                string row = $"  {opcodeGroup}: pass={pass} fail={fail}{thresholdNote}" + (firstFailDetail && firstFail.Length > 0 ? $"  firstFail={firstFail}" : string.Empty);
                TestContext.Out.WriteLine(row);
                report.AppendLine(row);
            }

            string total = $"SingleStepTests/8088 totals: pass={totalPass} fail={totalFail} groups-all-fail={totalIgnoredOpcode} thresholds-met={totalThresholdMet} thresholds-miss={totalThresholdMiss}";
            TestContext.Out.WriteLine(total);
            report.AppendLine(total);

            if (!string.IsNullOrEmpty(reportFile))
            {
                try { File.WriteAllText(reportFile, report.ToString()); } catch { /* best-effort */ }
            }
            // The fixture is non-failing — it is informational; the totals
            // print in the test output for the operator to inspect. When
            // every group passes we still report success; when none do, we
            // also report success (because this fixture is explicit and
            // intended for incremental pass-rate tracking).
        }

        private static bool RunSingleCase(TestCaseDoc tc, ushort flagMask, out string failReason)
        {
            failReason = string.Empty;
            var bus = new HarnessFlatBus(1024 * 1024);
            var cpu = new Cpu8086(bus);
            cpu.Reset();

            // Apply initial register state. All initial.* fields are
            // required; missing values default to 0 (still correct because
            // the JSON always emits a full initial frame).
            RegsDoc? r = tc.initial?.regs;
            if (r == null) { failReason = "initial.regs null"; return false; }
            cpu.Registers.State.AX = (ushort)(r.ax ?? 0);
            cpu.Registers.State.BX = (ushort)(r.bx ?? 0);
            cpu.Registers.State.CX = (ushort)(r.cx ?? 0);
            cpu.Registers.State.DX = (ushort)(r.dx ?? 0);
            cpu.Registers.State.SP = (ushort)(r.sp ?? 0);
            cpu.Registers.State.BP = (ushort)(r.bp ?? 0);
            cpu.Registers.State.SI = (ushort)(r.si ?? 0);
            cpu.Registers.State.DI = (ushort)(r.di ?? 0);
            cpu.Registers.State.CS = (ushort)(r.cs ?? 0);
            cpu.Registers.State.DS = (ushort)(r.ds ?? 0);
            cpu.Registers.State.ES = (ushort)(r.es ?? 0);
            cpu.Registers.State.SS = (ushort)(r.ss ?? 0);
            cpu.Registers.State.IP = (ushort)(r.ip ?? 0);
            FlagCompute.UnpackFlags(ref cpu.Registers.State, (ushort)(r.flags ?? 0));

            // Load initial memory cells.
            if (tc.initial?.ram != null)
            {
                foreach (var cell in tc.initial.ram)
                {
                    if (cell.Count < 2) continue;
                    bus.Memory[(uint)cell[0] % bus.Memory.Length] = (byte)cell[1];
                }
            }

            // Execute one instruction.
            try
            {
                // One whole instruction: the vectors hold the state after a REP string
                // instruction has finished, which the core does over several calls (RepTestRun).
                RepTestRun.RunWhole(cpu);
            }
            catch (Exception ex)
            {
                failReason = $"execute threw {ex.GetType().Name}: {ex.Message}";
                return false;
            }

            // Validate final register state. Per SingleStepTests v2 schema,
            // final.regs ONLY lists fields that CHANGED — for each one not
            // present in the JSON, the expected value is the initial value.
            // The harness merges (initial, final-overlay) and compares.
            RegsDoc? f = tc.final?.regs;
            if (f == null) { failReason = "final.regs null"; return false; }
            ushort expAX = (ushort)(f.ax ?? r.ax ?? 0);
            ushort expBX = (ushort)(f.bx ?? r.bx ?? 0);
            ushort expCX = (ushort)(f.cx ?? r.cx ?? 0);
            ushort expDX = (ushort)(f.dx ?? r.dx ?? 0);
            ushort expSP = (ushort)(f.sp ?? r.sp ?? 0);
            ushort expBP = (ushort)(f.bp ?? r.bp ?? 0);
            ushort expSI = (ushort)(f.si ?? r.si ?? 0);
            ushort expDI = (ushort)(f.di ?? r.di ?? 0);
            ushort expCS = (ushort)(f.cs ?? r.cs ?? 0);
            ushort expDS = (ushort)(f.ds ?? r.ds ?? 0);
            ushort expES = (ushort)(f.es ?? r.es ?? 0);
            ushort expSS = (ushort)(f.ss ?? r.ss ?? 0);
            ushort expIP = (ushort)(f.ip ?? r.ip ?? 0);
            ushort expFlags = (ushort)(f.flags ?? r.flags ?? 0);

            if (cpu.Registers.State.AX != expAX) { failReason = $"AX exp={expAX:X4} got={cpu.Registers.State.AX:X4}"; return false; }
            if (cpu.Registers.State.BX != expBX) { failReason = $"BX exp={expBX:X4} got={cpu.Registers.State.BX:X4}"; return false; }
            if (cpu.Registers.State.CX != expCX) { failReason = $"CX exp={expCX:X4} got={cpu.Registers.State.CX:X4}"; return false; }
            if (cpu.Registers.State.DX != expDX) { failReason = $"DX exp={expDX:X4} got={cpu.Registers.State.DX:X4}"; return false; }
            if (cpu.Registers.State.SP != expSP) { failReason = $"SP exp={expSP:X4} got={cpu.Registers.State.SP:X4}"; return false; }
            if (cpu.Registers.State.BP != expBP) { failReason = $"BP exp={expBP:X4} got={cpu.Registers.State.BP:X4}"; return false; }
            if (cpu.Registers.State.SI != expSI) { failReason = $"SI exp={expSI:X4} got={cpu.Registers.State.SI:X4}"; return false; }
            if (cpu.Registers.State.DI != expDI) { failReason = $"DI exp={expDI:X4} got={cpu.Registers.State.DI:X4}"; return false; }
            if (cpu.Registers.State.CS != expCS) { failReason = $"CS exp={expCS:X4} got={cpu.Registers.State.CS:X4}"; return false; }
            if (cpu.Registers.State.DS != expDS) { failReason = $"DS exp={expDS:X4} got={cpu.Registers.State.DS:X4}"; return false; }
            if (cpu.Registers.State.ES != expES) { failReason = $"ES exp={expES:X4} got={cpu.Registers.State.ES:X4}"; return false; }
            if (cpu.Registers.State.SS != expSS) { failReason = $"SS exp={expSS:X4} got={cpu.Registers.State.SS:X4}"; return false; }
            if (cpu.Registers.State.IP != expIP) { failReason = $"IP exp={expIP:X4} got={cpu.Registers.State.IP:X4}"; return false; }
            ushort actualFlags = FlagCompute.PackFlags(ref cpu.Registers.State);
            // Apply per-opcode undefined-flag suppression mask before comparing.
            // Legacy parity — Emulated.Tests/I8088/OpcodeTester.TestFinalState:473-477.
            ushort maskedExp = (ushort)(expFlags & flagMask);
            ushort maskedAct = (ushort)(actualFlags & flagMask);
            if (maskedAct != maskedExp) { failReason = $"FLAGS exp={expFlags:X4} got={actualFlags:X4} mask={flagMask:X4}"; return false; }

            // Validate final memory cells.
            if (tc.final?.ram != null)
            {
                foreach (var cell in tc.final.ram)
                {
                    if (cell.Count < 2) continue;
                    if (bus.Memory[(uint)cell[0] % bus.Memory.Length] != (byte)cell[1])
                    {
                        failReason = $"mem[0x{cell[0]:X5}]";
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Specialised harness bus — flat 1 MB, public Memory accessor, no
        /// I/O port simulation. Keeps the harness file self-contained so
        /// the regular TestBus (which signals on IN/OUT) doesn't perturb
        /// the conformance suite.
        /// </summary>
        private sealed class HarnessFlatBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public byte[] Memory;
            private Endian _endian = Endian.LittleEndian;

            public HarnessFlatBus(int size) { Memory = new byte[size]; }

            public byte ReadMemory(uint address) => Memory[address % Memory.Length];
            public void WriteMemory(uint address, byte value) => Memory[address % Memory.Length] = value;
            // NB: 8086 silicon wraps physical addresses at the 1 MB boundary —
            // a word read of [SS:SP] when SS:SP == 0xFFFFF reads byte 0xFFFFF
            // (low) and byte 0x00000 (high). Each per-byte index is masked
            // independently so the second byte wraps to offset 0 instead of
            // throwing IndexOutOfRangeException. Found via SST C1 case #7342
            // (RETN with SS:SP == 0xFFFFF) — 1 of the 78 unresolved failures
            // on the pre-fix baseline.
            public ushort ReadMemory16(uint address)
            {
                int len = Memory.Length;
                int a = (int)(address % (uint)len);
                int b = (int)((address + 1) % (uint)len);
                return (ushort)(Memory[a] | (Memory[b] << 8));
            }
            public void WriteMemory16(uint address, ushort value)
            {
                int len = Memory.Length;
                int a = (int)(address % (uint)len);
                int b = (int)((address + 1) % (uint)len);
                Memory[a] = (byte)value;
                Memory[b] = (byte)(value >> 8);
            }
            public uint ReadMemory32(uint address)
            {
                int len = Memory.Length;
                int a = (int)(address % (uint)len);
                int b = (int)((address + 1) % (uint)len);
                int c = (int)((address + 2) % (uint)len);
                int d = (int)((address + 3) % (uint)len);
                return Memory[a] | ((uint)Memory[b] << 8) |
                       ((uint)Memory[c] << 16) | ((uint)Memory[d] << 24);
            }
            public void WriteMemory32(uint address, uint value)
            {
                int len = Memory.Length;
                int a = (int)(address % (uint)len);
                int b = (int)((address + 1) % (uint)len);
                int c = (int)((address + 2) % (uint)len);
                int d = (int)((address + 3) % (uint)len);
                Memory[a] = (byte)value;
                Memory[b] = (byte)(value >> 8);
                Memory[c] = (byte)(value >> 16);
                Memory[d] = (byte)(value >> 24);
            }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => ReadMemory32(address);
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) => WriteMemory32(address, value);
            public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
            public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);
            public uint ReadMemory32(uint address, ReadFlags flags) => ReadMemory32(address);
            public byte ReadIO(ushort port) => 0xFF;
            public void WriteIO(ushort port, byte value) { }
            public ushort ReadIO16(ushort port) => 0xFFFF;
            public void WriteIO16(ushort port, ushort value) { }
            public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
            public bool WriteIOWord(uint port, ushort value) => false;
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public string GetDeviceName(uint address) => "Harness";
            public string GetIODeviceName(ushort port) => "";
            public bool IsROM(uint address) => false;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event MemoryAccessedHandler? MemoryAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() => Array.Clear(Memory, 0, Memory.Length);
            public void SetAddressBusMask(int addressBits) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian endian) { _endian = endian; }
            public Endian GetEndian() => _endian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) => WriteMemory16(pa, value);
            public ushort ReadMemory32W(uint pa, bool isByte = false) => ReadMemory16(pa);
        }
    }
}
