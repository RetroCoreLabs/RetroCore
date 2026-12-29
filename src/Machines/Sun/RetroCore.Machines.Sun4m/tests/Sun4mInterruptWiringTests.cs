//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Each Sun-4m interrupt source, driven through its real chip, must reach the SPARC
    /// at the level the NCR89C105 data sheet gives it (Figure 6-11 bit, Table 6-24 level).
    /// </summary>
    /// <remarks>
    /// The CPU never runs in these tests: the device scheduler is ticked on its own, so
    /// whatever PROM is installed cannot reprogram the interrupt controller underneath.
    /// </remarks>
    [TestFixture]
    public class Sun4mInterruptWiringTests
    {
        private const uint MaskAll = 0x80000000u;

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void SystemCounter_LimitReached_ReachesTheCpuAtLevel10(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Unmask(machine, 19);

            machine.Timer.WriteChannelRegister(channel: 0, offset: 0, value: 0x1000u);
            machine.Timer.Tick(7 * 500);

            Assert.That((machine.InterruptController.MasterPending >> 19) & 1u, Is.EqualTo(1u), "Master source T is bit 19");
            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(10));

            machine.Timer.ReadChannelRegister(channel: 0, offset: 0);
            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(0), "Reading the system limit register clears it");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void SystemCounter_IsClockedByTheMachineScheduler(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Unmask(machine, 19);
            machine.Timer.WriteChannelRegister(channel: 0, offset: 0, value: 0x1000u);   // 3.5 us period

            // A few thousand scheduler ticks is tens of microseconds of emulated time.
            for (int i = 0; i < 5000 && machine.Sparc.PendingInterruptLevel == 0; i++)
            {
                machine.DeviceScheduler!.ProcessTick();
            }

            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(10),
                "Without the timer on the scheduler nothing ever counts and SunOS never gets a clock tick");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void SerialScc_ReceiveInterrupt_ReachesTheCpuAtLevel12(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Unmask(machine, 15);

            ArmReceiveInterrupt(machine.SccConsole);
            machine.SccConsole.QueueReceiveData(channelA: true, data: 0x41);
            TickUntilPending(machine);

            Assert.That((machine.InterruptController.MasterPending >> 15) & 1u, Is.EqualTo(1u), "Master source S is bit 15");
            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(12));
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void KeyboardScc_ReceiveInterrupt_ReachesTheCpuAtLevel12(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Unmask(machine, 14);

            ArmReceiveInterrupt(machine.SccKeyboard);
            machine.SccKeyboard.QueueReceiveData(channelA: true, data: 0x41);
            TickUntilPending(machine);

            Assert.That((machine.InterruptController.MasterPending >> 14) & 1u, Is.EqualTo(1u), "Master source K is bit 14");
            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(12));
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void Esp_BusResetInterrupt_ReachesTheCpuAtLevel4(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Assume.That(machine.EspBoard, Is.Not.Null);
            Unmask(machine, 18);

            machine.EspBoard!.WriteDmaRegister(offset: 0, value: 0x10u);   // DMA CSR INT_EN
            machine.EspBoard.WriteEspRegister(offset: 3, value: 0x03);     // command: reset SCSI bus
            TickUntilPending(machine);

            Assert.That((machine.InterruptController.MasterPending >> 18) & 1u, Is.EqualTo(1u), "Master source SC is bit 18");
            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(4));
        }

        /// <summary>
        /// Clear Mask All and one source's mask bit, as the OS does.
        /// </summary>
        private static void Unmask(Sun4mMachine machine, int source)
        {
            machine.InterruptController.WriteMasterRegister(offset: 8, value: MaskAll | (1u << source));
        }

        /// <summary>
        /// Program channel A for an interrupt on every received character: WR1 = 0x10
        /// (Rx interrupt on all characters), WR9 = 0x08 (master interrupt enable).
        /// Channel A control is at base + 4 (address bit 2 selects the channel).
        /// </summary>
        private static void ArmReceiveInterrupt(RetroCore.Chips.Zilog.SCC.Z8530.Z8530SCC scc)
        {
            uint controlA = scc.StartAddress + 4;
            scc.WriteByte(controlA, 0x01);
            scc.WriteByte(controlA, 0x10);
            scc.WriteByte(controlA, 0x09);
            scc.WriteByte(controlA, 0x08);
        }

        private static void TickUntilPending(Sun4mMachine machine)
        {
            for (int i = 0; i < 5000 && machine.Sparc.PendingInterruptLevel == 0; i++)
            {
                machine.DeviceScheduler!.ProcessTick();
            }
        }
    }
}
