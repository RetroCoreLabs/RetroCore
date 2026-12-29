//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The check bits of the SS10 / SS20 memory and the fault registers. The six doublewords, their
    /// syndromes and which of them can be corrected are those of the ECC tests in the SS10 boot PROM
    /// (OBP 2.25, offsets 0x87E0, 0x8A78 and 0x8CF8).
    /// </summary>
    [TestFixture]
    public class SunEccMemoryErrorsTests
    {
        private const uint OffEnable = 0x00;
        private const uint OffFaultStatus = 0x08;
        private const uint OffFaultAddress0 = 0x10;
        private const uint OffFaultAddress1 = 0x14;
        private const uint OffDiagnostic = 0x18;
        private const uint ForceCheckBits0 = 0x400;

        private SunEccMemoryController _controller = null!;
        private bool _interrupt;

        [SetUp]
        public void SetUp()
        {
            _controller = new SunEccMemoryController(1, 0);
            _controller.InterruptChanged += OnInterrupt;
            _controller.WriteRegister(OffEnable, 0x3FF);
            _interrupt = false;
        }

        private void OnInterrupt(bool active)
        {
            _interrupt = active;
        }

        private void StoreWithCheckBits0(uint address, ulong data)
        {
            _controller.WriteRegister(OffDiagnostic, ForceCheckBits0);
            _controller.Stored(address, data, stillWrong: false);
            _controller.WriteRegister(OffDiagnostic, 0);
        }

        // UltraSPARC-IIi User's Manual, page 406: one data bit is one column of the code, and all 72
        // columns are different, or a single error could not be found.
        [Test]
        public void EveryDataBit_HasItsOwnSyndrome()
        {
            bool[] seen = new bool[256];
            for (int bit = 0; bit < 64; bit++)
            {
                byte column = SunEccMemoryController.CheckBits(1UL << bit);
                Assert.That(System.Numerics.BitOperations.PopCount((uint)column), Is.EqualTo(3).Or.EqualTo(5), $"bit {bit}");
                Assert.That(seen[column], Is.False, $"bit {bit}");
                seen[column] = true;
            }
        }

        // The words the PROM stores with check bits 0: the syndromes it expects for the first of each
        // test, and that the pairs of the first test cannot be corrected and those of the second can.
        [TestCase(0xD5A5_A5A5_A5A5_A5A5UL, 0xD0, false)]
        [TestCase(0xA5A5_A5A5_55A5_A5A6UL, 0x56, false)]
        [TestCase(0x8000_0000_0000_0000UL, 0x85, true)]
        [TestCase(0xFFFF_FFFF_FFFF_FFFEUL, 0x31, true)]
        [TestCase(0xFFFF_FFFF_FFBF_FFFFUL, 0x76, true)]
        [TestCase(0xA5A5_A555_A5A5_A5A5UL, 0xA5, false)]
        public void ThePromsTestWords(ulong stored, int syndrome, bool correctable)
        {
            StoreWithCheckBits0(0x1000, stored);
            ulong data = stored;
            Assert.That(_controller.Check(0x1000, ref data, 8, 8, isStore: false, record: true), Is.EqualTo(correctable));
            Assert.That((_controller.ReadRegister(OffFaultStatus) >> 8) & 0xFF, Is.EqualTo((uint)syndrome));
        }

        // A single wrong bit is corrected, wherever it is.
        [Test]
        public void ASingleWrongBit_IsCorrected()
        {
            // Data 0 has check bits 0, so data with one bit set is that bit wrong.
            for (int bit = 0; bit < 64; bit++)
            {
                StoreWithCheckBits0(0x1000, 1UL << bit);
                ulong data = 1UL << bit;
                Assert.That(_controller.Check(0x1000, ref data, 8, 8, isStore: false, record: false), Is.True, $"bit {bit}");
                Assert.That(data, Is.EqualTo(0UL), $"bit {bit}");
            }
        }

        // Two wrong bits are found and not corrected; the read reports it, with the interrupt.
        [Test]
        public void TwoWrongBits_AreAnUncorrectableError()
        {
            StoreWithCheckBits0(0x1008, 3);
            ulong data = 3;

            Assert.That(_controller.Check(0x1008, ref data, 32, 8, isStore: false, record: true), Is.False);

            Assert.That(data, Is.EqualTo(3UL));
            uint syndrome = SunEccMemoryController.CheckBits(3);
            Assert.That(_controller.ReadRegister(OffFaultStatus), Is.EqualTo((syndrome << 8) | (1u << 4) | 8u), "UE, doubleword 1");
            Assert.That(_controller.ReadRegister(OffFaultAddress0), Is.EqualTo(0x8FFF_C510u), "a 32-byte read by module 8");
            Assert.That(_controller.ReadRegister(OffFaultAddress1), Is.EqualTo(0x1008u));
            Assert.That(_interrupt, Is.True);

            _controller.WriteRegister(OffFaultStatus, 0);
            Assert.That(_controller.ReadRegister(OffFaultStatus), Is.EqualTo(0u));
            Assert.That(_interrupt, Is.False);
        }

        // An uncorrectable error replaces a correctable one and keeps its CE bit, with ME; a later
        // correctable one changes nothing but ME and CE.
        [Test]
        public void TheWorstError_IsKept()
        {
            StoreWithCheckBits0(0x1000, 1);
            StoreWithCheckBits0(0x2000, 3);
            ulong data = 1;
            _controller.Check(0x1000, ref data, 8, 8, isStore: false, record: true);
            uint correctable = ((uint)SunEccMemoryController.CheckBits(1) << 8) | 1u;
            Assert.That(_controller.ReadRegister(OffFaultStatus), Is.EqualTo(correctable));

            data = 3;
            _controller.Check(0x2000, ref data, 8, 8, isStore: false, record: true);
            uint both = ((uint)SunEccMemoryController.CheckBits(3) << 8) | 0x1_0009u;
            Assert.That(_controller.ReadRegister(OffFaultStatus), Is.EqualTo(both));

            data = 1;
            _controller.Check(0x1000, ref data, 8, 8, isStore: false, record: true);
            Assert.That(_controller.ReadRegister(OffFaultStatus), Is.EqualTo(both));
            Assert.That(_controller.ReadRegister(OffFaultAddress1), Is.EqualTo(0x2000u));
        }

        // SunOS memerr.h: EI (bit 1) is the interrupt for a correctable error, EE (bit 0) the checking.
        [TestCase(0x3FDu, true, false)]
        [TestCase(0x3FFu, true, true)]
        [TestCase(0x3FCu, false, false)]
        public void EnableBits(uint enable, bool recorded, bool interrupt)
        {
            StoreWithCheckBits0(0x1000, 1);
            _controller.WriteRegister(OffEnable, enable);
            ulong data = 1;
            _controller.Check(0x1000, ref data, 8, 8, isStore: false, record: true);
            Assert.That(_controller.ReadRegister(OffFaultStatus) != 0, Is.EqualTo(recorded));
            Assert.That(_interrupt, Is.EqualTo(interrupt));
        }

        // An ordinary store puts the right check bits back.
        [Test]
        public void AStoreWithoutForcedBits_MendsTheDoubleword()
        {
            StoreWithCheckBits0(0x1000, 3);
            Assert.That(_controller.WatchesMemory, Is.True);
            _controller.Stored(0x1000, 7, stillWrong: false);
            Assert.That(_controller.WatchesMemory, Is.False);
        }
    }
}
