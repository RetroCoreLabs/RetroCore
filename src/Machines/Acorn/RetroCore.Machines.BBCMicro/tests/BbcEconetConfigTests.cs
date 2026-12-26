//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Econet is MACHINE-OWNED: the BBC instantiates the AUN link as a device from the generic
    /// <c>econet-*</c> options, so every host gets it for free. These tests drive
    /// <see cref="IConfigurableMachine.ConfigureFromArgs"/> directly (no live file server — bringing
    /// the link up only binds an ephemeral UDP port) and assert the station wiring it produces.
    /// </summary>
    [TestFixture]
    public class BbcEconetConfigTests
    {
        /// <summary>
        /// An explicit <c>--econet-station=N</c> sets both the bus seat's station number and the
        /// Sheila STATID byte (they must agree, or the file server and the ROM disagree on who we are).
        /// </summary>
        [Test]
        public void ConfigureFromArgs_ExplicitStation_SetsStationAndStid()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("BBC OS/BASIC ROMs absent"); return; }

            try
            {
                m.ConfigureFromArgs(new[] { "--econet-host=127.0.0.1", "--econet-station=42" });
                Assert.That(m.EconetStation.StationNumber, Is.EqualTo(42));
                Assert.That(m.Sheila.EconetStationId, Is.EqualTo((byte)42));
            }
            finally
            {
                m.ConfigureFromArgs(new[] { "--econet-host=" });   // tear the link + its socket down
            }
        }

        /// <summary>
        /// <c>--econet-station=auto</c> against a loopback server resolves to station 1 — a loopback
        /// file server sees the client as <c>127.0.0.1</c>, whose last octet is 1.
        /// </summary>
        [Test]
        public void ConfigureFromArgs_LoopbackAutoStation_IsOne()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("BBC OS/BASIC ROMs absent"); return; }

            try
            {
                m.ConfigureFromArgs(new[] { "--econet-host=127.0.0.1", "--econet-station=auto" });
                Assert.That(m.EconetStation.StationNumber, Is.EqualTo(1));
            }
            finally
            {
                m.ConfigureFromArgs(new[] { "--econet-host=" });
            }
        }

        /// <summary>
        /// An empty <c>--econet-host</c> means Econet networking off — it must not throw and must
        /// leave the machine fully runnable (the link simply is not created).
        /// </summary>
        [Test]
        public void ConfigureFromArgs_NoHost_LeavesEconetOff()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("BBC OS/BASIC ROMs absent"); return; }

            Assert.DoesNotThrow(() => m.ConfigureFromArgs(new[] { "--econet-host=" }));
            Assert.DoesNotThrow(() => m.Run(10_000));
        }
    }
}
