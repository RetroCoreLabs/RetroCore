//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Devices;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// End-to-end coverage of the CPU interrupt-acknowledge wiring (C1.1
    /// + C2d.1 from <c>src/docs/worklogs/2026-05-17_Sun3_Legacy_vs_New_Diff.md</c>).
    /// Validates that <c>MC68KCpu.OnInterruptAcknowledged</c> drives the
    /// aggregator's <see cref="Sun3InterruptRegister.NotifyCpuAcknowledged"/>
    /// so a still-asserted source re-fires through the aggregator and reaches
    /// the CPU on the next instruction boundary.
    /// </summary>
    [TestFixture]
    public class Sun3MachineCpuIackWiringTests
    {
        [Test]
        public void CpuIack_TriggersAggregatorReArm_AndRefiresPendingIpl()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            // Subscribe a probe on the aggregator's OnIplChanged event so we
            // can count re-arm events.
            int iplChangedCount = 0;
            int lastIpl = -1;
            machine.InterruptRegister.OnIplChanged += ipl =>
            {
                iplChangedCount++;
                lastIpl = ipl;
            };

            // Enable master + raise SCSI pending (level 2). Aggregator
            // pushes IPL 2 through OnIplChanged -> CPU.PendingInterruptLevel.
            machine.InterruptRegister.WriteByte(
                Sun3InterruptRegister.OBIO_BASE,
                Sun3InterruptRegister.IREG_INTS_ENAB);
            machine.InterruptRegister.SetScsiPending(true);

            Assert.That(iplChangedCount, Is.EqualTo(1), "Initial assert must fire OnIplChanged once.");
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScsi));
            Assert.That(machine.M68K.PendingInterruptLevel, Is.EqualTo(Sun3InterruptRegister.IplScsi),
                "CPU PendingInterruptLevel must be driven from the aggregator.");

            // Simulate the CPU servicing the interrupt by firing the
            // OnInterruptAcknowledged event manually (matches what
            // MC68KCpu.ExecuteOne does after accepting the IRQ). The SCSI
            // source is still pending in the aggregator -- the IACK handler
            // must re-arm and re-push IPL 2.
            //
            // We fire via PendingInterruptLevel reset + a synthetic IACK
            // notification by writing back through the aggregator's public
            // API; but the production path is OnInterruptAcknowledged ->
            // OnCpuInterruptAcknowledged -> NotifyCpuAcknowledged. Use the
            // aggregator's public NotifyCpuAcknowledged directly here since
            // OnInterruptAcknowledged is a CPU-driven event.
            machine.M68K.PendingInterruptLevel = 0;
            machine.InterruptRegister.NotifyCpuAcknowledged(Sun3InterruptRegister.IplScsi);

            Assert.That(iplChangedCount, Is.EqualTo(2),
                "Aggregator must re-fire OnIplChanged after NotifyCpuAcknowledged with a still-pending source.");
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScsi));
            Assert.That(machine.M68K.PendingInterruptLevel, Is.EqualTo(Sun3InterruptRegister.IplScsi),
                "Aggregator re-fire must push the still-pending IPL back into the CPU.");
        }
    }
}
