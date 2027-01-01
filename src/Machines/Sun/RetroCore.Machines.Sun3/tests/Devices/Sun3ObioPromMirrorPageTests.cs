//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Cpu;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Sun3.Devices;

namespace RetroCore.Machines.Sun3.Tests.Devices
{
    /// <summary>
    /// Checks how <see cref="Sun3ObioPromMirror"/> puts the PROM address together: the page from the
    /// virtual address, the place in the page from the bus.
    /// </summary>
    [TestFixture]
    public class Sun3ObioPromMirrorPageTests
    {
        private const int PromSize = 0x10000;

        private readonly byte[] _prom = new byte[PromSize];
        private Sun3MMU _mmu = null!;

        /// <summary>
        /// A PROM where every byte tells its page and its place.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            for (int i = 0; i < PromSize; i++) _prom[i] = (byte)(((i >> 13) << 5) | (i & 0x1F));
            _mmu = new Sun3MMU();
        }

        private void Translate(uint virtualAddress) => _mmu.Translate(virtualAddress, AccessKind.Read, 6, out _, out _, out _);

        /// <summary>
        /// One physical page shows every page of the PROM, by the virtual address used.
        /// </summary>
        [Test]
        public void Page_ComesFromTheVirtualAddressAndPlaceFromTheBus()
        {
            Sun3ObioPromMirror mirror = new Sun3ObioPromMirror(_prom, PromSize, _mmu);
            for (uint page = 0; page < 8; page++)
            {
                Translate(0x0FEF0000 + (page << 13));

                // The bus reads a long word as four bytes after one translation.
                for (uint i = 4; i < 8; i++)
                {
                    Assert.That(mirror.ReadByte(Sun3ObioPromMirror.MirrorBase + i), Is.EqualTo((byte)((page << 5) | i)), $"page {page}");
                }
            }
        }

        /// <summary>
        /// Past the end of a short image the PROM reads as erased.
        /// </summary>
        [Test]
        public void ShortImage_ReadsErasedPastItsEnd()
        {
            Sun3ObioPromMirror mirror = new Sun3ObioPromMirror(new byte[0x100], PromSize, _mmu);
            Translate(0x0FEF0000);
            Assert.That(mirror.ReadByte(Sun3ObioPromMirror.MirrorBase + 0xFF), Is.Zero);
            Assert.That(mirror.ReadByte(Sun3ObioPromMirror.MirrorBase + 0x100), Is.EqualTo(0xFF));
            Assert.That(mirror.EndAddress, Is.EqualTo(Sun3ObioPromMirror.MirrorBase + PromSize - 1));
        }
    }
}
