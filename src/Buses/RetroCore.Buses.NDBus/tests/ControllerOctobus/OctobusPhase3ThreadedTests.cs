//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusPhase3ThreadedTests.cs
// PURPOSE: Phase 3 item 4 — the swapper canary replayed with the REAL CPU run
//          thread (AttachRealCpu startRunThread:true). Both doorbell paths are
//          armed at once — the kick (N100KICK, the wake trigger) AND X5ACT:=0
//          (the idle-poll flag) — so DrainDoorbells runs the kick-walk and the
//          X5ACT-poll-walk in a single pass on the CPU thread. The test asserts
//          the process starts, runs to its MON stop, and the stop-answer GIVEINT
//          frame reaches the ND-100 receive FIFO EXACTLY ONCE (no double-drain /
//          double-process from the kick + park-hook paths racing).
//
// Threading model [V CpuND500.ProcessControl RunThreadBody]: the run thread
// parks (blocks) whenever a stop bit is set; a doorbell WakeRunThread() unblocks
// it, it calls OnRunThreadPark -> DrainDoorbells ON THE CPU THREAD (the servicer
// is single-threaded by contract), then executes. Cooperative StopRunThread in
// teardown (flag + wake + join) — an orderly managed-thread exit, per the run
// thread's own contract, not a process kill.
// ============================================================================

using System.Threading;
using RetroCore.CPU.ND500.Assembler;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;
using OctobusCommandCode = RetroCore.Buses.NDBus.NDBusOctobus.OctobusCommandCode;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    [TestFixture]
    public class OctobusPhase3ThreadedTests
    {
        private const ushort C = 0x8000, K = 0x0040, M = 0x0020, S = 0x0010;

        private static ushort Frame(ushort flags, byte station, byte info)
            => (ushort)(flags | ((station & 0x3F) << 8) | info);

        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x40000;
        private const uint HEADER = MPM_BASE;
        private const uint EXT1 = MPM_BASE + 256;
        private const uint RING = MPM_BASE + 0x800;
        private const uint CTX = MPM_BASE + 0xA00;
        private const uint MSG = MPM_BASE + 0x1000;
        private const uint DATA_OFFSET = 0x2000;
        private const uint CODE_OFFSET = 0x3000;
        private const uint CODE = MPM_BASE + CODE_OFFSET;
        private const ushort RING_SLOTS = 8;
        private const int CPU_NUMBER = 1;

        private const uint MON_SWAPPER_ALIVE = 0xFF;
        private const uint SEG31_MON377 = (31u << 27) | MON_SWAPPER_ALIVE;

        private RAM ram;
        private OctobusND5000Station station;
        private NDBusOctobus octobus;
        private CpuND500 cpu;
        private Nd500CpuProcessBridge bridge;

        [SetUp]
        public void Setup()
        {
            ram = new RAM(MPM_BASE, MPM_SIZE, "phase3-threaded-mpm");
            station = new OctobusND5000Station();
            octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.RegisterStation(station);
            station.AttachFabric(octobus.Fabric);
            station.AttachSharedMemory(ram, MPM_BASE, MPM_SIZE);
            station.ConfigureMailbox(HEADER, cpuNumber: CPU_NUMBER);
            station.Servicer.ContextBlockAreaBase = 0x800;   // the start of the register blocks, in SINTRAN's patched control store
            InitMailboxStructures();
            cpu = new CpuND500(new Registers(), new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 64 * 1024 - 1, "RAM").Build());
            station.EnableKicks();
            // Real run thread — starts PARKED (WAIT = IDLE), woken by the kick.
            bridge = station.AttachRealCpu(cpu, startRunThread: true);

            // The started process must be able to touch its own memory. Without a data
            // capability every such access is a protect violation whose trap answers - and
            // consumes - the activation message. See Nd500ProcessMemoryMapping.
            Nd500ProcessMemoryMapping.GrantLowDataSegment(cpu, ram, MPM_BASE);
        }

        [TearDown]
        public void TearDown()
        {
            bridge?.Detach();
            cpu.OnRunThreadPark = null;
            cpu.StopRunThread(); // cooperative join, per the run thread's contract
        }

        private void WriteWord(uint a, ushort v) { ram.Write(a, (byte)(v >> 8)); ram.Write(a + 1, (byte)(v & 0xFF)); }
        private ushort ReadWord(uint a) => (ushort)((ram.Read(a) << 8) | ram.Read(a + 1));
        private void WriteWord32(uint a, uint v) { WriteWord(a, (ushort)(v >> 16)); WriteWord(a + 2, (ushort)(v & 0xFFFF)); }
        private ushort MsgStatus() => (ushort)(ReadWord(MSG + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        private static byte[] Assemble(string s)
        {
            var r = ND500Assembler.AssembleSingleStatement(s);
            Assert.That(r.Success, Is.True, $"assembler rejected '{s}': {string.Join("; ", r.Errors)}");
            return r.Bytes;
        }

        private void InitMailboxStructures()
        {
            WriteWord(HEADER + 0 * 2, 0);
            WriteWord(HEADER + 3 * 2, 0);
            WriteWord(HEADER + 4 * 2, 0);
            WriteWord(HEADER + 5 * 2, RING_SLOTS);
            // X5FIF ring base = WINDOW-RELATIVE BYTE offset (same convention as X5BEX/LINK),
            // NOT a word address: SYS_DATAF @025636 caches header word6 into srf[0o2002] with
            // no shift and GIVEINT uses it directly as a byte address. The old "RING>>1" form
            // only worked by cancelling the servicer's removed <<1. [MICRO-5800-B30 025636]
            uint ringByteOffset = RING - MPM_BASE;
            WriteWord(HEADER + 6 * 2, (ushort)(ringByteOffset >> 16));
            WriteWord(HEADER + 7 * 2, (ushort)(ringByteOffset & 0xFFFF));
            WriteWord(EXT1 + 0, 0xFFFF); WriteWord(EXT1 + 2, 0xFFFF);
            WriteWord(EXT1 + 5 * 2, 0xFFFF); WriteWord(EXT1 + 6 * 2, 0xFFFF);
        }

        private void CaptureSysparOmd()
        {
            station.HandleFrame(Frame(C | M | S, 1, 3), 1);
            station.HandleFrame(Frame(0, 1, 1), 1);
            station.HandleFrame(Frame(0, 1, 8), 1);
            station.HandleFrame(Frame(0, 1, (byte)OctobusCommandCode.SystemParameter), 1);
            station.HandleFrame(Frame(0, 1, 0x01), 1);
            station.HandleFrame(Frame(0, 1, 0x08), 1);
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(C | M, 1, 3), 1);
        }

        /// <summary>Read every frame currently in the ND-100 RX FIFO, returning the count
        /// and the last frame word read (status bit 3 = RX data available).</summary>
        private int DrainCount(out ushort last)
        {
            int n = 0; last = 0;
            // The GIVEINT answer frame now reaches the card with bus/ACCP latency
            // (NDBusOctobus._inboundDelay). No ND100Machine clocks the card in this
            // bare harness, and the CPU run thread has PARKED after writing the
            // answer (so it is not enqueuing more frames) - release the queued
            // frame(s) by pumping the device clock, then drain the FIFO.
            for (int i = 0; i < 600 && (octobus.Read(2) & 0x0008) == 0; i++)
                octobus.Clock();
            for (int i = 0; i < 256 && (octobus.Read(2) & 0x0008) != 0; i++)
            {
                last = octobus.Read(0);
                n++;
            }
            return n;
        }

        [Test]
        public void ThreadedCanary_KickAndX5Act_StopAnswerGiveintArrivesExactlyOnce()
        {
            CaptureSysparOmd();
            // Fully drain the CMSYSPAR alive-ACK the station now sends (a multibyte
            // message released through the inbound-latency queue, so it trickles in over
            // several ticks - a single DrainCount would leave part of it behind).
            while (DrainCount(out _) > 0) { }

            byte[] callg = Assemble($"callg $0x{SEG31_MON377:X8}, $1, b.0");
            for (uint i = 0; i < callg.Length; i++) ram.Write(CODE + i, callg[i]);

            WriteWord32(CTX + 0x00, CODE_OFFSET); // P
            WriteWord32(CTX + 0x08, DATA_OFFSET); // B

            // 3START message linked into the ex-queue.
            WriteWord(MSG + 0, 0xFFFF); WriteWord(MSG + 2, 0xFFFF);
            WriteWord(MSG + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            WriteWord(MSG + (uint)(N5MessageOffsets.X5CPU * 2), CPU_NUMBER);
            WriteWord(MSG + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);

            // Arm BOTH doorbell paths: ITO500XQ + ITOFIFOQ + X5ACT:=0 (idle poll),
            // then the kick (the wake trigger). DrainDoorbells will run the
            // kick-walk AND the X5ACT-poll-walk in one pass on the CPU thread.
            uint w = MSG - MPM_BASE; // octobus X5BEX = window-relative byte offset [live-verified 2026-07-21]
            WriteWord(EXT1 + 0, (ushort)(w >> 16));
            WriteWord(EXT1 + 2, (ushort)(w & 0xFFFF));
            ushort fyl = ReadWord(HEADER + 4 * 2);
            uint slot = RING + (uint)(fyl * 4);
            WriteWord(slot, (ushort)(w >> 16));
            WriteWord(slot + 2, (ushort)(w & 0xFFFF));
            WriteWord(HEADER + 4 * 2, (ushort)((fyl + 1) % RING_SLOTS));
            WriteWord(EXT1 + 5 * 2, 0); // X5ACT := 0

            station.HandleFrame(Frame(C | K, 1, 1), sourceStation: 1); // kick 1 -> wake

            // Wait for the process to reach its MON stop (message answered).
            bool answered = false;
            for (int i = 0; i < 300 && !answered; i++)
            {
                Thread.Sleep(10);
                answered = MsgStatus() == (ushort)N5MessageStatus.Answer;
            }
            Assert.That(answered, Is.True, "threaded: kick woke the CPU, it started and ran to the MON stop");

            // Wait for the GIVEINT frame, then count how many frames arrived.
            int firstCount = 0; ushort last = 0;
            for (int i = 0; i < 100 && firstCount == 0; i++)
            {
                firstCount = DrainCount(out last);
                if (firstCount == 0) Thread.Sleep(10);
            }

            // Settle window: a double-drain / double-process would post a second frame.
            Thread.Sleep(100);
            int extraCount = DrainCount(out _);

            Assert.That(firstCount, Is.EqualTo(1),
                "the stop-answer GIVEINT frame arrives EXACTLY once (no kick + X5ACT double-process)");
            Assert.That(extraCount, Is.EqualTo(0), "no additional frame after the settle window");
            Assert.That(last & 0x8000, Is.EqualTo(0x8000), "C bit set on the GIVEINT frame");
            Assert.That(last & 0x00FF, Is.EqualTo(0x0001), "100401B payload — the answer doorbell");

            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                "CPU parked again at the MON stop");
        }
    }
}
