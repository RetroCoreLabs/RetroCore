//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Common;
using RetroCore.CPU.SPARC;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The SPARCstation 20 board as the SuperSPARC sees it after reset: the Viking reset state
    /// (Viking manual Table 4-1, page 53), boot mode fetching from PA 0xF_F0000000 (page 54),
    /// the bypass ASIs (page 94), and the devices built at their SS20 addresses. Uses a small
    /// PROM made in the test, so it needs no ROM file.
    /// </summary>
    [TestFixture]
    public class Sun4mSs20SuperSparcBoardTests
    {
        // sethi %hi(0x12345400), %g1 ; st %g1, [%g0 + 0x100]
        private const uint SethiG1 = 0x0304_8D15u;
        private const uint StoreG1At0x100 = 0xC220_2100u;

        private static Sun4mMachine NewSs20()
        {
            byte[] prom = new byte[1024 * 1024];
            WriteWord(prom, 0, SethiG1);
            WriteWord(prom, 4, StoreG1At0x100);
            Sun4mMachine machine = new Sun4mMachine("ss20", prom);
            machine.Reset();
            return machine;
        }

        private static void WriteWord(byte[] image, int offset, uint word)
        {
            image[offset] = (byte)(word >> 24);
            image[offset + 1] = (byte)(word >> 16);
            image[offset + 2] = (byte)(word >> 8);
            image[offset + 3] = (byte)word;
        }

        // Table 4-1: PC = 0, nPC = 4 after reset.
        [Test]
        public void Reset_StartsAtZero()
        {
            Sun4mMachine machine = NewSs20();
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0u));
            Assert.That(machine.Sparc.State.NPC, Is.EqualTo(4u));
        }

        // Page 54: in boot mode PC 0 fetches PROM offset 0 from PA 0xF_F0000000. RAM at PA 0 is
        // empty, so the store only happens if the two instructions came from the PROM; the store
        // itself is a data access and goes to RAM (page 94).
        [Test]
        public void BootMode_FetchesFromThePromInSpaceF()
        {
            Sun4mMachine machine = NewSs20();
            machine.Step();
            machine.Step();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(bus.ReadPhysical32(0x100, 0), Is.EqualTo(0x1234_5400u));
        }

        // The bridge module ID register at PA 0xF_E0002000 and the IOMMU control register at
        // 0xF_E0000000: IMPL 1, VER 1 on the SS20 (kernel.org prtconfs "ss20": iommu
        // implementation 1, version 1; NYC*BUG dmesgd 6966, OBP 2.25: "version 0x1/0x1").
        [Test]
        public void Bridge_IsAtItsSs20Address()
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)NewSs20().Bus;
            Assert.That(bus.ReadPhysical32(0xE000_2000u, 0xF), Is.EqualTo(8u));
            Assert.That(bus.ReadPhysical32(0xE000_0000u, 0xF), Is.EqualTo(0x1100_0000u));
        }

        // The SS10 IOMMU control register: IMPL 0, VER 3 (kernel.org prtconfs "ss10": iommu
        // implementation 0, version 3; NetBSD 1.2 on an SS10, port-sparc 1997-01-31: "version 3/0").
        [Test]
        public void Bridge_Ss10_IommuIsImpl0Ver3()
        {
            Sun4mMachine machine = new Sun4mMachine("ss10", new byte[1024 * 1024]);
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(bus.ReadPhysical32(0xE000_0000u, 0xF), Is.EqualTo(0x0300_0000u));
        }

        // Viking manual 4.4.3 (page 58): "The PSR.IMPL ... is always set to 0x4. The PSR.VER ... is
        // set to 0x0." Table 4-1 (page 53) says Ver = 4, Impl = 0 instead; the real machines side
        // with 4.4.3: the prtconfs "ss20" cpu node has psr-implementation 4, psr-version 0, and a
        // real SS10 under NetBSD names its CPU "TMS390Z50 v0 or TMS390Z55", the NetBSD cpu.c entry
        // for PSR IMPL 4, VER 0.
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void Psr_IsImpl4Ver0(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId, new byte[1024 * 1024]);
            machine.Reset();
            Assert.That(machine.Sparc.State.PSR & (CpuState.PSR_IMPL | CpuState.PSR_VER), Is.EqualTo(0x4000_0000u));
        }

        // The IDPROM of a real SS10 and a real SS20 (kernel.org prtconfs, files ss10 and ss20:
        // idprom 01720800...) has format 1 and machine type 0x72, at NVRAM offset 0x1FD8.
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void Idprom_HasMachineType72(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId, new byte[1024 * 1024]);
            Assert.That(machine.Nvram.NvramData[0x1FD8], Is.EqualTo((byte)0x01));
            Assert.That(machine.Nvram.NvramData[0x1FD9], Is.EqualTo((byte)0x72));
        }

        // NCR89C105 manual page 6-35: the system control register at chip offset 1F0 0000;
        // RS and WD read 0 after a power-on reset.
        [Test]
        public void SystemControl_IsAtItsSs20Address()
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)NewSs20().Bus;
            Assert.That(bus.ReadPhysical32(0xF1F0_0000u, 0xF), Is.EqualTo(0u));
        }

        // The DMA2 part in SBus slot 15 (kernel.org prtconfs "ss20": espdma 0xF.00400000, esp
        // 0xF.00800000, ledma 0xF.00400010, le 0xF.00C00000, slot 15 = PA 0xE_F0000000). The real
        // logs print "dma0 ... rev 2": D_DEV_ID 1010, the DMA2, in bits 31:28 of D_CSR.
        [Test]
        public void Dma2_IsInSbusSlot15()
        {
            Sun4mMachine machine = NewSs20();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(bus.ReadPhysical32(0xF040_0000u, 0xE) >> 28, Is.EqualTo(0xAu), "D_CSR device ID");
            Assert.DoesNotThrow(() => bus.ReadPhysical32(0xF040_0010u, 0xE), "E_CSR");
            Assert.DoesNotThrow(() => bus.ReadPhysical(0xF080_0010u, 0xE), "ESP status");
            Assert.That(machine.EspBoard!.ClockHz, Is.EqualTo(40_000_000), "esp clock-frequency 0x02625A00");
        }

        // The counters, interrupt registers and floppy controller at their obio offsets
        // (prtconfs "ss20": counter 0x300000 / 0x310000, interrupt 0x400000 / 0x410000, fdtwo
        // 0x700000), not at the NCR89C105 offsets of the LX (counters at 0x1D00000).
        [Test]
        public void Slavio_IsAtItsObioAddresses()
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)NewSs20().Bus;
            Assert.DoesNotThrow(() => bus.ReadPhysical32(0xF130_0004u, 0xF), "processor counter");
            Assert.DoesNotThrow(() => bus.ReadPhysical32(0xF131_0004u, 0xF), "system counter");
            Assert.DoesNotThrow(() => bus.ReadPhysical32(0xF140_0000u, 0xF), "processor interrupt pending");
            Assert.DoesNotThrow(() => bus.ReadPhysical32(0xF141_0000u, 0xF), "system interrupt pending");
            Assert.DoesNotThrow(() => bus.ReadPhysical(0xF170_0002u, 0xF), "82077 DOR");
            Assert.Throws<NotSupportedException>(() => bus.ReadPhysical32(0xF1D0_0004u, 0xF), "the LX counter offset");
        }

        // SR written to the system control register resets the board once the store is done
        // (NCR89C105 page 6-35): the CPU is back at PC 0 in boot mode, and RS reads 1.
        // PROM: sethi %hi(0xF1F00000), %g1 ; mov 1, %g2 ; sta %g2, [%g1] 0x2F
        [Test]
        public void SoftwareReset_RestartsAtZero_AndSetsRs()
        {
            byte[] prom = new byte[1024 * 1024];
            WriteWord(prom, 0, 0x033C_7C00u);
            WriteWord(prom, 4, 0x8410_2001u);
            WriteWord(prom, 8, 0xC4A0_45E0u);
            Sun4mMachine machine = new Sun4mMachine("ss20", prom);
            machine.Reset();
            machine.Step();
            machine.Step();
            machine.Step();
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0u));
            Assert.That(machine.Sparc.State.NPC, Is.EqualTo(4u));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(bus.ReadPhysical32(0xF1F0_0000u, 0xF) & 0x2u, Is.EqualTo(0x2u), "RS");
        }

        // A machine running the given instructions from PROM offset 0.
        private static Sun4mMachine NewSs20Running(params uint[] words)
        {
            byte[] prom = new byte[1024 * 1024];
            for (int i = 0; i < words.Length; i++)
            {
                WriteWord(prom, i * 4, words[i]);
            }
            Sun4mMachine machine = new Sun4mMachine("ss20", prom);
            machine.Reset();
            return machine;
        }

        // What the machine writes in its log while it does one thing.
        internal static string LogOf(TestDelegate action)
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            Logger.LogMessage collect = message => text.AppendLine(message.LogMessage);
            Logger.LogDestination before = Logger.GetDestination();
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.OnLogDebugMessage += collect;
            try
            {
                action();
            }
            finally
            {
                Logger.OnLogDebugMessage -= collect;
                Logger.SetDestination(before);
            }
            return text.ToString();
        }

        // The type of the last trap (TBR bits 11:4).
        private static uint TrapType(Sun4mMachine machine) => (machine.Sparc.State.TBR >> 4) & 0xFFu;

        // data_access_exception, and MFSR.CS and FT 5 (pages 100 to 105).
        private static void AssertControlSpaceError(Sun4mMachine machine)
        {
            Assert.That(TrapType(machine), Is.EqualTo(0x09u));
            Assert.That(machine.Sparc.State.AsiRead!(0x300u, 4, 4) & 0x1_0000u, Is.EqualTo(0x1_0000u), "MFSR.CS");
        }

        // 4.7.6.1 / 4.8.6.1: a word store with ASI 0x36 or 0x37 is a flash clear and goes on;
        // the PROM clears both caches this way (offset 0x3D27C). Then st %g1, [0x100] runs.
        // sta %g0, [%g0] 0x36 ; sta %g0, [%g0] 0x37 ; mov 0x55, %g1 ; st %g1, [%g0 + 0x100]
        [Test]
        public void CacheFlashClear_WordStore_Runs()
        {
            Sun4mMachine machine = NewSs20Running(0xC0A0_06C0u, 0xC0A0_06E0u, 0x8210_2055u, StoreG1At0x100);
            for (int i = 0; i < 4; i++)
            {
                machine.Step();
            }
            Assert.That(((SystemBus.SystemBus)machine.Bus).ReadPhysical32(0x100, 0), Is.EqualTo(0x55u));
        }

        // Any size but a word takes a data_access_exception with MFSR.CS (bit 16), a control space
        // error (page 100); it stopped the run before that trap was built.
        // stba %g0, [%g0] 0x36
        [Test]
        public void CacheFlashClear_ByteStore_TakesTheControlSpaceTrap()
        {
            Sun4mMachine machine = NewSs20Running(0xC0A8_06C0u);
            machine.Sparc.State.PSR |= CpuState.PSR_ET;
            machine.Step();
            AssertControlSpaceError(machine);
        }

        // 4.8.6.2: an STDA to ASI 0x0E writes a data cache Ptag, an LDDA reads it back.
        // sethi %hi(0x80000000), %g1   ! T = 2 (Ptag), line 0, set 0
        // sethi %hi(0x01000000), %g2   ! Valid
        // sethi %hi(0x00123400), %g3   ! Paddr
        // stda %g2, [%g1] 0x0E ; ldda [%g1] 0x0E, %g4
        // st %g4, [%g0 + 0x100] ; st %g5, [%g0 + 0x104]
        [Test]
        public void DataCacheTag_StdaThenLdda_RoundTrips()
        {
            Sun4mMachine machine = NewSs20Running(
                0x0320_0000u, 0x0500_4000u, 0x0700_048Du, 0xC4B8_41C0u, 0xC898_41C0u, 0xC820_2100u, 0xCA20_2104u);
            for (int i = 0; i < 7; i++)
            {
                machine.Step();
            }
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(bus.ReadPhysical32(0x100, 0), Is.EqualTo(0x0100_0000u), "Valid");
            Assert.That(bus.ReadPhysical32(0x104, 0), Is.EqualTo(0x0012_3400u), "Paddr");
        }

        // Table 4-19 (page 134): the cache tag space takes doublewords only; a word STA is a control
        // space error.
        // sethi %hi(0x80000000), %g1 ; sta %g2, [%g1] 0x0E
        [Test]
        public void DataCacheTag_WordStore_TakesTheControlSpaceTrap()
        {
            Sun4mMachine machine = NewSs20Running(0x0320_0000u, 0xC4A0_41C0u);
            machine.Sparc.State.PSR |= CpuState.PSR_ET;
            machine.Step();
            machine.Step();
            AssertControlSpaceError(machine);
        }

        // Pages 68 and 74: after power-on the tags are undefined. Reading one that nothing has set
        // gives 0 and goes on, and the log says that the value is not known. (It stopped the run, but
        // a program that looks into a test space must not end the emulator.)
        // sethi %hi(0x80000000), %g1 ; ldda [%g1] 0x0E, %g4
        [Test]
        public void DataCacheTag_ReadBeforeSet_IsLogged_AndGoesOn()
        {
            Sun4mMachine machine = NewSs20Running(0x0320_0000u, 0xC898_41C0u);
            machine.Step();
            string log = LogOf(machine.Step);
            Assert.That(log, Does.Contain("ASI 0x0E").Or.Contain("undefined"));
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(8u));
            Assert.That(TrapType(machine), Is.EqualTo(0u));
        }

        // 4.14.4.5: the ACTION register at ASI 0x4C keeps what is stored.
        // mov 0x100, %g1 ; sta %g1, [%g0] 0x4C ; lda [%g0] 0x4C, %g2 ; st %g2, [%g0 + 0x100]
        [Test]
        public void ActionRegister_StoreThenLoad()
        {
            Sun4mMachine machine = NewSs20Running(0x8210_2100u, 0xC2A0_0980u, 0xC480_0980u, 0xC420_2100u);
            for (int i = 0; i < 4; i++)
            {
                machine.Step();
            }
            Assert.That(((SystemBus.SystemBus)machine.Bus).ReadPhysical32(0x100, 0), Is.EqualTo(0x100u));
        }

        // MCNTL.DE (bit 8) turns the data cache on (4.8, page 74); the cached path
        // (SuperSparcCachePath) reads it on every access, so the store runs and reads back.
        // BT stays set so the fetches still come from the PROM. With AC = 0 and the MMU off nothing
        // is cacheable (Table 4-7), so the last store reaches memory.
        // sethi %hi(0x2000), %g1 ; or %g1, 0x100, %g1 ; sta %g1, [%g0] 4 ; lda [%g0] 4, %g2 ;
        // st %g2, [%g0 + 0x100]
        [Test]
        public void McntlDataCacheEnable_Runs()
        {
            Sun4mMachine machine = NewSs20Running(0x0300_0008u, 0x8210_6100u, 0xC2A0_0080u, 0xC480_0080u, 0xC420_2100u);
            for (int i = 0; i < 5; i++)
            {
                machine.Step();
            }
            Assert.That(((SystemBus.SystemBus)machine.Bus).ReadPhysical32(0x100, 0) & 0x2100u, Is.EqualTo(0x2100u));
        }

        // 4.11.7.2: demap type 4 is entire; types 5 to 7 are reserved, and the manual does
        // not say what they do: they do nothing, and the log says so.
        // mov 0x400, %g1 ; sta %g0, [%g1] 3 ; mov 0x500, %g1 ; sta %g0, [%g1] 3
        [Test]
        public void Demap_Entire_Runs_Reserved_IsLogged_AndGoesOn()
        {
            Sun4mMachine machine = NewSs20Running(0x8210_2400u, 0xC0A0_4060u, 0x8210_2500u, 0xC0A0_4060u);
            machine.Sparc.State.PSR |= CpuState.PSR_ET;
            machine.Step();
            machine.Step();
            machine.Step();
            string log = LogOf(machine.Step);
            Assert.That(log, Does.Contain("reserved type"));
            Assert.That(machine.Sparc.State.PC, Is.EqualTo(16u));
            Assert.That(TrapType(machine), Is.EqualTo(0u));
        }

        // The ECC memory controller at PA 0xF_00000000 (eccmemctl reg in the real prtconfs): the
        // SS20 has the SMC (IMPL 2), the SS10 the EMC (IMPL 1); VER 0, and bits 9:2 set after
        // power-on, as the PROM's "EMC/SMC Control Regs Tests" expects (OBP 2.25, offset 0x93E0).
        [TestCase("ss20", 0x2000_03FCu)]
        [TestCase("ss10", 0x1000_03FCu)]
        public void MemoryController_Enable_CarriesItsImpl(string config, uint expected)
        {
            Sun4mMachine machine = new Sun4mMachine(config, new byte[1024 * 1024]);
            machine.Reset();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(bus.ReadPhysical32(0x0000_0000u, 0xF), Is.EqualTo(expected));
        }

        // The PROM's first memory-controller access (PROM offset 0x55E90): the word 0x20A0 to the
        // memory delay register, which then reads back.
        [Test]
        public void MemoryController_Delay_ReadsBackOnTheBus()
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)NewSs20().Bus;
            bus.WritePhysical32(0x0000_0004u, 0xF, 0x20A0u);
            Assert.That(bus.ReadPhysical32(0x0000_0004u, 0xF), Is.EqualTo(0x20A0u));
        }

        // The 64 MB of the SS20 sit in slot 0; the slots above are empty and the second window of
        // every slot (slot + 0x80000000, a VSIMM's registers) has nothing in it: a read gives 0 and
        // a write is lost, without an error (see SunEccMemoryEmptySlots). RAM in slot 0 still keeps
        // what is written.
        [Test]
        public void EmptySlots_And_SecondWindows_ReadZero_RamStillWorks()
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)NewSs20().Bus;
            bus.WritePhysical32(0x1C00_0000u, 0, 0x5555_5555u);
            Assert.That(bus.ReadPhysical32(0x1C00_0000u, 0), Is.EqualTo(0u), "slot 7 is empty");
            bus.WritePhysical(0x9C00_1000u, 0, 0xA0);
            Assert.That(bus.ReadPhysical(0x9C00_1000u, 0), Is.EqualTo(0), "slot 7 second window");
            Assert.That(bus.ReadPhysical(0x8000_1000u, 0), Is.EqualTo(0), "slot 0 second window");
            bus.WritePhysical32(0x03FF_FFF0u, 0, 0xDEAD_BEEFu);
            Assert.That(bus.ReadPhysical32(0x03FF_FFF0u, 0), Is.EqualTo(0xDEAD_BEEFu), "top of RAM");
        }

        // The SLAVIO power register (AUX2) at PA 0xF_F1A01000: the obio "power" node at 0xa01000
        // in the real prtconfs. Bits 7:6 and 4 read 0 (NCR89C105 Figure 6-22).
        [Test]
        public void Aux2_IsAtTheObioPowerAddress()
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)NewSs20().Bus;
            Assert.That(bus.ReadPhysical(0xF1A0_1000u, 0xF) & 0xD0, Is.EqualTo(0));
        }

        // The SX at PA 0xF_80000000 is on the SS20 only (the SUNW,sx node of the SS20 prtconf; the
        // SS10 has none): its soft reset write is accepted on the SS20 and stops the run on the SS10.
        [Test]
        public void Sx_IsOnTheSs20Only()
        {
            SystemBus.SystemBus ss20 = (SystemBus.SystemBus)NewSs20().Bus;
            Assert.DoesNotThrow(() => ss20.WritePhysical32(0x8000_0030u, 0xF, 0));
            Sun4mMachine ss10 = new Sun4mMachine("ss10", new byte[1024 * 1024]);
            ss10.Reset();
            SystemBus.SystemBus ss10Bus = (SystemBus.SystemBus)ss10.Bus;
            Assert.Throws<NotSupportedException>(() => ss10Bus.WritePhysical32(0x8000_0030u, 0xF, 0));
        }

        // The on-board DBRI ("SUNW,DBRIe" in the real prtconfs): SS20 in SBus slot 14, REG0 at
        // slot + 0x10000 and the ID code (its FCode, first byte 0xFD) at slot + 0x1000, where the
        // SS20 PROM reads it; SS10 in slot 15, REG0 at 0x08010000 and the ID code at 0x08000000,
        // where the SS10 PROM reads it. Both PROMs then name the node SUNW,DBRIe on ttya.
        [TestCase("ss20", 0xE001_0000u, 0xE000_1000u)]
        [TestCase("ss10", 0xF801_0000u, 0xF800_0000u)]
        public void Dbri_IsWhereThePromLooks(string config, uint reg0, uint idCode)
        {
            Sun4mMachine machine = new Sun4mMachine(config, new byte[1024 * 1024]);
            machine.Reset();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(bus.ReadPhysical(idCode, 0xE), Is.EqualTo(0xFD), "FCode start byte");
            Assert.That(bus.ReadPhysical(idCode + 10, 0xE), Is.EqualTo((byte)'S'), "first letter of SUNW,DBRIe");
            Assert.DoesNotThrow(() => bus.ReadPhysical32(reg0, 0xE), "REG0");
        }

        // The counter node of the real machines lists four sets of processor counter registers, also
        // with one processor fitted. Each is its own: the PROM's power-on test writes 0 to those of
        // processors 1 to 3.
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void TheCountersOfTheOtherProcessors_AreThere_EachOnItsOwn(string config)
        {
            Sun4mMachine machine = new Sun4mMachine(config, new byte[1024 * 1024]);
            machine.Reset();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            for (uint cpu = 0; cpu < 4; cpu++)
            {
                bus.WritePhysical32(0xF130_0000u + (cpu * 0x1000u), 0xF, (cpu + 1) * 0x10_0000u);
            }
            for (uint cpu = 0; cpu < 4; cpu++)
            {
                Assert.That(bus.ReadPhysical32(0xF130_0000u + (cpu * 0x1000u), 0xF), Is.EqualTo((cpu + 1) * 0x10_0000u));
            }

            // They count machine time: 0x200 for every 500 ns.
            uint before = bus.ReadPhysical32(0xF130_3004u, 0xF);
            for (int i = 0; i < 1000; i++) machine.Step();
            Assert.That(bus.ReadPhysical32(0xF130_3004u, 0xF), Is.GreaterThan(before));
        }

        // The PROMs look for a card in slots 0 to 3 with a byte load. An empty slot times out on the
        // SBus (SBus Specification B.0, page 74), and the SuperSPARC takes a data access exception
        // with MFSR.TO, FT 5, AT 1 and the address in the MFAR (Sun 800-4510-02, pages 99 to 105, 117
        // and 199).
        [TestCase("ss10", 0)]
        [TestCase("ss10", 3)]
        [TestCase("ss20", 0)]
        [TestCase("ss20", 2)]
        public void ALoadFromAnEmptyCardSlot_TakesTheBusTimeoutTrap(string config, int slot)
        {
            Sun4mMachine machine = new Sun4mMachine(config, new byte[1024 * 1024]);
            machine.Reset();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;

            // Two 16 MB pages from the level 1 table: VA 0 is RAM, VA 0x01000000 the slot.
            bus.WritePhysical32(0x1000u, 0, 0x0000_2000u >> 4 | 1u);
            bus.WritePhysical32(0x2000u, 0, 0x0000_000Eu);
            bus.WritePhysical32(0x2004u, 0, 0xE000_000Eu | ((uint)slot << 24));
            // sethi %hi(0x01000000), %g1 and ldub [%g1], %g2, at 0x4000.
            bus.WritePhysical32(0x4000u, 0, 0x0300_4000u);
            bus.WritePhysical32(0x4004u, 0, 0xC408_4000u);

            SPARCCpu cpu = machine.Sparc;
            cpu.State.AsiWrite!(0x100u, 4, 4, 0x1000u >> 4);
            cpu.State.AsiWrite!(0x000u, 4, 4, 1u);
            cpu.State.PSR |= CpuState.PSR_S | CpuState.PSR_ET;
            cpu.State.TBR = 0;
            cpu.State.PC = 0x4000u;
            cpu.State.NPC = 0x4004u;
            machine.Step();
            machine.Step();

            Assert.That((cpu.State.TBR >> 4) & 0xFFu, Is.EqualTo(0x09u), "data_access_exception");
            Assert.That(cpu.State.AsiRead!(0x400u, 4, 4), Is.EqualTo(0x0100_0000u), "MFAR");
            Assert.That(cpu.State.AsiRead!(0x300u, 4, 4), Is.EqualTo(0x836u), "MFSR");
        }

        // The internal ID register of the DMA2 (NCR89C100, page 3-12): a word, a halfword and a byte, and
        // a store that changes nothing (PROM offset 0x7280).
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void Dma2Id_IsAtTheStartOfSlot15(string config)
        {
            Sun4mMachine machine = new Sun4mMachine(config, new byte[1024 * 1024]);
            machine.Reset();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical32(0xF000_0000u, 0xE, 0);
            Assert.That(bus.ReadPhysical32(0xF000_0000u, 0xE), Is.EqualTo(0xFE81_0103u));
            Assert.That(bus.ReadPhysical16(0xF000_0002u, 0xE), Is.EqualTo(0x0103));
            Assert.That(bus.ReadPhysical(0xF000_0001u, 0xE), Is.EqualTo(0x81));
        }

        // A byte store to a register on the DMA2 gets an SBus error (NCR89C100, page 3-11): the
        // processor goes on, D_SLAVE_ERR is set, and the bridge has it in its AFSR and AFAR with the
        // level 15 interrupt (PROM offset 0x7374). Writing D_SLAVE_ERR clears it.
        [Test]
        public void AByteStoreToADma2Register_IsRecordedByTheBridge()
        {
            Sun4mMachine machine = NewSs20();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;

            machine.Sparc.State.AsiWrite!(0xF040_0004u, 0x2E, 1, 0);

            Assert.That(TrapType(machine), Is.EqualTo(0u), "no trap");
            Assert.That(bus.ReadPhysical32(0xF040_0000u, 0xE) & 0x40u, Is.EqualTo(0x40u), "D_SLAVE_ERR");
            Assert.That(bus.ReadPhysical32(0xE000_1000u, 0xF), Is.EqualTo(0x9180_420Eu), "AFSR");
            Assert.That(bus.ReadPhysical32(0xE000_1004u, 0xF), Is.EqualTo(0xF040_0004u), "AFAR");
            Assert.That(bus.ReadPhysical32(0xF141_0000u, 0xF) & (1u << 29), Is.EqualTo(1u << 29), "system interrupt pending, I");

            bus.WritePhysical32(0xF040_0000u, 0xE, 0x40);
            Assert.That(bus.ReadPhysical32(0xF040_0000u, 0xE) & 0x40u, Is.EqualTo(0u));
        }

        // Nothing at the address, by the processor: the PROM's timeout tests (offsets 0xF9B0, 0xFAD8 and
        // 0xFCD8). A load traps, with a time-out in memory and on the SBus and a bus error on the EBus.
        [TestCase(0x2000_0000u, 0x20, 0x836u)]
        [TestCase(0xF170_0300u, 0x2F, 0x436u)]
        [TestCase(0x0000_0010u, 0x2E, 0x836u)]
        public void ALoadNothingAnswers_Traps(uint address, int asi, uint mfsr)
        {
            Sun4mMachine machine = new Sun4mMachine("ss10", new byte[1024 * 1024]);
            machine.Reset();
            machine.Sparc.State.PSR |= CpuState.PSR_ET;
            machine.Sparc.State.TBR = 0;

            machine.Sparc.State.AsiRead!(address, asi, 4);

            Assert.That(TrapType(machine), Is.EqualTo(0x09u));
            Assert.That(machine.Sparc.State.AsiRead!(0x400u, 4, 4), Is.EqualTo(address), "MFAR");
            Assert.That(machine.Sparc.State.AsiRead!(0x300u, 4, 4) & ~0x300u, Is.EqualTo(mfsr), "MFSR");
        }

        // The same for a store: the bridge records it, and only one to memory traps (the store buffer is
        // off).
        [TestCase(0x2000_1020u, 0x20, true)]
        [TestCase(0xF110_0060u, 0x2F, false)]
        [TestCase(0x0000_0E00u, 0x2E, false)]
        public void AStoreNothingAnswers(uint address, int asi, bool traps)
        {
            Sun4mMachine machine = new Sun4mMachine("ss10", new byte[1024 * 1024]);
            machine.Reset();
            machine.Sparc.State.PSR |= CpuState.PSR_ET;
            machine.Sparc.State.TBR = 0;

            machine.Sparc.State.AsiWrite!(address, asi, 4, 0);

            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(TrapType(machine), Is.EqualTo(traps ? 0x09u : 0u));
            Assert.That(bus.ReadPhysical32(0xE000_1000u, 0xF) >> 31, Is.EqualTo(traps ? 0u : 1u), "AFSR ERR");
            Assert.That(bus.ReadPhysical32(0xE000_1004u, 0xF), Is.EqualTo(traps ? 0u : address), "AFAR");
        }

        // The IOMMU on with a 16 MB window and its table at PA 0x00100000: DVMA page 0xFF001000 is
        // PA 0x20000000, where no memory is; page 0xFF002000 is PA 0x00200000, which is memory; the
        // entries after them are not valid.
        private static SystemBus.SystemBus MapAMissingPage(Sun4mMachine machine)
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical32(0x0010_0004u, 0, 0x0200_0006u);
            bus.WritePhysical32(0x0010_0008u, 0, 0x0002_0006u);
            bus.WritePhysical32(0x0010_000Cu, 0, 0);
            bus.WritePhysical32(0xE000_0004u, 0xF, 0x0010_0000u >> 4);
            bus.WritePhysical32(0xE000_0000u, 0xF, 1);
            return bus;
        }

        // DVMA to an address where nothing is: the SCSI gets an error, the machine runs on and says
        // so in its log once.
        [TestCase(0xFF00_1000u)]
        [TestCase(0xFF00_3000u)]
        public void DvmaNothingAnswers_IsAnErrorForTheDevice(uint dvma)
        {
            Sun4mMachine machine = NewSs20();
            MapAMissingPage(machine);
            SunESPBoard esp = machine.EspBoard!;

            string log = LogOf(() =>
            {
                Assert.That(esp.DmaRead!(dvma, out _), Is.False);
                Assert.That(esp.DmaWrite!(dvma, 0x55), Is.False);
            });

            Assert.That(log.Split("a DVMA ").Length, Is.EqualTo(2), log);
            Assert.That(TrapType(machine), Is.EqualTo(0u));
            Assert.That(esp.DmaWrite!(0xFF00_2010u, 0x55), Is.True, "memory still answers");
            Assert.That(esp.DmaRead!(0xFF00_2010u, out byte value), Is.True);
            Assert.That(value, Is.EqualTo(0x55));
        }

        // The Ethernet reads its initialization block from an address where nothing is, inside the
        // processor's own store to CSR0: the processor takes no trap, DMA2 sets E_ERR_PEND (NCR89C100
        // page 3-15) and the LANCE times out with MERR (Am79C90 data sheet 17881B, page 21).
        [Test]
        public void EthernetDvmaNothingAnswers_IsMerr_AndNoTrap()
        {
            Sun4mMachine machine = NewSs20();
            SystemBus.SystemBus bus = MapAMissingPage(machine);
            uint lance = Sun4mDma2Addresses.Ss10Ss20SlotF.Lance;
            bus.WritePhysical16(lance + 2, 0xE, 1);
            bus.WritePhysical16(lance, 0xE, 0x1000);
            bus.WritePhysical16(lance + 2, 0xE, 2);
            bus.WritePhysical16(lance, 0xE, 0);
            bus.WritePhysical16(lance + 2, 0xE, 0);

            machine.Sparc.State.AsiWrite!(lance, 0x2E, 2, 0x0041);

            Assert.That(TrapType(machine), Is.EqualTo(0u), "no trap");
            Assert.That(bus.ReadPhysical16(lance, 0xE), Is.EqualTo(0x88C1), "CSR0: ERR, MERR, INTR, INEA, INIT");
            Assert.That(bus.ReadPhysical32(Sun4mDma2Addresses.Ss10Ss20SlotF.EnetChannel, 0xE) & 2u, Is.EqualTo(2u), "E_ERR_PEND");
        }

        // The store buffer on (MCNTL.SB, with BT as after the reset), %g1 = 0x245A, %g2 = 0x20000000,
        // where no memory is, and then one store; the no-operation after it is at 0x14.
        private static Sun4mMachine RunAStoreToNothing(uint store, bool trapsEnabled)
        {
            Sun4mMachine machine = NewSs20Running(0x0300_0009u, 0xC2A0_0080u, 0x8210_605Au, 0x0508_0000u, store,
                0x0100_0000u, 0x0100_0000u, 0x0100_0000u);
            if (trapsEnabled)
            {
                machine.Sparc.State.PSR |= CpuState.PSR_ET;
            }
            for (int i = 0; i < 5; i++)
            {
                machine.Step();
            }
            return machine;
        }

        // 4.12.5 (pages 110-111): a buffered store that fails is a data_store_error, trap 0x2B, after the
        // store has finished; the buffer is off and holds the store, MFSR.SB is set.
        [TestCase(0xC220_A008u, 0x1A0u, 0x2000_0008u, 0x0000_245Au, 0u)]
        [TestCase(0xC230_A00Eu, 0x190u, 0x2000_000Eu, 0u, 0x0000_245Au)]
        [TestCase(0xC228_A009u, 0x180u, 0x2000_0009u, 0x005A_0000u, 0u)]
        [TestCase(0xC438_A008u, 0x1B0u, 0x2000_0008u, 0x2000_0000u, 0u)]
        public void AFailedBufferedStore_IsADataStoreError(uint store, uint tagHigh, uint tagLow, uint dataHigh, uint dataLow)
        {
            Sun4mMachine machine = RunAStoreToNothing(store, trapsEnabled: true);
            Assert.That(TrapType(machine), Is.EqualTo(0u), "not on the store itself");
            machine.Step();

            Assert.That(TrapType(machine), Is.EqualTo(0x2Bu));
            Assert.That(machine.Sparc.ReadIntegerRegister(17), Is.EqualTo(0x14u), "%l1: the instruction after the store");
            Assert.That(machine.Sparc.State.HaltedFlag, Is.EqualTo(0));
            AsiReadHandlerCheck(machine, 0x000, 0x04, 0x2800u);
            AsiReadHandlerCheck(machine, 0x300, 0x04, 0x8800u);
            AsiReadHandlerCheck(machine, 0x000, 0x32, 0x001u);
            AsiReadHandlerCheck(machine, 0x000, 0x30, tagHigh);
            AsiReadHandlerCheck(machine, 0x004, 0x30, tagLow);
            AsiReadHandlerCheck(machine, 0x000, 0x31, dataHigh);
            AsiReadHandlerCheck(machine, 0x004, 0x31, dataLow);
        }

        // One register of an alternate space; the size of the access is taken from an LDDA for the store
        // buffer's tags and data, which are doublewords.
        private static void AsiReadHandlerCheck(Sun4mMachine machine, uint address, int asi, uint expected)
        {
            uint instruction = machine.Sparc.State.IR;
            machine.Sparc.State.IR = asi == 0x30 || asi == 0x31 ? 0xC098_0000u : 0xC080_0000u;
            uint value = machine.Sparc.State.AsiRead!(address, asi, 4);
            machine.Sparc.State.IR = instruction;
            Assert.That(value, Is.EqualTo(expected), $"ASI 0x{asi:X2} address 0x{address:X}");
        }

        // Page 113: with traps off the error waits, ER shows it, and the trap comes when they are on.
        [Test]
        public void ADataStoreError_WaitsForTraps()
        {
            Sun4mMachine machine = RunAStoreToNothing(0xC220_A008u, trapsEnabled: false);
            machine.Step();
            Assert.That(TrapType(machine), Is.EqualTo(0u));
            Assert.That(machine.Sparc.State.HaltedFlag, Is.EqualTo(0));
            AsiReadHandlerCheck(machine, 0, 0x32, 0x041u);

            machine.Sparc.State.PSR |= CpuState.PSR_ET;
            machine.Step();

            Assert.That(TrapType(machine), Is.EqualTo(0x2Bu));
            Assert.That(machine.Sparc.ReadIntegerRegister(17), Is.EqualTo(0x18u));
            AsiReadHandlerCheck(machine, 0, 0x32, 0x001u);
        }

        // 4.12.4 (page 110): a store with an ASI does not go through the buffer, so it traps itself.
        // sta %g1, [%g2] 0x20
        [Test]
        public void AStoreAlternateToNothing_IsADataAccessException_WithTheBufferOn()
        {
            Sun4mMachine machine = RunAStoreToNothing(0xC2A0_8400u, trapsEnabled: true);
            Assert.That(TrapType(machine), Is.EqualTo(0x09u));
            Assert.That(machine.Sparc.ReadIntegerRegister(17), Is.EqualTo(0x10u), "%l1: the store");
        }

        // An SS20 whose data cache takes the bypass spaces as well (MCNTL.AC, 4.5.3, page 62), so that a
        // load or store with ASI 0x20 fills and writes back cache lines without page tables.
        private static void UseDataCacheWithoutPageTables(Sun4mMachine machine)
        {
            AsiStore(machine, 0x0000_0000u, 0x37, 0);
            AsiStore(machine, 0x8000_0000u, 0x37, 0);
            AsiStore(machine, 0x0000_0000u, 0x36, 0);
            AsiStore(machine, 0x8000_0000u, 0x36, 0);
            const uint BootMode = 1u << 13;
            const uint AlternateCacheable = 1u << 15;
            const uint DataCache = 1u << 8;
            AsiStore(machine, 0, 4, BootMode | AlternateCacheable | DataCache);
        }

        private static void AsiStore(Sun4mMachine machine, uint address, int asi, uint value)
        {
            machine.Sparc.State.IR = 0xC0A0_0000u;
            machine.Sparc.State.AsiWrite!(address, asi, 4, value);
        }

        private static uint AsiLoad(Sun4mMachine machine, uint address, int asi)
        {
            machine.Sparc.State.IR = 0xC080_0000u;
            return machine.Sparc.State.AsiRead!(address, asi, 4);
        }

        // A line comes from memory and goes back to it whole, with its words in order.
        [Test]
        public void ACacheLine_ComesFromMemory_AndGoesBack()
        {
            Sun4mMachine machine = NewSs20();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            for (uint i = 0; i < 8; i++)
            {
                bus.WritePhysical32(0x1000 + (i * 4), 0, 0x1020_3040u + i);
            }
            UseDataCacheWithoutPageTables(machine);

            for (uint i = 0; i < 8; i++)
            {
                Assert.That(AsiLoad(machine, 0x1000 + (i * 4), 0x20), Is.EqualTo(0x1020_3040u + i));
            }
            AsiStore(machine, 0x1008, 0x20, 0xCAFE_F00Du);
            Assert.That(bus.ReadPhysical32(0x1008, 0), Is.EqualTo(0x1020_3042u), "the store is still in the cache");

            // Four more lines of the same set: the changed one has to go.
            for (uint page = 2; page < 6; page++)
            {
                AsiLoad(machine, page << 12, 0x20);
            }
            for (uint i = 0; i < 8; i++)
            {
                Assert.That(bus.ReadPhysical32(0x1000 + (i * 4), 0), Is.EqualTo(i == 2 ? 0xCAFE_F00Du : 0x1020_3040u + i));
            }
        }

        // Somebody who records the bus sees each word of a line.
        [Test]
        public void ACacheLine_IsRecordedWordByWord()
        {
            Sun4mMachine machine = NewSs20();
            UseDataCacheWithoutPageTables(machine);
            WordCounter counter = new WordCounter();
            machine.Bus.MemoryStreamer = counter;

            AsiStore(machine, 0x1008, 0x20, 1);
            Assert.That(counter.Reads, Is.EqualTo(8), "the line of a store comes in first");
            Assert.That(counter.Writes, Is.Zero);
            for (uint page = 2; page < 6; page++)
            {
                AsiLoad(machine, page << 12, 0x20);
            }
            Assert.That(counter.Reads, Is.EqualTo(40));
            Assert.That(counter.Writes, Is.EqualTo(8), "the changed line went back");
        }

        // A line with a doubleword whose check bits are wrong is still checked by the memory controller.
        [Test]
        public void ACacheLine_WithAMemoryError_Traps()
        {
            Sun4mMachine machine = NewSs20();
            machine.Sparc.State.PSR |= CpuState.PSR_ET;
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            const uint EnableRegister = 0x00;
            const uint DiagnosticRegister = 0x18;
            bus.WritePhysical32(EnableRegister, 0xF, 1);
            // Two check bits wrong for a doubleword of zeros: an error that cannot be corrected.
            bus.WritePhysical32(DiagnosticRegister, 0xF, (1u << 10) | (uint)(SunEccMemoryController.CheckBits(0) ^ 0x03));
            AsiStore(machine, 0x1010, 0x20, 0);
            bus.WritePhysical32(DiagnosticRegister, 0xF, 0);
            UseDataCacheWithoutPageTables(machine);

            AsiLoad(machine, 0x1000, 0x20);

            Assert.That(TrapType(machine), Is.EqualTo(0x09u));
        }

        // Counts the 32-bit accesses of memory space 0.
        private sealed class WordCounter : IMemoryStreamer
        {
            public int Reads;
            public int Writes;

            public bool IsEnabled => true;

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
            {
            }

            public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space)
            {
                if (space != 0)
                {
                    return;
                }
                if (accessType == MemoryAccessType.Write)
                {
                    Writes++;
                }
                else
                {
                    Reads++;
                }
            }
        }

        // 4.3.5.4 and Table 4-3 (page 56): a word store to ASI 0x39 runs the self test, which ends with a
        // reset of the processor alone, and the status says which test ran until the reset pin is used.
        // or %g0, address, %g1 ; sta %g0, [%g1] 0x39
        [TestCase(0x000u, 1u)]
        [TestCase(0x100u, 2u)]
        public void SelfTest_ResetsTheProcessor_AndLeavesItsStatus(uint address, uint status)
        {
            Sun4mMachine machine = NewSs20Running(0x8210_2000u | address, 0xC0A0_4720u);
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical32(0xE000_1008u, 0xF, 0x000F_0000u);
            machine.Sparc.State.PSR |= CpuState.PSR_ET;
            machine.Sparc.State.AsiWrite!(0, 4, 4, 0x2100u);
            AsiReadHandlerCheck(machine, 0x100, 0x39, 0u);

            machine.Step();
            machine.Step();

            Assert.That(machine.Sparc.State.PC, Is.EqualTo(0u));
            Assert.That(machine.Sparc.State.PSR & CpuState.PSR_ET, Is.EqualTo(0u));
            AsiReadHandlerCheck(machine, 0, 0x04, 0x2800u);
            AsiReadHandlerCheck(machine, 0x100, 0x39, status);
            Assert.That(bus.ReadPhysical32(0xE000_1008u, 0xF), Is.EqualTo(0x000F_0000u), "the board does not see it");

            machine.Reset();
            AsiReadHandlerCheck(machine, 0x100, 0x39, 0u);
        }

        // Page 56: any address but 0 and 0x100 is a data_access_exception. The signature is not known, so
        // the log says so and the load gives 0.
        [Test]
        public void SelfTestSpace_OtherAddressesTrap_AndTheSignatureIsSaidToBeUnknown()
        {
            Sun4mMachine machine = NewSs20Running(0x8210_2004u, 0xC0A0_4720u);
            string log = LogOf(() => AsiReadHandlerCheck(machine, 0, 0x39, 0u));
            Assert.That(log, Does.Contain("signature"));
            machine.Sparc.State.PSR |= CpuState.PSR_ET;
            machine.Step();
            machine.Step();
            AssertControlSpaceError(machine);
        }

        // The interrupt node of the real machines lists four sets of processor interrupt registers, also
        // with one processor fitted; the PROM's power-on test uses those of its own only.
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void TheInterruptRegistersOfTheOtherProcessors_AreThere_EachOnItsOwn(string config)
        {
            Sun4mMachine machine = new Sun4mMachine(config, new byte[1024 * 1024]);
            machine.Reset();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical32(0xF140_2008u, 0xF, 1u << 20);
            for (uint cpu = 0; cpu < 4; cpu++)
            {
                uint pending = bus.ReadPhysical32(0xF140_0000u + (cpu * 0x1000u), 0xF);
                Assert.That((pending >> 20) & 1u, Is.EqualTo(cpu == 2 ? 1u : 0u), $"soft interrupt 4 of processor {cpu}");
            }
        }

        // A reset takes the level off the processor's interrupt pins, so the same interrupt is seen again
        // after it.
        [Test]
        public void ASoftInterrupt_IsTaken_BeforeAndAfterAReset()
        {
            uint[] nops = new uint[64];
            Array.Fill(nops, 0x0100_0000u);
            Sun4mMachine machine = NewSs20Running(nops);
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            for (int start = 0; start < 2; start++)
            {
                machine.Reset();
                machine.Sparc.State.PSR = (machine.Sparc.State.PSR & ~CpuState.PSR_PIL) | CpuState.PSR_ET;
                bus.WritePhysical32(0xF140_0008u, 0xF, 1u << 20);
                for (int i = 0; i < 4 && TrapType(machine) == 0; i++)
                {
                    machine.Step();
                }
                Assert.That(TrapType(machine), Is.EqualTo(0x14u), $"level 4, start {start}");
            }
        }

        // The boot PROM is one byte wide: the four bytes of an instruction take 44 SBus clocks
        // (11 each), which are 88 processor clocks at 50 and 25 MHz.
        [Test]
        public void AFetchFromTheProm_TakesItsByteCycles()
        {
            Sun4mMachine machine = NewSs20();
            long before = machine.DeviceScheduler!.CurrentTick;
            machine.Step();
            Assert.That(machine.DeviceScheduler!.CurrentTick - before, Is.InRange(88, 92));
        }

        // Nothing is built in SBus slot 1 (no card), and this is not a CPU load: the access must stop the run, in every
        // space, not answer 0xFF.
        [Test]
        public void UnbuiltAddress_Throws_InAnySpace()
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)NewSs20().Bus;
            Assert.Throws<NotSupportedException>(() => bus.ReadPhysical32(0x1000_0000u, 0xE));
            Assert.Throws<NotSupportedException>(() => bus.ReadPhysical32(0x1000_0000u, 0x3));
        }
    }
}
