//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// THE THIRD COLUMN: run the MICROWORD CpuND5000UC over the ND500 Conformance Corpus
    /// (`nd500-conformance.json`, RENAMED 2026-08-08 from `nd500_tests.json` — see
    /// nd500x docs/ND500-CONFORMANCE-CORPUS-HANDOFF-2026-08-08.md) — the corpus on which the
    /// C nd500x and the C# functional CpuND500 already agree 100%. Where those two agree AND the microword
    /// diverges, either both functional cores share a bug (it has happened: packed-decimal Z
    /// flag) or the microword engine has one — either way it is exactly the case the three-core
    /// alignment exists to surface.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The corpus is GENERATED (functional CpuND500 is the canonical generator) and lives only in
    /// nd500x build trees, so it is resolved at run time rather than checked in:
    /// the <c>ND5000_ND500X_CORPUS</c> environment variable first, then the WSL UNC path of this
    /// box (<c>\\wsl.localhost\Ubuntu\home\ronny\repos\nd500x\build-asan\bin\nd500_tests.json</c> —
    /// build-asan carries the newest corpus). Absent both, the sweep is skipped, not failed.
    /// </para>
    /// <para>
    /// Same schema as the Comprehensive golden vectors (name/bytes/initial/final/ram) plus
    /// <c>assembly</c> and <c>maxInstructions</c>, both of which <see cref="JsonVectorSweepTests.RunVector"/>
    /// already honours — so this fixture is a loader plus a report, nothing else. Vectors run on
    /// the shared decoded control store exactly like the main sweep (decoding per vector is what
    /// used to OOM this box).
    /// </para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class Nd500xCorpusSweepTests
    {
        private const int MemBytes = 256 * 1024;    // matches the main sweep's ArrayMicroMemory sizing

        /// <summary>Resolve the corpus file, or null when this box does not have one.</summary>
        private static string? CorpusPath()
        {
            string? env = Environment.GetEnvironmentVariable("ND5000_ND500X_CORPUS");
            if (!string.IsNullOrEmpty(env) && File.Exists(env))
            {
                return env;
            }
            // The WSL UNC of this box (see ND5000UC\PATHS.md). The CANONICAL corpus is the repo
            // source test/nd500_tests.json - NOT a build-dir copy. This first pointed at
            // build-asan because it held the MOST cases (46,683) - which turned out to be the
            // OLDEST copy (2026-07-27, pre the A:E half-order flip 1eb8d37e6), and its stale
            // double finals manufactured a false ~150-case "E:A swapped" cluster. Biggest is not
            // newest; the source file is the truth.
            // RENAMED 2026-08-08 by the conformance-corpus session: nd500_tests.json ->
            // nd500-conformance.json (C runner test_instruction_validation.c -> test_conformance.c,
            // ctest instruction_validation -> conformance). The old name is kept as a fallback so a
            // checkout that predates the rename still sweeps.
            string wsl = @"\\wsl.localhost\Ubuntu\home\ronny\repos\nd500x\test\nd500-conformance.json";
            if (File.Exists(wsl)) return wsl;
            string wslOld = @"\\wsl.localhost\Ubuntu\home\ronny\repos\nd500x\test\nd500_tests.json";
            return File.Exists(wslOld) ? wslOld : null;
        }

        /// <summary>
        /// Traces WHERE the microword B register becomes 0x00010020 for the conformance case
        /// Call_1100 - the divergence the #51 sweep-diff extension surfaced. Uses the REAL
        /// SetupPrimedCpu (MicroSrfConstants.Seed + memory-clear + exact seeding), then mirrors
        /// RunVector's maxInstructions loop tick-by-tick, logging every B change with its Mpc. An
        /// isolated hand-built CALL kept B at 0x10000, so the cause is something in the real setup my
        /// hand-build omitted - decode the actual execution instead of theorising. [#50/#51 2026-08-21]
        /// </summary>
        [Test]
        [Explicit("diagnostic: trace Call_1100 B via the real sweep SetupPrimedCpu path")]
        public void Trace_Call1100_BRegister_RealSetup()
        {
            string? path = CorpusPath();
            if (path == null) { Assert.Ignore("corpus not found"); return; }

            (ControlStore cs, MicrowordCache cache) = JsonVectorSweepTests.SharedStore();
            ArrayMicroMemory mem = new ArrayMicroMemory(MemBytes);
            var opts = new JsonDocumentOptions { AllowTrailingCommas = true };
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path), opts);

            foreach (JsonElement v in doc.RootElement.EnumerateArray())
            {
                string name = v.TryGetProperty("name", out JsonElement ne) ? ne.GetString() ?? "" : "";
                if (name != "Call_1100") continue;

                int maxInstr = v.TryGetProperty("maxInstructions", out JsonElement mi) && mi.GetInt32() > 0 ? mi.GetInt32() : 1;
                CpuND5000UC cpu = JsonVectorSweepTests.SetupPrimedCpu(v, cs, cache, mem, out _);
                TestContext.Out.WriteLine($"[after prime] P=0x{cpu.Regs.P:X8} B=0x{cpu.Regs.B:X8} Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)} maxInstr={maxInstr}");

                uint lastB = cpu.Regs.B;
                for (int n = 0; n < maxInstr; n++)
                {
                    for (int t = 0; t < 400; t++)
                    {
                        ushort mpcBefore = (ushort)cpu.State.Mpc;
                        try { cpu.Tick(); }
                        catch (Exception ex)
                        {
                            TestContext.Out.WriteLine($"[n{n} tick {t}] THROW @Mpc=0o{Convert.ToString(mpcBefore, 8)}: {ex.Message}");
                            goto done;
                        }
                        if (cpu.Regs.B != lastB)
                        {
                            TestContext.Out.WriteLine($"[n{n} tick {t}] B 0x{lastB:X8} -> 0x{cpu.Regs.B:X8} @Mpc=0o{Convert.ToString(mpcBefore, 8)} P=0x{cpu.Regs.P:X8}");
                            lastB = cpu.Regs.B;
                        }
                        if (cpu.State.Stopped != 0) { TestContext.Out.WriteLine($"[n{n} tick {t}] STOPPED"); goto done; }
                        if (cpu.Regs.GoopsFlag != 0) break;   // macro boundary
                    }
                }
            done:
                TestContext.Out.WriteLine($"[final] B=0x{cpu.Regs.B:X8} (golden final.regs.b=0x00010000)");
                return;
            }
            Assert.Ignore("Call_1100 not present in corpus");
        }

        /// <summary>
        /// Landscape report: every corpus case through the microword engine, bucketed
        /// match / diverge / unsupported, with a per-opcode breakdown of the divergences.
        /// </summary>
        /// <remarks>
        /// REPORTED, not asserted (except non-emptiness): the FIRST run of this sweep measures the
        /// landscape; pinning numbers before measuring is how the ACCP staging model got calibrated
        /// against an accident. A regression gate with measured baselines goes in only after this
        /// report exists (same order the main sweep followed).
        /// </remarks>
        [Test]
        public void Nd500xCorpus_Sweep_Report()
        {
            string? path = CorpusPath();
            if (path == null)
            {
                Assert.Ignore("nd500_tests.json not found (set ND5000_ND500X_CORPUS or build nd500x in WSL)");
            }

            (ControlStore cs, MicrowordCache cache) = JsonVectorSweepTests.SharedStore();
            ArrayMicroMemory mem = new ArrayMicroMemory(MemBytes);

            var opts = new JsonDocumentOptions { AllowTrailingCommas = true };
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path!), opts);

            // Negative tests ("isNegativeTest": true, ~3.6k cases): the corpus DELIBERATELY ships a
            // wrong `final` (wrong flag / register / memory) to prove the validator can catch it.
            // For those a DIVERGE is the correct outcome and a MATCH means the engine reproduces the
            // injected wrong behaviour - tallied separately so they can never masquerade as real
            // divergences (the first run of this sweep counted all 3.6k as diverges).
            int match = 0, diverge = 0, unsupported = 0, total = 0;
            int negCorrect = 0, negMatched = 0, negUnsupported = 0;
            // expectedTrap cases: the C runner "skip[s] register/memory validation for trap tests"
            // (test_instruction_validation.c ~1029) - the corpus's final.regs for these are stale
            // prose nothing validates (they still show the pre-2026-07-26 dest-unchanged div-by-zero
            // convention, while ALL THREE cores saturate per the manual). First run of this sweep
            // treated them as golden and manufactured a ~184-case false "cluster". Mirror the C
            // runner instead: assert the expected STATUS BIT was raised, skip the reg/mem diff.
            int trapOk = 0, trapMiss = 0, trapUnsupported = 0;
            // Per-opcode divergence tally + one example each, so the report names the work.
            Dictionary<int, int> divergeByOpcode = new Dictionary<int, int>();
            Dictionary<int, string> divergeExample = new Dictionary<int, string>();
            Dictionary<string, int> unsupportedByReason = new Dictionary<string, int>();

            foreach (JsonElement v in doc.RootElement.EnumerateArray())
            {
                total++;
                bool isNegative = v.TryGetProperty("isNegativeTest", out JsonElement neg) && neg.GetBoolean();
                string? expectedTrap = v.TryGetProperty("expectedTrap", out JsonElement et) ? et.GetString() : null;
                if (expectedTrap != null && !isNegative)
                {
                    RunTrapCase(v, expectedTrap, cs, cache, mem, ref trapOk, ref trapMiss, ref trapUnsupported);
                    continue;
                }
                JsonVectorSweepTests.Outcome o = JsonVectorSweepTests.RunVector(v, cs, cache, mem);
                if (isNegative)
                {
                    if (o.Bucket == JsonVectorSweepTests.Bucket.Diverge) { negCorrect++; }
                    else if (o.Bucket == JsonVectorSweepTests.Bucket.Match)
                    {
                        negMatched++;
                        string nname = v.TryGetProperty("name", out JsonElement nn) ? nn.GetString() ?? "" : "";
                        if (negMatched <= 10) { TestContext.Out.WriteLine($"  NEG-MATCH (engine reproduces the injected wrong final!): {nname}"); }
                    }
                    else { negUnsupported++; }
                    continue;
                }
                switch (o.Bucket)
                {
                    case JsonVectorSweepTests.Bucket.Match:
                        match++;
                        break;
                    case JsonVectorSweepTests.Bucket.Diverge:
                        diverge++;
                        divergeByOpcode.TryGetValue(o.Opcode, out int dc);
                        divergeByOpcode[o.Opcode] = dc + 1;
                        if (!divergeExample.ContainsKey(o.Opcode))
                        {
                            divergeExample[o.Opcode] = $"{o.Name}: {o.Detail}";
                        }
                        // ND5000_ND500X_DIVERGE_OPCODE=<hex opcode>: dump EVERY divergent row of one
                        // opcode (the summary keeps only one example per opcode). For adjudicating a
                        // whole family at once, e.g. the FloatDiv rounding rows. [2026-08-09]
                        string? dumpOp = Environment.GetEnvironmentVariable("ND5000_ND500X_DIVERGE_OPCODE");
                        if (dumpOp != null
                            && int.TryParse(dumpOp, System.Globalization.NumberStyles.HexNumber, null, out int dumpOpVal)
                            && dumpOpVal == o.Opcode)
                        {
                            TestContext.Out.WriteLine($"  DIVERGE-ROW {o.Name}: {o.Detail}");
                        }
                        break;
                    default:
                        unsupported++;
                        unsupportedByReason.TryGetValue(o.Detail, out int uc);
                        unsupportedByReason[o.Detail] = uc + 1;
                        break;
                }
            }

            TestContext.Out.WriteLine($"[nd500x corpus] {Path.GetFileName(path)}: total={total} "
                + $"match={match} diverge={diverge} unsupported={unsupported} | trap cases: "
                + $"ok={trapOk} MISSED={trapMiss} unsupported={trapUnsupported} | negative tests: "
                + $"correctly-diverged={negCorrect} MATCHED-WRONG-FINAL={negMatched} unsupported={negUnsupported}");

            TestContext.Out.WriteLine("--- divergences by opcode (count desc) ---");
            List<KeyValuePair<int, int>> byCount = new List<KeyValuePair<int, int>>(divergeByOpcode);
            byCount.Sort((a, b) => b.Value.CompareTo(a.Value));
            for (int i = 0; i < byCount.Count && i < 40; i++)
            {
                int op = byCount[i].Key;
                string opTxt = op > 0xFF ? $"0x{op:X4}" : $"0x{op:X2}";
                TestContext.Out.WriteLine($"  {opTxt}: {byCount[i].Value,5}   e.g. {divergeExample[op]}");
            }

            TestContext.Out.WriteLine("--- unsupported by reason (count desc, top 25) ---");
            List<KeyValuePair<string, int>> byReason = new List<KeyValuePair<string, int>>(unsupportedByReason);
            byReason.Sort((a, b) => b.Value.CompareTo(a.Value));
            for (int i = 0; i < byReason.Count && i < 25; i++)
            {
                TestContext.Out.WriteLine($"  {byReason[i].Value,6} x {byReason[i].Key}");
            }

            Assert.That(total, Is.GreaterThan(0), "an empty corpus means the file resolve went wrong, not that there is nothing to test");
        }

        /// <summary>
        /// Runs one expectedTrap corpus case: execute, then assert the expected STATUS BIT was
        /// raised and skip the register/memory diff — exactly the C runner's contract for trap
        /// tests. Bit map mirrors its `ignorable[]` table.
        /// </summary>
        private static void RunTrapCase(JsonElement v, string expectedTrap, ControlStore cs,
            MicrowordCache cache, ArrayMicroMemory mem, ref int ok, ref int miss, ref int unsupported)
        {
            // The corpus grew an EXACT-bits channel 2026-08-08 (`expectedTrapBits`, a 64-bit
            // ND-500 condition mask; ST1 = bits 0-31, ST2 = bits 32-41 - see the conformance
            // handoff §3/§4). Prefer it when set; the token table below is the legacy fallback
            // (same mapping as the C runner's ignorable[] scan). Every token names exactly one
            // status bit, the manual's own name for it (ND-05.009.4 section 6.5).
            ulong mask = 0;
            if (v.TryGetProperty("expectedTrapBits", out JsonElement tb) && tb.ValueKind == JsonValueKind.Number)
            {
                mask = unchecked((ulong)tb.GetInt64());
            }
            if (mask == 0)
            {
                // Same name -> status-bit mapping as test_conformance.c ignorable[] (the file was
                // test_instruction_validation.c before the 2026-08-08 rename).
                mask = expectedTrap switch
                {
                    "DivisionByZero" => 1ul << 12,
                    "IntegerOverflow" => 1ul << 9,
                    "InvalidOperation" => 1ul << 11,
                    "FloatingUnderflow" => 1ul << 13,
                    "FloatingOverflow" => 1ul << 14,
                    "BcdOverflow" => 1ul << 15,
                    "IllegalOperandValue" => 1ul << 16,
                    "DescriptorRange" => 1ul << 25,
                    "IllegalIndex" => 1ul << 26,
                    "StackOverflow" => 1ul << 27,
                    "StackUnderflow" => 1ul << 28,
                    _ => 0,
                };
            }
            // ST2 conditions (XSE/IIC/IOS/ISE/PV/..., bits 32-41) have no observable home in the
            // microword harness yet - the composed status below only carries ST1 bits. Bucket
            // those as unsupported (an instrument gap) rather than letting them inflate the
            // trap-miss count as if the engine got them wrong.
            if (mask != 0 && (mask & 0xFFFFFFFFul) == 0)
            {
                unsupported++;
                return;
            }
            // TSET with a register operand (Tset_NotSet/Tset_AlreadySet, opcode 0xFD40) raises
            // IOS, ST2 bit 34 - "Register and constant operands are illegal, and will cause an
            // illegal operand specifier trap" (ND-500 Reference Manual s16.3). The corpus names it
            // IllegalOperandSpecifier with that bit, so the ST2 bucket above takes it.
            string name = v.TryGetProperty("name", out JsonElement ne) ? ne.GetString() ?? "" : "";
            try
            {
                CpuND5000UC cpu = JsonVectorSweepTests.SetupPrimedCpu(v, cs, cache, mem, out _);
                int maxInstr = v.TryGetProperty("maxInstructions", out JsonElement mi) && mi.GetInt32() > 0
                    ? mi.GetInt32() : 1;
                for (int n = 0; n < maxInstr; n++)
                {
                    cpu.StepOneMacroInstruction();
                }
                // Compose the visible status: the ST,LOAD-loaded word (carries the trap bits the
                // divide exception paths OR in), the four latched data-status bools, and the AAP
                // FO/FU trap-condition latches (bits 14/13 - see Registers.Fo).
                // MIC,STS is the trap-condition register in the ST1 bit layout: the guard paths
                // raise their condition by ORing the bit into it (LOOP step-zero @03674/@03675
                // "A,MIC,STS -> BM20|SC5 -> D,MIC,STS" = IOV bit 16; Getb raises STO bit 27 the
                // same way). Measured 2026-08-08: every IllegalOperandValue corpus row shows
                // micSts=0x10000 and every Getb StackOverflow row 0x8000000 - settling the
                // ambiguous token as IOV(16), NOT the ST2 IOS(34). [MIC,STS trap bits 2026-08-08]
                ulong st = cpu.Regs.AluSts | cpu.Regs.MicSts
                    | ((ulong)(uint)cpu.Regs.Zro << 5) | ((ulong)(uint)cpu.Regs.Cry << 6)
                    | ((ulong)(uint)cpu.Regs.Sgn << 7) | ((ulong)(uint)cpu.Regs.Ovfl << 9)
                    | ((ulong)(uint)cpu.Regs.Fu << 13) | ((ulong)(uint)cpu.Regs.Fo << 14);
                // ADJUDICATION DUMP (task P2.5, Ronny's ruling: the ambiguous corpus tokens get
                // their exact bits settled FROM this microword oracle): set ND5000_TRAP_ADJUDICATE=1
                // and every ambiguous-token case prints the exact ST1 bits the REAL microcode raised,
                // so the corpus exporter can pin expectedTrapBits per case. (The corpus once had
                // tokens covering several bits - FloatException for IVO/FU/FO, IllegalOperandValue
                // for IOV or IOS; each token now names one bit, ND-05.009.4 section 6.5.)
                if ((expectedTrap == "InvalidOperation" || expectedTrap == "FloatingUnderflow"
                     || expectedTrap == "FloatingOverflow" || expectedTrap == "IllegalOperandValue")
                    && Environment.GetEnvironmentVariable("ND5000_TRAP_ADJUDICATE") == "1")
                {
                    ulong hit = st & mask;
                    TestContext.Out.WriteLine($"  ADJUDICATE {expectedTrap} {name}: st=0x{st:X} "
                        + $"maskHit=0x{hit:X} bits=[{TrapBitNames(st)}] micSts=0x{cpu.Regs.MicSts:X}");
                }
                if (mask != 0 && (st & mask) != 0)
                {
                    ok++;
                }
                else
                {
                    miss++;
                    if (miss <= 10)
                    {
                        TestContext.Out.WriteLine($"  TRAP-MISS {name}: expected {expectedTrap} "
                            + $"(mask 0x{mask:X}) st=0x{st:X} micSts=0x{cpu.Regs.MicSts:X}");
                    }
                }
            }
            catch (Exception)
            {
                unsupported++;
            }
        }

        /// <summary>Names of the set ST1 trap-relevant bits, for the adjudication dump.</summary>
        private static string TrapBitNames(ulong st)
        {
            // Bit map per cpu_protos.h / the conformance handoff: O 9, IVO 11, DZ 12, FU 13,
            // FO 14, BO 15, IOV 16, STO 27, STU 28 (plus the low flag bits Z5/C6/S7).
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            (int bit, string name)[] bits =
            {
                (9, "O"), (11, "IVO"), (12, "DZ"), (13, "FU"), (14, "FO"),
                (15, "BO"), (16, "IOV"), (27, "STO"), (28, "STU"),
            };
            for (int i = 0; i < bits.Length; i++)
            {
                if (((st >> bits[i].bit) & 1) != 0)
                {
                    if (sb.Length > 0) { sb.Append(' '); }
                    sb.Append(bits[i].name);
                }
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        /// <summary>
        /// Per-tick tracer for ONE named corpus case: set <c>ND5000_ND500X_TRACE_NAME</c> to the
        /// vector name and this dumps every Mpc plus the SC bank after each tick. The corpus twin
        /// of the main sweep's Sweep_TraceOneVector (whose corpus lacks e.g. the divide-by-zero
        /// cases, which only exist in nd500_tests.json).
        /// </summary>
        [Test]
        public void Nd500xCorpus_TraceOneVector()
        {
            string? name = Environment.GetEnvironmentVariable("ND5000_ND500X_TRACE_NAME");
            if (string.IsNullOrEmpty(name))
            {
                Assert.Ignore("Set ND5000_ND500X_TRACE_NAME=<vector name> to trace one corpus case.");
            }
            string? path = CorpusPath();
            if (path == null)
            {
                Assert.Ignore("nd500_tests.json not found");
            }

            (ControlStore cs, MicrowordCache cache) = JsonVectorSweepTests.SharedStore();
            ArrayMicroMemory mem = new ArrayMicroMemory(MemBytes);
            var opts = new JsonDocumentOptions { AllowTrailingCommas = true };
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path!), opts);

            foreach (JsonElement v in doc.RootElement.EnumerateArray())
            {
                string vn = v.TryGetProperty("name", out JsonElement ne) ? ne.GetString() ?? "" : "";
                if (vn != name)
                {
                    continue;
                }
                CpuND5000UC cpu = JsonVectorSweepTests.SetupPrimedCpu(v, cs, cache, mem, out _);
                // Record every memory write with its issuing CS address (the MailboxIdleTests
                // WriteTracingMemory technique) - the write trace IS the answer for store bugs.
                TraceWriteMemory wmem = new TraceWriteMemory(mem, cpu);
                cpu.Memory = wmem;
                // Tick to the next instruction boundary by hand, logging every microword.
                for (int t = 0; t < 4000; t++)
                {
                    ushort mpc = cpu.State.Mpc;
                    cpu.Tick();
                    TestContext.Out.WriteLine($"t={t,4} Mpc=0o{Convert.ToString(mpc, 8),-6} -> 0o{Convert.ToString(cpu.State.Mpc, 8),-6} "
                        + $"X1={cpu.Regs.Wrf[0]:X8} X4={cpu.Regs.Wrf[3]:X8} SC1={cpu.Regs.Wrf[8]:X8} SC3={cpu.Regs.Wrf[10]:X8} "
                        + $"SC5={cpu.Regs.Wrf[16]:X8} SC7={cpu.Regs.Wrf[18]:X8} SC14={cpu.Regs.Wrf[23]:X8} Q={cpu.Regs.Q:X8} "
                        + $"MZ={cpu.Regs.MZro} Z={cpu.Regs.Zro} MS={cpu.Regs.MSgn} S={cpu.Regs.Sgn} AapS={cpu.Regs.AapS} AapPend={(cpu.Regs.AapResultPending ? 1 : 0)} "
                        + $"OcaKind={cpu.Regs.OcaKind} OcaReg={cpu.Regs.OcaReg} OcaEa={cpu.Regs.OcaEa:X8} LEa={cpu.Regs.LatchedEa:X8} "
                        + $"Ea0={cpu.Regs.Ea[0]:X8} Ea1={cpu.Regs.Ea[1]:X8} Ea2={cpu.Regs.Ea[2]:X8}");
                    if (cpu.Regs.GoopsFlag != 0)
                    {
                        TestContext.Out.WriteLine($"instruction boundary at t={t}");
                        break;
                    }
                }
                for (int i = 0; i < wmem.Writes.Count; i++)
                {
                    TestContext.Out.WriteLine("WRITE " + wmem.Writes[i]);
                }
                // Post-run memory window around the B register (operand area), for store cases.
                uint b0 = v.GetProperty("initial").GetProperty("regs").TryGetProperty("b", out JsonElement bEl)
                    ? (uint)bEl.GetInt64() : 0;
                if (b0 != 0)
                {
                    System.Text.StringBuilder sb = new System.Text.StringBuilder($"mem[B..B+11]: ");
                    for (uint i = 0; i < 12; i++)
                    {
                        sb.Append($"{mem.Read(b0 + i, 1):X2} ");
                    }
                    TestContext.Out.WriteLine(sb.ToString());
                }
                return;
            }
            Assert.Fail($"vector '{name}' not found in the corpus");
        }

        /// <summary>
        /// Write-recording decorator for the one-vector trace (same shape as MailboxIdleTests'
        /// WriteTracingMemory): logs "CS &lt;mpc&gt;: [addr] w&lt;width&gt; := value" per write.
        /// </summary>
        private sealed class TraceWriteMemory : IMicroMemory
        {
            private readonly ArrayMicroMemory _inner;
            private readonly CpuND5000UC _cpu;

            public readonly List<string> Writes = new List<string>();

            public TraceWriteMemory(ArrayMicroMemory inner, CpuND5000UC cpu)
            {
                _inner = inner;
                _cpu = cpu;
            }

            public uint Read(uint byteAddress, int byteWidth)
            {
                return _inner.Read(byteAddress, byteWidth);
            }

            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                Writes.Add($"CS {Convert.ToString(_cpu.State.Mpc, 8)}: [{byteAddress:X8}] w{byteWidth} := {value:X8}");
                _inner.Write(byteAddress, byteWidth, value);
            }
        }
    }
}
