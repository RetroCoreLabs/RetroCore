//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The Apple II SCSI Card. Sources: Apple Tech Info Library article 2075, and the card's ROM 341-0437-A.
    /// </summary>
    [TestFixture]
    public class AppleIIScsiCardTests
    {
        private const string RomFile = "341-0437-A.bin";

        private string _folder = null!;

        /// <summary>A folder for the disks of a test.</summary>
        [SetUp]
        public void MakeFolder() => _folder = Directory.CreateTempSubdirectory("apple2-scsi").FullName;

        /// <summary>Takes the folder away again.</summary>
        [TearDown]
        public void RemoveFolder() => Directory.Delete(_folder, recursive: true);

        // A card with a ROM of our own: byte 5 of each bank is the number of the bank.
        private static AppleIIPlusMachine PlugIn()
        {
            byte[] rom = new byte[AppleIIScsiCard.RomSize];
            for (int bank = 0; bank < 16; bank++) rom[bank * 0x400 + 5] = (byte)bank;
            rom[0] = 0xA2;
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            machine.InstallCard(7, new AppleIIScsiCard(rom, machine.Storage, machine.StorageManager));
            return machine;
        }

        /// <summary>One address chooses the 1 KB of RAM at $C800 and the 1 KB of ROM at $CC00.</summary>
        [Test]
        public void TheBanks_AreChosenAtC0FA()
        {
            AppleIIPlusMachine machine = PlugIn();
            Assert.That(machine.Bus.ReadMemory(0xC700), Is.EqualTo(0xA2), "the first page of the ROM is the slot's page");

            for (int bank = 0; bank < 8; bank++)
            {
                machine.Bus.WriteMemory(0xC0FA, (byte)(bank << 4));
                machine.Bus.WriteMemory(0xC812, (byte)(0x40 + bank));
            }
            for (int bank = 0; bank < 16; bank++)
            {
                machine.Bus.WriteMemory(0xC0FA, (byte)(((bank & 7) << 4) | bank));
                Assert.That(machine.Bus.ReadMemory(0xCC05), Is.EqualTo(bank));
                Assert.That(machine.Bus.ReadMemory(0xC812), Is.EqualTo(0x40 + (bank & 7)));
            }
        }

        /// <summary>The registers of the 5380 are at $C0F0, and the switches say that the card has number 7.</summary>
        [Test]
        public void TheRegisters_AreAtC0F0()
        {
            AppleIIPlusMachine machine = PlugIn();

            machine.Bus.WriteMemory(0xC0F3, 0x05);
            Assert.That(machine.Bus.ReadMemory(0xC0F3), Is.EqualTo(0x05), "the target command register of the 5380");
            Assert.That(machine.Bus.ReadMemory(0xC0F9), Is.EqualTo(0x80));
            Assert.That(machine.Bus.ReadMemory(0xC0FE) & 0x80, Is.Zero, "no byte is asked for");

            machine.Bus.WriteMemory(0xC0FB, 0);
            Assert.That(machine.Bus.ReadMemory(0xC0F3), Is.Zero, "the 5380 was reset");
        }

        /// <summary>The hard disks are in the list of drives while the card is in its slot.</summary>
        [Test]
        public void TheDisks_ComeAndGoWithTheCard()
        {
            AppleIIPlusMachine machine = PlugIn();
            string file = Path.Combine(_folder, "disk.hdv");
            File.WriteAllBytes(file, new byte[280 * 512]);

            Assert.That(machine.Storage.MountFile(AppleIIScsiCard.StorageSlot, 0, file, readOnly: false), Is.True);
            Assert.That(machine.Storage.IsMounted(AppleIIScsiCard.StorageSlot, 0), Is.True);
            machine.Slots.Remove(7);
            Assert.That(machine.Storage.MountFile(AppleIIScsiCard.StorageSlot, 0, file, readOnly: false), Is.False);
            using FileStream free = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }

        /// <summary>A file with something before the first block, or half a block, is not a hard disk.</summary>
        [Test]
        public void AFileOfAnotherKind_IsRefused()
        {
            AppleIIPlusMachine machine = PlugIn();
            string file = Path.Combine(_folder, "disk.hdv");
            File.WriteAllBytes(file, new byte[280 * 512 + 64]);

            Assert.That(machine.Storage.MountFile(AppleIIScsiCard.StorageSlot, 0, file, readOnly: false), Is.False);
            Assert.That(machine.Storage.IsMounted(AppleIIScsiCard.StorageSlot, 0), Is.False);
        }

        /// <summary>The real ROM starts ProDOS from a hard disk of 2 MB. A program saved there is in the file.</summary>
        /// <param name="model">The machine.</param>
        [TestCase(typeof(AppleIIPlusMachine))]
        [TestCase(typeof(AppleIIeEnhancedMachine))]
        public void ProDos_StartsFromTheHardDiskAndWritesToIt(Type model)
        {
            string file = MakeHardDisk();
            AppleIIMachine machine = StartBasicFrom(file, model);
            AppleIIBasic.Type(machine, "10 PRINT \"FROM THE DISK\"\rSAVE TEST\r");
            Assert.That(machine.Storage.Unmount(AppleIIScsiCard.StorageSlot, 0), Is.True);

            machine = StartBasicFrom(file, model);
            AppleIIBasic.Type(machine, "RUN TEST\r");

            Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Match("RUN TEST *\n *\n?FROM THE DISK"));
        }

        /// <summary>With no hard disk the computer starts from the floppy in slot 6, as with an empty slot 7.</summary>
        [Test]
        public void WithoutADisk_TheFloppyStarts()
        {
            CheckFiles();
            AppleIIMachine machine = new AppleIIeEnhancedMachine();
            machine.ConfigureFromArgs(new[] { "--slot7=scsi" });
            machine.Cpu.TurboMode = true;
            Assert.That(machine.LoadDisk(File.ReadAllBytes(AppleIIFiles.ProDosDisk), prodosOrder: false), Is.True);
            machine.ColdReset();
            machine.Run(30_000_000);

            Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Contain("S6,D1:/PRODOS.2.4.1"));
        }

        private static void CheckFiles()
        {
            if (!File.Exists(AppleIIFiles.Rom(RomFile))) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Rom(RomFile)));
            if (!File.Exists(AppleIIFiles.ProDosDisk)) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.ProDosDisk));
        }

        private string MakeHardDisk()
        {
            CheckFiles();
            string file = Path.Combine(_folder, "disk.hdv");
            File.WriteAllBytes(file, HardDiskFromFloppy(File.ReadAllBytes(AppleIIFiles.ProDosDisk)));
            return file;
        }

        // The ROM of the ][+ looks for floppy drives only, the byte $3C at $Cn07, so there PR#7 starts the disk.
        private static AppleIIMachine StartBasicFrom(string file, Type model)
        {
            AppleIIMachine machine = (AppleIIMachine)Activator.CreateInstance(model)!;
            machine.ConfigureFromArgs(new[] { "--slot7=scsi" });
            Assert.That(machine.Storage.MountFile(AppleIIScsiCard.StorageSlot, 0, file, readOnly: false), Is.True);
            machine.Cpu.TurboMode = true;
            machine.Run(20_000_000);
            if (machine.Model == AppleIIModel.AppleIIPlus) AppleIIBasic.Type(machine, "PR#7\r");
            machine.Run(20_000_000);
            Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Contain("S7,D1:/PRODOS.2.4.1"));

            const string Down = "\u0015";    // the arrow to the right
            AppleIIBasic.Type(machine, Down + Down + Down + "\r");
            Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Contain("PRODOS BASIC"));
            return machine;
        }

        // The blocks of a ProDOS floppy in their own order, on a volume of 4,096 blocks. ProDOS 8 Technical Reference
        // Manual, appendix B: the size is at $29 of block 2, and the bit map starts at the block that $27 names.
        private static byte[] HardDiskFromFloppy(byte[] floppy)
        {
            const int Blocks = 4096;
            const int FloppyBlocks = 280;
            byte[] disk = new byte[Blocks * 512];
            for (int block = 0; block < FloppyBlocks; block++)
            {
                for (int half = 0; half < 2; half++)
                {
                    int sector = (block % 8) * 2 + half;
                    int inDosOrder = sector is 0 or 15 ? sector : 15 - sector;
                    Array.Copy(floppy, ((block / 8) * 16 + inDosOrder) * 256, disk, block * 512 + half * 256, 256);
                }
            }
            int header = 2 * 512 + 4;
            disk[header + 0x25] = Blocks & 0xFF;
            disk[header + 0x26] = Blocks >> 8;
            int map = (disk[header + 0x23] | (disk[header + 0x24] << 8)) * 512;
            for (int block = FloppyBlocks; block < Blocks; block++) disk[map + block / 8] |= (byte)(0x80 >> (block % 8));
            return disk;
        }
    }
}
