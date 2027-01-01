//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>The story of the Econet: the frames of the stations, told as messages.</summary>
    [TestFixture]
    public class EconetTransferStoryTests
    {
        private sealed class TestStation : EconetDevice
        {
            public TestStation(int stationNumber) : base(stationNumber)
            {
            }

            public void Send(params byte[] frame) => SendFrame(frame);

            protected override void OnFrameReceived(ReadOnlySpan<byte> frame)
            {
            }
        }

        private EconetBus _bus = null!;
        private TestStation _user = null!;
        private TestStation _server = null!;
        private EconetBusActivitySource _trace = null!;
        private ulong _now;

        /// <summary>A user's station, a file server's, and the recording on.</summary>
        [SetUp]
        public void SetUp()
        {
            _now = 0;
            _bus = new EconetBus();
            _user = new TestStation(1);
            _server = new TestStation(254);
            _bus.AddDevice(_user);
            _bus.AddDevice(_server);
            _trace = (EconetBusActivitySource)_bus.GetBusTrace("Econet", () => _now += 10);
            _trace.SetTracing(true);
        }

        /// <summary>A question to the file server: the four frames are one message.</summary>
        [Test]
        public void AFourWayHandshake_IsOneMessage()
        {
            Ask(0x99, 0x90, 25, 0, 0, 0);

            Assert.That(_trace.Transfers, Has.Count.EqualTo(1));
            BusTransfer asked = _trace.Transfers[0];
            Assert.That(asked.What, Does.Contain("the version of the file server"));
            Assert.That(asked.Result, Is.EqualTo("OK"));
            Assert.That(asked.DataFromDevice, Is.EqualTo(new byte[] { 0x90, 25, 0, 0, 0 }));
            Assert.That(asked.Steps, Has.Count.EqualTo(4), "scout, acknowledge, data, acknowledge");
            Assert.That(asked.FirstRecord, Is.EqualTo(1));
            Assert.That(asked.LastRecord, Is.EqualTo(4));
            Assert.That(_trace.MemberName(254), Is.EqualTo("file server (station 254)"), "learnt from its port");
            Assert.That(_trace.MemberName(1), Is.EqualTo("station 1"));
        }

        /// <summary>The server says no: the words it sent are the reason.</summary>
        [Test]
        public void ARefusal_GivesTheServersOwnWords()
        {
            Ask(0x99, 0x90, 2, 0, 0, 0);
            byte[] words = System.Text.Encoding.ASCII.GetBytes("Not found\r");
            byte[] answer = new byte[6 + words.Length];
            answer[0] = 1;
            answer[2] = 254;
            answer[4] = 0;
            answer[5] = 0xD6;
            words.CopyTo(answer, 6);
            _server.Send(1, 0, 254, 0, 0x80, 0x90);
            _user.Send(254, 0, 1, 0);
            _server.Send(answer);
            _user.Send(254, 0, 1, 0);

            BusTransfer no = _trace.Transfers[1];
            Assert.That(no.IsFailed, Is.True);
            Assert.That(no.Cause, Is.EqualTo("The file server says no: \"Not found\" (error D6h)."));
        }

        /// <summary>A scout nobody answers, seen when the sender tries something else.</summary>
        [Test]
        public void AScoutNobodyAnswers_IsNotOk()
        {
            _user.Send(77, 0, 1, 0, 0x80, 0x99);
            _user.Send(77, 0, 1, 0, 0x80, 0x99);

            BusTransfer call = _trace.Transfers[0];
            Assert.That(call.IsFinished, Is.True);
            Assert.That(call.Result, Is.EqualTo("nobody answers"));
            Assert.That(call.Cause, Does.StartWith("Station 77 did not answer"));
        }

        private void Ask(byte port, params byte[] data)
        {
            byte[] frame = new byte[4 + data.Length];
            frame[0] = 254;
            frame[2] = 1;
            data.CopyTo(frame, 4);
            _user.Send(254, 0, 1, 0, 0x80, port);
            _server.Send(1, 0, 254, 0);
            _user.Send(frame);
            _server.Send(1, 0, 254, 0);
        }
    }
}
