//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The ONE rule for where the user's data folder is (<see cref="RetroCorePaths.ResolveUserDataRoot()"/>,
    /// Ronny's decision of 2026-12-26), which <see cref="RetroCorePaths.GetRoot"/> follows when no
    /// host or test gave folders: the environment variable <c>RETROCORE_HOME</c>, else the folder
    /// the pointer file <c>data-root.json</c> names, else the fixed folder <c>RetroCore</c> in the
    /// user's own folder.
    /// </summary>
    /// <remarks>
    /// The rule is tried through its overload that takes the user's folder and the variable's value,
    /// with a temporary folder standing in for the user's folder: the real profile is never read
    /// and the real variable is never set. The two tests that go through
    /// <see cref="RetroCorePaths.GetRoot"/> have to set the variable of this test process; they put
    /// it back in a <c>finally</c>, and the fixture runs alone for that reason.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class RetroCorePathsUserDataRootTests
    {
        private string _temp = string.Empty;
        private string _profile = string.Empty;
        private string _fixedFolder = string.Empty;
        private string _pointer = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _temp = Path.Combine(Path.GetTempPath(), "RetroCorePathsUserDataRootTests-" + Guid.NewGuid().ToString("N"));
            _profile = Path.Combine(_temp, "profile");
            _fixedFolder = Path.Combine(_profile, "RetroCore");
            _pointer = Path.Combine(_fixedFolder, "data-root.json");
            Directory.CreateDirectory(_profile);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_temp))
            {
                Directory.Delete(_temp, recursive: true);
            }
        }

        // ── 1. The variable wins over everything ────────────────────────────

        [Test]
        public void TheVariable_NamesTheDataRoot_AndWinsOverThePointerFile()
        {
            string fromVariable = Path.Combine(_temp, "from-variable");
            WritePointer(Path.Combine(_temp, "from-pointer"));

            string root = RetroCorePaths.ResolveUserDataRoot(_profile, fromVariable);

            Assert.That(root, Is.EqualTo(fromVariable));
        }

        // The pointer file is not even looked at when the variable is set: a broken one does not
        // stop a run that says where its data is.
        [Test]
        public void TheVariable_IsUsedWithoutReadingThePointerFile()
        {
            string fromVariable = Path.Combine(_temp, "from-variable");
            Directory.CreateDirectory(_fixedFolder);
            File.WriteAllText(_pointer, "{ this is not JSON");

            Assert.That(RetroCorePaths.ResolveUserDataRoot(_profile, fromVariable), Is.EqualTo(fromVariable));
            Assert.That(RetroCorePaths.ResolveUserDataRoot(null, fromVariable), Is.EqualTo(fromVariable),
                "the user's folder is not needed either");
        }

        [Test]
        public void TheVariable_InQuotes_NamesTheFolderWithoutThem()
        {
            string fromVariable = Path.Combine(_temp, "with space");

            Assert.That(RetroCorePaths.ResolveUserDataRoot(_profile, "\"" + fromVariable + "\""), Is.EqualTo(fromVariable));
            Assert.That(RetroCorePaths.HomeFromVariableValue("  " + fromVariable + "  "), Is.EqualTo(fromVariable));
        }

        // A path that is not full would name a different folder depending on where the program was
        // started; it is refused, and the text names the variable.
        [Test]
        public void TheVariable_NotAFullPath_IsRefused_NamingTheVariable()
        {
            InvalidOperationException? ex = Assert.Throws<InvalidOperationException>(
                () => RetroCorePaths.ResolveUserDataRoot(_profile, "relative" + Path.DirectorySeparatorChar + "folder"));

            Assert.That(ex!.Message, Does.Contain("RETROCORE_HOME").And.Contain("full path"));
        }

        // ── 2. No variable: the pointer file ────────────────────────────────

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void WithoutTheVariable_ThePointerFileNamesTheDataRoot(string? variableValue)
        {
            string moved = Path.Combine(_temp, "D", "RetroCore");
            WritePointer(moved);

            string root = RetroCorePaths.ResolveUserDataRoot(_profile, variableValue);

            Assert.That(root, Is.EqualTo(moved));
        }

        // The folder the pointer names need not be there (a drive unplugged): the rule only says
        // where the data folder is. Nothing is made in its place.
        [Test]
        public void ThePointerFile_MayNameAFolderThatIsNotThere_AndNothingIsMade()
        {
            string gone = Path.Combine(_temp, "unplugged", "RetroCore");
            WritePointer(gone);

            Assert.That(RetroCorePaths.ResolveUserDataRoot(_profile, null), Is.EqualTo(gone));
            Assert.That(Directory.Exists(gone), Is.False);
        }

        // ── 3. No variable, no pointer file: the fixed folder ───────────────

        [TestCase(null)]
        [TestCase("")]
        public void WithoutTheVariableAndWithoutAPointerFile_TheFixedFolderIsTheDataRoot(string? variableValue)
        {
            string root = RetroCorePaths.ResolveUserDataRoot(_profile, variableValue);

            Assert.That(root, Is.EqualTo(_fixedFolder));
            Assert.That(Directory.Exists(_fixedFolder), Is.False, "the fixed folder is not made by asking where it is");
        }

        // ── A broken pointer file is an error, never passed over ────────────

        [TestCase("{ this is not JSON", "not JSON")]
        [TestCase("", "not JSON")]
        [TestCase("{}", "names no data folder")]
        [TestCase("{\"dataroot\": \"x\"}", "names no data folder")]
        [TestCase("{\"dataRoot\": 7}", "names no data folder")]
        [TestCase("{\"dataRoot\": \"\"}", "names no data folder")]
        [TestCase("[\"dataRoot\"]", "names no data folder")]
        [TestCase("{\"dataRoot\": \"relative/folder\"}", "not a full path")]
        public void ABrokenPointerFile_IsAPlainError_NamingTheFile(string content, string expected)
        {
            Directory.CreateDirectory(_fixedFolder);
            File.WriteAllText(_pointer, content);

            InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => RetroCorePaths.ResolveUserDataRoot(_profile, null));

            Assert.That(ex!.Message, Does.Contain(_pointer), "the text names the file");
            Assert.That(ex.Message, Does.Contain(expected));
        }

        // The rule only reads: the pointer file is the same afterwards, good or broken, and no
        // other file appears beside it.
        [Test]
        public void ThePointerFile_IsOnlyRead_NeverWrittenOrRepaired()
        {
            Directory.CreateDirectory(_fixedFolder);
            File.WriteAllText(_pointer, "{ this is not JSON");
            DateTime written = File.GetLastWriteTimeUtc(_pointer);

            Assert.Throws<InvalidDataException>(() => RetroCorePaths.ResolveUserDataRoot(_profile, null));

            Assert.That(File.ReadAllText(_pointer), Is.EqualTo("{ this is not JSON"));
            Assert.That(File.GetLastWriteTimeUtc(_pointer), Is.EqualTo(written));
            Assert.That(Directory.GetFileSystemEntries(_fixedFolder), Is.EqualTo(new[] { _pointer }));
        }

        // With no user folder (a container with no HOME) there is no fixed folder to name; a
        // relative "RetroCore" would land wherever the program was started. Said plainly instead.
        [TestCase(null)]
        [TestCase("")]
        public void WithoutAUserFolderAndWithoutTheVariable_ItIsAPlainError(string? profile)
        {
            InvalidOperationException? ex = Assert.Throws<InvalidOperationException>(() => RetroCorePaths.ResolveUserDataRoot(profile, null));

            Assert.That(ex!.Message, Does.Contain("RETROCORE_HOME"));
        }

        // ── GetRoot follows the rule when no folders were given ─────────────

        // These two set RETROCORE_HOME for this test process and put it back; see the class remarks.

        [Test]
        public void GetRoot_WithNoFoldersGiven_IsTheFolderTheVariableNames()
        {
            string fromVariable = Path.Combine(_temp, "from-variable");
            string? saved = Environment.GetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable);
            using (RetroCorePaths.UseFoldersUntilDisposed(_temp, _temp))
            {
                try
                {
                    RetroCorePaths.UseFolders(null, null);
                    Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, fromVariable);

                    Assert.That(RetroCorePaths.HasGivenFolders, Is.False);
                    Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(fromVariable));
                    Assert.That(RetroCorePaths.ResolveUserDataRoot(), Is.EqualTo(fromVariable));
                    Assert.That(RetroCorePaths.GetHomeFromEnvironment(), Is.EqualTo(fromVariable));
                    Assert.That(RetroCorePaths.GetMachinesRoot(), Is.EqualTo(Path.Combine(fromVariable, "Machines")));
                }
                finally
                {
                    Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, saved);
                }
            }
        }

        // Folders a host or a test gave in code still come first: a test that asked for its own
        // temporary folder gets it, whatever the variable says.
        [Test]
        public void GetRoot_WithFoldersGiven_IsTheGivenFolder_WhateverTheVariableSays()
        {
            string given = Path.Combine(_temp, "given");
            string? saved = Environment.GetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable);
            using (RetroCorePaths.UseFoldersUntilDisposed(given, given))
            {
                try
                {
                    Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, Path.Combine(_temp, "from-variable"));

                    Assert.That(RetroCorePaths.GetRoot(), Is.EqualTo(given));
                }
                finally
                {
                    Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, saved);
                }
            }
        }

        // The fixed folder is RetroCore in the user's own folder, on every operating system.
        [Test]
        public void GetFixedFolder_IsRetroCoreInTheUsersOwnFolder()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            Assert.That(RetroCorePaths.GetFixedFolder(), Is.EqualTo(Path.Combine(profile, "RetroCore")));
        }

        // The pointer file in the test's stand-in fixed folder, as RetroFrame writes it.
        private void WritePointer(string dataRoot)
        {
            Directory.CreateDirectory(_fixedFolder);
            File.WriteAllText(_pointer, "{\"dataRoot\": " + System.Text.Json.JsonSerializer.Serialize(dataRoot) + "}");
        }
    }
}
