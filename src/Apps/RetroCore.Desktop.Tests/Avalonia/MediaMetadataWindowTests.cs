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

using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;

using RetroCore.Machines.Dragon;
using RetroCore.Media.Catalogue;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The Metadata window: what is typed and saved lands in the user's media metadata file, the
    /// catalogue service reads it at once, removing a user entry brings the shipped one back, and a
    /// ratings import runs on a worker and makes the machine rated.
    /// </summary>
    [TestFixture]
    public sealed class MediaMetadataWindowTests
    {
        private const string RootPrefix = "RetroCoreMediaMetadataWindowTests";

        [AvaloniaTest]
        public void SavePlatform_WritesTheUserFile_TheServiceReadsIt_AndUseTheShippedOneTakesItBack()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaCatalogueService service = NewService(root.Path);
            MediaMetadataWindow window = new MediaMetadataWindow(service, "Dragon 32");
            int changes = 0;
            window.MetadataChanged += () => changes++;
            try
            {
                window.Show();
                List<TextBox> boxes = All<TextBox>(window);
                // The form starts from the shipped platform of the machine.
                Assert.That(boxes[0].Text, Is.EqualTo("Dragon 32/64"));
                Assert.That(boxes[1].Text, Is.EqualTo("dragon32, dragon64"));
                Assert.That(boxes[2].Text, Is.EqualTo("6809"));
                Assert.That(boxes[3].Text, Is.EqualTo("Dragon 32/64"));
                Assert.That(service.MachineCpu, Is.EqualTo("6809"));

                boxes[2].Text = "6309";
                Click(window, "Save platform");

                Assert.That(File.ReadAllText(MediaMetadata.UserFilePath()), Does.Contain("\"6309\""));
                Assert.That(service.MachineCpu, Is.EqualTo("6309"), "the service reads the saved file at once");
                Assert.That(changes, Is.EqualTo(1));
                Assert.That(window.Status, Does.StartWith("Platform Dragon 32/64 saved."));

                Click(window, "Use the shipped one");
                Assert.That(service.MachineCpu, Is.EqualTo("6809"), "with the user's platform gone the shipped one is used");
                Assert.That(boxes[2].Text, Is.EqualTo("6809"));
                Assert.That(changes, Is.EqualTo(2));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void EmulatorName_SavedIsMarkedYours_AndRemovingItGivesTheShippedOneBack()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaCatalogueService service = NewService(root.Path);
            MediaMetadataWindow window = new MediaMetadataWindow(service, "Dragon 32");
            try
            {
                window.Show();
                Assert.That(window.EmulatorRows, Has.Member("pce-macplus  →  Macintosh Plus, 68000  [shipped]"));
                List<TextBox> boxes = All<TextBox>(window);
                boxes[4].Text = "pce-macplus";
                boxes[5].Text = "Macintosh Plus 4 MB";
                boxes[6].Text = "68000";
                Click(window, "Save emulator name");
                Assert.That(window.EmulatorRows, Has.Member("pce-macplus  →  Macintosh Plus 4 MB, 68000  [yours]"));
                Assert.That(window.EmulatorRows, Has.No.Member("pce-macplus  →  Macintosh Plus, 68000  [shipped]"));

                Click(window, "Remove yours");
                Assert.That(window.EmulatorRows, Has.Member("pce-macplus  →  Macintosh Plus, 68000  [shipped]"));

                // A shipped name cannot be removed, only replaced; the window says so.
                Click(window, "Remove yours");
                Assert.That(window.Status, Does.Contain("cannot be removed, only replaced"));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void ImportRatings_RunsOnAWorker_ShowsTheCount_AndTheMachineIsRated()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaCatalogueService service = NewService(root.Path);
            string zip = Path.Combine(root.Path, "Metadata.zip");
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = z.CreateEntry("Metadata.xml");
                using StreamWriter w = new StreamWriter(entry.Open());
                w.Write("<?xml version=\"1.0\" standalone=\"yes\"?><LaunchBox>"
                    + "<Game><Name>Chuckie Egg</Name><ReleaseYear>1983</ReleaseYear><DatabaseID>1</DatabaseID><CommunityRating>4.5</CommunityRating>"
                    + "<CommunityRatingCount>10</CommunityRatingCount><Platform>Dragon 32/64</Platform><Genres>Platform</Genres></Game>"
                    + "<Game><Name>Cuthbert Goes Walkabout</Name><ReleaseYear>1983</ReleaseYear><DatabaseID>2</DatabaseID>"
                    + "<Platform>Dragon 32/64</Platform></Game>"
                    + "</LaunchBox>");
            }
            MediaMetadataWindow window = new MediaMetadataWindow(service, "Dragon 32");
            int changes = 0;
            window.MetadataChanged += () => changes++;
            try
            {
                window.Show();
                Assert.That(window.RatingsText, Does.StartWith("No ratings file for Dragon 32/64 yet."));

                window.ImportRatings(zip);
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && (window.IsBusy || changes == 0))
                {
                    Dispatcher.UIThread.RunJobs();
                    System.Threading.Thread.Sleep(10);
                }

                Assert.That(window.IsBusy, Is.False);
                Assert.That(changes, Is.EqualTo(1));
                Assert.That(window.Status, Does.StartWith("Imported 1 platform file(s)"));
                Assert.That(window.RatingsText, Does.StartWith("Rated from LaunchBox Dragon 32/64: 1 of 2 title(s) have a rating"));
                Assert.That(service.Ratings, Is.Not.Null);
                Assert.That(service.Ratings!.Entries.Count, Is.EqualTo(2));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void DownloadRatingsNow_FetchesTheShippedLink_ImportsIt_AndSaysWhenItWasDownloaded()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            OneFileTransport transport = new OneFileTransport("https://gamesdb.launchbox-app.com/Metadata.zip", DragonZip());
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = Path.Combine(root.Path, "Cache"), Transport = transport };
            MediaCatalogueService service = new MediaCatalogueService(registry, typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            MediaMetadataWindow window = new MediaMetadataWindow(service, "Dragon 32");
            int changes = 0;
            window.MetadataChanged += () => changes++;
            try
            {
                window.Show();
                Assert.That(window.RatingsText, Does.Contain("Download the ratings now"));

                Click(window, "Download ratings now");
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && (window.IsBusy || changes == 0))
                {
                    Dispatcher.UIThread.RunJobs();
                    System.Threading.Thread.Sleep(10);
                }

                Assert.That(transport.Fetches, Is.EqualTo(1), "the link comes from the shipped media metadata");
                Assert.That(window.Status, Is.EqualTo("Ratings downloaded and imported."));
                Assert.That(window.RatingsText, Does.StartWith("Rated from LaunchBox Dragon 32/64: 1 of 2 title(s) have a rating"));
                Assert.That(window.RatingsText, Does.Contain("Last downloaded "));
                Assert.That(changes, Is.EqualTo(1), "the picker is told, so its lists are filled in again");
            }
            finally
            {
                window.Close();
            }
        }

        private static byte[] DragonZip()
        {
            using MemoryStream bytes = new MemoryStream();
            using (ZipArchive z = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            {
                ZipArchiveEntry entry = z.CreateEntry("Metadata.xml");
                using StreamWriter w = new StreamWriter(entry.Open());
                w.Write("<?xml version=\"1.0\" standalone=\"yes\"?><LaunchBox>"
                    + "<Game><Name>Chuckie Egg</Name><ReleaseYear>1983</ReleaseYear><DatabaseID>1</DatabaseID><CommunityRating>4.5</CommunityRating>"
                    + "<CommunityRatingCount>10</CommunityRatingCount><Platform>Dragon 32/64</Platform><Genres>Platform</Genres></Game>"
                    + "<Game><Name>Cuthbert Goes Walkabout</Name><ReleaseYear>1983</ReleaseYear><DatabaseID>2</DatabaseID>"
                    + "<Platform>Dragon 32/64</Platform></Game>"
                    + "</LaunchBox>");
            }
            return bytes.ToArray();
        }

        private static MediaCatalogueService NewService(string root)
        {
            MediaCatalogueRegistry registry = new MediaCatalogueRegistry { CacheDirectory = Path.Combine(root, "Cache") };
            return new MediaCatalogueService(registry, typeof(Dragon32Machine), Path.Combine(root, "Home"));
        }

        /// <summary>
        /// A transport that answers one download link with fixed bytes and refuses everything else.
        /// </summary>
        private sealed class OneFileTransport : IMediaCatalogueTransport
        {
            private readonly string _url;

            private readonly byte[] _body;

            public OneFileTransport(string url, byte[] body)
            {
                _url = url;
                _body = body;
            }

            public int Fetches { get; private set; }

            public string GetText(string url) => throw new InvalidOperationException("Unexpected GET " + url);

            public string PostFormText(string url, string formBody, string accept) => throw new InvalidOperationException("Unexpected POST " + url);

            public long GetToStream(string url, Stream destination, RetroCore.Abstractions.Media.MediaCatalogueProgress? progress)
            {
                if (url != _url)
                {
                    throw new InvalidOperationException("Unexpected GET " + url);
                }
                Fetches++;
                destination.Write(_body, 0, _body.Length);
                return _body.Length;
            }
        }

        private static void Click(Window window, string caption)
        {
            List<Button> buttons = All<Button>(window);
            for (int i = 0; i < buttons.Count; i++)
            {
                if (buttons[i].Content is string text && text == caption)
                {
                    buttons[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return;
                }
            }
            Assert.Fail("No button '" + caption + "'");
        }

        private static List<T> All<T>(Window window)
            where T : class
        {
            List<T> found = new List<T>();
            Collect(window, found);
            return found;
        }

        private static void Collect<T>(global::Avalonia.LogicalTree.ILogical node, List<T> found)
            where T : class
        {
            if (node is T match)
            {
                found.Add(match);
            }
            IReadOnlyList<global::Avalonia.LogicalTree.ILogical> children = node.LogicalChildren;
            for (int i = 0; i < children.Count; i++)
            {
                Collect(children[i], found);
            }
        }
    }
}
