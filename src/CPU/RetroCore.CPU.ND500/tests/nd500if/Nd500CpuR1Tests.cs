//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500CpuR1Tests.cs
// PURPOSE: R1a - the real CpuND500 behind the mailbox: ONE backing store
//          (the survey's two-backing-store gap), a real Reset, and the
//          21B-image process-context load.
//   - MPM routing: with SetMpmMemory attached, the CPU's own fetch/data path
//     reads the SAME bytes the ND-100 window (Port A) exposes - both via the
//     plain low-physical convention (ND-500 address 0 = window start,
//     live MEM-CONF) and the bit-31 convention.
//   - End-to-end: a 14B ResidentWrite download through the REAL 3022 host is
//     visible to the CPU's virtual-memory reads - code downloaded via the
//     mailbox can actually be executed.
//   - Reset: clears the register file + stop state (was a no-op pre-R1).
//   - StartProcessFromRegisterImage: P lands in the LIVE register object
//     (gotcha #4: the constructor ignores the Registers instance passed in).
//
// Sources: ND500-MICROCODE-INTEGRATION-ARCHITECTURE-2026-07-16.md R1 block,
//   CpuND500 survey 2026-07-17, ND500-MAILBOX-MESSAGE-CATALOG.md 7c.
// ============================================================================

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("R1")]
    public class Nd500CpuR1Tests
    {
        private const uint MEMSIZE = 1 * 1024 * 1024;
        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x10000; // 64KB window for the unit tests

        private GenericMachineMemory mem;
        private SystemBusAdapter systemBus;
        private CpuND500 cpu;

        [SetUp]
        public void Setup()
        {
            mem = new GenericMachineMemory(MEMSIZE);
            systemBus = new SystemBusAdapter(mem);
            cpu = new CpuND500(new Registers(), systemBus);
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
        }

        // ═══════════════════════════════════════════════════════
        // One backing store: MPM routing in the CPU's own memory path
        // ═══════════════════════════════════════════════════════

        [Test]
        public void MpmAttached_CpuReads_WhatPortA_Wrote()
        {
            var ram = new RAM(MPM_BASE, MPM_SIZE, "r1-mpm");
            cpu.SetMpmMemory(ram, MPM_SIZE);

            // Port A (ND-100 window) writes a big-endian halfword at offset 0x100
            ram.Write(MPM_BASE + 0x100, 0x12);
            ram.Write(MPM_BASE + 0x101, 0x34);

            // The CPU's OWN data path (MMU off: VA = PA; PA < window size routes
            // to the MPM - the live "ND-500 address 0 = window start" model):
            Assert.That(cpu.ReadVirtualMemory(0x100), Is.EqualTo(0x12), "byte read via the CPU path");
            Assert.That(cpu.ReadVirtualMemory16(0x100), Is.EqualTo(0x1234), "halfword read via the CPU path");
            Assert.That(cpu.FetchVirtualMemory(0x100), Is.EqualTo(0x12),
                "INSTRUCTION FETCH sees the same store - downloaded code is executable");
        }

        [Test]
        public void MpmAttached_CpuWrites_VisibleToPortA()
        {
            var ram = new RAM(MPM_BASE, MPM_SIZE, "r1-mpm");
            cpu.SetMpmMemory(ram, MPM_SIZE);

            cpu.WriteVirtualMemory16(0x200, 0xBEEF);

            Assert.That(ram.Read(MPM_BASE + 0x200), Is.EqualTo(0xBE), "Port A sees the CPU's write (hi)");
            Assert.That(ram.Read(MPM_BASE + 0x201), Is.EqualTo(0xEF), "Port A sees the CPU's write (lo)");
        }

        [Test]
        public void MpmAttached_Bit31Convention_RoutesToSameBytes()
        {
            var ram = new RAM(MPM_BASE, MPM_SIZE, "r1-mpm");
            cpu.SetMpmMemory(ram, MPM_SIZE);
            ram.Write(MPM_BASE + 0x300, 0xAB);

            Assert.That(cpu.ReadVirtualMemory(0x80000300), Is.EqualTo(0xAB),
                "bit-31 MPM convention and the low-physical convention hit the same byte");
        }

        [Test]
        public void MpmAttached_32BitAccess_BothDirections_BigEndian()
        {
            var ram = new RAM(MPM_BASE, MPM_SIZE, "r1-mpm");
            cpu.SetMpmMemory(ram, MPM_SIZE);

            // CPU write32 -> Port A sees MSB-first bytes
            cpu.WriteVirtualMemory32(0x400, 0x11223344);
            Assert.That(ram.Read(MPM_BASE + 0x400), Is.EqualTo(0x11), "32-bit write byte 0 (MSB)");
            Assert.That(ram.Read(MPM_BASE + 0x401), Is.EqualTo(0x22), "32-bit write byte 1");
            Assert.That(ram.Read(MPM_BASE + 0x402), Is.EqualTo(0x33), "32-bit write byte 2");
            Assert.That(ram.Read(MPM_BASE + 0x403), Is.EqualTo(0x44), "32-bit write byte 3 (LSB)");

            // Port A writes -> CPU read32 composes big-endian
            ram.Write(MPM_BASE + 0x410, 0xCA);
            ram.Write(MPM_BASE + 0x411, 0xFE);
            ram.Write(MPM_BASE + 0x412, 0xBA);
            ram.Write(MPM_BASE + 0x413, 0xBE);
            Assert.That(cpu.ReadVirtualMemory32(0x410), Is.EqualTo(0xCAFEBABE), "32-bit read via the CPU path");
        }

        [Test]
        public void MpmAttached_ByteWrite_VisibleToPortA()
        {
            var ram = new RAM(MPM_BASE, MPM_SIZE, "r1-mpm");
            cpu.SetMpmMemory(ram, MPM_SIZE);

            cpu.WriteVirtualMemory(0x500, 0x5A);

            Assert.That(ram.Read(MPM_BASE + 0x500), Is.EqualTo(0x5A), "single-byte CPU write lands in the shared RAM");
        }

        [Test]
        public void MpmAttached_Bit31Write_LandsInSameBytes()
        {
            var ram = new RAM(MPM_BASE, MPM_SIZE, "r1-mpm");
            cpu.SetMpmMemory(ram, MPM_SIZE);

            cpu.WriteVirtualMemory16(0x80000600, 0x0DDC);

            Assert.That(ram.Read(MPM_BASE + 0x600), Is.EqualTo(0x0D),
                "bit-31 write and low-physical write are the same cell (hi)");
            Assert.That(ram.Read(MPM_BASE + 0x601), Is.EqualTo(0xDC), "(lo)");
        }

        [Test]
        public void MpmAttached_Bit31OutOfWindow_HitsMpmBoundsGuard_NotSystemBus()
        {
            // Bit-31 = the MPM convention, PERIOD: an out-of-window offset must
            // hit the MPM helpers' bounds guards (read 0xFF, write dropped) -
            // never leak into the SystemBus where the address mask would wrap.
            var ram = new RAM(MPM_BASE, MPM_SIZE, "r1-mpm");
            cpu.SetMpmMemory(ram, MPM_SIZE);
            systemBus.WriteMemory(0x1234, 0x66); // a SystemBus cell a wrap could hit

            uint oob = 0x80000000u | (MPM_SIZE + 0x1234);
            Assert.That(cpu.ReadVirtualMemory(oob), Is.EqualTo(0xFF),
                "OOB bit-31 read = the MPM guard value, not SystemBus content");

            cpu.WriteVirtualMemory(oob, 0x99); // must be dropped by the guard
            Assert.That(systemBus.ReadMemory(0x1234), Is.EqualTo(0x66),
                "OOB bit-31 write must not corrupt SystemBus memory");
        }

        [Test]
        public void MpmAttached_BeyondWindow_PlainPhysical_FallsThroughToSystemBus()
        {
            // Plain physical addresses at/above the window size are NOT MPM -
            // they fall through to the SystemBus (local memory beyond the window).
            var ram = new RAM(MPM_BASE, MPM_SIZE, "r1-mpm");
            cpu.SetMpmMemory(ram, MPM_SIZE);

            uint beyond = MPM_SIZE + 0x100; // < MEMSIZE, so SystemBus-backed
            systemBus.WriteMemory(beyond, 0x42);
            Assert.That(cpu.ReadVirtualMemory(beyond), Is.EqualTo(0x42), "read falls through");

            cpu.WriteVirtualMemory(beyond, 0x43);
            Assert.That(systemBus.ReadMemory(beyond), Is.EqualTo(0x43), "write falls through");
        }

        [Test]
        public void NoMpm_SystemBusPath_Unchanged()
        {
            // Pre-R1 behavior preserved: without SetMpmMemory everything goes to
            // the SystemBus exactly as before (all pre-R1 CPU tests rely on this).
            systemBus.WriteMemory(0x100, 0x77);
            Assert.That(cpu.ReadVirtualMemory(0x100), Is.EqualTo(0x77));

            cpu.WriteVirtualMemory16(0x200, 0x1122);
            Assert.That(systemBus.ReadMemory16(0x200), Is.EqualTo(0x1122));
        }

        [Test]
        public void EndToEnd_14BDownload_ThroughReal3022_VisibleToCpuFetch()
        {
            // The R1a money test: SINTRAN-style 14B ResidentWrite through the REAL
            // NDBusND500IF host lands where the CPU fetches.
            var nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(cpu); // hands DeviceRAM to SetMpmMemory (one array)

            // Source data in the MPM window (an ND-100 buffer): 4 bytes of "code"
            uint srcByteOffset = 0x4000;
            nd500IF.WriteSharedMemoryWord(srcByteOffset, 0xAD01);
            nd500IF.WriteSharedMemoryWord(srcByteOffset + 2, 0xBC02);

            // 14B message: dest ND-500 address 0x3000, src = ND-100 word address,
            // count 4 bytes (offsets per the microcode-verified layout).
            uint msgByteOffset = 0x1000;
            uint srcWordAddr = (nd500IF.SharedMemoryStart + srcByteOffset) >> 1;
            nd500IF.WriteSharedMemoryWord(msgByteOffset + 0, 0xFFFF); // LINK = -1
            nd500IF.WriteSharedMemoryWord(msgByteOffset + 2, 0xFFFF);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.ResidentWrite);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N500A * 2), 0);       // dest hi
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N500A_LO * 2), 0x3000); // dest lo
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(srcWordAddr >> 16));
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(srcWordAddr & 0xFFFF));
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.MCNO * 2), 4);       // NRBYT

            // ACT50 (MAR MS-first + CONTROL activate), then TERM5
            uint msgWordAddr = (nd500IF.SharedMemoryStart + msgByteOffset) >> 1;
            nd500IF.Write(1, (ushort)((msgWordAddr >> 16) & 0xFF));
            nd500IF.Write(1, (ushort)(msgWordAddr & 0xFFFF));
            nd500IF.Write(5, 5);
            nd500IF.Write(7, 0);

            // The CPU's fetch path must see the downloaded bytes at ND-500 0x3000:
            Assert.That(cpu.ReadVirtualMemory16(0x3000), Is.EqualTo(0xAD01),
                "the 14B download through the real 3022 is in the CPU's memory");
            Assert.That(cpu.FetchVirtualMemory(0x3000), Is.EqualTo(0xAD),
                "and the INSTRUCTION FETCH path sees it - the two-backing-store gap is closed");
        }

        // ═══════════════════════════════════════════════════════
        // Reset + StartProcess
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Reset_ClearsRegisters_AndStopState()
        {
            cpu.regs.PC = 0x1234;
            cpu.regs.I1 = 0xDEAD;
            cpu.regs.stopMode = StopMode.CRASHED;

            cpu.Reset();

            Assert.That(cpu.regs.PC, Is.EqualTo(0), "P cleared");
            Assert.That(cpu.regs.I1, Is.EqualTo(0), "register file cleared");
            // A real master-clear restarts the microcode at its IDLE loop - the
            // CPU re-parks (StopMode.WAIT), it does NOT begin executing at PC=0.
            // Leaving stopMode=NONE spins the run thread at PC=0 in garbage
            // (Bug A, 2026-07-18). AttachRealCpu parks the same way on attach.
            Assert.That(cpu.regs.stopMode, Is.EqualTo(StopMode.WAIT), "re-parked to microcode IDLE, not left running at PC=0");
        }

        [Test]
        public void StartProcess_LoadsP_IntoTheLiveRegisterObject()
        {
            // Gotcha #4: the ctor IGNORES the Registers passed in - the deposit
            // must land in cpu.CpuRegisters/regs (they are the same object).
            var deadRegs = new Registers();
            var cpu2 = new CpuND500(deadRegs, systemBus);

            // 21B image: register 0 = P = 0x00123456 (hi HW first), one register.
            ushort[] image = { 0x0012, 0x3456 };
            bool ok = cpu2.StartProcessFromRegisterImage(0, image);

            Assert.That(ok, Is.True);
            var live = (Registers)cpu2.CpuRegisters;
            Assert.That(live.PC, Is.EqualTo(0x00123456), "P lands in the LIVE register object");
            Assert.That(cpu2.regs.stopMode, Is.EqualTo(StopMode.NONE), "CPU armed");
            Assert.That(cpu2.PendingRegisterImage, Is.SameAs(image), "raw image kept for the unpinned mappings");
            if (!ReferenceEquals(deadRegs, cpu2.CpuRegisters))
            {
                Assert.That(deadRegs.PC, Is.EqualTo(0),
                    "the ctor-passed Registers object is dead - nothing may land there");
            }
        }

        [Test]
        public void StartProcess_RejectsNullAndOddImages()
        {
            Assert.That(cpu.StartProcessFromRegisterImage(0, null), Is.False);
            Assert.That(cpu.StartProcessFromRegisterImage(0, new ushort[] { 1 }), Is.False);
            Assert.That(cpu.StartProcessFromRegisterImage(0, new ushort[0]), Is.False);
        }

        [Test]
        public void StartProcess_NonZeroFirstRegister_KeepsP_ImageStaysPending()
        {
            cpu.regs.PC = 0x7777;
            ushort[] image = { 0x0000, 0x1111, 0x0000, 0x2222 };

            bool ok = cpu.StartProcessFromRegisterImage(3, image);

            Assert.That(ok, Is.True);
            Assert.That(cpu.regs.PC, Is.EqualTo(0x7777),
                "firstRegister != 0 means P is not in the image - P must not change");
            Assert.That(cpu.PendingRegisterImage, Is.SameAs(image), "image kept for the unpinned mapping");
            Assert.That(cpu.PendingRegisterImageFirst, Is.EqualTo(3));
        }

        [Test]
        public void StartProcess_ReArmsACrashedCpu()
        {
            cpu.regs.stopMode = StopMode.CRASHED;

            cpu.StartProcessFromRegisterImage(0, new ushort[] { 0x0000, 0x1000 });

            Assert.That(cpu.regs.stopMode, Is.EqualTo(StopMode.NONE),
                "StartProcess must clear the stop state - the CPU is being (re)started");
        }

        [Test]
        public void StartProcess_SecondLoad_ReplacesPendingImage()
        {
            ushort[] first = { 0x0000, 0x1000 };
            ushort[] second = { 0x0000, 0x2000, 0xAAAA, 0xBBBB };

            cpu.StartProcessFromRegisterImage(0, first);
            cpu.StartProcessFromRegisterImage(0, second);

            Assert.That(cpu.regs.PC, Is.EqualTo(0x2000), "latest image wins");
            Assert.That(cpu.PendingRegisterImage, Is.SameAs(second));
        }

        [Test]
        public void Reset_ClearsPendingImage_AndWiderRegisterFile()
        {
            cpu.StartProcessFromRegisterImage(0, new ushort[] { 0x0000, 0x1000 });
            cpu.regs.L = 0x11;
            cpu.regs.TOS = 0x22;
            cpu.regs.THA = 0x33;

            cpu.Reset();

            Assert.That(cpu.PendingRegisterImage, Is.Null, "pending context does not survive a master clear");
            Assert.That(cpu.regs.L, Is.EqualTo(0), "L cleared");
            Assert.That(cpu.regs.TOS, Is.EqualTo(0), "TOS cleared");
            Assert.That(cpu.regs.THA, Is.EqualTo(0), "THA cleared");
        }

        [Test]
        public void MasterClear_Through3022_ResetsTheRealCpu()
        {
            // The 3022's MCLR5 strobe (offset 6, not-test) calls nd500Cpu.Reset() -
            // which was a NO-OP for the real CPU pre-R1 (survey finding #3).
            var nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(cpu);
            cpu.regs.PC = 0xABCD;
            cpu.regs.stopMode = StopMode.CRASHED;

            nd500IF.Write(6, 0); // MCLR5 master-clear strobe

            Assert.That(cpu.regs.PC, Is.EqualTo(0), "master clear through the 3022 resets the real CPU");
            // Master clear re-parks to the microcode IDLE state (StopMode.WAIT),
            // not NONE - otherwise the run thread spins at PC=0 (Bug A, 2026-07-18).
            Assert.That(cpu.regs.stopMode, Is.EqualTo(StopMode.WAIT));
        }

        [Test]
        public void CpuReset_ThroughOctobusStation_CmCpuRes_ResetsTheRealCpu()
        {
            // Cross-generation: the octobus CMCPURES multibyte resets the CPU too.
            var station = new OctobusND5000Station();
            station.AttachCpu(cpu);
            cpu.regs.PC = 0x5555;

            // OMD-3 multibyte: [source OMD, count, CMCPURES]
            const ushort C = 0x8000, M = 0x0020, S = 0x0010;
            static ushort Frame(ushort flags, byte st, byte info) => (ushort)(flags | ((st & 0x3F) << 8) | info);
            station.HandleFrame(Frame((ushort)(C | M | S), 1, 3), 1);
            station.HandleFrame(Frame(0, 1, 1), 1);
            station.HandleFrame(Frame(0, 1, 1), 1);
            station.HandleFrame(Frame(0, 1, 0x39), 1); // CMCPURES = 071B
            station.HandleFrame(Frame((ushort)(C | M), 1, 3), 1);

            Assert.That(cpu.regs.PC, Is.EqualTo(0), "CMCPURES resets the real CPU through the station");
        }

        // ═══════════════════════════════════════════════════════
        // 21B stash -> StartProcess bridge (servicer to CPU)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Bridge_21BStash_FeedsStartProcess_PC_Correct()
        {
            // The R1 deposit path end-to-end: a 21B (3WREG) through the REAL 3022
            // stashes the register image; feeding that stash to the CPU sets P.
            var nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(cpu);

            // Register image in the MPM window: register 0 = P = 0x00012345
            uint imgByteOffset = 0x5000;
            nd500IF.WriteSharedMemoryWord(imgByteOffset, 0x0001);
            nd500IF.WriteSharedMemoryWord(imgByteOffset + 2, 0x2345);

            // 21B message per Micro Program Guide 13.13
            uint msgByteOffset = 0x1000;
            uint imgWordAddr = (nd500IF.SharedMemoryStart + imgByteOffset) >> 1;
            nd500IF.WriteSharedMemoryWord(msgByteOffset + 0, 0xFFFF);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + 2, 0xFFFF);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.RegisterWrite);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N500A * 2), 0);    // firstReg
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N500A_LO * 2), 1); // count
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(imgWordAddr >> 16));
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(imgWordAddr & 0xFFFF));

            uint msgWordAddr = (nd500IF.SharedMemoryStart + msgByteOffset) >> 1;
            nd500IF.Write(1, (ushort)((msgWordAddr >> 16) & 0xFF));
            nd500IF.Write(1, (ushort)(msgWordAddr & 0xFFFF));
            nd500IF.Write(5, 5);
            nd500IF.Write(7, 0);

            Assert.That(nd500IF.Servicer.ProcessZeroRegisterImage, Is.Not.Null, "21B stashed");

            bool ok = cpu.StartProcessFromRegisterImage(
                nd500IF.Servicer.ProcessZeroFirstRegister.Value,
                nd500IF.Servicer.ProcessZeroRegisterImage);

            Assert.That(ok, Is.True);
            Assert.That(((Registers)cpu.CpuRegisters).PC, Is.EqualTo(0x00012345),
                "the swapper's entry point travels 21B message -> servicer stash -> live P");
        }

        // ═══════════════════════════════════════════════════════
        // RunUntilStop mechanics
        // ═══════════════════════════════════════════════════════

        [Test]
        public void RunUntilStop_AlreadyStopped_ExecutesNothing()
        {
            cpu.regs.stopMode = StopMode.HALT;

            Assert.That(cpu.RunUntilStop(100), Is.EqualTo(0),
                "a stopped CPU must not execute - the run loop honors the park state");
        }

        [Test]
        public void RunUntilStop_ZeroCap_ExecutesNothing()
        {
            Assert.That(cpu.RunUntilStop(0), Is.EqualTo(0));
        }

        // ═══════════════════════════════════════════════════════
        // R1b: run thread + park/wake
        // ═══════════════════════════════════════════════════════

        [Test]
        public void RunThread_StartsParked_StopsCooperatively()
        {
            cpu.regs.stopMode = StopMode.HALT; // parked from the start

            cpu.StartRunThread("test-cpu");
            Assert.That(cpu.RunThreadActive, Is.True, "thread alive");

            cpu.StopRunThread();
            Assert.That(cpu.RunThreadActive, Is.False, "cooperative shutdown joins promptly");
        }

        [Test]
        public void RunThread_Parked_DoesNotExecute()
        {
            cpu.regs.stopMode = StopMode.HALT;
            cpu.regs.PC = 0x1234;

            cpu.StartRunThread("test-cpu");
            try
            {
                System.Threading.Thread.Sleep(100);
                Assert.That(cpu.regs.PC, Is.EqualTo(0x1234), "a parked CPU must not execute anything");
            }
            finally
            {
                cpu.StopRunThread();
            }
        }

        [Test]
        public void RunThread_RunsWhenArmed_ParksOnStop()
        {
            // Armed CPU over zeroed memory: it will execute until it crashes,
            // record CRASHED (TickCpu) and PARK - the thread must survive the
            // exception and end up parked, not dead.
            cpu.regs.PC = 0x100;
            cpu.regs.stopMode = StopMode.NONE;

            cpu.StartRunThread("test-cpu");
            try
            {
                // Poll (≤2s) for the stop bit the undefined program must produce
                bool stopped = false;
                for (int i = 0; i < 200 && !stopped; i++)
                {
                    System.Threading.Thread.Sleep(10);
                    stopped = cpu.regs.stopMode != StopMode.NONE;
                }
                Assert.That(stopped, Is.True, "the run thread executed and parked on the stop bit");
                Assert.That(cpu.RunThreadActive, Is.True, "the thread survives the crash - it parks, it does not die");
            }
            finally
            {
                cpu.StopRunThread();
            }
        }

        [Test]
        public void RunThread_ParkHook_RunsOnParks()
        {
            int parks = 0;
            cpu.regs.stopMode = StopMode.HALT;
            cpu.OnRunThreadPark = () => System.Threading.Interlocked.Increment(ref parks);

            cpu.StartRunThread("test-cpu");
            try
            {
                cpu.WakeRunThread(); // wake a still-stopped CPU: hook runs, re-parks
                bool hooked = false;
                for (int i = 0; i < 100 && !hooked; i++)
                {
                    System.Threading.Thread.Sleep(10);
                    hooked = System.Threading.Volatile.Read(ref parks) >= 2;
                }
                Assert.That(hooked, Is.True,
                    "the park hook runs on entry and again per wake - the host's doorbell drain point");
            }
            finally
            {
                cpu.OnRunThreadPark = null;
                cpu.StopRunThread();
            }
        }

        // ═══════════════════════════════════════════════════════
        // R1b: ParkOnIdle() contract (INd500ProcessCpu, Track B Step 1)
        //   ParkOnIdle is the attach-path's "hold in IDLE" primitive. On the
        //   functional CPU it maps to regs.stopMode = WAIT, but ONLY when the
        //   CPU is currently running (NONE). The crucial guard: it must NEVER
        //   overwrite an already-stopped state - a CRASHED CPU (undefined op)
        //   or a HALT-ed one (program exit) must stay that way, else the park
        //   would silently mask a real crash/exit as a benign idle. A taken
        //   start/activation is what clears WAIT and lets the run thread go.
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ParkOnIdle_FromRunning_ParksToWait()
        {
            // A freshly-running CPU (NONE) is the only state ParkOnIdle acts on.
            cpu.regs.stopMode = StopMode.NONE;

            cpu.ParkOnIdle();

            Assert.That(cpu.regs.stopMode, Is.EqualTo(StopMode.WAIT),
                "a running CPU parks into the microcode's IDLE shape (WAIT)");
        }

        [Test]
        public void ParkOnIdle_WhenCrashed_LeavesCrashUntouched()
        {
            // The guard that matters most: an undefined-opcode crash must not be
            // masked as a benign idle by a subsequent park.
            cpu.regs.stopMode = StopMode.CRASHED;

            cpu.ParkOnIdle();

            Assert.That(cpu.regs.stopMode, Is.EqualTo(StopMode.CRASHED),
                "ParkOnIdle must not clobber a crash with WAIT");
        }

        [Test]
        public void ParkOnIdle_WhenHalted_LeavesHaltUntouched()
        {
            // Program exit (HALT) is likewise sticky - park leaves it alone so the
            // host still sees the exit rather than a re-idled CPU.
            cpu.regs.stopMode = StopMode.HALT;

            cpu.ParkOnIdle();

            Assert.That(cpu.regs.stopMode, Is.EqualTo(StopMode.HALT),
                "ParkOnIdle must not clobber a HALT (program exit) with WAIT");
        }

        [Test]
        public void ParkOnIdle_AlreadyWaiting_StaysWait_Idempotent()
        {
            // Re-parking an already-idle CPU is a no-op (WAIT != NONE).
            cpu.regs.stopMode = StopMode.WAIT;

            cpu.ParkOnIdle();

            Assert.That(cpu.regs.stopMode, Is.EqualTo(StopMode.WAIT),
                "parking an already-parked CPU is idempotent");
        }

        [Test]
        public void ParkOnIdle_ThroughInterface_HonoursContract()
        {
            // Step 1's whole point: the attach path drives park through the
            // INd500ProcessCpu seam, not the concrete type. Prove the interface
            // dispatch honours the same NONE->WAIT / leave-stopped contract so a
            // future CpuND5000Adapter can be substituted behind the same call.
            INd500ProcessCpu proc = cpu;

            cpu.regs.stopMode = StopMode.NONE;
            proc.ParkOnIdle();
            Assert.That(cpu.regs.stopMode, Is.EqualTo(StopMode.WAIT),
                "interface dispatch parks a running CPU");

            cpu.regs.stopMode = StopMode.CRASHED;
            proc.ParkOnIdle();
            Assert.That(cpu.regs.stopMode, Is.EqualTo(StopMode.CRASHED),
                "interface dispatch preserves a stopped CPU");
        }

        [Test]
        public void RunUntilStop_AlwaysTerminates_WithinCap_AndNeverThrows()
        {
            // Executing from zeroed memory is undefined-program territory: the
            // contract under test is purely the LOOP - it must stop at the cap
            // or at a stop bit, contain any CPUException (CRASHED is recorded
            // by TickCpu), and never hang or propagate.
            cpu.regs.PC = 0x100;

            int steps = 0;
            Assert.DoesNotThrow(() => steps = cpu.RunUntilStop(50));

            Assert.That(steps, Is.LessThanOrEqualTo(50), "cap honored");
            if (steps < 50)
            {
                Assert.That(cpu.regs.stopMode, Is.Not.EqualTo(StopMode.NONE),
                    "an early exit must be explained by a stop bit");
            }
        }
    }
}
