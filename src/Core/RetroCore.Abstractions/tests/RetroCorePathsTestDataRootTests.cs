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
    /// Where the test data files are (<see cref="RetroCorePaths.GetTestDataRoot()"/>): the folder
    /// the environment variable <c>RETROCORE_TESTDATA</c> names when it is set, else
    /// <c>TestData</c> in the data root.
    /// </summary>
    /// <remarks>
    /// The rule is tried through its overload that takes the variable's value, with a temporary
    /// folder given as the data root: the user's own data folder is not read and the real variable
    /// is not set. The one test that goes through the method without arguments has to set the
    /// variable of this test process; it puts it back in a <c>finally</c>. The fixture runs alone
    /// because the data root in use is one for the whole process.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class RetroCorePathsTestDataRootTests
    {
        private string _temp = string.Empty;
        private string _dataRoot = string.Empty;
        private RetroCorePaths.FoldersScope? _scope;

        [SetUp]
        public void SetUp()
        {
            _temp = Path.Combine(Path.GetTempPath(), "RetroCorePathsTestDataRootTests-" + Guid.NewGuid().ToString("N"));
            _dataRoot = Path.Combine(_temp, "data");
            Directory.CreateDirectory(_dataRoot);
            _scope = RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot);
        }

        [TearDown]
        public void TearDown()
        {
            _scope?.Dispose();
            _scope = null;
            if (Directory.Exists(_temp))
            {
                Directory.Delete(_temp, recursive: true);
            }
        }

        [Test]
        public void TheNames_AreTheOnesTheScriptsAndTheGuideUse()
        {
            Assert.That(RetroCorePaths.TestDataEnvironmentVariable, Is.EqualTo("RETROCORE_TESTDATA"));
            Assert.That(RetroCorePaths.TestDataSubfolder, Is.EqualTo("TestData"));
        }

        // The folder the variable names IS the test data folder: no TestData is put after it, and
        // the data root has no say.
        [Test]
        public void TheVariable_NamesTheTestDataFolderItself()
        {
            string fromVariable = Path.Combine(_temp, "big-disk", "test-data");

            string root = RetroCorePaths.GetTestDataRoot(fromVariable);

            Assert.That(root, Is.EqualTo(fromVariable));
            Assert.That(Directory.Exists(fromVariable), Is.False, "asking where the folder is does not make it");
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("\"\"")]
        [TestCase(" \" \" ")]
        public void WithoutTheVariable_ItIsTestDataInTheDataRoot(string? variableValue)
        {
            string root = RetroCorePaths.GetTestDataRoot(variableValue);

            Assert.That(root, Is.EqualTo(Path.Combine(_dataRoot, "TestData")));
            Assert.That(Directory.Exists(root), Is.False, "asking where the folder is does not make it");
            Assert.That(RetroCorePaths.TestDataFromVariableValue(variableValue), Is.Null);
        }

        [Test]
        public void TheVariable_InQuotesOrWithSpacesAround_NamesTheFolderWithoutThem()
        {
            string fromVariable = Path.Combine(_temp, "with space");

            Assert.That(RetroCorePaths.GetTestDataRoot("\"" + fromVariable + "\""), Is.EqualTo(fromVariable));
            Assert.That(RetroCorePaths.GetTestDataRoot("  " + fromVariable + "  "), Is.EqualTo(fromVariable));
            Assert.That(RetroCorePaths.GetTestDataRoot(" \"" + fromVariable + "\" "), Is.EqualTo(fromVariable));
        }

        // A path that is not full would name a different folder depending on where the program was
        // started; it is refused, and the text names the variable and the value.
        [Test]
        public void TheVariable_NotAFullPath_IsRefused_NamingTheVariableAndTheValue()
        {
            string relative = "relative" + Path.DirectorySeparatorChar + "folder";

            InvalidOperationException? ex = Assert.Throws<InvalidOperationException>(() => RetroCorePaths.GetTestDataRoot(relative));

            Assert.That(ex!.Message, Is.EqualTo("The environment variable RETROCORE_TESTDATA must name the folder of the test data files by its full path; it is set to '"
                + relative + "'."));
        }

        // The text of the other variable's error did not change when the two came to share one reader.
        [Test]
        public void TheHomeVariable_NotAFullPath_StillSaysItsOwnText()
        {
            InvalidOperationException? ex = Assert.Throws<InvalidOperationException>(() => RetroCorePaths.HomeFromVariableValue("relative"));

            Assert.That(ex!.Message, Is.EqualTo("The environment variable RETROCORE_HOME must name the RetroCore data folder by its full path; it is set to 'relative'."));
        }

        // The variable is used without asking for the data root at all: here no folders are given
        // and RETROCORE_HOME is set to something that is no full path, so asking for the data root
        // would throw. Both variables of this test process are put back.
        [Test]
        public void TheVariable_IsUsedWithoutAskingForTheDataRoot()
        {
            string fromVariable = Path.Combine(_temp, "from-variable");
            string? savedHome = Environment.GetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable);
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                try
                {
                    RetroCorePaths.UseFolders(null, null);
                    Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, "not-a-full-path");

                    Assert.Throws<InvalidOperationException>(() => RetroCorePaths.GetRoot(), "the data root cannot be asked for here");
                    Assert.That(RetroCorePaths.GetTestDataRoot(fromVariable), Is.EqualTo(fromVariable));
                }
                finally
                {
                    Environment.SetEnvironmentVariable(RetroCorePaths.HomeEnvironmentVariable, savedHome);
                }
            }
        }

        // The method without arguments reads the real variable of the process. Set here, and put
        // back in the finally.
        [Test]
        public void GetTestDataRoot_ReadsTheVariableOfTheProcess()
        {
            string fromVariable = Path.Combine(_temp, "from-variable");
            string? saved = Environment.GetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable);
            try
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, fromVariable);
                Assert.That(RetroCorePaths.GetTestDataRoot(), Is.EqualTo(fromVariable));
                Assert.That(RetroCorePaths.GetTestDataFromEnvironment(), Is.EqualTo(fromVariable));

                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, null);
                Assert.That(RetroCorePaths.GetTestDataRoot(), Is.EqualTo(Path.Combine(_dataRoot, "TestData")));
                Assert.That(RetroCorePaths.GetTestDataFromEnvironment(), Is.Null);
            }
            finally
            {
                Environment.SetEnvironmentVariable(RetroCorePaths.TestDataEnvironmentVariable, saved);
            }
        }
    }
}
