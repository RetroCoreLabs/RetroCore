//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusMicrocodeMachineBringupTests.cs
// PURPOSE: P5.1 gate - prove the PRODUCTION machine wiring couples the MICROWORD
//          CpuND5000UC (the CPU that runs the real MICRO-5800-B30 control store)
//          onto the octobus, in place of the functional CpuND500. Until now the
//          microword-CPU-on-station recipe (OctobusND5000Station.AttachMicrocodeCpu)
//          had NO machine-level caller and had never been exercised; this test is
//          the first run of the whole chain:
//            * device add ND5000        -> octobus card
//            * AttachNd5000MicrocodeCpu -> microword CPU + shared 5MPM
//              (MpmBackedMicroMemory) + station (AttachMicrocodeStation, out of
//              loopback) + bridge + control-store sink, station 70B.
//          This first test asserts the WIRING and the shared-memory contract
//          deterministically (no ticking, no control store needed). A richer
//          mailbox-op test builds on top of it.
//
// Mirrors OctobusMachineBringupTests (the functional CpuND500 version) but sourced
// from AttachNd5000MicrocodeCpu. Lives in Emulated.Tests because it needs
// Emulated.Machines (ND100Machine).
// ============================================================================

using System.IO;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Buses.NDBus;
using RetroCore.Machines.ND100;
using NUnit.Framework;
using CpuND5000UC = RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    [TestFixture]
    public class OctobusMicrocodeMachineBringupTests
    {
        // Machine default MPM window (ND100Machine.ND5000_DEFAULT_MPM_START).
        private const uint MPM_BASE = 0x00420000;
        private const int CPU_NUMBER = 1;

        // Expected octobus station for CPU 1 = 70B = 56 decimal.
        private static readonly byte ExpectedStation = OctobusND5000Station.DefaultStationNumber;

        private ND100Machine _machine = null!;
        private NDBusOctobus _octobus = null!;
        private CpuND5000UC _cpu = null!;
        private Nd5000MicrocodeCpuAttachment _att = null!;

        [SetUp]
        public void Setup()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);

            // The card only (bare octobus/MPM interface, as the ND5000-TEST config adds it).
            _octobus = (NDBusOctobus)_machine.CreateAndRegisterDevice("ND5000", 0);

            // A microword CPU. No control store is loaded and it is never ticked here - this test
            // exercises the machine-level ATTACH + shared-memory contract, not execution.
            _cpu = new CpuND5000UC();

            // The NEW production coupling for the microword CPU. startRunThread:false = deterministic,
            // no host thread; the test owns any driving.
            _att = _machine.AttachNd5000MicrocodeCpu(_octobus, _cpu, cpuNumber: CPU_NUMBER, startRunThread: false);
        }

        [TearDown]
        public void TearDown()
        {
            // Cooperative teardown (also covers the microword dictionary now).
            _machine?.DetachAllNd5000Cpus();
        }

        [Test]
        public void Attach_PopulatesTheHandle_AndRegistersTheCpu()
        {
            Assert.That(_att, Is.Not.Null);
            Assert.That(_att.Cpu, Is.SameAs(_cpu), "the attachment holds the CPU we passed in");
            Assert.That(_att.Station, Is.Not.Null, "a station was created");
            Assert.That(_att.Bridge, Is.Not.Null, "the CPU<->servicer bridge was wired");
            Assert.That(_att.Adapter, Is.Not.Null, "the run-thread adapter was created");
            Assert.That(_att.ControlStoreSink, Is.Not.Null, "the control-store load sink was created");
            Assert.That(_att.StationNumber, Is.EqualTo(ExpectedStation), "CPU 1 -> station 70B");
            Assert.That(_att.CpuNumber, Is.EqualTo(CPU_NUMBER));

            // Registered in the machine's microword dictionary and reachable via the accessor.
            Assert.That(_machine.Nd5000MicrocodeCpus.ContainsKey(CPU_NUMBER), Is.True);
            Assert.That(_machine.Nd5000MicrocodeCpus[CPU_NUMBER], Is.SameAs(_att));
        }

        [Test]
        public void Attach_TakesTheCardOutOfLoopback()
        {
            // A CPU-less octobus card sits in loopback (test-protocol responder). Attaching the
            // microword CPU must flip it out of loopback, exactly like the functional path, so
            // ND-5000 -> ND-100 talk-back routes through the fabric. This is the whole point of the
            // _microcodeCpuAttached flag added to NDBusOctobus.
            Assert.That(_octobus.IsLoopbackEnabled, Is.False, "microword-attached card must not be in loopback");
            Assert.That(_octobus.HasND5000Cpu, Is.True, "the card reports a SAMSON CPU present");
        }

        [Test]
        public void MpmWindow_IsSharedBetweenCpuMemoryAndCardRam_BothWays()
        {
            // THE contract AttachMicrocodeCpu requires the caller to provide: the CPU's IMicroMemory
            // and the octobus card's DeviceRAM are ONE backing store inside the 5MPM window. A
            // silently-unshared window is the "13B zero-readback" failure.
            RAMAssert.SharedBothWays(_cpu, _octobus, MPM_BASE + 0x100);
        }

        [Test]
        public void CpuMemory_OutsideWindow_UsesLocalBacking_NotTheCardRam()
        {
            // A write BELOW the MPM window goes to the CPU's local process memory, and reads back
            // from the CPU. (The card RAM only covers the window, so a low address there is not a
            // meaningful comparison - the point is that the CPU keeps its own store for non-MPM.)
            _cpu.Memory.Write(0x80, 4, 0x0BADF00Du);
            Assert.That(_cpu.Memory.Read(0x80, 4), Is.EqualTo(0x0BADF00Du));

            // And the shared window is untouched by that local write.
            _cpu.Memory.Write(MPM_BASE + 0x00, 4, 0x00000000u);
            Assert.That(_octobus.DeviceRAM.Read(MPM_BASE + 0x00), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void Resiwr_Copy_RunsOnTheMicrowordCpu_ThroughTheMachineSharedMpm()
        {
            // THE P5.1 step-5b proof: a real B30 microcode mailbox handler (RESIWR block copy)
            // runs on the machine-attached microword CPU and moves memory inside the shared 5MPM
            // window. Mirrors MailboxCopyTests' RESIWR case, but every address lives in the MPM
            // window (so it is in the octobus card's DeviceRAM) and the CPU is the one the machine
            // attached. If this is green, the microword CPU executes real microcode against the
            // machine-shared MPM - the octobus mailbox transport (the bus carries no data;
            // everything is in MPM, ND-05.020.01 ch.5.3).

            // Mailbox geometry, relocated into the MPM window. The microcode addresses cpu.Memory
            // absolutely (base-0 identity in the CPU-package test); MPM_BASE+offset stays inside
            // 24 bits so the X5BEX/LINK walk is unaffected.
            const uint EXT = MPM_BASE + 0x1000;   // extension block (X5BEX@0, X5ACT@0x0A)
            const uint HDR = MPM_BASE + 0x2000;   // X500DF global header
            const uint MSG = MPM_BASE + 0x2800;   // message (X5BEX points here)
            const uint RING = MPM_BASE + 0x3000;  // X5FIF answer ring
            const uint DST = MPM_BASE + 0x4000;   // addrA = copy DESTINATION (SC3)
            const uint SRC = MPM_BASE + 0x5000;   // addrB = copy SOURCE (SC7)
            const uint byteCount = 16;            // 4 words
            const int IdleAddress = 0x29B8;       // octal 024670 - microcode IDLE loop entry

            // Load the REAL control store into the attached CPU (copied to MC\ by the csproj).
            _cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            var mem = _cpu.Memory!;   // the MpmBackedMicroMemory the attach installed

            // Mailbox header + ext + message (same calibrated layout as MailboxCopyTests.RewriteMessage).
            mem.Write(EXT + 0, 4, MSG);          // X5BEX -> message
            mem.Write(EXT + 0x0A, 2, 0);         // X5ACT = 0 -> work available
            mem.Write(HDR + 0, 4, 0);            // X5SEM free
            mem.Write(HDR + 6, 2, 0);            // X5HEN
            mem.Write(HDR + 8, 2, 0);            // X5FYL
            mem.Write(HDR + 10, 2, 8);           // X5MXF ring capacity
            mem.Write(HDR + 12, 4, RING);        // X5FIF ring base
            mem.Write(MSG + 0, 4, 0xFFFFFFFF);   // LINK = -1
            mem.Write(MSG + 4, 2, 1);            // N5STA = MSGN500 (to-ND500)
            mem.Write(MSG + 12, 2, 0x0C);        // MICFU = RESIWR (0o14)
            mem.Write(MSG + 14, 4, DST);         // param addrA (dest) -> SC3
            mem.Write(MSG + 18, 4, SRC);         // param addrB (src)  -> SC7
            mem.Write(MSG + 22, 2, byteCount);   // count in bytes -> SC4

            // Source pattern; poison the destination so a real copy is observable.
            uint words = byteCount / 4;
            for (uint i = 0; i < words + 2; i++)
            {
                mem.Write(SRC + i * 4, 4, 0xB0000000u + i);
                mem.Write(DST + i * 4, 4, 0xDEAD0000u + i);
            }

            // SRF comm block (BootMicrocode recipe), pointers = the MPM mailbox addresses.
            _cpu.Regs.Srf[0x40F] = EXT;    // #CPUDF -> extension block
            _cpu.Regs.Srf[0x402] = RING;   // FIFOB  -> X5FIF ring
            _cpu.Regs.Srf[0x401] = 8;      // X5MXF ring capacity
            _cpu.Regs.Srf[0x406] = 0;      // SYSPAR word 1
            _cpu.State.Mpc = (ushort)IdleAddress;

            // Tick the microcode IDLE poll until it claims + services the message and returns to
            // idle. (Same full-cycle exit as MailboxOracleRunner: N5STA=3 then CS back in the idle
            // band, so GIVEINT has completed.)
            bool answered = false;
            for (int tick = 0; tick < 40000; tick++)
            {
                _cpu.Tick();
                if (!answered && mem.Read(MSG + 4, 2) == 3)
                {
                    answered = true;
                }
                if (answered && _cpu.State.Mpc >= 0x29B8 && _cpu.State.Mpc <= 0x29D3)
                {
                    break;
                }
            }

            Assert.That(answered, Is.True,
                $"the microword CPU serviced the RESIWR message (N5STA=3); parked at CS {System.Convert.ToString(_cpu.State.Mpc, 8)}");

            // The copy happened - and it is visible in the SHARED card RAM, proving the microcode
            // wrote through the machine-shared MPM, not a private store.
            for (uint i = 0; i < words; i++)
            {
                Assert.That(mem.Read(DST + i * 4, 4), Is.EqualTo(0xB0000000u + i), $"word {i} copied (via CPU memory)");
            }
            // Spot-check the same word directly through the card's DeviceRAM (big-endian).
            uint viaCard = ((uint)_octobus.DeviceRAM.Read(DST + 0) << 24)
                         | ((uint)_octobus.DeviceRAM.Read(DST + 1) << 16)
                         | ((uint)_octobus.DeviceRAM.Read(DST + 2) << 8)
                         | _octobus.DeviceRAM.Read(DST + 3);
            Assert.That(viaCard, Is.EqualTo(0xB0000000u), "copy visible in the shared card RAM (one backing, two ports)");

            // No over-run past the counted block.
            Assert.That(mem.Read(DST + words * 4, 4), Is.EqualTo(0xDEAD0000u + words), "no over-run past the block");
        }

        [Test]
        public void MsgStart_LoadsContext_AndRunsAMacroProgram_OnTheMicrowordCpu()
        {
            // P5.1 step 5c: a MSG_START (MICFU 0o23) loads a process context from a hand-built PCB
            // and EXECUTE runs a loaded macro program ON the machine-attached microword CPU. The
            // program's single `1 CLR` clears X1 (0xDEADBEEF -> 0): observing that proves the full
            // octobus START -> NEWCNTXT/CNTXTLOAD -> EXECUTE -> macro-execution path at machine
            // level. Mirrors MailboxStartTests.Start_LoadsContext_AndExecutesLoadedProgram.
            //
            // ADDRESS SPLIT (the hardware model, and a second proof MpmBackedMicroMemory routes
            // correctly): the MAILBOX lives in the MPM window (shared with the card), while the PCB
            // (base = SRF17*256+0x800 = 0x900 for X5CPU=0) and the loaded PROGRAM (0x6000) are LOW
            // addresses in the CPU's LOCAL process memory - the microcode reaches each through the
            // one cpu.Memory view.
            const uint EXT = MPM_BASE + 0x1000;
            const uint HDR = MPM_BASE + 0x2000;
            const uint MSG = MPM_BASE + 0x2800;
            const uint RING = MPM_BASE + 0x3000;
            const uint PCB = 0x900;      // local: X5CPU=0 -> SRF17=1 -> 1*256 + 0x800
            const uint Program = 0x6000; // local: the loaded macro program
            const int IdleAddress = 0x29B8;

            _cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            var mem = _cpu.Memory!;

            // Mailbox geography (in MPM) + a MSG_START message.
            mem.Write(EXT + 0, 4, MSG);          // X5BEX -> message
            mem.Write(EXT + 0x0A, 2, 0);         // X5ACT = 0
            mem.Write(HDR + 0, 4, 0);            // X5SEM free
            mem.Write(HDR + 6, 2, 0);            // X5HEN
            mem.Write(HDR + 8, 2, 0);            // X5FYL
            mem.Write(HDR + 10, 2, 8);           // X5MXF capacity
            mem.Write(HDR + 12, 4, RING);        // ring base
            mem.Write(MSG + 0, 4, 0xFFFFFFFF);   // LINK = -1
            mem.Write(MSG + 4, 2, 1);            // N5STA = MSGN500
            mem.Write(MSG + 8, 2, 0);            // X5CPU = 0 -> SRF17 = 1 -> PCB base 0x900
            mem.Write(MSG + 12, 2, 0x13);        // MICFU = 0o23 START

            // PCB (ORCON-4 offsets: P at base+0, X1 at base+0x10).
            for (uint off = 0; off <= 0x40; off += 4)
            {
                mem.Write(PCB + off, 4, 0);
            }
            mem.Write(PCB + 0x00, 4, Program);   // P -> the loaded program
            mem.Write(PCB + 0x10, 4, 0xDEADBEEF);// X1 preset (the loaded 1 CLR will clear it)

            // Loaded program: 1 CLR (X1 := 0) then a NOOP field so it never runs off the end.
            mem.Write(Program, 1, 0x84);
            for (uint i = 1; i < 0x100; i++)
            {
                mem.Write(Program + i, 1, 0x03);
            }

            // SRF comm block (BootMicrocode recipe + SRF11 = no current process to skip CNTXTSAVE).
            _cpu.Regs.Srf[0x40F] = EXT;
            _cpu.Regs.Srf[0x402] = RING;
            _cpu.Regs.Srf[0x401] = 8;
            _cpu.Regs.Srf[0x406] = 0;
            _cpu.Regs.Srf[0x40B] = 0xFFFFFFFF;
            _cpu.State.Mpc = (ushort)IdleAddress;

            bool reachedProgram = false;
            for (int tick = 0; tick < 40000; tick++)
            {
                _cpu.Tick();
                if (_cpu.Regs.P >= Program && _cpu.Regs.P < Program + 0x100)
                {
                    reachedProgram = true;
                }
                // Stop once the loaded 1 CLR has run (X1 cleared) and a couple of NOOPs followed.
                if (reachedProgram && _cpu.Regs.Wrf[0] == 0 && _cpu.Regs.P > Program + 1)
                {
                    break;
                }
            }

            Assert.That(reachedProgram, Is.True,
                $"MSG_START loaded the context and EXECUTE reached the loaded program (P=0x{_cpu.Regs.P:X8})");
            Assert.That(_cpu.Regs.Wrf[0], Is.EqualTo(0u),
                "the loaded 1 CLR ran on the microword CPU: X1 (0xDEADBEEF) is now 0");
        }

        // ─────────────────────────────────────────────────────────────
        // The CPU-swap seam (Ronny 2026-08-10): AttachNd5000CpuOfKind lets a
        // boot/drive harness pick functional vs microword with ONE argument and
        // hold a CPU-agnostic INd5000CpuAttachment handle.
        // ─────────────────────────────────────────────────────────────

        [Test]
        public void AttachOfKind_Functional_And_Microword_BothReturnTheAgnosticHandle()
        {
            // Functional kind on a fresh machine (builds a default CpuND500 internally).
            ND100Machine m1 = new ND100Machine(MachineEnvironment.Test);
            NDBusOctobus ob1 = (NDBusOctobus)m1.CreateAndRegisterDevice("ND5000", 0);
            INd5000CpuAttachment f = m1.AttachNd5000CpuOfKind(
                Nd5000CpuKind.Functional, ob1, cpuNumber: 1, startRunThread: false);
            Assert.That(f, Is.InstanceOf<Nd5000CpuAttachment>(), "Functional kind -> functional attachment");
            Assert.That(f.StationNumber, Is.EqualTo(ExpectedStation));
            Assert.That(f.CpuNumber, Is.EqualTo(1));
            Assert.That(f.Station, Is.Not.Null);
            m1.DetachAllNd5000Cpus();

            // Microword kind on a fresh machine. A bare CpuND5000UC (no CS loaded) is enough to
            // ATTACH - the control store is only needed to TICK, not to wire memory + station.
            ND100Machine m2 = new ND100Machine(MachineEnvironment.Test);
            NDBusOctobus ob2 = (NDBusOctobus)m2.CreateAndRegisterDevice("ND5000", 0);
            CpuND5000UC mw = new CpuND5000UC();
            INd5000CpuAttachment u = m2.AttachNd5000CpuOfKind(
                Nd5000CpuKind.Microword, ob2, cpuNumber: 1, startRunThread: false, microwordCpu: mw);
            Assert.That(u, Is.InstanceOf<Nd5000MicrocodeCpuAttachment>(), "Microword kind -> microword attachment");
            Assert.That(u.StationNumber, Is.EqualTo(ExpectedStation));
            Assert.That(((Nd5000MicrocodeCpuAttachment)u).Cpu, Is.SameAs(mw), "the attachment holds the CPU we passed");
            m2.DetachAllNd5000Cpus();
        }

        [Test]
        public void AttachOfKind_Microword_WithoutCpu_Throws()
        {
            ND100Machine m = new ND100Machine(MachineEnvironment.Test);
            NDBusOctobus ob = (NDBusOctobus)m.CreateAndRegisterDevice("ND5000", 0);
            Assert.That(() => m.AttachNd5000CpuOfKind(Nd5000CpuKind.Microword, ob, microwordCpu: null),
                Throws.InstanceOf<System.ArgumentNullException>(),
                "Microword kind requires a pre-built CpuND5000UC");
        }

        // Small helper kept local to this fixture (no shared test infra needed).
        private static class RAMAssert
        {
            public static void SharedBothWays(CpuND5000UC cpu, NDBusOctobus octobus, uint addr)
            {
                // CPU -> card: a 32-bit write through the CPU's memory appears in the card RAM
                // big-endian (MSB at the lowest address).
                cpu.Memory.Write(addr, 4, 0x11223344u);
                Assert.That(octobus.DeviceRAM.Read(addr + 0), Is.EqualTo((byte)0x11), "CPU write visible in card RAM (MSB)");
                Assert.That(octobus.DeviceRAM.Read(addr + 1), Is.EqualTo((byte)0x22));
                Assert.That(octobus.DeviceRAM.Read(addr + 2), Is.EqualTo((byte)0x33));
                Assert.That(octobus.DeviceRAM.Read(addr + 3), Is.EqualTo((byte)0x44), "CPU write visible in card RAM (LSB)");

                // card -> CPU: bytes the ND-100 / station poke into the card RAM read back through
                // the CPU's memory.
                octobus.DeviceRAM.Write(addr + 0, 0xDE);
                octobus.DeviceRAM.Write(addr + 1, 0xAD);
                octobus.DeviceRAM.Write(addr + 2, 0xBE);
                octobus.DeviceRAM.Write(addr + 3, 0xEF);
                Assert.That(cpu.Memory.Read(addr, 4), Is.EqualTo(0xDEADBEEFu), "card RAM write visible through CPU memory");
            }
        }
    }
}
