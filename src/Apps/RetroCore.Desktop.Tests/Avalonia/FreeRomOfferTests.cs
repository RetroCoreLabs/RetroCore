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

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using NUnit.Framework;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.ViewModels;
using RetroCore.Machines.Base;
using RetroCore.Media.Catalogue;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The button that fetches a free ROM: where it shows, where it does not, and what a click does.
    /// No site is asked.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class FreeRomOfferTests
    {
        private const int BudgetMilliseconds = 20000;

        private delegate bool Condition();

        [AvaloniaTest]
        public void BothPlacesOfferADownload_WhereAFreeRomIsKnown()
        {
            CheckBothPlaces("sun4m", known: true);
        }

        [AvaloniaTest]
        public void NeitherPlaceOffersADownload_WhereNoneIsKnown()
        {
            CheckBothPlaces("sun4m-lx", known: false);
        }

        [AvaloniaTest]
        public void AWrongFile_IsToldUnderTheButton_WhichCanBePressedAgain()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("free-rom-offer");
            bool fetched = false;
            FreeRomOffer offer = Offer(new byte[] { 9, 9, 9, 9 }, () => fetched = true);

            Button download = FindButton(offer, "DownloadFreeRom")!;
            Click(download);
            Assert.That(PumpUntil(() => offer.StatusText.StartsWith("Not downloaded", StringComparison.Ordinal)), Is.True, offer.StatusText);

            Assert.That(download.IsEnabled, Is.True);
            Assert.That(fetched, Is.False);
        }

        [AvaloniaTest]
        public void AClick_StoresTheFile_AndSaysSo()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("free-rom-offer");
            bool fetched = false;
            FreeRomOffer offer = Offer(new byte[] { 1, 2, 3, 4 }, () => fetched = true);

            Click(FindButton(offer, "DownloadFreeRom")!);

            Assert.That(PumpUntil(() => fetched), Is.True, offer.StatusText);
            Assert.That(RomManager.Resolve(typeof(FakeMachine))[0].IsSatisfied, Is.True);
        }

        /// <summary>
        /// Saves pictures of both places for a person to look at.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Writes pictures to look at.")]
        public void Pictures()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("free-rom-offer");
            global::Avalonia.Application app = global::Avalonia.Application.Current!;
            global::Avalonia.Styling.IStyle dock = new Dock.Avalonia.Themes.Fluent.DockFluentTheme();
            ViewLocator views = new ViewLocator();
            app.Styles.Add(dock);
            app.DataTemplates.Add(views);
            MainWindow window = new MainWindow((string?)null) { Width = 1200, Height = 800 };
            try
            {
                window.Show();
                window.SwitchMachine("c64");
                MissingRomBar bar = Bar(window);
                Assert.That(PumpUntil(() => bar.IsVisible), Is.True);
                Save(window, "free-rom-bar.png");
                Click(FindButton(bar, "ChooseRomFile")!);
                Assert.That(PumpUntil(() => window.RomConfigWindowForTests != null), Is.True);
                Save(window.RomConfigWindowForTests!, "free-rom-window.png");
                window.RomConfigWindowForTests!.Close();
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
                app.DataTemplates.Remove(views);
                app.Styles.Remove(dock);
            }
        }

        private static void CheckBothPlaces(string machineId, bool known)
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create("free-rom-offer");
            MainWindow window = new MainWindow((string?)null);
            try
            {
                window.Show();
                window.SwitchMachine(machineId);
                MissingRomBar bar = Bar(window);
                Assert.That(PumpUntil(() => bar.IsVisible), Is.True, "no bar for a machine without its ROM");
                CheckButton(bar, known);

                Click(FindButton(bar, "ChooseRomFile")!);
                Assert.That(PumpUntil(() => window.RomConfigWindowForTests != null), Is.True, "the ROM window did not open");
                CheckButton(window.RomConfigWindowForTests!, known);
                window.RomConfigWindowForTests!.Close();
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        private static void CheckButton(Control place, bool known)
        {
            Button? download = FindButton(place, "DownloadFreeRom");
            Assert.That(download != null, Is.EqualTo(known), place.GetType().Name);
            if (download != null)
            {
                Assert.That(download.Content as string, Does.Contain("OpenBIOS").And.Contain("GNU GPL version 2"));
            }
        }

        private static MissingRomBar Bar(MainWindow window)
        {
            return ((MainWindowViewModel)window.DataContext!).DisplayPanel.MissingRoms;
        }

        private static void Save(Window window, string name)
        {
            Stopwatch clock = Stopwatch.StartNew();
            PumpUntil(() => clock.ElapsedMilliseconds > 1500);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            using WriteableBitmap frame = window.CaptureRenderedFrame()!;
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, name);
            frame.Save(path);
            TestContext.Out.WriteLine(path);
        }

        private static FreeRomOffer Offer(byte[] answer, FreeRomOffer.FetchedHandler fetched)
        {
            return new FreeRomOffer(typeof(FakeMachine), MachineFreeRomAttribute.ForMachine(typeof(FakeMachine)),
                new FreeRomDownloader(new OneAnswer(answer)), fetched);
        }

        private static Button? FindButton(Control root, string name)
        {
            List<Button> found = new List<Button>();
            LogicalTreeSearch.Collect(root, found);
            for (int i = 0; i < found.Count; i++)
            {
                if (found[i].Name == name) return found[i];
            }
            return null;
        }

        private static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static bool PumpUntil(Condition condition)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (!condition())
            {
                if (clock.ElapsedMilliseconds > BudgetMilliseconds) return false;
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            return true;
        }

        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true, Files = new[] { "free.rom" })]
        [MachineFreeRom("system", "Free", License = "MIT", ProjectUrl = "https://example.org", Url = "https://example.org/free.rom",
            FileName = "free.rom", Size = 4, Sha256 = "9f64a747e1b97f131fabb6b447296c9b6f0201e79fb3c5356e6c77e89b6a806a")]
        private abstract class FakeMachine : MachineBase
        {
            // The tests only read the attributes; no machine is built.
            protected FakeMachine() : base(null!, null!) { }
        }

        private sealed class OneAnswer : IMediaCatalogueTransport
        {
            private readonly byte[] _body;

            public OneAnswer(byte[] body)
            {
                _body = body;
            }

            public string GetText(string url) => throw new NotSupportedException();

            public string PostFormText(string url, string formBody, string accept) => throw new NotSupportedException();

            public long GetToStream(string url, Stream destination, MediaCatalogueProgress? progress)
            {
                destination.Write(_body, 0, _body.Length);
                progress?.Invoke("Downloading", _body.Length, _body.Length);
                return _body.Length;
            }
        }
    }
}
