//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusPhase3TrapTests.cs
// PURPOSE: Phase 3 item 3 (R2-6) — the TRAP round-trip through the octobus
//          station: an unhandled non-ignorable trap on a running SAMSON process
//          becomes a trap STOP to the ND-100 (STOPR=2 + TRAPN + saved P, GIVEINT
//          frame), and a 25B 3TRACO on the WAIT-parked process RESUMES IN PLACE.
//
//          R2-6 REGRESSION GUARD (architect note 2026-07-17): 25B TrapContinue
//          on a WAIT-parked process must NOT reload the context block
//          (OnStartProcessND5000's TrapContinue+WAIT head returns before
//          StartProcessFromContextBlock). To make that a real guard, the live
//          (parked) P and the context-block P are deliberately set to DIFFERENT
//          values; the CPU must resume on the LIVE P, proving no stale reload.
//
//          The trap is raised via cpu.RaiseTrap (the sink-aware path the T1
//          suite uses) rather than a faulting instruction — a single clean trap,
//          avoiding an instruction that would continue past the trap into a
//          second, untaken one.
// ============================================================================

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
    public class OctobusPhase3TrapTests
    {
        private const ushort C = 0x8000, M = 0x0020, S = 0x0010;

        private static ushort Frame(ushort flags, byte station, byte info)
            => (ushort)(flags | ((station & 0x3F) << 8) | info);

        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x40000;
        private const uint HEADER = MPM_BASE;
        private const uint EXT1 = MPM_BASE + 256;
        private const uint RING = MPM_BASE + 0x800;
        private const uint CTX = MPM_BASE + 0xA00;
        private const uint MSG = MPM_BASE + 0x1000;    // 3START / trap-stop message
        private const uint MSG25 = MPM_BASE + 0x1400;  // 25B 3TRACO message
        private const uint CODE_OFFSET = 0x3000;
        private const uint DATA_OFFSET = 0x2000;
        private const ushort RING_SLOTS = 8;
        private const int CPU_NUMBER = 1;

        // The two P values that MUST diverge for the R2-6 guard to mean anything.
        private const uint LIVE_P = 0x00002222;         // where the process faulted / resumes
        private const uint CTX_WRONG_P = 0x0000DEAD;    // deliberately-wrong context-block P

        // Page fault: TRAPN = 46B (octal) = 38 = 0x26 — the number SINTRAN routes
        // to the swapper [V CpuND500.Trap.cs comment: "PGF = bit 38 = 46B"].
        private const ushort TRAPN_PGF = 0x26;

        private RAM ram;
        private OctobusND5000Station station;
        private NDBusOctobus octobus;
        private CpuND500 cpu;
        private Nd500CpuProcessBridge bridge;

        [SetUp]
        public void Setup()
        {
            ram = new RAM(MPM_BASE, MPM_SIZE, "phase3-trap-mpm");
            station = new OctobusND5000Station();
            octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.RegisterStation(station);
            station.AttachFabric(octobus.Fabric);
            station.AttachSharedMemory(ram, MPM_BASE, MPM_SIZE);
            station.ConfigureMailbox(HEADER, cpuNumber: CPU_NUMBER);
            station.Servicer.ContextBlockAreaBase = 0x800;   // the start of the register blocks, in SINTRAN's patched control store
            InitMailboxStructures();
            cpu = new CpuND500(new Registers(), new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 64 * 1024 - 1, "RAM").Build());
            bridge = station.AttachRealCpu(cpu, startRunThread: false);
        }

        [TearDown]
        public void TearDown() => bridge?.Detach();

        private void WriteWord(uint a, ushort v) { ram.Write(a, (byte)(v >> 8)); ram.Write(a + 1, (byte)(v & 0xFF)); }
        private ushort ReadWord(uint a) => (ushort)((ram.Read(a) << 8) | ram.Read(a + 1));
        private void WriteWord32(uint a, uint v) { WriteWord(a, (ushort)(v >> 16)); WriteWord(a + 2, (ushort)(v & 0xFFFF)); }
        private ushort MsgStatus(uint msg) => (ushort)(ReadWord(msg + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);
        private ushort MsgField(uint msg, int hw) => ReadWord(msg + (uint)(hw * 2));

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

        // Inbound frames (incl. the GIVEINT answer doorbell) reach the card with
        // bus/ACCP LATENCY now (NDBusOctobus._inboundDelay); with no CPU driving
        // the device clock these tests pump Clock() themselves.
        private bool PumpUntilRx(int budget = 400)
        {
            for (int i = 0; i < budget; i++)
            {
                if ((octobus.Read(2) & 0x0008) != 0) return true;
                octobus.Clock();
            }
            return (octobus.Read(2) & 0x0008) != 0;
        }

        private void DrainReceiveFifo()
        {
            int idle = 0;
            while (idle < 200)
            {
                if ((octobus.Read(2) & 0x0008) != 0) { octobus.Read(0); idle = 0; }
                else { octobus.Clock(); idle++; }
            }
        }

        private void ActivateInto(uint msg)
        {
            uint w = msg - MPM_BASE; // octobus X5BEX = window-relative byte offset [live-verified 2026-07-21]
            WriteWord(EXT1 + 0, (ushort)(w >> 16));
            WriteWord(EXT1 + 2, (ushort)(w & 0xFFFF));
            ushort fyl = ReadWord(HEADER + 4 * 2);
            uint slot = RING + (uint)(fyl * 4);
            WriteWord(slot, (ushort)(w >> 16));
            WriteWord(slot + 2, (ushort)(w & 0xFFFF));
            WriteWord(HEADER + 4 * 2, (ushort)((fyl + 1) % RING_SLOTS));
            WriteWord(EXT1 + 5 * 2, 0);
        }

        private void BuildMessage(uint msg, N5MicroFunction micfu)
        {
            WriteWord(msg + 0, 0xFFFF); WriteWord(msg + 2, 0xFFFF);
            WriteWord(msg + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            WriteWord(msg + (uint)(N5MessageOffsets.X5CPU * 2), CPU_NUMBER);
            WriteWord(msg + (uint)(N5MessageOffsets.MICFU * 2), (ushort)micfu);
        }

        /// <summary>Take a 3START so there is an active answer-in-place message and an armed CPU.</summary>
        private void TakeStart()
        {
            WriteWord32(CTX + 0x00, CODE_OFFSET); // P (any nonzero — the trap sets the live P)
            WriteWord32(CTX + 0x08, DATA_OFFSET); // B
            BuildMessage(MSG, N5MicroFunction.StartProcess);
            ActivateInto(MSG);
            station.ServiceMailbox();
            Assert.That(station.Servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG), "precondition: start taken");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "precondition: CPU armed");
        }

        [Test]
        public void TrapStop_Then25B3TRACO_ResumesInPlace_NotStaleContextReload()
        {
            CaptureSysparOmd();
            TakeStart();

            // The running process is at LIVE_P when a page fault (no local handler) hits.
            cpu.regs.PC = LIVE_P;
            DrainReceiveFifo();

            cpu.RaiseTrap(CpuND500.TrapCondition.PGF, trapAddress: LIVE_P, dataAddress: 0x00345678);

            // Trap STOP to the ND-100:
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                "the unhandled trap parks the CPU awaiting 3TRACO (R2-2 park-before-answer)");
            Assert.That(MsgField(MSG, N5MessageOffsets.STOPR), Is.EqualTo(2), "STOPR = TRAPCODE(2)");
            Assert.That(MsgField(MSG, N5MessageOffsets.TRAPN), Is.EqualTo(TRAPN_PGF), "TRAPN = 46B (page fault)");
            Assert.That(MsgField(MSG, N5MessageOffsets.MCNO), Is.EqualTo(LIVE_P & 0xFFFF), "saved P low = the trapping/live P");
            Assert.That(MsgStatus(MSG), Is.EqualTo((ushort)N5MessageStatus.Answer), "N5STA = ANSWER(3)");

            // GIVEINT frame reached the ND-100 receive FIFO (after bus latency).
            Assert.That(PumpUntilRx(), Is.True, "trap-stop GIVEINT frame reached the FIFO");
            ushort received = octobus.Read(0);
            Assert.That(received & 0x8000, Is.EqualTo(0x8000), "C bit on the trap-stop GIVEINT frame");
            Assert.That(received & 0x00FF, Is.EqualTo(0x0001), "100401B payload — the answer doorbell");

            // The live/parked P is the resume point; the context block holds a
            // DIFFERENT, deliberately-wrong P. A stale reload would rewind here.
            uint liveP = cpu.regs.PC;
            Assert.That(liveP, Is.EqualTo(LIVE_P), "trap did not disturb the live P");
            WriteWord32(CTX + 0x00, CTX_WRONG_P);

            // 25B 3TRACO on the parked process: resume IN PLACE (no context reload).
            BuildMessage(MSG25, N5MicroFunction.TrapContinue);
            ActivateInto(MSG25);
            station.ServiceMailbox();

            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo((StopMode)0), "3TRACO un-parked the process");
            Assert.That(cpu.regs.PC, Is.EqualTo(LIVE_P),
                "R2-6: resume on the LIVE P (in place) — NOT the stale context-block P");
            Assert.That(cpu.regs.PC, Is.Not.EqualTo(CTX_WRONG_P),
                "a context-block reload bug would have rewound P to the wrong value");
            Assert.That(station.Servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG25),
                "the 25B message is the new answer-in-place target");
        }
    }
}
