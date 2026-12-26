//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The data files a test needs that are not kept in the source code: programs, tape files,
// recorded terminal output and printer output made by other companies' software.
//
// This file is compiled into every test project that uses NUnit and RetroCore.Abstractions
// (see eng/build/TestDataFiles.targets), so there is one copy of the code.
//
// WHY IT EXISTS. No file from another company is kept in the source code. A test that needs
// such a file reads it from the user's data folder: <data folder>/TestData/<area>/<file name>,
// where <area> is one short folder name per group of files. The data folder is the one the
// programs use, found by one rule on every operating system: the folder the environment variable
// RETROCORE_HOME names, else the folder the pointer file data-root.json in the user's RetroCore
// folder (%USERPROFILE%\RetroCore, ~/RetroCore) names, else that folder itself
// (RetroCorePaths.ResolveUserDataRoot). The TestData folder can be somewhere else: when the
// environment variable RETROCORE_TESTDATA is set, the folder it names is the TestData folder
// (<that folder>/<area>/<file name>), for a PC whose data folder is copied to a cloud drive
// (RetroCorePaths.GetTestDataRoot decides it, for the tests and the copy program alike).
// When the file is not there the
// test FAILS, with one standard text that names the folder and the file. A test is never
// skipped for a missing file: a skipped test looks green and proves nothing.
//
// THE BIG DATA SETS. The recorded instruction tests of the processors (the SingleStepTests
// project's files for the 8088, 80286, 80386, 68000 and 6502, several gigabytes in all) are
// kept the same way, one area per data set. A test that reads a whole data set asks for every
// file of its area (RequireFiles). A test that can fetch a missing file from the place it is
// published asks with RequireOrFetch: the file is fetched once, into the area's folder, and is
// read from there ever after. Every test that needs such data is marked [Explicit] with a
// reason, so a plain "dotnet test" never runs it and never fetches anything.

#nullable enable

using System;
using System.IO;
using System.Threading;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;

namespace RetroCore.Testing
{
    /// <summary>
    /// Gives a test a data file from the user's data folder
    /// (<c>&lt;data folder&gt;/TestData/&lt;area&gt;/&lt;file name&gt;</c>), and fails the test with
    /// one standard text when the file is not installed.
    /// </summary>
    /// <remarks>
    /// <para>The data folder is the one in use (<see cref="RetroCorePaths.GetRoot"/>): the user's
    /// own data folder unless the test gave a temporary one. It is the same call the ROM helper
    /// for tests (<c>TestRoms</c>) uses. The user's own data folder is found by the one rule the
    /// programs follow (<see cref="RetroCorePaths.ResolveUserDataRoot()"/>): the environment
    /// variable <c>RETROCORE_HOME</c>, else the pointer file, else the fixed folder
    /// <c>RetroCore</c> in the user's own folder.</para>
    /// <para>When the environment variable <c>RETROCORE_TESTDATA</c> is set, the folder it names
    /// takes the place of <c>&lt;data folder&gt;/TestData</c>
    /// (<see cref="RetroCorePaths.GetTestDataRoot()"/>).</para>
    /// <para>Nothing here writes anything, and there is no other place the file is taken from:
    /// no copy beside the test program, no made-up bytes. The one member that lets something be
    /// written is <see cref="RequireOrFetch"/>: it makes the area's folder and lets the caller's
    /// own fetch routine put the one missing file there.</para>
    /// </remarks>
    internal static class TestDataFiles
    {
        /// <summary>
        /// The folder under the data folder that holds one folder per group of test data files
        /// (<c>&lt;data folder&gt;/TestData/&lt;area&gt;</c>).
        /// </summary>
        public const string TestDataSubfolder = RetroCorePaths.TestDataSubfolder;

        /// <summary>The sentence that ends every "test data file not installed" text.</summary>
        public const string ClosingSentence = "Put the file there to run this test.";

        /// <summary>The sentence that ends every "test data files not installed" text (a whole data set).</summary>
        public const string ClosingSentenceForFiles = "Put the files there to run this test.";

        /// <summary>
        /// The Windows error number, in the low 16 bits of <see cref="Exception.HResult"/>, for
        /// "the file is in use by another program" (sharing violation).
        /// </summary>
        private const int SharingViolation = 32;

        /// <summary>
        /// The Windows error number, in the low 16 bits of <see cref="Exception.HResult"/>, for
        /// "another program has locked a part of the file" (lock violation).
        /// </summary>
        private const int LockViolation = 33;

        /// <summary>How long a file that was just written is waited for, in milliseconds.</summary>
        private const int NewFileWaitMilliseconds = 2000;

        /// <summary>The pause between two tries to open a file that was just written, in milliseconds.</summary>
        private const int NewFileRetryMilliseconds = 20;

        /// <summary>
        /// Gives the full path of the folder of one group of test data files in the data folder
        /// in use. The folder is not made and need not be there.
        /// </summary>
        /// <remarks>
        /// Where the test data folder is, is decided in one place,
        /// <see cref="RetroCorePaths.GetTestDataRoot()"/>: the folder the environment variable
        /// <c>RETROCORE_TESTDATA</c> names when it is set, else <c>TestData</c> in the data folder
        /// in use.
        /// </remarks>
        /// <param name="area">The group's folder name, for example "CpmPrograms".</param>
        /// <returns>
        /// The full path <c>&lt;data folder&gt;/TestData/&lt;area&gt;</c>; with the environment
        /// variable <c>RETROCORE_TESTDATA</c> set, <c>&lt;the folder it names&gt;/&lt;area&gt;</c>.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="area"/> is empty or is not one plain folder name.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown when <c>RETROCORE_TESTDATA</c> is set to something that is not a full path.
        /// </exception>
        public static string Folder(string area)
        {
            CheckPlainName(area, nameof(area), "The group's folder name");
            return Path.Combine(RetroCorePaths.GetTestDataRoot(), area);
        }

        /// <summary>
        /// Gives the full path of one test data file, and fails the test when the file is not
        /// there.
        /// </summary>
        /// <param name="area">The group's folder name, for example "CpmPrograms".</param>
        /// <param name="fileName">The file's name, without any folder.</param>
        /// <returns>The full path of the file.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="area"/> or <paramref name="fileName"/> is empty or is not
        /// one plain name.
        /// </exception>
        public static string Require(string area, string fileName)
        {
            string folder = Folder(area);
            CheckPlainName(fileName, nameof(fileName), "The file name");

            string path = Path.Combine(folder, fileName);
            if (!File.Exists(path))
            {
                Assert.Fail("Test data file not installed. Wanted: " + fileName
                    + " in: " + folder
                    + ". " + ClosingSentence);
            }
            return path;
        }

        /// <summary>
        /// Gives the bytes of one test data file, and fails the test when the file is not there.
        /// </summary>
        /// <param name="area">The group's folder name, for example "CpmPrograms".</param>
        /// <param name="fileName">The file's name, without any folder.</param>
        /// <returns>The bytes of the file.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="area"/> or <paramref name="fileName"/> is empty or is not
        /// one plain name.
        /// </exception>
        public static byte[] Bytes(string area, string fileName)
        {
            return File.ReadAllBytes(Require(area, fileName));
        }

        /// <summary>
        /// Gives the full paths of every file of one group whose name fits a pattern, sorted by
        /// name without regard to case, and fails the test when the folder is not there or holds
        /// no such file. For a test that reads a whole data set, one file after the other.
        /// </summary>
        /// <param name="area">The group's folder name, for example "SingleStep8088".</param>
        /// <param name="searchPattern">
        /// The file name pattern, for example "*.json". Only the group's own folder is looked in,
        /// not the folders inside it.
        /// </param>
        /// <returns>The full paths of the files; never empty.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="area"/> or <paramref name="searchPattern"/> is empty or is
        /// not one plain name.
        /// </exception>
        public static string[] RequireFiles(string area, string searchPattern)
        {
            string folder = Folder(area);
            CheckPlainName(searchPattern, nameof(searchPattern), "The file name pattern");

            string[] files = Directory.Exists(folder)
                ? Directory.GetFiles(folder, searchPattern)
                : Array.Empty<string>();
            if (files.Length == 0)
            {
                Assert.Fail("Test data files not installed. Wanted: " + searchPattern
                    + " in: " + folder
                    + ". " + ClosingSentenceForFiles);
            }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files;
        }

        /// <summary>
        /// Gives the full path of one test data file; when the file is not there, lets the caller
        /// fetch it once into the group's folder, and fails the test when it is still not there.
        /// Only a test marked <c>[Explicit]</c> may use this: a plain test run must never fetch
        /// anything.
        /// </summary>
        /// <remarks>
        /// <para>The group's folder is made when the file is missing, then
        /// <paramref name="fetch"/> is called with the full path the file must be written to. It
        /// gives null when it wrote the file, or a short text saying why it could not. This
        /// helper does not fetch anything itself and knows no address: the test that needs the
        /// file knows where it is published.</para>
        /// <para>A file that was just written is often held for a moment by the virus scanner.
        /// So, after a fetch, the file is opened for reading here until that works, for up to two
        /// seconds, before its path is given back; after that the error is passed on unchanged.</para>
        /// </remarks>
        /// <param name="area">The group's folder name, for example "SingleStep68000".</param>
        /// <param name="fileName">The file's name, without any folder.</param>
        /// <param name="address">Where the file is fetched from, for the text of a failure.</param>
        /// <param name="fetch">
        /// Writes the file to the full path it is given; gives null when it did, or the reason
        /// it could not.
        /// </param>
        /// <returns>The full path of the file.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="area"/> or <paramref name="fileName"/> is empty or is not
        /// one plain name.
        /// </exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="fetch"/> is null.</exception>
        public static string RequireOrFetch(string area, string fileName, string address, Func<string, string?> fetch)
        {
            string folder = Folder(area);
            CheckPlainName(fileName, nameof(fileName), "The file name");
            if (fetch == null)
            {
                throw new ArgumentNullException(nameof(fetch));
            }

            string path = Path.Combine(folder, fileName);
            if (File.Exists(path))
            {
                return path;
            }

            Directory.CreateDirectory(folder);
            string? reason = fetch(path);
            if (reason != null || !File.Exists(path))
            {
                Assert.Fail("Test data file not installed, and fetching it did not work. Wanted: " + fileName
                    + " in: " + folder
                    + ". Fetched from: " + address
                    + ". Reason: " + (reason ?? "the fetch said it worked, but the file is not there")
                    + ". " + ClosingSentence);
            }

            WaitUntilReadable(path);
            return path;
        }

        /// <summary>
        /// Opens a file that was just written for reading, again and again while another program
        /// (the virus scanner, the search indexer) still holds it, for up to two seconds. When it
        /// still cannot be opened after that, or fails for any other reason, the error is passed
        /// on unchanged.
        /// </summary>
        /// <param name="path">The full path of the file.</param>
        /// <exception cref="IOException">Thrown when the file cannot be opened; the first error that is not "in use", or the last "in use" error.</exception>
        internal static void WaitUntilReadable(string path)
        {
            long deadline = Environment.TickCount64 + NewFileWaitMilliseconds;
            while (true)
            {
                try
                {
                    using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        return;
                    }
                }
                catch (IOException ex) when (IsHeldByAnotherProgram(ex) && Environment.TickCount64 < deadline)
                {
                    Thread.Sleep(NewFileRetryMilliseconds);
                }
            }
        }

        /// <summary>
        /// Says whether an error means "another program holds the file" (Windows sharing
        /// violation 32 or lock violation 33).
        /// </summary>
        /// <param name="ex">The error from opening the file.</param>
        /// <returns>True for a sharing or lock violation.</returns>
        private static bool IsHeldByAnotherProgram(IOException ex)
        {
            int code = ex.HResult & 0xFFFF;
            return code == SharingViolation || code == LockViolation;
        }

        /// <summary>
        /// Refuses a name that is empty or that is more than one plain folder or file name, so a
        /// test cannot reach a file outside its own group's folder.
        /// </summary>
        /// <param name="name">The name to check.</param>
        /// <param name="parameterName">The caller's parameter name, for the exception.</param>
        /// <param name="what">What the name is, to start the exception's text.</param>
        private static void CheckPlainName(string name, string parameterName, string what)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException(what + " is required.", parameterName);
            }
            if (name == "." || name == ".."
                || name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.IndexOf(':') >= 0)
            {
                throw new ArgumentException(what + " must be one plain name without a folder: " + name, parameterName);
            }
        }
    }
}
