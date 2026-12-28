//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// End-to-end tests: PROM-style supervisor-data loads / stores via
    /// <c>machine.Bus.ReadMemory32 / WriteMemory32</c> reach each Sun-4m
    /// chip at its canonical OBIO address. Validates the bus-adapter
    /// layer landed alongside the chip ports.
    /// </summary>
    [TestFixture]
    public class Sun4mBusInstallTests
    {
        [Test]
        public void Screen_IsTheSizeOpenBiosDraws_AndIsOnAfterAReset()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");
            machine.Reset();

            SunCgThree card = (SunCgThree)machine.Display;
            Assert.That(card.VideoEnabled, Is.True, "the card driver of OpenBIOS does not turn the picture on");
            Assert.That(card.Capabilities.Width, Is.EqualTo(machine.FwCfg.GraphicWidth));
            Assert.That(card.Capabilities.Height, Is.EqualTo(machine.FwCfg.GraphicHeight));
        }

        [Test]
        public void IommuControlReg_WriteThenRead_RoundTripsThroughBus()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            // IOMMU control register at PA 0x10000000 + 0 (CTRL).
            machine.Bus.WriteMemory32(0x10000000u, 0x0000_0001u);
            uint readBack = machine.Bus.ReadMemory32(0x10000000u);

            Assert.That(readBack & 0x1u, Is.EqualTo(0x1u),
                "Bus write of CTRL.E should land on the IOMMU; read-back must surface it");
            Assert.That(machine.Iommu.ControlRegister & 0x1u, Is.EqualTo(0x1u),
                "Chip-side state must match the bus round-trip");
        }

        [Test]
        public void SlavioIntCtlMaster_DisableClear_DropsMasterDisable()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            // Reset puts the chip in MASTER_DISABLE; bus-write to the
            // master-clear register (offset 8 = idx 2) should clear it.
            machine.Bus.WriteMemory32(0x71E10008u, 0x80000000u);

            Assert.That(machine.InterruptController.MasterDisabled & 0x80000000u, Is.EqualTo(0u),
                "Bus write to master-clear register must clear MASTER_DISABLE on the chip");
        }

        [Test]
        public void SlavioTimerCpu0_BusWriteLimit_StartsCountdown()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");
            machine.Bus.WriteMemory32(0x71E10008u, 0x80000000u);     // enable master IRQs

            // Set CPU0 timer LIMIT via bus.
            machine.Bus.WriteMemory32(0x71D00000u, 0x00001000u);
            // Start it.
            machine.Bus.WriteMemory32(0x71D0000Cu, 0x00000001u);

            Assert.That(machine.Timer.Cpu0.Limit, Is.EqualTo(0x1000u & 0xFFFFFE00u),
                "Bus write of LIMIT must land on CPU0 timer");
            Assert.That(machine.Timer.Cpu0.Running, Is.True,
                "Bus write of STATUS=1 must start the timer");
        }

        [Test]
        public void SlavioMiscCfg_BusWrite_LandsOnChip()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            machine.Bus.WriteMemory(0x71C00000u, 0x08);      // CFG.PWRINTEN

            Assert.That(machine.Misc.Cfg, Is.EqualTo((byte)0x08),
                "Bus byte-write to SLAVIO CFG address must reach the chip");
            byte readBack = machine.Bus.ReadMemory(0x71C00000u);
            Assert.That(readBack, Is.EqualTo((byte)0x08));
        }

        [Test]
        public void SlavioMiscSysCtrl_BusReadAndWrite_FollowsClearOnRead()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            // Write SYS_RESET (bit 0) via bus — latches SYS_RESETSTAT.
            machine.Bus.WriteMemory32(0x70000000u, 0x00000001u);

            uint first = machine.Bus.ReadMemory32(0x70000000u);
            uint second = machine.Bus.ReadMemory32(0x70000000u);

            Assert.That(first & 0x02u, Is.EqualTo(0x02u),
                "First SYSCTRL read returns SYS_RESETSTAT");
            Assert.That(second & 0x02u, Is.EqualTo(0u),
                "Second SYSCTRL read returns the cleared state (clear-on-read)");
        }

        [Test]
        public void EndToEnd_TimerThroughBus_DrivesSparcIpl14()
        {
            Sun4mMachine machine = new Sun4mMachine("openbios");

            // 1. Drop MASTER_DISABLE via bus.
            machine.Bus.WriteMemory32(0x71E10008u, 0x80000000u);

            // 2. Program CPU0 timer LIMIT + START via bus.
            machine.Bus.WriteMemory32(0x71D00000u, 0x00001000u);
            machine.Bus.WriteMemory32(0x71D0000Cu, 0x00000001u);

            // 3. Advance the timer past the limit.
            machine.Timer.Tick(nanoseconds: 0x2000 * 500);

            Assert.That(machine.Sparc.PendingInterruptLevel, Is.EqualTo(14),
                "Full chain through the bus: bus->IntCtl->Timer->IRQ->Sparc PendingIPL = 14");
        }
    }
}
