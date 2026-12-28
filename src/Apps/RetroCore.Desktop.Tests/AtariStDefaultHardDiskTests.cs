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
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Machines.AtariST;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The Atari ST's own hard disk, drive C:, which the host puts in when the machine is started.
    /// </summary>
    /// <remarks>
    /// The disk is made here, in a data folder of the test's own: the user's disk is never opened.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class AtariStDefaultHardDiskTests
    {
        private const string Slot = "acsi0";
        private const int Position = 8192;

        private string _root = string.Empty;
        private string _disk = string.Empty;
        private RetroCorePaths.FoldersScope? _folders;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "atari-c-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _folders = RetroCorePaths.UseFoldersUntilDisposed(_root, _root);
            string folder = Path.Combine(RetroCorePaths.GetMachineHome(typeof(AtariSTMachine)), "HardDisks");
            Directory.CreateDirectory(folder);
            _disk = Path.Combine(folder, "sdcard-acsi.img");
            File.WriteAllBytes(_disk, new byte[1024 * 1024]);
        }

        [TearDown]
        public void TearDown()
        {
            _folders!.Dispose();
            Directory.Delete(_root, recursive: true);
        }

        /// <summary>What a program saves is on the disk when the machine is started again.</summary>
        [TestCase(typeof(AtariSTMachine))]
        [TestCase(typeof(AtariMegaSTMachine))]
        public void WhatIsSaved_IsThereAfterARestart(Type model)
        {
            byte[] sector = Sector();
            MachineSession session = Start(model);
            AtariSTMachine first = (AtariSTMachine)session.Current!;
            Assert.That(first.IsMounted(Slot, 0), Is.True);
            first.StorageManager.WriteBlock(Slot, 0, Position, sector);

            session.Switch(session.CurrentEntry!);

            AtariSTMachine second = (AtariSTMachine)session.Current!;
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(second.StorageManager.ReadBlock(Slot, 0, Position, sector.Length), Is.EqualTo(sector));
            Assert.That(second.StorageManager.GetDeviceInfo(Slot, 0)!.IsReadOnly, Is.False);
            Assert.That(second.MountNote(Slot, 0), Is.Null);

            session.Detach();
            Assert.That(File.ReadAllBytes(_disk).AsSpan(Position, sector.Length).ToArray(), Is.EqualTo(sector));
        }

        /// <summary>
        /// A second machine gets the disk write-protected and the user is told; its programs get an error.
        /// </summary>
        [Test]
        public void DiskInUse_IsWriteProtected_AndTheUserIsTold()
        {
            MachineSession one = Start(typeof(AtariSTMachine));
            MachineSession two = Start(typeof(AtariMegaSTMachine));
            AtariSTMachine machine = (AtariSTMachine)two.Current!;

            Assert.That(machine.IsMounted(Slot, 0), Is.True);
            Assert.That(machine.StorageManager.GetDeviceInfo(Slot, 0)!.IsReadOnly, Is.True);
            Assert.That(machine.MountNote(Slot, 0), Does.Contain("in use").And.Contain("write-protected"));
            Assert.That(machine.Acsi.Execute(new byte[] { 0x0A, 0, 0, 5, 1, 0 }, 6), Is.EqualTo(2), "WRITE: check condition");
            Assert.That(machine.Acsi.Execute(new byte[] { 0x08, 0, 0, 5, 1, 0 }, 6), Is.Zero, "READ goes well");

            one.Detach();
            Assert.That(machine.MountFile(Slot, 0, _disk, false), Is.True, "free again: the user can mount it");
            Assert.That(machine.StorageManager.GetDeviceInfo(Slot, 0)!.IsReadOnly, Is.False);
            Assert.That(machine.MountNote(Slot, 0), Is.Null);
            two.Detach();
        }

        /// <summary>A machine that is only made, as a test does, leaves the user's disk alone.</summary>
        [Test]
        public void MachineThatIsOnlyMade_DoesNotOpenTheDisk()
        {
            Assert.That(new AtariSTMachine().IsMounted(Slot, 0), Is.False);
            Assert.That(new AtariMegaSTMachine().IsMounted(Slot, 0), Is.False);
        }

        private static MachineSession Start(Type model)
        {
            MachineSession session = new MachineSession(_ => Activator.CreateInstance(model)!);
            session.Attach(new MachineCatalogueEntry
            {
                Id = "atari-test",
                DisplayName = "Atari",
                AssemblyPath = "test.dll",
                MachineTypeFullName = model.FullName!,
            });
            return session;
        }

        private static byte[] Sector()
        {
            byte[] sector = new byte[512];
            for (int i = 0; i < sector.Length; i++) sector[i] = (byte)(i * 7 + 1);
            return sector;
        }
    }
}
