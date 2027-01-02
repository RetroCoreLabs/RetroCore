//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

using NUnit.Framework;

using RetroCore.Abstractions.Machines;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.Tests.Avalonia;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Checks every free ROM the machines name: that the machine will find it under its name, and,
    /// by hand, that the site still has it and that the machine starts with nothing else.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class EveryFreeRomTests
    {
        private const int BudgetMilliseconds = 360000;

        // More than a cursor: a few characters of text.
        private const int DrawnPixels = 500;

        [Test]
        public void EveryFreeRom_FitsItsSlot()
        {
            List<Type> types = EveryMachineStorageSlotGateTests.FindMachineTypes();
            int checkedFiles = 0;
            for (int i = 0; i < types.Count; i++)
            {
                IReadOnlyList<MachineFreeRomAttribute> free = MachineFreeRomAttribute.ForMachine(types[i]);
                for (int f = 0; f < free.Count; f++)
                {
                    string where = types[i].Name + ", " + free[f].Slot + ", " + free[f].Name;
                    MachineRomAttribute? slot = MachineRomAttribute.Find(types[i], free[f].Slot);
                    Assert.That(slot, Is.Not.Null, where + ": no such slot");
                    Assert.That(slot!.Files, Does.Contain(free[f].FileName), where + ": the machine does not look for this name");
                    if (slot.Sizes.Length > 0) Assert.That(slot.Sizes, Does.Contain(free[f].Size), where);
                    Assert.That(slot.Md5, Is.Empty, where + ": a slot with fixed checksums would refuse a free file");
                    Assert.That(free[f].Sha256, Does.Match("^[0-9a-f]{64}$"), where);
                    Assert.That(free[f].License, Is.Not.Empty, where);
                    Assert.That(free[f].Url, Does.StartWith("https://"), where);
                    Assert.That(free[f].ProjectUrl, Does.StartWith("https://"), where);
                    checkedFiles++;
                }
            }
            Assert.That(checkedFiles, Is.GreaterThanOrEqualTo(11), "the machines' free ROMs were not found");
        }

        /// <summary>
        /// Fetches the free ROMs of a machine from their sites into an empty data folder, starts the
        /// machine with nothing else and saves its screen for a person to look at.
        /// </summary>
        /// <param name="id">
        /// The machine.
        /// </param>
        /// <param name="settleSeconds">
        /// How long the machine runs on after the first thing it draws, before the picture.
        /// </param>
        [TestCase("atarist", 15)]
        [TestCase("megast", 15)]
        [TestCase("sun4m", 15)]
        [TestCase("c64", 15)]
        [TestCase("pcat486", 15)]
        [Explicit("Fetches files from the internet.")]
        public void TheMachineStartsWithTheFreeRom(string id, int settleSeconds)
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("free-rom-live");
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                // Starts without its ROM: the command says so and the notice shows.
                Assert.That(host.TryRunCommand("machine.start " + id, out string first), Is.False, first);
                Assert.That(first, Does.Contain("machine.rom.download"));
                Assert.That(host.TryRunCommand("machine.rom.download", out string answer), Is.True, answer);
                TestContext.Out.WriteLine(answer);
                Assert.That(host.TryRunCommand("machine.stop", out string stopped), Is.True, stopped);
                Assert.That(host.TryRunCommand("machine.start " + id, out string second), Is.True, second);

                uint[]? frame = null;
                int width = 0;
                int height = 0;
                long drawnAt = -1;
                Stopwatch clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < BudgetMilliseconds
                    && (drawnAt < 0 || clock.ElapsedMilliseconds < drawnAt + settleSeconds * 1000L))
                {
                    if (host.Engine.Frames.TryConsume(out uint[]? next, out int w, out int h) && next != null)
                    {
                        frame = (uint[])next.Clone();
                        width = w;
                        height = h;
                        // The first frames can still be the missing-ROM text, so an empty screen starts the wait again.
                        if (CountDrawn(frame, w * h) < DrawnPixels) drawnAt = -1;
                        else if (drawnAt < 0) drawnAt = clock.ElapsedMilliseconds;
                    }
                    Thread.Sleep(20);
                }
                Assert.That(host.Engine.HasNotice, Is.False, host.Engine.NoticeText);

                Assert.That(frame, Is.Not.Null, "the machine showed no picture");
                string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "free-rom-" + id + ".png");
                ScreenPng.Write(path, frame!, width, height);
                TestContext.Out.WriteLine(path);
                Assert.That(CountDrawn(frame!, width * height), Is.GreaterThanOrEqualTo(DrawnPixels), "the screen is empty");
            }
            finally
            {
                host.Shutdown();
            }
        }

        // Counts the pixels that differ from the first one, the background of the corner.
        private static int CountDrawn(uint[] frame, int pixels)
        {
            int drawn = 0;
            for (int i = 1; i < pixels; i++)
            {
                if (frame[i] != frame[0]) drawn++;
            }
            return drawn;
        }
    }
}
