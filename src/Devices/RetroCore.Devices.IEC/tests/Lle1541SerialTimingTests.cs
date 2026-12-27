//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// How many bus clocks go by between a change of a serial line and the drive's answer.
    /// </summary>
    [TestFixture]
    public sealed class Lle1541SerialTimingTests
    {
        // BIT $1800 / BPL back / STA $1800: the way fast loaders wait for ATN.
        private static readonly byte[] s_answerAtn = { 0x2C, 0x00, 0x18, 0x10, 0xFB, 0x8D, 0x00, 0x18, 0x4C, 0x08, 0x03 };

        // BIT 4 clocks and a taken BPL 3: ATN can fall at 7 places in the loop.
        private const int LoopClocks = 7;

        /// <summary>
        /// The drive sees ATN in the last clock of BIT. BPL takes 2 clocks and STA 4, and the level is on the
        /// line when the clock of the store is over: 7 clocks at the earliest, one more for each clock the
        /// loop was away from its read.
        /// </summary>
        [Test]
        public void AnswerToAtn_Takes7To13Clocks()
        {
            int earliest = int.MaxValue;
            int latest = 0;
            for (int place = 0; place < LoopClocks; place++)
            {
                int clocks = ClocksToAnswer(place);
                earliest = System.Math.Min(earliest, clocks);
                latest = System.Math.Max(latest, clocks);
            }
            Assert.That(earliest, Is.EqualTo(7));
            Assert.That(latest, Is.EqualTo(7 + LoopClocks - 1));
        }

        private static int ClocksToAnswer(int place)
        {
            IECBus bus = new IECBus();
            Lle1541Drive drive = new Lle1541Drive(new byte[0x4000]);
            bus.AddDevice(drive);
            drive.Step();   // the reset
            drive.Poke(0x1802, 0x1A);
            drive.Poke(0x1800, 0x00);
            for (int i = 0; i < s_answerAtn.Length; i++)
            {
                drive.Poke(0x0300 + (uint)i, s_answerAtn[i]);
            }
            drive.Cpu.Registers.State.PC = 0x0300;
            drive.Cpu.Registers.State.A = 0x08;   // PB3: CLK low
            HostLines host = new HostLines();
            bus.AddDevice(host);
            for (int i = 0; i < 10 * LoopClocks + place; i++)
            {
                bus.Clock();
            }

            host.PullAtn();
            int clocks = 0;
            while (!bus.IsAsserted(IECLine.Clk) && clocks < 100)
            {
                bus.Clock();
                clocks++;
            }
            // The last clock is the one whose start already shows the answer.
            return clocks - 1;
        }

        // The computer's side of the bus.
        private sealed class HostLines : IECDevice
        {
            public HostLines()
                : base(ControllerDeviceNumber)
            {
            }

            public void PullAtn() => Assert(IECLine.Atn);

            protected override void OnBusChanged(IECLine busState)
            {
            }
        }
    }
}
