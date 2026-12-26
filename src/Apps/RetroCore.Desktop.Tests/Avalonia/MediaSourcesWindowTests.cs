//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;

using RetroCore.Abstractions.Media;
using RetroCore.Machines.BBCMicro;
using RetroCore.Machines.Dragon;
using RetroCore.Media.Catalogue;
using RetroCore.Desktop.Themes;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Sites window's Find, Preview and Add, driven by clicks: a pasted address becomes a
    /// shape, a root and settings by itself, a changed setting shows in the preview, and Add
    /// writes it all to the user's sites file. The site is a fake in memory serving five real
    /// rows of the SidecarTridge Atari ST database (saved 2026-11-01); nothing touches the network.
    /// </summary>
    /// <remarks>
    /// Each test opens its temp root with <c>using</c> in its own body, not in <c>[TearDown]</c>,
    /// which never runs under <c>[AvaloniaTest]</c> (see <see cref="TempRetroCoreRoot"/>).
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class MediaSourcesWindowTests
    {
        private const double TestWidth = 1000.0;

        private const double TestHeight = 900.0;

        private const string RootPrefix = "RetroCoreMediaSourcesWindowTests";

        private const string ListUrl = "https://ataristdb.sidecartridge.com/db/a.csv";

        private const string Rows =
            "\"A 320\";\"0\";\"\";\"\";\"AUTOMATION\";\"AUTOMATION/A_093.ST\"\r\n"
            + "\"A Mind forever voyaging\";\"0\";\"\";\"\";\"AUTOMATION\";\"AUTOMATION/A_188.ST\"\r\n"
            + "\"A Night On The Town\";\"0\";\"\";\"\";\"ADRENALIN\";\"ADRENALIN/ADR_PD02.st\"\r\n"
            + "\"A PROTEC DEMO\";\"0\";\"\";\"\";\"MEDWAY\";\"MEDWAY/med_068.st\"\r\n"
            + "\"A-DEBUG\";\"0\";\"\";\"\";\"POMPEY\";\"POMPEY/PP_039.st\"\r\n";

        [SetUp]
        public void SetUp()
        {
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
        }

        [AvaloniaTest]
        public void Find_FillsShapeRootAndPreview_PreviewFollowsASetting_AddSavesTheSettings()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            ListSite site = new ListSite();
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(site, Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            MediaSourcesWindow window = Open(service);
            try
            {
                // Paste and Find: one request, and the form is filled in.
                Box(window, "AddressBox").Text = ListUrl;
                Click(window, "Find");
                WaitWhileBusy(window);

                Assert.That(site.Fetched, Is.EqualTo(new[] { ListUrl }));
                Assert.That(window.SelectedSiteId, Is.EqualTo("listpage"));
                Assert.That(Box(window, "RootBox").Text, Is.EqualTo(ListUrl));
                Assert.That(window.Explanation, Does.Contain("semicolons").And.Contain("column 6"));
                Assert.That(window.PreviewRows.Count, Is.EqualTo(5));
                Assert.That(window.PreviewRows[0], Does.StartWith("A 320  —  A_093.ST"), "no group yet, so no publisher");
                Assert.That(window.SettingText("group"), Is.Empty, "the list page's settings are shown as boxes");

                // A setting typed in shows in the next preview.
                Box(window, "Setting_group").Text = "5";
                Box(window, "Setting_base").Text = "https://ataristdb.sidecartridge.com/";
                Click(window, "Preview");
                WaitWhileBusy(window);
                Assert.That(window.PreviewRows[0], Does.StartWith("A 320  (AUTOMATION)"));
                Assert.That(window.Explanation, Does.Contain("group in column 5"));

                // Add writes the settings with the site.
                Box(window, "DescriptionBox").Text = "SidecarTridge floppy database";
                Click(window, "Add");
                PumpFor(100);
                OnlineSourcesFile saved = OnlineSourcesFile.LoadDefault();
                OnlineSourcesFile.Entry[] mine = saved.ForMachine("dragon32");
                Assert.That(mine.Length, Is.EqualTo(1));
                Assert.That(mine[0].Site, Is.EqualTo("listpage"));
                Assert.That(mine[0].Root, Is.EqualTo(ListUrl));
                Assert.That(mine[0].Parameters["group"], Is.EqualTo("5"));
                Assert.That(mine[0].Parameters["base"], Is.EqualTo("https://ataristdb.sidecartridge.com/"));
                Assert.That(mine[0].Parameters.ContainsKey("separator"), Is.False, "an empty box is not written");
                Assert.That(window.Rows[window.Rows.Count - 1], Does.Contain("[yours]"));
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>
        /// The downloaded-archive button's work, from the picked zip on: unpacked, made a source of
        /// every BBC model, listed in the window. The table rows are three real rows of the
        /// <c>index.html</c> in bbcmicro.co.uk's <c>BBCMicroDiscs.zip</c> (2026-11-01), cut to the
        /// columns that matter.
        /// </summary>
        [AvaloniaTest]
        public void ImportArchive_AddsItForEveryBbcModel_AndShowsWhatItLists()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            string zip = Path.Combine(root.Path, "BBCMicroDiscs.zip");
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                AddMember(z, "index.html", "<table><tr><th>Id</th><th>title article</th><th>title</th><th>publisher</th><th>filename</th><th>genre</th><th>year</th></tr>"
                    + "<tr><td>1</td><td></td><td>Banana Man</td><td>MRM Software</td><td>Disc001-BananaMan.ssd</td><td>Maze</td><td>1983</td></tr>"
                    + "<tr><td>66</td><td>The</td><td>Mine</td><td>Micro Power Ltd. (Program Power), Beau Jolly</td><td>Disc004-Mine.ssd</td><td>Maze</td><td>1983</td></tr>"
                    + "<tr><td>2544</td><td></td><td>Polecat</td><td>A&amp;F Software</td><td></td><td></td><td>1982</td></tr></table>");
                AddMember(z, "001/Disc001-BananaMan.ssd", "disk one");
                AddMember(z, "004/Disc004-Mine.ssd", "disk two");
            }
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(new ListSite(), Path.Combine(root.Path, "Cache")), typeof(BBCMicroMachine), Path.Combine(root.Path, "Home"));
            MediaSourcesWindow window = Open(service);
            try
            {
                window.ImportArchive(zip);
                WaitWhileBusy(window);

                Assert.That(window.Explanation, Does.Contain("2 releases").And.Contain("1 row names no file"));
                Assert.That(window.PreviewRows.Count, Is.EqualTo(2));
                Assert.That(window.PreviewRows[1], Does.StartWith("The Mine  (Micro Power"));
                Assert.That(window.Rows[window.Rows.Count - 1], Does.Contain("BBCMicroDiscs").And.Contain("[yours]"));
                Assert.That(File.Exists(Path.Combine(root.Path, "Media", "Archives", "BBCMicroDiscs", "004", "Disc004-Mine.ssd")), Is.True);

                OnlineSourcesFile saved = OnlineSourcesFile.LoadDefault();
                string[] models = { "bbcmicro", "bbcmicroa", "bbcmicrobplus64", "bbcmicrobplus128", "bbcmaster128" };
                for (int i = 0; i < models.Length; i++)
                {
                    OnlineSourcesFile.Entry[] entries = saved.ForMachine(models[i]);
                    Assert.That(entries.Length, Is.EqualTo(1), models[i] + " gets the archive");
                    Assert.That(entries[0].Site, Is.EqualTo("archive"));
                    Assert.That(entries[0].Root, Is.EqualTo("BBCMicroDiscs"));
                }
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        [AvaloniaTest]
        public void Add_ABadSetting_IsRefusedAndNothingIsSaved()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(new ListSite(), Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            MediaSourcesWindow window = Open(service);
            try
            {
                Box(window, "AddressBox").Text = ListUrl;
                Click(window, "Find");
                WaitWhileBusy(window);
                Box(window, "Setting_path").Text = "the sixth";

                Click(window, "Add");
                PumpFor(100);

                Assert.That(HasTextContaining(window, "Not added"), Is.True);
                Assert.That(File.Exists(OnlineSourcesFile.DefaultPath()), Is.False, "nothing was written");
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        [AvaloniaTest]
        public void Find_AnAddressWithNoMedia_SaysSoInRed()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(new ListSite(), Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            MediaSourcesWindow window = Open(service);
            try
            {
                Box(window, "AddressBox").Text = "https://plain.example/about.html";
                Click(window, "Find");
                WaitWhileBusy(window);

                Assert.That(window.Explanation, Does.Contain("links no media files"));
                Assert.That(window.PreviewRows, Is.Empty);
                Assert.That(window.SelectedSiteId, Is.Not.EqualTo("listpage"), "a failed look does not change the form");
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        private static MediaSourcesWindow Open(MediaCatalogueService service)
        {
            MediaSourcesWindow window = new MediaSourcesWindow(service, "Dragon 32");
            window.Show();
            window.Measure(new Size(TestWidth, TestHeight));
            window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
            PumpFor(100);
            return window;
        }

        // Waits on the window's own busy flag, with a deadline, rather than a fixed sleep.
        private static void WaitWhileBusy(MediaSourcesWindow window)
        {
            PumpFor(20);
            DateTime deadline = DateTime.UtcNow.AddSeconds(10);
            while (window.IsBusy && DateTime.UtcNow < deadline)
            {
                PumpFor(20);
            }
            Assert.That(window.IsBusy, Is.False, "the look did not finish within 10 seconds");
            PumpFor(20);
        }

        private static void AddMember(ZipArchive zip, string member, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            using Stream s = zip.CreateEntry(member).Open();
            s.Write(bytes, 0, bytes.Length);
        }

        private static void PumpFor(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(10);
            }
        }

        private static void Click(Window window, string content)
        {
            List<Button> buttons = new List<Button>();
            Collect(window, buttons);
            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i].Content as string == content)
                {
                    Assert.That(buttons[i].IsEnabled, Is.True, content + " is switched off");
                    buttons[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return;
                }
            }
            Assert.Fail("No button " + content);
        }

        private static TextBox Box(Window window, string name)
        {
            List<TextBox> boxes = new List<TextBox>();
            Collect(window, boxes);
            for (int i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].Name == name)
                {
                    return boxes[i];
                }
            }
            Assert.Fail("No text box named " + name);
            return null!;
        }

        private static bool HasTextContaining(Window window, string fragment)
        {
            List<TextBlock> all = new List<TextBlock>();
            Collect(window, all);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Text != null && all[i].Text!.Contains(fragment, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static void Collect<T>(global::Avalonia.LogicalTree.ILogical root, List<T> found)
            where T : class
        {
            if (root is T match)
            {
                found.Add(match);
            }
            IReadOnlyList<global::Avalonia.LogicalTree.ILogical> children = root.LogicalChildren;
            for (int i = 0; i < children.Count; i++)
            {
                Collect(children[i], found);
            }
        }

        /// <summary>
        /// Answers the SidecarTridge list and a page with no media; anything else is an error.
        /// </summary>
        private sealed class ListSite : IMediaCatalogueTransport
        {
            private readonly object _lock = new object();

            private readonly List<string> _fetched = new List<string>();

            public string[] Fetched
            {
                get
                {
                    lock (_lock)
                    {
                        return _fetched.ToArray();
                    }
                }
            }

            public string GetText(string url)
            {
                lock (_lock)
                {
                    _fetched.Add(url);
                }
                if (url == ListUrl)
                {
                    return MediaSourcesWindowTests.Rows;
                }
                if (url == "https://plain.example/about.html")
                {
                    return "<html><body><a href=\"contact.html\">Contact</a></body></html>";
                }
                throw new InvalidOperationException("Unexpected GET " + url);
            }

            public string PostFormText(string url, string formBody, string accept)
            {
                throw new InvalidOperationException("Unexpected POST " + url);
            }

            public long GetToStream(string url, Stream destination, MediaCatalogueProgress? progress)
            {
                throw new InvalidOperationException("Unexpected download " + url);
            }
        }
    }
}
