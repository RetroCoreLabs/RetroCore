//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO.Ports;
using NUnit.Framework;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// The "8N1" / "7E1" line format text used by the serial transport and the console.attach spec.
    /// </summary>
    [TestFixture]
    public class SerialLineFormatTests
    {
        [Test]
        public void Parses_7E1_And_8N1()
        {
            Assert.That(SerialLineFormat.TryParse("7E1", out Parity p, out int bits, out StopBits stop), Is.True);
            Assert.That(p, Is.EqualTo(Parity.Even));
            Assert.That(bits, Is.EqualTo(7));
            Assert.That(stop, Is.EqualTo(StopBits.One));

            Assert.That(SerialLineFormat.TryParse("8n1", out p, out bits, out stop), Is.True, "case does not matter");
            Assert.That(p, Is.EqualTo(Parity.None));
            Assert.That(bits, Is.EqualTo(8));
            Assert.That(stop, Is.EqualTo(StopBits.One));

            Assert.That(SerialLineFormat.TryParse("7O2", out p, out bits, out stop), Is.True);
            Assert.That(p, Is.EqualTo(Parity.Odd));
            Assert.That(stop, Is.EqualTo(StopBits.Two));
        }

        [Test]
        public void Rejects_Nonsense()
        {
            Assert.That(SerialLineFormat.TryParse("9N1", out _, out _, out _), Is.False);
            Assert.That(SerialLineFormat.TryParse("8X1", out _, out _, out _), Is.False);
            Assert.That(SerialLineFormat.TryParse("8N3", out _, out _, out _), Is.False);
            Assert.That(SerialLineFormat.TryParse("", out _, out _, out _), Is.False);
            Assert.That(SerialLineFormat.TryParse(null, out _, out _, out _), Is.False);
            Assert.That(SerialLineFormat.TryParse("115200", out _, out _, out _), Is.False);
        }

        [Test]
        public void FormatsBackToText()
        {
            Assert.That(SerialLineFormat.Format(Parity.Even, 7, StopBits.One), Is.EqualTo("7E1"));
            Assert.That(SerialLineFormat.Format(Parity.None, 8, StopBits.One), Is.EqualTo("8N1"));
            Assert.That(SerialLineFormat.Format(Parity.Odd, 8, StopBits.Two), Is.EqualTo("8O2"));
        }

        [Test]
        public void TransportName_ShowsTheFormat_WhenNotTheDefault()
        {
            SerialPortTransport plain = new SerialPortTransport("COM7", 19200);
            Assert.That(plain.Name, Is.EqualTo("serial:COM7:19200"));

            SerialPortTransport even = new SerialPortTransport("COM11", 115200, Parity.Even, 7, StopBits.One);
            Assert.That(even.Name, Is.EqualTo("serial:COM11:115200:7E1"));
        }
    }
}
