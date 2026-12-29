//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Sun.Sun4mBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// <see cref="MicroSparc2DramBank"/> against section 8.2, Figure 8.1 and page 128 of the
    /// microSPARC-II User's Manual (Rev 1.1, July 1994), and the SS5 PROM's memory sizing.
    /// </summary>
    [TestFixture]
    public sealed class MicroSparc2DramBankTests
    {
        private int _storeSize;
        private bool _parity;
        private bool _oddParity;

        [SetUp]
        public void SetUp()
        {
            _storeSize = 4;
            _parity = false;
            _oddParity = false;
        }

        [Test]
        public void PartlyFilledBank_RepeatsThroughItsWindow()
        {
            MicroSparc2DramBank bank = Bank(1, new byte[8 << 20], new MicroSparcMemoryDataBus());
            WriteWord(bank, 0x0200_0010u, 0x1234_5678u);

            // 8.2.2: memory is mirrored on the higher unused portions of the 32 MB bank.
            Assert.That(ReadWord(bank, 0x0280_0010u), Is.EqualTo(0x1234_5678u));
            Assert.That(ReadWord(bank, 0x0380_0010u), Is.EqualTo(0x1234_5678u));
        }

        [Test]
        public void EmptyBank_AWordStoreIsReadBackInBothWords()
        {
            // The SS5 PROM sizing (ss5.bin 0x700075E0): store at base and base + 4, read both back
            // through ASI 0x20; an empty bank must read the last word stored in both.
            MicroSparcMemoryDataBus dataBus = new MicroSparcMemoryDataBus();
            MicroSparc2DramBank bank = Bank(1, null, dataBus);
            WriteWord(bank, 0x0200_0000u, 0x0000_0010u);
            WriteWord(bank, 0x0200_0004u, 0x0000_0020u);

            Assert.That(ReadWord(bank, 0x0200_0000u), Is.EqualTo(0x0000_0020u));
            Assert.That(ReadWord(bank, 0x0200_0004u), Is.EqualTo(0x0000_0020u));
        }

        [Test]
        public void EmptyBank_AfterAByteStore_TheOtherWordIsUnknownAndThrows()
        {
            MicroSparcMemoryDataBus dataBus = new MicroSparcMemoryDataBus();
            MicroSparc2DramBank bank = Bank(1, null, dataBus);
            WriteWord(bank, 0x0200_0000u, 0xAABB_CCDDu);
            _storeSize = 1;
            bank.WriteByte(0x0200_0001u, 0x11);

            Assert.That(ReadWord(bank, 0x0200_0000u), Is.EqualTo(0xAA11_CCDDu));
            Assert.Throws<NotSupportedException>(() => bank.ReadByte(0x0200_0004u));
        }

        [Test]
        public void EmptyBank_ReadWithParityCheckOn_Throws()
        {
            MicroSparcMemoryDataBus dataBus = new MicroSparcMemoryDataBus();
            MicroSparc2DramBank bank = Bank(1, null, dataBus);
            WriteWord(bank, 0x0200_0000u, 0x20u);
            _parity = true;

            Assert.Throws<NotSupportedException>(() => bank.ReadByte(0x0200_0000u));
        }

        [Test]
        public void FittedBankRead_DrivesItsWordOnTheLines()
        {
            MicroSparcMemoryDataBus dataBus = new MicroSparcMemoryDataBus();
            MicroSparc2DramBank fitted = Bank(0, new byte[8 << 20], dataBus);
            MicroSparc2DramBank empty = Bank(1, null, dataBus);
            WriteWord(fitted, 0x0000_0100u, 0xCAFE_F00Du);
            WriteWord(empty, 0x0200_0000u, 0x1111_1111u);

            ReadWord(fitted, 0x0000_0100u);

            // The read drove the low word's lanes; the high word's lanes are not known.
            Assert.That(ReadWord(empty, 0x0200_0000u), Is.EqualTo(0xCAFE_F00Du));
            Assert.Throws<NotSupportedException>(() => empty.ReadByte(0x0200_0004u));
        }

        // Table 46, page 142: a cache line comes in 64-bit read cycles, so both words are on the
        // lines after it. The SS4 PROM reads an empty bank right after such a fill.
        [Test]
        public void ALongwordCycle_LeavesBothWordsOnTheLines()
        {
            MicroSparcMemoryDataBus dataBus = new MicroSparcMemoryDataBus();
            MicroSparc2DramBank fitted = Bank(0, new byte[8 << 20], dataBus);
            MicroSparc2DramBank empty = Bank(1, null, dataBus);
            WriteWord(fitted, 0x0000_0100u, 0xCAFE_F00Du);
            WriteWord(fitted, 0x0000_0104u, 0x1234_5678u);

            dataBus.LongwordCycles = true;
            ReadWord(fitted, 0x0000_0104u);
            ReadWord(fitted, 0x0000_0100u);
            dataBus.LongwordCycles = false;

            Assert.That(ReadWord(empty, 0x0200_0000u), Is.EqualTo(0xCAFE_F00Du));
            Assert.That(ReadWord(empty, 0x0200_0004u), Is.EqualTo(0x1234_5678u));
        }

        [Test]
        public void ABankOfAnUnlistedSize_IsRefused()
        {
            Assert.Throws<ArgumentException>(() => Bank(0, new byte[12 << 20], new MicroSparcMemoryDataBus()));
            Assert.Throws<ArgumentException>(() => Bank(8, null, new MicroSparcMemoryDataBus()));
        }

        [Test]
        public void Parity_IsGeneratedWithPeClear_AndAReadWithPeSetChecksIt()
        {
            _oddParity = true;
            MicroSparc2DramBank bank = ParityBank();
            // PC "controls the generation of parity" on every write (page 80); PE is clear.
            WriteWord(bank, 0x0000_0100u, 0x1234_5678u);

            _parity = true;
            Assert.That(ReadWord(bank, 0x0000_0100u), Is.EqualTo(0x1234_5678u), "written and checked with the same PC");
            Assert.Throws<NotSupportedException>(() => bank.ReadByte(0x0000_0200u), "never written: power-on parity is not given");

            _oddParity = false;
            Assert.Throws<NotSupportedException>(() => bank.ReadByte(0x0000_0100u), "written odd, checked even: a parity error");
            WriteWord(bank, 0x0000_0100u, 0x1234_5678u);
            Assert.That(ReadWord(bank, 0x0000_0100u), Is.EqualTo(0x1234_5678u), "a write regenerates it with the new PC");
        }

        [Test]
        public void AByteStoreWithPeSet_ChecksTheWordInItsReadHalf_AndThenRegeneratesIt()
        {
            _oddParity = true;
            MicroSparc2DramBank bank = ParityBank();
            WriteWord(bank, 0x0000_0100u, 0xAABB_CCDDu);
            _parity = true;
            _storeSize = 1;

            // Page 148: the read part of the read-modify-write checks the word's parity.
            Assert.Throws<NotSupportedException>(() => bank.WriteByte(0x0000_0200u, 0x11), "the read half meets a word never written");

            _oddParity = false;
            Assert.Throws<NotSupportedException>(() => bank.WriteByte(0x0000_0101u, 0x11), "the read half meets a parity error");

            // With PE clear the store goes through and regenerates the word's parity.
            _parity = false;
            bank.WriteByte(0x0000_0101u, 0x11);
            _parity = true;
            _storeSize = 4;
            Assert.That(ReadWord(bank, 0x0000_0100u), Is.EqualTo(0xAA11_CCDDu));
        }

        [Test]
        public void ADebuggerWrite_ChangesTheByteOnly()
        {
            _oddParity = true;
            MicroSparcMemoryDataBus dataBus = new MicroSparcMemoryDataBus();
            MicroSparc2DramBank bank = new MicroSparc2DramBank("bank 0", 0, new byte[8 << 20], dataBus, () => _storeSize, () => _parity, () => _oddParity);
            MicroSparc2DramBank empty = Bank(1, null, dataBus);
            WriteWord(bank, 0x0000_0100u, 0xAABB_CCDDu);
            _storeSize = MicroSparc2DramBank.DebuggerWrite;

            _parity = true;
            bank.WriteByte(0x0000_0101u, 0x11);
            Assert.DoesNotThrow(() => bank.WriteByte(0x0000_0200u, 0x22), "a word never written");
            empty.WriteByte(0x0200_0000u, 0x33);

            _parity = false;
            Assert.That(ReadWord(empty, 0x0200_0000u), Is.EqualTo(0xAABB_CCDDu), "the lines still hold the last store");
            _parity = true;
            Assert.That(ReadWord(bank, 0x0000_0100u), Is.EqualTo(0xAA11_CCDDu), "and its parity is still right");
        }

        [Test]
        public void AFittedBankWithNoParitySense_ThrowsOnACheckedRead()
        {
            MicroSparc2DramBank bank = Bank(0, new byte[8 << 20], new MicroSparcMemoryDataBus());
            WriteWord(bank, 0x0000_0100u, 0x1u);
            _parity = true;

            Assert.Throws<NotSupportedException>(() => bank.ReadByte(0x0000_0100u));
        }

        private MicroSparc2DramBank ParityBank()
        {
            return new MicroSparc2DramBank("bank 0", 0, new byte[8 << 20], new MicroSparcMemoryDataBus(), () => _storeSize, () => _parity, () => _oddParity);
        }

        private MicroSparc2DramBank Bank(int number, byte[]? memory, MicroSparcMemoryDataBus dataBus)
        {
            return new MicroSparc2DramBank($"bank {number}", number, memory, dataBus, () => _storeSize, () => _parity);
        }

        private static void WriteWord(MicroSparc2DramBank bank, uint address, uint value)
        {
            bank.WriteByte(address, (byte)(value >> 24));
            bank.WriteByte(address + 1, (byte)(value >> 16));
            bank.WriteByte(address + 2, (byte)(value >> 8));
            bank.WriteByte(address + 3, (byte)value);
        }

        private static uint ReadWord(MicroSparc2DramBank bank, uint address)
        {
            return (uint)((bank.ReadByte(address) << 24) | (bank.ReadByte(address + 1) << 16) | (bank.ReadByte(address + 2) << 8) | bank.ReadByte(address + 3));
        }
    }
}
