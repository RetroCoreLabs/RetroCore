//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// The TCP telephone line behind the emulated Hayes modem: its numbering rule and what a
    /// closed line does.
    /// </summary>
    /// <remarks>
    /// The numbering rule is RetroCore's own (no telephone network is involved), written in the
    /// class remarks of <see cref="TcpPhoneLine"/>. These tests use real TCP connections on this
    /// computer's loopback address and wait on a host deadline for the background threads.
    /// </remarks>
    [TestFixture]
    public class TcpPhoneLineTests
    {
        /// <summary>
        /// A number that is not digits and holds no dot or colon does not exist: the call ends
        /// at once.
        /// </summary>
        [Test]
        public void Dial_NumberThatDoesNotExist_EndsAtOnce()
        {
            using TcpPhoneLine line = new TcpPhoneLine(0);

            IModemCall call = line.Dial("555-ABC");

            Assert.That(call.State, Is.EqualTo(ModemCallState.Ended));
        }

        /// <summary>
        /// Digits only are a TCP port on this computer: dialling the port another line listens
        /// on rings that line, and answering it connects both ends so a byte crosses.
        /// </summary>
        [Test]
        public void Dial_DigitsOnly_RingsTheLineOnThatPort()
        {
            int port = FreePort();
            using TcpPhoneLine callee = new TcpPhoneLine(port);
            using TcpPhoneLine caller = new TcpPhoneLine(0);

            IModemCall outgoing = caller.Dial(port.ToString());
            Assert.That(WaitFor(() => callee.RingingCall != null), Is.True, "the called line rings");
            IModemCall incoming = callee.RingingCall!;
            incoming.Answer();

            Assert.That(WaitFor(() => outgoing.State == ModemCallState.Connected), Is.True, "the caller is connected");
            Assert.That(outgoing.TrySend(0x41), Is.True);
            byte received = 0;
            Assert.That(WaitFor(() => incoming.TryReceive(out received)), Is.True, "the byte arrives");
            Assert.That(received, Is.EqualTo(0x41));

            outgoing.HangUp();
            Assert.That(WaitFor(() => incoming.State == ModemCallState.Ended), Is.True, "the far end sees the hang-up");
        }

        /// <summary>
        /// A closed line places no new call. The machine thread can still run for a moment after
        /// its machine is released, and a call placed then would never be ended by anyone.
        /// </summary>
        [Test]
        public void Dial_AfterDispose_PlacesNoCall()
        {
            int port = FreePort();
            using TcpPhoneLine far = new TcpPhoneLine(port);
            TcpPhoneLine line = new TcpPhoneLine(0);
            line.Dispose();

            IModemCall call = line.Dial(port.ToString());

            // A placed call starts as Ringing while it connects; a call that is never placed is
            // Ended from the start.
            Assert.That(call.State, Is.EqualTo(ModemCallState.Ended));
        }

        private delegate bool Condition();

        // Polls the condition until it holds or five seconds of host time pass.
        private static bool WaitFor(Condition condition)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 5)
            {
                if (condition())
                {
                    return true;
                }
                Thread.Sleep(5);
            }
            return condition();
        }

        private static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }
    }
}
