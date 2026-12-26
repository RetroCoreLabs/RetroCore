//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Console;

using NUnit.Framework;

namespace RetroCore.Machines.CpmZ80.Tests
{
    /// <summary>
    /// The shared serial server on this machine (serial-port-shared-server-design.md, Nuget/TODO.md
    /// item 8): each serial port has a Ports setting, terminal or shared; shared marks the port in
    /// the machine's device list so the server offers it, terminal takes it off again.
    /// </summary>
    [TestFixture]
    public sealed class CpmZ80SharedSerialPortTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the monitor ROM file is
        /// not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CpmZ80Machine));
        }

        /// <summary>Every serial port has the setting, and it reaches the device list.</summary>
        [Test]
        public void EachSerialPort_CanBeOfferedByTheSharedServer()
        {
            string[] ports = new[] { "console" };
            IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(typeof(CpmZ80Machine));
            for (int i = 0; i < ports.Length; i++)
            {
                MachineOptionAttribute? option = null;
                for (int j = 0; j < options.Count; j++)
                {
                    if (string.Equals(options[j].Name, ports[i], StringComparison.Ordinal)) option = options[j];
                }
                Assert.That(option, Is.Not.Null, ports[i] + ": a setting on the Ports page");
                Assert.That(option!.Values, Is.EqualTo(SerialConnectionSetting.TerminalOrSharedValues), ports[i]);
                Assert.That(option.Tab, Is.EqualTo(MachineOptionTab.Ports), ports[i]);

                CpmZ80Machine machine = new CpmZ80Machine();
                Assert.That(machine.CharacterDevices.IsShared(ports[i]), Is.False, ports[i] + ": a terminal at first");
                machine.ConfigureFromArgs(new[] { "--" + ports[i] + "=shared" });
                Assert.That(machine.CharacterDevices.IsShared(ports[i]), Is.True, ports[i] + ": shared is offered by the server");
                machine.ConfigureFromArgs(new[] { "--" + ports[i] + "=terminal" });
                Assert.That(machine.CharacterDevices.IsShared(ports[i]), Is.False, ports[i] + ": terminal takes it off again");
                Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--" + ports[i] + "=printer" }), ports[i] + ": no printer on this port");
            }
        }
    }
}