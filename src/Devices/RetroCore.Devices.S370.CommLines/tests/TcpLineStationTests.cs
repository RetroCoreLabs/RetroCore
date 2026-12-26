//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading;
using NUnit.Framework;

namespace RetroCore.Devices.S370.CommLines.Tests
{
    /// <summary>The far end over TCP.</summary>
    [TestFixture]
    public sealed class TcpLineStationTests
    {
        private TcpLineStation _station = null!;
        private CommLine _line = null!;
        private TcpClient _client = null!;
        private long _time;

        [SetUp]
        public void SetUp()
        {
            CommLineSettings settings = new CommLineSettings { Switched = true, Station = CommLineStationKind.Tcp, TurnaroundNanoseconds = 1_000_000 };
            _station = new TcpLineStation(settings);
            _line = new CommLine(settings, _station);
            _station.Start();
            _time = 0;
            _client = new TcpClient();
            _client.Connect("127.0.0.1", _station.Port);
            _client.ReceiveTimeout = 10_000;
        }

        [TearDown]
        public void TearDown()
        {
            _client.Close();
            _station.Dispose();
        }

        [Test]
        public void A_connection_rings_and_bits_go_both_ways_at_the_line_speed()
        {
            Send(1, 1);
            Run(() => _line.RingIndicator);
            Assert.That(Read(4), Is.EqualTo(new byte[] { 1, 0, 1, 1 }));
            _line.SetControls(true, true, _time);
            Assert.That(_line.DataSetReady, Is.True);
            Assert.That(Read(4), Is.EqualTo(new byte[] { 2, 0, 1, 1 }));
            Run(() => _line.ClearToSend(_time));
            string sent = "0111111010";
            for (int i = 0; i < sent.Length; i++)
            {
                _time = _line.NextBit(_time);
                _line.Bit(true, sent[i] == '1', _time);
            }

            _line.SetControls(true, false, _time);
            Assert.That(Read(7), Is.EqualTo(new byte[] { 3, 0, 4, 0, 10, 0x7E, 0x01 }));
            Assert.That(Read(4), Is.EqualTo(new byte[] { 2, 0, 1, 0 }));

            Send(2, 1);
            Send(3, 0, 10, 0x7E, 0x02);
            Send(2, 0);
            Run(() => _line.CarrierDetect);
            string received = string.Empty;
            while (_line.CarrierDetect)
            {
                _time = _line.NextBit(_time);
                received += _line.Bit(false, true, _time) ? '1' : '0';
            }

            Assert.That(received, Does.Contain("0111111001"));
        }

        [Test]
        public void The_end_of_the_connection_is_the_end_of_data_set_ready()
        {
            Send(1, 1);
            _line.SetControls(true, false, 0);
            Run(() => _line.DataSetReady);
            _client.Close();
            Run(() => !_line.DataSetReady);
        }

        [Test]
        public void A_peer_that_breaks_the_rules_is_cut_off()
        {
            Send(2, 1);
            Assert.That(_client.GetStream().Read(new byte[1]), Is.Zero);
            Assert.That(_line.RingIndicator, Is.False);
        }

        private void Send(byte type, params byte[] payload)
        {
            byte[] record = new byte[3 + payload.Length];
            record[0] = type;
            record[2] = (byte)payload.Length;
            payload.CopyTo(record, 3);
            _client.GetStream().Write(record);
        }

        private byte[] Read(int count)
        {
            byte[] bytes = new byte[count];
            _client.GetStream().ReadExactly(bytes);
            return bytes;
        }

        private void Run(Func<bool> until)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (!until())
            {
                if (watch.ElapsedMilliseconds > 10_000) Assert.Fail("not in time");
                _time += 1_000_000;
                _line.Advance(_time);
                Thread.Yield();
            }
        }
    }
}
