//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// A slot that takes streams only gets its file opened by the registry, and the registry must
    /// close it again. Found 2026-10-31 through the Apple II tape slot: after an eject the
    /// <c>.cas</c> file stayed locked until the process ended, because the stream was never closed.
    /// </summary>
    [TestFixture]
    public sealed class StorageSlotRegistryFileTests
    {
        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreRegistryFiles", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, true);
        }

        [Test]
        public void Unmount_ClosesTheFileTheRegistryOpened()
        {
            StorageSlotRegistry registry = NewRegistry(out StreamHolder holder);
            string path = MakeFile("a.img");

            Assert.That(registry.MountFile("slot", 0, path, false), Is.True);
            Stream? opened = holder.Stream;
            Assert.That(opened, Is.Not.Null);
            Assert.That(CanOpenExclusively(path), Is.False, "the mounted file is held open while mounted");

            Assert.That(registry.Unmount("slot", 0), Is.True);
            Assert.That(opened!.CanRead, Is.False, "eject closes the stream");
            Assert.That(CanSoonOpenExclusively(path), Is.True, "eject must let go of the file");
        }

        [Test]
        public void MountingAnotherFile_ClosesTheFirst()
        {
            StorageSlotRegistry registry = NewRegistry(out _);
            string first = MakeFile("first.img");
            string second = MakeFile("second.img");

            Assert.That(registry.MountFile("slot", 0, first, false), Is.True);
            Assert.That(registry.MountFile("slot", 0, second, false), Is.True);

            Assert.That(CanSoonOpenExclusively(first), Is.True, "the replaced media's file is closed");
            Assert.That(CanOpenExclusively(second), Is.False, "the new media's file is held");
            Assert.That(registry.Unmount("slot", 0), Is.True);
        }

        [Test]
        public void FailedMount_LeavesTheMountedFileOpen_AndClosesTheRejectedOne()
        {
            StorageSlotRegistry registry = NewRegistry(out StreamHolder holder);
            string good = MakeFile("good.img");
            string bad = MakeFile("bad.img");

            Assert.That(registry.MountFile("slot", 0, good, false), Is.True);
            holder.Refuse = true;
            Assert.That(registry.MountFile("slot", 0, bad, false), Is.False);

            Assert.That(CanSoonOpenExclusively(bad), Is.True, "the refused file is closed at once");
            Assert.That(CanOpenExclusively(good), Is.False, "the media still in the unit keeps its file");
            Assert.That(registry.Unmount("slot", 0), Is.True);
        }

        [Test]
        public void UnregisterSlot_ClosesItsFiles()
        {
            StorageSlotRegistry registry = NewRegistry(out _);
            string path = MakeFile("a.img");

            Assert.That(registry.MountFile("slot", 0, path, false), Is.True);
            Assert.That(registry.UnregisterSlot("slot"), Is.True);

            Assert.That(CanSoonOpenExclusively(path), Is.True);
        }

        private static StorageSlotRegistry NewRegistry(out StreamHolder holder)
        {
            StorageSlotRegistry registry = new StorageSlotRegistry();
            StreamHolder h = new StreamHolder();
            // A stream-only slot whose handler keeps the stream, as a lazily read block device would.
            registry.RegisterSlot(
                new StorageSlotDescriptor("slot", MachineMediaType.Disks, 1, "test slot", new[] { ".img" }),
                mountHandler: (unit, image, name, readOnly) =>
                {
                    if (h.Refuse)
                    {
                        return false;
                    }
                    h.Stream = image;
                    return true;
                },
                unmountHandler: _ =>
                {
                    h.Stream = null;
                    return true;
                });
            holder = h;
            return registry;
        }

        private string MakeFile(string name)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, new byte[512]);
            return path;
        }

        // A file this new can be held for a moment by the virus scanner, so a file that must be free is
        // asked for again for up to two seconds. One we still hold ourselves stays held.
        private static bool CanSoonOpenExclusively(string path)
        {
            for (long end = Environment.TickCount64 + 2000; ; System.Threading.Thread.Sleep(20))
            {
                if (CanOpenExclusively(path)) return true;
                if (Environment.TickCount64 >= end) return false;
            }
        }

        private static bool CanOpenExclusively(string path)
        {
            try
            {
                using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        private sealed class StreamHolder
        {
            public Stream? Stream;
            public bool Refuse;
        }
    }
}
