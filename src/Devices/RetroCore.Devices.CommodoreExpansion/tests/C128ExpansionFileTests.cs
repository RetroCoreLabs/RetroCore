//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Machines.C128;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// The Commodore 128's <c>expansion-file</c> option: the memory of the REU or geoRAM is
    /// read from the named file when the device goes into the port and written back when the
    /// device is taken out or the machine closes. No ROM is needed; the tests look at the
    /// device's memory and at the file.
    /// </summary>
    [TestFixture]
    public class C128ExpansionFileTests
    {
        private const int Kb512 = 512 * 1024;

        private string _folder = null!;

        /// <summary>A folder of its own for the files a test writes.</summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-expansion-file-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>Removes the folder again.</summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, recursive: true);
        }

        private static CommodoreExpansionRam Ram(C128Machine c128)
        {
            Assert.That(c128.ExpansionDevice, Is.InstanceOf<CommodoreExpansionRam>(), "a REU or geoRAM is in the port");
            return (CommodoreExpansionRam)c128.ExpansionDevice!;
        }

        /// <summary>
        /// Without the option the machine is as before: no file is named, and closing a
        /// machine with a 1750 writes nothing.
        /// </summary>
        [Test]
        public void WithoutTheOption_NoFileIsNamed_AndClosingWritesNothing()
        {
            string before = Directory.GetCurrentDirectory();
            Directory.SetCurrentDirectory(_folder);      // a stray relative file would land here
            try
            {
                using (C128Machine c128 = new C128Machine(c64Rom: null))
                {
                    c128.ConfigureFromArgs(new[] { "--expansion=reu1750" });
                    Assert.That(c128.ExpansionFile, Is.EqualTo(""));
                    Ram(c128).Memory[100] = 0x42;
                    c128.ConfigureFromArgs(new[] { "--expansion=none" });
                    c128.ConfigureFromArgs(new[] { "--expansion=reu1750" });
                    Assert.That(Ram(c128).Memory[100], Is.EqualTo(0), "a new device has empty memory, as before");
                }
            }
            finally
            {
                Directory.SetCurrentDirectory(before);
            }
            Assert.That(Directory.GetFileSystemEntries(_folder).Length, Is.EqualTo(0), "nothing was written");
        }

        /// <summary>
        /// The memory is written when the machine closes, and a new machine with the same file
        /// has every byte again. The two switches may come in either order.
        /// </summary>
        /// <param name="fileFirst">Whether <c>--expansion-file</c> comes before <c>--expansion</c>.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void TheMemoryIsWrittenAtTheClose_AndTheNextMachineHasItAgain(bool fileFirst)
        {
            string path = Path.Combine(_folder, "ramdisk.reu");
            string[] args = fileFirst
                ? new[] { "--expansion-file=" + path, "--expansion=reu1750" }
                : new[] { "--expansion=reu1750", "--expansion-file=" + path };

            using (C128Machine first = new C128Machine(c64Rom: null))
            {
                first.ConfigureFromArgs(args);
                Assert.That(first.ExpansionFile, Is.EqualTo(path));
                Assert.That(File.Exists(path), Is.False, "the file is not made before the first write");
                CommodoreExpansionRam ram = Ram(first);
                for (int i = 0; i < ram.MemorySize; i++)
                {
                    ram.Memory[i] = (byte)((i * 31) ^ (i >> 8));
                }
            }
            Assert.That(new FileInfo(path).Length, Is.EqualTo(Kb512), "the close wrote the whole memory");

            using (C128Machine second = new C128Machine(c64Rom: null))
            {
                second.ConfigureFromArgs(args);
                CommodoreExpansionRam ram = Ram(second);
                int wrong = -1;
                for (int i = 0; i < ram.MemorySize && wrong < 0; i++)
                {
                    if (ram.Memory[i] != (byte)((i * 31) ^ (i >> 8)))
                    {
                        wrong = i;
                    }
                }
                Assert.That(wrong, Is.EqualTo(-1), "first byte that differs from what the first machine held");
            }
        }

        /// <summary>
        /// Taking the device out writes its memory, through the option and through
        /// <see cref="C128Machine.AttachExpansionDevice"/>; a device put in after that is read
        /// from the file.
        /// </summary>
        [Test]
        public void TakingTheDeviceOut_WritesTheFile_AndTheNextDeviceIsReadFromIt()
        {
            string path = Path.Combine(_folder, "kept.georam");
            using C128Machine c128 = new C128Machine(c64Rom: null);
            c128.ConfigureFromArgs(new[] { "--expansion=georam512", "--expansion-file=" + path });
            Ram(c128).Memory[4321] = 0x99;

            c128.ConfigureFromArgs(new[] { "--expansion=none" });
            Assert.That(c128.ExpansionDevice, Is.Null);
            Assert.That(File.ReadAllBytes(path)[4321], Is.EqualTo(0x99), "the option's take-out wrote the memory");

            GeoRam next = new GeoRam();
            c128.AttachExpansionDevice(next);
            Assert.That(next.Memory[4321], Is.EqualTo(0x99), "the device put in is read from the file");

            next.Memory[4321] = 0x77;
            c128.AttachExpansionDevice(null);
            Assert.That(File.ReadAllBytes(path)[4321], Is.EqualTo(0x77), "the direct take-out wrote the memory");
        }

        /// <summary>
        /// A file of the wrong length is refused with a message that names it and both lengths;
        /// the port holds what it held, and the file is byte for byte as it was, also after the
        /// machine closes.
        /// </summary>
        [Test]
        public void AFileOfTheWrongLength_IsRefused_ThePortIsLeftAsItWas_AndTheFileIsNotTouched()
        {
            string path = Path.Combine(_folder, "from-a-1764.reu");
            byte[] bytes = new byte[256 * 1024];
            bytes[9] = 0x64;
            File.WriteAllBytes(path, bytes);

            using (C128Machine c128 = new C128Machine(c64Rom: null))
            {
                ArgumentException? error = Assert.Throws<ArgumentException>(
                    () => c128.ConfigureFromArgs(new[] { "--expansion=reu1750", "--expansion-file=" + path }));
                Assert.That(error!.Message, Does.Contain("from-a-1764.reu"));
                Assert.That(error.Message, Does.Contain("262144"));
                Assert.That(error.Message, Does.Contain("524288"));
                Assert.That(c128.ExpansionDevice, Is.Null, "the port is still empty");
                Assert.That(c128.ExpansionFile, Is.EqualTo(""), "the refused file is not named");

                // The same with a device already there: it stays, with its memory.
                c128.ConfigureFromArgs(new[] { "--expansion=reu1750" });
                Ram(c128).Memory[9] = 0x50;
                Assert.Throws<ArgumentException>(() => c128.ConfigureFromArgs(new[] { "--expansion-file=" + path }));
                Assert.That(Ram(c128).Memory[9], Is.EqualTo(0x50), "the device keeps its memory");
                Assert.That(c128.ExpansionFile, Is.EqualTo(""));
            }
            Assert.That(File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes), Is.True, "the refused file is as it was after the close");
        }

        /// <summary>
        /// Another device and another file in one call, in either order: the device that
        /// leaves goes to the file named before, and the new device is not read from that file
        /// (which has another length) but from the new one.
        /// </summary>
        /// <param name="fileFirst">Whether <c>--expansion-file</c> comes before <c>--expansion</c>.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void AnotherDeviceAndAnotherFileInOneCall_EachDeviceGetsItsOwnFile(bool fileFirst)
        {
            string reuFile = Path.Combine(_folder, "a.reu");
            string geoFile = Path.Combine(_folder, "b.georam");
            byte[] geoBytes = new byte[1024 * 1024];
            geoBytes[70000] = 0x70;
            File.WriteAllBytes(geoFile, geoBytes);

            using C128Machine c128 = new C128Machine(c64Rom: null);
            c128.ConfigureFromArgs(new[] { "--expansion=reu1750", "--expansion-file=" + reuFile });
            Ram(c128).Memory[3] = 0x33;

            string[] change = fileFirst
                ? new[] { "--expansion-file=" + geoFile, "--expansion=georam1024" }
                : new[] { "--expansion=georam1024", "--expansion-file=" + geoFile };
            c128.ConfigureFromArgs(change);

            Assert.That(new FileInfo(reuFile).Length, Is.EqualTo(Kb512), "the 1750 went to its own file");
            Assert.That(File.ReadAllBytes(reuFile)[3], Is.EqualTo(0x33));
            Assert.That(Ram(c128).MemorySize, Is.EqualTo(1024 * 1024));
            Assert.That(Ram(c128).Memory[70000], Is.EqualTo(0x70), "the geoRAM was read from its own file");
            Assert.That(c128.ExpansionFile, Is.EqualTo(geoFile));
        }
    }
}
