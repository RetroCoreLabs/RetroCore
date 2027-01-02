//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Storage;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// The description of one kind of new disk image: what each way of making one gives.
    /// </summary>
    [TestFixture]
    public class StorageImageSizeTests
    {
        /// <summary>
        /// A hard disk size given as cylinders, heads and sectors is an unformatted disk of zeros, as
        /// it was before the type could describe other kinds.
        /// </summary>
        [Test]
        public void Geometry_IsAnUnformattedDiskOfZeros()
        {
            StorageImageSize kind = new StorageImageSize("17", "Type 17, 40 MB", 977, 5, 17);

            Assert.That(kind.Id, Is.EqualTo("17"));
            Assert.That(kind.DisplayName, Is.EqualTo("Type 17, 40 MB"));
            Assert.That(kind.HasGeometry, Is.True);
            Assert.That(kind.SectorCount, Is.EqualTo(977L * 5 * 17));
            Assert.That(kind.Bytes, Is.EqualTo(977L * 5 * 17 * 512));
            Assert.That(kind.FileExtension, Is.Null);
            Assert.That(kind.IsFormatted, Is.False);
            Assert.That(kind.Maker, Is.EqualTo(StorageImageSize.ZerosMaker));
            Assert.That(kind.MakerOption, Is.Null);
        }

        /// <summary>
        /// A size given as a number of sectors with a fixed ending is an unformatted disk of zeros too.
        /// </summary>
        [Test]
        public void SectorCount_IsAnUnformattedDiskOfZeros()
        {
            StorageImageSize kind = new StorageImageSize("HD-20", "CMD HD-20", 39063, ".dhd");

            Assert.That(kind.HasGeometry, Is.False);
            Assert.That(kind.Bytes, Is.EqualTo(39063L * 512));
            Assert.That(kind.FileExtension, Is.EqualTo(".dhd"));
            Assert.That(kind.IsFormatted, Is.False);
            Assert.That(kind.Maker, Is.EqualTo(StorageImageSize.ZerosMaker));
        }

        /// <summary>
        /// A container file is not a whole number of 512-byte sectors: the size in bytes is kept as
        /// given, and the sector count is the whole sectors in it.
        /// </summary>
        [Test]
        public void FullKind_KeepsItsSizeInBytes()
        {
            // 256 bytes of header and 40 tracks of 4864 bytes: 380 sectors and 256 bytes.
            StorageImageSize kind = new StorageImageSize("raw", "3 inch disk, unformatted", 194816, ".dsk", false, "some-maker", "40,1,9");

            Assert.That(kind.Bytes, Is.EqualTo(194816));
            Assert.That(kind.SectorCount, Is.EqualTo(380));
            Assert.That(kind.HasGeometry, Is.False);
            Assert.That(kind.IsFormatted, Is.False);
            Assert.That(kind.Maker, Is.EqualTo("some-maker"));
            Assert.That(kind.MakerOption, Is.EqualTo("40,1,9"));
        }

        [Test]
        public void FromLayout_IsAFormattedDiskOfTheLayoutMaker()
        {
            StorageImageSize kind = StorageImageSize.FromLayout("720k", "720 KB disk, formatted", 737280, ".img", "pc-720k");

            Assert.That(kind.IsFormatted, Is.True);
            Assert.That(kind.Maker, Is.EqualTo(StorageImageSize.LayoutMaker));
            Assert.That(kind.MakerOption, Is.EqualTo("pc-720k"));
            Assert.That(kind.Bytes, Is.EqualTo(737280));
            Assert.That(kind.FileExtension, Is.EqualTo(".img"));
        }

        [Test]
        public void Unformatted_IsZerosOfASizeInBytes()
        {
            StorageImageSize kind = StorageImageSize.Unformatted("720k-raw", "720 KB disk, unformatted", 737280, ".img");

            Assert.That(kind.IsFormatted, Is.False);
            Assert.That(kind.Maker, Is.EqualTo(StorageImageSize.ZerosMaker));
            Assert.That(kind.MakerOption, Is.Null);
            Assert.That(kind.Bytes, Is.EqualTo(737280));
            Assert.That(kind.SectorCount, Is.EqualTo(1440));
        }

        /// <summary>
        /// A value that was never constructed names the zeros maker, not null: a caller can compare
        /// the maker without a null check.
        /// </summary>
        [Test]
        public void TheDefaultValue_NamesTheZerosMaker()
        {
            StorageImageSize kind = default;

            Assert.That(kind.Maker, Is.EqualTo(StorageImageSize.ZerosMaker));
            Assert.That(kind.Bytes, Is.Zero);
            Assert.That(kind.IsFormatted, Is.False);
        }
    }
}
