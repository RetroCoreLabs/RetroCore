//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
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

        // Any size but a word takes a data_access_exception on the chip, which is not raised here.
        // stba %g0, [%g0] 0x36
        [Test]
        public void CacheFlashClear_ByteStore_Throws()
        {
            Sun4mMachine machine = NewSs20Running(0xC0A8_06C0u);
            Assert.Throws<NotSupportedException>(() => machine.Step());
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

        // Table 4-19 (page 134): the cache tag space takes doublewords only; a word STA is a
        // data_access_exception on the chip, which stops the run here.
        // sethi %hi(0x80000000), %g1 ; sta %g2, [%g1] 0x0E
        [Test]
        public void DataCacheTag_WordStore_Throws()
        {
            Sun4mMachine machine = NewSs20Running(0x0320_0000u, 0xC4A0_41C0u);
            machine.Step();
            Assert.Throws<NotSupportedException>(() => machine.Step());
        }

        // Pages 68 and 74: after power-on the tags are undefined, so reading one that nothing has
        // set stops the run instead of answering a made-up value.
        // sethi %hi(0x80000000), %g1 ; ldda [%g1] 0x0E, %g4
        [Test]
        public void DataCacheTag_ReadBeforeSet_Throws()
        {
            Sun4mMachine machine = NewSs20Running(0x0320_0000u, 0xC898_41C0u);
            machine.Step();
            Assert.Throws<NotSupportedException>(() => machine.Step());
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

        // 4.11.7.2: demap type 4 (entire) is built; types 5 to 7 are reserved and stop the run.
        // mov 0x400, %g1 ; sta %g0, [%g1] 3 ; mov 0x500, %g1 ; sta %g0, [%g1] 3
        [Test]
        public void Demap_Entire_Runs_Reserved_Throws()
        {
            Sun4mMachine machine = NewSs20Running(0x8210_2400u, 0xC0A0_4060u, 0x8210_2500u, 0xC0A0_4060u);
            machine.Step();
            machine.Step();
            machine.Step();
            Assert.Throws<NotSupportedException>(() => machine.Step());
        }

        // The ECC memory controller at PA 0xF_00000000 (eccmemctl reg in the real prtconfs): the
        // SS20 has the SMC (IMPL 2), the SS10 the EMC (IMPL 1); VER 0, nothing else set after
        // power-on (IMPL values NOT confirmed by a Sun document).
        [TestCase("ss20", 0x2000_0000u)]
        [TestCase("ss10", 0x1000_0000u)]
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
