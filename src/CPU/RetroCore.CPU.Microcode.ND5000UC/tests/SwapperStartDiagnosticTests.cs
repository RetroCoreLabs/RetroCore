//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// DIAGNOSTIC (observational, not pass/fail on completion): drive the REAL ND-500 swapper
    /// (SWAPPER-K01.PSEG/DSEG) into the REAL B30 microcode via a MICFU-23 (3START) mailbox message
    /// and record how far the microcode gets executing the swapper's macro code before it diverges.
    ///
    /// WHY this can run at all under the microcode's IDENTITY addressing (the MMS/MMU is NOT yet wired
    /// into CpuND5000UC's fetch/data path -- see CpuND5000UC.cs "plain physical read only until the MmsUnit
    /// lands"): we load the swapper at its LINK ADDRESS 0x08000000, so virtual == physical and its own
    /// segment-1 operands resolve to the loaded bytes.
    ///
    /// KNOWN LIMITATION this diagnostic surfaces: the microcode has ONE flat memory (I-space and
    /// D-space ALIAS). The swapper's PSEG (code, 0x08000000..0x08009511) and DSEG (data: build-tag
    /// @0x08012818, run-time stack @0x08024254) are DISTINCT files both linked at 0x08000000. We load
    /// DSEG first, then PSEG OVER the code region. Data reads ABOVE 0x9511 (the swapper's real data
    /// refs) are DSEG-correct; any data read INSIDE 0..0x9511 returns code bytes -- a divergence caused
    /// by the missing MMU (which on real hardware maps I and D to separate physical pages). That is
    /// precisely the boundary this run is meant to expose.
    ///
    /// The start mechanism itself is the passing StartProcessTests path: IDLE(024670) -> MSG_START
    /// (015671, gated on CPU_AVAIL srf 0o2016 == 0) -> NEWCNTXT (PCB @ 0o4000+(X5CPU+1)*256) -> EXECUTE.
    /// </summary>
    [TestFixture]
    public class SwapperStartDiagnosticTests
    {
        private const int IdleAddress = 0x29B8;        // octal 024670 -- the mailbox poll loop
        private const uint SwapperBase = 0x08000000;   // swapper link/virtual base (segment 1)
        private const uint SwapperEntry = 0x08000004;  // first real instr (bytes 0..3 are 0 = opcode 0)

        // Mailbox geography -- identical to StartProcessTests / MailboxIdleTests.
        //
        // DO NOT "fix" the spin by relocating these. Tried and DISPROVEN 2026-07-25: moving ExtBlock
        // 0x1000 -> 0x4000 did not stop the clobber, it only moved it (the swapper's fill then landed
        // on HeaderBase at 0x2000 instead). The destination is computed from the FABRICATED message,
        // so wherever the harness puts its mailbox in low memory, a bogus message can point at it.
        // See the mailbox-guard finding at the RealSwapper_ServiceMon377BAnnounce_HowFarThen remarks.
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;        // image-fixed START_MESS base
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;
        private const uint ContextBlock = 0xA00;       // 0o4000 (0x800) + (X5CPU=1 + 1) * 256

        // Real swapper binaries live in the NDInsight repo (carved SWAPPER-K01). Absolute paths are
        // deliberate for this cross-repo diagnostic; if absent (CI without NDInsight), the test is
        // ignored rather than failed.
        private static readonly string PsegPath = System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdSwapper"), "SWAPPER-K01.PSEG");
        private static readonly string DsegPath = System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdSwapper"), "SWAPPER-K01.DSEG");

        // ------------------------------------------------------------------------------------------
        // Domain Information Table (DIT) == Process Control Block (PCB) - the per-domain protection
        // table the ND-5000 microcode reads to gate privileged instructions. Layout is byte-verified
        // three ways that ALL AGREE: (1) the ND-500 Reference Manual Table 6; (2) NDIX's real ND-500
        // Unix `struct pcb` at NDIX-C/kernel/MASTER/machine/pcb.h (256 bytes, byte-packed); (3) our
        // raw control-store decode (MicrowordDecodeTests.Dit_AddressingPath_RawDecodeDump +
        // Probe_DitStride_PerDomain).
        //   - PCB table: 256-byte PCB per domain (NDIX PCBSIZ/MAXDOM), indexed by CED. Harness base
        //     is physical 0 (real NDIX: pcbtab @ KVA 0xe0000000). VERIFIED stride = 256.
        //   - The microcode reaches the characteristics area by pointing DPA at PCB+0x80 (pcb_call)
        //     via CED_TO_DIT (0o12043: DPA := BM07(0x80) + CED*256), then TRAPSET3 reads DPA+offset;
        //     each read maps onto a real NDIX field:
        //       DPA+0x16 -> PCB 0x96 = pcb_ote (own trap enable)
        //       DPA+0x26 -> PCB 0xA6 = pcb_mte1 (MOTHER trap enable - NOT child; child is 0x9E.
        //                  Corrected 2026-08-31: the ADDRESS was always right, only the name was
        //                  wrong, so it survived every check of the number. pcb.h declares
        //                  ote1 ote2 cte1 cte2 mte1 mte2 from 0x96, four bytes each.)
        //       DPA+0x3B -> PCB 0xBB = pcb_ith (inside trap handler)
        //       DPA+0x3C -> PCB 0xBC = pcb_tos ;  DPA+0x40/0x44 -> 0xC0/0xC4 = pcb_ll/pcb_hl
        //       DPA+0x48 -> PCB 0xC8 = pcb_pia  (PIA = bit 0)   <-- the privileged-instruction gate
        // See DOMAIN-INFORMATION-TABLE-SYNTHESIS-2026-07-23.md.
        //
        // The layout constants + the seed itself live in the SHARED, transport-neutral MmsUnit
        // (usable by the 3022 path too); this harness just picks the base and domain.
        private const uint PcbTableBase = 0x00;   // pcbtab base (harness: physical 0; NDIX: KVA 0xe0000000)

        // Sets pcb_pia for `domain` so the swapper's privileged instructions (dctsb etc.) are allowed.
        // The swapper's cold-start domain is 0 (NDIX: kernel = domain 0, KDOM).
        private static void SeedDomainInfoTablePia(IMicroMemory mem, int domain)
        {
            MmsUnit.SetDomainPia(mem, PcbTableBase, (uint)domain);
        }

        [Test]
        public void RealSwapper_Start23B_Diagnostic_HowFarDoesItGet()
        {
            if (!File.Exists(PsegPath) || !File.Exists(DsegPath))
            {
                Assert.Ignore($"Swapper binaries not present ({PsegPath}); diagnostic skipped.");
            }

            byte[] psegBytes = File.ReadAllBytes(PsegPath);
            byte[] dsegBytes = File.ReadAllBytes(DsegPath);
            TestContext.Out.WriteLine($"PSEG {psegBytes.Length} bytes (code 0x08000000..0x{SwapperBase + (uint)psegBytes.Length:X8})");
            TestContext.Out.WriteLine($"DSEG {dsegBytes.Length} bytes (data 0x08000000..0x{SwapperBase + (uint)dsegBytes.Length:X8})");

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            // Flat memory covering the swapper at its link address + DSEG + headroom for the
            // SINTRAN-built descriptor tables (Table A @ 0x08038000, left as zeros here).
            int memSize = (int)(SwapperBase + 0x40000);   // ~134.4 MB
            ArrayMicroMemory mem = new ArrayMicroMemory(memSize);
            cpu.Memory = mem;

            // I/D-alias load: DSEG first, PSEG over the code region (see class doc for the limitation).
            Array.Copy(dsegBytes, 0, mem.Bytes, (int)SwapperBase, dsegBytes.Length);
            Array.Copy(psegBytes, 0, mem.Bytes, (int)SwapperBase, psegBytes.Length);

            // Sanity: the build-tag the swapper self-checks (comp2 @0x08012818 vs ASCII "REV.").
            uint tag = mem.Read(0x08012818, 4);
            TestContext.Out.WriteLine($"Build-tag @0x08012818 = 0x{tag:X8} ('{DecodeAscii(tag)}')");

            _ = new StubAccpController(cpu.Regs.Access);

            // Mailbox plumbing (same as StartProcessTests).
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.Regs.Srf[0x40E] = 0;    // CPU_AVAIL = 0 => available (the one hard MSG_START gate)
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);

            // MICFU 23 (3START): LINK=-1, N5STA=1, X5CPU=1, MICFU=0x13 (octal 23) at message+12.
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, 1);
            mem.Write(Message + 8, 2, 1);
            mem.Write(Message + 12, 2, 0x13);

            // Process Context Block: P = swapper entry. L/B/R minimal -- on the real system SINTRAN's
            // ENDPL/SPLAC fill these; this diagnostic supplies only P so the microcode has somewhere to go.
            mem.Write(ContextBlock + 0x00, 4, SwapperEntry);
            mem.Write(ContextBlock + 0x04, 4, 0);
            // B (frame base) = the swapper's bottom-of-stack, INIT operand[0] = 0x08024254 (the DSEG
            // run-time stack; the value the functional CpuND500 oracle uses for bottomOfStack). On the
            // real system ENDPL/SPLAC fill this context slot; the microcode CNTXTLOAD (0o14755) loads
            // it into B via D,DAC,REG04 (== architectural B; see OperandRouter case 228). Neither INIT
            // nor ENTS writes B in the B30 image - B comes from the context and stays valid across the
            // frame math (which uses EA1/EA3). Was 0 -> the first B-relative local-indirect operand
            // after ENTS (P~0x080001AC) dereferenced address 0 and went out of bounds.
            mem.Write(ContextBlock + 0x08, 4, 0x08024254);
            mem.Write(ContextBlock + 0x0C, 4, 0);

            // PIA (Privileged Instruction Allowed). The swapper runs privileged instructions
            // (e.g. dctsb 0xFF1D at P=0x08000162). Before executing one, the microcode checks
            // MIC,STS bit 1 (BM01) at DCTSB_1 (0o12341-2) and traps to ILLEG -> DUMMY (a hang)
            // when it is clear (ND-05.020.01 Table 30: macrostatus bit 1 = PIA; §4.3: "PIA is a
            // copy of the PIA-bit in the DOMAIN INFORMATION TABLE of the currently executing
            // domain ... checked by microcode every time a privileged instruction is executed").
            //
            // IMPORTANT (corrects SWAPPER-MICROWORD-PROGRESS-HANDOFF-2026-07-22.md): PIA is NOT
            // taken from the PCB macrostatus word. CNTXTLOAD does load the whole macrostatus into
            // MIC,STS at WRITEST1 (0o15033) -- including bit 1 -- but the very next block
            // (0o15074-0o15102) RE-DERIVES PIA from a DOMAIN-INFORMATION-TABLE byte read via
            // RD,PHYS at 0o15076 and OR/ANDCB's MIC,STS bit 1 from that byte's bit 0 (0o15100-2).
            // Seeding the PCB macrostatus therefore has ZERO effect (0o15102 overwrites bit 1).
            //
            // This harness models no domain table, so that read lands on zeroed low memory and PIA
            // is forced clear. Build a minimal Domain Information Table (DIT) entry for the running
            // domain with PIA set, so MIC,STS bit 1 becomes set and privileged instructions retire.
            SeedDomainInfoTablePia(mem, domain: 0);

            cpu.State.Mpc = IdleAddress;

            // Drive ONE MICROWORD per Tick from IDLE. The first ticks run the dispatch
            // (IDLE -> MSG_START -> NEWCNTXT -> EXECUTE); the rest advance the swapper's macro code.
            // We keep (a) a ring of the last N State.Mpc values (the CS trace INTO the throwing word)
            // and (b) a macro-instruction P/opcode trace (fetch-word boundaries). On a throw we dump
            // exactly what the microcode team asked to pin it in one round-trip:
            //   (1) the macro opcode + P (Regs.Npc) being executed,
            //   (2) Regs.InstrDt + Regs.OcaKind (+ Op1Kind),
            //   (3) the last ~16 State.Mpc values, decimal AND octal (no base ambiguity).
            const int RingSize = 16;
            ushort[] mpcRing = new ushort[RingSize];
            int ringPos = 0;
            long ticks = 0;
            const long MaxTicks = 5_000_000;
            var macroTrace = new StringBuilder();
            uint lastNpc = 0xFFFFFFFF;
            int macroCount = 0;
            string stopReason = $"budget ({MaxTicks} microword ticks)";
            bool threw = false;
            uint npcAtThrow = 0;
            byte opAtThrow = 0;
            int instrDtAtThrow = 0;
            int ocaKindAtThrow = 0;
            int op1KindAtThrow = 0;
            try
            {
                int selfRepeat = 0;                         // consecutive self-loop detector
                uint lastGuardNpc = 0xFFFFFFFF;             // macro PC at the previous tick (progress witness)
                for (ticks = 0; ticks < MaxTicks; ticks++)
                {
                    ushort mpcBefore = cpu.State.Mpc;        // the microword ABOUT to execute
                    mpcRing[ringPos] = mpcBefore;
                    ringPos = (ringPos + 1) % RingSize;
                    cpu.Tick();                              // execute it (may throw)

                    // Spin guard: a microword that jumps to ITSELF is a terminal self-loop
                    // (DUMMY/NOTHING/FATAL park states). Break on the 2nd repeat so the ring
                    // still holds the ENTRY path into the loop instead of 16x the loop word.
                    //
                    // BUT a repeated Mpc is only a HANG when the macro PC (Npc) is ALSO stuck.
                    // Back-to-back macro instructions that share a one-microword body re-enter the
                    // same Mpc every instruction yet keep advancing Npc - e.g. a run of STORE @
                    // 0o220 (G,OOPS WRITE ADACT re-dispatches to 0o220 for the next STORE). That is
                    // real forward progress, NOT a park loop; requiring Npc-stagnation too avoids a
                    // false "spin" break on such runs. [CALL-transfer bring-up 2026-07-23]
                    if (cpu.State.Mpc == mpcBefore && cpu.Regs.Npc == lastGuardNpc)
                    {
                        if (++selfRepeat >= 2) { break; }
                    }
                    else
                    {
                        selfRepeat = 0;
                    }
                    lastGuardNpc = cpu.Regs.Npc;

                    // Macro-instruction boundary: a fetch word set GoopsFlag and advanced Npc.
                    if (cpu.Regs.GoopsFlag != 0 && cpu.Regs.Npc != lastNpc)
                    {
                        lastNpc = cpu.Regs.Npc;
                        if (macroCount < 60)
                        {
                            byte op = lastNpc < (uint)mem.Bytes.Length ? mem.Bytes[lastNpc] : (byte)0xFF;
                            macroTrace.AppendLine($"  #{macroCount,3} P=0x{lastNpc:X8} op=0x{op:X2}");
                        }
                        macroCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                threw = true;
                stopReason = $"{ex.GetType().Name}: {ex.Message}";
                TestContext.Out.WriteLine("STACKTRACE:\n" + ex.StackTrace);
                TestContext.Out.WriteLine($"REGS@throw: B=0x{cpu.Regs.B:X8} L=0x{cpu.Regs.L:X8} R=0x{cpu.Regs.R:X8} " +
                    $"OcaEa=0x{cpu.Regs.OcaEa:X8} Wrf0-3=[{cpu.Regs.Wrf[0]:X8},{cpu.Regs.Wrf[1]:X8}," +
                    $"{cpu.Regs.Wrf[2]:X8},{cpu.Regs.Wrf[3]:X8}] LatchedEa=0x{cpu.Regs.LatchedEa:X8}");
                npcAtThrow = cpu.Regs.Npc;
                opAtThrow = npcAtThrow < (uint)mem.Bytes.Length ? mem.Bytes[npcAtThrow] : (byte)0xFF;
                instrDtAtThrow = cpu.Regs.InstrDt;
                ocaKindAtThrow = cpu.Regs.OcaKind;
                op1KindAtThrow = cpu.Regs.Op1Kind;
            }

            TestContext.Out.WriteLine("=== macro-instruction trace (first 60) ===");
            TestContext.Out.WriteLine(macroTrace.ToString());
            TestContext.Out.WriteLine($"=== {macroCount} macro instruction(s), {ticks} microword ticks. " +
                $"P=0x{cpu.Regs.P:X8} L=0x{cpu.Regs.L:X8} N5STA={mem.Read(Message + 4, 2):X4} ===");
            TestContext.Out.WriteLine($"=== Stop reason: {stopReason} ===");

            if (threw)
            {
                ushort throwWord = mpcRing[(ringPos + RingSize - 1) % RingSize];
                var ringStr = new StringBuilder("    ");
                for (int i = 0; i < RingSize; i++)
                {
                    ushort m = mpcRing[(ringPos + i) % RingSize];
                    ringStr.Append($"{m}(0o{Convert.ToString(m, 8)})");
                    if (i < RingSize - 1) ringStr.Append(" -> ");
                }

                TestContext.Out.WriteLine("");
                TestContext.Out.WriteLine("========== THROW DUMP (for the microcode team) ==========");
                TestContext.Out.WriteLine($"(1) executing macro: P(Npc)=0x{npcAtThrow:X8}  opcode=0x{opAtThrow:X2} ({Oct(opAtThrow)})");
                TestContext.Out.WriteLine($"(2) Regs.InstrDt={instrDtAtThrow} ({Oct(instrDtAtThrow)})   " +
                    $"Regs.OcaKind={ocaKindAtThrow}   Regs.Op1Kind={op1KindAtThrow}");
                TestContext.Out.WriteLine($"(3) last {RingSize} State.Mpc (oldest -> throwing word last), decimal(octal):");
                TestContext.Out.WriteLine(ringStr.ToString());
                TestContext.Out.WriteLine($"    throwing word Mpc = {throwWord} (0o{Convert.ToString(throwWord, 8)})");
                TestContext.Out.WriteLine("=========================================================");
            }
            else
            {
                // No throw => either the tick budget ran out or the spin guard broke on a
                // terminal self-loop. Dump the last RingSize Mpc values: with the spin guard
                // breaking on the 2nd repeat, the ring holds the ENTRY PATH into the loop.
                var ringStr = new StringBuilder("    ");
                for (int i = 0; i < RingSize; i++)
                {
                    ushort m = mpcRing[(ringPos + i) % RingSize];
                    ringStr.Append($"{m}(0o{Convert.ToString(m, 8)})");
                    if (i < RingSize - 1) ringStr.Append(" -> ");
                }
                TestContext.Out.WriteLine("");
                TestContext.Out.WriteLine("========== SPIN DUMP (budget exhausted, no throw) ==========");
                TestContext.Out.WriteLine($"(1) spinning macro: P(Npc)=0x{cpu.Regs.Npc:X8}  Regs.Lc=0x{cpu.Regs.Lc:X8}");
                TestContext.Out.WriteLine($"(2) last {RingSize} State.Mpc (the loop repeats here), decimal(octal):");
                TestContext.Out.WriteLine(ringStr.ToString());
                TestContext.Out.WriteLine("============================================================");
            }

            // Observational: assert only that the START mechanism engaged (macro execution began).
            Assert.That(macroCount, Is.GreaterThan(0),
                "microcode should have loaded the swapper's P from the PCB and begun macro execution");
        }

        // ------------------------------------------------------------------------------------------
        // PROBE (temporary, empirical): pin the PCB byte-offset of the macrostatus field that
        // CNTXTLOAD (0o14742+) loads into MIC,STS, then confirm behaviourally that seeding PIA
        // (macrostatus bit 1) there unblocks the privileged `dctsb` (0xFF1D) that currently spins
        // the swapper at P=0x08000162. See SWAPPER-MICROWORD-PROGRESS-HANDOFF-2026-07-22.md.
        //
        // Two parts, both self-contained:
        //   (A) a read-logging memory records EVERY read CNTXTLOAD makes inside the PCB window,
        //       so the exact offsets the microcode touches are observed, not guessed;
        //   (B) a sweep sets PIA (|= 0x02) in ONE PCB word at a time and measures how far the
        //       swapper advances -- the offset that pushes past 34 macro instrs is THE field.
        // ------------------------------------------------------------------------------------------

        // A memory that logs reads whose address falls inside [low, high). Delegates storage to a
        // plain ArrayMicroMemory so behaviour is byte-identical to the real diagnostic.
        private sealed class PcbReadLogMemory : IMicroMemory
        {
            private readonly ArrayMicroMemory _inner;
            private readonly uint _low;
            private readonly uint _high;
            public readonly System.Collections.Generic.List<string> Log = new();
            public byte[] Bytes => _inner.Bytes;

            public PcbReadLogMemory(int size, uint low, uint high)
            {
                _inner = new ArrayMicroMemory(size);
                _low = low;
                _high = high;
            }

            public uint Read(uint byteAddress, int byteWidth)
            {
                uint v = _inner.Read(byteAddress, byteWidth);
                if (byteAddress >= _low && byteAddress < _high)
                {
                    Log.Add($"    PCB+0x{byteAddress - _low:X2} w{byteWidth} = 0x{v:X8}");
                }
                return v;
            }

            public void Write(uint byteAddress, int byteWidth, uint value)
                => _inner.Write(byteAddress, byteWidth, value);
        }

        [Test]
        public void Probe_PcbMacrostatusOffset_ForPia()
        {
            if (!File.Exists(PsegPath) || !File.Exists(DsegPath))
            {
                Assert.Ignore($"Swapper binaries not present ({PsegPath}); probe skipped.");
            }

            byte[] psegBytes = File.ReadAllBytes(PsegPath);
            byte[] dsegBytes = File.ReadAllBytes(DsegPath);

            // ---- Part A: log every PCB read CNTXTLOAD makes -------------------------------------
            {
                var mem = new PcbReadLogMemory((int)(SwapperBase + 0x40000),
                    ContextBlock, ContextBlock + 0x100);
                CpuND5000UC cpu = MakeCpuOn(mem, psegBytes, dsegBytes);
                // Run just far enough to complete the context load and begin macro execution.
                for (int i = 0; i < 20000 && cpu.Regs.GoopsFlag == 0; i++)
                {
                    cpu.Tick();
                }
                TestContext.Out.WriteLine("=== PCB reads observed during context load (offset relative to PCB base) ===");
                foreach (string s in mem.Log)
                {
                    TestContext.Out.WriteLine(s);
                }
                TestContext.Out.WriteLine($"    -> after load: Regs.MicSts = 0x{cpu.Regs.MicSts:X8} " +
                    $"(PIA bit1 = {(cpu.Regs.MicSts >> 1) & 1})");
            }

            // ---- Part B: set each PCB word to all-ones, observe the resulting MIC,STS ----------
            // WRITEST masks/shifts the PCB macrostatus field into MIC,STS, so the source bit that
            // becomes MIC,STS bit 1 (PIA) is NOT raw bit 1. Drive all-ones through each candidate
            // word and read back MIC,STS: the offset whose MIC,STS has bit 1 set is the macrostatus
            // source, and the read-back value reveals the live mask.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== all-ones sweep: PCB[off]=0xFFFFFFFF, observe MIC,STS after load ===");
            int baselineMacro = RunToStopMacroCount(null, 0, psegBytes, dsegBytes, out uint baselineNpc);
            TestContext.Out.WriteLine($"    baseline (zeros): {baselineMacro} macro instrs, final Npc=0x{baselineNpc:X8}");

            for (uint off = 0; off <= 0x74; off += 4)
            {
                uint micSts = MicStsAfterLoadWith(off, 0xFFFFFFFF, psegBytes, dsegBytes);
                int macro = RunToStopMacroCount(off, 0xFFFFFFFF, psegBytes, dsegBytes, out uint npc);
                string flag = ((micSts >> 1) & 1) != 0 ? "  <-- MIC,STS bit1(PIA) SET" : "";
                string adv = macro > baselineMacro ? $"  ADVANCED->{macro}@0x{npc:X8}" : "";
                TestContext.Out.WriteLine($"    PCB+0x{off:X2}: MIC,STS=0x{micSts:X8}{flag}{adv}");
            }

            // NOTE: no single bit set at PCB+0x40 (nor all-ones) can set MIC,STS bit 1 -- 0o15102
            // re-derives it from the domain-information-table byte (Parts D-F), not the PCB.

            // ---- Part D: single-step trace of every MIC,STS change during load ------------------
            // With PCB+0x40 (macrostatus) = all-ones, log (Mpc, new MIC,STS) each time it changes,
            // so we see EXACTLY which microword clears bit 1 (PIA).
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== MIC,STS change trace during load (PCB+0x40 = 0xFFFFFFFF) ===");
            {
                var mem = new ArrayMicroMemory((int)(SwapperBase + 0x40000));
                CpuND5000UC cpu = MakeCpuOn(mem, psegBytes, dsegBytes);
                mem.Write(ContextBlock + 0x40, 4, 0xFFFFFFFF);
                uint prev = cpu.Regs.MicSts;
                try
                {
                    for (int i = 0; i < 20000 && cpu.Regs.GoopsFlag == 0; i++)
                    {
                        ushort mpc = cpu.State.Mpc;
                        cpu.Tick();
                        if (cpu.Regs.MicSts != prev)
                        {
                            TestContext.Out.WriteLine($"    Mpc={mpc}(0o{Convert.ToString(mpc, 8)}) " +
                                $"MIC,STS: 0x{prev:X8} -> 0x{cpu.Regs.MicSts:X8}");
                            prev = cpu.Regs.MicSts;
                        }
                    }
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine($"    (stopped: {ex.GetType().Name})");
                }
            }

            // ---- Part E: pin the domain-table byte read that decides PIA -----------------------
            // 0o15075/0o15076 issue RD,PHYS into SC7; 0o15100/0o15101 test it and set/clear MIC,STS
            // bit 1. Single-step and print the address/value of every read that happens while those
            // microwords execute, plus DPA, so the real PIA-source byte is pinned.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== reads during the PIA-decision microwords (0o15074..0o15102) ===");
            {
                var mem = new LastReadMemory((int)(SwapperBase + 0x40000));
                CpuND5000UC cpu = MakeCpuOn(mem, psegBytes, dsegBytes);
                mem.Write(ContextBlock + 0x40, 4, 0xFFFFFFFF);  // macrostatus all-ones (bit1 present at 15033)
                try
                {
                    for (int i = 0; i < 20000 && cpu.Regs.GoopsFlag == 0; i++)
                    {
                        ushort mpc = cpu.State.Mpc;
                        mem.Hit = false;
                        cpu.Tick();
                        if (mpc >= 0x1A3C /*0o15074*/ && mpc <= 0x1A42 /*0o15102*/ && mem.Hit)
                        {
                            TestContext.Out.WriteLine($"    Mpc={mpc}(0o{Convert.ToString(mpc, 8)}) read " +
                                $"addr=0x{mem.Addr:X8} w{mem.Width} = 0x{mem.Value:X8}   " +
                                $"[DPA=0x{cpu.Regs.Dpa:X8}]");
                        }
                    }
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine($"    (stopped: {ex.GetType().Name})");
                }
            }

            // ---- Part F: seed the domain-table PIA byte and confirm dctsb retires --------------
            // SC7 (read at 0o15075 from 0x000000A6) bit 0 selects OR (set PIA) vs ANDCB (clear PIA)
            // at 0o15101. Seed bit 0 of each observed read location and see which advances the
            // swapper past the dctsb spin at 0x08000162.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== seed domain-table byte bit0, confirm dctsb retires ===");
            uint[] candAddrs = { 0xA6, 0xA9 /*LSB of the w4 @0xA6*/, 0xBB, 0xC8 };
            foreach (uint addr in candAddrs)
            {
                var mem = new ArrayMicroMemory((int)(SwapperBase + 0x40000));
                CpuND5000UC cpu = MakeCpuOn(mem, psegBytes, dsegBytes);
                mem.Bytes[addr] |= 0x01;   // set bit 0 of that byte
                uint micSts = 0;
                int macro = 0;
                int selfRepeat = 0;
                uint lastNpc = 0xFFFFFFFF;
                try
                {
                    for (long t = 0; t < 2_000_000; t++)
                    {
                        ushort mpcBefore = cpu.State.Mpc;
                        cpu.Tick();
                        if (cpu.State.Mpc == mpcBefore) { if (++selfRepeat >= 2) break; }
                        else selfRepeat = 0;
                        if (cpu.Regs.GoopsFlag != 0 && cpu.Regs.Npc != lastNpc)
                        {
                            lastNpc = cpu.Regs.Npc;
                            if (macro == 0) micSts = cpu.Regs.MicSts; // MIC,STS at first macro instr
                            macro++;
                        }
                    }
                }
                catch (Exception) { }
                string flag = macro > baselineMacro ? "  <-- ADVANCED (dctsb retired)" : "";
                TestContext.Out.WriteLine($"    seed byte@0x{addr:X2}|=1: MIC,STS(@1st macro)=0x{micSts:X8}, " +
                    $"{macro} macro instrs, final Npc=0x{cpu.Regs.Npc:X8}{flag}");
            }

            Assert.Pass("probe is observational");
        }

        [Test]
        public void Probe_DitStride_PerDomain()
        {
            if (!File.Exists(PsegPath) || !File.Exists(DsegPath))
            {
                Assert.Ignore($"Swapper binaries not present ({PsegPath}); probe skipped.");
            }
            byte[] psegBytes = File.ReadAllBytes(PsegPath);
            byte[] dsegBytes = File.ReadAllBytes(DsegPath);

            // CED (current executing domain) enters CED_TO_DIT via SRF14, loaded during context load
            // from the context block (CNTXT-BLOCK-DECODE: ctx+0x5C -> MM,DOM). Sweep the domain and
            // watch a DIT read address. CED_TO_DIT sets DPA = BM07(0x80) + CED*stride; the reads are
            // DPA+const. We capture the read observed at the 0o15075 tick -- that is the read ISSUED
            // one word earlier at 0o15074 (DPA+0x26, one-word read-pipeline delay). So
            // captured_addr = 0x80 + CED*stride + 0x26; DPA = captured_addr - 0x26; PIA byte = DPA+0x48.
            // stride = (addr(d) - addr(0)) / d.
            TestContext.Out.WriteLine("=== DIT stride sweep: DIT read address vs domain (CED) ===");
            uint addr0 = 0;
            for (uint dom = 0; dom <= 4; dom++)
            {
                var mem = new LastReadMemory((int)(SwapperBase + 0x40000));
                CpuND5000UC cpu = MakeCpuOn(mem, psegBytes, dsegBytes);
                mem.Write(ContextBlock + 0x5C, 4, dom);
                uint ditReadAddr = 0;
                try
                {
                    for (int i = 0; i < 20000 && cpu.Regs.GoopsFlag == 0; i++)
                    {
                        ushort mpc = cpu.State.Mpc;
                        mem.Hit = false;
                        cpu.Tick();
                        if (mpc == 0x1A3D /*0o15075*/ && mem.Hit)
                        {
                            ditReadAddr = mem.Addr;
                            break;
                        }
                    }
                }
                catch (Exception) { }
                if (dom == 0) addr0 = ditReadAddr;
                uint dpa = ditReadAddr - 0x26;   // captured read is DPA+0x26 (0o15074)
                string stride = dom > 0 && ditReadAddr != 0
                    ? $"  stride/domain = 0x{(ditReadAddr - addr0) / dom:X} ({(ditReadAddr - addr0) / dom})"
                    : "";
                TestContext.Out.WriteLine($"    CED={dom}: DIT read(DPA+0x26) = 0x{ditReadAddr:X8}  " +
                    $"=> DPA=0x{dpa:X8}, PIA byte(DPA+0x48)=0x{dpa + 0x48:X8}{stride}");
            }
            Assert.Pass("observational stride probe");
        }

        // A memory that remembers the most recent read (address/width/value) so a single-stepping
        // caller can attribute it to the microword that was executing.
        private sealed class LastReadMemory : IMicroMemory
        {
            private readonly ArrayMicroMemory _inner;
            public byte[] Bytes => _inner.Bytes;
            public bool Hit;
            public uint Addr;
            public int Width;
            public uint Value;

            public LastReadMemory(int size) => _inner = new ArrayMicroMemory(size);

            public uint Read(uint byteAddress, int byteWidth)
            {
                uint v = _inner.Read(byteAddress, byteWidth);
                Hit = true;
                Addr = byteAddress;
                Width = byteWidth;
                Value = v;
                return v;
            }

            public void Write(uint byteAddress, int byteWidth, uint value)
                => _inner.Write(byteAddress, byteWidth, value);
        }

        // Builds a CpuND5000UC with the B30 microcode, the swapper loaded at its link address, and the
        // full mailbox + PCB plumbing primed for a MICFU-23 (3START). Identical to the diagnostic's
        // setup so the probe measures the same path.
        private CpuND5000UC MakeCpuOn(IMicroMemory mem, byte[] psegBytes, byte[] dsegBytes)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = mem;

            byte[] bytes = MemBytes(mem);
            Array.Copy(dsegBytes, 0, bytes, (int)SwapperBase, dsegBytes.Length);
            Array.Copy(psegBytes, 0, bytes, (int)SwapperBase, psegBytes.Length);

            _ = new StubAccpController(cpu.Regs.Access);

            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.Regs.Srf[0x40E] = 0;
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);

            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, 1);
            mem.Write(Message + 8, 2, 1);
            mem.Write(Message + 12, 2, 0x13);

            mem.Write(ContextBlock + 0x00, 4, SwapperEntry);
            mem.Write(ContextBlock + 0x04, 4, 0);
            // B (frame base) = the swapper's bottom-of-stack, INIT operand[0] = 0x08024254 (the DSEG
            // run-time stack; the value the functional CpuND500 oracle uses for bottomOfStack). On the
            // real system ENDPL/SPLAC fill this context slot; the microcode CNTXTLOAD (0o14755) loads
            // it into B via D,DAC,REG04 (== architectural B; see OperandRouter case 228). Neither INIT
            // nor ENTS writes B in the B30 image - B comes from the context and stays valid across the
            // frame math (which uses EA1/EA3). Was 0 -> the first B-relative local-indirect operand
            // after ENTS (P~0x080001AC) dereferenced address 0 and went out of bounds.
            mem.Write(ContextBlock + 0x08, 4, 0x08024254);
            mem.Write(ContextBlock + 0x0C, 4, 0);

            cpu.State.Mpc = IdleAddress;
            return cpu;
        }

        // Exposes the backing byte array of either memory implementation used by the probe.
        private static byte[] MemBytes(IMicroMemory mem)
            => mem switch
            {
                PcbReadLogMemory p => p.Bytes,
                LastReadMemory l => l.Bytes,
                ProbeMemory b => b.Bytes,
                _ => ((ArrayMicroMemory)mem).Bytes,
            };

        // Runs the swapper to its stop (throw or terminal self-loop) and returns how many macro
        // instructions retired. Seeds (OR) orValue into the PCB word at seedOffset before running
        // (CNTXTLOAD then reloads the macrostatus into MIC,STS from the PCB). Pass orValue 0 for none.
        private int RunToStopMacroCount(uint? seedOffset, uint orValue, byte[] psegBytes, byte[] dsegBytes, out uint finalNpc)
        {
            var mem = new ArrayMicroMemory((int)(SwapperBase + 0x40000));
            CpuND5000UC cpu = MakeCpuOn(mem, psegBytes, dsegBytes);
            if (seedOffset.HasValue)
            {
                uint cur = mem.Read(ContextBlock + seedOffset.Value, 4);
                mem.Write(ContextBlock + seedOffset.Value, 4, cur | orValue);
            }

            const long MaxTicks = 2_000_000;
            uint lastNpc = 0xFFFFFFFF;
            int macroCount = 0;
            int selfRepeat = 0;
            try
            {
                for (long t = 0; t < MaxTicks; t++)
                {
                    ushort mpcBefore = cpu.State.Mpc;
                    cpu.Tick();
                    if (cpu.State.Mpc == mpcBefore)
                    {
                        if (++selfRepeat >= 2) { break; }
                    }
                    else
                    {
                        selfRepeat = 0;
                    }
                    if (cpu.Regs.GoopsFlag != 0 && cpu.Regs.Npc != lastNpc)
                    {
                        lastNpc = cpu.Regs.Npc;
                        macroCount++;
                    }
                }
            }
            catch (Exception)
            {
                // A throw is also a stop; count what retired up to it.
            }
            finalNpc = cpu.Regs.Npc;
            return macroCount;
        }

        // Loads the context with orValue OR'd into the PCB word at seedOffset, runs only until macro
        // execution begins (context load complete), and returns the resulting MIC,STS.
        private uint MicStsAfterLoadWith(uint seedOffset, uint orValue, byte[] psegBytes, byte[] dsegBytes)
        {
            var mem = new ArrayMicroMemory((int)(SwapperBase + 0x40000));
            CpuND5000UC cpu = MakeCpuOn(mem, psegBytes, dsegBytes);
            uint cur = mem.Read(ContextBlock + seedOffset, 4);
            mem.Write(ContextBlock + seedOffset, 4, cur | orValue);
            try
            {
                for (int i = 0; i < 20000 && cpu.Regs.GoopsFlag == 0; i++)
                {
                    cpu.Tick();
                }
            }
            catch (Exception)
            {
                // Corrupting P/L (offset 0x00/0x04) can fault once macro exec starts; MIC,STS is
                // already loaded by then, so the captured value is still meaningful.
            }
            return cpu.Regs.MicSts;
        }

        // Octal with a 0o prefix for non-negative values; raw decimal for negatives (e.g. InstrDt = -1
        // "unset"), so the team never has to guess the base.
        private static string Oct(int v) => v >= 0 ? "0o" + Convert.ToString(v, 8) : v.ToString();

        private static string DecodeAscii(uint word)
        {
            char[] c = new char[4];
            for (int i = 0; i < 4; i++)
            {
                byte b = (byte)(word >> (24 - i * 8));
                c[i] = (b >= 0x20 && b < 0x7F) ? (char)b : '.';
            }
            return new string(c);
        }

        // ==========================================================================================
        // MON 377B self-announce stub + message intake (octobus lane, 2026-07-25)
        // ==========================================================================================
        //
        // The swapper's FIRST interaction with its environment is a MON 377B at P=0x0800823F
        // (0o101077 in swapper-k01-pseg.asm:10535), argc=4. This is the SELF-ANNOUNCE (N5SWAP).
        // NOTE ON NAMING: the CPU reports the MON number as 0xFF = 255 decimal = 377 OCTAL. It is
        // MON 377B. (An older label called it "MON 255B / PIOCM" - a decimal number wearing the
        // octal "B" suffix, plus an unrelated ND-100 call's name. Corrected 2026-07-25.)
        //
        // What the swapper does with the answer - BYTE-PROVEN from swapper-k01-pseg.asm:10543-10546,
        // the four instructions immediately after the MON 377B returns:
        //
        //     1000101171: w1 := $1000440260   ; w1 := [0x080240B0]   <- the MON write-back word
        //     1000101177: w1 =: $1000440270   ; [0x080240B8] := w1   <- becomes the FUNCTION CODE
        //     1000101205: w stz $1000440260   ; clear [0x080240B0]
        //
        // ...then it VALIDATES that function code (asm:10560-10566): it must be >= 0 AND <= 0o34
        // (28 decimal); both must hold or it takes the reject path. Then (asm:10576-10577) it uses
        // the code to index the RIOM halfword-count table and pulls the message:
        //
        //     h riom $1000440264,$1000440274,$1000440074+
        //       = riom [0x080240B4] -> [0x080240BC], count = [0x0802408C + index]
        //
        // So the contract this stub must satisfy is exactly two words (both already documented from
        // the 3022/functional-CPU harness, and both now cross-checked against the macrocode above):
        //     [0x080240B0] := 5           (function code; 5 is inside the legal 0..28 window)
        //     [0x080240B4] := <ND-100 physical source address of the message>
        //
        // WHY THIS WORKS IN AN ISOLATED DIAGNOSTIC: RIOM reaches "ND-100 memory" via RD,POF (raw
        // physical). This harness has ONE flat identity-mapped memory, so an ND-100 physical address
        // is simply an index into the same array - we can place the message there directly with no
        // ND-100 emulation. The RIOM count table at 0x0802408C is real DSEG content (loaded from
        // SWAPPER-K01.DSEG), so the transfer length is the swapper's own, not invented.
        private const uint MsgControlWord = 0x080240B0;   // 0o1000440260 - MON write-back -> fn code
        private const uint MsgSourceAddr = 0x080240B4;   // 0o1000440264 - RIOM operand 1 (ND-100 addr)
        private const uint MsgBufferBase = 0x080240BC;   // 0o1000440274 - RIOM operand 2 (ND-500 buf)
        private const uint MsgFunctionCode = 0x080240B8;   // 0o1000440270 - dispatch code (<= 0o34)

        // Where we place the pretend ND-100-resident message. Value from the functional-CPU harness
        // capture (EMULATOR-SWPINFO-GAP-ANALYSIS-2026-07-20.md: the MON 377B restart write-back
        // delivered @0x080240B4 := 0x00210718). Well below the swapper's 0x08000000 image.
        private const uint Nd100MessageSource = 0x00210718;
        private const uint AnnounceFunctionCode = 5;    // observed write-back @0x080240B0 := 5

        /// <summary>
        /// Wraps a memory to (a) report the ADDRESS of any access that falls outside it, instead of a
        /// bare IndexOutOfRangeException with no context, and (b) LOG every access inside a watch
        /// window, tagged with the macro P that made it.
        ///
        /// (b) is the SWMSG field-layout carve: after the RIOM pulls the message into the swapper's
        /// buffer, the offsets the swapper subsequently reads - and the width it reads them at - ARE
        /// the field layout. Tagging each access with P lets the reads be matched against the
        /// disassembly, so a field is named by the code that uses it rather than guessed.
        /// [2026-07-25]
        /// </summary>
        private sealed class ProbeMemory : IMicroMemory
        {
            private readonly ArrayMicroMemory _inner;
            private readonly uint _size;
            private readonly uint _watchLow;
            private readonly uint _watchHigh;
            private readonly Func<uint> _currentP;

            /// <summary>
            /// Description of the first out-of-range access, or null if none happened.
            /// </summary>
            public string? Fault;

            /// <summary>
            /// Accesses inside the watch window, in order.
            /// </summary>
            public readonly System.Collections.Generic.List<string> Log = new();

            /// <summary>
            /// Counts writes made while P sits on a given macro instruction, and records the address
            /// span they covered. Used to measure how many halfwords the RIOM DMA actually transfers,
            /// which the watch window alone cannot show (the transfer runs past it).
            /// </summary>
            public uint CountWritesAtP;
            public int WritesAtP;
            public uint FirstWriteAddr;
            public uint LastWriteAddr;

            /// <summary>
            /// Writes that landed in guarded mailbox memory, each recorded with the macro P that made
            /// it.
            /// </summary>
            /// <remarks>
            /// <para><b>What is guarded</b></para>
            /// Ranges belonging to the harness's emulated mailbox that nothing the swapper executes has
            /// any business writing:
            ///  - the per-CPU extension block.
            ///  - the activation message.
            ///  - the message ring.
            ///  - the process context block.
            /// <para><b>Why this exists</b></para>
            /// The activation message was found overwritten with a uniform <c>0x8000</c> pattern by the
            /// second MON restart, which made the microcode's IDLE walk skip it. Without naming the
            /// writer, a corrupted mailbox and an unresponsive swapper look identical from the outside.
            /// Recorded 2026-07-25.
            /// </remarks>
            public readonly System.Collections.Generic.List<string> GuardHits = new();

            /// <summary>
            /// False while the harness is seeding or re-posting the mailbox itself.
            /// </summary>
            /// <remarks>
            /// Lowering the flag keeps the harness's own legitimate pokes out of
            /// <see cref="GuardHits"/>, so only the running swapper's writes are reported.
            /// </remarks>
            public bool GuardArmed = true;

            // Guarded ranges, held as parallel arrays rather than a list of tuples: CheckGuard runs on
            // EVERY memory write, so the scan must not allocate or chase references.
            private uint[] _guardLow = System.Array.Empty<uint>();
            private uint[] _guardHigh = System.Array.Empty<uint>();
            private string[] _guardName = System.Array.Empty<string>();

            /// <summary>
            /// Upper bound on recorded guard hits, so a runaway fill cannot flood the report.
            /// </summary>
            private const int MaxGuardHits = 400;

            /// <summary>
            /// Wraps a memory with out-of-range reporting and watch-window logging.
            /// </summary>
            /// <param name="size">
            /// Size of the backing memory in bytes.
            /// </param>
            /// <param name="watchLow">
            /// Inclusive byte address of the first watched word.
            /// </param>
            /// <param name="watchHigh">
            /// Exclusive byte address ending the watch window.
            /// </param>
            /// <param name="currentP">
            /// Supplies the macro P to tag each logged access with.
            /// </param>
            public ProbeMemory(int size, uint watchLow, uint watchHigh, Func<uint> currentP)
            {
                _inner = new ArrayMicroMemory(size);
                _size = (uint)size;
                _watchLow = watchLow;
                _watchHigh = watchHigh;
                _currentP = currentP;
            }

            /// <summary>
            /// The backing byte array, for direct seeding by the harness.
            /// </summary>
            public byte[] Bytes => _inner.Bytes;

            /// <summary>
            /// Registers a guarded range. Call once per mailbox structure before running.
            /// </summary>
            /// <param name="name">
            /// Label reported in <see cref="GuardHits"/> when a write lands in this range.
            /// </param>
            /// <param name="low">
            /// Inclusive byte address of the first guarded word.
            /// </param>
            /// <param name="length">
            /// Length of the guarded range in bytes, starting at <paramref name="low"/>.
            /// </param>
            public void Guard(string name, uint low, uint length)
            {
                // Resizing per call is fine here: this runs a handful of times during set-up, never
                // while the CPU is stepping.
                int n = _guardLow.Length;
                System.Array.Resize(ref _guardLow, n + 1);
                System.Array.Resize(ref _guardHigh, n + 1);
                System.Array.Resize(ref _guardName, n + 1);
                _guardLow[n] = low;
                _guardHigh[n] = low + length;
                _guardName[n] = name;
            }

            /// <summary>
            /// Records a write that landed in a guarded range. The log is bounded.
            /// </summary>
            /// <param name="address">
            /// Byte address the write targeted.
            /// </param>
            /// <param name="width">
            /// Width of the write in bytes.
            /// </param>
            /// <param name="value">
            /// Value written.
            /// </param>
            private void CheckGuard(uint address, int width, uint value)
            {
                // The harness itself legitimately seeds and re-posts these words; it lowers the flag
                // around its own pokes so only the RUNNING SWAPPER's writes are reported.
                //
                // Called on every write, so both early-outs are deliberately ahead of the scan and the
                // scan is an indexed for loop over parallel arrays - no enumerator, no allocation until
                // a hit is actually recorded.
                if (!GuardArmed || GuardHits.Count >= MaxGuardHits)
                {
                    return;
                }
                for (int i = 0; i < _guardLow.Length; i++)
                {
                    if (address + (uint)width > _guardLow[i] && address < _guardHigh[i])
                    {
                        GuardHits.Add($"    CLOBBER {_guardName[i]} @0x{address:X8} w{width} = 0x{value:X8} " +
                            $"(offset +0x{address - _guardLow[i]:X}) by macro P=0x{_currentP():X8}");
                        return;
                    }
                }
            }

            private void Note(string kind, uint address, int width, uint value)
            {
                if (address < _watchLow || address >= _watchHigh || Log.Count >= 400)
                {
                    return;
                }
                Log.Add($"    P=0x{_currentP():X8}  {kind} +0x{address - _watchLow:X2} " +
                    $"(0x{address:X8}) w{width} = 0x{value:X8}");
            }

            public uint Read(uint byteAddress, int byteWidth)
            {
                if (byteAddress + (uint)byteWidth > _size)
                {
                    Fault ??= $"READ  addr=0x{byteAddress:X8} width={byteWidth} (limit 0x{_size:X8})";
                    return 0;
                }
                uint v = _inner.Read(byteAddress, byteWidth);
                Note("RD", byteAddress, byteWidth, v);
                return v;
            }

            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                if (CountWritesAtP != 0 && _currentP() == CountWritesAtP)
                {
                    if (WritesAtP == 0) { FirstWriteAddr = byteAddress; }
                    LastWriteAddr = byteAddress;
                    WritesAtP++;
                }
                if (byteAddress + (uint)byteWidth > _size)
                {
                    Fault ??= $"WRITE addr=0x{byteAddress:X8} width={byteWidth} (limit 0x{_size:X8})";
                    return;
                }
                Note("WR", byteAddress, byteWidth, value);
                CheckGuard(byteAddress, byteWidth, value);
                _inner.Write(byteAddress, byteWidth, value);
            }
        }

        /// <summary>
        /// Services the swapper's MON 377B self-announce the way SINTRAN does: write the message
        /// control word + source address, then let the CPU be restarted. Records every MON call so
        /// the test can report which ones the swapper makes and in what order.
        /// </summary>
        private sealed class SwapperAnnounceSink : IMonitorCallSink
        {
            private readonly IMicroMemory _mem;

            /// <summary>
            /// Log of every MON call seen, in order: number, argument count, resume address.
            /// </summary>
            public readonly System.Collections.Generic.List<string> Log = new();

            /// <summary>
            /// Number of MON calls serviced. Used to detect a restart loop.
            /// </summary>
            public int Calls;

            public SwapperAnnounceSink(IMicroMemory mem)
            {
                _mem = mem;
            }

            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
            {
                Calls++;
                var sb = new StringBuilder();
                sb.Append($"    MON {Convert.ToString(monNumber, 8)}B (={monNumber} dec) argc={argCount} ");
                sb.Append($"resume=0x{returnAddress:X8} args=[");
                for (uint i = 0; i < argCount && i < argAddresses.Length; i++)
                {
                    if (i > 0) sb.Append(", ");
                    // Print each argument's EA and the VALUE at it - the sub-function selector is
                    // passed BY ADDRESS (asm:10535 arg0 = $1000225050, whose cell holds the constant
                    // 1 = "ask the ND-100 for a message"; see swapper-k01-deep-analysis.md sec 3.1).
                    sb.Append($"0x{argAddresses[i]:X8}->0x{_mem.Read(argAddresses[i], 4):X8}");
                }
                sb.Append(']');
                Log.Add(sb.ToString());

                // The answer. Only these two words are the documented contract; everything else the
                // swapper needs it pulls itself via RIOM.
                _mem.Write(MsgControlWord, 4, AnnounceFunctionCode);
                _mem.Write(MsgSourceAddr, 4, Nd100MessageSource);
                return true;   // taken to the "ND-100": the CPU parks until we restart it
            }
        }

        /// <summary>
        /// Observational diagnostic: services the swapper's MON 377B self-announce and lets it run on,
        /// to learn what the microword CPU does on the message-intake path that the functional
        /// <c>CpuND500</c> already walked.
        /// </summary>
        /// <remarks>
        /// <para><b>Probe pattern, not a real message</b></para>
        /// The ND-100-resident message body is filled with a recognisable synthetic pattern, because
        /// the real SWMSG field layout is not yet carved. The point of this run is to observe which
        /// offsets the swapper reads and where it diverges; that observation is what will pin the
        /// layout. Do not read the pattern as authoritative.
        /// <para><b>Why it stops - measured 2026-07-25, and not what the handoff said</b></para>
        /// The swapper makes exactly two MON 377B calls - the 4-argument one at <c>0x0800823F</c>, then
        /// the 2-argument one at <c>0x08000677</c> inside its message-wait loop - and is then never
        /// dispatched again. The microcode's IDLE poll walks <c>0o24670</c>..<c>0o24723</c> and returns
        /// to <c>0o24670</c> forever, never reaching the MICFU-24 slot at <c>0o15250</c> or
        /// <c>MSG_CONMC</c> at <c>0o15676</c>.
        /// <para><b>Cause</b></para>
        /// The activation message is destroyed before the second restart. The mailbox guard names the
        /// writer: at macro <c>P=0x08009053</c> the swapper executes <c>w4 sfill b.34</c>
        /// (<c>swapper-k01-pseg.asm:11718</c>), a bulk string fill of <c>0x80000000</c> whose
        /// destination descriptor is computed from the fabricated probe message. It fills over the
        /// harness's mailbox, so the re-posted MICFU 24 lands in a wrecked queue and the IDLE walk
        /// finds nothing to dispatch.
        /// <para><b>Supersedes the previous explanation</b></para>
        /// The earlier reading was that <c>SwapperAnnounceSink</c> always answers with the same message
        /// so the swapper loops. That is retracted. Two shortcuts that followed from it are dead, both
        /// tested rather than argued:
        ///  - answering differently does not help; a synthetic message makes the swapper compute a
        ///    synthetic fill destination and scribble.
        ///  - relocating the mailbox does not help; the fill followed to the new address. See the
        ///    <c>ExtBlock</c> remarks.
        /// <para><b>What this run can and cannot do</b></para>
        /// It is still a good microcode-gap finder - that is how the eight gaps up to 420 instructions
        /// were found. It cannot carry the swapper further, because past message intake the swapper
        /// acts on message content. Going further needs a structurally valid SWMSG, either carved
        /// field-by-field or supplied by the real octobus transport.
        /// <para><b>Cross-CPU expectation</b></para>
        /// The functional <c>CpuND500</c> on this same path announced, RIOM'd an all-zero message, and
        /// died dereferencing a null record base at <c>0x0800913B</c>
        /// (<c>GATE1-SWAPPER-COLDSTART-TRACE-ANALYSIS-2026-07-21.md</c>). With a non-empty message we
        /// should get past that; where we stop instead is the finding.
        /// </remarks>
        [Test]
        public void RealSwapper_ServiceMon377BAnnounce_HowFarThen()
        {
            if (!File.Exists(PsegPath) || !File.Exists(DsegPath))
            {
                Assert.Ignore($"Swapper binaries not present ({PsegPath}); diagnostic skipped.");
            }

            byte[] psegBytes = File.ReadAllBytes(PsegPath);
            byte[] dsegBytes = File.ReadAllBytes(DsegPath);

            // Watch the whole message-control block + buffer (0x240B0 .. 0x24100) so both the
            // control words and every message field the swapper touches are logged.
            CpuND5000UC? probed = null;
            // Window starts at the RIOM COUNT TABLE (0x0802403C) so the count read itself is logged
            // with its WIDTH - the count is read post-indexed and the transfer length depends on
            // whether it comes back as a halfword or a word. Extends through the control block and
            // buffer. [2026-07-25]
            ProbeMemory mem = new ProbeMemory(
                (int)(SwapperBase + 0x40000),
                watchLow: 0x08024030,
                watchHigh: MsgBufferBase + 0x44,
                currentP: () => probed?.Regs.Npc ?? 0);
            CpuND5000UC cpu = MakeCpuOn(mem, psegBytes, dsegBytes);
            probed = cpu;
            SeedDomainInfoTablePia(mem, domain: 0);   // PIA, else privileged dctsb traps (see sec 5.2)

            var sink = new SwapperAnnounceSink(mem);
            cpu.MonitorCallSink = sink;

            // Arm the mailbox guard AFTER MakeCpuOn has seeded these structures. Anything the running
            // swapper writes here is a harness address collision, not swapper behaviour - see the
            // GuardHits remarks. The message BUFFER is deliberately not guarded: the swapper's own
            // RIOM legitimately DMAs into it.
            mem.Guard("ExtBlock", ExtBlock, 0x20);
            mem.Guard("Message", Message, 0x20);
            mem.Guard("ContextBlock", ContextBlock, 0x20);
            mem.Guard("HeaderBase", HeaderBase, 0x10);

            // Measure the RIOM DMA: count every write made while P is on the riom instruction at
            // 0x080082EE, and the address span covered. The count operand says 15 halfwords for
            // function code 5; anything larger means the transfer is not honouring it. [2026-07-25]
            mem.CountWritesAtP = 0x080082EE;

            // Fill the pretend ND-100 message with a TRACEABLE probe pattern: word at +k =
            // ProbePatternBase + k, so any value the swapper lifts out is traceable back to its source
            // offset (value - ProbePatternBase), while staying an in-bounds address if the swapper
            // dereferences it.
            //
            // The earlier 0x5A5A0000|k pattern was traceable but NOT in bounds - it landed 0x5A5A in
            // an index register and drove the swapper into nonsense (a post-indexed address off the
            // end of memory). Carving the layout needs the run to survive long enough to READ the
            // fields, so magnitude matters more than vividness here. [2026-07-25]
            //
            // BASE MOVED 0x1000 -> 0x00300000 [2026-07-25]. The old base was EXACTLY the harness's
            // extension-block address, so a probe value dereferenced as a pointer aimed straight at
            // the mailbox - a self-inflicted aliasing hazard with no diagnostic value. 0x00300000 is
            // clear of the mailbox (0xA00..0x3000), the RIOM source (0x210718) and the swapper's
            // segment-1 image, and is inside the allocated 0x08040000 bytes.
            //
            // HONEST SCOPE: this removes the aliasing hazard, it does NOT stop the mailbox being
            // clobbered - MEASURED, the fill destination did not follow this base. See the guard.
            const uint ProbePatternBase = 0x00300000;
            for (uint k = 0; k < 0x200; k += 4)
            {
                mem.Write(Nd100MessageSource + k, 4, ProbePatternBase + k);
            }

            // Show the swapper's own RIOM count table, so the transfer length in the run is visibly
            // the swapper's data and not something this test chose.
            //
            // ADDRESS CORRECTION 2026-07-25: the RIOM count operand is `$1000440074+` (asm:10577).
            // 0o1000440074 = 0x0802403C, NOT 0x0802408C as swapper-k01-deep-analysis.md:242 states -
            // that doc has an arithmetic slip, and an earlier run of this test inherited it and
            // printed a count read from the wrong table. Verify: 0x2403C = 147516 decimal = 0o440074.
            //
            // The operand carries the post-index marker `+`, so the entry actually used is
            // [0x0802403C + p*(In)], not a fixed slot - dump a window plus the index registers.
            const uint RiomCountTable = 0x0802403C;
            var counts = new StringBuilder($"RIOM count table @0x{RiomCountTable:X8} (halfwords): ");
            for (uint e = 0; e < 12; e++)
            {
                counts.Append($"[{e}]={mem.Read(RiomCountTable + e * 2, 2)} ");
            }
            TestContext.Out.WriteLine(counts.ToString());

            const int MaxMacro = 4000;
            int macroCount = 0;
            uint lastNpc = 0xFFFFFFFF;
            int restarts = 0;
            string stopReason = "budget exhausted";
            var trace = new StringBuilder();

            // Post-restart microword trace. MICFU 24 dispatches to MSG_CONMC @ 0o15676 (continue
            // after monitor call) - established from the B30 cross-reference table: MSG_CONMC is
            // referenced ONLY from 0o15250 = the MICFU-24 dispatch slot. Log the microwords the CPU
            // actually executes after the restart so we can see whether it reaches MSG_CONMC and
            // where it leaves the path. [2026-07-25]
            const int RestartTraceLen = 120;
            var restartTrace = new StringBuilder();
            int restartTraceLeft = 0;

            // Per-restart snapshot of the activation message exactly as the microcode left it.
            var restartHeaders = new StringBuilder();

            // The string descriptor the swapper hands to `w4 sfill b.34` - the instruction that
            // destroys the mailbox. Captured once, at the moment the sfill is about to execute.
            const uint SfillPc = 0x08009053;
            var sfillProbe = new StringBuilder();
            int sfillCount = 0;

            // Histogram of the microwords executed in the LAST stretch of the run. When the run ends on
            // the tick budget rather than a throw, "which macro instruction" is not enough - the
            // question is which microword LOOP is spinning, and a ring of the last few words does not
            // answer it for a loop of unknown length. Counting occurrences does. [spin locator]
            const int SpinWindow = 200_000;
            var spinCount = new Dictionary<ushort, int>();

            // Microwords immediately preceding the first arrival at DUMMY (0o103).
            const int PreTrapLen = 48;
            ushort[] preTrap = new ushort[PreTrapLen];
            int preTrapPos = 0;
            var trapEntryTrace = new StringBuilder();
            var csaveProbe = new StringBuilder();

            try
            {
                for (long t = 0; t < 4_000_000 && macroCount < MaxMacro; t++)
                {
                    if (restartTraceLeft > 0)
                    {
                        restartTraceLeft--;
                        restartTrace.Append($"{cpu.State.Mpc}(0o{Convert.ToString(cpu.State.Mpc, 8)}) ");
                    }
                    if (t >= 4_000_000 - SpinWindow)
                    {
                        ushort m = cpu.State.Mpc;
                        spinCount[m] = spinCount.TryGetValue(m, out int n) ? n + 1 : 1;
                    }

                    // The two CSAVE words of the BMOVEW dispatch evaluate COND,DATOP (OcaKind==3) and
                    // stash it for the later COND,SAVC1/SAVC2 tests. Log the operand kind each sees.
                    if ((cpu.State.Mpc == 0x291 || cpu.State.Mpc == 0x292 || cpu.State.Mpc == 0x293
                         || cpu.State.Mpc == 0x294 || cpu.State.Mpc == 0xC71) && csaveProbe.Length < 900)
                    {
                        csaveProbe.AppendLine(
                            $"    0o{Convert.ToString(cpu.State.Mpc, 8)}: OcaKind={cpu.Regs.OcaKind} " +
                            $"OcaIndex={cpu.Regs.OcaIndex} OcaEa=0x{cpu.Regs.OcaEa:X8} " +
                            $"SavedCond1={cpu.Regs.SavedCond1} SavedCond2={cpu.Regs.SavedCond2}");
                    }

                    // Rolling window of the microwords leading INTO the trap. 0o103 is DUMMY, the
                    // microcode's catch-all hang (it lists itself as a caller - a deliberate self
                    // loop), so the interesting information is the LAST FEW WORDS BEFORE it, which
                    // name the check that failed. Captured once, on first arrival.
                    if (trapEntryTrace.Length == 0)
                    {
                        preTrap[preTrapPos] = cpu.State.Mpc;
                        preTrapPos = (preTrapPos + 1) % PreTrapLen;
                        if (cpu.State.Mpc == 0x43 /* 0o103 DUMMY */)
                        {
                            trapEntryTrace.Append($"trapped to DUMMY (0o103) at macro P=0x{cpu.Regs.Npc:X8}, macro #{macroCount}; preceding microwords: ");
                            for (int k = 0; k < PreTrapLen; k++)
                            {
                                ushort m = preTrap[(preTrapPos + k) % PreTrapLen];
                                trapEntryTrace.Append($"0o{Convert.ToString(m, 8)} ");
                            }
                        }
                    }
                    cpu.Tick();

                    if (cpu.State.Stopped != 0)
                    {
                        // The MON call parked the CPU. Restart it the way the real system does: a
                        // MICFU 24 (3MONCO) mailbox message, picked up by the microcode's IDLE poll -
                        // the SAME path the MICFU 23 (3START) cold start uses. (3MONC=000024, see
                        // CARVE-RUN-TO-WORK-POSTING-CHAIN-2026-07-20.md:79.)
                        //
                        // MEASURED 2026-07-25: merely clearing State.Stopped does NOT resume the CPU.
                        // It keeps ticking but never reaches another instruction fetch - the microword
                        // sequencer is parked and only the mailbox re-entry brings it back. Recorded
                        // here so nobody retries the shortcut.
                        //
                        // The context block still holds the swapper's process state; Regs.P was set to
                        // the resume point (P := L) before parking, so re-entry continues after the MON.
                        restarts++;
                        if (restarts > 64)
                        {
                            stopReason = "restart loop (>64 MON calls) - swapper is re-announcing";
                            break;
                        }

                        // OBSERVE the activation message AS THE MICROCODE LEFT IT, before we touch a
                        // single field. Re-posting a message is only legitimate if we know which of
                        // its words the microcode consumed/rewrote - poking MICFU and X5ACT while a
                        // stale LINK/N5STA survives produces a message the IDLE walk silently skips,
                        // which is indistinguishable from "the swapper ignored the answer". This dump
                        // is what tells the two apart. [restart-fidelity probe 2026-07-25]
                        restartHeaders.AppendLine(
                            $"    restart #{restarts} (after {macroCount} macro instrs): " +
                            $"LINK@+0=0x{mem.Read(Message + 0, 4):X8} " +
                            $"N5STA@+4=0x{mem.Read(Message + 4, 2):X4} " +
                            $"X5CPU@+8=0x{mem.Read(Message + 8, 2):X4} " +
                            $"MICFU@+12=0x{mem.Read(Message + 12, 2):X4} " +
                            $"KFLIP@+18=0x{mem.Read(Message + 18, 2):X4} " +
                            $"| X5ACT=0x{mem.Read(ExtBlock + 0x0A, 2):X4} " +
                            $"X5BEX@ext+0=0x{mem.Read(ExtBlock + 0, 4):X8}");
                        mem.GuardArmed = false;                        // the harness's own re-post
                        mem.Write(ContextBlock + 0x00, 4, cpu.Regs.P);  // resume point into the PCB
                        mem.Write(Message + 12, 2, 0x14);              // MICFU 24 octal = 3MONCO
                        cpu.Regs.Srf[0x40E] = 0;                       // CPU_AVAIL = available
                        // X5ACT (extension-block halfword 5) is THE poll gate: "IDLE spins while
                        // NONZERO, 0 = work" (MailboxIdleTests.cs:24). The microcode sets it non-zero
                        // when it consumes a message, so a second message is invisible until it is
                        // cleared again. MEASURED 2026-07-25: without this the post-restart microword
                        // trace walks IDLE 0o24670..0o24720 and loops at 0o24702, never reaching the
                        // MSG_00 dispatch table at 0o15224 - i.e. MICFU 24 was never dispatched.
                        mem.Write(ExtBlock + 0x0A, 2, 0);              // X5ACT = 0 => work available
                        cpu.State.Stopped = 0;
                        cpu.State.Mpc = IdleAddress;                   // re-enter the mailbox poll
                        mem.GuardArmed = true;                         // back to watching the swapper
                        restartTraceLeft = RestartTraceLen;            // trace where the re-entry goes
                        continue;
                    }

                    if (cpu.Regs.GoopsFlag != 0 && cpu.Regs.Npc != lastNpc)
                    {
                        lastNpc = cpu.Regs.Npc;

                        // SFILL DESCRIPTOR PROBE. The routine at 0x08009007 builds an 8-byte string
                        // descriptor in its own frame - count at b.34 (B+0x1C), base address at b.40
                        // (B+0x20) - and then executes `w4 sfill b.34` at 0x08009053, whose operand
                        // effective address IS the descriptor (Sfill.cs: do not dereference it).
                        //
                        // Reading the descriptor here rather than deriving it from the disassembly is
                        // deliberate: the assembler listing renders both the load and the store form as
                        // `$address`, so `w3 := $1000461114` is ambiguous between "load W3 FROM that
                        // address" and "load W3 WITH that address", and the two readings give completely
                        // different descriptors. Measure, do not guess.
                        if (cpu.Regs.Npc == SfillPc && sfillCount < 8)
                        {
                            sfillCount++;
                            uint b = cpu.Regs.B;
                            uint count = mem.Read(b + 0x1C, 4);
                            uint baseAddr = mem.Read(b + 0x20, 4);
                            sfillProbe.AppendLine(
                                $"    at P=0x{SfillPc:X8} (macro #{macroCount}): B=0x{b:X8} " +
                                $"descriptor@0x{b + 0x1C:X8} count=0x{count:X8} ({count}) " +
                                $"base=0x{baseAddr:X8}");
                            sfillProbe.AppendLine(
                                $"    => descriptor says: fill {count} word(s) from 0x{baseAddr:X8} " +
                                $"to 0x{baseAddr + count * 4 - 4:X8}");
                            // The decisive datum: which effective address did the CPU compute for the
                            // sfill's single operand? Sfill treats that EA AS the descriptor, so if it
                            // is not B+0x1C the CPU is reading a descriptor the swapper never built.
                            sfillProbe.AppendLine(
                                $"    expected operand EA = B+0x1C = 0x{b + 0x1C:X8}");
                            sfillProbe.AppendLine(
                                $"    OcaKind={cpu.Regs.OcaKind} OcaEa=0x{cpu.Regs.OcaEa:X8} " +
                                $"Op1Kind={cpu.Regs.Op1Kind} Op1Ea=0x{cpu.Regs.Op1Ea:X8} " +
                                $"R=0x{cpu.Regs.R:X8}");
                        }

                        if (macroCount < 200)
                        {
                            trace.AppendLine($"  #{macroCount,3} P=0x{cpu.Regs.Npc:X8}");
                        }
                        macroCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                // Record WHERE it threw. MSG_CONMC (continue-after-monitor-call) occupies
                // 0o15676..0o15752; a throw inside that band is a real gap on the restart path, a
                // throw outside it means the restart derailed the microcode instead. [2026-07-25]
                stopReason = $"{ex.GetType().Name} at Mpc={cpu.State.Mpc} " +
                    $"(0o{Convert.ToString(cpu.State.Mpc, 8)}): {ex.Message}";
                // Index registers I1-I4 (= microword X1-X4 = Wrf[0-3]) and the OCA state, so a
                // post-indexed address that ran off the end can be traced to the index that made it.
                stopReason += $"  [I1-I4 = {cpu.Regs.Wrf[0]}, {cpu.Regs.Wrf[1]}, {cpu.Regs.Wrf[2]}, " +
                    $"{cpu.Regs.Wrf[3]}; OcaEa=0x{cpu.Regs.OcaEa:X8}; InstrDt={cpu.Regs.InstrDt}]";
            }

            TestContext.Out.WriteLine("=== macro-instruction trace (first 200) ===");
            TestContext.Out.Write(trace.ToString());
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"=== {macroCount} macro instrs, {restarts} MON restart(s). " +
                $"P=0x{cpu.Regs.Npc:X8} ===");
            TestContext.Out.WriteLine($"=== Stop reason: {stopReason} ===");
            TestContext.Out.WriteLine($"=== Out-of-range access: {mem.Fault ?? "(none)"} ===");
            TestContext.Out.WriteLine($"=== RIOM DMA at P=0x{mem.CountWritesAtP:X8}: {mem.WritesAtP} writes, " +
                $"0x{mem.FirstWriteAddr:X8}..0x{mem.LastWriteAddr:X8} (count operand says 15 halfwords) ===");

            // THE CARVE: every access to the message-control block + buffer, in order, tagged with
            // the macro P. Offsets are relative to 0x080240B0 (so the buffer at 0x080240BC starts at
            // +0x0C). Match the P values against swapper-k01-pseg.asm to name each field.
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine($"=== message-region access log ({mem.Log.Count} entries, offsets from 0x{MsgControlWord:X8}) ===");
            for (int i = 0; i < mem.Log.Count; i++)
            {
                TestContext.Out.WriteLine(mem.Log[i]);
            }

            TestContext.Out.WriteLine("");
            // Where did the 0x80000000 pattern ACTUALLY land? Scan low memory for the contiguous run,
            // so the executed extent can be compared against what the descriptor asked for. If the two
            // have the same LENGTH but different BASE, the fill honoured the count and lost the address.
            uint runStart = 0;
            uint runEnd = 0;
            uint runWords = 0;
            for (uint a = 0; a < 0x10000; a += 4)
            {
                if (mem.Read(a, 4) == 0x80000000u)
                {
                    if (runWords == 0) { runStart = a; }
                    runEnd = a;
                    runWords++;
                }
            }
            TestContext.Out.WriteLine("=== 0x80000000 fill pattern actually found in low memory ===");
            TestContext.Out.WriteLine(runWords == 0
                ? "    (none)"
                : $"    {runWords} word(s) spanning 0x{runStart:X8}..0x{runEnd:X8}");

            // Where is it spinning? Most-executed microwords in the final window, with their LABE
            // band, so a non-terminating loop names itself instead of being inferred from the macro P.
            if (csaveProbe.Length != 0)
            {
                TestContext.Out.WriteLine("=== BMOVEW CSAVE words: operand kind seen ===");
                TestContext.Out.Write(csaveProbe.ToString());
            }
            if (trapEntryTrace.Length != 0)
            {
                TestContext.Out.WriteLine("=== path into DUMMY ===");
                TestContext.Out.WriteLine("    " + trapEntryTrace);
            }
            if (spinCount.Count != 0)
            {
                var spinKeys = new List<ushort>(spinCount.Keys);
                spinKeys.Sort((a, b) => spinCount[b].CompareTo(spinCount[a]));
                TestContext.Out.WriteLine($"=== hottest microwords in the last {SpinWindow} ticks ({spinCount.Count} distinct) ===");
                for (int s = 0; s < spinKeys.Count && s < 16; s++)
                {
                    ushort m = spinKeys[s];
                    TestContext.Out.WriteLine(
                        $"    0o{Convert.ToString(m, 8),-7} ({m,5} dec)  x{spinCount[m]}");
                }
            }

            TestContext.Out.WriteLine("=== SFILL descriptor (the instruction that destroys the mailbox) ===");
            TestContext.Out.Write(sfillProbe.Length == 0 ? "    (sfill never reached)\n" : sfillProbe.ToString());
            TestContext.Out.WriteLine($"=== MAILBOX GUARD: {mem.GuardHits.Count} write(s) by the swapper into harness mailbox memory ===");
            for (int g = 0; g < mem.GuardHits.Count; g++)
            {
                TestContext.Out.WriteLine(mem.GuardHits[g]);
            }
            TestContext.Out.WriteLine("=== activation message AT EACH RESTART (as the microcode left it) ===");
            TestContext.Out.Write(restartHeaders.ToString());
            TestContext.Out.WriteLine($"=== microwords executed after the MICFU-24 restart (first {RestartTraceLen}) ===");
            TestContext.Out.WriteLine("    IDLE=0o24670  MSG_00 table=0o15224  MSG_24 slot=0o15250  MSG_CONMC=0o15676");
            TestContext.Out.WriteLine("    " + restartTrace.ToString());

            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== MON calls serviced ===");
            for (int i = 0; i < sink.Log.Count; i++)
            {
                TestContext.Out.WriteLine(sink.Log[i]);
            }

            // The message-control block after the run: did the intake path actually consume it?
            TestContext.Out.WriteLine("");
            TestContext.Out.WriteLine("=== message-control block after the run ===");
            TestContext.Out.WriteLine($"    [0x080240B0] control  = 0x{mem.Read(MsgControlWord, 4):X8} (expect 0 - swapper clears it)");
            TestContext.Out.WriteLine($"    [0x080240B4] source   = 0x{mem.Read(MsgSourceAddr, 4):X8}");
            TestContext.Out.WriteLine($"    [0x080240B8] fn code  = 0x{mem.Read(MsgFunctionCode, 4):X8} (expect {AnnounceFunctionCode})");
            TestContext.Out.WriteLine($"    [0x080240BC] buf base = 0x{mem.Read(MsgBufferBase, 4):X8}");
            TestContext.Out.WriteLine("    first 8 words of the ND-500 message buffer (post-RIOM):");
            for (uint k = 0; k < 32; k += 4)
            {
                TestContext.Out.WriteLine($"      +0x{k:X2} = 0x{mem.Read(MsgBufferBase + 4 + k, 4):X8}");
            }

            // Observational: the value here is the dump. Assert only that the announce happened at
            // all - if the swapper never reaches its MON 377B, the run above is meaningless.
            Assert.That(sink.Calls, Is.GreaterThan(0),
                "the swapper should reach its MON 377B self-announce at P=0x0800823F");
        }
    }
}
