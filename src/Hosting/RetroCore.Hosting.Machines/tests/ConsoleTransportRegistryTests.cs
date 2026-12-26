//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Transports.Tcp;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The console.attach spec parser for real serial ports: port, optional baud, optional line format.
    /// Nothing here opens a port; a transport is only built, never attached.
    /// </summary>
    [TestFixture]
    public sealed class ConsoleTransportRegistryTests
    {
        [Test]
        public void Serial_PortOnly_Defaults_To_9600_8N1()
        {
            ConsoleTransportRegistry registry = new ConsoleTransportRegistry();
            IConsoleTransport t = registry.Build("serial:COM3");
            Assert.That(t, Is.InstanceOf<SerialPortTransport>());
            Assert.That(t.Name, Is.EqualTo("serial:COM3:9600"));
        }

        [Test]
        public void Serial_PortAndBaud()
        {
            ConsoleTransportRegistry registry = new ConsoleTransportRegistry();
            IConsoleTransport t = registry.Build("serial:COM11:115200");
            Assert.That(t.Name, Is.EqualTo("serial:COM11:115200"));
        }

        [Test]
        public void Serial_PortBaudAndFormat()
        {
            ConsoleTransportRegistry registry = new ConsoleTransportRegistry();
            IConsoleTransport t = registry.Build("serial:COM11:115200:7E1");
            Assert.That(t.Name, Is.EqualTo("serial:COM11:115200:7E1"));
        }

        [Test]
        public void Serial_LinuxDevicePath_WithFormat()
        {
            ConsoleTransportRegistry registry = new ConsoleTransportRegistry();
            IConsoleTransport t = registry.Build("serial:/dev/ttyUSB0:9600:7E1");
            Assert.That(t.Name, Is.EqualTo("serial:/dev/ttyUSB0:9600:7E1"));
        }

        [Test]
        public void Serial_BadFormat_IsAnError()
        {
            ConsoleTransportRegistry registry = new ConsoleTransportRegistry();
            Assert.Throws<System.ArgumentException>(() => registry.Build("serial:COM11:115200:9Z9"));
        }
    }
}
