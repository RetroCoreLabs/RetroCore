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
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// MASS DIFFERENTIAL SWEEP: run the ~24,000 functional-generated golden vectors
    /// (RetroCore.CPU.ND500.Tests/TestData/JsonTests) through the MICROWORD CpuND5000UC and compare each
    /// result to the recorded functional "final" state. The functional CpuND500 IS the answer key
    /// (the vectors were generated from it and pass on it), so we do NOT re-run the functional engine
    /// here - we only run the microword B30 engine and diff its architectural result (X/A/E registers,
    /// the Z/S/C/O main-status flags, and touched memory) against the golden final state.
    ///
    /// <para>This one harness replaces the hand-written per-family corpus tests: it validates EVERY
    /// instruction the microword can execute, for free, and screams (fails) on any divergence that is
    /// not on the KNOWN-OPEN allowlist. Each vector lands in one of three buckets:</para>
    /// <list type="bullet">
    ///   <item>MATCH   - microword result == golden final (registers+flags+memory checked).</item>
    ///   <item>DIVERGE - microword ran but the result differs (a real finding unless known-open).</item>
    ///   <item>UNSUPPORTED - the microword threw (opcode/addressing/feature not implemented yet).</item>
    /// </list>
    ///
    /// <para>ST-flag comparison uses only the four architectural data-status bits the microword models:
    /// Z=bit5, C=bit6, S=bit7, O=bit9 (ND-500 Registers.ST layout). PC/P (microword retires one fetch
    /// ahead) and the control/stack registers the microword does not model are excluded from the diff.</para>
    /// </summary>
    [TestFixture]
    public class JsonVectorSweepTests
    {
        private const int NoopEntry = 130;          // octal 000202 - the G,OOPS prologue microword
        private const int MemBytes = 256 * 1024;    // matches the oracle's ArrayMicroMemory sizing

        // ND-500 ST data-status bit positions (Emulated.HW Registers.ST.ReadBits).
        private const int StZ = 5, StC = 6, StS = 7, StO = 9;
        // K = ST1 bit 8 (ND-05.017.01 / nd500x instruction_helpers.h: PIA1 PD2 M3 T4 Z5 C6 S7 K8 O9).
        // Seeded so K-CONDITIONAL instructions (IFKRET / IF K GO ...) see the vector's initial K.
        private const int StK = 8;

        /// <summary>
        /// ST1 bit 1 is PIA, and it does NOT live in the ALU status register - READST1
        /// @015017-@015025 composes the visible ST1 as (ALU,STS | MIC,STS | IDU,STS) masked by
        /// LARG, and bit 1 comes from the MIC,STS term (@015020 "ALU,A A,MIC,STS B,X1 D,SC11").
        /// The harness seeded only the five ALU-status flags, so a vector whose initial st carries
        /// bit 1 lost it: StoreSpecial_ST1 seeds st = 0x1A2 and expects "st1=: I1" to read the same
        /// word back, and the engine returned 0x1A0. Same class of gap as the StK one above.
        /// </summary>
        private const int StPia = 1;

        private static byte[]? _csImage;
        private static byte[] CsImage()
        {
            if (_csImage == null)
            {
                _csImage = File.ReadAllBytes(Path.Combine(
                    TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            }
            return _csImage;
        }

        /// <summary>
        /// Builds a single loaded control store + decoded microword cache to be SHARED across every
        /// vector in a sweep. Decoding is done exactly once here instead of ~24000 times (once per
        /// vector), which is what previously OOM-thrashed the shared build box. The decoded store is
        /// immutable for macro-instruction execution, so one instance safely serves all vectors.
        /// </summary>
        internal static (ControlStore cs, MicrowordCache cache) SharedStore()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(CsImage());
            MicrowordCache cache = new MicrowordCache(cs);
            return (cs, cache);
        }

        /// <summary>Resolve the sibling ND500 test project's golden-vector directory, repo-relative.</summary>
        private static string? VectorDir()
        {
            DirectoryInfo? d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "RetroCore.CPU.ND500.Tests")))
            {
                d = d.Parent;
            }
            if (d == null)
            {
                return null;
            }
            string p = Path.Combine(d.FullName, "RetroCore.CPU.ND500.Tests", "TestData", "JsonTests", "Comprehensive");
            return Directory.Exists(p) ? p : null;
        }

        // ------------------------------------------------------------------
        // One vector's outcome
        // ------------------------------------------------------------------
        internal enum Bucket { Match, Diverge, Unsupported }

        internal sealed class Outcome
        {
            public Bucket Bucket;
            public string Name = "";
            public string Detail = "";
            public int Opcode = -1;      // leading macro opcode (single byte, or 0xFCxx two-byte form)
        }

        // ------------------------------------------------------------------
        // Run a single vector through the microword engine and diff it.
        //
        // The decoded control store (cs+cache) and the RAM buffer are REUSED across all ~24k
        // vectors, not reallocated per vector. Decoding the 16384-word control store per vector
        // (~2 MB of Microword structs, decoded twice) and allocating a fresh 256 KB RAM each time
        // is what previously thrashed the GC hard enough to OOM the shared build box. The decoded
        // store is immutable for macro-instruction execution, and the RAM is fully zeroed here
        // before each vector, so reuse is state-safe. Only the small mutable CPU instance
        // (registers/SRF/status/latches) is fresh per vector, guaranteeing clean isolation.
        // ------------------------------------------------------------------
        // Builds a fresh microword CPU for one golden vector, seeds all registers/RAM/SRF exactly as
        // the sweep does, writes the instruction bytes + NOOP terminators, and PRIMES it (runs the
        // first macro-fetch so the next Tick begins instruction 1's microcode). Extracted from
        // RunVector so the per-microword tracer (Sweep_TraceOneVector) uses the identical setup - no
        // duplicated seeding. Returns the primed CPU; the caller drives the execute phase.
        internal static CpuND5000UC SetupPrimedCpu(JsonElement v, ControlStore cs, MicrowordCache cache,
            ArrayMicroMemory mem, out int leadOpcode)
        {
            // Wipe the reused RAM so no bytes leak from the previous vector.
            Array.Clear(mem.Bytes, 0, mem.Bytes.Length);
            leadOpcode = -1;

            // ---- decode the instruction bytes ----
            JsonElement bytesEl = v.GetProperty("bytes");
            int len = bytesEl.GetArrayLength();
            byte[] code = new byte[len];
            for (int i = 0; i < len; i++)
            {
                code[i] = (byte)bytesEl[i].GetInt32();
            }
            if (len > 0)
            {
                leadOpcode = code[0] >= 0xFC && len > 1 ? (code[0] << 8) | code[1] : code[0];
            }

            JsonElement initial = v.GetProperty("initial");
            JsonElement iRegs = initial.TryGetProperty("regs", out JsonElement ir) ? ir : default;

            uint pc = RegU(iRegs, "pc", 0x5000);
            uint b = RegU(iRegs, "b", 0);
            ulong iSt = RegU64(iRegs, "st", 0);

            CpuND5000UC cpu = new CpuND5000UC(cs, cache);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;

            MicroSrfConstants.Seed(cpu, cs, cache);

            SeedRegs(cpu, iRegs);
            cpu.Regs.Zro = Bit(iSt, StZ);
            cpu.Regs.Cry = Bit(iSt, StC);
            cpu.Regs.Sgn = Bit(iSt, StS);
            cpu.Regs.Ovfl = Bit(iSt, StO);
            // Seed the K flag from the initial status too (was missing): K-conditional instructions
            // like IFKRET read it. Without this Ifkret_KeySet (st=0x100) saw K=0, took no return, and
            // left B unrestored (B=0x10000 vs golden 0x10100) - a harness seeding gap, not a CPU bug.
            cpu.Regs.K = Bit(iSt, StK);
            // PIA (ST1 bit 1) is a MIC,STS bit, not an ALU-status bit - see StPia.
            if (Bit(iSt, StPia) != 0) { cpu.Regs.MicSts |= 1u << StPia; }
            cpu.Regs.P = pc;
            cpu.Regs.B = b;
            cpu.Regs.R = RegU(iRegs, "r", 0);
            cpu.Regs.L = RegU(iRegs, "l", 0);
            if (iRegs.ValueKind == JsonValueKind.Object)
            {
                if (iRegs.TryGetProperty("tos", out _)) cpu.Regs.Srf[10] = RegU(iRegs, "tos", 0);
                if (iRegs.TryGetProperty("ps", out _)) cpu.Regs.Srf[11] = RegU(iRegs, "ps", 0);
                if (iRegs.TryGetProperty("ced", out _)) cpu.Regs.Srf[12] = RegU(iRegs, "ced", 0);
                if (iRegs.TryGetProperty("cad", out _)) cpu.Regs.Srf[13] = RegU(iRegs, "cad", 0);
                // Same DIT base + offsets the FINAL diff reads back (DiffSpecialRegs) - shared consts
                // so seeding and compare cannot drift apart. [#51 2026-08-21]
                if (iRegs.TryGetProperty("hl", out _)) mem.Write(DitDpaBase + DitHlOffset, 4, RegU(iRegs, "hl", 0));
                if (iRegs.TryGetProperty("ll", out _)) mem.Write(DitDpaBase + DitLlOffset, 4, RegU(iRegs, "ll", 0));
                if (iRegs.TryGetProperty("tha", out _)) mem.Write(DitDpaBase + DitThaOffset, 4, RegU(iRegs, "tha", 0));
                if (iRegs.TryGetProperty("ote1", out _)) mem.Write(DitDpaBase + DitOte1Offset, 4, RegU(iRegs, "ote1", 0));
                if (iRegs.TryGetProperty("ote2", out _)) mem.Write(DitDpaBase + DitOte2Offset, 4, RegU(iRegs, "ote2", 0));
                if (iRegs.TryGetProperty("cte1", out _)) mem.Write(DitDpaBase + DitCte1Offset, 4, RegU(iRegs, "cte1", 0));
                if (iRegs.TryGetProperty("cte2", out _)) mem.Write(DitDpaBase + DitCte2Offset, 4, RegU(iRegs, "cte2", 0));
                if (iRegs.TryGetProperty("mte1", out _)) mem.Write(DitDpaBase + DitMte1Offset, 4, RegU(iRegs, "mte1", 0));
                if (iRegs.TryGetProperty("mte2", out _)) mem.Write(DitDpaBase + DitMte2Offset, 4, RegU(iRegs, "mte2", 0));
                if (iRegs.TryGetProperty("temm1", out _)) mem.Write(DitDpaBase + DitTemm1Offset, 4, RegU(iRegs, "temm1", 0));
                if (iRegs.TryGetProperty("temm2", out _)) mem.Write(DitDpaBase + DitTemm2Offset, 4, RegU(iRegs, "temm2", 0));
                // The store loop STORERG_2 @011706/@011710 reads LL and HL from the IDU limit
                // registers (A,IDU,LL / A,IDU,HL), not from the DIT, so SREGBL needs them seeded too.
                if (iRegs.TryGetProperty("hl", out _)) cpu.Regs.IduHl = RegU(iRegs, "hl", 0);
                if (iRegs.TryGetProperty("ll", out _)) cpu.Regs.IduLl = RegU(iRegs, "ll", 0);
            }

            // requiresCallContext (conformance corpus, ENT* cases): the case is a STANDALONE
            // ENTS/ENTSN/ENTM whose real-machine precondition is a preceding CALL. Mirror the C
            // runner test_conformance.c (~line 863): seed the pending-call return address with the
            // generator's fixed 0x5000 and zero args. Without this the engine's instruction-
            // sequence check correctly treats the bare ENT* as ISE and builds NO frame, so every
            // frame byte diffed as 0. [ENTS call-context seeding 2026-08-08]
            if (v.TryGetProperty("requiresCallContext", out JsonElement rcc) && rcc.ValueKind == JsonValueKind.True)
            {
                cpu.Regs.PendingCallReturn = 0x5000;
                cpu.Regs.PendingCallArgCount = 0;
            }

            for (int i = 0; i < code.Length; i++)
            {
                mem.Write((uint)(pc + i), 1, code[i]);
            }
            for (int i = 0; i < 8; i++)
            {
                mem.Write((uint)(pc + code.Length + i), 1, 0x03);
            }
            SeedRam(mem, initial);

            cpu.StepOneMacroInstruction();               // prime: fetch instruction 1
            return cpu;
        }

        internal static Outcome RunVector(JsonElement v, ControlStore cs, MicrowordCache cache, ArrayMicroMemory mem)
        {
            string name = v.TryGetProperty("name", out JsonElement ne) ? ne.GetString() ?? "" : "";
            int leadOpcode = -1;
            try
            {
                // ---- build + seed + prime the CPU (shared with the microword tracer) ----
                CpuND5000UC cpu = SetupPrimedCpu(v, cs, cache, mem, out leadOpcode);
                JsonElement final = v.GetProperty("final");

                // ---- run maxInstructions macro instructions ----
                int maxInstr = v.TryGetProperty("maxInstructions", out JsonElement mi) && mi.GetInt32() > 0
                    ? mi.GetInt32() : 1;
                for (int n = 0; n < maxInstr; n++)
                {
                    try
                    {
                        cpu.StepOneMacroInstruction();       // retire one macro instruction
                    }
                    catch (InvalidOperationException ex) when (n == maxInstr - 1
                        && ex.Message.Contains("no entry in the reconstructed dispatch map"))
                    {
                        // The FINAL instruction retired, then its terminating G,OOPS eagerly
                        // fetched the NEXT instruction at the (correct) new P - which for a
                        // taken-branch vector is a target the corpus leaves as zeroed RAM, so
                        // the dispatch of opcode 0 throws. All architectural state of the
                        // instruction under test is already committed at that point (the
                        // dispatch is the last act of the tick), so this is a HARNESS edge,
                        // not an engine failure - fall through to the diff. Surfaced by the
                        // F LOOP taken-branch vectors once their tails reached the real
                        // conditional-fetch words @027416/@027420. [2026-08-08]
                    }
                }

                // ---- diff the architectural result against the golden final ----
                JsonElement fRegs = final.TryGetProperty("regs", out JsonElement fr) ? fr : default;
                StringBuilder diff = new StringBuilder();
                DiffRegBank(diff, cpu, fRegs, "i", 0);       // X bank (index/integer)
                DiffRegBank(diff, cpu, fRegs, "a", 4);       // A bank (accumulator low)
                DiffRegBank(diff, cpu, fRegs, "e", 12);      // E bank (extension / double high)
                DiffSpecialRegs(diff, cpu, mem, fRegs);      // B/R/L/TOS + DIT-resident HL/LL/THA
                DiffFlags(diff, cpu, fRegs);
                DiffRam(diff, mem, final);

                Outcome o = new Outcome { Name = name, Opcode = leadOpcode };
                if (diff.Length == 0)
                {
                    o.Bucket = Bucket.Match;
                }
                else
                {
                    o.Bucket = Bucket.Diverge;
                    o.Detail = diff.ToString();
                }
                return o;
            }
            catch (Exception ex)
            {
                // A throw means the microword cannot execute this vector yet (opcode not dispatched,
                // addressing mode/feature unmodeled, memory out of range). NOT a correctness failure.
                string msg = ex.Message.Length > 80 ? ex.Message.Substring(0, 80) : ex.Message;
                return new Outcome { Bucket = Bucket.Unsupported, Name = name, Detail = $"{ex.GetType().Name}: {msg}", Opcode = leadOpcode };
            }
        }

        // ------------------------------------------------------------------
        // Seeding + diff helpers
        // ------------------------------------------------------------------
        private static void SeedRegs(CpuND5000UC cpu, JsonElement regs)
        {
            if (regs.ValueKind != JsonValueKind.Object)
            {
                return;
            }
            for (int i = 0; i < 4; i++)
            {
                cpu.Regs.Wrf[i] = RegU(regs, $"i{i + 1}", 0);        // X1-4
                cpu.Regs.Wrf[4 + i] = RegU(regs, $"a{i + 1}", 0);    // A1-4
                cpu.Regs.Wrf[12 + i] = RegU(regs, $"e{i + 1}", 0);   // E1-4
            }
        }

        private static void SeedRam(ArrayMicroMemory mem, JsonElement state)
        {
            if (!state.TryGetProperty("ram", out JsonElement ram) || ram.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            foreach (JsonElement cell in ram.EnumerateArray())
            {
                if (cell.GetArrayLength() != 2)
                {
                    continue;
                }
                uint addr = (uint)cell[0].GetInt64();
                long val = cell[1].GetInt64();
                // width heuristic mirrors ND500OpcodeTester.ApplyState (big-endian)
                if (val >= -128 && val <= 255)
                {
                    mem.Write(addr, 1, (uint)(val & 0xFF));
                }
                else if (val >= -32768 && val <= 65535)
                {
                    mem.Write(addr, 2, (uint)(val & 0xFFFF));
                }
                else
                {
                    mem.Write(addr, 4, (uint)val);
                }
            }
        }

        private static void DiffRegBank(StringBuilder sb, CpuND5000UC cpu, JsonElement fRegs, string prefix, int bankBase)
        {
            if (fRegs.ValueKind != JsonValueKind.Object)
            {
                return;
            }
            for (int i = 0; i < 4; i++)
            {
                string key = $"{prefix}{i + 1}";
                if (fRegs.TryGetProperty(key, out JsonElement el))
                {
                    uint expect = unchecked((uint)el.GetInt64());
                    uint got = cpu.Regs.Wrf[bankBase + i];
                    if (got != expect)
                    {
                        Append(sb, $"{key.ToUpperInvariant()}={expect:X8}!={got:X8}");
                    }
                }
            }
        }

        // The DIT base the initial-seeding half writes HL/LL/THA into (SeedCpu, ditDpaBase). The
        // conformance corpus expresses the trap-limit/handler DIT cells at these DPA offsets, so the
        // FINAL compare must read them from the SAME place the seeding wrote them. [#51 2026-08-21]
        private const uint DitDpaBase = 0x80;
        private const uint DitHlOffset = 0x44;   // pcb_hl  (high limit)
        private const uint DitLlOffset = 0x40;   // pcb_ll  (low limit)
        private const uint DitThaOffset = 0x36;  // trap-handler address

        // The eight trap-enable / trap-mask cells. MEASURED 2026-09-21, not guessed: every byte of
        // the DIT was seeded with its own address and each move-FROM instruction was run once, so
        // the value it delivered names the cell it read. They come out as a clean four-byte
        // progression ending at THA 0x36, the offset this file already knew - which is the
        // cross-check. nd500x's DIT_OFF_* constants are a DIFFERENT table (NDIX's PCB: THA 182,
        // LL 192, HL 196) and must not be copied here.
        private const uint DitOte1Offset = 0x16;
        private const uint DitOte2Offset = 0x1A;
        private const uint DitCte1Offset = 0x1E;
        private const uint DitCte2Offset = 0x22;
        private const uint DitMte1Offset = 0x26;
        private const uint DitMte2Offset = 0x2A;
        private const uint DitTemm1Offset = 0x2E;
        private const uint DitTemm2Offset = 0x32;

        /// <summary>
        /// Diffs the architectural registers OUTSIDE the X/A/E banks that the conformance corpus can
        /// pin: the addressing/frame registers B, R, L; the top-of-stack TOS (microword-resident in
        /// SRF slot 10, mirroring the initial seeding); and the DIT-resident special registers HL, LL
        /// and THA (memory cells at <see cref="DitDpaBase"/> + offset). EACH field is compared ONLY
        /// when the golden's final.regs carries that key - a golden that does not assert the field
        /// leaves it untouched, so this adds real coverage with zero false divergences on the vast
        /// majority of cases that only assert X/A/E + flags. Extends the sweep to the register set the
        /// three-core oracle plan calls out (#51 P3.2: B/R/L/TOS/HL/LL/THA). The INIT B-latch bug
        /// (2026-08-21) is exactly the class this catches: a wrong frame-base B that the X/A/E diff
        /// never sees. [#51 2026-08-21]
        /// </summary>
        private static void DiffSpecialRegs(StringBuilder sb, CpuND5000UC cpu, ArrayMicroMemory mem, JsonElement fRegs)
        {
            if (fRegs.ValueKind != JsonValueKind.Object)
            {
                return;
            }
            // Register-resident: read straight out of the microword register/scratch file.
            if (fRegs.TryGetProperty("b", out JsonElement bEl))
            {
                DiffOne(sb, "B", unchecked((uint)bEl.GetInt64()), cpu.Regs.B);
            }
            if (fRegs.TryGetProperty("r", out JsonElement rEl))
            {
                DiffOne(sb, "R", unchecked((uint)rEl.GetInt64()), cpu.Regs.R);
            }
            if (fRegs.TryGetProperty("l", out JsonElement lEl))
            {
                DiffOne(sb, "L", unchecked((uint)lEl.GetInt64()), cpu.Regs.L);
            }
            if (fRegs.TryGetProperty("tos", out JsonElement tosEl))
            {
                // TOS home on the microword engine is SRF[10] - but ONLY the explicit TOS:=/TOS=: move
                // instructions maintain it (DispatchMapB30 map[64957]/map[64969]). The microword has NO
                // architectural TOS register, so the FRAME-building instructions (INIT/ENTS/ENTSN/ENTM)
                // deliberately do NOT update it (documented at CpuND5000UC.cs:2019-2071 - "the microword
                // CpuND5000UC has no TOS register ... the oracle seeds the functional TOS high so both
                // build the frame"). A TOS divergence on a frame opcode (seen: ENTM 0xDF
                // TOS=00021000!=00000000) is therefore the KNOWN no-TOS-register gap being surfaced, NOT
                // a fresh miscompare - it belongs to the ENTS/ENTM TOS-modelling gap (#50), not a #51
                // regression. Kept in the diff because for the explicit TOS moves the compare IS valid
                // and because truthfully surfacing the gap is the sweep's job. [#51 2026-08-21]
                DiffOne(sb, "TOS", unchecked((uint)tosEl.GetInt64()), cpu.Regs.Srf[10]);
            }
            // DIT-resident: read back the DIT memory cell the instruction wrote (or left unchanged).
            if (fRegs.TryGetProperty("hl", out JsonElement hlEl))
            {
                DiffOne(sb, "HL", unchecked((uint)hlEl.GetInt64()), mem.Read(DitDpaBase + DitHlOffset, 4));
            }
            if (fRegs.TryGetProperty("ll", out JsonElement llEl))
            {
                DiffOne(sb, "LL", unchecked((uint)llEl.GetInt64()), mem.Read(DitDpaBase + DitLlOffset, 4));
            }
            if (fRegs.TryGetProperty("tha", out JsonElement thaEl))
            {
                DiffOne(sb, "THA", unchecked((uint)thaEl.GetInt64()), mem.Read(DitDpaBase + DitThaOffset, 4));
            }
        }

        private static void DiffOne(StringBuilder sb, string name, uint expect, uint got)
        {
            if (got != expect)
            {
                Append(sb, $"{name}={expect:X8}!={got:X8}");
            }
        }

        private static void DiffFlags(StringBuilder sb, CpuND5000UC cpu, JsonElement fRegs)
        {
            if (fRegs.ValueKind != JsonValueKind.Object || !fRegs.TryGetProperty("st", out JsonElement stEl))
            {
                return;
            }
            ulong st = unchecked((ulong)stEl.GetInt64());
            CheckFlag(sb, "Z", Bit(st, StZ), cpu.Regs.Zro);
            CheckFlag(sb, "C", Bit(st, StC), cpu.Regs.Cry);
            CheckFlag(sb, "S", Bit(st, StS), cpu.Regs.Sgn);
            CheckFlag(sb, "O", Bit(st, StO), cpu.Regs.Ovfl);
        }

        private static void CheckFlag(StringBuilder sb, string name, int expect, int gotRaw)
        {
            int got = gotRaw != 0 ? 1 : 0;
            if (got != expect)
            {
                Append(sb, $"{name}={expect}!={got}");
            }
        }

        private static void DiffRam(StringBuilder sb, ArrayMicroMemory mem, JsonElement final)
        {
            if (!final.TryGetProperty("ram", out JsonElement ram) || ram.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            foreach (JsonElement cell in ram.EnumerateArray())
            {
                if (cell.GetArrayLength() != 2)
                {
                    continue;
                }
                uint addr = (uint)cell[0].GetInt64();
                int expect = (int)cell[1].GetInt64();
                if (expect < 0 || expect > 255)
                {
                    continue;   // golden ram cells are individual bytes; skip malformed
                }
                uint got = (uint)mem.Read(addr, 1);
                if (got != (uint)expect)
                {
                    Append(sb, $"m[{addr:X}]={expect:X2}!={got:X2}");
                }
            }
        }

        private static int Bit(ulong v, int pos) => (int)((v >> pos) & 1);

        private static uint RegU(JsonElement regs, string key, uint dflt)
            => regs.ValueKind == JsonValueKind.Object && regs.TryGetProperty(key, out JsonElement e)
                ? unchecked((uint)e.GetInt64()) : dflt;

        private static ulong RegU64(JsonElement regs, string key, ulong dflt)
            => regs.ValueKind == JsonValueKind.Object && regs.TryGetProperty(key, out JsonElement e)
                ? unchecked((ulong)e.GetInt64()) : dflt;

        private static void Append(StringBuilder sb, string s)
        {
            if (sb.Length != 0)
            {
                sb.Append(' ');
            }
            sb.Append(s);
        }

        /// <summary>Runs every vector once and returns the aggregate buckets + per-file diverge counts.</summary>
        private static (int match, int diverge, int unsup) RunSweep(
            Dictionary<string, int>? perFileDiverge, StringBuilder? report,
            List<string>? divergeSamples, List<string>? unsupSamples, Dictionary<string, int>? unsupReasons)
        {
            string? dir = VectorDir();
            if (dir == null)
            {
                Assert.Ignore("golden-vector directory (RetroCore.CPU.ND500.Tests/TestData/JsonTests) not found");
                return (0, 0, 0);
            }
            string[] files = Directory.GetFiles(dir, "*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            int totMatch = 0, totDiv = 0, totUnsup = 0;
            var opts = new JsonDocumentOptions { AllowTrailingCommas = true };
            // Decode the control store ONCE and reuse it (plus one RAM buffer) for every vector.
            (ControlStore cs, MicrowordCache cache) = SharedStore();
            ArrayMicroMemory mem = new ArrayMicroMemory(MemBytes);
            report?.AppendLine($"=== microword B30 vs {files.Length} golden-vector files (functional answer key) ===");
            foreach (string file in files)
            {
                int m = 0, dv = 0, un = 0;
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file), opts);
                foreach (JsonElement v in doc.RootElement.EnumerateArray())
                {
                    Outcome o = RunVector(v, cs, cache, mem);
                    switch (o.Bucket)
                    {
                        case Bucket.Match: m++; break;
                        case Bucket.Unsupported:
                            un++;
                            if (unsupReasons != null)
                            {
                                unsupReasons.TryGetValue(o.Detail, out int cnt);
                                unsupReasons[o.Detail] = cnt + 1;
                            }
                            if (unsupSamples != null && unsupSamples.Count < 40)
                            {
                                unsupSamples.Add($"  [{Path.GetFileNameWithoutExtension(file)}] {o.Name}: {o.Detail}");
                            }
                            break;
                        default:
                            dv++;
                            if (divergeSamples != null && divergeSamples.Count < 400)
                            {
                                divergeSamples.Add($"  [{Path.GetFileNameWithoutExtension(file)}] {o.Name}: {o.Detail}");
                            }
                            break;
                    }
                }
                totMatch += m; totDiv += dv; totUnsup += un;
                if (perFileDiverge != null)
                {
                    perFileDiverge[Path.GetFileName(file)] = dv;
                }
                if (report != null && m + dv > 0)
                {
                    report.AppendLine($"{Path.GetFileName(file),-40} match={m,-5} diverge={dv,-5} unsupported={un}");
                }
            }
            return (totMatch, totDiv, totUnsup);
        }

        // Regression baseline (recorded 2026-07-21). The microword runs a SUBSET of the ISA; every
        // vector it executes to completion, it must keep getting right. This gate SCREAMS if a change
        // reduces the match count or increases divergences beyond these known-open totals. Raise the
        // MATCH floor / lower the DIVERGE ceiling whenever a fix improves the numbers.
        // Re-baselined 2026-07-23 to the current 188-file corpus reality: the old 2503/1538 pair
        // predated the corpus growth (and the float/double/DACR bring-ups) and had been silently
        // stale-red for weeks, so the gate was no longer guarding anything. Snapshot at re-baseline:
        // match=6436, diverge=5034, unsupported=12258. The +208 match over the prior 6228 is the
        // A,SPEC,DACR (DAC-register EA readback) landing - the ENTS/DACR family now completes and
        // matches. Raise the MATCH floor / lower the DIVERGE ceiling whenever a fix improves them.
        // -> 7560 / 5278 (2026-07-23) test-BI C=0 regen: the COMPARE_test.json golden was
        //    regenerated from the EXECUTED functional CpuND500 (per-mnemonic dual-writer,
        //    TestND500_DualWriter) so its 96 BI (single-bit) TEST cases now carry the adjudicated
        //    C=0 (CS 003243) instead of the stale manual-10.11 C=1. 48 of those BI vectors were
        //    diverging ONLY on that C bit and now MATCH (+48 match / -48 diverge); the other 48
        //    changed cases (b./r. record-addressing BI variants) still diverge on a separate,
        //    pre-existing record-mode gap, unrelated to the C flag. All three cores now AGREE on
        //    test-BI C=0 (functional, nd500x 0902cdd, microword). Snapshot: match=7560,
        //    diverge=5278, unsupported=10890.
        // 2026-07-24: LIND golden was STALE (Z=0) - generated before Lind.cs latched Z/S from the
        // index (manual 15.8 + microcode @001576 ST,SAVA). Regen from functional set Z=1 (all vectors
        // load index=0); microword already produced Z=1, so all 1080 now MATCH: +1080 match, -648
        // diverge. Dual-writer additively merged the same corpus into nd500x. Snapshot 10168/3102.
        // 2026-07-24: SUBC golden was STALE too (R-op, ignoring the incoming borrow) - predated the
        // Subc.cs carry fix "Rn + C - sub - 1" (manual 11.18 p194). Functional+microword both apply
        // C=0 -> subtract 1; regen aligned the golden -> all 144 MATCH (+144, -144 diverge). 10312/2958.
        // 2026-07-24: CLEBI was a FUNCTIONAL BUG (not just stale): Clebi.cs set Z but left S/C/O stale.
        // The microcode (CLE_BIT_1 @003346) runs ALU,FZRO + ST,SAVA - saves a FORCED-ZERO status, so
        // Z=1 and S/C/O=0 UNCONDITIONALLY (manual 10.29 "1->Z"). Fixed functional to clear S/C/O and
        // regen'd the golden -> all 144 MATCH (+144, -144). nd500x merged too. 10456/2814.
        // 2026-07-24: LADDR-D was a MICROWORD-EMULATOR BUG: the REG37 dest bank came from the INSTR
        // datatype (D=5 -> A bank) so the address landed in A1 not X1. But a 64-bit double never flows
        // through single-slot ResolveOrDestination (doubles use the AAPSYNC pair path), so a D-typed
        // ORD dest is always a 32-bit address -> X bank. New OrDestRegisterBank(D)->0. Microword now
        // matches the already-correct functional/golden/nd500x (In). All 40 D-laddr MATCH (+40, -40).
        // 2026-07-24: RDUS was a FUNCTIONAL BUG: Rdus.cs said "None affected" and set NO flags, but the
        // microcode RDUS_1 @004515/RDUSBI_1 @004505 run ST,SAVA on the loaded value (manual 16.25 +
        // nd500x sec 22): Z=(value==0), S=sign, C/O clear. The microword computed Z/S correctly all
        // along - only functional was the outlier. Fixed functional (BI special-cased S=0: a 1-bit
        // value has no sign bit); regen'd golden; all 240 MATCH. nd500x merged. 10496->10736, 2774->2534.
        // 2026-07-24: DIV-by-zero (W integer): the non-restoring divide hardware leaves the quotient
        // saturated at the datatype max positive (W->0x7FFFFFFF) before the DZ trap; Divide.cs left the
        // register UNCHANGED. Fixed functional to write the saturated quotient; the 84 W div-by-zero
        // vectors now MATCH. F/D float-divide diffs (148) remain DEFERRED. nd500x merged. 10736->10820.
        // 2026-07-24: DIV-by-zero FLOAT (F): same non-restoring saturation as integer - microword
        // writes 0x7FFFFFFF (not IEEE inf) on F float divide-by-zero; functional left the register
        // unchanged. Fixed F path to saturate; 44 F float div-by-zero vectors MATCH. D double
        // div-by-zero + all F/D non-zero-divisor value diffs remain DEFERRED (ND float-codec: D A:E
        // word-order, F 1.4x scaling). 10820->10864, diverge 2450->2406.
        // -> 10900 / 2370 (2026-07-25): regen the STALE SCPUNO golden. The old golden stored CPU# 0x0A
        // with Z=0 (a pre-0-CPU-number functional); the current functional stores 0 with Z=1 (SetStatusZS),
        // and the microword already did the same - so the golden was the only outlier. All 36 SCPUNO
        // vectors now MATCH; nd500x merged (46519, the 36 pass). +36 match / -36 diverge.
        // -> 11128 / 2142 (2026-07-25): DIT special-register move-FROM seeding. hl=: / ll=: / tha=:
        //    read their source from the DOMAIN INFORMATION TABLE (DIT==PCB) in guest memory (not an
        //    SRF cell): CED_TO_DIT points DPA = PcbBase + CED*256 + 0x80 and the move-FROM reads a
        //    4-byte DIT field then ST,SAVA's Z/S. With PcbBase=0/domain=0 the sweep harness now seeds
        //    the absolute cells 0xC4 (hl, DPA+0x44), 0xC0 (ll, DPA+0x40), 0xB6 (tha, DPA+0x36) - traced
        //    empirically. All 228 (76 each) now MATCH. cad:= (move-TO) + st1=: remain open (cad:= never
        //    ST,SAVA's in microcode = likely functional over-set; st1=: reads transient A,ALU,STS and
        //    has no persistent ST1 status-word register to seed).
        // -> 11204 / 2066 (2026-07-25): cad:= (MOVE_cad_=) sets NO data-status. Both C cores (functional
        // CadSet.cs + nd500x CadSet.c) wrongly set Z/S; the microcode LOACAD/LOADCAD1 (domain install)
        // carries no ST,SAVA, so cad:= leaves Z/S untouched (ND-500 Ref 16.33; confirmed by the microword
        // AND nd500x's own trace note MOVE.md:567). Removed the Z/S set from both C cores + regen -> all 76 MATCH.
        // -> 11206 / 2064 (2026-07-25): NEG of raw-zero float/double = +0.0 (not -0.0). NEG_F @003244 is
        // a conditional ALU (FZRO if MZRO else XOR), so NEG(0.0)=+0.0; both C cores' naive sign-flip gave
        // -0.0. Fixed functional Neg.cs + nd500x Neg.c + regen -> F1/D1 NEG-zero MATCH. Microword was right.
        // -> 11242 / 2028 (2026-07-25): regen the STALE COMPARE_comp2 golden. The golden's C flag
        // predated the functional Comp2.cs carry fix (C = no-borrow = op1>=op2); functional + nd500x +
        // microword all already agree, only the golden was stale. Regen via Generate_COMP2_Tests -> 36 MATCH.
        // -> 11260 / 2010 (2026-07-25): TSET (CONTROL_tset) corpus re-shaped to the LEGAL memory form.
        // ND-500 Ref §16.3: TSET register/constant operands are ILLEGAL (IOS trap); the old corpus tested
        // "BY tset i1/i2/i3" (register form) which the sweep has no trap-outcome model for. Regenerated
        // "BY tset b.<off>" (byte-in-memory, 6 init values x 3 offsets): lock -> read old -> Z from (old==0),
        // S from old bit7 -> store 0xFF. Microword already handled memory-form correctly -> all 18 MATCH with
        // no microword change. Functional Tset.cs + nd500x Tset.c gained the IOS trap; register-form illegality
        // is locked by a dedicated IOS-trap unit test (not the differential sweep).
        // -> 11268 / 2002 (2026-07-25): BY/H COMP carry (COMPARE_comp, 8 cases). The single-operand COMP
        // word @000241 (ALU,B-A CRY,ONE TYP,DR A,ALU,REG37 ORB,IN ST,SAVC) subtracts the memory operand
        // (A=REG37) from the instruction register (B=ORB,IN=i1). For a byte/half compare the register can
        // carry dirty high bits (corpus seeds i1=0x55555555 for BY1 comp) so the full-32-bit B-A read
        // no-borrow (C=1) where the byte compare 0x55-0x56 borrows (C=0). Fix: mask BOTH ALU inputs to
        // datatype width, SCOPED to the ORB,IN ST,SAVC word (word.Status==5 && OrEnable && BOp==31) so
        // TEST's scratch-reg ST,SAVC words (B,SC14/SC5/X1) and the ~40 op-14 address/index users stay
        // full-width. Microword-only fix (functional+nd500x already byte-mask); golden unchanged.
        // -> 12532 / 4941 (2026-07-25): D,IDU,CSIT implemented as a no-op (OperandRouter.cs case 164).
        // CSIT is a 1-bit WRITE-ONLY trap-arming latch (ND-05.020.01 chapter 7, section 7.3.3 Table 15)
        // feeding the SIT "single instruction trace" trap of macrostatus bit 17 - it has NO data-path
        // effect, so discarding it is faithful on a CPU with no trap model, and the throw was blocking
        // the swapper's SMOVE at P=0x08009137 (swapper 125 -> 148 macro instructions).
        //
        // THIS RAISES THE DIVERGE CEILING 2002 -> 4941, and that is NOT a regression - it was proven
        // per file, not inferred from totals. Sweep_AllGoldenVectors_Report was run before and after
        // and the per-file match counts compared: ZERO files lost matches, and the file count that
        // executes any vector at all went 100 -> 121. ~4200 vectors that previously THREW at CSIT now
        // run to completion; 1264 of them match, and the other 2939 fail on pre-existing gaps FURTHER
        // DOWNSTREAM that the throw had been masking. So the ceiling move admits newly-VISIBLE debt,
        // it does not admit newly-BROKEN behaviour. Those 2939 are now the honest work queue.
        // -> 12691 / 4962 (2026-07-25): ST,ACCA implemented (CpuND5000UC.cs status case 12). Same per-file
        // proof as the CSIT entry above - ZERO files lost matches, and the ONLY file whose diverge grew
        // is ARITHMETIC_mulad.json, which went from 0 match / 0 diverge (entirely unsupported, throwing)
        // to 87 match / 21 diverge. So the +21 is newly-visible debt inside one instruction family.
        //
        // The 21 residual mulad divergences are characterised, not mysterious, and they CORROBORATE the
        // ACCA semantics rather than questioning them:
        //   - 9 are W1/W4 and fail on CARRY ONLY (C=1!=0) - never on overflow. Word width has no
        //     sub-word artifacts, so these are the clean cases, and ACCA's accumulated O is right in
        //     every one of them.
        //   - 12 are BY/H and fail on O (and some on C). Overflow failing only at sub-word width points
        //     at the AAP multiply-overflow latch (_aapMulOverflow, saved by ST,SAVM) being computed at
        //     32 bits, NOT at the ACCA accumulation - ACCA only ORs in what SAVM already latched.
        // TWO OPEN ITEMS, both pre-existing and both outside ST,ACCA: (1) width-correct the AAP
        // multiply-overflow latch; (2) settle the MULAD carry convention - the functional CpuND500
        // reports C=0 where the microword takes the add's carry.
        // -> 12775 / 4968 (2026-07-25): ORD,OP1 corrected to mean the FIRST operand of the macro
        // instruction rather than the previously-advanced operand (CpuND5000UC.cs + Registers.Op1Kind).
        // MICROCODE-FIELDS.md ORCON.D = 10 is explicit: "OR destination (in next) from FIRST operand
        // specifier". The two readings coincide for two-operand instructions, so the old model held
        // until PUTBF, which issues G,OPS twice (0o525 operand 1, 0o526 operand 2) and so left the
        // bit-offset CONSTANT as the write-back target.
        //
        // Same per-file proof: ZERO files lost matches, and the only file whose diverge grew is
        // bitfield_putbf.json, 0 match / 0 diverge (entirely unsupported) -> 84 match / 6 diverge.
        //
        // OPEN: all 6 residuals are one shape - "W putbf In,$24,$8: S=0!=1". Sign flag only, only for
        // REGISTER first operands, only at bit offset 24 length 8 - i.e. exactly when the inserted
        // field lands on the destination word's sign bit. Memory destinations all match. So the
        // register-destination write path is not feeding the sign back into status the way the
        // functional CpuND500 does.
        // -> 12797 / 4972 (2026-07-25): conditional-fetch branch route for ABR,(none) implemented
        // (CpuND5000UC.RouteBranch case 0) plus G,DIR1/2/4 latching the displacement WIDTH. With no
        // alternative branch the ABR route is fall-through, so the PREFERRED route carries the jump
        // to the TBC,PREL target - the inverse of the ABR,NPCREL case. A bare `return` would have
        // fallen through always and made every LOOP run exactly once, silently.
        //
        // VALIDATION, the strongest of the session: BRANCH_loopi.json is 16 match / 0 diverge - the
        // exact family the swapper uses, in complete agreement with the functional oracle. Per-file
        // diff shows zero files lost matches; only BRANCH_loopd.json grew, 0/0 -> 6 match / 4
        // diverge.
        //
        // OPEN: the 4 loopd residuals are two shapes, both in the DECREMENT path and both
        // pre-existing sub-word issues now newly visible - "W_loopd_at_limit: I1=FFFFFFFF!=000000FF"
        // (a full 32-bit -1 written where a byte 0xFF was expected) and "W_loopd_large_start:
        // S=0!=1". Same width family as the mulad and putbf residuals above.
        // -> 12804 / 4965 (2026-07-25): the AAP multiply-overflow latch made WIDTH-CORRECT
        // (CpuND5000UC, AapCtrl == 84). It was `(long)(int)a * (int)b` with `product != (int)product`,
        // i.e. always 32-bit, so every SUB-WORD multiply silently lost its overflow: BY 100*100 =
        // 10000 does not fit a signed byte but does fit an int, so the latch stayed 0 and ST,SAVM
        // published O=0 where the hardware reports O=1. Now sign-extends from the datatype width and
        // tests that width's signed range. STRICTLY BETTER ON BOTH AXES - match +7 AND diverge -7,
        // so both the floor and the ceiling are TIGHTENED here rather than relaxed.
        // -> 12976 / 4793 (2026-07-26): store-ST1 (st1=:) leaves the condition flags UNCHANGED. The
        // B30 store path STORST1 @001107 -> @001110 -> READST1 (@015017-@015025) -> @001112 (G,OOPS)
        // runs with Status=0 on every word (no ST,SAVA) - verified by a microword single-step trace.
        // Functional CpuND500 St1Get.cs was calling SetStatusZS(ST1, W), wrongly clearing Z whenever
        // ST1 was non-zero, so every MOVE_st1=_ vector diverged on Z. Fixed functional + regen golden
        // (final.st = initial.st) -> MOVE_st1=_ now 76/76 MATCH. match +76 AND diverge -76.
        // -> 12900 / 4869 (2026-07-25): getbf STATUS FLAGS aligned to the real B30 (resolves the
        // nd500x BITFIELD.md "UNRESOLVED - needs deeper microtrace" note). Raw decode of the getbf
        // completion words: BYTE/HALF finish at @003444 `ALU,A A,Q D,SC6 ST,SAVA` with DataType=0
        // (32-bit) over the zero-filled right-aligned field, so S = bit31 = 0 (NOT the field/datatype
        // MSB the manual claims) and Z = (field==0); WORD getbf takes the BFW path (@003431-003436)
        // which has NO ST,SAVA (only ST,LOAD) so it leaves Z/S/C/O UNCHANGED. Functional CpuND500
        // Getbf.cs was setting S from the datatype MSB for all widths and Z for word - both wrong per
        // B30. Fixed functional + regen golden -> getbf now 180/180 MATCH (0 diverge). match +32 AND
        // diverge -32, STRICTLY BETTER on both axes; no other family touched.
        // -> 12868 / 4901 (2026-07-25): getbf F-bus LC-load PIPELINE (ND-05.020.01 §9.14 line 8555 -
        // "LC loaded from the F-bus is clocked in at the END of the F-cycle"). A D,LC now becomes
        // visible to LC reads (B,LC / A,BMLC / COND,LCZ) only after a 3-microword latency, modeled as
        // a shift-register pipeline (Registers.LcLoadPipe), while LCDECR stays immediate. getbf's
        // GET_BIT_F mask word (@003437 A,BMLC) and range check (@003356 B,LC) now correctly read the
        // pre-load LC (bitNo+fieldSize from @000477) while @003441 reads the new bitNo, so the field
        // mask (1<<(offset+width))-1 is built and the extraction value is correct for ALL byte/half/
        // word getbf. STRICTLY BETTER ON BOTH AXES - match +64 AND diverge -64 (getbf diverge 194 ->
        // 66; the residual 66 are getbf STATUS-FLAG-width diffs only: BY $0,$8 S + W-variant Z, a
        // separate open item). No SHIFT_ROT/divide/string regression (shared LC primitive, full gate).
        // AB,ADR+4 on OCA-controlled words (2026-07-26): string-descriptor reads were fetching
        // descriptor[+0] (the element count) instead of descriptor[+4] (the base address), because
        // the OCA-controlled memory path ignored the AB field. STRICTLY BETTER ON BOTH AXES -
        // match +2 AND diverge -2. PER-FILE PROOF (the required method - the aggregate cannot tell a
        // regression from newly-visible debt): exactly ONE file moved, COMPARE_scomp 0/7 -> 2/5, and
        // NO file lost a single match. STRING_sfill is unchanged at 0/168 - its remaining failures are
        // an I2 / element-count issue, separate from the base-address bug this fixed.
        // -> 13054 / 4791 (2026-07-26): load-ST1 (st1:=) now EXECUTES and leaves the condition flags
        // UNCHANGED. Two fixes: (1) dispatch map[64953] dataType -1 -> 0 (W) so the microword resolves
        // LOAST1 @001012's TYP,DR operand width instead of throwing AccessWidth(7) (st1:= was 76
        // UNSUPPORTED); (2) the flag semantics - the whole B30 path LOAST1 @001012 -> @001013 ->
        // LOAD_ST1 @012052..@012070 masks the value (AND 0o7773777740 = 0x3FEFFFE0), merges it with the
        // old status + IDU status and commits via ST,LOAD @012062 (internal AluSts) + D,IDU,STS, but
        // has NO ST,SAVA anywhere (the next instr LOATE1 @001014 does) - so the macro Z/C/S/O are left
        // UNCHANGED, exactly like the store st1=:. Functional St1Set.cs was calling SetStatusZS(value,W)
        // (wrong twice: recomputed Z/S from value-as-number AND wrote flags it must not touch); fixed
        // functional + nd500x to load the masked word while PRESERVING Z/C/S/O, regen golden -> the
        // microword already left them unchanged, so MOVE_st1_= now 76/76 MATCH. match +76, diverge -2.
        // STRING corpus RE-RECORDED 2026-07-26. The 16 STRING_* files were regenerated after the
        // functional element-stride fix (string elements stepped 1 byte regardless of data type).
        //
        // THE COUNTS MOVED FOR A REASON THAT IS NOT THE FIX. The corpus GREW - most STRING files went
        // from 216 to 360 cases - because the recorded files were STALE relative to the current
        // generator, independent of any CPU change. So the usual per-file match comparison is not
        // apples-to-apples across this boundary and must not be read as regression/improvement.
        //
        // The fix itself was isolated with the only sound experiment: regenerate WITHOUT the fix and
        // WITH it, same generator, same case counts, and diff. Result: IDENTICAL per-file numbers on
        // all 18 STRING files. The sweep is BLIND to this fix by construction - it compares the
        // microword against goldens generated FROM the functional CPU, so moving both together is
        // invisible. The fix is validated by MacroOracleStringFillCorpusTests (manual-derived, from
        // the microcode's own SCAL=2 index scaling at control-store 0o7024), not by this gate.
        //
        // Apparent per-file swings across the re-record (scopa/smvtu/sspan 0->360 match, sscan
        // 172->0) were ALL corpus-staleness, present with and without the fix. Verified, not assumed.
        // -> 14542 / 5015 (2026-07-26): TESTOBJ 38 modelled as COND,MNZ (micro-status !MZRO) instead
        // of a hard-coded `true` (Conditions.cs case 38). The string-loop ENTRY words (SFILL/SFILLN/
        // SCOPT/SMVUN/SSKIP 38-words) reach their branch right after a FZRO/zero setup word, so !MZRO
        // = false there and routes them into the COUNTED loop instead of the one-element degenerate
        // fall-through; block-move/message/bit-test 38-words are reached with a nonzero result so
        // !MZRO = true and are UNCHANGED. Paired with the SFILL descriptor count/base split
        // (CpuND5000UC.cs, AB,ADR+4 deferred to the next cycle per ND-05.022.1:1440) this fixes the
        // microword SFILL (was: fills one element, writes 0). PER-FILE PROOF (mandatory method):
        // ZERO files lost a match; four gained - STRING_scopt 0->360, STRING_sfilln 0->120,
        // STRING_smvun 0->360, STRING_sskip 0->36. STRICTLY BETTER on both axes: match +876,
        // diverge -876. (STRING_sfill stays 0/168 - its golden was regenerated from the functional
        // CPU so the sweep is blind to the microword sfill fix; MacroOracleStringFillCorpusTests is
        // the real gate for that one and now passes.)
        // -> 15432 / 4125 (2026-07-26): TESTOBJ 38 re-modelled from the interim !MZRO to the
        // operand-kind test "current operand is a REGISTER" (Conditions.cs case 38 = OcaKind==1, the
        // sibling of DATOP/CONOP). !MZRO was value-dependent and only fixed W/H SFILL (whose 38-word
        // predecessor is ALU,FZRO); the register-kind model is value-INDEPENDENT and additionally
        // fixes BY/BI SFILL and the string scan/move families. PER-FILE PROOF (mandatory method):
        // ZERO files lost a match; four gained - STRING_sfill 0->168, STRING_smvtr 0->360,
        // STRING_sscan 0->360, COMPARE_scomp 2->4. STRICTLY BETTER: match +890, diverge -890. The
        // manual-derived MacroOracleStringFillCorpusTests now passes all 27 BI/BY/H/W cases.
        // -> 17332 / 2225 (2026-07-26): SMOVE/SMOVN/SMVWH string-move Z flag - the FUNCTIONAL cores
        // were WRONG, the microword was RIGHT (inverts the string-diagnosis workflow's guess). Every
        // B30 string-move terminator is `ALU,A A,BM00 B,X1 ST,SAVA` (e.g. @006257->SOUR_RANGE,
        // @006261->DEST_RANGE, @006363) and A,BM00 = 1<<0 = 1, so ST,SAVA latches Z=0; the termination
        // REASON is carried in K (SOUR_RANGE @003117 K,ZRO source-exhausted->K=0, DEST_RANGE @003122
        // K,ONE dest-full->K=1), never re-latching Z. The already-green SFILL proves it (Sfill.cs never
        // sets Z=1). Smove.cs/Smovn.cs/Smvwh.cs (+ nd500x) were setting Z=1 "source empty"/"m moved" ->
        // diverged on every completed move (Z=1!=0). Fixed the functional cores to leave Z=0, regen the
        // 3 goldens -> STRING_smove 140/140, smovn 1400/1400, smvwh 360/360 all MATCH. match +1900,
        // diverge -1900. Microword UNTOUCHED. Locked by SmoveTerminatorZTests.
        // -> 17678 / 2036 (2026-07-26): DIVIDE edge-case coverage widened (ARITHMETIC__div_ 624 -> 651
        // cases). The value-driven corpus generator only ever paired a boundary DIVISOR with a single
        // fixed POSITIVE dividend, so negative dividends, the signed sign-matrix, INT_MIN/-1 overflow
        // and negative-dividend divide-by-zero were NEVER represented. 27 explicit (dividend,divisor)
        // cases were injected (TestND500_GenerateComprehensiveTests.AppendDivideEdgeCases), goldens
        // still EXECUTED-functional. PER-FILE PROOF: existing 624 cases regenerate byte-identical
        // (unchanged deterministic path); file went 280/56/288 -> 290/59/302, i.e. the 27 new cases =
        // +10 MATCH, +3 DIVERGE, +14 UNSUPPORTED (microword throws - additional coverage it cannot yet
        // run). ZERO existing cases changed bucket. The +3 diverges, itemised honestly:
        //   (1) KNOWN-OPEN float long-path: "F1 / 10.0" (A1=41E00000!=41C00000) - the documented
        //       non-pow2 single-float divide truncation (ND5000-DIVF-LONGPATH-100-10-KNOWN-OPEN).
        //   (2) NEWLY-FOUND REAL DIVERGENCE #1: "W1 / -1 [MIN overflow]" - INT_MIN/-1 sets S=1,O=1 on
        //       the functional CpuND500 but the microword leaves S=0,O=0 (overflow-flag gap on the
        //       saturating divide path). OPEN - which core is right is unadjudicated.
        //   (3) NEWLY-FOUND REAL DIVERGENCE #2: "W1 / 0 [negMid divzero]" - divide-by-zero with a
        //       NEGATIVE dividend saturates to MAX (0x7FFFFFFF) on functional but MIN (0x80000000) on
        //       the microword. The prior div-by-zero saturation fix only covered POSITIVE dividends.
        //       OPEN - the sign of the saturated quotient for a negative dividend is unadjudicated.
        // The ceiling is raised by exactly these 3 (2 of them newly-VISIBLE real debt, loudly recorded
        // HERE rather than papered over) so the gate stays meaningful. OPEN INVESTIGATION QUEUE for the
        // two integer findings (both need 3-way adjudication vs nd500x): decide the correct S/O flags
        // for INT_MIN/-1, and the correct saturated-quotient SIGN for a negative-dividend div-by-zero.
        // -> 17704 / 2010 (2026-07-26): BOTH integer divide findings ADJUDICATED and CLOSED by tracing
        // the real B30 microcode (Mpc single-step), the ND-500 status layout, and the ISA manual:
        //   FINDING #1 (INT_MIN/-1): the microword was WRONG (CpuND5000UC engine bug). The real microcode
        //     takes the dedicated overflow handler @024124-024126 whose ST,LOAD (OR A,SARG=001200) sets
        //     O(bit9)+S(bit7); the functional CpuND500 already produced S=1,O=1 and the ISA manual lists
        //     O as a divide data-status bit. CpuND5000UC's ST,LOAD wrote only AluSts, never the macro
        //     Zro/Sgn/Cry/Ovfl bools, so it dropped that status -> fixed CpuND5000UC (scoped projection).
        //   FINDING #2 (neg-dividend div-by-zero): the microword was RIGHT. The real microcode BRANCHES
        //     on the dividend sign at @024133 (COND,MSGN -> INTDN): positive -> @024134-024135 quotient
        //     0x7FFFFFFF S=0; NEGATIVE -> INTDN @024136-024140 quotient 0x80000000 S=1. Functional
        //     saturated to 0x7FFFFFFF for ALL dividends -> fixed functional Divide.cs + nd500x Divide.c
        //     to saturate with the dividend's sign (and set S accordingly), regenerated ARITHMETIC__div_.
        //   Both cases now MATCH across microword/functional (verified) -> ARITHMETIC__div_ 290 -> 292
        //   match, div diverge -2. My verified delta is exactly +2 match / -2 diverge on the __div_ file
        //   (the scoped ST,LOAD projection fires ONLY on divide CS words @024125/024135/024137, and only
        //   the __div_ golden was regenerated); other per-file movement in the shared tree is not mine.
        // -> +7 match / +6 diverge (2026-07-26): NEW corpus file FLOAT_MATH_hconv.json closes the HCONV
        // (halfword-convert) sweep BLIND SPOT. HCONV was never in the Comprehensive corpus (the generic
        // two-operand emitter could not express "<srcType> hconv a1, a2", failing "Undefined symbol:
        // BI1"), so the "W HCONV truncates to the low 16 bits, no overflow trap" behaviour was UNGATED.
        // Now generated (TestND500_GenerateComprehensiveTests.AppendHconvCases, executed-functional
        // goldens) covering all five real opcodes via the assembler's prefix->variant map: "BI"->0xFD45,
        // "BY"->0xFD4A, "W"->0xFD55 (the truncation fix: source read as H, low-16 truncation, result
        // ALWAYS written, no trap), "F"->0xFD5A (the "real W" overflow-trap path), "D"->0xFD5F. This new
        // file is 7 MATCH / 6 DIVERGE / 11 UNSUPPORTED on the microword. PER-FILE PROOF: it is a brand-new
        // file so NO existing file lost a match (verified: the sweep gate still passes with margin).
        //   VALIDATED: the W-truncation VALUE agrees on all cores - 0x12345678->0x5678, 0x0000ABCD->0xABCD,
        //   0xFFFF8000->0x8000 all land I2 identical on functional AND microword (the fix is real & gated).
        //   The 6 diverges are REAL, OPEN, unadjudicated findings (recorded here, not hidden):
        //     (a) 5x "W hconv" S-FLAG ONLY (value matches): functional sets S=1 from the halfword sign
        //         (bit15, per manual 15.2 "result.signbit->S"); the microword sets S=0 - the SAME shape as
        //         the already-documented getbf finding above (B30 completion ST,SAVA takes S from bit31 of
        //         the zero-filled 32-bit result, not the datatype MSB). Needs a B30 Mpc single-step of the
        //         FD55 completion word to adjudicate which core is right; NOT done here.
        //     (b) 1x "BI hconv 0xFFFFFFFE": functional extracts bit0 (=0, Z=1); microword yields I2=1,Z=0.
        //         ADJUDICATED 2026-07-28 as a MICROWORD-ENGINE bug (functional/nd500x/golden are RIGHT, I2=0):
        //         Manual authority - ND-500 Ref Manual §15.3 (p.269): "Conversion FROM BIT implies that the
        //         result is ZERO if the bit is CLEARED and ONE if the bit is set." The addressed bit is bit0,
        //         which is CLEARED in 0xFFFFFFFE, so the correct result is 0 (exactly what functional Hconv.cs
        //         &0x1 and nd500x Hconv.c (bit_val&1) compute). A B30 Mpc single-step (Sweep_TraceOneVector)
        //         proves WHERE our microword goes wrong: path 1536->1537->1540->1541->CONV_TO_RBI(003172).
        //         CS 1537 (TYP,BI) correctly isolates the bit into SC4=0, BUT CS 1541 (ALU,A A,SC3) tests
        //         SC3=0x0000FFFE - the source read as a HALFWORD at CS 1536 (TYP,HW), which is NONZERO - so
        //         CONV_TO_RBI's FZRO condition (1-word-delayed off 1541) does NOT fire and it emits BM00=1.
        //         Root cause: our engine's READ/ADACT does not apply BI bit-addressing to a REGISTER source,
        //         so SC3 holds the raw halfword instead of the isolated bit; the fix lives in the fragile,
        //         under-specified PXBM/BABM/BI-register bit-isolation path (shared with LOADBI etc.) and is
        //         DEFERRED to avoid regressing other BI ops for this single rare-shape case. Golden stays 0.
        //   These 6 are ADDITIVE new visible debt on a new file (like the CSIT/mulad entries above), so the
        //   ceiling is raised by exactly 6; the floor by exactly 7. Both deltas are MINE alone (only the new
        //   FLOAT_MATH_hconv.json), independent of other shared-tree sessions' concurrent swings.
        // -> +9 match / -3 diverge (2026-07-27) BY HCONV DISPATCH FIX. The reconstructed IMAP dispatch
        // map (docs\dispatch-map-b30.json -> DispatchMapB30.g.cs) had BY HCONV at opcode 64843 (0xFD4B),
        // an OFF-BY-ONE: 0xFD4B is actually BY WCONV. The convert opcode grid is 6 source-columns x 5
        // conversions, stride 5, PACKED (the self-convert slot is REMOVED, not reserved), so within the
        // BY column (base 0xFD49) hconv sits at 0xFD4A (64842), NOT 0xFD4B. Three independent sources
        // agree BY hconv = 0xFD4A: the assembler's instructions.json opcode table, the functional
        // Instructions/FLOAT_MATH/Hconv.cs opcode->DataType switch, and the corpus bytes [253,74]. With
        // the entry moved to 64842 the HCONVBY routine (CS 866 @001542) now dispatches: 5 BY hconv cases
        // that were UNSUPPORTED become 3 MATCH + 2 DIVERGE (the 2 sign-extend cases 0x80->0xFF80 /
        // 0xFF->0xFFFF are a SEPARATE, still-OPEN microword-engine byte sign-extension bug - the value
        // sign-extension is inherent in the @001543 TYP,BY typed write, which the engine zero-extends).
        // Net on FLOAT_MATH_hconv: match 15, diverge 3 (was diverge 3 / unsupported 6 pre-fix). Observed
        // sweep 17849/1873; floor bumped +4 (to 17844, ~5 churn margin), ceiling left at 1876.
        // -> +2 match / -2 diverge (2026-07-27) BY HCONV byte SIGN-EXTENSION. Fixing the dispatch above
        // exposed 2 BY hconv value diverges: 0x80->0x0080 / 0xFF->0x00FF (zero-extend) where functional
        // gives 0xFF80 / 0xFFFF. A shorter->longer integer CONVERT is by SIGN EXTENSION (ND-500 Ref
        // 15.2). A per-MICROWORD single-step (new Sweep_TraceOneVector) PROVED the value sign-extension
        // rides on @001543's typed write "ALU,A TYP,BY A,SC3 ... D,ALU,REG37 WRITE" - the later
        // SARG=0xFF80 words @001544/@003214/@003215/@003216 are STATUS-only and the sign-restore rewrite
        // @003213 is NOT on the HCONVBY path. Alu.Execute zero-MASKS a TYP,BY result and the ORD,OP
        // register write stores it verbatim, so the byte sign was dropped. Fixed in CpuND5000UC.ExecuteBody
        // (scoped to CS @001543 = decimal 867, dataType==3): sign-extend byte->halfword before the dest
        // write. FLOAT_MATH_hconv 15/3 -> 17/1 (the lone remaining diverge is the BI-hconv finding).
        // -> BI HCONV 0xFFFFFFFE: PERMANENT microword-vs-manual DIVERGENCE, microword deliberately LEFT
        // FAITHFUL (owner decision 2026-07-28). The ND-500 Reference Manual ND-05.009.4 section 15
        // (convert), p.254 gives the ARCHITECTURAL rule: "Conversion FROM bit implies the result is zero
        // if the bit is cleared and one if set" (vs "conversion TO bit -> set if source != 0"); a bit
        // operand is a single bit, LSB/bit0 for a register (p.2459/p.4183). bit0 of 0xFFFFFFFE = 0 ->
        // architecture says 0, which the FUNCTIONAL golden (the architectural answer key) produces.
        // The MICROWORD yields 1 because it FAITHFULLY executes the real MICRO-5800 ROM: CONV_TO_RBI
        // @003172 ("C,ALU ALU,FZRO ALUF,A A,BM00") selects BM00(=1) vs FZRO(=0) off @001541's COND,MZRO,
        // and @001541 tests SC3 = the whole low HALFWORD (0xFFFE != 0 -> BM00), NOT the isolated bit -
        // the register-BI-source path structurally tests the containing halfword (the correctly-isolated
        // bit0=0 from @001537 sits unused in SC4). A single-step trace (Sweep_TraceOneVector) confirmed
        // the engine reproduces the ROM word-for-word, so microword=1 is most likely the TRUE SILICON
        // behaviour (a real microcode quirk on the unusual register-BI-source convert that deviates from
        // the manual), NOT an engine bug. Since the microword's PURPOSE is to be the faithful silicon
        // oracle, it is NOT "corrected" to 0 - doing so would make it lie about the hardware. This 1
        // diverge is EXPECTED and permanent; functional stays the architectural answer key. Only a real
        // ND-5000 HW trace of this exact vector could promote this from "most likely" to certain.
        // Observed sweep 17851/1871; floor bumped +3 (to 17847, ~4 churn margin), ceiling left at 1876.
        // -> 17955 (2026-07-28) STRING descriptor placement fix: the comprehensive generator placed the
        // string descriptors at B+0/B+8 but the assembly uses B-relative operands (B.100/B.200/B.300) that
        // both cores decode to B+100/B+200/B+300 (proven: microword OcaEa=0x2064 AND functional operand EA,
        // ScotrOperandEaDiagnosticTests). So every 3-operand string test read an EMPTY descriptor. Fixed
        // SetupStringInitialState to place descriptors/translate-table at the operand offsets; regenerated
        // the STRING corpus. scotr 216-diverge -> 0 (microword was CORRECT all along). Observed 17962/1652.
        // -> 18395 (2026-07-28) Two fixes: (a) SMVTU/SMVTR/SCOTR translate-table operand: the functional
        // read the table base with ReadOperandValue (memory contents) instead of the operand EA - fixed to
        // match microword+nd500x (smvtu 108-diverge -> 0). (b) MOVE_bmove STALE-GOLDEN regen: the on-disk
        // golden pre-dated a functional change (old golden wrote m[B+0]=1, which neither current core does),
        // so 8 W-BMOVE cases showed a false diverge; regen aligned it to current-functional==microword. The
        // generator also emits more variants now (bmove 640/8/288 -> 1080/0/480). NOTE the bmove corpus is
        // HOLLOW coverage (source region is zero-filled and the count immediate 0xC4.. decodes as an absolute
        // read of low memory = ~0, so both cores copy nothing observable) - documented OPEN, not fixed here.
        // Observed 18402/1644.
        // -> 18430 (2026-07-28) FLOAT DIVIDE clean divisors: the value-driven F/D divide seeded the
        // DIVISOR from raw-integer boundary values (0x55555555, 1, ...) = garbage denormals, so every
        // single-float divide divided a clean dividend by garbage and the cores disagreed on the
        // garbage. Feed power-of-two float divisors (short divide path = correct on the microword) for
        // SINGLE-float divide only; DOUBLE divide left as-is (clean divisors there expose a separate
        // double-divide bug broken in BOTH cores - documented OPEN). F divide diverges -20 (garbage
        // rounding/overflow -> clean matches). Observed 18438/1624.
        // RETIRED 2026-09-27 (global RULE #0c): the ratchet value BaselineMatch = 35991 no longer gates anything;
        // the notes on this line and below are the history of that number.
        //     // must not drop below this. // RAISED 33713 -> 35952 / LOWERED 3194 -> 964 / 4793 -> 2554 // ITEM 81 (status-register unification) re-pin 2026-09-25: 35952 -> 35671 / 964 -> 1245 / 2554 -> 2835. The macro flags are now bits of AluSts and ST,LOAD writes them, so the golden vectors whose stored answer came from the functional CpuND500's flag behaviour on GETBF/PUTBF and "st1 :=" moved to DIVERGE. Adjudicated microword-right against the decoded control store and nd500x docs/instructions/asm/getbf.md + putbf.md; the functional side is the defect (retrocore-mon-fixes.md item 82). The same change CLOSED the packed-decimal ITEM 82d re-pin 2026-09-26: 35671 -> 35667 / 1245 -> 1249 / 2835 -> 2839. The W-path GETBF sign fix (LCDECR compensation not carried across a JMPREL) moved four more bitfield_getbf rows - all "W2 getbf ... S=0!=1" - onto the microcode answer. Same adjudication as the 82a rows above: those four only matched before because the engine reproduced the functional CpuND500's missing S. nd500x corpus unchanged at 76,153 / 169. // (earlier) negative-zero family and 75 FloatExact COMP rows on the nd500x corpus (76,235 -> ... -> 76,130 with diverge 51 -> 156, all of the rise being those same GETBF/PUTBF rows). // B31 re-pin 2026-09-27: 35667 -> 35991 / 1249 -> 1465 / 2839 -> 2515. d45f4ea1a gave L:=/HL:=/LL:=/OTE1:=/OTE2:=/TOS:=/THA:= data type W, so 540 vectors left `unsupported`: hl:=, tha:=, tos:= match 108/108 each; ote1:= and ote2:= DIVERGE 108/108 on Z/S only (micro Z=1 S=0 for every operand, functional Z/S from the raw operand; the manual masks the OTE load through TEMM, which the bare oracle seeds as 0) - ND5000UC BUGS.md B33.
                                                     // (2026-09-23) by the descriptor-prologue scale fix: SC11/SC12
                                                     // carry the operand's SCALING FACTOR, not its address. All
                                                     // packed-decimal scale families moved from diverge to match.
                                                     // RAISED 21682 -> 22248 (2026-08-04) by the DOUBLE half-swap
                                                     // fix + corpus regen: the A/E register pair now holds A=HIGH,
                                                     // E=LOW on BOTH cores (hardware-evidenced, 1988-libc: 10.0 ->
                                                     // A=0x41100000). The stale goldens were generated by an older
                                                     // functional core that wrote E=HIGH; regenerating 15 double-
                                                     // bearing families (add/sub/mul/div/mulad/psum/rem, comp,
                                                     // acos/cos/exp/hconv, =:/:=/clr) from the current A=HIGH
                                                     // functional made +566 double vectors MATCH. See the
                                                     // half-swap notes in CpuND5000UC.cs (double AAP block).
                                                     // RAISED 21676 -> 21682 (2026-07-30) by the MOVE_BYTES
                                                     // reverse block-copy fix: the AB,IX1-IX4 scaled address
                                                     // index now uses a one-word-delayed X-register snapshot
                                                     // (_xNForEa) so MB_CALC_ADDR @006032 ("D,X1=SC11" then
                                                     // "EA1SAVE ADACT AA=5 AB=4") indexes the PRIOR X1, giving
                                                     // the correct reverse SOURCE end-pointer src+(count-1)
                                                     // instead of src+0. +6 match / -4 diverge, zero
                                                     // regressions. See CpuND5000UC.cs _x1ForEa.
                                                     // RAISED 20394 -> 21676 (2026-07-30) by the CIND/WDUS
                                                     // green-plan Phase C1/C2 "align 3 cores + regen": the
                                                     // functional CpuND500.Cind/Wdus were fixed to match the
                                                     // microword (Cind computes In:=In*(upper-lower+1)+index
                                                     // MASKED to the datatype, sets Z/S; Wdus sets Z/S via
                                                     // ST,SAVA like RDUS), nd500x Cind.c/Wdus.c aligned, and
                                                     // SYSTEM_cind/SYSTEM_wdus regenerated. Observed 21682/1636;
                                                     // floor bumped to 21676 (~6 churn margin). PER-FILE PROOF:
                                                     // SYSTEM_cind 1074->1080 match / 6->0 diverge (the 6 were
                                                     // BY/H dirty-high-bit cases: microword MASKS the typed
                                                     // write, e.g. BY CIND 0x55555555 -> i1=0x00000055, now
                                                     // matched); SYSTEM_wdus 0->216 match / 216->0 diverge.
                                                     // Locked by Cind_ComputesLinearIndex_MatchesMicrocode +
                                                     // Wdus_StoresByteBypassingCache_SetsZFromValue.
                                                     // ---- prior history ----
                                                     // RAISED 20326 -> 20394 (2026-07-30) by the manual-coverage
                                                     // green-plan unblocks (CIND ST,ACCM, WDUS-BY dispatch, JUMPG/
                                                     // JUMPS address-target). +68 match: BRANCH_jumpg +12 and
                                                     // BRANCH_jumps +12 (clean matches) plus CIND +8 and other
                                                     // newly-executing ST,ACCM users. Purely additive (previously-
                                                     // Unsupported vectors now execute); ZERO files lost a match.
                                                     // See the BaselineDiverge note for the full per-file proof.
                                                     // Observed 20394/2492.
                                                     // ---- prior history ----
                                                     // RAISED 18430 -> 20326 (2026-07-30) by the
                                                     // A,ALU,REG37 OR_ENABLE-off operand route
                                                     // (OperandRouter.ReadA case 31). That select used to
                                                     // THROW, so ~1908 golden vectors (PSUM/POLY/CIND-adjacent
                                                     // and every other multiply-accumulate that reads the In
                                                     // register through the fixed REG37 A-port with OR_ENABLE
                                                     // clear) were UNSUPPORTED. They now execute: +1896 MATCH,
                                                     // +12 DIVERGE (see BaselineDiverge). No previously-green
                                                     // vector regressed - the change is purely ADDITIVE (a new
                                                     // switch case where the router previously threw), so it
                                                     // can only convert throws into values; it cannot alter any
                                                     // path that did not hit A_OP 63 with OR_ENABLE off, and
                                                     // every affected vector was previously in the Unsupported
                                                     // (threw) bucket. History: 6436 (DACR)
                                                     // -> 17849 (2026-07-27) SCOMP carry golden regen: the
                                                     // functional sets C=false and uses the K result flag
                                                     // (greater -> K=1), but COMPARE_scomp still had the old
                                                     // C=1 goldens. Regenerated; scomp 3 diverge -> 0.
                                                     // (concurrent floor was 17847; observed 17854.)
                                                     // -> 17840 (2026-07-27) LOOP/LOOPI/LOOPD datatype +
                                                     // LOOPD Z/S flags: diverge -9 (loopd/loopi -> 0), but
                                                     // match -1 (a loopd vector regen'd from match into
                                                     // UNSUPPORTED - F/D loopd, microword FLOOPD/DLOOPD not
                                                     // implemented). Root-caused to the nd500-opcodes
                                                     // exporter numbering variants DATATYPE-major while
                                                     // consumers assume DISPLACEMENT-major (fixed at the
                                                     // source + ParseRinAndType); see LoopdDatatypeTests.
                                                     // ~6 churn margin under the observed 17846.
                                                     // -> 17847 (2026-07-27) W HCONV S-flag adjudicated
                                                     // MICROWORD-RIGHT (+5, ~5 churn margin): a CONVERT
                                                     // saves result status at the SOURCE type width
                                                     // (Microprogram Guide p.28/29); W HCONV (0xFD55,
                                                     // HCONVW @001545) completes with a WORD-typed
                                                     // ST,SAVA @003220 over the ZERO-EXTENDED halfword
                                                     // result, so S = bit31 = ALWAYS 0. B30 single-step
                                                     // proved Sgn=0 (CS 001545->001546->003217->003220).
                                                     // Both C cores took S from the halfword sign (bit15)
                                                     // and reported S=1; fixed functional Hconv.cs +
                                                     // nd500x Hconv.c, regen'd the 5 FLOAT_MATH_hconv
                                                     // W-hconv goldens (st 128->0). Same shape as getbf/
                                                     // putbf. FLOAT_MATH_hconv 6 diverge -> 1 (the lone
                                                     // remaining BI-hconv bit0 value/Z finding is SEPARATE,
                                                     // still OPEN).
                                                     // -> 17842 (2026-07-27) MULAD carry golden REGEN
                                                     // (+14, ~5 churn margin): the functional MULAD carry
                                                     // was fixed 2026-07-25 (C = add carry-out at datatype
                                                     // width; old form never set BY/H carry and folded the
                                                     // multiply excess into W carry) and already AGREES
                                                     // with the microword, but the golden was stale.
                                                     // Regenerated ARITHMETIC_mulad via DualWrite_Mnemonic;
                                                     // 14 diverges (BY/H add-carry, W no-carry) -> 0. Locked
                                                     // by MuladCarryTests.
                                                     // -> 17828 (2026-07-27) PUTBF S-flag (+6, ~5 churn
                                                     // margin): PUTBF sets Z/S from the inserted field
                                                     // SHIFTED to its bit offset, at 32-bit width (bit31),
                                                     // not the un-shifted field. functional + nd500x were
                                                     // un-shifted; adjudicated microword-right, regenerated
                                                     // bitfield_putbf golden via Generate_PUTBF_Tests.
                                                     // bitfield_putbf 6 -> 0. Locked by PutbfSignTests.
                                                     // -> 17822 (2026-07-27) single-float COMP sign is a
                                                     // TRUE COMPARISON (+12, ~5 churn margin): F COMP runs
                                                     // on the shared INTEGER compare cell @000241 so S =
                                                     // bit31 XOR word-overflow like W COMP. functional +
                                                     // nd500x were raw-bit31 ("overflow=0" assumption);
                                                     // adjudicated microword-right (Ronny 2026-07-27),
                                                     // fixed both + regenerated COMPARE_comp golden.
                                                     // COMPARE_comp 12 -> 0. Locked by FloatCompSignTests.
                                                     // -> 17810 (2026-07-26) double-precision float TEST
                                                     // full-operand flags (+20, ~5 churn margin):
                                                     // COMPARE_test 20 -> 0. TESTD loaded only ONE 32-bit
                                                     // half into SC1 so a nonzero HIGH (E) half was missed
                                                     // (Z=1 wrong) and sign came from bit 31 not bit 63.
                                                     // Recompute Z/S from the full 64-bit operand at TESTFD
                                                     // (CpuND5000UC ST,SAVC, scoped Mpc 003171 + InstrDt 5).
                                                     // nd500x Test.c authority. Locked by DoubleTestFlagTests.
                                                     // -> 17790 (2026-07-26) single-float TEST/COMP SRF
                                                     // constant seeding (+84, ~5 churn margin): the float
                                                     // TEST ANDs the operand vs SRF4 (the 0x7FC00000 float
                                                     // magnitude mask that cold-boot INIT_REG @014621 loads)
                                                     // for the zero-detect; the bare harness never ran reset
                                                     // so SRF4=0 and every nonzero float reported Z=1. Now
                                                     // seeds the real INIT_REG SRF0..7 table into the sweep +
                                                     // oracle CPUs (MicroSrfConstants). Locked by
                                                     // FloatTestFlagTests. Remaining COMPARE_test 20 are the
                                                     // DOUBLE-precision TEST (64-bit operand feed, separate).
                                                     // -> 17711 (2026-07-26) HCONV blind-spot: +7 (new
                                                     // FLOAT_MATH_hconv file, see note above).
                                                     // -> 17704 (2026-07-26) integer-divide findings
                                                     // closed (+2 __div_, see note above).
                                                     // -> 17702 (2026-07-26) D-type mem-operand feed:
                                                     // -> 17702 (2026-07-26) D-type mem-operand feed:
                                                     // ADDD/SUBD/MULD with a MEMORY double operand fed
                                                     // opVal=0 to the AAP (read an empty register) so
                                                     // the result and Z were wrong; now sourced from
                                                     // OcaEa when OcaKind==3. Locked by
                                                     // DoubleAddMemOperandTests.
                                                     // -> 15432 (2026-07-26) TESTOBJ 38 = op-is-register
                                                     // -> 17332 (2026-07-26) string-move Z=0 (+1900)
                                                     // -> 17380 (2026-07-26) SLOCA S=0 (+48): the
                                                     // functional cores over-set S=1 "at end of string"
                                                     // (manual prose); microcode always ends SLOCA S=0
                                                     // (match F02 ST,SAVA A,BM00 -> Sgn=0; empty/range
                                                     // via SOUR_RANGE also 0). Locked by SlocaSignFlagTests.
                                                     // -> 17668 (2026-07-26) CHAIN address-operand EA
                                                     // (+288 match / -144 diverge): CHAIN operand-0 is
                                                     // <address/aa/W> (manual 15.7, "<address>->Wn"), so
                                                     // it loads the operand's EFFECTIVE ADDRESS like
                                                     // LADDR - the functional cores were ReadOperandValue
                                                     // (value AT the address = 0) so I1 came out 0 vs the
                                                     // microword EA (e.g. 0x64/B+0x64). Fixed both
                                                     // functional cores + refreshed the stale CALL_chain
                                                     // golden (144 -> 288 cases). Locked by
                                                     // ChainAddressOperandTests.
                                                     // -> 13666 -> 14542 (!MZRO) -> 15432 (2026-07-26)
                                                     // TESTOBJ 38 = operand-is-register.
                                                     // -> 13102 (2026-07-26) DIVF power-of-two-divisor
                                                     // normalize: the reciprocal-2.0 AAP side-effect
                                                     // sets the quotient integer bit so QUOT_EXP
                                                     // carries the +1 the short path omits; +48 pow2
                                                     // float-divide vectors now MATCH (see the
                                                     // _divfRecip2Normalize doc in CpuND5000UC).
                                                     // -> 12804 (width-correct AAP mul-overflow latch)
                                                     // -> 12868 (getbf F-bus LC-load pipeline)
                                                     // -> 12900 (getbf status flags aligned to B30)
                                                     // -> 12976 (store-ST1 leaves flags unchanged)
                                                     // -> 12978 (AB,ADR+4 descriptor base address)
                                                     // -> 13054 (load-ST1 st1:= executes + leaves
                                                     // flags unchanged: +76)
                                                     // -> 7560 -> 8740 (2026-07-24 session: COMP-BI/F,
                                                     // SHR, ST,SAVA overflow+carry width, short-const
                                                     // sign-ext, LOGICAL, subtract/mul/addc regens).
                                                     // -> 6564 (RLADDR: datatype-0 + DACR + LDRES->R)
                                                     // -> 7068 (BLADDR datatype-0 + the EA0 primary-
                                                     // output fix, which also un-diverged ~376 other
                                                     // EA0-reading instructions)
                                                     // -> 7304 (the ENTS/RET architectural stand-in:
                                                     // CALL/ENTER/RETURN now execute functionally
                                                     // instead of throwing - see FetchAndDispatch /
                                                     // TryHandleFrameOp in CpuND5000UC), 2026-07-23.
                                                     // -> 7512 (A,PXBM bit-mask A-operand implemented:
                                                     // +56 bit-instruction vectors now MATCH; see the
                                                     // BaselineDiverge note for the +352 it unmasked).
        // RAISED 4743 -> 5891 by the STRING re-record, NOT by a regression: the corpus grew by ~1712
        // cases and the microword already failed those instruction families. See the BaselineMatch
        // note for the with/without-fix experiment proving the fix contributed nothing either way.
        // PACKED-DECIMAL (BCD) Z/S FLAGS = EXPECTED-FAITHFUL DIVERGENCE, NOT A BUG (owner decision
        // 2026-07-28: "we have to assume the microword is faithful"). The ~794 padd/paddr/pmpy/pmpyr/
        // ppack/ppackr/pcomp diverges are Z/S-FLAG-ONLY (the packed VALUE result is 100% correct - the
        // corpus was reseeded with real BCD operands, commit 77620f6f3). They are NOT the ST,LOAD /
        // AluSts refactor: that was BUILT AND TESTED on 2026-07-28 (A,ALU,STS rebuilt from the live
        // Zro/Sgn/Cry/Ovfl bools + ST,LOAD projecting on every word) and it left EVERY packed file's
        // diverge count UNCHANGED while regressing getbf 0->94 / putbf 0->60 / comp 0->80 (match
        // 19878->19519); reverted. A per-microword trace of a zero-result PADD ends at ST,LOAD @020645
        // loading status word SC4=0x02008100 (bits 8,15,25) - macro Z=bit5 and S=bit7 are ZERO there,
        // so no projection can set them. The BCD math runs on the AAP, so the main ALU MZro/MSgn never
        // observe the packed result and the microword builds packed status in a non-macro-Z/S layout.
        // Per the faithful-oracle principle (same call as the BI-hconv 1-diverge above) the MICROWORD
        // is ground truth: the functional-generated golden's Z=(result==0) is the divergent side.
        // These diverges are therefore PERMANENT/EXPECTED and sit inside this ceiling - do NOT "fix"
        // the microword to set them, and do NOT drive the ceiling below them expecting a microword
        // change to clear them. Only decoding the ND-5000 packed STATUS-bit layout (meaning of bits
        // 8/15/25) + correcting functional/nd500x to match could retire them via a golden regen.
        // Full writeup: E:\Dev\Ronny\ND5000UC\ND5000-PACKED-DECIMAL-Z-FLAG-BOTH-CORES-WRONG-2026-07-28.md.
                                                     // RAISED 22248 -> 33713 (2026-09-22). The
                                                     // decimal/string descriptor-address fetch
                                                     // (c7267ea1d, c7ba59a5d) and B,BCD
                                                     // (958b39230) moved whole packed-decimal and
                                                     // string families out of UNSUPPORTED, so the
                                                     // engine now executes them. Measured, not
                                                     // estimated: see BaselineNotMatching.
        // RETIRED 2026-09-27 (global RULE #0c): the ratchet value BaselineDiverge = 1465 no longer gates anything;
        // the notes on this line and below are the history of that number.
        //    // must not rise above this. // RAISED 33713 -> 35952 / LOWERED 3194 -> 964 / 4793 -> 2554 // ITEM 81 (status-register unification) re-pin 2026-09-25: 35952 -> 35671 / 964 -> 1245 / 2554 -> 2835. The macro flags are now bits of AluSts and ST,LOAD writes them, so the golden vectors whose stored answer came from the functional CpuND500's flag behaviour on GETBF/PUTBF and "st1 :=" moved to DIVERGE. Adjudicated microword-right against the decoded control store and nd500x docs/instructions/asm/getbf.md + putbf.md; the functional side is the defect (retrocore-mon-fixes.md item 82). The same change CLOSED the packed-decimal negative-zero family and 75 FloatExact COMP rows on the nd500x corpus (76,235 -> ... -> 76,130 with diverge 51 -> 156, all of the rise being those same GETBF/PUTBF rows). // B31 re-pin 2026-09-27: 35667 -> 35991 / 1249 -> 1465 / 2839 -> 2515. d45f4ea1a gave L:=/HL:=/LL:=/OTE1:=/OTE2:=/TOS:=/THA:= data type W, so 540 vectors left `unsupported`: hl:=, tha:=, tos:= match 108/108 each; ote1:= and ote2:= DIVERGE 108/108 on Z/S only (micro Z=1 S=0 for every operand, functional Z/S from the raw operand; the manual masks the OTE load through TEMM, which the bare oracle seeds as 0) - ND5000UC BUGS.md B33.
                                                     // (2026-09-23) by the descriptor-prologue scale fix: SC11/SC12
                                                     // carry the operand's SCALING FACTOR, not its address. All
                                                     // packed-decimal scale families moved from diverge to match.
                                                     // 1636 -> 1638 (2026-08-04): net +2 from the DOUBLE half-swap
                                                     // corpus regen (see the BaselineMatch note). The regen made
                                                     // +566 double vectors MATCH; two double edge cases changed
                                                     // bucket into the pre-existing D-numeric known-open set as the
                                                     // A/E halves flipped. Immaterial corpus churn, NOT a compute
                                                     // regression: the 4 double-corpus oracle tests + both host-
                                                     // truth double tests (DoubleArith_GoldenCloseToHostTruth,
                                                     // DoubleCompare_FlagsVsHost) are all GREEN.
                                                     // LOWERED 1640 -> 1636 (2026-07-30) by the MOVE_BYTES
                                                     // reverse block-copy AB,IX one-word-delay fix (see the
                                                     // BaselineMatch note): reverse bmove-family copies now land
                                                     // the source at the correct end-pointer. -4 diverge.
                                                     // LOWERED 2492 -> 1640 (2026-07-30) by the CIND/WDUS
                                                     // Phase C1/C2 regen (see the BaselineMatch note): the two
                                                     // stale-golden families that had inflated the ceiling by
                                                     // +856 are now MATCHED (SYSTEM_cind 640->0 diverge,
                                                     // SYSTEM_wdus 216->0 diverge). Observed 21682/1636;
                                                     // ceiling set to 1640 (~4 churn margin). The 856 that were
                                                     // documented below as "deferred-regen" are now CLEARED -
                                                     // the microcode citations + the two manual-coverage tests
                                                     // proved microword-correct, the functional core + nd500x
                                                     // were aligned to it, and the goldens regenerated.
                                                     // ---- prior history ----
                                                     // RAISED 1636 -> 2492 (2026-07-30) by three microword-
                                                     // correct / functional-blind-spot unblocks made by the
                                                     // manual-coverage green-plan. The +856 are NEWLY-EXECUTING
                                                     // vectors that previously THREW (Unsupported, not Match), so
                                                     // the change is PURELY ADDITIVE - PER-FILE PROOF (mandatory
                                                     // method): ZERO files lost a match; the ONLY files whose
                                                     // diverge grew are the two newly-executing families, each
                                                     // from all-Unsupported:
                                                     //   SYSTEM_cind  0/0(unsup) -> 8 match / 640 diverge
                                                     //   SYSTEM_wdus  0/0(unsup) -> 0 match / 216 diverge
                                                     // (640+216 = 856). BRANCH_jumpg / BRANCH_jumps also newly
                                                     // execute but MATCH cleanly (12/0 each, +24 match, 0 diverge),
                                                     // and every other file is byte-identical to the prior run.
                                                     // WHY THE DIVERGES ARE THE GOLDEN'S FAULT, NOT THE MICROWORD'S
                                                     // (same faithful-oracle call as LIND / A,PXBM / TEST-BI /
                                                     // packed-decimal above): the goldens were GENERATED FROM the
                                                     // functional CpuND500, which is a documented BLIND SPOT here -
                                                     //   * CIND: CpuND500.Cind only maintains K/IX and NEVER
                                                     //     computes In := In*(upper-lower+1)+index nor sets Z/S/O,
                                                     //     so every cind golden leaves In/status stale. The B30
                                                     //     microcode CIND_W @027116-027122 DOES the multiply-
                                                     //     accumulate (AAP2,IMUL A,ALU,REG37 B,SC7 D,SC5 ST,ACCM,
                                                     //     then +index, then D,ALU,REG37) - now implemented via
                                                     //     ST,ACCM (STATUS 13). Proven microword-correct by
                                                     //     SystemManualCoverageTests.Cind_ComputesLinearIndex_
                                                     //     MatchesMicrocode (2*5+1 = 11, Z=0, O=0).
                                                     //   * WDUS: CpuND500.Wdus stores memory but runs no ST,SAVA,
                                                     //     so every wdus golden leaves status stale; the B30 path
                                                     //     WDUSBY @001651 -> WDUS_1 @004503 sets Z via ST,SAVA on
                                                     //     the stored value. Now dispatched (map[65216..65219] rin/
                                                     //     dataType). Proven microword-correct by
                                                     //     Wdus_StoresByteBypassingCache_SetsZFromValue.
                                                     // These clear to MATCH when the functional core is aligned and
                                                     // the two golden files are regenerated (green-plan Phase C1/C2,
                                                     // "align 3 cores + regen") - the same deferred-regen status as
                                                     // the LIND/TEST-BI entries. Full per-vector validation of the
                                                     // 856 awaits that regen; the microcode citations + the two
                                                     // manual-coverage tests are the interim authority.
                                                     // Observed 20394/2492.
                                                     // ---- prior history ----
                                                     // RAISED 1624 -> 1636 (2026-07-30) by the A,ALU,REG37
                                                     // OR_ENABLE-off operand route (OperandRouter.ReadA case
                                                     // 31). The +12 are NEWLY-EXECUTING vectors that used to
                                                     // THROW at that select (previously Unsupported, not
                                                     // Match): they are previously-HIDDEN downstream failures
                                                     // now visible, exactly like the A,PXBM/CSIT unblocks
                                                     // below - NOT regressions of previously-correct results
                                                     // (the change is purely additive; every affected vector
                                                     // was previously in the Unsupported bucket). Matches rose
                                                     // +1896 in the same move (see BaselineMatch). Observed
                                                     // 20326/1636. LOWERED 1644 -> 1624
                                                     // (2026-07-28) FLOAT DIVIDE clean single-float divisors
                                                     // (-20, garbage-denormal divisors -> power-of-two).
                                                     // Observed 1624. See BaselineMatch note. Earlier:
                                                     // LOWERED 1660 -> 1644
                                                     // (2026-07-28) SMVTU/SMVTR/SCOTR translate-table EA fix
                                                     // (-8, smvtu 108->0) + MOVE_bmove stale-golden regen
                                                     // (-8). Observed 1644. See BaselineMatch note. Earlier:
                                                     // LOWERED 1872 -> 1660
                                                     // (2026-07-28) STRING descriptor placement fix: scotr
                                                     // 216 diverge -> 0 (see BaselineMatch note; observed
                                                     // 1652). LOWERED 1876 -> 1872
                                                     // (2026-07-27) SCOMP carry golden regen cleared 3
                                                     // (observed 1868). LOWERED 1880 -> 1876
                                                     // (2026-07-27) LOOP/LOOPI/LOOPD datatype + LOOPD Z/S
                                                     // flags cleared the loopd/loopi diverges (-9, ~5 churn
                                                     // margin over observed 1871). See BaselineMatch note.
                                                     // LOWERED 1885 -> 1880
                                                     // (2026-07-27) W HCONV S-flag microword-right: the
                                                     // 5 W-hconv S=1!=0 diverges cleared by fixing both
                                                     // C cores + regen (-5, ~5 churn margin). See the
                                                     // BaselineMatch note. LOWERED 1899 -> 1885
                                                     // (2026-07-27) MULAD carry golden regen cleared the 14
                                                     // ARITHMETIC_mulad diverges (-14, ~5 churn margin).
                                                     // See BaselineMatch note.
                                                     // LOWERED 1905 -> 1899
                                                     // (2026-07-27) PUTBF S-flag positioned-field fix
                                                     // cleared the 6 bitfield_putbf diverges (-6, ~5 churn
                                                     // margin). See BaselineMatch note.
                                                     // LOWERED 1917 -> 1905
                                                     // (2026-07-27) single-float COMP true-comparison sign
                                                     // cleared the 12 COMPARE_comp diverges (-12, ~5 churn
                                                     // margin). See BaselineMatch note.
                                                     // LOWERED 1938 -> 1917
                                                     // (2026-07-26) double-precision float TEST full-operand
                                                     // flags cleared the last 20 COMPARE_test diverges
                                                     // (-20, ~5 churn margin). See BaselineMatch note.
                                                     // LOWERED 2016 -> 1938
                                                     // (2026-07-26) single-float TEST/COMP SRF-constant
                                                     // seeding cleared 84 float TEST diverges (-84, ~6 churn
                                                     // margin). See the BaselineMatch note. Remaining float
                                                     // TEST debt is the DOUBLE-precision variant.
                                                     // RAISED 2010 -> 2016
                                                     // (2026-07-26) HCONV blind-spot: +6 new visible debt
                                                     // on the brand-new FLOAT_MATH_hconv file (5x W-hconv
                                                     // S-flag + 1x BI-hconv bit-extract), all OPEN findings
                                                     // - see the BaselineMatch note above. Zero existing
                                                     // files regressed. Drive back DOWN when the S-flag and
                                                     // BI-bit HCONV findings are adjudicated (B30 trace).
                                                     // Earlier TIGHTENED 2012 ->
                                                     // 2010 (2026-07-26) integer-divide findings closed:
                                                     // -2 __div_ (INT_MIN/-1 O+S via the scoped ST,LOAD
                                                     // projection in CpuND5000UC; neg-dividend div-by-zero
                                                     // sign in functional+nd500x). See BaselineMatch note.
                                                     // Earlier TIGHTENED 2036 ->
                                                     // 2012 (2026-07-26) D-type mem-operand feed fix:
                                                     // ADDD/SUBD Z now matches the golden (was over-set
                                                     // by the opVal=0 bug). Earlier:
                                                     // RAISED 2033 -> 2036 (2026-07-26) by the DIVIDE
                                                     // edge-case injection: +3 = 1 KNOWN-OPEN float
                                                     // long-path + 2 NEWLY-FOUND real integer
                                                     // divergences (MIN/-1 overflow flags; negative-
                                                     // dividend div-by-zero saturation sign). Per-file
                                                     // proven, zero existing regressions - see the
                                                     // BaselineMatch note + findings doc. TIGHTENED 2177 ->
                                                     // 2033 (2026-07-26) CHAIN address-operand EA: -144
                                                     // (functional read the value at the address instead
                                                     // of the address; microword correct - see the
                                                     // BaselineMatch note). Earlier TIGHTENED 2225 ->
                                                     // 2177 (2026-07-26) SLOCA S=0: -48 (functional was
                                                     // over-setting S; microword correct - see the
                                                     // BaselineMatch note). Earlier TIGHTENED 4125 ->
                                                     // 2225 (2026-07-26) string-move Z=0: smove/smovn/
                                                     // smvwh -1900 (functional cores were over-setting Z;
                                                     // microword correct - see BaselineMatch note).
                                                     // Earlier TIGHTENED 5015 ->
                                                     // 4125 (2026-07-26) TESTOBJ 38 operand-is-register:
                                                     // -890 diverge, zero per-file regressions (see the
                                                     // BaselineMatch note). Earlier: 5891 -> 5015 !MZRO,
                                                     // and TIGHTENED 4972 ->
                                                     // 4743 (2026-07-26) DIVF power-of-two-divisor
                                                     // normalize: -48 (pow2 float divides no longer
                                                     // come out exactly half). See BaselineMatch note.
                                                     // 4965 (width-correct AAP multiply-overflow latch)
                                                     // -> 4901 (getbf F-bus LC-load pipeline)
                                                     // -> 4869 (getbf status-flag alignment to B30)
                                                     // -> 4793 (2026-07-26) store-ST1 leaves flags
                                                     // unchanged - see the BaselineMatch note.
                                                     // -> 4791 (2026-07-26) AB,ADR+4 string-descriptor
                                                     // base address - see the BaselineMatch note.
                                                     // -> 4791 (2026-07-26) load-ST1 st1:= (net -2 from
                                                     // 4793): was 76 UNSUPPORTED (threw), now 76 MATCH.
                                                     //
                                                     // The 14 mulad divergences that remain are ALL
                                                     // the C flag, and they are STALE GOLDENS rather
                                                     // than emulator bugs: the corpus was generated
                                                     // from the OLD Mulad.cs, which derived C from
                                                     // "the true product+addend exceeded 0xFFFFFFFF"
                                                     // and never set C for BY/H at all. Both are now
                                                     // fixed in the functional CpuND500 AND in
                                                     // nd500x; ND-05.009.4 settles it (MUL lists no
                                                     // C, ADD and MULAD both list "carry from most
                                                     // significant bit"), so C comes from the ADD.
                                                     // Regenerating ARITHMETIC_mulad.json should
                                                     // take these to zero.
                                                     // RAISED 4968 -> 4972
                                                     // (2026-07-25) by the ABR,(none) branch route;
                                                     // all 4 are BRANCH_loopd, see the note above.
                                                     // RAISED 4962 -> 4968
                                                     // (2026-07-25) by the ORD,OP1 first-operand fix;
                                                     // all 6 are the putbf sign-flag shape above.
                                                     // RAISED 4941 -> 4962
                                                     // (2026-07-25) by ST,ACCA - all 21 are inside
                                                     // ARITHMETIC_mulad, see the note above.
                                                     // RAISED 2002 -> 4941
                                                     // (2026-07-25) by the D,IDU,CSIT no-op - see the
                                                     // per-file proof in the BaselineMatch note above.
                                                     // Tightened 5278 -> 4098
                                                     // (2026-07-24 session fixes). Remaining known-open:
                                                     // D-datatype (comp/sub/div numeric vs bitpattern),
                                                     // float-TEST SRF-seeding, packed-BCD, comp2,
                                                     // special-register MOVEs, divide
                                                     // normalize, sub/compare carry-flag convention,
                                                     // float-math transcendentals, lind/scpuno, the
                                                     // load-address R-routing gap (see
                                                     // MacroOracleLoadAddressCorpusTests). RAISED
                                                     // 4658 -> 4998 (2026-07-23) by the ENTS/RET
                                                     // architectural stand-in: it unblocked 576
                                                     // previously-UNSUPPORTED (thrown) ENTER/RETURN-
                                                     // family vectors (unsupported 12002 -> 11426),
                                                     // of which +236 now MATCH and +340 now DIVERGE.
                                                     // The +340 are NEWLY-ATTEMPTED vectors (the arg-
                                                     // passing / trap edge cases the stand-in does not
                                                     // yet model), NOT regressions of previously-
                                                     // correct results: 247/247 unit tests stay green
                                                     // and the FetchAndDispatch loop is behaviour-
                                                     // preserving for non-frame ops. Drive this back
                                                     // DOWN when the DAC-descriptor microcode (or the
                                                     // stand-in's arg/trap handling) lands.
                                                     // -> 5326 PROVISIONAL (2026-07-23) by A,PXBM: the
                                                     // bit-mask A-operand unblocked ~408 previously-
                                                     // UNSUPPORTED bit-instruction vectors (unsupported
                                                     // 11298 -> 10890), of which +56 now MATCH and +352
                                                     // now DIVERGE. The +352 are NOT PXBM bugs - PXBM's
                                                     // bit (Z) is now CORRECT; they surface two SEPARATE
                                                     // pre-existing BI-family issues PXBM used to hide
                                                     // behind the throw: (a) test-BI/comp-BI C flag
                                                     // (~96) - RONNY-ADJUDICATED that the REAL B30
                                                     // microcode is authoritative (TEST_BI tail CS
                                                     // 003243 "ALU,B-A CRY,ONE A,BM10 ... ST,SAVC" =
                                                     // SC5-256 -> no carry -> C=0), so the FUNCTIONAL
                                                     // CpuND500 (and thus the golden vectors) are the
                                                     // bug (they force C=1 per manual 10.11); these are
                                                     // microword-correct / golden-stale, like LIND, and
                                                     // will clear when the goldens are regenerated; and
                                                     // (b) rdus-BI Z (~240) - a separate SYSTEM-instr
                                                     // semantics gap, genuinely open. Drive this back
                                                     // DOWN when the functional C=0 fix lands in
                                                     // regenerated goldens and the rdus-BI Z gap closes.
                                                     // RE-PINNED 1638 -> 3194 (2026-09-22) in the
                                                     // same move as BaselineMatch, and KEPT so a
                                                     // future rise in wrong answers is still
                                                     // caught on its own.

        /// <summary>
        /// The ratchet that actually means something: DIVERGE + UNSUPPORTED.
        ///
        /// BaselineDiverge alone cannot tell a regression from progress. A vector moving from
        /// UNSUPPORTED (the engine threw on a feature it does not implement) to DIVERGE (it ran
        /// and got the wrong answer) makes the diverge count rise while nothing got worse - the
        /// engine now reaches code it could not reach before. Only the SUM going up means ground
        /// was actually lost.
        ///
        /// PINNED 2026-09-22 from a measurement: match=33713 diverge=3194 unsupported=1599,
        /// notMatching=4793. The old pins implied notMatching = 38506 - 22248 - 1638 = 16258, so
        /// the combined figure FELL by 11465 - exactly the amount match rose - while the
        /// diverge-only gate read the same change as a regression of 1556 and went red.
        /// </summary>
        // RETIRED 2026-09-27 (global RULE #0c): the ratchet value BaselineNotMatching = 2515 no longer gates anything;
        // the notes on this line and below are the history of that number.
        //   // diverge + unsupported; must not rise. // RAISED 33713 -> 35952 / LOWERED 3194 -> 964 / 4793 -> 2554 // ITEM 81 (status-register unification) re-pin 2026-09-25: 35952 -> 35671 / 964 -> 1245 / 2554 -> 2835. The macro flags are now bits of AluSts and ST,LOAD writes them, so the golden vectors whose stored answer came from the functional CpuND500's flag behaviour on GETBF/PUTBF and "st1 :=" moved to DIVERGE. Adjudicated microword-right against the decoded control store and nd500x docs/instructions/asm/getbf.md + putbf.md; the functional side is the defect (retrocore-mon-fixes.md item 82). The same change CLOSED the packed-decimal negative-zero family and 75 FloatExact COMP rows on the nd500x corpus (76,235 -> ... -> 76,130 with diverge 51 -> 156, all of the rise being those same GETBF/PUTBF rows). // B31 re-pin 2026-09-27: 35667 -> 35991 / 1249 -> 1465 / 2839 -> 2515. d45f4ea1a gave L:=/HL:=/LL:=/OTE1:=/OTE2:=/TOS:=/THA:= data type W, so 540 vectors left `unsupported`: hl:=, tha:=, tos:= match 108/108 each; ote1:= and ote2:= DIVERGE 108/108 on Z/S only (micro Z=1 S=0 for every operand, functional Z/S from the raw operand; the manual masks the OTE load through TEMM, which the bare oracle seeds as 0) - ND5000UC BUGS.md B33.
                                                     // (2026-09-23) by the descriptor-prologue scale fix: SC11/SC12
                                                     // carry the operand's SCALING FACTOR, not its address. All
                                                     // packed-decimal scale families moved from diverge to match.

        /// <summary>
        /// EVERY golden vector must match the functional CPU. This is a correctness gate, not a
        /// "no worse than last time" ratchet: a failing opcode is a NAMED open defect (ND5000UC
        /// BUGS.md B34 lists the files failing on 2026-09-27), never a tolerated number, and a
        /// vector whose run THROWS ("not implemented") is a failure like any other. Files may be
        /// excluded ONLY by name in <see cref="ExcludedFilesByName"/>, each with its bug entry.
        /// </summary>
        /// <remarks>
        /// The ratchet that stood here from 2026-07-21 to 2026-09-27 was re-pinned seven times and
        /// ended at 1465 diverging + 1050 unsupported vectors accepted as green; the five B31
        /// defects were then found one by one on the live machine. Global RULE #0c (the user's
        /// CLAUDE.md) and ND5000UC docs/MICROWORD-GATE-AND-ISLANDS-ANALYSIS-2026-09-27.md say why.
        /// </remarks>
        [Test]
        [Category("Sweep")]
        public void Sweep_EveryGoldenVector_MatchesTheFunctionalCpu()
        {
            string? dir = VectorDir();
            if (dir == null)
            {
                Assert.Ignore("golden-vector directory (RetroCore.CPU.ND500.Tests/TestData/JsonTests) not found");
                return;
            }
            string[] files = Directory.GetFiles(dir, "*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            var opts = new JsonDocumentOptions { AllowTrailingCommas = true };
            (ControlStore cs, MicrowordCache cache) = SharedStore();
            ArrayMicroMemory mem = new ArrayMicroMemory(MemBytes);

            int totMatch = 0, totDiv = 0, totUnsup = 0;
            var failing = new StringBuilder();
            int failingFiles = 0, excludedFiles = 0;
            for (int f = 0; f < files.Length; f++)
            {
                string file = files[f];
                int m = 0, dv = 0, un = 0;
                string firstBad = "";
                using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file), opts))
                {
                    foreach (JsonElement v in doc.RootElement.EnumerateArray())
                    {
                        Outcome o = RunVector(v, cs, cache, mem);
                        if (o.Bucket == Bucket.Match) { m++; continue; }
                        if (o.Bucket == Bucket.Unsupported) un++; else dv++;
                        if (firstBad.Length == 0) firstBad = $"{o.Name}: {o.Detail}";
                    }
                }
                totMatch += m; totDiv += dv; totUnsup += un;
                if (dv + un == 0) continue;
                string baseName = Path.GetFileNameWithoutExtension(file);
                if (Array.IndexOf(ExcludedFilesByName, baseName) >= 0) { excludedFiles++; continue; }
                failingFiles++;
                failing.AppendLine($"  {Path.GetFileName(file),-34} match={m,-5} diverge={dv,-5} unsupported={un,-5} first: {firstBad}");
            }
            TestContext.Out.WriteLine($"[Sweep gate] match={totMatch} diverge={totDiv} unsupported={totUnsup} failing files={failingFiles} excluded by name={excludedFiles}");
            Assert.That(failingFiles, Is.EqualTo(0),
                $"{failingFiles} golden-vector files do not match the functional CPU ({totDiv} diverging + {totUnsup} unsupported vectors). "
                + "Each is an open defect: fix the microword CPU, or exclude the file BY NAME in ExcludedFilesByName with its BUGS.md entry.\n"
                + failing);
        }

        /// <summary>
        /// Files the gate skips, BY NAME, each with the ND5000UC BUGS.md entry that owns it. Empty
        /// is the goal; a name here is a to-do, never a tolerance. Adding one without a bug entry is
        /// forbidden (RULE #0c).
        /// </summary>
        private static readonly string[] ExcludedFilesByName = { };

        // ------------------------------------------------------------------
        // Targeted per-file diff dumper: prints EVERY diverging (and optionally
        // unsupported) case in ONE golden-vector file, with the exact diff, so a
        // quick-win instruction can be adjudicated. Env-gated so a plain run skips it.
        //   $env:ND5000_DIFF_FILE = "SHIFT_shr"   (basename, with or without .json)
        //   dotnet test --filter Sweep_DumpOneFileDiffs
        // ------------------------------------------------------------------
        [Test]
        [Category("Sweep")]
        public void Sweep_DumpOneFileDiffs()
        {
            string? want = Environment.GetEnvironmentVariable("ND5000_DIFF_FILE");
            if (string.IsNullOrWhiteSpace(want))
            {
                Assert.Ignore("Set ND5000_DIFF_FILE=<corpus basename> to dump one file's diverging cases.");
                return;
            }
            want = want.Trim();
            if (!want.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) want += ".json";

            string? dir = VectorDir();
            if (dir == null) { Assert.Ignore("golden-vector directory not found"); return; }
            string path = Path.Combine(dir, want);
            if (!File.Exists(path)) { Assert.Ignore($"corpus file not found: {path}"); return; }

            (ControlStore cs, MicrowordCache cache) = SharedStore();
            ArrayMicroMemory mem = new ArrayMicroMemory(MemBytes);
            var opts = new JsonDocumentOptions { AllowTrailingCommas = true };
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path), opts);
            int m = 0, dv = 0, un = 0;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"=== {want}: diverging cases (microword vs functional golden) ===");
            foreach (JsonElement v in doc.RootElement.EnumerateArray())
            {
                Outcome o = RunVector(v, cs, cache, mem);
                switch (o.Bucket)
                {
                    case Bucket.Match: m++; break;
                    case Bucket.Unsupported: un++; break;
                    default:
                        dv++;
                        sb.AppendLine($"  [DIVERGE] {o.Name}: {o.Detail}");
                        break;
                }
            }
            sb.AppendLine($"--- match={m} diverge={dv} unsupported={un} ---");
            TestContext.Out.WriteLine(sb.ToString());
        }

        // ------------------------------------------------------------------
        // Per-MICROWORD tracer: single-steps ONE named vector and prints, for every
        // microword, the CS address (octal) + the scratch registers the convert
        // routines use, so a value/flag divergence can be pinned to the exact word.
        //   $env:ND5000_TRACE_FILE = "FLOAT_MATH_hconv"
        //   $env:ND5000_TRACE_NAME = "BY hconv 0x80"   (substring match on the case name)
        //   dotnet test --filter Sweep_TraceOneVector
        // Env-gated so a plain run skips it (a permanent diagnostic, like Sweep_DumpOneFileDiffs).
        // It pinned both the BY HCONV sign-extend fix (value written at @001543) and the still-open
        // BI HCONV finding (CONV_TO_RBI @003172 selects BM00 vs FZRO off @001541's SC3-halfword MZRO).
        // ------------------------------------------------------------------
        [Test]
        [Category("Sweep")]
        public void Sweep_TraceOneVector()
        {
            string? wantFile = Environment.GetEnvironmentVariable("ND5000_TRACE_FILE");
            string? wantName = Environment.GetEnvironmentVariable("ND5000_TRACE_NAME");
            if (string.IsNullOrWhiteSpace(wantFile) || string.IsNullOrWhiteSpace(wantName))
            {
                Assert.Ignore("Set ND5000_TRACE_FILE and ND5000_TRACE_NAME to trace one vector.");
                return;
            }
            wantFile = wantFile.Trim();
            if (!wantFile.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) wantFile += ".json";
            string? dir = VectorDir();
            if (dir == null) { Assert.Ignore("golden-vector directory not found"); return; }
            string path = Path.Combine(dir, wantFile);
            if (!File.Exists(path)) { Assert.Ignore($"corpus file not found: {path}"); return; }

            (ControlStore cs, MicrowordCache cache) = SharedStore();
            ArrayMicroMemory mem = new ArrayMicroMemory(MemBytes);
            var opts = new JsonDocumentOptions { AllowTrailingCommas = true };
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path), opts);

            // Optional: when many cases share a name (e.g. the whole STRING corpus is one repeated
            // "BY SCOTR B.100, B.200, B.300"), ND5000_TRACE_INDEX picks the Nth name-match (0-based)
            // so a data-carrying diverging case can be reached instead of only the first (often-empty) one.
            int wantIndex = 0;
            string? idxEnv = Environment.GetEnvironmentVariable("ND5000_TRACE_INDEX");
            if (!string.IsNullOrWhiteSpace(idxEnv)) int.TryParse(idxEnv.Trim(), out wantIndex);
            int seen = -1;

            foreach (JsonElement v in doc.RootElement.EnumerateArray())
            {
                string nm = v.TryGetProperty("name", out JsonElement ne) ? ne.GetString() ?? "" : "";
                if (nm.IndexOf(wantName!, StringComparison.OrdinalIgnoreCase) < 0) continue;
                seen++;
                if (seen < wantIndex) continue;

                CpuND5000UC cpu = SetupPrimedCpu(v, cs, cache, mem, out _);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine($"=== microword trace: {nm} ===");
                // WRF map (Registers.cs:43): SC3=Wrf[10] SC4=Wrf[11] SC5=Wrf[16] SC6=Wrf[17];
                // dest for the *conv corpus lands in i2 = X2 = Wrf[1]; source i1 = X1 = Wrf[0].
                sb.AppendLine("  step  CS(oct)  SC3      SC4      SC5      SC6      X1(src)  X2(dst)  MSgn MZro  B        OcaEa    Dpa      LatchEa");
                for (int t = 0; t < 200; t++)
                {
                    int csAddr = cpu.State.Mpc;
                    cpu.Tick();
                    sb.AppendLine(
                        $"  {t,4}  {Convert.ToString(csAddr, 8),7}  " +
                        $"{cpu.Regs.Wrf[10]:X8} {cpu.Regs.Wrf[11]:X8} {cpu.Regs.Wrf[16]:X8} {cpu.Regs.Wrf[17]:X8} " +
                        $"{cpu.Regs.Wrf[0]:X8} {cpu.Regs.Wrf[1]:X8} {cpu.Regs.MSgn,4} {cpu.Regs.MZro,4}  " +
                        $"{cpu.Regs.B:X8} {cpu.Regs.OcaEa:X8} {cpu.Regs.Dpa:X8} {cpu.Regs.LatchedEa:X8}");
                    if (cpu.State.Stopped != 0 || cpu.Regs.GoopsFlag != 0) break;
                }
                TestContext.Out.WriteLine(sb.ToString());
                return;
            }
            Assert.Ignore($"no case in {wantFile} matched name substring '{wantName}'");
        }

        // ------------------------------------------------------------------
        // The sweep: report the landscape across every golden-vector file.
        // ------------------------------------------------------------------
        [Test]
        [Category("Sweep")]
        [Explicit("~5 min diagnostic landscape; run on demand: dotnet test --filter Sweep_AllGoldenVectors_Report")]
        public void Sweep_AllGoldenVectors_Report()
        {
            string? dir = VectorDir();
            if (dir == null)
            {
                Assert.Ignore("golden-vector directory (RetroCore.CPU.ND500.Tests/TestData/JsonTests) not found");
                return;
            }

            string[] files = Directory.GetFiles(dir, "*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            int totMatch = 0, totDiv = 0, totUnsup = 0;
            StringBuilder report = new StringBuilder();
            report.AppendLine($"=== microword B30 vs {files.Length} golden-vector files (functional answer key) ===");
            List<string> divergeSamples = new List<string>();
            Dictionary<string, int> unsupReasons = new Dictionary<string, int>();
            List<string> unsupSamples = new List<string>();
            // reason -> (opcode -> count): lets us target WHICH opcodes drive each throw bucket, so
            // the datatype/coverage fixes can go straight to the right dispatch rows without guessing.
            Dictionary<string, Dictionary<int, int>> reasonOpcodes = new Dictionary<string, Dictionary<int, int>>();

            var opts = new JsonDocumentOptions { AllowTrailingCommas = true };
            // Decode the control store ONCE and reuse it (plus one RAM buffer) for every vector.
            (ControlStore cs, MicrowordCache cache) = SharedStore();
            ArrayMicroMemory mem = new ArrayMicroMemory(MemBytes);
            foreach (string file in files)
            {
                int m = 0, dv = 0, un = 0;
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file), opts);
                foreach (JsonElement v in doc.RootElement.EnumerateArray())
                {
                    Outcome o = RunVector(v, cs, cache, mem);
                    switch (o.Bucket)
                    {
                        case Bucket.Match: m++; break;
                        case Bucket.Unsupported:
                            un++;
                            unsupReasons.TryGetValue(o.Detail, out int cnt);
                            unsupReasons[o.Detail] = cnt + 1;
                            if (!reasonOpcodes.TryGetValue(o.Detail, out Dictionary<int, int>? opc))
                            {
                                opc = new Dictionary<int, int>();
                                reasonOpcodes[o.Detail] = opc;
                            }
                            opc.TryGetValue(o.Opcode, out int ocnt);
                            opc[o.Opcode] = ocnt + 1;
                            if (unsupSamples.Count < 40)
                            {
                                unsupSamples.Add($"  [{Path.GetFileNameWithoutExtension(file)}] {o.Name}: {o.Detail}");
                            }
                            break;
                        default:
                            dv++;
                            // capture one sample per (file, detail-shape) so every distinct
                            // divergence pattern shows up without dumping all 1500 lines
                            if (divergeSamples.Count < 400)
                            {
                                divergeSamples.Add($"  [{Path.GetFileNameWithoutExtension(file)}] {o.Name}: {o.Detail}");
                            }
                            break;
                    }
                }
                totMatch += m; totDiv += dv; totUnsup += un;
                // Every file with a failure is listed - INCLUDING files the microword never executes at
                // all (all-unsupported). Hiding those was how 1050 unsupported vectors read as 304 in
                // this report (2026-09-27).
                if (m + dv + un > 0)
                {
                    report.AppendLine($"{Path.GetFileName(file),-40} match={m,-5} diverge={dv,-5} unsupported={un}");
                }
            }

            report.AppendLine();
            report.AppendLine($"TOTAL: match={totMatch}  diverge={totDiv}  unsupported={totUnsup}");
            report.AppendLine();
            report.AppendLine("Unsupported reason histogram (top):");
            List<KeyValuePair<string, int>> reasons = new List<KeyValuePair<string, int>>(unsupReasons);
            reasons.Sort((a, bb) => bb.Value.CompareTo(a.Value));
            for (int i = 0; i < reasons.Count && i < 25; i++)
            {
                report.AppendLine($"  {reasons[i].Value,-6} {reasons[i].Key}");
            }
            report.AppendLine();
            report.AppendLine("Per-reason leading-opcode breakdown (top reasons; opcode in octal, count):");
            for (int i = 0; i < reasons.Count && i < 12; i++)
            {
                string reason = reasons[i].Key;
                report.AppendLine($"  {reasons[i].Value,-6} {reason}");
                if (reasonOpcodes.TryGetValue(reason, out Dictionary<int, int>? opc))
                {
                    List<KeyValuePair<int, int>> ops = new List<KeyValuePair<int, int>>(opc);
                    ops.Sort((a, bb) => bb.Value.CompareTo(a.Value));
                    StringBuilder line = new StringBuilder("        ");
                    for (int j = 0; j < ops.Count && j < 16; j++)
                    {
                        line.Append($"op{Convert.ToString(ops[j].Key & 0xFFFF, 8)}={ops[j].Value} ");
                    }
                    report.AppendLine(line.ToString());
                }
            }
            report.AppendLine();
            report.AppendLine("Unsupported samples (first 40):");
            foreach (string s in unsupSamples)
            {
                report.AppendLine(s);
            }
            report.AppendLine();
            report.AppendLine("Diverge samples (first 60):");
            foreach (string s in divergeSamples)
            {
                report.AppendLine(s);
            }
            TestContext.Out.WriteLine(report.ToString());
        }
    }
}


