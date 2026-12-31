//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net.Sockets;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using NUnit.Framework;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;

namespace RetroCore.Debugger.Dap.Server.Tests
{
    /// <summary>
    /// What the Debug Adapter Protocol says about order and about what is announced.
    /// </summary>
    [TestFixture]
    public class ProtocolOrderTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
        }

        [TearDown]
        public void TearDown() => _session.Dispose();

        // The next message on the wire, as it lies there: a client class sorts answers from events.
        private static DapMessage Read(NetworkStream wire) => DapMessageParser.Parse(ContentLengthReader.Read(wire));

        private static void Ask(NetworkStream wire, int seq, string command)
            => ContentLengthWriter.Write(wire, DapMessageParser.Serialize(new DapRequest { Seq = seq, Command = command }));

        [Test]
        public void TheAnswerComesBeforeTheEventItCauses()
        {
            _session.StartTcp(0);
            using TcpClient tcp = new TcpClient("127.0.0.1", _session.TcpPort) { ReceiveTimeout = 20_000 };
            NetworkStream wire = tcp.GetStream();

            Ask(wire, 1, DapCommands.Initialize);
            Assert.That(Read(wire), Is.TypeOf<DapResponse>(), "no event before the answer to initialize");
            Assert.That(((DapEvent)Read(wire)).Event, Is.EqualTo(DapEventNames.Initialized));

            Ask(wire, 2, DapCommands.StepIn);
            Assert.That(Read(wire), Is.TypeOf<DapResponse>());
            Assert.That(((DapEvent)Read(wire)).Event, Is.EqualTo(DapEventNames.Stopped));
        }

        [Test]
        public void WhatWorksIsAnnounced()
        {
            Capabilities said = DapSessionOptions.CreateDefaultCapabilities();

            Assert.That(said.SupportsFunctionBreakpoints, Is.True);
            Assert.That(said.SupportsConditionalBreakpoints, Is.True);
            Assert.That(said.SupportsHitConditionalBreakpoints, Is.True);
            Assert.That(said.SupportsLogPoints, Is.True);
            Assert.That(said.SupportsEvaluateForHovers, Is.True);
            Assert.That(said.SupportsExceptionInfoRequest, Is.True);
        }

        /// <summary>
        /// A message in a loop: a hundred lines a second go out, and the next stop tells how many did not.
        /// </summary>
        [Test]
        public void ALogMessageInALoop_IsLimited_AndTheRestIsCounted()
        {
            const int Arrivals = 100_000;
            using InProcessTransport transport = new InProcessTransport(_session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            long lines = 0;
            long leftOut = 0;
            client.Output += body =>
            {
                if (body.Output.StartsWith('(')) leftOut += long.Parse(body.Output.AsSpan(1, body.Output.IndexOf(' ') - 1), System.Globalization.CultureInfo.InvariantCulture);
                else lines++;
            };
            client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x100", LogMessage = "here" });

            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < Arrivals; i++) Assert.That(_session.ShouldBreak(0x100), Is.False);
            double seconds = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds;
            _machine.MockCpu.TriggerStop(StopMode.PAUSED, "test");

            Assert.That(lines + leftOut, Is.EqualTo(Arrivals), "every line was sent or counted");
            Assert.That(lines, Is.LessThanOrEqualTo(DapDebugSession.MaxLogLinesPerSecond * ((int)seconds + 1)));
            Assert.That(leftOut, Is.GreaterThan(0));
        }
    }
}
