//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using RetroCore.Desktop.Hosting;
using RetroCore.Hosting.Drop;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Covers the pure drag-and-drop classifier: an extension is routed to the right action using a
    /// real machine's declared cartridge + storage-slot metadata. Paths are fake — the classifier
    /// never touches the filesystem.
    /// </summary>
    [TestFixture]
    public sealed class DropClassifierTests
    {
        // Every host a test makes. A host runs its machine on its own thread until Shutdown, so a
        // host left running keeps a machine going for the rest of the test run: on 2026-11-23 the
        // ten machines this kind of test left behind starved the Sun-4c start-up tests that ran
        // after them (no instructions in 10 s, the SS1+ PROM stuck at its keyboard reset).
        private readonly System.Collections.Generic.List<RetroCoreHost> _hosts = new System.Collections.Generic.List<RetroCoreHost>();

        /// <summary>Shuts down every host the test made.</summary>
        [TearDown]
        public void ShutDownTheHosts()
        {
            for (int i = 0; i < _hosts.Count; i++)
            {
                _hosts[i].Shutdown();
            }
            _hosts.Clear();
        }

        // Makes a host and remembers it, so the teardown shuts it down.
        private RetroCoreHost NewTrackedHost()
        {
            RetroCoreHost host = new RetroCoreHost();
            _hosts.Add(host);
            return host;
        }

        /// <summary>
        /// Boots a Dragon 64 (declares cartridge + disk + tape slots) for classification.
        /// </summary>
        /// <returns>
        /// The booted machine.
        /// </returns>
        private MachineBase BootDragon()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("dragon64");
            MachineBase? machine = host.Engine.CurrentMachine;
            Assert.That(machine, Is.Not.Null, "dragon64 should attach (slots register regardless of ROM presence)");
            return machine!;
        }

        /// <summary>
        /// A disk image resolves to a disk mount on a disk slot.
        /// </summary>
        [Test]
        public void Disk_image_classifies_as_mount_disk()
        {
            MachineBase machine = BootDragon();
            DropAction action = DropClassifier.Classify(machine, @"C:\games\elite.dsk");

            Assert.That(action.Kind, Is.EqualTo(DropActionKind.MountDisk));
            Assert.That(action.SlotId, Is.Not.Empty);
            Assert.That(action.Unit, Is.GreaterThanOrEqualTo(0));
        }

        /// <summary>
        /// A cassette image resolves to a tape load.
        /// </summary>
        [Test]
        public void Cassette_classifies_as_mount_tape()
        {
            MachineBase machine = BootDragon();
            DropAction action = DropClassifier.Classify(machine, @"C:\games\game.cas");

            Assert.That(action.Kind, Is.EqualTo(DropActionKind.MountTape));
        }

        /// <summary>
        /// A ZX Spectrum <c>.tap</c> resolves to a Program load (it is in the ZX's
        /// IProgramLoadable.ProgramFileExtensions). The cassette is a CHARACTER device,
        /// not a block-storage slot, so there is no Tapes slot to mount; instead
        /// LoadProgramFile sees the path and routes <c>.tap</c> to InsertTape (the cassette
        /// character device + streaming codec) while snapshots go to the snapshot loader.
        /// </summary>
        [Test]
        public void ZXSpectrum_tap_classifies_as_program_routed_to_tape()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("zxspectrum");
            MachineBase? machine = host.Engine.CurrentMachine;
            if (machine == null) Assert.Ignore("zxspectrum did not attach (ROM/host unavailable in this environment).");

            DropAction action = DropClassifier.Classify(machine!, @"C:\games\manic.tap");

            Assert.That(action.Kind, Is.EqualTo(DropActionKind.Program),
                ".tap is a Program-extension drop; LoadProgramFile routes it to InsertTape");
        }

        /// <summary>
        /// A cartridge image resolves to a cartridge insert (case-insensitive extension).
        /// </summary>
        [Test]
        public void Cartridge_classifies_as_cartridge()
        {
            MachineBase machine = BootDragon();
            DropAction action = DropClassifier.Classify(machine, @"C:\carts\DUNGEON.ROM");

            Assert.That(action.Kind, Is.EqualTo(DropActionKind.Cartridge));
        }

        /// <summary>
        /// A plain text file routes to the keyboard queue.
        /// </summary>
        [Test]
        public void Text_file_classifies_as_keyboard()
        {
            MachineBase machine = BootDragon();
            DropAction action = DropClassifier.Classify(machine, @"C:\listings\hello.txt");

            Assert.That(action.Kind, Is.EqualTo(DropActionKind.KeyboardText));
        }

        /// <summary>
        /// An unknown extension is reported as unhandled (not silently dropped).
        /// </summary>
        [Test]
        public void Unknown_extension_is_unhandled()
        {
            MachineBase machine = BootDragon();
            DropAction action = DropClassifier.Classify(machine, @"C:\stuff\photo.jpeg");

            Assert.That(action.Kind, Is.EqualTo(DropActionKind.Unhandled));
            Assert.That(action.Message, Does.Contain("jpeg"));
        }

        /// <summary>
        /// Apple II now declares a Disk II slot, so a .dsk drop classifies as a disk mount.
        /// </summary>
        [Test]
        public void AppleII_disk_classifies_as_mount_disk()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("appleiiplus");
            MachineBase? machine = host.Engine.CurrentMachine;
            Assert.That(machine, Is.Not.Null);

            DropAction action = DropClassifier.Classify(machine, @"C:\games\lode-runner.dsk");
            Assert.That(action.Kind, Is.EqualTo(DropActionKind.MountDisk));
            Assert.That(action.SlotId, Is.EqualTo("disk"));
        }

        /// <summary>
        /// Mac Classic now declares a Sony floppy slot, so a .dsk drop classifies as a disk mount.
        /// </summary>
        [Test]
        public void MacClassic_disk_classifies_as_mount_disk()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("macclassic");
            MachineBase? machine = host.Engine.CurrentMachine;
            Assert.That(machine, Is.Not.Null);

            DropAction action = DropClassifier.Classify(machine, @"C:\disks\system6.dsk");
            Assert.That(action.Kind, Is.EqualTo(DropActionKind.MountDisk));
            Assert.That(action.SlotId, Is.EqualTo("floppy"));
        }

        /// <summary>
        /// A large .img on a SCSI-capable Mac (Plus/SE) classifies as a hard-disk
        /// mount on the "scsi" slot. .img collides with the floppy slot, so the
        /// classifier routes by size — above 1.44 MB is a hard disk.
        /// </summary>
        [Test]
        public void MacClassic_largeImg_classifies_as_mount_hard_disk()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("macclassic");
            MachineBase? machine = host.Engine.CurrentMachine;
            Assert.That(machine, Is.Not.Null);

            // 40 MB image → hard disk (explicit size keeps the test file-free).
            DropAction action = DropClassifier.Classify(machine, @"C:\hd\macdisk.img", 40L * 1024 * 1024);
            Assert.Multiple(() =>
            {
                Assert.That(action.Kind, Is.EqualTo(DropActionKind.MountHardDisk));
                Assert.That(action.SlotId, Is.EqualTo("scsi"));
            });
        }

        /// <summary>
        /// A small .img (an 800K System floppy) on a Mac Plus classifies as a
        /// floppy mount — at or below 1.44 MB the size-based router picks the
        /// floppy slot so a dropped System disk boots.
        /// </summary>
        [Test]
        public void MacClassic_smallImg_classifies_as_mount_disk()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("macclassic");
            MachineBase? machine = host.Engine.CurrentMachine;
            Assert.That(machine, Is.Not.Null);

            // 800K System floppy image → floppy slot.
            DropAction action = DropClassifier.Classify(machine, @"C:\disks\SystemTools.img", 800L * 1024);
            Assert.Multiple(() =>
            {
                Assert.That(action.Kind, Is.EqualTo(DropActionKind.MountDisk));
                Assert.That(action.SlotId, Is.EqualTo("floppy"));
            });
        }

        /// <summary>
        /// A .hfv hard-disk image classifies as a hard-disk mount on "scsi"
        /// regardless of size (.hfv is hard-disk-only).
        /// </summary>
        [Test]
        public void MacClassic_hfv_classifies_as_mount_hard_disk()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("macclassic");
            MachineBase? machine = host.Engine.CurrentMachine;
            Assert.That(machine, Is.Not.Null);

            DropAction action = DropClassifier.Classify(machine, @"C:\hd\system.hfv");
            Assert.Multiple(() =>
            {
                Assert.That(action.Kind, Is.EqualTo(DropActionKind.MountHardDisk));
                Assert.That(action.SlotId, Is.EqualTo("scsi"));
            });
        }

        /// <summary>
        /// A C64 .prg drop classifies as a Program load (the machine implements
        /// <see cref="IProgramLoadable"/> and declares .prg).
        /// </summary>
        [Test]
        public void C64_prg_classifies_as_program()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("c64");
            MachineBase? machine = host.Engine.CurrentMachine;
            Assert.That(machine, Is.Not.Null);

            DropAction action = DropClassifier.Classify(machine, @"C:\games\boulderdash.prg");
            Assert.That(action.Kind, Is.EqualTo(DropActionKind.Program));
        }

        /// <summary>A C64 PC64 <c>.p00</c> container drop classifies as a Program load.</summary>
        [Test]
        public void C64_p00_classifies_as_program()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("c64");
            MachineBase? machine = host.Engine.CurrentMachine;
            Assert.That(machine, Is.Not.Null);

            DropAction action = DropClassifier.Classify(machine, @"C:\games\zork.p00");
            Assert.That(action.Kind, Is.EqualTo(DropActionKind.Program));
        }

        /// <summary>
        /// A C64 .d64 drop classifies as a disk mount on the "drive" slot (the C64 now
        /// exposes <see cref="RetroCore.Abstractions.Storage.IStorageMountable"/>),
        /// while .prg still wins as a program (program is matched before storage).
        /// </summary>
        [Test]
        public void C64_d64_classifies_as_mount_disk()
        {
            RetroCoreHost host = NewTrackedHost();
            host.BootMachine("c64");
            MachineBase? machine = host.Engine.CurrentMachine;
            Assert.That(machine, Is.Not.Null);

            DropAction action = DropClassifier.Classify(machine, @"C:\disks\elite.d64");
            Assert.Multiple(() =>
            {
                Assert.That(action.Kind, Is.EqualTo(DropActionKind.MountDisk));
                Assert.That(action.SlotId, Is.EqualTo("drive"));
            });
        }

        /// <summary>
        /// A null machine is unhandled, never throwing.
        /// </summary>
        [Test]
        public void No_machine_is_unhandled()
        {
            DropAction action = DropClassifier.Classify(null, @"C:\games\elite.dsk");
            Assert.That(action.Kind, Is.EqualTo(DropActionKind.Unhandled));
        }
    }
}
