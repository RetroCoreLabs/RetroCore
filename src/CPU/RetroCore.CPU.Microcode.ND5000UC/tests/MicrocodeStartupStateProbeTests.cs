//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// MEASUREMENT (not a correctness test): runs the REAL B30 microcode from the SAMSON
    /// cold-start / STARTMIC vector (CS 000000) and records EXACTLY what the startup / INIT
    /// sequence writes to CPU state (WRF, SRF, status flags, P/L, MIC registers, MMS latches)
    /// and to guest memory, up to the moment the sequencer parks in the IDLE mailbox-poll loop.
    /// The captured delta is ground-truth for a fast high-level "boot equivalent" setup.
    /// </summary>
    /// <remarks>
    /// Entry point: both a cold boot and an octobus STARTMIC start the microengine at CS word 0.
    ///   - BootTests.Boot_FromAddressZero_ReachesIdle sets cpu.State.Mpc = 0 (the SAMSON reset
    ///     vector). MICRO-5800-B30.LABE: SAMSON = 000000*, and word 000000 jumps to
    ///     INIT_ND5000 = 014517* (LABE line "INIT_ND5000  014517*  000000").
    ///   - The octobus handler OctobusND5000Station.cs case 0x36 (STAMIC0, ~line 2801) sets
    ///     Cpu.State.Mpc = startMic, and the observed message start address is 0 - the SAME
    ///     SAMSON vector. So this probe measures BOTH paths.
    /// IDLE (the boot end state) = 024670 octal = 0x29B8 (LABE: IDLE 024670*), the same constant
    /// BootTests / MailboxIdleTests use. The setup mirrors BootTests exactly (256K RAM, a stub
    /// ACCP scripted with 8 zero replies for the CPU_READ handshake) so the INIT sequence runs
    /// to IDLE by itself with no mailbox pre-seeding.
    /// </remarks>
    [TestFixture]
    public class MicrocodeStartupStateProbeTests
    {
        /// <summary>IDLE mailbox-poll entry (octal 024670) - the boot end state.</summary>
        private const int IdleAddress = 0x29B8;

        /// <summary>WRF register names in A/B-operand ENCODING order (Registers.cs doc).</summary>
        private static readonly string[] WrfNames =
        {
            "X1", "X2", "X3", "X4",          // 0-3
            "A1", "A2", "A3", "A4",          // 4-7
            "SC1", "SC2", "SC3", "SC4",      // 8-11
            "E1", "E2", "E3", "E4",          // 12-15
            "SC5", "SC6", "SC7", "SC10",     // 16-19
            "SC11", "SC12", "SC13", "SC14"   // 20-23
        };

        /// <summary>
        /// Cold-start / STARTMIC state probe: tick from CS 0 to IDLE, dump every register and
        /// memory delta. Records the poll target the IDLE loop reads once parked.
        /// </summary>
        [Test]
        public void Probe_ColdStartToIdle_DumpsFullStateDelta()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory backing = new ArrayMicroMemory(256 * 1024);
            RecordingMicroMemory mem = new RecordingMicroMemory(backing, cpu);
            cpu.Memory = mem;

            // Boot's CPU_READ interrogates the ACCP with a command/response handshake; script
            // zero replies for each command the startup code sends (mirrors BootTests exactly).
            StubAccpController stub = new StubAccpController(cpu.Regs.Access);
            for (int i = 0; i < 8; i++)
            {
                stub.EnqueueAobReply(0, trap: false);
            }

            // ---- ACCP conversation capture, CS-TAGGED ----
            // The stub's Log records the AIB/AOB traffic but NOT the microcode address that
            // issued each transfer. Hook the AccessModule seam events directly and stamp each
            // with the issuing microword address (cpu.State.Mpc mirrors the executing word), so
            // we can see WHERE in INIT the microcode writes a command to / reads a reply from the
            // ACCP. AFLAG polls (A,SPEC,AFLAG -> ReadAflag) have NO event to hook - those are
            // reported at address level below from the LABE cross-reference.
            List<string> accpTrace = new List<string>();
            cpu.Regs.Access.OnAibWritten += v =>
                accpTrace.Add($"CS {Convert.ToString(cpu.State.Mpc, 8),-7} AIB<- (CPU->ACCP) 0x{v:X8}");
            cpu.Regs.Access.OnAobRead += v =>
                accpTrace.Add($"CS {Convert.ToString(cpu.State.Mpc, 8),-7} AOB-> (ACCP->CPU) 0x{v:X8}");

            // --- Snapshot the reset state (a fresh CpuND5000UC is all-zero; snapshot for a robust
            //     delta anyway - we compare final-vs-initial, not final-vs-assumed-zero). ---
            uint[] wrf0 = (uint[])cpu.Regs.Wrf.Clone();
            uint[] srf0 = (uint[])cpu.Regs.Srf.Clone();

            // Cold reset: microprogram counter at the SAMSON vector, CS word 000000.
            cpu.State.Mpc = 0;

            bool reachedIdle = false;
            string end = "none";
            int ticksRun = 0;
            try
            {
                for (int tick = 0; tick < 200000; tick++)
                {
                    cpu.Tick();
                    ticksRun++;
                    if (cpu.State.Mpc == IdleAddress)
                    {
                        reachedIdle = true;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                end = $"{ex.GetType().Name}: {ex.Message}";
            }

            TestContext.Out.WriteLine("==================================================================");
            TestContext.Out.WriteLine(" ND-5000 B30 MICROCODE COLD-START / STARTMIC STATE PROBE");
            TestContext.Out.WriteLine("==================================================================");
            TestContext.Out.WriteLine($"Start Mpc = 0 (SAMSON, octal 000000 -> INIT_ND5000 014517)");
            TestContext.Out.WriteLine($"End   Mpc = {ToOct(cpu.State.Mpc)} octal (0x{cpu.State.Mpc:X4}); reachedIdle={reachedIdle}; ticks={ticksRun}; end={end}");
            TestContext.Out.WriteLine($"IDLE target = octal 024670 (0x29B8)");
            TestContext.Out.WriteLine("");

            // ---------------------------------------------------------------------------------
            //  WRF register file delta (only registers that CHANGED from reset).
            // ---------------------------------------------------------------------------------
            TestContext.Out.WriteLine("---- WRF register-file delta (changed from reset) ----");
            for (int i = 0; i < cpu.Regs.Wrf.Length; i++)
            {
                if (cpu.Regs.Wrf[i] != wrf0[i])
                {
                    TestContext.Out.WriteLine($"  Wrf[{i,2}] {WrfNames[i],-5} = 0x{cpu.Regs.Wrf[i]:X8}  (was 0x{wrf0[i]:X8})");
                }
            }
            TestContext.Out.WriteLine("");

            // ---------------------------------------------------------------------------------
            //  SRF scratch-file delta (only cells that CHANGED from reset). SRF octal shown so
            //  the mailbox comm block (0o2000-0o2025) is easy to read.
            // ---------------------------------------------------------------------------------
            TestContext.Out.WriteLine("---- SRF scratch-file delta (changed from reset) ----");
            int srfChanged = 0;
            for (int i = 0; i < cpu.Regs.Srf.Length; i++)
            {
                if (cpu.Regs.Srf[i] != srf0[i])
                {
                    string note = SrfNote(i);
                    TestContext.Out.WriteLine($"  Srf[0x{i:X3}] (oct {ToOct(i)}) = 0x{cpu.Regs.Srf[i]:X8}  (was 0x{srf0[i]:X8}){note}");
                    srfChanged++;
                }
            }
            TestContext.Out.WriteLine($"  ({srfChanged} SRF cells changed)");
            TestContext.Out.WriteLine("");

            // ---------------------------------------------------------------------------------
            //  Status flags, program registers, MIC/ALU/IDU registers, MMS latches.
            // ---------------------------------------------------------------------------------
            TestContext.Out.WriteLine("---- Status flags ----");
            TestContext.Out.WriteLine($"  main:  Zro={cpu.Regs.Zro} Sgn={cpu.Regs.Sgn} Cry={cpu.Regs.Cry} Ovfl={cpu.Regs.Ovfl}  K={cpu.Regs.K}");
            TestContext.Out.WriteLine($"  micro: MZro={cpu.Regs.MZro} MSgn={cpu.Regs.MSgn} MCry={cpu.Regs.MCry} MOvfl={cpu.Regs.MOvfl}");
            TestContext.Out.WriteLine("");

            TestContext.Out.WriteLine("---- Program / IAC / DAC registers ----");
            TestContext.Out.WriteLine($"  P=0x{cpu.Regs.P:X8} L=0x{cpu.Regs.L:X8} Npc=0x{cpu.Regs.Npc:X8} Sp=0x{cpu.Regs.Sp:X8}");
            TestContext.Out.WriteLine($"  B=0x{cpu.Regs.B:X8} R=0x{cpu.Regs.R:X8} Dpa=0x{cpu.Regs.Dpa:X8} LatchedEa=0x{cpu.Regs.LatchedEa:X8} La=0x{cpu.Regs.La:X8}");
            TestContext.Out.WriteLine($"  EA0=0x{cpu.Regs.Ea[0]:X8} EA1=0x{cpu.Regs.Ea[1]:X8} EA2=0x{cpu.Regs.Ea[2]:X8} EA3=0x{cpu.Regs.Ea[3]:X8}");
            TestContext.Out.WriteLine("");

            TestContext.Out.WriteLine("---- MIC / ALU / control registers ----");
            TestContext.Out.WriteLine($"  MicMists=0x{cpu.Regs.MicMists:X8} MicCnt32=0x{cpu.Regs.MicCnt32:X8} MicVect=0x{cpu.Regs.MicVect:X8}");
            TestContext.Out.WriteLine($"  MicTe=0x{cpu.Regs.MicTe:X8} MicSts=0x{cpu.Regs.MicSts:X8}");
            TestContext.Out.WriteLine($"  AluSts=0x{cpu.Regs.AluSts:X8} AluTe=0x{cpu.Regs.AluTe:X8}");
            TestContext.Out.WriteLine($"  Q=0x{cpu.Regs.Q:X8} Lc=0x{cpu.Regs.Lc:X8} Ixc=0x{cpu.Regs.Ixc:X8} Rfa1=0x{cpu.Regs.Rfa1:X4} Rfa2=0x{cpu.Regs.Rfa2:X4}");
            TestContext.Out.WriteLine($"  Mod=0x{cpu.Regs.Mod:X8} TrParm=0x{cpu.Regs.TrParm:X8}");
            TestContext.Out.WriteLine($"  IduSts=0x{cpu.Regs.IduSts:X8} IduTe=0x{cpu.Regs.IduTe:X8} IduLl=0x{cpu.Regs.IduLl:X8} IduHl=0x{cpu.Regs.IduHl:X8}");
            TestContext.Out.WriteLine("");

            TestContext.Out.WriteLine("---- MMS latches (DMM / IMM), nonzero only ----");
            for (int i = 0; i < cpu.Regs.Dmm.Length; i++)
            {
                if (cpu.Regs.Dmm[i] != 0)
                {
                    TestContext.Out.WriteLine($"  Dmm[{i,2}] = 0x{cpu.Regs.Dmm[i]:X8}");
                }
            }
            for (int i = 0; i < cpu.Regs.Imm.Length; i++)
            {
                if (cpu.Regs.Imm[i] != 0)
                {
                    TestContext.Out.WriteLine($"  Imm[{i,2}] = 0x{cpu.Regs.Imm[i]:X8}");
                }
            }
            TestContext.Out.WriteLine("");

            // ---------------------------------------------------------------------------------
            //  Guest-memory writes (in issue order), tagged with the issuing CS address (octal).
            // ---------------------------------------------------------------------------------
            TestContext.Out.WriteLine($"---- Guest-memory writes during startup ({mem.Writes.Count}) ----");
            for (int i = 0; i < mem.Writes.Count; i++)
            {
                TestContext.Out.WriteLine("  " + mem.Writes[i]);
            }
            TestContext.Out.WriteLine("");

            // ---------------------------------------------------------------------------------
            //  ACCP handshake conversation (CPU_READ), in order.
            // ---------------------------------------------------------------------------------
            TestContext.Out.WriteLine($"---- ACCP handshake, stub Log ({stub.Log.Count} entries, no CS) ----");
            for (int i = 0; i < stub.Log.Count; i++)
            {
                TestContext.Out.WriteLine($"  {stub.Log[i].Direction} 0x{stub.Log[i].Value:X8}");
            }
            TestContext.Out.WriteLine("");

            // ---------------------------------------------------------------------------------
            //  ACCP conversation, CS-TAGGED (which microword issued each AIB write / AOB read).
            // ---------------------------------------------------------------------------------
            TestContext.Out.WriteLine($"---- ACCP conversation CS-tagged ({accpTrace.Count} transfers) ----");
            for (int i = 0; i < accpTrace.Count; i++)
            {
                TestContext.Out.WriteLine("  " + accpTrace[i]);
            }
            TestContext.Out.WriteLine("");

            // ---------------------------------------------------------------------------------
            //  AFLAG-poll / ACCP-dispatch address map (approach B): A,SPEC,AFLAG reads have no
            //  event hook, so cite the CS addresses (octal) where INIT / the idle loop touch the
            //  ACCP seam, from MICRO-5800-B30.LABE + AccessModule.cs doc comments [V].
            // ---------------------------------------------------------------------------------
            TestContext.Out.WriteLine("---- Where INIT / IDLE touch the ACCP seam (LABE-cited, octal CS) ----");
            TestContext.Out.WriteLine("  CPU_READ   017130  INIT's ACCP interrogation (called from 014574 in INIT path)");
            TestContext.Out.WriteLine("  ASTS_BADAP 017121  boot 'bad-adapter'/status interrogation (cmd 2 two-word reply)");
            TestContext.Out.WriteLine("  ADR_CPUPAR 017363  builds the CPUPAR frame (model byte 0x38) sent to ACCP");
            TestContext.Out.WriteLine("  ACCP_READ  016371  spin on AFLAG bit 9 (AOBF), then A,SPEC,AOB -> SC13 @016374");
            TestContext.Out.WriteLine("  ACCP_WRITE 016402  spin on AFLAG bit 10 (AIBF), then D,SPEC,AIB");
            TestContext.Out.WriteLine("  ACCP_WAITI 016375 / ACCP_WAITO 016406  the AIBF/AOBF wait-loops");
            TestContext.Out.WriteLine("  SCAN_ACCP  016554  reads AFLAG->SC13, tests BM13/BM14/BM05/BM06 (bits 11,12,5,6)");
            TestContext.Out.WriteLine("             call sites incl. IDLE_0 024702 (idle loop polls the ACCP each pass)");
            TestContext.Out.WriteLine("  ATRAP_CHK  016572  (called from IDLE 024670) AFLAG bit-5 (BM05) async-trap scan");
            TestContext.Out.WriteLine("  TRAP_OCBA  016550  AFLAG bit 5 dispatch target from SCAN_ACCP (OCB async)");
            TestContext.Out.WriteLine("  TRAP_OMESS 016412  AFLAG bit 12 (OCB kick/message pending) handler; OCB_DECODE 016417");
            TestContext.Out.WriteLine("  TRAP_ATRP1 016614  async-trap-word processing (reads trap word over AOB)");
            TestContext.Out.WriteLine("  TRAP_NDF   012567  fault scan: AFLAG bits 7/8 (data/instr fault) - MMS, not ACCP");
            TestContext.Out.WriteLine("");

            // ---------------------------------------------------------------------------------
            //  IDLE-loop poll target: once parked, force X5ACT NONZERO so the loop SPINS (does
            //  not walk into the empty chain), then record which cell the poll reads. This pins
            //  "polling X5ACT at Y". Ext-block base = Srf[0x40F]; X5ACT = ext+0x0A (halfword 5,
            //  MailboxIdleTests layout).
            // ---------------------------------------------------------------------------------
            if (reachedIdle)
            {
                // MEASURE the IDLE poll target directly. A first pass (all-zero memory) showed the
                // IDLE loop's first guest read is at ext_base + 0x1E, r2 (NOT the ext+0x0A that
                // MailboxIdleTests seeds - that offset is used on the work-available walk, not the
                // poll). Seed ext+0x1E NONZERO here so the loop treats it as "no work" and SPINS,
                // proving which cell is the poll. Ext block at 0x1000 (Srf[0x40F]).
                const uint extBase = 0x1000;
                const uint pollOff = 0x1E; // measured poll halfword offset within the ext block
                cpu.Regs.Srf[0x40F] = extBase;      // #CPUDF ext base
                cpu.Regs.Srf[0x402] = 0x3000;       // FIFOB ring base
                cpu.Regs.Srf[0x401] = 8;            // X5MXF capacity
                cpu.Regs.Srf[0x406] = 0;            // SYSPAR word 1
                backing.Write(extBase + 0, 4, 0xFFFFFFFF); // X5BEX chain empty
                backing.Write(extBase + pollOff, 2, 1);    // measured poll cell != 0 -> spin
                int spinTicks = 200;
                mem.CaptureReads = true;
                mem.Reads.Clear();
                for (int t = 0; t < spinTicks; t++)
                {
                    cpu.Tick();
                }
                mem.CaptureReads = false;

                TestContext.Out.WriteLine("---- IDLE-loop poll targets (guest cells the idle loop reads each pass) ----");
                TestContext.Out.WriteLine("  NOTE: the idle loop is a multi-cell SCAN, not a single-cell spin. It also polls");
                TestContext.Out.WriteLine("  the ACCP AFLAG (ATRAP_CHK 016572 from IDLE 024670, SCAN_ACCP 016554 from IDLE_0");
                TestContext.Out.WriteLine("  024702) with no memory access. With this empty mailbox it eventually walks the");
                TestContext.Out.WriteLine("  (empty) X500DF header and traps at CS 0o104 - a full spin needs the real header/");
                TestContext.Out.WriteLine("  X5SEM protocol (see MailboxIdleTests). The reads below are the cells it touches:");
                TestContext.Out.WriteLine($"  ext-block base Srf[0x40F] = 0x{extBase:X8}; ext+0x1E = 0x{extBase + pollOff:X8}; X5ACT ext+0x0A = 0x{extBase + 0x0A:X8}; X500DF header = 0x2000");
                // De-duplicate consecutive identical reads for readability.
                string last = "";
                for (int i = 0; i < mem.Reads.Count; i++)
                {
                    if (mem.Reads[i] != last)
                    {
                        TestContext.Out.WriteLine("  " + mem.Reads[i]);
                        last = mem.Reads[i];
                    }
                }
                TestContext.Out.WriteLine($"  (total {mem.Reads.Count} reads across {spinTicks} spin ticks; final Mpc={ToOct(cpu.State.Mpc)} octal)");
            }
            TestContext.Out.WriteLine("==================================================================");

            Assert.That(reachedIdle, Is.True,
                $"probe requires reaching IDLE; ended at CS {ToOct(cpu.State.Mpc)} ({end})");
        }

        private static string ToOct(int v) => Convert.ToString(v, 8);

        /// <summary>Annotates SRF cells of interest (comm block + known INIT constants).</summary>
        private static string SrfNote(int i)
        {
            switch (i)
            {
                case 0x001: return "  <- INIT_REG math constant (SRF1)";
                case 0x002: return "  <- INIT_REG math constant (SRF2)";
                case 0x401: return "  <- X5MXF ring capacity cache (SRF 0o2001)";
                case 0x402: return "  <- FIFOB X5FIF ring base (SRF 0o2002)";
                case 0x406: return "  <- SYSPAR word 1 (SRF 0o2006)";
                case 0x40B: return "  <- SRF11 current-process (SRF 0o2013)";
                case 0x40F: return "  <- #CPUDF ext/header base (SRF 0o2017) = START_MESS";
                default:
                    if (i >= 0x400 && i <= 0x415) return "  <- mailbox comm block (SRF 0o2000-0o2025)";
                    return "";
            }
        }

        /// <summary>
        /// Recording memory decorator: logs every write as
        /// <c>CS &lt;mpc-octal&gt;: [byteaddr] w&lt;width&gt; := value</c>, and (when
        /// <see cref="CaptureReads"/> is on) every read the same way. Delegates to the inner
        /// backing store. No LINQ, no allocations on the read path when capture is off.
        /// </summary>
        /// <summary>
        /// Settles the TWO OPEN shared-memory writes left by the original cold-start probe.
        ///
        /// THE QUESTION. <c>CpuND500.ApplyND5000InitState</c> (the high-level INIT replica) says:
        /// "the two architectural shared-memory writes the INIT made (header+0x12 := 1,
        /// header+0x14 := 0x47) are [OPEN] - the isolated probe's empty-mailbox trap may have
        /// contaminated them, so they are NOT written here". That doubt is well founded: the
        /// original probe runs with an EMPTY X500DF header, so the microcode traps at CS 0o104 and
        /// whatever it writes afterwards may be the TRAP's behaviour, not INIT's.
        ///
        /// THE EXPERIMENT. Run the identical cold start TWICE - once with the empty header (the
        /// original condition) and once with a properly seeded comm block + header + message (the
        /// condition MailboxIdleTests uses, where the microcode reaches IDLE without trapping) -
        /// and compare whether those two writes still happen. If they appear in BOTH, they are
        /// genuine INIT behaviour and the replica must make them. If they appear ONLY in the empty
        /// case, they are the trap's artifact and leaving them out of the replica is correct.
        ///
        /// This test asserts nothing about WHICH answer is right - it prints the verdict. Deciding
        /// in advance which outcome to assert would be assuming the thing being measured.
        /// </summary>
        [Test]
        public void Probe_ColdStart_WithAndWithoutRealHeader_SettlesTheTwoOpenWrites()
        {
            const uint ExtBlock = 0x1000;
            const uint HeaderBase = 0x2000;   // X500DF - baked into START_MESS (CS 000026)
            const uint Message = 0x2800;
            const uint RingBase = 0x3000;

            // Runs a cold start to IDLE and returns every guest-memory write, in issue order.
            List<string> RunColdStart(bool seedHeader, out bool reachedIdle, out int ticks)
            {
                CpuND5000UC cpu = new CpuND5000UC();
                cpu.Cs.LoadImage(Path.Combine(
                    TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
                ArrayMicroMemory backing = new ArrayMicroMemory(256 * 1024);
                RecordingMicroMemory mem = new RecordingMicroMemory(backing, cpu);
                cpu.Memory = mem;

                StubAccpController stub = new StubAccpController(cpu.Regs.Access);
                for (int i = 0; i < 8; i++)
                {
                    stub.EnqueueAobReply(0, trap: false);
                }

                if (seedHeader)
                {
                    // Exactly the MailboxIdleTests geography: comm block, extension block with work
                    // pending (X5ACT = 0), the X500DF header, and one 3RMICV message.
                    cpu.Regs.Srf[0x40F] = ExtBlock;
                    cpu.Regs.Srf[0x402] = RingBase;
                    cpu.Regs.Srf[0x401] = 8;
                    cpu.Regs.Srf[0x406] = 0;
                    backing.Write(ExtBlock + 0, 4, Message);
                    backing.Write(ExtBlock + 0x0A, 2, 0);
                    backing.Write(HeaderBase + 0, 4, 0);
                    backing.Write(HeaderBase + 6, 2, 0);
                    backing.Write(HeaderBase + 8, 2, 0);
                    backing.Write(HeaderBase + 10, 2, 8);
                    backing.Write(Message + 0, 4, 0xFFFFFFFF);
                    backing.Write(Message + 4, 2, 1);
                    backing.Write(Message + 12, 2, 1);
                    // The seeding itself must not pollute the measurement.
                    mem.Writes.Clear();
                }

                cpu.State.Mpc = 0;
                reachedIdle = false;
                ticks = 0;
                try
                {
                    for (int t = 0; t < 200000; t++)
                    {
                        cpu.Tick();
                        ticks++;
                        if (cpu.State.Mpc == IdleAddress)
                        {
                            reachedIdle = true;
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine($"  (seedHeader={seedHeader}) run threw: {ex.GetType().Name}: {ex.Message}");
                }
                return mem.Writes;
            }

            List<string> empty = RunColdStart(false, out bool idleEmpty, out int ticksEmpty);
            List<string> seeded = RunColdStart(true, out bool idleSeeded, out int ticksSeeded);

            TestContext.Out.WriteLine($"EMPTY header : reachedIdle={idleEmpty} ticks={ticksEmpty} writes={empty.Count}");
            TestContext.Out.WriteLine($"SEEDED header: reachedIdle={idleSeeded} ticks={ticksSeeded} writes={seeded.Count}");

            // The two contested cells, as they appear in the recorder's format.
            string cell12 = $"[{HeaderBase + 0x12:X8}]";
            string cell14 = $"[{HeaderBase + 0x14:X8}]";

            // Counts how many recorded writes touch one cell, and prints them.
            int Report(List<string> writes, string cell, string label)
            {
                int n = 0;
                for (int i = 0; i < writes.Count; i++)
                {
                    if (writes[i].Contains(cell))
                    {
                        TestContext.Out.WriteLine($"    {label}: {writes[i]}");
                        n++;
                    }
                }
                return n;
            }

            TestContext.Out.WriteLine($"---- writes to header+0x12 ({cell12}) ----");
            int e12 = Report(empty, cell12, "EMPTY ");
            int s12 = Report(seeded, cell12, "SEEDED");
            TestContext.Out.WriteLine($"---- writes to header+0x14 ({cell14}) ----");
            int e14 = Report(empty, cell14, "EMPTY ");
            int s14 = Report(seeded, cell14, "SEEDED");

            TestContext.Out.WriteLine($"COUNTS: +0x12 empty={e12} seeded={s12} | +0x14 empty={e14} seeded={s14}");
            TestContext.Out.WriteLine(
                (s12 > 0 || s14 > 0)
                    ? "VERDICT: the write(s) STILL happen with a real header -> genuine INIT behaviour, "
                      + "so ApplyND5000InitState SHOULD replicate them."
                    : (e12 > 0 || e14 > 0)
                        ? "VERDICT: the write(s) happen ONLY with an empty header -> they are the "
                          + "empty-mailbox trap's artifact, and leaving them out of ApplyND5000InitState is CORRECT."
                        : "VERDICT: NEITHER run wrote those cells - the [OPEN] note's premise does not "
                          + "reproduce here; do not act on it without re-deriving where it came from.");

            // The only thing worth asserting is that the measurement is meaningful at all: if the
            // empty run never even reached the state that produced the original observation, this
            // comparison proves nothing and must not be read as a verdict.
            Assert.That(empty.Count + seeded.Count, Is.GreaterThan(0),
                "neither cold start wrote guest memory at all - the probe measured nothing");
        }

        /// <summary>
        /// Records EVERY guest address a MSG_START (MICFU 0o23) reads, grouped into ranges, so the
        /// structures the context load actually consults are measured rather than assumed.
        ///
        /// WHY: the context load was long described as reading "the PCB". It does not - it reads the
        /// CONTEXT BLOCK at SRF17*256 + 0x800 (0x800 == 4000B). The PCB/DIT is a SEPARATE, CED-indexed
        /// table whose +0x00 is the program-capability array pcb_pc[32] and whose +0x40 is pcb_dc[32]
        /// (MmsUnit.cs:165-209; NDIX kernel\MASTER\machine\pcb.h, whose own header reads "Process
        /// Control Block (DIT) for ND-500"). Two 256-byte structures, one name. This probe shows which
        /// address regions are genuinely touched, so nobody has to take either label on trust.
        ///
        /// Prints ranges, asserts nothing about them: what MSG_START "should" read is exactly the
        /// question, and asserting an answer would assume it.
        /// </summary>
        [Test]
        public void Probe_MsgStart_RecordsEveryGuestAddressRangeRead()
        {
            const uint ExtBlock = 0x1000;
            const uint HeaderBase = 0x2000;
            const uint Message = 0x2800;
            const uint RingBase = 0x3000;
            const uint ContextBlock = 0x900;   // SRF17(=X5CPU+1=1) * 256 + 0x800  (0x800 = 4000B)

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory backing = new ArrayMicroMemory(256 * 1024);
            RecordingMicroMemory mem = new RecordingMicroMemory(backing, cpu);
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);

            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            backing.Write(ExtBlock + 0, 4, Message);
            backing.Write(ExtBlock + 0x0A, 2, 0);
            backing.Write(HeaderBase + 0, 4, 0);
            backing.Write(HeaderBase + 6, 2, 0);
            backing.Write(HeaderBase + 8, 2, 0);
            backing.Write(HeaderBase + 10, 2, 8);
            backing.Write(Message + 0, 4, 0xFFFFFFFF);
            backing.Write(Message + 4, 2, 1);
            backing.Write(Message + 8, 2, 0);
            backing.Write(Message + 12, 2, 0x13);   // MICFU 0o23 START
            // A valid P so the run parks instead of fetching off the end of memory.
            backing.Write(ContextBlock + 0x00, 4, 0x8000);

            cpu.State.Mpc = IdleAddress;
            mem.CaptureReads = true;

            try
            {
                for (int t = 0; t < 40000 && cpu.State.Stopped == 0; t++)
                {
                    cpu.Tick();
                    if (backing.Read(Message + 4, 2) == 3)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"run ended: {ex.GetType().Name}: {ex.Message}");
            }

            // Collapse the recorded reads into contiguous-ish ranges (gap > 64 starts a new range).
            var addrs = new List<uint>();
            for (int i = 0; i < mem.Reads.Count; i++)
            {
                int lb = mem.Reads[i].IndexOf('[');
                int rb = mem.Reads[i].IndexOf(']');
                if (lb >= 0 && rb > lb
                    && uint.TryParse(mem.Reads[i].Substring(lb + 1, rb - lb - 1),
                        System.Globalization.NumberStyles.HexNumber, null, out uint a))
                {
                    addrs.Add(a);
                }
            }
            addrs.Sort();
            TestContext.Out.WriteLine($"---- MSG_START read {mem.Reads.Count} times, {addrs.Count} parsed ----");
            if (addrs.Count > 0)
            {
                uint lo = addrs[0], prev = addrs[0];
                int n = 1;
                for (int i = 1; i <= addrs.Count; i++)
                {
                    bool end = i == addrs.Count;
                    if (!end && addrs[i] - prev <= 64)
                    {
                        prev = addrs[i];
                        n++;
                        continue;
                    }
                    TestContext.Out.WriteLine($"  0x{lo:X6}..0x{prev:X6}  ({n} reads){DescribeRange(lo)}");
                    if (!end)
                    {
                        lo = addrs[i];
                        prev = addrs[i];
                        n = 1;
                    }
                }
            }
            // Which microcode ADDRESS issues each DIT read? The recorder tags every read with the
            // issuing CS, so this names the routine that computes the DIT base - which is the thing a
            // macrocode replay has to reproduce, and which is still [OPEN] in MmsUnit (PcbBase "not
            // yet pinned to real hardware").
            TestContext.Out.WriteLine("---- reads below 0x100 (the DIT fields), with the issuing microword ----");
            for (int i = 0; i < mem.Reads.Count; i++)
            {
                int lb = mem.Reads[i].IndexOf('[');
                int rb = mem.Reads[i].IndexOf(']');
                if (lb >= 0 && rb > lb
                    && uint.TryParse(mem.Reads[i].Substring(lb + 1, rb - lb - 1),
                        System.Globalization.NumberStyles.HexNumber, null, out uint a)
                    && a < 0x100)
                {
                    TestContext.Out.WriteLine($"  {mem.Reads[i]}");
                }
            }

            Assert.That(mem.Reads.Count, Is.GreaterThan(0), "MSG_START read no guest memory at all");
        }

        /// <summary>Names a known structure for an address, so the range dump is readable.</summary>
        private static string DescribeRange(uint addr)
        {
            // MEASURED 2026-08-24: MSG_START reads exactly 7 cells in 0x96..0xC8, which are the DIT
            // fields pcb_ote@0x96, pcb_cte@0xA6, pcb_ith@0xBB, pcb_tos@0xBC, pcb_ll@0xC0, pcb_hl@0xC4
            // and pcb_pia@0xC8 (MmsUnit.cs:180-200) - i.e. the TRAPSET3 set. They land at these raw
            // addresses because this harness leaves the PCB base at 0 and runs domain 0, so
            // "PcbBase + CED*256 + offset" collapses to the offset. So a MSG_START touches BOTH
            // structures: the DIT for trap-enables/limits/PIA, and the context block for registers.
            if (addr < 0x100) return "   <- PCB/DIT trap+limit+PIA fields (base 0, domain 0)";
            if (addr >= 0x900 && addr < 0xA00) return "   <- CONTEXT BLOCK (SRF17*256 + 0x800/4000B)";
            if (addr >= 0x1000 && addr < 0x1100) return "   <- extension block (X5BEX/X5ACT)";
            if (addr >= 0x2000 && addr < 0x2100) return "   <- X500DF global header";
            if (addr >= 0x2800 && addr < 0x2900) return "   <- the message";
            if (addr >= 0x3000 && addr < 0x3100) return "   <- X5FIF ring";
            return string.Empty;
        }

        private sealed class RecordingMicroMemory : IMicroMemory
        {
            private readonly ArrayMicroMemory _inner;
            private readonly CpuND5000UC _cpu;

            public readonly List<string> Writes = new List<string>();
            public readonly List<string> Reads = new List<string>();
            public bool CaptureReads;

            public RecordingMicroMemory(ArrayMicroMemory inner, CpuND5000UC cpu)
            {
                _inner = inner;
                _cpu = cpu;
            }

            public uint Read(uint byteAddress, int byteWidth)
            {
                uint v = _inner.Read(byteAddress, byteWidth);
                if (CaptureReads)
                {
                    Reads.Add(
                        $"CS {Convert.ToString(_cpu.State.Mpc, 8)}: [{byteAddress:X8}] r{byteWidth} => {v:X8}");
                }
                return v;
            }

            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                Writes.Add(
                    $"CS {Convert.ToString(_cpu.State.Mpc, 8)}: [{byteAddress:X8}] w{byteWidth} := {value:X8}");
                _inner.Write(byteAddress, byteWidth, value);
            }
        }
    }
}
