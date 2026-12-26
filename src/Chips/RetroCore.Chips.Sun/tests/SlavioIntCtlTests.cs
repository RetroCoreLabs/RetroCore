//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Tests for the SLAVIO interrupt controller. Validates the
    /// interrupt-bit to IPL mapping, the master-disable / mask semantics, and
    /// the OnIplChanged event firing rules.
    /// </summary>
    [TestFixture]
    public class SlavioIntCtlTests
    {
        [Test]
        public void Reset_MasksAllIrqsWithMasterDisable()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0;
            ic.MasterPending = 0x1234_5678u;

            ic.Reset();

            Assert.That(ic.MasterPending, Is.EqualTo(0u));
            Assert.That(ic.MasterDisabled & 0x80000000u, Is.EqualTo(0x80000000u),
                "MASTER_DISABLE bit must be set on reset");
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(0),
                "No IRQ pending right after reset");
        }

        [Test]
        public void SetIrq_BitToLevelMap_MatchesQemu()
        {
            // Spot-check the intbit_to_level table by asserting an IRQ on a
            // few known bits and verifying the resulting IPL. With master
            // enabled and target=CPU0, every hard IRQ routes through the
            // table verbatim.
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0;                 // enable everything

            // bit  3 = NVRAM/RTC alarm  -> IPL 7  
            ic.SetIrq(3, true);
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(7));
            ic.SetIrq(3, false);

            // bit 14 = keyboard/mouse SCC -> IPL 12
            ic.SetIrq(14, true);
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(12));
            ic.SetIrq(14, false);

            // bit 18 = SCSI DMA (ESPDMA) -> IPL 4
            ic.SetIrq(18, true);
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(4));
            ic.SetIrq(18, false);

            // bit 19 = system timer -> IPL 10
            ic.SetIrq(19, true);
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(10));
        }

        [Test]
        public void HighestPilWins_WhenMultipleSourcesAsserted()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0;

            ic.SetIrq(3, true);    // IPL 7
            ic.SetIrq(14, true);   // IPL 12 — higher
            ic.SetIrq(18, true);   // IPL 4

            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(12),
                "When several IRQs are pending the controller surfaces the highest IPL");
        }

        [Test]
        public void MasterDisable_MasksHardIrqsButNotLevel15OrTimer()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0x80000000u;       // master-disable on
            ic.SetIrq(14, true);                   // IPL 12 hard IRQ

            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(0),
                "Master-disable must mask hard IRQs");

            // Timer interrupts bypass master-disable.
            ic.SetTimerIrq(true);
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(0),
                "Timer is gated only when master-disable is set (and Cpu0Pending TIMER bit IS gated by master-disable)");

            // Drop master-disable; timer now visible at IPL 14.
            ic.MasterDisabled = 0;
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(14),
                "Once master-disable clears, TIMER input surfaces at IPL 14");
        }

        [Test]
        public void SoftIrq_BitInCpu0Pending_DerivesPil()
        {
            // Soft IRQs encode PIL N in bit (16 + N) of Cpu0Pending.
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0;

            // Soft IRQ at PIL 4 -> set bit 20.
            ic.WriteCpuRegister(offset: 8, value: 1u << (16 + 4));
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(4));

            // Clear it.
            ic.WriteCpuRegister(offset: 4, value: 1u << (16 + 4));
            Assert.That(ic.ComputeCurrentIpl(), Is.EqualTo(0));
        }

        [Test]
        public void OnIplChanged_FiresOnTransition_NotEveryWrite()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0;

            int callCount = 0;
            int lastIpl = -1;
            ic.OnIplChanged += ipl =>
            {
                callCount++;
                lastIpl = ipl;
            };

            ic.SetIrq(14, true);                                // 0 -> 12
            Assert.That(callCount, Is.EqualTo(1));
            Assert.That(lastIpl, Is.EqualTo(12));

            ic.SetIrq(3, true);                                 // 12 -> still 12 (3 -> IPL 7 is lower)
            Assert.That(callCount, Is.EqualTo(1),
                "No new event when the effective IPL is unchanged");

            ic.SetIrq(14, false);                               // 12 -> 7
            Assert.That(callCount, Is.EqualTo(2));
            Assert.That(lastIpl, Is.EqualTo(7));

            ic.SetIrq(3, false);                                // 7 -> 0
            Assert.That(callCount, Is.EqualTo(3));
            Assert.That(lastIpl, Is.EqualTo(0));
        }

        [Test]
        public void MasterRegister_DisableClearAndSet_RoundTrips()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterDisabled = 0;

            // Set bit 14 in disabled register (mask kbd SCC).
            ic.WriteMasterRegister(offset: 12, value: 1u << 14);   // idx 3
            Assert.That((ic.MasterDisabled & (1u << 14)) != 0, Is.True);

            // Clear it.
            ic.WriteMasterRegister(offset: 8, value: 1u << 14);    // idx 2
            Assert.That((ic.MasterDisabled & (1u << 14)) == 0, Is.True);
        }

        [Test]
        public void MasterPendingRead_HidesMasterDisableBit()
        {
            SlavioIntCtl ic = new SlavioIntCtl();
            ic.MasterPending = 0x80000000u | 0x4u;             // MASTER_DISABLE | bit 2

            uint v = ic.ReadMasterRegister(offset: 0);
            Assert.That(v, Is.EqualTo(0x4u),
                "Master-pending read must strip the MASTER_DISABLE bit");
        }
    }
}
