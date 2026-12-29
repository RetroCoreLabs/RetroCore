//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using RetroCore.Abstractions.Paths;
using RetroCore.Desktop.Audio;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The PortAudio library goes into the program's cache folder, never into the folder the program
    /// was started from.
    /// </summary>
    [TestFixture]
    public sealed class PortAudioLibraryTests
    {
        private string _root = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "portaudio-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, recursive: true);

        /// <summary>The folder is in the cache folder of the data root in use.</summary>
        [Test]
        public void Folder_IsInTheCacheFolder()
        {
            using RetroCorePaths.FoldersScope folders = RetroCorePaths.UseFoldersUntilDisposed(_root, _root);

            Assert.That(PortAudioLibrary.Folder, Is.EqualTo(Path.Combine(_root, "Cache", "Native")));
        }

        /// <summary>The file is written once, is a library the system can load, and a changed one is replaced.</summary>
        [Test]
        [Platform("Linux", Reason = "The packed file for Linux is for x64, which the test computers are.")]
        public void Unpack_WritesALibraryThatLoads_OnceOnly()
        {
            string folder = Path.Combine(_root, "Native");

            string? path = PortAudioLibrary.Unpack(folder);
            Assert.That(path, Is.EqualTo(Path.Combine(folder, "libportaudio.so")));
            DateTime old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path!, old);
            PortAudioLibrary.Unpack(folder);
            Assert.That(File.GetLastWriteTimeUtc(path!), Is.EqualTo(old), "the same file is not written again");

            IntPtr library = NativeLibrary.Load(path!);
            Assert.That(NativeLibrary.TryGetExport(library, "Pa_Initialize", out _), Is.True);
            NativeLibrary.Free(library);

            long length = new FileInfo(path!).Length;
            File.WriteAllBytes(path!, new byte[] { 1, 2, 3 });
            PortAudioLibrary.Unpack(folder);
            Assert.That(new FileInfo(path!).Length, Is.EqualTo(length), "a damaged file is replaced");
            Assert.That(Directory.GetFiles(folder), Has.Length.EqualTo(1), "nothing else is left in the folder");
        }

        /// <summary>A PortAudio call of the binding uses the unpacked file, and nothing lands beside the program.</summary>
        [Test]
        [Platform("Linux", Reason = "Windows uses the portaudio.dll of the program.")]
        public void TheBinding_UsesTheUnpackedFile()
        {
            // SoundLibraryForTests made the first call, which unpacks the library, before any test ran.
            string beside = Path.Combine(AppContext.BaseDirectory, "libportaudio.so");

            Assert.That(PortAudioSharp.PortAudio.Version, Is.GreaterThan(0));
            Assert.That(File.Exists(Path.Combine(SoundLibraryForTests.Root, "Cache", "Native", "libportaudio.so")), Is.True);
            Assert.That(File.Exists(beside), Is.False);
            Assert.That(File.Exists("libportaudio.so"), Is.False);
        }
    }
}
