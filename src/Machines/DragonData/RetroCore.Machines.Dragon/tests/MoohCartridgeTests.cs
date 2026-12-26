//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Dragon.Cartridge;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The MOOH cartridge on a Dragon 64: DAT paging, the constant page, write-through to the computer's RAM, the ROM
    /// bank register, and the 65SPI at $FF6C, all through the CPU's view of the bus.
    /// </summary>
    [TestFixture]
    [Category("Dragon64")]
    [Category("MOOH")]
    public class MoohCartridgeTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        private Dragon64Machine _machine = null!;
        private SystemBus.SystemBus _bus = null!;
        private MoohCartridge _mooh = null!;
        private byte[] _rom = null!;

        [SetUp]
        public void SetUp()
        {
            // 64 KB ROM: every byte of 8 KB bank b is $B0 + b, so a read tells which bank answered.
            _rom = new byte[0x10000];
            for (int i = 0; i < _rom.Length; i++)
            {
                _rom[i] = (byte)(0xB0 + (i >> 13));
            }

            _machine = new Dragon64Machine();
            _bus = (SystemBus.SystemBus)_machine.Bus;
            _mooh = _machine.InstallMoohCartridge(_rom);
            _machine.Reset();
        }

        private byte Read(uint address) => _bus.ReadMemory(address);

        private void Write(uint address, byte value) => _bus.WriteMemory(address, value);

        [Test]
        public void Reset_TaskRegistersReadBlock63_DatOff()
        {
            for (uint a = 0xFFA0; a <= 0xFFAF; a++)
            {
                Assert.That(Read(a), Is.EqualTo(0x3F), "task register $" + a.ToString("X4"));
            }

            Assert.That(_mooh.Dat.DatEnabled, Is.False);
            Assert.That(_mooh.Dat.CrmEnabled, Is.False);
            Assert.That(_mooh.Dat.Task, Is.EqualTo(0));
        }

        [Test]
        public void TaskRegisters_AreSixBits()
        {
            Write(0xFFA3, 0xFF);
            Assert.That(Read(0xFFA3), Is.EqualTo(0x3F));
            Write(0xFFA3, 0x45);
            Assert.That(Read(0xFFA3), Is.EqualTo(0x05));
        }

        [Test]
        public void Init0AndInit1_AreWriteOnly()
        {
            byte before90 = Read(0xFF90);
            byte before91 = Read(0xFF91);
            Write(0xFF90, 0x48);
            Write(0xFF91, 0x01);
            Assert.That(Read(0xFF90), Is.EqualTo(before90), "the MOOH does not drive $FF90 on a read");
            Assert.That(Read(0xFF91), Is.EqualTo(before91), "the MOOH does not drive $FF91 on a read");
            Assert.That(_mooh.Dat.DatEnabled, Is.True);
            Assert.That(_mooh.Dat.CrmEnabled, Is.True);
            Assert.That(_mooh.Dat.Task, Is.EqualTo(1));
        }

        [Test]
        public void DatOff_NothingIsMapped()
        {
            Write(0xFFA0, 5);
            Write(0x0123, 0x77);
            Assert.That(_mooh.Dat.Ram[5 * 0x2000 + 0x123], Is.EqualTo(0x00));
            Assert.That(Read(0x0123), Is.EqualTo(0x77));
        }

        [Test]
        public void DatOn_SegmentGoesToItsBlock_AndLowWritesAlsoReachComputerRam()
        {
            Write(0xFFA0, 5);
            Write(0xFF90, 0x40);
            Write(0x0123, 0xAB);
            Assert.That(_mooh.Dat.Ram[5 * 0x2000 + 0x123], Is.EqualTo(0xAB));
            Assert.That(_bus.ReadVideoMemory(0x0123), Is.EqualTo(0xAB), "below $8000 the computer's RAM is written too");

            // A read comes from the cartridge, not from the computer's RAM.
            _mooh.Dat.Ram[5 * 0x2000 + 0x123] = 0x11;
            Assert.That(Read(0x0123), Is.EqualTo(0x11));
        }

        [Test]
        public void DatOn_WritesAt8000AndUp_DoNotReachComputerRam()
        {
            Write(0xFFA4, 7);
            Write(0xFF90, 0x40);
            Write(0x8001, 0x5A);
            Assert.That(_mooh.Dat.Ram[7 * 0x2000 + 1], Is.EqualTo(0x5A));
            Assert.That(_bus.ReadVideoMemory(0x8001), Is.EqualTo(0x00), "the SAM selects ROM there, so no RAM write");
            Assert.That(Read(0x8001), Is.EqualTo(0x5A));
        }

        [Test]
        public void Block63_InSegments0To6_LeavesTheComputerMemory()
        {
            Write(0x0200, 0x42);
            Write(0xFF90, 0x40);
            Assert.That(Read(0x0200), Is.EqualTo(0x42), "block 63 in segment 0 is not mapped");
            Assert.That(Read(0xC000), Is.EqualTo(0xB0), "block 63 in segment 6 leaves the cartridge ROM visible");
        }

        [Test]
        public void Block63_InSegment7_IsCartridgeRam()
        {
            _mooh.Dat.Ram[63 * 0x2000 + 0x0010] = 0x99;
            Write(0xFF90, 0x40);
            Assert.That(Read(0xE010), Is.EqualTo(0x99));
        }

        [Test]
        public void TaskSelect_SwitchesRegisterSet()
        {
            Write(0xFFA0, 2);
            Write(0xFFA8, 9);
            _mooh.Dat.Ram[2 * 0x2000] = 0x22;
            _mooh.Dat.Ram[9 * 0x2000] = 0x99;
            Write(0xFF90, 0x40);
            Assert.That(Read(0x0000), Is.EqualTo(0x22));
            Write(0xFF91, 0x01);
            Assert.That(Read(0x0000), Is.EqualTo(0x99));
        }

        [Test]
        public void Crm_FE00PageIsBlock63Top_WhateverTheTask()
        {
            Write(0xFFA7, 2);
            Write(0xFF90, 0x48);
            Write(0xFE10, 0x3C);
            Assert.That(_mooh.Dat.Ram[63 * 0x2000 + 0x1F10], Is.EqualTo(0x3C));
            Assert.That(_mooh.Dat.Ram[2 * 0x2000 + 0x1E10], Is.EqualTo(0x00), "the task register is not used for $FExx");
        }

        [Test]
        public void Crm_VectorsShowTopSixteenBytesOfTheConstantPage()
        {
            byte romVector = Read(0xFFFE);
            _mooh.Dat.Ram[63 * 0x2000 + 0x1FFE] = 0x12;
            _mooh.Dat.Ram[63 * 0x2000 + 0x1FFF] = 0x34;
            Write(0xFF90, 0x40);
            Assert.That(Read(0xFFFE), Is.EqualTo(romVector), "without the CRM the vectors are the computer's");
            Write(0xFF90, 0x48);
            Assert.That(Read(0xFFFE), Is.EqualTo(0x12));
            Assert.That(Read(0xFFFF), Is.EqualTo(0x34));
            Assert.That(Read(0xFEFE), Is.EqualTo(0x12), "the same bytes as the top of the $FE00 page");
        }

        [Test]
        public void IoPage_IsNeverMapped()
        {
            byte pia = Read(0xFF22);
            Write(0xFF90, 0x48);
            Assert.That(Read(0xFF22), Is.EqualTo(pia));
            Assert.That(_mooh.Dat.Translate(0xFF22), Is.EqualTo(-1));
            Assert.That(_mooh.Dat.Translate(0xFFEF), Is.EqualTo(-1));
        }

        [Test]
        public void RomBank_ResetIs8KBank0_MirroredAcrossTheWindow()
        {
            Assert.That(Read(0xC000), Is.EqualTo(0xB0));
            Assert.That(Read(0xE000), Is.EqualTo(0xB0));
            Assert.That(Read(0xFEFF), Is.EqualTo(0xB0));
        }

        [Test]
        public void RomBank_8KAnd16KModes()
        {
            Write(0xFF64, 0x05);
            Assert.That(Read(0xC000), Is.EqualTo(0xB5));
            Assert.That(Read(0xE000), Is.EqualTo(0xB5));
            Write(0xFF64, 0x0A); // 16 KB mode, banks 2-3
            Assert.That(Read(0xC000), Is.EqualTo(0xB2));
            Assert.That(Read(0xE000), Is.EqualTo(0xB3));
        }

        [Test]
        public void RomBank_LockHoldsUntilReset()
        {
            Write(0xFF64, 0x13); // lock + bank 3
            Write(0xFF64, 0x01);
            Assert.That(Read(0xC000), Is.EqualTo(0xB3));
            _machine.Reset();
            Assert.That(Read(0xC000), Is.EqualTo(0xB0));
            Write(0xFF64, 0x01);
            Assert.That(Read(0xC000), Is.EqualTo(0xB1));
        }

        [Test]
        public void RomBank_SmallImageIsRepeated()
        {
            byte[] small = new byte[0x4000];
            small[0] = 0x5A;
            MoohRomBank bank = new MoohRomBank(small);
            bank.Write(0x07);
            Assert.That(bank.Window[0], Is.EqualTo(0x00));
            bank.Write(0x02);
            Assert.That(bank.Window[0], Is.EqualTo(0x5A), "bank 2 of a repeated 16 KB image is its first 8 KB");
            Assert.Throws<ArgumentException>(() => new MoohRomBank(new byte[0x3000]));
        }

        [Test]
        public void Spi65_IsAtFF6C()
        {
            Write(0xFF6F, 0x0E);
            Assert.That(Read(0xFF6F), Is.EqualTo(0x0E));
            Assert.That(_mooh.Spi.StartAddress, Is.EqualTo(0xFF6C));
        }

        [Test]
        public void MachineReset_PutsDatBack_ButKeepsRam()
        {
            Write(0xFFA0, 5);
            Write(0xFF90, 0x48);
            Write(0x0010, 0x66);
            _machine.Reset();
            Assert.That(_mooh.Dat.DatEnabled, Is.False);
            Assert.That(Read(0xFFA0), Is.EqualTo(0x3F));
            Assert.That(_mooh.Dat.Ram[5 * 0x2000 + 0x10], Is.EqualTo(0x66));
        }

        [Test]
        public void Chips_CarryMetadata_AndAreVisibleToTheChipBrowser()
        {
            Assert.That(((IChip)_mooh.Dat).GetChipMetadata(), Is.Not.Null);
            Assert.That(((IChip)_mooh.RomBank).GetChipMetadata(), Is.Not.Null);
            Assert.That(((IChip)_mooh.Spi).GetChipMetadata(), Is.Not.Null);
            Assert.That(((IChip)_mooh.SdCard).GetChipMetadata(), Is.Not.Null);
            System.Collections.Generic.IReadOnlyList<IChip> registered = _bus.GetRegisteredDevices();
            bool dat = false;
            bool rom = false;
            for (int i = 0; i < registered.Count; i++)
            {
                dat |= ReferenceEquals(registered[i], _mooh.Dat);
                rom |= ReferenceEquals(registered[i], _mooh.RomBank);
            }

            Assert.That(dat && rom, Is.True);
        }
    }
}
