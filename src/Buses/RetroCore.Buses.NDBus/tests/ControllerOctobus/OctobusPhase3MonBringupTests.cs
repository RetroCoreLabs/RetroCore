//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusPhase3MonBringupTests.cs
// PURPOSE: Phase 3 (octobus generation) MON-60B bring-up — the SAMSON
//          swapper-alive canary driven end-to-end THROUGH the octobus station:
//
//            SINTRAN places a context block in MPM-5 shared memory
//              -> 23B 3START message in the X5BEX chain, X5ACT := 0 (ACT51)
//              -> station.ServiceMailbox() (one IDLE poll on the CPU thread)
//              -> servicer Samson branch: ctx = 0o4000 + 0o400*(X5CPU+1)
//                 [V CNTXT-BLOCK-DECODE-2026-07-17.md §1] -> OnStartProcessND5000
//              -> CpuND500.StartProcessFromContextBlock loads P and un-parks
//              -> the process does a MON call (segment-31 CALLG)
//              -> the MOCALL stop record is written into the activation message
//              -> the GIVEINT answer tail (N5STA:=3 + X5FIF ring insert under
//                 X5SEM + the 5OMDNO-derived interrupt frame) reaches the
//                 ND-100 receive FIFO — the XN500 drain doorbell.
//
//          This is the R2 SAMSON context-start path (c62f16b81) exercised on
//          the real octobus data path (shared MPM, fabric, ND-100 card),
//          NOT the servicer-side mock host. It is the octobus counterpart to
//          the bus session's Nd500ND5000StartTests / Nd500MonBringupTests.
//
// Sources: CNTXT-BLOCK-DECODE-2026-07-17.md (ctx formula + field map [V]),
//   MAILBOX-MICROCODE-PSEUDOCODE.md §3.8/§3.1b, the M1 bridge test's
//   HandleIndirectSegmentCall MON-hook pattern.
//
// NOTE on scope: the MON call is driven through the CPU's segment-31 hook
//   (HandleIndirectSegmentCall) exactly as the accepted M1 bridge tests do —
//   the heavier "fetch/execute a real CALLG instruction from loaded macro
//   code" path is a separate future test. The unmodeled context fields
//   (status@0x40, MM,PS/PHS@0x48, DIT trap enables — R2 open list) are NOT
//   exercised by the direct hook; if a future full-execution bring-up needs
//   them, that failing shape is the next architect work package.
// ============================================================================

using System.Collections.Generic;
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
    public class OctobusPhase3MonBringupTests
    {
        // Octobus frame flag bits (same as the O1 fixture).
        private const ushort C = 0x8000;   // Control bit
        private const ushort K = 0x0040;   // Kick bit
        private const ushort M = 0x0020;   // Multibyte bit
        private const ushort S = 0x0010;   // Start bit

        private static ushort Frame(ushort flags, byte station, byte info)
            => (ushort)(flags | ((station & 0x3F) << 8) | info);

        // MPM layout (full physical byte addresses — one backing RAM, the 13B rule).
        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x40000;                // 256KB
        private const uint HEADER = MPM_BASE;                 // X500DF header, stride slot 0
        private const uint EXT1 = MPM_BASE + 256;             // CPU 1 extension block
        private const uint RING = MPM_BASE + 0x800;           // X5FIF ring storage (8 slots × 4 = 0x20)
        private const uint MSG = MPM_BASE + 0x1000;           // 23B activation message
        private const ushort RING_SLOTS = 8;                  // X5MXF
        private const int CPU_NUMBER = 1;                     // CPUNO (station 070 = CPU 1)

        // The SAMSON context block for CPU 1: the servicer computes
        // ctx = 0o4000 + 0o400*(X5CPU+1) = 0x800 + 0x100*(1+1) = 0xA00, a WINDOW-
        // RELATIVE offset (RouteToMpm: a plain address below the window size reads
        // _mpmMemory at _mpmStartAddress + offset). So the block lives at the
        // absolute address MPM_BASE + 0xA00 — clear of RING (…0x820) and MSG.
        private const uint CTX_OFFSET = 0x800 + 0x100 * (CPU_NUMBER + 1); // 0xA00
        private const uint CTX = MPM_BASE + CTX_OFFSET;
        private const uint SWAPPER_P = 0x00001000;            // the process entry point in the context block

        // Segment-31 indirect capability: bit 15 = indirect, domain 0, segment 31
        // (the SINTRAN monitor-call segment) — same constant the M1 bridge tests use.
        private const ushort SEG31_CAPABILITY = 0x801F;

        // MON 377B (octal) = the swapper-alive canary number (N5SWAP).
        private const uint MON_SWAPPER_ALIVE = 0xFF;

        private RAM ram;
        private OctobusND5000Station station;
        private NDBusOctobus octobus;
        private CpuND500 cpu;
        private Nd500CpuProcessBridge bridge;

        [SetUp]
        public void Setup()
        {
            ram = new RAM(MPM_BASE, MPM_SIZE, "phase3-mpm");

            // Build the whole bus: ND-100 card + fabric + the SAMSON station.
            station = new OctobusND5000Station();
            octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.RegisterStation(station);
            station.AttachFabric(octobus.Fabric);

            station.AttachSharedMemory(ram, MPM_BASE, MPM_SIZE);
            station.ConfigureMailbox(HEADER, cpuNumber: CPU_NUMBER);
            station.Servicer.ContextBlockAreaBase = 0x800;   // the start of the register blocks, in SINTRAN's patched control store
            InitMailboxStructures();

            // The real ND-500 CPU behind the station, deterministic (no run thread):
            // AttachRealCpu wires the bridge (ProcessHost + MonitorCallSink + TrapSink)
            // and hands the shared MPM to the CPU's Port B (same backing array).
            cpu = new CpuND500(new Registers(), new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 64 * 1024 - 1, "RAM").Build());
            bridge = station.AttachRealCpu(cpu, startRunThread: false);

            // A started process must be able to touch its OWN memory. Translation is always on
            // and a zero capability is a protect violation, so without this every
            // WriteVirtualMemory32 below traps - and the trap answers (and consumes) the
            // activation message, making the NEXT MON call fail for a reason that looks nothing
            // like an MMU problem. See Nd500ProcessMemoryMapping for the full chain.
            Nd500ProcessMemoryMapping.GrantLowDataSegment(cpu, ram, MPM_BASE);
        }

        [TearDown]
        public void TearDown()
        {
            bridge?.Detach();
        }

        private void WriteWord(uint byteAddr, ushort value)
        {
            ram.Write(byteAddr, (byte)(value >> 8));
            ram.Write(byteAddr + 1, (byte)(value & 0xFF));
        }

        private ushort ReadWord(uint byteAddr)
            => (ushort)((ram.Read(byteAddr) << 8) | ram.Read(byteAddr + 1));

        /// <summary>Write a 32-bit value big-endian (high halfword first) — the
        /// same layout ReadMpmWord32 / the context-block loader expect.</summary>
        private void WriteWord32(uint byteAddr, uint value)
        {
            WriteWord(byteAddr, (ushort)(value >> 16));
            WriteWord(byteAddr + 2, (ushort)(value & 0xFFFF));
        }

        private ushort MsgStatus()
            => (ushort)(ReadWord(MSG + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        private ushort MsgField(int hwOffset)
            => ReadWord(MSG + (uint)(hwOffset * 2));

        /// <summary>XMSINIT's picture [NPL-V]: header + CPU-1 block initialized.</summary>
        private void InitMailboxStructures()
        {
            // Global header: X5SEM@0 free, X5HEN@3 = 0, X5FYL@4 = 0, X5MXF@5,
            // X5FIF@6-7 = ring base as a WINDOW-RELATIVE BYTE offset (same convention as
            // X5BEX/LINK, NOT a word address): SYS_DATAF @025636 caches header word6 into
            // srf[0o2002] with no shift and GIVEINT uses it directly as a byte address. The
            // old "RING>>1" form only worked by cancelling the servicer's removed <<1.
            // [MICRO-5800-B30 025636 + MAILBOX-MICROCODE-PSEUDOCODE.md 3.1b]
            WriteWord(HEADER + 0 * 2, 0);
            WriteWord(HEADER + 3 * 2, 0);
            WriteWord(HEADER + 4 * 2, 0);
            WriteWord(HEADER + 5 * 2, RING_SLOTS);
            uint ringByteOffset = RING - MPM_BASE;
            WriteWord(HEADER + 6 * 2, (ushort)(ringByteOffset >> 16));
            WriteWord(HEADER + 7 * 2, (ushort)(ringByteOffset & 0xFFFF));

            // CPU 1 extension block: X5BEX@0-1 = -1 (empty), X5ACT@5 = -1 (idle),
            // X5PRO@6 = -1 (idle) — XMSINIT values [NPL-V].
            WriteWord(EXT1 + 0, 0xFFFF);
            WriteWord(EXT1 + 2, 0xFFFF);
            WriteWord(EXT1 + 5 * 2, 0xFFFF);
            WriteWord(EXT1 + 6 * 2, 0xFFFF);
        }

        /// <summary>
        /// Place the SAMSON context block SINTRAN would materialize: only P is
        /// load-critical (P == 0 makes the microcode/bridge decline the start).
        /// The remaining fields are left zero — the direct MON hook does not read
        /// them (see the file header's scope note).
        /// </summary>
        private void PlaceContextBlock(uint pValue)
        {
            WriteWord32(CTX + 0x00, pValue); // P (program counter) [V]
            // L/B/R, I1-4, A1-4, E1-4, CED/CAD default to 0 for this canary.
        }

        /// <summary>Build a 23B (3START) message addressed to CPU 1, LINK = -1.</summary>
        private void Build3StartMessage()
        {
            WriteWord(MSG + 0, 0xFFFF); // LINK = -1 (single-message chain)
            WriteWord(MSG + 2, 0xFFFF);
            WriteWord(MSG + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            WriteWord(MSG + (uint)(N5MessageOffsets.X5CPU * 2), CPU_NUMBER); // context index source
            WriteWord(MSG + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);
        }

        /// <summary>
        /// Replay the carved SINTRAN activation [NPL-V]: ITO500XQ (X5BEX := message
        /// word address) + ITOFIFOQ (ring insert + X5FYL advance), then ACT51
        /// (X5ACT := 0 — the idle-wakeup doorbell, no kick).
        /// </summary>
        private void ActivateMessage()
        {
            uint msgWordAddr = MSG - MPM_BASE; // octobus X5BEX = window-relative byte offset [live-verified 2026-07-21]

            // ITO500XQ: X5BEX := message (this message is the whole chain)
            WriteWord(EXT1 + 0, (ushort)(msgWordAddr >> 16));
            WriteWord(EXT1 + 2, (ushort)(msgWordAddr & 0xFFFF));

            // ITOFIFOQ: ring slot[X5FYL] := converted message pointer, advance
            ushort fyl = ReadWord(HEADER + 4 * 2);
            uint slot = RING + (uint)(fyl * 4);
            WriteWord(slot, (ushort)(msgWordAddr >> 16));
            WriteWord(slot + 2, (ushort)(msgWordAddr & 0xFFFF));
            WriteWord(HEADER + 4 * 2, (ushort)((fyl + 1) % RING_SLOTS));

            // ACT51: X5ACT := 0 (the whole doorbell on the idle path)
            WriteWord(EXT1 + 5 * 2, 0);
        }

        /// <summary>
        /// Replay CON5IDENT's CMSYSPAR so the station captures 5OMDNO = 10B (= 8),
        /// the live machine's value -> LSYSPAR word 1 = 0x0108 (ident 1, OMD 8) -> the GIVEINT
        /// interrupt word 100401B. Without this the answer frame would address
        /// station 0 and never reach the ND-100 FIFO (the 5OMDNO >= 8 geometry).
        /// </summary>
        private void CaptureSysparOmd()
        {
            station.HandleFrame(Frame(C | M | S, 1, 3), 1);
            station.HandleFrame(Frame(0, 1, 1), 1);
            station.HandleFrame(Frame(0, 1, 8), 1);
            station.HandleFrame(Frame(0, 1, (byte)OctobusCommandCode.SystemParameter), 1);
            station.HandleFrame(Frame(0, 1, 0x01), 1); // N100IDENT
            station.HandleFrame(Frame(0, 1, 0x08), 1); // S5 hi = 5OMDNO = 10B
            station.HandleFrame(Frame(0, 1, 0x00), 1); // S5 lo
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(0, 1, 0x00), 1);
            station.HandleFrame(Frame(C | M, 1, 3), 1); // EOMB
        }

        /// <summary>Build a 3RMICV (MICFU=ReadMicroVersion) watchdog message addressed to CPU 1.
        /// This is the heartbeat SINTRAN's N500TMR polls: it declares the microcode "running" iff
        /// the message comes back N5STA==ANSWER(3) (RP-P2-N500.NPL:127642).</summary>
        private void Build3RMicvMessage()
        {
            WriteWord(MSG + 0, 0xFFFF); // LINK = -1 (single-message chain)
            WriteWord(MSG + 2, 0xFFFF);
            WriteWord(MSG + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            WriteWord(MSG + (uint)(N5MessageOffsets.X5CPU * 2), CPU_NUMBER);
            WriteWord(MSG + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.ReadMicroVersion);
        }

        /// <summary>Send one ACCP OMD-3 multibyte command from the ND-100 (station 1): SOMB, srcOMD,
        /// count, body..., EOMB. body[0] is the command byte. Same wire shape as the CS-load tests'
        /// SendAccp helper (which the octobus command dispatch is validated against).</summary>
        private void SendAccp(byte srcOmd, params byte[] body)
        {
            station.HandleFrame(Frame((ushort)(C | M | S), 1, 3), 1);   // SOMB, OMD 3
            station.HandleFrame(Frame(0, 1, srcOmd), 1);                 // message[0] = srcOMD
            station.HandleFrame(Frame(0, 1, (byte)body.Length), 1);      // message[1] = byte count
            for (int i = 0; i < body.Length; i++)
                station.HandleFrame(Frame(0, 1, body[i]), 1);           // message[2..] = command + params
            station.HandleFrame(Frame((ushort)(C | M), 1, 3), 1);       // EOMB, OMD 3
        }

        // ACCP OMD-3 command bytes (octal in the manual) used by the bring-up tests below.
        private const byte STOPMIC = 0x1C;  // 034B stop microprogram
        private const byte ALIVE = 0x1F;    // 037B alive check (Messack if running, Messnak-7 if not)
        private const byte STAMIC0 = 0x36;  // 066B start microprogram directly

        /// <summary>Drain the octobus reply the station just emitted and return its status/ETYPE high
        /// byte (frames[3] &amp; 0xFF): 0x00 = MFACK (Messack), 0xFF = MFNACK (Messnak); -1 if no reply.
        /// Same drain mechanism as OctobusND5000Tests.AccpCommand_GenericMessack_RepliesOnSrcOmd.</summary>
        private int DrainReplyStatusByte()
        {
            List<ushort> frames = new List<ushort>();
            int idle = 0, guard = 0;
            while (idle < 100 && guard++ < 20000)
            {
                if ((octobus.Read(2) & 0x0008) != 0) { frames.Add(octobus.Read(0)); idle = 0; }
                else { octobus.Clock(); idle++; }
            }
            return frames.Count >= 4 ? (frames[3] & 0xFF) : -1;
        }

        // ═══════════════════════════════════════════════════════
        // 0. High-level SAMSON microcode-INIT replica (#56, 2026-08-23)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ApplySamsonInitState_ActuallyClearsEveryRegister_NotJustFlag()
        {
            // Prove the replica APPLIES the post-INIT state, not merely that it "thinks it did":
            // poison every register, apply, then read each one BACK and require it is 0, plus the
            // microcode-IDLE park. Behaviour measured 2026-08-23 (MicrocodeStartupStateProbeTests):
            // the functional interpreter's post-INIT state is a clean register file parked at IDLE.
            //
            // Uses the SetUp cpu (the real bring-up target). Poison inline, apply, then assert with
            // TOP-LEVEL sequential Assert.That reads - the pattern proven deterministic here. (Reading
            // the register file lazily inside an Assert.Multiple lambda re-read a pre-clear value in
            // this project; the STAMIC0 command test covers the station-attached ACCP observables.)
            cpu.regs.P = 0xDEAD0000;
            cpu.regs.L = 0xDEAD0001;
            cpu.regs.B = 0xDEAD0002;
            cpu.regs.R = 0xDEAD0003;
            cpu.regs.I1 = 0xDEAD0004;
            cpu.regs.I4 = 0xDEAD0007;
            cpu.regs.A1 = 0xDEAD0008;
            cpu.regs.A4 = 0xDEAD000B;
            cpu.regs.E1 = 0xDEAD000C;
            cpu.regs.E4 = 0xDEAD000F;
            // Poison ST1/ST2 in DEFINED flag bits only (ST1 bit5=Z=0x20; ST2 bit6=PGF=0x40). ST2's
            // reserved bits 42-63 are raw storage that Status.Clear() legitimately does NOT scrub, so
            // poisoning them would test a non-contract; the defined flags ARE cleared by INIT.
            cpu.regs.ST.ST1 = 0x00000020; // Z
            cpu.regs.ST.ST2 = 0x00000040; // PGF
            // precondition: the poison really landed, so "== 0" below is a real change
            Assert.That(cpu.regs.P, Is.EqualTo(0xDEAD0000u), "precondition: register poisoned");
            Assert.That(cpu.regs.ST.ST1, Is.EqualTo(0x00000020u), "precondition: ST1 poisoned");
            Assert.That(cpu.regs.ST.ST2, Is.EqualTo(0x00000040u), "precondition: ST2 poisoned");

            cpu.ApplyND5000InitState();

            Assert.That(cpu.regs.P, Is.EqualTo(0u), "P cleared");
            Assert.That(cpu.regs.L, Is.EqualTo(0u), "L cleared");
            Assert.That(cpu.regs.B, Is.EqualTo(0u), "B cleared");
            Assert.That(cpu.regs.R, Is.EqualTo(0u), "R cleared");
            Assert.That(cpu.regs.I1, Is.EqualTo(0u), "I1 cleared");
            Assert.That(cpu.regs.I4, Is.EqualTo(0u), "I4 cleared");
            Assert.That(cpu.regs.A1, Is.EqualTo(0u), "A1 cleared");
            Assert.That(cpu.regs.A4, Is.EqualTo(0u), "A4 cleared");
            Assert.That(cpu.regs.E1, Is.EqualTo(0u), "E1 cleared");
            Assert.That(cpu.regs.E4, Is.EqualTo(0u), "E4 cleared");
            Assert.That(cpu.regs.ST.ST1, Is.EqualTo(0u), "ST1 cleared");
            Assert.That(cpu.regs.ST.ST2, Is.EqualTo(0u), "ST2 cleared");
            Assert.That(cpu.SamsonInitApplied, Is.True, "SamsonInitApplied set");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.WAIT),
                "parked in the microcode IDLE loop (StopMode.WAIT)");
        }

        [Test]
        public void Stamic0Command_AppliesInitToCpu_AndMakesAccpAlive()
        {
            // Drive the REAL STAMIC0 (066B) octobus command and prove it wires through to ACTUAL
            // state that SINTRAN/the ACCP observe - the whole point of the high-level replica.
            // Assertions here use the ACCP-visible observables (the ALIVE Messack/Messnak the CMALI
            // probe reads, and SamsonInitApplied), NOT a raw CPU register read (the register-clearing
            // contract is proven deterministically by ApplySamsonInitState_ActuallyClearsEveryRegister
            // on a bare CPU; reading raw registers through this live station harness is racy).

            // Precondition: not applied yet.
            Assert.That(cpu.SamsonInitApplied, Is.False, "precondition: INIT not applied before STAMIC0");

            // ALIVE before start: STOPMIC first to force the not-running state, then ALIVE must Messnak.
            SendAccp(srcOmd: 4, STOPMIC);
            DrainReplyStatusByte();                          // discard the STOPMIC ack
            SendAccp(srcOmd: 4, ALIVE);
            Assert.That(DrainReplyStatusByte(), Is.EqualTo(0xFF),
                "ALIVE before STAMIC0 must be Messnak (0xFF MFNACK - microprogram stopped)");

            // STAMIC0: the command path must apply the high-level INIT to the functional CPU and mark
            // the microprogram running.
            // WITH ITS TWO ADDRESS BYTES (2026-09-18). SINTRAN sends STAMIC0 as `36 00 00` - the
            // command plus a 16-bit control-store start address - and the real ACCP firmware sends
            // NO REPLY to a bare 0x36 (measured: parameter-length sweep, first answer at 2 bytes).
            // This test used to send it bare, which the station now drops exactly as the card does.
            SendAccp(srcOmd: 4, STAMIC0, 0x00, 0x00);
            DrainReplyStatusByte();                          // discard the STAMIC0 ack
            Assert.That(cpu.SamsonInitApplied, Is.True,
                "STAMIC0 command must apply the high-level INIT to the functional CPU (SamsonInitApplied set BY THE COMMAND)");

            // ALIVE after start: now Messack (this is exactly what SINTRAN's CMALI probe reads to
            // decide the microcode is downloaded and running).
            SendAccp(srcOmd: 4, ALIVE);
            Assert.That(DrainReplyStatusByte(), Is.EqualTo(0x00),
                "ALIVE after STAMIC0 must be Messack (0x00 MFACK - microprogram running)");
        }

        [Test]
        public void Rmicv_Watchdog_AnsweredWithVersionAndCpuParameter_OnFunctionalPath()
        {
            // 3RMICV is SINTRAN's alive gate: N500TMR declares the microcode running iff the
            // watchdog message returns N5STA==ANSWER(3) (RP-P2-N500.NPL:127642); otherwise it
            // prints "ACCP terminated; Microprogram has stopped" (err 2166B). Prove the FUNCTIONAL
            // path answers it with the ACTUAL identity values the servicer holds - version at HW
            // offset 7, CPU parameter at HW offset 0o10 - not just the status word. [#56]
            ushort expectedVersion = station.Servicer.MicroVersion;
            ushort expectedCpuPar = station.Servicer.CpuParameter;
            Assert.That(expectedVersion, Is.EqualTo((ushort)0x2E9A),
                "precondition: servicer holds the B30 version 0x2E9A");

            Build3RMicvMessage();
            ActivateMessage();
            station.ServiceMailbox();

            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "3RMICV answered: N5STA=ANSWER(3) (the alive gate SINTRAN checks)");
            Assert.That(MsgField(7), Is.EqualTo(expectedVersion),
                "microcode version returned at message HW offset 7 == the servicer's actual value");
            Assert.That(MsgField(0x08), Is.EqualTo(expectedCpuPar),
                "CPU parameter returned at message HW offset 0o10 == the servicer's actual value");
        }

        // ═══════════════════════════════════════════════════════
        // 1. SAMSON context-block start (R2) exercised via the station
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Samson3Start_ContextBlockLoaded_CpuUnparksAtP()
        {
            PlaceContextBlock(SWAPPER_P);
            Build3StartMessage();
            ActivateMessage();

            // One IDLE poll iteration on the (would-be) CPU thread.
            // NOTE: a TAKEN start returns false — "nothing was ANSWERED" — because
            // the activation message stays WAITING and is answered at the later
            // stop (the documented M1 answer-at-stop model). The proof the poll
            // took the start is the CPU state + the active-message slot below.
            bool serviced = station.ServiceMailbox();

            Assert.That(serviced, Is.False,
                "a taken start answers nothing yet (message stays WAITING until the stop)");
            Assert.That(cpu.regs.PC, Is.EqualTo(SWAPPER_P),
                "P loaded from the SAMSON context block at ctx = 0o4000 + 0o400*(X5CPU+1)");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE),
                "CPU armed for execution (un-parked) by the taken start");
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "a taken start leaves the activation message WAITING — answered at the next stop");
            Assert.That(station.Servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG),
                "the activation message is the active answer-in-place target");
        }

        [Test]
        public void Samson3Start_ContextBlockPZero_Declines_ImmediateAnswer()
        {
            // P == 0 in the context block: nothing runnable — the bridge declines
            // and the servicer answers the message immediately (the visible
            // placeholder), exactly like the ND500 no-image decline.
            PlaceContextBlock(0);
            Build3StartMessage();
            ActivateMessage();

            bool serviced = station.ServiceMailbox();

            Assert.That(serviced, Is.True, "the message was serviced");
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "P == 0 -> declined start answers immediately");
            Assert.That(station.Servicer.ActiveProcessMessageAddress, Is.EqualTo(0u),
                "no process is active after a declined start");
        }

        // ═══════════════════════════════════════════════════════
        // 2. The swapper-alive canary: start -> MON 377B -> GIVEINT to ND-100
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Samson3Start_ThenMon377_SwapperAliveCanary_GiveintFrameReachesNd100()
        {
            CaptureSysparOmd();
            Assert.That(station.LSysparWord1, Is.EqualTo(0x0108),
                "precondition: word 1 = N100IDENT<<8 | 5OMDNO(10B) captured from CMSYSPAR (its station byte drives the GIVEINT word)");

            PlaceContextBlock(SWAPPER_P);
            Build3StartMessage();
            ActivateMessage();

            // A taken start returns false (answers nothing until the stop); the
            // CPU state is the proof it was taken.
            station.ServiceMailbox();
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "process running");
            Assert.That(station.Servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG),
                "active answer-in-place message set");

            // Drain the activation-time GIVEINT frames the fabric may already hold
            // (ITOFIFOQ ring inserts do not send frames; the answer path does), so
            // the NEXT frame we read is the MON-stop answer.
            DrainReceiveFifo();

            // The running process issues MON 377B with one parameter in its memory.
            cpu.WriteVirtualMemory32(0x500, 0xAABBCCDD);
            cpu.PendingCallArgCount = 1;
            cpu.PendingCallArgAddresses[0] = 0x500;
            cpu.PendingCallReturnAddress = 0x00001042; // L — microcode does P := L [V §3.8]

            uint resume = cpu.HandleIndirectSegmentCall(SEG31_CAPABILITY, MON_SWAPPER_ALIVE);

            // CPU side: parked awaiting the 3MONCO restart, resume = CALLG return.
            Assert.That(resume, Is.EqualTo(0x00001042u), "resume point = CALLG return address (L)");
            // Masking with WAIT before comparing makes EVERY non-parked outcome print as
            // "But was: NONE", which hides whether the CPU stayed running (sink never
            // reached) or was HALTed (sink reached but DECLINED the call - the
            // "not taken" branch in HandleIndirectSegmentCall). Report the real mode.
            Assert.That(cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT),
                $"CPU parks awaiting 3MONCO after the MON call - actual stopMode={cpu.StopMode}, "
                + $"activeMsg=0x{station.Servicer.ActiveProcessMessageAddress:X8}, "
                + $"monSink={(cpu.MonitorCallSink != null ? "attached" : "NULL")}, "
                + $"lastStopReason='{cpu.LastStopReason}'");

            // The MOCALL stop record landed in the ACTIVATION message [V §3.8/§3.10].
            Assert.That(MsgField(N5MessageOffsets.STOPR), Is.EqualTo(1), "STOPR = MOCALL(1)");
            Assert.That(MsgField(N5MessageOffsets.NUMPA), Is.EqualTo(1), "NUMPA = argc");
            Assert.That(MsgField(N5MessageOffsets.MCNO), Is.EqualTo((ushort)MON_SWAPPER_ALIVE),
                "MCNO = MON 377B (the swapper-alive canary number)");
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer), "N5STA = ANSWER(3)");
            Assert.That(station.Servicer.ActiveProcessMessageAddress, Is.EqualTo(0u),
                "process no longer active after the answered stop");

            // Octobus END-TO-END: the GIVEINT tail put the interrupt frame into the
            // ND-100 card's receive FIFO. The word is 100401B (C bit + payload 0x01)
            // derived from the captured 5OMDNO — the XN500 drain doorbell.
            Assert.That(PumpUntilRx(), Is.True, "GIVEINT frame reached the FIFO (after bus latency)");
            ushort received = octobus.Read(0);
            Assert.That(received & 0x8000, Is.EqualTo(0x8000), "C bit set on the GIVEINT interrupt frame");
            Assert.That(received & 0x00FF, Is.EqualTo(0x0001),
                "payload low bits of 100401B — the 5OMDNO-derived answer doorbell");

            // The ring producer index advanced for the answer notification.
            Assert.That(ReadWord(HEADER + 4 * 2), Is.Not.EqualTo(0),
                "X5FYL advanced by the GIVEINT ring insert");
        }

        /// <summary>Read and discard any frames sitting in the ND-100 receive FIFO
        /// (status bit 3 = data available), so a later Read(0) returns the frame
        /// we care about. Bounded to avoid spinning on a stuck FIFO.</summary>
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
                if ((octobus.Read(2) & 0x0008) != 0) { octobus.Read(0); idle = 0; } // +2 status bit 3 = RX ready
                else { octobus.Clock(); idle++; }
            }
        }
    }
}
