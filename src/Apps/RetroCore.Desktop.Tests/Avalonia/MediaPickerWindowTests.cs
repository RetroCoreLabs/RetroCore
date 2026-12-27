//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.AppleI;
using RetroCore.Machines.Dragon;
using RetroCore.Media.Catalogue;
using RetroCore.Desktop.Themes;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// The media picker opened from a Storage or Cartridge row: a This-computer tab for every
    /// machine, an Online tab only for machines that declare an archive, the local list built from
    /// the machine's media folder, and a choice handed back through <see cref="MediaPickerWindow.Picked"/>.
    /// Opening it never touches the network. The RetroCore root is a temp folder, so the user's real
    /// media folders are never read or written.
    /// </summary>
    /// <remarks>
    /// Each test opens its temp root with <c>using</c> in its own body (<see cref="TempRetroCoreRoot"/>)
    /// and not in <c>[TearDown]</c>, which did not run under <c>[AvaloniaTest]</c> before Avalonia 12: the root would stay
    /// pointed at the last temp folder and every later test in the process would look for its ROMs
    /// and disks there. Measured 2026-10-31; the cause is written up on the helper.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class MediaPickerWindowTests
    {
        private const double TestWidth = 1100.0;

        private const double TestHeight = 700.0;

        private const string RootPrefix = "RetroCoreMediaPickerWindowTests";

        [SetUp]
        public void SetUp()
        {
            // SetUp does run under [AvaloniaTest]; TearDown does too only since Avalonia 12, so nothing here needs undoing.
            ThemeManager.Instance.ApplyTheme(BuiltInThemes.Dark, persist: false);
        }

        [AvaloniaTest]
        public void MachineWithAnArchive_ShowsBothTabs()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaPickerWindow window = Open(root.Path, typeof(Dragon32Machine), new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape"));
            try
            {
                Assert.That(window.TabNames, Is.EqualTo(new[] { "This computer", "Online", "Activity" }), "the Activity tab came with the online catalogue on 2026-10-31");
                Assert.That(HasTextContaining(window, "World of Dragon"), Is.True, "the Online tab names the site the Dragon 32 declares");
                Assert.That(HasButton(window, "Save to media folder"), Is.True);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void ActivityTab_ShowsTheCatalogueLog_ErrorsInRed_ChipsFilter_AndOkIsOff()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(new FakeSite(), Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            service.Activity.Add(MediaCatalogueActivityLevel.Progress, "worldofdragon", "downloads/Software/Dragon", "Listing page 1");
            service.Activity.Add(MediaCatalogueActivityLevel.Info, "worldofdragon", "downloads/Software/Dragon", "Index ready: 3 release(s)");
            service.Activity.AddError("demozoo", "platform=3&production_type=1", "Building the index failed", new System.Net.Http.HttpRequestException("403 (Forbidden)"));
            MediaPickerWindow window = new MediaPickerWindow(service, new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape"), "Dragon 32");
            try
            {
                window.Show();
                window.Measure(new Size(TestWidth, TestHeight));
                window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
                FindFirst<TabControl>(window).SelectedIndex = 2;
                PumpFor(100);
                MediaActivityPanel panel = FindFirst<MediaActivityPanel>(window);

                // The default leaves the progress lines out.
                Assert.That(panel.Rows.Count, Is.EqualTo(2));
                Assert.That(panel.Summary, Does.StartWith("3 line(s) kept · 1 error(s)"));
                MediaActivityRow error = panel.Rows[1];
                Assert.That(error.Level, Is.EqualTo("Error"));
                Assert.That(error.Message, Does.Contain("HttpRequestException: 403"));
                Assert.That(((ISolidColorBrush)error.TextBrush).Color, Is.EqualTo(((ISolidColorBrush)ThemeBrushes.Error).Color));

                panel.Show(0);
                Assert.That(panel.Rows.Count, Is.EqualTo(3), "Everything shows the progress line too");
                panel.Show(2);
                Assert.That(panel.Rows.Count, Is.EqualTo(1), "Errors only");

                // A line written later from a worker thread reaches the grid through the timer.
                System.Threading.Thread writer = new System.Threading.Thread(() => service.Activity.AddError("bbcmicro", "games", "Search failed", new InvalidOperationException("down")));
                writer.Start();
                writer.Join();
                DateTime deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline && panel.Rows.Count < 2)
                {
                    PumpFor(20);
                }
                Assert.That(panel.Rows.Count, Is.EqualTo(2), "the worker's error is shown without a click");

                Assert.That(FindButton(window, "OK").IsEnabled, Is.False, "nothing on the Activity tab can be chosen");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void MachineWithNoArchive_ShowsOnlyThisComputer()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaPickerWindow window = Open(root.Path, typeof(AppleIMachine), new MediaPickRequest(MachineMediaType.Tapes, new[] { ".wav" }, "Cassette"));
            try
            {
                Assert.That(window.TabNames, Is.EqualTo(new[] { "This computer" }));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void ThisComputer_ListsTheMediaFolder_AndUseHandsTheFileBack()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(Dragon32Machine), MachineMediaType.Tapes);
            Directory.CreateDirectory(folder);
            string tape = Path.Combine(folder, "Game.cas");
            File.WriteAllBytes(tape, new byte[] { 0x55, 0x3C });
            File.WriteAllBytes(Path.Combine(folder, "Notes.txt"), new byte[] { 1 });

            MediaPickerWindow window = Open(root.Path, typeof(Dragon32Machine), new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape"));
            string? picked = null;
            window.Picked += path => picked = path;
            try
            {
                Assert.That(window.LocalFiles.Count, Is.EqualTo(1), "only the .cas is offered for a cassette");
                Assert.That(window.LocalFiles[0].Path, Is.EqualTo(Path.GetFullPath(tape)));
                Assert.That(window.LocalFiles[0].Place, Is.EqualTo(LocalMediaPlace.MediaFolder));

                Button ok = FindButton(window, "OK");
                Assert.That(ok.IsEnabled, Is.False, "OK waits for a file to be selected");
                Assert.That(window.LocalRows.Count, Is.EqualTo(1));
                Assert.That(window.LocalRows[0].Kind, Is.EqualTo("Tape"), "the Kind column names the media kind");
                Assert.That(window.LocalRows[0].Where, Is.EqualTo("Media folder"));
                Assert.That(window.FitChip, Is.Null, "a request without a machine check has no \"Fits this drive\" chip");
                DataGrid grid = FindFirst<DataGrid>(window);
                grid.SelectedIndex = 0;
                PumpFor(50);
                Assert.That(ok.IsEnabled, Is.True);
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(50);

                Assert.That(picked, Is.EqualTo(Path.GetFullPath(tape)));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void ThisComputer_HidesAFileTheDriveCannotRead_ThenShowsItGreyedWithWhy_AndKeepsOkOff()
        {
            // The request carries the machine's own check: a Macintosh 512K cannot read an 800K
            // disk. By default the window lists only files the drive reads (the "Fits this drive"
            // chip is on). With the chip off the refused file is listed too, greyed, with the
            // machine's reason in the Note column and the footer, and OK will not take it.
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(Dragon32Machine), MachineMediaType.Disks);
            Directory.CreateDirectory(folder);
            string big = Path.Combine(folder, "System 6.0.7 800K.dsk");
            string small = Path.Combine(folder, "System 1.1 400K.dsk");
            File.WriteAllBytes(big, new byte[16]);
            File.WriteAllBytes(small, new byte[16]);
            const string reason = "That is an 800K disk; this drive reads 400K disks only.";

            MediaPickRequest request = new MediaPickRequest(MachineMediaType.Disks, new[] { ".dsk" }, "Floppy drive, unit 0", null,
                path => Path.GetFileName(path).Contains("800K", StringComparison.Ordinal) ? reason : null);
            MediaPickerWindow window = Open(root.Path, typeof(Dragon32Machine), request);
            string? picked = null;
            window.Picked += path => picked = path;
            try
            {
                Assert.That(window.FitChip, Is.Not.Null, "a request with a check gets the chip");
                Assert.That(window.FitChip!.IsChecked, Is.True, "and it starts on");
                Assert.That(window.LocalRows.Count, Is.EqualTo(1), "only the file the drive reads is listed");
                Assert.That(window.LocalRows[0].Name, Does.Contain("400K"));
                Assert.That((string)window.FitChip.Content!, Does.EndWith("1"), "the chip counts the files that fit");
                Assert.That(HasTextContaining(window, "1 hidden"), Is.True, "the footer says one file is hidden and why");

                window.FitChip.IsChecked = false;
                window.FitChip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(50);
                Assert.That(window.LocalRows.Count, Is.EqualTo(2), "with the chip off the refused file is listed too");
                LocalMediaRow? refused = null;
                LocalMediaRow? fine = null;
                for (int i = 0; i < window.LocalRows.Count; i++)
                {
                    if (window.LocalRows[i].Name.Contains("800K", StringComparison.Ordinal)) refused = window.LocalRows[i];
                    else fine = window.LocalRows[i];
                }
                Assert.That(refused, Is.Not.Null);
                Assert.That(fine, Is.Not.Null);
                Assert.That(refused!.Fits, Is.False);
                Assert.That(refused.Problem, Is.EqualTo(reason), "the Note column carries the machine's words");
                Assert.That(refused.TextBrush, Is.SameAs(ThemeBrushes.SecondaryText), "a refused file is greyed");
                Assert.That(fine!.Fits, Is.True);
                Assert.That(fine.Problem, Is.Empty);
                Assert.That(fine.TextBrush, Is.SameAs(ThemeBrushes.PrimaryText));

                DataGrid grid = FindFirst<DataGrid>(window);
                Button ok = FindButton(window, "OK");
                grid.SelectedItem = refused;
                PumpFor(50);
                Assert.That(ok.IsEnabled, Is.False, "OK does not take a file the drive cannot read");
                Assert.That(HasTextContaining(window, reason), Is.True, "the footer says why");
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(50);
                Assert.That(picked, Is.Null, "nothing was chosen");

                grid.SelectedItem = fine;
                PumpFor(50);
                Assert.That(ok.IsEnabled, Is.True, "a file the drive reads can be chosen");
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(50);
                Assert.That(picked, Is.EqualTo(Path.GetFullPath(small)));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void ForMachine_TitlesWithTheMachinesDisplayName()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaPickerWindow window = MediaPickerWindow.ForMachine(typeof(Dragon32Machine), new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape"));
            try
            {
                string name = MediaPickerWindow.DisplayNameOf(typeof(Dragon32Machine));
                Assert.That(name, Is.Not.EqualTo(nameof(Dragon32Machine)), "the Dragon 32 has a [Machine] display name");
                Assert.That(window.Title, Does.Contain(name));
                Assert.That(window.Request.Category, Is.EqualTo(MachineMediaType.Tapes));
                Assert.That(window.Service.MachineType, Is.EqualTo(typeof(Dragon32Machine)));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTest]
        public void StorageWindowMount_OpensThePicker_AndUseMountsTheTape()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(Dragon32Machine), MachineMediaType.Tapes);
            Directory.CreateDirectory(folder);
            string tape = Path.Combine(folder, "Game.cas");
            File.WriteAllBytes(tape, new byte[] { 0x55, 0x55, 0x3C, 0x00 });

            Dragon32Machine machine = new Dragon32Machine();
            StorageWindow storage = new StorageWindow(machine);
            try
            {
                storage.Show();
                storage.Measure(new Size(TestWidth, TestHeight));
                storage.Arrange(new Rect(0, 0, TestWidth, TestHeight));
                PumpFor(150);

                // The Mount button of the cassette row: its DataContext is the slot it mounts into.
                List<Button> buttons = new List<Button>();
                Collect(storage, buttons);
                Button? mount = null;
                string slotId = string.Empty;
                for (int i = 0; i < buttons.Count; i++)
                {
                    if (buttons[i].Content is string text && text == "Mount…"
                        && buttons[i].DataContext is RetroCore.Abstractions.Storage.StorageSlotDescriptor slot
                        && slot.MediaCategory == MachineMediaType.Tapes)
                    {
                        mount = buttons[i];
                        slotId = slot.SlotId;
                        break;
                    }
                }
                Assert.That(mount, Is.Not.Null, "the Dragon 32 Storage window has a cassette row with a Mount button");
                Assert.That(machine.IsMounted(slotId, 0), Is.False);

                mount!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(150);

                Assert.That(storage.OwnedWindows.Count, Is.EqualTo(1), "Mount opens one picker window");
                MediaPickerWindow? picker = storage.OwnedWindows[0] as MediaPickerWindow;
                Assert.That(picker, Is.Not.Null, "the window Mount opens is the media picker");
                Assert.That(picker!.LocalFiles.Count, Is.EqualTo(1));

                FindFirst<DataGrid>(picker).SelectedIndex = 0;
                PumpFor(50);
                FindButton(picker, "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(150);

                Assert.That(machine.IsMounted(slotId, 0), Is.True, "choosing the file in the picker mounts it in the row's slot");
                Assert.That(HasTextContaining(storage, "Game.cas"), Is.True, "the Storage window shows the mounted tape");
            }
            finally
            {
                storage.Close();
                machine.Unmount(slotId: FirstTapeSlot(machine), unit: 0);
                PumpFor(50);
            }
        }

        /// <summary>
        /// The PC/AT CD-ROM row: Mount offers the CUE sheet and its BIN, the BIN is held back with
        /// the machine's plain message naming the CUE sheet, and choosing the CUE sheet mounts the
        /// disc. retrocore-cli gives the same message through the same machine call
        /// (<c>PcAtCdRomMountTests</c> in the CLI integration tests).
        /// </summary>
        [AvaloniaTest]
        public void StorageWindowMount_PcAtCdRom_MountsTheCue_AndTellsALoneBinToMountTheCue()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(RetroCore.Machines.PCAT.PcAt486Machine), MachineMediaType.OpticalDisks);
            Directory.CreateDirectory(folder);
            string cue = Path.Combine(folder, "GAME.CUE");
            File.WriteAllBytes(Path.Combine(folder, "GAME.BIN"), new byte[2 * 2352]);
            File.WriteAllText(cue, "FILE \"GAME.BIN\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");

            RetroCore.Machines.PCAT.PcAt486Machine machine = new RetroCore.Machines.PCAT.PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });
            StorageWindow storage = new StorageWindow(machine);
            try
            {
                storage.Show();
                storage.Measure(new Size(TestWidth, TestHeight));
                storage.Arrange(new Rect(0, 0, TestWidth, TestHeight));
                PumpFor(150);

                List<Button> buttons = new List<Button>();
                Collect(storage, buttons);
                Button? mount = null;
                for (int i = 0; i < buttons.Count; i++)
                {
                    if (buttons[i].Content is string text && text == "Mount…"
                        && buttons[i].DataContext is RetroCore.Abstractions.Storage.StorageSlotDescriptor slot
                        && slot.SlotId == "cdrom")
                    {
                        mount = buttons[i];
                        break;
                    }
                }
                Assert.That(mount, Is.Not.Null, "the PC/AT Storage window has a CD-ROM row with a Mount button");
                mount!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(150);

                MediaPickerWindow? picker = storage.OwnedWindows.Count == 1 ? storage.OwnedWindows[0] as MediaPickerWindow : null;
                Assert.That(picker, Is.Not.Null, "Mount opens the media picker");
                Assert.That(picker!.LocalFiles.Count, Is.EqualTo(2), "the CUE sheet and its BIN are both offered");
                Assert.That(picker.LocalRows.Count, Is.EqualTo(1), "the BIN is held back by the Fits this drive chip");
                Assert.That(picker.LocalRows[0].Name, Does.Contain("GAME.CUE"));

                picker.FitChip!.IsChecked = false;
                picker.FitChip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(50);
                LocalMediaRow? bin = null;
                for (int i = 0; i < picker.LocalRows.Count; i++)
                {
                    if (picker.LocalRows[i].Name.Contains("GAME.BIN", StringComparison.Ordinal)) bin = picker.LocalRows[i];
                }
                Assert.That(bin, Is.Not.Null);
                Assert.That(bin!.Fits, Is.False);
                Assert.That(bin.Problem, Does.Contain("Mount GAME.CUE instead"), "the Note column tells the user which file to mount");

                picker.FitChip.IsChecked = true;
                picker.FitChip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(50);
                FindFirst<DataGrid>(picker).SelectedIndex = 0;
                PumpFor(50);
                FindButton(picker, "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(150);

                Assert.That(machine.IsMounted("cdrom", 0), Is.True, "choosing the CUE sheet mounts the disc");
                Assert.That(machine.CdRomDrive!.Medium!.TrackCount, Is.EqualTo(1));
            }
            finally
            {
                storage.Close();
                machine.Unmount("cdrom", 0);
                PumpFor(50);
            }
        }

        [AvaloniaTest]
        public void CartridgeWindowInsert_OpensThePickerWithBothTabs_AndUseInsertsTheCartridge()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            // The Dragon 32 takes .rom, .ccc and .cco cartridges, and World of Dragon (its Online
            // tab) serves cartridges as .rom files beside each game.
            string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(Dragon32Machine), MachineMediaType.Cartridges);
            Directory.CreateDirectory(folder);
            string rom = Path.Combine(folder, "Game.rom");
            byte[] image = new byte[8192];
            for (int i = 0; i < image.Length; i++)
            {
                image[i] = 0x12;
            }
            File.WriteAllBytes(rom, image);

            Dragon32Machine machine = new Dragon32Machine();
            CartridgeWindow cartridge = new CartridgeWindow(machine);
            try
            {
                cartridge.Show();
                cartridge.Measure(new Size(TestWidth, TestHeight));
                cartridge.Arrange(new Rect(0, 0, TestWidth, TestHeight));
                PumpFor(150);
                Assert.That(machine.CurrentCartridge, Is.Null, "no cartridge before the test inserts one");

                FindButton(cartridge, "Insert from file…").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(150);

                Assert.That(cartridge.OwnedWindows.Count, Is.EqualTo(1), "Insert from file opens one picker window");
                MediaPickerWindow? picker = cartridge.OwnedWindows[0] as MediaPickerWindow;
                Assert.That(picker, Is.Not.Null, "the window Insert opens is the media picker");
                Assert.That(picker!.TabNames, Is.EqualTo(new[] { "This computer", "Online", "Activity" }), "the Dragon 32 declares an archive, so cartridges can come from the web");
                Assert.That(picker.Request.Category, Is.EqualTo(MachineMediaType.Cartridges));
                Assert.That(picker.LocalFiles.Count, Is.EqualTo(1));

                FindFirst<DataGrid>(picker).SelectedIndex = 0;
                PumpFor(50);
                FindButton(picker, "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(150);

                Assert.That(machine.CurrentCartridge, Is.Not.Null, "choosing the file in the picker inserts the cartridge");
                Assert.That(machine.CurrentCartridge!.Name, Is.EqualTo("Game.rom"));
            }
            finally
            {
                cartridge.Close();
                PumpFor(50);
            }
        }

        [AvaloniaTest]
        public void OnlineTab_FetchesTheRatingsByItself_AfterTheIndexes_AndTheRowsGetTheirRating()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            FakeSite site = new FakeSite { RatingsZip = OneRating() };
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(site, Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            Dragon32Machine machine = new Dragon32Machine();
            MediaPickRequest tapeRow = new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape", MediaTypeMap.FromMachine(machine));
            MediaPickerWindow window = new MediaPickerWindow(service, tapeRow, "Dragon 32");
            try
            {
                window.Show();
                window.Measure(new Size(TestWidth, TestHeight));
                window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
                OnlineMediaPanel panel = FindFirst<OnlineMediaPanel>(window);
                FindFirst<TabControl>(window).SelectedIndex = 1;
                PumpFor(100);
                Assert.That(site.RatingsFetches, Is.EqualTo(0), "nothing is fetched before the background work starts");

                panel.BeginBackgroundWork();
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && (FindRow(panel, "Tape Game") == null || FindRow(panel, "Tape Game")!.RatingText.Length == 0))
                {
                    PumpFor(20);
                }

                Assert.That(site.RatingsFetches, Is.EqualTo(1), "the shipped metadata switches fetching on, and it runs once");
                Assert.That(FindRow(panel, "Tape Game"), Is.Not.Null);
                Assert.That(FindRow(panel, "Tape Game")!.RatingText, Does.StartWith("4.5"), "the row on screen gets the rating the download brought");
                Assert.That(FindRow(panel, "Cart Game")!.RatingText, Is.Empty, "LaunchBox has no Cart Game");
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>
        /// The background typing took a release from the list before the ratings came and hands it
        /// back after: the release in the list must keep its rating.
        /// </summary>
        [AvaloniaTest]
        public void OnlineTab_ARowTypedWhileTheRatingsCome_KeepsItsRating()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            using System.Threading.ManualResetEventSlim typing = new System.Threading.ManualResetEventSlim(false);
            using System.Threading.ManualResetEventSlim rated = new System.Threading.ManualResetEventSlim(false);
            FakeSite site = new FakeSite { RatingsZip = OneRating() };
            // The ratings wait until the typing has asked for the tape's files; the files wait until
            // the rating is on screen.
            site.BeforeRatings = () => typing.Wait(EventLimitMs);
            site.BeforeTapeFiles = () =>
            {
                typing.Set();
                rated.Wait(EventLimitMs);
            };
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(site, Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            Dragon32Machine machine = new Dragon32Machine();
            MediaPickRequest tapeRow = new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape", MediaTypeMap.FromMachine(machine));
            MediaPickerWindow window = new MediaPickerWindow(service, tapeRow, "Dragon 32");
            try
            {
                window.Show();
                OnlineMediaPanel panel = FindFirst<OnlineMediaPanel>(window);
                FindFirst<TabControl>(window).SelectedIndex = 1;
                panel.BeginBackgroundWork();

                Assert.That(PumpUntil(() => FindRow(panel, "Tape Game") is OnlineReleaseRow row && row.RatingText.Length != 0), Is.True, "the rating came on screen");
                Assert.That(FindRow(panel, "Tape Game")!.Item!.HasKnownExtensions, Is.False, "the typing is still held back");
                rated.Set();
                Assert.That(PumpUntil(() => FindRow(panel, "Tape Game")!.Item!.HasKnownExtensions), Is.True, "the release is typed");

                Assert.That(FindRow(panel, "Tape Game")!.RatingText, Does.StartWith("4.5"));
                // The filters, the sort order and the next drawing of the list read the release itself.
                Assert.That(FindRow(panel, "Tape Game")!.Item!.Details.Rating, Is.Not.Null, "the typed release replaced the rated one");
            }
            finally
            {
                rated.Set();
                window.Close();
                PumpFor(50);
            }
        }

        /// <summary>
        /// The ratings come after a search has filled its releases in and before its answer is on
        /// screen: the rows get their rating.
        /// </summary>
        [AvaloniaTest]
        public void OnlineTab_RatingsThatComeWhileASearchEnds_AreInItsRows()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            FakeSite site = new FakeSite();
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(site, Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            Dragon32Machine machine = new Dragon32Machine();
            MediaPickRequest tapeRow = new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape", MediaTypeMap.FromMachine(machine));
            MediaPickerWindow window = new MediaPickerWindow(service, tapeRow, "Dragon 32");
            // The search writes this line on its own thread, so the test knows which thread to wait for.
            System.Threading.Thread? searcher = null;
            using System.Threading.ManualResetEventSlim searching = new System.Threading.ManualResetEventSlim(false);
            service.Activity.OnActivityAdded += entry =>
            {
                if (entry.Message.StartsWith("Search for", StringComparison.Ordinal))
                {
                    searcher = System.Threading.Thread.CurrentThread;
                    searching.Set();
                }
            };
            try
            {
                window.Show();
                OnlineMediaPanel panel = FindFirst<OnlineMediaPanel>(window);
                FindFirst<TabControl>(window).SelectedIndex = 1;
                panel.StartSearch();

                // The screen's thread is this one: nothing is shown until PumpUntil.
                Assert.That(searching.Wait(EventLimitMs), Is.True, "the search ran");
                Assert.That(searcher!.Join(EventLimitMs), Is.True, "the search ended");
                string zip = Path.Combine(root.Path, "Metadata.zip");
                File.WriteAllBytes(zip, OneRating());
                service.ImportLaunchBoxRatings(zip);

                Assert.That(PumpUntil(() => FindRow(panel, "Tape Game") != null), Is.True, "the answer is on screen");
                Assert.That(FindRow(panel, "Tape Game")!.RatingText, Does.StartWith("4.5"));
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        [AvaloniaTest]
        public void OnlineTab_TypesReleasesInTheBackground_BadgesThem_AndGreysTheOtherKinds()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            // A tiny World of Dragon: one publisher with a tape game and a cartridge game. The site
            // answers from memory, so the test touches no network and the typer's requests can be counted.
            FakeSite site = new FakeSite();
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(site, Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            Dragon32Machine machine = new Dragon32Machine();
            MediaPickRequest tapeRow = new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape", MediaTypeMap.FromMachine(machine));
            MediaPickerWindow window = new MediaPickerWindow(service, tapeRow, "Dragon 32");
            try
            {
                window.Show();
                window.Measure(new Size(TestWidth, TestHeight));
                window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
                PumpFor(100);
                Assert.That(site.Listings, Is.EqualTo(0), "opening the picker without BeginBackgroundWork asks the site nothing");

                OnlineMediaPanel panel = FindFirst<OnlineMediaPanel>(window);
                // The Online tab must be the one on screen, or the list never builds its rows.
                FindFirst<TabControl>(window).SelectedIndex = 1;
                PumpFor(100);
                panel.BeginBackgroundWork();
                // The index is built (root + publisher) and shown as it grows, with no search typed;
                // then the typer lists each game folder once.
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && FindRow(panel, "Tape Game") == null)
                {
                    PumpFor(20);
                }
                Assert.That(FindRow(panel, "Tape Game"), Is.Not.Null, "the releases are on screen without a search");
                deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && site.Listings < 4)
                {
                    PumpFor(20);
                }
                Assert.That(site.Listings, Is.EqualTo(4), "root, publisher, and one listing per game for the types; saw: " + string.Join(" | ", site.Forms));
                PumpFor(100);

                MediaCatalogueItem[] items = service.Search(new MediaCatalogueQuery(string.Empty, 0), null, null);
                Assert.That(items.Length, Is.EqualTo(2));
                Assert.That(service.UntypedBacklog().Length, Is.EqualTo(0), "both games are typed in the index now");

                // The badges, through the same method the rows use.
                string tapeBadge = panel.Badge(FindItem(items, "Tape Game"), out bool tapeFits);
                string cartBadge = panel.Badge(FindItem(items, "Cart Game"), out bool cartFits);
                Assert.That(tapeBadge, Is.EqualTo("Tape"));
                Assert.That(tapeFits, Is.True, "the row was opened for a tape");
                Assert.That(cartBadge, Is.EqualTo("Cartridge"));
                Assert.That(cartFits, Is.False, "a cartridge is greyed on a tape row");
                Assert.That(panel.Badge(new MediaCatalogueItem("worldofdragon", "r", "p", "x", "", 0, "", null), out bool unknownFits), Is.EqualTo("?"));
                Assert.That(unknownFits, Is.False, "not looked at yet is grey too");

                // Search shows the rows with their badges.
                panel.SearchText = string.Empty;
                FindButton(window, "Search").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline && (FindRow(panel, "Tape Game") == null || FindRow(panel, "Tape Game")!.Kind != "Tape"))
                {
                    PumpFor(20);
                }
                OnlineReleaseRow tapeRow2 = FindRow(panel, "Tape Game")!;
                OnlineReleaseRow cartRow = FindRow(panel, "Cart Game")!;
                Assert.That(tapeRow2.Kind, Is.EqualTo("Tape"));
                Assert.That(tapeRow2.Fits, Is.True, "full colour: the row takes tapes");
                Assert.That(cartRow.Kind, Is.EqualTo("Cartridge"));
                Assert.That(cartRow.Fits, Is.False, "grey: a cartridge on a tape row");
                Assert.That(HasButton(window, "Check for updates"), Is.True);

                // The filter bar: Kind counts both, ticking Tape leaves only the tape game.
                PumpFor(800);
                Assert.That(panel.Facets, Is.Not.Null);
                Assert.That(FacetCount(panel.Facets!.Kinds, "Tape"), Is.EqualTo(1));
                Assert.That(FacetCount(panel.Facets.Kinds, "Cartridge"), Is.EqualTo(1));
                Assert.That(HasCheckBoxStartingWith(window, "Tape"), Is.True, "the Kind group lists Tape as a tick box");
                panel.Filter.SetKind("Tape", true);
                panel.ApplyFilters();
                PumpFor(50);
                Assert.That(panel.Rows.Count, Is.EqualTo(1));
                Assert.That(panel.Rows[0].Title, Is.EqualTo("Tape Game"));
                Assert.That(HasButton(window, "Clear filters"), Is.True);
                panel.Filter.Clear();
                panel.ApplyFilters();
                PumpFor(50);
                Assert.That(panel.Rows.Count, Is.EqualTo(2));
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        [AvaloniaTest]
        public void OnlineTab_WithRatings_ShowsRatingAndGenreColumns_TheirFilters_AndTheSortBoxOrdersByRating()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            FakeSite site = new FakeSite();
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(site, Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            // Ratings for the two fake games: the cartridge game is the better one.
            RetroCore.Media.Catalogue.Ratings.MediaRatingIndex ratings = new RetroCore.Media.Catalogue.Ratings.MediaRatingIndex("launchbox", "Dragon 32/64");
            ratings.Add(new RetroCore.Media.Catalogue.Ratings.MediaRatingEntry("Tape Game", Array.Empty<string>(), 0, new MediaRating(60, 12, "launchbox", 3, "1"), new[] { "Action" }, "1"));
            ratings.Add(new RetroCore.Media.Catalogue.Ratings.MediaRatingEntry("Cart Game", Array.Empty<string>(), 0, new MediaRating(90, 40, "launchbox", 4.5, "2"), new[] { "Puzzle" }, "2"));
            service.Ratings = ratings;
            Dragon32Machine machine = new Dragon32Machine();
            MediaPickRequest tapeRow = new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape", MediaTypeMap.FromMachine(machine));
            MediaPickerWindow window = new MediaPickerWindow(service, tapeRow, "Dragon 32");
            try
            {
                window.Show();
                window.Measure(new Size(TestWidth, TestHeight));
                window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
                OnlineMediaPanel panel = FindFirst<OnlineMediaPanel>(window);
                FindFirst<TabControl>(window).SelectedIndex = 1;
                PumpFor(100);
                Assert.That(panel.ShownColumns, Has.No.Member("Rating"), "no releases yet, so no Rating column");
                panel.BeginBackgroundWork();
                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && (FindRow(panel, "Tape Game") == null || FindRow(panel, "Cart Game") == null))
                {
                    PumpFor(20);
                }
                PumpFor(800);

                OnlineReleaseRow tape = FindRow(panel, "Tape Game")!;
                OnlineReleaseRow cart = FindRow(panel, "Cart Game")!;
                Assert.That(tape.RatingText, Is.EqualTo("3.0  (12)"));
                Assert.That(cart.RatingText, Is.EqualTo("4.5  (40)"));
                Assert.That(cart.Genre, Is.EqualTo("Puzzle"));
                Assert.That(panel.ShownColumns, Has.Member("Rating"));
                Assert.That(panel.ShownColumns, Has.Member("Genre"));
                Assert.That(panel.ShownColumns, Has.No.Member("CPU"), "World of Dragon names no CPU, so the column stays hidden");
                Assert.That(FacetCount(panel.Facets!.Ratings, "4"), Is.EqualTo(1));
                Assert.That(FacetCount(panel.Facets.Ratings, "3"), Is.EqualTo(1));
                Assert.That(HasCheckBoxStartingWith(window, "4 stars"), Is.True, "the Rating group lists 4 stars as a tick box");
                Assert.That(HasCheckBoxStartingWith(window, "Puzzle"), Is.True, "the Genre group lists Puzzle");
                Assert.That(panel.Facets.Cpus, Is.Empty);

                panel.Sort = MediaReleaseSort.Rating;
                PumpFor(50);
                Assert.That(panel.Rows[0].Title, Is.EqualTo("Cart Game"), "best first");
                Assert.That(panel.Rows[1].Title, Is.EqualTo("Tape Game"));

                panel.Filter.Set(MediaReleaseFacetGroup.Genre, "Action", true);
                panel.ApplyFilters();
                PumpFor(50);
                Assert.That(panel.Rows.Count, Is.EqualTo(1));
                Assert.That(panel.Rows[0].Title, Is.EqualTo("Tape Game"));
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        [AvaloniaTest]
        public void Picker_HasOkAndCancel_CancelClosesWithoutChoosing()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            MediaPickerWindow window = Open(root.Path, typeof(Dragon32Machine), new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas" }, "Cassette tape"));
            bool picked = false;
            bool closed = false;
            window.Picked += _ => picked = true;
            window.Closed += (_, _) => closed = true;
            Button ok = FindButton(window, "OK");
            Button cancel = FindButton(window, "Cancel");
            Assert.That(ok.IsDefault, Is.True, "Enter presses OK");
            Assert.That(cancel.IsCancel, Is.True, "Esc presses Cancel");
            Assert.That(ok.IsEnabled, Is.False, "nothing is selected, so OK cannot be pressed");
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpFor(100);
            Assert.That(closed, Is.True);
            Assert.That(picked, Is.False);
        }

        /// <summary>
        /// Renders the picker the way a user sees it (Online tab with a release selected, and the
        /// This-computer tab) in the dark and light themes, and saves the frames as PNG files in the
        /// test work folder under <c>screenshots</c>. Run by name to look at the layout.
        /// </summary>
        [AvaloniaTest]
        [Explicit("Writes screenshots for a person to look at.")]
        public void Picker_Screenshots()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            string outDir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "screenshots");
            Directory.CreateDirectory(outDir);
            string[] themes = { "dark", "light" };
            for (int t = 0; t < themes.Length; t++)
            {
                ThemeManager.Instance.ApplyTheme(t == 0 ? BuiltInThemes.Dark : BuiltInThemes.Light, persist: false);
                string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(Dragon32Machine), MachineMediaType.Tapes);
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, "Chuckie Egg (1983)(A and F).cas"), new byte[1200]);
                File.WriteAllBytes(Path.Combine(folder, "Dungeon Raid (1983)(Microdeal).cas"), new byte[4096]);
                FakeSite site = new FakeSite();
                MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(site, Path.Combine(root.Path, "Cache" + t)), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
                MediaPickRequest tapeRow = new MediaPickRequest(MachineMediaType.Tapes, new[] { ".cas", ".wav" }, "Cassette tape", MediaTypeMap.FromMachine(new Dragon32Machine()));
                MediaPickerWindow window = new MediaPickerWindow(service, tapeRow, "Dragon 32");
                try
                {
                    window.Width = 1320;
                    window.Height = 820;
                    window.Show();
                    PumpFor(200);
                    Save(window, Path.Combine(outDir, "media-picker-local-" + themes[t] + ".png"));

                    OnlineMediaPanel panel = FindFirst<OnlineMediaPanel>(window);
                    FindFirst<TabControl>(window).SelectedIndex = 1;
                    PumpFor(100);
                    panel.BeginBackgroundWork();
                    DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                    while (DateTime.UtcNow < deadline && site.Listings < 4)
                    {
                        PumpFor(20);
                    }
                    PumpFor(900);
                    List<DataGrid> grids = new List<DataGrid>();
                    Collect(window, grids);
                    // The release grid is the second grid (after This computer).
                    grids[1].SelectedIndex = 0;
                    PumpFor(400);
                    Save(window, Path.Combine(outDir, "media-picker-online-" + themes[t] + ".png"));
                }
                finally
                {
                    window.Close();
                    PumpFor(50);
                }
            }
            TestContext.Out.WriteLine("Screenshots in " + outDir);
        }

        [AvaloniaTest]
        public void SitesWindow_AddsASiteToTheUsersFile_SwitchesAShippedOneOff_AndBackOn()
        {
            using TempRetroCoreRoot root = TempRetroCoreRoot.Create(RootPrefix);
            // The Dragon 32 ships one site, World of Dragon. The user's file lives under the temp root.
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(new FakeSite(), Path.Combine(root.Path, "Cache")), typeof(Dragon32Machine), Path.Combine(root.Path, "Home"));
            Assert.That(service.Sources.Count, Is.EqualTo(1));
            MediaSourcesWindow window = new MediaSourcesWindow(service, "Dragon 32");
            try
            {
                window.Show();
                window.Measure(new Size(TestWidth, TestHeight));
                window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
                PumpFor(100);
                Assert.That(window.Rows.Count, Is.EqualTo(1));
                Assert.That(window.Rows[0], Does.Contain("[shipped]"));
                int changed = 0;
                window.SourcesChanged += () => changed++;

                // Add the Internet Archive CoCo library to the Dragon through the form.
                ComboBox shape = FindFirst<ComboBox>(window);
                shape.SelectedIndex = IndexOfSite(service, "internetarchive");
                // By name: the form gained an address box and setting boxes on 2026-11-01.
                FindTextBox(window, "RootBox").Text = "collection:softwarelibrary_coco2";
                FindTextBox(window, "DescriptionBox").Text = "CoCo on the archive";
                FindButton(window, "Add").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(100);

                string file = OnlineSourcesFile.DefaultPath();
                Assert.That(File.Exists(file), Is.True, "the sites file was written under the RetroCore root");
                Assert.That(File.ReadAllText(file), Does.Contain("softwarelibrary_coco2"));
                Assert.That(service.Sources.Count, Is.EqualTo(2), "the service reloaded its sources");
                Assert.That(service.Sources[1].Origin, Is.EqualTo(MediaCatalogueSourceOrigin.UserFile));
                Assert.That(window.Rows.Count, Is.EqualTo(2));
                Assert.That(window.Rows[1], Does.Contain("[yours]"));
                Assert.That(changed, Is.EqualTo(1));

                // Switch the shipped World of Dragon off for this machine, then back on.
                ListBox list = FindFirst<ListBox>(window);
                list.SelectedIndex = 0;
                PumpFor(50);
                FindButton(window, "Switch off").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(100);
                Assert.That(service.Sources.Count, Is.EqualTo(1), "only the user's site is left");
                Assert.That(service.Sources[0].Root, Is.EqualTo("collection:softwarelibrary_coco2"));
                Assert.That(window.Rows.Count, Is.EqualTo(2), "the switched-off one is still listed so it can come back");
                Assert.That(window.Rows[1], Does.Contain("switched off by you"));

                list.SelectedIndex = 1;
                PumpFor(50);
                FindButton(window, "Switch back on").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpFor(100);
                Assert.That(service.Sources.Count, Is.EqualTo(2));
                Assert.That(changed, Is.EqualTo(3));

                // A second service built later reads the same file and gets the user's site too.
                MediaCatalogueRegistry again = MediaCatalogueRegistry.CreateDefault(new FakeSite(), Path.Combine(root.Path, "Cache"));
                again.UseUserSources(OnlineSourcesFile.LoadDefault());
                Assert.That(again.GetSourcesFor(typeof(Dragon32Machine), null).Length, Is.EqualTo(2));
            }
            finally
            {
                window.Close();
                PumpFor(50);
            }
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private MediaPickerWindow Open(string rootPath, Type machineType, MediaPickRequest request)
        {
            MediaCatalogueService service = new MediaCatalogueService(MediaCatalogueRegistry.CreateDefault(), machineType, Path.Combine(rootPath, "Home"));
            MediaPickerWindow window = new MediaPickerWindow(service, request, machineType.Name);
            window.Show();
            window.Measure(new Size(TestWidth, TestHeight));
            window.Arrange(new Rect(0, 0, TestWidth, TestHeight));
            PumpFor(150);
            return window;
        }

        /// <summary>The longest a test waits for something that should happen; only a fault takes this long.</summary>
        private const int EventLimitMs = 30000;

        /// <summary>A LaunchBox download that rates "Tape Game" for the Dragon and nothing else.</summary>
        /// <returns>The zip.</returns>
        private static byte[] OneRating()
        {
            using MemoryStream bytes = new MemoryStream();
            using (System.IO.Compression.ZipArchive z = new System.IO.Compression.ZipArchive(bytes, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            {
                using StreamWriter w = new StreamWriter(z.CreateEntry("Metadata.xml").Open());
                w.Write("<?xml version=\"1.0\" standalone=\"yes\"?><LaunchBox>"
                    + "<Game><Name>Tape Game</Name><DatabaseID>1</DatabaseID><CommunityRating>4.5</CommunityRating>"
                    + "<CommunityRatingCount>10</CommunityRatingCount><Platform>Dragon 32/64</Platform><Genres>Platform</Genres></Game>"
                    + "</LaunchBox>");
            }
            return bytes.ToArray();
        }

        /// <summary>Lets the screen's thread work until something is so.</summary>
        /// <param name="condition">What to wait for.</param>
        /// <returns>False when it did not happen within <see cref="EventLimitMs"/>.</returns>
        private static bool PumpUntil(Func<bool> condition)
        {
            long end = Environment.TickCount64 + EventLimitMs;
            while (!condition())
            {
                if (Environment.TickCount64 > end)
                {
                    return false;
                }
                PumpFor(10);
            }
            return true;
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

        private static TextBox FindTextBox(Window window, string name)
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

        private static T FindFirst<T>(Window window)
            where T : class
        {
            List<T> all = new List<T>();
            Collect(window, all);
            Assert.That(all.Count, Is.GreaterThan(0), typeof(T).Name + " not found");
            return all[0];
        }

        private static Button FindButton(Window window, string caption)
        {
            List<Button> all = new List<Button>();
            Collect(window, all);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Content is string text && text == caption)
                {
                    return all[i];
                }
            }
            Assert.Fail("No button '" + caption + "'");
            return null!;
        }

        private static bool HasButton(Window window, string caption)
        {
            List<Button> all = new List<Button>();
            Collect(window, all);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Content is string text && text == caption)
                {
                    return true;
                }
            }
            return false;
        }

        private static string FirstTapeSlot(Dragon32Machine machine)
        {
            IReadOnlyList<RetroCore.Abstractions.Storage.StorageSlotDescriptor> slots = machine.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].MediaCategory == MachineMediaType.Tapes)
                {
                    return slots[i].SlotId;
                }
            }
            return string.Empty;
        }

        private static void Save(Window window, string path)
        {
            global::Avalonia.Media.Imaging.WriteableBitmap? frame = global::Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
            Assert.That(frame, Is.Not.Null, "the headless renderer gave no frame");
            frame!.Save(path);
            TestContext.Out.WriteLine("Saved " + path);
        }

        private static OnlineReleaseRow? FindRow(OnlineMediaPanel panel, string title)
        {
            IReadOnlyList<OnlineReleaseRow> rows = panel.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Title == title)
                {
                    return rows[i];
                }
            }
            return null;
        }

        private static int FacetCount(MediaReleaseFacet[] facets, string value)
        {
            for (int i = 0; i < facets.Length; i++)
            {
                if (facets[i].Value == value)
                {
                    return facets[i].Count;
                }
            }
            return 0;
        }

        private static bool HasCheckBoxStartingWith(Window window, string label)
        {
            List<CheckBox> boxes = new List<CheckBox>();
            Collect(window, boxes);
            for (int i = 0; i < boxes.Count; i++)
            {
                List<TextBlock> texts = new List<TextBlock>();
                Collect(boxes[i], texts);
                for (int j = 0; j < texts.Count; j++)
                {
                    if (texts[j].Text != null && texts[j].Text!.StartsWith(label, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static int IndexOfSite(MediaCatalogueService service, string siteId)
        {
            for (int i = 0; i < service.Registry.Providers.Count; i++)
            {
                if (service.Registry.Providers[i].SiteId == siteId)
                {
                    return i;
                }
            }
            Assert.Fail("No provider " + siteId);
            return -1;
        }

        private static MediaCatalogueItem FindItem(MediaCatalogueItem[] items, string title)
        {
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i].Title == title)
                {
                    return items[i];
                }
            }
            Assert.Fail("No release titled '" + title + "'.");
            return null!;
        }

        /// <summary>
        /// A World of Dragon that lives in memory: the Dragon root holds one publisher, the
        /// publisher holds a tape game and a cartridge game. Counts the listings it answers.
        /// </summary>
        private sealed class FakeSite : IMediaCatalogueTransport
        {
            private const string Root = "downloads/Software/Dragon";

            public int Listings;

            public readonly List<string> Forms = new List<string>();

            public string GetText(string url)
            {
                throw new InvalidOperationException("Unexpected GET " + url);
            }

            public string PostFormText(string url, string formBody, string accept)
            {
                Listings++;
                Forms.Add(formBody);
                if (formBody == RetroCore.Media.Catalogue.Providers.WorldOfDragonProvider.BuildListingForm(Root))
                {
                    return "{\"files\":{\"Pub\":{\"basename\":\"Pub\",\"is_dir\":true,\"mtime\":100,\"url_path\":\"" + Root + "/Pub\"}}}";
                }
                if (formBody == RetroCore.Media.Catalogue.Providers.WorldOfDragonProvider.BuildListingForm(Root + "/Pub"))
                {
                    return "{\"files\":{"
                        + "\"Tape Game\":{\"basename\":\"Tape Game\",\"is_dir\":true,\"mtime\":101,\"url_path\":\"" + Root + "/Pub/Tape Game\"},"
                        + "\"Cart Game\":{\"basename\":\"Cart Game\",\"is_dir\":true,\"mtime\":102,\"url_path\":\"" + Root + "/Pub/Cart Game\"}}}";
                }
                if (formBody == RetroCore.Media.Catalogue.Providers.WorldOfDragonProvider.BuildListingForm(Root + "/Pub/Tape Game"))
                {
                    BeforeTapeFiles?.Invoke();
                    return "{\"files\":{\"Tape Game.cas\":{\"basename\":\"Tape Game.cas\",\"is_dir\":false,\"filesize\":10,\"url_path\":\"" + Root + "/Pub/Tape Game/Tape Game.cas\"}}}";
                }
                if (formBody == RetroCore.Media.Catalogue.Providers.WorldOfDragonProvider.BuildListingForm(Root + "/Pub/Cart Game"))
                {
                    return "{\"files\":{\"Cart Game.rom\":{\"basename\":\"Cart Game.rom\",\"is_dir\":false,\"filesize\":8192,\"url_path\":\"" + Root + "/Pub/Cart Game/Cart Game.rom\"}}}";
                }
                throw new InvalidOperationException("Unexpected listing " + formBody);
            }

            /// <summary>
            /// The LaunchBox download this site answers, or null to refuse it like any other download.
            /// </summary>
            public byte[]? RatingsZip;

            public int RatingsFetches;

            /// <summary>Called on the fetching thread before the ratings are answered.</summary>
            public Action? BeforeRatings;

            /// <summary>Called on the asking thread before the files of "Tape Game" are answered.</summary>
            public Action? BeforeTapeFiles;

            public long GetToStream(string url, Stream destination, MediaCatalogueProgress? progress)
            {
                if (RatingsZip != null && url == "https://gamesdb.launchbox-app.com/Metadata.zip")
                {
                    System.Threading.Interlocked.Increment(ref RatingsFetches);
                    BeforeRatings?.Invoke();
                    destination.Write(RatingsZip, 0, RatingsZip.Length);
                    return RatingsZip.Length;
                }
                throw new InvalidOperationException("Unexpected download " + url);
            }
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
    }
}
