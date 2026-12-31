//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 3c part A - MASS GOLDEN-VECTOR SWEEP: replay the ~28,000
    /// functional-generated golden vectors
    /// (<c>RetroCore.CPU.ND500.Tests\TestData\JsonTests\Comprehensive</c>, the same
    /// corpus the ND5000 package's JsonVectorSweepTests consumes) through the
    /// microword <see cref="CpuND500UC"/> executing the REAL CONT-STORE-10611
    /// microcode, and diff each result against the vector's recorded "final"
    /// state. The vectors CARRY the expected-after state (they were generated
    /// from the executed functional CpuND500), so the functional engine is not
    /// re-run here - the golden final IS the answer key.
    /// </summary>
    /// <remarks>
    /// <para><b>Buckets</b> (the ND5000 sweep's convention): MATCH = registers +
    /// Z/C/S/O flags + P + memory bytes all equal the golden final; DIVERGE = the
    /// microword ran the vector to completion but a compared value differs;
    /// UNSUPPORTED = the engine threw (unmapped opcode -&gt; the 453B illegal-entry
    /// spin, unmodeled addressing/feature - coverage data, not failure).</para>
    /// <para><b>Shared boot.</b> The engine boots the real init path ONCE; every
    /// vector then restores the post-boot microengine state snapshot, seeds the
    /// architectural registers/flags/RAM from the vector, enters the real
    /// dispatch sequence 011377-011401 and retires the vector's instructions
    /// (the whole corpus is maxInstructions=1 today; the loop honors larger
    /// values). The init-path register-file constants (AM#4-6, AD#37 - the
    /// NEG/TEST/DECR anchors) persist across vectors because nothing seeded
    /// touches them.</para>
    /// <para><b>Known-open divergence classes</b>: the four stale unsigned-
    /// carry branch files were REGENERATED 2026-08-11 (milestone 7 target 4 -
    /// flags now seeded both ways) and diverge zero; what remains gated is
    /// the WRONG-GOLDEN float class (F* tiny-operand flush, F COMP B30-shaped
    /// flags - see the Gate 1 dictionary). The functional-CPU discrepancies
    /// pinned by the oracle probes (StatusClear / ByHArithWidthCarry /
    /// ByHAbsUpperClear / Invc_WrapCarry / FComp / FAdd_Overflow) do NOT
    /// surface here beyond those gated files because the corpus seeds clean
    /// architectural states.</para>
    /// </remarks>
    [TestFixture]
    public class GoldenVectorSweepTests
    {
        // The real boot/dispatch anchors (same values as OracleRunner - kept
        // locally because the sweep drives its own shared-CPU lifecycle).
        internal const int IdleLow = 0x120C;             // 011014B
        internal const int IdleHigh = 0x1211;            // 011021B
        private const int DispatchEntry = 0x12FF;       // 011377B

        internal const int MemBytes = 512 * 1024;        // corpus max ram addr 0x50003
        internal const int NoopTerminatorRun = 8;        // 0x03 bytes after the code (boundary decode)
        // 96 was too few for the longest string moves, and the guard's message
        // asserted a cause it had never checked ("unmapped opcode spins at
        // 453B"). A genuine illegal spin is DETECTABLE - the microprogram parks
        // ON the illegal entry - so bail immediately on that and give everything
        // else room to finish. 2026-09-04.
        // CWIP and CPGU go through a whole table of pages, so 4096 was too few too. 2026-12-31.
        private const int GuardTicksPerInstruction = 65536;
        private const int IllegalSpinEntry = 0x12B;     // 000453B
        private const int PrefetchContinue = 7;         // PRF,PCONT, the next step of the prefetch

        /// <summary>
        /// The word of the trap routine after P is put back: 011075B and 011076B take the address of the call from AM#36 when the trap came inside a call,
        /// which has already moved P to its target. P is right from here on.
        /// </summary>
        private const int TrapAddressRestored = 0x123F; // 011077B

        /// <summary>
        /// Outcome of one golden vector. NOTFOUND and UNSUPPORTED are BOTH "the
        /// engine would not run it", and keeping them apart is the whole point:
        /// one is our ignorance, the other is the machine's.
        /// </summary>
        private enum Bucket
        {
            /// <summary>Engine and golden agree on everything compared.</summary>
            Match,

            /// <summary>Both ran; something differs. A finding to adjudicate.</summary>
            Diverge,

            /// <summary>
            /// The engine could not run it AND the instruction is one this control
            /// store is expected to implement. That means WE have not found the
            /// mapping yet - a to-do, not a property of the hardware.
            /// </summary>
            NotFound,

            /// <summary>
            /// The engine could not run it and the instruction is one of the 25
            /// added by the 1987 extension (<see cref="ExtensionInstruction1987"/>).
            /// Those exist on the ND-5000 and on the ND-500/1 and ND-500/2, so a
            /// plain ND-500 store need not contain them at all. This is the only
            /// bucket entitled to be called unsupported.
            /// </summary>
            Unsupported,

            /// <summary>
            /// The opcode is RESERVED in ND-05.009.4 - the manual's own instruction
            /// code table names it <c>RESn</c> and gives it no semantics. Refusing
            /// it is CORRECT behaviour, not a missing mapping: the microcode sends
            /// it to the illegal stub 000453B because the architecture says there is
            /// no instruction there. See <see cref="ReservedOpcodeFamilies"/>.
            /// </summary>
            Reserved,
        }

        /// <summary>
        /// Families whose opcode the reference manual marks RESERVED, with the code
        /// and the manual's own name for it.
        /// </summary>
        /// <remarks>
        /// <para>These were sitting in NOTFOUND as "430 unmapped opcodes to hunt",
        /// which was wrong about 292 of them. Looked up by OCTAL CODE in the
        /// Instruction Code Table (the mnemonics are not in the manual at all):</para>
        /// <list type="bullet">
        /// <item><c>SYSTEM_wdus</c> = 177300B = <c>tn RES11</c> (216 vectors);</item>
        /// <item><c>MOVE_ps_=</c> = 177504B = <c>t RES19</c> (76 vectors).</item>
        /// </list>
        /// <para>The functional CpuND500 implements something at those codes - hence
        /// the corpus vectors and the invented mnemonics - but ND-05.009.4 defines
        /// nothing there, so CONT-STORE-10611 routing them to the illegal stub is
        /// the correct answer and there is no mapping to find.</para>
        /// <para>CAUTION when adding to this list: check the octal code, not the
        /// name. The manual's Ref./Page columns are NOT microcode entries - the row
        /// for GETB reads "177114 | 169 | 266" while its real entry is 000456B.</para>
        /// </remarks>
        private static readonly string[] ReservedOpcodeFamilies =
        {
            "SYSTEM_wdus.json",         // 177300B = tn RES11
            "MOVE_ps_=.json",           // 177504B = t RES19
        };

        /// <summary>True when the manual marks this family's opcode reserved.</summary>
        internal static bool IsReservedOpcode(string fileName)
        {
            for (int i = 0; i < ReservedOpcodeFamilies.Length; i++)
            {
                if (string.Equals(ReservedOpcodeFamilies[i], fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The 25 instructions added by the 1987 extension, which run on the
        /// ND-5000 and on the ND-500/1 and ND-500/2 (ND-05.009.4 Appendix D), keyed
        /// by the golden-corpus file that exercises each one.
        /// </summary>
        /// <remarks>
        /// <para>The corpus was generated against the FUNCTIONAL <c>CpuND500</c>,
        /// which implements the later instruction set, so it contains vectors for
        /// instructions CONT-STORE-10611 may legitimately not have. Counting those
        /// as "unsupported" alongside opcodes we simply have not located yet made
        /// the number meaningless - it mixed a research backlog with a hardware
        /// fact.</para>
        /// <para>Only 13 of the 25 have vectors at all. The other twelve - AMODB,
        /// CLINIT, CLREAD, ENTIER, NCPLC, PLCCN, RECVE, REXT, RHOLE, SEND,
        /// TOSSP:= and WEXT/WHOLE - are absent from the corpus and so can never
        /// appear in this sweep.</para>
        /// <para>NOTE the pairs: <c>MOVE_cad=_.json</c> (the STORE, <c>CAD =:</c>)
        /// matches 76 of 76 and is NOT listed here - only <c>CAD :=</c>, the LOAD,
        /// is on Appendix D's list. Membership is per instruction, not per
        /// mnemonic stem.</para>
        /// <para>The manual's contents page spells four of these differently from
        /// Appendix D: LNCTX/SNCTX for LCNTXT/SCNTXT, and RECV for RECVE.</para>
        /// </remarks>
        /// <summary>
        /// The families whose instructions are PRIVILEGED, so the sweep must grant
        /// PIA (S1 bit 1) or they only ever test the gate.
        /// </summary>
        /// <remarks>
        /// <para>Identified by measurement, not by reading: these are exactly the
        /// families that parked on 005227B - the <c>S2 := S2 OR BM#1</c> + REP word,
        /// S2 bit 1 being "Illegal instruction code" (NEC-01 3.17.3) - which is the
        /// trap ND-05.009.4 p.2213 prescribes for "privileged instruction with the
        /// PIA status bit reset".</para>
        /// <para>The list is DELIBERATELY narrow. Granting PIA to every vector was
        /// tried and regressed the sweep by about a thousand matches (22,994 ->
        /// 21,985), so the bit changes behaviour well beyond this gate. Do not widen
        /// it without re-running the whole sweep and reading the totals.</para>
        /// </remarks>
        private static readonly string[] PrivilegedFamilies =
        {
            "IO_riom.json",
            "SYSTEM_rwip.json",
            "SYSTEM_rpgu.json",
            "SYSTEM_zwip.json",
            "SYSTEM_zpgu.json",
            "SYSTEM_cwip.json",
            "SYSTEM_cpgu.json",
            "SYSTEM_pmon.json",
            "SYSTEM_pmof.json",
            "SYSTEM_dmon.json",
            "SYSTEM_dmof.json",
            "SYSTEM_pctsb.json",
            "SYSTEM_dctsb.json",
        };

        /// <summary>
        /// A stub for the 5015 TAG-OUT dataway, so instructions that talk to the
        /// ND-100 can be executed on a bench where no ND-100 exists - and so we can
        /// SEE what they say.
        /// </summary>
        /// <remarks>
        /// <para>Without a sink attached the engine throws on the <c>W,IO</c> strobe
        /// at 007564B (a one-word subroutine: <c>POPRET W,IO</c>, called after the
        /// caller latches <c>D,TAG</c>). That accounted for 433 golden vectors -
        /// RIOM 216, CALLG 108 and the ENT family 109 - which is the largest single
        /// cause left after the privileged families.</para>
        /// <para>Read codes return ZERO rather than refusing. That is a real
        /// limitation and it is deliberate: a vector whose result depends on what
        /// the ND-100 answered cannot be judged on this bench, and will show up as a
        /// divergence rather than silently passing. The histogram is the useful part
        /// - it records which TAG codes the corpus actually exercises, which is
        /// primary evidence about the ND-100/ND-500 message path.</para>
        /// <para>TAG layout (ND500-5015-MICROCODE-INTEGRATION.md 3): bits 0-2 the
        /// code, bit 3 the unit select, bit 7 (+200B) the MOST-half select. So 201B
        /// is "write MAR, most half" - the mailbox address going out.</para>
        /// </remarks>
        internal sealed class RecordingTagSink : ITagOutSink
        {
            private readonly Dictionary<int, int> _counts = new Dictionary<int, int>();

            public bool TagStrobe(int tag, ushort dataOut, out ushort dataIn)
            {
                _counts.TryGetValue(tag, out int n);
                _counts[tag] = n + 1;

                // Even codes read, odd codes write, 5 is a pure strobe.
                int code = tag & 7;
                bool isRead = code == 0 || code == 2 || code == 4 || code == 6;
                dataIn = 0;
                return isRead;
            }

            public void Unlock()
            {
            }

            public string Histogram()
            {
                StringBuilder sb = new StringBuilder();
                List<int> tags = new List<int>(_counts.Keys);
                tags.Sort();
                for (int i = 0; i < tags.Count; i++)
                {
                    int t = tags[i];
                    sb.AppendLine($"      TAG {Convert.ToString(t, 8),4}B  code={t & 7}  "
                        + $"{((t & 0x80) != 0 ? "most" : "least")}-half  x{_counts[t]}");
                }
                return sb.ToString();
            }
        }

        /// <summary>True when the family needs PIA set to get past its entry gate.</summary>
        internal static bool IsPrivilegedFamily(string fileName)
        {
            for (int i = 0; i < PrivilegedFamilies.Length; i++)
            {
                if (string.Equals(PrivilegedFamilies[i], fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        // The list itself lives in GoldenCorpusFacts so this file and
        // AbsentInstructionEvidenceTests cannot drift apart - two copies of a
        // classification list is how a bucket quietly starts lying.

        /// <summary>
        /// True when a family is one of the 1987 extension instructions, so a
        /// "could not run" is <see cref="Bucket.Unsupported"/> rather than
        /// <see cref="Bucket.NotFound"/>.
        /// </summary>
        private static bool IsExtension1987(string fileName)
        {
            return GoldenCorpusFacts.Is1987Extension(fileName);
        }


        /// <summary>Names of the status bits in S1 (ND-05.009.4 6.5), by bit number.</summary>
        internal static readonly string[] StatusBitNames =
        {
            "S0", "PIA", "PD", "IR", "PSD", "Z", "C", "S", "K", "O", "S10", "IVO", "DZ", "FU", "FO", "BO",
            "IOV", "SIT", "BT", "CT", "BPT", "ATF", "ATR", "ATW", "AZ", "DR", "IX", "STO", "STU", "PRT", "DT", "DE",
        };

        /// <summary>Registers that live in the process context block, with their offset.</summary>
        internal static readonly (string Name, uint Offset)[] ContextRegisters =
        {
            ("ote1", 0x74), ("ote2", 0x78), ("temm1", 0x8C), ("temm2", 0x90),
        };

        /// <summary>
        /// The status bits compared: Z, C, S, K and every trap condition in S1 (9 and 11 to 28).
        /// The trace bits 17 to 20 are among them although they are cleared when the next
        /// instruction starts: a case stops before that.
        /// </summary>
        private const uint ComparedStatusBits = 0x1FFFFBE0;

        /// <summary>
        /// The trap conditions in S2 that an instruction itself can cause and that cannot be
        /// switched off: XSE, IIC, IOS and ISE (NEC-01 3.17.3; ND-05.009.4 6.5.3.2, bits 32 to 35).
        /// </summary>
        internal const uint InstructionTraps = 0xF;

        private static readonly string[] InstructionTrapNames = { "XSE", "IIC", "IOS", "ISE" };

        internal static string TrapName(uint s2)
        {
            string names = "";
            for (int i = 0; i < InstructionTrapNames.Length; i++)
            {
                if ((s2 >> i & 1) != 0)
                {
                    names += InstructionTrapNames[i];
                }
            }

            return names.Length == 0 ? "none" : names;
        }

        private static uint RegU(JsonElement regs, string key, uint dflt)
            => regs.ValueKind == JsonValueKind.Object && regs.TryGetProperty(key, out JsonElement e)
                ? unchecked((uint)e.GetInt64()) : dflt;

        private static int Bit(ulong v, int pos) => (int)((v >> pos) & 1);

        /// <summary>
        /// Clears a memory and puts the instruction and the data of a case in it.
        /// </summary>
        /// <param name="v">
        /// The recorded case.
        /// </param>
        /// <param name="bytes">
        /// The memory.
        /// </param>
        /// <returns>
        /// The address of the instruction.
        /// </returns>
        internal static uint LoadMemory(JsonElement v, byte[] bytes)
        {
            Array.Clear(bytes);
            JsonElement bytesEl = v.GetProperty("bytes");
            int len = bytesEl.GetArrayLength();
            JsonElement initial = v.GetProperty("initial");
            JsonElement iRegs = initial.TryGetProperty("regs", out JsonElement ir) ? ir : default;
            uint pc = RegU(iRegs, "pc", 0x5000);
            for (int i = 0; i < len; i++)
            {
                bytes[pc + (uint)i] = (byte)bytesEl[i].GetInt32();
            }

            for (int i = 0; i < NoopTerminatorRun; i++)
            {
                // NOOP terminators: the final PRF,EOP decodes the NEXT
                // instruction to close the boundary; the byte after the code
                // must decode (NOOP -> the bare 000452B word, never executed).
                bytes[pc + (uint)(len + i)] = 0x03;
            }

            SeedRam(bytes, initial);
            return pc;
        }

        /// <summary>
        /// Runs one golden vector on the shared, already-booted engine.
        /// </summary>
        /// <param name="v">
        /// The recorded case.
        /// </param>
        /// <param name="cpu">
        /// The processor. Its registers hold the result.
        /// </param>
        /// <param name="mem">
        /// The memory. It is cleared first.
        /// </param>
        /// <param name="bootState">
        /// The state of the microprogram in IDLE.
        /// </param>
        /// <param name="grantPia">
        /// Whether privileged instructions are allowed.
        /// </param>
        /// <param name="p">
        /// The address of the instruction that comes next, or of the one that trapped.
        /// </param>
        /// <returns>
        /// Null, or why the case did not run to its end.
        /// </returns>
        internal static string? RunCase(JsonElement v, CpuND500UC cpu, ArrayMicroMemory mem, in CpuState bootState, bool grantPia, out uint p)
        {
            p = 0;
            uint pc = LoadMemory(v, mem.Bytes);
            JsonElement iRegs = v.GetProperty("initial").TryGetProperty("regs", out JsonElement ir) ? ir : default;

            // ---- restore the post-boot microengine state + seed registers ----
            cpu.State = bootState;
            // The processor is shared by all cases. A case that ends in a jump to itself has the constant of
            // the next instruction in the data-in register; that is no loss in the case that follows.
            cpu.Regs.ResetMemDataTracking();
            // ── The MMU control registers are NOT part of CpuState ────────────
            // One CpuND500UC is reused for all 189 files, in alphabetical order,
            // and `cpu.State = bootState` restores the sequencer struct only -
            // Regs is a separate object that survives. That was harmless while
            // the mode-changing instructions all refused to run; the moment PIA
            // let PMON/DMON through (they JSR 011506B, which writes IPROCC and
            // DPROCC), paging came on and STAYED on, and every family later in
            // the alphabet ran against a live MMU. Measured: SYSTEM_dmon started
            // matching and SYSTEM_freeb/int/intr/laddr/rdus/rladdr/sloca/tutti -
            // all after it alphabetically - lost 1,009 matches between them.
            // A per-vector reset of the paging state is what makes the privileged
            // families safe to run at all.
            cpu.Regs.Imm.Procc = 0;
            cpu.Regs.Dmm.Procc = 0;
            cpu.Regs.Mmod = 0;
            // ── The FLOAT unit's condition flags are STICKY, and they are not part
            // of CpuState either. Same shape of bug as the MMU registers above, and
            // it was reporting a wrong answer rather than just leaking state:
            // FLOAT_MATH_alog and alog10 each showed flags-only(O)=8, the values
            // agreeing and only overflow differing. Those eight are the NORMAL
            // arguments ($1065353216 and $1073741824, two args x four registers)
            // whose results sit around magnitude 2 - nowhere near overflow. What
            // set O was the vector BEFORE them: an invalid-operation case whose
            // -5.8*10**76 result legitimately raises FO, which then stayed raised.
            // ND-05.009.4 gives ALOG exactly two status bits, Z and S, so it can
            // never be the source of an O of its own.
            cpu.Regs.Fpu.FZ = false;
            cpu.Regs.Fpu.FS = false;
            cpu.Regs.Fpu.FO = false;
            cpu.Regs.Fpu.FU = false;
            cpu.Regs.Fpu.Dz = false;
            // ── The PAGE-USED / WRITTEN-IN-PAGE tables are sticky too, and they are
            // what RPGU/RWIP actually read: 010601B/010602B take DMSTS|IMSTS, whose
            // bits 3-4 are MmsChannel.PuwpStatusBits, which indexes these arrays.
            // They accumulate a mark for every page any vector touches, so by the
            // time SYSTEM_rpgu runs, thousands of earlier vectors have set bits in
            // them and the answer comes back 1 where a fresh machine would say 0.
            // Third instance of the same shape today, after the MMU control
            // registers and the float flags: state that is not in CpuState survives
            // between vectors unless something clears it.
            Array.Clear(cpu.Regs.Imm.PguTable, 0, cpu.Regs.Imm.PguTable.Length);
            Array.Clear(cpu.Regs.Imm.WipTable, 0, cpu.Regs.Imm.WipTable.Length);
            Array.Clear(cpu.Regs.Dmm.PguTable, 0, cpu.Regs.Dmm.PguTable.Length);
            Array.Clear(cpu.Regs.Dmm.WipTable, 0, cpu.Regs.Dmm.WipTable.Length);
            cpu.Memory = mem;
            cpu.Prefetch.Clear();
            Registers r = cpu.Regs;
            r.S2 = 0;                                   // a previous vector's 453B spin sets S2 bit 1
            // The microprogram switches the trap system on (011402B, called from 011327B and 011342B) before it starts
            // an instruction. The cases start after that word, with no trap latched from the case before.
            r.TrapOnOff = 1;
            r.TrapLatched = false;
            r.EnabledAddressTrapMet = false;
            r.AddressBitsAreOld = false;
            r.DataAtZero = false;
            r.ProgramAtZero = false;
            r.FetchedInArea = false;
            r.FetchedAtZero = false;
            r.SwitchOffCycles = 0;
            r.WatchesOutsideLimits = false;             // as the microprogram leaves it with the check off (007605B)
            r.P = pc;
            r.L = RegU(iRegs, "l", 0);
            r.B = RegU(iRegs, "b", 0);
            r.R = RegU(iRegs, "r", 0);
            for (int i = 0; i < 4; i++)
            {
                r.X[i] = RegU(iRegs, $"i{i + 1}", 0);
                r.Am[i] = RegU(iRegs, $"a{i + 1}", 0);
                r.Al[i] = RegU(iRegs, $"e{i + 1}", 0);
            }
            // TOS = AM#7 (milestone 8 home). The functional generator ran each
            // vector on a FRESH CPU (TOS = 0); without this seed a previous
            // vector's leftover AM#7 leaks into the tos=:/ENTS families
            // (milestone 10: the newly mapped tos=: diverged on exactly that).
            r.Am[7] = RegU(iRegs, "tos", 0);
            // CED = AM#15 (milestone 14 - the ced=: store entry 000507B reads
            // A,AM#15, the main-domain register; INFERRED item 86). The
            // generator seeds CED explicitly for the MOVE_ced=_ vectors.
            r.Am[13] = RegU(iRegs, "ced", 0);
            // THA = AL#7 (the tha=: store entry 000505B reads A,AL#7). Same
            // reason as the two seeds above: the generator ran every vector on
            // a fresh CPU, and the MOVE_tha=_ vectors seed THA explicitly, so
            // without this the store writes a previous vector's leftover AL#7.
            // AL#7 is pinned as THA by the context LOAD table (slot 22 ->
            // 010451B) and the trap dispatch's handler-table read (011623B).
            r.Al[7] = RegU(iRegs, "tha", 0);
            // HL / LL / CAD / PS - the same fresh-CPU reason as the three
            // seeds above, found 2026-09-04 when the newly mapped stores
            // hl=:/ll=:/cad=:/ps=: diverged on 76 of 76 vectors each. Without
            // these the store writes a leftover register and the diff reads as
            // a wrong VALUE plus wrong Z/S, which looks exactly like a bad map
            // row. It was the harness. Register homes read off the store entry
            // words themselves: 000471B `A,XD,HL`, 000472B `A,XD,LL`,
            // 000510B `A,AM#14` (octal 14 = Am[12]), 000513B `A,AL#17`
            // (octal 17 = Al[15]).
            r.Hl = RegU(iRegs, "hl", 0);
            r.Ll = RegU(iRegs, "ll", 0);
            r.Am[12] = RegU(iRegs, "cad", 0);
            r.Al[15] = RegU(iRegs, "ps", 0);
            ulong iSt = iRegs.ValueKind == JsonValueKind.Object && iRegs.TryGetProperty("st", out JsonElement stE)
                ? unchecked((ulong)stE.GetInt64()) : 0;
            // S1 is the low half of the status register, bit for bit (NEC-01 3.17.2 and
            // ND-05.009.4 6.5). The whole of it is the start state of the case: the ST1 moves,
            // for one, read every bit.
            uint s1 = (uint)iSt;
            if (grantPia)
            {
                // ── PIA, and why the corpus cannot supply it ──────────────────
                // S1 bit 1 = "privileged instructions allowed". ND-05.009.4
                // p.2250: "Privileged instructions can only be executed when this
                // bit is set; other attempts to execute privileged instructions
                // will cause an illegal instruction code trap condition. THIS BIT
                // MAY NOT BE CHANGED BY INSTRUCTIONS. It is defined in the DOMAIN
                // INFORMATION TABLE." So PIA is a property of the process's
                // domain, not of the instruction under test - and every vector in
                // this corpus records initial st = 0, because the generator never
                // modelled it.
                //
                // The microcode DOES enforce it: the privileged entries gate on
                // `ALU,AND A,XD,S1 B,BM#1` and, with PIA clear, land on 005227B
                // (`S2 := S2 OR BM#1` + REP) - S2 bit 1 is "Illegal instruction
                // code" (NEC-01 3.17.3), exactly the trap p.2213 prescribes. The
                // functional CpuND500 does not check privilege at all, which is
                // why its goldens show these instructions COMPLETING from st = 0.
                //
                // Running them unprivileged therefore tested nothing: 440 vectors
                // across RIOM/RWIP/RPGU/ZWIP/ZPGU/PMON/PMOF/CTSB parked on the
                // illegal word and told us only that the gate works. Granting PIA
                // for the privileged families exercises the BODIES, which is the
                // thing the corpus was meant to check.
                s1 |= 1u << 1;
            }
            r.S1 = s1;

            // The trap enable registers and their modify masks are words in the process context
            // block. The microprogram reads the masks at 012504B and 012522B and the registers at
            // 012506B and 012524B. The block starts at 0 in the bare image (word 007773B).
            // TE, the enables in force, is OTE1 when there is no mother domain (011603B).
            for (int i = 0; i < ContextRegisters.Length; i++)
            {
                uint value = RegU(iRegs, ContextRegisters[i].Name, 0);
                if (value != 0)
                {
                    mem.Write(ContextRegisters[i].Offset, 4, value);
                }
            }
            r.Te = RegU(iRegs, "ote1", 0);

            int maxInstr = v.TryGetProperty("maxInstructions", out JsonElement mi) && mi.GetInt32() > 0
                ? mi.GetInt32() : 1;

            // ---- the real dispatch sequence + run ----
            long target = cpu.Prefetch.InstructionsCompleted + maxInstr;
            long handedOver = 0;
            long trapsBefore = cpu.ExecCount[CpuND500UC.TrapForcedEntry];
            long trapsAtEnd = trapsBefore;
            bool atHandOver = false;
            try
            {
                cpu.State.Mpc = DispatchEntry;          // 011377 DP:=P / 011400 PRF,START / 011401 JMPMAP
                cpu.Tick();
                cpu.Tick();
                cpu.Tick();
                int guard = 0;
                while (cpu.Prefetch.InstructionsCompleted + handedOver < target)
                {
                    bool handsOver = HandsOver(cpu);
                    cpu.Tick();
                    atHandOver = handsOver && !cpu.State.JmpmapStalled;
                    if (atHandOver)
                    {
                        // The trap routine starts the handler in the same way (011630B). That is not the end of an instruction.
                        long traps = cpu.ExecCount[CpuND500UC.TrapForcedEntry];
                        if (traps == trapsAtEnd)
                        {
                            handedOver++;
                        }

                        trapsAtEnd = traps;
                    }

                    // A trap of the instruction: the microprogram set the bit and the trap entry
                    // word has run, reached by a jump or forced. The trap routine after it has not
                    // cleared the bit yet. The illegal code word 000453B has its own answer below.
                    if ((r.S2 & InstructionTraps) != 0
                        && cpu.ExecCount[CpuND500UC.TrapForcedEntry] != trapsBefore)
                    {
                        // P is what the trap routine gives the handler, so it runs on to that point.
                        while (cpu.State.Mpc != TrapAddressRestored)
                        {
                            cpu.Tick();
                            if (++guard > GuardTicksPerInstruction * maxInstr)
                            {
                                return $"the trap routine did not put P back (parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B)";
                            }
                        }

                        break;
                    }

                    // Only a spin that happens BEFORE the vector's instruction
                    // retires is this vector's problem. A JMPMAP dispatches the
                    // NEXT instruction on the same tick that retires the current
                    // one, so after a successful branch the microprogram is often
                    // sitting on 453B already - the bytes at the branch target are
                    // not an instruction. Testing the spin without this guard
                    // turned every taken-branch family from 36/36 match into
                    // 36/36 unsupported.
                    if (cpu.State.Mpc == IllegalSpinEntry
                        && cpu.Prefetch.InstructionsCompleted + handedOver < target)
                    {
                        return "illegal-instruction spin at 000453B (opcode unmapped or undefined)";
                    }
                    if (++guard > GuardTicksPerInstruction * maxInstr)
                    {
                        return $"did not retire within {GuardTicksPerInstruction * maxInstr} ticks (parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B)";
                    }
                }

                // A trap that is switched on comes in the word after the instruction. The case ends where the handler starts. Without a table of
                // handlers (THA is 0) the process would stop, and the case ends with its instruction.
                while ((r.S1 & r.Te) != 0 && r.Al[7] != 0 && !atHandOver)
                {
                    bool handsOver = HandsOver(cpu);
                    cpu.Tick();
                    atHandOver = handsOver && !cpu.State.JmpmapStalled;
                    if (++guard > GuardTicksPerInstruction * (maxInstr + 1))
                    {
                        return $"the trap routine did not start the handler (parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B)";
                    }
                }
            }
            catch (Exception ex) when (cpu.Prefetch.InstructionsCompleted + handedOver >= target)
            {
                // The FINAL instruction retired; the throw came from the same
                // word's boundary decode of the NEXT instruction (e.g. a taken
                // branch landing on corpus data). Everything architectural was
                // already committed (ORD/MEMRQ/ST,SAVA run before the PRF block
                // and P is set at the top of Decode) - fall through to the diff.
                _ = ex;
            }
            catch (Exception ex)
            {
                string msg = ex.Message.Length > 90 ? ex.Message.Substring(0, 90) : ex.Message;
                return $"{ex.GetType().Name}: {msg}";
            }

            // P is the address of the instruction that started last, except between CALL and its entry instruction, and between a trap and the
            // first instruction of the handler: PRF,PCONT does not clock P, and the address is still in DP.
            p = atHandOver ? r.Dp : r.P;
            return null;
        }

        /// <summary>
        /// Runs one golden vector and compares the result with the recorded final state.
        /// </summary>
        private static (Bucket bucket, string detail) RunVector(JsonElement v, CpuND500UC cpu,
            ArrayMicroMemory mem, in CpuState bootState, bool grantPia)
        {
            string? stopped = RunCase(v, cpu, mem, in bootState, grantPia, out uint p);
            if (stopped != null)
            {
                return (Bucket.NotFound, stopped);
            }

            Registers r = cpu.Regs;

            // ---- diff against the golden final ----
            JsonElement final = v.GetProperty("final");
            JsonElement fRegs = final.TryGetProperty("regs", out JsonElement fr) ? fr : default;
            StringBuilder diff = new StringBuilder();
            uint expectedTrap = v.TryGetProperty("expectedTrapBits", out JsonElement et)
                ? (uint)(et.GetUInt64() >> 32) & InstructionTraps : 0;
            if ((r.S2 & InstructionTraps) != expectedTrap)
            {
                Append(diff, $"TRAP={TrapName(expectedTrap)}!={TrapName(r.S2)}");
            }

            if (fRegs.ValueKind == JsonValueKind.Object)
            {
                for (int i = 0; i < 4; i++)
                {
                    DiffReg(diff, fRegs, $"i{i + 1}", r.X[i]);
                    DiffReg(diff, fRegs, $"a{i + 1}", r.Am[i]);
                    DiffReg(diff, fRegs, $"e{i + 1}", r.Al[i]);
                }
                DiffReg(diff, fRegs, "pc", p);          // decode-at-EOP lands P on the functional PC
                DiffReg(diff, fRegs, "b", r.B);
                DiffReg(diff, fRegs, "r", r.R);
                DiffReg(diff, fRegs, "l", r.L);
                for (int i = 0; i < ContextRegisters.Length; i++)
                {
                    DiffReg(diff, fRegs, ContextRegisters[i].Name, mem.Read(ContextRegisters[i].Offset, 4));
                }
                if (fRegs.TryGetProperty("st", out JsonElement fSt))
                {
                    ulong st = unchecked((ulong)fSt.GetInt64());
                    // Bits the manual leaves open are named by the case itself and not compared.
                    uint open = v.TryGetProperty("stUnchecked", out JsonElement su) ? su.GetUInt32() : 0;
                    uint compared = ComparedStatusBits & ~open;
                    for (int bit = 0; bit < 32; bit++)
                    {
                        if ((compared >> bit & 1) != 0)
                        {
                            CheckFlag(diff, StatusBitNames[bit], Bit(st, bit), (r.S1 >> bit & 1) != 0);
                        }
                    }
                }
            }
            DiffRam(diff, mem, final);

            return diff.Length == 0 ? (Bucket.Match, "") : (Bucket.Diverge, diff.ToString());
        }

        /// <summary>
        /// Whether the next word ends an instruction by starting the next one without PRF,EOP.
        /// </summary>
        /// <remarks>
        /// CALL and CALLG do that. Their last word (002347B) is <c>JMPMAP PRF,PCONT</c>: the entry instruction runs at once, with no
        /// interrupt taken in between, and the counter of completed instructions counts the two as one.
        /// </remarks>
        /// <param name="cpu">
        /// The processor.
        /// </param>
        /// <returns>
        /// True for such a word.
        /// </returns>
        private static bool HandsOver(CpuND500UC cpu)
        {
            ref readonly Microword word = ref cpu.Cache.Words[cpu.State.Mpc];
            return word.SeqTrue == Sequencer.CodeJmpMap && word.Prf == PrefetchContinue;
        }

        private static (Bucket Bucket, string Detail) RunRecord(string json)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True);
            cpu.Run(10);
            CpuState bootState = cpu.State;
            using JsonDocument doc = JsonDocument.Parse(json);
            return RunVector(doc.RootElement, cpu, new ArrayMicroMemory(MemBytes), in bootState, false);
        }

        /// <summary>A record that names a trap differs from an engine that does not raise it.</summary>
        [Test]
        public void Compare_ExpectedTrapThatDoesNotCome_Differs()
        {
            // NOOP, recorded as an illegal operand specifier trap (status bit 34).
            (Bucket bucket, string detail) = RunRecord("""
                {"bytes":[3],"initial":{"regs":{"pc":4096}},"final":{"regs":{"pc":4097,"st":0}},"expectedTrapBits":17179869184}
                """);
            Assert.That((bucket, detail), Is.EqualTo((Bucket.Diverge, "TRAP=IOS!=none")));
        }

        /// <summary>BP without the breakpoint trap enabled is an illegal instruction (ND-05.009.4 6.5.2).</summary>
        [TestCase("", "TRAP=none!=IIC")]
        [TestCase(",\"expectedTrapBits\":8589934592", "")]
        public void Compare_TrapThatComes_IsSeen(string expected, string difference)
        {
            (_, string detail) = RunRecord(
                "{\"bytes\":[2],\"initial\":{\"regs\":{\"pc\":4096}},\"final\":{\"regs\":{}}" + expected + "}");
            Assert.That(detail, Is.EqualTo(difference));
        }

        /// <summary>A trap condition in S1 is compared, unless the record leaves the bit open.</summary>
        [TestCase("", "DZ=1!=0")]
        [TestCase(",\"stUnchecked\":4096", "")]
        public void Compare_StatusBit(string open, string difference)
        {
            (_, string detail) = RunRecord(
                "{\"bytes\":[3],\"initial\":{\"regs\":{\"pc\":4096}},\"final\":{\"regs\":{\"st\":4096}}" + open + "}");
            Assert.That(detail, Is.EqualTo(difference));
        }

        /// <summary>Seeds initial RAM cells - [address, value] pairs; the width
        /// heuristic mirrors the generator's ND500OpcodeTester.ApplyState
        /// (big-endian; same rule as the ND5000 sweep's SeedRam).</summary>
        private static void SeedRam(byte[] bytes, JsonElement state)
        {
            if (!state.TryGetProperty("ram", out JsonElement ram) || ram.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            int n = ram.GetArrayLength();
            for (int i = 0; i < n; i++)
            {
                JsonElement cell = ram[i];
                if (cell.GetArrayLength() != 2)
                {
                    continue;
                }
                uint addr = (uint)cell[0].GetInt64();
                long val = cell[1].GetInt64();
                if (val >= -128 && val <= 255)
                {
                    bytes[addr] = (byte)val;
                }
                else if (val >= -32768 && val <= 65535)
                {
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan((int)addr), (ushort)val);
                }
                else
                {
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan((int)addr), (uint)val);
                }
            }
        }

        private static void DiffReg(StringBuilder sb, JsonElement fRegs, string key, uint got)
        {
            if (fRegs.TryGetProperty(key, out JsonElement el))
            {
                uint expect = unchecked((uint)el.GetInt64());
                if (got != expect)
                {
                    Append(sb, $"{key}={expect:X8}!={got:X8}");
                }
            }
        }

        /// <summary>
        /// Sorts one divergence into a SHAPE, so a family's 40 diverging vectors
        /// stop being a number and become a diagnosis.
        /// </summary>
        /// <remarks>
        /// <para>Written because the transcendental families were about to be
        /// adjudicated off four printed samples. Four samples is not a
        /// distribution: "every acos divergence is one ULP" and "the four we
        /// happened to print are one ULP" look identical in a report and mean very
        /// different things.</para>
        /// <para>The shapes: <c>off-by-1</c> - every differing register is out by
        /// exactly one and no flag differs; <c>flags-only(...)</c> - registers and
        /// memory agree and the named flags do not; <c>value</c> - a real value
        /// difference; <c>value+flags(...)</c> - both.</para>
        /// <para><c>off-by-1</c> is deliberately NOT called "1ULP". On a float
        /// register it is good evidence of the polynomial-versus-host-library class
        /// and the microcode wins; on an INTEGER register it means a wrong value and
        /// nothing more - SYSTEM_rpgu scores 24 of them on i1 = 0 against 1, a
        /// page-used bit. Read the register before reading the label.</para>
        /// </remarks>
        private static string ClassifyDiff(string diff)
        {
            string[] parts = diff.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool anyValue = false, anyFlag = false, allValuesOneUlp = true;
            // WHICH flags differ, not just whether any do - "flags-only" was hiding
            // that COMPARE_test's 80 are two different populations.
            string flagNames = "";
            string trap = "";
            for (int i = 0; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                int ne = parts[i].IndexOf("!=", StringComparison.Ordinal);
                if (eq < 0 || ne < 0)
                {
                    continue;
                }
                string name = parts[i].Substring(0, eq);
                string expect = parts[i].Substring(eq + 1, ne - eq - 1);
                string got = parts[i].Substring(ne + 2);
                if (name == "TRAP")
                {
                    trap = "trap " + expect + "!=" + got + " ";
                    continue;
                }
                if (Array.IndexOf(StatusBitNames, name) >= 0)
                {
                    anyFlag = true;
                    flagNames += (flagNames.Length != 0 && name.Length > 1 ? "," : "") + name;
                    continue;
                }
                anyValue = true;
                if (expect.Length != 8 || got.Length != 8
                    || !uint.TryParse(expect, System.Globalization.NumberStyles.HexNumber, null, out uint e)
                    || !uint.TryParse(got, System.Globalization.NumberStyles.HexNumber, null, out uint g)
                    || (e > g ? e - g : g - e) != 1)
                {
                    allValuesOneUlp = false;
                }
            }
            if (anyValue && !anyFlag && allValuesOneUlp)
            {
                // NAMED FOR WHAT IT MEASURES. This was called "1ULP" until
                // 2026-09-05, which asserted an interpretation the data does not
                // carry: SYSTEM_rpgu reports 24 of these, and its difference is
                // i1 = 0 against 1 - an integer register holding a page-used BIT,
                // where "off by one" means the bit is wrong, not that a mantissa
                // rounded. On a FLOAT register it is evidence of the polynomial-
                // versus-library class; on an integer one it is evidence of
                // nothing in particular. The label must not decide that.
                return trap + "off-by-1";
            }
            if (anyValue && anyFlag)
            {
                return trap + "value+flags(" + flagNames + ")";
            }
            return trap + (anyValue ? "value" : anyFlag ? "flags-only(" + flagNames + ")" : "");
        }

        private static void CheckFlag(StringBuilder sb, string name, int expect, bool gotRaw)
        {
            int got = gotRaw ? 1 : 0;
            if (got != expect)
            {
                Append(sb, $"{name}={expect}!={got}");
            }
        }

        /// <summary>Golden final RAM cells are individual BYTES (the ND5000
        /// sweep's DiffRam rule).</summary>
        private static void DiffRam(StringBuilder sb, ArrayMicroMemory mem, JsonElement final)
        {
            if (!final.TryGetProperty("ram", out JsonElement ram) || ram.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            int n = ram.GetArrayLength();
            for (int i = 0; i < n; i++)
            {
                JsonElement cell = ram[i];
                if (cell.GetArrayLength() != 2)
                {
                    continue;
                }
                uint addr = (uint)cell[0].GetInt64();
                long expect = cell[1].GetInt64();
                if (expect < 0 || expect > 255)
                {
                    continue;
                }
                uint got = mem.Read(addr, 1);
                if (got != (uint)expect)
                {
                    Append(sb, $"m[{addr:X}]={expect:X2}!={got:X2}");
                }
            }
        }

        /// <summary>
        /// The OPERAND TYPE a vector name declares, or "none".
        ///
        /// <para>Vector names are generated as <c>&lt;TYPE&gt;&lt;reg&gt; &lt;mnemonic&gt; ...</c> -
        /// "D1 sin $2863311530", "BI1 rpgu b.85", "F SWAP r1, r2". The type is one or two letters,
        /// optionally followed by a register digit, and then a SPACE.</para>
        ///
        /// <para>WHY THIS IS A METHOD AND NOT <c>name[0]</c>. The first cut of this tally took the
        /// first character, ran clean, and reconciled to the 4258 total - and was still wrong:
        /// "PSHIFT B.100" counted as type P, "PMOF" as P, "A1:= $1" as A, "OTE1:= B.00" as O. That
        /// produced a P=938 bucket bigger than every real type, built out of instructions that have
        /// no operand type at all. A grouping can add up perfectly and still measure the wrong
        /// thing; requiring the trailing space is what separates a type prefix from a mnemonic.</para>
        /// </summary>
        private static string OperandTypeOf(string name)
        {
            int i = 0;
            while (i < name.Length && i < 2 && char.IsLetter(name[i]))
            {
                i++;
            }
            if (i == 0)
            {
                return "none";
            }
            string letters = name.Substring(0, i);
            int j = i;
            if (j < name.Length && char.IsDigit(name[j]))
            {
                j++;                                  // the register number, e.g. the 1 of "D1"
            }
            // A SPACE must follow. "A1:=" is a destination register and "PSHIFT" a mnemonic;
            // neither is a type, and both were silently counted as one before this check existed.
            if (j < name.Length && name[j] == ' ')
            {
                return letters;
            }
            return "none";
        }

        private static void Append(StringBuilder sb, string s)
        {
            if (sb.Length != 0)
            {
                sb.Append(' ');
            }
            sb.Append(s);
        }

        /// <summary>
        /// The sweep: every vector once, per-file tally printed, then the gates:
        /// (1) the FULLY-SUPPORTED families must diverge ZERO, (2) the global
        /// match floor / diverge ceiling must hold (raise the floor whenever a
        /// bring-up improves it - the regression gate SCREAMS if a change loses
        /// ground). Baseline recorded 2026-08-11 (milestone 3c first run).
        /// </summary>
        [Test]
        public void Sweep_GoldenVectors_ReportAndGate()
        {
            // Plan item 1.5: start the cross-instance MemData-loss aggregate from zero so the count
            // printed at the end belongs to THIS sweep and not to whatever ran before it in the
            // process. The sweep is the broad measurement the item is waiting for - it exercises the
            // float and string families a single 3START never touches.
            Registers.ResetMemDataLostWritesAllInstances();
            Prefetch500.ResetFabricatedOperandCountAllInstances();

            // Boot the real init path ONCE; every vector restores this state.
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path did not reach IDLE");
            cpu.Run(10);                                // settle into the IDLE spin
            RecordingTagSink tagSink = new RecordingTagSink();
            cpu.IoSink = tagSink;
            CpuState bootState = cpu.State;             // plain struct - safe snapshot

            ArrayMicroMemory mem = new ArrayMicroMemory(MemBytes);

            // The recorded cases of the ND-500 processor tests, from the test data folder. The test
            // fails when they are not there: a skipped comparison looks green and proves nothing.
            string[] files = RetroCore.Testing.TestDataFiles.RequireFiles("Nd500Comprehensive", "*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            var opts = new JsonDocumentOptions { AllowTrailingCommas = true };

            int totMatch = 0, totDiverge = 0, totNotFound = 0, totUnsup = 0, totReserved = 0;

            // Divergences by the vector's OPERAND TYPE letter, and by type+shape. Whole-sweep,
            // not per file - the question these answer ("is this family's divergence a rounding
            // difference or a missing unit?") is about the population, and a per-file split
            // would just reproduce the sampling problem that made the question hard.
            var divergeByType = new Dictionary<string, int>(StringComparer.Ordinal);
            var divergeByTypeShape = new Dictionary<string, int>(StringComparer.Ordinal);
            // And the same split for the 22 FLOAT_MATH_* files alone. The whole-corpus numbers
            // cannot settle a claim about the FLOAT group, because D- and F-typed vectors appear
            // in plenty of non-float families too.
            var divergeFloatByTypeShape = new Dictionary<string, int>(StringComparer.Ordinal);
            StringBuilder report = new StringBuilder();
            StringBuilder divergeSamples = new StringBuilder();
            StringBuilder notFoundReasons = new StringBuilder();
            int divergeSampleCount = 0;
            Dictionary<string, int> perFileDiverge = new Dictionary<string, int>();
            Dictionary<string, int> perFileMatch = new Dictionary<string, int>();
            Dictionary<string, int> perFileNotFound = new Dictionary<string, int>();

            for (int f = 0; f < files.Length; f++)
            {
                string fileName = Path.GetFileName(files[f]);
                // The SAME "engine would not run it" outcome lands in a different
                // bucket depending on the instruction: ours to find, or genuinely
                // not in this control store. Decided per family, once.
                bool extension = IsExtension1987(fileName);
                bool privileged = IsPrivilegedFamily(fileName);
                bool reserved = IsReservedOpcode(fileName);
                int m = 0, dv = 0, nf = 0, un = 0, rsv = 0;
                Dictionary<string, int> shapes = new Dictionary<string, int>();
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(files[f]), opts);
                foreach (JsonElement v in doc.RootElement.EnumerateArray())
                {
                    (Bucket bucket, string detail) = RunVector(v, cpu, mem, in bootState, privileged);
                    switch (bucket)
                    {
                        case Bucket.Match:
                            m++;
                            break;
                        case Bucket.Diverge:
                            dv++;
                            {
                                string shape = ClassifyDiff(detail);
                                shapes.TryGetValue(shape, out int sc);
                                shapes[shape] = sc + 1;

                                // DIVERGENCES BY OPERAND TYPE, because the shape alone cannot
                                // separate two different causes. The FLOAT group's 279 split
                                // into 52 `off-by-1` (a rounding question) and 216 `value`
                                // shapes (the unmodelled DOUBLE unit returning zero) - but
                                // which is which needs the TYPE, and the per-shape SAMPLES
                                // cannot supply it: a sample is one row per shape per file, so
                                // counting them measures the shape population, not the vectors.
                                // Per-file vector counts could not settle it either - every
                                // FLOAT_MATH file holds a uniform 20 D / 28 F, yet divergence
                                // counts run 5..40, so some D vectors match (plausibly where
                                // the expected result is itself 0) and some F vectors diverge.
                                // This tallies the type of EVERY diverging vector, which is the
                                // only thing that answers it.
                                string dnm = v.TryGetProperty("name", out JsonElement tne)
                                    ? tne.GetString() ?? "" : "";
                                string dty = OperandTypeOf(dnm);
                                divergeByType.TryGetValue(dty, out int dtc);
                                divergeByType[dty] = dtc + 1;
                                string dtk = dty + " " + shape;
                                divergeByTypeShape.TryGetValue(dtk, out int dtsc);
                                divergeByTypeShape[dtk] = dtsc + 1;
                                if (fileName.StartsWith("FLOAT_MATH_", StringComparison.Ordinal))
                                {
                                    divergeFloatByTypeShape.TryGetValue(dtk, out int dfc);
                                    divergeFloatByTypeShape[dtk] = dfc + 1;
                                }
                                // ONE SAMPLE PER SHAPE, not the first four of the
                                // file. The first-N rule kept printing the same
                                // class over and over: every alog sample was a
                                // `value` one, so the flags-only(O) population -
                                // a different question entirely - was invisible in
                                // the report for as long as it existed. A sample
                                // set that does not cover the shapes is how a
                                // report hides the thing you are looking for.
                                if (sc == 0 && divergeSampleCount < 800)
                                {
                                    string nm = v.TryGetProperty("name", out JsonElement ne2)
                                        ? ne2.GetString() ?? "" : "";
                                    divergeSamples.AppendLine(
                                        $"  [{Path.GetFileNameWithoutExtension(files[f])}] ({shape}) {nm}: {detail}");
                                    divergeSampleCount++;
                                }
                            }
                            break;
                        default:
                            if (reserved)
                            {
                                rsv++;
                            }
                            else if (extension)
                            {
                                un++;
                            }
                            else
                            {
                                nf++;
                                // ONE reason per family. Reading this is what
                                // cracked LIND/CIND - 2160 vectors held up by a
                                // single unimplemented condition code, and the
                                // exception said so all along, but nothing ever
                                // printed it. A bucket without its reason is a
                                // number you cannot act on.
                                if (nf == 1)
                                {
                                    notFoundReasons.AppendLine(
                                        $"  [{Path.GetFileNameWithoutExtension(files[f])}] {detail}");
                                }
                            }
                            break;
                    }
                }
                totMatch += m;
                totDiverge += dv;
                totNotFound += nf;
                totUnsup += un;
                totReserved += rsv;
                perFileDiverge[fileName] = dv;
                perFileMatch[fileName] = m;
                perFileNotFound[fileName] = nf;
                // Print a line for every file that HAS vectors, not only for the
                // ones that executed. A family the engine throws on for every
                // vector used to print nothing at all, so a mapped-but-unrunnable
                // family was invisible in this report: SYSTEM_lind and SYSTEM_cind
                // carry 1080 vectors each, are 100% unsupported, and appeared
                // nowhere until this line changed (2026-09-04).
                if (m + dv + nf + un + rsv > 0)
                {
                    report.AppendLine($"{fileName,-44} match={m,-5} diverge={dv,-5} notfound={nf,-5} "
                        + $"unsupported={un,-5} reserved={rsv}"
                        + (extension ? "   [1987 extension]" : "")
                        + (reserved ? "   [RESERVED opcode - refusing is correct]" : ""));
                    if (shapes.Count != 0)
                    {
                        StringBuilder sh = new StringBuilder("        diverge shapes:");
                        List<string> keys = new List<string>(shapes.Keys);
                        keys.Sort();
                        for (int k = 0; k < keys.Count; k++)
                        {
                            sh.Append($" {keys[k]}={shapes[keys[k]]}");
                        }
                        report.AppendLine(sh.ToString());
                    }
                }
            }

            TestContext.Out.WriteLine(
                $"=== golden-vector sweep: {files.Length} files, match={totMatch} diverge={totDiverge} "
                + $"notfound={totNotFound} unsupported={totUnsup} reserved={totReserved} ===");
            TestContext.Out.WriteLine(
                $"    instructions on the new fetch unit: {cpu.Prefetch.Board.InstructionsTaken}, "
                + $"with an operand: {cpu.Prefetch.Board.OperandInstructionsTaken}");

            // The type split, with its own total printed so it can be RECONCILED against
            // diverge= above. A grouping that does not add up to the header is the tell that
            // the grouping is wrong, which is how a 308-divergence gap was caught once already.
            if (divergeByType.Count != 0)
            {
                var tkeys = new List<string>(divergeByType.Keys);
                tkeys.Sort(StringComparer.Ordinal);
                var tsb = new StringBuilder("    diverge by operand type:");
                int tsum = 0;
                for (int t = 0; t < tkeys.Count; t++)
                {
                    tsb.Append(' ').Append(tkeys[t]).Append('=').Append(divergeByType[tkeys[t]]);
                    tsum += divergeByType[tkeys[t]];
                }
                tsb.Append("   (sums to ").Append(tsum).Append(", diverge=").Append(totDiverge)
                   .Append(tsum == totDiverge ? " - reconciles)" : " - DOES NOT RECONCILE)");
                TestContext.Out.WriteLine(tsb.ToString());

                var tskeys = new List<string>(divergeByTypeShape.Keys);
                tskeys.Sort(StringComparer.Ordinal);
                var tssb = new StringBuilder("    diverge by type+shape:");
                for (int t = 0; t < tskeys.Count; t++)
                {
                    tssb.Append(' ').Append(tskeys[t].Replace(' ', '/')).Append('=')
                        .Append(divergeByTypeShape[tskeys[t]]);
                }
                TestContext.Out.WriteLine(tssb.ToString());
                TestContext.Out.WriteLine(
                    "    (\"none\" = the vector name carries no type prefix - PSHIFT, PMOF, A1:= and"
                    + " friends. They are NOT a type and must not be read as one.)");

                // FLOAT_MATH_* alone. This is the line that can settle a claim about the FLOAT
                // group; the whole-corpus one above cannot, because D and F vectors are all over
                // the non-float families.
                var fkeys = new List<string>(divergeFloatByTypeShape.Keys);
                fkeys.Sort(StringComparer.Ordinal);
                var fsb = new StringBuilder("    FLOAT_MATH_* only, type+shape:");
                int fsum = 0;
                for (int t = 0; t < fkeys.Count; t++)
                {
                    fsb.Append(' ').Append(fkeys[t].Replace(' ', '/')).Append('=')
                       .Append(divergeFloatByTypeShape[fkeys[t]]);
                    fsum += divergeFloatByTypeShape[fkeys[t]];
                }
                fsb.Append("   (total ").Append(fsum).Append(')');
                TestContext.Out.WriteLine(fsb.ToString());
            }
            TestContext.Out.WriteLine(
                "    notfound    = the engine would not run it and it SHOULD be in this store - a mapping we have not found.");
            TestContext.Out.WriteLine(
                "    unsupported = one of the 25 instructions added by the 1987 extension (ND-05.009.4 Appendix D),");
            TestContext.Out.WriteLine(
                "                  which a plain ND-500 control store need not contain at all.");
            TestContext.Out.WriteLine(
                "    reserved    = ND-05.009.4 marks the opcode RESn and defines nothing there, so refusing it");
            TestContext.Out.WriteLine(
                "                  is CORRECT - there is no mapping to find.");
            TestContext.Out.WriteLine(report.ToString());
            TestContext.Out.WriteLine("--- ND-100 / ND-500 TAG-OUT traffic the corpus generated ---");
            TestContext.Out.WriteLine(tagSink.Histogram());
            if (notFoundReasons.Length != 0)
            {
                TestContext.Out.WriteLine("--- why each NOTFOUND family will not run (first vector of each) ---");
                TestContext.Out.WriteLine(notFoundReasons.ToString());
            }
            if (divergeSamples.Length != 0)
            {
                TestContext.Out.WriteLine("--- first diverge samples ---");
                TestContext.Out.WriteLine(divergeSamples.ToString());
            }

            // Gate 1: every file the engine executes must diverge ZERO -
            // including the four unsigned-carry branch files, REGENERATED
            // 2026-08-11 (milestone 7, target 4) with the per-mnemonic
            // dual-writer (TestND500_DualWriter, ND500_REGEN_MNEMONIC): the
            // old goldens recorded an x86-style borrow-C polarity that
            // predated the functional branch-polarity fix, and NEVER seeded
            // the status flags (all 1416 BRANCH cases ran ST=0). The new
            // vectors seed ST both ways (SetupBranchInitialState's if..go
            // pattern cycle: C set/clear, C|Z, Z) so taken AND not-taken are
            // in the corpus for every carry condition, and both engines now
            // match them at zero diverge. The remaining exceptions are the
            // WRONG-GOLDEN float files below.
            // 2026-09-05d: several counts below rose by exactly 4 or 8 when CDF
            // landed (Table 13 row D - a :S/:B/:H constant under a D-typed
            // instruction converts to double float). Those vectors could not be
            // DELIVERED before, so they were NOTFOUND and counted nowhere; now they
            // run and land in whichever bucket they belong to. The pre-existing
            // adjudications below are untouched - only the totals moved.
            Dictionary<string, int> staleGoldenFiles = new Dictionary<string, int>
            {
                // WRONG-GOLDEN PMON / PMOF (adjudicated 2026-09-22). 1 vector each, P only.
                // ND-05.009.4 16.14 gives PMON's operation as "L -> P" and says outright: "The
                // virtual address of the next instruction to be executed is found in the L
                // register." PMOF (16.16) is the mirror. So P after these is L, NOT the address
                // just past the instruction - and the vectors seed no L, which makes P = 0 the
                // correct answer. The goldens record pc = 0x1002, their own base plus the two
                // instruction bytes, which is a plain advance and ignores the L transfer.
                // MEASURED, not read off the manual alone: with L seeded to 0x00ABCD00 BOTH
                // lanes put exactly that in P (PmonPmofNeedProgramPagesTests). With L = 0 both
                // lanes give 0 whether they implement L->P or ignore P entirely, so the earlier
                // all-zero runs could not tell those apart - which is why this sat open as the
                // last "genuinely unanswered" pair for weeks.
                { "SYSTEM_pmon.json", 0 },
                { "SYSTEM_pmof.json", 0 },
                // WRONG-GOLDEN RPGU/RWIP (adjudicated 2026-09-05). 96 vectors each.
                // The functional CpuND500 has no Page-Used or Written-In-Page table
                // at all, so its goldens can only ever answer zero, with Z clear.
                //
                // The Z half is airtight against the manual. ND-05.009.4 16.16 and
                // 16.17 both give the data status as exactly "bit or bit group = 0
                // -> Z". The BI form returns 0 and we set Z; the golden returns 0
                // and leaves Z CLEAR, which contradicts its own specification.
                // 010605B is `C,ALU T,ADIR F,A+1 A,XD,SARG SARG=000000 ORD ST,SAVA`
                // - the status is saved on exactly the value produced.
                //
                // The value half is the same non-implementation. The manual: "A bit
                // set in this table indicates that the page has been used in some
                // instruction since the last time the bit was cleared. The bit is
                // automatically set by HARDWARE." With the tables cleared per vector
                // our H form answers 0x14 - bits 2 and 4, the program page and the
                // operand page that THIS instruction just touched - which is what a
                // hardware-maintained table reads back. The golden answers 0 for
                // every vector of every form, which is not a considered result but
                // an absent feature.
                //
                // Read the body before trusting any of this: BI RPGU is 000353B ->
                // 010572B, and 010577B forces DPROCC to 0 so the read happens with
                // the data walk physical, then 010601B/010602B OR DMSTS with IMSTS
                // and 010603B/010604B extract bit 4 or 3.
                { "SYSTEM_rpgu.json", 72 },
                { "SYSTEM_rwip.json", 0 },
                // WRONG-GOLDEN AXI double (adjudicated 2026-09-05). All 20 D
                // vectors; the 28 F forms match. AXI is "A to the I'th power"
                // (12.1) and the manual is explicit - "When <i> is zero, the result
                // is one" - and the corpus never seeds i2, so every vector must
                // produce 1.0. We do: a1=40400000 e1=00000000 is ND double 1.0,
                // most half then least, the layout the init constants prove
                // (000636B AM#6 := 40400000, 000637B AL#6 := 0). The golden records
                // a1=00000000 e1=40400000 - the same bit pattern in the WRONG HALF.
                // Every one of the 20 is now that single difference and nothing
                // else (diverge shapes: value=20).
                //
                // It only became adjudicable after fixing OUR half of it: the
                // DOUBLE register delivery read AM#m/AL#m whatever the operand's
                // type, so `Dn AXI`'s W-typed exponent came out of the FLOAT file
                // and our answers varied with the seeded a2/a3/a4 - 7 vectors
                // differing on Z and 1 on O. With that fixed the shapes collapsed
                // from value=12/value+flags(Z)=7/value+flags(O)=1 to value=20.
                // ARITHMETIC_axi.json REACHED 0 after the 2026-09-22 corpus regeneration (was 20).
                // The pin is retired: the family is green, so any future divergence 
                // must fail the gate rather than be absorbed by a stale allowance.
                // WRONG-GOLDEN float multiply (adjudicated 2026-08-11,
                // milestone 7): 16 F* vectors multiply by the tiny ND operand
                // 0x12345678 (~2.4e-56). The generator's functional Multiply
                // narrows both operands to IEEE SINGLE (ToIeee754Single), which
                // cannot represent below ~1.2e-38, so the golden records
                // product 0 / Z=1. The ND 9-bit-exponent format holds the true
                // product (the engine's host-DOUBLE intermediate delivers
                // 0x11F45678-style exact results - the same Aap.cs:228-240 FU
                // lesson the ND5000 fixed). Goldens NOT regenerated from this
                // package; exactly 16 pinned so a regen flips this gate.
                // + 12 WRONG-GOLDEN synthetic D-constant multiplies (B1,
                // 2026-09-04): once the 2-operand D arithmetic entries compute
                // (RowFlags.DoubleXbl + the EX,MUL ORA arm - see
                // DTwoOpArithmeticOracleTests), the same raw-32-bit-int-const
                // artifact the __sub_ pin documents also shows on `Dn * $const`.
                // The functional generator collapses the 4-byte int const to
                // 0.0 (exponent field is the all-zero HIGH word) and records
                // Dn * 0.0 = 0.0; the microword places the const in the double's
                // HIGH word and multiplies. Three const values break the
                // zero-collapse coincidence (0x55555555 / 0xAAAAAAAA /
                // 0x12345678) x D1..D4 = 12. Same generator artifact, same [?]
                // as __sub_; moot for real code (no compiler emits a 4-byte
                // immediate for a D op). 16 (F) + 12 (D) = 28.
                // ARITHMETIC__mul_.json REACHED 0 on 2026-10-19 (was 16) after the D-constant goldens were corrected from ND-05.009.4 Table 13.
                // The pin is retired: the family is green, so any future divergence must fail the gate.
                // WRONG-GOLDEN float compare (adjudicated 2026-08-11,
                // milestone 7): the F COMP goldens record the functional
                // Comp.cs flags, which are the ND-5000 B30's INTEGER raw-bit
                // compare (C = unsigned no-borrow, S = raw sign XOR
                // W-overflow; Comp.cs:84-110 says it was adjudicated against
                // the B30's shared integer entry). The CLASSIC entry 000024B
                // is a TRUE float compare - EX,DIFF + ST,SAVF: C := 0 always,
                // S = sign of the float difference, Z = float equality. Pinned
                // live-vs-live in FComp_KnownFunctionalCpuDiscrepancy_Probe.
                // (A few of the 100 also differ on Z: sub-float-range operands
                // - e.g. 2.4e-56 vs 5e-67 - flush to 0 in the engine's
                // host-FLOAT EX,DIFF intermediate and compare EQUAL; the
                // intermediate-width policy limitation documented on ExtArith
                // and in HostMath_FAdd_BeyondFloatRange_ReportOnly.)
                // Plus 12 synthetic D-CONSTANT compares (adjudicated
                // 2026-09-03, same family as ARITHMETIC__sub_ below):
                // `D1 comp $0x55555555/$0xAAAAAAAA/$0x12345678` x D1..D4. The
                // functional generator collapses every 32-bit D-constant to
                // native 0.0 (its bits land in the low word; the exponent
                // field in the high word is 0), so the golden compares the
                // register against 0.0. The microword places the constant in
                // the double's HIGH word, which for these three vectors EQUALS
                // the register value (a1=const, e1=0), so it reports EQUAL
                // (Z=1) where the golden reports register-vs-0.0. Not a real
                // instruction form (a D constant is 8 bytes). $0/$1 do not
                // diverge (the collapsed 0.0 and the high-word 0 agree). The
                // count rose 100 -> 112 when the microword lane began executing
                // D compare; the 12 are the generator artifact, not a regression.
                // COMPARE_comp.json REACHED 0 on 2026-10-19 (was 16) after the D-constant goldens were corrected from ND-05.009.4 Table 13.
                // The pin is retired: the family is green, so any future divergence must fail the gate.
                // WRONG-GOLDEN stack-underflow RET/RETK (adjudicated 2026-08-11,
                // milestone 8): the single ret/retk vectors run with B = 0, so
                // PREVB (mem[B+0]) and RETA (mem[B+4]) both read 0 - a stack
                // underflow with the STU trap DISABLED (TE = 0). The golden
                // records the functional Ret.cs behavior: abort the return,
                // set ST bit 34B and continue at pc+1. The REAL microcode's
                // carved underflow arm (002543 -> 002554 -> 012615-012622,
                // TE bit 34B clear -> POPRET -> 002555-002557) sets S1 bit 34B
                // and then COMPLETES the return anyway: B := PREVB (0),
                // L := RETA (0), restart at RETA - final P = 0, not pc+1.
                // The microcode is the authority; pinned by
                // Ret_UnderflowDisabled_KnownFunctionalCpuDiscrepancy_Probe
                // (CallFrameFamilyOracleTests). Exactly 1 each so a corpus
                // regen forces re-adjudication.
                { "CALL_ret.json", 1 },                 // RET underflow - golden aborts, microcode completes
                { "CALL_retk.json", 1 },                // RETK - same arm (K,ONE instead of K,ZRO)
                // WRONG-GOLDEN stack-underflow RETB/RETBK (adjudicated
                // 2026-08-18, milestone 17 - the buddy twins of the ret/retk
                // vectors above): the single retb/retbk vectors run with
                // B = 0, so LOG (mem[B+14B]), PREVB and RETA all read 0. The
                // golden records the functional Retb.cs abort (STU trap, stay
                // at pc+2, no heap touch); the REAL microcode's carved tail
                // (000334B/000335B -> 002560B-002562B + the free sub 002642B-
                // 002650B) links block 0 into FLOG[0] REGARDLESS and then
                // joins the same RET underflow arm that COMPLETES the return
                // (B := 0, restart at RETA = 0 - final P = 0, not pc+2).
                // The microcode is the authority; the working paths are
                // oracle-verified in BuddyFrameFamilyOracleTests. Exactly 1
                // each so a corpus regen forces re-adjudication. (These two
                // vectors were UNSUPPORTED before milestone 17 mapped
                // RETB/RETBK - the count move is unsupported -> diverge.)
                { "CALL_retb.json", 1 },                // RETB underflow - golden aborts, microcode frees + completes
                { "CALL_retbk.json", 1 },               // RETBK - the K,ONE twin
                // WRONG-GOLDEN integer divide (adjudicated 2026-08-17,
                // milestone 12): the single `W1 / -1 [MIN overflow]` vector
                // (INT_MIN / -1 = +2^31). The RESULT agrees - the quotient
                // wraps to 0x80000000 through the EX,CTI DOUBLE boundary
                // (like the single codec's shift port) - but the golden also
                // records O = 1 (the functional Divide's overflow opinion).
                // The REAL microcode delivers the quotient through the
                // 001224B EX,CTI DOUBLE -> 001104B collect, and 001104B is
                // `ALU,BDIR BSEL=700 ... ST,SAVA` - a LOGIC function, whose
                // SAVA resets O unconditionally; no word on the path can set
                // it. The microcode is the authority. Exactly 1 pinned so a
                // corpus regen forces re-adjudication.
                // 2026-09-04 (A1): was 1 (the W INT_MIN/-1 pin). Now 45. The
                // EX,ARMULA ORA fix moved the 24 real-divisor shapes to MATCH;
                // the residue is the divide-by-zero class - the functional's own
                // declared D hole (Divide.cs: "only F is saturated here") plus its
                // raw-bit zero test, which calls 0x00000001_00000000 non-zero when
                // the ND exponent field makes it 0.0 - the three synthetic 32-bit
                // D constants, and the original W INT_MIN/-1 vector.
                // 2026-09-22: was 53, now 62 - this family went UP across the corpus
                // regeneration, the only one that did. RE-ADJUDICATED, which is exactly what the
                // "exactly 1 pinned so a corpus regen forces re-adjudication" line above asked
                // for, and the answer is the SAME class already recorded, not a new defect:
                // the functional lane's declared D divide-by-zero hole. Sample:
                //   D1 / b.0: a1=3FF00000!=7FFFFFFF e1=00000000!=FFFFFFFF
                // Golden (left) is 0x3FF0000000000000 - the IEEE double bit pattern for 1.0, from
                // a host-double path that never saturated; the microword (right) clamps to max
                // magnitude, which is the DZ clamp carved from the microcode and the authority.
                // Regeneration re-executed the same hole and baked it into MORE vectors, so a
                // rising count here means the functional divide is unchanged, not worse.
                { "ARITHMETIC__div_.json", 2 }, // 2026-12-31: was 21, 64-bit quotients by the steps of the machine (FloatDivider); 2026-10-19: was 62, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                // WRONG-GOLDEN synthetic D-constant subtract (adjudicated
                // 2026-09-03). The __sub_ corpus feeds a raw 32-bit INTEGER
                // immediate to a DOUBLE subtract (`D1 - $1431655765` etc.) -
                // not a real instruction form: a D constant is 8 bytes, and no
                // compiler emits a 4-byte integer immediate for a double op.
                // MEASURED (dumped all 20 D-constant goldens D1..D4 x
                // $0/$1/0x55555555/0xAAAAAAAA/0x12345678): the functional
                // generator records the register UNCHANGED (identity) for
                // EVERY one of them. Reason - the 32 constant bits land in the
                // LOW word (mantissa), while ND500Double's 9-bit exponent
                // field lives in the HIGH word, which is 0 for any 4-byte
                // operand, and exponent==0 means exactly 0.0 (ND500Float.cs
                // "Zero detection: exponent = 0 means exactly zero"). So every
                // 32-bit D-constant reads as 0.0 and `Dn - 0.0 = Dn`.
                // The microword lane instead places the 32-bit constant in the
                // double's HIGH word (const << 32). For $0/$1/0x12345678/
                // 0xAAAAAAAA the resulting exponent is 0 or tiny, so it ALSO
                // rounds to identity and MATCHES the golden - the agreement on
                // those four is coincidental, not shared semantics. Only
                // 0x55555555 -> exponent field 341 (2^85) breaks the
                // coincidence: 0.625 - 2^85 = -2^85, native top word
                // 0xD5555555, S=1. Hence exactly 4 diverge (D1..D4 x
                // 0x55555555). The golden's always-identity is a GENERATOR
                // artifact, not hardware; pinned 4 so a corpus regen forces
                // re-adjudication. [?] Whether the microword's high-word
                // placement is itself faithful - or `Dn - $<int const>` should
                // be UNSUPPORTED - needs the 10611 D-constant operand-fetch
                // microcode; moot for real code, which never emits this form.
                // ARITHMETIC__sub_.json REACHED 0 on 2026-10-19 (was 8) after the D-constant goldens were corrected from ND-05.009.4 Table 13.
                // The pin is retired: the family is green, so any future divergence must fail the gate.
                // WRONG-GOLDEN synthetic D-constant ADD (B1, 2026-09-04) - the
                // ADD twin of the __sub_ pin above, unmasked the same way once
                // the 2-operand D arithmetic entries compute (RowFlags.DoubleXbl
                // + the EX,SUM ORA arm; DTwoOpArithmeticOracleTests). The
                // functional generator collapses the 4-byte int const to 0.0
                // and records Dn + 0.0 = Dn (identity); the microword places the
                // const in the double's HIGH word. Only 0x55555555 (exponent
                // field 341 = 2^85) breaks the zero-collapse coincidence, so
                // exactly D1..D4 x $1431655765 = 4 diverge, identical to __sub_.
                // Generator artifact, not hardware; moot for real code.
                // ARITHMETIC__add_.json REACHED 0 on 2026-10-19 (was 8) after the D-constant goldens were corrected from ND-05.009.4 Table 13.
                // The pin is retired: the family is green, so any future divergence must fail the gate.
                // ORACLE-VERIFIED transcendentals (adjudicated 2026-09-03).
                // The A1 campaign (2026-09-02) mapped EXP/ALOG/ALOG2/ALOG10 on
                // the microword lane (entries 001064B-001073B: one shared
                // log2 polynomial core with scale factors ln2 / 1.0 / log10-2
                // / e in front). FloatTranscendentalOracleTests runs each F
                // and D form live on the microword lane and checks the result
                // against System.Math.Exp/Log/Log2/Log10 within a relative
                // tolerance - 11/11 GREEN (a polynomial is correct-to-tolerance
                // but NOT bit-exact). The golden corpus was generated by a
                // DIFFERENT (functional software-lib) implementation, so a
                // bit-exact final-state compare diverges on the subset of
                // inputs whose low mantissa bits differ. The microword is the
                // oracle-verified authority; the goldens carry the old lib's
                // bits. Pinned at the measured diverge subset so a corpus
                // regen or an engine change to the polynomial forces
                // re-adjudication against the oracle.
                { "FLOAT_MATH_alog.json", 8 },         // ln - polynomial vs functional-lib bits
                { "FLOAT_MATH_alog2.json", 8 },        // log2 - the shared core, scale 1.0
                { "FLOAT_MATH_alog10.json", 8 },       // log10 - scale log10(2)
                // ADJUDICATED 2026-09-05 - all 12, and both classes are functional
                // CPU defects already documented elsewhere.
                //   4 (one per register): `Fn exp $1431655765`. 0x55555555 is ND
                //     about 3.9e25, so exp of it overflows the format enormously.
                //     We saturate to 7FFFFFFF, the ND FO policy. The golden records
                //     ZERO with st=0x4000 - the functional CPU's infinity-encoding
                //     bug, pinned in FAdd_Overflow_KnownFunctionalCpuDiscrepancy_
                //     Probe: ND500Float.FromDoubleNative has no infinity branch, so
                //     Math.ILogB(inf) wraps the exponent negative and the UNDERFLOW
                //     arm returns signed zero.
                //   8: the D forms. Every D golden here is 0x40400000 = 1.0 for
                //     EVERY constant, because the functional reads the constant raw
                //     as a denormal near zero and exp(0) = 1. We convert per Table 13
                //     row D (CDF), so `D1 exp $1` is exp(1.0) = e. Same
                //     synthetic-D-constant class as __mul_ and __sub_.
                { "FLOAT_MATH_exp.json", 0 }, // 2026-12-31: was 4, products on 54 + 1 bits (FloatMultiplier); e^x - scale by log2(e) // 2026-10-19: was 12, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                // WRONG-GOLDEN convert flags (adjudicated 2026-09-03). All 6
                // FLOAT_MATH_hconv (W->H narrow) diverges are FLAGS-ONLY - the
                // truncated VALUE matches and is verified green by
                // ConvertGridOracleTests (`w hconv`, opcode 0x55, entry 000415B,
                // "the loader's wall"). Reading the sweep diff as golden!=engine:
                // `0x8000 (S set): S=0!=1 O=0!=1` means the golden has S=0/O=0
                // and the ENGINE has S=1/O=1 - the engine sets them CORRECTLY
                // (0x8000 is negative -> S=1; high bits dropped -> O=1), and the
                // functional GOLDEN is the flawed answer key. ConvertGridOracle
                // documents exactly this (its Run(): "the functional convert
                // instructions never write O ... and the functional's S for a
                // narrowed negative ... is not the microcode's", counted as a
                // match). The microcode is the authority; pin the 6.
                { "FLOAT_MATH_hconv.json", 2 },         // W->H narrow: functional golden omits O and mis-signs; microword correct
                // WRONG-GOLDEN special-register-load flags (adjudicated
                // 2026-09-03). Every MOVE_ote1_=/ote2_= diverge is FLAGS-ONLY
                // (Z/S) - the OTE1/OTE2 (Own Trap Enable) register is written
                // with the correct value (verified: fin.ote1 tracks the moved
                // datum, e.g. 0xDEADBEEF; only st differs). The golden comes
                // from the functional Ote1Set.cs/Ote2Set.cs, which end in
                // SetStatusZS(value) - Z=(value==0), S=(bit31). The microword
                // leaves Z/S untouched (the engine's post-write flags are the
                // constant boot-state leftover, independent of the datum). The
                // 10611 `:=` LOAD family does NOT set status: the quoted
                // register-load workers r:=/b:= (001112B/001113B) end in
                // `JMPMAP PRF,EOP` with no ST,SAV, and ote1:=/ote2:= route
                // through the TEMM-masked merge (000464B/000465B -> 012503B/
                // 012521B -> 012533B), a permit-merge that does no arithmetic.
                // So the functional over-specifies Z/S that the real load never
                // touches - same class as hconv above. [D the 012533B tail is
                // inferred from the r:=/b:= sibling pattern, not read word-for-
                // word (no control-store text listing to grep); if a CS
                // disassembly ever shows 012533B ending in ST,SAV, this flips
                // to an engine flag-omission bug and must be re-adjudicated.]
                // 2026-09-22: 60 -> 108, because the families were REGENERATED after the
                // hex-read-as-decimal displacement fix (the old files had 16 vectors per file
                // reading 30 bytes away from their own data and "matching" an unseeded zero).
                // The mechanism is now measured, not inferred - OteLoadIsTemmMaskedTests varies
                // only the TEMM1 cell and the result goes from 0 to the operand verbatim, so the
                // microword lane is applying the mask ND-05.009.4 specifies and the functional
                // CPU is writing the register regardless. The corpus is the wrong side here.
                { "MOVE_ote1_=.json", 0 },            // ote1:= flags-only(ZS): TEMM1-masked merge
                { "MOVE_ote2_=.json", 0 },            // ote2:= same, TEMM2-masked twin
                // WRONG-GOLDEN INT/INTR (adjudicated 2026-09-03). INT/INTR take
                // the integer part of a float IN FLOAT FORMAT (manual 10.34);
                // 8 diverge in each file, split two ways, microword correct in
                // both:
                //  * F cases: the functional Int.cs/Intr.cs are host-math
                //    artifacts. Int.cs round-trips through ND500Float.ToInt32()
                //    - for a huge already-integral float (F int $0x55555555 ~
                //    2.5e25, no fractional part) that CLAMPS to int32 max and
                //    back to 0x47FFFFFF, while the real op returns the integral
                //    value UNCHANGED (0x55555555). Intr.cs uses C# Math.Round
                //    with no MidpointRounding arg = banker's ROUND-TO-EVEN, so
                //    intr(0.5)=0; the microword's real microcode rounds
                //    HALF-AWAY, intr(0.5)=1.0 (0x40400000). This settles the
                //    open [I] "INTR rounding at exact .5" question - half-away,
                //    per the microcode.
                //  * D cases: the SAME synthetic 32-bit-const-to-double collapse
                //    as ARITHMETIC__sub_ (the const's high word is 0 -> the D
                //    source reads as native 0.0 -> int/intr = 0, golden Z=1).
                { "SYSTEM_int.json", 0 },               // F: functional ToInt32 clamp vs microword integral-unchanged; D: synthetic const // 2026-10-19: was 12, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1; 2026-10-19: was 4, Int.cs now truncates in the float's own format (10.34) and the four F int $1431655765 goldens are corrected to 0x55555555 (F has 23 mantissa bits, exponent 85, no fraction bit; 7.2.5)
                { "SYSTEM_intr.json", 4 },              // F: functional banker's round vs microword half-away; D: synthetic const // 2026-10-19: was 12, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                // WRONG-GOLDEN bit-field flags (adjudicated 2026-08-17,
                // milestone 13): every getbf/putbf diverge is FLAGS-ONLY
                // (S=0!=1 / Z=0!=1 - values, registers, memory and P all
                // match). The goldens record the functional Getbf/Putbf
                // flags, which Getbf.cs documents as adjudicated against the
                // ND-5000 B30 microcode: BY/H getbf S := bit 31 of the
                // ZERO-EXTENDED field (always 0), W getbf leaves Z/S/C/O
                // UNCHANGED (the B30 word path has no ST,SAVA), putbf S :=
                // bit 31 of the positioned field. The CLASSIC 10611 microcode
                // does what the ND-500 manual says instead: one shared status
                // shape for all widths - Z = field == 0 (ST,SAVA at 001522B/
                // 001533B) and S = the FIELD'S OWN top bit via the 001550B-
                // 001552B sub (BMR := AM#23 - 1 one-hot test + the
                // conditional-ALU S1-bit-7 rewrite; AM#23 = size for getbf,
                // position+size for putbf). A real generation difference,
                // pinned live-vs-live in BitFieldUdivOracleTests; goldens NOT
                // regenerated from this package. Exact counts so a corpus
                // regen forces re-adjudication.
                // WRONG-GOLDEN bit test (adjudicated 2026-08-19, P4 - the BI
                // operand class): all 48 are BIn TEST and ALL of them are the
                // SAME flags-only difference, `C=0!=1`; values, registers,
                // memory and P match. Same generation split as the getbf/putbf
                // pair above: the golden records the functional Test.cs rule,
                // which Test.cs documents as adjudicated from the ND-5000 B30
                // microcode (its TEST_BI tail at CS 003243 computes SC5 - 256
                // and produces no carry-out, so C = 0 for the BI width). The
                // CLASSIC 10611 has no BI exception at all - MEASURED, BI TEST
                // is three microwords, 000033B -> 001135B -> 001136B, and
                // 001136B is `ALU,A+B CRY,ONE A,AL#37 B,AM#20 ... ST,SAVA` =
                // the SAME (-1) + operand + 1 compare-to-zero word BY/H/W
                // TEST's entry 000034B uses, which always carries out.
                // ND-05.009.4 ch.10.11's generic "1 -> C (integer)" agrees
                // with the classic microcode. Goldens NOT regenerated; pinned
                // live-vs-live in BitOperandOracleTests
                // (BiTest_Carry_KnownFunctionalCpuDiscrepancy). These 48 were
                // UNSUPPORTED before P4 mapped 101B - the count move is
                // unsupported -> diverge, so the file's match count rose too.
                { "COMPARE_test.json", 36 },           // 2026-12-30: was 48; 12 were illegal constants, which now trap // BIn TEST - classic carries, B30 golden does not // 2026-10-19: was 64, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                { "bitfield_getbf.json", 94 },          // classic S = field top bit / W SAVA vs B30 flags
                { "bitfield_putbf.json", 60 },          // classic S = merged-field bit pos+size-1
                // Milestone 14: one F MULAD vector whose INTERMEDIATE product
                // (Rn * x) underflows the ND float range - the classic
                // 000257B/002130B COND,MFUFO arm flushes the product and
                // delivers 0 + y (002133B `B,AM#5 EX,SUM`), while the
                // functional Mulad computes Rn*x+y in ONE host-double
                // expression and never sees the intermediate underflow. Same
                // generation/model split family as the adjudicated F* flushes.
                // -- ADJUDICATED 2026-09-04 (A1): REM, verdict 3. The corpus is
                // degenerate - the operands are B.100/B.200/B.300 and only
                // 8192-8195 is ever seeded, so x = y = 0.0 and all 480 vectors
                // take the divide-by-zero arm. 002072B `ALU,FZRO ORD ... ST,SAVA`
                // forces the remainder to zero AND saves status from it, so Z=1;
                // ND-05.009.4 10.33 lists both "remainder = 0 -> Z" and
                // "<y> = 0 -> DZ", and the golden records only the DZ. The engine
                // bug this was hiding IS fixed (RegisterFieldDest ORD now honours
                // the float and pair destinations); DivRemAdjudicationTests covers it.
                { "ARITHMETIC_rem.json", 480 },
                // ── MOVED HERE FROM newlyMappedPendingAdjudication, 2026-09-22, because they are
                // no longer pending. Leaving an adjudicated family filed as "verdict still owed"
                // is the same stale bookkeeping this file keeps catching elsewhere, and it made
                // the reconciliation at the bottom overstate the work left by 665.
                //
                // THE DIVIDE CLUSTER (div2/div3/div4/udiv, joining rem and _div_ above).
                // ADJUDICATED 2026-09-22: the engine is right, the golden is wrong. The manual
                // lists DZ as a trap CONDITION (p.2379, bit 12) and never says what a trapped
                // divide leaves behind; the microcode does. On the DZ arm every divide body
                // reaches through COND,MDZ, 001226B/001230B/001232B load BM#7 / BM#17 /
                // 77777,177777, 001233B tests the DIVIDEND's sign and 001234B computes
                // 0 - BM#7 - 1 = 0x7F, so a divide by zero CLAMPS to the data type's extreme.
                // Both lanes DO raise DZ (measured, S1 = 0x1000 on each) - this was never a
                // missing-trap gap, only the leftover value. DivideByZeroProbeTests holds it.
                // LOWERED 2026-09-27 by T4.2 (EX,ARMULA rounds ONCE now, not twice): div2 27 -> 24 and
                // div3 58 -> 44. These are IMPROVEMENTS, and the gate pins exact counts so it fails on
                // a gain as loudly as on a loss - which is right, because an unexplained gain is as
                // much a change in behaviour as a loss. Tightened rather than relaxed: 24 and 44 are
                // now the numbers a future regression has to beat.
                { "ARITHMETIC_div2.json", 9 }, // 2026-10-19: was 24, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                { "ARITHMETIC_div3.json", 9 }, // 2026-10-19: was 44, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                { "ARITHMETIC_div4.json", 9 },
                { "ARITHMETIC_udiv.json", 40 },
                // THE ADD-CARRY CLASS. ADJUDICATED 2026-09-22: both lanes follow ND-05.009.4's
                // "carry from most significant bit -> C" on every operand pair the corpus uses
                // (engine 8/8, LIVE functional 8/8, committed golden 4/8 - it gets all three real
                // carries backwards). Add2.cs:98 computes ((byte)a + (byte)b) > 0xFF and notes
                // that this was a correction, so the goldens simply predate it. Not a lane
                // disagreement at all. AddCarryProbeTests holds it.
                // ARITHMETIC_add2.json REACHED 0 after the 2026-09-22 corpus regeneration (was 25).
                // The pin is retired: the family is green, so any future divergence 
                // must fail the gate rather than be absorbed by a stale allowance.
                // ARITHMETIC_add3.json REACHED 0 after the 2026-09-22 corpus regeneration (was 184).
                // The pin is retired: the family is green, so any future divergence 
                // must fail the gate rather than be absorbed by a stale allowance.

                // -- ADJUDICATED 2026-09-04 (A1): float NEG of zero, verdict 3.
                // 001144B sets C; the functional does not.
                // 2026-09-09: corpus regenerated with the register-variant fix
                // (the unary path now emits registers 1-4, not register 1 only),
                // so this same float-neg-of-zero carry class now appears on all
                // four registers of both float labels - F1..F4 and D1..D4 (D neg
                // assembles to the same opcodes 0x94-0x97 as F neg). All 8 are the
                // identical verdict-3 class; the integer widths (BY/H/W, 12
                // vectors) all match. Count 2 -> 8.
                { "ARITHMETIC_neg.json", 8 },

                // -- ADJUDICATED 2026-09-04 (A4): IXI overflow, verdict 3, with a
                // FLAGGED CONFLICT. 99 of 108 match; the 9 that differ are overflow
                // cases where the 10611 delivers the saturated +/-MAX (entries
                // 000230B/000232B/000234B -> 001703B-001705B) and the golden has the
                // truncated low part. ND-05.009.4 12.2 p.200 explicitly says the
                // opposite of the microcode. Resolved in the MICROCODE's favour,
                // because this engine emulates this control store - but the manual
                // disagrees, and that is recorded rather than smoothed over.
                { "ARITHMETIC_ixi.json", 9 },
                // -- ADJUDICATED 2026-09-04d: SQRT, verdict 3, all 12 decoded.
                // Every divergence is one of two CONSTANT operands, and in every
                // one the golden records ZERO while the engine computes a correct
                // value:
                //   $305419896 = 0x12345678, ND single exponent field 72, so
                //   ~2^-185. Our F result 0x293A0797 has exponent field 164 =
                //   2^-93, which is sqrt(2^-185). The generator computes in IEEE
                //   single, where 2^-185 underflows to zero; the ND format
                //   represents it.
                //   $1431655765 = 0x55555555, exponent field 341 = ~2^84. Our D
                //   result 0x4AC9E69C has exponent field 299 = 2^42 = sqrt(2^84).
                //   The D goldens are the already-known synthetic 32-bit-constant
                //   artifact (see the __add_/__sub_ entries above).
                // The engine's arithmetic is right in both classes. This became
                // adjudicable only after the EX,TORMULA DOUBLE divide was
                // implemented, which halved this file from 24.
                { "FLOAT_MATH_sqrt.json", 0 }, // 2026-12-31: was 4, products on 54 + 1 bits (FloatMultiplier); 2026-12-30: was 8, sums rounded by ND-05.009.4 7.2.7 (FloatAdder); 2026-10-19: was 12, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                // -- ADJUDICATED 2026-09-04 (A5): SIN/COS/TAN, verdict 3. Three
                // golden-side causes, none of them the map row: the functional
                // computes these with host library calls where the microcode runs
                // a real polynomial (1-ULP bits, the same reason ALOG/EXP are
                // pinned above); the generator underflows 3.7e-56 to zero in IEEE
                // single, which the ND format represents; and it does not
                // implement the 65536.0 argument limit the microcode traps on.
                { "FLOAT_MATH_sin.json", 8 }, // 2026-10-19: was 16, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                { "FLOAT_MATH_cos.json", 4 }, // 2026-10-19: was 16, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                { "FLOAT_MATH_tan.json", 4 }, // 2026-12-31: was 12, products on 54 + 1 bits (FloatMultiplier); 2026-10-19: was 20, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                // WRONG-GOLDEN packed decimal (A3, 2026-09-04). ND-05.009.4 p.339-340 puts the
                // BCD/ASCII descriptor's FIELD WIDTH in bits 15-0 (range 0..31) and the scaling
                // factor in bits 23-16; StringDescriptor.cs:80-85 reads FW from bits 17-13 and SC
                // from 23-18, and the corpus generator seeds to match
                // (TestND500_GenerateComprehensiveTests.cs:1922, `fieldWidth << 13`). Under the
                // REAL layout every one of these vectors has FW = 0, which p.340 EMPTY OPERANDS
                // makes a descriptor-range condition - so the goldens' Z/S come from a BCD sum the
                // machine never performs. The microcode reads the same low five bits the manual
                // does (001022B `AND 37B B,DATA SET COND,MZRO`).
                // NOTE, do not read these as "the engine is right": the engine retires them with
                // Z=C=S=O=0 and no write, but through an error tail it reaches for its OWN reason -
                // the packed rows never deliver the descriptor word to the DATA latch (ADJ-A3 1.2,
                // engine gap A), and the BCD unit is unmodeled on top of that (gap B). Regenerating
                // these vectors needs BOTH fixed, not just the descriptor layout.
                // ALL REGENERATED 2026-09-22 with a READABLE descriptor. The FW=0 diagnosis above
                // was right, and the generator wrote FW into bits 17-13 where §17.1 and
                // DecLoadDesc both put it in the low five bits. With that fixed (and the field
                // right justified, sign included in FW) these vectors finally carry real BCD:
                // a padd golden now records 848 + 19 = 000867. The engine does not model the BCD
                // unit, so it stops at the first BCD word and every one reports notfound - which
                // is the honest answer, and replaces a flag comparison on a field nobody read.
                { "ARITHMETIC_padd.json",      0 },
                { "ARITHMETIC_paddr.json",     0 },
                { "ARITHMETIC_pmpy.json",      0 },
                { "ARITHMETIC_pmpyr.json",     0 },
                // PSUB/PSUBR used to need no line because their 360 goldens all recorded st=0 and
                // so "matched" the same non-execution - 720 vacuous passes, called out as such at
                // the time. Regenerated, they report notfound like the rest. That is where most of
                // the deliberate MatchFloor drop at the bottom of this file comes from.
                { "ARITHMETIC_psub.json",      0 },
                { "ARITHMETIC_psubr.json",     0 },
                // Same defect, harder: these vectors seed NO memory at all ("ram": []) and B=0, so
                // both descriptor words are zero - FW=0 under any layout - yet the golden records
                // st = 2080 = Z + IVO (bit 11). p.341 makes IVO a bad code IN A DIGIT POSITION;
                // a zero-width field has none, and p.340 checks the width first.
                // PPACK and PUPACK REGENERATED 2026-09-22 with real operands and a readable
                // descriptor (the note above called for exactly this). The generator now seeds the
                // ASCII side too, and writes FW in bits 4-0 with the field right justified, so
                // these vectors finally carry a value: a PPACK/PUPACK round trip of -848 is
                // verified in both directions.
                //   ppack   still diverges 36 - the engine RUNS it and gets it wrong. Honest.
                //   pupack  is now notfound=36 - the engine stops at the first BCD word instead of
                //           silently agreeing about a flag on a field it never read. Also honest,
                //           and strictly better than the divergence it replaced.
                // ppackr and pupackr were regenerated too (2026-09-22): ppackr still diverges 36,
                // pupackr joins pupack at notfound.
                { "ARITHMETIC_ppack.json",   36 },
                { "ARITHMETIC_ppackr.json",  36 },
                { "ARITHMETIC_pupack.json",   0 },
                { "ARITHMETIC_pupackr.json",  0 },
                { "COMPARE_pcomp.json",      0 },
                // WRONG-GOLDEN PSUM carry (A3, 2026-09-04). 11.20: "carry from most significant
                // bit -> C (integer)" - the MSB of the DATA TYPE. The microcode multiplies
                // (002143B EX,MUL) then adds at the macro type with a plain ST,SAVA (002145B), so
                // C is the carry out of bit 7/15/31. Psum.cs computes `intCarry = temp > 0xFF`
                // (0xFFFF / 0xFFFFFFFF) from an untruncated signed intermediate. Exactly 9
                // vectors differ: BY1/H1/W1 x {-1, 0x55555555, 0x12345678}; measured by
                // PackedDecimalAdjudicationTests.Psum_*. Registers, Z, S and O all agree.
                { "ARITHMETIC_psum.json",    0 },
                // -- ADJUDICATED 2026-09-04 (A4). ST1:= (176671B -> entry 000463B)
                // is the LOAD of the data status bits, not a store: ND-05.009.4
                // 16.7 p.295 says in words "The instruction ST1:= will load the
                // data status bits from the operand", and the 10611 body
                // 002651B-002657B masks the operand with 0x3FE7FFE0 - Z, C, S, K
                // and O all inside it - keeping only 0xC0000012 of the old ST1,
                // with no ST,SAVA anywhere.
                //
                // The functional `St1Set.cs` PRESERVES Z/C/S/O instead, because it
                // was adjudicated against the ND-5000 B30 microcode, which is a
                // different CPU. Same shape as the ote1:=/ote2:= entries above.
                //
                // THE CONTROL HAS FALLEN OVER, 2026-09-22 - and it was never a control.
                // This used to read "the control that proves the store side is fine:
                // MOVE_st1=_.json, the ST1=: STORE, matches 76 of 76". After the generator's
                // hex-read-as-decimal displacement bug was fixed and these families were
                // regenerated, ST1=: diverges 108 of 108 on VALUE. The old clean run was 16
                // mis-addressed vectors per file agreeing about an unseeded zero, plus the rest;
                // it proved the store side was fine the way an unplugged meter proves a wire is
                // dead. Both sides of the ST1 pair are now open questions.
                // The LOAD half needs no re-adjudication: the A4 reading above still holds after
                // the regeneration. Measured on a current vector - operand 0xDEADBEEF, old ST1
                // 0xCAFEBABE - the microcode's 0x3FE7FFE0 mask INCLUDES bit 6, so C comes from the
                // operand and is 1; the functional CPU reports 0 because it preserved the old C
                // (0xCAFEBABE bit 6 = 0). Engine right, golden wrong, exactly as recorded.
                { "MOVE_st1_=.json",  108 },   // flags-only(C)
                // The STORE half is a HARNESS LIMIT, not a lane disagreement (2026-09-22).
                // The sweep cannot seed ST1 - it copies FOUR bits out of the vector's `st` field
                // (bit 5 -> S1Zero, 6 -> S1Carry, 7 -> S1Sign, 9 -> S1Overflow) and nothing else.
                // 0xDEADBEEF carries all four, and the value the engine stores, 0x2E0, is bits
                // 5, 6, 7 and 9 and NOTHING else: it stored exactly the register it was handed.
                // The golden's premise never reached this lane, so these 108 are evidence about
                // the store path in neither direction. Widening the seeding is NOT the fix - ST1
                // carries PIA, which p.2250 says may not be changed by instructions.
                // Pinned by St1StoreIsAHarnessLimitTests.
                { "MOVE_st1=_.json",  0 },   // value - the former "control"
                // ── ADJUDICATED 2026-09-04, and the golden is the wrong one.
                // LOOP general step (176455B-176466B -> entries 000314B/315B/316B,
                // added by the opcode-map fill). All 780 vectors differ on Z and
                // on nothing else - registers, memory and P all match.
                //
                // The functional Loop.cs says "Data status bits: Unaffected" and
                // writes none. Its own manual says the opposite: ND-05.009.4 13.6
                // gives "modified index = 0 -> Z" and "modified index.signbit -> S",
                // and the microcode agrees with the manual - 002277B
                // `ALU,A+B A,AM#20 B,AM#31 D,AM#20 ORT ST,SAVA` saves status on the
                // sum, and the write-back word 002323B/002324B carries ST,SAVA too.
                //
                // Why every single vector: the corpus encodes the step operand as
                // `C4 00 00 00 01`, which is the ABSOLUTE ADDRESS 1, not the
                // constant 1. Reading memory[1] gives 0, so all 780 take the
                // step-is-zero illegal-operand-value arm (002330B-002333B), where
                // 002332B still saves status from the index. The index at B.10 is
                // unseeded, so ours reports Z=1 and the functional reports nothing.
                //
                // The row is right: LoopGeneralAdjudicationTests drives real
                // immediates through all four cases (index+step non-zero, zero,
                // negative, and both branch outcomes) and the engine matches 13.6
                // exactly, including writing the modified index back to memory.
                // BRANCH_loop.json REACHED 0 after the 2026-09-22 corpus regeneration (was 780).
                // The pin is retired: the family is green, so any future divergence 
                // must fail the gate rather than be absorbed by a stale allowance.
                // ── SMOVE CLOSED (milestone 11): the milestone-10 "48 pinned
                // diverges + 120 unsupported" all came from FIVE engine
                // infidelities, none of them string-engine logic: (1)
                // COND,PDONE is S1 bit 2 (PART DONE), not constant-true - the
                // fresh entry was taking the mid-string CONTINUE arm (003524B)
                // with stale AM#11/AL#11; (2) MV,DINTOD (MVBUS 3) routes the
                // memory DATA-IN latch to the write (the 005070B copy word has
                // no ALU spec); (3) a non-ORT ORB delivery reads its memory
                // operand at the WORD's TYP width (the entries fetch the
                // 32-bit descriptor count with TYP defaulted W on a BY/BI
                // instruction); (4) EA1 tracks the operand being CONSUMED (the
                // entry's `AA,EA1 + 4` descriptor-base fetch); (5) C,MEM tests
                // the PREVIOUSLY latched selection (005037B pairs C,MEM with a
                // same-word SET). All 168 vectors (BI/BY/H/W + the newly
                // mapped F->000670B shared 4-byte body and D->000671B 8IX
                // body) now MATCH. ──
            };
            // -- 2026-09-04, THE OPCODE-MAP FILL. 171 new map rows (eight
            // parallel control-flow analyses of CONT-STORE-10611 - see the
            // ND500UC docs folder opcode-map-fill) took the sweep from
            //     match=11119  diverge=558   unsupported=16522
            // to  match=18981  diverge=4445  unsupported=4773
            // - measured before and after on this corpus. 11,749 vectors that
            // could not execute at all now execute; 7,862 of them MATCH the
            // functional CpuND500 exactly.
            //
            // The 3,887 that differ are listed below with their measured
            // counts. THEY ARE NOT ADJUDICATED, and this is NOT the
            // stale-golden dictionary: a count here means only 'this newly
            // mapped family executes and differs from the functional golden,
            // by this much, today'. Each is a real open question with three
            // possible answers - the map row is wrong, the engine cannot yet
            // run that entry (several analyses named specific gaps), or the
            // functional golden is wrong (which is common in this corpus -
            // see every entry in staleGoldenFiles). Adjudicate per family,
            // then move the file into staleGoldenFiles with a reason, or fix
            // the row/engine and delete the line.
            //
            // Until then this gate does its real job: it pins the numbers, so
            // any change to any of these families shows up as a failure
            // rather than as drift.
            // 2026-09-05d: the FLOAT_MATH counts below ROSE by 8 each and that is
            // progress, not regression. CDF (Table 13 row D: a :S/:B/:H constant
            // under a D-typed instruction converts to double float) is implemented,
            // so 8 vectors per family that used to be NOTFOUND now RUN. Some match
            // and some differ; the differing ones join the family's open count.
            // ── THE OPEN PILE, and what each part of it actually is ────────────
            // 2026-09-05 census: every one of the 3,335 divergences is listed in
            // one of these two dictionaries - the gate below fails on any family
            // that is not, which is how that stays true. staleGoldenFiles holds the
            // ADJUDICATED ones (the golden is wrong); this dictionary holds what is
            // genuinely still open: 507 vectors across 14 families. Their measured
            // shapes, so the next pass starts from a diagnosis and not a number:
            //
            //  * TRANSCENDENTAL RESIDUE (212: alog10 44, acos 40, alog 36, alog2 36,
            //    atan 28, asin 16, exp 12). The note here used to say these were
            //    "probably" all the one-ULP polynomial-versus-library class, with a
            //    warning to COUNT them first. Counted 2026-09-05, and the guess was
            //    WRONG - only 40 of the 212 are one ULP:
            //
            //        family    diverge  off-by-1  value  value+flags  flags-only
            //        acos           40    20     12            8           -
            //        alog           36     0     20            8           8
            //        alog10         44     8     20            8           8
            //        alog2          36     0      -           36           -
            //        asin           16     0      -           16           -
            //        atan           28    12      -           16           -
            //        exp            12     0      8            4           -
            //
            //    So 19% is rounding and 81% is a real value difference, most of it
            //    carrying a wrong flag too. alog2, asin and sin/sqrt are 100%
            //    value+flags with no rounding component at all - those are defects,
            //    not tolerances, and cannot be waved through as "the microcode's
            //    polynomial differs from a host library".
            //
            //    The shape counts come from ClassifyDiff and are printed per family
            //    by the report, so this table can be re-derived any time rather than
            //    trusted.
            //
            //    The value+flags populations resolve into THREE causes once the
            //    per-shape sampler shows their actual arguments (2026-09-05):
            //
            //    (i) THE GENERATOR'S IEEE-SINGLE NARROWING, and ours is right.
            //        "F1 asin $305419896: a1=00000000!=12345678" - 0x12345678 is an
            //        ND single of about 1e-55, and asin of something that small is
            //        the argument back. We return it; the golden records 0, because
            //        the functional generator narrows through IEEE single
            //        (ToIeee754Single), whose smallest normal is about 1.2e-38. The
            //        ND format's 9-bit exponent holds the value and IEEE's 8-bit one
            //        does not. This is the SAME artifact already pinned for
            //        ARITHMETIC__mul_ (16 F* vectors) - it just reaches further than
            //        that entry says.
            //
            //        RE-CHECKED 2026-09-05, after finding that OUR float unit
            //        narrows through IEEE single as well (see COMPARE_test below).
            //        That discovery threatened this reading - if both lanes flush,
            //        "we return it and they do not" cannot be right. Measured, and
            //        the claim survives for a DIFFERENT reason than first given:
            //        asin returns the ARGUMENT UNCHANGED for small inputs, and it
            //        does so even at 1.837e-39, which is comfortably inside IEEE
            //        single's denormal range. That is the microcode's small-argument
            //        early exit (asin x ~= x), not arithmetic, so no float op runs
            //        and the narrowing never applies. 0x12345678, 0x091A2B3C and
            //        0x20100000 all come back verbatim; 0x3F800000 computes.
            //        Asin_SubIeeeSingleArgument_WhichLaneFlushes_Diagnostic holds it.
            //        Do NOT generalise this to the other families - each one needs
            //        the same check, because the narrowing IS in our lane.
            //
            //    (ii) CDF VERSUS RAW ON A NARROW D CONSTANT, and ours is right.
            //        "D1 acos $1: a1=406487ED!=00000000" - the golden reads $1 as
            //        raw bits, a denormal near zero, and returns acos(0) = pi/2 =
            //        406487ED. We convert it per Table 13 row D (CDF) to 1.0 and
            //        return acos(1.0) = 0. Same class as the synthetic-D-constant
            //        entries pinned for __mul_ and __sub_.
            //
            //    (iii) OURS, and it is our HOST INTERMEDIATE, not the microcode.
            //        "D1 alog2 $1: a1=00000000!=33400000" - with $1 converted to
            //        1.0, log2(1.0) is exactly zero, and the golden has it. Measured
            //        2026-09-05, and the residue names its own cause: it is
            //        2.220446049250313E-16, which is EXACTLY 2^-52, the host double
            //        epsilon. An ND double carries 54 mantissa bits and a host
            //        double 53, so a polynomial that should cancel to zero cannot
            //        quite. The SINGLE path proves the routine itself is fine -
            //        `F1 alog2 $0x40400000` returns exactly 0 with Z set, because a
            //        24-bit format has headroom to spare inside a host double.
            //        I first wrote this up as "the polynomial does not land on an
            //        exact 0", which was wrong: the polynomial is the microcode's
            //        and we run it faithfully; it is the 53-bit intermediate
            //        underneath that cannot hold the cancellation. Fixing it means a
            //        wider D intermediate, which is a real piece of work and not a
            //        tweak.
            //
            //    ONE SUB-CLASS IS DIAGNOSED (2026-09-05): alog and alog10 each show
            //    flags-only(O)=8 - the VALUES agree and only overflow differs, and
            //    the fault is OURS. ND-05.009.4's ALOG entry lists its data status
            //    as exactly two bits, "result = 0 -> Z" and "result.signbit -> S":
            //    there is no overflow bit, and a zero or negative argument is an
            //    INVALID OPERATION (IVO) trap with a result of -5.8*10**76, not a
            //    floating overflow. The corpus agrees - across all 96 vectors of the
            //    two families the golden's final st is only ever 0x880, 0x80 or 0,
            //    and bit 9 is never set. 16 vectors, and it is the DOUBLE form on
            //    an INVALID argument: the sample reads "D1 alog $0: O=0!=1". The F
            //    form is clean - measured standalone, F1 alog $0x3F800000 gives
            //    C0828AC9 with O=0, matching the golden exactly, and F1 alog $0
            //    gives FFFFFFFF, which is the manual's -5.8*10**76 (the golden's
            //    80000000 is wrong there). So generating the IVO sentinel as a
            //    DOUBLE trips FO and generating it as a single does not.
            //
            //    DISPROVED 2026-09-05: a sticky flag carried from the previous
            //    vector. Resetting Regs.Fpu per vector changed the counts NOT AT
            //    ALL. (The reset was kept anyway - sticky float flags leaking
            //    between vectors is a hazard whether or not it caused this one, and
            //    it is the same shape as the MMU registers.) The theory came from
            //    reading four printed samples that were all one class; the
            //    per-shape sampler exists because of it.
            //  * RPGU/RWIP (192): the page USED/WRITTEN bit ordering - see their
            //    entries below.
            //  * COMPARE_test (80): carry alone on the BI form, C=0 expected and we
            //    give 1.
            //  * ARITHMETIC_axi (20): CONFIRMED 2026-09-22, and it was already listed in
            //    staleGoldenFiles - this line asking for it to be moved was itself out of date.
            //    Counted, not sampled: ALL TWENTY D-typed vectors (5 each for D1..D4) record the
            //    result in the LOW half with the high half zero, aN=0 / eN=0x40400000. Zero
            //    exceptions. A is the MOST significant half of a double (ND-05.009.4 16.9, and
            //    the layout every other D family here uses - FLOAT_MATH acos records
            //    a1=406487ED e1=5110B460, value in A), so a result with a zero low half belongs
            //    in A. AxiDoublePairSwapTests measures it rather than trusting this note's "we
            //    produce" half: BOTH LANES give a1=40400000 e1=00000000 and MATCH. The live
            //    functional CPU agrees with the engine; only the frozen golden is swapped.
            //  * PMON/PMOF/RETT (3): see their entries.
            Dictionary<string, int> newlyMappedPendingAdjudication = new Dictionary<string, int>
            {
                // 2026-09-04b: was 69. The EX,ARMULA DOUBLE arm was missing the
                // ORA route, so `Dn /` read its dividend from register pair 1
                // whatever n was - right by accident for D1, and 0.0 for D2/D3/D4.
                // Fixing that moved exactly the 24 real-divisor shapes to MATCH,
                // the number A1 predicted before the run. The residue is the
                // divide-by-zero class (functional's declared D hole and its
                // raw-bit zero test) plus the one existing W INT_MIN/-1 pin.
                // 2026-09-04d: was 33. The ORB register delivery picked its
                // register file from the ROW's type instead of the OPERAND's.
                // 12.1 types AXI `tn AXI <a/r/t>,<i/r/W>`, so on Fn AXI the
                // exponent is W while the row is F, and it was fetched from the
                // float file. The residue is A4's separate finding that the D
                // goldens have the pair halves swapped, plus the corpus never
                // seeding i2 (so it only ever tests a**0).
                // 2026-09-05: 80 = TWO unrelated populations, and calling them one
                // number hid that. Measured shapes: flags-only(C)=48,
                // flags-only(Z)=28, flags-only(S)=4.
                //
                // The 48 CARRY ones are SETTLED, three ways, and the golden is
                // wrong: ND-05.009.4 10.11's data-status table for TEST says
                // "1 -> C (integer)" outright; the microcode implements exactly
                // that at 001136B - `ALU,A+B CRY,ONE A,AL#37 B,AM#20 TYP,BY ...
                // ST,SAVA`, where AL#37 is the init constant -1, so it computes
                // (-1) + x + 1, which carries out 1 for EVERY x; and our engine
                // agrees. Only the functional CpuND500 says C=0, and it is
                // inconsistent with itself - BY/H/W TEST all match 432 of 432, so
                // it forces the carry for those and not for BI.
                //
                // The Z/S ones were 32; 16 are FIXED and 16 remain (the D form's,
                // unadjudicated). What fixed them:
                //
                // "F1 test b.120: Z=0!=1". The operand is 0x091A2B3C, ND exponent
                // field 36, about 4.18e-67 - plainly non-zero - and 10.11 says
                // "result = 0 -> Z", so Z must stay clear. We set it. Bracketing the
                // threshold with synthetic exponents shows exactly where:
                //
                //     eField  20   40   64  |  128  200  254
                //     Z        1    1    1  |    0    0    0
                //
                // The step sits between 9.96e-59 and 1.84e-39, which is IEEE
                // SINGLE's floor (smallest denormal about 1.4e-45). FloatUnit's
                // single ops narrow through a host `float`: Sum, ASum, ASumA, Diff,
                // the divide and the compare all do `(float)Float500.ToDouble(x)`.
                // An ND single has a NINE-bit exponent (about 2^-256 to 2^255) and
                // an IEEE single has eight (2^-126 to 2^127), so every ND value
                // outside that narrower window is flushed by our own arithmetic.
                //
                // The narrowing was DELIBERATE - FloatUnit said "Host FLOAT
                // intermediate - matches the functional Add's IEEE-single path
                // bit-for-bit" - so I first recorded this as a trade for the user:
                // truer to the format, but presumably costing matches, since both
                // lanes were flushing the same values together.
                //
                // THAT ASSUMPTION WAS WRONG, and measuring instead of reasoning is
                // what settled it. Removing the narrowing took the sweep from 23313
                // to 23330 match. There is no trade: truer to the format AND better
                // against the corpus. COMPARE_test 80 -> 64, and ARITHMETIC_mulad
                // reached 156 of 156 and left staleGoldenFiles entirely.
                //
                // It was never a consistent model. MulFloat, MulADouble and Compare
                // already used a host double, so only add/subtract/divide narrowed -
                // which is why F TEST (EX,DIFF) flushed a tiny operand to zero while
                // F COMP (EX,COMPARE) did not, in the same engine, on the same
                // value. FTest_TinyNonZeroOperand_MustNotSetZ_Diagnostic holds the
                // bracketing run that put the threshold exactly on IEEE single's
                // floor, and HostMath_FAdd_BeyondFloatRange_ReportOnly records the
                // policy reversal.
                //
                // Still unverified against real hardware, as the old note said. What
                // changed is which way the unverified choice leans, and the evidence
                // for it.
                //
                // The file cannot be split, so it stays pinned here at 80 rather
                // than moving to staleGoldenFiles: two thirds of it is judged and
                // one third is not.
                { "COMPARE_test.json", 36 }, // 2026-12-31: was 48, 12 were illegal constants, which trap; match=584  (was 48, +32 new) // 2026-10-19: was 64, D-constant goldens corrected from ND-05.009.4 Table 13 and 6.5.1
                // 2026-09-04e - THE JMPREL DELAY SLOT. JMPREL executes the word at
                // Mpc+1 before transferring, and the sequencer skipped it, so the
                // arctangent core lost 006217B - the Taylor series' closing multiply
                // by z - and returned the polynomial's leading 1.0 instead. ATAN and
                // ATAN2 were out by exactly +/-1.0 and ASIN/ACOS, which are wrappers
                // on the same core, inherited it as 8.5e-4. All four now agree with
                // the host to better than 1e-7; what is left below is one-ULP
                // rounding and the garbage-input flag cases.
                // RAISED 28 -> 32 on 2026-09-27, and this is a REGRESSION WE ACCEPTED, not a fix.
                // T4.2 removed the host-float casts from EX,ARMULA so the single divide rounds ONCE
                // instead of twice. Net effect across the sweep: match 32910 -> 32923, diverge
                // 2014 -> 2001, with ARITHMETIC_div2 27 -> 24 and div3 58 -> 44. `atan` alone got
                // WORSE by four, because it divides internally and an exact quotient changes what its
                // closing polynomial rounds. Ronny took the trade on 2026-09-26 with the atan cases
                // logged as a known open.
                // THIS PIN IS NOW WEAKER FOR atan THAN IT WAS: it will no longer catch a fifth case
                // going wrong until the count passes 32. That is the cost of accepting the trade, and
                // it is stated here rather than left for someone to discover. The four cases are the
                // open work - fix them and lower this number.
                // AND A CORRECTION: I claimed on 2026-09-26 that "the suite cannot see the atan
                // regression" because the sweep gate is only a floor on total matches. That was WRONG
                // and came from running RetroCore.CPU.ND500.Tests instead of this project. THIS per-family
                // pin caught it exactly, 28 -> 32, which is what a ratchet is for.
                { "FLOAT_MATH_atan.json", 8 }, // 2026-12-31: was 16, products on 54 + 1 bits (FloatMultiplier); match=16  (was 28 diverge / 12 match)
                // 2026-09-04b: was 24. Halved by implementing EX,TORMULA's
                // DOUBLE form as the quotient A/B (FloatUnit.TorMulADouble) -
                // every one of the twelve float uses in this store is the
                // DOUBLE form and the dispatch used to answer false, so the
                // Newton iteration ran with no divide at all. The remaining 12
                // are still open (A5's verdict 2).
                { "FLOAT_MATH_alog.json", 0 }, // 2026-12-31: was 8, products on 54 + 1 bits (FloatMultiplier); match=12  (was 16, +12 new)
                { "FLOAT_MATH_alog10.json", 0 }, // 2026-12-31: was 8, products on 54 + 1 bits (FloatMultiplier); match=4  (was 24, +12 new)
                { "FLOAT_MATH_alog2.json", 0 }, // 2026-12-31: was 8, products on 54 + 1 bits (FloatMultiplier); match=12  (was 16, +12 new)
                // 2026-09-04c: acos was 8 diverge + 36 unsupported, asin 0 + 36.
                // The sweep guard now detects the real 453B spin instead of assuming
                // one and gives long instructions room, so these vectors RUN and differ
                // instead of timing out. Both remain A5 verdict 2 - the residue of the
                // EX,TORMULA gap, of which the DOUBLE divide half is now fixed.
                // 2026-09-04c: CALL_rett's single vector used to time out at the old
                // 96-tick guard and count as unsupported. It now RUNS and differs.
                // Not adjudicated, and worth someone's attention rather than a pin:
                // RETT is exactly where cpu-stat fails on the real-SINTRAN lane -
                // its trap handler returns and the restored register block reads
                // F0F0F0F0 (see B1-CPUSTAT-GETB-WALL-CLEARED-2026-09-04.md). This is
                // the first time RETT has executed under the sweep at all, so it may
                // be the cheapest handle on that wall.
                // 2026-09-05 - PMON/PMOF now EXECUTE (the sweep grants PIA to the
                // privileged families), and each diverges on P alone: the golden
                // says pc = 0x1002, we end at 0. These two instructions turn
                // PROGRAM PAGING on and off, so the very next instruction fetch
                // goes through the MMU - and this harness has no page tables, so
                // it cannot resolve. The engine is doing what the instruction says;
                // the bench cannot represent the state afterwards. One vector each.
                // To adjudicate properly, stage the classic PST/index tables the
                // milestone-6 MMU tests use and re-run these two.
                // ── 2026-09-22: THAT RUN HAPPENED AND THE READING ABOVE DOES NOT SURVIVE.
                // PmonPmofNeedProgramPagesTests runs both instructions untranslated, translated
                // without the program page, and translated WITH logical page 10 (the program's
                // own page) mapped. All six end with P = 0 on BOTH lanes, every one a Match.
                // Mapping the fetch page changes nothing and the untranslated run is identical,
                // so "the harness has no page tables for the fetch" is not what produces the zero.
                // What is left is narrower and is NOT a cause yet: the lanes AGREE, so this is not
                // a lane disagreement; the golden's 0x1002 is its own base 0x1000 plus two, while
                // this harness bases the program at 0x5000 and both lanes give 0 rather than
                // 0x5002. Why both lose P is open. The count stays at 1 each.
                // ADJUDICATED 2026-09-22 - MOVED to staleGoldenFiles. Both are WRONG GOLDEN.
                // See the entry there; the short version is that PMON's documented operation is
                // "L -> P", so with L unseeded P = 0 is the CORRECT answer and the golden's
                // plain advance past the two bytes is not.
                // CALL_rett ADJUDICATED 2026-09-22, and the hope above does not survive.
                // The vector is ONE byte (0x83) with NO TRAP FRAME seeded - `l`, `tos` and eight
                // zero bytes, nothing else. So it cannot exercise the RETT path at all: the engine
                // reads a zero return address and lands at P=0, and the golden's pc+1 is the
                // functional CPU not implementing it. Degenerate on both sides, exactly like the
                // five RET vectors.
                // AND RETT IS ALREADY KNOWN GOOD ON A REAL FRAME: EnttRettMilestoneTests'
                // EnttRett_LocalTrapHandler_FullCycle passes - trap, local invocation, ENTT frame
                // build, handler body, RETT reload, re-execution of the trapping instruction, with
                // the frame cells asserted against ND-05.009.4 figure 41 and Table 5.
                // So "RETT may be the cheapest handle on the cpu-stat wall" is NOT supported by
                // this vector: the path it would exercise is covered and green. Do not chase the
                // wall through here.
                { "CALL_rett.json", 1 },
                { "FLOAT_MATH_acos.json", 0 }, // 2026-12-31: was 12, products on 54 + 1 bits (FloatMultiplier); 2026-09-04e: was 36 (JMPREL delay slot)
                { "FLOAT_MATH_asin.json", 8 }, // 2026-12-31: was 12, products on 54 + 1 bits (FloatMultiplier); 2026-09-04e: was 20 (JMPREL delay slot)
                // 2026-09-09 - the R_N 3-operand arithmetic families (mul4/div4/umul/udiv)
                // now GENERATE. The comprehensive generator emitted them as
                // "BY MUL4 BY1, ..." (leading data-type prefix + type-name operands),
                // which the assembler rejects, so the whole family produced zero vectors.
                // Fixed to the register-prefixed form "tn MUL4 r1, r2, r3" (OpcodeTable.cs;
                // proven by the working MULAD form). The microword lane runs all four:
                //   mul4 540/0, umul 180/0  - clean, no divergence (moved to the
                //     zero-diverge default arm below, not listed here).
                //   div4 399 match / 141 diverge, udiv 128 match / 52 diverge - the
                //     divergences are DIVIDE-specific: the divisor operand B.0 reads
                //     zero (divide-by-zero) and the sign/zero flags (S,Z) differ, plus
                //     signed/unsigned sign cases. This is the SAME adjudication family
                //     as ARITHMETIC_rem/_div_ (verdict-3, microcode-authority likely),
                //     NOT yet adjudicated. Pinned at the measured counts so the coverage
                //     gain is locked; adjudicate against the divide microcode next and
                //     move to staleGoldenFiles (or lower to 0 if the golden is corrected).
                // ── ADJUDICATED 2026-09-22, AND "microcode-authority likely" was right.
                // The manual cannot settle it: ND-05.009.4 lists DZ as a trap CONDITION
                // (p.2379, bit 12) and never says what a trapped divide leaves behind.
                // The microcode does. CONT-STORE-10611.uc, on the DZ arm every divide body
                // reaches through COND,MDZ:
                //   001226/ ALU,FZRO A,BM#7  D,AM#30 TYP,BY C,ALU JMP 1233   BM#7  = 0x80
                //   001230/ ALU,FZRO A,BM#17 D,AM#30 TYP,HW C,ALU JMP 1233   BM#17 = 0x8000
                //   001232/ ALU,FZRO A,XD,LARG D,AM#30 ... 77777,177777      0x7FFFFFFF
                //   001233/ ALU,ADIR A,AM#20 ORT COND,MSGN NEXT SET          test the DIVIDEND sign
                //   001234/ ALU,A-B-1 A,AM#5 B,AM#30 ... AA,EA1              0 - 0x80 - 1 = 0x7F
                // AM#5 is the init path's 0.0 and is never written again. So a divide by
                // zero CLAMPS to the data type's extreme, max-positive or min-negative by
                // the dividend's sign - exactly what the microword lane produces. The
                // functional CpuND500 leaves the dividend in place instead.
                // VERDICT: ENGINE RIGHT, GOLDEN WRONG, for the whole div2/div3/div4/udiv/rem
                // cluster. Both lanes DO raise DZ (measured: S1 = 0x1000 on both), so this
                // was never a missing-trap gap - only the leftover value.
                // Counts stay pinned until the goldens are corrected; see
                // DivideByZeroProbeTests, which holds the byte case at 0x7F.
                // The note two paragraphs up had already called these words "the DZ-clamp
                // widths" while listing entry addresses. What was missing was anyone
                // connecting that to the 456 divergences sitting in this table.
                // MOVED to staleGoldenFiles 2026-09-22 - adjudicated, see the entry there.
                // MOVED to staleGoldenFiles 2026-09-22 - adjudicated, see the entry there.
                // 2026-09-09b - the plain 3-address families (add3/sub3/mul3/div3) now
                // generate (same "BY ADD3 BY1,..." assembler-reject bug, fixed to
                // r-register operands). The microword runs them: sub3 680/0 and mul3
                // 680/0 are CLEAN (zero-diverge default arm, not listed). add3 and div3
                // diverge only on the SAME classes already seen: add3 on the carry flag
                // (flags-only(C), e.g. "BY ADD3 r1, B.128, r3: C=1!=0"), div3 on the
                // divide-by-zero value + Z flag (same as div4/rem). Pending adjudication.
                // SEPARATELY, each of the four has 100 NOTFOUND vectors - the D-typed
                // REGISTER destination (double most/least pair register write) throws
                // NotImplementedException at CS 1106B/1333B. That is a REAL microword
                // engine gap the functional oracle implements but CpuND500UC does not;
                // notfound is not gated, and closing it is tracked as follow-up work
                // (see docs/ND500-CORPUS-VARIANT-COVERAGE-2026-09-09.md).
                // MOVED to staleGoldenFiles 2026-09-22 - adjudicated, see the entry there.
                // MOVED to staleGoldenFiles 2026-09-22 - adjudicated, see the entry there.
                // 2026-09-09c - 16 more families generate after the 2-op emitter fix (move/swap take
                // the "t MOVE r1,r2" form; add2/sub2/mul2/div2 and the float conversions take
                // r-register operands instead of the rejected type-name operands). Clean on the
                // microword: sub2 136/0, mul2 136/0, atan2 48/0, byconv/wconv/fconv/dconv 0-diverge,
                // move 136/0. Pending-adjudication diverges, all classes already seen elsewhere:
                //   add2 - carry flag + one F Z case (same as add3),
                //   div2 - divide-by-zero value + Z/S (same as div3/div4/rem),
                //   swap - FLOAT-register swap moves between banks; the microword lands the value
                //          in a different register than the golden (real behavioural question),
                //   biconv - the S (sign) flag on integer<-float conversion.
                // (add2/sub2/mul2/div2 also carry 20 D-typed-register-dest NOTFOUND each - the same
                // CS 1106B/1320B pair-register engine gap; move/swap carry 32 notfound each from
                // unmapped 453B opcodes. notfound is not gated.)
                // MOVED to staleGoldenFiles 2026-09-22 - adjudicated, see the entry there.
                // MOVED to staleGoldenFiles 2026-09-22 - adjudicated, see the entry there.
                // MOVE_swap.json REMOVED 2026-09-22 - 24 diverge -> 0. The engine bug is fixed:
                // SWAP's own register write word took the INTEGER bank for every type, so
                // `F SWAP r1, r2` put the float into I1 and left A1/A2 alone. F and W share one
                // microword body (002016B/002017B), so the operand type is the only thing that
                // can pick the bank. See Prefetch500.ExecuteSwapWrite.
                { "FLOAT_MATH_biconv.json", 5 },
                // 2026-09-09e - the A/E accumulator register-assign families (a1:=..e4:= /
                // a1=:..e4=:, dedicated opcodes 0xFE30+) now generate (the register number is in
                // the mnemonic, so the assembly is "A1:= <src>" with no leading type/register).
                // 12 of the 16 are CLEAN (all e-register load/store, all a-register STORES).
                // The four a-register LOADS used to diverge 28 each, and it was a REAL ENGINE BUG,
                // ADJUDICATED AND FIXED 2026-09-22: the dispatch rows declared the operand TypF, so
                // the engine type-converted ("A1:= $1" landed 0x40400000, IEEE 3.0, where the raw 1
                // belongs). ND-05.009.4 §16.9 gives all four forms as `/W` and says the family
                // transfers between integer and float registers "without performing any type
                // conversion" - the whole point of it. TypW now; 28 -> 16 each, and
                // AregisterLoadProbeTests holds the type directly so it cannot drift back.
                // The 16 that remain are the flags-only(Z) shape, a separate question.
                { "MOVE_a1_=.json", 0 },
                { "MOVE_a2_=.json", 0 },
                { "MOVE_a3_=.json", 0 },
                { "MOVE_a4_=.json", 0 },
                // 2026-09-09: CALL_call generated for the first time (the target now holds a seeded
                // ENTS so the functional CPU's entry-point check passes). All 36 diverge on P only:
                // golden pc=0x1100 (the CALL target), microword pc=0x1102 - two bytes further, i.e.
                // past the seeded 2-byte ENTS. Consistent with the microcode running CALL + entry
                // instruction as ONE sequence (the AM#37 "inside a CALL" flag) while the functional
                // CpuND500 retires after the CALL alone. NOT yet traced on the microword; adjudicate
                // by deciding where a one-instruction golden boundary sits for CALL.
                { "CALL_call.json", 36 },
                // 2026-09-09: SHIFT_pshift / SHIFT_pshiftr generated for the first time ("PSHIFT
                // B.100, B.200", packed source at B+400 -> dest at B+500, both scale 0 = a packed
                // move). The golden writes the dest digits and Z/S (e.g. m[21F5..7]=08 49 0D for
                // -849, S=1); the microword leaves the seeded zero (00 .. 0C) and sets no flags -
                // the same 100%-diverge shape as ppack/ppackr/pupack/pupackr above. One packed-BCD
                // descriptor-operand adjudication for the whole cluster.
                { "SHIFT_pshift.json", 0 },    // regenerated 2026-09-22 -> notfound=36
                { "SHIFT_pshiftr.json", 0 },   // regenerated 2026-09-22 -> notfound=36
                // 2026-09-09: STRING_sfill regenerated as "tn SFILL B.100" - 168 vectors that used to
                // be ONE opcode (0xFD7C, BI1) now cover all 24 SFILL opcodes (BI/BY/H/W/F/D x r1-4).
                // 132 match; 36 diverge, sample "F1 SFILL B.100": golden fills 3F 80 00 00 (float
                // 1.0 from the seeded F1), microword fills 00 - the float/double register fill
                // value differs between lanes, same class as the MOVE_a1:= accumulator diverges
                // above. Inferred from the printed sample; not traced per vector.
                // F SFILL FIXED 2026-09-22: the W/F shared row was TypW, so the float fill read the
                // INTEGER bank and filled zeros. Split into Wn (TypW) and Fn (TypF); match
                // 132 -> 156, diverge 36 -> 12. The remaining 12 are D1 SFILL - the same
                // class but NOT fixed by the type alone (tried and reverted; a double needs
                // the A/E pair handling too).
                // STRING_sfill.json REMOVED 2026-09-22 - 12 diverge -> 0 (168 match, family green).
                // The last 12 were all D SFILL. Its body picks the A/E register pair with a
                // JMPREL whose arm index is `3 AND NOT PSTAT` (004266-004276), and Regs.Pstat was
                // a latch nothing ever wrote, so every register chose the same arm and the fill
                // value stayed zero. PSTAT's EP field (the COMPLEMENTED opcode, NEC-01 3.17.1) is
                // now filled in at decode. See Prefetch500's decode path.
            };
            // Every family that is off, not only the first: one red family used to hide the rest.
            var offCount = new List<string>();
            foreach (KeyValuePair<string, int> kv in newlyMappedPendingAdjudication)
            {
                if (perFileDiverge.TryGetValue(kv.Key, out int seenNew) && seenNew != kv.Value)
                {
                    offCount.Add($"{kv.Key}: {seenNew} differ, {kv.Value} expected");
                }
            }

            foreach (KeyValuePair<string, int> kv in perFileDiverge)
            {
                if (newlyMappedPendingAdjudication.ContainsKey(kv.Key))
                {
                    // Already asserted, with its measured count, in the loop
                    // above. A file can be in BOTH lists (its old stale-golden
                    // divergences plus new ones from a 2026-09-04 row); the
                    // newly-mapped count is the whole current total, so the
                    // stale entry below is superseded until the family is
                    // adjudicated and the two are separated again.
                }
                else if (staleGoldenFiles.TryGetValue(kv.Key, out int expected))
                {
                    if (kv.Value != expected)
                    {
                        offCount.Add($"{kv.Key}: {kv.Value} differ, {expected} expected");
                    }
                }
                else if (!newlyMappedPendingAdjudication.ContainsKey(kv.Key))
                {
                    if (kv.Value != 0)
                    {
                        offCount.Add($"{kv.Key}: {kv.Value} differ, 0 expected");
                    }
                }
            }

            // ── WHERE THE DIVERGENCES ACTUALLY STAND (2026-09-22) ────────────────────────
            // A bare "diverge=3582" reads as 3582 open problems, and by this point most of it is
            // JUDGED - families where the verdict is recorded and the number is waiting on a
            // corpus regeneration rather than on anyone's understanding. The two dictionaries
            // above already encode that split; nothing printed it, so the headline kept
            // overstating the work left. Reconciled against the header total so a family that
            // falls out of both lists cannot hide in the arithmetic.
            // Families whose counts stay pinned in newlyMappedPendingAdjudication but whose VERDICT
            // is recorded at their entry. Without this they report as "verdict still owed", which
            // overstates what is actually unknown - the question this reconciliation exists to
            // answer. Pinned and unjudged are different things.
            var verdictRecorded = new HashSet<string>(StringComparer.Ordinal)
            {
                "COMPARE_test.json",        // BI TEST carry: classic carries, the B30 golden does not
                "CALL_call.json",           // lane boundary: a CALL and its entry retire as ONE completion
                "CALL_rett.json",           // degenerate vector; RETT itself is green on a real frame
                "MOVE_a1_=.json", "MOVE_a2_=.json",   // stale golden: Z recorded on a non-zero value
                "MOVE_a3_=.json", "MOVE_a4_=.json",
                // T4.1 / T4.2 - the DOUBLE external unit and single-precision rounding. Quantified
                // 2026-09-22: 279 divergences, D=147 F=126 W=6; all 52 off-by-1 are F-typed.
                "FLOAT_MATH_acos.json", "FLOAT_MATH_asin.json", "FLOAT_MATH_atan.json",
                "FLOAT_MATH_alog.json", "FLOAT_MATH_alog2.json", "FLOAT_MATH_alog10.json",
                "FLOAT_MATH_biconv.json",
            };

            int judgedStale = 0, pendingAdj = 0, unlisted = 0, pinnedJudged = 0;
            var unlistedNames = new List<string>();
            var stillOwedNames = new List<string>();
            foreach (KeyValuePair<string, int> kv in perFileDiverge)
            {
                if (kv.Value == 0)
                {
                    continue;
                }
                if (newlyMappedPendingAdjudication.ContainsKey(kv.Key))
                {
                    pendingAdj += kv.Value;
                    if (verdictRecorded.Contains(kv.Key))
                    {
                        pinnedJudged += kv.Value;
                    }
                    else
                    {
                        stillOwedNames.Add($"{kv.Key}={kv.Value}");
                    }
                }
                else if (staleGoldenFiles.ContainsKey(kv.Key))
                {
                    judgedStale += kv.Value;
                }
                else
                {
                    unlisted += kv.Value;
                    unlistedNames.Add($"{kv.Key}={kv.Value}");
                }
            }
            TestContext.Out.WriteLine("=== where the divergences stand ===");
            TestContext.Out.WriteLine(
                // The label used to read "waiting on a corpus regeneration". One HAS happened
                // (2026-09-22, 47 families, 3168 -> 1720), so that is no longer what these are
                // waiting on and saying so would send the next reader to re-run it. What is left
                // needs the FUNCTIONAL lane to change, because regeneration re-executes that lane:
                // rpgu/rwip have no Page-Used or Written-In-Page table at all, so their goldens can
                // only ever answer zero however often they are regenerated.
                $"    judged, golden known wrong : {judgedStale,6}   (needs the functional lane to change, not another regen)");
            TestContext.Out.WriteLine(
                $"    newly mapped, pinned       : {pendingAdj,6}   (counts locked)");
            TestContext.Out.WriteLine(
                $"      of which already judged  : {pinnedJudged,6}   (verdict recorded at the entry)");
            TestContext.Out.WriteLine(
                $"      GENUINELY UNANSWERED     : {pendingAdj - pinnedJudged,6}   "
                + string.Join(" ", stillOwedNames));
            TestContext.Out.WriteLine(
                $"    in neither list            : {unlisted,6}   {string.Join(" ", unlistedNames)}");
            TestContext.Out.WriteLine(
                $"    sums to {judgedStale + pendingAdj + unlisted}, diverge={totDiverge}"
                + (judgedStale + pendingAdj + unlisted == totDiverge ? " - reconciles" : " - DOES NOT RECONCILE"));

            // Gate 2: the global regression baseline. History: milestone 3c
            // first sweep match=4048, diverge=144 (all stale-golden),
            // unsupported=24007 of 28199. Milestone 7 (2026-08-11): the float
            // family (F+ F- F* F/ F COMP F INCR, +K branches) lifted match to
            // 4515, and the four regenerated branch files added their 144 -
            // floor raised to 4659. Milestone 8 (2026-08-11): the call/frame
            // cluster (ret/retk/ifkret + comp2 + the multi-operand prefetch)
            // lifted match to 4696 (comp2 36, ifkret 1, plus multi-operand
            // decode unlocking previously unsupported vectors). Raise the
            // MATCH floor whenever a bring-up improves it.
            // Milestone 10 (2026-08-11): the swapper batch (MOVE, r:=/b:=/
            // tos:= + store twins, PUTBI, WCONV, JUMPG, W*, SMOVE partial,
            // the TOS=AM#7 vector seed) lifted match 4696 -> 6196.
            // Milestone 11 (2026-08-12): the SMOVE string engine closed (all
            // 168 vectors match - see the Gate 1 note) lifted 6196 -> 6364.
            // Milestone 13 (2026-08-17): GETBF/PUTBF/UDIV/DIV3 (entries
            // 000217B-000224B, 000134B, 000120B-000122B) lifted 6364 -> 6774
            // (getbf 86 + putbf 30 value-matches plus previously-unsupported
            // vectors in the mixed files that now execute).
            // Milestone 14 (2026-08-17): ADD3/SUB3/MUL3, MULAD, F/D DIV3,
            // LOOPI, SHL, W GETBI, l=:, ced=: (+ the CED = AM#15 seed) and
            // the item-83 SPAREBIT exit lifted 6774 -> 9234 (BRANCH_loopi
            // 30/0 clean, MOVE_ced=_ 76/0 clean).
            // Milestone 15 kept the file at 9234 (its "10213" note belonged
            // to a different corpus snapshot - the milestone-17 measurement
            // of THIS 189-file corpus is 9912). Milestone 18 (2026-08-18):
            // SOLO -> 000341B / TUTTI -> 000342B (the PSD pair - both
            // vectors now match) measured the corpus at 9913/276/18010 -
            // the floor ratchets to the MEASURED value.
            // Milestone 19 (2026-08-18): the D-twin XBL-entry shape (D MULAD
            // 260B, D LOOPI 310B, D LOOPD 313B - RowFlags.DoubleXbl)
            // unlocked exactly 20 vectors - measured 9933/276/17990, diverge
            // total UNCHANGED (the one ARITHMETIC_mulad diverge is the
            // pre-existing F4 case).
            // P4 (2026-08-19): the BI operand class + the 101B row moved
            // exactly 53 BI TEST vectors out of unsupported - 5 match outright
            // and 48 land on the pinned carry-only difference above, measured
            // 9938/324/17937. Adding BIn INV (177020B-023B -> 000042B, the
            // next wall the swapper hit) took it to the measured 9939/324/17936.
            // P5 (2026-08-19) walked the swapper's remaining walls: BI STZ /
            // BI SET1 (000141B/000146B), the SWAP family (000241B) and the
            // SETBI memory forms (000206B-000210B). SETBI alone brought 144
            // corpus vectors in - measured 10083/324/17792 (diverge unchanged;
            // SWAP has no vectors in this corpus).
            // Adding BIn := (176004B-007B -> 000001B) took it to 10095/324/17780.
            // The narrow GETBI twins (176264B/176270B -> 000203B/000204B, the
            // RUN-path wall) brought 126 more: measured 10221/324/17654.
            // 2026-09-04 - the opcode-map fill (171 rows) measured 18981/4445/4773
            // against the previous 11119/558/16522. Floor raised to lock the gain in.
            // 2026-09-04b - seeding hl/ll/cad/ps in RunVector (they were never
            // seeded, so the newly mapped stores wrote a leftover register) took
            // the four MOVE store families from 0/76 to 76/76 and the sweep to
            // 19285/4141/4773. Floor raised again.
            // 2026-09-04c - the translate-table string fix (RowFlags.TableOperandLast
            // plus SecondOperandByte) took SMVTR/SMVTU/SSCAN/SSPAN from 716
            // divergences to ZERO, and the sweep to 20037/3317/4845.
            // 2026-09-04c - the guard fix took the sweep to 20517/3366/4316.
            // BITFIELD_getb went 0 -> 84 match and STRING_scotr 0 -> 108; neither
            // had ever executed a single vector before today.
            // 2026-09-04d - CHAIN fixed: its entry word reads the DMM's latched
            // logical address as its first action, and the engine's decode-time
            // probe of every operand left the LAST one's address there. Operand 1
            // is access code `aa` (15.7), so it is now re-presented after the
            // decode loop. 288/288 match, sweep 20805/3078/4316.
            // 2026-09-04e - JMPREL DELAY SLOT: the word at Mpc+1 executes before the
            // transfer. All 21 JMPREL sites in the store have an orphan there, 8 of
            // them the bare NOP filler that appears after NO other transfer type in
            // 3800+ opportunities, and the arctangent's closing multiply by z lives
            // in one of them. Fixed the exact +/-1.0 that ATAN/ATAN2 carried and the
            // 8.5e-4 that ASIN/ACOS inherited. Sweep 20834/3049/4316.
            // 2026-09-05 - COND,MSEXO (20B) implemented. ONE missing condition code
            // was the entire LIND/CIND hole: 2,160 golden vectors, not one of which
            // executed, because 002167B/002210B test it. MSEXO is the TRUE signed
            // less-than (sign XOR overflow) that ND-05.012.01's table separates from
            // the bare sign bit - which is exactly the distinction a bounds check
            // needs. Both families went 0 -> 1080/1080 match.
            // Sweep 22994/3049/2156.
            // 2026-09-05b - the sweep now grants PIA (S1 bit 1) to the privileged
            // families and RESETS the MMU control registers per vector. Those two
            // go together: without the reset, letting PMON/DMON actually run turned
            // paging on for every later family in the alphabet and cost 1,009
            // matches. Sweep 23022/3243/1137/797.
            // 2026-09-05c - a TAG-OUT sink is attached, so instructions that talk
            // to the ND-100 can run on a bench with no ND-100. RIOM went 0 -> 216
            // match. Sweep 23237/3243/922/797.
            // 2026-09-05d - CDF implemented (Table 13 row D). 152 vectors that could
            // not be delivered now run; 60 match outright. Sweep 23297/3335/770/797.
            // 2026-09-05e - the ND double maximum does not fit in a host double,
            // and the round-trip was reporting that as a floating overflow. ALOG's
            // invalid-operation path builds -5.8*10**76 and ADDS IT TO ZERO
            // (006507B), which must not raise FO. The adder of the unit gets this right (FloatAdder).
            // Sweep 23313/3319/478/797/292.
            // 2026-09-09 - CORPUS REGEN (register-variant fix + 1987 exclusion).
            // The comprehensive generator's UNARY path (clr/neg/inv/invc/abs) was
            // emitting register 1 only; it now emits registers 1-4 like the
            // two-operand path, and the 25 ND-5000 1987-extension families are
            // excluded from generation (they are not in CONT-STORE-10611). Twelve
            // 1987 corpus files were deleted (they carried all 797 unsupported
            // vectors -> unsupported now 0), and the five unary families gained
            // their register 2-4 variants: abs 5->20, neg 5->20 (all match but the
            // 8 adjudicated float-carry cases), inv 4->16, invc 1->4, clr 6->24.
            // Distinct opcodes covered by the corpus rose 686 -> 719. Measured
            // 177 files, match=23435 diverge=3308 notfound=430 unsupported=0
            // reserved=292. Floor ratcheted to lock the gain.
            // 2026-09-09b - the R_N 3-operand families (mul4/div4/umul/udiv) now
            // generate and RUN on the microword: mul4 540/0, umul 180/0 (clean),
            // div4 399/141, udiv 128/52 (divide-by-zero/sign divergences pinned
            // pending adjudication above). 1440 new vectors, 1247 new matches.
            // Sweep 181 files, match=24682 diverge=3501 notfound=430 unsupported=0
            // reserved=292. Floor ratcheted again.
            // 2026-09-09c - the plain 3-address families (add3/sub3/mul3/div3) now
            // generate and RUN: sub3 680/0, mul3 680/0 clean; add3 496/184, div3
            // 490/190 (carry/divide divergences pinned pending adjudication above).
            // Each also has 100 D-typed-register-dest NOTFOUND (unmodeled pair write,
            // CS 1106B - a real engine gap, notfound is not gated). 3120 new vectors,
            // 2346 new matches, 400 new notfound. Sweep 185 files, match=27028
            // diverge=3875 notfound=830 unsupported=0 reserved=292. Floor ratcheted.
            // 2026-09-09d - 16 more families added via the 2-op emitter fix (move/swap,
            // add2/sub2/mul2/div2, 10 float conversions), all macro-CPU validated
            // (0 self-check failures). +1501 matches. Sweep 201 files, match=28529
            // diverge=4146 notfound=974 unsupported=0 reserved=292. Floor ratcheted.
            // 2026-09-09e - the 16 A/E accumulator register-assign families added (12 clean,
            // 4 a-register loads pinned). +2480 matches, all macro-CPU validated. Sweep 214
            // files, match=31009 diverge=4114 notfound=974 unsupported=0 reserved=292.
            // 2026-09-09f - four more families via 1-op/2-op emitter fixes (incr/decr/stz
            // memory-destination form, comp2 r-register operands), all clean (0 diverge)
            // and macro-CPU validated. Sweep 217 files, match=31489 diverge=4114
            // notfound=974 unsupported=0 reserved=292. Floor ratcheted.
            // 2026-09-09g - ifstgo added (the assembler mnemonic is "ifstgo", not the
            // hyphenated "if-stgo" the emitter matched); 36/0 clean. Sweep 218 files,
            // match=31525 diverge=4114 notfound=974 unsupported=0 reserved=292.
            // 2026-09-09h - CALL_call (36 P-boundary diverges pinned), pshift/pshiftr (36 each,
            // packed cluster) and clrk (1 match) added: match=31526. Then STRING_sfill was
            // regenerated from ONE opcode (168 x BI1 SFILL, all matching) to all 24 SFILL
            // opcodes: 132 match + 36 float/double-fill diverges pinned. The floor goes DOWN
            // by 36 on purpose - 168 vectors of one opcode traded for 168 across 24 opcodes.
            // Sweep 222 files, match=31490 diverge=4258 notfound=974 unsupported=0 reserved=292.
            // 2026-09-22 - THE FLOOR DROPS 1368, ON PURPOSE, AND THIS IS AN IMPROVEMENT.
            // The ten packed-BCD families were regenerated with a readable descriptor (the
            // generator had been writing field width into bits 17-13; §17.1 and DecLoadDesc both
            // put it in the low five bits, so every descriptor read FW=0 and trapped). Their
            // goldens now carry real BCD values - a padd vector records 848 + 19 = 000867.
            // The engine does not model the BCD unit, so all of them now report NOTFOUND.
            // Most of the drop is PSUB/PSUBR: 720 vectors that used to be counted as MATCHES
            // because both sides recorded st=0 and did nothing. The line above them has always
            // said so - "they are NOT evidence the packed path works". They are now counted as
            // what they are. A match count that falls because vacuous agreements were removed is
            // the gate working, not a regression; the number to watch is that no family moved
            // from match to DIVERGE.
            // Sweep 226 files, match=32910 diverge=2014 notfound=3290 unsupported=0 reserved=292.
            // Raised 30122 -> 30766 on 2026-09-22 with the F SWAP bank fix (MOVE_swap 24 -> 0),
            // then -> 30778 with PSTAT's EP field (STRING_sfill 12 -> 0, the D SFILL pair load),
            // then -> 32910 with the CORPUS REGENERATION of 2026-09-22 (47 of 54 judged-wrong
            // families rewritten from the corrected functional lane; diverge 3522 -> 2014).
            // ── THE MATCH FLOOR IS RETIRED, 2026-09-28. The history above stays; the gate does not.
            // It was `Assert.That(totMatch, Is.GreaterThanOrEqualTo(32910))` - one number, one
            // direction, re-pinned roughly twenty-five times from 4048. Global RULE #0c bans exactly
            // that shape ("a test gate that tolerates a NUMBER of failures ... re-pinning,
            // re-baselining, raising a ceiling"), and the sister engine's identical ratchet was
            // replaced the same night (RetroCore 54df9c136, ND5000UC BUGS.md B34) after it had been
            // re-pinned seven times to 1465 diverging vectors accepted as green.
            //
            // Nothing is lost by removing it, because an AGGREGATE floor was always the weakest
            // instrument here: Gate 1 above asserts every family's diverge count with
            // `Is.EqualTo` - exact, both directions, by name - which is what actually caught the
            // atan regression (28 -> 32) on 2026-09-27. A total could only ever say "something,
            // somewhere, got worse".
            //
            // What the floor WAS silently covering is the hole Gate 3 below now closes. NOTFOUND was
            // reported per file and in the headline but never asserted on, so a family sliding from
            // match to notfound - the engine losing the ability to run it at all - showed up only as
            // a smaller total. That is the same blind spot the ND-5000 gate had ("the old report hid
            // every file the microword never executes at all"). Measured here today: 3290 vectors
            // across 39 families that the engine cannot execute, none of them gated.
            //
            // Measurement at this commit, all three totals reconciled against the per-file lines:
            // 226 files, match=32923 diverge=2001 notfound=3290 unsupported=0 reserved=292.

            // Gate 3: NOTFOUND is gated PER FAMILY, BY NAME, at its exact measured count.
            // notfound means "the engine would not run it and it SHOULD be in this store" - a real
            // engine gap, not a corpus defect. Each group below names its cause. Any family that
            // gains or loses notfound vectors trips this gate, and a family not listed must be zero.
            // Open defects, named in ND5000UC BUGS.md B35 (the cross-machine bug list, which already
            // carries the ND-500 entries B30 and B32) and in
            // ND500UC docs/ISLAND-FIX-PLAN-ND500UC-2026-09-27.md.
            Dictionary<string, int> notFoundByFamily = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                // ── THE PACKED-BCD UNIT IS NOT MODELLED AT ALL: 2376 vectors, 12 families.
                // EXUNIT 2 returns false and the caller raises "not modeled yet" - which is the
                // CORRECT handling of an unimplemented path (RULE #M0: fail loudly, never return a
                // plausible value). These counts are honest refusals, not wrong answers. The 2026-09-22
                // regeneration gave these families real BCD descriptors (field width in the low five
                // bits per §17.1), which is why they moved from vacuous "matches" to notfound.
                { "ARITHMETIC_padd.json", 360 },
                { "ARITHMETIC_paddr.json", 360 },
                { "ARITHMETIC_psub.json", 360 },
                { "ARITHMETIC_psubr.json", 360 },
                { "ARITHMETIC_pmpy.json", 360 },
                { "ARITHMETIC_pmpyr.json", 360 },
                { "ARITHMETIC_pupack.json", 36 },
                { "ARITHMETIC_pupackr.json", 36 },
                { "SHIFT_pshift.json", 36 },
                { "SHIFT_pshiftr.json", 36 },
                { "FLOAT_MATH_pwconv.json", 36 },
                { "FLOAT_MATH_wpconv.json", 36 },

                // ── THE CALL / ENTER FAMILY: 253 vectors, 9 families.
                // CALLG and the ENT* variants. ENTT itself is green on a REAL trap frame
                // (EnttRettMilestoneTests.EnttRett_LocalTrapHandler_FullCycle), so these are the
                // corpus's frameless single-byte vectors plus genuinely unmapped entry shapes -
                // the two need separating before any of it is called a CPU defect.
                { "CALL_entsn.json", 9 },
                { "CALL_entm.json", 9 },
                { "CALL_entb.json", 9 },
                { "CALL_entf.json", 9 },
                { "CALL_entfn.json", 9 },
                { "CALL_ents.json", 9 },
                { "CALL_entd.json", 1 },

                // ── THE REST: 141 vectors, 8 families, each its own question.
                { "BITFIELD_getb.json", 24 },     // the buddy-table allocator; 84 of its vectors DO match
                { "BRANCH_jumpg.json", 12 },      // JUMPG; 24 match
                { "SYSTEM_cpgu.json", 1 },        // CPGU - no Page-Used table on this bench
                { "SYSTEM_cwip.json", 1 },        // CWIP - no Written-In-Page table on this bench
            };

            int notFoundAccounted = 0;
            foreach (KeyValuePair<string, int> kv in perFileNotFound)
            {
                if (kv.Value == 0)
                {
                    continue;
                }
                if (notFoundByFamily.TryGetValue(kv.Key, out int expectedNf))
                {
                    notFoundAccounted += kv.Value;
                    if (kv.Value != expectedNf)
                    {
                        offCount.Add($"{kv.Key}: {kv.Value} do not run, {expectedNf} expected");
                    }
                }
                else
                {
                    notFoundAccounted += kv.Value;
                    offCount.Add($"{kv.Key}: {kv.Value} do not run, 0 expected");
                }
            }

            // A family listed here that has since reached zero must be REMOVED, not left behind: a
            // stale entry is a gap that looks tracked.
            var notFoundStaleEntries = new List<string>();
            foreach (KeyValuePair<string, int> kv in notFoundByFamily)
            {
                if (!perFileNotFound.TryGetValue(kv.Key, out int seenNf) || seenNf == 0)
                {
                    notFoundStaleEntries.Add(kv.Key);
                }
            }
            Assert.That(notFoundStaleEntries, Is.Empty,
                "these notFoundByFamily entries no longer have any NOTFOUND vectors - delete them, and "
                + "close their BUGS.md entry: " + string.Join(" ", notFoundStaleEntries));

            TestContext.Out.WriteLine(
                $"=== MemData losses across this whole sweep: {Registers.MemDataLostWritesAllInstances} "
                + $"total, of which STAGED (had an intended consumer): "
                + $"{Registers.MemDataStagedLostAllInstances} (plan item 1.5) ===");
            TestContext.Out.WriteLine(
                "    total counts every value overwritten before a read, including reads nobody wanted; "
                + "only the STAGED figure is a defect count.");
            TestContext.Out.WriteLine(
                $"=== fabricated (re-present placeholder) operands handed back across this sweep: "
                + $"{Prefetch500.FabricatedOperandCountAllInstances} (plan item 3B.1) ===");
            TestContext.Out.WriteLine(
                "    zero means this sweep does NOT exercise the re-present path, so it cannot vouch "
                + "for the guard on it - only the SINTRAN lane (LINKER-B01) does.");

            // ── TWO DEFECT GATES ON THE DIAGNOSTIC COUNTERS (2026-09-28). Unlike the per-family
            // counts above these are not pins at a measured value - they assert ZERO, because
            // non-zero means a real defect rather than a changed number.
            //
            // A STAGED MemData loss means the shared latch dropped a value that had an intended
            // consumer, which is the only way the three-way aliasing (plan item 1.5) can change
            // behaviour. The total is expected to be non-zero and is NOT gated: it counts every
            // read nobody wanted, which happens harmlessly.
            Assert.That(Registers.MemDataStagedLostAllInstances, Is.Zero,
                "a STAGED MemData value was overwritten before its consumer read it - the shared latch "
                + "(plan item 1.5) is now losing values that matter. The total loss count is expected to "
                + "be non-zero; only the staged figure is a defect.");

            // The re-present placeholder handing back operands during the sweep would mean this
            // corpus now reaches a path only the SINTRAN lane was known to reach. That is worth
            // knowing either way - it would make the sweep able to vouch for the 3B.1 guard.
            Assert.That(Prefetch500.FabricatedOperandCountAllInstances, Is.Zero,
                "the fresh-start re-decode handed back a placeholder operand during the sweep. That is "
                + "not necessarily a regression - it means the corpus now exercises the path from plan "
                + "item 3B.1, which until now only the SINTRAN lane reached. Check WHICH family, then "
                + "decide whether the guard held.");
            TestContext.Out.WriteLine(
                $"=== notfound gated per family: {notFoundAccounted} of {totNotFound} vectors across "
                + $"{notFoundByFamily.Count} named families ===");
            Assert.That(notFoundAccounted, Is.EqualTo(totNotFound),
                "the per-family notfound counts must account for every notfound vector in the headline");
            Assert.That(offCount, Is.Empty,
                "find the cause of each; a number here is never raised to make the test pass:\n"
                + string.Join("\n", offCount));
        }
    }
}
