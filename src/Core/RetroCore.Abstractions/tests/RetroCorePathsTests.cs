//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Behaviour tests for <see cref="RetroCorePaths"/>. Each test gives its own temporary folders
    /// with <see cref="RetroCorePaths.UseFoldersUntilDisposed"/> (the <c>RETROCORE_ROOT</c>
    /// environment variable went away on 2026-12-04), so the suite passes on all CI runners and
    /// never touches the user's folders.
    /// </summary>
    [TestFixture]
    public class RetroCorePathsTests
    {
        private RetroCorePaths.FoldersScope? _folders;
        private string _tempRoot = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCorePathsTests-" + Guid.NewGuid().ToString("N"));
            _folders = RetroCorePaths.UseFoldersUntilDisposed(_tempRoot, _tempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            _folders?.Dispose();
            if (Directory.Exists(_tempRoot))
            {
                try { Directory.Delete(_tempRoot, recursive: true); } catch { /* best effort */ }
            }
        }

        // ── Root resolution ─────────────────────────────────────────────────

        [Test]
        public void GetRoot_IsTheFolderATestGave()
        {
            string root = RetroCorePaths.GetRoot();
            Assert.That(root, Is.EqualTo(Path.GetFullPath(_tempRoot)));
            Assert.That(RetroCorePaths.HasGivenFolders, Is.True);
        }

        // Without folders from a host or a test, the data root is the user's own data folder by
        // the one rule the programs follow too (RETROCORE_HOME, else the pointer file, else the
        // fixed folder; RetroCorePathsUserDataRootTests tries each step). Until 2026-12-26 it was
        // the platform folder of the test below, which never read the pointer file.
        [Test]
        public void GetRoot_FollowsTheUserDataRule_WhenNoFoldersWereGiven()
        {
            RetroCorePaths.UseFolders(null, null);
            Assert.That(RetroCorePaths.HasGivenFolders, Is.False);

            Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(RetroCorePaths.ResolveUserDataRoot()));
        }

        // The platform folder where everything lived before 2026-12-04 keeps its place and its
        // meaning (the hosts take it over on their first start), whatever folders were given.
        [Test]
        public void GetPlatformRoot_IsTheOldPerSystemPlace()
        {
            string root = RetroCorePaths.GetPlatformRoot();

            if (OperatingSystem.IsWindows())
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                Assert.That(root, Is.EqualTo(Path.Combine(docs, "RetroCore")));
            }
            else if (OperatingSystem.IsMacOS())
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                Assert.That(root, Is.EqualTo(Path.Combine(home, "Library", "Application Support", "RetroCore")));
            }
            else
            {
                // Linux — accept either XDG_DATA_HOME path or ~/.local/share fallback.
                Assert.That(root, Does.EndWith(Path.Combine("retrocore")));
                Assert.That(root, Does.Contain("share"));
            }
        }

        // ── Data root and hidden folder (2026-12-04, house UI guide section 17) ──

        // Everything RetroCore keeps is in the data root in its own layout (config.json at the top,
        // Themes, Exports, Cache); only the logs and crash.log are in the hidden folder.
        [Test]
        public void UseFolders_GivesDataRootSettingsThemesExportsCacheAndHiddenFolders()
        {
            string home = Path.Combine(_tempRoot, "home");
            string data = Path.Combine(_tempRoot, "data");
            try
            {
                RetroCorePaths.UseFolders(home, data);

                Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(home));
                Assert.That(RetroCorePaths.GetSettingsRoot(), Is.EqualTo(home));
                Assert.That(RetroCorePaths.GetSettingsFileToRead("config.json"), Is.EqualTo(Path.Combine(home, "config.json")));
                Assert.That(RetroCorePaths.GetThemesRoot(), Is.EqualTo(Path.Combine(home, "Themes")));
                Assert.That(RetroCorePaths.GetExportsRoot(), Is.EqualTo(Path.Combine(home, "Exports")));
                Assert.That(RetroCorePaths.GetMachineHome("PCAT"), Is.EqualTo(Path.Combine(home, "Machines", "PCAT")));
                Assert.That(RetroCorePaths.GetDataRoot(), Is.EqualTo(data));
                Assert.That(RetroCorePaths.GetLogsRoot(), Is.EqualTo(Path.Combine(data, "Logs")));
                Assert.That(RetroCorePaths.GetCacheRoot(), Is.EqualTo(Path.Combine(home, "Cache")));
            }
            finally
            {
                RetroCorePaths.UseFolders(null, null);
            }
        }

        // The environment variable that chose the folders before 2026-12-04 is not read any more:
        // the pointer file names the data root, and a test gives its folders in code.
        [Test]
        public void TheOldEnvironmentVariable_ChoosesNothing()
        {
            string? saved = Environment.GetEnvironmentVariable("RETROCORE_ROOT");
            try
            {
                Environment.SetEnvironmentVariable("RETROCORE_ROOT", Path.Combine(_tempRoot, "elsewhere"));
                Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(Path.GetFullPath(_tempRoot)));
                Assert.That(RetroCorePaths.GetDataRoot(), Is.EqualTo(Path.GetFullPath(_tempRoot)));
            }
            finally
            {
                Environment.SetEnvironmentVariable("RETROCORE_ROOT", saved);
            }
        }

        [Test]
        public void UseFoldersUntilDisposed_PutsTheEarlierFoldersBack()
        {
            string inner = Path.Combine(_tempRoot, "inner");
            using (RetroCorePaths.UseFoldersUntilDisposed(inner, Path.Combine(inner, "hidden")))
            {
                Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(inner));
                Assert.That(RetroCorePaths.GetDataRoot(), Is.EqualTo(Path.Combine(inner, "hidden")));
            }
            Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(Path.GetFullPath(_tempRoot)));
            Assert.That(RetroCorePaths.GetDataRoot(), Is.EqualTo(Path.GetFullPath(_tempRoot)));
        }

        [Test]
        public void UseFolders_RefusesAFolderThatIsNotAFullPath()
        {
            Assert.Throws<ArgumentException>(() => RetroCorePaths.UseFolders("relative", null));
        }

        // ── Folder layout under the root ────────────────────────────────────

        [Test]
        public void GetMachinesRoot_AppendsMachinesSubfolder()
        {
            Assert.That(
                RetroCorePaths.GetMachinesRoot(),
                Is.EqualTo(Path.Combine(Path.GetFullPath(_tempRoot), "Machines")));
        }

        [Test]
        public void GetMachineHome_ComposesFolderName()
        {
            Assert.That(
                RetroCorePaths.GetMachineHome("CpmZ80"),
                Is.EqualTo(Path.Combine(Path.GetFullPath(_tempRoot), "Machines", "CpmZ80")));
        }

        [Test]
        public void GetMachineMediaRoot_AppendsMediaSubfolder()
        {
            Assert.That(
                RetroCorePaths.GetMachineMediaRoot("CpmZ80"),
                Is.EqualTo(Path.Combine(Path.GetFullPath(_tempRoot), "Machines", "CpmZ80", "Media")));
        }

        [Test]
        public void GetMediaPath_UsesEnumName_AndAppendsSubPath()
        {
            string disks = RetroCorePaths.GetMediaPath("CpmZ80", MachineMediaType.Disks);
            Assert.That(disks, Is.EqualTo(Path.Combine(
                Path.GetFullPath(_tempRoot), "Machines", "CpmZ80", "Media", "Disks")));

            string drive8 = RetroCorePaths.GetMediaPath("Commodore64", MachineMediaType.Drives, "Drive8");
            Assert.That(drive8, Is.EqualTo(Path.Combine(
                Path.GetFullPath(_tempRoot), "Machines", "Commodore64", "Media", "Drives", "Drive8")));
        }

        [Test]
        public void GetMachineHome_RejectsEmptyName()
        {
            Assert.Throws<ArgumentException>(() => RetroCorePaths.GetMachineHome(""));
        }

        // ── Canonical ROM directory (<MachineHome>/ROMs) ────────────────────

        [Test]
        public void GetMachineRomsRoot_IsMachineHomeSlashRoms()
        {
            string root = Path.GetFullPath(_tempRoot);
            Assert.That(
                RetroCorePaths.GetMachineRomsRoot("AppleII"),
                Is.EqualTo(Path.Combine(root, "Machines", "AppleII", "ROMs")));
            // The canonical subfolder constant is exactly "ROMs".
            Assert.That(RetroCorePaths.RomsSubfolder, Is.EqualTo("ROMs"));
        }

        [Test]
        public void GetMachineRomsRoot_ByType_UsesAttribute()
        {
            Assert.That(
                RetroCorePaths.GetMachineRomsRoot(typeof(DecoratedMachine)),
                Is.EqualTo(Path.Combine(Path.GetFullPath(_tempRoot), "Machines", "TestMachine", "ROMs")));
        }

        [Test]
        public void GetMediaPath_Firmware_ResolvesToRomsFolder_NotMediaTree()
        {
            // Firmware is the one media kind that lives at <MachineHome>/ROMs —
            // a sibling of Media/, NOT Media/Firmware. This keeps the host UI /
            // %FIRMWARE% scripts aligned with the firmware loaders + RomManager.
            string firmware = RetroCorePaths.GetMediaPath("AppleII", MachineMediaType.Firmware);
            Assert.That(firmware, Is.EqualTo(RetroCorePaths.GetMachineRomsRoot("AppleII")));
            Assert.That(firmware, Does.Not.Contain(Path.Combine("Media", "Firmware")));
        }

        [Test]
        public void BuildVariables_IncludesMachineRoms_AndFirmwarePointsAtRoms()
        {
            IReadOnlyDictionary<string, string> v = RetroCorePaths.BuildVariables("AppleII");
            string roms = RetroCorePaths.GetMachineRomsRoot("AppleII");
            Assert.That(v.ContainsKey("MACHINE_ROMS"), Is.True);
            Assert.That(v["MACHINE_ROMS"], Is.EqualTo(roms));
            // The per-media-type FIRMWARE variable now resolves to the canonical ROMs dir.
            Assert.That(v["FIRMWARE"], Is.EqualTo(roms));
        }

        // ── [Machine] attribute resolution ──────────────────────────────────

        [Test]
        public void GetMachineFolderName_ReadsAttribute()
        {
            Assert.That(
                RetroCorePaths.GetMachineFolderName(typeof(DecoratedMachine)),
                Is.EqualTo("TestMachine"));
        }

        [Test]
        public void GetMachineFolderName_StripsMachineSuffix_WhenAttributeMissing()
        {
            Assert.That(
                RetroCorePaths.GetMachineFolderName(typeof(FallbackMachine)),
                Is.EqualTo("Fallback"));
        }

        [Test]
        public void GetMachineHome_ByType_UsesAttribute()
        {
            Assert.That(
                RetroCorePaths.GetMachineHome(typeof(DecoratedMachine)),
                Is.EqualTo(Path.Combine(Path.GetFullPath(_tempRoot), "Machines", "TestMachine")));
        }

        // ── BuildVariables ──────────────────────────────────────────────────

        [Test]
        public void BuildVariables_IncludesAllExpectedKeys()
        {
            IReadOnlyDictionary<string, string> v = RetroCorePaths.BuildVariables("CpmZ80");

            Assert.That(v.ContainsKey("RETROCORE_ROOT"), Is.True);
            Assert.That(v.ContainsKey("MACHINEFOLDER"), Is.True);
            Assert.That(v.ContainsKey("MACHINEHOME"), Is.True);
            Assert.That(v.ContainsKey("MACHINE_MEDIA"), Is.True);
            Assert.That(v.ContainsKey("DISKS"), Is.True);
            Assert.That(v.ContainsKey("HARDDISKS"), Is.True);
            Assert.That(v.ContainsKey("TAPES"), Is.True);
            Assert.That(v.ContainsKey("MEDIA_DISKS"), Is.True);
            Assert.That(v.ContainsKey("MEDIA_HARDDISKS"), Is.True);
        }

        [Test]
        public void BuildVariables_ResolvesValuesCorrectly()
        {
            IReadOnlyDictionary<string, string> v = RetroCorePaths.BuildVariables("CpmZ80");

            string root = Path.GetFullPath(_tempRoot);
            Assert.That(v["MACHINEFOLDER"], Is.EqualTo("CpmZ80"));
            Assert.That(v["MACHINEHOME"], Is.EqualTo(Path.Combine(root, "Machines", "CpmZ80")));
            Assert.That(v["MACHINE_MEDIA"], Is.EqualTo(Path.Combine(root, "Machines", "CpmZ80", "Media")));
            Assert.That(v["DISKS"], Is.EqualTo(Path.Combine(root, "Machines", "CpmZ80", "Media", "Disks")));
            Assert.That(v["MEDIA_DISKS"], Is.EqualTo(v["DISKS"]));
        }

        [Test]
        public void BuildVariables_LookupIsCaseInsensitive()
        {
            IReadOnlyDictionary<string, string> v = RetroCorePaths.BuildVariables("CpmZ80");
            Assert.That(v.ContainsKey("disks"), Is.True);
            Assert.That(v.ContainsKey("Disks"), Is.True);
            Assert.That(v.ContainsKey("MachineHome"), Is.True);
        }

        // ── Expand ──────────────────────────────────────────────────────────

        [Test]
        public void Expand_ReplacesKnownVariable()
        {
            string result = RetroCorePaths.Expand("MOUNT scsi0 0 %DISKS%/HD0.img", "Sun3");
            string expected = "MOUNT scsi0 0 " +
                              Path.Combine(Path.GetFullPath(_tempRoot), "Machines", "Sun3", "Media", "Disks") +
                              "/HD0.img";
            Assert.That(result, Is.EqualTo(expected));
        }

        [Test]
        public void Expand_ReplacesMultipleVariablesOnOneLine()
        {
            string result = RetroCorePaths.Expand("copy %DISKS%/a.img %TAPES%/b.tap", "Sun3");
            string root = Path.GetFullPath(_tempRoot);
            string disks = Path.Combine(root, "Machines", "Sun3", "Media", "Disks");
            string tapes = Path.Combine(root, "Machines", "Sun3", "Media", "Tapes");
            Assert.That(result, Is.EqualTo($"copy {disks}/a.img {tapes}/b.tap"));
        }

        [Test]
        public void Expand_LookupIsCaseInsensitive()
        {
            string upper = RetroCorePaths.Expand("%DISKS%", "Sun3");
            string lower = RetroCorePaths.Expand("%disks%", "Sun3");
            string mixed = RetroCorePaths.Expand("%DiSkS%", "Sun3");
            Assert.That(lower, Is.EqualTo(upper));
            Assert.That(mixed, Is.EqualTo(upper));
        }

        [Test]
        public void Expand_LeavesUnknownVariablesIntact()
        {
            string result = RetroCorePaths.Expand("path %WHATEVER% next %DISKS% end", "Sun3");
            string disks = Path.Combine(Path.GetFullPath(_tempRoot), "Machines", "Sun3", "Media", "Disks");
            Assert.That(result, Is.EqualTo($"path %WHATEVER% next {disks} end"));
        }

        [Test]
        public void Expand_PassesThroughTemplatesWithoutPercent()
        {
            const string plain = "/no/variables/here.txt";
            Assert.That(RetroCorePaths.Expand(plain, "Sun3"), Is.SameAs(plain));
        }

        [Test]
        public void Expand_HandlesUnclosedPercent()
        {
            // A trailing single % must not crash and must not consume nearby chars.
            const string template = "abc %def";
            Assert.That(RetroCorePaths.Expand(template, "Sun3"), Is.EqualTo("abc %def"));
        }

        [Test]
        public void Expand_HandlesEmptyPlaceholder()
        {
            // "%%" is a literal — leave as-is (matches the legacy engine, which
            // also doesn't collapse double-%).
            string result = RetroCorePaths.Expand("a%%b%DISKS%c", "Sun3");
            string disks = Path.Combine(Path.GetFullPath(_tempRoot), "Machines", "Sun3", "Media", "Disks");
            Assert.That(result, Is.EqualTo($"a%%b{disks}c"));
        }

        [Test]
        public void Expand_AcceptsMachineType()
        {
            string result = RetroCorePaths.Expand("%MACHINEFOLDER%/boot.ini", typeof(DecoratedMachine));
            Assert.That(result, Is.EqualTo("TestMachine/boot.ini"));
        }

        // ── Nested fixtures ─────────────────────────────────────────────────

        [Machine(FolderName = "TestMachine")]
        private sealed class DecoratedMachine { }

        private sealed class FallbackMachine { }
    }
}
