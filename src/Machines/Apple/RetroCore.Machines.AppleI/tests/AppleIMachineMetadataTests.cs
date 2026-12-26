//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.AppleI.Tests
{
    /// <summary>
    /// Smoke tests for the Apple I machine package — pure metadata, no PROM
    /// or peripheral wiring required, so the suite runs everywhere
    /// (including CI without the user's <c>%MyDocuments%\\RetroCore</c>
    /// firmware tree). The full-machine boot-and-keyboard exercise lives in
    /// <c>RetroCore.Cli.IntegrationTests</c>, where the bootstrap
    /// supplies a synthetic ROM.
    /// </summary>
    [TestFixture]
    public class AppleIMachineMetadataTests
    {
        [Test]
        public void Machine_Class_CarriesMachineAttribute()
        {
            MachineAttribute? attr = (MachineAttribute?)Attribute.GetCustomAttribute(
                typeof(AppleIMachine), typeof(MachineAttribute));
            Assert.That(attr, Is.Not.Null,
                "AppleIMachine must declare [Machine(...)] so the catalogue can discover it.");
            Assert.That(attr!.Id, Is.Not.Null.And.Not.Empty,
                "[Machine].Id must be set so 'machine.start <id>' can reach AppleI.");
        }

        [Test]
        public void Machine_Class_IsConcrete_And_HasParameterlessCtor()
        {
            Type t = typeof(AppleIMachine);
            Assert.That(t.IsAbstract, Is.False,
                "AppleIMachine must be instantiable.");
            Assert.That(t.GetConstructor(Type.EmptyTypes), Is.Not.Null,
                "AppleIMachine must expose a parameterless ctor (used by the catalogue's Activator.CreateInstance attach path).");
        }
    }
}
