//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The CMD HD disk file: sizes of the four models, making a blank one, and reads and
    /// writes that stay on the disk. Files are made in a folder of the test's own under the
    /// test work folder and removed after.
    /// </summary>
    [TestFixture]
    public class CmdHdDiskImageTests
    {
        private string _folder = string.Empty;

        [SetUp]
        public void MakeFolder()
        {
            _folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "cmdhd-image-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void RemoveFolder()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>
        /// Manual, Appendix I: the four models hold "more than" 20, 40, 100 and 200 million
        /// bytes. The size used is the first whole number of 512-byte sectors above that.
        /// </summary>
        [TestCase(CmdHdModel.Hd20, 20_000_000L, 39_063L)]
        [TestCase(CmdHdModel.Hd40, 40_000_000L, 78_126L)]
        [TestCase(CmdHdModel.Hd100, 100_000_000L, 195_313L)]
        [TestCase(CmdHdModel.Hd200, 200_000_000L, 390_626L)]
        public void ModelSize_IsTheFirstSectorCountAboveTheManualsFigure(CmdHdModel model, long moreThanBytes, long sectors)
        {
            Assert.That(CmdHdDiskImage.SectorsOf(model), Is.EqualTo(sectors));
            Assert.That(CmdHdDiskImage.BytesOf(model), Is.GreaterThan(moreThanBytes));
            Assert.That(CmdHdDiskImage.BytesOf(model) - CmdHdDiskImage.SectorSize, Is.LessThanOrEqualTo(moreThanBytes),
                "one sector less would not be more than the manual's figure");
        }

        /// <summary>A blank disk file has the model's size and every byte 0.</summary>
        [Test]
        public void CreateBlank_MakesAFileOfTheModelsSize_AllZero()
        {
            string path = Path.Combine(_folder, "blank" + CmdHdDiskImage.FileExtension);

            CmdHdDiskImage.CreateBlank(path, CmdHdModel.Hd20);

            Assert.That(new FileInfo(path).Length, Is.EqualTo(39_063L * 512));
            using CmdHdDiskImage image = CmdHdDiskImage.Open(path);
            Assert.That(image.SectorCount, Is.EqualTo(39_063L));
            Assert.That(image.Read(0, 512), Is.All.EqualTo((byte)0), "first sector");
            Assert.That(image.Read(39_062L * 512, 512), Is.All.EqualTo((byte)0), "last sector");
        }

        /// <summary>Making a blank disk never replaces a file that is already there.</summary>
        [Test]
        public void CreateBlank_RefusesAFileThatIsAlreadyThere()
        {
            string path = Path.Combine(_folder, "kept.dhd");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });

            Assert.That(() => CmdHdDiskImage.CreateBlank(path, 8), Throws.InstanceOf<IOException>());
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(new byte[] { 1, 2, 3 }), "the file is as it was");
        }

        /// <summary>What is written is on the file after the image is closed and opened again.</summary>
        [Test]
        public void Write_IsOnTheFileAfterReopening()
        {
            string path = Path.Combine(_folder, "data.dhd");
            CmdHdDiskImage.CreateBlank(path, 8);
            byte[] sector = new byte[512];
            for (int i = 0; i < sector.Length; i++)
            {
                sector[i] = (byte)(i * 7);
            }

            using (CmdHdDiskImage image = CmdHdDiskImage.Open(path))
            {
                image.Write(3 * 512, sector);
            }

            using (CmdHdDiskImage again = CmdHdDiskImage.Open(path))
            {
                Assert.That(again.Read(3 * 512, 512), Is.EqualTo(sector));
                Assert.That(again.Read(2 * 512, 512), Is.All.EqualTo((byte)0), "the sector before is untouched");
            }
        }

        /// <summary>
        /// A read or write that reaches past the end fails and the file keeps its size: the
        /// boot ROM finds the end of its search for the system area by a refused read.
        /// </summary>
        [Test]
        public void ReadOrWritePastTheEnd_Fails_AndTheDiskKeepsItsSize()
        {
            using CmdHdDiskImage image = CmdHdDiskImage.InMemory(4);

            Assert.That(() => image.Read(4 * 512, 512), Throws.InstanceOf<IOException>());
            Assert.That(() => image.Read(3 * 512 + 1, 512), Throws.InstanceOf<IOException>());
            Assert.That(() => image.Write(4 * 512, new byte[512]), Throws.InstanceOf<IOException>());
            Assert.That(image.SectorCount, Is.EqualTo(4));
            Assert.That(image.Read(3 * 512, 512).Length, Is.EqualTo(512), "the last sector itself can be read");
        }

        /// <summary>The model names of a setting, with or without hyphen, in any case.</summary>
        [TestCase("HD-20", true, CmdHdModel.Hd20)]
        [TestCase("hd40", true, CmdHdModel.Hd40)]
        [TestCase(" Hd-100 ", true, CmdHdModel.Hd100)]
        [TestCase("HD-200", true, CmdHdModel.Hd200)]
        [TestCase("HD-30", false, CmdHdModel.Hd200)]
        [TestCase("", false, CmdHdModel.Hd200)]
        public void TryParseModel_ReadsTheFourModelNames(string text, bool expected, CmdHdModel expectedModel)
        {
            bool ok = CmdHdDiskImage.TryParseModel(text, out CmdHdModel model);

            Assert.That(ok, Is.EqualTo(expected));
            Assert.That(model, Is.EqualTo(expectedModel));
        }
    }
}
