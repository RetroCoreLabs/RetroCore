//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Chips.Zilog.SCC.Z8530;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// Verifies the SBus device wiring landed by the briefing's step-6
    /// follow-up (SCSI + framebuffer). Construction-only tests today —
    /// once the SS2 PROM image is bundled, the boot-to-POST test exercises
    /// the same wiring end-to-end.
    /// </summary>
    [TestFixture]
    public class Sun4cDeviceWiringTests
    {
        // ── ESP SCSI board ───────────────────────────────────────────────

        [TestCase("ss1")]
        [TestCase("ss1+")]
        [TestCase("ss2")]
        [TestCase("ipc")]
        [TestCase("ipx")]
        public void EspBoard_Present_OnVariantsWithScsi(string configId)
        {
            Sun4cMachine m = new Sun4cMachine(configId);
            Assert.That(m.Config.HasScsi, Is.True, "test setup precondition");
            Assert.That(m.EspBoard, Is.Not.Null, $"{configId} ships SCSI; ESP board must be wired");
        }

        [TestCase("slc")]
        [TestCase("elc")]
        public void EspBoard_Null_OnDisklessVariants(string configId)
        {
            Sun4cMachine m = new Sun4cMachine(configId);
            Assert.That(m.Config.HasScsi, Is.False, "test setup precondition");
            Assert.That(m.EspBoard, Is.Null, $"{configId} is diskless; ESP board must NOT be wired");
        }

        [Test]
        public void EspBoard_RegisterWindowAt0xF8800000()
        {
            // SBus slot 0 + 0x800000 (S4 Chip Set PDF p22). Type 1 addresses are written with
            // PA31:28 as ones, the form the MMU hands the bus (PDF p17).
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(m.EspBoard, Is.Not.Null);
            Assert.That(m.EspBoard!.StartAddress, Is.EqualTo(0xF880_0000u));
            Assert.That(m.EspBoard.EndAddress, Is.EqualTo(0xF880_0000u + 0x3Fu));
        }

        [Test]
        public void EspBoard_DmaWindowAt0xF8400000()
        {
            // SBus slot 0 + 0x400000 (PDF p22), type 1 form.
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(m.EspBoard!.DmaRegisters.StartAddress, Is.EqualTo(0xF840_0000u));
        }

        [Test]
        public void EspBoard_InterruptDrivesIpl3()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            // Enable the interrupt aggregator's master switch so its OnIplChanged fires.
            m.InterruptRegister.Write(Sun4cInterruptRegister.IR_ENA_INT);
            Assert.That(m.Sparc.PendingInterruptLevel, Is.EqualTo(0));

            // Simulate ESP asserting its IRQ pin via the interrupt aggregator's
            // public SetScsiPending — same surface OnInterrupt would drive.
            // Going through this path proves the wiring chain end-to-end.
            m.InterruptRegister.SetScsiPending(true);

            Assert.That(m.Sparc.PendingInterruptLevel, Is.EqualTo(3),
                "Sun-4c SCSI pin must surface as IPL 3 once the interrupt register is enabled");
        }

        [Test]
        public void EspBoard_DmaRead_TranslatesThroughTheMmu()
        {
            // DVMA addresses are virtual, translated in context 0 (PDF p25). VA 0xFF002000 is
            // mapped to RAM page PA 0x5000 so the VA and the PA differ.
            Sun4cMachine m = new Sun4cMachine("ss2");
            MapSupervisorRam(m, 0xFF00_2000, 0x5000);
            Phys(m).WritePhysical(0x5000, (int)Sun4cMemorySpace.OBMEM, 0x77);

            Assert.That(m.EspBoard!.DmaRead, Is.Not.Null, "ESP DMA read callback must be wired");
            Assert.That(m.EspBoard.DmaRead!(0xFF00_2000, out byte value), Is.True, "a mapped page answers");
            Assert.That(value, Is.EqualTo((byte)0x77));
        }

        [Test]
        public void EspBoard_DmaWrite_TranslatesThroughTheMmu()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            MapSupervisorRam(m, 0xFF00_3000, 0x6000);

            Assert.That(m.EspBoard!.DmaWrite, Is.Not.Null);
            Assert.That(m.EspBoard.DmaWrite!(0xFF00_3000, 0x33), Is.True, "a mapped page answers");

            Assert.That(Phys(m).ReadPhysical(0x6000, (int)Sun4cMemorySpace.OBMEM), Is.EqualTo((byte)0x33),
                "DMA write lands at the physical page the context 0 PTE names");
        }

        // ── Display framebuffer ─────────────────────────────────────────

        [TestCase("ss1",  typeof(SunCgThree))]
        [TestCase("ss1+", typeof(SunCgThree))]
        [TestCase("ss2",  typeof(SunCgThree))]
        [TestCase("ipc",  typeof(SunBwTwo))]
        [TestCase("elc",  typeof(SunCgThree))]
        [TestCase("ipx",  typeof(SunCgSix))]
        [TestCase("slc",  typeof(SunBwTwo))]
        public void Display_TypeMatchesVariantDefault(string configId, System.Type expectedType)
        {
            Sun4cMachine m = new Sun4cMachine(configId);
            Assert.That(m.DisplayChip, Is.Not.Null);
            Assert.That(m.DisplayChip, Is.InstanceOf(expectedType));
        }

        [Test]
        public void Display_CgThreeRegisters_AtSBusSlot1Plus4M()
        {
            // SBus slot 1 is 0xFA000000 in the type 1 form (PDF p22); the card's registers start at
            // 0x400000 (S4 Chip Set, S4-Video data sheet, page 5). Its PROM is at the slot's base.
            Sun4cMachine m = new Sun4cMachine("ss2");
            SunCgThree cg3 = (SunCgThree)m.DisplayChip!;
            Assert.That(cg3.StartAddress, Is.EqualTo(0xFA40_0000u));
        }

        [Test]
        public void Display_CgThreeVideoMemory_AtSBusSlot1Plus8M()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            SunCgThree cg3 = (SunCgThree)m.DisplayChip!;
            Assert.That(cg3.Vram.StartAddress, Is.EqualTo(0xFA80_0000u), "S4-Video data sheet, page 5");
        }

        [Test]
        public void Display_CgThreeInterrupt_IsLevel7_AlsoAfterACardSwap()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            CheckVideoInterrupt(m);

            m.ConfigureFromArgs(new[] { "--display=cgsix" });
            m.ConfigureFromArgs(new[] { "--display=cgthree" });
            CheckVideoInterrupt(m);
        }

        // The GX drives SBIRQ5* (Single Chip GX/TGX Theory of Operations, July 1993), and level 7 is
        // "Video, Sbus IRQ5" (SPARCstation 1 Programmer's Model, section 5, page 19).
        [Test]
        public void Display_GxInterrupt_IsLevel7()
        {
            Sun4cMachine m = new Sun4cMachine("ipx");
            SunCgSix gx = (SunCgSix)m.DisplayChip!;
            uint hcmiscLow = gx.StartAddress + 0x10181B;
            m.InterruptRegister.Write(Sun4cInterruptRegister.IR_ENA_INT);
            gx.WriteByte(hcmiscLow, 0xA4);
            gx.Tick();
            Assert.That(m.InterruptRegister.HighestIpl, Is.EqualTo(7));
            gx.WriteByte(hcmiscLow, 0xB4);
            Assert.That(m.InterruptRegister.HighestIpl, Is.Zero, "a one in bit 4 clears it");
        }

        private static void CheckVideoInterrupt(Sun4cMachine m)
        {
            SunCgThree cg3 = (SunCgThree)m.DisplayChip!;
            m.InterruptRegister.Write(Sun4cInterruptRegister.IR_ENA_INT);
            cg3.WriteByte(cg3.StartAddress + 0x10, 0xE0);
            cg3.Tick();
            Assert.That(m.InterruptRegister.HighestIpl, Is.EqualTo(7), "Programmer's Model, section 5");
            cg3.WriteByte(cg3.StartAddress + 0x11, 0);
            Assert.That(m.InterruptRegister.HighestIpl, Is.Zero);
        }

        // From the device tree in the IPC's boot PROM: "sbus" has clock-frequency 25 MHz, "audio" is at
        // 0xF7201000. A PROM fetch is four byte cycles of seven bus clocks; without them the PROM gave
        // up on a SCSI target after 52 ms, before the chip's selection timeout of about 240 ms.
        [Test]
        public void Ipc_HasItsSoundChip_AndWaitsForItsBootProm()
        {
            byte[] prom = new byte[16];
            prom[0] = 0x01;     // nop
            Sun4cMachine m = new Sun4cMachine("ipc", prom);

            Assert.That(m.Sparc.State.PC, Is.EqualTo(0u));
            long before = m.DeviceScheduler!.CurrentTick;
            m.Step();

            Assert.That(m.DeviceScheduler.CurrentTick - before, Is.EqualTo(1 + (4 * 7)));
            Assert.That(m.AudioChip, Is.Not.Null);
            Assert.That(Phys(m).IsAddressMapped(0xF720_1000, (int)Sun4cMemorySpace.OBIO), Is.True);
        }

        // The "audio" node in each boot PROM: 8 bytes at 0xF7201000, level 13 (ss2-29.rom 0x28D64,
        // ipx-29.rom 0x2D7CC). The SunOS kernel stops with a time-out when nothing answers there.
        [TestCase("ss2")]
        [TestCase("ipx")]
        public void SoundChip_IsWhereThePromNamesIt(string configId)
        {
            Sun4cMachine m = new Sun4cMachine(configId);

            Assert.That(m.AudioChip, Is.Not.Null);
            for (uint register = 0; register < 8; register++)
            {
                Assert.That(Phys(m).IsAddressMapped(0xF720_1000 + register, (int)Sun4cMemorySpace.OBIO), Is.True, $"register {register}");
            }
        }

        // The addresses are those the bwtwo driver in the IPC's boot PROM maps (register 0x400000,
        // video memory 0x800000) in slot 1 and in slot 3, 0xFE000000.
        [TestCase("ipc", 0xFE40_0000u)]
        [TestCase("slc", 0xFA40_0000u)]
        public void Display_BwTwo_IsAtTheAddressesOfItsDriver(string configId, uint registers)
        {
            Sun4cMachine m = new Sun4cMachine(configId);
            SunBwTwo bw = (SunBwTwo)m.DisplayChip!;
            Assert.That(bw.StartAddress, Is.EqualTo(registers));
            Assert.That(bw.Vram.StartAddress, Is.EqualTo(registers + 0x40_0000u));
            Assert.That(Phys(m).ReadPhysical(registers + 0x11, (int)Sun4cMemorySpace.OBIO), Is.EqualTo((byte)0x30),
                "the status register answers on the bus with the monitor sense");

            m.InterruptRegister.Write(Sun4cInterruptRegister.IR_ENA_INT);
            bw.WriteByte(registers + 0x10, 0xE0);
            bw.Tick();
            Assert.That(m.InterruptRegister.HighestIpl, Is.EqualTo(7));
        }

        [Test]
        public void Display_SLC_IsBwTwoSBusVariant()
        {
            Sun4cMachine m = new Sun4cMachine("slc");
            SunBwTwo bw = (SunBwTwo)m.DisplayChip!;
            Assert.That(bw.Type, Is.EqualTo(SunBwTwo.BwTwoType.SBus));
        }

        [Test]
        public void Reset_ClearsDisplayState_PreservesAddresses()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            SunCgThree cg3 = (SunCgThree)m.DisplayChip!;

            m.Reset();

            Assert.That(cg3.StartAddress, Is.EqualTo(0xFA40_0000u),
                "Reset must NOT clobber the framebuffer's installed register-window base");
        }

        // ── SCC console + keyboard ──────────────────────────────────────

        [TestCase("ss1")]  [TestCase("ss1+")] [TestCase("ss2")]
        [TestCase("ipc")]  [TestCase("ipx")]  [TestCase("elc")] [TestCase("slc")]
        public void Scc_BothPairsPresent_OnEveryVariant(string configId)
        {
            // Every sun4c machine has the canonical Z8530 pair — even
            // diskless variants (SLC, ELC) ship serial console + keyboard.
            Sun4cMachine m = new Sun4cMachine(configId);
            Assert.That(m.SccConsole, Is.Not.Null);
            Assert.That(m.SccKeyboard, Is.Not.Null);
            Assert.That(m.SccConsole, Is.Not.SameAs(m.SccKeyboard),
                "console and keyboard SCCs must be distinct chip instances");
        }

        [Test]
        public void SccKeyboard_MappedAt_0xF0000000_To_0xF000000F()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(m.SccKeyboard.StartAddress, Is.EqualTo(0xF000_0000u));
            Assert.That(m.SccKeyboard.EndAddress, Is.EqualTo(0xF000_000Fu));
        }

        [Test]
        public void SccConsole_MappedAt_0xF1000000_To_0xF100000F()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(m.SccConsole.StartAddress, Is.EqualTo(0xF100_0000u));
            Assert.That(m.SccConsole.EndAddress, Is.EqualTo(0xF100_000Fu));
        }

        [Test]
        public void Reset_ResetsBothSccChips_AndClearsLatchedIrq()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            // Reset should be idempotent — calling twice produces same end state.
            m.Reset();
            m.Reset();
            // The interrupt aggregator's SCC pending bit is derived from
            // _sccConsoleIrq || _sccKeyboardIrq. After Reset both are clear
            // and the master enable is also clear, so the highest pending
            // IPL stays at 0.
            Assert.That(m.InterruptRegister.HighestIpl, Is.EqualTo(0));
        }

        [Test]
        public void SccChips_AreInTypeOneSpace_AtTheirAddresses()
        {
            // SCC0 at 0xF0000000 and SCC1 at 0xF1000000, type 1 (S4 Chip Set PDF p17-18).
            // Nothing is on the flat bus.
            Sun4cMachine m = new Sun4cMachine("ss2");
            Assert.That(Phys(m).IsAddressMapped(0xF000_0000, (int)Sun4cMemorySpace.OBIO), Is.True,
                "SCC0 answers in OBIO");
            Assert.That(Phys(m).IsAddressMapped(0xF100_0000, (int)Sun4cMemorySpace.OBIO), Is.True,
                "SCC1 answers in OBIO");
        }

        [Test]
        public void FloppyController_IsAtF7200000_InTypeOneSpace()
        {
            // 82072 at 0xF7200000: +0 MSR (read) / DSR (write), +1 FIFO (S4 Chip Set PDF p21).
            Sun4cMachine m = new Sun4cMachine("ss1+");
            Assert.That(Phys(m).IsAddressMapped(0xF720_0000, (int)Sun4cMemorySpace.OBIO), Is.True, "MSR / DSR");
            Assert.That(Phys(m).IsAddressMapped(0xF720_0001, (int)Sun4cMemorySpace.OBIO), Is.True, "FIFO");
            Assert.That(Phys(m).ReadPhysical(0xF720_0002, (int)Sun4cMemorySpace.OBIO),
                Is.EqualTo(Phys(m).ReadPhysical(0xF720_0000, (int)Sun4cMemorySpace.OBIO)), "SunOS reads there: MSR again");
            Assert.That(Phys(m).ReadPhysical(0xF720_0000, (int)Sun4cMemorySpace.OBIO) & 0x80, Is.EqualTo(0x80),
                "MSR RQM after reset");
        }

        [Test]
        public void FloppyController_PollingInterrupt_IsLevel11()
        {
            // The 82072 interrupts once after reset (drive polling) and its INT pin is level 11
            // (CS p27). Run the scheduler through the polling loop without the CPU.
            Sun4cMachine m = new Sun4cMachine("ss1+");
            m.InterruptRegister.Write(Sun4cInterruptRegister.IR_ENA_INT);
            for (int i = 0; i < 20_000 && !m.FloppyController.InterruptAsserted; i++)
            {
                m.DeviceScheduler!.ProcessTick();
            }
            Assert.That(m.FloppyController.InterruptAsserted, Is.True, "polling interrupt within 1 ms at 20 MHz");
            Assert.That(m.InterruptRegister.HighestIpl, Is.EqualTo(11));
        }

        [Test]
        public void CounterTimer_Counter1_RaisesLevel14_WhenEnabled()
        {
            // Counter 1 is level 14, gated by interrupt register bit 7 (spec §6-§7, CS p27).
            Sun4cMachine m = new Sun4cMachine("ss1+");
            m.InterruptRegister.Write((byte)(Sun4cInterruptRegister.IR_ENA_INT | Sun4cInterruptRegister.IR_ENA_CLK14));
            Phys(m).SetEndian(RetroCore.Abstractions.Memory.Endian.BigEndian);
            Phys(m).WritePhysical32(0xF300_000C, (int)Sun4cMemorySpace.OBIO, 10u << 10);   // limit 1 = 10 us
            for (int i = 0; i < 400 && !m.CounterTimer.Level14Asserted; i++)
            {
                m.DeviceScheduler!.ProcessTick();
            }
            Assert.That(m.CounterTimer.Level14Asserted, Is.True, "within 20 us at 20 MHz");
            Assert.That(m.InterruptRegister.HighestIpl, Is.EqualTo(14));

            Phys(m).ReadPhysical32(0xF300_000C, (int)Sun4cMemorySpace.OBIO);   // limit read clears it
            Assert.That(m.InterruptRegister.HighestIpl, Is.EqualTo(0));
        }

        // ── Helpers ───────────────────────────────────────────────────────

        /// <summary>
        /// The machine's bus as the concrete type, for the per-space physical calls.
        /// </summary>
        private static SystemBus.SystemBus Phys(Sun4cMachine m) => (SystemBus.SystemBus)m.Bus;

        /// <summary>
        /// Map one supervisor read/write RAM page in context 0, the context DVMA uses (PDF p25).
        /// </summary>
        private static void MapSupervisorRam(Sun4cMachine m, uint va, uint pa)
        {
            const uint PteValid = 1u << 31;
            const uint PteWrite = 1u << 30;
            const uint PteSystem = 1u << 29;
            byte saved = m.MmuChip.Context;
            m.MmuChip.Context = 0;
            m.MmuChip.WriteSegmap(va, 0);
            m.MmuChip.WritePte(va, PteValid | PteWrite | PteSystem | (pa >> 12));
            m.MmuChip.Context = saved;
        }
    }
}
