//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;

using RetroCore.Abstractions.Chips;
using RetroCore.Desktop.Hosting;
using RetroCore.Desktop.Themes;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Saves pictures of the Chip Inspector over real, running machines, for a person to look at.
    /// </summary>
    /// <remarks>
    /// No check can say whether a window reads well, so these tests only make sure that the chip is there and that a
    /// picture was made. The folder is the run setting <c>InspectorPictures</c>, or <c>screenshots</c> beside the test.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class ChipInspectorPictureTests
    {
        private const string RootPrefix = "RetroCoreInspectorPictures";
        private const int NormalWidth = 1240;
        private const int NormalHeight = 760;
        private const int NarrowWidth = 860;
        private const int NarrowHeight = 600;

        /// <summary>
        /// Starts a machine, lets it work, and takes each named chip in the light and the dark theme at two sizes.
        /// </summary>
        /// <param name="machineId">
        /// The machine's name in the catalogue.
        /// </param>
        /// <param name="machineType">
        /// Its class, whose ROM files are copied into the test's own folder.
        /// </param>
        /// <param name="seconds">
        /// How long it runs before the first picture.
        /// </param>
        /// <param name="chips">
        /// Class names of the chips, with a comma between.
        /// </param>
        /// <param name="needsRom">
        /// False to show the chips of a machine that has no ROM installed, as they are after power-on.
        /// </param>
        [AvaloniaTest]
        [Explicit("Makes pictures to look at; needs the ROM files of the machines.")]
        [TestCase("c64", typeof(RetroCore.Machines.C64.C64Machine), 6, "6569,SID,CIA", true)]
        [TestCase("dragon32", typeof(RetroCore.Machines.Dragon.Dragon32Machine), 5, "6821,6847,6883", true)]
        [TestCase("pcat486", typeof(RetroCore.Machines.PCAT.PcAt486Machine), 12, "VGA,8253,8259", true)]
        [TestCase("sun4m-ss5", typeof(RetroCore.Machines.Sun4m.Sun4mSs5Machine), 15, "8530,Esp,ControlSpace,CgSix,Dma2Reg", true)]
        [TestCase("zxspectrum128", typeof(RetroCore.Machines.ZXSpectrum.ZXSpectrum128Machine), 5, "AY,AY38910,Ula", true)]
        [TestCase("nd100", typeof(RetroCore.Machines.ND100.ND100Machine), 3, "Clock,Terminal", false)]
        [TestCase("amiga500", typeof(RetroCore.Machines.Amiga.Amiga500Machine), 2, "Agnus,Denise,Paula,Keyboard", false)]
        public async Task Pictures(string machineId, Type machineType, int seconds, string chips, bool needsRom)
        {
            using TempRetroCoreRoot root = needsRom
                ? TempRetroCoreRoot.CreateWithRoms(RootPrefix, machineType)
                : TempRetroCoreRoot.Create(RootPrefix);
            string folder = TestContext.Parameters.Get("InspectorPictures", Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots"));
            Directory.CreateDirectory(folder);
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            try
            {
                host.RunCommand("machine.start " + machineId);
                await PumpFor(seconds * 1000);
                Assert.That(host.Engine.CurrentMachine, Is.Not.Null, machineId + " did not start");

                string[] names = chips.Split(',');
                for (int t = 0; t < 2; t++)
                {
                    ThemeManager.Instance.ApplyTheme(t == 0 ? BuiltInThemes.Dark : BuiltInThemes.Light, persist: false);
                    ChipInspectorWindow window = new ChipInspectorWindow(host.Engine) { Width = NormalWidth, Height = NormalHeight };
                    try
                    {
                        window.Show();
                        await PumpFor(200);
                        Save(window, Path.Combine(folder, machineId + "-opened" + (t == 0 ? "-dark" : "-light") + ".png"));
                        await WaitForChips(window);
                        ListChips(window);
                        for (int n = 0; n < names.Length; n++)
                        {
                            if (IndexOf(window.ListedChips, names[n]) < 0) continue;
                            string file = Path.Combine(folder, machineId + "-" + names[n] + (t == 0 ? "-dark" : "-light"));
                            window.Width = NormalWidth;
                            window.Height = NormalHeight;
                            window.SelectChip(IndexOf(window.ListedChips, names[n]));
                            await PumpFor(1200);
                            Save(window, file + ".png");
                            OpenBits(window, 3);
                            await PumpFor(300);
                            Save(window, file + "-bits.png");
                            window.Width = NarrowWidth;
                            window.Height = NarrowHeight;
                            await PumpFor(300);
                            Save(window, file + "-narrow.png");
                        }
                    }
                    finally
                    {
                        window.Close();
                        await PumpFor(50);
                    }
                }
            }
            finally
            {
                ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
                host.Shutdown();
            }
        }

        private static async Task WaitForChips(ChipInspectorWindow window)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(30);
            while (window.ListedChips.Count == 0 && DateTime.UtcNow < end)
            {
                await PumpFor(100);
            }
        }

        private static void ListChips(ChipInspectorWindow window)
        {
            for (int i = 0; i < window.ListedChips.Count; i++)
            {
                TestContext.Out.WriteLine("chip " + window.ListedChips[i].GetType().Name + " \"" + ChipRegisterInspection.DisplayName(window.ListedChips[i]) + "\"");
            }
        }

        private static void OpenBits(ChipInspectorWindow window, int count)
        {
            for (int i = 0; i < window.Table.Rows.Length && count > 0; i++)
            {
                if (window.Table.Rows[i].Bits == null) continue;
                window.ShowBits(i, true);
                count--;
            }
        }

        private static int IndexOf(IReadOnlyList<object> chips, string name)
        {
            for (int i = 0; i < chips.Count; i++)
            {
                if (chips[i].GetType().Name.Contains(name, StringComparison.OrdinalIgnoreCase)
                    || ChipRegisterInspection.DisplayName(chips[i]).Contains(name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            TestContext.Out.WriteLine("no chip named " + name);
            return -1;
        }

        private static async Task PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                // Waiting this way lets the window's own timer run.
                await Task.Delay(10);
            }
        }

        private static void Save(Window window, string path)
        {
            using WriteableBitmap? frame = window.CaptureRenderedFrame();
            Assert.That(frame, Is.Not.Null, "the headless renderer gave no picture");
            frame!.Save(path);
            TestContext.Out.WriteLine("Saved " + path);
        }
    }
}
