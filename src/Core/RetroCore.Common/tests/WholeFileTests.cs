//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.IO;
using System.Threading;

using NUnit.Framework;

namespace RetroCore.Common.Tests
{
    /// <summary>
    /// How <see cref="WholeFile"/> replaces a file that another program has open.
    /// </summary>
    [TestFixture]
    public sealed class WholeFileTests
    {
        private string _folder = string.Empty;
        private string _file = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreWholeFileTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _file = Path.Combine(_folder, "a.bin");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [Test]
        public void ANewFile_IsWritten()
        {
            WholeFile.Write(_file, new byte[] { 1, 2 });

            Assert.That(File.ReadAllBytes(_file), Is.EqualTo(new byte[] { 1, 2 }));
            Assert.That(Directory.GetFileSystemEntries(_folder), Is.EqualTo(new[] { _file }));
        }

        /// <summary>
        /// A program that lets others delete the file it reads does not stop the save, and goes on
        /// reading the old contents.
        /// </summary>
        [Test]
        public void AFileAnotherProgramReads_IsReplaced()
        {
            File.WriteAllBytes(_file, new byte[] { 1, 1 });
            using (FileStream open = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                WholeFile.Write(_file, new byte[] { 2, 2 });

                byte[] seen = new byte[2];
                open.ReadExactly(seen);
                Assert.That(seen, Is.EqualTo(new byte[] { 1, 1 }));
            }

            Assert.That(File.ReadAllBytes(_file), Is.EqualTo(new byte[] { 2, 2 }));
            Assert.That(Directory.GetFileSystemEntries(_folder), Is.EqualTo(new[] { _file }));
        }

        /// <summary>
        /// A program that holds the file for a moment, as a virus scanner does, only delays the save.
        /// </summary>
        [Test]
        public void AFileHeldForAMoment_IsReplacedWhenItIsLetGo()
        {
            File.WriteAllBytes(_file, new byte[] { 1, 1 });
            FileStream held = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read);
            using (Timer letGo = new Timer(_ => held.Dispose(), null, 200, Timeout.Infinite))
            {
                WholeFile.Write(_file, new byte[] { 2, 2 });
            }

            Assert.That(File.ReadAllBytes(_file), Is.EqualTo(new byte[] { 2, 2 }));
            Assert.That(Directory.GetFileSystemEntries(_folder), Is.EqualTo(new[] { _file }));
        }

        /// <summary>
        /// A file that stays held is an error, the old contents stay, and no part file is left.
        /// </summary>
        [Test]
        [Platform("Win")]
        public void AFileHeldForGood_IsAnError_AndTheOldOneStays()
        {
            File.WriteAllBytes(_file, new byte[] { 1, 1 });
            using (FileStream held = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.That(() => WholeFile.Write(_file, new byte[] { 2, 2 }), Throws.InstanceOf<IOException>());
            }

            Assert.That(File.ReadAllBytes(_file), Is.EqualTo(new byte[] { 1, 1 }));
            Assert.That(Directory.GetFileSystemEntries(_folder), Is.EqualTo(new[] { _file }));
        }
    }
}
