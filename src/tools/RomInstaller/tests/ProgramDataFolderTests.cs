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
using RetroCore.Hosting.Machines.Config;

namespace RetroCore.Tools.RomInstaller.Tests
{
    /// <summary>
    /// Which data folder the <c>retrocore-roms</c> program installs into: <c>--home</c> wins, then
    /// the environment variable <c>RETROCORE_HOME</c>. (The last two steps of the rule, the
    /// pointer file and the user's RetroCore folder, are the user's own folders and are tried with
    /// temporary folders in the tests of <c>RetroCorePaths</c> and <c>RetroCoreHome</c>.)
    /// </summary>
    /// <remarks>
    /// The store and both data folders are temporary. The program reads the real variable of the
    /// process, so these tests set it and put it back in a <c>finally</c>; the fixture runs alone
    /// for that reason. The home the program opened is forgotten after each test. The same goes
    /// for the variable <c>RETROCORE_TESTDATA</c> (where the test data files go): it is taken
    /// away for each test and put back after it.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class ProgramDataFolderTests
    {
        private string _root = string.Empty;
        private string _store = string.Empty;
        private string? _savedVariable;
        private string? _savedTestDataVariable;
        private TextWriter _savedOut = TextWriter.Null;
        private TextWriter _savedError = TextWriter.Null;
        private StringWriter? _outWriter;
        private StringWriter? _errorWriter;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreRomInstallerProgramTests", Guid.NewGuid().ToString("N"));
            _store = Path.Combine(_root, "store");
            Put("Tiki/roms/Tiki100/v2.03w/kontiki.rom", 1);
            Put("Generic/software/cpm-cpu-tests/zexall.com", 2);
            File.WriteAllText(Path.Combine(_store, StoreInstallMap.FileName),
                "{ \"entries\": [ { \"from\": \"Generic/software/cpm-cpu-tests/*\", \"to\": \"TestData/CpmPrograms/\" } ] }");

            _savedVariable = Environment.GetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable);
            // RETROCORE_TESTDATA is taken away for each test and put back after it: on a PC that
            // has it set, the program would put the test data files into the folder it names.
            _savedTestDataVariable = Environment.GetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable);
            Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, null);
            _savedOut = Console.Out;
            _savedError = Console.Error;
            _outWriter = new StringWriter();
            _errorWriter = new StringWriter();
            Console.SetOut(_outWriter);
            Console.SetError(_errorWriter);
        }

        [TearDown]
        public void TearDown()
        {
            Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, _savedVariable);
            Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, _savedTestDataVariable);
            Console.SetOut(_savedOut);
            Console.SetError(_savedError);
            _outWriter?.Dispose();
            _errorWriter?.Dispose();
            RetroCoreHome.UseForThisProcess(null);
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void WithTheVariableSet_TheFilesGoToTheFolderItNames_AndTheTextSaysSo()
        {
            string fromVariable = MakeDataFolder("from-variable");
            int exit;
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, fromVariable);
                exit = Program.Main(new[] { _store });
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, _savedVariable);
            }

            Assert.That(exit, Is.EqualTo(0), Out() + Error());
            Assert.That(File.Exists(Path.Combine(fromVariable, "Machines", "Tiki100", "ROMs", "kontiki.rom")), Is.True);
            Assert.That(File.Exists(Path.Combine(fromVariable, "TestData", "CpmPrograms", "zexall.com")), Is.True, "the install map was followed");
            Assert.That(Out(), Does.Contain("Data folder:  " + fromVariable).And.Contain("RETROCORE_HOME"));
        }

        [Test]
        public void HomeOnTheCommandLine_WinsOverTheVariable()
        {
            string fromVariable = MakeDataFolder("from-variable");
            string fromCommandLine = MakeDataFolder("from-command-line");
            int exit;
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, fromVariable);
                exit = Program.Main(new[] { _store, "--home", fromCommandLine });
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, _savedVariable);
            }

            Assert.That(exit, Is.EqualTo(0), Out() + Error());
            Assert.That(File.Exists(Path.Combine(fromCommandLine, "Machines", "Tiki100", "ROMs", "kontiki.rom")), Is.True);
            Assert.That(File.Exists(Path.Combine(fromCommandLine, "TestData", "CpmPrograms", "zexall.com")), Is.True);
            Assert.That(Directory.Exists(Path.Combine(fromVariable, "Machines")), Is.False, "nothing went to the folder the variable names");
            Assert.That(Directory.Exists(Path.Combine(fromVariable, "TestData")), Is.False);
            Assert.That(Out(), Does.Contain("--home"));
        }

        [Test]
        public void TheVariable_NamingAFolderThatIsNotThere_CopiesNothing_AndSaysTheVariableNamedIt()
        {
            string notThere = Path.Combine(_root, "not-there");
            int exit;
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, notThere);
                exit = Program.Main(new[] { _store });
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, _savedVariable);
            }

            Assert.That(exit, Is.EqualTo(2));
            Assert.That(Directory.Exists(notThere), Is.False, "nothing is made in its place");
            Assert.That(Error(), Does.Contain("RETROCORE_HOME").And.Contain(notThere));
        }

        [Test]
        public void AnInstallMapThatCannotBeRead_StopsTheRunBeforeAnythingIsCopied()
        {
            string given = MakeDataFolder("data");
            File.WriteAllText(Path.Combine(_store, StoreInstallMap.FileName), "{ \"entries\": [ { \"from\": \"../x/*\", \"to\": \"TestData/X\" } ] }");

            int exit = Program.Main(new[] { _store, "--home", given });

            Assert.That(exit, Is.EqualTo(2));
            Assert.That(Directory.Exists(Path.Combine(given, "Machines")), Is.False, "not even the ROM sets were copied");
            Assert.That(Error(), Does.Contain(StoreInstallMap.FileName).And.Contain("entry 1"));
        }

        [Test]
        public void ADryRun_ShowsTheRomSetsAndTheMapFiles_AndCopiesNothing()
        {
            string given = MakeDataFolder("data");

            int exit = Program.Main(new[] { _store, "--home", given, "--dry-run" });

            Assert.That(exit, Is.EqualTo(0), Out() + Error());
            Assert.That(Out(), Does.Contain("kontiki.rom").And.Contain("zexall.com").And.Contain("Would copy: 2"));
            Assert.That(Directory.Exists(Path.Combine(given, "Machines")), Is.False);
            Assert.That(Directory.Exists(Path.Combine(given, "TestData")), Is.False);
        }

        // ── The test data folder somewhere else (RETROCORE_TESTDATA) ────────

        // With RETROCORE_TESTDATA set, the files of a TestData/ line of the install map go into
        // the folder it names, the ROM files go under the data folder as before, and the start
        // text says where the test data goes. --home does not change that.
        [Test]
        public void WithTheTestDataVariableSet_TestDataFilesGoToTheFolderItNames_AndTheTextSaysSo()
        {
            string given = MakeDataFolder("data");
            string testData = Path.Combine(_root, "own-test-data");
            int exit;
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, testData);
                exit = Program.Main(new[] { _store, "--home", given });
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, _savedTestDataVariable);
            }

            Assert.That(exit, Is.EqualTo(0), Out() + Error());
            Assert.That(File.Exists(Path.Combine(testData, "CpmPrograms", "zexall.com")), Is.True);
            Assert.That(Directory.Exists(Path.Combine(given, "TestData")), Is.False, "no test data under the data folder");
            Assert.That(File.Exists(Path.Combine(given, "Machines", "Tiki100", "ROMs", "kontiki.rom")), Is.True, "the ROM files go where they went before");
            Assert.That(Out(), Does.Contain("Test data in: " + testData).And.Contain("RETROCORE_TESTDATA"));
        }

        // Without the variable the start text has no line about the test data: it is in the data
        // folder like everything else.
        [Test]
        public void WithoutTheTestDataVariable_TheTextHasNoTestDataLine()
        {
            string given = MakeDataFolder("data");

            int exit = Program.Main(new[] { _store, "--home", given, "--dry-run" });

            Assert.That(exit, Is.EqualTo(0), Out() + Error());
            Assert.That(Out(), Does.Not.Contain("Test data in:"));
        }

        // A value that is not a full path stops the run before anything is copied, and the text
        // names the variable and the value.
        [Test]
        public void TheTestDataVariable_NotAFullPath_CopiesNothing_AndSaysWhy()
        {
            string given = MakeDataFolder("data");
            int exit;
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, "some-folder");
                exit = Program.Main(new[] { _store, "--home", given });
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, _savedTestDataVariable);
            }

            Assert.That(exit, Is.EqualTo(2));
            Assert.That(Error(), Does.Contain("RETROCORE_TESTDATA").And.Contain("'some-folder'").And.Contain("nothing copied"));
            Assert.That(Directory.Exists(Path.Combine(given, "Machines")), Is.False, "not even the ROM sets were copied");
        }

        /// <summary>What the program wrote to standard output so far.</summary>
        private string Out()
        {
            return _outWriter!.ToString();
        }

        /// <summary>What the program wrote to standard error so far.</summary>
        private string Error()
        {
            return _errorWriter!.ToString();
        }

        private string MakeDataFolder(string name)
        {
            string folder = Path.Combine(_root, name);
            Directory.CreateDirectory(folder);
            return folder;
        }

        private void Put(string relative, byte seed)
        {
            string path = Path.Combine(_store, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            byte[] data = new byte[64];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(seed + i);
            }
            File.WriteAllBytes(path, data);
        }
    }
}
