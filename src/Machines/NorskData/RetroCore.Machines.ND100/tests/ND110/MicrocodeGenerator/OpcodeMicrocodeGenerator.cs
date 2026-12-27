//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define _REMOTE_DEBUGGER_

#if _REMOTE_DEBUGGER_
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

namespace RetroCore.Machines.ND100.Tests.ND110.MicrocodeGenerator
{
    // ============================================================================================
    // Phase 2 of DOCS\ND100_MICROCODE_VALIDATION_PLAN_2026-07-17.md, section 2:
    // the exhaustive opcode -> microcode test GENERATOR.
    //
    // THIS INCREMENT (first): the generator SCAFFOLD + the REGISTER-ONLY instruction classes that
    // need NO memory preparation:
    //   - ROP           (RegisterOperationInstruction,        RAD=1 family: RADD/RSUB/COPY/ADC/AD1/CM1/CLD)
    //   - ROP-Binary    (RegisterOperationInstructionBinary:  SWAP/RAND/REXO/RORA + CM1/CLD modifiers)
    //   - ROP-Ext       (RegisterOperationInstructionExt:     RMPY/RDIV/MIX3; EXR is DEFERRED - it
    //                    re-executes a register as an instruction and can touch memory)
    //   - Shift         (ShiftInstruction:                    SHT/SHD/SHA/SAD x {ARITH,ROT,ZIN,LIN})
    //
    // For each enumerated opcode + representative register seed it:
    //   1. ENUMERATEs the operand fields (sr x dr x sub-bits, or shift type x count) - a BOUNDED,
    //      REPRESENTATIVE matrix (logged), NOT the full 2^16 space.
    //   2. GATEs validity via the microcode-entry formula (opcode>>6)+0xC00 and RetroCore's own
    //      decoder (illegal opcodes are recorded, not diffed as register noise).
    //   3. PREPAREs identical register state on BOTH RetroCore and the live RASK microcode oracle
    //      (these classes need no memory prep) and drives SyncStepCpu (the existing harness) per case.
    //   4. COMPAREs registers + the memory-access subsequence, collecting ALL divergences per opcode
    //      (report-all: the harness no longer aborts at the first mismatch).
    //   5. OUTPUTs a markdown divergence report keyed by mnemonic to
    //      DOCS\ND100_MICROCODE_GENERATOR_REPORT_2026-07-19.md.
    //
    // The oracle (real ND-110 RASK microcode) runs on localhost:9000; the harness plumbing lives in
    // Emulated.Debugger\UnitTestHelperND100.cs (SyncStepCpu compares local+oracle registers AND the
    // ordered memory-access subsequence). We drive it via the PUBLIC surface only - we do NOT
    // reinvent it.
    //
    // Reporting policy for THIS increment: a divergence is the SIGNAL (a real bug to triage), so we
    // collect and REPORT every divergence but do NOT hard-fail the run on them (the plan explicitly
    // says "list it, do not fix it in this increment"). The test only FAILS if the harness itself is
    // broken (oracle unreachable / zero cases executed).
    // ============================================================================================

    internal sealed class OpcodeMicrocodeGenerator
    {
        // ---- Fixture --------------------------------------------------------------------------
        private ND100Machine machine = null!;
        private CpuND100 cpu = null!;
        private Registers regs = null!;
        private UnitTestHelperND100 helper = null!;

        // The single word where every test opcode is planted and executed from (octal 600).
        private const ushort CodeAddress = 0x0180; // = octal 600

        // ---- Per-run aggregation --------------------------------------------------------------

        /// <summary>One register seed applied to the whole register file before a case is run.</summary>
        private struct Seed
        {
            public string Name;
            public ushort D, B, L, A, T, X; // P is always CodeAddress so the fetch lands on the opcode
            public bool C;                  // carry-in (feeds ADC and is a compared STS bit)
            public bool M;                  // multi-shift link (feeds LIN shifts, compared STS bit)
        }

        /// <summary>Running per-mnemonic tally, in first-seen order (no LINQ / no dictionary churn).</summary>
        private sealed class Agg
        {
            public string Mnemonic = "";
            public int Cases;
            public int Passed;
            public int Diverged;
            public int Illegal;
        }

        private readonly List<Agg> _aggs = new List<Agg>(32);
        private readonly List<string> _divergences = new List<string>(256);

        // Harness-health counters. The memory-trace half of the comparison only actually RUNS when the
        // oracle returns a trace. It USED to be invisible when it did not: CheckMemoryAccesses treated a
        // null MemAccesses as "trace not requested" and returned true, which is how a 2319-case run of THIS
        // generator ended up validating REGISTERS ONLY while its report read as if the memory-access
        // subsequences had been compared too. Since 2026-07-20 the helper reports a tri-state
        // (MemoryTraceCompare) and an absent trace is a FAILURE, but these counters stay: they are what
        // puts "how many cases actually had their memory trace compared" in the report HEADLINE instead of
        // leaving the reader to assume it.
        private int _remoteTraceNull;       // trace requested, oracle gave nothing -> comparison impossible
        private int _remoteTracePresent;    // trace actually compared (Match or Mismatch)
        private int _remoteTraceAccesses;   // total oracle accesses seen across compared steps
        private int _totalCases;
        private int _totalPass;
        private int _totalDiverge;
        private int _totalIllegal;

        // ---- Setup ----------------------------------------------------------------------------

        [SetUp]
        public void Setup()
        {
            machine = new ND100Machine(MachineEnvironment.Test, "ND-110-1");
            cpu = (CpuND100)machine.cpu;
            regs = (Registers)cpu.CpuRegisters;
            helper = new UnitTestHelperND100();

            // Reset the long-running oracle's RAM so it matches RetroCore's fresh (zeroed) machine.
            helper.ClearRemoteMemory();

            // NUnit reuses ONE fixture instance for every test method in the class, so the aggregation
            // state MUST be reset per test - otherwise increment 2's report would inherit increment 1's
            // tallies (and vice versa) and every published count would be wrong.
            _aggs.Clear();
            _divergences.Clear();
            _totalCases = 0;
            _totalPass = 0;
            _totalDiverge = 0;
            _totalIllegal = 0;
            _remoteTraceNull = 0;
            _remoteTracePresent = 0;
            _remoteTraceAccesses = 0;
        }

        // ---- The generator entry point --------------------------------------------------------

        [Test]
        public void Generate_ROP_And_Shift_RegisterClasses()
        {
            // Representative register seeds: sign edges (0x7FFF / 0x8000), all-ones (0xFFFF), zero,
            // an overflow-inducing pair (0x7FFF + 1), and a carry-in variant. P is excluded (it must
            // stay = CodeAddress so the fetch works); when a case selects P as sr the source value is
            // simply CodeAddress, and when it selects P as dr the op writes P (both sides agree).
            Seed[] seeds =
            {
                new Seed { Name = "edge",  D = 0x0001, B = 0x0002, L = 0x0003, A = 0x7FFF, T = 0x0001, X = 0x8000, C = false, M = false },
                new Seed { Name = "carry", D = 0xFFFF, B = 0x8000, L = 0x0000, A = 0x8000, T = 0x8000, X = 0x0001, C = true,  M = true  },
                new Seed { Name = "mix",   D = 0x1234, B = 0xABCD, L = 0x5555, A = 0xAAAA, T = 0x00FF, X = 0xFF00, C = false, M = false },
            };

            StringBuilder log = new StringBuilder();
            log.AppendLine("ND-100/110 opcode->microcode generator - increment 1 (ROP / Shift register classes)");
            log.AppendLine($"Oracle: localhost:9000 (RASK microcode)   Seeds: {seeds.Length}");

            // ---------------------------------------------------------------------------------
            // Class 1: ROP - RegisterOperationInstruction, RAD=1 family (base signature 0xCC00).
            //   Sub-bit combos live in bits 6-9: C(9)=ADC, I(8)=AD1, CM1(7), CLD(6).
            //   RADD folds RSUB/COPY/ADC/AD1/RINC/RDCR into itself (the decoder reports "RADD").
            // ---------------------------------------------------------------------------------
            int[] ropCombos =
            {
                0,                                 // RADD
                (1 << 6),                          // RADD CLD          (= COPY: dr <- sr)
                (1 << 7),                          // RADD CM1          (dr <- dr + ~sr)
                (1 << 7) | (1 << 6),               // RADD CM1 CLD      (dr <- ~sr)
                (1 << 8),                          // RADD AD1          (dr <- dr + sr + 1)
                (1 << 8) | (1 << 7),               // RADD AD1 CM1      (= RSUB: dr <- dr - sr)
                (1 << 9),                          // RADD ADC          (dr <- dr + sr + carry)
                (1 << 9) | (1 << 6),               // RADD ADC CLD
            };
            int ropCases = EnumerateRegRegClass(0xCC00, ropCombos, seeds, "ROP(RAD=1)", log);

            // ---------------------------------------------------------------------------------
            // Class 2: ROP-Binary - RegisterOperationInstructionBinary (mask top-8 bits).
            //   SWAP/RAND/REXO/RORA are 4 distinct signatures; CM1(7)/CLD(6) are modifiers.
            // ---------------------------------------------------------------------------------
            int[] binModifiers = { 0, (1 << 7), (1 << 6), (1 << 7) | (1 << 6) }; // -, CM1, CLD, CM1 CLD
            int binCases = 0;
            binCases += EnumerateRegRegClass(0xC800, binModifiers, seeds, "SWAP", log); // 0144000
            binCases += EnumerateRegRegClass(0xC900, binModifiers, seeds, "RAND", log); // 0144400
            binCases += EnumerateRegRegClass(0xCA00, binModifiers, seeds, "REXO", log); // 0145000
            binCases += EnumerateRegRegClass(0xCB00, binModifiers, seeds, "RORA", log); // 0145500->sig 0xCB00

            // ---------------------------------------------------------------------------------
            // Class 3: ROP-Ext - RMPY / RDIV / MIX3 (EXR deferred). RMPY/RDIV use sr x dr; the
            //   {0} "combo" set means no sub-bits, just the operand-register sweep.
            // ---------------------------------------------------------------------------------
            int[] noCombo = { 0 };
            int extCases = 0;
            extCases += EnumerateRegRegClass(0xC280, noCombo, seeds, "RMPY", log); // 0141200
            extCases += EnumerateRegRegClass(0xC380, noCombo, seeds, "RDIV", log); // 0141600
            // MIX3 (0143200 = 0xC680) is a single fixed 16-bit opcode: X <- ((A)-1)*3. No operands.
            int mix3Cases = 0;
            for (int s = 0; s < seeds.Length; s++)
                mix3Cases += RunCase(0xC680, seeds[s]) ? 1 : 1; // RunCase always counts; return unused here
            extCases += mix3Cases;

            // ---------------------------------------------------------------------------------
            // Class 4: Shift - SHT/SHD/SHA/SAD (bases below), type in bits 10-9, count in bits 5-0
            //   (bit5 = sign). Counts cover 0, small, > word size, and right shifts (sign bit set).
            // ---------------------------------------------------------------------------------
            ushort[] shiftBases = { 0xD800, 0xD880, 0xD900, 0xD980 };   // SHT, SHD, SHA, SAD
            string[] shiftNames = { "SHT", "SHD", "SHA", "SAD" };
            // 6-bit count fields: +0,+1,+3,+15,+16,+31 (left) and -1,-3,-16,-32 (right, bit5 set).
            int[] shiftCounts = { 0x00, 0x01, 0x03, 0x0F, 0x10, 0x1F, 0x3F, 0x3D, 0x30, 0x20 };
            int shiftCases = 0;
            for (int b = 0; b < shiftBases.Length; b++)
            {
                for (int type = 0; type < 4; type++)               // ARITH, ROT, ZIN, LIN
                {
                    for (int ci = 0; ci < shiftCounts.Length; ci++)
                    {
                        ushort opcode = (ushort)(shiftBases[b] | (type << 9) | (shiftCounts[ci] & 0x3F));
                        for (int s = 0; s < seeds.Length; s++)
                        {
                            RunCase(opcode, seeds[s]);
                            shiftCases++;
                        }
                    }
                }
            }

            // ---- Matrix sizes (logged, per the "no silent truncation" rule) --------------------
            log.AppendLine();
            log.AppendLine("MATRIX (cases executed against the live oracle):");
            log.AppendLine($"  ROP(RAD=1) : combos {ropCombos.Length} x sr 8 x dr 8 x seeds {seeds.Length} = {ropCases}");
            log.AppendLine($"  ROP-Binary : 4 mnem x mods {binModifiers.Length} x sr 8 x dr 8 x seeds {seeds.Length} = {binCases}");
            log.AppendLine($"  ROP-Ext    : RMPY+RDIV (sr 8 x dr 8 x seeds {seeds.Length}) + MIX3 ({mix3Cases}) = {extCases}");
            log.AppendLine($"  Shift      : 4 reg x 4 type x counts {shiftCounts.Length} x seeds {seeds.Length} = {shiftCases}");
            log.AppendLine($"  TOTAL cases = {_totalCases}   PASS = {_totalPass}   DIVERGE = {_totalDiverge}   ILLEGAL = {_totalIllegal}");
            // Say plainly, in the console log too, how many cases actually had their memory trace compared.
            log.AppendLine($"  {TraceHealthHeadline()}");

            string report = BuildMarkdownReport();
            string reportPath = WriteReport(report, "ND100_MICROCODE_GENERATOR_REPORT_2026-07-19.md");

            Console.WriteLine(log.ToString());
            Console.WriteLine($"Divergence report written to: {reportPath}");
            if (_totalDiverge > 0)
            {
                Console.WriteLine($"==== {_totalDiverge} DIVERGENCE(S) - see report ====");
                int show = _divergences.Count < 40 ? _divergences.Count : 40;
                for (int i = 0; i < show; i++) Console.WriteLine(_divergences[i]);
            }

            // Harness-health gate ONLY: the oracle must have been reachable and cases must have run.
            // Divergences are reported for triage, they do NOT fail this data-collection increment.
            Assert.That(_totalCases, Is.GreaterThan(0), "generator executed at least one case");
            Assert.That(_totalPass + _totalDiverge + _totalIllegal, Is.EqualTo(_totalCases), "every case accounted for");
        }

        // ---- Enumeration helper for the register-register classes ------------------------------

        /// <summary>
        /// Enumerates {source register 0-7} x {destination register 0-7} x {sub-bit combos} x {seeds}
        /// for one register-register mnemonic, building each opcode as
        /// <c>baseSignature | combo | (sr &lt;&lt; 3) | dr</c> and running the compare. Returns the number
        /// of cases run (for matrix logging).
        /// </summary>
        private int EnumerateRegRegClass(ushort baseSignature, int[] combos, Seed[] seeds, string classLabel, StringBuilder log)
        {
            int count = 0;
            for (int c = 0; c < combos.Length; c++)
            {
                for (int sr = 0; sr <= 7; sr++)
                {
                    for (int dr = 0; dr <= 7; dr++)
                    {
                        ushort opcode = (ushort)(baseSignature | combos[c] | (sr << 3) | dr);
                        for (int s = 0; s < seeds.Length; s++)
                        {
                            RunCase(opcode, seeds[s]);
                            count++;
                        }
                    }
                }
            }
            return count;
        }

        // ---- Single-case driver ---------------------------------------------------------------

        /// <summary>
        /// Runs ONE opcode+seed case: gates validity, seeds identical register state on both sides,
        /// plants the opcode, syncs, single-steps both emulators, and records PASS / DIVERGE / ILLEGAL.
        /// Returns true on PASS.
        /// </summary>
        private bool RunCase(ushort opcode, Seed seed)
        {
            _totalCases++;

            // --- Validity gate (plan section 2.2) ---
            // Microcode entry address for this opcode. If the opcode routes to the illegal/undefined
            // handler it is not a real instruction; RetroCore's own decoder is the local proxy for that
            // routing (there is no microcode-map query exposed over the gRPC surface - see report note).
            int microEntry = (opcode >> 6) + 0xC00;
            FetchedInstruction decoded = cpu.CreateInstruction(CodeAddress, opcode, false);
            string mnemonic = decoded?.Instruction?.OpCodeName ?? "(illegal)";
            Agg agg = GetAgg(mnemonic);
            agg.Cases++;

            if (decoded?.Instruction == null)
            {
                // RetroCore does not recognise the opcode -> it will trap (ILLEGAL_INSTRUCTION). We do
                // not diff register noise; we record it and confirm the oracle also does not do a clean
                // P+1 advance (i.e. it traps/jumps rather than executing a 1-word instruction).
                agg.Illegal++;
                _totalIllegal++;
                bool oracleStepped = helper.StepRemoteOnly(cpu, out _, out _, out _, out _, out ushort oP);
                bool oracleTrapped = !oracleStepped || oP != (ushort)(CodeAddress + 1);
                _divergences.Add(
                    $"- ILLEGAL {Numeric.Num2Str(opcode)} (uEntry {Numeric.Num2Str((uint)microEntry)}): " +
                    $"RetroCore traps; oracle {(oracleTrapped ? "also traps" : "EXECUTES (unexpected)")}");
                return false;
            }

            // --- Prepare identical register state on both sides (no memory prep for these classes) ---
            SeedRegisters(seed);
            regs.currentRegisters.P = CodeAddress;

            // Plant the opcode into BOTH local and oracle memory in lockstep (physical == virtual here:
            // paging is off at reset, so the fetch at CodeAddress sees this word on both emulators).
            cpu.WritePhysicalMemory(CodeAddress, opcode);
            helper.WriteRemoteMemory(CodeAddress, opcode, false, 0, true);

            helper.SyncRegsToRemote(cpu);

            // --- Step both, compare registers + memory-access subsequence (report-all) ---
            // A RetroCore-side throw (e.g. Debug.Fail on a degenerate encoding) is itself a divergence:
            // catch it so the generator keeps collecting the whole matrix instead of aborting the run.
            bool ok;
            try
            {
                ok = helper.SyncStepCpu(machine, CodeAddress, 1);
            }
            catch (Exception ex)
            {
                agg.Diverged++;
                _totalDiverge++;
                _divergences.Add(
                    $"- {mnemonic} {Numeric.Num2Str(opcode)} (uEntry {Numeric.Num2Str((uint)microEntry)}) seed={seed.Name} " +
                    $"sr={SafeReg(decoded.roSrc)} dr={SafeReg(decoded.roDst)} RetroCore THREW: {ex.GetType().Name}: {FirstLine(ex.Message)}");
                return false;
            }

            RecordTraceHealth();

            if (ok)
            {
                agg.Passed++;
                _totalPass++;
                return true;
            }

            agg.Diverged++;
            _totalDiverge++;
            _divergences.Add(DescribeDivergence(opcode, microEntry, mnemonic, seed, decoded));
            return false;
        }

        // ---- Harness health -------------------------------------------------------------------

        /// <summary>
        /// Records, for the case that just ran, whether the memory-trace half of the comparison ACTUALLY
        /// RAN. Call once per <c>SyncStepCpu</c>. The helper's tri-state is the authority: only
        /// <see cref="MemoryTraceCompare.Match"/> / <see cref="MemoryTraceCompare.Mismatch"/> mean a real
        /// comparison happened; <see cref="MemoryTraceCompare.Missing"/> and
        /// <see cref="MemoryTraceCompare.NotRequested"/> mean the case was validated on REGISTERS ONLY.
        /// This exists because a whole 2319-case run once reported clean while every single memory
        /// comparison had been skipped - the report must state that plainly, not imply it was checked.
        /// </summary>
        private void RecordTraceHealth()
        {
            MemoryTraceCompare tc = helper.LastMemoryTraceCompare;
            if (tc == MemoryTraceCompare.Match || tc == MemoryTraceCompare.Mismatch)
            {
                _remoteTracePresent++;
                StepResponse? resp = helper.LastOracleResponse;
                if (resp != null && resp.MemAccesses != null) _remoteTraceAccesses += resp.MemAccesses.Count;
            }
            else
            {
                _remoteTraceNull++;
            }
        }

        /// <summary>
        /// The report HEADLINE for memory-trace health: one line that says, up front, on how many cases the
        /// memory-access comparison actually ran. If that number is 0 (or a minority) the whole run is a
        /// registers-only run and the reader must know before reading any per-mnemonic table.
        /// </summary>
        private string TraceHealthHeadline()
        {
            int steps = _remoteTracePresent + _remoteTraceNull;
            if (steps == 0) return "MEMORY-TRACE COMPARISON: no compared steps in this run.";

            if (_remoteTracePresent == 0)
                return $"**MEMORY-TRACE COMPARISON DID NOT RUN ON ANY CASE** — 0 of {steps} step(s) had an oracle " +
                       "trace, so EVERY result below is REGISTERS-ONLY and the §2.4 memory anomaly checks " +
                       "(SBYT RMW, MIN write-back, LDD two reads, `,B`-indirect pointer read) were never exercised. " +
                       "Fix the oracle's memory tracing before trusting the memory half of this report.";

            if (_remoteTraceNull > 0)
                return $"**MEMORY-TRACE COMPARISON RAN ON ONLY {_remoteTracePresent} OF {steps} STEP(S)** — " +
                       $"{_remoteTraceNull} step(s) had NO oracle trace and were validated on REGISTERS ONLY " +
                       $"({_remoteTraceAccesses} oracle accesses compared in total).";

            return $"MEMORY-TRACE COMPARISON ran on all {steps} step(s) ({_remoteTraceAccesses} oracle accesses compared).";
        }

        // ---- Register seeding -----------------------------------------------------------------

        private void SeedRegisters(Seed seed)
        {
            regs.currentRegisters.D = seed.D;
            regs.currentRegisters.B = seed.B;
            regs.currentRegisters.L = seed.L;
            regs.currentRegisters.A = seed.A;
            regs.currentRegisters.T = seed.T;
            regs.currentRegisters.X = seed.X;

            // Full STS baseline so no prior case's flags leak into the compare.
            regs.currentRegisters.STS.C = seed.C;
            regs.currentRegisters.STS.M = seed.M;
            regs.currentRegisters.STS.O = false;
            regs.currentRegisters.STS.Q = false;
            regs.currentRegisters.STS.Z = false;
            regs.currentRegisters.STS.K = false;
        }

        // ---- Divergence description (register + memory-trace diff) -----------------------------

        private string DescribeDivergence(ushort opcode, int microEntry, string mnemonic, Seed seed, FetchedInstruction decoded)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append($"- {mnemonic} {Numeric.Num2Str(opcode)} (uEntry {Numeric.Num2Str((uint)microEntry)}) seed={seed.Name}");

            // Operand fields (for the register-register classes; harmless for shift).
            sb.Append($" sr={SafeReg(decoded.roSrc)} dr={SafeReg(decoded.roDst)}");
            AppendStateDiff(sb);
            return sb.ToString();
        }

        /// <summary>
        /// Increment-2 divergence row: the memory-touching classes have no sr/dr pair, so the operand
        /// context (addressing mode, displacement, resolved effective address, seeded data) is passed in
        /// as a pre-formatted <paramref name="label"/> instead. Same register + memory-trace diff tail.
        /// </summary>
        private string DescribeDivergence(ushort opcode, int microEntry, string mnemonic, string label)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append($"- {mnemonic} {Numeric.Num2Str(opcode)} (uEntry {Numeric.Num2Str((uint)microEntry)}) {label}");
            AppendStateDiff(sb);
            return sb.ToString();
        }

        /// <summary>
        /// Appends the shared divergence tail: the differing registers (local vs oracle) followed by the
        /// FULL local and remote memory-access traces. The traces are printed RAW - deliberately NOT
        /// normalised - so the plan's section 2.4 anomalies (SBYT's read+write RMW, MIN's unconditional
        /// write, LDD's two reads, the ,B-indirect APT pointer read) stay visible as themselves and a
        /// mismatch means a real difference rather than a template artefact.
        /// </summary>
        private void AppendStateDiff(StringBuilder sb)
        {
            StepResponse? o = helper.LastOracleResponse;
            if (o == null)
            {
                sb.Append(" [oracle response unavailable]");
                return;
            }

            // Register diff: local (post-step) vs oracle.
            sb.Append(" REG{");
            AppendRegDiff(sb, "P", regs.currentRegisters.P, o.P);
            AppendRegDiff(sb, "D", regs.currentRegisters.D, o.D);
            AppendRegDiff(sb, "B", regs.currentRegisters.B, o.B);
            AppendRegDiff(sb, "L", regs.currentRegisters.L, o.L);
            AppendRegDiff(sb, "A", regs.currentRegisters.A, o.A);
            AppendRegDiff(sb, "T", regs.currentRegisters.T, o.T);
            AppendRegDiff(sb, "X", regs.currentRegisters.X, o.X);
            ushort localSts = (ushort)(regs.ReadHiBits() | regs.currentRegisters.STS.ReadBits());
            AppendRegDiff(sb, "STS", localSts, o.STS);
            sb.Append("}");

            // Memory-trace diff (local ordered-subsequence-of-remote invariant).
            IReadOnlyList<MemAccess> local = helper.LastLocalMemAccesses;
            List<MemAccess>? remote = o.MemAccesses;
            sb.Append($" MEM{{local={local.Count} remote={(remote == null ? 0 : remote.Count)}");
            sb.Append(" L:[");
            for (int i = 0; i < local.Count; i++)
                sb.Append($"{(local[i].IsWrite ? "W" : "R")}{Numeric.Num2Str((uint)local[i].Address)}={Numeric.Num2Str(local[i].Value)} ");
            sb.Append("] R:[");
            if (remote != null)
                for (int i = 0; i < remote.Count; i++)
                    sb.Append($"{(remote[i].IsWrite ? "W" : "R")}{Numeric.Num2Str((uint)remote[i].Address)}={Numeric.Num2Str(remote[i].Value)} ");
            sb.Append("]}");
        }

        private static void AppendRegDiff(StringBuilder sb, string name, ushort local, ushort remote)
        {
            if (local != remote)
                sb.Append($" {name}:L={Numeric.Num2Str(local)}!=R={Numeric.Num2Str(remote)}");
        }

        private static string SafeReg(ROPRegister r) => r.ToString();

        /// <summary>First line of a (possibly multi-line) exception message, for a compact report row.</summary>
        private static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int nl = s.IndexOf('\n');
            return nl < 0 ? s : s.Substring(0, nl).TrimEnd('\r');
        }

        // ---- Aggregation bookkeeping (no LINQ) ------------------------------------------------

        private Agg GetAgg(string mnemonic)
        {
            for (int i = 0; i < _aggs.Count; i++)
                if (_aggs[i].Mnemonic == mnemonic) return _aggs[i];
            Agg a = new Agg { Mnemonic = mnemonic };
            _aggs.Add(a);
            return a;
        }

        // ==========================================================================================
        // INCREMENT 2 - the MEMORY-TOUCHING classes (plan section 2.3 "prepare memory first").
        //
        // Everything below exists because these instructions READ operands out of memory: unless the
        // words they read are seeded IDENTICALLY on RetroCore and on the oracle, the two CPUs read
        // different data and EVERY case "diverges" for a reason that has nothing to do with the CPU.
        //
        // Memory-preparation design (section 2.3):
        //   1. The registers that PARTICIPATE in the effective address (B for ,B modes, X for ,X modes)
        //      are set so the operand lands in a fixed, safe RAM window - never on the instruction word
        //      and never on the page-table area. See SetupAddressingMode below.
        //   2. For the ,I (indirect, bit 9) modes the POINTER word is seeded FIRST, because resolving
        //      the EA requires reading it.
        //   3. The effective address is then obtained from RETROCORE'S OWN decoder rather than being
        //      recomputed here - CpuND100.CreateInstruction -> PrepareDecodedInstruction ->
        //      CalcEffectiveAddr (Emulated.HW\ND\CPU\ND100\CpuND100.Fetch.cs:214) implements all eight
        //      ,X/,I/,B/displacement modes (Emulated.HW\ND\CPU\ND100\CpuND100.Fetch.cs:219-296). Paging
        //      is OFF in the fixture (PONI == false), which is exactly the condition CalcEffectiveAddr
        //      requires to resolve an indirect EA at decode time (":232" and ":241"), so the generator
        //      gets the SAME address the instruction will use at execution time. Seeding whatever the
        //      decoder says - instead of a hand-recomputed guess - is what stops a generator arithmetic
        //      slip from masquerading as a CPU divergence.
        //   4. The operand word(s) at that EA are seeded on BOTH sides. Multi-word operands are seeded
        //      to their real width: LDD/STD touch EA and EA+1
        //      (Emulated.HW\ND\CPU\ND100\Instructions.MemoryReference.cs:104-105 / :209-210) and
        //      LDF/STF/the FAD-FDV floating group touch EA..EA+2 (:119-121 / :224-226).
        //   5. Only THEN is the opcode planted, so operand seeding can never overwrite it.
        //
        // Anomaly handling (section 2.4): the comparator is NOT relaxed for these classes. The local
        // trace still has to be an ordered subsequence of the oracle's, so SBYT's read-modify-write,
        // MIN's unconditional write-back, LDD's two reads and the ,B-indirect pointer read all have to
        // appear for real on both sides. They are expectations, not exemptions.
        // ==========================================================================================

        // Safe RAM windows. All are far from the instruction word (CodeAddress = 0x180) and far from the
        // page tables (0xF800+), so no case can corrupt another's state.
        private const int DataTarget = 0x0340;   // where every non-P-relative operand is steered
        private const int PtrBase = 0x0300;   // where a ,B-indirect pointer word lives
        private const int IndexVal = 0x0040;   // the X displacement used by the indexed modes
        private const int Op2Target = 0x0360;   // second operand / destination field (descriptor classes)

        /// <summary>
        /// Writes one word to the SAME physical address on BOTH emulators. Paging is off in this fixture,
        /// so a physical write is visible to a virtual read through either page table (this is the same
        /// "paging off =&gt; APT == physical identity" property the hand-written ND110_CompareOpcodes
        /// memory tests rely on).
        /// </summary>
        private void SeedBoth(int address, ushort value)
        {
            uint a = (uint)(address & 0xFFFF);
            cpu.WritePhysicalMemory(a, value);
            helper.WriteRemoteMemory(a, value, false, 0, true);
        }

        /// <summary>
        /// Number of consecutive words the given mnemonic's operand occupies, so the generator seeds the
        /// operand to its true width instead of just the first word.
        /// </summary>
        private static int OperandWordCount(string mnemonic)
        {
            if (mnemonic == "STD" || mnemonic == "LDD") return 2;
            if (mnemonic == "STF" || mnemonic == "LDF") return 3;
            if (mnemonic == "FAD" || mnemonic == "FSB" || mnemonic == "FMU" || mnemonic == "FDV") return 3;
            return 1;
        }

        /// <summary>
        /// Sets the address-forming registers (and seeds the indirect pointer word) so that the operand
        /// effective address of a memory-reference instruction in addressing <paramref name="mode"/> with
        /// displacement <paramref name="disp"/> lands on <see cref="DataTarget"/>. The P-relative direct
        /// mode (0) is the one exception - its EA is fixed at P+disp by the architecture, so the caller's
        /// displacement choice alone decides where it lands.
        /// </summary>
        /// <param name="mode">Addressing-mode bits 10-8 of the opcode (,X ,I ,B) = the AdressingMode enum value.</param>
        /// <param name="disp">The signed 8-bit displacement encoded in bits 7-0.</param>
        private void SetupAddressingMode(int mode, sbyte disp)
        {
            switch (mode)
            {
                case 0: // (P) + disp - nothing to arrange; EA is P+disp by construction
                    break;

                case 1: // (B) + disp
                    regs.currentRegisters.B = (ushort)((DataTarget - disp) & 0xFFFF);
                    break;

                case 2: // ((P) + disp) - pointer word sits next to the code
                    SeedBoth((CodeAddress + disp) & 0xFFFF, (ushort)DataTarget);
                    break;

                case 3: // ((B) + disp) - the ,B-indirect APT pointer read (plan section 2.4)
                    regs.currentRegisters.B = (ushort)((PtrBase - disp) & 0xFFFF);
                    SeedBoth(PtrBase, (ushort)DataTarget);
                    break;

                case 4: // (X) + disp
                    regs.currentRegisters.X = (ushort)((DataTarget - disp) & 0xFFFF);
                    break;

                case 5: // (B) + (X) + disp
                    regs.currentRegisters.B = (ushort)PtrBase;
                    regs.currentRegisters.X = (ushort)((DataTarget - PtrBase - disp) & 0xFFFF);
                    break;

                case 6: // ((P) + disp) + (X)
                    regs.currentRegisters.X = (ushort)IndexVal;
                    SeedBoth((CodeAddress + disp) & 0xFFFF, (ushort)(DataTarget - IndexVal));
                    break;

                case 7: // ((B) + disp) + (X)
                    regs.currentRegisters.B = (ushort)((PtrBase - disp) & 0xFFFF);
                    regs.currentRegisters.X = (ushort)IndexVal;
                    SeedBoth(PtrBase, (ushort)(DataTarget - IndexVal));
                    break;
            }
        }

        /// <summary>
        /// Displacements exercised for a given addressing mode, always including a NEGATIVE one. The
        /// P-relative modes get larger magnitudes so the operand/pointer clears the instruction word;
        /// the register-based modes get small ones because the base register already does the steering.
        /// </summary>
        private static sbyte[] DisplacementsFor(int mode)
        {
            if (mode == 0) return new sbyte[] { 0x40, -0x40 };          // direct P-relative: stay clear of the opcode
            if (mode == 2 || mode == 6) return new sbyte[] { 0x30, -0x30 }; // indirect P-relative: pointer near the code
            return new sbyte[] { 0, 0x04, -0x04 };                      // B/X based: base register does the work
        }

        /// <summary>
        /// Baseline register profile applied before the addressing-mode setup overrides B/X. Kept separate
        /// so the data-carrying registers (A/D/T/L) sweep independently of the address-forming ones.
        /// </summary>
        private void ApplyProfile(int profile)
        {
            if (profile == 0)
            {
                regs.currentRegisters.A = 0x1234; regs.currentRegisters.D = 0x5678;
                regs.currentRegisters.T = 0x9ABC; regs.currentRegisters.L = 0x0DEF;
                regs.currentRegisters.X = 0x0010; regs.currentRegisters.B = (ushort)PtrBase;
                regs.currentRegisters.STS.C = false; regs.currentRegisters.STS.M = false;
            }
            else
            {
                regs.currentRegisters.A = 0x8000; regs.currentRegisters.D = 0xFFFF;
                regs.currentRegisters.T = 0x7FFF; regs.currentRegisters.L = 0x0001;
                regs.currentRegisters.X = 0x0001; regs.currentRegisters.B = (ushort)PtrBase;
                regs.currentRegisters.STS.C = true; regs.currentRegisters.STS.M = true;
            }
            regs.currentRegisters.STS.O = false;
            regs.currentRegisters.STS.Q = false;
            regs.currentRegisters.STS.Z = false;
            regs.currentRegisters.STS.K = false;
            regs.currentRegisters.P = CodeAddress;
        }

        /// <summary>
        /// Runs ONE already-prepared case: gates validity, plants the opcode, syncs and single-steps both
        /// emulators, and records PASS / DIVERGE / ILLEGAL. The caller is responsible for having set the
        /// registers and seeded every word the instruction will read. A RetroCore-side throw is recorded
        /// as a divergence so the run keeps collecting the whole matrix (report-all).
        /// </summary>
        private bool RunPreparedCase(ushort opcode, string label)
        {
            _totalCases++;

            // Validity gate (plan section 2.2), identical to increment 1: the microcode entry address is
            // (opcode>>6)+0xC00 and RetroCore's decoder is the local proxy for whether that entry is a
            // real routine or the illegal-instruction handler.
            int microEntry = (opcode >> 6) + 0xC00;
            FetchedInstruction decoded = cpu.CreateInstruction(CodeAddress, opcode, false);
            string mnemonic = decoded?.Instruction?.OpCodeName ?? "(illegal)";
            Agg agg = GetAgg(mnemonic);
            agg.Cases++;

            if (decoded?.Instruction == null)
            {
                agg.Illegal++;
                _totalIllegal++;
                bool oracleStepped = helper.StepRemoteOnly(cpu, out _, out _, out _, out _, out ushort oP);
                bool oracleTrapped = !oracleStepped || oP != (ushort)(CodeAddress + 1);
                _divergences.Add(
                    $"- ILLEGAL {Numeric.Num2Str(opcode)} (uEntry {Numeric.Num2Str((uint)microEntry)}) {label}: " +
                    $"RetroCore traps; oracle {(oracleTrapped ? "also traps" : "EXECUTES (unexpected)")}");
                return false;
            }

            // Plant the opcode LAST so no operand seeding can have overwritten it.
            regs.currentRegisters.P = CodeAddress;
            cpu.WritePhysicalMemory(CodeAddress, opcode);
            helper.WriteRemoteMemory(CodeAddress, opcode, false, 0, true);

            helper.SyncRegsToRemote(cpu);

            bool ok;
            try
            {
                ok = helper.SyncStepCpu(machine, CodeAddress, 1);
            }
            catch (Exception ex)
            {
                agg.Diverged++;
                _totalDiverge++;
                _divergences.Add(
                    $"- {mnemonic} {Numeric.Num2Str(opcode)} (uEntry {Numeric.Num2Str((uint)microEntry)}) {label} " +
                    $"RetroCore THREW: {ex.GetType().Name}: {FirstLine(ex.Message)}");
                return false;
            }

            RecordTraceHealth();

            if (ok)
            {
                agg.Passed++;
                _totalPass++;
                return true;
            }

            agg.Diverged++;
            _totalDiverge++;
            _divergences.Add(DescribeDivergence(opcode, microEntry, mnemonic, label));
            return false;
        }

        // ---- The increment-2 generator entry point ---------------------------------------------

        [Test]
        public void Generate_MemoryReference_And_Descriptor_Classes()
        {
            // ND-110/CX so the CE/CX-gated groups (decimal ADDD..SHDE, extended-byte BFILL/MOVB/MOVBF,
            // MOVEW) dispatch LOCALLY instead of trapping as illegal. The RASK oracle runs the microcode
            // regardless of the configured variant, so this only affects the RetroCore side.
            Assert.That(machine.SetCpuConfigValue("cpu", "ND110CX"), Is.True, "set cpu=ND110CX");
            Assert.That(machine.ApplyCpuConfig(), Is.True, "apply ND110CX config");
            cpu = (CpuND100)machine.cpu;
            regs = (Registers)cpu.CpuRegisters;
            helper.ClearRemoteMemory();

            Assert.That(regs.PONI, Is.False,
                "memory prep relies on paging OFF: physical == virtual, and CalcEffectiveAddr resolves indirect EAs at decode time");

            StringBuilder log = new StringBuilder();
            log.AppendLine("ND-100/110 opcode->microcode generator - increment 2 (memory-touching classes)");
            log.AppendLine("Oracle: localhost:9000 (RASK microcode)");

            int mrCases = GenerateMemoryReference(log);
            int cjCases = GenerateConditionalJump(log);
            int byteCases = GenerateByteClass(log);
            int extByteCases = GenerateExtendedByteClass(log);
            int decCases = GenerateDecimalClass(log);
            int physCases = GeneratePhysicalMemoryReference(log);
            int exrCases = GenerateExr(log);

            log.AppendLine();
            log.AppendLine("MATRIX (cases executed against the live oracle):");
            log.AppendLine($"  MemoryReference        : {mrCases}");
            log.AppendLine($"  ConditionalJump        : {cjCases}");
            log.AppendLine($"  Byte (LBYT/SBYT)       : {byteCases}");
            log.AppendLine($"  ExtendedByte + MOVEW   : {extByteCases}");
            log.AppendLine($"  Decimal                : {decCases}");
            log.AppendLine($"  PhysicalMemoryReference: {physCases}");
            log.AppendLine($"  EXR                    : {exrCases}");
            log.AppendLine($"  TOTAL cases = {_totalCases}   PASS = {_totalPass}   DIVERGE = {_totalDiverge}   ILLEGAL = {_totalIllegal}");
            log.AppendLine($"  ORACLE MEMORY TRACE: present on {_remoteTracePresent} step(s) ({_remoteTraceAccesses} accesses), " +
                           $"ABSENT on {_remoteTraceNull} step(s)");

            string report = BuildMarkdownReport2(mrCases, cjCases, byteCases, extByteCases, decCases, physCases, exrCases);
            string reportPath = WriteReport(report, "ND100_MICROCODE_GENERATOR_REPORT_INCR2_2026-07-19.md");

            Console.WriteLine(log.ToString());
            Console.WriteLine($"Increment-2 divergence report written to: {reportPath}");

            Assert.That(_totalCases, Is.GreaterThan(0), "generator executed at least one case");
            Assert.That(_totalPass + _totalDiverge + _totalIllegal, Is.EqualTo(_totalCases), "every case accounted for");
        }

        // ---- Class: MemoryReference ------------------------------------------------------------

        /// <summary>
        /// Every opcode RetroCore decodes to <c>InstrType.MemoryReferenceInstruction</c>
        /// (Emulated.HW\ND\CPU\ND100\Instructions.cs:127-141, :164-174, :181-182), swept across all eight
        /// addressing modes x displacements (incl. negative) x two register profiles x two operand data
        /// patterns. The 0xFFFF data pattern is deliberate: it makes MIN wrap to zero so the "increment,
        /// write back UNCONDITIONALLY, then skip" anomaly (plan section 2.4) is actually exercised, and it
        /// drives ADD/SUB through their carry/overflow edges.
        /// </summary>
        private int GenerateMemoryReference(StringBuilder log)
        {
            string[] names = { "STZ", "STA", "STT", "STX", "STD", "LDD", "STF", "LDF", "MIN", "LDA", "LDT", "LDX",
                               "ADD", "SUB", "AND", "ORA", "FAD", "FSB", "FMU", "FDV", "MPY", "JMP", "JPL" };
            string[] octals = { "0000000", "0004000", "0010000", "0014000", "0020000", "0024000", "0030000", "0034000",
                                "0040000", "0044000", "0050000", "0054000", "0060000", "0064000", "0070000", "0074000",
                                "0100000", "0104000", "0110000", "0114000", "0120000", "0124000", "0134000" };
            // Distinguishing operand patterns: 0x1357 (generic), 0xFFFF (MIN wrap + carry/overflow edge),
            // and 0x8000/0xAAAA/0x5555 added so AND/ORA/ADD/SUB results do not coincide on a single pattern
            // (the "REXO;CM1" lesson: a too-narrow seed set can hide a real op-vs-op divergence).
            ushort[] dataPatterns = { 0x1357, 0xFFFF, 0x8000, 0xAAAA, 0x5555 };

            int count = 0;
            for (int i = 0; i < names.Length; i++)
            {
                ushort baseOp = (ushort)Numeric.ParseIntValue(octals[i]);
                int words = OperandWordCount(names[i]);

                for (int mode = 0; mode <= 7; mode++)
                {
                    sbyte[] disps = DisplacementsFor(mode);
                    for (int di = 0; di < disps.Length; di++)
                    {
                        sbyte disp = disps[di];
                        ushort opcode = (ushort)(baseOp | (mode << 8) | (byte)disp);

                        for (int p = 0; p < 2; p++)
                        {
                            for (int dp = 0; dp < dataPatterns.Length; dp++)
                            {
                                // (1) data registers, (2) address registers + indirect pointer word
                                ApplyProfile(p);
                                SetupAddressingMode(mode, disp);

                                // (3) ask RETROCORE'S decoder where the operand actually is
                                FetchedInstruction fi = cpu.CreateInstruction(CodeAddress, opcode, false);
                                int ea = fi.EffectiveAddress;

                                // (4) seed the operand to its real width on BOTH emulators
                                if (ea >= 0)
                                    for (int w = 0; w < words; w++)
                                        SeedBoth((ea + w) & 0xFFFF, (ushort)(dataPatterns[dp] + w));

                                string label = $"mode={mode} disp={disp} EA={(ea < 0 ? "n/a" : Numeric.Num2Str((uint)ea))} " +
                                               $"data={Numeric.Num2Str(dataPatterns[dp])} prof={p}";
                                RunPreparedCase(opcode, label);
                                count++;
                            }
                        }
                    }
                }
            }
            log.AppendLine($"  MemoryReference: {names.Length} opcodes x 8 modes x disps(2-3, incl negative) x 2 profiles x {dataPatterns.Length} data = {count}");
            return count;
        }

        // ---- Class: ConditionalJump ------------------------------------------------------------

        /// <summary>
        /// The eight conditional jumps (Emulated.HW\ND\CPU\ND100\Instructions.cs:186-193). These have no
        /// addressing-mode field - bits 10-8 are part of the opcode - so only the displacement varies, and
        /// they take NO memory operand: the jump target is P+disp and the condition is read from a register
        /// (Emulated.HW\ND\CPU\ND100\Instructions.SequencingInstructions.cs:88-184). Register values are
        /// therefore chosen to drive each condition BOTH taken and not-taken. JPC/JNC also mutate X, so the
        /// X sweep covers the increment-then-test path including the 0x7FFF-&gt;0x8000 sign flip.
        /// </summary>
        private int GenerateConditionalJump(StringBuilder log)
        {
            string[] octals = { "0130000", "0130400", "0131000", "0131400", "0132000", "0132400", "0133000", "0133400" };
            sbyte[] disps = { 0x20, -0x20, 0x01, -0x01 };
            ushort[] aVals = { 0x0000, 0x8000, 0x1234 };
            ushort[] xVals = { 0x0000, 0xFFFF, 0x7FFF };

            int count = 0;
            for (int i = 0; i < octals.Length; i++)
            {
                ushort baseOp = (ushort)Numeric.ParseIntValue(octals[i]);
                for (int d = 0; d < disps.Length; d++)
                {
                    ushort opcode = (ushort)(baseOp | (byte)disps[d]);
                    for (int a = 0; a < aVals.Length; a++)
                    {
                        for (int x = 0; x < xVals.Length; x++)
                        {
                            ApplyProfile(0);
                            regs.currentRegisters.A = aVals[a];
                            regs.currentRegisters.X = xVals[x];
                            RunPreparedCase(opcode,
                                $"disp={disps[d]} A={Numeric.Num2Str(aVals[a])} X={Numeric.Num2Str(xVals[x])}");
                            count++;
                        }
                    }
                }
            }
            log.AppendLine($"  ConditionalJump: 8 opcodes x {disps.Length} disps (incl negative) x {aVals.Length} A x {xVals.Length} X = {count}");
            return count;
        }

        // ---- Class: Byte (LBYT / SBYT) ---------------------------------------------------------

        /// <summary>
        /// LBYT (142200) and SBYT (142600). These do NOT use the ,X/,I/,B modes: the byte address is
        /// (T) + (X)/2 with X bit 0 selecting the half-word - even = high/MSB, odd = low/LSB
        /// (Emulated.HW\ND\CPU\ND100\Instructions.ByteInstruction.cs:55-97). The generator therefore seeds
        /// the WORD that contains the byte. SBYT is the section 2.4 read-modify-write anomaly: it must show
        /// a read AND a write of the same word on both sides, which is only comparable because the word is
        /// seeded to a known value first.
        /// </summary>
        private int GenerateByteClass(StringBuilder log)
        {
            string[] octals = { "0142200", "0142600" };
            int[] byteIndices = { 0, 1, 2, 3, 6, 7 };
            ushort[] aVals = { 0x00A5, 0x12FF };

            int count = 0;
            for (int i = 0; i < octals.Length; i++)
            {
                ushort opcode = (ushort)Numeric.ParseIntValue(octals[i]);
                for (int bi = 0; bi < byteIndices.Length; bi++)
                {
                    for (int a = 0; a < aVals.Length; a++)
                    {
                        ApplyProfile(0);
                        regs.currentRegisters.T = (ushort)DataTarget;
                        regs.currentRegisters.X = (ushort)byteIndices[bi];
                        regs.currentRegisters.A = aVals[a];

                        // Seed the whole 4-word byte-string window so every tested byte index is defined.
                        for (int w = 0; w < 4; w++) SeedBoth(DataTarget + w, (ushort)(0xABCD + w));

                        int wordAddr = DataTarget + (byteIndices[bi] >> 1);
                        RunPreparedCase(opcode,
                            $"T={Numeric.Num2Str((uint)DataTarget)} X={byteIndices[bi]} word={Numeric.Num2Str((uint)wordAddr)} A={Numeric.Num2Str(aVals[a])}");
                        count++;
                    }
                }
            }
            log.AppendLine($"  Byte: 2 opcodes x {byteIndices.Length} byte indices x {aVals.Length} A = {count}");
            return count;
        }

        // ---- Class: ExtendedByte (BFILL / MOVB / MOVBF) + MOVEW --------------------------------

        /// <summary>
        /// The descriptor-driven block instructions. Source descriptor is (A = word address, D = flags +
        /// length), destination is (X, T); D/T bit 15 selects the starting byte half, bit 14 selects the
        /// alternative page table and bits 0-11 are the byte count
        /// (Emulated.HW\ND\CPU\ND100\Instructions.ByteInstruction.cs:143-333). Counts are kept SMALL (2-3
        /// bytes / 2 words) exactly as the plan requires, so the access sequence stays bounded and directly
        /// comparable rather than exploding into hundreds of accesses. MOVEW takes its transfer mode from
        /// the 6-bit displacement (:518-642); modes 0-8 are enumerated, and mode &gt; 8 is left out because it
        /// is defined to raise an illegal-instruction trap rather than move anything.
        /// </summary>
        private int GenerateExtendedByteClass(StringBuilder log)
        {
            int count = 0;

            // --- BFILL / MOVB / MOVBF ---
            string[] octals = { "0140130", "0140131", "0140132" };
            string[] names = { "BFILL", "MOVB", "MOVBF" };
            ushort[] lengths = { 2, 3 };
            ushort[] startHalf = { 0x0000, 0x8000 };   // bit 15: start on left (MSB) / right (LSB) byte

            for (int i = 0; i < octals.Length; i++)
            {
                ushort opcode = (ushort)Numeric.ParseIntValue(octals[i]);
                for (int li = 0; li < lengths.Length; li++)
                {
                    for (int sh = 0; sh < startHalf.Length; sh++)
                    {
                        ApplyProfile(0);

                        // Seed both operand windows generously (4 words each) so every byte the small
                        // count can reach is defined on BOTH emulators.
                        for (int w = 0; w < 4; w++)
                        {
                            SeedBoth(DataTarget + w, (ushort)(0x1122 + w));
                            SeedBoth(Op2Target + w, (ushort)(0x3344 + w));
                        }

                        regs.currentRegisters.A = (ushort)DataTarget;                       // source D1
                        regs.currentRegisters.D = (ushort)(startHalf[sh] | lengths[li]);    // source D2
                        regs.currentRegisters.X = (ushort)Op2Target;                        // dest D1
                        regs.currentRegisters.T = (ushort)(startHalf[sh] | lengths[li]);    // dest D2
                        if (names[i] == "BFILL") regs.currentRegisters.A = 0x005A;          // BFILL: A = fill byte

                        RunPreparedCase(opcode, $"len={lengths[li]} startHalf={(sh == 0 ? "L" : "R")}");
                        count++;
                    }
                }
            }

            // --- MOVEW: A/D = source (high/low), X/T = destination (high/low), L = word count ---
            ushort movewBase = (ushort)Numeric.ParseIntValue("0143100");
            for (int mode = 0; mode <= 8; mode++)
            {
                ApplyProfile(0);
                for (int w = 0; w < 3; w++)
                {
                    SeedBoth(DataTarget + w, (ushort)(0x5566 + w));
                    SeedBoth(Op2Target + w, (ushort)(0x7788 + w));
                }
                regs.currentRegisters.A = 0;                    // source bank (physical modes)
                regs.currentRegisters.D = (ushort)DataTarget;   // source address
                regs.currentRegisters.X = 0;                    // destination bank (physical modes)
                regs.currentRegisters.T = (ushort)Op2Target;    // destination address
                regs.currentRegisters.L = 2;                    // SMALL count -> bounded access sequence

                RunPreparedCase((ushort)(movewBase | mode), $"MOVEW mode={mode} L=2");
                count++;
            }

            log.AppendLine($"  ExtendedByte: 3 opcodes x {lengths.Length} lengths x {startHalf.Length} start-halves + MOVEW modes 0-8 = {count}");
            return count;
        }

        // ---- Class: Decimal --------------------------------------------------------------------

        /// <summary>
        /// The commercial decimal group. Operand 1 is (A = address, D = descriptor), operand 2 is
        /// (X = address, T = descriptor); the descriptor's low 5 bits are the field length. All fields here
        /// are CANONICAL - 4 nibbles = exactly one word, i.e. byte-aligned - which matters because ND packed
        /// decimal was established to be byte-aligned (commits dc859e71e / 5660c3aac). This class is a
        /// CONFIRMATION sweep: the same vectors were already validated by hand in ND110_CompareOpcodes, so
        /// running them through the generator proves the generator's own memory preparation is faithful.
        /// </summary>
        private int GenerateDecimalClass(StringBuilder log)
        {
            int count = 0;

            // (opcode octal, op1 word, op2 word, op1 descriptor, op2 descriptor, description)
            string[] ops = { "0140120", "0140121", "0140122" };  // ADDD, SUBD, COMD
            ushort[] w1 = { 0x012C, 0x005D, 0x005C, 0x999C, 0x000C };
            ushort[] w2 = { 0x005C, 0x012C, 0x012C, 0x002C, 0x000D };

            for (int i = 0; i < ops.Length; i++)
            {
                ushort opcode = (ushort)Numeric.ParseIntValue(ops[i]);
                for (int v = 0; v < w1.Length; v++)
                {
                    ApplyProfile(0);
                    SeedBoth(DataTarget, w1[v]);
                    SeedBoth(Op2Target, w2[v]);
                    regs.currentRegisters.A = (ushort)DataTarget; regs.currentRegisters.D = 0x0004;
                    regs.currentRegisters.X = (ushort)Op2Target; regs.currentRegisters.T = 0x0004;
                    RunPreparedCase(opcode, $"op1={Numeric.Num2Str(w1[v])} op2={Numeric.Num2Str(w2[v])} len=4");
                    count++;
                }
            }

            // PACK (140124): op1 is an ASCII SOURCE (A/D, D = length in BYTES + sign-format bits), op2 is
            // the packed BCD DESTINATION (X/T, T = length in NIBBLES). Destination length 4 = one word, so
            // the field is byte-aligned. Vectors mirror the oracle-validated PACK_SingleWordVectors set.
            ushort pack = (ushort)Numeric.ParseIntValue("0140124");
            ushort[] srcA = { 0x3132, 0x3132, 0x3132 };
            ushort[] srcB = { 0x3300, 0x4C00, 0x3300 };
            ushort[] dstT = { 0x0004, 0x0004, 0x2004 };   // last one sets bit 13 = unsigned destination
            for (int v = 0; v < srcA.Length; v++)
            {
                ApplyProfile(0);
                SeedBoth(DataTarget, srcA[v]);
                SeedBoth(DataTarget + 1, srcB[v]);
                SeedBoth(Op2Target, 0x0000);
                regs.currentRegisters.A = (ushort)DataTarget; regs.currentRegisters.D = 0x0003;
                regs.currentRegisters.X = (ushort)Op2Target; regs.currentRegisters.T = dstT[v];
                RunPreparedCase(pack, $"PACK ascii={Numeric.Num2Str(srcA[v])}/{Numeric.Num2Str(srcB[v])} T={Numeric.Num2Str(dstT[v])}");
                count++;
            }

            // UPACK (140125) and SHDE (140126) - one canonical byte-aligned vector each (light coverage).
            ushort upack = (ushort)Numeric.ParseIntValue("0140125");
            ApplyProfile(0);
            SeedBoth(DataTarget, 0x123C);          // packed +123
            SeedBoth(Op2Target, 0x0000);
            SeedBoth(Op2Target + 1, 0x0000);
            regs.currentRegisters.A = (ushort)DataTarget; regs.currentRegisters.D = 0x0004;
            regs.currentRegisters.X = (ushort)Op2Target; regs.currentRegisters.T = 0x0003;
            RunPreparedCase(upack, "UPACK packed=0123C len=4 -> ascii len=3");
            count++;

            ushort shde = (ushort)Numeric.ParseIntValue("0140126");
            ApplyProfile(0);
            SeedBoth(DataTarget, 0x123C);
            regs.currentRegisters.A = (ushort)DataTarget; regs.currentRegisters.D = 0x0004;
            regs.currentRegisters.X = 0x0001; regs.currentRegisters.T = 0x0000;   // shift count 1
            RunPreparedCase(shde, "SHDE packed=0123C len=4 shift=1");
            count++;

            log.AppendLine($"  Decimal: ADDD/SUBD/COMD x {w1.Length} vectors + PACK x {srcA.Length} + UPACK 1 + SHDE 1 = {count}");
            return count;
        }

        // ---- Class: PhysicalMemoryReference ----------------------------------------------------

        /// <summary>
        /// LDATX / LDXTX / LDDTX / LDBTX / STATX / STZTX / STDTX (143 3n0..143 3n6). The effective location
        /// is 24-bit: the 3-bit displacement from opcode bits 5-3 is added to X, any carry is DROPPED, and T
        /// supplies the 64K bank - see calcEL in
        /// Emulated.HW\ND\CPU\ND100\Instructions.MemoryReference.cs:284-291. Bank 0 (T = 0) is used so the
        /// effective location is a plain low-64K offset that the generator can seed on both sides. LDDTX and
        /// STDTX are the two-word members, so EL+1 is seeded too.
        /// </summary>
        private int GeneratePhysicalMemoryReference(StringBuilder log)
        {
            ushort baseOp = (ushort)Numeric.ParseIntValue("0143300");
            int[] disps = { 0, 1, 3, 7 };
            int count = 0;

            for (int type = 0; type <= 6; type++)
            {
                for (int d = 0; d < disps.Length; d++)
                {
                    ApplyProfile(0);
                    regs.currentRegisters.T = 0;                    // bank 0 -> EL is a plain offset
                    regs.currentRegisters.X = (ushort)DataTarget;   // array base
                    regs.currentRegisters.A = 0x4321;
                    regs.currentRegisters.D = 0x8765;

                    // Seed the whole reachable EL window (displacements 0..7 plus the EL+1 of the
                    // two-word variants) so every addressed word is defined on BOTH emulators.
                    for (int w = 0; w <= 8; w++) SeedBoth(DataTarget + w, (ushort)(0x2000 + w));

                    ushort opcode = (ushort)(baseOp | (disps[d] << 3) | type);
                    int el = (DataTarget + disps[d]) & 0xFFFF;
                    RunPreparedCase(opcode, $"type={type} disp={disps[d]} EL={Numeric.Num2Str((uint)el)} bank=0");
                    count++;
                }
            }
            log.AppendLine($"  PhysicalMemoryReference: 7 types x {disps.Length} displacements = {count}");
            return count;
        }

        // ---- Class: EXR ------------------------------------------------------------------------

        /// <summary>
        /// EXR (140600) executes the instruction word currently held in the source register named by opcode
        /// bits 5-3 (Emulated.HW\ND\CPU\ND100\Instructions.RegisterOperations.cs:663-693). Every candidate
        /// source register is preloaded with the SAME simple register-only inner instruction - RADD SA DD
        /// (0xCC21) - so the inner operation cannot itself need memory preparation and the case stays about
        /// EXR's own dispatch. Source register P is deliberately SKIPPED: P holds the code address, so the
        /// "inner instruction" would be whatever bit pattern that address happens to be (here a store through
        /// a ,B-relative mode) - a degenerate, self-referential case that tells us nothing about EXR.
        /// </summary>
        private int GenerateExr(StringBuilder log)
        {
            ushort baseOp = (ushort)Numeric.ParseIntValue("0140600");
            const ushort innerOpcode = 0xCC21;   // RADD SA DD : D := D + A (register-only, no memory operand)
            int[] srcRegs = { 1, 3, 4, 5, 6, 7 };  // D, B, L, A, T, X  (2 = P skipped, 0 = invalid)
            int count = 0;

            for (int i = 0; i < srcRegs.Length; i++)
            {
                ApplyProfile(0);
                // Load every candidate register with the inner opcode so whichever one EXR selects reads
                // the same well-defined instruction on both emulators.
                regs.currentRegisters.D = innerOpcode;
                regs.currentRegisters.B = innerOpcode;
                regs.currentRegisters.L = innerOpcode;
                regs.currentRegisters.A = innerOpcode;
                regs.currentRegisters.T = innerOpcode;
                regs.currentRegisters.X = innerOpcode;

                RunPreparedCase((ushort)(baseOp | (srcRegs[i] << 3)),
                    $"sr={(ROPRegister)srcRegs[i]} inner={Numeric.Num2Str(innerOpcode)} (RADD SA DD)");
                count++;
            }
            log.AppendLine($"  EXR: {srcRegs.Length} source registers (P skipped as degenerate) = {count}");
            return count;
        }

        // ---- Increment-2 report ----------------------------------------------------------------

        private string BuildMarkdownReport2(int mr, int cj, int by, int eb, int dec, int phys, int exr)
        {
            StringBuilder md = new StringBuilder();
            md.AppendLine("# ND-100/110 opcode->microcode generator report — increment 2");
            md.AppendLine();
            md.AppendLine("**Date:** 2026-07-19  ");
            md.AppendLine("**Oracle:** real ND-110 RASK microcode on `localhost:9000`  ");
            md.AppendLine("**Scope:** the MEMORY-TOUCHING classes — MemoryReference, ConditionalJump, Byte (LBYT/SBYT), " +
                          "ExtendedByte (BFILL/MOVB/MOVBF) + MOVEW, Decimal (ADDD/SUBD/COMD/PACK/UPACK/SHDE), " +
                          "PhysicalMemoryReference (LDATX..STDTX) and EXR.  ");
            md.AppendLine("**Generator:** `Emulated.Tests\\ND110\\MicrocodeGenerator\\OpcodeMicrocodeGenerator.cs`  ");
            md.AppendLine("**CPU variant:** ND-110/CX (so the CE/CX-gated decimal, extended-byte and MOVEW groups dispatch locally).  ");
            md.AppendLine();
            // HEADLINE, first thing after the header block: whether the memory half of the comparison ran.
            // This increment is ABOUT memory-touching classes, so a run with no oracle trace is nearly
            // worthless and the reader must be told before anything else.
            md.AppendLine($"> {TraceHealthHeadline()}");
            md.AppendLine();
            md.AppendLine("## Memory preparation (plan §2.3)");
            md.AppendLine();
            md.AppendLine("For every case the generator computes each address the instruction will READ and seeds it on " +
                          "BOTH emulators before stepping:");
            md.AppendLine();
            md.AppendLine("1. The address-forming registers are set first — `B` for the `,B` modes, `X` for the `,X` modes — " +
                          "so the operand lands in a fixed safe RAM window (`0x340`), clear of the instruction word (`0x180`) " +
                          "and of the page tables.");
            md.AppendLine("2. For the `,I` indirect modes the POINTER word is seeded FIRST, because resolving the effective " +
                          "address requires reading it.");
            md.AppendLine("3. The effective address is then taken from **RetroCore's own decoder** rather than recomputed: " +
                          "`CpuND100.CreateInstruction` → `PrepareDecodedInstruction` → `CalcEffectiveAddr` " +
                          "(`Emulated.HW\\ND\\CPU\\ND100\\CpuND100.Fetch.cs:214`, all eight modes at `:219-296`). Paging is OFF " +
                          "in the fixture, which is exactly the condition that lets `CalcEffectiveAddr` resolve an indirect EA " +
                          "at decode time (`:232`, `:241`), so the generator seeds the same address the instruction will use. " +
                          "Seeding what the decoder reports — instead of a hand-recomputed guess — is what prevents a generator " +
                          "arithmetic slip from masquerading as a CPU divergence.");
            md.AppendLine("4. The operand is seeded to its true width: 2 words for `LDD`/`STD` " +
                          "(`Instructions.MemoryReference.cs:104-105`, `:209-210`), 3 for `LDF`/`STF` and the `FAD`–`FDV` " +
                          "floating group (`:119-121`, `:224-226`), 1 otherwise.");
            md.AppendLine("5. The opcode is planted **last**, so operand seeding can never overwrite it.");
            md.AppendLine();
            md.AppendLine("## Anomaly handling (plan §2.4)");
            md.AppendLine();
            md.AppendLine("The comparator is **not** relaxed for these classes — the local trace must still be an ordered " +
                          "subsequence of the oracle's. The anomalies are therefore *expectations*, not exemptions:");
            md.AppendLine();
            md.AppendLine("- **SBYT read-modify-write** — the word is seeded to a known value so the read *and* the write are comparable.");
            md.AppendLine("- **MIN's unconditional write-back** — exercised on purpose with the `0xFFFF` data pattern, which wraps to zero and takes the skip.");
            md.AppendLine("- **LDD/STD two-word access** — both `EA` and `EA+1` are seeded.");
            md.AppendLine("- **`,B`-indirect APT pointer read** — addressing modes 3 and 7 seed the pointer word at `B+disp` and exercise it directly.");
            md.AppendLine("- **Interruptible block instructions** — `BFILL`/`MOVB`/`MOVBF` use 2–3 byte counts and `MOVEW` uses `L=2`, keeping the access sequence bounded and comparable.");
            md.AppendLine();
            md.AppendLine("## Totals");
            md.AppendLine();
            md.AppendLine($"- Cases exercised: **{_totalCases}**");
            md.AppendLine($"- Passed: **{_totalPass}**");
            md.AppendLine($"- Diverged: **{_totalDiverge}**");
            md.AppendLine($"- Illegal (recorded, not diffed): **{_totalIllegal}**");
            md.AppendLine();
            md.AppendLine($"**Oracle memory trace:** COMPARED on **{_remoteTracePresent}** step(s) " +
                          $"({_remoteTraceAccesses} accesses), ABSENT on **{_remoteTraceNull}** step(s). " +
                          "This matters for how the results must be read: on any step where the trace is ABSENT " +
                          "the comparison is registers-only and the §2.4 anomaly checking is inert. " +
                          "Since 2026-07-20 such a step is no longer a silent pass — `CheckMemoryAccesses` " +
                          "returns `MemoryTraceCompare.Missing` and `SyncStepCpu` FAILS the case " +
                          "(`Emulated.Debugger\\UnitTestHelperND100.cs`), so an ABSENT count above zero means " +
                          "those cases are counted as divergences, not as passes.");
            md.AppendLine();
            md.AppendLine("| Class | Cases |");
            md.AppendLine("|---|---:|");
            md.AppendLine($"| MemoryReference | {mr} |");
            md.AppendLine($"| ConditionalJump | {cj} |");
            md.AppendLine($"| Byte (LBYT/SBYT) | {by} |");
            md.AppendLine($"| ExtendedByte + MOVEW | {eb} |");
            md.AppendLine($"| Decimal | {dec} |");
            md.AppendLine($"| PhysicalMemoryReference | {phys} |");
            md.AppendLine($"| EXR | {exr} |");
            md.AppendLine();
            md.AppendLine("## Per-mnemonic aggregate");
            md.AppendLine();
            md.AppendLine("| Mnemonic | Cases | Passed | Diverged | Illegal |");
            md.AppendLine("|---|---:|---:|---:|---:|");
            for (int i = 0; i < _aggs.Count; i++)
            {
                Agg a = _aggs[i];
                md.AppendLine($"| {a.Mnemonic} | {a.Cases} | {a.Passed} | {a.Diverged} | {a.Illegal} |");
            }
            md.AppendLine();
            md.AppendLine("## HARNESS GAP — the oracle returned NO memory trace in this run");
            md.AppendLine();
            md.AppendLine("Measured, not assumed: across **every** step of the original 2319-case run the oracle's " +
                          "`MemAccesses` came back null/empty (counter above). At that time `CheckMemoryAccesses` treated " +
                          "that as \"trace not requested\" and returned **true**, so in that run:");
            md.AppendLine();
            md.AppendLine("- every comparison was **registers-only** — the divergences below are real register differences;");
            md.AppendLine("- the §2.4 memory-trace anomaly checking (SBYT RMW, MIN write-back, LDD two reads, `,B`-indirect " +
                          "pointer read) was **inert** — the generator seeds and exercises those paths, and the local traces " +
                          "printed below show they happen on the RetroCore side, but they were **not** cross-checked against " +
                          "the microcode.");
            md.AppendLine();
            md.AppendLine("**FIXED 2026-07-20 (the silent pass, not the oracle):** a requested-but-absent trace is now " +
                          "`MemoryTraceCompare.Missing` and FAILS the case, and the headline at the top of this report " +
                          "states how many cases actually had their trace compared. A registers-only run can therefore no " +
                          "longer masquerade as a full comparison. The ORACLE-side cause below is still open.");
            md.AppendLine();
            md.AppendLine("Note that in protobuf an empty repeated field is indistinguishable from an absent one, so this is " +
                          "either \"tracing did not arm\" or \"the oracle recorded zero accesses\". The oracle *does* implement " +
                          "the feature (`ND110DebuggerServer\\DebuggerService.cs:70-108`, recording at " +
                          "`ND110CPU\\Memory.cs:210` / `:250`), and both contract copies declare the fields at matching orders, " +
                          "so the likely suspects are the client/server `protobuf-net.Grpc` version skew (1.2.2 vs 1.1.1) or the " +
                          "trace flag not arming. **This must be resolved before the memory-trace half of Phase 2 can be " +
                          "trusted.** (The oracle used here was built and launched from " +
                          "`E:\\Dev\\Repos\\Ronny\\ND110Compile\\ND110Debugger\\ND110DebuggerServer` because nothing was " +
                          "listening on port 9000 when the run started.)");
            md.AppendLine();
            md.AppendLine("### The oracle INSTANCE differs from the one increment 1 used");
            md.AppendLine();
            md.AppendLine("Re-running the increment-1 register-only suite unchanged against this same oracle gives " +
                          "**5475 cases / 934 divergences**, where the committed increment-1 report records " +
                          "**5475 cases / 624 divergences**. Identical generator, identical case count, different result — " +
                          "so the oracle process answering on port 9000 here is NOT configured the same as the one increment 1 " +
                          "was validated against. Increment 1's committed report was therefore left untouched rather than " +
                          "overwritten with these numbers, and **divergence counts must be compared only within a single " +
                          "oracle instance**. Pinning the oracle build/configuration is a prerequisite for using these reports " +
                          "as a regression backbone.");
            md.AppendLine();
            md.AppendLine("## Triage / classification");
            md.AppendLine();
            md.AppendLine("### Generator artefacts: NONE found");
            md.AppendLine();
            md.AppendLine("The positive control for the memory preparation is that **every opcode whose operand address the " +
                          "generator had to compute passed 100% of its cases across all eight addressing modes**: " +
                          "`STZ STA STT STX STD LDD STF LDF MIN LDA LDT LDX AND ORA JMP` (84/84 each), plus `LBYT`/`SBYT`, " +
                          "`MOVEW`, all seven `LDATX..STDTX` physical variants, `ADDD`/`SUBD`, `UPACK`, `SHDE` and `EXR`. " +
                          "That includes the two-word (`LDD`/`STD`) and three-word (`LDF`/`STF`) operands and both `,I` " +
                          "indirect pointer forms. If the generator were seeding wrong addresses these would fail first and " +
                          "loudest — they do not, so the divergences below are not memory-prep artefacts.");
            md.AppendLine();
            md.AppendLine("### Likely ORACLE-capability gaps — confirm before treating as RetroCore bugs (420 cases, 76%)");
            md.AppendLine();
            md.AppendLine("| Mnemonics | Cases | Observation |");
            md.AppendLine("|---|---:|---|");
            md.AppendLine("| `MPY` | 84 | The oracle returns `A = 0` for **every** operand pair while `P` still advances by 1. RetroCore computes the correct product (e.g. `A=0x1234`, operand `0xFFFF` -> `0xEDCC`). |");
            md.AppendLine("| `FAD` `FSB` `FMU` `FDV` | 336 | 100% divergence, whole floating group. |");
            md.AppendLine();
            md.AppendLine("A uniform \"result register comes back zero regardless of input\" is the signature of the OPTIONAL " +
                          "multiply / floating-point hardware being absent from this RASK microcode configuration, not of an " +
                          "arithmetic bug. **Do not chase these as CPU bugs until the oracle's MPY/FPP option is confirmed " +
                          "present.**");
            md.AppendLine();
            md.AppendLine("### Real-bug CANDIDATES (129 cases) — narrow, deterministic, worth triage");
            md.AppendLine();
            md.AppendLine("| Mnemonics | Cases | Divergence | Pattern |");
            md.AppendLine("|---|---:|---|---|");
            md.AppendLine("| `ADD` `SUB` | 42 | `STS` bit 4 (**Q**, dynamic overflow) — RetroCore sets it, oracle does not | ONLY register profile 1 (`A=0x8000`) with operand `0xFFFF`, i.e. the signed-overflow edge. Independent of addressing mode. |");
            md.AppendLine("| `JAP` `JAF` `JPC` (12 each), `JAN` `JAZ` `JNC` `JXZ` `JXN` (6 each) | 66 | `STS` bit 6 (**C**, carry) — RetroCore sets it, oracle does not | Tied to specific tested register values (the `A == 0` cases for `JAP`/`JAF`/`JPC`). Note RetroCore's `JAZ` explicitly assigns `STS.C = (A == 0)` (`Instructions.SequencingInstructions.cs:114`); whether that carry side effect belongs on the whole `CJP` family is the question to answer. |");
            md.AppendLine("| `JPL` | 12 | `L` — RetroCore sets `L = P+1`, the oracle leaves `L` at its seeded value | EXACTLY and only addressing mode 5 (`,B` indexed). All other seven modes pass. A mode-specific link-register difference. |");
            md.AppendLine("| `BFILL` `MOVB` `MOVBF` | 5 | `D`/`T` bit 15 (the \"next free byte\" parity) | End-state descriptor registers after the block move; the byte data written matches. |");
            md.AppendLine("| `COMD` | 1 | `A` (comparison result) | Single vector. |");
            md.AppendLine("| `PACK` | 3 | `P` (skip vs no-skip return) and `D` | All three vectors; RetroCore takes the skip return, the oracle does not. |");
            md.AppendLine();
            md.AppendLine("None of these are fixed in this increment — this is a report-only pass, as planned.");
            md.AppendLine();
            md.AppendLine("## Divergences (the SIGNAL — triage list, NOT fixed in this increment)");
            md.AppendLine();
            if (_divergences.Count == 0)
            {
                md.AppendLine("_None. Every memory-touching case matched the microcode oracle on registers and memory trace._");
            }
            else
            {
                md.AppendLine("Each line: `mnemonic opcode (uEntry) <operand context> REG{differing regs L!=R} MEM{full local vs remote trace}`. " +
                              "The operand context carries the addressing mode, displacement, resolved effective address and seeded " +
                              "data, so a wrong-address divergence can be told apart from a wrong-value one at a glance.");
                md.AppendLine();
                for (int i = 0; i < _divergences.Count; i++)
                    md.AppendLine(_divergences[i]);
            }
            return md.ToString();
        }

        // ---- Report output --------------------------------------------------------------------

        private string BuildMarkdownReport()
        {
            StringBuilder md = new StringBuilder();
            md.AppendLine("# ND-100/110 opcode->microcode generator report — increment 1");
            md.AppendLine();
            md.AppendLine($"**Date:** 2026-07-19  ");
            md.AppendLine("**Oracle:** real ND-110 RASK microcode on `localhost:9000`  ");
            md.AppendLine("**Scope:** REGISTER-ONLY classes needing no memory prep — ROP (RAD=1 family), " +
                          "ROP-Binary (SWAP/RAND/REXO/RORA), ROP-Ext (RMPY/RDIV/MIX3), and Shift (SHT/SHD/SHA/SAD).  ");
            md.AppendLine("**Generator:** `Emulated.Tests\\ND110\\MicrocodeGenerator\\OpcodeMicrocodeGenerator.cs`  ");
            md.AppendLine();
            md.AppendLine("Each case seeds identical register state on BOTH RetroCore and the microcode oracle, " +
                          "single-steps both, and compares registers + the memory-access subsequence " +
                          "(local trace must be an ordered subsequence of the oracle trace). Validity is gated by " +
                          "the microcode-entry formula `(opcode>>6)+0xC00` and RetroCore's decoder.");
            md.AppendLine();
            // HEADLINE, above the totals: whether the memory half of the comparison ran at all. Buried
            // further down it was missed once already (a 2319-case registers-only run read as clean).
            md.AppendLine($"> {TraceHealthHeadline()}");
            md.AppendLine();
            md.AppendLine($"## Totals");
            md.AppendLine();
            md.AppendLine($"- Cases exercised: **{_totalCases}**");
            md.AppendLine($"- Passed: **{_totalPass}**");
            md.AppendLine($"- Diverged: **{_totalDiverge}**");
            md.AppendLine($"- Illegal (recorded, not diffed): **{_totalIllegal}**");
            md.AppendLine($"- Cases whose MEMORY TRACE was actually compared: **{_remoteTracePresent}**; " +
                          $"registers-only (no oracle trace): **{_remoteTraceNull}**");
            md.AppendLine();
            md.AppendLine("## Per-mnemonic aggregate");
            md.AppendLine();
            md.AppendLine("| Mnemonic | Cases | Passed | Diverged | Illegal |");
            md.AppendLine("|---|---:|---:|---:|---:|");
            for (int i = 0; i < _aggs.Count; i++)
            {
                Agg a = _aggs[i];
                md.AppendLine($"| {a.Mnemonic} | {a.Cases} | {a.Passed} | {a.Diverged} | {a.Illegal} |");
            }
            md.AppendLine();
            md.AppendLine("## Divergences (the SIGNAL — triage list, not fixed in this increment)");
            md.AppendLine();
            if (_divergences.Count == 0)
            {
                md.AppendLine("_None. Every register-only case matched the microcode oracle on registers and memory trace._");
            }
            else
            {
                md.AppendLine("Each line: `mnemonic opcode (uEntry) seed sr/dr REG{differing regs L!=R} MEM{trace diff}`.");
                md.AppendLine();
                for (int i = 0; i < _divergences.Count; i++)
                    md.AppendLine(_divergences[i]);
            }
            md.AppendLine();
            md.AppendLine("## Notes / known signals");
            md.AppendLine();
            md.AppendLine("- RDIV carry and `,B`-indirect double-read were already fixed (Phase 1); `LRB_0` is a " +
                          "pre-existing TEST bug — none of those are register-only-class regressions here.");
            md.AppendLine("- The microcode dispatch map is not exposed over the oracle's gRPC surface, so the " +
                          "validity gate uses RetroCore's decoder as the local proxy for the `(opcode>>6)+0xC00` " +
                          "routing, plus an empirical oracle-trap check for any unrecognised opcode.");
            md.AppendLine("- DEFERRED to the next increment: MemoryReference / ConditionalJump / Byte / Decimal / " +
                          "PhysicalMemoryReference classes (need operand-memory preparation), and EXR.");
            return md.ToString();
        }

        private static string WriteReport(string markdown, string fileName)
        {
            // Walk up from the test binary to the repo root (the folder that contains DOCS\).
            string dir = AppContext.BaseDirectory;
            string? docs = null;
            for (int i = 0; i < 12 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "DOCS");
                if (Directory.Exists(candidate)) { docs = candidate; break; }
                dir = Path.GetDirectoryName(dir);
            }
            if (docs == null)
            {
                // Fall back to the current directory so the run still produces the artifact.
                docs = Path.Combine(Directory.GetCurrentDirectory(), "DOCS");
                Directory.CreateDirectory(docs);
            }
            string path = Path.Combine(docs, fileName);
            File.WriteAllText(path, markdown);
            return path;
        }
    }
}
#endif
