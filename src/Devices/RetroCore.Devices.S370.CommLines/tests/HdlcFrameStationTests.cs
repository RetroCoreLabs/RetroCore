//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading;
using NUnit.Framework;
using RetroIO.Protocols.Hdlc;

namespace RetroCore.Devices.S370.CommLines.Tests
{
    /// <summary>The far end of an SDLC line as HDLC frames over TCP (RetroIO.Protocols.Hdlc's byte-stuffed stream).</summary>
    [TestFixture]
    public sealed class HdlcFrameStationTests
    {
        /// <summary>A frame with a flag and an escape in it, so both are escaped in the stream.</summary>
        private static readonly byte[] First = { 0xC1, 0x10, 0x7E, 0x7D, 0x01, 0x02, 0x03 };

        private static readonly byte[] Second = { 0xC1, 0x93 };

        private HdlcFrameStation _station = null!;
        private CommLine _line = null!;
        private TcpClient _client = null!;
        private bool _nrzi;
        private int _bursts;
        private long _time;

        [TearDown]
        public void TearDown()
        {
            _client?.Close();
            _station?.Dispose();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void A_frame_from_the_line_goes_over_tcp_byte_for_byte_as_the_encoder_makes_it(bool nrzi)
        {
            Open(nrzi);
            SendOnLine(Bits(First) + Bits(Second));
            Assert.That(Read(Encoded(First).Length), Is.EqualTo(Encoded(First)));
            Assert.That(Read(Encoded(Second).Length), Is.EqualTo(Encoded(Second)));
            Assert.That(Encoded(First), Does.Contain((byte)0x5E).And.Contain((byte)0x5D), "the flag and the escape are escaped");
            Assert.That(_station.FramesToTcp, Is.EqualTo(2));
        }

        [Test]
        public void A_frame_with_a_bad_check_or_an_abort_from_the_line_is_dropped()
        {
            Open(false);
            char[] bad = Bits(First).ToCharArray();

            // A bit of the control field (after 16 zeros, the flag and the address), turned over.
            bad[16 + 8 + 8 + 2] = bad[16 + 8 + 8 + 2] == '1' ? '0' : '1';
            string aborted = Bits(Second).Substring(0, 16 + 8 + 12) + "11111111";
            SendOnLine(new string(bad) + aborted + Bits(Second));
            Assert.That(Read(Encoded(Second).Length), Is.EqualTo(Encoded(Second)));
            Run(() => _time > 20_000_000);
            Assert.That(_client.Available, Is.Zero, "only the good frame came");
            Assert.That(_station.DroppedFromLine, Is.EqualTo(2), "the bad check, and the 16 zeros between its closing flag and the next flag; an abort is not counted");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Frames_from_tcp_are_played_onto_the_line_in_one_burst_with_flags_and_their_check(bool nrzi)
        {
            Open(nrzi);

            // One write, so both frames wait when the first is played.
            byte[] first = Encoded(First);
            byte[] both = new byte[first.Length + Encoded(Second).Length];
            first.CopyTo(both, 0);
            Encoded(Second).CopyTo(both, first.Length);
            Write(both);

            // Both are taken from TCP before the line runs on, so the second waits when the first ends.
            Stopwatch watch = Stopwatch.StartNew();
            while (_station.FramesFromTcp < 2 && watch.ElapsedMilliseconds < 10_000) Thread.Yield();
            List<byte[]> frames = ReceiveFromLine(2);
            Assert.That(frames[0], Is.EqualTo(First));
            Assert.That(frames[1], Is.EqualTo(Second));
            Assert.That(_line.CarrierDetect, Is.False, "the carrier goes after the last frame's flag");
            Assert.That(_bursts, Is.EqualTo(1), "both frames in one carrier");
            Assert.That(_station.FramesToLine, Is.EqualTo(2));
        }

        [Test]
        public void A_frame_from_tcp_with_a_bad_check_aborted_or_too_long_is_dropped()
        {
            Open(false);
            byte[] bad = Encoded(First);
            bad[2] ^= 0x04;
            Write(bad);

            // An escape followed by a flag is an abort on a byte-stuffed link.
            Write(new byte[] { 0x7E, 0xC1, 0x10, 0x7D, 0x7E });
            Write(Encoded(new byte[HdlcFrameStation.MaximumFrame - 1]));
            byte[] longest = new byte[HdlcFrameStation.MaximumFrame - 2];
            longest[0] = 0xC1;
            longest[1] = 0x00;
            longest[^1] = 0x7E;
            Write(Encoded(longest));
            Write(Encoded(Second));

            List<byte[]> frames = ReceiveFromLine(2);
            Assert.That(frames[0], Is.EqualTo(longest), "the longest frame, 4105 bytes with its check");
            Assert.That(frames[1], Is.EqualTo(Second));
            Assert.That(_station.DroppedFromTcp, Is.EqualTo(3));
        }

        [Test]
        public void The_line_file_takes_station_hdlc()
        {
            CommLineSettings line = CommLineFile.Parse("line 020 station=hdlc nrzi=on call=127.0.0.1:4000").Lines[0x20];
            Assert.That((line.Station, line.Nrzi, line.CallHost, line.CallPort), Is.EqualTo((CommLineStationKind.Hdlc, true, "127.0.0.1", 4000)));
            using HdlcFrameStation station = (HdlcFrameStation)line.CreateStation()!;
            Assert.That(station.CallTarget, Is.EqualTo("127.0.0.1:4000"));
            Assert.That(CommLineFile.Help, Does.Contain("hdlc"));
        }

        private static byte[] Encoded(byte[] frame) => HdlcEncoder.Encode(frame, HdlcFrameStation.Options);

        private void Open(bool nrzi)
        {
            _nrzi = nrzi;
            _bursts = 0;
            CommLineSettings settings = new CommLineSettings { Station = CommLineStationKind.Hdlc, TurnaroundNanoseconds = 1_000_000, Nrzi = nrzi };
            _station = new HdlcFrameStation(settings);
            _line = new CommLine(settings, _station);
            _station.Start();
            _client = new TcpClient();
            _client.Connect("127.0.0.1", _station.Port);
            _client.ReceiveTimeout = 10_000;
            Run(() => _station.Connected);
        }

        /// <summary>The bits of one transmission of a frame, as a station on the line sends it.</summary>
        private string Bits(byte[] frame)
        {
            SdlcBitSender sender = new SdlcBitSender(frame.Length + 8, _nrzi);
            sender.Begin();
            sender.Add(frame[0], frame[1], frame.AsSpan(2));
            return LineTests.Send(sender);
        }

        private void SendOnLine(string bits)
        {
            _line.SetControls(true, true, _time);
            Run(() => _line.ClearToSend(_time));
            for (int i = 0; i < bits.Length; i++)
            {
                _time = _line.NextBit(_time);
                _line.Bit(true, bits[i] == '1', _time);
            }

            _line.SetControls(true, false, _time);
        }

        private List<byte[]> ReceiveFromLine(int count)
        {
            SdlcBitReceiver receiver = new SdlcBitReceiver(HdlcFrameStation.MaximumFrame, _nrzi);
            List<byte[]> frames = new List<byte[]>();
            Run(() => _line.CarrierDetect);
            Stopwatch watch = Stopwatch.StartNew();
            bool carrier = false;
            while (_line.CarrierDetect || frames.Count < count)
            {
                if (watch.ElapsedMilliseconds > 10_000) Assert.Fail("the frames did not come");
                if (_line.CarrierDetect && !carrier) _bursts++;
                carrier = _line.CarrierDetect;
                _time = _line.NextBit(_time);
                if (receiver.Receive(_line.Bit(false, true, _time))) frames.Add(receiver.Frame.ToArray());
            }

            return frames;
        }

        private void Write(byte[] bytes) => _client.GetStream().Write(bytes);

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
