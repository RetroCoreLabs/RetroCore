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

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Media.Catalogue;
using RetroCore.Media.Catalogue.Providers;

using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The <c>media.*</c> commands end to end against a fake site: search, list files, download
    /// and mount, with the numbered-list hand-off between the commands. The RetroCore root is a
    /// temp folder so the download lands where the test can see it and nothing touches the
    /// user's machine folders.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class MediaCommandModuleTests
    {
        private const string Root = "downloads/Software/Dragon";

        private const string TitleFolder = Root + "/Dragon Data Ltd/Monsters & Magic";

        private const string CasName = "Monsters & Magic (1983)(Dragon Data Ltd)[!].cas";

        private string _tempRoot = string.Empty;

        // The folders in use before this test gave its own (RetroCorePaths.UseFoldersUntilDisposed).
        private RetroCorePaths.FoldersScope? _savedRoot;

        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCoreMediaCliTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
            _savedRoot = RetroCorePaths.UseFoldersUntilDisposed(_tempRoot, _tempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            _savedRoot?.Dispose();
            _savedRoot = null;
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }

        [Test]
        public void Sites_ListsTheMachinesDeclaredSite()
        {
            Harness h = Setup(new FakeTapeMachine());

            h.Dispatcher.InvokeText("media.sites", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Lines[^1], Does.StartWith("Downloads land in "));
        }

        [Test]
        public void Sites_MachineWithoutDeclaration_SaysSo()
        {
            Harness h = Setup(new PlainMachine());

            h.Dispatcher.InvokeText("media.sites", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("declares no online media sources"));
        }

        [Test]
        public void Search_Files_Mount_HandTheNumberedListsAlong_AndMountTheTape()
        {
            FakeTapeMachine machine = new FakeTapeMachine();
            Harness h = Setup(machine);
            byte[] tapeBytes = new byte[17970];
            h.Transport.Get[WorldOfDragonProvider.BuildDownloadUrl(TitleFolder + "/" + CasName)] = tapeBytes;

            h.Dispatcher.InvokeText("media.search monsters", h.Ctx);
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables.Count, Is.EqualTo(1), "one table of releases");
            Assert.That(h.Transport.Posted.Count, Is.EqualTo(2), "root + one publisher folder");

            h.Dispatcher.InvokeText("media.files 1", h.Ctx);
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            // The release is a title FOLDER, whose name carries no year; the year sits in the file name.
            Assert.That(h.Ctx.Sink.Lines, Has.Some.EqualTo("Monsters & Magic — Dragon Data Ltd"));
            Assert.That(h.Ctx.Sink.Tables.Count, Is.EqualTo(2), "a second table of files");

            h.Dispatcher.InvokeText("media.mount 1", h.Ctx);
            Assert.That(h.Ctx.Sink.Errors, Is.Empty, string.Join(" | ", h.Ctx.Sink.Errors));
            Assert.That(machine.Mounts.Count, Is.EqualTo(1));
            Assert.That(machine.Mounts[0].slot, Is.EqualTo("tape"));
            Assert.That(machine.Mounts[0].unit, Is.EqualTo(0));
            Assert.That(machine.Mounts[0].path, Does.EndWith(CasName));
            Assert.That(machine.Mounts[0].path, Does.Contain(Path.Combine("Downloads", "worldofdragon")));
            Assert.That(File.Exists(machine.Mounts[0].path), Is.True);
            Assert.That(new FileInfo(machine.Mounts[0].path).Length, Is.EqualTo(17970));
            Assert.That(h.Ctx.Sink.Lines[^1], Does.StartWith("Mounted " + CasName + " at tape:0"));

            // A second mount reuses the download instead of fetching again.
            h.Dispatcher.InvokeText("media.mount 1 --readonly true", h.Ctx);
            Assert.That(h.Transport.Fetched.Count, Is.EqualTo(1));
            Assert.That(machine.Mounts.Count, Is.EqualTo(2));
            Assert.That(machine.LastReadOnly, Is.True);
        }

        /// <summary>
        /// Mounting and unmounting change a running machine, so they run on its thread. The download
        /// does not: the machine would stand still for as long as it takes.
        /// </summary>
        [Test]
        public void Mounts_FromAnotherThread_RunOnTheMachinesThread_AndTheDownloadDoesNot()
        {
            FakeTapeMachine machine = new FakeTapeMachine();
            Harness h = Setup(machine);
            machine.Context = h.Ctx;
            h.Ctx.CallerIsMachineThread = false;
            h.Transport.Get[WorldOfDragonProvider.BuildDownloadUrl(TitleFolder + "/" + CasName)] = new byte[17970];
            h.Transport.Context = h.Ctx;

            h.Dispatcher.InvokeText("media.search monsters", h.Ctx);
            h.Dispatcher.InvokeText("media.files 1", h.Ctx);
            h.Dispatcher.InvokeText("media.mount 1", h.Ctx);
            Assert.That(machine.Mounts.Count, Is.EqualTo(1), string.Join(" | ", h.Ctx.Sink.Errors));
            Assert.That(machine.ChangedBesideTheMachine, Is.False, "media.mount");
            Assert.That(h.Transport.Fetched.Count, Is.EqualTo(1));
            Assert.That(h.Transport.DownloadedOnMachineThread, Is.False, "the download held the machine up");

            string path = machine.Mounts[0].path;
            h.Dispatcher.InvokeText("machine.unmount tape", h.Ctx);
            Assert.That(machine.ChangedBesideTheMachine, Is.False, "machine.unmount");
            h.Dispatcher.InvokeText("machine.mount tape \"" + path + "\"", h.Ctx);
            Assert.That(machine.Mounts.Count, Is.EqualTo(2), string.Join(" | ", h.Ctx.Sink.Errors));
            Assert.That(machine.ChangedBesideTheMachine, Is.False, "machine.mount");
        }

        /// <summary>A folder goes into a drive that shows folders, and into no other.</summary>
        [TestCase(true, 1)]
        [TestCase(false, 0)]
        public void MachineMount_TakesAFolder_WhereTheSlotDoes(bool takesFolders, int mounts)
        {
            FakeTapeMachine machine = new FakeTapeMachine();
            machine.Slots[0] = new StorageSlotDescriptor("folder", MachineMediaType.HardDisks, 1, "Folder", System.Array.Empty<string>(), supportsFolderMount: takesFolders);
            Harness h = Setup(machine);
            string folder = Path.TrimEndingDirectorySeparator(TestContext.CurrentContext.WorkDirectory);

            h.Dispatcher.InvokeText("machine.mount folder \"" + folder + "/\"", h.Ctx);

            Assert.That(machine.Mounts.Count, Is.EqualTo(mounts), string.Join(" | ", h.Ctx.Sink.Errors));
            if (takesFolders)
            {
                Assert.That(machine.Mounts[0].path, Is.EqualTo(folder));
                Assert.That(h.Ctx.Sink.Lines[0], Does.Contain("Mounted " + Path.GetFileName(folder)));
            }
            else
            {
                Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("not found"));
            }
        }

        [Test]
        public void Files_WithoutASearchFirst_ExplainsTheOrder()
        {
            Harness h = Setup(new FakeTapeMachine());

            h.Dispatcher.InvokeText("media.files 1", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("Run media.search"));
        }

        [Test]
        public void Mount_FileTheMachineCannotTake_IsRefusedWithTheExtension()
        {
            FakeTapeMachine machine = new FakeTapeMachine();
            Harness h = Setup(machine);
            string wavUrl = WorldOfDragonProvider.BuildDownloadUrl(TitleFolder + "/Monsters & Magic (1983)(Dragon Data Ltd)[!].wav");
            h.Transport.Get[wavUrl] = new byte[10];

            h.Dispatcher.InvokeText("media.search monsters", h.Ctx);
            h.Dispatcher.InvokeText("media.files 1", h.Ctx);
            h.Dispatcher.InvokeText("media.mount 2", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain(".wav"));
            Assert.That(machine.Mounts, Is.Empty);
        }

        [Test]
        public void Browse_ListsFoldersAndFiles_AndRefreshDropsTheIndex()
        {
            Harness h = Setup(new FakeTapeMachine());

            h.Dispatcher.InvokeText("media.browse", h.Ctx);
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Lines[0], Is.EqualTo(Root));
            Assert.That(h.Ctx.Sink.Tables.Count, Is.EqualTo(1), "folders only at the root; no loose files");

            h.Dispatcher.InvokeText("media.search monsters", h.Ctx);
            int posted = h.Transport.Posted.Count;
            h.Dispatcher.InvokeText("media.refresh", h.Ctx);
            h.Dispatcher.InvokeText("media.search monsters", h.Ctx);

            Assert.That(h.Transport.Posted.Count, Is.EqualTo(posted + 2), "walked again after refresh");
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
        }

        // ── Harness ──────────────────────────────────────────────────────────

        /// <summary>
        /// Two real records of the LaunchBox Metadata.xml downloaded 2026-10-31 (Overview removed),
        /// enough for the ratings commands to have something to find.
        /// </summary>
        private const string LaunchBoxTwoGames =
            "<?xml version=\"1.0\" standalone=\"yes\"?>\n<LaunchBox>\n"
            + "  <Game>\n    <Name>Paradroid</Name>\n    <ReleaseDate>1985-03-01</ReleaseDate>\n    <DatabaseID>6442</DatabaseID>\n"
            + "    <CommunityRating>4.1</CommunityRating>\n    <Platform>Commodore 64</Platform>\n    <CommunityRatingCount>35</CommunityRatingCount>\n"
            + "    <Genres>Puzzle; Shooter</Genres>\n  </Game>\n"
            + "  <Game>\n    <Name>Uridium</Name>\n    <ReleaseDate>1986-01-01</ReleaseDate>\n    <DatabaseID>6655</DatabaseID>\n"
            + "    <CommunityRating>4.08974358974359</CommunityRating>\n    <Platform>Commodore 64</Platform>\n    <CommunityRatingCount>39</CommunityRatingCount>\n"
            + "    <Genres>Shooter</Genres>\n  </Game>\n"
            + "</LaunchBox>\n";

        [Test]
        public void RatingsImport_ThenSearchSortedByRating_ShowsTheRatings_BestFirst()
        {
            Harness h = Setup(new FakeC64Machine(), withHewson: true);
            string zip = Path.Combine(_tempRoot, "Metadata.zip");
            using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using StreamWriter w = new StreamWriter(archive.CreateEntry("Metadata.xml").Open());
                w.Write(LaunchBoxTwoGames);
            }

            h.Dispatcher.InvokeText("media.ratings.import \"" + zip + "\"", h.Ctx);

            Assert.That(h.Ctx.Sink.Tables.Count, Is.EqualTo(1), string.Join(" | ", h.Ctx.Sink.Errors));
            Assert.That(h.Ctx.Sink.Tables[0].RowCount, Is.EqualTo(1), "only Commodore 64 is in the file");
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 0), Is.EqualTo("Commodore 64"));
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 1), Is.EqualTo("2"));
            Assert.That(File.Exists(Path.Combine(h.CacheDir, "ratings", "launchbox", "commodore-64.json")), Is.True);
            // Every other platform the metadata names is missing from this small file, and each is said.
            Assert.That(h.Ctx.Sink.Errors, Has.Some.Contains("'Sinclair ZX Spectrum'"));
            h.Ctx.Sink.Tables.Clear();
            h.Ctx.Sink.Errors.Clear();

            h.Dispatcher.InvokeText("media.search --sort rating", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors, Is.Empty, string.Join(" | ", h.Ctx.Sink.Errors));
            TableColumns rows = new TableColumns(h.Ctx.Sink.Tables[0]);
            Assert.That(rows.Column("Title")[0], Is.EqualTo("Paradroid"), "4.1 beats 4.09");
            Assert.That(rows.Column("Title")[1], Is.EqualTo("Uridium"));
            Assert.That(rows.Column("Rating")[0], Is.EqualTo("4.1 (35)"));
            Assert.That(rows.Column("Rating")[1], Is.EqualTo("4.1 (39)"), "4.0897 stars shown to one decimal");
            Assert.That(rows.Column("Rating")[2], Is.Empty, "Monsters & Magic has no rating");
            h.Ctx.Sink.Tables.Clear();

            h.Dispatcher.InvokeText("media.ratings", h.Ctx);
            TableColumns status = new TableColumns(h.Ctx.Sink.Tables[0]);
            Assert.That(status.Column("Value")[0], Is.EqualTo("c64"));
            Assert.That(status.Column("Value")[1], Is.EqualTo("6510"));
            Assert.That(status.Column("Value")[3], Is.EqualTo("Commodore 64"));
            Assert.That(status.Column("Value")[5], Is.EqualTo("2"));
        }

        [Test]
        public void RatingsDownload_FetchesTheShippedLink_Imports_ThenSaysNotDue()
        {
            Harness h = Setup(new FakeC64Machine(), withHewson: true);
            using (MemoryStream bytes = new MemoryStream())
            {
                using (ZipArchive archive = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
                {
                    using StreamWriter w = new StreamWriter(archive.CreateEntry("Metadata.xml").Open());
                    w.Write(LaunchBoxTwoGames);
                }
                // The link the shipped media-metadata.json gives; the command must not need it typed.
                h.Transport.Get["https://gamesdb.launchbox-app.com/Metadata.zip"] = bytes.ToArray();
            }

            h.Dispatcher.InvokeText("media.ratings.download", h.Ctx);

            Assert.That(h.Ctx.Sink.Lines, Has.Some.EqualTo("Ratings downloaded and imported."), string.Join(" | ", h.Ctx.Sink.Errors));
            Assert.That(h.Ctx.Sink.Lines, Has.Some.StartsWith("Ratings imported: "), "the activity lines are printed too");
            Assert.That(File.Exists(Path.Combine(h.CacheDir, "ratings", "launchbox", "commodore-64.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(h.CacheDir, "ratings", "launchbox", "Metadata.zip")), Is.False, "the download is not kept");
            h.Ctx.Sink.Lines.Clear();
            h.Ctx.Sink.Errors.Clear();

            h.Dispatcher.InvokeText("media.ratings.download", h.Ctx);

            Assert.That(h.Ctx.Sink.Lines, Has.Some.StartsWith("Not due: last fetched "));
            Assert.That(h.Transport.Fetched.Count, Is.EqualTo(1), "fetched once");
        }

        [Test]
        public void Search_AnUnknownSort_IsRefused()
        {
            Harness h = Setup(new FakeTapeMachine());

            h.Dispatcher.InvokeText("media.search --sort stars", h.Ctx);

            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("--sort takes"));
            Assert.That(h.Transport.Posted, Is.Empty, "nothing is asked of the site");
        }

        [Test]
        public void Pack_BuildsTheIndexesOfEveryCatalogueMachine_AndWritesThePack()
        {
            Harness h = Setup(new FakeTapeMachine());
            h.Catalogue.Add(new RetroCore.Hosting.Abstractions.MachineCatalogueEntry
            {
                Id = "c64",
                DisplayName = "fake C64",
                MachineTypeFullName = typeof(FakeC64Machine).FullName!,
                FilesPresent = true,
            });
            string pack = Path.Combine(_tempRoot, "out", "media-catalogue-pack.zip");

            h.Dispatcher.InvokeText("media.pack --out \"" + pack + "\"", h.Ctx);

            Assert.That(File.Exists(pack), Is.True, string.Join(" | ", h.Ctx.Sink.Errors));
            TableColumns rows = new TableColumns(h.Ctx.Sink.Tables[0]);
            Assert.That(rows.Column("Machine"), Does.Contain("c64"), "the id of the machine class [Machine] attribute");
            Assert.That(h.Ctx.Sink.Lines[^1], Does.StartWith("Pack: " + pack + ", 1 file(s)"), "the World of Dragon index");
            // "fake" (the entry the harness attaches) names a type that does not exist: it is said, not skipped silently.
            Assert.That(h.Ctx.Sink.Errors, Has.Some.Contains("Machine 'fake'"));
            using ZipArchive zip = ZipFile.OpenRead(pack);
            Assert.That(zip.GetEntry("pack.json"), Is.Not.Null);
        }

        private sealed class Harness
        {
            public CommandDispatcher Dispatcher = default!;
            public RecordingContext Ctx = default!;
            public ScriptedTransport Transport = default!;
            public FakeCatalogue Catalogue = default!;
            public string CacheDir = string.Empty;
        }

        /// <summary>
        /// The columns of a recorded table by name, so a test reads "Rating" and not column 7.
        /// </summary>
        private sealed class TableColumns
        {
            private readonly RetroCore.Commands.Abstractions.ITableModel _table;

            public TableColumns(RetroCore.Commands.Abstractions.ITableModel table)
            {
                _table = table;
            }

            public string[] Column(string name)
            {
                int c = -1;
                for (int i = 0; i < _table.Columns.Count; i++)
                {
                    if (_table.Columns[i] == name)
                    {
                        c = i;
                    }
                }
                Assert.That(c, Is.GreaterThanOrEqualTo(0), "no column " + name);
                string[] cells = new string[_table.RowCount];
                for (int r = 0; r < cells.Length; r++)
                {
                    cells[r] = _table.Cell(r, c);
                }
                return cells;
            }
        }

        private static Harness Setup(object machine)
        {
            return Setup(machine, withHewson: false);
        }

        private static Harness Setup(object machine, bool withHewson)
        {
            ScriptedTransport transport = new ScriptedTransport();
            if (withHewson)
            {
                // Two titles the ratings know, beside the Dragon one they do not.
                transport.Listing(Root, Listing(("Dragon Data Ltd", true, 0), ("Hewson", true, 0)));
                transport.Listing(Root + "/Hewson", Listing(("Uridium", true, 0), ("Paradroid", true, 0)));
            }
            else
            {
                transport.Listing(Root, Listing(("Dragon Data Ltd", true, 0)));
            }
            transport.Listing(Root + "/Dragon Data Ltd", Listing(("Monsters & Magic", true, 0)));
            transport.Listing(TitleFolder, Listing(
                ("folder.jpg", false, 600163),
                (CasName, false, 17970),
                ("Monsters & Magic (1983)(Dragon Data Ltd)[!].wav", false, 1003368)));

            string cacheDir = Path.Combine(Path.GetTempPath(), "RetroCoreMediaCliTests", "cache-" + Guid.NewGuid().ToString("N"));
            MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(transport, cacheDir);

            // The fakes' one source each, in place of the real shipped list (which gives "c64" its
            // real archives).
            ShippedOnlineSources shipped = new ShippedOnlineSources();
            shipped.Add(MediaCatalogueRegistry.MachineIdOf(typeof(FakeTapeMachine)), new MediaSourceDeclaration("worldofdragon", Root, "Test"));
            shipped.Add(MediaCatalogueRegistry.MachineIdOf(typeof(FakeC64Machine)), new MediaSourceDeclaration("worldofdragon", Root, "Test"));
            registry.UseShippedSources(shipped);

            FakeSession session = new FakeSession { MachineToAttach = machine };
            FakeCatalogue catalogue = new FakeCatalogue();
            CommandRegistry commands = new CommandRegistry();
            commands.AddModule(new MachineCommandModule(session, catalogue));
            commands.AddModule(new MediaCommandModule(session, registry, catalogue));

            CommandDispatcher dispatcher = new CommandDispatcher(commands);
            RecordingContext ctx = new RecordingContext();
            commands.BindContext(ctx);
            catalogue.Add(new RetroCore.Hosting.Abstractions.MachineCatalogueEntry
            {
                Id = "fake",
                DisplayName = "fake",
                AssemblyPath = @"C:\fake\fake.dll",
                MachineTypeFullName = "Fake.fake",
                FilesPresent = true,
            });
            dispatcher.InvokeText("machine.start fake", ctx);
            ctx.Sink.Lines.Clear();
            ctx.Sink.Errors.Clear();
            ctx.Sink.Tables.Clear();
            return new Harness { Dispatcher = dispatcher, Ctx = ctx, Transport = transport, Catalogue = catalogue, CacheDir = cacheDir };
        }

        /// <summary>Builds a World of Dragon listing reply from (name, isDir, size) entries under the folder named in the test.</summary>
        private static string Listing(params (string name, bool isDir, long size)[] entries)
        {
            // The url_path is filled in by ScriptedTransport.Listing, which knows the folder.
            System.Text.StringBuilder sb = new System.Text.StringBuilder("{\"files\":{");
            for (int i = 0; i < entries.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }
                sb.Append('"').Append(Escape(entries[i].name)).Append("\":{\"basename\":\"").Append(Escape(entries[i].name))
                  .Append("\",\"is_dir\":").Append(entries[i].isDir ? "true" : "false")
                  .Append(",\"filesize\":").Append(entries[i].size)
                  .Append(",\"url_path\":\"%DIR%/").Append(Escape(entries[i].name)).Append("\"}");
            }
            return sb.Append("}}").ToString();
        }

        private static string Escape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        /// <summary>Answers World of Dragon listing posts and GETs from scripted replies, counting each.</summary>
        private sealed class ScriptedTransport : IMediaCatalogueTransport
        {
            private readonly Dictionary<string, string> _post = new Dictionary<string, string>(StringComparer.Ordinal);

            public readonly Dictionary<string, byte[]> Get = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            public readonly List<string> Posted = new List<string>();

            public readonly List<string> Fetched = new List<string>();

            /// <summary>When set: the context that knows whether a download holds the machine up.</summary>
            public RecordingContext? Context;

            public bool DownloadedOnMachineThread;

            public void Listing(string dir, string jsonWithDirPlaceholder)
            {
                _post[WorldOfDragonProvider.BuildListingForm(dir)] = jsonWithDirPlaceholder.Replace("%DIR%", Escape(dir));
            }

            public string GetText(string url)
            {
                Fetched.Add(url);
                return System.Text.Encoding.UTF8.GetString(Get[url]);
            }

            public string PostFormText(string url, string formBody, string accept)
            {
                Posted.Add(formBody);
                if (!_post.TryGetValue(formBody, out string? reply))
                {
                    throw new InvalidOperationException("Unexpected POST " + formBody);
                }
                return reply;
            }

            public long GetToStream(string url, Stream destination, MediaCatalogueProgress? progress)
            {
                Fetched.Add(url);
                DownloadedOnMachineThread |= Context != null && Context.IsOnMachineThread;
                if (!Get.TryGetValue(url, out byte[]? body))
                {
                    throw new InvalidOperationException("Unexpected GET " + url);
                }
                destination.Write(body, 0, body.Length);
                return body.Length;
            }
        }

        /// <summary>A machine with one cassette slot that the test gives the World of Dragon Dragon root.</summary>
        private class FakeTapeMachine : IStorageMountable
        {
            public readonly StorageSlotDescriptor[] Slots =
            {
                new StorageSlotDescriptor("tape", MachineMediaType.Tapes, 1, "Cassette tape", new[] { ".cas" }, allowsNewFile: true),
            };

            private readonly HashSet<string> _mounted = new HashSet<string>();

            public readonly List<(string slot, int unit, string path)> Mounts = new List<(string, int, string)>();

            public bool LastReadOnly;

            /// <summary>When set: the context that knows whether a change runs on the machine's thread.</summary>
            public RecordingContext? Context;

            public bool ChangedBesideTheMachine;

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => Slots;

            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => Record(slotId, unit, name, readOnly);

            public bool MountFile(string slotId, int unit, string path, bool readOnly) => Record(slotId, unit, path, readOnly);

            public bool Unmount(string slotId, int unit)
            {
                NoteThread();
                return _mounted.Remove(slotId + ":" + unit);
            }

            public bool IsMounted(string slotId, int unit) => _mounted.Contains(slotId + ":" + unit);

            public MountedMediaInfo? GetMountInfo(string slotId, int unit) => null;

            public int AutoMount(string mediaDirectory) => 0;

            private void NoteThread() => ChangedBesideTheMachine |= Context != null && !Context.IsOnMachineThread;

            private bool Record(string slotId, int unit, string path, bool readOnly)
            {
                NoteThread();
                Mounts.Add((slotId, unit, path));
                LastReadOnly = readOnly;
                _mounted.Add(slotId + ":" + unit);
                return true;
            }
        }

        /// <summary>The same machine as a C64, so the metadata gives it a CPU and a ratings platform.</summary>
        [Machine(Id = "c64")]
        private sealed class FakeC64Machine : FakeTapeMachine
        {
        }

        /// <summary>A machine no list gives a source.</summary>
        private sealed class PlainMachine
        {
        }
    }
}
