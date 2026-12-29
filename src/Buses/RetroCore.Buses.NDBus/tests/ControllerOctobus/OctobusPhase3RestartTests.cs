//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusPhase3RestartTests.cs
// PURPOSE: Phase 3 item 2 — the MON-call RESTART round-trip through the octobus
//          station. After the swapper canary's MON stop (CPU parked awaiting
//          restart), SINTRAN replays:
//            24B 3MONCO  = write-back (FUNCV->I1, KFLIP->K, NUMPA mask pairs
//                          into process memory), un-park, MICFU rewritten 23B,
//                          the 24B message becomes the new answer-in-place
//                          target; the NEXT stop's GIVEINT reaches the ND-100.
//            26B 3WMONCO = the 24B restart PLUS an ABUFA (@HW 0o140) block copy
//                          into process memory, with the >=0x2000 oversize guard
//                          (skip copy, force K=1 / X1=0o174, still resume).
//
// This exercises the real R2 24B/26B servicer branches + Nd500CpuProcessBridge
// on the octobus data path (shared MPM + fabric + ND-100 card), building on the
// full fetch/execute canary from OctobusPhase3ExecBringupTests.
// ============================================================================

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
    public class OctobusPhase3RestartTests
    {
        private const ushort C = 0x8000, M = 0x0020, S = 0x0010;

        private static ushort Frame(ushort flags, byte station, byte info)
            => (ushort)(flags | ((station & 0x3F) << 8) | info);

        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x40000;
        private const uint HEADER = MPM_BASE;
        private const uint EXT1 = MPM_BASE + 256;
        private const uint RING = MPM_BASE + 0x800;
        private const uint CTX = MPM_BASE + 0xA00;      // ctx = 0o4000 + 0o400*(1+1)
        private const uint MSG = MPM_BASE + 0x1000;     // canary 3START/MON message
        private const uint MSG2 = MPM_BASE + 0x1400;    // 3MONCO / 3WMONCO restart message
        private const uint DATA_OFFSET = 0x2000;        // B (local base)
        private const uint WB_TARGET = 0x2100;          // write-back destination (process addr)
        private const uint COPY_DEST = 0x2180;          // 26B block-copy destination (PROCESS addr, window-relative)
        // ABUFA is read by the SERVICER as an ABSOLUTE emulator byte address
        // (station.ReadNd100Word -> _mpmRam.Read(absolute)), unlike 26ADD/COPY_DEST
        // which is a process address routed window-relative through the CPU.
        private const uint ABUFA_SRC = MPM_BASE + 0x2200; // 26B block-copy source buffer (absolute)
        private const uint CODE_OFFSET = 0x3000;        // macro program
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
        private int firstCallgLen;

        [SetUp]
        public void Setup()
        {
            ram = new RAM(MPM_BASE, MPM_SIZE, "phase3-restart-mpm");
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

            // The started process must be able to touch its own memory (MON argument blocks and
            // the 24B/26B write-back targets). Without a data capability every such access is a
            // protect violation whose trap answers - and consumes - the activation message.
            Nd500ProcessMemoryMapping.GrantLowDataSegment(cpu, ram, MPM_BASE);
        }

        [TearDown]
        public void TearDown() => bridge?.Detach();

        private void WriteWord(uint a, ushort v) { ram.Write(a, (byte)(v >> 8)); ram.Write(a + 1, (byte)(v & 0xFF)); }
        private ushort ReadWord(uint a) => (ushort)((ram.Read(a) << 8) | ram.Read(a + 1));
        private void WriteWord32(uint a, uint v) { WriteWord(a, (ushort)(v >> 16)); WriteWord(a + 2, (ushort)(v & 0xFFFF)); }
        private ushort MsgStatus(uint msg) => (ushort)(ReadWord(msg + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);
        private ushort MsgField(uint msg, int hw) => ReadWord(msg + (uint)(hw * 2));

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
            WriteWord(EXT1 + 5 * 2, 0); // X5ACT := 0
        }

        /// <summary>
        /// Run the full fetch/execute canary: two back-to-back CALLGs into
        /// segment 31 are placed so the process can be restarted after the first
        /// MON stop and run to a second one. Leaves the CPU parked at the first
        /// MON stop, with MSG answered.
        /// </summary>
        private void RunCanaryToFirstMonStop()
        {
            CaptureSysparOmd();

            byte[] callg = Assemble($"callg $0x{SEG31_MON377:X8}, $1, b.0");
            firstCallgLen = callg.Length;
            for (uint i = 0; i < callg.Length; i++) ram.Write(CODE + i, callg[i]);            // first CALLG
            for (uint i = 0; i < callg.Length; i++) ram.Write(CODE + (uint)callg.Length + i, callg[i]); // second CALLG

            WriteWord32(CTX + 0x00, CODE_OFFSET);  // P
            WriteWord32(CTX + 0x08, DATA_OFFSET);  // B

            // 3START message
            WriteWord(MSG + 0, 0xFFFF); WriteWord(MSG + 2, 0xFFFF);
            WriteWord(MSG + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            WriteWord(MSG + (uint)(N5MessageOffsets.X5CPU * 2), CPU_NUMBER);
            WriteWord(MSG + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);
            ActivateInto(MSG);

            station.ServiceMailbox();
            cpu.RunUntilStop(1000);
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "canary parked at MON stop");
            Assert.That(MsgStatus(MSG), Is.EqualTo((ushort)N5MessageStatus.Answer), "canary MON answered");
        }

        /// <summary>Build a restart message (24B or 26B) with FUNCV/KFLIP + one write-back pair.</summary>
        private void BuildRestartMessage(uint msg, N5MicroFunction micfu, uint funcv, bool k, uint wbAddr, uint wbVal)
        {
            WriteWord(msg + 0, 0xFFFF); WriteWord(msg + 2, 0xFFFF);
            WriteWord(msg + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            WriteWord(msg + (uint)(N5MessageOffsets.X5CPU * 2), CPU_NUMBER);
            WriteWord(msg + (uint)(N5MessageOffsets.MICFU * 2), (ushort)micfu);
            WriteWord(msg + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(k ? 1 : 0)); // KFLIP
            WriteWord(msg + (uint)(N5MessageOffsets.MCNO * 2), (ushort)(funcv >> 16));  // FUNCV hi
            WriteWord(msg + (uint)(N5MessageOffsets.MSWMC * 2), (ushort)(funcv & 0xFFFF)); // FUNCV lo
            WriteWord(msg + (uint)(N5MessageOffsets.NUMPA * 2), 0x0001); // write-back mask: bit 0
            WriteWord32(msg + 0x40, wbAddr); // pair0 addr @ HW 0o40
            WriteWord32(msg + 0x80, wbVal);  // pair0 val  @ HW 0o100
        }

        // ═══════════════════════════════════════════════════════
        // Item 2a: 24B 3MONCO restart mechanics
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Mon24B_Restart_AppliesFuncvKFlagWriteback_UnparksCpu_RewritesMicfu23B()
        {
            RunCanaryToFirstMonStop();
            DrainReceiveFifo();

            BuildRestartMessage(MSG2, N5MicroFunction.MonitorCallContinue, funcv: 0x12345678, k: true,
                wbAddr: WB_TARGET, wbVal: 0xCAFEBABE);
            ActivateInto(MSG2);

            station.ServiceMailbox();

            Assert.That(cpu.regs.I1, Is.EqualTo(0x12345678u), "FUNCV -> I1 (microcode X1)");
            Assert.That(cpu.regs.ST.K, Is.True, "KFLIP -> K flag");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo((StopMode)0), "CPU un-parked by the restart");
            Assert.That(cpu.ReadVirtualMemory32(WB_TARGET), Is.EqualTo(0xCAFEBABEu), "write-back pair applied to process memory");
            Assert.That(station.Servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG2), "24B message is the new answer-in-place target");
            Assert.That(MsgField(MSG2, N5MessageOffsets.MICFU), Is.EqualTo(0x13), "MICFU rewritten to 23B (MSG_CON10 bookkeeping)");
            Assert.That(MsgStatus(MSG2), Is.EqualTo((ushort)N5MessageStatus.Waiting), "restart answers nothing yet — WAITING until next stop");
        }

        // ═══════════════════════════════════════════════════════
        // Item 2b: the NEXT stop after restart reaches the ND-100
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Mon24B_Restart_ThenNextMonStop_GiveintFrameReachesNd100()
        {
            RunCanaryToFirstMonStop();

            BuildRestartMessage(MSG2, N5MicroFunction.MonitorCallContinue, funcv: 0, k: false,
                wbAddr: WB_TARGET, wbVal: 0);
            ActivateInto(MSG2);
            station.ServiceMailbox();
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo((StopMode)0), "un-parked");

            DrainReceiveFifo();

            // Resume: the CPU runs from the return address of the first CALLG,
            // which is where the SECOND CALLG was placed -> a second MON stop.
            cpu.RunUntilStop(1000);

            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "parked again at the second MON stop");
            Assert.That(MsgStatus(MSG2), Is.EqualTo((ushort)N5MessageStatus.Answer), "the 24B message (active target) is answered by the next stop");

            Assert.That(PumpUntilRx(), Is.True, "post-restart GIVEINT frame reached the FIFO");
            ushort received = octobus.Read(0);
            Assert.That(received & 0x8000, Is.EqualTo(0x8000), "C bit on the GIVEINT frame for the post-restart stop");
            Assert.That(received & 0x00FF, Is.EqualTo(0x0001), "100401B payload — the answer doorbell to the ND-100");
        }

        // ═══════════════════════════════════════════════════════
        // Item 2c: 26B 3WMONCO block copy + >=0x2000 guard
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Mon26B_WaitMonCall_CopiesAbufaBlockIntoProcessMemory()
        {
            RunCanaryToFirstMonStop();
            DrainReceiveFifo();

            // 8-byte source buffer at ABUFA (an ND-100 WORD address in the message).
            WriteWord32(ABUFA_SRC + 0, 0xDEADBEEF);
            WriteWord32(ABUFA_SRC + 4, 0x0BADF00D);

            BuildRestartMessage(MSG2, N5MicroFunction.WaitMonitorCall, funcv: 0x11112222, k: false,
                wbAddr: WB_TARGET, wbVal: 0x33334444);
            // 26B copy fields: 26NRB @ HW 0o17 (byte 0x1E), 26ADD @ HW 0o15-0o16 (0x1A/0x1C),
            // ABUFA @ HW 0o140 (byte 0xC0), as an ND-100 WORD address.
            WriteWord(MSG2 + 0x1E, 8);                             // 26NRB = 8 bytes
            WriteWord32(MSG2 + 0x1A, COPY_DEST);                  // 26ADD (dest process addr)
            WriteWord32(MSG2 + 0xC0, ABUFA_SRC >> 1);            // ABUFA (source ND-100 word addr)
            ActivateInto(MSG2);

            station.ServiceMailbox();

            Assert.That(cpu.regs.I1, Is.EqualTo(0x11112222u), "FUNCV -> I1 (shared 24B write-back)");
            Assert.That(cpu.ReadVirtualMemory32(WB_TARGET), Is.EqualTo(0x33334444u), "write-back pair applied");
            Assert.That(cpu.ReadVirtualMemory32(COPY_DEST + 0), Is.EqualTo(0xDEADBEEFu), "ABUFA block copied (word 0)");
            Assert.That(cpu.ReadVirtualMemory32(COPY_DEST + 4), Is.EqualTo(0x0BADF00Du), "ABUFA block copied (word 1)");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo((StopMode)0), "CPU un-parked");
        }

        [Test]
        public void Mon26B_WaitMonCall_OversizeCount_SkipsCopy_ForcesErrorResult_StillResumes()
        {
            RunCanaryToFirstMonStop();
            DrainReceiveFifo();

            uint destBefore = cpu.ReadVirtualMemory32(COPY_DEST);

            BuildRestartMessage(MSG2, N5MicroFunction.WaitMonitorCall, funcv: 0x55556666, k: false,
                wbAddr: WB_TARGET, wbVal: 0x77778888);
            WriteWord(MSG2 + 0x1E, 0x2000);        // 26NRB = 0x2000 -> oversize guard
            WriteWord32(MSG2 + 0x1A, COPY_DEST);
            WriteWord32(MSG2 + 0xC0, ABUFA_SRC >> 1);
            ActivateInto(MSG2);

            station.ServiceMailbox();

            // Guard [V]: no copy, forced K=1 / X1=0o174, process still resumes.
            Assert.That(cpu.regs.I1, Is.EqualTo(0x7Cu), "oversize -> forced FUNCV = 0o174 into I1");
            Assert.That(cpu.regs.ST.K, Is.True, "oversize -> forced K = 1 (error result)");
            Assert.That(cpu.ReadVirtualMemory32(COPY_DEST), Is.EqualTo(destBefore), "no block copy on the oversize guard");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo((StopMode)0), "process still resumes (guard is not a reject)");
        }
    }
}
