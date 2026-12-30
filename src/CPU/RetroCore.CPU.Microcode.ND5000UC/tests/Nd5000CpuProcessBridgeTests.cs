//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// END-TO-END proof of <see cref="Nd5000CpuProcessBridge"/>: a start-class MICFU posted to
    /// the REAL <see cref="Nd500MicrocodeServicer"/> starts the swapper on the microword CPU,
    /// and the swapper's own MON call comes back out through the bridge as a real MOCALL stop
    /// record in the activation message.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the test the carve was for. <see cref="MsgDispatchCarveTests"/> asserts that the
    /// dispatch table and the EA1 register contract are what we read out of MICRO-5800-B30;
    /// this fixture asserts that entering there actually WORKS - that real swapper code runs and
    /// stops where SINTRAN would service it. A carve that decodes correctly but starts the
    /// process in the wrong place would pass the former and fail here.
    /// </para>
    /// <para><b>What is real and what is a harness</b></para>
    /// Real: the B30 control store, the swapper PSEG/DSEG binaries, the mailbox message format,
    /// the servicer, and the bridge. Harness: the flat <see cref="ArrayMicroMemory"/> standing in
    /// for the 5MPM window, and the context block, which SINTRAN would have placed via RESIWR.
    /// </remarks>
    [TestFixture]
    public class Nd5000CpuProcessBridgeTests
    {
        private static readonly string PsegPath = System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdSwapper"), "SWAPPER-K01.PSEG");
        private static readonly string DsegPath = System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdSwapper"), "SWAPPER-K01.DSEG");

        // Mailbox geometry - the same addresses SwapperStartDiagnosticTests and
        // MailboxOracleRunner build at, so the servicer host's header/extension bases match.
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;
        private const uint ContextBlock = 0xA00;        // 0o4000 + (X5CPU=1 + 1) * 256
        private const uint SwapperBase = 0x08000000;    // segment 1 link base
        private const uint SwapperEntry = 0x08000004;   // first real instruction
        private const uint SwapperStackBottom = 0x08024254;

        private const uint PcbTableBase = 0x00;         // pcbtab base (harness: physical 0)
        private const ushort MicfuStart = 0x13;         // 23B 3START
        private const ushort MonSelfAnnounce = 0x00FF;  // MON 377B (N5SWAP)

        /// <summary>
        /// Builds the shared image: swapper binaries at the segment-1 base, mailbox structures,
        /// and the process context block.
        /// </summary>
        /// <returns>The populated memory.</returns>
        private static ArrayMicroMemory BuildImage()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory((int)(SwapperBase + 0x40000));
            byte[] pseg = File.ReadAllBytes(PsegPath);
            byte[] dseg = File.ReadAllBytes(DsegPath);
            // DSEG first, then PSEG over it - the same overlay order the diagnostic uses, because
            // both segments are linked at the one segment-1 base in this flat model.
            Array.Copy(dseg, 0, mem.Bytes, (int)SwapperBase, dseg.Length);
            Array.Copy(pseg, 0, mem.Bytes, (int)SwapperBase, pseg.Length);

            // Extension block: X5BEX -> the message, X5ACT = 0 (work available).
            mem.Write(ExtBlock + 0x00, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);

            // Global header: semaphore free, ring capacity 8.
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);

            // Activation message: end-of-chain LINK, WAITING, CPU 1, MICFU 23B.
            // LINK is the 32-bit word at message offset 0 (no N5MessageOffsets constant - the
            // table starts at N5STA); -1 = end of chain.
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + (uint)(N5MessageOffsets.N5STA * 2), 2, 1);
            mem.Write(Message + (uint)(N5MessageOffsets.X5CPU * 2), 2, 1);
            mem.Write(Message + (uint)(N5MessageOffsets.MICFU * 2), 2, MicfuStart);

            // Process context block: P = entry, B = the swapper's run-time stack bottom.
            mem.Write(ContextBlock + 0x00, 4, SwapperEntry);
            mem.Write(ContextBlock + 0x04, 4, 0);
            mem.Write(ContextBlock + 0x08, 4, SwapperStackBottom);
            mem.Write(ContextBlock + 0x0C, 4, 0);

            // Mark domain 0 privileged in the PCB table, as SINTRAN does. Without it the
            // swapper's first `dctsb` traps as a privileged-instruction violation before it
            // reaches any MON call - MEASURED: the run dies at P=0x08000164 in DUMMY (0o103).
            MmsUnit.SetDomainPia(mem, PcbTableBase, 0);
            return mem;
        }

        /// <summary>Boots a microword CPU on the image, without starting it.</summary>
        /// <param name="mem">The shared image.</param>
        /// <returns>The CPU.</returns>
        private static CpuND5000UC BuildCpu(ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);
            cpu.Regs.Srf[0x40F] = ExtBlock;   // #CPUDF
            cpu.Regs.Srf[0x402] = RingBase;   // FIFOB
            cpu.Regs.Srf[0x401] = 8;          // X5MXF
            cpu.Regs.Srf[0x406] = 0;          // SYSPAR word 1
            cpu.Regs.Srf[0x40E] = 0;          // CPU_AVAIL
            return cpu;
        }

        /// <summary>
        /// The whole path: servicer takes the start -> bridge enters the microcode dispatch ->
        /// swapper runs -> its MON call returns through the bridge as a MOCALL stop record.
        /// </summary>
        [Test]
        public void StartThenMonitorCall_RoundTripsThroughTheServicer()
            => RunMicrowordScenario();

        /// <summary>
        /// Runs the microword-lane scenario and returns the MON call it produced, so the
        /// parity test can compare it against the functional lane's.
        /// </summary>
        /// <returns>The first MON-call log line.</returns>
        private string RunMicrowordScenario()
        {
            if (!File.Exists(PsegPath) || !File.Exists(DsegPath))
            {
                Assert.Ignore($"Swapper binaries not present ({PsegPath}); test skipped.");
                return null;   // unreachable - Assert.Ignore throws
            }

            ArrayMicroMemory mem = BuildImage();
            CpuND5000UC cpu = BuildCpu(mem);
            MailboxOracleRunner.OracleServicerHost host = new MailboxOracleRunner.OracleServicerHost(mem);
            Nd500MicrocodeServicer servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            Nd5000CpuProcessBridge bridge = new Nd5000CpuProcessBridge(cpu, mem, servicer);

            // 1. Post the start. The servicer walks the chain, sees MICFU 23B and LEAVES it for the
            //    microcode (MicrocodeOwnsProcessActivations): the IDLE poll claims it and runs
            //    MSG_START itself, exactly as on the octobus ladder since rung 10.
            servicer.ProcessChain(((IServicerHost)host).ResolveMailboxLink(Message));

            Assert.That(servicer.ActivationsLeftToMicrocode, Is.EqualTo(1),
                "the walk must leave the 3START at N5STA=1 for the IDLE poll instead of claiming it");
            Assert.That(servicer.StartMessagesSeen, Is.EqualTo(1), "and still count it as seen");
            cpu.State.Mpc = (ushort)Nd5000CpuProcessBridge.IdleAddress;

            // 2. Run until the MICROCODE has answered the MON stop (N5STA := 3 at MSG_END0). The
            //    CPU never parks. The budget is generous; the assertion below is on WHAT happened.
            const int MaxTicks = 400_000;
            int ticks = 0;
            bool answered = NativeMonCycle.TickUntilStopAnswered(cpu, mem, Message, ref ticks, MaxTicks);
            Assert.That(answered, Is.True, "the swapper's first MON stop must be answered by the microcode within the budget");

            TestContext.Out.WriteLine($"ran {ticks} microword ticks; P=0x{cpu.Regs.P:X8} "
                + $"Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)} stopped={cpu.State.Stopped}");
            for (int i = 0; i < bridge.MonCallLog.Count; i++)
            {
                TestContext.Out.WriteLine("  " + bridge.MonCallLog[i]);
            }

            Assert.That(bridge.Calls, Is.GreaterThan(0),
                "the swapper must have reached a MON call and it must have come out through the "
                + "bridge; zero here means the start entered the wrong place or the CPU never ran");

            // 3. The message must now hold a REAL MOCALL stop record, written by the servicer -
            //    not the two-word stub the diagnostic used to poke in.
            ushort stopr = (ushort)mem.Read(Message + (uint)(N5MessageOffsets.STOPR * 2), 2);
            ushort mcno = (ushort)mem.Read(Message + (uint)(N5MessageOffsets.MCNO * 2), 2);
            ushort n5sta = (ushort)mem.Read(Message + (uint)(N5MessageOffsets.N5STA * 2), 2);

            Assert.That(stopr, Is.EqualTo((ushort)1), "STOPR = 1 (MOCALL)");
            Assert.That(mcno, Is.EqualTo(MonSelfAnnounce),
                "MCNO must be the swapper's MON 377B self-announce");
            Assert.That(n5sta, Is.EqualTo((ushort)3), "N5STA = 3 (ANSWER) - the stop answered in place");
            return FirstMonCallLine(bridge.MonCallLog, "microword");
        }

        /// <summary>
        /// The restart half: a 3MONCO answer applied through the bridge writes back into process
        /// memory and delivers FUNCV/KFLIP to the CPU.
        /// </summary>
        /// <remarks>
        /// Driven directly against the bridge rather than through a second mailbox round trip:
        /// what is under test is the CPU-side application of the answer, and coupling it to the
        /// servicer's message walk would test that walk twice and this once.
        /// </remarks>
        [Test]
        public void MonitorCallRestart_AppliesWriteBackAndFlags()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x10000);
            CpuND5000UC cpu = BuildCpu(mem);
            MailboxOracleRunner.OracleServicerHost host = new MailboxOracleRunner.OracleServicerHost(mem);
            Nd500MicrocodeServicer servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            Nd5000CpuProcessBridge bridge = new Nd5000CpuProcessBridge(cpu, mem, servicer);

            // A parked CPU is the precondition; an unparked one must be refused.
            cpu.State.Stopped = 0;
            Assert.That(bridge.OnMonitorCallRestart(Message, 7, true,
                    new uint[] { 0x4000 }, new uint[] { 0xDEADBEEF }),
                Is.False, "a CPU that is not parked must not be silently resumed");
            Assert.That(mem.Read(0x4000, 4), Is.EqualTo(0u), "declined restart writes nothing");

            cpu.State.Stopped = 1;
            Assert.That(bridge.OnMonitorCallRestart(Message, 7, true,
                    new uint[] { 0x4000, 0, 0x4008 }, new uint[] { 0xDEADBEEF, 0x11111111, 0xCAFEBABE }),
                Is.True);

            Assert.That(mem.Read(0x4000, 4), Is.EqualTo(0xDEADBEEFu), "write-back slot 0");
            Assert.That(mem.Read(0x4004, 4), Is.EqualTo(0u),
                "address 0 means an unused slot - it must be skipped, not written to address 0");
            Assert.That(mem.Read(0x4008, 4), Is.EqualTo(0xCAFEBABEu), "write-back slot 2");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(7u), "FUNCV -> X1");
            Assert.That(cpu.Regs.K, Is.EqualTo(1), "KFLIP -> K");
            Assert.That(bridge.RestartPending, Is.True, "the harness is told the CPU may resume");
            Assert.That(bridge.Restarts, Is.EqualTo(1));
        }

        /// <summary>
        /// 26B 3WMONCO runs the write-back FIRST and the block copy SECOND, so on an overlapping
        /// address the COPY value survives - the microcode order at 015706/015707.
        /// </summary>
        [Test]
        public void WaitMonitorCallRestart_CopyWinsOnOverlap()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(0x10000);
            CpuND5000UC cpu = BuildCpu(mem);
            MailboxOracleRunner.OracleServicerHost host = new MailboxOracleRunner.OracleServicerHost(mem);
            Nd500MicrocodeServicer servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            Nd5000CpuProcessBridge bridge = new Nd5000CpuProcessBridge(cpu, mem, servicer);

            cpu.State.Stopped = 1;
            Assert.That(bridge.OnWaitMonitorCallRestart(Message, 0, false,
                    new uint[] { 0x4000 }, new uint[] { 0xDEADBEEF },
                    0x4000, new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }),
                Is.True);

            Assert.That(mem.Read(0x4000, 4), Is.EqualTo(0xAABBCCDDu),
                "the copy runs after the write-back, so it wins on overlap");
            Assert.That(cpu.Regs.K, Is.EqualTo(0), "KFLIP false -> K clear");
        }
    
        /// <summary>
        /// THE SAME SCENARIO ON THE FUNCTIONAL CPU: a SAMSON 23B start posted to the real
        /// servicer runs the real swapper on <c>CpuND500</c>, and its MON call comes back
        /// through <see cref="Nd500CpuProcessBridge"/> as a MOCALL stop record.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The functional-lane twin of
        /// <see cref="StartThenMonitorCall_RoundTripsThroughTheServicer"/>. Both drive the same
        /// swapper binary, the same message layout and the same servicer; only the CPU differs.
        /// Keeping them in one file is the point - the two engines are supposed to agree on this
        /// path, so a divergence should be one screen apart, not one project apart.
        /// </para>
        /// <para><b>Why the memory is wired through the CPU</b></para>
        /// The microword lane shares one flat <see cref="ArrayMicroMemory"/> between CPU and
        /// servicer. Here the CPU owns its store, so the servicer host reads and writes THROUGH
        /// the CPU's own byte accessors (MMU off, so VA = PA). That keeps one source of truth:
        /// an address the swapper writes is the address the servicer reads.
        /// </para>
        /// </remarks>
        [Test]
        public void StartThenMonitorCall_FunctionalCpu_RoundTripsThroughTheServicer()
            => RunFunctionalScenario();

        /// <summary>
        /// Runs the functional-lane scenario and returns the MON call it produced.
        /// </summary>
        /// <returns>The first MON-call log line.</returns>
        private string RunFunctionalScenario()
        {
            if (!File.Exists(PsegPath) || !File.Exists(DsegPath))
            {
                Assert.Ignore($"Swapper binaries not present ({PsegPath}); test skipped.");
                return null;   // unreachable - Assert.Ignore throws
            }

            GenericMachineMemory backing = new GenericMachineMemory(SwapperBase + 0x40000);
            // SystemBusAdapter is deprecated in favour of MachineBuilder, but every existing
            // CpuND500 fixture (Nd500CpuR1Tests, Nd500CpuM1BridgeTests, Nd500CpuM2RestartTests)
            // still builds this way. Matching them keeps this test comparable to its siblings;
            // migrating the ND-500 fixtures to MachineBuilder is a separate job.
#pragma warning disable CS0618
            CpuND500 cpu = new CpuND500(new RetroCore.CPU.ND500.Registers(),
                new SystemBusAdapter(backing));
#pragma warning restore CS0618

            // Load the swapper: DSEG first, PSEG over it - the same I/D-alias overlay the
            // microword lane uses, because both segments are linked at the one segment-1 base.
            byte[] dseg = File.ReadAllBytes(DsegPath);
            byte[] pseg = File.ReadAllBytes(PsegPath);
            for (int i = 0; i < dseg.Length; i++)
            {
                cpu.WriteVirtualMemory(SwapperBase + (uint)i, dseg[i]);
            }
            for (int i = 0; i < pseg.Length; i++)
            {
                cpu.WriteVirtualMemory(SwapperBase + (uint)i, pseg[i]);
            }

            CpuBackedServicerHost host = new CpuBackedServicerHost(cpu);
            Nd500MicrocodeServicer servicer = new Nd500MicrocodeServicer(host, Nd500Generation.ND5000);
            Nd500CpuProcessBridge bridge = new Nd500CpuProcessBridge(cpu, servicer);

            // MMS tables. StartProcessFromContextBlock turns translation ON unconditionally
            // (commit 6b0328da8: the MMS baby card always translates, there is no enable step),
            // so the harness must stand in for SINTRAN here too and give the process real
            // tables - without them the FIRST fetch of 0x08000004 protect-faults (TRAPN=44B,
            // capability ZERO) and the run never reaches an instruction. Identity-map the two
            // segments this scenario touches, so virtual and physical agree the same way the
            // microword lane's flat ArrayMicroMemory does:
            //   segment 1 (0x08000000..+0x40000): swapper code + data + stack, 128 pages;
            //   segment 0 (0x00000800..0x4000):  mailbox structures the swapper may address
            //                                    (page 0 stays unmapped - a PTE of 0 is invalid,
            //                                    and no VALID mapping of physical page 0 exists).
            // Shape: guest PST at PstBase (cpu.PSTP points at it; regs.PS stays 0 so the
            // capability comes from the SetProgramCapability/SetDataCapability shadow - the
            // emulator path for a harness with no process segment), PS_ASI single-index page
            // tables in physical memory, read by the walk via ReadPhysical32.
            const uint PstBase = 0x5000;        // guest PST: psn*4
            const uint Seg1PageTable = 0x6000;  // 512 entries x 4 = one 2KB page, exactly
            const uint Seg0PageTable = 0x6800;
            const int Seg1Psn = 2;              // 0 stays "invalid", 1 left free
            const int Seg0Psn = 3;
            cpu.PSTP = PstBase;
            host.WriteWord32(PstBase + Seg1Psn * 4,
                ((uint)CpuND500.PS_ASI << 30) | (Seg1PageTable >> 11));
            host.WriteWord32(PstBase + Seg0Psn * 4,
                ((uint)CpuND500.PS_ASI << 30) | (Seg0PageTable >> 11));
            for (uint i = 0; i < 128; i++)      // seg 1: pfn = (0x08000000 >> 11) + i, writable
            {
                host.WriteWord32(Seg1PageTable + i * 4, (SwapperBase >> 11) + i);
            }
            for (uint i = 1; i < 8; i++)        // seg 0: pages 1..7 identity (0x800..0x3FFF)
            {
                host.WriteWord32(Seg0PageTable + i * 4, i);
            }
            cpu.SetProgramCapability(0, 1, Seg1Psn);                     // fetch
            cpu.SetDataCapability(0, 1, (ushort)(0x8000 | Seg1Psn));    // data + write (stack)
            cpu.SetDataCapability(0, 0, (ushort)(0x8000 | Seg0Psn));    // mailbox window

            // Mailbox + context block, byte-identical to the microword lane's.
            host.WriteWord32(ExtBlock + 0x00, Message);
            host.WriteNd100Word(ExtBlock + 0x0A, 0);
            host.WriteNd100Word(HeaderBase + 10, 8);
            host.WriteWord32(Message + 0, 0xFFFFFFFF);
            host.WriteNd100Word(Message + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            host.WriteNd100Word(Message + (uint)(N5MessageOffsets.X5CPU * 2), 1);
            host.WriteNd100Word(Message + (uint)(N5MessageOffsets.MICFU * 2), MicfuStart);
            host.WriteWord32(ContextBlock + 0x00, SwapperEntry);
            host.WriteWord32(ContextBlock + 0x08, SwapperStackBottom);

            servicer.ProcessChain(Message);

            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(Message),
                "the servicer must record the activation message");
            Assert.That(cpu.regs.PC, Is.EqualTo(SwapperEntry),
                "the SAMSON start must load P from the context block");

            // The swapper runs privileged, and its 39th instruction is a `dctsb`. The two lanes
            // express that same fact in different places: the microword CPU reads PIA out of the
            // PCB table (MmsUnit.SetDomainPia, seeded in BuildImage), the functional CPU reads
            // regs.ST.PIA - which StartProcessFromContextBlock does not load, because the block
            // carries no status word. Set it here for the same reason the other lane seeds the
            // table: SINTRAN establishes it, and this harness stands in for SINTRAN.
            // Without it the run stops after 38 instructions at P=0x08000164, trap 41B.
            cpu.regs.ST.PIA = true;

            int steps = cpu.RunUntilStop(200_000);
            TestContext.Out.WriteLine($"functional CPU ran {steps} instructions; P=0x{cpu.regs.PC:X8} "
                + $"stopMode={cpu.regs.stopMode} TRAPN=0x{host.ReadNd100Word(Message + (uint)(N5MessageOffsets.TRAPN * 2)):X4}");
            for (int i = 0; i < bridge.MonCallLog.Count; i++)
            {
                TestContext.Out.WriteLine("  " + bridge.MonCallLog[i]);
            }

            Assert.That(bridge.MonCallLog.Count, Is.GreaterThan(0),
                "the swapper must have reached a MON call and it must have come out through the bridge");

            ushort stopr = host.ReadNd100Word(Message + (uint)(N5MessageOffsets.STOPR * 2));
            ushort mcno = host.ReadNd100Word(Message + (uint)(N5MessageOffsets.MCNO * 2));
            ushort n5sta = (ushort)(host.ReadNd100Word(Message + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

            Assert.That(stopr, Is.EqualTo((ushort)1), "STOPR = 1 (MOCALL)");
            Assert.That(mcno, Is.EqualTo(MonSelfAnnounce),
                "MCNO must be the swapper's MON 377B self-announce");
            Assert.That(n5sta, Is.EqualTo((ushort)3), "N5STA = 3 (ANSWER) - answered in place");
            return FirstMonCallLine(bridge.MonCallLog, "functional");
        }

        /// <summary>
        /// Picks the line that actually describes a MON call out of a bridge's log.
        /// </summary>
        /// <param name="log">
        /// The bridge's MON-call log.
        /// </param>
        /// <param name="lane">
        /// Lane name, for the failure message.
        /// </param>
        /// <returns>
        /// The first line matching <c>MON &lt;n&gt;B</c>.
        /// </returns>
        /// <remarks>
        /// Both lanes used to return <c>MonCallLog[0]</c>, which is not "the MON call" but "the
        /// first thing anything logged". The FUNCTIONAL bridge writes notes during the START path,
        /// before any monitor call happens - and when
        /// <c>LoadDomainStateFromProcessSegment()</c> fails it writes
        /// <c>"DOMAIN STATE NOT LOADED - PS=0 ..."</c> as that first line. The microword bridge
        /// writes no such note, so ITS line [0] was the real call. The test then compared a start
        /// diagnostic against a MON call and reported a divergence between the two engines, which
        /// is exactly what its own assertion message promised it was not doing.
        /// <para>
        /// Selecting on the MON shape makes the comparison independent of how many notes either
        /// lane chooses to log, which is the same principle the assertion already applies to the
        /// text AROUND the fields.
        /// </para>
        /// </remarks>
        private static string FirstMonCallLine(
            System.Collections.Generic.List<string> log, string lane)
        {
            for (int i = 0; i < log.Count; i++)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(log[i], @"\bMON \d+B\b"))
                {
                    return log[i];
                }
            }

            Assert.Fail($"the {lane} lane logged {log.Count} line(s) but none of them describes a "
                + "MON call - the swapper never reached one on this lane");
            return string.Empty;   // unreachable - Assert.Fail throws
        }

        /// <summary>
        /// THE POINT OF HAVING BOTH: the two engines must produce the SAME MON call from the
        /// same swapper binary - same MON number, same argument count, same resume address, same
        /// argument addresses and values.
        /// </summary>
        /// <remarks>
        /// The individual lane tests each assert that a MOCALL record was written. Neither can
        /// catch the failure that matters most here: both lanes working, but disagreeing. That
        /// is what this compares. The two runs share nothing but the swapper image and the
        /// message layout - separate CPUs, separate memories, separate servicer instances - so
        /// an equal result is a real agreement rather than a shared fixture.
        /// </remarks>
        [Test]
        public void BothEngines_ProduceTheSameMonitorCall()
        {
            if (!File.Exists(PsegPath) || !File.Exists(DsegPath))
            {
                Assert.Ignore($"Swapper binaries not present ({PsegPath}); test skipped.");
            }

            string microword = RunMicrowordScenario();
            string functional = RunFunctionalScenario();

            TestContext.Out.WriteLine("  microword : " + microword);
            TestContext.Out.WriteLine("  functional: " + functional);

            // COMPARE THE CALL, NOT THE DECORATION.
            //
            // This asserted whole-string equality and went red on 2026-08-31 with neither
            // engine changing. The two lanes AGREE on every field that describes the call:
            //     MON 377B argc=4 ret=0x08008255
            //     [0] @0x08012A28=0x00000001 | [1] @0x080240B0=0x00000000
            //     [2] @0x080240B4=0x00000000 | [3] @0x0802428C=0x00000000
            // The functional line simply carries much more DIAGNOSTIC text around them -
            // UCODE-ROLE, the first-sighting citation, SWMSG/SWPFU/SWPST, FIFO-SCAN,
            // DOORBELL, TABLE-A - because that lane runs through the servicer host where
            // those probes are wired. The microword lane has no such state, so its render is
            // bare. 146 characters against 664, and not one of the extra 518 is a property
            // of the MON call.
            //
            // The old failure message said a difference "is a real divergence between the two
            // engines, not a test artefact". It was EXACTLY a test artefact, and the message
            // argued against looking for one - which is the expensive part. Swallowing a
            // diagnostic string into an assertion also makes every future diagnostic an API
            // change, so compare the semantic fields and let either lane print what it likes.
            string microwordCall = SemanticCall(microword);
            string functionalCall = SemanticCall(functional);
            TestContext.Out.WriteLine("  semantic microword : " + microwordCall);
            TestContext.Out.WriteLine("  semantic functional: " + functionalCall);

            Assert.That(functionalCall, Is.EqualTo(microwordCall),
                "the microword CPU and the functional CPU must agree on the swapper's MON call - "
                + "MON number, argument count, resume address and every argument address and "
                + "value. Diagnostic text around those fields is deliberately NOT compared, so a "
                + "difference here really is a divergence between the two engines");
        }

        /// <summary>
        /// Reduces a bridge MON-call log line to just the fields that describe the CALL.
        /// </summary>
        /// <param name="logLine">
        /// A raw line from <c>Nd500CpuProcessBridge.MonCallLog</c>.
        /// </param>
        /// <returns>
        /// The MON header (<c>MON nnnB argc=n ret=0x...</c>) followed by every operand segment
        /// (<c>[k] @0x...=0x...</c>), in order, separated by <c>" | "</c>.
        /// </returns>
        /// <remarks>
        /// Everything else on the line is diagnostics that one lane emits and the other cannot,
        /// and comparing it makes the test fail for reasons unrelated to its subject. The head
        /// is taken up to the first separator and the operands are matched by SHAPE rather than
        /// position, so a new probe inserted anywhere in the line changes nothing here.
        /// </remarks>
        private static string SemanticCall(string logLine)
        {
            if (string.IsNullOrEmpty(logLine))
            {
                return string.Empty;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();

            // THE HEAD IS THREE NAMED FIELDS, NOT "everything before the first bar".
            //
            // Taking the whole head dragged in the MON call's NAME, which only one lane renders:
            // the microword bridge writes "MON 377B PAGEIN argc=4 ret=..." and the functional one
            // writes "MON 377B argc=4 ret=...". Identical calls, and the test reported an engine
            // divergence over the word PAGEIN - which is a rendering of the MON NUMBER that is
            // already being compared, so it carries no information of its own. That is precisely
            // the decoration this comparison promises to ignore.
            System.Text.RegularExpressions.Match head =
                System.Text.RegularExpressions.Regex.Match(
                    logLine, @"MON (\d+)B\b.*?argc=(\d+)\s+ret=(0x[0-9A-Fa-f]+)");
            sb.Append(head.Success
                ? $"MON {head.Groups[1].Value}B argc={head.Groups[2].Value} ret={head.Groups[3].Value}"
                : logLine.Trim());

            // Operands are the only other thing that describes the call. Matched on their own
            // shape "[k] @0xADDR=0xVALUE" so their position in the line does not matter.
            System.Text.RegularExpressions.MatchCollection operands =
                System.Text.RegularExpressions.Regex.Matches(
                    logLine, @"\[\d+\] @0x[0-9A-Fa-f]+=0x[0-9A-Fa-f]+");
            for (int i = 0; i < operands.Count; i++)
            {
                sb.Append(" | ").Append(operands[i].Value);
            }

            return sb.ToString();
        }

        /// <summary>
        /// Servicer host backed by a <see cref="CpuND500"/>'s own memory, so the mailbox the
        /// servicer walks and the memory the process runs in are one store.
        /// </summary>
        private sealed class CpuBackedServicerHost : IServicerHost
        {
            private readonly CpuND500 _cpu;

            /// <summary>Creates the host.</summary>
            /// <param name="cpu">The CPU whose memory backs the mailbox.</param>
            public CpuBackedServicerHost(CpuND500 cpu) => _cpu = cpu;

            /// <inheritdoc />
            /// <remarks>
            /// PHYSICAL accesses, deliberately. The mailbox is ND-100-side structure - the real
            /// servicer reads it out of physical/MPM memory, not through the ND-500 process's
            /// address map. Virtual accessors also stopped being usable here when translation
            /// became unconditional at process start (commit 6b0328da8): a virtual read of the
            /// message after the start would translate through the process's segment-0
            /// capability and trap instead of reading the mailbox.
            /// </remarks>
            public ushort ReadNd100Word(uint byteAddress)
                => (ushort)((_cpu.ReadPhysicalByteForMonitor(byteAddress) << 8)
                    | _cpu.ReadPhysicalByteForMonitor(byteAddress + 1));

            /// <inheritdoc />
            public void WriteNd100Word(uint byteAddress, ushort value)
            {
                _cpu.WritePhysicalByteForMonitor(byteAddress, (byte)(value >> 8));
                _cpu.WritePhysicalByteForMonitor(byteAddress + 1, (byte)(value & 0xFF));
            }

            /// <summary>Writes a 32-bit big-endian value as two words.</summary>
            /// <param name="byteAddress">Destination byte address.</param>
            /// <param name="value">The value.</param>
            public void WriteWord32(uint byteAddress, uint value)
            {
                WriteNd100Word(byteAddress, (ushort)(value >> 16));
                WriteNd100Word(byteAddress + 2, (ushort)(value & 0xFFFF));
            }

            /// <inheritdoc />
            public uint Nd500AddressBase => 0;

            /// <inheritdoc />
            public uint ResolveMailboxLink(uint linkValue) => linkValue & 0xFFFFFF;

            /// <inheritdoc />
            public uint ToMailboxLink(uint messageByteAddress) => messageByteAddress & 0xFFFFFF;

            /// <inheritdoc />
            public uint MailboxHeaderBase => HeaderBase;

            /// <inheritdoc />
            public uint CpuExtensionBlockBase => ExtBlock;

            /// <summary>Whether an answer has been written (no ND-100 thread in a unit test).</summary>
            public bool Answered { get; private set; }

            /// <inheritdoc />
            public void AnswerWritten(uint messageByteAddress) => Answered = true;

            /// <inheritdoc />
            public void ServicerLog(string message) => TestContext.Out.WriteLine($"[servicer] {message}");

            /// <inheritdoc />
            public bool TryTakeSemaphore(uint byteAddress)
            {
                if (ReadNd100Word(byteAddress) != 0)
                {
                    return false;
                }
                WriteNd100Word(byteAddress, 0xFFFF);
                return true;
            }

            /// <inheritdoc />
            public void ReleaseSemaphore(uint byteAddress) => WriteNd100Word(byteAddress, 0);
        }
    }
}
