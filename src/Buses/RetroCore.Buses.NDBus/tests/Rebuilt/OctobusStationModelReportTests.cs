//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.Tests.ControllerOctobus;
using RetroCore.CPU.Microcode.ND5000UC;

namespace RetroCore.Buses.NDBus.Tests.Rebuilt
{
    /// <summary>
    /// The ND-5000 station tells SINTRAN which processor model and microprogram version it runs. It
    /// reads both from the control store, also when that store belongs to the microcode processor and
    /// nothing was loaded through the station itself.
    /// </summary>
    [TestFixture]
    public class OctobusStationModelReportTests
    {
        private const ushort Command = 0x8000, Multibyte = 0x0020, Start = 0x0010;

        [Test]
        public void StartedOnTheProcessorsOwnControlStore_ReportsTheModelAndVersionInIt()
        {
            ControlStore store = new ControlStore();
            // The last 16 bits of word 1 are the version and of word 7 the model: 2E9A and 38 in MICRO-5800-B30.
            store.WriteWord(1, 0UL, 0x2E9AUL);
            store.WriteWord(7, 0UL, 0x0038UL);
            NDBusOctobus card = new NDBusOctobus(thumbwheel: 0);
            card.AttachCpu(new ConformanceMockCpu()); // gives the card its ND-5000 station
            OctobusND5000Station station = card.ND5000Station!;
            station.AttachControlStore(store);

            Send(station, 0x0E, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00); // CMSYSPAR
            Send(station, 0x11, 0x00, 0x00, 0x08, 0x00);             // LPARP
            Send(station, 0x36, 0x00, 0x00);                         // STARTMIC
            Send(station, 0x31);                                     // ENKICK: the report is sent now

            string[] log = station.SnapshotAccpExchangeLog();
            Assert.That(log, Has.Some.Contains("csWord7=0x0038 packedModel=0x38").And.Some.Contains("csWord1=0x2E9A version=0x2E9A"));
        }

        /// <summary>Sends one command from ND-100 station 1, line 9, to the station's control processor.</summary>
        private static void Send(OctobusND5000Station station, params byte[] body)
        {
            station.HandleFrame(Frame(Command | Multibyte | Start, 3), 1);
            station.HandleFrame(Frame(0, 9), 1);
            station.HandleFrame(Frame(0, (byte)body.Length), 1);
            for (int i = 0; i < body.Length; i++) station.HandleFrame(Frame(0, body[i]), 1);
            station.HandleFrame(Frame(Command | Multibyte, 3), 1);
        }

        private static ushort Frame(int flags, byte info) => (ushort)(flags | (1 << 8) | info);
    }
}
