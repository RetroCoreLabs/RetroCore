//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Both Sun-2 models are their own catalogue entry, so a host (retrocore-cli, the RetroCore app) can start either by id.
    /// </summary>
    [TestFixture]
    public sealed class Sun2VariantCatalogueTests
    {
        /// <summary>
        /// Every catalogue type of this package, the configId it must build, and its id.
        /// </summary>
        private static readonly object[] s_catalogue =
        {
            new object[] { typeof(Sun2Machine), "120", "sun2" },
            new object[] { typeof(Sun2Model50Machine), "50", "sun2-50" },
        };

        [TestCaseSource(nameof(s_catalogue))]
        public void EachModel_IsItsOwnCatalogueEntry_AndBuildsThatModel(Type type, string configId, string id)
        {
            MachineAttribute? machine = (MachineAttribute?)Attribute.GetCustomAttribute(type, typeof(MachineAttribute), inherit: false);
            Assert.That(machine, Is.Not.Null, $"{type.Name} has no [Machine] of its own");
            Assert.That(machine!.Id, Is.EqualTo(id));
            Assert.That(machine.FolderName, Is.EqualTo("Sun2"), "both models share one media folder");

            // The host builds the machine with its parameterless constructor.
            Sun2Machine built = (Sun2Machine)Activator.CreateInstance(type)!;
            Assert.That(built.Config.ConfigId, Is.EqualTo(configId));
            Assert.That(built.Config.CpuClockHz, Is.EqualTo((uint)machine.CpuClockHz));
        }
    }
}
