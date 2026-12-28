//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Buses.ATA.Tests
{
    /// <summary>
    /// An IDE channel is not clocked while no drive is busy, and ends each command on the same tick as one
    /// clocked on every clock.
    /// </summary>
    [TestFixture]
    [Category("ATA")]
    public sealed class AtaBusSleepTests
    {
        private const double CpuHz = 25_000_000;

        // A channel with two drives, and its interrupt changes with the test's time.
        private sealed class Channel
        {
            internal readonly AtaBus Bus = new AtaBus();
            internal readonly List<string> Changes = new List<string>();
            internal long Now;

            internal Channel()
            {
                Bus.AttachDevice(new RamAtaDevice(new TestAtaConfig(), 0), 0);
                Bus.AttachDevice(new RamAtaDevice(new TestAtaConfig(), 1), 1);
                Bus.Reset();
                Bus.OnInterruptChange += asserted => Changes.Add(Now + (asserted ? " on" : " off"));
            }

            internal void Command(AtaCommand command, int drive, byte lba)
            {
                Bus.WriteRegister(AtaRegister.DriveHead, (byte)(0x40 | (drive << 4)));
                Bus.WriteRegister(AtaRegister.SectorCount, 1);
                Bus.WriteRegister(AtaRegister.LbaLow, lba);
                Bus.WriteRegister(AtaRegister.Command, (byte)command);
            }
        }

        /// <summary>
        /// Commands to both drives, at uneven times and one before the last has ended: the same status,
        /// data and interrupt changes at the same ticks, for a small part of the calls.
        /// </summary>
        [Test]
        public void SleepingChannel_MatchesOneClockedEveryClock()
        {
            var sleeper = new Channel();
            var awake = new Channel();
            var check = new SleepCheck(CpuHz, AtaBus.ClockHz, sleeper.Bus, awake.Bus);
            uint seed = 4711;
            for (int round = 0; round < 40; round++)
            {
                seed = seed * 1103515245 + 12345;
                AtaCommand command = (round % 3) switch { 0 => AtaCommand.IdentifyDevice, 1 => AtaCommand.ReadSectors, _ => AtaCommand.WriteSectors };
                sleeper.Command(command, round & 1, (byte)round);
                awake.Command(command, round & 1, (byte)round);
                int ticks = 1 + (int)((seed >> 16) % 60_000);
                for (int i = 0; i < ticks; i++)
                {
                    check.Tick();
                    sleeper.Now++;
                    awake.Now++;
                    if (i % 997 == 0) Assert.That(sleeper.Bus.ReadAltStatus(), Is.EqualTo(awake.Bus.ReadAltStatus()), "round " + round + ", tick " + i);
                }
                for (int word = 0; word < 256; word++)
                {
                    if (command == AtaCommand.WriteSectors)
                    {
                        sleeper.Bus.WriteData((ushort)(seed + word));
                        awake.Bus.WriteData((ushort)(seed + word));
                    }
                    else
                    {
                        Assert.That(sleeper.Bus.ReadData(), Is.EqualTo(awake.Bus.ReadData()));
                    }
                }
                Assert.That(sleeper.Bus.ReadRegister(AtaRegister.Status), Is.EqualTo(awake.Bus.ReadRegister(AtaRegister.Status)));
            }

            Assert.That(awake.Changes.Count, Is.GreaterThan(40), "the commands interrupt");
            Assert.That(sleeper.Changes, Is.EqualTo(awake.Changes));
            Assert.That(check.SleeperCalls, Is.LessThan(check.Clocks / 10), "calls of the sleeping channel");
        }
    }
}
