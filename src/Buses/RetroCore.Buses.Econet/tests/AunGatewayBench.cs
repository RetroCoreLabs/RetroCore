//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.Econet.Aun;

namespace RetroCore.Buses.Econet.Tests
{
    /// <summary>
    /// A cable with one computer (station 1) and the gateway, and a network behind the gateway where
    /// stations 2 and 3 live. The computer sends and receives whole frames, the network whole datagrams.
    /// </summary>
    internal sealed class AunGatewayBench
    {
        /// <summary>
        /// Port of the test messages.
        /// </summary>
        public const byte Port = 0x99;

        private readonly NetworkEnd _network = new NetworkEnd();
        private readonly Computer _computer = new Computer(1);
        private readonly EconetBus _bus = new EconetBus();
        private readonly HandClock _clock = new HandClock();

        /// <summary>
        /// Makes the cable, the computer and the gateway.
        /// </summary>
        public AunGatewayBench()
        {
            _bus.AddDevice(_computer);
            Gateway = new EconetAunGateway(_bus, _network, localStation: 1, EconetWireFormat.Aun);
            Gateway.Clock = _clock;
            Gateway.MapStation(2, Two);
            Gateway.MapStation(3, Three);
        }

        /// <summary>
        /// Address of station 2.
        /// </summary>
        public static AunEndpoint Two { get; } = new AunEndpoint("two", 32768);

        /// <summary>
        /// Address of station 3.
        /// </summary>
        public static AunEndpoint Three { get; } = new AunEndpoint("three", 32768);

        /// <summary>
        /// The gateway.
        /// </summary>
        public EconetAunGateway Gateway { get; }

        /// <summary>
        /// The frames that came to the computer.
        /// </summary>
        public List<byte[]> Frames => _computer.Received;

        /// <summary>
        /// The datagrams the gateway sent.
        /// </summary>
        public List<byte[]> Datagrams => _network.Sent;

        /// <summary>
        /// Where each of them went.
        /// </summary>
        public List<AunEndpoint> Targets => _network.Targets;

        /// <summary>
        /// Time passes, and the gateway is called once a picture, every 20 ms.
        /// </summary>
        /// <param name="pictures">
        /// How many pictures.
        /// </param>
        public void Pass(int pictures)
        {
            for (int i = 0; i < pictures; i++)
            {
                _clock.Milliseconds += 20;
                Gateway.ServiceTimeouts();
            }
        }

        /// <summary>
        /// The computer sends a frame.
        /// </summary>
        /// <param name="frame">
        /// The bytes.
        /// </param>
        public void Send(params byte[] frame)
        {
            _computer.Send(frame);
        }

        /// <summary>
        /// A datagram comes in from the network.
        /// </summary>
        /// <param name="from">
        /// The sender.
        /// </param>
        /// <param name="datagram">
        /// The bytes.
        /// </param>
        public void Arrive(AunEndpoint from, byte[] datagram)
        {
            _network.Arrive(from, datagram);
        }

        /// <summary>
        /// Makes a datagram: type, port, control byte with bit 7 cleared, 0, number (lowest byte first), data.
        /// </summary>
        /// <param name="type">
        /// The type.
        /// </param>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <param name="control">
        /// The control byte as on the cable.
        /// </param>
        /// <param name="number">
        /// The sequence number.
        /// </param>
        /// <param name="data">
        /// The data.
        /// </param>
        /// <returns>
        /// The bytes.
        /// </returns>
        public static byte[] Datagram(int type, int port, int control, uint number, params byte[] data)
        {
            byte[] datagram = new byte[8 + data.Length];
            datagram[0] = (byte)type;
            datagram[1] = (byte)port;
            datagram[2] = (byte)(control & 0x7F);
            datagram[4] = (byte)number;
            datagram[5] = (byte)(number >> 8);
            datagram[6] = (byte)(number >> 16);
            datagram[7] = (byte)(number >> 24);
            Array.Copy(data, 0, datagram, 8, data.Length);
            return datagram;
        }

        /// <summary>
        /// The sequence number of a datagram.
        /// </summary>
        /// <param name="datagram">
        /// The bytes.
        /// </param>
        /// <returns>
        /// The number.
        /// </returns>
        public static uint Number(byte[] datagram)
        {
            return BitConverter.ToUInt32(datagram, 4);
        }

        private sealed class HandClock : TimeProvider
        {
            public long Milliseconds { get; set; }

            public override long TimestampFrequency => 1000;

            public override long GetTimestamp()
            {
                return Milliseconds;
            }
        }

        private sealed class Computer : EconetDevice
        {
            public Computer(int station)
                : base(station)
            {
            }

            public List<byte[]> Received { get; } = new List<byte[]>();

            public void Send(byte[] frame)
            {
                SendFrame(frame);
            }

            protected override void OnFrameReceived(ReadOnlySpan<byte> frame)
            {
                Received.Add(frame.ToArray());
            }
        }

        private sealed class NetworkEnd : IAunDatagramChannel
        {
            public event AunDatagramReceived? OnDatagram;

            public List<byte[]> Sent { get; } = new List<byte[]>();

            public List<AunEndpoint> Targets { get; } = new List<AunEndpoint>();

            public void Send(AunEndpoint to, ReadOnlySpan<byte> datagram)
            {
                Sent.Add(datagram.ToArray());
                Targets.Add(to);
            }

            public void Arrive(AunEndpoint from, byte[] datagram)
            {
                OnDatagram?.Invoke(from, datagram);
            }
        }
    }
}
