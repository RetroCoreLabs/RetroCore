//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The memory of the BBC Master 128 against its manuals.
    /// </summary>
    /// <remarks>
    /// "MRM" is Acorn's BBC Microcomputer System Master Series Reference Manual, Part 1 (0443,001,
    /// March 1986). "ARM" is the Advanced Reference Manual for the BBC Master Series (Watford Electronics).
    /// </remarks>
    [TestFixture]
    public class BbcMasterMemoryManualTests
    {
        // ACCCON, the register at FE34 (MRM page F.2-3).
        private const byte DisplayBit = 0x01;
        private const byte OpCodeBit = 0x02;
        private const byte AllBit = 0x04;
        private const byte FilingBit = 0x08;

        private const byte RomByte = 0x5A;

        private SidewaysRomBank _sideways = null!;
        private byte[] _mosRom = null!;
        private BbcMasterMemory _memory = null!;

        [SetUp]
        public void SetUp()
        {
            _sideways = new SidewaysRomBank();
            byte[] rom = new byte[0x4000];
            System.Array.Fill(rom, RomByte);
            _sideways.LoadBank(0, rom);
            _sideways.MarkBankAsRam(4);
            _mosRom = new byte[0x2000];
            for (int i = 0; i < _mosRom.Length; i++) _mosRom[i] = (byte)(0xC0 | (i >> 8));
            _memory = new BbcMasterMemory(_sideways, _mosRom);
            _memory.Reset();
        }

        // Main memory gets 11 and the screen memory beside it 22, over the whole 20 KB.
        private void FillMainAndShadow()
        {
            _memory.SetAcccon(0);
            for (uint address = 0; address <= 0x7FFF; address++) _memory.WriteByte(address, 0x11);
            _memory.SetAcccon(AllBit);
            for (uint address = 0x3000; address <= 0x7FFF; address++) _memory.WriteByte(address, 0x22);
            _memory.SetAcccon(0);
        }

        // ── The window ──

        /// <summary>
        /// The device answers from 0000 to DFFF; E000 and up is the rest of the operating system ROM and the I/O pages (MRM page F.2-1).
        /// </summary>
        [Test]
        public void Window_Is0000ToDfff()
        {
            Assert.That(_memory.StartAddress, Is.EqualTo(0x0000u));
            Assert.That(_memory.EndAddress, Is.EqualTo(0xDFFFu));
            Assert.That(_memory.Size, Is.EqualTo(0xE000u));
            Assert.That(_memory.IsMappedAddress(0xDFFF), Is.True);
            Assert.That(_memory.IsMappedAddress(0xE000), Is.False);
            Assert.That(BbcMasterMemory.MainRamSize, Is.EqualTo(32 * 1024));
            Assert.That(BbcMasterMemory.PrivateRamSize, Is.EqualTo(4 * 1024));
            Assert.That(BbcMasterMemory.HazelRamSize, Is.EqualTo(8 * 1024));
        }

        /// <summary>
        /// With nothing switched on: 32 KB of RAM, the selected sideways ROM, and ROM from C000 (MRM page F.2-1).
        /// </summary>
        [Test]
        public void AfterReset_TheMapIsThatOfAModelB()
        {
            for (uint address = 0; address <= 0x7FFF; address += 0xFF) _memory.WriteByte(address, (byte)(address * 7));
            for (uint address = 0; address <= 0x7FFF; address += 0xFF) Assert.That(_memory.ReadByte(address), Is.EqualTo((byte)(address * 7)));
            Assert.That(_memory.ReadByte(0x8000), Is.EqualTo(RomByte));
            Assert.That(_memory.ReadByte(0xBFFF), Is.EqualTo(RomByte));
            Assert.That(_memory.ReadByte(0xC000), Is.EqualTo(0xC0));
            Assert.That(_memory.ReadByte(0xDFFF), Is.EqualTo(0xDF));
        }

        /// <summary>
        /// A write to ROM changes nothing, and does not land in the RAM that can lie over it.
        /// </summary>
        [Test]
        public void WriteToRom_IsLost()
        {
            _memory.WriteByte(0x8000, 0x01);
            _memory.WriteByte(0xC000, 0x02);
            Assert.That(_memory.ReadByte(0x8000), Is.EqualTo(RomByte));
            Assert.That(_memory.ReadByte(0xC000), Is.EqualTo(0xC0));
            _memory.PrivateRamSelect = true;
            _memory.SetAcccon(FilingBit);
            Assert.That(_memory.ReadByte(0x8000), Is.Zero);
            Assert.That(_memory.ReadByte(0xC000), Is.Zero);
        }

        /// <summary>
        /// A sideways bank that holds RAM takes writes (MRM page F.2-2).
        /// </summary>
        [Test]
        public void SidewaysRam_TakesWrites()
        {
            _sideways.SetActiveBank(4);
            _memory.WriteByte(0x8000, 0x41);
            _memory.WriteByte(0xBFFF, 0x42);
            Assert.That(_memory.ReadByte(0x8000), Is.EqualTo(0x41));
            Assert.That(_memory.ReadByte(0xBFFF), Is.EqualTo(0x42));
            _sideways.SetActiveBank(0);
            Assert.That(_memory.ReadByte(0x8000), Is.EqualTo(RomByte));
        }

        // ── ANDY: bit 7 of ROMSEL ──

        /// <summary>
        /// Bit 7 of ROMSEL puts 4 KB of RAM at 8000 to 8FFF over the selected ROM; the ROM goes on from 9000 (MRM page F.2-2; ARM page 27).
        /// </summary>
        [Test]
        public void PrivateRam_LiesOver8000To8FFFOnly()
        {
            _memory.PrivateRamSelect = true;
            _memory.WriteByte(0x8000, 0x31);
            _memory.WriteByte(0x8FFF, 0x32);
            _memory.WriteByte(0x9000, 0x33);
            Assert.That(_memory.ReadByte(0x8000), Is.EqualTo(0x31));
            Assert.That(_memory.ReadByte(0x8FFF), Is.EqualTo(0x32));
            Assert.That(_memory.ReadByte(0x9000), Is.EqualTo(RomByte));
            _memory.PrivateRamSelect = false;
            Assert.That(_memory.ReadByte(0x8000), Is.EqualTo(RomByte));
            _memory.PrivateRamSelect = true;
            Assert.That(_memory.ReadByte(0x8000), Is.EqualTo(0x31), "the RAM keeps its bytes");
        }

        /// <summary>
        /// The 4 KB is RAM of its own: the sideways RAM bank below it is not touched (ARM page 28).
        /// </summary>
        [Test]
        public void PrivateRam_IsNotTheSidewaysRamBelowIt()
        {
            _sideways.SetActiveBank(4);
            _memory.WriteByte(0x8000, 0x41);
            _memory.PrivateRamSelect = true;
            _memory.WriteByte(0x8000, 0x31);
            _memory.PrivateRamSelect = false;
            Assert.That(_memory.ReadByte(0x8000), Is.EqualTo(0x41));
        }

        // ── HAZEL: bit Y of ACCCON ──

        /// <summary>
        /// Bit Y puts 8 KB of RAM at C000 to DFFF over the ROM (MRM page F.2-3; ARM page 29).
        /// </summary>
        [Test]
        public void BitY_PutsRamOverTheRomAtC000()
        {
            _memory.SetAcccon(FilingBit);
            _memory.WriteByte(0xC000, 0x51);
            _memory.WriteByte(0xCFFF, 0x52);
            _memory.WriteByte(0xD000, 0x53);
            _memory.WriteByte(0xDFFF, 0x54);
            Assert.That(_memory.ReadByte(0xC000), Is.EqualTo(0x51));
            Assert.That(_memory.ReadByte(0xCFFF), Is.EqualTo(0x52));
            Assert.That(_memory.ReadByte(0xD000), Is.EqualTo(0x53));
            Assert.That(_memory.ReadByte(0xDFFF), Is.EqualTo(0x54));
            _memory.SetAcccon(0);
            Assert.That(_memory.ReadByte(0xC000), Is.EqualTo(0xC0));
            Assert.That(_memory.ReadByte(0xDFFF), Is.EqualTo(0xDF));
        }

        // ── LYNNE: bits X, E and D of ACCCON ──

        /// <summary>
        /// Bit X gives every access to 3000 to 7FFF the 20 KB beside main memory; below 3000 there is only main memory (MRM page F.2-3).
        /// </summary>
        [TestCase(0x0000u, 0x11)]
        [TestCase(0x2FFFu, 0x11)]
        [TestCase(0x3000u, 0x22)]
        [TestCase(0x4000u, 0x22)]
        [TestCase(0x7FFFu, 0x22)]
        public void BitX_SwitchesAllAccesses(uint address, int expected)
        {
            FillMainAndShadow();
            _memory.SetAcccon(AllBit);
            Assert.That(_memory.ReadByte(address), Is.EqualTo(expected));
            _memory.SetAcccon(0);
            Assert.That(_memory.ReadByte(address), Is.EqualTo(0x11));
        }

        /// <summary>
        /// Bit E switches only the accesses of op codes that stand at C000 to DFFF, where the screen driver is (MRM page F.2-3).
        /// </summary>
        [TestCase(0x0000, 0x11)]
        [TestCase(0x8000, 0x11)]
        [TestCase(0xBFFF, 0x11)]
        [TestCase(0xC000, 0x22)]
        [TestCase(0xCFFF, 0x22)]
        [TestCase(0xD000, 0x22)]
        [TestCase(0xDFFF, 0x22)]
        [TestCase(0xE000, 0x11)]
        [TestCase(0xFFFF, 0x11)]
        public void BitE_LooksAtTheAddressOfTheOpCode(int opCode, int expected)
        {
            FillMainAndShadow();
            _memory.SetAcccon(OpCodeBit);
            _memory.CurrentInstructionAddress = (ushort)opCode;
            Assert.That(_memory.ReadByte(0x3000), Is.EqualTo(expected));
            Assert.That(_memory.ReadByte(0x7FFF), Is.EqualTo(expected));
            Assert.That(_memory.ReadByte(0x2FFF), Is.EqualTo(0x11));
            _memory.WriteByte(0x5000, 0x77);
            _memory.SetAcccon(expected == 0x22 ? AllBit : (byte)0);
            Assert.That(_memory.ReadByte(0x5000), Is.EqualTo(0x77), "a write goes the same way");
        }

        /// <summary>
        /// Without bit E an op code at C000 sees main memory; with bit X it sees the other memory whatever bit E says (MRM page F.2-3).
        /// </summary>
        [TestCase(0x00, 0x11)]
        [TestCase(0x01, 0x11)]
        [TestCase(0x04, 0x22)]
        [TestCase(0x06, 0x22)]
        public void OpCodeAtC000_WithTheOtherBits(int acccon, int expected)
        {
            FillMainAndShadow();
            _memory.CurrentInstructionAddress = 0xC100;
            _memory.SetAcccon((byte)acccon);
            Assert.That(_memory.ReadByte(0x3000), Is.EqualTo(expected));
        }

        /// <summary>
        /// Bit E goes by the address alone: an op code in the RAM that bit Y puts at C000 counts too (MRM page F.2-3).
        /// </summary>
        [Test]
        public void BitE_CountsTheRamAtC000Too()
        {
            FillMainAndShadow();
            _memory.SetAcccon(OpCodeBit | FilingBit);
            _memory.CurrentInstructionAddress = 0xC100;
            Assert.That(_memory.ReadByte(0x3000), Is.EqualTo(0x22));
        }

        /// <summary>
        /// Bit D alone says what the screen shows; bits E and X and the op code have no part in it (MRM page F.2-3).
        /// </summary>
        [TestCase(0x00, 0x11)]
        [TestCase(0x01, 0x22)]
        [TestCase(0x06, 0x11)]
        [TestCase(0x07, 0x22)]
        [TestCase(0x0E, 0x11)]
        public void BitD_ChoosesTheMemoryOfTheScreen(int acccon, int expected)
        {
            FillMainAndShadow();
            _memory.CurrentInstructionAddress = 0xC100;
            _memory.SetAcccon((byte)acccon);
            Assert.That(_memory.ReadDisplayByte(0x3000), Is.EqualTo(expected));
            Assert.That(_memory.ReadDisplayByte(0x7FFF), Is.EqualTo(expected));
            Assert.That(_memory.ReadDisplayByte(0x2FFF), Is.EqualTo(0x11), "below 3000 the screen shows main memory");
        }

        /// <summary>
        /// Bit D moves the screen and not the CPU (MRM page F.2-3).
        /// </summary>
        [Test]
        public void BitD_DoesNotMoveTheCpu()
        {
            FillMainAndShadow();
            _memory.SetAcccon(DisplayBit);
            Assert.That(_memory.ReadByte(0x3000), Is.EqualTo(0x11));
        }

        // ── All 64 KB ──

        /// <summary>
        /// Main memory, ANDY, HAZEL and LYNNE are 64 KB in all, and no byte of one is a byte of another (MRM page F.2-4; ARM page 28).
        /// </summary>
        [Test]
        public void TheFourMemories_ShareNoByte()
        {
            _memory.PrivateRamSelect = true;
            _memory.SetAcccon(FilingBit);
            for (uint address = 0; address <= 0x7FFF; address++) _memory.WriteByte(address, Mark(address, 1));
            for (uint address = 0x8000; address <= 0x8FFF; address++) _memory.WriteByte(address, Mark(address, 2));
            for (uint address = 0xC000; address <= 0xDFFF; address++) _memory.WriteByte(address, Mark(address, 3));
            _memory.SetAcccon(FilingBit | AllBit);
            for (uint address = 0x3000; address <= 0x7FFF; address++) _memory.WriteByte(address, Mark(address, 4));

            int wrong = 0;
            for (uint address = 0x3000; address <= 0x7FFF; address++) if (_memory.ReadByte(address) != Mark(address, 4)) wrong++;
            _memory.SetAcccon(FilingBit);
            for (uint address = 0; address <= 0x7FFF; address++) if (_memory.ReadByte(address) != Mark(address, 1)) wrong++;
            for (uint address = 0x8000; address <= 0x8FFF; address++) if (_memory.ReadByte(address) != Mark(address, 2)) wrong++;
            for (uint address = 0xC000; address <= 0xDFFF; address++) if (_memory.ReadByte(address) != Mark(address, 3)) wrong++;
            Assert.That(wrong, Is.Zero);
        }

        private static byte Mark(uint address, uint memory) => (byte)((address * 31) + (address >> 8) + (memory * 0x3D));

        // ── The registers ──

        /// <summary>
        /// A program can read back what it wrote to ACCCON: the example on MRM page E.4-8 reads it, changes bits and writes it.
        /// </summary>
        [Test]
        public void Acccon_KeepsAllEightBits()
        {
            _memory.SetAcccon(0xF5);
            Assert.That(_memory.Acccon, Is.EqualTo(0xF5));
            Assert.That(_memory.ShadowDisplay, Is.True);
            Assert.That(_memory.ShadowCpuE, Is.False);
            Assert.That(_memory.ShadowCpuX, Is.True);
            Assert.That(_memory.FsRamSelect, Is.False);
            _memory.SetAcccon(0x0A);
            Assert.That(_memory.Acccon, Is.EqualTo(0x0A));
            Assert.That(_memory.ShadowDisplay, Is.False);
            Assert.That(_memory.ShadowCpuE, Is.True);
            Assert.That(_memory.ShadowCpuX, Is.False);
            Assert.That(_memory.FsRamSelect, Is.True);
        }

        /// <summary>
        /// A reset switches everything off and leaves the bytes in RAM.
        /// </summary>
        [Test]
        public void Reset_ClearsTheSwitchesAndKeepsTheRam()
        {
            FillMainAndShadow();
            _memory.SetAcccon(0x0F);
            _memory.WriteByte(0xC000, 0x51);
            _memory.PrivateRamSelect = true;
            _memory.CurrentInstructionAddress = 0xC100;
            _memory.Reset();

            Assert.That(_memory.Acccon, Is.Zero);
            Assert.That(_memory.PrivateRamSelect, Is.False);
            Assert.That(_memory.CurrentInstructionAddress, Is.Zero);
            Assert.That(_memory.ReadByte(0x3000), Is.EqualTo(0x11));
            Assert.That(_memory.ReadDisplayByte(0x3000), Is.EqualTo(0x11));
            Assert.That(_memory.ReadByte(0xC000), Is.EqualTo(0xC0));
            _memory.SetAcccon(AllBit | FilingBit);
            Assert.That(_memory.ReadByte(0x3000), Is.EqualTo(0x22));
            Assert.That(_memory.ReadByte(0xC000), Is.EqualTo(0x51));
        }
    }
}
