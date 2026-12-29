//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sun;
using RetroCore.CPU.SPARC;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Step 3 of the package TODO: the machine bus as the Sun-4c spec describes it
    /// (<c>src/docs/architecture/sun4c-hardware-spec.md</c>, cited "spec §N";
    /// S4 Chip Set 960-1043-03 cited "CS pN").
    /// </summary>
    /// <remarks>
    /// The CPU tests run real instructions. In boot state the instruction fetches come
    /// from the EPROM at the VA masked to the EPROM size, so each test's program is the start of
    /// the EPROM image, and every data access goes through the MMU.
    /// </remarks>
    [TestFixture]
    public class Sun4cBusLayoutTests
    {
        private const uint TrapBase = 0x0001_0000;
        private const uint TrapDataAccess = 0x09;   // data_access_exception, SPARC trap type 0x09

        private const uint PteValid = 1u << 31;
        private const uint PteWrite = 1u << 30;
        private const uint PteSystem = 1u << 29;
        private const int PteTypeShift = 26;

        private const uint TestVa = 0x0010_0000;    // segment 4 of context 0

        private const int G1 = 1, G2 = 2;

        // ── Boot state (spec §4) ─────────────────────────────────────────

        [Test]
        public void BootState_SupervisorFetch_ComesFromTheEprom()
        {
            Sun4cMachine m = Boot(Sethi(0x1234_5400, G1));

            m.Sparc.ExecuteOne();

            Assert.That(m.Sparc.Registers.G1, Is.EqualTo(0x1234_5400u),
                "the instruction at VA 0 in boot state is EPROM byte 0 (CS p21)");
        }

        /// <summary>
        /// The EPROM is the first device the bus asks in OBIO space, and no other device answers at its
        /// addresses, so its place in the list changes nothing but the time a fetch takes.
        /// </summary>
        /// <remarks>
        /// The bus asks the devices one after another, for each byte of an access. Behind six others an
        /// instruction from the EPROM cost about 50 such questions, half of the host's work for the
        /// whole machine.
        /// </remarks>
        [Test]
        public void TheEprom_IsAskedFirst_AndSharesNoAddress()
        {
            Sun4cMachine m = Boot(Sethi(0x1000, G1));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)m.Bus;
            IReadOnlyList<IMemoryDevice> devices = bus.GetSpace((int)Sun4cMemorySpace.OBIO)!.SlowMapper.GetDevices();

            Assert.That(devices[0], Is.TypeOf<Sun4cEprom>());
            Sun4cEprom eprom = (Sun4cEprom)devices[0];
            for (int i = 1; i < devices.Count; i++)
            {
                for (uint offset = 0; offset < eprom.Size; offset++)
                {
                    if (devices[i].IsMappedAddress(eprom.StartAddress + offset))
                    {
                        Assert.Fail($"{devices[i].Name} also answers at 0x{eprom.StartAddress + offset:X8}");
                    }
                }
            }
        }

        /// <summary>
        /// The clocks the CPU waits on the EPROM are in its cycle count, on both ways to run it.
        /// </summary>
        /// <remarks>
        /// A host sizes a frame by the CPU's cycle count. With the waits left out, the SS2 in boot
        /// state seemed to need 1 clock for an instruction that takes 57 (4 byte cycles of 14 clocks,
        /// and its own), so the host ran it that many times too far in one frame.
        /// </remarks>
        [TestCase(false, TestName = "BootState_EpromWaits_AreInTheCpusCycleCount_Run")]
        [TestCase(true, TestName = "BootState_EpromWaits_AreInTheCpusCycleCount_Step")]
        public void BootState_EpromWaits_AreInTheCpusCycleCount(bool singleSteps)
        {
            Sun4cMachine m = Boot(Sethi(0x1000, G1), Sethi(0x2000, G2), Sethi(0x3000, G1), Sethi(0x4000, G2));
            long ticksBefore = m.DeviceScheduler!.CurrentTick;
            long cyclesBefore = m.Sparc.TotalCycles;

            if (singleSteps)
            {
                for (int i = 0; i < 4; i++) m.Step();
            }
            else
            {
                m.Run(4);
            }

            long cycles = m.Sparc.TotalCycles - cyclesBefore;
            Assert.That(cycles, Is.EqualTo(4 * (1 + 4 * 14)), "SS2: 40 MHz CPU, 20 MHz bus, 7 bus clocks for each EPROM byte");
            Assert.That(cycles, Is.EqualTo(m.DeviceScheduler.CurrentTick - ticksBefore), "the CPU and the scheduler count the same time");
        }

        [Test]
        public void BootState_DataLoad_GoesThroughTheMmu_AndFaultsOnAnInvalidPte()
        {
            // ld [%g0 + 0x800], %g2 — the PTE for VA 0x800 is invalid after reset.
            Sun4cMachine m = Boot(Mem(op3: 0x00, rd: G2, rs1: 0, simm13: 0x800));

            m.Sparc.ExecuteOne();

            AssertTrapped(m, TrapDataAccess);
            Assert.That(m.MmuChip.ErrorRegisters.SyncError & (uint)Sun4cSyncErrorBits.Invalid, Is.Not.EqualTo(0u), "SE_INVALID");
            Assert.That(m.MmuChip.ErrorRegisters.SyncErrorVa, Is.EqualTo(0x800u), "SEVAR = the VA");
        }

        [Test]
        public void MappedLoad_ReadsMainRam()
        {
            Sun4cMachine m = Boot(Sethi(TestVa, G1), Mem(op3: 0x00, rd: G2, rs1: G1, simm13: 0));
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (0u << PteTypeShift) | (0x2000u >> 12));
            Phys(m).WritePhysical32(0x2000, (int)Sun4cMemorySpace.OBMEM, 0xCAFE_BABE);

            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            Assert.That(m.Sparc.Registers.G2, Is.EqualTo(0xCAFE_BABEu));
        }

        /// <summary>
        /// RAM above 16 MB answers like the RAM below it. The SS2 and the IPX both carry 32 MB, and
        /// OpenBoot 2.9's memory test on both read back all ones above the 16 MB mark (SS2 at
        /// longword 0x1000000, IPX at 0x1400000) while the 16 MB SS1 passed.
        /// </summary>
        [TestCase(0x0100_0000u, TestName = "MappedLoad_ReadsMainRam_At16MB")]
        [TestCase(0x0140_0000u, TestName = "MappedLoad_ReadsMainRam_At20MB")]
        [TestCase(0x01FF_F000u, TestName = "MappedLoad_ReadsMainRam_LastPageOf32MB")]
        public void MappedLoad_ReadsMainRam_Above16MB(uint pa)
        {
            Sun4cMachine m = Boot(Sethi(TestVa, G1), Mem(op3: 0x00, rd: G2, rs1: G1, simm13: 0));
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (0u << PteTypeShift) | (pa >> 12));
            Phys(m).WritePhysical32(pa, (int)Sun4cMemorySpace.OBMEM, 0x1234_5678);

            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            Assert.That(m.Sparc.Registers.G2, Is.EqualTo(0x1234_5678u), $"PA 0x{pa:X8}");
        }

        // ── OBIO layout (spec §5, CS p17-23) ──────────────────────────────

        [TestCase(0xF000_0000u, TestName = "Obio_SCC0_keyboard")]
        [TestCase(0xF100_0000u, TestName = "Obio_SCC1_serial")]
        [TestCase(0xF200_0000u, TestName = "Obio_MK48T02")]
        [TestCase(0xF300_0000u, TestName = "Obio_CounterTimers")]
        [TestCase(0xF500_0000u, TestName = "Obio_InterruptRegister")]
        [TestCase(0xF600_0000u, TestName = "Obio_Eprom")]
        [TestCase(0xF740_0003u, TestName = "Obio_AuxIO")]
        [TestCase(0xF800_0000u, TestName = "Obio_SBusSlot0_Id")]
        [TestCase(0xF840_0000u, TestName = "Obio_SBusSlot0_Dma")]
        [TestCase(0xF880_0000u, TestName = "Obio_SBusSlot0_Esp")]
        // The cgthree: its registers at slot + 0x400000 and its memory at slot + 0x800000 (S4 Chip
        // Set, S4-Video). Slot + 0 is the card's PROM, which answers only when its ROM file is there.
        [TestCase(0xFA40_0000u, TestName = "Obio_SBusSlot1_FramebufferRegisters")]
        [TestCase(0xFA80_0000u, TestName = "Obio_SBusSlot1_FramebufferVram")]
        public void Obio_DeviceAnswersAtItsPhysicalAddress(uint pa)
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(Phys(m).IsAddressMapped(pa, (int)Sun4cMemorySpace.OBIO), Is.True, $"OBIO 0x{pa:X8}");
        }

        [Test]
        public void Obio_SBusSlot0_IdWord()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(Phys(m).ReadPhysical32(0xF800_0000, (int)Sun4cMemorySpace.OBIO), Is.EqualTo(0xFE81_0101u),
                "\"+0x000000 ID (0xFE810101)\" (CS p22)");
        }

        [Test]
        public void Obio_InterruptRegister_IsTheMachinesRegister()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            Phys(m).WritePhysical(0xF500_0000, (int)Sun4cMemorySpace.OBIO, Sun4cInterruptRegister.IR_SOFT_INT4);
            Assert.That(m.InterruptRegister.Register, Is.EqualTo(Sun4cInterruptRegister.IR_SOFT_INT4));
        }

        [Test]
        public void Obio_Mk48t02_IsTheMachinesNvram()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            Phys(m).WritePhysical(0xF200_0100, (int)Sun4cMemorySpace.OBIO, 0x5A);
            Assert.That(m.Nvram.NvramData[0x100], Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void Vme_Types2And3_AreEmpty()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(Phys(m).IsAddressMapped(0, (int)Sun4cMemorySpace.VME_D16), Is.False);
            Assert.That(Phys(m).IsAddressMapped(0, (int)Sun4cMemorySpace.VME_D32), Is.False);
        }

        // ── EPROM address comes from the VA (CS p21, p236) ──────────────────

        [Test]
        public void Eprom_MappedLoad_ByteIsChosenByTheVa_NotThePageFrame()
        {
            // ldub [%g1 + 0x10], %g2 with VA 0x00102010; the PTE points at PA 0xF6123000.
            // "PA[16:0] into the EPROM always come from VA[16:0]" and PA23:12 are ignored,
            // so the byte is EPROM[0x2010], not EPROM[0x23010].
            byte[] prom = Program(Sethi(TestVa + 0x2000, G1), Mem(op3: 0x01, rd: G2, rs1: G1, simm13: 0x10));
            prom[0x2010] = 0x5A;
            prom[0x2_3010] = 0xA5;
            Sun4cMachine m = Boot(prom);
            Map(m, TestVa + 0x2000, PteValid | PteSystem | (1u << PteTypeShift) | (0x0612_3000u >> 12));

            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            Assert.That(m.Sparc.Registers.G2, Is.EqualTo(0x5Au));
        }

        // ── Bus timeouts (spec §5, §9) ────────────────────────────────────

        /// <summary>
        /// SBus slot 2, PA 0xFC000000, written as PTE offset bits: no card in this machine, so
        /// nothing answers. (0xF4000000 is the parity register, CS p20.)
        /// </summary>
        private const uint EmptyObio = 0x0C00_0000;

        [Test]
        public void Timeout_ReadOfAnEmptyObioAddress_TrapsAndSetsSer()
        {
            // Nothing answers in an empty SBus slot (spec §5: no device responds, so a timeout).
            Sun4cMachine m = Boot(Sethi(TestVa, G1), Mem(op3: 0x00, rd: G2, rs1: G1, simm13: 0));
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (1u << PteTypeShift) | (EmptyObio >> 12));

            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            AssertTrapped(m, TrapDataAccess);
            Sun4cBusErrorRegisters err = m.MmuChip.ErrorRegisters;
            Assert.That(err.SyncError & (uint)Sun4cSyncErrorBits.Timeout, Is.Not.EqualTo(0u), "SE_TIMEOUT");
            Assert.That(err.SyncError & (uint)Sun4cSyncErrorBits.Write, Is.EqualTo(0u), "a read: SE_WRITE clear");
            Assert.That(err.SyncErrorVa, Is.EqualTo(TestVa), "SEVAR = the VA");
            Assert.That(m.InterruptRegister.AsyncErrorHeld, Is.False, "a read is synchronous: no level 15");
        }

        // SER also recording the asynchronous error is a bug of the SS1 cache chip ("SER records
        // asynchronous errors (won't be fixed)", Programmer's Model); the SS2's cache chip does not
        // do it (its PROM wants SER = 0 after the same timeout). Until 2026-10-29 this test ran on
        // the SS2 and asserted the SS1 bug there.
        [TestCase("ss1", true)]
        [TestCase("ss2", false)]
        public void Timeout_BufferedWriteToObio_DoesNotTrap_SetsAserAndLevel15(string model, bool serRecordsIt)
        {
            // st %g0, [%g1]
            Sun4cMachine m = Boot(Program(Sethi(TestVa, G1), Mem(op3: 0x04, rd: 0, rs1: G1, simm13: 0)), model);
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (1u << PteTypeShift) | (EmptyObio >> 12));

            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            Assert.That(m.Sparc.State.PC, Is.EqualTo(8u), "no trap: the store retires");
            Sun4cBusErrorRegisters err = m.MmuChip.ErrorRegisters;
            Assert.That(err.AsyncError & (uint)Sun4cAsyncErrorBits.Timeout, Is.Not.EqualTo(0u), "ASE_TIMEOUT");
            Assert.That(err.AsyncErrorVa, Is.EqualTo(TestVa), "ASEVAR = the VA");
            Assert.That(err.SyncError & (uint)(Sun4cSyncErrorBits.Timeout | Sun4cSyncErrorBits.Write),
                Is.EqualTo(serRecordsIt ? (uint)(Sun4cSyncErrorBits.Timeout | Sun4cSyncErrorBits.Write) : 0u),
                serRecordsIt ? "SER also records it (SS1 cache chip bug)" : "SER untouched");
            Assert.That(m.InterruptRegister.AsyncErrorHeld, Is.True, "level 15 held");
        }

        [Test]
        public void Timeout_WriteToVmeType2_IsSynchronous()
        {
            Sun4cMachine m = Boot(Sethi(TestVa, G1), Mem(op3: 0x04, rd: 0, rs1: G1, simm13: 0));
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (2u << PteTypeShift));

            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            AssertTrapped(m, TrapDataAccess);
            Assert.That(m.MmuChip.ErrorRegisters.SyncError & (uint)(Sun4cSyncErrorBits.Timeout | Sun4cSyncErrorBits.Write),
                Is.EqualTo((uint)(Sun4cSyncErrorBits.Timeout | Sun4cSyncErrorBits.Write)));
            Assert.That(m.InterruptRegister.AsyncErrorHeld, Is.False);
        }

        [Test]
        public void RamHole_InsideThe64MbRange_ReadsAllOnes_NoError()
        {
            Sun4cMachine m = Boot(Sethi(TestVa, G1), Mem(op3: 0x00, rd: G2, rs1: G1, simm13: 0));
            uint holePa = m.Config.RamSizeBytes;
            Assert.That(holePa, Is.LessThan(0x0400_0000u), "precondition: the SS2 has less than 64 MB fitted");
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (0u << PteTypeShift) | (holePa >> 12));

            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            Assert.That(m.Sparc.State.PC, Is.EqualTo(8u), "no trap");
            Assert.That(m.Sparc.Registers.G2, Is.EqualTo(0xFFFF_FFFFu), "\"reads return close to all ones\" (CS p17-18)");
            Assert.That(m.MmuChip.ErrorRegisters.SyncError, Is.EqualTo(0u), "no error recorded");
        }

        [Test]
        public void DebuggerPeek_OfAnEmptyAddress_HasNoSideEffect()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.Reset();
            Map(m, TestVa, PteValid | PteSystem | (1u << PteTypeShift) | (EmptyObio >> 12));

            Assert.That(m.MmuChip.TestAddress(TestVa, RetroCore.Abstractions.Cpu.AccessKind.Read, 0x0B,
                out uint pa, out int space, out _), Is.True);
            Phys(m).ReadPhysical32(pa, space);

            Assert.That(m.MmuChip.ErrorRegisters.SyncError, Is.EqualTo(0u));
            Assert.That(m.MmuChip.ErrorRegisters.AsyncError, Is.EqualTo(0u));
        }

        // ── DVMA (spec §10) ────────────────────────────────────────────────

        [Test]
        public void Dvma_GoesThroughTheMmuInContext0()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.Reset();
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (0u << PteTypeShift) | (0x3000u >> 12));
            m.MmuChip.Context = 1;   // the CPU's context does not matter: DVMA forces context 0 (CS p25)
            Phys(m).WritePhysical(0x3000, (int)Sun4cMemorySpace.OBMEM, 0x77);

            Assert.That(m.EspBoard!.DmaRead!(TestVa, out byte value), Is.True);
            Assert.That(value, Is.EqualTo((byte)0x77));
            Assert.That(m.EspBoard.DmaWrite!(TestVa + 1, 0x33), Is.True);
            Assert.That(Phys(m).ReadPhysical(0x3001, (int)Sun4cMemorySpace.OBMEM), Is.EqualTo((byte)0x33));
        }

        // "Hardware Cache Consistency-- Removed" (S4-Cache 7/18/88, page 31): software flushes.
        [Test]
        public void Dvma_DoesNotTouchTheCache_SoTheCpuReadsTheOldWordUntilAFlush()
        {
            const int controlSpace = 2;
            const int flushPage = 0xD;
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.Reset();
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (0u << PteTypeShift) | (0x3000u >> 12));
            Phys(m).WritePhysical32(0x3000, (int)Sun4cMemorySpace.OBMEM, 0x1111_1111);
            for (uint line = 0; line < 0x1_0000; line += 32) m.Sparc.State.AsiWrite!(0x8000_0000u + line, controlSpace, 4, 0);
            m.Sparc.State.AsiWrite!(0x4000_0000u, controlSpace, 1, Sun4cSystemEnable.ENA_NOTBOOT | Sun4cSystemEnable.ENA_CACHE | Sun4cSystemEnable.ENA_SDVMA);
            Assert.That(CpuRead(m, TestVa), Is.EqualTo(0x1111_1111u), "the line is filled");

            Assert.That(m.EspBoard!.DmaWrite!(TestVa, 0x99), Is.True);

            Assert.That(Phys(m).ReadPhysical(0x3000, (int)Sun4cMemorySpace.OBMEM), Is.EqualTo(0x99), "memory has the byte");
            Assert.That(CpuRead(m, TestVa), Is.EqualTo(0x1111_1111u), "the cache has not");
            m.Sparc.State.AsiWrite!(TestVa, flushPage, 4, 0);
            Assert.That(CpuRead(m, TestVa), Is.EqualTo(0x9911_1111u));
        }

        private static uint CpuRead(Sun4cMachine machine, uint virtualAddress)
        {
            const int supervisorData = 0xB;
            Assert.That(((ISparcMemoryPath)machine).Read(virtualAddress, AccessKind.Read, supervisorData, 4, out uint value, out _), Is.True);
            return value;
        }

        [Test]
        public void Dvma_ToAnInvalidPage_IsAnAsyncDvmaError()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.Reset();

            Assert.That(m.EspBoard!.DmaRead!(TestVa, out _), Is.False, "the DMA chip is told the access failed");

            Assert.That(m.MmuChip.ErrorRegisters.AsyncError & (uint)Sun4cAsyncErrorBits.DvmaError, Is.Not.EqualTo(0u), "ASE_DVMAERR");
            Assert.That(m.InterruptRegister.AsyncErrorHeld, Is.True, "level 15 held");
        }

        [Test]
        public void Dvma_ReadOfAnEmptyObioAddress_TimesOutAndFailsTheDmaAccess()
        {
            // The page is valid but nothing answers its physical address. The machine latches
            // ASE_DVMAERR and ASE_TIMEOUT, and the DMA chip is told the access failed, which sets
            // its ERR_PEND (S4-DMA spec 5.3: a memory exception, including a timeout).
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.Reset();
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (1u << PteTypeShift) | (EmptyObio >> 12));

            Assert.That(m.EspBoard!.DmaRead!(TestVa, out _), Is.False, "the DMA chip is told the access failed");

            uint ase = m.MmuChip.ErrorRegisters.AsyncError;
            Assert.That(ase & (uint)Sun4cAsyncErrorBits.DvmaError, Is.Not.EqualTo(0u), "ASE_DVMAERR");
            Assert.That(ase & (uint)Sun4cAsyncErrorBits.Timeout, Is.Not.EqualTo(0u), "ASE_TIMEOUT");
            Assert.That(m.InterruptRegister.AsyncErrorHeld, Is.True, "level 15 held");
        }

        [Test]
        public void Dvma_WriteToAnEmptyObioAddress_TimesOutAndFailsTheDmaAccess()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.Reset();
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (1u << PteTypeShift) | (EmptyObio >> 12));

            Assert.That(m.EspBoard!.DmaWrite!(TestVa, 0x33), Is.False, "the DMA chip is told the access failed");

            uint ase = m.MmuChip.ErrorRegisters.AsyncError;
            Assert.That(ase & (uint)Sun4cAsyncErrorBits.DvmaError, Is.Not.EqualTo(0u), "ASE_DVMAERR");
            Assert.That(ase & (uint)Sun4cAsyncErrorBits.Timeout, Is.Not.EqualTo(0u), "ASE_TIMEOUT");
        }

        [Test]
        public void Dvma_AfterATimeout_TheNextGoodAccessSucceeds()
        {
            // The time-out mark belongs to one access only.
            Sun4cMachine m = new Sun4cMachine("ss2");
            m.Reset();
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (1u << PteTypeShift) | (EmptyObio >> 12));
            Assert.That(m.EspBoard!.DmaRead!(TestVa, out _), Is.False);

            Map(m, TestVa, PteValid | PteWrite | PteSystem | (0u << PteTypeShift) | (0x3000u >> 12));
            Phys(m).WritePhysical(0x3000, (int)Sun4cMemorySpace.OBMEM, 0x5A);

            Assert.That(m.EspBoard.DmaRead!(TestVa, out byte value), Is.True);
            Assert.That(value, Is.EqualTo((byte)0x5A));
        }

        // ── LANCE (Programmer's Model 4.2.2.1.3, spec §5, §6, §10) ─────────

        private const uint LanceRdp = 0xF8C0_0000;
        private const uint LanceRap = 0xF8C0_0002;
        private const ushort Csr0Init = 0x0001, Csr0Stop = 0x0004, Csr0Inea = 0x0040, Csr0Idon = 0x0100;

        [TestCase("ss1", true)]
        [TestCase("ss1+", true)]
        [TestCase("ss2", true)]
        [TestCase("ipx", true)]
        [TestCase("ipc", true)]
        [TestCase("elc", false)]
        [TestCase("slc", false)]
        public void Lance_IsFittedOnlyWhereADocumentOrPromShowsIt(string configId, bool fitted)
        {
            Sun4cMachine m = new Sun4cMachine(configId);

            Assert.That(m.Lance != null, Is.EqualTo(fitted));
        }

        [Test]
        public void Lance_AnswersAtSlot0OffsetC00000_WithCsr0StopAfterReset()
        {
            Sun4cMachine m = new Sun4cMachine("ss1+");
            m.Reset();

            WriteLance(m, LanceRap, 0);
            Assert.That(ReadLance(m, LanceRdp), Is.EqualTo(Csr0Stop), "CSR0 after reset is STOP only");
        }

        [Test]
        public void Lance_Init_ReadsItsBlockByDvmaInContext0_AndInterruptsOnLevel5()
        {
            // The LANCE puts out 0x003000; its DVMA cycle is VA 0xFF003000 (spec §10), mapped to PA 0x3000.
            Sun4cMachine m = new Sun4cMachine("ss1+");
            m.Reset();
            Map(m, 0xFF00_3000, PteValid | PteWrite | PteSystem | (0u << PteTypeShift) | (0x3000u >> 12));
            m.MmuChip.Context = 2;   // DVMA forces context 0 (CS p25)
            m.InterruptRegister.Write(Sun4cInterruptRegister.IR_ENA_INT);

            // Init block: mode 0, address 08:00:20:01:02:03, no multicast, rings at 0x3040 / 0x3060.
            ushort[] block = { 0x0000, 0x0008, 0x0120, 0x0302, 0, 0, 0, 0, 0x3040, 0x0000, 0x3060, 0x0000 };
            for (int i = 0; i < block.Length; i++)
            {
                Phys(m).WritePhysical16(0x3000u + (uint)(i * 2), (int)Sun4cMemorySpace.OBMEM, block[i]);
            }

            WriteLance(m, LanceRap, 1);
            WriteLance(m, LanceRdp, 0x3000);
            WriteLance(m, LanceRap, 2);
            WriteLance(m, LanceRdp, 0x0000);
            WriteLance(m, LanceRap, 0);
            WriteLance(m, LanceRdp, (ushort)(Csr0Init | Csr0Inea));

            Assert.That(ReadLance(m, LanceRdp) & Csr0Idon, Is.EqualTo((int)Csr0Idon), "IDON");
            Assert.That(m.InterruptRegister.HighestIpl, Is.EqualTo(5), "Ethernet is level 5 (CS p27)");
            Assert.That(m.MmuChip.ErrorRegisters.AsyncError, Is.EqualTo(0u), "no DVMA error");
        }

        [Test]
        public void Lance_DvmaToAnInvalidPage_LatchesAser_AndFailsLoudly()
        {
            Sun4cMachine m = new Sun4cMachine("ss1+");
            m.Reset();

            WriteLance(m, LanceRap, 1);
            WriteLance(m, LanceRdp, 0x5000);
            WriteLance(m, LanceRap, 0);

            Assert.Throws<InvalidOperationException>(() => WriteLance(m, LanceRdp, Csr0Init),
                "what the LANCE does after an SBus error is not modelled");
            Assert.That(m.MmuChip.ErrorRegisters.AsyncError & (uint)Sun4cAsyncErrorBits.DvmaError, Is.Not.EqualTo(0u), "ASE_DVMAERR");
            Assert.That(m.InterruptRegister.AsyncErrorHeld, Is.True, "level 15 held");
        }

        private static void WriteLance(Sun4cMachine m, uint address, ushort value)
            => Phys(m).WritePhysical16(address, (int)Sun4cMemorySpace.OBIO, value);

        private static ushort ReadLance(Sun4cMachine m, uint address)
            => Phys(m).ReadPhysical16(address, (int)Sun4cMemorySpace.OBIO);

        // ── Level 15 (CS p27) ─────────────────────────────────────────────

        [Test]
        public void Level15_HeldUntilEnableBitWrittenZero()
        {
            Sun4cInterruptRegister ir = new Sun4cInterruptRegister();
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            ir.RaiseAsyncError();
            Assert.That(ir.HighestIpl, Is.EqualTo(15));

            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            Assert.That(ir.HighestIpl, Is.EqualTo(15), "writing 1 to bit 0 keeps it");

            ir.Write(0);
            ir.Write(Sun4cInterruptRegister.IR_ENA_INT);
            Assert.That(ir.HighestIpl, Is.EqualTo(0), "writing 0 to bit 0 cleared it");
        }

        // ── Bus error registers (Programmer's Model PDF p12-16) ──────────────

        [Test]
        public void Ser_ReadClearsOnlyThePortionRead()
        {
            Sun4cBusErrorRegisters r = new Sun4cBusErrorRegisters();
            r.LatchSync(Sun4cSyncErrorBits.Timeout, 0x1234, isWrite: true);

            Assert.That(r.Read(0x2, 2), Is.EqualTo((uint)(Sun4cSyncErrorBits.Timeout | Sun4cSyncErrorBits.Write)));
            Assert.That(r.SyncError, Is.EqualTo(0u), "the low halfword held every bit; reading it cleared them");
            Assert.That(r.Read(0x4, 4), Is.EqualTo(0x1234u), "SEVAR is not cleared by reading SER");
        }

        [TestCase(0x00u)]
        [TestCase(0x04u)]
        [TestCase(0x5Au)]
        [TestCase(0xFFu)]
        public void Ser_WordWrite_ReadsBackWithSeWrite(uint value)
        {
            // The SS1+ PROM's "Synchronous Error Reg Test": write v, want v | 0x8000.
            Sun4cBusErrorRegisters r = new Sun4cBusErrorRegisters();
            r.Write(0x0, 4, value);

            Assert.That(r.Read(0x0, 4), Is.EqualTo(value | 0x8000u));
            Assert.That(r.SyncError, Is.EqualTo(0u), "the word read clears SER");
        }

        [Test]
        public void Ser_WordWrite_DropsTheBitsThatAreAlwaysZero()
        {
            // S4-Cache page 25: bits 31:16 and 14:8 are zeroes.
            Sun4cBusErrorRegisters r = new Sun4cBusErrorRegisters();
            r.Write(0x0, 4, 0xFFFF_7F12u);

            Assert.That(r.SyncError, Is.EqualTo(0x8012u));
        }

        [TestCase(0x3u, 1)]
        [TestCase(0x2u, 2)]
        public void Ser_SubWordWrite_IsNotModelled(uint offset, int size)
        {
            Sun4cBusErrorRegisters r = new Sun4cBusErrorRegisters();

            Assert.Throws<InvalidOperationException>(() => r.Write(offset, size, 0x01u));
        }

        [Test]
        public void Aser_KeepsTheFirstError_UntilAsevarIsRead()
        {
            Sun4cBusErrorRegisters r = new Sun4cBusErrorRegisters();
            r.LatchAsync(Sun4cAsyncErrorBits.Timeout, 0x1000);
            r.LatchAsync(Sun4cAsyncErrorBits.DvmaError, 0x2000);
            Assert.That(r.AsyncErrorVa, Is.EqualTo(0x1000u), "first error held");

            r.Read(0x8, 4);
            r.LatchAsync(Sun4cAsyncErrorBits.DvmaError, 0x3000);
            Assert.That(r.AsyncErrorVa, Is.EqualTo(0x1000u), "reading ASER does not unlatch (PDF p16)");

            Assert.That(r.Read(0xC, 4), Is.EqualTo(0x1000u));
            r.LatchAsync(Sun4cAsyncErrorBits.DvmaError, 0x4000);
            Assert.That(r.AsyncErrorVa, Is.EqualTo(0x4000u), "reading ASEVAR unlatches");
        }

        [TestCase(0x10u)]
        [TestCase(0x14u)]
        public void Ss2_AsyncErrorDataRegister_HoldsAWalkingOne_ThroughControlSpace(uint offset)
        {
            // The SS2 OpenBoot 2.9 "Asynchronous Error Data Reg1/Reg2 Test" (PROM 0xFFE82BE8,
            // 0xFFE82C78): sta a single 1 to 0x60000010 or 0x60000014 in ASI 2, lda it back, for
            // each of the 32 bits. Before these registers existed the address fell on SER and the
            // PROM printed "FAILURE: AEDReg1 (60000010) Bit Failure, Exp = 00000001, Obs = 00008001".
            const int G3 = 3;
            Sun4cMachine m = Boot(
                Sethi(0x6000_0000u, G1),
                (2u << 30) | ((uint)G1 << 25) | (0x02u << 19) | ((uint)G1 << 14) | (1u << 13) | offset, // or %g1, offset, %g1
                AltMem(op3: 0x14, rd: G2, rs1: G1, asi: 2),   // sta %g2, [%g1] 2
                AltMem(op3: 0x10, rd: G3, rs1: G1, asi: 2));  // lda [%g1] 2, %g3
            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            for (int bit = 0; bit < 32; bit++)
            {
                uint value = 1u << bit;
                m.Sparc.Registers.G2 = value;
                m.Sparc.State.PC = 8;
                m.Sparc.State.NPC = 12;
                m.Sparc.ExecuteOne();
                m.Sparc.ExecuteOne();
                Assert.That(m.Sparc.Registers.G3, Is.EqualTo(value), $"bit {bit} at 0x{0x6000_0000u + offset:X8}");
            }
            Assert.That(m.MmuChip.ErrorRegisters.SyncError, Is.EqualTo(0u), "SER untouched");
        }

        [Test]
        public void Ss2_BufferedHalfwordStoreTimeout_RecordsSizeAndData()
        {
            // The SS2 OpenBoot 2.9 "Asynchronous Timeout Test" (PROM 0xFFE82FAC) does "sth %g0" to
            // an empty OBIO page and wants ASER = 0x120: ASE_TIMEOUT plus ASE_SIZ = 1, halfword
            // (SunOS sun4c buserr.h; Cypress CY7C601 Table 5-2).
            Sun4cMachine m = Boot(Sethi(TestVa, G1), Mem(op3: 0x06, rd: G2, rs1: G1, simm13: 0)); // sth %g2, [%g1]
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (1u << PteTypeShift) | (EmptyObio >> 12));
            m.Sparc.Registers.G2 = 0x1234_ABCD;

            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            Sun4cBusErrorRegisters err = m.MmuChip.ErrorRegisters;
            Assert.That(err.AsyncError, Is.EqualTo(0x120u), "ASE_SIZ halfword + ASE_TIMEOUT");
            Assert.That(err.AsyncErrorVa, Is.EqualTo(TestVa));
            Assert.That(err.Read(0x10, 4), Is.EqualTo(0x1234_ABCDu), "Async Data #1 = the stored register");
            Assert.That(err.Read(0x10, 4), Is.EqualTo(0u), "cleared when read");
        }

        [Test]
        public void Ss2_BufferedStoreDoubleTimeout_RecordsBothDataWords()
        {
            const int G4 = 4;
            Sun4cMachine m = Boot(Sethi(TestVa, G1), Mem(op3: 0x07, rd: G4, rs1: G1, simm13: 0)); // std %g4, [%g1]
            Map(m, TestVa, PteValid | PteWrite | PteSystem | (1u << PteTypeShift) | (EmptyObio >> 12));
            m.Sparc.Registers.G4 = 0x1111_1111;
            m.Sparc.Registers.G5 = 0x2222_2222;

            m.Sparc.ExecuteOne();
            m.Sparc.ExecuteOne();

            Sun4cBusErrorRegisters err = m.MmuChip.ErrorRegisters;
            Assert.That(err.AsyncError, Is.EqualTo(0x320u), "ASE_SIZ store double + ASE_TIMEOUT");
            Assert.That(err.Read(0x10, 4), Is.EqualTo(0x1111_1111u), "Data #1 = rd");
            Assert.That(err.Read(0x14, 4), Is.EqualTo(0x2222_2222u), "Data #2 = rd + 1");
        }

        [Test]
        public void Ss1_HasNoAsyncErrorDataRegisters()
        {
            // The S4 Chip Set lists four error registers; the SS1 PROMs never touch 0x60000010.
            Sun4cBusErrorRegisters r = new Sun4cBusErrorRegisters();

            Assert.Throws<InvalidOperationException>(() => r.Write(0x10, 4, 1u));
            Assert.Throws<InvalidOperationException>(() => r.Read(0x14, 4));
            Assert.That(Sun4cMachineConfig.ForVariant(Sun4cMachineVariant.SS1).HasAsyncErrorDataRegisters, Is.False);
            Assert.That(Sun4cMachineConfig.ForVariant(Sun4cMachineVariant.SS2).HasAsyncErrorDataRegisters, Is.True);
            Assert.That(Sun4cMachineConfig.ForVariant(Sun4cMachineVariant.IPX).HasAsyncErrorDataRegisters, Is.True);
        }

        // ── Helpers ───────────────────────────────────────────────────────

        // Load or store alternate, register form: [rs1 + %g0] in address space asi.
        private static uint AltMem(int op3, int rd, int rs1, int asi)
            => (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | ((uint)asi << 5);

        /// <summary>
        /// The machine's bus as the concrete type, for the per-space physical calls.
        /// </summary>
        private static SystemBus.SystemBus Phys(Sun4cMachine m) => (SystemBus.SystemBus)m.Bus;

        private static Sun4cMachine Boot(params uint[] program) => Boot(Program(program));

        private static Sun4cMachine Boot(byte[] prom, string model = "ss2")
        {
            Sun4cMachine m = new Sun4cMachine(model, prom);
            m.Reset();
            m.Sparc.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
            m.Sparc.State.TBR = TrapBase;
            m.Sparc.State.PC = 0;
            m.Sparc.State.NPC = 4;
            return m;
        }

        private static byte[] Program(params uint[] words)
        {
            byte[] prom = new byte[256 * 1024];
            for (int i = 0; i < prom.Length; i++) prom[i] = 0xFF;
            for (int i = 0; i < words.Length; i++)
            {
                prom[i * 4] = (byte)(words[i] >> 24);
                prom[(i * 4) + 1] = (byte)(words[i] >> 16);
                prom[(i * 4) + 2] = (byte)(words[i] >> 8);
                prom[(i * 4) + 3] = (byte)words[i];
            }
            return prom;
        }

        /// <summary>
        /// Point segment VA[29:18] of context 0 at PMEG 0 and write the PTE for the page.
        /// </summary>
        private static void Map(Sun4cMachine m, uint va, uint pte)
        {
            byte saved = m.MmuChip.Context;
            m.MmuChip.Context = 0;
            m.MmuChip.WriteSegmap(va, 0);
            m.MmuChip.WritePte(va, pte);
            m.MmuChip.Context = saved;
        }

        private static uint Sethi(uint value, int rd) => ((uint)rd << 25) | (4u << 22) | (value >> 10);

        private static uint Mem(int op3, int rd, int rs1, int simm13)
            => (3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFFu);

        private static void AssertTrapped(Sun4cMachine m, uint expectedTt)
        {
            Assert.That(m.Sparc.State.PSR & CpuState.PSR_ET, Is.EqualTo(0u), "a trap must have been entered (ET = 0)");
            Assert.That((m.Sparc.State.TBR >> 4) & 0xFF, Is.EqualTo(expectedTt), "TBR.tt");
            Assert.That(m.Sparc.State.PC, Is.EqualTo(TrapBase | (expectedTt << 4)), "PC at the trap table entry");
        }
    }
}
