//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Abstractions.Paths;

using NUnit.Framework;

using RetroFrame.Storage;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// <see cref="RetroCoreHome"/> (where RetroCore keeps its files, house UI guide section 17, as
    /// settled on 2026-12-04: the pointer file names the data root) and the <c>storage</c> commands
    /// both hosts and MCP clients get. Every folder is a temporary one: RetroFrame's
    /// <see cref="AppFolders"/> is built over test roots and the "Documents" folder is a test folder,
    /// so the user's folders are never touched and no real pointer file is written.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class RetroCoreHomeTests
    {
        private string _temp = string.Empty;
        private string _homeRoot = string.Empty;
        private string _localRoot = string.Empty;
        private string _old = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _temp = Path.Combine(Path.GetTempPath(), "RetroCoreHomeTests-" + Guid.NewGuid().ToString("N"));
            _homeRoot = Path.Combine(_temp, "profile");
            _localRoot = Path.Combine(_temp, "local");
            _old = Path.Combine(_temp, "OneDrive", "Documents", "RetroCore");
            Directory.CreateDirectory(_temp);
        }

        [TearDown]
        public void TearDown()
        {
            RetroCoreHome.UseForThisProcess(null);
            if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
        }

        // ── The fixed folder (Ronny, 2026-12-04: %USERPROFILE%\RetroCore, holding the pointer) ──

        [Test]
        public void DefaultHome_IsRetroCore_InTheUsersProfile_AndHoldsThePointer()
        {
            // AppFolders.For reads the user's pointer file; it makes nothing on disk.
            AppFolders real = AppFolders.For(RetroCoreHome.AppName);
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            Assert.That(real.DefaultHome, Is.EqualTo(Path.Combine(profile, "RetroCore")),
                "the fixed folder is the RetroCore folder of the user profile, with no RetroCore Labs folder");
            Assert.That(real.Pointer, Is.EqualTo(Path.Combine(profile, "RetroCore", "data-root.json")));
        }

        // The folder taken over on the first start is the Documents folder Windows reports, never a
        // typed path (on Ronny's PC it is in OneDrive).
        [Test]
        public void DocumentsFolder_IsAskedFromWindows()
        {
            Assert.That(RetroCoreHome.DocumentsFolder, Is.EqualTo(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RetroCore")));
        }

        // ── --home: a data root given for one run (Docker) ──────

        /// <summary>
        /// A data root given with --home is used as it is (an existing RetroCore folder in place, as one
        /// mounted into a Docker container), for this run: RetroCorePaths answers with it, and no pointer
        /// file is written into it.
        /// </summary>
        [Test]
        public void GivenHome_IsTheDataRoot_AndWritesNoPointer()
        {
            string given = Path.Combine(_temp, "data");
            Directory.CreateDirectory(Path.Combine(given, "Machines", "Sun3", "Media", "HardDisks"));

            RetroCoreHome home = RetroCoreHome.OpenGivenForThisProcess(given);

            Assert.That(home.IsMissing, Is.False);
            Assert.That(RetroCoreHome.Current, Is.SameAs(home));
            Assert.That(home.Home, Is.EqualTo(given));
            Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(given));
            Assert.That(RetroCorePaths.GetMachineHome("Sun3"), Is.EqualTo(Path.Combine(given, "Machines", "Sun3")));
            Assert.That(File.Exists(Path.Combine(given, AppFolders.PointerName)), Is.False);
            Assert.That(home.Folders.IsGivenForRun, Is.True);
        }

        /// <summary>
        /// A given folder that is not there is missing, and nothing is made in its place.
        /// </summary>
        [Test]
        public void GivenHome_NotThere_IsMissing_AndNothingIsMade()
        {
            string given = Path.Combine(_temp, "not-mounted");
            RetroCoreHome home = RetroCoreHome.OpenGivenForThisProcess(given);
            Assert.That(home.IsMissing, Is.True);
            Assert.That(Directory.Exists(given), Is.False);
        }

        // ── RETROCORE_HOME: the environment variable names the data root (2026-12-26) ──────

        // The variable's value is handed in by the test (OpenFromVariableForThisProcess), so the
        // real variable of the machine is not set; only the one test of OpenForThisProcess itself
        // sets it, and puts it back.

        /// <summary>
        /// The folder the variable names is the data root for this run, exactly as with --home:
        /// RetroCorePaths answers with it, it is marked as given for this run and as coming from
        /// the variable, and no pointer file is written anywhere.
        /// </summary>
        [Test]
        public void HomeFromTheVariable_IsTheDataRoot_AndWritesNoPointer()
        {
            string given = Path.Combine(_temp, "from-variable");
            Directory.CreateDirectory(Path.Combine(given, "Machines", "Sun3"));

            RetroCoreHome? home = RetroCoreHome.OpenFromVariableForThisProcess(given);

            Assert.That(home, Is.Not.Null);
            Assert.That(home!.IsMissing, Is.False);
            Assert.That(RetroCoreHome.Current, Is.SameAs(home));
            Assert.That(home.Home, Is.EqualTo(given));
            Assert.That(home.IsFromVariable, Is.True);
            Assert.That(home.IsGivenForRun, Is.True);
            Assert.That(home.GivenBy, Does.Contain("RETROCORE_HOME"));
            Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(given));
            Assert.That(RetroCorePaths.GetMachineHome("Sun3"), Is.EqualTo(Path.Combine(given, "Machines", "Sun3")));
            Assert.That(File.Exists(Path.Combine(given, AppFolders.PointerName)), Is.False);
            Assert.That(Directory.Exists(Path.Combine(_homeRoot, "RetroCore")), Is.False, "the test's stand-in user folder was not touched");
        }

        /// <summary>
        /// A variable that is not set, empty or blank opens nothing: the program then goes on to
        /// the pointer file and the fixed folder.
        /// </summary>
        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void HomeFromTheVariable_NotSetOrEmpty_OpensNothing(string? value)
        {
            Assert.That(RetroCoreHome.OpenFromVariableForThisProcess(value), Is.Null);
            Assert.That(RetroCoreHome.Current, Is.Null);
            Assert.That(RetroCorePaths.HasGivenFolders, Is.False);
        }

        /// <summary>
        /// A folder the variable names that is not there is missing, nothing is made in its place,
        /// and the text says the variable named it.
        /// </summary>
        [Test]
        public void HomeFromTheVariable_NotThere_IsMissing_NothingIsMade_AndTheTextNamesTheVariable()
        {
            string given = Path.Combine(_temp, "not-there");

            RetroCoreHome? home = RetroCoreHome.OpenFromVariableForThisProcess(given);

            Assert.That(home, Is.Not.Null);
            Assert.That(home!.IsMissing, Is.True);
            Assert.That(Directory.Exists(given), Is.False);
            Assert.That(home.MissingMessage(), Does.Contain(given).And.Contain("RETROCORE_HOME").And.Contain("Nothing is made"));
            Assert.That(home.MissingMessage(), Does.Not.Contain("data-root.json"), "no pointer file is in play");
        }

        /// <summary>
        /// A value that is not a full path is refused with a text that names the variable.
        /// </summary>
        [Test]
        public void HomeFromTheVariable_NotAFullPath_IsRefused()
        {
            InvalidOperationException? ex = Assert.Throws<InvalidOperationException>(
                () => RetroCoreHome.OpenFromVariableForThisProcess("relative-folder"));

            Assert.That(ex!.Message, Does.Contain("RETROCORE_HOME"));
            Assert.That(RetroCoreHome.Current, Is.Null);
        }

        /// <summary>
        /// The storage text (the <c>storage</c> command, Settings > Storage) says the variable is
        /// in force: on the data folder's line and on the pointer file's line.
        /// </summary>
        [Test]
        public void StorageCommand_SaysTheVariableIsInForce()
        {
            string given = Path.Combine(_temp, "from-variable");
            Directory.CreateDirectory(given);
            RetroCoreHome home = RetroCoreHome.OpenFromVariableForThisProcess(given)!;
            Sink sink = new Sink();
            CliBootstrapResult boot = Boot(sink);

            boot.Dispatcher.InvokeText("storage", boot.Context);

            string all = string.Join("\n", sink.Lines);
            Assert.That(all, Does.Contain("Data folder: " + given + " (named by the environment variable RETROCORE_HOME, for this run only"));
            Assert.That(all, Does.Contain("Pointer file (names the data folder): not used in this run: the environment variable RETROCORE_HOME names the data folder"));
            Assert.That(home.DescribePointer(), Does.Contain("RETROCORE_HOME"));
        }

        /// <summary>
        /// A folder given with --home says so in the same places, and does not name the variable.
        /// </summary>
        [Test]
        public void StorageText_ForAHomeGivenOnTheCommandLine_SaysSo()
        {
            string given = Path.Combine(_temp, "data");
            Directory.CreateDirectory(given);

            RetroCoreHome home = RetroCoreHome.OpenGivenForThisProcess(given);

            Assert.That(home.IsFromVariable, Is.False);
            Assert.That(home.IsGivenForRun, Is.True);
            Assert.That(home.Describe(), Does.Contain("--home").And.Not.Contain("RETROCORE_HOME"));
            Assert.That(home.DescribePointer(), Does.Contain("not used in this run").And.Contain("--home"));
        }

        /// <summary>
        /// A data root named for this run only cannot be moved or changed from inside the program
        /// (that would write the user's pointer file): each way says so in words, and none throws.
        /// </summary>
        [Test]
        public void HomeFromTheVariable_CannotBeMovedOrChanged_AndSaysWhy()
        {
            string given = Path.Combine(_temp, "from-variable");
            Directory.CreateDirectory(given);
            RetroCoreHome home = RetroCoreHome.OpenFromVariableForThisProcess(given)!;
            Sink sink = new Sink();
            CliBootstrapResult boot = Boot(sink);
            string target = Path.Combine(_temp, "D", "RetroCore");

            Assert.That(home.MoveHome(target, out string message), Is.False);
            Assert.That(message, Does.Contain("RETROCORE_HOME").And.Contain("cannot be moved"));
            Assert.That(home.PickHome(Path.Combine(_temp, "other")), Does.Contain("RETROCORE_HOME").And.Contain("cannot be changed"));
            boot.Dispatcher.InvokeText("storage.home default", boot.Context);
            boot.Dispatcher.InvokeText("storage.move \"" + target + "\"", boot.Context);

            string errors = string.Join("\n", sink.Errors);
            Assert.That(errors, Does.Contain("storage.home").And.Contain("cannot be changed"));
            Assert.That(errors, Does.Contain("storage.move").And.Contain("cannot be moved"));
            Assert.That(home.Home, Is.EqualTo(given));
            Assert.That(Directory.Exists(target), Is.False);
            Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(given));
        }

        /// <summary>
        /// The programs' own entry (<see cref="RetroCoreHome.OpenForThisProcess"/>) reads the
        /// variable: with it set, the folder it names is opened and the user's folders are not.
        /// </summary>
        /// <remarks>
        /// Sets RETROCORE_HOME for this test process and puts it back; the fixture runs alone.
        /// </remarks>
        [Test]
        public void OpenForThisProcess_WithTheVariableSet_OpensTheFolderItNames()
        {
            string given = Path.Combine(_temp, "from-variable");
            Directory.CreateDirectory(given);
            string? saved = Environment.GetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable);
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, given);

                RetroCoreHome home = RetroCoreHome.OpenForThisProcess();

                Assert.That(home.Home, Is.EqualTo(given));
                Assert.That(home.IsFromVariable, Is.True);
                Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(given));
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, saved);
            }
        }

        // ── The rule in RetroCorePaths and RetroFrame's AppFolders agree ──────

        // Code that never opens a home (the tests of every package) finds the user's data folder
        // with RetroCorePaths.ResolveUserDataRoot, which has no RetroFrame in it and reads the
        // pointer file itself. These hold it against RetroFrame, which the programs use.

        /// <summary>
        /// On this machine: the fixed folder and the pointer file's path are the same ones
        /// RetroFrame's <c>AppFolders.For("RetroCore")</c> uses.
        /// </summary>
        [Test]
        public void RetroCorePaths_FixedFolderAndPointerFile_AreTheOnesRetroFrameUses()
        {
            // AppFolders.For reads the user's pointer file; it makes nothing on disk.
            AppFolders real = AppFolders.For(RetroCoreHome.AppName);

            Assert.That(RetroCorePaths.FixedFolderName, Is.EqualTo(RetroCoreHome.AppName));
            Assert.That(RetroCorePaths.PointerFileName, Is.EqualTo(AppFolders.PointerName));
            Assert.That(RetroCorePaths.GetFixedFolder(), Is.EqualTo(real.DefaultHome));
            Assert.That(Path.Combine(RetroCorePaths.GetFixedFolder(), RetroCorePaths.PointerFileName), Is.EqualTo(real.Pointer));
        }

        /// <summary>
        /// On this machine, with the variable not set: the data root the rule gives is the one
        /// RetroFrame gives for the real user.
        /// </summary>
        /// <remarks>
        /// Clears RETROCORE_HOME for this test process while it asks, and puts it back.
        /// </remarks>
        [Test]
        public void RetroCorePaths_UserDataRoot_IsTheOneRetroFrameGives_OnThisMachine()
        {
            AppFolders real = AppFolders.For(RetroCoreHome.AppName);
            string? saved = Environment.GetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable);
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, null);

                Assert.That(RetroCorePaths.ResolveUserDataRoot(), Is.EqualTo(real.Home));
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, saved);
            }
        }

        /// <summary>
        /// Over the same temporary user folder: with no pointer file both give the fixed folder,
        /// and after RetroFrame itself wrote the pointer file (the data root was moved) both give
        /// the folder it names. So the file RetroFrame writes is the file the rule reads.
        /// </summary>
        [Test]
        public void RetroCorePaths_UserDataRoot_FollowsThePointerFileRetroFrameWrites()
        {
            AppFolders folders = new AppFolders("RetroCore", _homeRoot, _localRoot, null, _ => long.MaxValue);
            Assert.That(RetroCorePaths.ResolveUserDataRoot(_homeRoot, null), Is.EqualTo(folders.Home), "no pointer file: the fixed folder");
            Assert.That(folders.Home, Is.EqualTo(Path.Combine(_homeRoot, "RetroCore")));

            string moved = Path.Combine(_temp, "D", "RetroCore");
            Directory.CreateDirectory(moved);
            Assert.That(folders.UseHome(moved), Is.Null);

            Assert.That(File.Exists(folders.Pointer), Is.True, "RetroFrame wrote the pointer file");
            Assert.That(RetroCorePaths.ResolveUserDataRoot(_homeRoot, null), Is.EqualTo(moved));
            Assert.That(RetroCorePaths.ResolveUserDataRoot(_homeRoot, null), Is.EqualTo(folders.Home));
            Assert.That(RetroCorePaths.ResolveUserDataRoot(_homeRoot, Path.Combine(_temp, "from-variable")),
                Is.EqualTo(Path.Combine(_temp, "from-variable")), "the variable still wins");
        }

        // ── First start: the existing Documents\RetroCore is taken over ──────

        [Test]
        public void FirstStart_WithOldFolder_TakesItOver_WritesOnlyTheMarkerAndThePointer()
        {
            Directory.CreateDirectory(Path.Combine(_old, "Machines", "PCAT"));
            Directory.CreateDirectory(Path.Combine(_old, "Cache"));
            Directory.CreateDirectory(Path.Combine(_old, "Downloads"));
            Directory.CreateDirectory(Path.Combine(_old, "Screenshots"));
            File.WriteAllText(Path.Combine(_old, "config.json"), "{\"lastMachine\": \"pcat\"}");
            File.WriteAllText(Path.Combine(_old, "Machines", "PCAT", "c.img"), "disk");

            RetroCoreHome home = NewHome();
            Assert.That(home.Open(), Is.True);

            Assert.That(home.Home, Is.EqualTo(_old), "the data root is where the files are today");
            Assert.That(home.State, Is.EqualTo(HomeState.Moved));
            string pointer = Path.Combine(_homeRoot, "RetroCore", "data-root.json");
            Assert.That(home.PointerPath, Is.EqualTo(pointer));
            Assert.That(ReadDataRoot(pointer), Is.EqualTo(_old), "the pointer names the old folder");
            Assert.That(File.Exists(Path.Combine(_old, AppFolders.MarkerName)), Is.True, "the old folder got the marker");
            Assert.That(File.ReadAllText(Path.Combine(_old, "config.json")), Is.EqualTo("{\"lastMachine\": \"pcat\"}"), "config.json is untouched");
            Assert.That(File.ReadAllText(Path.Combine(_old, "Machines", "PCAT", "c.img")), Is.EqualTo("disk"), "the files stay where they are");
            Assert.That(Directory.GetDirectories(Path.Combine(_old, "Machines")), Has.Length.EqualTo(1), "no machine folder was made");
            Assert.That(Directory.Exists(Path.Combine(_old, "Settings")), Is.False, "no Settings folder: config.json stays at the top");
            Assert.That(Directory.GetFileSystemEntries(Path.Combine(_homeRoot, "RetroCore")), Is.EqualTo(new[] { pointer }),
                "the fixed folder holds only the pointer");
            Assert.That(home.StartNote, Does.Contain("nothing was copied"));
        }

        [Test]
        public void SecondStart_ReadsThePointer_AndDoesNotWriteTheMarkerAgain()
        {
            Directory.CreateDirectory(_old);
            NewHome().Open();
            DateTime written = File.GetLastWriteTimeUtc(Path.Combine(_old, AppFolders.MarkerName));

            RetroCoreHome again = NewHome();
            Assert.That(again.Open(), Is.True);

            Assert.That(again.Home, Is.EqualTo(_old));
            Assert.That(again.StartNote, Is.Null, "the first-start rule ran only once");
            Assert.That(File.GetLastWriteTimeUtc(Path.Combine(_old, AppFolders.MarkerName)), Is.EqualTo(written));
        }

        [Test]
        public void FirstStart_WithoutOldFolder_UsesTheFixedFolder_AndWritesNoPointer()
        {
            RetroCoreHome home = NewHome();
            Assert.That(home.Open(), Is.True);

            Assert.That(home.Home, Is.EqualTo(Path.Combine(_homeRoot, "RetroCore")));
            Assert.That(home.State, Is.EqualTo(HomeState.Default));
            Assert.That(File.Exists(home.PointerPath), Is.False);
            Assert.That(Directory.Exists(Path.Combine(home.Home, "Themes")), Is.True);
            Assert.That(Directory.Exists(Path.Combine(home.Home, "Exports")), Is.True);
            Assert.That(Directory.Exists(Path.Combine(home.Home, "Machines")), Is.False, "machine folders are the machine classes' to make");
            Assert.That(Directory.Exists(Path.Combine(_localRoot, "RetroCore", "Logs")), Is.True);
        }

        // A fixed folder that was already used as the data root (it has the marker) is a choice the
        // user made: the old folder is not taken over again.
        [Test]
        public void Start_WhenTheFixedFolderIsTheDataRootAlready_LeavesTheOldFolderAlone()
        {
            Directory.CreateDirectory(_old);
            string fixedFolder = Path.Combine(_homeRoot, "RetroCore");
            Directory.CreateDirectory(fixedFolder);
            File.WriteAllText(Path.Combine(fixedFolder, AppFolders.MarkerName), "{\"app\": \"RetroCore\"}");

            RetroCoreHome home = NewHome();
            home.Open();

            Assert.That(home.Home, Is.EqualTo(fixedFolder));
            Assert.That(File.Exists(Path.Combine(_old, AppFolders.MarkerName)), Is.False);
            Assert.That(File.Exists(home.PointerPath), Is.False);
        }

        // ── A home given by a test is used as it is ─────────────────────────

        // The programs call OpenForThisProcess at start. When a test already gave its own home, that
        // one is returned and the user's real folders are never read or written (no pointer file).
        [Test]
        public void OpenForThisProcess_ReturnsTheHomeATestGave()
        {
            RetroCoreHome home = NewHome();
            home.Open();
            RetroCoreHome.UseForThisProcess(home);

            Assert.That(RetroCoreHome.OpenForThisProcess(), Is.SameAs(home));
            Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(home.Home));
        }

        // ── Missing data root ───────────────────────────────────────────────

        [Test]
        public void MissingHome_IsReported_AndNothingIsMadeInItsPlace()
        {
            string gone = Path.Combine(_temp, "unplugged", "RetroCore");
            WritePointer(gone);

            RetroCoreHome home = NewHome();
            Assert.That(home.Open(), Is.False);

            Assert.That(home.IsMissing, Is.True);
            Assert.That(Directory.Exists(gone), Is.False, "no empty data root was made");
            Assert.That(home.MissingMessage(), Does.Contain(gone).And.Contain("Try again").And.Contain(home.PointerPath));
        }

        // While the data root is missing the logs still have a place: the hidden folder.
        [Test]
        public void MissingHome_StillGivesTheHiddenFolderForTheLogs()
        {
            WritePointer(Path.Combine(_temp, "unplugged", "RetroCore"));
            RetroCoreHome home = NewHome();
            home.Open();
            RetroCoreHome.UseForThisProcess(home);

            Assert.That(RetroCorePaths.GetLogsRoot(), Is.EqualTo(Path.Combine(_localRoot, "RetroCore", "Logs")));
            Assert.That(RetroCorePaths.HasGivenFolders, Is.False, "the missing data root is not given");
        }

        [Test]
        public void MissingHome_TryAgain_WorksWhenTheFolderIsBack()
        {
            string gone = Path.Combine(_temp, "unplugged", "RetroCore");
            WritePointer(gone);
            RetroCoreHome home = NewHome();
            home.Open();
            Assert.That(home.TryAgain(), Is.Not.Null, "still not there");

            Directory.CreateDirectory(gone);
            File.WriteAllText(Path.Combine(gone, AppFolders.MarkerName), "{\"app\": \"RetroCore\"}");

            Assert.That(home.TryAgain(), Is.Null);
            Assert.That(home.IsMissing, Is.False);
            Assert.That(Directory.Exists(Path.Combine(gone, "Themes")), Is.True);
        }

        [Test]
        public void MissingHome_PickHome_RefusesAFolderOfAnotherApp_AndTakesARetroCoreOne()
        {
            WritePointer(Path.Combine(_temp, "unplugged", "RetroCore"));
            RetroCoreHome home = NewHome();
            home.Open();

            string other = Path.Combine(_temp, "other");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "file.txt"), "x");
            Assert.That(home.PickHome(other), Does.Contain("not a RetroCore folder"));

            string moved = Path.Combine(_temp, "E", "RetroCore");
            Directory.CreateDirectory(moved);
            File.WriteAllText(Path.Combine(moved, AppFolders.MarkerName), "{\"app\": \"RetroCore\"}");
            Assert.That(home.PickHome(moved), Is.Null);
            Assert.That(home.Home, Is.EqualTo(moved));
            Assert.That(ReadDataRoot(home.PointerPath), Is.EqualTo(moved), "the pointer names the picked folder");
        }

        [Test]
        public void MissingHome_UseDefault_GoesBackToTheFixedFolder_AndRemovesThePointer()
        {
            WritePointer(Path.Combine(_temp, "unplugged", "RetroCore"));
            RetroCoreHome home = NewHome();
            home.Open();

            home.UseDefaultHome();

            Assert.That(home.Home, Is.EqualTo(Path.Combine(_homeRoot, "RetroCore")));
            Assert.That(File.Exists(home.PointerPath), Is.False);
        }

        // ── Moving the data root ────────────────────────────────────────────

        [Test]
        public void MoveHome_CopiesEverything_KeepsTheOld_ChangesThePointer_AndTellsThePaths()
        {
            RetroCoreHome home = NewHome();
            home.Open();
            RetroCoreHome.UseForThisProcess(home);
            Directory.CreateDirectory(home.Folders.Machine("PCAT"));
            File.WriteAllText(Path.Combine(home.Folders.Machine("PCAT"), "c.img"), "disk");
            File.WriteAllText(Path.Combine(home.Home, "config.json"), "{}");
            string old = home.Home;
            string target = Path.Combine(_temp, "D", "RetroCore");

            Assert.That(home.MoveHome(target, out string message), Is.True, message);

            Assert.That(File.ReadAllText(Path.Combine(target, "Machines", "PCAT", "c.img")), Is.EqualTo("disk"));
            Assert.That(File.Exists(Path.Combine(target, "config.json")), Is.True, "the data root moves as a whole");
            Assert.That(File.Exists(Path.Combine(old, "Machines", "PCAT", "c.img")), Is.True, "the old data root is kept");
            Assert.That(ReadDataRoot(home.PointerPath), Is.EqualTo(target));
            Assert.That(RetroCorePaths.GetMachineHome("PCAT"), Is.EqualTo(Path.Combine(target, "Machines", "PCAT")));
            Assert.That(RetroCorePaths.GetSettingsFileToRead("config.json"), Is.EqualTo(Path.Combine(target, "config.json")));
            Assert.That(message, Does.Contain("is kept"));
        }

        [Test]
        public void MoveHome_WhenItDoesNotFit_CopiesNothing()
        {
            RetroCoreHome home = new RetroCoreHome(new AppFolders("RetroCore", _homeRoot, _localRoot, null, _ => 0), null);
            home.Open();
            File.WriteAllText(Path.Combine(home.Home, "config.json"), "{\"a\": 1}");
            string target = Path.Combine(_temp, "D", "RetroCore");

            Assert.That(home.MoveHome(target, out string message), Is.False);

            Assert.That(message, Does.Contain("is free there"));
            Assert.That(Directory.Exists(target), Is.False);
            Assert.That(home.Home, Is.EqualTo(Path.Combine(_homeRoot, "RetroCore")));
        }

        [Test]
        public void MoveHome_RefusesAFolderThatIsNotAFullPath()
        {
            RetroCoreHome home = NewHome();
            home.Open();

            Assert.That(home.MoveHome("relative", out string message), Is.False);
            Assert.That(message, Does.Contain("full path"));
        }

        // ── Machine export and import follow the data root ──────────────────

        [Test]
        public void MachineArchive_ForThisProcess_UsesTheDataRootsMachinesAndExports()
        {
            Directory.CreateDirectory(_old);
            RetroCoreHome home = NewHome();
            home.Open();
            RetroCoreHome.UseForThisProcess(home);

            MachineArchive archive = MachineArchive.ForThisProcess();

            Assert.That(archive.MachinesFolder, Is.EqualTo(Path.Combine(_old, "Machines")));
            Assert.That(archive.ExportsFolder, Is.EqualTo(Path.Combine(_old, "Exports")));
        }

        // ── The storage commands ────────────────────────────────────────────

        [Test]
        public void StorageCommands_AreRegistered()
        {
            CliBootstrapResult boot = Boot(new Sink());
            Assert.That(boot.Registry.FindCommand(StorageCommandModule.ShowCommand), Is.Not.Null);
            Assert.That(boot.Registry.FindCommand(StorageCommandModule.MoveCommand), Is.Not.Null);
            Assert.That(boot.Registry.FindCommand(StorageCommandModule.HomeCommand), Is.Not.Null);
        }

        [Test]
        public void StorageCommand_ListsTheDataRoot_TheFolders_AndThePointer()
        {
            Directory.CreateDirectory(_old);
            RetroCoreHome home = NewHome();
            home.Open();
            RetroCoreHome.UseForThisProcess(home);
            Sink sink = new Sink();
            CliBootstrapResult boot = Boot(sink);

            boot.Dispatcher.InvokeText("storage", boot.Context);

            string all = string.Join("\n", sink.Lines);
            Assert.That(all, Does.Contain("Data folder: " + _old));
            Assert.That(all, Does.Contain("Machines: " + Path.Combine(_old, "Machines")));
            Assert.That(all, Does.Contain("Themes: " + Path.Combine(_old, "Themes")));
            Assert.That(all, Does.Contain("Logs (hidden): " + Path.Combine(_localRoot, "RetroCore", "Logs")));
            Assert.That(all, Does.Contain("Pointer file (names the data folder): " + Path.Combine(_homeRoot, "RetroCore", "data-root.json")));
        }

        [Test]
        public void StorageMoveCommand_MovesTheDataRoot()
        {
            RetroCoreHome home = NewHome();
            home.Open();
            RetroCoreHome.UseForThisProcess(home);
            Sink sink = new Sink();
            CliBootstrapResult boot = Boot(sink);
            string target = Path.Combine(_temp, "D", "RetroCore");

            boot.Dispatcher.InvokeText("storage.move \"" + target + "\"", boot.Context);

            Assert.That(home.Home, Is.EqualTo(target), string.Join("\n", sink.Lines) + string.Join("\n", sink.Errors));
            Assert.That(sink.Errors, Is.Empty);
        }

        [Test]
        public void StorageHomeCommand_Default_EndsAMissingHome()
        {
            WritePointer(Path.Combine(_temp, "unplugged", "RetroCore"));
            RetroCoreHome home = NewHome();
            home.Open();
            RetroCoreHome.UseForThisProcess(home);
            Sink sink = new Sink();
            CliBootstrapResult boot = Boot(sink);

            boot.Dispatcher.InvokeText("storage.home default", boot.Context);

            Assert.That(home.IsMissing, Is.False);
            Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(Path.Combine(_homeRoot, "RetroCore")));
        }

        [Test]
        public void StorageMoveCommand_WithoutAHome_SaysItCannot()
        {
            Sink sink = new Sink();
            CliBootstrapResult boot = Boot(sink);

            boot.Dispatcher.InvokeText("storage.move \"" + Path.Combine(_temp, "D") + "\"", boot.Context);

            Assert.That(string.Join("\n", sink.Errors), Does.Contain("cannot be moved"));
        }

        private RetroCoreHome NewHome()
        {
            return new RetroCoreHome(new AppFolders("RetroCore", _homeRoot, _localRoot, null, _ => long.MaxValue), _old);
        }

        // The pointer file in the test's fixed folder, as RetroFrame writes it: {"dataRoot": "..."}.
        private void WritePointer(string dataRoot)
        {
            string fixedFolder = Path.Combine(_homeRoot, "RetroCore");
            Directory.CreateDirectory(fixedFolder);
            File.WriteAllText(Path.Combine(fixedFolder, AppFolders.PointerName),
                "{\"dataRoot\": " + System.Text.Json.JsonSerializer.Serialize(dataRoot) + "}");
        }

        private static string? ReadDataRoot(string pointer)
        {
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(pointer));
            return doc.RootElement.GetProperty("dataRoot").GetString();
        }

        private static CliBootstrapResult Boot(Sink sink)
        {
            return CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = new HostCommandRunnerTests.TestPrompter(),
                Session = new MachineSession(factory: _ => new object()),
            });
        }

        /// <summary>Collects what the commands write.</summary>
        private sealed class Sink : ICommandOutputSink
        {
            public List<string> Lines { get; } = new List<string>();

            public List<string> Errors { get; } = new List<string>();

            public void WriteText(string text)
            {
                Lines.Add(text);
            }

            public void WriteLine(string line)
            {
                Lines.Add(line);
            }

            public void WriteError(string message)
            {
                Errors.Add(message);
            }

            public void WriteTable(ITableModel table)
            {
            }

            public void WriteTree(ITreeModel tree)
            {
            }

            public void WriteProgress(IProgressModel progress)
            {
            }
        }
    }
}
