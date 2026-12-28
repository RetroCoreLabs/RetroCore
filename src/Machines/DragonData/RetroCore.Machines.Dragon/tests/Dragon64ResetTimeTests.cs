//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>The scheduler's time starts at zero at power-on only: a reset does not turn it back.</summary>
    [TestFixture]
    public sealed class Dragon64ResetTimeTests
    {
        [Test]
        public void Time_GoesOnOverAReset_AndStartsAgainAtPowerOn()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.Reset();
            machine.Cpu.TurboMode = true;
            machine.Run(5000);
            long ticks = machine.DeviceScheduler!.CurrentTick;
            Assert.That(ticks, Is.GreaterThan(0));

            machine.Reset();
            Assert.That(machine.DeviceScheduler.CurrentTick, Is.EqualTo(ticks), "after a reset");

            machine.ColdReset();
            Assert.That(machine.DeviceScheduler.CurrentTick, Is.Zero, "after power-on");
        }
    }
}
