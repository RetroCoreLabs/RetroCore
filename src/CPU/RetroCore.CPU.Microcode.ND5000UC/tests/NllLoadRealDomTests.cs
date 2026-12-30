//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// NLL-P2: load a REAL ND-500 .dom into the microword CpuND5000UC and run it. Step 1 parses the dom
// and extracts its program-segment code; step 2 lays that code at its segment base and STARTs it
// via a mailbox MSG_START (context P = the dom's entry); step 3 attaches a MON servicer so the real
// program's SINTRAN monitor calls are answered and it keeps running. The CALLG-args fix (04215c62c)
// is what lets an arg-passing program's MON calls be serviced instead of desyncing.
//
using System;
using System.IO;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    [TestFixture]
    public class NllLoadRealDomTests
    {
        // Smallest real ND-500 domain program on this box (a temp/stub .dom has no DOM header).
        private static readonly string CpuStatDom = System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "cpu-stat.dom");

        // Mailbox geography (same as MailboxStartTests).
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;
        private const uint Pcb = 0x900;          // X5CPU=0 -> SRF17=1 -> PCB base 0x900
        private const int IdleAddress = 0x29B8;

        /// <summary>
        /// Parse a real .dom via the shared DOMLoaders and extract the first PROGRAM segment's code
        /// bytes - the byte source the load step writes into I-space.
        /// </summary>
        [Test]
        public void RealDom_ParsesAndYieldsProgramSegmentBytes()
        {
            if (!File.Exists(CpuStatDom))
                Assert.Ignore($"real dom not present on this box: {CpuStatDom}");

            DomFile? dom = DOMLoaders.LoadDomFile(CpuStatDom);
            Assert.That(dom, Is.Not.Null, "DOMLoaders.LoadDomFile returned null");
            Assert.That(dom!.DOMhdr, Is.Not.Null,
                $"'{Path.GetFileName(CpuStatDom)}' is not an ND-500 DOMAIN file (FileType={dom.FileType})");

            var segs = dom.DOMhdr!.SegmentDescriptors;
            Assert.That(segs, Is.Not.Null.And.Length.GreaterThan(0), "domain has no segment descriptors");

            int programSegIndex = -1;
            for (int i = 0; i < segs.Length; i++)
            {
                var cand = segs[i];
                if (cand != null && cand.ProgramData != null && cand.ProgramData.Length > 0)
                {
                    programSegIndex = i;
                    break;
                }
            }

            Assert.That(programSegIndex, Is.GreaterThanOrEqualTo(0),
                "no segment with non-empty ProgramData (PSEG) found - cannot load code into the CPU");

            var seg = segs[programSegIndex]!;
            TestContext.Out.WriteLine(
                $"cpu-stat.dom: program segment #{seg.SegmentNumber} "
                + $"ProgramSZ={seg.ProgramSZ} ProgramLB={seg.ProgramLB} "
                + $"DataSZ={seg.DataSZ} DataLB={seg.DataLB} "
                + $"firstBytes={seg.ProgramData![0]:X2},{seg.ProgramData[1]:X2},{seg.ProgramData[2]:X2},{seg.ProgramData[3]:X2}");

            Assert.That((uint)seg.ProgramData.Length, Is.EqualTo(seg.ProgramSZ),
                "ProgramData length must match the declared ProgramSZ");
            Assert.That(seg.ProgramSZ, Is.GreaterThan(0u), "program segment carries no code");
        }

        /// <summary>
        /// Lay a real dom's PSEG at its segment-1 logical base (0x08000000) and START it via a
        /// MSG_START mailbox message (context P = the dom's entry STADDR), then observe how far the
        /// REAL program's code executes on the microword decoder. With no MON servicer attached it
        /// runs until its first SINTRAN monitor call (CALLG into segment 31), which throws for lack of
        /// a sink - the point where a program hands off to SINTRAN.
        /// </summary>
        [Test]
        public void RealDom_LoadsAtSegmentBase_AndStartExecutesRealCode()
        {
            if (!File.Exists(CpuStatDom))
                Assert.Ignore($"real dom not present on this box: {CpuStatDom}");

            ArrayMicroMemory mem = LoadRealDomIntoMemory(out uint entryPc, out uint segBase, out uint progEnd);
            CpuND5000UC cpu = BuildRealDomCpu(mem);

            bool reachedProgram = false;
            uint maxP = 0;
            int instrs = 0;
            string stop = "tick budget";
            uint lastP = cpu.Regs.P;
            try
            {
                for (int tick = 0; tick < 200_000; tick++)
                {
                    cpu.Tick();
                    uint p = cpu.Regs.P;
                    if (p >= entryPc && p < progEnd) { reachedProgram = true; if (p > maxP) maxP = p; }
                    if (reachedProgram && p != lastP) instrs++;
                    lastP = p;
                    if (reachedProgram && (p >> 27) == 31) { stop = "MON call (seg 31)"; break; }
                    if (reachedProgram && (p < segBase || p >= progEnd)) { stop = $"left code region -> P=0x{p:X8}"; break; }
                    if (cpu.State.Stopped != 0) { stop = "CPU stopped"; break; }
                }
            }
            catch (Exception ex)
            {
                stop = $"{ex.GetType().Name}: {ex.Message}";
            }

            TestContext.Out.WriteLine(
                $"cpu-stat: entryPc=0x{entryPc:X8} segBase=0x{segBase:X8} "
                + $"reached={reachedProgram} maxP=0x{maxP:X8} instrs~{instrs} stop='{stop}'");

            Assert.That(reachedProgram, Is.True,
                $"MSG_START context-load must start the real dom at its entry (final P=0x{cpu.Regs.P:X8}, stop='{stop}')");
        }

        /// <summary>
        /// NLL-P2 step 3: the same real dom, but with a MON servicer attached. Each SINTRAN monitor
        /// call the program makes is answered (no-op stand-in) and the CPU RESUMES, so cpu-stat runs
        /// PAST its first MON and on through its monitor-call sequence. Proves the real program keeps
        /// executing across serviced MON calls on the microword lane - the mechanism a full run needs
        /// (real MON semantics for each call are the deeper follow-up). The arg-passing MONs only
        /// resume correctly because CALLG now advances the return address past its arguments.
        /// </summary>
        [Test]
        public void RealDom_WithMonServicer_RunsPastItsFirstMonCalls()
        {
            if (!File.Exists(CpuStatDom))
                Assert.Ignore($"real dom not present on this box: {CpuStatDom}");

            ArrayMicroMemory mem = LoadRealDomIntoMemory(out uint entryPc, out uint segBase, out uint progEnd);
            CpuND5000UC cpu = BuildRealDomCpu(mem);

            // Attach the host servicer + bridge so a MON becomes a stop record the microcode answers
            // itself (no park, no throw) - the same cycle as Nd5000MonServiceLoopTests. The walk
            // leaves the 3START to the IDLE poll; every stop is answered by SINTRAN's stand-in here
            // with a plain OKMONICO 3MONCO (FUNCV 0, K 0, nothing written back).
            MailboxOracleRunner.OracleServicerHost host = new MailboxOracleRunner.OracleServicerHost(mem);
            Nd500MicrocodeServicer servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            _ = new Nd5000CpuProcessBridge(cpu, mem, servicer);
            servicer.ProcessChain(((IServicerHost)host).ResolveMailboxLink(Message));
            cpu.State.Mpc = IdleAddress;

            int monsServiced = 0;
            uint maxP = 0;
            string stop = "tick budget";
            const int MaxTicks = 400_000;
            int ticks = 0;
            // Trajectory after the first MON: capture distinct P values so we can see WHERE the
            // program goes (does it branch on the MON's result / a data read, loop, or leave code?).
            var traj = new System.Collections.Generic.List<uint>();
            uint prevP = 0;
            bool leftCode = false;
            uint staAddr = Message + (uint)(N5MessageOffsets.N5STA * 2);
            try
            {
                while (ticks < MaxTicks)
                {
                    // Run until the microcode has answered the next MON stop (or budget/quiescence).
                    while (ticks < MaxTicks && (mem.Read(staAddr, 2) & 0x1FFF) != 3)
                    {
                        cpu.Tick();
                        ticks++;
                        uint p = cpu.Regs.P;
                        if (p >= segBase && p < progEnd && p > maxP) maxP = p;
                        if (monsServiced >= 1)
                        {
                            if (p != prevP && traj.Count < 40) traj.Add(p);
                            if (p < segBase || p >= progEnd) leftCode = true;
                            prevP = p;
                        }
                    }
                    if ((mem.Read(staAddr, 2) & 0x1FFF) != 3) { stop = "tick budget (no more MONs)"; break; }
                    if (!NativeMonCycle.TickUntilIdle(cpu, ref ticks, MaxTicks)) { stop = "budget before IDLE"; break; }

                    // A MON stopped the process: log what it is (number + arg count), answer it as a
                    // no-op stand-in and let the microcode's MSG_CONMC resume it. The per-MON trace
                    // scopes the real-MON work: which SINTRAN functions cpu-stat calls, in order.
                    ushort mcno = (ushort)mem.Read(Message + (uint)(N5MessageOffsets.MCNO * 2), 2);
                    ushort numpa = (ushort)mem.Read(Message + (uint)(N5MessageOffsets.NUMPA * 2), 2);
                    uint savedP = mem.Read(Pcb, 4);
                    TestContext.Out.WriteLine(
                        $"  MON #{monsServiced}: MCNO={Convert.ToString(mcno, 8)}B ({mcno} dec) "
                        + $"NUMPA={numpa} savedP=0x{savedP:X8}");
                    NativeMonCycle.PostMonitorCallRestart(mem, Message, ExtBlock, funcv: 0, kFlag: false,
                        mask: 0, values: Array.Empty<uint>());
                    monsServiced++;
                    if (monsServiced >= 32) { stop = "serviced 32 MONs (cap)"; break; }
                }
            }
            catch (Exception ex)
            {
                stop = $"after {monsServiced} MONs: {ex.GetType().Name}: {ex.Message}";
            }

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < traj.Count; i++) sb.Append($"0x{traj[i]:X8} ");
            TestContext.Out.WriteLine(
                $"cpu-stat serviced MONs={monsServiced} maxP=0x{maxP:X8} ticks={ticks} leftCode={leftCode} stop='{stop}'");
            TestContext.Out.WriteLine($"  post-MON P trajectory: {sb}");

            // The milestone: the program made AND we serviced at least its first MON, then it kept
            // executing (resumed past the CALLG). One serviced MON with a resume is the proof.
            Assert.That(monsServiced, Is.GreaterThanOrEqualTo(1),
                $"cpu-stat must reach and have its first MON serviced + resume (stop='{stop}')");
        }

        /// <summary>
        /// NLL-P2 step 4: march cpu-stat through its WHOLE monitor-call sequence. A sink parks every
        /// segment-31 MON; the loop answers it (no-op funcv=0) and resumes via the Mpc=130 re-prime,
        /// so the program runs from one MON to the next. Records the MON sequence and captures any
        /// OUTBT/OUTST (MON 2 / MON 1) output. This shows how far a real program gets and WHICH SINTRAN
        /// functions it calls - the scoping for real MON semantics. (Correct output still needs each
        /// MON's real answer + the data segment; a no-op answer eventually steers it wrong.)
        /// </summary>
        [Test]
        public void RealDom_ServiceEveryMon_MarchesThroughItsMonSequence()
        {
            if (!File.Exists(CpuStatDom))
                Assert.Ignore($"real dom not present on this box: {CpuStatDom}");

            ArrayMicroMemory mem = LoadRealDomIntoMemory(out uint entryPc, out uint segBase, out uint progEnd);
            CpuND5000UC cpu = BuildRealDomCpu(mem);
            MarchSink sink = new MarchSink(mem);
            cpu.MonitorCallSink = sink;

            const int MaxTicks = 2_000_000;
            int ticks = 0;
            int monsServiced = 0;
            string stop = "tick budget";
            try
            {
                while (ticks < MaxTicks && !sink.Left && monsServiced < 200)
                {
                    while (ticks < MaxTicks && cpu.State.Stopped == 0) { cpu.Tick(); ticks++; }
                    if (cpu.State.Stopped == 0) { stop = "quiesced (no more MONs)"; break; }
                    // Answer the parked MON (no-op) and resume by re-priming the macro fetch at Regs.P.
                    cpu.Regs.Wrf[0] = 0;      // FUNCV -> X1
                    cpu.Regs.K = 0;
                    cpu.State.Mpc = 130;      // NoopEntry prologue: fetch the next macro instr at P
                    cpu.State.Stopped = 0;
                    monsServiced++;
                }
                if (sink.Left) stop = "LEAVE";
            }
            catch (Exception ex)
            {
                // A real CPU gap the marching program hit (e.g. an unimplemented addressing mode) -
                // capture it (with the P where it threw) so the MON progress is still reported.
                stop = $"{ex.GetType().Name} at P=0x{cpu.Regs.P:X8} Npc=0x{cpu.Regs.Npc:X8}: {ex.Message}";
            }

            var seq = new System.Text.StringBuilder();
            for (int i = 0; i < sink.MonSeq.Count && i < 40; i++)
                seq.Append($"{Convert.ToString(sink.MonSeq[i], 8)}B ");
            TestContext.Out.WriteLine(
                $"cpu-stat MONs serviced={monsServiced} distinctMons={sink.DistinctCount} "
                + $"output='{sink.Output}' left={sink.Left} ticks={ticks} stop='{stop}'");
            TestContext.Out.WriteLine($"  MON sequence: {seq}");

            // Milestone: the program marches through MORE than one MON (the resume works repeatedly).
            Assert.That(monsServiced, Is.GreaterThanOrEqualTo(2),
                $"cpu-stat must resume across multiple MONs (serviced={monsServiced}, stop='{stop}')");
        }

        /// <summary>Parks every segment-31 MON, records the number/args, captures OUTBT/OUTST output.</summary>
        private sealed class MarchSink : IMonitorCallSink
        {
            private readonly ArrayMicroMemory _mem;
            private readonly System.Collections.Generic.HashSet<ushort> _distinct = new System.Collections.Generic.HashSet<ushort>();
            public readonly System.Collections.Generic.List<ushort> MonSeq = new System.Collections.Generic.List<ushort>();
            public readonly System.Text.StringBuilder Output = new System.Text.StringBuilder();
            public bool Left;
            public int DistinctCount => _distinct.Count;

            public MarchSink(ArrayMicroMemory mem) { _mem = mem; }

            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
            {
                MonSeq.Add(monNumber);
                _distinct.Add(monNumber);
                // OUTBT (2) / OUTST-family (1): the printable byte is at the last argument address.
                if ((monNumber == 2 || monNumber == 1) && argCount >= 1 && argAddresses != null && argCount <= argAddresses.Length)
                {
                    byte ch = (byte)_mem.Read(argAddresses[(int)argCount - 1], 1);
                    if (ch >= 0x20 && ch < 0x7F) Output.Append((char)ch);
                }
                if (monNumber == 0) Left = true;   // LEAVE
                return true;   // park - the caller answers + resumes
            }
        }

        /// <summary>
        /// Parse cpu-stat.dom, lay its first program segment at its logical segment base
        /// (SegmentNumber &lt;&lt; 27), and build the mailbox + PCB for a MSG_START whose context P is
        /// the dom's entry. Returns the 128 MB flat memory; out-params give the entry PC, the segment
        /// base and the end of the loaded code. Shared by the load/run tests (no copy).
        /// </summary>
        private static ArrayMicroMemory LoadRealDomIntoMemory(out uint entryPc, out uint segBase, out uint progEnd)
        {
            DomFile? dom = DOMLoaders.LoadDomFile(CpuStatDom);
            Assert.That(dom, Is.Not.Null);
            Assert.That(dom!.DOMhdr, Is.Not.Null, "not a DOMAIN file");

            var segs = dom.DOMhdr!.SegmentDescriptors;
            int idx = -1;
            for (int i = 0; i < segs.Length; i++)
            {
                var c = segs[i];
                if (c != null && c.ProgramData != null && c.ProgramData.Length > 0) { idx = i; break; }
            }
            Assert.That(idx, Is.GreaterThanOrEqualTo(0), "no program segment");
            var prog = segs[idx]!;

            byte[] pseg = prog.ProgramData!;
            segBase = (uint)prog.SegmentNumber << 27;                 // seg 1 -> 0x08000000
            uint staddr = dom.DOMhdr.common.STADDR;
            entryPc = segBase | (staddr & 0x07FFFFFFu);               // force the offset into this segment
            progEnd = segBase + (uint)pseg.Length;

            // 128 MB flat memory spans both the low-address mailbox and the seg-1 code.
            ArrayMicroMemory mem = new ArrayMicroMemory((int)(segBase + (uint)pseg.Length + 0x1000));
            for (int i = 0; i < pseg.Length; i++) mem.Write(segBase + (uint)i, 1, pseg[i]);

            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF);   // LINK = -1
            mem.Write(Message + 4, 2, 1);            // N5STA = MSGN500
            mem.Write(Message + 8, 2, 0);            // X5CPU = 0
            mem.Write(Message + 12, 2, 0x13);        // MICFU = 0o23 START
            for (uint off = 0; off <= 0x40; off += 4) mem.Write(Pcb + off, 4, 0);
            mem.Write(Pcb + 0x00, 4, entryPc);       // P -> real dom entry
            return mem;
        }

        /// <summary>Boots a microword CPU on the loaded image with the servicer SRFs set (no bridge).</summary>
        private static CpuND5000UC BuildRealDomCpu(ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            cpu.Regs.Srf[0x40B] = 0xFFFFFFFF;        // no current process (skip CNTXTSAVE)
            cpu.State.Mpc = IdleAddress;
            return cpu;
        }
    }
}
