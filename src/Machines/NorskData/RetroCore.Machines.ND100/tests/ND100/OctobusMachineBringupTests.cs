//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusMachineBringupTests.cs
// PURPOSE: Phase 0 gate — prove the PRODUCTION machine wiring couples a real
//          ND-5000 (SAMSON) CPU onto the octobus and drives a full message
//          round-trip. Until now the coupling existed only in the Phase-3 tests,
//          which build the station/CPU/MPM by hand. Here everything comes from a
//          real ND100Machine + ND100Machine.AttachNd5000Cpu (the new machine-
//          level entry point), so this validates the ORCHESTRATION that is new:
//            * device add ND5000 -> octobus card
//            * AttachNd5000Cpu    -> CPU + shared 5MPM (Port A/B alias) + station
//                                    + doorbell + run thread, station 70B
//          The kick -> 3START -> MON stop -> GIVEINT servicer path itself is the
//          same code the Phase-3 suite already exercises exhaustively.
//
// This mirrors OctobusPhase3ThreadedTests' swapper-alive canary, but sourced
// from the machine attachment instead of hand-built objects. Lives in the
// integration test project (Emulated.Tests) alongside the TPE boot harness,
// because it needs Emulated.Machines (ND100Machine).
// ============================================================================

using System.Threading;
using RetroCore.CPU.ND500.Assembler;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using RetroCore.Machines.ND100;
using NUnit.Framework;
using OctobusCommandCode = RetroCore.Buses.NDBus.NDBusOctobus.OctobusCommandCode;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    [TestFixture]
    public class OctobusMachineBringupTests
    {
        // ── Octobus frame + mailbox layout (identical to OctobusPhase3ThreadedTests
        //    so the servicer sees the exact same shared-memory picture). The machine
        //    default MPM window is 0x00420000 (ND100Machine.ND5000_DEFAULT_MPM_START),
        //    so these window-relative offsets line up with what AttachNd5000Cpu sets. ──
        private const ushort C = 0x8000, K = 0x0040, M = 0x0020, S = 0x0010;

        private static ushort Frame(ushort flags, byte station, byte info)
            => (ushort)(flags | ((station & 0x3F) << 8) | info);

        private const uint MPM_BASE = 0x00420000;
        private const uint HEADER = MPM_BASE;
        private const uint EXT1 = MPM_BASE + 256;
        private const uint RING = MPM_BASE + 0x800;
        private const uint CTX = MPM_BASE + 0xA00;   // X5CPU=1 -> 0x800 + 0x100*(1+1)
        private const uint MSG = MPM_BASE + 0x1000;
        private const uint DATA_OFFSET = 0x2000;
        private const uint CODE_OFFSET = 0x3000;
        private const uint CODE = MPM_BASE + CODE_OFFSET;
        private const ushort RING_SLOTS = 8;
        private const int CPU_NUMBER = 1;

        private const uint MON_SWAPPER_ALIVE = 0xFF;
        private const uint SEG31_MON377 = (31u << 27) | MON_SWAPPER_ALIVE;

        // Expected octobus station for CPU 1 = 70B = 56 decimal.
        private const byte EXPECTED_STATION = OctobusND5000Station.DefaultStationNumber;

        private ND100Machine _machine = null!;
        private NDBusOctobus _octobus = null!;
        private Nd5000CpuAttachment _att = null!;
        private RAM _ram = null!;

        [SetUp]
        public void Setup()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);

            // The card only (bare octobus/MPM interface, as the ND5000-TEST config adds it).
            _octobus = (NDBusOctobus)_machine.CreateAndRegisterDevice("ND5000", 0);

            // The NEW production coupling: one call brings up a real ND-5000 CPU on
            // station 70B, shares the 5MPM, and starts its parked run thread.
            _att = _machine.AttachNd5000Cpu(_octobus, cpuNumber: CPU_NUMBER, startRunThread: true);

            // The one shared MPM backing store (card DeviceRAM = station Port A = CPU Port B).
            _ram = _octobus.DeviceRAM;
            _octobus.ND5000Station!.Servicer.ContextBlockAreaBase = 0x800;   // the start of the register blocks, in SINTRAN's patched control store

            InitMailboxStructures();
        }

        [TearDown]
        public void TearDown()
        {
            // Cooperative stop of the ND-5000 run thread (flag + wake + join). Not a kill.
            _machine?.DetachAllNd5000Cpus();
        }

        // ── shared-memory helpers (same as the Phase-3 suite) ──
        private void WriteWord(uint a, ushort v) { _ram.Write(a, (byte)(v >> 8)); _ram.Write(a + 1, (byte)(v & 0xFF)); }
        private ushort ReadWord(uint a) => (ushort)((_ram.Read(a) << 8) | _ram.Read(a + 1));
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
            _octobus.ND5000Station!.HandleFrame(Frame(C | M | S, 1, 3), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(0, 1, 1), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(0, 1, 8), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(0, 1, (byte)OctobusCommandCode.SystemParameter), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(0, 1, 0x01), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(0, 1, 0x08), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(0, 1, 0x00), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(0, 1, 0x00), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(0, 1, 0x00), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(0, 1, 0x00), 1);
            _octobus.ND5000Station!.HandleFrame(Frame(C | M, 1, 3), 1);
        }

        /// <summary>Pump the card clock to release latency-queued inbound frames, then
        /// drain the ND-100 RX FIFO; returns the count and the last frame word.</summary>
        private int DrainCount(out ushort last)
        {
            int n = 0; last = 0;
            for (int i = 0; i < 600 && (_octobus.Read(2) & 0x0008) == 0; i++)
                _octobus.Clock();
            for (int i = 0; i < 256 && (_octobus.Read(2) & 0x0008) != 0; i++)
            {
                last = _octobus.Read(0);
                n++;
            }
            return n;
        }

        [Test]
        public void AttachNd5000Cpu_WiresStationCpuAndSharedMpm()
        {
            // The attachment reports the right identity...
            Assert.That(_att, Is.Not.Null, "AttachNd5000Cpu returned an attachment");
            Assert.That(_att.CpuNumber, Is.EqualTo(CPU_NUMBER));
            Assert.That(_att.StationNumber, Is.EqualTo(EXPECTED_STATION), "CPU 1 -> octobus station 70B");
            Assert.That(_machine.Nd5000Cpus.ContainsKey(CPU_NUMBER), Is.True, "attachment recorded on the machine");

            // ...the card exposes the station...
            Assert.That(_octobus.ND5000Station, Is.Not.Null, "octobus card exposes the ND-5000 station");
            Assert.That(_octobus.ND5000Station!.StationNumber, Is.EqualTo(EXPECTED_STATION));

            // ...the run thread is parked on the microcode IDLE state (WAIT)...
            Assert.That((_att.Cpu.StopMode & RetroCore.CPU.Base.StopMode.WAIT), Is.Not.EqualTo(RetroCore.CPU.Base.StopMode.NONE),
                "ND-5000 CPU starts parked on WAIT (IDLE) until a kick/3START");

            // ...and the shared 5MPM backing store is present and owned by the card.
            // (Proof that the ND-5000 CPU actually reads the SAME backing array the
            // ND-100 side writes is the round-trip test below: the CPU fetches its
            // context-block P and program out of this MPM after a 3START.)
            Assert.That(_ram, Is.Not.Null, "shared MPM DeviceRAM present");
            Assert.That(ReferenceEquals(_ram, _octobus.DeviceRAM), Is.True, "the machine shares the card's DeviceRAM as MPM");
        }

        [Test]
        public void MachineDriven_KickStartsCpu_MonStopGiveintReachesNd100()
        {
            // Runtime-allocated receive OMD (drives the GIVEINT interrupt word).
            CaptureSysparOmd();
            // Fully drain the CMSYSPAR alive-ACK (a multibyte message released through the
            // inbound-latency queue, so it trickles in over several ticks) before checking
            // the GIVEINT frame - a single DrainCount would leave part of it behind.
            while (DrainCount(out _) > 0) { }

            // Minimal process: a single CALLG into segment 31 (a MON call) that stops
            // with the swapper-alive canary (MON 377B, subfn 0xFF).
            byte[] callg = Assemble($"callg $0x{SEG31_MON377:X8}, $1, b.0");
            for (uint i = 0; i < callg.Length; i++) _ram.Write(CODE + i, callg[i]);

            WriteWord32(CTX + 0x00, CODE_OFFSET); // P
            WriteWord32(CTX + 0x08, DATA_OFFSET); // B

            // 3START message linked into the ex-queue.
            WriteWord(MSG + 0, 0xFFFF); WriteWord(MSG + 2, 0xFFFF);
            WriteWord(MSG + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            WriteWord(MSG + (uint)(N5MessageOffsets.X5CPU * 2), CPU_NUMBER);
            WriteWord(MSG + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);

            // Arm both doorbell paths (ex-queue head + ring + X5ACT:=0), then kick.
            // X5BEX + ring slot = WINDOW-RELATIVE BYTE offset (X5BEX/LINK convention the real
            // microcode walks), NOT a word address. [live-verified X5BEX=byte offset; matches
            // the ring-base byte-offset fix above]
            uint w = MSG - MPM_BASE;
            WriteWord(EXT1 + 0, (ushort)(w >> 16));
            WriteWord(EXT1 + 2, (ushort)(w & 0xFFFF));
            ushort fyl = ReadWord(HEADER + 4 * 2);
            uint slot = RING + (uint)(fyl * 4);
            WriteWord(slot, (ushort)(w >> 16));
            WriteWord(slot + 2, (ushort)(w & 0xFFFF));
            WriteWord(HEADER + 4 * 2, (ushort)((fyl + 1) % RING_SLOTS));
            WriteWord(EXT1 + 5 * 2, 0); // X5ACT := 0

            _octobus.ND5000Station!.HandleFrame(Frame(C | K, 1, 1), sourceStation: 1); // kick 1 -> wake

            // The CPU (on its own thread) starts, runs the CALLG, hits the MON stop,
            // and the servicer answers the message (N5STA -> Answer).
            bool answered = false;
            for (int i = 0; i < 300 && !answered; i++)
            {
                Thread.Sleep(10);
                answered = MsgStatus() == (ushort)N5MessageStatus.Answer;
            }
            Assert.That(answered, Is.True, "kick woke the machine-attached CPU, it started and ran to the MON stop");

            // The stop-answer GIVEINT doorbell reaches the ND-100 RX FIFO exactly once.
            int firstCount = 0; ushort last = 0;
            for (int i = 0; i < 100 && firstCount == 0; i++)
            {
                firstCount = DrainCount(out last);
                if (firstCount == 0) Thread.Sleep(10);
            }
            Thread.Sleep(100);
            int extraCount = DrainCount(out _);

            Assert.That(firstCount, Is.EqualTo(1), "GIVEINT doorbell frame arrives exactly once");
            Assert.That(extraCount, Is.EqualTo(0), "no extra frame after settle");
            Assert.That(last & 0x8000, Is.EqualTo(0x8000), "C bit set on the GIVEINT frame");
            Assert.That(last & 0x00FF, Is.EqualTo(0x0001), "100401B payload — the answer doorbell");
        }
    }
}
