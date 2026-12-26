//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Every Sun-4m model is its own catalogue entry, so a host (retrocore-cli, the RetroCore app) can start it by id.
    /// </summary>
    [TestFixture]
    public sealed class Sun4mVariantCatalogueTests
    {
        /// <summary>
        /// Every catalogue type of this package that builds through Sun4mMachine, the configId it must build, and its id.
        /// </summary>
        private static readonly object[] s_catalogue =
        {
            new object[] { typeof(Sun4mMachine), "ss5", "sun4m" },
            new object[] { typeof(Sun4mSS10Machine), "ss10", "sun4m-ss10" },
            new object[] { typeof(Sun4mSS20Machine), "ss20", "sun4m-ss20" },
            new object[] { typeof(Sun4mClassicMachine), "classic", "sun4m-classic" },
        };

        [TestCaseSource(nameof(s_catalogue))]
        public void EachModel_IsItsOwnCatalogueEntry_AndBuildsThatModel(Type type, string configId, string id)
        {
            MachineAttribute? machine = (MachineAttribute?)Attribute.GetCustomAttribute(type, typeof(MachineAttribute), inherit: false);
            Assert.That(machine, Is.Not.Null, $"{type.Name} has no [Machine] of its own");
            Assert.That(machine!.Id, Is.EqualTo(id));
            Assert.That(machine.FolderName, Is.EqualTo("Sun4m"), "all models share one media folder");

            // The host builds the machine with its parameterless constructor.
            Sun4mMachine built = (Sun4mMachine)Activator.CreateInstance(type)!;
            Assert.That(built.Config.ConfigId, Is.EqualTo(configId));
            Assert.That(built.Config.CpuClockHz, Is.EqualTo((uint)machine.CpuClockHz));

            // The PROM list the catalogue shows is the one the model probes.
            MachineRomAttribute? rom = (MachineRomAttribute?)Attribute.GetCustomAttribute(type, typeof(MachineRomAttribute), inherit: false);
            Assert.That(rom, Is.Not.Null, $"{type.Name} has no [MachineRom] of its own");
            if (type != typeof(Sun4mMachine))
            {
                Assert.That(rom!.Files, Is.EqualTo(built.Config.PromFileNames));
            }
        }
    }
}
