//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.MMU.MOS8722;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Moved pages and common RAM of the MMU as two books give them: PRG, the "Commodore 128
    /// Programmer's Reference Guide" (1986), and MAPPING, "Mapping the Commodore 128" (1986).
    /// </summary>
    [TestFixture]
    public class Mmu8722DocumentTests
    {
        private const uint Block1 = 0x10000;

        private MOS8722 _mmu = null!;

        /// <summary>
        /// A chip after reset: no common RAM, pages 0 and 1 in place, block 0.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _mmu = new MOS8722();
            _mmu.Reset();
        }

        /// <summary>
        /// PRG p.469 and MAPPING p.415-416: size and place of the common areas, the last common byte
        /// and the first byte past it on both sides.
        /// </summary>
        /// <param name="sizeBits">
        /// Bits 1-0 of $D506.
        /// </param>
        /// <param name="size">
        /// The size in bytes.
        /// </param>
        [TestCase(0, 0x0400)]
        [TestCase(1, 0x1000)]
        [TestCase(2, 0x2000)]
        [TestCase(3, 0x4000)]
        public void CommonRam_SizeAndPlace(int sizeBits, int size)
        {
            uint lastBottom = (uint)size - 1;
            uint firstTop = 0x10000 - (uint)size;
            _mmu.Write(0xFF00, 0x7F);
            for (int place = 0; place < 4; place++)
            {
                _mmu.Write(0xD506, (byte)((place << 2) | sizeBits));
                uint bottom = (place & 1) != 0 ? 0 : Block1;
                uint top = (place & 2) != 0 ? 0 : Block1;
                Assert.That(_mmu.MapRamAddress(0x0200), Is.EqualTo(bottom + 0x0200));
                Assert.That(_mmu.MapRamAddress(lastBottom), Is.EqualTo(bottom + lastBottom));
                Assert.That(_mmu.MapRamAddress(lastBottom + 1), Is.EqualTo(Block1 + lastBottom + 1));
                Assert.That(_mmu.MapRamAddress(firstTop - 1), Is.EqualTo(Block1 + firstTop - 1));
                Assert.That(_mmu.MapRamAddress(firstTop), Is.EqualTo(top + firstTop));
                Assert.That(_mmu.MapRamAddress(0xFFFF), Is.EqualTo(top + 0xFFFF));
            }
        }

        /// <summary>
        /// PRG p.469: bit 7 of the configuration register does nothing with two blocks; four blocks use it.
        /// </summary>
        [Test]
        public void TheBlock_IsOneOfThoseFitted()
        {
            _mmu.Write(0xFF00, 0xBF);
            Assert.That(_mmu.MapRamAddress(0x5000), Is.EqualTo(0x5000u));
            _mmu.SetMemBanks(4);
            Assert.That(_mmu.MapRamAddress(0x5000), Is.EqualTo(0x25000u));
        }

        /// <summary>
        /// MAPPING p.420, its example: with 19 in the page pointer <c>$02-$FF</c> goes to
        /// <c>$1302-$13FF</c> and <c>$1300-$13FF</c> to <c>$00-$FF</c>; the pages beside are not touched.
        /// </summary>
        [Test]
        public void Page0AndItsTarget_ChangePlaces()
        {
            MovePage(0, 0x13, 0);
            Assert.That(Page0(0x02), Is.EqualTo(0x1302u));
            Assert.That(Page0(0xFF), Is.EqualTo(0x13FFu));
            Assert.That(_mmu.MapRamAddress(0x1300), Is.EqualTo(0x0000u));
            Assert.That(_mmu.MapRamAddress(0x13FF), Is.EqualTo(0x00FFu));
            Assert.That(_mmu.MapRamAddress(0x12FF), Is.EqualTo(0x12FFu));
            Assert.That(_mmu.MapRamAddress(0x1400), Is.EqualTo(0x1400u));
        }

        /// <summary>
        /// MAPPING p.422, its example: 21 in the pointer of page 1.
        /// </summary>
        [Test]
        public void Page1AndItsTarget_ChangePlaces()
        {
            MovePage(1, 0x15, 0);
            Assert.That(Page1(0x00), Is.EqualTo(0x1500u));
            Assert.That(Page1(0xFF), Is.EqualTo(0x15FFu));
            Assert.That(_mmu.MapRamAddress(0x1500), Is.EqualTo(0x0100u));
            Assert.That(_mmu.MapRamAddress(0x15FF), Is.EqualTo(0x01FFu));
        }

        /// <summary>
        /// PRG p.470-471: without common RAM the block pointer, not the configuration register, chooses
        /// the block of pages 0 and 1, also for pages that are not moved.
        /// </summary>
        [Test]
        public void TheBlockPointer_ChoosesTheBlockOfThePage()
        {
            _mmu.Write(0xFF00, 0x7F);
            Assert.That(Page0(0x20), Is.EqualTo(0x0020u), "block pointer 0, processor in block 1");
            MovePage(0, 0x00, 1);
            MovePage(1, 0x01, 1);
            _mmu.Write(0xFF00, 0x3F);
            Assert.That(Page0(0x20), Is.EqualTo(Block1 + 0x0020));
            Assert.That(Page1(0x20), Is.EqualTo(Block1 + 0x0120));
        }

        /// <summary>
        /// PRG p.470: bits 1-3 of the block pointer are ignored.
        /// </summary>
        [Test]
        public void TheBlockPointer_HasOneBitWithTwoBlocks()
        {
            MovePage(0, 0x30, 0x0E);
            Assert.That(Page0(0x20), Is.EqualTo(0x3020u));
            MovePage(0, 0x30, 0x0F);
            Assert.That(Page0(0x20), Is.EqualTo(Block1 + 0x3020));
        }

        /// <summary>
        /// PRG p.566: the address compared has the block bit too, so only the access to the named
        /// block goes back to page 0.
        /// </summary>
        [Test]
        public void TheWayBack_IsForTheBlockOfThePointerOnly()
        {
            MovePage(0, 0x30, 1);
            _mmu.Write(0xFF00, 0x3F);
            Assert.That(_mmu.MapRamAddress(0x3020), Is.EqualTo(0x3020u), "block 0, the pointer names block 1");
            _mmu.Write(0xFF00, 0x7F);
            Assert.That(_mmu.MapRamAddress(0x3020), Is.EqualTo(Block1 + 0x0020));
        }

        /// <summary>
        /// MAPPING p.420-421: with a common area at the bottom the page still moves, always in block
        /// 0, and with block 1 in the pointer the two pages do not change places.
        /// </summary>
        [Test]
        public void CommonBottom_TakesTheBlockPointerAway_NotThePagePointer()
        {
            _mmu.Write(0xD506, 0x04);
            MovePage(0, 0x30, 0);
            Assert.That(Page0(0x20), Is.EqualTo(0x3020u));
            Assert.That(_mmu.MapRamAddress(0x3020), Is.EqualTo(0x0020u));

            MovePage(0, 0x30, 1);
            MovePage(1, 0x31, 1);
            Assert.That(Page0(0x20), Is.EqualTo(0x3020u));
            Assert.That(Page1(0x20), Is.EqualTo(0x3120u));
            Assert.That(_mmu.MapRamAddress(0x3020), Is.EqualTo(0x3020u), "the same memory as page 0 now");
            Assert.That(_mmu.MapRamAddress(0x3120), Is.EqualTo(0x3120u));
        }

        /// <summary>
        /// MAPPING p.414: no access reaches the RAM of block 1 under a common area, a moved page neither.
        /// </summary>
        [Test]
        public void APageMovedIntoTheCommonTop_IsInBlock0()
        {
            _mmu.Write(0xD506, 0x08);
            MovePage(0, 0xFC, 1);
            Assert.That(Page0(0x20), Is.EqualTo(0xFC20u));
            MovePage(0, 0xFB, 1);
            Assert.That(Page0(0x20), Is.EqualTo(Block1 + 0xFB20));
        }

        /// <summary>
        /// PRG p.470: addresses 0 and 1 stay where they are; a name the chip does not know moves nothing.
        /// </summary>
        [Test]
        public void AddressesThatNeverMove()
        {
            MovePage(0, 0x30, 1);
            Assert.That(_mmu.TryTranslatePage(MOS8722.RegionPage0, 0x0000, out uint first), Is.False);
            Assert.That(first, Is.Zero);
            Assert.That(_mmu.TryTranslatePage(MOS8722.RegionPage0, 0x0001, out uint second), Is.False);
            Assert.That(second, Is.EqualTo(1u));
            Assert.That(_mmu.TryTranslatePage(MOS8722.RegionKernal, 0x0020, out _), Is.False);
        }

        // ── Helpers ──

        private void MovePage(int which, byte page, byte block)
        {
            uint low = which == 0 ? 0xD507u : 0xD509u;
            _mmu.Write(low + 1, block);
            _mmu.Write(low, page);
        }

        private uint Page0(uint offset)
        {
            _mmu.TryTranslatePage(MOS8722.RegionPage0, offset, out uint place);
            return place;
        }

        private uint Page1(uint offset)
        {
            _mmu.TryTranslatePage(MOS8722.RegionPage1, 0x0100 + offset, out uint place);
            return place;
        }
    }
}
