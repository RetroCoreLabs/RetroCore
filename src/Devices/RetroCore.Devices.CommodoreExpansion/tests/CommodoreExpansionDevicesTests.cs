//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Machines.Base;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// What both devices share: making one from an option value, saying what it is, and keeping
    /// its memory in a file.
    /// </summary>
    [TestFixture]
    public class CommodoreExpansionDevicesTests
    {
        private string _folder = null!;

        /// <summary>A folder of its own for the files a test writes.</summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-expansion-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>Removes the folder again.</summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, recursive: true);
        }

        /// <summary>Each option value makes its device with its size.</summary>
        [TestCase("reu1700", typeof(CommodoreReu), 128)]
        [TestCase("reu1764", typeof(CommodoreReu), 256)]
        [TestCase("reu1750", typeof(CommodoreReu), 512)]
        [TestCase("REU1750", typeof(CommodoreReu), 512)]
        [TestCase("georam512", typeof(GeoRam), 512)]
        [TestCase("georam1024", typeof(GeoRam), 1024)]
        [TestCase("georam2048", typeof(GeoRam), 2048)]
        public void Create_MakesTheDeviceTheValueNames(string choice, Type type, int sizeKb)
        {
            CommodoreExpansionRam? device = CommodoreExpansionDevices.Create(choice);
            Assert.That(device, Is.Not.Null);
            Assert.That(device, Is.InstanceOf(type));
            Assert.That(device!.MemorySize, Is.EqualTo(sizeKb * 1024));
        }

        /// <summary>"none" is the empty port; an unknown value is refused with the list of values.</summary>
        [Test]
        public void Create_NoneIsNoDevice_AndAnUnknownValueIsRefused()
        {
            Assert.That(CommodoreExpansionDevices.Create("none"), Is.Null);
            ArgumentException? error = Assert.Throws<ArgumentException>(() => CommodoreExpansionDevices.Create("reu9000"));
            Assert.That(error!.Message, Does.Contain("reu9000"));
            Assert.That(error.Message, Does.Contain("georam512"));
        }

        /// <summary>Every value in the option's list can be made, and each has a label, in the same order.</summary>
        [Test]
        public void OptionValues_AllWork_AndHaveALabelEach()
        {
            string[] values = CommodoreExpansionDevices.OptionValues.Split('|');
            string[] labels = CommodoreExpansionDevices.OptionValueLabels.Split('|');
            Assert.That(labels.Length, Is.EqualTo(values.Length));
            for (int i = 0; i < values.Length; i++)
            {
                Assert.DoesNotThrow(() => CommodoreExpansionDevices.Create(values[i]), values[i]);
                Assert.That(labels[i], Does.StartWith(values[i] + "="), "label " + i + " is for value " + values[i]);
                Assert.That(labels[i].Length, Is.GreaterThan(values[i].Length + 1), "label " + i + " is not empty");
            }
        }

        /// <summary>A device says what it is, how much memory it has and where its registers are.</summary>
        [Test]
        public void Describe_ListsKindSizeAndRegisters()
        {
            List<CartridgeDetail> reu = new List<CartridgeDetail>();
            new CommodoreReu(CommodoreReuModel.Reu1764).Describe(reu);
            Assert.That(Find(reu, "Device"), Is.EqualTo("Commodore 1764 RAM Expansion Unit"));
            Assert.That(Find(reu, "Memory"), Is.EqualTo("256 KB"));
            Assert.That(Find(reu, "Banks"), Is.EqualTo("4 of 64 KB"));
            Assert.That(Find(reu, "Registers"), Is.EqualTo("$DF00-$DF0A"));

            List<CartridgeDetail> geo = new List<CartridgeDetail>();
            geo.Add(new CartridgeDetail("Port", "expansion"));
            new GeoRam(1024).Describe(geo);
            Assert.That(geo[0].Label, Is.EqualTo("Port"), "rows already in the list stay");
            Assert.That(Find(geo, "Device"), Is.EqualTo("geoRAM 1024 KB"));
            Assert.That(Find(geo, "Memory"), Is.EqualTo("1024 KB"));
            Assert.That(Find(geo, "Blocks"), Is.EqualTo("64 of 16 KB"));
            Assert.That(Find(geo, "Window"), Is.EqualTo("$DE00-$DEFF"));

            Assert.That(new CommodoreReu(CommodoreReuModel.Reu1700).Name, Is.EqualTo("Commodore 1700 RAM Expansion Unit"));
            Assert.That(new CommodoreReu().Name, Is.EqualTo("Commodore 1750 RAM Expansion Unit"));
        }

        /// <summary>The memory saved to a file comes back byte for byte in another device of the same size.</summary>
        [Test]
        public void SaveMemory_ThenLoadMemory_BringsEveryByteBack()
        {
            string path = Path.Combine(_folder, "reu.bin");
            CommodoreReu first = new CommodoreReu(CommodoreReuModel.Reu1750);
            for (int i = 0; i < first.MemorySize; i++)
            {
                first.Memory[i] = (byte)((i * 13) ^ (i >> 9));
            }
            first.SaveMemory(path);
            Assert.That(new FileInfo(path).Length, Is.EqualTo(512 * 1024));

            CommodoreReu second = new CommodoreReu(CommodoreReuModel.Reu1750);
            second.LoadMemory(path);
            Assert.That(second.Memory.SequenceEqual(first.Memory), Is.True);
        }

        /// <summary>
        /// A file that is not exactly as long as the memory is refused, shorter or longer, the
        /// message names the file and both lengths, and the memory is left as it was.
        /// </summary>
        [Test]
        public void LoadMemory_AFileOfAnotherLength_IsRefused_AndNothingChanges()
        {
            GeoRam ram = new GeoRam();
            ram.Memory.Fill(0xEE);

            string small = Path.Combine(_folder, "small.bin");
            File.WriteAllBytes(small, new byte[] { 1, 2, 3 });
            ArgumentException? tooShort = Assert.Throws<ArgumentException>(() => ram.LoadMemory(small));
            Assert.That(tooShort!.Message, Does.Contain("small.bin"));
            Assert.That(tooShort.Message, Does.Contain("3 bytes"));
            Assert.That(tooShort.Message, Does.Contain((512 * 1024).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(ram.Memory[0], Is.EqualTo(0xEE), "the memory was left as it was after the short file");
            Assert.That(ram.Memory[3], Is.EqualTo(0xEE), "nothing was filled up after the short file");

            string big = Path.Combine(_folder, "big.bin");
            File.WriteAllBytes(big, new byte[(512 * 1024) + 1]);
            ArgumentException? tooLong = Assert.Throws<ArgumentException>(() => ram.LoadMemory(big));
            Assert.That(tooLong!.Message, Does.Contain("big.bin"));
            Assert.That(ram.Memory[0], Is.EqualTo(0xEE), "the memory was left as it was after the long file");
        }

        /// <summary>
        /// The memory file of a machine: with no file named nothing is read or written; with a
        /// file named, a device's memory is written when it leaves and a new device of the
        /// same size gets every byte back.
        /// </summary>
        [Test]
        public void MemoryFile_SaveThenLoad_BringsEveryByteBack_AndWithNoFileNothingIsWritten()
        {
            string path = Path.Combine(_folder, "kept.reu");
            CommodoreExpansionMemoryFile file = new CommodoreExpansionMemoryFile();
            CommodoreReu first = new CommodoreReu(CommodoreReuModel.Reu1750);
            for (int i = 0; i < first.MemorySize; i++)
            {
                first.Memory[i] = (byte)((i * 7) ^ (i >> 11));
            }

            Assert.That(file.Path, Is.EqualTo(""), "no file is named at the start");
            Assert.That(file.Save(first), Is.False, "no file named: nothing written");
            Assert.That(file.Load(first), Is.False, "no file named: nothing read");
            Assert.That(Directory.GetFiles(_folder).Length, Is.EqualTo(0), "the folder is still empty");

            // The file does not exist yet: the device keeps its memory and no error is raised.
            byte before = first.Memory[12345];
            Assert.That(before, Is.Not.EqualTo(0), "the byte looked at is not zero, so a cleared memory would show");
            file.Change(path, null, first);
            Assert.That(file.Path, Is.EqualTo(path));
            Assert.That(File.Exists(path), Is.False, "naming a file does not make it");
            Assert.That(first.Memory[12345], Is.EqualTo(before), "the memory is untouched");

            Assert.That(file.Save(first), Is.True, "the device leaves: its memory is written");
            Assert.That(new FileInfo(path).Length, Is.EqualTo(512 * 1024));

            CommodoreReu second = new CommodoreReu(CommodoreReuModel.Reu1750);
            Assert.That(file.Load(second), Is.True, "the next device is read from the file");
            Assert.That(second.Memory.SequenceEqual(first.Memory), Is.True);

            // Not a device with memory, and an empty port: passed over.
            Assert.That(file.Save(null), Is.False);
            Assert.That(file.Load(null), Is.False);
        }

        /// <summary>
        /// A file of the wrong length is refused with a message naming it, the file is left
        /// byte for byte as it was, the device keeps its memory, and the file named before
        /// stays in force (so a later write does not go over the refused file).
        /// </summary>
        [Test]
        public void MemoryFile_AFileOfTheWrongLength_IsRefused_AndIsNotWrittenOver()
        {
            string good = Path.Combine(_folder, "good.reu");
            string wrong = Path.Combine(_folder, "wrong.reu");
            byte[] wrongBytes = new byte[256 * 1024];      // a 1764's worth, offered to a 1750
            wrongBytes[0] = 0x64;
            File.WriteAllBytes(wrong, wrongBytes);

            CommodoreExpansionMemoryFile file = new CommodoreExpansionMemoryFile();
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            reu.Memory.Fill(0xA5);
            file.Change(good, null, reu);

            ArgumentException? error = Assert.Throws<ArgumentException>(() => file.Change(wrong, reu, reu));
            Assert.That(error!.Message, Does.Contain("wrong.reu"));
            Assert.That(error.Message, Does.Contain((256 * 1024).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(error.Message, Does.Contain((512 * 1024).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(file.Path, Is.EqualTo(good), "the file named before stays in force");
            Assert.That(reu.Memory[0], Is.EqualTo(0xA5), "the device keeps its memory");
            Assert.That(reu.Memory[reu.MemorySize - 1], Is.EqualTo(0xA5));

            Assert.That(file.Save(reu), Is.True);
            Assert.That(File.ReadAllBytes(wrong).AsSpan().SequenceEqual(wrongBytes), Is.True, "the refused file is as it was");
            Assert.That(new FileInfo(good).Length, Is.EqualTo(512 * 1024), "the write went to the file named before");
        }

        /// <summary>
        /// Naming another file writes the present device to the file named before and reads
        /// the device that follows from the new one; naming none stops the keeping.
        /// </summary>
        [Test]
        public void MemoryFile_Change_WritesTheOldFile_ReadsTheNewOne_AndNoneStopsIt()
        {
            string a = Path.Combine(_folder, "a.georam");
            string b = Path.Combine(_folder, "b.georam");
            byte[] bBytes = new byte[512 * 1024];
            bBytes[77] = 0x77;
            File.WriteAllBytes(b, bBytes);

            CommodoreExpansionMemoryFile file = new CommodoreExpansionMemoryFile();
            GeoRam ram = new GeoRam();
            ram.Memory[5] = 0x55;
            file.Change(a, null, ram);

            file.Change(b, ram, ram);
            Assert.That(File.ReadAllBytes(a)[5], Is.EqualTo(0x55), "the memory went to the file named before");
            Assert.That(ram.Memory[77], Is.EqualTo(0x77), "the memory now is the new file's");
            Assert.That(ram.Memory[5], Is.EqualTo(0), "and nothing of the old memory is left");

            ram.Memory[77] = 0x11;
            file.Change("", ram, ram);
            Assert.That(file.Path, Is.EqualTo(""));
            Assert.That(File.ReadAllBytes(b)[77], Is.EqualTo(0x11), "the memory went to b before the keeping stopped");
            ram.Memory[77] = 0x22;
            Assert.That(file.Save(ram), Is.False, "no file named any more");
            Assert.That(File.ReadAllBytes(b)[77], Is.EqualTo(0x11), "b is not written after that");
        }

        /// <summary>ClearMemory sets every byte to zero.</summary>
        [Test]
        public void ClearMemory_ZeroesEverything()
        {
            GeoRam ram = new GeoRam();
            ram.Memory.Fill(0x55);
            ram.ClearMemory();
            Assert.That(ram.Memory.IndexOfAnyExcept((byte)0), Is.EqualTo(-1));
        }

        private static string? Find(List<CartridgeDetail> details, string label)
        {
            for (int i = 0; i < details.Count; i++)
            {
                if (details[i].Label == label)
                {
                    return details[i].Value;
                }
            }
            return null;
        }
    }
}
