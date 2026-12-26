//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using NUnit.Framework;

namespace RetroCore.Devices.S370.CommLines.Tests
{
    /// <summary>Two lines over TCP, one listening and one calling: a line between two machines.</summary>
    [TestFixture]
    public sealed class TcpLineCallTests
    {
        private TcpLineStation? _listening;
        private TcpLineStation? _calling;
        private CommLine _a = null!;
        private CommLine _b = null!;
        private long _time;

        [TearDown]
        public void TearDown()
        {
            _calling?.Dispose();
            _listening?.Dispose();
        }

        [Test]
        public void A_calling_line_and_a_listening_line_carry_bits_and_request_to_send_both_ways()
        {
            _listening = Listening(0);
            _listening.Start();
            _calling = Calling(_listening.Port);
            _calling.Start();
            Assert.That(_calling.Port, Is.EqualTo(-1));
            Assert.That(_calling.CallTarget, Is.EqualTo("127.0.0.1:" + _listening.Port));
            Run(() => _listening.Connected && _calling.Connected);

            Assert.That(Cross(_a, _b, "0111111010110011"), Does.Contain("0111111010110011"));
            Assert.That(Cross(_b, _a, "1100101101111110"), Does.Contain("1100101101111110"));
        }

        [Test]
        public void A_calling_line_calls_again_until_the_far_end_is_there_and_after_it_went()
        {
            int port = FreePort();
            _listening = Listening(port);
            _calling = Calling(port);
            _calling.Start();

            // Nobody listens yet: the calls fail and the line has no far end.
            Run(() => _time >= 50_000_000);
            Assert.That(_calling.Connected, Is.False);

            _listening.Start();
            Run(() => _listening.Connected && _calling.Connected);

            // The far end goes; the calling line loses it, and finds the next one on the same port.
            _listening.Dispose();
            Run(() => !_calling.Connected);
            _listening = Listening(port);
            _listening.Start();
            Run(() => _listening.Connected && _calling.Connected);
            Assert.That(Cross(_b, _a, "0110"), Does.Contain("0110"));
        }

        private static int FreePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private static CommLineSettings Settings(string? callHost, int port) => new CommLineSettings
        {
            Station = CommLineStationKind.Tcp,
            TurnaroundNanoseconds = 1_000_000,
            Port = callHost == null ? port : 0,
            CallHost = callHost,
            CallPort = callHost == null ? 0 : port,
        };

        private TcpLineStation Listening(int port)
        {
            CommLineSettings settings = Settings(null, port);
            TcpLineStation station = new TcpLineStation(settings);
            _a = new CommLine(settings, station);
            return station;
        }

        private TcpLineStation Calling(int port)
        {
            CommLineSettings settings = Settings("127.0.0.1", port);
            TcpLineStation station = new TcpLineStation(settings);
            _b = new CommLine(settings, station);
            return station;
        }

        /// <summary>Send bits from one line with request to send on, and take what the other receives while its carrier is on.</summary>
        private string Cross(CommLine from, CommLine to, string bits)
        {
            from.SetControls(true, true, _time);
            Run(() => from.ClearToSend(_time) && to.CarrierDetect);
            for (int i = 0; i < bits.Length; i++)
            {
                _time = from.NextBit(_time);
                from.Bit(true, bits[i] == '1', _time);
            }

            from.SetControls(true, false, _time);
            string received = string.Empty;
            Stopwatch watch = Stopwatch.StartNew();
            while (to.CarrierDetect)
            {
                if (watch.ElapsedMilliseconds > 10_000) Assert.Fail("the carrier did not go");
                _time = to.NextBit(_time);
                received += to.Bit(false, true, _time) ? '1' : '0';
                Thread.Yield();
            }

            return received;
        }

        private void Run(Func<bool> until)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (!until())
            {
                if (watch.ElapsedMilliseconds > 15_000) Assert.Fail("not in time");
                _time += 1_000_000;
                _a.Advance(_time);
                _b.Advance(_time);
                Thread.Sleep(1);
            }
        }
    }
}
