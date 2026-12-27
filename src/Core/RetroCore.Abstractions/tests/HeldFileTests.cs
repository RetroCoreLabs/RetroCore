//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Storage;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// <see cref="HeldFile"/> on the errors the system the test runs on really gives.
    /// </summary>
    [TestFixture]
    public class HeldFileTests
    {
        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreHeldFileTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }

        /// <summary>
        /// A file one stream holds without sharing, and a second stream that wants it for itself
        /// while others only read: both are refused, and the error says "held".
        /// </summary>
        /// <param name="holderShares">What the stream that has the file allows others.</param>
        /// <param name="access">What the second one asks for; it shares nothing.</param>
        [TestCase(FileShare.None, FileAccess.Read)]
        [TestCase(FileShare.None, FileAccess.ReadWrite)]
        [TestCase(FileShare.Read, FileAccess.ReadWrite)]
        public void AFileAnotherStreamHolds_IsHeld(FileShare holderShares, FileAccess access)
        {
            string path = Path.Combine(_folder, "disk.img");
            File.WriteAllText(path, "data");
            using FileStream holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, holderShares);

            IOException? error = Assert.Throws<IOException>(() =>
            {
                using FileStream second = new FileStream(path, FileMode.Open, access, FileShare.None);
            });

            Assert.That(HeldFile.IsHeldByAnother(error!), Is.True, "error " + error!.HResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + ": " + error.Message);
        }

        /// <summary>A file and a folder that are not there are not held.</summary>
        [Test]
        public void AFileThatIsNotThere_IsNotHeld()
        {
            IOException noFile = Assert.Throws<FileNotFoundException>(() => File.OpenRead(Path.Combine(_folder, "none.img")))!;
            IOException noFolder = Assert.Throws<DirectoryNotFoundException>(() => File.OpenRead(Path.Combine(_folder, "none", "disk.img")))!;

            Assert.That(HeldFile.IsHeldByAnother(noFile), Is.False);
            Assert.That(HeldFile.IsHeldByAnother(noFolder), Is.False);
        }

        /// <summary>
        /// The numbers of one system mean something else on another: 32 and 33 are a broken pipe and
        /// a wrong argument on Linux, 11 is a program of the wrong format on Windows.
        /// </summary>
        [Test]
        public void TheNumbersOfAnotherSystem_AreNotHeld()
        {
            int[] others = OperatingSystem.IsWindows() ? new[] { 11, 35 } : OperatingSystem.IsMacOS() ? new[] { 11, 32, 33 } : new[] { 32, 33, 35 };
            for (int i = 0; i < others.Length; i++)
            {
                Assert.That(HeldFile.IsHeldByAnother(new IOException("made up", others[i])), Is.False, "error number " + others[i]);
            }
        }
    }
}
