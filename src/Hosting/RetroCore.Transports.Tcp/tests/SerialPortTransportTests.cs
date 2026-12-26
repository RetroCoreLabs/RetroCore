//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// Tests the <see cref="SerialPortTransport"/> that can be exercised without real hardware:
    /// construction / naming, argument validation, and the open-failure path (a non-existent port
    /// transitions to <see cref="ConsoleTransportState.Failed"/> rather than throwing out of Attach).
    /// Actual byte I/O needs a physical / virtual port and is verified manually.
    /// </summary>
    [TestFixture]
    public class SerialPortTransportTests
    {
        /// <summary>
        /// The Windows driver must not hand the machine a character the host never sent. A port
        /// opened with parity has <c>ParityReplace</c> at its .NET default of 63, so every byte
        /// the driver thinks failed its parity check arrives as "?"; that put stray question
        /// marks through a real ND host's text on COM11 at 115200 7E1 while RetroTerm on the same
        /// cable was clean.
        /// </summary>
        [Test]
        public void ParityReplace_IsOff_SoADriverParityErrorNeverBecomesAQuestionMark()
        {
            using System.IO.Ports.SerialPort port = new System.IO.Ports.SerialPort("COM7", 115200, System.IO.Ports.Parity.Even, 7, System.IO.Ports.StopBits.One);
            Assert.That(port.ParityReplace, Is.EqualTo((byte)63), "the .NET default is 63 — the reason this fix has to exist");

            SerialPortTransport.StopParityErrorsBecomingQuestionMarks(port);

            Assert.That(port.ParityReplace, Is.EqualTo((byte)0), "zero switches the replacement off, so a suspect byte arrives as received");
        }

        [Test]
        public void StopParityErrorsBecomingQuestionMarks_RejectsNull()
        {
            Assert.Throws<ArgumentNullException>(() => SerialPortTransport.StopParityErrorsBecomingQuestionMarks(null!));
        }

        [Test]
        public void Name_IncludesPortAndBaud()
        {
            SerialPortTransport t = new SerialPortTransport("COM7", 19200);
            Assert.That(t.Name, Is.EqualTo("serial:COM7:19200"));
            Assert.That(t.State, Is.EqualTo(ConsoleTransportState.Idle));
        }

        [Test]
        public void Construct_EmptyPort_Throws()
        {
            Assert.Throws<ArgumentException>(() => new SerialPortTransport(""));
            Assert.Throws<ArgumentException>(() => new SerialPortTransport("   "));
        }

        [Test]
        public void Construct_NonPositiveBaud_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SerialPortTransport("COM1", 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SerialPortTransport("COM1", -1));
        }

        [Test]
        public void Attach_NonExistentPort_TransitionsToFailed_WithoutThrowing()
        {
            FakeMachineConsole dev = new FakeMachineConsole();
            // COM99 is a well-formed name that won't exist on the test host, so Open() throws and
            // the transport must degrade to Failed instead of propagating out of Attach.
            SerialPortTransport t = new SerialPortTransport("COM99");

            Assert.DoesNotThrow(() => t.Attach(dev));
            bool failed = SpinUntil(() => t.State == ConsoleTransportState.Failed, 2000);
            t.Detach();

            Assert.That(failed, Is.True, "opening a non-existent serial port must transition to Failed");
        }

        private static bool SpinUntil(Func<bool> condition, int timeoutMs)
        {
            int waited = 0;
            while (!condition() && waited < timeoutMs)
            {
                Thread.Sleep(5);
                waited += 5;
            }
            return condition();
        }
    }
}
