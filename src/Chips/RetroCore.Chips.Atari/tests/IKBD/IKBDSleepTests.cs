//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.Atari.IKBD;
using RetroCore.Testing;

namespace RetroCore.Chips.Atari.Tests.IKBD
{
    /// <summary>
    /// The keyboard controller sleeps between its scans and bytes and sends the same bytes on the same ticks as one
    /// that gets every clock.
    /// </summary>
    [TestFixture]
    public sealed class IKBDSleepTests
    {
        // The clocks of an Atari ST.
        private const double CpuHz = 8_000_000;
        private const double IkbdHz = 500_000;

        // Commands of every kind: mouse and joystick modes, monitoring, pause and resume, the clock, reset.
        private static readonly byte[][] Commands =
        {
            new byte[] { 0x08 }, new byte[] { 0x0A, 2, 2 }, new byte[] { 0x0B, 2, 3 }, new byte[] { 0x0D }, new byte[] { 0x11 },
            new byte[] { 0x12 }, new byte[] { 0x13 }, new byte[] { 0x14 }, new byte[] { 0x15 }, new byte[] { 0x16 },
            new byte[] { 0x17, 2 }, new byte[] { 0x18 }, new byte[] { 0x19, 1, 1, 2, 2, 3, 3 }, new byte[] { 0x1A }, new byte[] { 0x1C },
            new byte[] { 0x80, 0x01 },
        };

        /// <summary>
        /// Random commands, keys, mouse movement and joystick switches at random moments.
        /// </summary>
        /// <param name="seed">
        /// The random numbers to use.
        /// </param>
        [Test]
        public void Sleeping_SendsTheSameBytesOnTheSameTicks([Values(1, 2, 3, 4)] int seed)
        {
            int tick = 0;
            List<string> sleeperBytes = new List<string>();
            List<string> awakeBytes = new List<string>();
            IKBDController sleeper = New(sleeperBytes, () => tick);
            IKBDController awake = New(awakeBytes, () => tick);
            SleepCheck check = new SleepCheck(CpuHz, IkbdHz, sleeper, awake);
            IKBDController[] both = { sleeper, awake };
            Random random = new Random(seed);
            int next = 50;

            for (tick = 0; tick < 12_000_000; tick++)
            {
                check.Tick();
                if (tick != next) continue;
                next += random.Next(1, 60_000);

                int what = random.Next(6);
                int a = random.Next(-20, 20);
                int b = random.Next(-20, 20);
                byte key = (byte)random.Next(1, 0x73);
                byte[] command = Commands[random.Next(Commands.Length)];
                foreach (IKBDController ikbd in both)
                {
                    if (what == 0) foreach (byte part in command) ikbd.ReceiveFromHost(part);
                    else if (what == 1) ikbd.SendKeyDown(key);
                    else if (what == 2) ikbd.SendKeyUp(key);
                    else if (what == 3) ikbd.AccumulateMouse(a, b, a > 10, b > 10);
                    else if (what == 4) ikbd.SetJoystick(key & 1, (byte)(b & 0x8F));
                    else if (a > 0) ikbd.SendMouseButtons(b > 0, b > 10);
                    else ikbd.SendMousePacket(a, b, b > 0, false);
                }
            }

            Assert.That(sleeperBytes, Is.EqualTo(awakeBytes));
            Assert.That(awakeBytes, Has.Count.GreaterThan(100));
        }

        /// <summary>
        /// A key while the controller sleeps goes out one byte time later, not at its next scan.
        /// </summary>
        [Test]
        public void AKey_WakesTheSleepingController()
        {
            int tick = 0;
            List<string> sleeperBytes = new List<string>();
            List<string> awakeBytes = new List<string>();
            IKBDController sleeper = New(sleeperBytes, () => tick);
            IKBDController awake = New(awakeBytes, () => tick);
            SleepCheck check = new SleepCheck(CpuHz, IkbdHz, sleeper, awake);
            for (tick = 0; tick < 4_000_003; tick++) check.Tick();
            long calls = check.SleeperCalls;
            Assert.That(calls, Is.LessThan(check.Clocks / 100), $"calls for {check.Clocks} clocks");

            sleeper.SendKeyDown(0x1E);
            awake.SendKeyDown(0x1E);
            for (; tick < 4_100_000; tick++) check.Tick();

            Assert.That(sleeperBytes, Is.EqualTo(awakeBytes));
            Assert.That(awakeBytes[^1], Does.EndWith(" 1E"));
        }

        private static IKBDController New(List<string> bytes, Func<int> now)
        {
            IKBDController ikbd = new IKBDController("IKBD");
            ikbd.OnSendByte += b => bytes.Add($"{now()} {b:X2}");
            ikbd.Reset();
            ikbd.PowerOn();
            return ikbd;
        }
    }
}
