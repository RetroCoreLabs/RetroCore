//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>What a host program needs to list, make and show the ND-100.</summary>
    [TestFixture]
    public class ND100MachineListTests
    {
        [Test]
        public void AHostMakesTheMachine_WithNoArguments_AndGetsItsConsole()
        {
            // The hosts' own way: the type from the list, made with no arguments.
            object? made = Activator.CreateInstance(typeof(ND100Machine));

            Assert.That(made, Is.InstanceOf<MachineBase>());
            Assert.That(made, Is.InstanceOf<IConsoleHost>());
        }

        [Test]
        public void TheListEntry_IsComplete_AndTheClockIsTheSchedulersClock()
        {
            MachineAttribute entry = (MachineAttribute)Attribute.GetCustomAttribute(typeof(ND100Machine), typeof(MachineAttribute), inherit: false)!;
            ND100Machine machine = new ND100Machine();

            Assert.That(entry.Id, Is.EqualTo("nd100"));
            Assert.That(entry.DisplayName, Is.EqualTo("ND-100"));
            Assert.That(entry.Vendor, Is.EqualTo("Norsk Data"));
            Assert.That(machine.CpuClockHz, Is.EqualTo(machine.DeviceScheduler!.CpuClockSpeed));
        }
    }
}
