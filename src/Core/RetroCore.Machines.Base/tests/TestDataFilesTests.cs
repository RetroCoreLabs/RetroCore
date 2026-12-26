//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;
using RetroCore.Testing;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Tests for the shared data file helper for tests (<see cref="TestDataFiles"/>, one source
    /// file compiled into every test project that can find the data folder).
    /// </summary>
    /// <remarks>
    /// Every folder here is a temporary one. The data folder in use is set with
    /// <see cref="RetroCorePaths.UseFoldersUntilDisposed"/>, so the user's own data folder is
    /// neither read nor written. The environment variable <c>RETROCORE_TESTDATA</c> of the test
    /// process is taken away for each test and put back after it; the tests of the variable set
    /// it to a temporary folder and put it back in a <c>finally</c>.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class TestDataFilesTests
    {
        /// <summary>The group folder name these tests use under <c>TestData</c>.</summary>
        private const string Area = "MarkerArea";

        private string _tempRoot = string.Empty;
        private string _dataRoot = string.Empty;
        private string _areaDir = string.Empty;
        private RetroCorePaths.FoldersScope? _scope;

        /// <summary>
        /// The value the environment variable <c>RETROCORE_TESTDATA</c> had before the test, put
        /// back in <see cref="TearDown"/>.
        /// </summary>
        private string? _savedTestDataVariable;

        /// <summary>
        /// Makes a temporary data folder (with no <c>TestData</c> folder in it) and puts it in use.
        /// The environment variable <c>RETROCORE_TESTDATA</c> is taken away for the test (and put
        /// back after it): on a PC that has it set, the helper would look in the folder it names
        /// and not in the temporary data folder. The fixture runs alone for that reason.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _savedTestDataVariable = Environment.GetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable);
            Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, null);
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCore-TestDataFiles-Tests-" + Guid.NewGuid().ToString("N"));
            _dataRoot = Path.Combine(_tempRoot, "data");
            _areaDir = Path.Combine(_dataRoot, TestDataFiles.TestDataSubfolder, Area);
            Directory.CreateDirectory(_dataRoot);
            _scope = RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot);
        }

        /// <summary>
        /// Puts the earlier data folder and the environment variable back and deletes the
        /// temporary folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, _savedTestDataVariable);
            _scope?.Dispose();
            _scope = null;
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }

        /// <summary>
        /// The folder of a group is <c>&lt;data folder&gt;/TestData/&lt;area&gt;</c> of the data
        /// folder in use, and asking for it makes nothing on disk.
        /// </summary>
        [Test]
        public void Folder_IsTestDataThenTheAreaUnderTheDataFolderInUse()
        {
            string folder = TestDataFiles.Folder(Area);

            Assert.That(folder, Is.EqualTo(Path.Combine(_dataRoot, "TestData", Area)));
            Assert.That(Directory.Exists(folder), Is.False, "asking for the folder does not make it");
        }

        /// <summary>
        /// With the environment variable <c>RETROCORE_TESTDATA</c> set, the folder it names is the
        /// test data folder itself: a group's folder is <c>&lt;that folder&gt;/&lt;area&gt;</c>,
        /// a file there is found, and a file of the same name under the data folder is not the
        /// one. The variable is put back in the <c>finally</c> (and again in
        /// <see cref="TearDown"/>).
        /// </summary>
        [Test]
        public void WithTheTestDataVariableSet_TheFilesAreInTheFolderItNames()
        {
            string own = Path.Combine(_tempRoot, "own-test-data");
            string ownArea = Path.Combine(own, Area);
            Directory.CreateDirectory(ownArea);
            File.WriteAllBytes(Path.Combine(ownArea, "PROGRAM.COM"), Seq(8));
            Directory.CreateDirectory(_areaDir);
            File.WriteAllBytes(Path.Combine(_areaDir, "ONLY-IN-DATA-FOLDER.COM"), Seq(8));

            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, "\"" + own + "\"");

                Assert.That(TestDataFiles.Folder(Area), Is.EqualTo(ownArea));
                Assert.That(TestDataFiles.Require(Area, "PROGRAM.COM"), Is.EqualTo(Path.Combine(ownArea, "PROGRAM.COM")));
                Assert.That(TestDataFiles.RequireFiles(Area, "*.COM"), Is.EqualTo(new[] { Path.Combine(ownArea, "PROGRAM.COM") }));

                AssertionException? failure = Assert.Throws<AssertionException>(() => TestDataFiles.Require(Area, "ONLY-IN-DATA-FOLDER.COM"));
                Assert.That(failure!.Message, Does.Contain(ownArea), "the text names the folder that was looked in");
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, _savedTestDataVariable);
            }
        }

        /// <summary>
        /// With the variable set, a fetched file goes into the group's folder under the folder the
        /// variable names, and that folder is made then; nothing is made in the data folder.
        /// </summary>
        [Test]
        public void WithTheTestDataVariableSet_AFetchedFileGoesIntoTheFolderItNames()
        {
            string own = Path.Combine(_tempRoot, "own-test-data");
            string expected = Path.Combine(own, Area, "NOP.json.gz");

            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, own);
                Assert.That(TestDataFiles.Folder(Area), Is.EqualTo(Path.Combine(own, Area)));
                Assert.That(Directory.Exists(own), Is.False, "asking for the folder does not make it");

                string path = TestDataFiles.RequireOrFetch(Area, "NOP.json.gz", "https://example.invalid/NOP.json.gz",
                    target =>
                    {
                        File.WriteAllBytes(target, Seq(16));
                        return null;
                    });

                Assert.That(path, Is.EqualTo(expected));
                Assert.That(File.Exists(expected), Is.True);
                Assert.That(Directory.Exists(Path.Combine(_dataRoot, TestDataFiles.TestDataSubfolder)), Is.False,
                    "nothing was made in the data folder");
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, _savedTestDataVariable);
            }
        }

        /// <summary>
        /// A variable that is empty or only spaces is the same as no variable: the files are in
        /// <c>TestData</c> of the data folder in use.
        /// </summary>
        /// <param name="value">The variable's value.</param>
        [TestCase("")]
        [TestCase("   ")]
        public void WithTheTestDataVariableEmpty_TheFilesAreUnderTheDataFolder(string value)
        {
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, value);

                Assert.That(TestDataFiles.Folder(Area), Is.EqualTo(_areaDir));
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, _savedTestDataVariable);
            }
        }

        /// <summary>
        /// A variable that is not a full path is an error said plainly, with the variable's name
        /// and its value; the helper does not go on to some other folder.
        /// </summary>
        [Test]
        public void WithTheTestDataVariableNotAFullPath_ItIsAPlainError()
        {
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, "some-folder");

                InvalidOperationException? error = Assert.Throws<InvalidOperationException>(() => TestDataFiles.Folder(Area));

                Assert.That(error!.Message, Does.Contain("RETROCORE_TESTDATA").And.Contain("full path").And.Contain("'some-folder'"));
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, _savedTestDataVariable);
            }
        }

        /// <summary>
        /// With the file installed, <see cref="TestDataFiles.Require"/> gives its full path.
        /// </summary>
        [Test]
        public void Require_FileInstalled_GivesItsFullPath()
        {
            Directory.CreateDirectory(_areaDir);
            string expected = Path.Combine(_areaDir, "PROGRAM.COM");
            File.WriteAllBytes(expected, Seq(8));

            string path = TestDataFiles.Require(Area, "PROGRAM.COM");

            Assert.That(path, Is.EqualTo(expected));
        }

        /// <summary>
        /// With the file missing from a folder that is there, <see cref="TestDataFiles.Require"/>
        /// fails the test (it does not skip it), and the text names the full folder and the file
        /// name and ends with the standard sentence.
        /// </summary>
        [Test]
        public void Require_FileMissing_FailsAndNamesTheFolderAndTheFile()
        {
            Directory.CreateDirectory(_areaDir);

            AssertionException? failure = Assert.Throws<AssertionException>(() => TestDataFiles.Require(Area, "PROGRAM.COM"));

            Assert.That(failure, Is.Not.Null);
            string text = failure!.Message;
            Assert.That(text, Does.Contain("Test data file not installed."));
            Assert.That(text, Does.Contain("PROGRAM.COM"));
            Assert.That(text, Does.Contain(_areaDir));
            Assert.That(text.TrimEnd(), Does.EndWith(TestDataFiles.ClosingSentence));
        }

        /// <summary>
        /// With no <c>TestData</c> folder at all the test fails the same way, and nothing is made
        /// in the data folder.
        /// </summary>
        [Test]
        public void Require_FolderMissing_FailsAndMakesNothing()
        {
            AssertionException? failure = Assert.Throws<AssertionException>(() => TestDataFiles.Require(Area, "PROGRAM.COM"));

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure!.Message, Does.Contain(_areaDir));
            Assert.That(failure.Message, Does.Contain("PROGRAM.COM"));
            Assert.That(Directory.Exists(Path.Combine(_dataRoot, TestDataFiles.TestDataSubfolder)), Is.False,
                "nothing was made in the data folder");
        }

        /// <summary>
        /// A file of the same name in another group's folder is not the file asked for.
        /// </summary>
        [Test]
        public void Require_FileOnlyInAnotherArea_Fails()
        {
            string other = Path.Combine(_dataRoot, TestDataFiles.TestDataSubfolder, "OtherArea");
            Directory.CreateDirectory(other);
            File.WriteAllBytes(Path.Combine(other, "PROGRAM.COM"), Seq(8));

            Assert.Throws<AssertionException>(() => TestDataFiles.Require(Area, "PROGRAM.COM"));
        }

        /// <summary>
        /// <see cref="TestDataFiles.Bytes"/> gives the bytes of the installed file.
        /// </summary>
        [Test]
        public void Bytes_FileInstalled_GivesTheFileBytes()
        {
            Directory.CreateDirectory(_areaDir);
            File.WriteAllBytes(Path.Combine(_areaDir, "tape-01"), Seq(32));

            byte[] bytes = TestDataFiles.Bytes(Area, "tape-01");

            Assert.That(bytes, Is.EqualTo(Seq(32)));
        }

        /// <summary>
        /// <see cref="TestDataFiles.Bytes"/> fails the test for a missing file with the same
        /// text as <see cref="TestDataFiles.Require"/>; it gives no made-up bytes.
        /// </summary>
        [Test]
        public void Bytes_FileMissing_FailsAndNamesTheFolderAndTheFile()
        {
            AssertionException? failure = Assert.Throws<AssertionException>(() => TestDataFiles.Bytes(Area, "tape-01"));

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure!.Message, Does.Contain("tape-01"));
            Assert.That(failure.Message, Does.Contain(_areaDir));
            Assert.That(failure.Message.TrimEnd(), Does.EndWith(TestDataFiles.ClosingSentence));
        }

        /// <summary>
        /// The helper follows the data folder in use: after a second temporary data folder is put
        /// in use, the file is looked for there.
        /// </summary>
        [Test]
        public void Require_FollowsTheDataFolderInUse()
        {
            string second = Path.Combine(_tempRoot, "second");
            string secondArea = Path.Combine(second, TestDataFiles.TestDataSubfolder, Area);
            Directory.CreateDirectory(secondArea);
            File.WriteAllBytes(Path.Combine(secondArea, "PROGRAM.COM"), Seq(4));

            using (RetroCorePaths.UseFoldersUntilDisposed(second, second))
            {
                Assert.That(TestDataFiles.Require(Area, "PROGRAM.COM"), Is.EqualTo(Path.Combine(secondArea, "PROGRAM.COM")));
            }

            Assert.Throws<AssertionException>(() => TestDataFiles.Require(Area, "PROGRAM.COM"),
                "back in the first data folder the file is not there");
        }

        /// <summary>
        /// A name that is empty, or that holds a folder, is refused before any file is looked for,
        /// so a test cannot reach outside its own group's folder.
        /// </summary>
        [Test]
        public void Require_NameThatIsNotOnePlainName_Throws()
        {
            Assert.Throws<ArgumentException>(() => TestDataFiles.Require("", "PROGRAM.COM"));
            Assert.Throws<ArgumentException>(() => TestDataFiles.Require(Area, ""));
            Assert.Throws<ArgumentException>(() => TestDataFiles.Require("..", "PROGRAM.COM"));
            Assert.Throws<ArgumentException>(() => TestDataFiles.Require(Area, ".."));
            Assert.Throws<ArgumentException>(() => TestDataFiles.Require("a/b", "PROGRAM.COM"));
            Assert.Throws<ArgumentException>(() => TestDataFiles.Require(Area, "sub\\PROGRAM.COM"));
            Assert.Throws<ArgumentException>(() => TestDataFiles.Require(Area, "C:PROGRAM.COM"));
            Assert.Throws<ArgumentException>(() => TestDataFiles.Folder("a\\b"));
        }

        /// <summary>
        /// <see cref="TestDataFiles.RequireFiles"/> gives every file of the group that fits the
        /// pattern, sorted by name without regard to case, and leaves out the files that do not
        /// fit and the files in folders inside the group's folder.
        /// </summary>
        [Test]
        public void RequireFiles_FilesInstalled_GivesTheFittingFilesSortedByName()
        {
            Directory.CreateDirectory(_areaDir);
            File.WriteAllBytes(Path.Combine(_areaDir, "b0.json"), Seq(4));
            File.WriteAllBytes(Path.Combine(_areaDir, "0F.json"), Seq(4));
            File.WriteAllBytes(Path.Combine(_areaDir, "a9.json"), Seq(4));
            File.WriteAllBytes(Path.Combine(_areaDir, "README.md"), Seq(4));
            Directory.CreateDirectory(Path.Combine(_areaDir, "inner"));
            File.WriteAllBytes(Path.Combine(_areaDir, "inner", "ff.json"), Seq(4));

            string[] files = TestDataFiles.RequireFiles(Area, "*.json");

            Assert.That(files, Is.EqualTo(new[]
            {
                Path.Combine(_areaDir, "0F.json"),
                Path.Combine(_areaDir, "a9.json"),
                Path.Combine(_areaDir, "b0.json"),
            }));
        }

        /// <summary>
        /// With the folder there but no fitting file in it, <see cref="TestDataFiles.RequireFiles"/>
        /// fails the test, and the text names the folder and the pattern.
        /// </summary>
        [Test]
        public void RequireFiles_NoFittingFile_FailsAndNamesTheFolderAndThePattern()
        {
            Directory.CreateDirectory(_areaDir);
            File.WriteAllBytes(Path.Combine(_areaDir, "README.md"), Seq(4));

            AssertionException? failure = Assert.Throws<AssertionException>(() => TestDataFiles.RequireFiles(Area, "*.json"));

            Assert.That(failure, Is.Not.Null);
            string text = failure!.Message;
            Assert.That(text, Does.Contain("Test data files not installed."));
            Assert.That(text, Does.Contain("*.json"));
            Assert.That(text, Does.Contain(_areaDir));
            Assert.That(text.TrimEnd(), Does.EndWith(TestDataFiles.ClosingSentenceForFiles));
        }

        /// <summary>
        /// With no folder at all, <see cref="TestDataFiles.RequireFiles"/> fails the same way and
        /// makes nothing in the data folder.
        /// </summary>
        [Test]
        public void RequireFiles_FolderMissing_FailsAndMakesNothing()
        {
            AssertionException? failure = Assert.Throws<AssertionException>(() => TestDataFiles.RequireFiles(Area, "*.json"));

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure!.Message, Does.Contain(_areaDir));
            Assert.That(Directory.Exists(Path.Combine(_dataRoot, TestDataFiles.TestDataSubfolder)), Is.False,
                "nothing was made in the data folder");
        }

        /// <summary>
        /// With the file installed, <see cref="TestDataFiles.RequireOrFetch"/> gives its path and
        /// does not call the fetch routine.
        /// </summary>
        [Test]
        public void RequireOrFetch_FileInstalled_GivesItsPathWithoutFetching()
        {
            Directory.CreateDirectory(_areaDir);
            string expected = Path.Combine(_areaDir, "NOP.json.gz");
            File.WriteAllBytes(expected, Seq(8));
            int calls = 0;

            string path = TestDataFiles.RequireOrFetch(Area, "NOP.json.gz", "https://example.invalid/NOP.json.gz",
                target => { calls++; return null; });

            Assert.That(path, Is.EqualTo(expected));
            Assert.That(calls, Is.EqualTo(0), "a file that is there is not fetched again");
        }

        /// <summary>
        /// With the file missing, <see cref="TestDataFiles.RequireOrFetch"/> makes the group's
        /// folder, hands the fetch routine the full path of the file in that folder, and gives
        /// that path once the routine has written the file.
        /// </summary>
        [Test]
        public void RequireOrFetch_FileMissing_FetchesItIntoTheAreaFolder()
        {
            string expected = Path.Combine(_areaDir, "NOP.json.gz");
            string? asked = null;

            string path = TestDataFiles.RequireOrFetch(Area, "NOP.json.gz", "https://example.invalid/NOP.json.gz",
                target =>
                {
                    asked = target;
                    File.WriteAllBytes(target, Seq(16));
                    return null;
                });

            Assert.That(asked, Is.EqualTo(expected), "the fetch routine is told to write into the group's folder");
            Assert.That(path, Is.EqualTo(expected));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(Seq(16)));
        }

        /// <summary>
        /// When the fetch routine says why it could not write the file,
        /// <see cref="TestDataFiles.RequireOrFetch"/> fails the test (it does not skip it), and
        /// the text names the folder, the file, the address and the reason.
        /// </summary>
        [Test]
        public void RequireOrFetch_FetchFails_FailsAndNamesTheFolderTheFileTheAddressAndTheReason()
        {
            AssertionException? failure = Assert.Throws<AssertionException>(() =>
                TestDataFiles.RequireOrFetch(Area, "NOP.json.gz", "https://example.invalid/NOP.json.gz",
                    target => "no network"));

            Assert.That(failure, Is.Not.Null);
            string text = failure!.Message;
            Assert.That(text, Does.Contain("Test data file not installed, and fetching it did not work."));
            Assert.That(text, Does.Contain("NOP.json.gz"));
            Assert.That(text, Does.Contain(_areaDir));
            Assert.That(text, Does.Contain("https://example.invalid/NOP.json.gz"));
            Assert.That(text, Does.Contain("no network"));
            Assert.That(text.TrimEnd(), Does.EndWith(TestDataFiles.ClosingSentence));
        }

        /// <summary>
        /// A fetch routine that says it worked but wrote no file is a failure too: no path of a
        /// file that is not there is ever given back.
        /// </summary>
        [Test]
        public void RequireOrFetch_FetchSaysItWorkedButWroteNothing_Fails()
        {
            AssertionException? failure = Assert.Throws<AssertionException>(() =>
                TestDataFiles.RequireOrFetch(Area, "NOP.json.gz", "https://example.invalid/NOP.json.gz",
                    target => null));

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure!.Message, Does.Contain("the file is not there"));
        }

        /// <summary>
        /// A file that another program still holds right after it was written (the virus scanner
        /// does this) is waited for: <see cref="TestDataFiles.WaitUntilReadable"/> comes back once
        /// the other program lets go. The file is held here by a second handle that allows no
        /// sharing, and let go on a timer.
        /// </summary>
        [Test]
        [Platform(Include = "Win", Reason = "The sharing violation (error 32) this waits for is how Windows refuses a file another program holds.")]
        public void WaitUntilReadable_FileHeldByAnotherHandle_WaitsUntilItIsLetGo()
        {
            Directory.CreateDirectory(_areaDir);
            string path = Path.Combine(_areaDir, "held.bin");
            File.WriteAllBytes(path, Seq(8));

            FileStream holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            bool letGo = false;
            using (System.Threading.Timer timer = new System.Threading.Timer(
                state => { letGo = true; holder.Dispose(); }, null, 300, System.Threading.Timeout.Infinite))
            {
                TestDataFiles.WaitUntilReadable(path);
            }

            Assert.That(letGo, Is.True, "the wait ended only after the other handle was closed");
        }

        /// <summary>
        /// A file that stays held is not waited for without end, and the error is not swallowed:
        /// after the two seconds the "in use" error itself comes out.
        /// </summary>
        [Test]
        [Platform(Include = "Win", Reason = "The sharing violation (error 32) this waits for is how Windows refuses a file another program holds.")]
        public void WaitUntilReadable_FileStaysHeld_PassesTheErrorOn()
        {
            Directory.CreateDirectory(_areaDir);
            string path = Path.Combine(_areaDir, "held.bin");
            File.WriteAllBytes(path, Seq(8));

            using (FileStream holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                IOException? error = Assert.Throws<IOException>(() => TestDataFiles.WaitUntilReadable(path));

                Assert.That(error, Is.Not.Null);
                Assert.That(error!.HResult & 0xFFFF, Is.EqualTo(32), "the sharing violation itself is passed on");
            }
        }

        /// <summary>
        /// Gives the bytes 0, 1, 2 and so on.
        /// </summary>
        /// <param name="count">How many bytes.</param>
        /// <returns>The bytes.</returns>
        private static byte[] Seq(int count)
        {
            byte[] bytes = new byte[count];
            for (int i = 0; i < count; i++)
            {
                bytes[i] = (byte)i;
            }
            return bytes;
        }
    }
}
