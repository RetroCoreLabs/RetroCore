//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Buses.SCSI;
using EspRegisters = RetroCore.Chips.Ncr.SCSI.NCR53C90.Registers;
using RetroCore.Chips.Sun;
using RetroCore.CPU.Base;
using RetroCore.CPU.SPARC;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// SPARCstation LX machine: reset state, boot mode, and the real Sun PROM run.
    /// </summary>
    [TestFixture]
    public class Sun4mLxMachineTests
    {
        private const int AsiSupervisorInstruction = 0x09;
        private const int AsiSupervisorData = 0x0B;
        private const int AsiBypass = 0x20;
        private const int L0 = 16, L1 = 17, L2 = 18, L3 = 19, L4 = 20, L5 = 21, L6 = 22;

        // SPARC V8 reset trap: PC 0, nPC 4, S 1, ET 0. TMS390S10: PSR IMPL 4, VER 1;
        // MMU reset sets BM and clears EN (guide 4.0.5.1).
        [Test]
        public void Reset_StartsAtZeroInSupervisorWithTrapsOffAndTheMmuInBootMode()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x0100_0000u));   // first word: a NOP (sethi 0, %g0)

            CpuState s = machine.Sparc.State;
            Assert.That(s.PC, Is.EqualTo(0u));
            Assert.That(s.NPC, Is.EqualTo(4u));
            Assert.That(s.PSR & CpuState.PSR_S, Is.Not.EqualTo(0u), "S");
            Assert.That(s.PSR & CpuState.PSR_ET, Is.EqualTo(0u), "ET");
            Assert.That(s.PSR & (CpuState.PSR_IMPL | CpuState.PSR_VER), Is.EqualTo(0x4100_0000u), "IMPL 4, VER 1");
            Assert.That(machine.Mmu.BootMode, Is.True);
            Assert.That(machine.Mmu.IsEnabled, Is.False);
        }

        // An instruction fetched from the boot PROM is four byte cycles on the 89C105's 8-bit EBus
        // (an 8-bit acknowledge to a word read, NCR89C105 SBus section) and is never cached
        // (microSPARC guide 6.0.8). Each byte cycle is 11 SBus clocks (NCR89C105 Figure 6-27), 22
        // CPU clocks; the nop itself is 1 (guide Table 2.0). 89 clocks at 50 MHz is 1780 ns.
        [Test]
        public void Step_NopFetchedFromThePromTakesFourEpromByteCycles()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x0100_0000u, 0x0100_0000u));
            long before = machine.DeviceScheduler!.CurrentTime.Nanoseconds;

            machine.Step();

            Assert.That(machine.DeviceScheduler.CurrentTime.Nanoseconds - before, Is.EqualTo(89L * 20L));
        }

        // A counter/timer register read waits 19 SBus clocks (NCR89C105 Figure 6-37), 38 CPU
        // clocks, on top of the load's 1 and the 88 of its own fetch from the PROM: 127 clocks,
        // 2540 ns. Without this wait the PROM's user timer test failed: two reads four nops apart
        // never saw the 500 ns step.
        [Test]
        public void Step_CounterReadFromThePromWaitsForTheSbus()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(Alternate(0x10, L1, L0, AsiBypass), 0x0100_0000u));
            machine.Sparc.Registers.L0 = 0x71D1_0004u;   // system counter
            long before = machine.DeviceScheduler!.CurrentTime.Nanoseconds;

            machine.Step();

            Assert.That(machine.DeviceScheduler.CurrentTime.Nanoseconds - before, Is.EqualTo(127L * 20L));
        }

        // lx.bin reads its IDPROM at NVRAM + 0x1FD8 to +0x1FF7 (measured,
        // LxProm_NvramReadsDuringPowerOn). Real LX banners print Host ID 80xxxxxx, so the machine
        // type byte is 0x80; the checksum is the XOR of bytes 0 to 14 (SunIdpromBlob).
        [Test]
        public void Nvram_HoldsAValidIdpromWithMachineType80()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x0100_0000u));

            byte[] nvram = machine.Nvram.NvramData;
            byte[] idprom = new byte[32];
            Array.Copy(nvram, 0x1FD8, idprom, 0, idprom.Length);
            Assert.That(idprom[0], Is.EqualTo(0x01), "format");
            Assert.That(idprom[1], Is.EqualTo(0x80), "machine type");
            Assert.That(idprom[2], Is.EqualTo(0x08));
            Assert.That(idprom[3], Is.EqualTo(0x00));
            Assert.That(idprom[4], Is.EqualTo(0x20), "Sun Ethernet prefix 8:0:20");
            Assert.That(SunIdpromBlob.VerifyChecksum(idprom), Is.True);
        }

        // SPARCclassic Engine OEM Technical Manual Part Two (TMS390S10): "120-register register file
        // (7 register windows)", and WIM bits W31-W7 are not implemented and read as zero. The LX
        // PROM depends on it: it loads the client's registers into window 0, sets CWP 6 with wrpsr
        // and leaves with rett, which only lands in window 0 when 6 + 1 wraps at seven windows.
        [Test]
        public void Cpu_HasSevenRegisterWindows()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(
                0x8188_2086u,   // wr %g0, 0x86, %psr   (S, PS, CWP 6, traps off)
                0x0100_0000u, 0x0100_0000u, 0x0100_0000u,
                0x8190_20FFu,   // wr %g0, 0xFF, %wim
                0x0100_0000u, 0x0100_0000u, 0x0100_0000u,
                0x8190_2000u,   // wr %g0, 0, %wim
                0x0100_0000u, 0x0100_0000u, 0x0100_0000u,
                0x81E8_0000u)); // restore %g0, %g0, %g0

            Assert.That(machine.Sparc.State.NWindows, Is.EqualTo(7));
            machine.Run(8);
            Assert.That(machine.Sparc.State.CWP, Is.EqualTo(6), "wrpsr set CWP 6");
            Assert.That(machine.Sparc.State.WIM, Is.EqualTo(0x7Fu), "W7 is not implemented");
            machine.Run(5);
            Assert.That(machine.Sparc.State.CWP, Is.EqualTo(0), "restore from window 6 wraps to window 0");
        }

        // NCR89C105 manual page 6-35: writing SR (bit 0) of the system control register at
        // 0x71F00000 "generates the equivalent of a power-on reset" of the whole system, and RS
        // (bit 1) reads 1 afterwards. The PROM's "reset" command does this; before it was modelled
        // the PROM printed "Resetting ..." and came straight back to ok.
        [Test]
        public void SoftwareReset_RestartsTheCpuAtTheResetVector_AndKeepsTheNvram()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(
                0x051C_7C00u,   // sethi %hi(0x71F00000), %g2
                0x8210_2001u,   // mov 1, %g1
                0xC2A0_8400u,   // sta %g1, [%g2] 0x20   (MMU bypass: PA = VA)
                0x0100_0000u, 0x0100_0000u));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            const uint NvramByte = 0x7120_0010u;
            bus.WritePhysical(NvramByte, 0, 0x5A);
            machine.Run(2);
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(8u), "two instructions run before the store");

            machine.Run(1);

            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0u), "the CPU restarts at the reset vector");
            Assert.That(machine.Sparc.State.NPC, Is.EqualTo(4u));
            Assert.That(machine.Sparc.State.PSR & 0xA0u, Is.EqualTo(0x80u), "supervisor, traps off");
            Assert.That(machine.SlavioMisc.ReadSysCtrl(peek: true) & 0x3u, Is.EqualTo(0x2u), "RS set, SR reads 0");
            Assert.That(bus.ReadPhysical(NvramByte, 0), Is.EqualTo(0x5A), "the NVRAM is battery-backed");
        }

        /// <summary>
        /// The debugger stops at the store that resets the machine: the machine stays stopped behind it, and the reset
        /// comes when it goes on.
        /// </summary>
        [Test]
        public void SoftwareReset_WaitsWhileTheDebuggerHasStoppedTheCpu()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(
                0x051C_7C00u,   // sethi %hi(0x71F00000), %g2
                0x8210_2001u,   // mov 1, %g1
                0xC2A0_8400u,   // sta %g1, [%g2] 0x20   (MMU bypass: PA = VA)
                0x0100_0000u, 0x0100_0000u));
            CpuState.AsiWriteDelegate store = machine.Sparc.State.AsiWrite!;
            machine.Sparc.State.AsiWrite = (address, asi, size, value) =>
            {
                machine.Cpu.EnterStopMode(StopMode.PAUSED, "data breakpoint");
                store(address, asi, size, value);
            };

            machine.Run(10);

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(12u), "behind the store");
            Assert.That(machine.DeviceScheduler!.CurrentTick, Is.EqualTo(machine.Cpu.TotalCycles));

            machine.Cpu.ClearStopMode();
            machine.Run(1);
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0u), "the CPU restarts at the reset vector");
        }

        // The scsi0 slot picks the device from the file: an .iso is a CD-ROM (the PROM's cdrom
        // alias is target 6), anything else a disk.
        [Test]
        public void ScsiSlot_MountsAnIsoAsACdRomAndAnImgAsADisk()
        {
            string folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lx-scsi-slot");
            Directory.CreateDirectory(folder);
            string iso = Path.Combine(folder, "cd.iso");
            string img = Path.Combine(folder, "disk.img");
            File.WriteAllBytes(iso, new byte[2048 * 16]);
            File.WriteAllBytes(img, new byte[512 * 64]);
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x0100_0000u));

            Assert.That(machine.MountFile("scsi0", 6, iso, readOnly: true), Is.True);
            Assert.That(machine.MountFile("scsi0", 3, img, readOnly: true), Is.True);

            Assert.That(machine.EspBoard.GetSCSIDevice(6), Is.InstanceOf<SCSICDROM>());
            Assert.That(machine.EspBoard.GetSCSIDevice(3), Is.InstanceOf<SCSIConfigurableHDD>());
            Assert.That(machine.MountFile("scsi0", 7, img, readOnly: true), Is.False, "target 7 is the ESP");
        }

        // The TLB Replacement Counter counts CPU clocks modulo 32 (TMS390S10 guide 4.0.2.1,
        // 4.0.5.6), and a clock the CPU waits is a CPU clock too. A loop run from the boot PROM
        // waits 22 clocks for each PROM byte cycle, which are in the CPU's cycle count and in the
        // scheduler's; the counter must move by the clocks that passed.
        [Test]
        public void TlbReplacementCounter_CountsTheClocksTheCpuWaits()
        {
            // ba . with a nop in its delay slot, fetched from the boot PROM.
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x1080_0000u, 0x0100_0000u));
            machine.Run(16);
            uint counter = machine.Mmu.ReplacementCounter;
            long clock = machine.DeviceScheduler!.CurrentTick;
            long cpuCycles = machine.Sparc.State.TotalCycles;

            machine.Run(1001);
            long passed = machine.DeviceScheduler.CurrentTick - clock;
            long counted = machine.Sparc.State.TotalCycles - cpuCycles;

            Assert.That(passed, Is.GreaterThan(1001 * 4 * 22), "the PROM fetches made the CPU wait");
            Assert.That(counted, Is.EqualTo(passed), "the CPU counts its waits");
            Assert.That((machine.Mmu.ReplacementCounter - counter) & 31u, Is.EqualTo((uint)(passed & 31)),
                $"{passed:N0} clocks passed");
        }

        // The LX PROM gives the ESP's clock as 40 MHz (clock-frequency 0x02625A00 of
        // /iommu/sbus/espdma/esp, read with .attributes on 2026-11-04), and the SunOS 4.1.4 driver
        // asks for a 250 ms selection timeout from it: CCF 0 (a factor of 8, the 35 to 40 MHz
        // range) and STIMREG 153, 40 MHz x 250 ms / (8192 x 8) rounded up. The selection of an
        // empty target must then interrupt after 8192 x 153 x 8 ESP clocks, 250.7 ms of emulated
        // time, which is 12,533,760 clocks of the 50 MHz CPU. With the ESP counting at 10 MHz it
        // took four times as long, and the kernel's probe of the empty targets took about 638 M
        // instructions of every boot (measured 2026-11-04).
        [Test]
        public void EspSelectionTimeout_TakesTheTimeTheDriverAskedFor_AtThePromsClock()
        {
            // ba . with a nop in its delay slot, so the CPU runs while the ESP counts.
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x1080_0000u, 0x0100_0000u));
            RetroCore.Chips.Sun.SCSI.SunESPBoard esp = machine.EspBoard;
            const int Stimreg = 153;
            const int Ccf = 8;
            esp.WriteEspRegister(9, 0);
            esp.WriteEspRegister(5, Stimreg);
            esp.WriteEspRegister(4, 5);
            for (int i = 0; i < 6; i++)
            {
                esp.WriteEspRegister(2, 0);
            }
            // Emulated time is the scheduler's count of CPU clocks, the waits for the boot PROM
            // fetches included.
            long start = machine.DeviceScheduler!.CurrentTick;
            // Select without ATN steps, no DMA.
            esp.WriteEspRegister(3, 0x41);

            // ESP clocks at 40 MHz, as CPU clocks at 50 MHz.
            long expected = 8192L * Stimreg * Ccf * 50_000_000L / 40_000_000L;
            long limit = expected + (expected / 100);
            long elapsed = 0;
            while (esp.Esp.DebugRegisters.istatus == 0 && elapsed < limit)
            {
                machine.Run(64);
                elapsed = machine.DeviceScheduler.CurrentTick - start;
            }

            EspRegisters r = esp.Esp.DebugRegisters;
            TestContext.Out.WriteLine($"[lx] after {elapsed:N0} CPU clocks: status {r.status:X2} interrupt status {r.istatus:X2} sequence step {r.seq:X2}");
            Assert.That(r.istatus, Is.Not.EqualTo(0), $"no ESP interrupt within {limit:N0} CPU clocks");
            Assert.That(elapsed, Is.GreaterThanOrEqualTo(expected),
                $"the selection timed out after {elapsed:N0} CPU clocks; 8192 x {Stimreg} x {Ccf} ESP clocks at 40 MHz are {expected:N0}");
        }

        // Table 4.22: an instruction fetch with BM 1, EN 0 goes to 0x70000000 + VA[27:0], the PROM.
        // A power cycle blanks the RAM and nothing else: the boot PROM is read-only and must come
        // through it unchanged, and the NVRAM is battery-backed.
        [Test]
        public void ColdReset_KeepsThePromAndTheNvram_AndRestartsTheCpuAtTheResetVector()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x0100_0000u, 0x0100_0000u, 0xDEAD_BEEFu));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            const uint NvramByte = 0x7120_0010u;
            bus.WritePhysical(NvramByte, 0, 0x5A);

            machine.ColdReset();

            Assert.That(bus.ReadPhysical32(0x7000_0000u, 0), Is.EqualTo(0x0100_0000u), "PROM word 0");
            Assert.That(bus.ReadPhysical32(0x7000_0008u, 0), Is.EqualTo(0xDEAD_BEEFu), "PROM word 2");
            Assert.That(bus.ReadPhysical(NvramByte, 0), Is.EqualTo(0x5A), "the NVRAM is battery-backed");
            machine.Step();
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(4u), "the NOP at PROM offset 0 ran");
        }

        [Test]
        public void FirstFetch_ComesFromThePromThroughBootMode()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x0100_0000u));
            Assert.That(machine.Mmu.TestAddress(0u, AccessKind.InstructionFetch, AsiSupervisorInstruction,
                out uint pa, out _, out _), Is.True);
            Assert.That(pa, Is.EqualTo(0x7000_0000u));

            machine.Step();
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(4u), "the NOP at PROM offset 0 ran");
        }

        // TMS390S10 section 7.0.2.2: the upper 128 MB of memory space repeats the lower 128 MB.
        // The LX default is 32 MB, one full bank 0, so 0x08000000 is bank 0 again.
        [Test]
        public void UpperHalfOfMemorySpace_RepeatsTheLowerHalf()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x0100_0000u));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;

            bus.WritePhysical32(0x0800_1230u, 0, 0x1234_5678u);

            Assert.That(bus.ReadPhysical32(0x0000_1230u, 0), Is.EqualTo(0x1234_5678u));
        }

        // Section 7.0.2.2: an access to an empty bank completes and stores nothing. A read gets
        // what the data lines still hold (MicroSparcMemoryDataBus), so a lane nobody wrote fails.
        [Test]
        public void EmptyBank_WriteCompletes_UnwrittenLaneFailsLoudly()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x0100_0000u));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;

            Assert.DoesNotThrow(() => bus.WritePhysical32(0x0200_0000u, 0, 0x0200_0000u));
            Assert.Throws<NotSupportedException>(() => bus.ReadPhysical32(0x0600_0004u, 0), "lane 4 was never driven");
        }

        // The sizing pattern of lx.bin 0x70007A54: a store into the empty bank, then a load of it
        // by the next instruction, fetched from the PROM, returns what was stored. A later load
        // gets the last word that crossed the same four lanes (here a store to bank 0), and after
        // a word store to the other half of the bus (Table 7.1 says nothing of it) it fails.
        [Test]
        public void EmptyBank_ReadGetsTheLastWordOnItsLanes_AndFailsWhenTheyAreUnknown()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(
                Sethi(L0, 0x0200_0000u),            // 0x00  bank 1, empty with 32 MB fitted
                Sethi(L1, 0x5A5A_5400u),            // 0x04
                OrImmediate(L3, 0x100),             // 0x08  a word in bank 0, PA bit 2 clear
                Alternate(0x14, L1, L0, AsiBypass), // 0x0C  sta %l1, [%l0] 0x20
                Alternate(0x10, L2, L0, AsiBypass), // 0x10  lda [%l0] 0x20, %l2
                Sethi(L5, 0x1234_5400u),            // 0x14
                Alternate(0x14, L5, L3, AsiBypass), // 0x18  sta %l5, [%l3] 0x20
                Alternate(0x10, L4, L0, AsiBypass), // 0x1C  lda [%l0] 0x20, %l4
                OrImmediate(L6, 0x104),             // 0x20  the other word of the bus
                Alternate(0x14, L5, L6, AsiBypass), // 0x24  sta %l5, [%l6] 0x20
                Alternate(0x10, L4, L0, AsiBypass)  // 0x28  lda [%l0] 0x20, %l4
            ));

            for (int i = 0; i < 5; i++)
            {
                machine.Step();
            }
            Assert.That(machine.Sparc.Registers.L2, Is.EqualTo(0x5A5A_5400u), "the next instruction reads the stored word");

            for (int i = 0; i < 3; i++)
            {
                machine.Step();
            }
            Assert.That(machine.Sparc.Registers.L4, Is.EqualTo(0x1234_5400u), "the store to bank 0 drove the same lanes");

            machine.Step();
            machine.Step();
            Assert.Throws<NotSupportedException>(() => machine.Step());
        }

        // Guide 4.0.6.8 with 2.0.2, 4.0.11, 6.0.8, Table 7.1 and Table 4.20: when an lda reads the
        // MFSR, the last memory request is the uncached fetch at nPC + 4, an RD64 from the CPU.
        // Code at VA 0x00400000 (PA 0x00300000, C set), supervisor, MMU on, IE 0, boot mode off.
        [Test]
        public void MemoryFaultStatus_ReadFromDram_DescribesTheFetchAtNpcPlus4()
        {
            Sun4mLxMachine machine = MachineRunningFromDram(0x1000_1020u);

            machine.Step();

            const uint Expected = (1u << 24) | (1u << 23) | (1u << 11) | (1u << 4);   // S, CP, C, Type RD64
            Assert.That(machine.Sparc.Registers.L1, Is.EqualTo(Expected));
        }

        // 4.0.6.9: the MFAR holds the physical address of that same request.
        [Test]
        public void MemoryFaultAddress_ReadFromDram_IsThePhysicalAddressOfTheFetchAtNpcPlus4()
        {
            Sun4mLxMachine machine = MachineRunningFromDram(0x1000_1024u);

            machine.Step();

            Assert.That(machine.Sparc.Registers.L1, Is.EqualTo(0x0030_0008u));
        }

        // TMS390S10 4.0.5.1 and 7.0.4: with PE set, a load of a DRAM word that was never written
        // since power-on checks parity the word never got. The PCR store reaches the memory
        // controller, so the load fails loudly; with PE clear the same load is taken.
        [TestCase(true)]
        [TestCase(false)]
        public void BypassLoadOfDramNeverWritten_FailsLoudlyOnlyWithPeSet(bool parityEnable)
        {
            const int L2 = 18;
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(
                Alternate(0x14, L0, 0, 0x04),             // sta %l0, [%g0] 4: the PCR
                Alternate(0x10, L2, L1, AsiBypass)));     // lda [%l1] 0x20, %l2
            machine.Sparc.Registers.L0 = (1u << 14) | (parityEnable ? 1u << 12 : 0u);   // BM, and PE
            machine.Sparc.Registers.L1 = 0x0000_4000u;    // DRAM nothing has written

            machine.Step();

            if (parityEnable)
            {
                Assert.Throws<NotSupportedException>(() => machine.Step());
            }
            else
            {
                Assert.DoesNotThrow(() => machine.Step());
            }
        }

        // The SunOS 4.1.4 kernel's first access to the parallel port is a load of PA 0x7C800018,
        // P_ICR (NCR89C100 Table 2-7, page 3-58); with nothing there it panicked on an SBus
        // timeout. The port answers it with its reset value, and P_CSR with its device id.
        [Test]
        public void ParallelPort_AnswersAtSbusSlot4PlusC800000()
        {
            const int L2 = 18;
            const int L3 = 19;
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(
                Alternate(0x12, L2, L1, AsiBypass),       // lduha [%l1] 0x20, %l2: P_ICR
                Alternate(0x10, L3, L0, AsiBypass)));     // lda [%l0] 0x20, %l3: P_CSR
            machine.Sparc.Registers.L0 = 0x7C80_0000u;
            machine.Sparc.Registers.L1 = 0x7C80_0018u;
            machine.Sparc.Registers.L2 = 0xDEAD_BEEFu;
            machine.Sparc.Registers.L3 = 0xDEAD_BEEFu;

            machine.Step();
            machine.Step();

            Assert.That(machine.Sparc.Registers.L2, Is.EqualTo(0u), "P_ICR resets to all 0");
            Assert.That(machine.Sparc.Registers.L3, Is.EqualTo(0xA000_0100u), "P_DEV_ID 1010, and P_WRITE from DIR = 1");
        }

        // PE set and cleared again with no word of bad parity read: the memory controller throws at
        // any access that would find a parity error (MicroSparcMemorySystem), so none can be
        // latched, and the MFSR shows the last request as it does without PE.
        [Test]
        public void MemoryFaultStatus_AfterParityCheckingWasOn_StillShowsTheLastRequest()
        {
            Sun4mLxMachine machine = MachineRunningFromDram(0x1000_1020u);
            machine.Mmu.WriteRegister(0x000u, 1u | (1u << 12));
            machine.Mmu.WriteRegister(0x000u, 1u);

            machine.Step();

            const uint Expected = (1u << 24) | (1u << 23) | (1u << 11) | (1u << 4);   // S, CP, C, Type RD64
            Assert.That(machine.Sparc.Registers.L1, Is.EqualTo(Expected));
        }

        // IE 1 on a cacheable page: a cache hit makes no request, and lookups are not modelled.
        [Test]
        public void MemoryFaultStatus_WithTheInstructionCacheOnACacheablePage_FailsLoudly()
        {
            Sun4mLxMachine machine = MachineRunningFromDram(0x1000_1020u);
            machine.Mmu.WriteRegister(0x000u, 1u | (1u << 9));

            Assert.Throws<NotSupportedException>(() => machine.Step());
        }

        // In boot mode the fetches come from the PROM over the SBus, so the last memory request is
        // an older one the model does not know.
        [Test]
        public void MemoryFaultStatus_ReadFromThePromInBootMode_FailsLoudly()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(Alternate(0x10, L1, L0, AsiBypass)));
            machine.Sparc.Registers.L0 = 0x1000_1020u;

            Assert.Throws<NotSupportedException>(() => machine.Step());
        }

        // Code in the PROM makes no memory request with its fetches, so the last request is the
        // latest data access to DRAM: here the st two instructions back. Store data goes out in R
        // (2.0.3.2); ST is wr.4b in Table 7.1, WR32 in Table 4.20. ASI 0x0B is supervisor, the data
        // page has C set, boot mode is off: S, CP, C, Type 0xB.
        [Test]
        public void MemoryFaultStatus_ReadAfterAStoreFromPromCode_DescribesTheStore()
        {
            Sun4mLxMachine machine = MachineRunningFromProm(0x1000_1020u,
                Alternate(0x04, L3, L2, 0),           // st %l3, [%l2]
                0x0100_0000u,                         // nop
                Alternate(0x10, L1, L0, AsiBypass));  // lda [%l0] 0x20, %l1

            StepTimes(machine, 3);

            const uint Expected = (1u << 24) | (1u << 23) | (1u << 11) | (0xBu << 4);
            Assert.That(machine.Sparc.Registers.L1, Is.EqualTo(Expected));
        }

        // 4.0.6.9: the MFAR holds the physical address of that store.
        [Test]
        public void MemoryFaultAddress_ReadAfterAStoreFromPromCode_IsTheStoresPhysicalAddress()
        {
            Sun4mLxMachine machine = MachineRunningFromProm(0x1000_1024u,
                Alternate(0x04, L3, L2, 0),
                0x0100_0000u,
                Alternate(0x10, L1, L0, AsiBypass));

            StepTimes(machine, 3);

            Assert.That(machine.Sparc.Registers.L1, Is.EqualTo(0x0034_0010u));
        }

        // STB is rmw.b in Table 7.1: type WR8 (0x9).
        [Test]
        public void MemoryFaultStatus_ReadAfterAByteStore_HasTypeWr8()
        {
            Sun4mLxMachine machine = MachineRunningFromProm(0x1000_1020u,
                Alternate(0x05, L3, L2, 0),           // stb %l3, [%l2]
                Alternate(0x10, L1, L0, AsiBypass));

            StepTimes(machine, 2);

            const uint Expected = (1u << 24) | (1u << 23) | (1u << 11) | (0x9u << 4);
            Assert.That(machine.Sparc.Registers.L1, Is.EqualTo(Expected));
        }

        // An uncached load is d.rd.8b in Table 7.1, type RD64, whatever its size.
        [Test]
        public void MemoryFaultStatus_ReadAfterALoad_HasTypeRd64()
        {
            Sun4mLxMachine machine = MachineRunningFromProm(0x1000_1020u,
                Alternate(0x00, L3, L2, 0),           // ld [%l2], %l3
                0x0100_0000u,
                0x0100_0000u,
                Alternate(0x10, L1, L0, AsiBypass));

            StepTimes(machine, 4);

            const uint Expected = (1u << 24) | (1u << 23) | (1u << 11) | (0x1u << 4);
            Assert.That(machine.Sparc.Registers.L1, Is.EqualTo(Expected));
        }

        // SWAP reads and writes; the guide gives no request type for it, so it fails loudly.
        [Test]
        public void MemoryFaultStatus_ReadAfterASwap_FailsLoudly()
        {
            Sun4mLxMachine machine = MachineRunningFromProm(0x1000_1020u,
                Alternate(0x0F, L3, L2, 0),           // swap [%l2], %l3
                Alternate(0x10, L1, L0, AsiBypass));

            machine.Step();

            Assert.Throws<NotSupportedException>(() => machine.Step());
        }

        // An ASI 0x20 store has no PTE, so nothing gives the C bit: it fails loudly.
        [Test]
        public void MemoryFaultStatus_ReadAfterABypassStore_FailsLoudly()
        {
            Sun4mLxMachine machine = MachineRunningFromProm(0x1000_1020u,
                Alternate(0x14, L3, L4, AsiBypass),   // sta %l3, [%l4] 0x20
                Alternate(0x10, L1, L0, AsiBypass));
            machine.Sparc.Registers.L4 = 0x0034_0020u;

            machine.Step();

            Assert.Throws<NotSupportedException>(() => machine.Step());
        }

        // A DRAM fetch inside the stretch: help cycles move it against the store, so it fails loudly.
        [Test]
        public void MemoryFaultStatus_DramFetchBetweenTheStoreAndTheRead_FailsLoudly()
        {
            Sun4mLxMachine machine = MachineRunningFromDram(0x1000_1020u);
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            // The lda runs from DRAM, but nPC points at a PROM page, so fetches +1 and +2 make no
            // memory request and the lda's own fetch is the latest one.
            MapPage(bus, 0x2000u, 0x0040_1000u, 0x7000_0000u, cacheable: false);
            machine.Sparc.State.NPC = 0x0040_1000u;

            Assert.Throws<NotSupportedException>(() => machine.Step());
        }

        [Explicit("Diagnostic dump of the LX PROM run; prints every step and ttya")]
        [TestCase(400)]
        [TestCase(20000)]
        [TestCase(20000000)]
        [TestCase(600000000)]    // to the ok prompt (reached near step 556 million)
        [TestCase(1000000000)]   // past the PROM's 10 s wait after "Starting real time clock..."
        public void LxProm_DumpSteps(int steps)
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);

            uint lastTbr = machine.Sparc.State.TBR;
            System.Collections.Generic.HashSet<uint> seen = new System.Collections.Generic.HashSet<uint>();
            // The last 64 PCs, printed if the run stops on an exception.
            const int RingSize = 64;
            uint[] ring = new uint[RingSize];
            int ringCount = 0;
            for (int i = 0; i < steps && machine.Sparc.State.HaltedFlag == 0; i++)
            {
                uint pc = machine.Sparc.State.PC;
                ring[ringCount++ & (RingSize - 1)] = pc;
                bool firstVisit = seen.Count < 20000 && seen.Add(pc);
                bool print = steps <= 1000 || firstVisit;
                uint word = print ? ReadInstruction(machine, pc) : 0u;
                try
                {
                    machine.Step();
                }
                catch (Exception)
                {
                    TestContext.Out.WriteLine($"[lx] stopped at step {i}; the last {RingSize} PCs, oldest first:");
                    int first = ringCount > RingSize ? ringCount - RingSize : 0;
                    for (int k = first; k < ringCount; k++)
                    {
                        uint at = ring[k & (RingSize - 1)];
                        uint w = ReadInstruction(machine, at);
                        TestContext.Out.WriteLine($"  {at:X8} {w:X8} {InstructionFormatter.Disassemble(at, w)}");
                    }
                    SPARCRegisters r = machine.Sparc.Registers;
                    TestContext.Out.WriteLine($"  g1..g7 {r.G1:X8} {r.G2:X8} {r.G3:X8} {r.G4:X8} {r.G5:X8} {r.G6:X8} {r.G7:X8}");
                    TestContext.Out.WriteLine($"  l0..l7 {r.L0:X8} {r.L1:X8} {r.L2:X8} {r.L3:X8} {r.L4:X8} {r.L5:X8} {r.L6:X8} {r.L7:X8}");
                    TestContext.Out.WriteLine($"[lx] ttya ({ttya.Length} chars): {ttya}");
                    throw;
                }
                CpuState s = machine.Sparc.State;
                // A sample every 10 million steps shows where a long run spends its time; %g5 is
                // the Forth instruction pointer.
                if (i % 10_000_000 == 0)
                {
                    TestContext.Out.WriteLine($"[lx] sample at step {i}: PC {s.PC:X8} g4 {machine.Sparc.Registers.G4:X8} g5 {machine.Sparc.Registers.G5:X8} PSR {s.PSR:X8} ttya {ttya.Length} chars");
                }
                bool trapped = s.TBR != lastTbr;
                lastTbr = s.TBR;
                // Long runs: print every trap, and every PC the first time it is reached.
                if (print || trapped)
                {
                    string text = InstructionFormatter.Disassemble(pc, word);
                    TestContext.Out.WriteLine(
                        $"{i,6} {pc:X8} {word:X8} {text,-36} -> PC {s.PC:X8} PSR {s.PSR:X8} TBR {s.TBR:X8} " +
                        $"PCR {machine.Mmu.ProcessorControl:X8} SFSR {machine.Mmu.FaultStatus:X8} SFAR {machine.Mmu.FaultAddress:X8}" +
                        (trapped ? "  TRAP" : ""));
                }
                // A data access error (tt 0x29): print the physical address the faulting VA maps to.
                if (trapped && ((s.TBR >> 4) & 0xFF) == 0x29)
                {
                    uint sfar = machine.Mmu.FaultAddress;
                    bool mapped = machine.Mmu.TestAddress(sfar, AccessKind.Read, AsiSupervisorData, out uint faultPa, out _, out _);
                    TestContext.Out.WriteLine($"[lx] data access error at step {i}: SFSR {machine.Mmu.FaultStatus:X8} SFAR {sfar:X8} -> " +
                        (mapped ? $"PA {faultPa:X8}" : "not mapped") + $", ttya {ttya.Length} chars");
                }
            }
            TestContext.Out.WriteLine($"[lx] halted {machine.Sparc.State.HaltedFlag}, PC 0x{machine.Sparc.State.PC:X8}");
            TestContext.Out.WriteLine($"[lx] ttya ({ttya.Length} chars): {ttya}");
        }

        [Explicit("Prints a disassembly of part of the real LX PROM")]
        [TestCase(0x7000_7A54u, 0x7000_7BC0u)]
        [TestCase(0x7001_9440u, 0x7001_9680u)]   // code words busy in the boot-disk stall
        [TestCase(0x7001_9B80u, 0x7001_9C20u)]
        [TestCase(0x7001_A140u, 0x7001_A1C0u)]
        [TestCase(0x7000_2C00u, 0x7000_3400u)]   // the FPU trap priority self-tests (the "<" one fails at 0x70003194)
        [TestCase(0x7000_6920u, 0x7000_6A80u)]   // the user timer self-test
        [TestCase(0x7000_0000u, 0x7000_0200u)]   // the trap table the self-tests run with
        [TestCase(0x7000_6A80u, 0x7000_6F80u)]   // the counter/timer self-test
        [TestCase(0x7000_1900u, 0x7000_1A40u)]   // the self-test trap handlers for levels 9 to 11
        [TestCase(0x7000_1C00u, 0x7000_1D40u)]   // the self-test trap handlers for levels 13 to 15
        [TestCase(0x7000_3C00u, 0x7000_4440u)]   // the DMA2 Ethernet register self-tests (E_CSR at 0x78400010)
        [TestCase(0x7000_7340u, 0x7000_7440u)]   // the helpers the DMA2 register self-tests call around a refused access
        [TestCase(0x7000_5700u, 0x7000_5A00u)]   // the LANCE address port self-test, after the E_CSR test
        public void LxProm_Disassemble(uint first, uint last)
        {
            byte[] prom = LoadLxProm();
            for (uint pc = first; pc <= last; pc += 4)
            {
                int offset = (int)(pc - 0x7000_0000u);
                uint word = (uint)((prom[offset] << 24) | (prom[offset + 1] << 16) | (prom[offset + 2] << 8) | prom[offset + 3]);
                TestContext.Out.WriteLine($"{pc:X8} {word:X8} {InstructionFormatter.Disassemble(pc, word)}");
            }
        }

        // The PROM's Forth is token threaded: %g5 is the instruction pointer, %g2 the token base,
        // and token t names the word whose code field is at %g2 + 4 * t (inner interpreter at
        // 0xFFEF0130). This stops at the first register the model refuses and prints the tokens
        // around %g5, each with the bytes in front of its code field, where the name is kept.
        [Explicit("Prints the Forth tokens around the point where the LX PROM run stops")]
        [TestCase(20000000)]
        [TestCase(300000000)]
        public void LxProm_ForthAtStop(int steps)
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            NotSupportedException? stop = null;
            for (int i = 0; i < steps && machine.Sparc.State.HaltedFlag == 0 && stop == null; i++)
            {
                try
                {
                    machine.Step();
                }
                catch (NotSupportedException e)
                {
                    stop = e;
                }
            }
            Assert.That(stop, Is.Not.Null, "the run did not stop on an unmodelled register");
            TestContext.Out.WriteLine($"[lx] stop: {stop!.Message}");

            PrintForthTokens(machine);
        }

        // The tokens around %g5, each with the bytes in front of its code field (the name).
        private static void PrintForthTokens(Sun4mLxMachine machine)
        {
            SPARCRegisters regs = machine.Sparc.Registers;
            uint ip = regs.G5;
            uint tokenBase = regs.G2;
            TestContext.Out.WriteLine($"[lx] PC {machine.Sparc.State.PC:X8} IP(%g5) {ip:X8} base(%g2) {tokenBase:X8} TOS(%g4) {regs.G4:X8} SP(%g7) {regs.G7:X8} RP(%g6) {regs.G6:X8}");
            for (uint at = ip - 24; at < ip + 40; at += 2)
            {
                uint token = ReadVirtual16(machine, at);
                uint cfa = tokenBase + 4 * token;
                StringBuilder name = new StringBuilder();
                for (uint b = cfa - 24; b < cfa; b++)
                {
                    uint c = ReadVirtual8(machine, b);
                    name.Append(c >= 0x20 && c < 0x7F ? (char)c : '.');
                }
                TestContext.Out.WriteLine($"{(at == ip ? ">" : " ")} {at:X8} token {token:X4} cfa {cfa:X8} [{name}]");
            }
        }

        // The name of the headered word whose body holds the address: the nearest header before
        // it, a length byte with bit 7 set and that many printable characters in front of it.
        // A headerless word gives the name of the one before it, so the offset is printed too.
        private static string ForthNameBefore(Sun4mLxMachine machine, uint address)
        {
            for (uint p = address - 1; p > address - 0x1000; p--)
            {
                uint b = ReadVirtual8(machine, p);
                int length = (int)(b & 0x1F);
                if ((b & 0x80) == 0 || length == 0 || b == 0xFF)
                {
                    continue;
                }
                bool printable = true;
                for (int k = 1; k <= length; k++)
                {
                    uint c = ReadVirtual8(machine, p - (uint)k);
                    if (c <= 0x20 || c >= 0x7F)
                    {
                        printable = false;
                        break;
                    }
                }
                if (!printable)
                {
                    continue;
                }
                StringBuilder name = new StringBuilder();
                for (int k = length; k >= 1; k--)
                {
                    name.Append((char)ReadVirtual8(machine, p - (uint)k));
                }
                return $"{name}+0x{address - p:X}";
            }
            return "?";
        }

        /// <summary>
        /// Appends one line to <paramref name="log"/> when the ESP's status, interrupt status,
        /// sequence step, internal state or DMA CSR differs from <paramref name="last"/>.
        /// </summary>
        /// <param name="machine">
        /// The LX.
        /// </param>
        /// <param name="at">
        /// Instructions since the boot command, printed with the line.
        /// </param>
        /// <param name="log">
        /// Where the lines go. Stops growing after 800 lines.
        /// </param>
        /// <param name="last">
        /// The packed state seen last time; updated.
        /// </param>
        /// <param name="lastCsr">
        /// The DMA CSR seen last time; updated.
        /// </param>
        private static void TraceEspChange(Sun4mLxMachine machine, long at, StringBuilder log, ref ulong last, ref uint lastCsr)
        {
            EspRegisters r = machine.EspBoard.Esp.DebugRegisters;
            uint csr = machine.EspBoard.ReadDmaRegister(0);
            int state = r.GetActiveState();
            ulong packed = ((ulong)r.status << 56) | ((ulong)r.istatus << 48) | ((ulong)r.seq << 40)
                | ((ulong)(state & 0xFFFF) << 24);
            if (packed == last && csr == lastCsr)
            {
                return;
            }
            last = packed;
            lastCsr = csr;
            if (log.Length > 800 * 90)
            {
                return;
            }
            log.Append($"  +{at,12:N0} stat {r.status:X2} ist {r.istatus:X2} seq {r.seq} state {state:X4} csr {csr:X8} tc {r.tcounter:X} pc {machine.Sparc.State.PC:X8}");
            log.Append('\n');
        }

        // Decodes the token stream in a range, with the header name of each token (the name
        // ends three bytes before the code field, behind a length byte with bit 7 set) and the
        // inline operand of (lit) 0x3F, (wlit) 0x4B, branch 0x60 and ?branch 0x66.
        private static void PrintForthRange(Sun4mLxMachine machine, uint first, uint last)
        {
            uint tokenBase = machine.Sparc.Registers.G2;
            TestContext.Out.WriteLine($"[lx] Forth tokens {first:X8}-{last:X8}:");
            uint at = first & ~1u;
            while (at < last)
            {
                uint token = ReadVirtual16(machine, at);
                uint cfa = tokenBase + 4 * token;
                string name = HeaderName(machine, cfa);
                uint code = tokenBase + 4 * ReadVirtual16(machine, cfa);
                string kind = code == 0xFFD1_94C0u ? " colon" : "";
                switch (token)
                {
                    case 0x3F:
                        TestContext.Out.WriteLine($"  {at:X8} {token:X4} (lit) {ReadVirtual32(machine, at + 2):X8}");
                        at += 6;
                        continue;
                    case 0x4B:
                        TestContext.Out.WriteLine($"  {at:X8} {token:X4} (wlit) {ReadVirtual16(machine, at + 2):X4}");
                        at += 4;
                        continue;
                    case 0x60:
                    case 0x66:
                        short offset = (short)ReadVirtual16(machine, at + 2);
                        TestContext.Out.WriteLine($"  {at:X8} {token:X4} {(token == 0x60 ? "branch" : "?branch")} -> {at + 2 + (uint)offset:X8}");
                        at += 4;
                        continue;
                }
                TestContext.Out.WriteLine($"  {at:X8} {token:X4} {name} (cfa {cfa:X8}{kind})");
                at += 2;
            }
        }

        private static string HeaderName(Sun4mLxMachine machine, uint cfa)
        {
            uint b = ReadVirtual8(machine, cfa - 3);
            int length = (int)(b & 0x1F);
            if ((b & 0x80) == 0 || length == 0 || b == 0xFF)
            {
                return "-";
            }
            StringBuilder name = new StringBuilder();
            for (int k = length; k >= 1; k--)
            {
                uint c = ReadVirtual8(machine, cfa - 3 - (uint)k);
                if (c <= 0x20 || c >= 0x7F)
                {
                    return "-";
                }
                name.Append((char)c);
            }
            return name.ToString();
        }

        private static uint ReadVirtual32(Sun4mLxMachine machine, uint va)
            => (ReadVirtual16(machine, va) << 16) | ReadVirtual16(machine, va + 2);

        // A fresh NVRAM: the PROM sets its defaults, so the console is the keyboard and the
        // on-board GX. The banner and ok must be on the screen (kept as screenshots/lx-power-on.png),
        // and the two setenv lines and reset typed on the Sun keyboard must bring ok to ttya.
        [Explicit("Runs the real LX PROM to ok on the GX, then on ttya; minutes long")]
        [Test]
        public void LxProm_ReachesOkPrompt()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);

            const long InstructionBudget = 3_000_000_000;
            long executed = 0;
            bool atOk = MoveConsoleToTtya(machine, ttya, ref executed, InstructionBudget);

            TestContext.Out.WriteLine($"[lx] {executed:N0} instructions, PC 0x{machine.Sparc.State.PC:X8}, halted {machine.Sparc.State.HaltedFlag}");
            TestContext.Out.WriteLine($"[lx] ttya ({ttya.Length} chars): {ttya}");
            RetroCore.Testing.OsTestReport.Current?.Option("Instructions run", executed.ToString("N0"));
            RetroCore.Testing.OsTestReport.Current?.ScreenText("what the PROM wrote on ttya", ttya.ToString());
            Assert.That(ttya.ToString(), Does.Contain("at 3,0  cgsix"), "the PROM must probe the GX in slot 3");
            Assert.That(atOk, Is.True, "after the setenv lines and reset typed on the keyboard, the LX PROM must reach ok on ttya");
            // After the typed reset the PROM times 5000 passes of a loop against the clock's
            // seconds. Without the memory read time (MicroSparcMemorySystem) the passes ran in
            // 0.22 emulated seconds, the PROM saw no tick, printed this and set the date back.
            Assert.That(ttya.ToString(), Does.Not.Contain("Starting real time clock"),
                "the MK48T08 is running, so the PROM must not restart it");
        }

        // The host runs a machine one frame at a time: clock / 60 cycles per Run call, and stops a
        // machine whose Run call holds the emulation lock for more than about two seconds. This
        // times each such slice through power-on and prints the slow ones, with the PC before and
        // after and how far ttya has got, to find where the LX stops responding in the host.
        [Explicit("Diagnostic: times frame-sized Run slices through the LX PROM power-on; minutes long")]
        [Test]
        public void LxProm_FrameSliceTimes()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            const int Slice = 50_000_000 / 60;
            // 2400 slices: 40 emulated seconds.
            const int Slices = 2400;
            System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
            long slowest = 0;
            for (int i = 0; i < Slices && machine.Sparc.State.HaltedFlag == 0; i++)
            {
                uint before = machine.Sparc.State.PC;
                watch.Restart();
                machine.Run(Slice);
                watch.Stop();
                long ms = watch.ElapsedMilliseconds;
                if (ms > slowest)
                {
                    slowest = ms;
                }
                if (ms >= 300)
                {
                    TestContext.Out.WriteLine($"[slice {i}] {ms} ms, PC 0x{before:X8} -> 0x{machine.Sparc.State.PC:X8}, ttya {ttya.Length} chars");
                }
            }
            TestContext.Out.WriteLine($"[lx] slowest slice {slowest} ms; ttya ({ttya.Length} chars): {ttya}");
        }

        // Every access to the first 16 NVRAM bytes during power-on, in order, with the PC and the
        // code around each write. A Reset after power-on takes the PROM's failure path because
        // byte 1 is not 0 then (LxProm_ResetVersusPowerOn_FirstDifference, measured 2026-11-01);
        // this shows who writes it and whether anything clears it again.
        [Explicit("Diagnostic: records the LX PROM's accesses to NVRAM bytes 0 to 15 during power-on; minutes long")]
        [Test]
        public void LxProm_NvramLowBytesDuringPowerOn()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            const uint NvramPa = 0x7120_0000u;
            StringBuilder log = new StringBuilder();
            System.Collections.Generic.List<uint> writePcs = new System.Collections.Generic.List<uint>();
            int logged = 0;
            long executed = 0;
            SystemBus.MemoryMapper physical = ((SystemBus.SystemBus)machine.Bus).GetSpaceMapper(0);
            physical.DebuggingEnabled = true;
            physical.MemoryAccessed += (uint address, byte value, bool isWrite) =>
            {
                if (address >= NvramPa && address < NvramPa + 16 && logged < 400)
                {
                    logged++;
                    log.AppendLine($"  ~{executed:N0} {(isWrite ? "write" : "read ")} +{address - NvramPa} = {value:X2}  PC {machine.Sparc.State.PC:X8}");
                    if (isWrite && writePcs.Count < 8 && !writePcs.Contains(machine.Sparc.State.PC))
                    {
                        writePcs.Add(machine.Sparc.State.PC);
                    }
                }
            };
            bool settled = WaitForGxToSettle(machine, ref executed, 3_000_000_000);
            physical.DebuggingEnabled = false;
            TestContext.Out.WriteLine($"[lx] settled {settled} after {executed:N0}; {logged} accesses to NVRAM bytes 0 to 15:");
            TestContext.Out.Write(log.ToString());
            for (int i = 0; i < writePcs.Count; i++)
            {
                uint pc = writePcs[i];
                TestContext.Out.WriteLine($"  code around the write at PC {pc:X8}:");
                for (uint a = pc - 0x30; a <= pc + 0x20; a += 4)
                {
                    uint w = ReadInstruction(machine, a);
                    TestContext.Out.WriteLine($"    {a:X8} {w:X8} {InstructionFormatter.Disassemble(a, w)}");
                }
            }
        }

        // Every write to the MK48T08's eight clock bytes (NVRAM 0x1FF8 to 0x1FFF) from power-on to
        // ok, and how many times the seconds byte is read between them, with the PC: what the
        // PROM does to the clock before it prints "Starting real time clock...".
        [Explicit("Diagnostic: records the LX PROM's writes to the MK48T08 clock bytes from power-on to ok; minutes long")]
        [Test]
        public void LxProm_ClockByteWritesToOk()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            const uint ClockPa = 0x7120_0000u + 0x1FF8u;
            StringBuilder log = new StringBuilder();
            int logged = 0;
            int secondsReads = 0;
            long executed = 0;
            SystemBus.MemoryMapper physical = ((SystemBus.SystemBus)machine.Bus).GetSpaceMapper(0);
            physical.DebuggingEnabled = true;
            int lastSeconds = -1;
            int controlWrites = 0;
            long windowFirstCycles = 0;
            long windowLastCycles = 0;
            int otherLogged = 0;
            physical.MemoryAccessed += (uint address, byte value, bool isWrite) =>
            {
                // Device accesses (not RAM, not the clock bytes) inside one stretch of the poll.
                if (address >= 0x1000_0000u && (address < ClockPa || address > ClockPa + 7)
                    && lastSeconds >= 0 && secondsReads >= 100 && secondsReads < 103 && executed >= 440_000_000 && otherLogged < 300)
                {
                    otherLogged++;
                    log.AppendLine($"  cyc {machine.Sparc.State.TotalCycles:N0} other {(isWrite ? "write" : "read ")} {address:X8} = {value:X2}  PC {machine.Sparc.State.PC:X8}");
                    return;
                }
                if (address < ClockPa || address > ClockPa + 7 || logged >= 600)
                {
                    return;
                }
                // Around the "Starting real time clock" decision every access is logged, with the
                // 5000-pass seconds poll folded into one line per value (measured 2026-11-03: the
                // poll runs from about 449 M instructions, the kick start follows at about 456 M).
                if (executed >= 440_000_000 && executed <= 460_000_000)
                {
                    long cycles = machine.Sparc.State.TotalCycles;
                    if (isWrite && address == ClockPa && (value == 0x00 || value == 0x40))
                    {
                        return;
                    }
                    if (!isWrite && address == ClockPa + 1 && value == lastSeconds)
                    {
                        secondsReads++;
                        windowLastCycles = cycles;
                        return;
                    }
                    if (secondsReads > 0)
                    {
                        logged++;
                        log.AppendLine($"  cyc {windowLastCycles:N0} seconds {lastSeconds:X2} read {secondsReads} more times since cyc {windowFirstCycles:N0}");
                    }
                    logged++;
                    log.AppendLine($"  cyc {cycles:N0} {(isWrite ? "write" : "read ")} +{address - ClockPa} = {value:X2}  PC {machine.Sparc.State.PC:X8}");
                    if (!isWrite && address == ClockPa + 1)
                    {
                        lastSeconds = value;
                    }
                    secondsReads = 0;
                    windowFirstCycles = cycles;
                    return;
                }
                if (!isWrite)
                {
                    if (address != ClockPa + 1) return;
                    secondsReads++;
                    if (value != lastSeconds)
                    {
                        logged++;
                        log.AppendLine($"  ~{executed:N0} ttya {ttya.Length} seconds read {value:X2} (was {lastSeconds:X2}, {secondsReads} reads, {controlWrites} control writes since)  PC {machine.Sparc.State.PC:X8}");
                        lastSeconds = value;
                        secondsReads = 0;
                        controlWrites = 0;
                    }
                    return;
                }
                if (address == ClockPa && (value == 0x00 || value == 0x40))
                {
                    controlWrites++;
                    return;
                }
                logged++;
                log.AppendLine($"  ~{executed:N0} ttya {ttya.Length} write +{address - ClockPa} = {value:X2}  PC {machine.Sparc.State.PC:X8}");
            };
            bool atOk = MoveConsoleToTtya(machine, ttya, ref executed, 3_000_000_000);
            physical.DebuggingEnabled = false;
            TestContext.Out.WriteLine($"[lx] ok {atOk} after {executed:N0}; {logged} writes to the clock bytes:");
            TestContext.Out.Write(log.ToString());
            TestContext.Out.WriteLine($"[lx] seconds read {secondsReads} times after the last write");
            TestContext.Out.WriteLine($"[lx] ttya: {ttya}");
        }

        // What one pass of the PROM's 5000-pass "is the clock ticking" poll executes: the machine
        // runs until the poll has read the same seconds 200 times, then the CPU is stepped one
        // instruction at a time to the next seconds read, counting instructions, cycles and PCs.
        [Explicit("Diagnostic: steps one pass of the LX PROM's clock poll; minutes long")]
        [Test]
        public void LxProm_OneClockPollPass()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            const uint SecondsPa = 0x7120_0000u + 0x1FF9u;
            int sameReads = 0;
            int lastSeconds = -1;
            bool secondsRead = false;
            long executed = 0;
            SystemBus.MemoryMapper physical = ((SystemBus.SystemBus)machine.Bus).GetSpaceMapper(0);
            physical.DebuggingEnabled = true;
            physical.MemoryAccessed += (uint address, byte value, bool isWrite) =>
            {
                if (isWrite || address != SecondsPa) return;
                secondsRead = true;
                if (value == lastSeconds) { sameReads++; return; }
                lastSeconds = value;
                sameReads = 0;
            };
            string stage = "none";
            Assert.That(WaitForGxToSettle(machine, ref executed, 3_000_000_000), Is.True);
            if (sameReads >= 200) stage = "power-on";
            PressStopA(machine, ref executed);
            TypeOnSunKeyboard(machine, "setenv auto-boot? false", ref executed);
            TypeOnSunKeyboard(machine, "setenv input-device ttya", ref executed);
            TypeOnSunKeyboard(machine, "setenv output-device ttya", ref executed);
            if (stage == "none" && sameReads >= 200) stage = "setenv";
            TypeOnSunKeyboard(machine, "reset", ref executed);
            if (stage == "none" && sameReads >= 200) stage = "typing reset";
            long started = executed;
            while (sameReads < 200 && executed - started < 2_000_000_000)
            {
                machine.Run(1 << 14);
                executed += 1 << 14;
            }
            TestContext.Out.WriteLine($"[lx] poll found at ~{executed:N0} (stage {stage}), same seconds {lastSeconds:X2} read {sameReads} times");
            Assert.That(sameReads, Is.GreaterThanOrEqualTo(200));

            // Step to the end of the current pass, then count one full pass.
            secondsRead = false;
            while (!secondsRead) machine.Step();
            secondsRead = false;
            long cycles0 = machine.Sparc.State.TotalCycles;
            long ticks0 = machine.DeviceScheduler!.CurrentTick;
            int instructions = 0;
            Dictionary<uint, int> pcs = new Dictionary<uint, int>();
            Dictionary<uint, uint> words = new Dictionary<uint, uint>();
            List<string> trace = new List<string>();
            List<string> words2 = new List<string>();
            byte[] prom = LoadLxProm();
            while (!secondsRead && instructions < 2_000_000)
            {
                uint pc = machine.Sparc.State.PC;
                pcs.TryGetValue(pc, out int n);
                pcs[pc] = n + 1;
                long c0 = machine.Sparc.State.TotalCycles;
                if (pc == 0xFFEF0144u)
                {
                    // NEXT's jmpl %l0 + %g2: the code address of the word being run.
                    uint target = machine.Sparc.ReadIntegerRegister(16) + machine.Sparc.ReadIntegerRegister(2);
                    words2.Add($"  {LxWordName(prom, target),-24} at {target:X8}  ip {machine.Sparc.ReadIntegerRegister(5) - 2:X8}  tos {machine.Sparc.ReadIntegerRegister(4):X8}");
                }
                machine.Step();
                words[pc] = machine.Sparc.State.IR;
                if (pc >= 0xFFEF0000u && trace.Count < 60)
                {
                    trace.Add($"  {pc:X8} {machine.Sparc.State.IR:X8} {InstructionFormatter.Disassemble(pc, machine.Sparc.State.IR),-36} cyc {machine.Sparc.State.TotalCycles - c0}  o0 {machine.Sparc.ReadIntegerRegister(8):X8} o1 {machine.Sparc.ReadIntegerRegister(9):X8} g1 {machine.Sparc.ReadIntegerRegister(1):X8}");
                }
                instructions++;
            }
            TestContext.Out.WriteLine("[lx] the Forth words of one pass, in order:");
            for (int i = 0; i < words2.Count; i++) TestContext.Out.WriteLine(words2[i]);
            TestContext.Out.WriteLine("[lx] first steps inside the inner loop:");
            for (int i = 0; i < trace.Count; i++) TestContext.Out.WriteLine(trace[i]);
            physical.DebuggingEnabled = false;
            long cycles = machine.Sparc.State.TotalCycles - cycles0;
            long ticks = machine.DeviceScheduler!.CurrentTick - ticks0;
            TestContext.Out.WriteLine($"[lx] one pass: {instructions:N0} instructions, {cycles:N0} CPU cycles, {ticks:N0} scheduler ticks with the SBus waits, {pcs.Count} distinct PCs");
            // Where the pass's code and Forth tokens are: the PROM's own mapping of FFD0xxxx and up.
            uint[] probe = { 0xFFD1A204u, 0xFFD2FF8Eu, 0xFFEF0130u, 0xFFEE7FF9u };
            for (int i = 0; i < probe.Length; i++)
            {
                bool ok = machine.Mmu.Translate(probe[i], Abstractions.Cpu.AccessKind.InstructionFetch, 0x09, out uint pa, out int space, out _);
                TestContext.Out.WriteLine($"[lx] VA {probe[i]:X8} -> {(ok ? $"PA {pa:X8} bus space {space}" : "no translation")}");
            }
            List<KeyValuePair<uint, int>> sorted = new List<KeyValuePair<uint, int>>(pcs);
            sorted.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < sorted.Count; i++)
            {
                uint w = words[sorted[i].Key];
                TestContext.Out.WriteLine($"  PC {sorted[i].Key:X8} x{sorted[i].Value,-4} {w:X8} {InstructionFormatter.Disassemble(sorted[i].Key, w)}");
            }
        }

        // The name of the LX PROM Forth word whose code starts at a PROM address (mapped at
        // FFD00000): the byte 7 before the code is 0x80 plus the name length, the name before it.
        private static string LxWordName(byte[] prom, uint codeAddress)
        {
            if (codeAddress < 0xFFD0_0000u || codeAddress - 0xFFD0_0000u >= (uint)prom.Length) return "(not in PROM)";
            int at = (int)(codeAddress - 0xFFD0_0000u) - 7;
            if (at < 1 || (prom[at] & 0x80) == 0) return "(no header)";
            int length = prom[at] & 0x1F;
            if (length == 0 || at - length < 0) return "(no header)";
            return Encoding.ASCII.GetString(prom, at - length, length);
        }

        // Which NVRAM bytes the PROM reads during power-on, with the PC of the first read of each,
        // and the code around the reads of the top 64 bytes (the IDPROM and the clock). Measures
        // where lx.bin looks for its IDPROM and what it compares the machine type byte with.
        [Explicit("Diagnostic: records the LX PROM's NVRAM reads during power-on; minutes long")]
        [Test]
        public void LxProm_NvramReadsDuringPowerOn()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            const uint NvramPa = 0x7120_0000u;
            const int NvramBytes = 0x2000;
            uint[] firstPc = new uint[NvramBytes];
            int[] reads = new int[NvramBytes];
            SystemBus.MemoryMapper physical = ((SystemBus.SystemBus)machine.Bus).GetSpaceMapper(0);
            physical.DebuggingEnabled = true;
            physical.MemoryAccessed += (uint address, byte value, bool isWrite) =>
            {
                if (!isWrite && address >= NvramPa && address < NvramPa + NvramBytes)
                {
                    int o = (int)(address - NvramPa);
                    if (reads[o]++ == 0)
                    {
                        firstPc[o] = machine.Sparc.State.PC;
                    }
                }
            };
            long executed = 0;
            bool settled = WaitForGxToSettle(machine, ref executed, 3_000_000_000);
            physical.DebuggingEnabled = false;
            TestContext.Out.WriteLine($"[lx] settled {settled} after {executed:N0}; ttya: {ttya}");
            for (int o = 0; o < NvramBytes; o++)
            {
                if (reads[o] != 0)
                {
                    TestContext.Out.WriteLine($"  +0x{o:X4} read {reads[o]} times, first at PC {firstPc[o]:X8}");
                }
            }
            for (int o = NvramBytes - 64; o < NvramBytes; o++)
            {
                if (reads[o] == 0)
                {
                    continue;
                }
                TestContext.Out.WriteLine($"  code around the first read of +0x{o:X4}:");
                uint pc = firstPc[o];
                for (uint a = pc - 0x20; a <= pc + 0x40; a += 4)
                {
                    uint w = ReadInstruction(machine, a);
                    TestContext.Out.WriteLine($"    {a:X8} {w:X8} {InstructionFormatter.Disassemble(a, w)}");
                }
            }
        }

        [Explicit("Diagnostic: power on to ok, then Reset and ColdReset, saving the GX frame after each; many minutes long")]
        [Test]
        public void LxProm_ResetAndColdResetAfterPowerOn()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            long executed = 0;
            bool settled = WaitForGxToSettle(machine, ref executed, 3_000_000_000);
            TestContext.Out.WriteLine($"[lx] power on: settled {settled} after {executed:N0}");
            FrameProof.AssertShowsSomething(machine.Gx, "reset-0-power-on", 0.001);
            for (int round = 1; round <= 2; round++)
            {
                string what = round == 1 ? "Reset" : "ColdReset";
                if (round == 1)
                {
                    machine.Reset();
                }
                else
                {
                    machine.ColdReset();
                }
                long after = 0;
                bool again = WaitForGxToSettle(machine, ref after, 3_000_000_000);
                TestContext.Out.WriteLine($"[lx] {what}: settled again {again} after {after:N0}, PC {machine.Sparc.State.PC:X8}, ttya so far {ttya.Length} chars");
                FrameProof.AssertShowsSomething(machine.Gx, $"reset-{round}-{what}", 0.0001);
            }
        }

        // A warm Reset after power-on ends in "Power-On Selftest FAILED ... Replace CPU Board" on the
        // screen (measured 2026-10-31), a fresh power-on does not. This runs a fresh machine and a
        // reset one side by side, one instruction each, and prints where their paths first part:
        // the instructions before, and both register sets.
        [Explicit("Diagnostic: a fresh power-on and a Reset after power-on run in lockstep to their first difference; many minutes long")]
        [Test]
        public void LxProm_ResetVersusPowerOn_FirstDifference()
        {
            Sun4mLxMachine reset = new Sun4mLxMachine(LoadLxProm());
            long executed = 0;
            Assert.That(WaitForGxToSettle(reset, ref executed, 3_000_000_000), Is.True, "power-on did not settle");
            reset.Reset();
            Sun4mLxMachine fresh = new Sun4mLxMachine(LoadLxProm());

            const int Kept = 48;
            uint[] lastPc = new uint[Kept];
            long limit = long.Parse(TestContext.Parameters.Get("lockstepLimit", "600000000"));
            for (long n = 0; n < limit; n++)
            {
                uint pcFresh = fresh.Sparc.State.PC;
                uint pcReset = reset.Sparc.State.PC;
                if (pcFresh != pcReset)
                {
                    TestContext.Out.WriteLine($"[lx] first difference after {n:N0} instructions: fresh PC {pcFresh:X8}, reset PC {pcReset:X8}");
                    for (long k = Math.Max(0, n - Kept); k < n; k++)
                    {
                        uint at = lastPc[k % Kept];
                        uint word = ReadInstruction(fresh, at);
                        TestContext.Out.WriteLine($"  {at:X8} {word:X8} {InstructionFormatter.Disassemble(at, word)}");
                    }
                    PrintRegisters("fresh", fresh);
                    PrintRegisters("reset", reset);
                    Assert.Pass("difference found");
                }
                lastPc[n % Kept] = pcFresh;
                fresh.Step();
                reset.Step();
            }
            Assert.Fail($"no difference in {limit:N0} instructions");
        }

        // The first power-on finds a blank NVRAM and stores the defaults, diag-switch? true among
        // them. The next power-on reset then runs the PROM's extended diagnostics, which print on
        // ttya. This prints what ttya gets after a Reset, to name the diagnostic that fails.
        [Explicit("Diagnostic: power on, Reset, and print what the PROM's diagnostics write on ttya; many minutes long")]
        [Test]
        public void LxProm_ResetInDiagMode_PrintsTtya()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            long executed = 0;
            Assert.That(WaitForGxToSettle(machine, ref executed, 3_000_000_000), Is.True, "power-on did not settle");
            int before = ttya.Length;
            machine.Reset();
            long after = 0;
            bool settled = WaitForGxToSettle(machine, ref after, 3_000_000_000);
            TestContext.Out.WriteLine($"[lx] after Reset: settled {settled} after {after:N0}, PC {machine.Sparc.State.PC:X8}");
            TestContext.Out.WriteLine($"[lx] ttya after Reset ({ttya.Length - before} chars):");
            TestContext.Out.WriteLine(ttya.ToString(before, ttya.Length - before));
            FrameProof.AssertShowsSomething(machine.Gx, "lx-reset-diag-mode", 0.0001);
        }

        // The gate for the PROM's extended self-test after a Reset (diag-switch? true): every
        // test runs, from "MMU Context Table Reg Test" to "TOD Registers Test", none prints
        // ERROR, and the PROM goes on to "ttya initialized" and the SBus probe. First passed
        // 2026-11-01, after the DMA2 access-width rules, the AFSR write faults and the DMA2 next
        // address registers.
        [Explicit("Boot gate: power on, Reset, and the PROM's extended self-test must pass; about 16 minutes")]
        [Test]
        public void LxProm_ResetInDiagMode_SelfTestPasses()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            long executed = 0;
            Assert.That(WaitForGxToSettle(machine, ref executed, 3_000_000_000), Is.True, "power-on did not settle");
            int before = ttya.Length;
            machine.Reset();
            long after = 0;
            Assert.That(WaitForGxToSettle(machine, ref after, 3_000_000_000), Is.True, "the Reset did not settle");
            string log = ttya.ToString(before, ttya.Length - before);
            TestContext.Out.WriteLine(log);

            Assert.That(log, Does.Contain("MMU Context Table Reg Test"), "the extended self-test did not start");
            Assert.That(log, Does.Contain("DMA2 D_NADDR Register Test"));
            Assert.That(log, Does.Contain("TOD Registers Test"), "the self-test did not reach its last test");
            Assert.That(log, Does.Not.Contain("ERROR"), "a self-test failed");
            int lastTest = log.IndexOf("TOD Registers Test", StringComparison.Ordinal);
            Assert.That(log.IndexOf("ttya initialized", lastTest, StringComparison.Ordinal), Is.GreaterThan(lastTest),
                "the PROM did not go on after the self-test");
        }

        // After the FPU tests pass, the extended self-test after a Reset stops at "PROC0 User
        // Timer Test: Processor User Timer Not Incrementing" (measured 2026-11-01). This logs
        // every access to the counter/timer and interrupt registers (0x71D00000 to 0x71E1001F)
        // with the PC, from the test's title on ttya to its error line, and the code around each
        // PC. With the microSPARC timing the user timer test passes and the next one, "PROC0
        // Counter/Timer Test", reports "No interrupt received, expected 0000001e" (measured
        // 2026-11-01).
        [Explicit("Diagnostic: one of the LX PROM's timer self-tests after a Reset; many minutes long")]
        [TestCase("PROC0 User Timer Test")]
        [TestCase("PROC0 Counter/Timer Test")]
        [TestCase("Soft Interrupts OFF Test")]
        [TestCase("PROC0 Interrupt Regs Tests")]
        public void LxProm_ResetUserTimerTest_TimerAccesses(string title)
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            long executed = 0;
            Assert.That(WaitForGxToSettle(machine, ref executed, 3_000_000_000), Is.True, "power-on did not settle");
            int before = ttya.Length;
            machine.Reset();
            long n = 0;
            while (ttya.ToString(before, ttya.Length - before).IndexOf(title, StringComparison.Ordinal) < 0)
            {
                Assert.That(n < 600_000_000L, Is.True, "the test never started; ttya:" + System.Environment.NewLine + ttya.ToString(before, ttya.Length - before));
                machine.Step();
                n++;
            }
            TestContext.Out.WriteLine($"[lx] \"{title}\" starts after {n:N0} instructions, PC {machine.Sparc.State.PC:X8}");

            StringBuilder log = new StringBuilder();
            System.Collections.Generic.List<uint> pcs = new System.Collections.Generic.List<uint>();
            int logged = 0;
            long step = 0;
            SystemBus.MemoryMapper physical = ((SystemBus.SystemBus)machine.Bus).GetSpaceMapper(0);
            physical.DebuggingEnabled = true;
            physical.MemoryAccessed += (uint address, byte value, bool isWrite) =>
            {
                if (address >= 0x71D0_0000u && address < 0x71E1_0020u && logged < 1200)
                {
                    logged++;
                    uint pc = machine.Sparc.State.PC;
                    log.AppendLine($"  +{step:N0} {(isWrite ? "write" : "read ")} {address:X8} = {value:X2}  PC {pc:X8}  PSR {machine.Sparc.State.PSR:X8}");
                    if (pcs.Count < 24 && !pcs.Contains(pc))
                    {
                        pcs.Add(pc);
                    }
                }
            };
            int start = ttya.Length;
            while (ttya.ToString(start, ttya.Length - start).IndexOf("U-NUMBER", StringComparison.Ordinal) < 0 && step < 200_000_000L)
            {
                machine.Step();
                step++;
            }
            physical.DebuggingEnabled = false;
            TestContext.Out.WriteLine($"[lx] {step:N0} instructions to the error; {logged} timer and interrupt register accesses:");
            TestContext.Out.Write(log.ToString());
            TestContext.Out.WriteLine("[lx] ttya: " + ttya.ToString(start, ttya.Length - start));
            for (int i = 0; i < pcs.Count; i++)
            {
                TestContext.Out.WriteLine($"  code around PC {pcs[i]:X8}:");
                for (uint a = pcs[i] - 0x40; a <= pcs[i] + 0x40; a += 4)
                {
                    uint w = ReadInstruction(machine, a);
                    TestContext.Out.WriteLine($"    {a:X8} {w:X8} {InstructionFormatter.Disassemble(a, w)}");
                }
            }
        }

        // Where the emulated time goes between a Reset and one of the PROM's self-tests: the time
        // each title is printed, every system counter interrupt (level 10), and the cycles spent per
        // 16 MB region of PC. "Soft Interrupts OFF Test" reads the system interrupt pending register
        // and expects 0; with the microSPARC timing the free-running system counter had already
        // interrupted (bit 19) by then (measured 2026-11-01).
        [Explicit("Diagnostic: emulated time from a Reset to one of the LX PROM's self-tests; minutes long")]
        [TestCase("Soft Interrupts OFF Test")]
        [TestCase("PROC0 Interrupt Regs Tests")]
        public void LxProm_ResetTimeline_ToSelfTest(string title)
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            long executed = 0;
            Assert.That(WaitForGxToSettle(machine, ref executed, 3_000_000_000), Is.True, "power-on did not settle");
            SlavioTimer timer = (SlavioTimer)typeof(Sun4mLxMachine)
                .GetField("_slavioTimer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(machine)!;
            Machines.Base.Scheduler.DeviceScheduler scheduler = machine.DeviceScheduler!;
            StringBuilder events = new StringBuilder();
            long resetTick = 0;
            long n = 0;
            timer.OnSystemTimerIrq += asserted =>
            {
                events.AppendLine($"  {(scheduler.CurrentTick - resetTick) * 20 / 1000:N0} us  +{n:N0}  system counter interrupt {(asserted ? "raised" : "dropped")}  PC {machine.Sparc.State.PC:X8}");
            };
            int before = ttya.Length;
            machine.Reset();
            resetTick = scheduler.CurrentTick;
            long[] cyclesPerRegion = new long[256];
            long[] instrPerRegion = new long[256];
            long[] slowPerRegion = new long[256];
            int printedTo = before;
            while (ttya.ToString(before, ttya.Length - before).IndexOf(title, StringComparison.Ordinal) < 0)
            {
                Assert.That(n < 600_000_000L, Is.True, "the test never started");
                uint pc = machine.Sparc.State.PC;
                long t0 = scheduler.CurrentTick;
                machine.Step();
                n++;
                long d = scheduler.CurrentTick - t0;
                int region = (int)(pc >> 24);
                cyclesPerRegion[region] += d;
                instrPerRegion[region]++;
                if (d >= 80)
                {
                    slowPerRegion[region]++;
                }
                if (ttya.Length > printedTo)
                {
                    string text = ttya.ToString(printedTo, ttya.Length - printedTo);
                    int nl = text.LastIndexOf('\n');
                    if (nl >= 0)
                    {
                        events.AppendLine($"  {(scheduler.CurrentTick - resetTick) * 20 / 1000:N0} us  +{n:N0}  ttya: {text.Substring(0, nl).Trim()}");
                        printedTo += nl + 1;
                    }
                }
            }
            TestContext.Out.WriteLine($"[lx] \"{title}\" starts {n:N0} instructions and {(scheduler.CurrentTick - resetTick) * 20 / 1000:N0} us after the Reset");
            TestContext.Out.Write(events.ToString());
            PrintRegisters("at the title", machine);
            TestContext.Out.WriteLine("[lx] per 16 MB PC region: instructions, cycles, instructions that took 80 cycles or more");
            for (int r = 0; r < 256; r++)
            {
                if (instrPerRegion[r] != 0)
                {
                    TestContext.Out.WriteLine($"  {r:X2}xxxxxx  {instrPerRegion[r],12:N0}  {cyclesPerRegion[r],14:N0}  {slowPerRegion[r],12:N0}");
                }
            }
        }

        private static void PrintRegisters(string label, Sun4mLxMachine machine)
        {
            SPARCRegisters r = machine.Sparc.Registers;
            TestContext.Out.WriteLine($"[lx] {label} PSR {machine.Sparc.State.PSR:X8} NPC {machine.Sparc.State.NPC:X8}");
            TestContext.Out.WriteLine($"[lx] {label} g0..g7 {r.G0:X8} {r.G1:X8} {r.G2:X8} {r.G3:X8} {r.G4:X8} {r.G5:X8} {r.G6:X8} {r.G7:X8}");
            TestContext.Out.WriteLine($"[lx] {label} o0..o7 {r.O0:X8} {r.O1:X8} {r.O2:X8} {r.O3:X8} {r.O4:X8} {r.O5:X8} {r.O6:X8} {r.O7:X8}");
            TestContext.Out.WriteLine($"[lx] {label} l0..l7 {r.L0:X8} {r.L1:X8} {r.L2:X8} {r.L3:X8} {r.L4:X8} {r.L5:X8} {r.L6:X8} {r.L7:X8}");
            TestContext.Out.WriteLine($"[lx] {label} i0..i7 {r.I0:X8} {r.I1:X8} {r.I2:X8} {r.I3:X8} {r.I4:X8} {r.I5:X8} {r.I6:X8} {r.I7:X8}");
        }

        [Explicit("Diagnostic: what the LX PROM writes to the GX register window while it draws the logo; minutes long")]
        [Test]
        public void LxProm_GxRegisterWritesDuringPowerOn()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            StringBuilder ttya = AttachTtya(machine);
            uint gxStart = machine.Gx.StartAddress;
            uint gxEnd = machine.Gx.EndAddress;
            int[] perKilobyte = new int[(int)((gxEnd - gxStart) / 1024) + 1];
            StringBuilder dhcLog = new StringBuilder();
            StringBuilder altLog = new StringBuilder();
            int dhcCount = 0;
            int altCount = 0;
            SystemBus.MemoryMapper physical = ((SystemBus.SystemBus)machine.Bus).GetSpaceMapper(0);
            physical.DebuggingEnabled = true;
            physical.MemoryAccessed += (uint address, byte value, bool isWrite) =>
            {
                if (isWrite && address >= gxStart && address <= gxEnd)
                {
                    perKilobyte[(int)((address - gxStart) / 1024)]++;
                    uint window = address - gxStart;
                    if (window >= 0x40000 && window < 0x42000 && dhcCount < 400)
                    {
                        dhcLog.AppendLine($"  DHC +0x{window - 0x40000:X4} = {value:X2}  PC {machine.Sparc.State.PC:X8}");
                        dhcCount++;
                    }
                    if (window >= 0x80000 && window < 0x82000 && altCount < 200)
                    {
                        altLog.AppendLine($"  ALT +0x{window - 0x80000:X4} = {value:X2}  PC {machine.Sparc.State.PC:X8}");
                        altCount++;
                    }
                }
            };
            long executed = 0;
            bool settled = WaitForGxToSettle(machine, ref executed, 3_000_000_000);
            physical.DebuggingEnabled = false;
            TestContext.Out.WriteLine($"[lx] settled {settled} after {executed:N0}; GX window {gxStart:X8}-{gxEnd:X8}");
            for (int k = 0; k < perKilobyte.Length; k++)
            {
                if (perKilobyte[k] != 0)
                {
                    TestContext.Out.WriteLine($"  GX window +0x{k * 1024:X6}: {perKilobyte[k]} byte writes");
                }
            }
            TestContext.Out.WriteLine("[lx] first writes to the DHC region:");
            TestContext.Out.Write(dhcLog.ToString());
            TestContext.Out.WriteLine("[lx] first writes to the ALT region:");
            TestContext.Out.Write(altLog.ToString());
            int changed = 0;
            for (int i = 0; i < 256; i++)
            {
                (byte r, byte g, byte b) = machine.Gx.GetColormapEntry(i);
                if (r != i || g != i || b != i)
                {
                    changed++;
                    if (changed <= 40)
                    {
                        TestContext.Out.WriteLine($"  palette[{i}] = {r:X2} {g:X2} {b:X2}");
                    }
                }
            }
            TestContext.Out.WriteLine($"[lx] palette entries that differ from the grey ramp: {changed}");
            FrameProof.AssertShowsSomething(machine.Gx, "gx-logo", 0.001);
        }

        /// <summary>
        /// The LX boots SunOS 4.1.4 from its configured disk to a login prompt on ttya, and root
        /// logs in to a shell.
        /// </summary>
        /// <remarks>
        /// The disk is LX_SunOS-4-1-4_configured.img (see <see cref="Sun4mDiskImages"/>): SunOS
        /// 4.1.4 installed from the Solaris 1.1.2 CD onto a blank disk, then configured through the
        /// install program's screens (hostname lxsun, time zone GMT, no network, no root password,
        /// no user account; measured 2026-11-01). The test boots a copy, because a boot writes to
        /// the disk. Measured on the way: "lxsun login:" 2,536,767,488 instructions after "boot"
        /// (2026-11-04, with the memory read time and the ESP at 40 MHz), counting the one reboot
        /// that fsck makes on this disk, then "SunOS Release 4.1.4 (GENERIC)" and the prompt
        /// "lxsun# ".
        /// </remarks>
        [Test]
        [Explicit("Boots SunOS 4.1.4 on the LX to a root shell; about 3 minutes")]
        public void LxSunOs_BootsToLoginAndRootShell()
        {
            string disk = SunDiskImages.CopyOf(Sun4mDiskImages.Require(Sun4mDiskImages.LxConfigured));
            Sun4mLxMachine? machine = null;
            try
            {
                machine = new Sun4mLxMachine(LoadLxProm());
                Assert.That(machine.MountFile("scsi0", 3, disk, readOnly: false), Is.True);
                StringBuilder ttya = AttachTtya(machine);
                IMachineConsole console = ((IConsoleHost)machine).PrimaryConsole;

                // A fresh NVRAM sends the console to the GX and auto-boots from the network, so the
                // console is moved to ttya first, as an owner would.
                long executed = 0;
                Assert.That(MoveConsoleToTtya(machine, ttya, ref executed, 3_000_000_000L), Is.True,
                    "the PROM did not come back to ok on ttya; ttya:" + System.Environment.NewLine + ttya);

                // The PROM's own default boot device is the network. An installed machine boots from
                // its disk, so the boot device is set as the owner would set it. This also matters
                // after a boot: when fsck repairs the root filesystem it reboots, and the PROM then
                // boots the stored boot device, not the one typed on the command line.
                TypeLine(console, "setenv boot-device disk");
                Assert.That(RunUntil(machine, ttya, "ok ", 200_000_000L), Is.True,
                    "no ok after setenv boot-device; ttya:" + System.Environment.NewLine + ttya);
                // The PROM also prints "Setting diag-switch? NVRAM parameter to true" when it sets
                // its defaults, and with diag-switch? true it boots the diagnostic device (the
                // network) and ignores boot-device (measured 2026-11-01: "boot" after only the line
                // above went to le). An owner turns it off.
                TypeLine(console, "setenv diag-switch? false");
                Assert.That(RunUntil(machine, ttya, "ok ", 200_000_000L), Is.True,
                    "no ok after setenv diag-switch?; ttya:" + System.Environment.NewLine + ttya);
                TypeLine(console, "boot");
                Assert.That(RunUntil(machine, ttya, "login:", 3_000_000_000L), Is.True,
                    "no login prompt; ttya:" + System.Environment.NewLine + ttya);
                int loginAt = ttya.Length;
                TypeLine(console, "root");
                Assert.That(RunUntil(machine, ttya, "lxsun# ", 600_000_000L), Is.True,
                    "no root shell; ttya:" + System.Environment.NewLine + ttya);

                // The kernel prints "SunOS Release 4.1.4" while it boots, so only the text after the
                // login name counts as the banner of the login itself.
                string afterLogin = ttya.ToString().Substring(loginAt);
                TestContext.Out.WriteLine(afterLogin);
                Assert.That(afterLogin, Does.Contain("SunOS Release 4.1.4"), "the login banner");
            }
            finally
            {
                // The mounted disk holds the file open; release it before the copy is deleted.
                machine?.Unmount("scsi0", 3);
                File.Delete(disk);
            }
        }

        /// <summary>
        /// Root logs in on the configured SunOS 4.1.4 disk, runs sync and halt; a boot of the
        /// halted disk then needs no repair.
        /// </summary>
        /// <remarks>
        /// The configured disk was saved while SunOS was running, so every boot of it runs fsck,
        /// which repairs the root filesystem ("FREE BLK COUNT(S) WRONG IN SUPERBLK") and reboots
        /// once (measured 2026-11-01). Halting cleanly marks the filesystems clean, as an owner
        /// shutting down a real machine would. The test works on copies and keeps none of them: the
        /// disk it once made is LX_SunOS-4-1-4_clean.img, beside the configured one. It boots twice.
        /// </remarks>
        [Test]
        [Explicit("Boots SunOS 4.1.4 twice on the LX, to halt it cleanly and to check the halted disk; many minutes")]
        public void LxSunOs_HaltsCleanly_AndTheSavedDiskBootsWithoutRepair()
        {
            string disk = SunDiskImages.CopyOf(Sun4mDiskImages.Require(Sun4mDiskImages.LxConfigured));
            string? check = null;
            try
            {
                Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
                Assert.That(machine.MountFile("scsi0", 3, disk, readOnly: false), Is.True);
                StringBuilder ttya = AttachTtya(machine);
                IMachineConsole console = ((IConsoleHost)machine).PrimaryConsole;
                BootDiskToRootShell(machine, ttya, console);

                // halt syncs the disks itself; the sync before it is what an owner types anyway.
                TypeLine(console, "sync");
                Assert.That(RunUntil(machine, ttya, "lxsun# ", 600_000_000L), Is.True,
                    "no prompt after sync; ttya:" + System.Environment.NewLine + ttya);
                int haltAt = ttya.Length;
                TypeLine(console, "halt");
                Assert.That(RunUntil(machine, ttya, "ok ", 3_000_000_000L), Is.True,
                    "the PROM's ok did not come back after halt; ttya:" + System.Environment.NewLine + ttya);
                TestContext.Out.WriteLine("[lx] after halt:" + System.Environment.NewLine + ttya.ToString().Substring(haltAt));
                machine.Unmount("scsi0", 3);
                check = SunDiskImages.CopyOf(disk);

                // A boot of the saved disk: fsck finds the filesystems clean, so it neither repairs
                // nor reboots before the login prompt.
                Sun4mLxMachine second = new Sun4mLxMachine(LoadLxProm());
                Assert.That(second.MountFile("scsi0", 3, check, readOnly: false), Is.True);
                StringBuilder ttya2 = AttachTtya(second);
                IMachineConsole console2 = ((IConsoleHost)second).PrimaryConsole;
                BootDiskToRootShell(second, ttya2, console2);
                second.Unmount("scsi0", 3);
                string boot = ttya2.ToString();
                TestContext.Out.WriteLine("[lx] second boot:" + System.Environment.NewLine + boot);
                Assert.That(boot, Does.Not.Contain("rebooting"), "fsck rebooted the saved disk");
                Assert.That(boot, Does.Not.Contain("SALVAGED"), "fsck repaired the saved disk");
            }
            finally
            {
                File.Delete(disk);
                if (check != null)
                {
                    File.Delete(check);
                }
            }
        }

        // OpenBoot's "disk" alias on these machines is SCSI target 3. The SunOS 4.1.4 image is in the
        // Sun-4m's HardDisks folder (Sun4mDiskImages).
        [Explicit("Runs the real LX PROM to ok, types 'boot disk' and prints ttya; many minutes long")]
        [TestCase(100_000_000L)]
        [TestCase(400_000_000L)]
        [TestCase(1_500_000_000L)]
        [TestCase(4_000_000_000L)]
        [TestCase(10_000_000_000L)]
        public void LxProm_BootDisk_PrintsTtya(long instructionsAfterBoot)
        {
            // Another image is named with the test parameter "sunosImage".
            string imgPath = TestContext.Parameters.Get("sunosImage",
                Path.Combine(Sun4mDiskImages.Folder(), "HD0_SunOS-4-1-4.img"));
            if (!File.Exists(imgPath))
            {
                Assert.Fail($"SunOS image not present at {imgPath}");
            }
            Sun4mLxMachine machine = new Sun4mLxMachine(LoadLxProm());
            // The disk is read-only unless the test parameter "diskWritable" is 1 (an install writes to it,
            // so point sunosImage at a scratch copy first).
            bool diskWritable = TestContext.Parameters.Get("diskWritable", "0") == "1";
            Assert.That(machine.MountFile("scsi0", 3, imgPath, readOnly: !diskWritable), Is.True);
            // An optional CD image on target 6 (test parameter "cdImage"), mounted as a CD-ROM.
            string cdPath = TestContext.Parameters.Get("cdImage", "");
            if (cdPath.Length != 0)
            {
                Assert.That(machine.MountFile("scsi0", 6, cdPath, readOnly: true), Is.True, $"CD image {cdPath}");
            }
            StringBuilder ttya = AttachTtya(machine);
            IMachineConsole console = ((IConsoleHost)machine).PrimaryConsole;

            uint watchValue = Convert.ToUInt32(TestContext.Parameters.Get("watchValue", "01FEB000"), 16);
            uint[] watchRegs = new uint[32];
            StringBuilder watchLog = new StringBuilder();
            int watchHits = 0;
            bool watchSeen = false;
            // Before the command too: where the value first shows up during power-on, with the
            // instructions that led to it. Checked every 64 instructions until it is first seen.
            uint[] bootPcs = new uint[64];
            StringBuilder bootWatchLog = new StringBuilder();
            // The test parameter "okBudget" limits how long to wait for ok on ttya before the
            // console is moved there. With a fresh NVRAM the console is the GX, so ok never comes
            // on ttya and a smaller budget saves the wait.
            long okWait = long.Parse(TestContext.Parameters.Get("okBudget", "3000000000"));
            const long OkBudget = 3_000_000_000;
            long executed = 0;
            // The test parameter "dbriTrace" set to 1 prints every DBRI command and every write to
            // its parallel I/O register (REG2), with the instruction slice it came in.
            if (TestContext.Parameters.Get("dbriTrace", "0") == "1")
            {
                machine.Dbri.OnCommand += (pointer, command, operand1, operand2) =>
                    TestContext.Out.WriteLine($" [dbri] ~{executed:N0} cmd at {pointer:X8}: {command:X8} {operand1:X8} {operand2:X8}");
                machine.Dbri.OnPioWrite += value =>
                    TestContext.Out.WriteLine($" [dbri] ~{executed:N0} REG2 = {value:X2}");
            }
            // The test parameter "fdcTrace" set to 1 prints every CPU access to the 82077 floppy
            // controller's registers and every change of its INT output, with the instruction slice
            // it came in, the console length, the CPU's interrupt level and trap enable, its PC and its
            // cycle count.
            // A run of identical accesses is printed once with its count.
            if (TestContext.Parameters.Get("fdcTrace", "0") == "1")
            {
                string lastFdc = string.Empty;
                int repeatFdc = 0;
                void FdcLine(string text)
                {
                    if (text == lastFdc)
                    {
                        repeatFdc++;
                        return;
                    }
                    if (repeatFdc > 0)
                    {
                        TestContext.Out.WriteLine($" [fdc]   (the line above {repeatFdc:N0} more times)");
                    }
                    TestContext.Out.WriteLine($" [fdc] ~{executed:N0} ttya {ttya.Length} PIL {(machine.Sparc.State.PSR >> 8) & 0xF} ET {(machine.Sparc.State.PSR >> 5) & 1} PC {machine.Sparc.State.PC:X8} cycle {machine.Sparc.State.TotalCycles:N0} {text}");
                    lastFdc = text;
                    repeatFdc = 0;
                }
                machine.FloppyController.OnRegisterAccess += (offset, value, isWrite) =>
                    FdcLine($"{(isWrite ? "write" : "read ")} +{offset} {value:X2}");
                machine.FloppyController.OnInterruptChanged += asserted =>
                    FdcLine($"INT {(asserted ? "high" : "low")}, console ends \"{ttya.ToString(Math.Max(0, ttya.Length - 40), Math.Min(40, ttya.Length)).Replace("\r", "").Replace("\n", "|")}\"");
            }
            while (executed < okWait && !EndsWithOkPrompt(ttya))
            {
                if (bootWatchLog.Length == 0)
                {
                    for (int step = 0; step < (1 << 20) && bootWatchLog.Length == 0; step += 64, executed += 64)
                    {
                        for (int k = 0; k < 64; k++)
                        {
                            bootPcs[k] = machine.Sparc.State.PC;
                            machine.Run(1);
                        }
                        SnapshotRegisters(machine, watchRegs);
                        for (int r = 0; r < 32; r++)
                        {
                            if (watchRegs[r] == watchValue)
                            {
                                bootWatchLog.Append($"  +{executed + 64:N0} PC {machine.Sparc.State.PC:X8} %{"goli"[r >> 3]}{r & 7} = {watchValue:X8}; the 64 instructions before:");
                                bootWatchLog.AppendLine();
                                for (int k = 0; k < 64; k++)
                                {
                                    uint w = ReadInstruction(machine, bootPcs[k]);
                                    bootWatchLog.Append($"    {bootPcs[k]:X8} {w:X8} {InstructionFormatter.Disassemble(bootPcs[k], w)}");
                                    bootWatchLog.AppendLine();
                                }
                                for (int q = 0; q < 32; q++)
                                {
                                    bootWatchLog.Append($" {"goli"[q >> 3]}{q & 7}={watchRegs[q]:X8}");
                                    if ((q & 7) == 7)
                                    {
                                        bootWatchLog.AppendLine();
                                    }
                                }
                                break;
                            }
                        }
                    }
                    continue;
                }
                machine.Run(1 << 20);
                executed += 1 << 20;
            }
            TestContext.Out.WriteLine($"[lx] first time a register holds {watchValue:X8} during power-on:");
            TestContext.Out.Write(bootWatchLog.ToString());
            if (!EndsWithOkPrompt(ttya))
            {
                TestContext.Out.WriteLine($"[lx] no ok on ttya after {executed:N0} instructions; the console is the GX");
                MoveConsoleToTtya(machine, ttya, ref executed, OkBudget);
            }
            Assert.That(EndsWithOkPrompt(ttya), Is.True, $"the LX PROM did not reach ok; ttya after {executed:N0} instructions:" + System.Environment.NewLine + ttya);
            TestContext.Out.WriteLine($"[lx] at ok after {executed:N0} instructions");

            // The boot command, "boot disk" unless the test parameter "bootCommand" names another.
            // A run setting cannot carry a double quote, so "~" in it is typed as one (Forth
            // strings: ~ ttya~ open-dev). "|" separates lines: each line but the last is typed and
            // run until the PROM is back at ok, so setenv lines and a reset can come first.
            string[] lines = TestContext.Parameters.Get("bootCommand", "boot disk").Replace('~', '"').Split('|');
            for (int n = 0; n < lines.Length - 1; n++)
            {
                TypeLine(console, lines[n]);
                int typedAt = ttya.Length;
                long lineBudget = 0;
                try
                {
                    do
                    {
                        machine.DrainConsoleInput();
                        machine.Run(1 << 20);
                        lineBudget += 1 << 20;
                    }
                    while (lineBudget < OkBudget && !(ttya.Length > typedAt + lines[n].Length && EndsWithOkPrompt(ttya)));
                }
                catch (Exception)
                {
                    // Show what the PROM printed for this line before the model stopped it; the
                    // exception goes on to fail the test.
                    TestContext.Out.WriteLine($"[lx] \"{lines[n]}\" stopped after {lineBudget:N0} instructions; ttya since it was typed:");
                    TestContext.Out.WriteLine(ttya.ToString(typedAt, ttya.Length - typedAt));
                    throw;
                }
                TestContext.Out.WriteLine($"[lx] after \"{lines[n]}\" ({lineBudget:N0} instructions): {ttya.ToString(typedAt, ttya.Length - typedAt)}");
                Assert.That(EndsWithOkPrompt(ttya), Is.True, $"the LX PROM did not come back to ok after \"{lines[n]}\"");
            }
            TypeLine(console, lines[lines.Length - 1]);
            int okLength = ttya.Length;
            long after = 0;
            const int Slice = 1 << 16;
            uint[] samples = new uint[(int)(instructionsAfterBoot / Slice) + 1];
            uint[] ipSamples = new uint[samples.Length];
            int sampleCount = 0;
            // The miniroot asks "Enter a 1 or 2:" once it is up. The test parameter "menuAnswer"
            // (for example 2, exit to the single user shell) is typed at that prompt, once.
            string menuAnswer = TestContext.Parameters.Get("menuAnswer", string.Empty);
            bool menuAnswered = false;
            // A longer dialogue is the test parameter "dialogue": entries separated by "|", each
            // "prompt=answer". When the prompt shows up in what the console printed since the last
            // answer, the answer is typed. For the installer: "Enter a 1 or 2:=1|Enter a 1, 2, or 3:=1".
            string[] dialogue = TestContext.Parameters.Get("dialogue", string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries);
            int dialogueStep = 0;
            int dialogueFrom = 0;
            // The test parameter "afterDialogue" ends the run this many instructions after the last
            // dialogue answer was typed, so a run does not spend its whole budget once the screen
            // after the last answer is up. -1 (the default) runs the whole budget.
            long afterDialogue = long.Parse(TestContext.Parameters.Get("afterDialogue", "-1"));
            long dialogueDoneAt = -1;
            uint[] delayCallers = new uint[(int)(instructionsAfterBoot / Slice) + 1];
            // The kernel's DELAY loop, first and last PC: the default is the miniroot kernel's;
            // the test parameters "delayFrom" and "delayTo" name another kernel's (the configured
            // disk's GENERIC kernel has it at F01295DC..F01295EC).
            uint delayFrom = Convert.ToUInt32(TestContext.Parameters.Get("delayFrom", "F009F7F4"), 16);
            uint delayTo = Convert.ToUInt32(TestContext.Parameters.Get("delayTo", "F009F804"), 16);
            int delayCallerCount = 0;
            int seenLength = ttya.Length;
            const int EspStep = 64;
            StringBuilder espLog = new StringBuilder();
            ulong lastEsp = ulong.MaxValue;
            uint lastCsr = 0;
            StringBuilder deadlineLog = new StringBuilder();
            long nextDeadlineSample = 0;
            // Optional single-step window (instructions after the command), from the test
            // parameters "fineFrom" and "fineTo"; off when not given.
            long fineFrom = long.Parse(TestContext.Parameters.Get("fineFrom", "-1"));
            long fineTo = long.Parse(TestContext.Parameters.Get("fineTo", "-1"));
            StringBuilder faultLog = new StringBuilder();
            uint[] recentPcs = new uint[24];
            uint[] regsBefore = new uint[32];
            StringBuilder entryLog = new StringBuilder();
            const int HistoryLength = 512;
            uint[] historyPc = new uint[HistoryLength];
            int[] historyCwp = new int[HistoryLength];
            uint[] historyWim = new uint[HistoryLength];
            uint[] historyO0 = new uint[HistoryLength];
            uint[] historyI0 = new uint[HistoryLength];
            int historyCount = 0;
            uint lastCtx = 0;
            uint lastCtp = 0;
            int mmuChanges = 0;
            int recentCount = 0;
            SCSIFullDevice? target = machine.EspBoard.GetSCSIDevice(3);
            TestContext.Out.WriteLine($"[lx] SCSI target 3: {(target == null ? "none" : target.GetType().Name)}");
            if (target != null)
            {
                // Every command the disk receives (plain reads only after the miniroot is up), with the instruction count, so
                // a failing command (the installer's format step) can be named.
                target.OnCommand += (byte[] cdb, int size) =>
                {
                    if ((cdb[0] == 0x08 || cdb[0] == 0x28) && after < 670_000_000L)
                    {
                        return;
                    }
                    StringBuilder cdbText = new StringBuilder();
                    for (int q = 0; q < size; q++)
                    {
                        cdbText.Append(cdb[q].ToString("X2")).Append(' ');
                    }
                    TestContext.Out.WriteLine($"[lx] sd0 command at ~{after:N0}: {cdbText}");
                };
            }
            SCSIFullDevice? cdTarget = machine.EspBoard.GetSCSIDevice(6);
            int cdCommandsLogged = 0;
            if (cdTarget != null)
            {
                // The CD-ROM's commands once the installer runs (first 300 only, the extraction reads thousands).
                cdTarget.OnCommand += (byte[] cdb, int size) =>
                {
                    if (after < 670_000_000L || cdCommandsLogged >= 300)
                    {
                        return;
                    }
                    cdCommandsLogged++;
                    StringBuilder cdText = new StringBuilder();
                    for (int q = 0; q < size; q++)
                    {
                        cdText.Append(cdb[q].ToString("X2")).Append(' ');
                    }
                    TestContext.Out.WriteLine($"[lx] cd command at ~{after:N0}: {cdText}");
                };
            }
            // Every access the slow-path mapper of the physical space sees, so the ESP and DMA2
            // register traffic is read in order rather than inferred from state.
            SystemBus.MemoryMapper physical = ((SystemBus.SystemBus)machine.Bus).GetSpaceMapper(0);
            DeviceAccessRecorder recorder = new DeviceAccessRecorder(machine);
            physical.DebuggingEnabled = true;
            physical.MemoryAccessed += recorder.OnAccess;
            try
            {
                while (after < instructionsAfterBoot && machine.Sparc.State.HaltedFlag == 0
                    && (dialogueDoneAt < 0 || afterDialogue < 0 || after - dialogueDoneAt < afterDialogue))
                {
                    machine.DrainConsoleInput();
                    // Run the slice in small steps and log every change of the ESP's visible
                    // state, so the command the driver waits on can be read off.
                    for (int step = 0; step < Slice; step += EspStep)
                    {
                        recorder.Now = after + step;
                        if (after + step >= fineFrom && after + step < fineTo && faultLog.Length == 0)
                        {
                            // One instruction at a time, to catch the first data fault with the
                            // PCs that led to it, before the PROM's handler reads (and clears) SFSR.
                            for (int k = 0; k < EspStep; k++)
                            {
                                recentPcs[recentCount++ % recentPcs.Length] = machine.Sparc.State.PC;
                                SnapshotRegisters(machine, regsBefore);
                                // A longer history for the entry: PC, window, WIM and %o0 / %i0.
                                int h = historyCount++ % HistoryLength;
                                historyPc[h] = machine.Sparc.State.PC;
                                historyCwp[h] = machine.Sparc.State.CWP;
                                historyWim[h] = machine.Sparc.State.WIM;
                                historyO0[h] = regsBefore[8];
                                historyI0[h] = regsBefore[24];
                                machine.Run(1);
                                // The first instruction below the PROM's address range is the entry
                                // into the program loaded from disk: log what the PROM handed it.
                                if (entryLog.Length == 0 && machine.Sparc.State.PC < 0xF000_0000u)
                                {
                                    entryLog.Append($"  +{after + step + k:N0} entry PC {machine.Sparc.State.PC:X8} from {recentPcs[(recentCount - 1) % recentPcs.Length]:X8}");
                                    entryLog.AppendLine();
                                    SnapshotRegisters(machine, regsBefore);
                                    for (int r = 0; r < 32; r++)
                                    {
                                        entryLog.Append($" {"goli"[r >> 3]}{r & 7}={regsBefore[r]:X8}");
                                        if ((r & 7) == 7)
                                        {
                                            entryLog.AppendLine();
                                        }
                                    }
                                    // The PROM hands its vector table in %o0: how the MMU maps it now.
                                    AppendMmuWalk(machine, regsBefore[8], entryLog);
                                    AppendLevel1Table(machine, entryLog);
                                    entryLog.AppendLine($"  the PROM's last {HistoryLength} instructions before the entry, oldest first (CWP, WIM, %o0 and %i0 before each):");
                                    for (int r = 0; r < HistoryLength; r++)
                                    {
                                        int hi = (historyCount + r) % HistoryLength;
                                        uint pc = historyPc[hi];
                                        uint w = ReadInstruction(machine, pc);
                                        entryLog.Append($"    cwp {historyCwp[hi]} wim {historyWim[hi]:X2} o0 {historyO0[hi]:X8} i0 {historyI0[hi]:X8}  {pc:X8} {w:X8} {InstructionFormatter.Disassemble(pc, w)}");
                                        entryLog.AppendLine();
                                    }
                                    lastCtx = machine.Mmu.ContextNumber;
                                    lastCtp = machine.Mmu.ContextTablePointer;
                                }
                                // After the entry, every change of context or context table, so the
                                // moment a mapping disappears can be read off.
                                if (entryLog.Length != 0 && mmuChanges < 40
                                    && (machine.Mmu.ContextNumber != lastCtx || machine.Mmu.ContextTablePointer != lastCtp))
                                {
                                    uint pcWas = recentPcs[(recentCount - 1) % recentPcs.Length];
                                    entryLog.Append($"  +{after + step + k:N0} at {pcWas:X8}: context {lastCtx} -> {machine.Mmu.ContextNumber}, table pointer {lastCtp:X8} -> {machine.Mmu.ContextTablePointer:X8}");
                                    entryLog.AppendLine();
                                    lastCtx = machine.Mmu.ContextNumber;
                                    lastCtp = machine.Mmu.ContextTablePointer;
                                    mmuChanges++;
                                }
                                // Taking a trap puts the PC at TBR, whose tt field names it:
                                // 0x09 data access exception, 0x29 data access error, 0x2B data store error.
                                uint tbr = machine.Sparc.State.TBR;
                                uint tt = (tbr >> 4) & 0xFF;
                                bool dataTrap = machine.Sparc.State.PC == tbr && (tt == 0x09 || tt == 0x29 || tt == 0x2B);
                                if (dataTrap && faultLog.Length == 0)
                                {
                                    faultLog.Append($"  +{after + step + k:N0} trap 0x{tt:X2} SFSR {machine.Mmu.FaultStatus:X8} SFAR {machine.Mmu.FaultAddress:X8} now at PC {machine.Sparc.State.PC:X8}");
                                    faultLog.AppendLine();
                                    for (int r = 0; r < recentPcs.Length; r++)
                                    {
                                        uint pc = recentPcs[(recentCount + r) % recentPcs.Length];
                                        uint w = ReadInstruction(machine, pc);
                                        faultLog.Append($"    {pc:X8} {w:X8} {InstructionFormatter.Disassemble(pc, w)}");
                                        faultLog.AppendLine();
                                    }
                                    // The registers the faulting instruction saw (%g, %o, %l, %i).
                                    for (int r = 0; r < 32; r++)
                                    {
                                        faultLog.Append($" {"goli"[r >> 3]}{r & 7}={regsBefore[r]:X8}");
                                        if ((r & 7) == 7)
                                        {
                                            faultLog.AppendLine();
                                        }
                                    }
                                    AppendMmuWalk(machine, machine.Mmu.FaultAddress, faultLog);
                                    // Extra code ranges to print, from the test parameter "dumpRanges"
                                    // as hex "from-to,from-to".
                                    string[] ranges = TestContext.Parameters.Get("dumpRanges", "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                                    for (int q = 0; q < ranges.Length; q++)
                                    {
                                        string[] ends = ranges[q].Split('-');
                                        uint from = Convert.ToUInt32(ends[0], 16);
                                        uint to = Convert.ToUInt32(ends[1], 16);
                                        faultLog.AppendLine($"  code {from:X8}-{to:X8}:");
                                        for (uint at = from; at < to; at += 4)
                                        {
                                            uint w = ReadInstruction(machine, at);
                                            faultLog.Append($"    {at:X8} {w:X8} {InstructionFormatter.Disassemble(at, w)}");
                                            faultLog.AppendLine();
                                        }
                                    }
                                    uint faultPc = recentPcs[(recentCount - 1) % recentPcs.Length];
                                    faultLog.AppendLine("  code around the faulting instruction:");
                                    for (uint at = faultPc - 0x60; at <= faultPc + 0x20; at += 4)
                                    {
                                        uint w = ReadInstruction(machine, at);
                                        faultLog.Append($"    {at:X8} {w:X8} {InstructionFormatter.Disassemble(at, w)}");
                                        faultLog.AppendLine();
                                    }
                                    // The Forth state at the fault: the trap leaves the globals alone,
                                    // so %g5 (IP), %g6 (return stack) and %g7 (data stack) are still
                                    // the faulting word's. Which words called it, and what is on the
                                    // data stack under the bad address.
                                    SPARCRegisters fr = machine.Sparc.Registers;
                                    faultLog.AppendLine($"  Forth IP {fr.G5:X8} in {ForthNameBefore(machine, fr.G5)}");
                                    faultLog.AppendLine("  Forth return stack, innermost first:");
                                    for (uint q = 0; q < 12; q++)
                                    {
                                        uint saved = ReadVirtual32(machine, fr.G6 + 4 * q);
                                        faultLog.AppendLine($"    [{q}] {saved:X8} {ForthNameBefore(machine, saved)}");
                                    }
                                    faultLog.Append("  Forth data stack under the top:");
                                    for (uint q = 0; q < 8; q++)
                                    {
                                        faultLog.Append($" {ReadVirtual32(machine, fr.G7 + 4 * q):X8}");
                                    }
                                    faultLog.AppendLine();
                                }
                            }
                        }
                        else
                        {
                            machine.Run(EspStep);
                        }
                        TraceEspChange(machine, after + step + EspStep, espLog, ref lastEsp, ref lastCsr);
                        // Where the value the PROM later hands over in %o0 first shows up in a
                        // register, checked every step block, so the code that makes it can be found.
                        if (watchHits < 8)
                        {
                            SnapshotRegisters(machine, watchRegs);
                            int found = -1;
                            for (int r = 0; r < 32 && found < 0; r++)
                            {
                                if (watchRegs[r] == watchValue)
                                {
                                    found = r;
                                }
                            }
                            if (found >= 0 && !watchSeen)
                            {
                                watchLog.Append($"  +{after + step + EspStep:N0} PC {machine.Sparc.State.PC:X8} %{"goli"[found >> 3]}{found & 7} = {watchValue:X8}");
                                watchLog.AppendLine();
                                watchHits++;
                            }
                            watchSeen = found >= 0;
                        }
                        // The deadline wait at FFD400D8 compares get-msecs with the deadline:
                        // at FFD400E8 the deadline is on top of the stack and get-msecs under it.
                        if (machine.Sparc.Registers.G5 == 0xFFD400E8 && after + step >= nextDeadlineSample)
                        {
                            uint msecs = ReadVirtual32(machine, machine.Sparc.Registers.G7);
                            deadlineLog.Append($"  +{after + step,12:N0} get-msecs {msecs} deadline {machine.Sparc.Registers.G4}");
                            deadlineLog.AppendLine();
                            nextDeadlineSample = after + step + 2_000_000;
                        }
                    }
                    after += Slice;
                    if (dialogueStep < dialogue.Length)
                    {
                        int eq = dialogue[dialogueStep].LastIndexOf('=');
                        string prompt = dialogue[dialogueStep].Substring(0, eq);
                        string answer = dialogue[dialogueStep].Substring(eq + 1);
                        int at = ttya.ToString().IndexOf(prompt, dialogueFrom, StringComparison.Ordinal);
                        if (at >= 0)
                        {
                            dialogueFrom = at + prompt.Length;
                            dialogueStep++;
                            TestContext.Out.WriteLine($"[lx] +{after:N0}: dialogue step {dialogueStep}: after '{prompt}' typing '{answer}'");
                            if (dialogueStep == dialogue.Length)
                            {
                                dialogueDoneAt = after;
                            }
                            // An answer ending in '~' is typed as raw keys, with no Return after it (for curses menus).
                            if (answer.EndsWith('~'))
                            {
                                TypeKeys(console, answer.Substring(0, answer.Length - 1));
                            }
                            else
                            {
                                TypeLine(console, answer);
                            }
                        }
                    }
                    if (menuAnswer.Length > 0 && !menuAnswered && ttya.ToString().Contains("Enter a 1 or 2:"))
                    {
                        menuAnswered = true;
                        TestContext.Out.WriteLine($"[lx] +{after:N0}: the miniroot menu is up; typing '{menuAnswer}'");
                        TypeLine(console, menuAnswer);
                    }
                    ipSamples[sampleCount] = machine.Sparc.Registers.G5;
                    if (machine.Sparc.State.PC >= delayFrom && machine.Sparc.State.PC <= delayTo)
                    {
                        // The kernel's DELAY loop is a leaf routine: its caller is in %o7.
                        delayCallers[delayCallerCount++] = machine.Sparc.Registers.O7;
                    }
                    samples[sampleCount++] = machine.Sparc.State.PC;
                    if (ttya.Length != seenLength)
                    {
                        // When each piece of output arrived, so a stall can be dated.
                        TestContext.Out.WriteLine($"[lx] +{after:N0}: ttya now {ttya.Length - okLength} chars");
                        seenLength = ttya.Length;
                    }
                }
            }
            finally
            {
                TestContext.Out.WriteLine($"[lx] {after:N0} instructions after the command, PC 0x{machine.Sparc.State.PC:X8}, halted {machine.Sparc.State.HaltedFlag}");
                // The code around the stop, through the MMU, and the registers it was working with.
                uint stopPc = machine.Sparc.State.PC;
                TestContext.Out.WriteLine("[lx] code around the stop:");
                for (uint pc = stopPc - 0x100; pc != stopPc + 0x40; pc += 4)
                {
                    uint word = ReadInstruction(machine, pc);
                    TestContext.Out.WriteLine($"  {(pc == stopPc ? '>' : ' ')} {pc:X8} {word:X8} {InstructionFormatter.Disassemble(pc, word)}");
                }
                // The caller (%i7 is the address of its call), for what it does with the result.
                uint callerPc = machine.Sparc.Registers.I7;
                TestContext.Out.WriteLine($"[lx] code around the caller at {callerPc:X8}:");
                for (uint pc = callerPc - 0x400; pc != callerPc + 0x100; pc += 4)
                {
                    uint word = ReadInstruction(machine, pc);
                    TestContext.Out.WriteLine($"  {(pc == callerPc ? '>' : ' ')} {pc:X8} {word:X8} {InstructionFormatter.Disassemble(pc, word)}");
                }
                SPARCRegisters stopRegs = machine.Sparc.Registers;
                TestContext.Out.WriteLine($"[lx] o0..o7 {stopRegs.O0:X8} {stopRegs.O1:X8} {stopRegs.O2:X8} {stopRegs.O3:X8} {stopRegs.O4:X8} {stopRegs.O5:X8} {stopRegs.O6:X8} {stopRegs.O7:X8}");
                TestContext.Out.WriteLine($"[lx] l0..l7 {stopRegs.L0:X8} {stopRegs.L1:X8} {stopRegs.L2:X8} {stopRegs.L3:X8} {stopRegs.L4:X8} {stopRegs.L5:X8} {stopRegs.L6:X8} {stopRegs.L7:X8}");
                TestContext.Out.WriteLine($"[lx] i0..i7 {stopRegs.I0:X8} {stopRegs.I1:X8} {stopRegs.I2:X8} {stopRegs.I3:X8} {stopRegs.I4:X8} {stopRegs.I5:X8} {stopRegs.I6:X8} {stopRegs.I7:X8}");
                TestContext.Out.WriteLine($"[lx] ttya after ok ({ttya.Length - okLength} chars): {ttya.ToString(okLength, ttya.Length - okLength)}");
                // Why the CPU stopped: its state and the MMU's view of the stack the stop was reading.
                TestContext.Out.WriteLine($"[lx] PSR {machine.Sparc.State.PSR:X8} WIM {machine.Sparc.State.WIM:X8} TBR {machine.Sparc.State.TBR:X8} CWP {machine.Sparc.State.CWP} NPC {machine.Sparc.State.NPC:X8} Y {machine.Sparc.State.Y:X8}");
                TestContext.Out.WriteLine($"[lx] MMU context {machine.Mmu.ContextNumber} ctp {machine.Mmu.ContextTablePointer:X8} fault status {machine.Mmu.FaultStatus:X8} fault address {machine.Mmu.FaultAddress:X8}");
                uint spVa = stopRegs.O6;
                for (uint probeType = 0; probeType < 4; probeType++)
                {
                    TestContext.Out.WriteLine($"[lx] MMU probe type {probeType} of {spVa:X8}: {machine.Mmu.Probe((spVa & 0xFFFFF000u) | (probeType << 8)):X8}");
                }
                TestContext.Out.WriteLine("[lx] ESP state changes (instructions after the command):");
                TestContext.Out.Write(espLog.ToString());
                physical.MemoryAccessed -= recorder.OnAccess;
                physical.DebuggingEnabled = false;
                recorder.Print();
                TestContext.Out.WriteLine($"[lx] first data fault in the single-step window {fineFrom:N0}-{fineTo:N0} (the PCs before it, oldest first):");
                TestContext.Out.Write(faultLog.ToString());
                TestContext.Out.WriteLine($"[lx] first times a register holds {watchValue:X8} (checked every {EspStep} instructions):");
                TestContext.Out.Write(watchLog.ToString());
                TestContext.Out.WriteLine("[lx] entry into the loaded program:");
                TestContext.Out.Write(entryLog.ToString());
                TestContext.Out.WriteLine("[lx] deadline wait samples:");
                TestContext.Out.Write(deadlineLog.ToString());
                PrintBusiestPcs(machine, samples, sampleCount);
                TestContext.Out.WriteLine($"[lx] ESP DMA: {machine.EspBoard.DmaBytesToDevice:N0} bytes to the device, {machine.EspBoard.DmaBytesToMemory:N0} to memory, {machine.EspBoard.DmaMemoryErrors:N0} memory errors");
                TestContext.Out.WriteLine($"[lx] DELAY loop count word at F0103C9C: {ReadInstruction(machine, 0xF0103C9Cu):X8}");
                uint[] dumpFrom = { 0xF007BC00u, 0xF007C1C0u, 0xF009F7E8u };
                uint[] dumpTo = { 0xF007BCD0u, 0xF007C240u, 0xF009F810u };
                for (int r = 0; r < dumpFrom.Length; r++)
                {
                    TestContext.Out.WriteLine($"[lx] code {dumpFrom[r]:X8}..{dumpTo[r]:X8}:");
                    for (uint at = dumpFrom[r]; at <= dumpTo[r]; at += 4)
                    {
                        uint w = ReadInstruction(machine, at);
                        TestContext.Out.WriteLine($"      {at:X8} {w:X8} {InstructionFormatter.Disassemble(at, w)}");
                    }
                }
                // The "dumpRanges" test parameter's code ranges, also at the end of a run without a fault.
                string[] endRanges = TestContext.Parameters.Get("dumpRanges", "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                for (int q = 0; q < endRanges.Length; q++)
                {
                    string[] ends = endRanges[q].Split('-');
                    uint from = Convert.ToUInt32(ends[0], 16);
                    uint to = Convert.ToUInt32(ends[1], 16);
                    TestContext.Out.WriteLine($"[lx] code {from:X8}..{to:X8}:");
                    for (uint at = from; at <= to; at += 4)
                    {
                        uint w = ReadInstruction(machine, at);
                        TestContext.Out.WriteLine($"      {at:X8} {w:X8} {InstructionFormatter.Disassemble(at, w)}");
                    }
                }
                Array.Sort(delayCallers, 0, delayCallerCount);
                TestContext.Out.WriteLine($"[lx] callers of the kernel DELAY loop ({delayCallerCount} samples), by return address:");
                for (int d = 0; d < delayCallerCount;)
                {
                    int e = d;
                    while (e < delayCallerCount && delayCallers[e] == delayCallers[d])
                    {
                        e++;
                    }
                    TestContext.Out.WriteLine($"  {delayCallers[d]:X8} x{e - d}");
                    // The code leading up to the call, so the polling routine can be named.
                    for (uint at = delayCallers[d] - 0x60u; at <= delayCallers[d] + 0x08u; at += 4)
                    {
                        uint w = ReadInstruction(machine, at);
                        TestContext.Out.WriteLine($"      {at:X8} {w:X8} {InstructionFormatter.Disassemble(at, w)}");
                    }
                    d = e;
                }
                PrintForthTokens(machine);
                uint rp = machine.Sparc.Registers.G6;
                TestContext.Out.WriteLine("[lx] Forth return stack, innermost first:");
                for (uint k = 0; k < 16; k++)
                {
                    uint saved = ReadVirtual32(machine, rp + 4 * k);
                    TestContext.Out.WriteLine($"  [{k}] {saved:X8} {ForthNameBefore(machine, saved)}");
                }
                PrintForthRange(machine, machine.Sparc.Registers.G5 - 0x60, machine.Sparc.Registers.G5 + 0x20);
                for (uint k = 0; k < 5; k++)
                {
                    uint saved = ReadVirtual32(machine, rp + 4 * k);
                    PrintForthRange(machine, saved - 0x60, saved + 0x10);
                }
                TestContext.Out.WriteLine("[lx] busiest Forth IPs in the last half:");
                int half = sampleCount / 2;
                uint[] ips = new uint[sampleCount - half];
                Array.Copy(ipSamples, half, ips, 0, ips.Length);
                Array.Sort(ips);
                int i = 0;
                while (i < ips.Length)
                {
                    int j = i;
                    while (j < ips.Length && ips[j] == ips[i])
                    {
                        j++;
                    }
                    if (j - i >= ips.Length / 50)
                    {
                        TestContext.Out.WriteLine($"  {ips[i]:X8} x{j - i} {ForthNameBefore(machine, ips[i])}");
                    }
                    i = j;
                }
            }
        }

        // The PCs seen most often at the end of a slice, each with the code around it.
        private static void PrintBusiestPcs(Sun4mLxMachine machine, uint[] samples, int count)
        {
            // Only the last half: the stall, not the work before it.
            int first = count / 2;
            uint[] tail = new uint[count - first];
            Array.Copy(samples, first, tail, 0, tail.Length);
            Array.Sort(tail);
            uint[] pcs = new uint[16];
            int[] hits = new int[16];
            int i = 0;
            while (i < tail.Length)
            {
                int j = i;
                while (j < tail.Length && tail[j] == tail[i])
                {
                    j++;
                }
                int run = j - i;
                for (int k = 0; k < pcs.Length; k++)
                {
                    if (run > hits[k])
                    {
                        for (int m = pcs.Length - 1; m > k; m--)
                        {
                            pcs[m] = pcs[m - 1];
                            hits[m] = hits[m - 1];
                        }
                        pcs[k] = tail[i];
                        hits[k] = run;
                        break;
                    }
                }
                i = j;
            }
            TestContext.Out.WriteLine($"[lx] busiest PCs in the last {tail.Length} samples:");
            for (int k = 0; k < pcs.Length && hits[k] > 0; k++)
            {
                TestContext.Out.WriteLine($"  {pcs[k]:X8} x{hits[k]}");
            }
            for (int k = 0; k < 3 && hits[k] > 0; k++)
            {
                TestContext.Out.WriteLine($"[lx] code around {pcs[k]:X8}:");
                for (uint at = pcs[k] - 0x30; at <= pcs[k] + 0x30; at += 4)
                {
                    uint w = ReadInstruction(machine, at);
                    TestContext.Out.WriteLine($"  {at:X8} {w:X8} {InstructionFormatter.Disassemble(at, w)}");
                }
            }
        }

        // ── Helpers ──────────────────────────────────────────────────────

        // Copies the 32 registers of the current window: %g0-7, %o0-7, %l0-7, %i0-7.
        // Walks the MMU tables for one virtual address the way the TMS390S10 guide's Figure 4.4
        // does (context table, then levels 1 to 3) and logs each raw entry, so an invalid entry
        // is named by its level and physical address. Reads physical memory only; no TLB or fault
        // register is touched.
        private static void AppendMmuWalk(Sun4mLxMachine machine, uint va, StringBuilder log)
        {
            MicroSparcMmu mmu = machine.Mmu;
            log.Append($"  MMU walk for VA {va:X8}: control {mmu.ProcessorControl:X8}, context {mmu.ContextNumber}, table pointer {mmu.ContextTablePointer:X8}");
            log.AppendLine();
            if (mmu.PhysicalReadUInt32 == null)
            {
                log.AppendLine("    no physical read hook");
                return;
            }
            uint entryAddress = ((mmu.ContextTablePointer & 0x007F_FFF0u) << 4) | (mmu.ContextNumber << 2);
            for (int level = 0; level <= 3; level++)
            {
                uint entry = mmu.PhysicalReadUInt32(entryAddress);
                uint type = entry & 3;
                string kind = type switch { 0 => "invalid", 1 => "PTP", 2 => "PTE", _ => "reserved" };
                log.Append($"    level {level} entry at PA {entryAddress:X8} = {entry:X8} ({kind})");
                log.AppendLine();
                if (type != 1 || level == 3)
                {
                    return;
                }
                uint index = level switch
                {
                    0 => (va >> 24) & 0xFFu,
                    1 => (va >> 18) & 0x3Fu,
                    _ => (va >> 12) & 0x3Fu,
                };
                entryAddress = ((entry & 0xFFFF_FFFCu) << 4) + (index << 2);
            }
        }

        // Lists every valid entry of the current context's level-1 table: which 16 MB regions
        // of the virtual space the PROM has mapped.
        private static void AppendLevel1Table(Sun4mLxMachine machine, StringBuilder log)
        {
            MicroSparcMmu mmu = machine.Mmu;
            if (mmu.PhysicalReadUInt32 == null)
            {
                return;
            }
            uint contextEntry = mmu.PhysicalReadUInt32(((mmu.ContextTablePointer & 0x007F_FFF0u) << 4) | (mmu.ContextNumber << 2));
            if ((contextEntry & 3) != 1)
            {
                log.AppendLine("  level-1 table: the context entry is not a PTP");
                return;
            }
            uint table = (contextEntry & 0xFFFF_FFFCu) << 4;
            log.AppendLine($"  level-1 table at PA {table:X8}, valid entries (region = VA bits 31:24):");
            for (uint i = 0; i < 256; i++)
            {
                uint e = mmu.PhysicalReadUInt32(table + (i << 2));
                if ((e & 3) != 0)
                {
                    log.Append($"    region {i:X2} ({i << 24:X8}) = {e:X8} {((e & 3) == 1 ? "PTP" : "PTE")}");
                    log.AppendLine();
                }
            }
        }

        private static void SnapshotRegisters(Sun4mLxMachine machine, uint[] into)
        {
            SPARCRegisters r = machine.Sparc.Registers;
            into[0] = r.G0; into[1] = r.G1; into[2] = r.G2; into[3] = r.G3;
            into[4] = r.G4; into[5] = r.G5; into[6] = r.G6; into[7] = r.G7;
            into[8] = r.O0; into[9] = r.O1; into[10] = r.O2; into[11] = r.O3;
            into[12] = r.O4; into[13] = r.O5; into[14] = r.O6; into[15] = r.O7;
            into[16] = r.L0; into[17] = r.L1; into[18] = r.L2; into[19] = r.L3;
            into[20] = r.L4; into[21] = r.L5; into[22] = r.L6; into[23] = r.L7;
            into[24] = r.I0; into[25] = r.I1; into[26] = r.I2; into[27] = r.I3;
            into[28] = r.I4; into[29] = r.I5; into[30] = r.I6; into[31] = r.I7;
        }

        private static byte[] MakeProm(params uint[] words)
        {
            byte[] prom = new byte[0x1000];
            for (int i = 0; i < words.Length; i++)
            {
                prom[4 * i] = (byte)(words[i] >> 24);
                prom[4 * i + 1] = (byte)(words[i] >> 16);
                prom[4 * i + 2] = (byte)(words[i] >> 8);
                prom[4 * i + 3] = (byte)words[i];
            }
            return prom;
        }

        // An LX with the MMU on (EN 1, BM 0) and an lda [%l0] 0x20, %l1 at VA 0x00400000, mapped
        // to PA 0x00300000 by a level-3 PTE with C set and ACC 3. Context table at PA 0x1000.
        private static Sun4mLxMachine MachineRunningFromDram(uint registerAddress)
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(0x0100_0000u));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            const uint Va = 0x0040_0000u;
            bus.WritePhysical32(0x1000u, 0, (0x1400u >> 4) | 1u);
            bus.WritePhysical32(0x1400u + ((Va >> 24) & 0xFFu) * 4u, 0, (0x1800u >> 4) | 1u);
            bus.WritePhysical32(0x1800u + ((Va >> 18) & 0x3Fu) * 4u, 0, (0x2000u >> 4) | 1u);
            bus.WritePhysical32(0x2000u + ((Va >> 12) & 0x3Fu) * 4u, 0, (0x0300u << 8) | (1u << 7) | (3u << 2) | 2u);
            bus.WritePhysical32(0x0030_0000u, 0, Alternate(0x10, L1, L0, AsiBypass));
            for (uint i = 4; i < 0x20; i += 4)
            {
                bus.WritePhysical32(0x0030_0000u + i, 0, 0x0100_0000u);   // nop
            }
            machine.Mmu.WriteRegister(0x100u, 0x1000u >> 4);              // CTPR
            machine.Mmu.WriteRegister(0x000u, 1u);                        // EN; BM cleared
            machine.Sparc.State.PC = Va;
            machine.Sparc.State.NPC = Va + 4;
            machine.Sparc.Registers.L0 = registerAddress;
            return machine;
        }

        // An LX with the MMU on (EN 1, BM 0) running code from the PROM: VA 0x00400000 maps to PA
        // 0x70000000 (C clear), and a data page VA 0x00500000 to PA 0x00340000 (C set). %l0 holds
        // the register address, %l2 the data address VA 0x00500010, %l3 a value to store.
        private static Sun4mLxMachine MachineRunningFromProm(uint registerAddress, params uint[] code)
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(code));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            const uint CodeVa = 0x0040_0000u;
            const uint DataVa = 0x0050_0000u;
            bus.WritePhysical32(0x1000u, 0, (0x1400u >> 4) | 1u);
            bus.WritePhysical32(0x1400u, 0, (0x1800u >> 4) | 1u);
            bus.WritePhysical32(0x1800u + ((CodeVa >> 18) & 0x3Fu) * 4u, 0, (0x2000u >> 4) | 1u);
            bus.WritePhysical32(0x1800u + ((DataVa >> 18) & 0x3Fu) * 4u, 0, (0x2400u >> 4) | 1u);
            MapPage(bus, 0x2000u, CodeVa, 0x7000_0000u, cacheable: false);
            MapPage(bus, 0x2400u, DataVa, 0x0034_0000u, cacheable: true);
            machine.Mmu.WriteRegister(0x100u, 0x1000u >> 4);              // CTPR
            machine.Mmu.WriteRegister(0x000u, 1u);                        // EN; BM cleared
            // Load both pages into the TLB first, in different entries, with the replacement
            // counter held (TRCR TCD, 4.0.5.6). A table walk would otherwise come inside the
            // stretch under test, and the model cannot place walks (the TRC does not advance
            // during a walk, MicroSparcMmu "Not modelled").
            machine.Mmu.WriteRegister(0x1000u, 0x20u | 1u);
            machine.Mmu.Translate(CodeVa, AccessKind.InstructionFetch, AsiSupervisorInstruction, out _, out _, out _);
            machine.Mmu.WriteRegister(0x1000u, 0x20u | 2u);
            machine.Mmu.Translate(DataVa, AccessKind.Read, AsiSupervisorData, out _, out _, out _);
            machine.Sparc.State.PC = CodeVa;
            machine.Sparc.State.NPC = CodeVa + 4;
            machine.Sparc.Registers.L0 = registerAddress;
            machine.Sparc.Registers.L2 = DataVa + 0x10u;
            machine.Sparc.Registers.L3 = 0x1234_5678u;
            return machine;
        }

        // A level-3 PTE with ACC 3 (supervisor read/write/execute) in the given level-3 table.
        private static void MapPage(SystemBus.SystemBus bus, uint level3Table, uint va, uint pa, bool cacheable)
        {
            uint pte = ((pa >> 12) << 8) | (cacheable ? 1u << 7 : 0u) | (3u << 2) | 2u;
            bus.WritePhysical32(level3Table + ((va >> 12) & 0x3Fu) * 4u, 0, pte);
        }

        // The machine hands the CPU's accesses to main memory straight to the memory system while
        // nobody listens on the bus, and over the bus while a streamer does. Both must leave the
        // same registers, clocks and memory, and the listener must see the accesses to memory.
        [Test]
        public void MemoryAccesses_AreTheSameWithAndWithoutAListenerOnTheBus()
        {
            uint[] code =
            {
                Sethi(L0, 0x0000_4000u),
                Sethi(L1, 0x89AB_CC00u),
                OrImmediate(L2, 0x123),
                Load(0x04, L1, L0, 0x10),     // st
                Load(0x06, L2, L0, 0x16),     // sth
                Load(0x05, L2, L0, 0x19),     // stb
                Load(0x04, L1, L0, 0x18),     // st
                Load(0x05, L2, L0, 0x1B),     // stb
                Load(0x00, L3, L0, 0x10),     // ld
                Load(0x02, L4, L0, 0x18),     // lduh
                Load(0x01, L5, L0, 0x1B),     // ldub
                Load(0x00, L6, L0, 0x18),     // ld
                0x0100_0000u,
            };
            Sun4mLxMachine straight = new Sun4mLxMachine(MakeProm(code));
            Sun4mLxMachine heard = new Sun4mLxMachine(MakeProm(code));
            CountingStreamer listener = new CountingStreamer();
            ((SystemBus.SystemBus)heard.Bus).MemoryStreamer = listener;

            StepTimes(straight, code.Length);
            StepTimes(heard, code.Length);

            Assert.That(listener.MemoryWrites, Is.EqualTo(5), "stores heard");
            Assert.That(listener.MemoryReads, Is.EqualTo(4), "loads heard");
            Assert.That(straight.Sparc.Registers.L6, Is.EqualTo(0x89AB_CC23u), "the last word loaded");
            uint[] a = new uint[32];
            uint[] b = new uint[32];
            SnapshotRegisters(straight, a);
            SnapshotRegisters(heard, b);
            Assert.That(b, Is.EqualTo(a), "registers");
            Assert.That(heard.DeviceScheduler!.CurrentTick, Is.EqualTo(straight.DeviceScheduler!.CurrentTick), "clocks");
            for (uint pa = 0x4010u; pa < 0x4020u; pa++)
            {
                Assert.That(heard.Bus.ReadMemory(pa), Is.EqualTo(straight.Bus.ReadMemory(pa)), $"memory at 0x{pa:X}");
            }
        }

        // A load or store of format 3 with an immediate offset.
        private static uint Load(int op3, int rd, int rs1, int offset)
            => (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | (uint)offset;

        // Counts the accesses below 256 MB, which is main memory (TMS390S10 guide 7.0.2.1).
        private sealed class CountingStreamer : IMemoryStreamer
        {
            public int MemoryReads;
            public int MemoryWrites;

            public bool IsEnabled => true;

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
                => RecordMemoryAccess(address, value, accessType, 0);

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
            {
                if (address >= 0x1000_0000u)
                {
                    return;
                }
                if (accessType == MemoryAccessType.Write)
                {
                    MemoryWrites++;
                }
                else
                {
                    MemoryReads++;
                }
            }
        }

        private static void StepTimes(Sun4mLxMachine machine, int count)
        {
            for (int i = 0; i < count; i++)
            {
                machine.Step();
            }
        }

        // SPARC V8 Appendix B formats 2 and 3.
        private static uint Sethi(int rd, uint value) => ((uint)rd << 25) | (4u << 22) | (value >> 10);

        private static uint OrImmediate(int rd, int value) => (2u << 30) | ((uint)rd << 25) | (2u << 19) | (1u << 13) | (uint)value;

        private static uint Alternate(int op3, int rd, int rs1, int asi)
            => (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | ((uint)asi << 5);

        private static byte[] LoadLxProm()
        {
            string promPath = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Sun4m", "ROMs", "lx.bin");
            if (!File.Exists(promPath))
            {
                Assert.Fail($"LX PROM not at {promPath}.");
            }
            return File.ReadAllBytes(promPath);
        }

        private static StringBuilder AttachTtya(Sun4mLxMachine machine)
        {
            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b =>
            {
                if ((b >= 0x20 && b < 0x7F) || b == (byte)'\n' || b == (byte)'\r')
                {
                    ttya.Append((char)b);
                }
            };
            return ttya;
        }

        private static uint ReadInstruction(Sun4mLxMachine machine, uint pc)
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            if (!machine.Mmu.TestAddress(pc, AccessKind.InstructionFetch, AsiSupervisorInstruction, out uint pa, out _, out _)
                || !bus.IsAddressMapped(pa, 0))
            {
                return 0xDEADBEEFu;   // not readable without side effects
            }
            return bus.ReadPhysical32(pa, 0);
        }

        // Supervisor data reads through the MMU, for the Forth dump; 0xFF where nothing is mapped.
        private static uint ReadVirtual8(Sun4mLxMachine machine, uint va)
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            if (!machine.Mmu.TestAddress(va, AccessKind.Read, AsiSupervisorData, out uint pa, out _, out _)
                || !bus.IsAddressMapped(pa, 0))
            {
                return 0xFFu;
            }
            return bus.ReadPhysical(pa, 0);
        }

        private static uint ReadVirtual16(Sun4mLxMachine machine, uint va)
            => (ReadVirtual8(machine, va) << 8) | ReadVirtual8(machine, va + 1);

        private static bool EndsWithOkPrompt(StringBuilder text)
        {
            int n = text.Length;
            while (n > 0 && text[n - 1] == ' ')
            {
                n--;
            }
            return n >= 2 && text[n - 2] == 'o' && text[n - 1] == 'k';
        }

        // With the keyboard and the on-board GX fitted, the PROM's console is the screen (a
        // fresh NVRAM gives input-device keyboard, output-device screen). Runs until the GX frame
        // stops changing, keeps it as the power-on screenshot, then types on the Sun keyboard what
        // an owner types to move the console to ttya: the two setenv lines and reset. Returns
        // true when the PROM is back at ok on ttya.
        private static bool MoveConsoleToTtya(Sun4mLxMachine machine, StringBuilder ttya, ref long executed, long budget)
        {
            Assert.That(WaitForGxToSettle(machine, ref executed, budget), Is.True,
                $"the GX frame did not settle within {budget:N0} instructions");
            TestContext.Out.WriteLine($"[lx] GX frame settled after {executed:N0} instructions");
            FrameProof.AssertShowsSomething(machine.Gx, "lx-power-on", 0.02, screenshot: "lx-power-on");

            // With working Ethernet the fresh NVRAM's default (auto-boot? true, boot-device net) sends
            // the PROM into a network boot that retries for ever, so an owner presses Stop-A (L1-A)
            // to get the ok prompt and turns auto-boot off.
            PressStopA(machine, ref executed);
            TypeOnSunKeyboard(machine, "setenv auto-boot? false", ref executed);
            TypeOnSunKeyboard(machine, "setenv input-device ttya", ref executed);
            TypeOnSunKeyboard(machine, "setenv output-device ttya", ref executed);
            int before = ttya.Length;
            TypeOnSunKeyboard(machine, "reset", ref executed);
            long started = executed;
            while (executed - started < budget && !(ttya.Length > before && EndsWithOkPrompt(ttya)))
            {
                machine.Run(1 << 20);
                executed += 1 << 20;
            }
            return ttya.Length > before && EndsWithOkPrompt(ttya);
        }

        // Runs in 16 M-instruction slices until four frames in a row are the same and a share of
        // them is lit, which is the PROM sitting at ok waiting for a key.
        private static bool WaitForGxToSettle(Sun4mLxMachine machine, ref long executed, long budget)
        {
            const int SliceInstructions = 1 << 24;
            const int SameFramesNeeded = 4;
            ulong last = 0;
            int same = 0;
            long started = executed;
            while (executed - started < budget)
            {
                machine.Run(SliceInstructions);
                executed += SliceInstructions;
                uint[]? pixels = machine.Gx.GetDisplayBuffer();
                if (pixels == null)
                {
                    continue;
                }
                ulong hash = 14695981039346656037UL;
                int lit = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    hash = (hash ^ pixels[i]) * 1099511628211UL;
                    if ((pixels[i] & 0x00FF_FFFFu) != 0)
                    {
                        lit++;
                    }
                }
                same = hash == last && lit > pixels.Length / 100 ? same + 1 : 0;
                last = hash;
                if (same >= SameFramesNeeded)
                {
                    return true;
                }
            }
            return false;
        }

        // Stop-A: L1 down, A down and up, L1 up, one key at a time with the machine running
        // between them, then time for the PROM to print ok.
        private static void PressStopA(Sun4mLxMachine machine, ref long executed)
        {
            const int PerKey = 1 << 19;
            machine.KeyDown(HostKey.F11);
            machine.Run(PerKey);
            machine.KeyDown(HostKey.A);
            machine.Run(PerKey);
            machine.KeyUp(HostKey.A);
            machine.Run(PerKey);
            machine.KeyUp(HostKey.F11);
            machine.Run(1 << 24);
            executed += (3 * PerKey) + (1 << 24);
        }

        // Types one line on the Sun keyboard, one key at a time with the machine running between
        // them so the keyboard SCC's receive queue never holds more than one key, then Return.
        private static void TypeOnSunKeyboard(Sun4mLxMachine machine, string line, ref long executed)
        {
            const int PerKey = 1 << 19;
            string text = line + "\r";
            for (int i = 0; i < text.Length; i++)
            {
                machine.TextInput(text[i]);
                machine.Run(PerKey);
                executed += PerKey;
            }
        }

        // From power-on to the root shell on the configured disk, as LxSunOs_BootsToLoginAndRootShell
        // does it: the console moved to ttya, boot-device disk, diag-switch? false, boot, root.
        private static void BootDiskToRootShell(Sun4mLxMachine machine, StringBuilder ttya, IMachineConsole console)
        {
            long executed = 0;
            Assert.That(MoveConsoleToTtya(machine, ttya, ref executed, 3_000_000_000L), Is.True,
                "the PROM did not come back to ok on ttya; ttya:" + System.Environment.NewLine + ttya);
            TypeLine(console, "setenv boot-device disk");
            Assert.That(RunUntil(machine, ttya, "ok ", 200_000_000L), Is.True,
                "no ok after setenv boot-device; ttya:" + System.Environment.NewLine + ttya);
            TypeLine(console, "setenv diag-switch? false");
            Assert.That(RunUntil(machine, ttya, "ok ", 200_000_000L), Is.True,
                "no ok after setenv diag-switch?; ttya:" + System.Environment.NewLine + ttya);
            TypeLine(console, "boot");
            Assert.That(RunUntil(machine, ttya, "login:", 3_000_000_000L), Is.True,
                "no login prompt; ttya:" + System.Environment.NewLine + ttya);
            TypeLine(console, "root");
            Assert.That(RunUntil(machine, ttya, "lxsun# ", 600_000_000L), Is.True,
                "no root shell; ttya:" + System.Environment.NewLine + ttya);
        }

        // Types one line at the PROM console, ending it with a carriage return.
        // Runs in 1 M-instruction slices, feeding typed console input, until the text appears on
        // ttya or the budget runs out. Returns true when the text appeared.
        private static bool RunUntil(Sun4mLxMachine machine, StringBuilder ttya, string text, long budget)
        {
            int from = ttya.Length;
            try
            {
                for (long ran = 0; ran < budget && machine.Sparc.State.HaltedFlag == 0; ran += 1 << 20)
                {
                    machine.DrainConsoleInput();
                    machine.Run(1 << 20);
                    if (ttya.Length > from && ttya.ToString(from, ttya.Length - from).Contains(text, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                // Show what the guest printed before the model stopped it; the exception goes on
                // to fail the test.
                TestContext.Out.WriteLine($"[lx] stopped while waiting for \"{text}\"; ttya:");
                TestContext.Out.WriteLine(ttya.ToString());
                throw;
            }
            return false;
        }

        private static void TypeKeys(IMachineConsole console, string keys)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(keys);
            for (int i = 0; i < bytes.Length; i++)
            {
                Assert.That(console.TryWriteByte(bytes[i]), Is.True);
            }
        }

        private static void TypeLine(IMachineConsole console, string line)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(line + "\r");
            for (int i = 0; i < bytes.Length; i++)
            {
                Assert.That(console.TryWriteByte(bytes[i]), Is.True);
            }
        }

        // Records slow-path accesses of the physical space: every ESP (0x78800000) and DMA2
        // (0x78400000) access in order, and a count per 1 MB region of everything else.
        private sealed class DeviceAccessRecorder
        {
            private const int Kept = 3000;
            private readonly long[] _perRegion = new long[4096];
            private readonly long[] _when = new long[Kept];
            private readonly uint[] _address = new uint[Kept];
            private readonly byte[] _value = new byte[Kept];
            private readonly bool[] _write = new bool[Kept];
            private const uint EspCommandRegister = 0x7880_000Cu;
            private const uint DmaAddressRegister = 0x7840_0004u;
            private readonly Sun4mLxMachine _machine;
            private readonly StringBuilder _cdbLog = new StringBuilder();
            private long _total;
            private long _espCount;
            private uint _dmaAddress;

            public long Now;

            public DeviceAccessRecorder(Sun4mLxMachine machine)
            {
                _machine = machine;
            }

            public void OnAccess(uint address, byte value, bool isWrite)
            {
                // The DMA2 address register, written one byte at a time, most significant first.
                if (isWrite && address >= DmaAddressRegister && address < DmaAddressRegister + 4)
                {
                    int shift = (int)(3 - (address - DmaAddressRegister)) * 8;
                    _dmaAddress = (_dmaAddress & ~(0xFFu << shift)) | ((uint)value << shift);
                }
                // A DMA select command (NCR 53C90: bit 7 = DMA, 0x41 select without ATN,
                // 0x42 select with ATN): the CDB is already in memory at the DMA address,
                // so read it from there through the IOMMU.
                if (isWrite && address == EspCommandRegister && (value & 0x80) != 0
                    && ((value & 0x7F) == 0x41 || (value & 0x7F) == 0x42))
                {
                    _cdbLog.Append($"  +{Now,12:N0} cmd {value:X2} dvma {_dmaAddress:X8}");
                    if (_machine.Iommu.Translate(_dmaAddress, false, out uint pa))
                    {
                        SystemBus.SystemBus bus = (SystemBus.SystemBus)_machine.Bus;
                        _cdbLog.Append($" pa {pa:X8}:");
                        for (uint k = 0; k < 12; k++)
                        {
                            _cdbLog.Append($" {bus.ReadPhysical(pa + k, 0):X2}");
                        }
                    }
                    else
                    {
                        _cdbLog.Append(" (no IOMMU translation)");
                    }
                    _cdbLog.AppendLine();
                }
                _total++;
                _perRegion[address >> 20]++;
                bool esp = (address & 0xFFF0_0000u) == 0x7880_0000u || (address & 0xFFF0_0000u) == 0x7840_0000u;
                if (esp)
                {
                    // A ring: the last Kept accesses survive, which is the end worth reading.
                    int slot = (int)(_espCount % Kept);
                    _when[slot] = Now;
                    _address[slot] = address;
                    _value[slot] = value;
                    _write[slot] = isWrite;
                    _espCount++;
                }
            }

            public void Print()
            {
                TestContext.Out.WriteLine("[lx] SCSI commands read from memory at each DMA select:");
                TestContext.Out.Write(_cdbLog.ToString());
                TestContext.Out.WriteLine($"[lx] slow-path physical accesses after the command: {_total:N0}");
                for (int i = 0; i < _perRegion.Length; i++)
                {
                    if (_perRegion[i] != 0)
                    {
                        TestContext.Out.WriteLine($"  {(uint)i << 20:X8}: {_perRegion[i]:N0}");
                    }
                }
                long first = _espCount > Kept ? _espCount - Kept : 0;
                TestContext.Out.WriteLine($"[lx] ESP and DMA2 accesses: {_espCount:N0}, the last {_espCount - first} shown:");
                StringBuilder text = new StringBuilder();
                for (long n = first; n < _espCount; n++)
                {
                    int slot = (int)(n % Kept);
                    text.Append($"  +{_when[slot],12:N0} {(_write[slot] ? "W" : "R")} {_address[slot]:X8} {_value[slot]:X2}");
                    text.AppendLine();
                }
                TestContext.Out.Write(text.ToString());
            }
        }
    }
}
