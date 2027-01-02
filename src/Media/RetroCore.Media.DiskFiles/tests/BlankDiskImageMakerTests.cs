//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Media.DiskFiles.Tests
{
    /// <summary>
    /// The maker of formatted disks from RetroIO's blank layouts, which a host hands to a machine.
    /// </summary>
    [TestFixture]
    public sealed class BlankDiskImageMakerTests
    {
        // The sector numbers of a track of the layout amstrad-pcw-180k, in the order they lie in the file.
        private static readonly int[] SectorOrder = { 1, 6, 2, 7, 3, 8, 4, 9, 5 };

        // A layout of each provider the machines will name, with the size and ending RetroIO 0.1.0-alpha.18 gives it.
        [TestCase("pc-360k", 368640L, ".img")]
        [TestCase("pc-720k", 737280L, ".img")]
        [TestCase("pc-1440k", 1474560L, ".img")]
        [TestCase("cbm-d64", 174848L, ".d64")]
        [TestCase("cbm-d81", 819200L, ".d81")]
        [TestCase("amiga-880k", 901120L, ".adf")]
        [TestCase("amstrad-pcw-180k", 194816L, ".dsk")]
        [TestCase("tiki100-200k", 204800L, ".dsk")]
        public void ALayout_IsKnown_AndMadeAtExactlyItsSize(string layoutId, long bytes, string ending)
        {
            Assert.That(BlankDiskImageMaker.TryGetLayout(layoutId, out long size, out string extension), Is.True);
            Assert.That(size, Is.EqualTo(bytes));
            Assert.That(extension, Is.EqualTo(ending));

            StorageImageSize kind = StorageImageSize.FromLayout("k", "a formatted disk", bytes, ending, layoutId);
            Assert.That(BlankDiskImageMaker.Instance.Knows(in kind), Is.True);
            using MemoryStream output = new MemoryStream();
            Assert.That(BlankDiskImageMaker.Instance.Make(in kind, output, out string? problem), Is.True, problem);
            Assert.That(output.Length, Is.EqualTo(bytes));
        }

        /// <summary>
        /// What the layout amstrad-pcw-180k holds: a .dsk container of 40 tracks with one side and 9
        /// sectors of 512 bytes a track, numbered 1 to 9 and stored two apart (1, 6, 2, 7, 3, 8, 4, 9,
        /// 5), every data byte E5h. The first sector holds no disk specification: it is E5h like the rest.
        /// </summary>
        [Test]
        public void AmstradPcw180k_IsADskFileOf40TracksOf9Sectors_AllE5()
        {
            StorageImageSize kind = StorageImageSize.FromLayout("k", "a formatted disk", 194816, ".dsk", "amstrad-pcw-180k");
            using MemoryStream output = new MemoryStream();
            Assert.That(BlankDiskImageMaker.Instance.Make(in kind, output, out string? problem), Is.True, problem);
            byte[] image = output.ToArray();

            // The disk block: the name of the format, then at 30h the tracks, at 31h the sides and at
            // 32h the size of a track block, low byte first.
            Assert.That(System.Text.Encoding.ASCII.GetString(image, 0, 8), Is.EqualTo("MV - CPC"));
            Assert.That(image[0x30], Is.EqualTo(40), "tracks");
            Assert.That(image[0x31], Is.EqualTo(1), "sides");
            Assert.That(image[0x32] | (image[0x33] << 8), Is.EqualTo(4864), "256 bytes of track block and 9 sectors of 512");

            for (int track = 0; track < 40; track++)
            {
                int block = 256 + (track * 4864);
                Assert.That(System.Text.Encoding.ASCII.GetString(image, block, 10), Is.EqualTo("Track-Info"), "track " + track);
                Assert.That(image[block + 0x10], Is.EqualTo(track), "track number");
                Assert.That(image[block + 0x14], Is.EqualTo(2), "sector size code: 512 bytes");
                Assert.That(image[block + 0x15], Is.EqualTo(9), "sectors");
                for (int sector = 0; sector < 9; sector++)
                {
                    // One entry of 8 bytes a sector from 18h: track, side, sector number, size code.
                    Assert.That(image[block + 0x18 + (sector * 8) + 2], Is.EqualTo(SectorOrder[sector]), "sector number, track " + track);
                    Assert.That(image[block + 0x18 + (sector * 8) + 3], Is.EqualTo(2), "size code of the sector, track " + track);
                }
                for (int i = block + 256; i < block + 4864; i++)
                {
                    if (image[i] != 0xE5)
                    {
                        Assert.Fail("track " + track + ": a data byte is " + image[i].ToString("X2") + ", not E5");
                    }
                }
            }
        }

        [Test]
        public void AnUnknownLayout_IsNotKnown_AndMakesNothing()
        {
            StorageImageSize kind = StorageImageSize.FromLayout("k", "a disk", 1000, ".img", "no-such-layout");

            Assert.That(BlankDiskImageMaker.TryGetLayout("no-such-layout", out _, out _), Is.False);
            Assert.That(BlankDiskImageMaker.Instance.Knows(in kind), Is.False);
            using MemoryStream output = new MemoryStream();
            Assert.That(BlankDiskImageMaker.Instance.Make(in kind, output, out string? problem), Is.False);
            Assert.That(problem, Is.EqualTo("there is no disk layout 'no-such-layout' (maker 'layout')"));
            Assert.That(output.Length, Is.Zero);
        }

        /// <summary>
        /// The maker is for layouts only: a kind of another maker is not its to make, also when the
        /// option happens to be the id of a layout.
        /// </summary>
        [Test]
        public void AKindOfAnotherMaker_IsNotKnown()
        {
            StorageImageSize zeros = new StorageImageSize("17", "Type 17", 977, 5, 17);
            StorageImageSize other = new StorageImageSize("k", "a disk", 737280, ".img", false, "another-maker", "pc-720k");

            Assert.That(BlankDiskImageMaker.Instance.Knows(in zeros), Is.False);
            Assert.That(BlankDiskImageMaker.Instance.Knows(in other), Is.False);
            using MemoryStream output = new MemoryStream();
            Assert.That(BlankDiskImageMaker.Instance.Make(in other, output, out _), Is.False);
            Assert.That(output.Length, Is.Zero);
        }
    }
}
