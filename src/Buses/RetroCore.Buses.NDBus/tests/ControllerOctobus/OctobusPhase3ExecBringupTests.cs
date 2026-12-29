//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusPhase3ExecBringupTests.cs
// PURPOSE: Phase 3 item 1 — the FULL fetch/execute swapper-alive bring-up on
//          the octobus generation. Unlike the canary in
//          OctobusPhase3MonBringupTests (which pokes the segment-31 MON hook
//          directly), this test loads a REAL hand-assembled ND-500 macro
//          program into MPM, starts it from a SAMSON context block, and lets
//          CpuND500 FETCH and EXECUTE instructions until it runs a real CALLG
//          into segment 31 (a MON call). The MON call must reach the servicer
//          through the same shared path and answer with a GIVEINT frame to the
//          ND-100 card.
//
//          Per the architect's R2-review note: the 3a fix routes a seg-31 CALLG
//          through a SYNTHETIC capability before any PCB lookup, so with a
//          MonitorCallSink attached the call fires even though a bring-up
//          process never seeded the C# PCBTable. If this passes cleanly, that
//          is a valid result — the first unmodeled-context-field break
//          (status@0x40 / MM,PS-PHS@0x48 / DIT trap enables) then moves to
//          whatever a larger macro program touches next.
//
// Sources: CNTXT-BLOCK-DECODE-2026-07-17.md, the M1 bridge MON-hook pattern,
//   ND500Assembler (real ND-500 encoder), CpuND500.IndirectSegments (3a fix).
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
    public class OctobusPhase3ExecBringupTests
    {
        private const ushort C = 0x8000;   // Control bit
        private const ushort M = 0x0020;   // Multibyte bit
        private const ushort S = 0x0010;   // Start bit

        private static ushort Frame(ushort flags, byte station, byte info)
            => (ushort)(flags | ((station & 0x3F) << 8) | info);

        // MPM layout (full physical byte addresses — one backing RAM).
        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x40000;                // 256KB
        private const uint HEADER = MPM_BASE;
        private const uint EXT1 = MPM_BASE + 256;
        private const uint RING = MPM_BASE + 0x800;
        private const uint MSG = MPM_BASE + 0x1000;
        private const ushort RING_SLOTS = 8;
        private const int CPU_NUMBER = 1;

        // Context block for CPU 1: ctx = 0o4000 + 0o400*(X5CPU+1) = 0xA00 (window-relative).
        private const uint CTX_OFFSET = 0x800 + 0x100 * (CPU_NUMBER + 1); // 0xA00
        private const uint CTX = MPM_BASE + CTX_OFFSET;

        // Where the macro program is loaded (window-relative offset -> the CPU
        // fetches it through Port B / RouteToMpm; VA == PA with the MMU off).
        private const uint CODE_OFFSET = 0x3000;
        private const uint CODE = MPM_BASE + CODE_OFFSET;

        // MON 377B (octal) = 0xFF = the swapper-alive canary. A segment-31
        // address encodes segment in bits 31-27 and the MON number in the
        // offset: (31 << 27) | 0xFF = 0xF80000FF.
        private const uint MON_SWAPPER_ALIVE = 0xFF;
        private const uint SEG31_MON377 = (31u << 27) | MON_SWAPPER_ALIVE; // 0xF80000FF

        private RAM ram;
        private OctobusND5000Station station;
        private NDBusOctobus octobus;
        private CpuND500 cpu;
        private Nd500CpuProcessBridge bridge;

        [SetUp]
        public void Setup()
        {
            ram = new RAM(MPM_BASE, MPM_SIZE, "phase3-exec-mpm");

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

            // The started process must be able to touch its own memory. Without a data
            // capability every such access is a protect violation whose trap answers - and
            // consumes - the activation message. See Nd500ProcessMemoryMapping.
            Nd500ProcessMemoryMapping.GrantLowDataSegment(cpu, ram, MPM_BASE);
        }

        [TearDown]
        public void TearDown() => bridge?.Detach();

        private void WriteWord(uint byteAddr, ushort value)
        {
            ram.Write(byteAddr, (byte)(value >> 8));
            ram.Write(byteAddr + 1, (byte)(value & 0xFF));
        }

        private ushort ReadWord(uint byteAddr)
            => (ushort)((ram.Read(byteAddr) << 8) | ram.Read(byteAddr + 1));

        private void WriteWord32(uint byteAddr, uint value)
        {
            WriteWord(byteAddr, (ushort)(value >> 16));
            WriteWord(byteAddr + 2, (ushort)(value & 0xFFFF));
        }

        private ushort MsgStatus()
            => (ushort)(ReadWord(MSG + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        private ushort MsgField(int hwOffset)
            => ReadWord(MSG + (uint)(hwOffset * 2));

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

            WriteWord(EXT1 + 0, 0xFFFF);
            WriteWord(EXT1 + 2, 0xFFFF);
            WriteWord(EXT1 + 5 * 2, 0xFFFF);
            WriteWord(EXT1 + 6 * 2, 0xFFFF);
        }

        // A window-relative data address for the local base register B, so the
        // CALLG argument "b.0" resolves to a real (harmless) data cell.
        private const uint DATA_OFFSET = 0x2000;

        /// <summary>Place the SAMSON context block with P = the macro entry point
        /// and B = a valid local data base (for the CALLG argument's b.0 operand).</summary>
        private void PlaceContextBlock(uint pValue)
        {
            WriteWord32(CTX + 0x00, pValue);      // P
            WriteWord32(CTX + 0x08, DATA_OFFSET); // B (local base for b.0 args)
            // L/R, I1-4, A1-4, E1-4, CED/CAD default 0.
        }

        /// <summary>Load a hand-assembled ND-500 program into MPM at CODE.</summary>
        private void LoadProgram(byte[] code)
        {
            for (uint i = 0; i < code.Length; i++)
                ram.Write(CODE + i, code[i]);
        }

        private static byte[] Assemble(string statement)
        {
            var result = ND500Assembler.AssembleSingleStatement(statement);
            Assert.That(result.Success, Is.True,
                $"assembler rejected '{statement}': {string.Join("; ", result.Errors)}");
            return result.Bytes;
        }

        private void Build3StartMessage()
        {
            WriteWord(MSG + 0, 0xFFFF);
            WriteWord(MSG + 2, 0xFFFF);
            WriteWord(MSG + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            WriteWord(MSG + (uint)(N5MessageOffsets.X5CPU * 2), CPU_NUMBER);
            WriteWord(MSG + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);
        }

        private void ActivateMessage()
        {
            uint msgWordAddr = MSG - MPM_BASE; // octobus X5BEX = window-relative byte offset [live-verified 2026-07-21]
            WriteWord(EXT1 + 0, (ushort)(msgWordAddr >> 16));
            WriteWord(EXT1 + 2, (ushort)(msgWordAddr & 0xFFFF));

            ushort fyl = ReadWord(HEADER + 4 * 2);
            uint slot = RING + (uint)(fyl * 4);
            WriteWord(slot, (ushort)(msgWordAddr >> 16));
            WriteWord(slot + 2, (ushort)(msgWordAddr & 0xFFFF));
            WriteWord(HEADER + 4 * 2, (ushort)((fyl + 1) % RING_SLOTS));

            WriteWord(EXT1 + 5 * 2, 0); // ACT51: X5ACT := 0
        }

        private void CaptureSysparOmd()
        {
            station.HandleFrame(Frame(C | M | S, 1, 3), 1);
            station.HandleFrame(Frame(0, 1, 1), 1);
            station.HandleFrame(Frame(0, 1, 8), 1);
            station.HandleFrame(Frame(0, 1, (byte)OctobusCommandCode.SystemParameter), 1);
            station.HandleFrame(Frame(0, 1, 0x01), 1); // N100IDENT
            station.HandleFrame(Frame(0, 1, 0x08), 1); // S5 hi = 5OMDNO = 10B
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(C | M, 1, 3), 1); // EOMB
        }

        // Inbound frames (incl. the GIVEINT answer doorbell) now reach the ND-100
        // card with bus/ACCP LATENCY - queued and released one per device Clock()
        // tick (NDBusOctobus._inboundDelay). These tests wire a bare card + station
        // with no CPU driving the clock, so they pump Clock() themselves.

        /// <summary>Clock the card until a frame is ready in the FIFO (RFT bit 3), bounded.</summary>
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

        // ═══════════════════════════════════════════════════════
        // Item 1: real fetch/execute to a segment-31 MON call
        // ═══════════════════════════════════════════════════════

        [Test]
        public void FullFetchExecute_Mon377Callg_ReachesServicer_GiveintToNd100()
        {
            CaptureSysparOmd();
            Assert.That(station.LSysparWord1, Is.EqualTo(0x0108), "precondition: word 1 = N100IDENT<<8 | 5OMDNO captured (2026-09-09: the ident byte IS the station byte GIVEINT uses)");

            // A real ND-500 CALLG into segment 31, MON 377B, one memory argument:
            //   callg $0xF80000FF, $1, b.0
            // (the assembler's CALLG grammar requires the argument list; b.0 is a
            // legal memory operand — B is set from the context block above.) The
            // 3a synthetic seg-31 capability routes it to the MonitorCallSink even
            // without a seeded PCB.
            byte[] callg = Assemble($"callg $0x{SEG31_MON377:X8}, $1, b.0");
            LoadProgram(callg);

            PlaceContextBlock(CODE_OFFSET);   // P = the CALLG (window-relative VA == PA, MMU off)
            Build3StartMessage();
            ActivateMessage();

            // Take the start: the CPU is armed at P = CODE_OFFSET.
            station.ServiceMailbox();
            Assert.That(cpu.regs.PC, Is.EqualTo(CODE_OFFSET), "CPU armed at the macro entry point");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "process running");

            DrainReceiveFifo(); // clear any activation-time frames

            // EXECUTE: fetch + run instructions until a stop bit is set. The CALLG
            // must fetch from MPM, decode, hit segment 31, and park the CPU via the
            // MON sink. Bounded so a runaway (e.g. the call NOT intercepted, then
            // garbage execution) fails fast instead of looping.
            int steps = cpu.RunUntilStop(maxSteps: 1000);

            Assert.That(steps, Is.GreaterThan(0), "at least the CALLG executed");
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                "the MON call parked the CPU awaiting 3MONCO — the seg-31 sink fired via the 3a synthetic capability");

            // The MOCALL stop record landed in the activation message.
            Assert.That(MsgField(N5MessageOffsets.STOPR), Is.EqualTo(1), "STOPR = MOCALL(1)");
            Assert.That(MsgField(N5MessageOffsets.MCNO), Is.EqualTo((ushort)MON_SWAPPER_ALIVE),
                "MCNO = MON 377B (the swapper-alive canary, executed from real macro code)");
            Assert.That(MsgField(N5MessageOffsets.NUMPA), Is.EqualTo(1), "NUMPA = argc (the b.0 argument)");
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer), "N5STA = ANSWER(3)");

            // Octobus END-TO-END: the GIVEINT frame reached the ND-100 receive FIFO
            // (released after bus latency - pump the device clock to let it land).
            Assert.That(PumpUntilRx(), Is.True, "GIVEINT frame reached the FIFO");
            ushort received = octobus.Read(0);
            Assert.That(received & 0x8000, Is.EqualTo(0x8000), "C bit set on the GIVEINT frame");
            Assert.That(received & 0x00FF, Is.EqualTo(0x0001),
                "payload low bits of 100401B — the swapper-alive answer doorbell, from REAL execution");
        }
    }
}
