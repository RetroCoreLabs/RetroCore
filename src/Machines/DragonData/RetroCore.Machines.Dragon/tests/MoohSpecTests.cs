//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References, all by Tormod Volden, who made the board:
//   [forum]  "The MOOH memory & SPI board", World of Dragon forum, September 2017 (topic 5629)
//   [fuzix]  FUZIX, Kernel/platform/platform-dragon-mooh: README, crt0.s, mem-mooh.s, dragon.s, config.h;
//            Kernel/platform/platform-dragon-nx32/mem-nx32-mooh.s
//   [sdboot] SDBOOT boot loader, gitlab.com/tormod/sdboot, branch mooh: standalone.s, spi.s
//   [level2] NitrOS-9 Level 2 for the MOOH, gitlab.com/tormod/level2mooh: modules/kernel/krn.asm
//   [multi]  Multi-ROM menu, gitlab.com/mooh-board/multi-rom: runmenu.asm
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Dragon.Cartridge;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The MOOH cartridge against what its maker wrote about it and what his programs for it count on.
    /// </summary>
    [TestFixture]
    [Category("Dragon64")]
    [Category("MOOH")]
    public class MoohSpecTests
    {
        private const int Block = 0x2000;
        private const byte MapOn = 0x40;
        private const byte PageOn = 0x08;

        private Dragon64Machine _machine = null!;
        private SystemBus.SystemBus _bus = null!;
        private MoohCartridge _mooh = null!;

        /// <summary>
        /// A Dragon 64 needs its BASIC ROMs.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        /// <summary>
        /// A Dragon 64 with the board, and an EPROM with $B0 to $B7 in its eight parts of 8 KB.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            byte[] rom = new byte[0x10000];
            for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(0xB0 + (i >> 13));
            _machine = new Dragon64Machine();
            _bus = (SystemBus.SystemBus)_machine.Bus;
            _mooh = _machine.InstallMoohCartridge(rom);
            _machine.Reset();
        }

        private byte Read(uint address) => _bus.ReadMemory(address);

        private void Write(uint address, byte value) => _bus.WriteMemory(address, value);

        /// <summary>
        /// Two sets of eight registers, $FFA0-$FFA7 and $FFA8-$FFAF; $FF91 bit 0 chooses one ([forum]).
        /// </summary>
        [Test]
        public void EverySegmentOfBothTasks_ShowsTheBlockInItsRegister()
        {
            byte[] ram = _mooh.Dat.Ram;
            for (int block = 0; block < MoohDat.BlockCount; block++)
            {
                ram[(block * Block) + 0x0123] = (byte)(0x80 + block);
                ram[(block * Block) + 0x1DFF] = (byte)(0x40 + block);
            }

            for (uint i = 0; i < 16; i++) Write(0xFFA0 + i, (byte)(10 + (i * 3)));
            Write(0xFF90, MapOn);
            for (int task = 0; task < 2; task++)
            {
                Write(0xFF91, (byte)task);
                Assert.That(_mooh.Dat.Task, Is.EqualTo(task));
                for (int segment = 0; segment < 8; segment++)
                {
                    int block = 10 + (((task * 8) + segment) * 3);
                    uint start = (uint)(segment * Block);
                    string where = "task " + task + " segment " + segment;
                    Assert.That(_mooh.Dat.GetTaskRegister(task, segment), Is.EqualTo(block), where);
                    Assert.That(Read(start + 0x0123), Is.EqualTo(0x80 + block), where);
                    Assert.That(Read(start + 0x1DFF), Is.EqualTo(0x40 + block), where);
                }
            }
        }

        /// <summary>
        /// The mapping is $FF90 bit 6, the page bit 3, the task $FF91 bit 0, and no other bit does it ([forum]).
        /// </summary>
        [Test]
        public void EachControlBit_DoesItsOwnThingOnly()
        {
            MoohDat dat = new MoohDat();
            for (int bit = 0; bit < 8; bit++)
            {
                dat.WriteByte(0xFF90, (byte)(1 << bit));
                Assert.That(dat.DatEnabled, Is.EqualTo(bit == 6), "$FF90 bit " + bit);
                Assert.That(dat.CrmEnabled, Is.EqualTo(bit == 3), "$FF90 bit " + bit);
                dat.WriteByte(0xFF91, (byte)(1 << bit));
                Assert.That(dat.Task, Is.EqualTo(bit == 0 ? 1 : 0), "$FF91 bit " + bit);
            }
        }

        /// <summary>
        /// NitrOS-9 writes $6C and FUZIX $48; both mean mapping and page on ([level2] rel.asm, [fuzix] crt0.s).
        /// </summary>
        [TestCase(0x6C)]
        [TestCase(0x48)]
        public void TheValuesOfTheTwoSystems_TurnBothOn(byte value)
        {
            Write(0xFF90, value);
            Assert.That(_mooh.Dat.DatEnabled && _mooh.Dat.CrmEnabled, Is.True);
        }

        /// <summary>
        /// A write below $8000 also reaches the computer, one above does not, even when the SAM maps RAM there
        /// ([fuzix] README, "About the memory map").
        /// </summary>
        [Test]
        public void Writes_ReachTheLowerHalfOfTheComputerOnly()
        {
            Write(0xFFDF, 0);               // SAM: RAM everywhere
            Write(0x7FFF, 0x11);
            Write(0x8000, 0x22);
            Write(0xFFA3, 1);
            Write(0xFFA4, 2);
            Write(0xFF90, MapOn);
            Write(0x7FFF, 0x33);
            Write(0x8000, 0x44);
            Assert.That(Read(0x7FFF), Is.EqualTo(0x33));
            Assert.That(Read(0x8000), Is.EqualTo(0x44));
            Write(0xFF90, 0);
            Assert.That(Read(0x7FFF), Is.EqualTo(0x33), "the lower half is written too");
            Assert.That(Read(0x8000), Is.EqualTo(0x22), "the upper half is not");
        }

        /// <summary>
        /// $3F in the segments at $8000 and $A000 shows the BASIC ROMs ([multi] "map BASIC ROMs", [sdboot] _dputs).
        /// </summary>
        [Test]
        public void Block63_At8000AndA000_ShowsBasic()
        {
            byte low = Read(0x8123);
            byte high = Read(0xA123);
            _mooh.Dat.Ram.AsSpan().Fill((byte)~low);
            _mooh.Dat.Ram[(5 * Block) + 0x123] = (byte)~high;
            Write(0xFFA4, 4);
            Write(0xFFA5, 5);
            Write(0xFF90, MapOn);
            Assert.That(Read(0x8123), Is.Not.EqualTo(low));
            Assert.That(Read(0xA123), Is.Not.EqualTo(high));
            Write(0xFFA4, 0x3F);
            Write(0xFFA5, 0x3F);
            Assert.That(Read(0x8123), Is.EqualTo(low));
            Assert.That(Read(0xA123), Is.EqualTo(high));
        }

        /// <summary>
        /// $3F at $C000 shows the cartridge ROM, as the hash routine of FUZIX needs ([fuzix] dragon.s, _cart_hash).
        /// </summary>
        [Test]
        public void Block63_AtC000_ShowsTheCartridgeRom()
        {
            Write(0xFFA6, 2);
            Write(0xFF90, MapOn);
            Assert.That(Read(0xC000), Is.EqualTo(0x00));
            Write(0xFFA6, 0x3F);
            Assert.That(Read(0xC000), Is.EqualTo(0xB0));
        }

        /// <summary>
        /// Block 63 in any segment but the last is not RAM: a write goes to the computer alone ([fuzix]
        /// mem-nx32-mooh.s, "last page 0x3F cannot be mapped here"; README, "the only place we can map it").
        /// </summary>
        [Test]
        public void Block63_IsRamAtE000Only([Values(0, 1)] int task, [Range(0, 7)] int segment)
        {
            MoohDat dat = new MoohDat();
            dat.WriteByte(0xFF91, (byte)task);
            dat.WriteByte(0xFF90, MapOn);
            uint address = (uint)((segment * Block) + 0x10);
            Assert.That(dat.Translate(address), Is.EqualTo(segment == 7 ? (63 * Block) + 0x10 : -1));
            dat.WriteByte((uint)(0xFFA0 + (task * 8) + segment), 0x3E);
            Assert.That(dat.Translate(address), Is.EqualTo((62 * Block) + 0x10));
        }

        /// <summary>
        /// The memory test of the NitrOS-9 kernel: block $40 is block 0 again ([level2] krn.asm). FUZIX has the
        /// same in config.h: "the MOOH has no invalid value".
        /// </summary>
        [Test]
        public void TheMemoryTestOfNitrOS9_Finds64Blocks()
        {
            const uint scratch = 0x0200;
            Write(0xFFA0, 0);
            Write(0xFF90, MapOn);
            Write(scratch, 0);
            int block = 8;
            do
            {
                block <<= 1;
                Write(0xFFA5, (byte)block);
                Write(0xA000 + scratch, 1);
            }
            while (Read(scratch) != 1 && block < 0x100);
            Assert.That(block, Is.EqualTo(64));
        }

        /// <summary>
        /// The memory test of FUZIX counts blocks 4 to $3E in the segment at $8000 ([fuzix] mem-nx32-mooh.s,
        /// size_ram).
        /// </summary>
        [Test]
        public void TheMemoryTestOfFuzix_FindsEveryBlockBut63()
        {
            Write(0xFF90, MapOn);
            for (int block = 4; block < 0x3F; block++)
            {
                Write(0xFFA4, (byte)block);
                Write(0x8000, 0);
            }

            for (int block = 4; block < 0x3F; block++)
            {
                Write(0xFFA4, (byte)block);
                Assert.That(Read(0x8000), Is.EqualTo(0x00), "block " + block + " is not one seen before");
                Write(0x8000, 0xA5);
                Assert.That(Read(0x8000), Is.EqualTo(0xA5), "block " + block);
            }
        }

        /// <summary>
        /// A program reads two registers, changes them and puts them back ([fuzix] mem-mooh.s, copybank).
        /// </summary>
        [Test]
        public void TaskRegisters_CanBeSavedAndPutBack()
        {
            Write(0xFFA4, 0x12);
            Write(0xFFAD, 0x34);
            byte first = Read(0xFFA4);
            byte second = Read(0xFFAD);
            Write(0xFFA4, 1);
            Write(0xFFAD, 2);
            Write(0xFFA4, first);
            Write(0xFFAD, second);
            Assert.That(_mooh.Dat.GetTaskRegister(0, 4), Is.EqualTo(0x12));
            Assert.That(_mooh.Dat.GetTaskRegister(1, 5), Is.EqualTo(0x34));
        }

        /// <summary>
        /// The page at $FE00 is the same whatever is in the registers and whichever task runs ([forum]).
        /// </summary>
        [Test]
        public void TheConstantPage_StaysWhenTheMappingChanges()
        {
            Write(0xFFA7, 3);
            Write(0xFFAF, 4);
            Write(0xFF90, MapOn | PageOn);
            for (uint i = 0; i < 0x100; i++) Write(0xFE00 + i, (byte)(i ^ 0x5A));
            Write(0xFF91, 1);
            Write(0xFFAF, 9);
            for (uint i = 0; i < 0x100; i++)
            {
                Assert.That(Read(0xFE00 + i), Is.EqualTo((byte)(i ^ 0x5A)), "$FE" + i.ToString("X2"));
            }

            Write(0xFDFF, 0x77);
            Assert.That(_mooh.Dat.Ram[(9 * Block) + 0x1DFF], Is.EqualTo(0x77), "$FDFF is the last mapped address");
            Write(0xFF90, MapOn);
            Assert.That(Read(0xFE10), Is.EqualTo(0x00), "page off: the block of the segment shows");
        }

        /// <summary>
        /// The top 16 bytes of the page show at $FFF0-$FFFF, all of them, and only then ([forum]; [level2] krn.asm,
        /// "top of CRM is mirrored to vector table at FFF0").
        /// </summary>
        [Test]
        public void TheVectors_AreTheTopOfTheConstantPage()
        {
            byte[] before = new byte[16];
            for (uint i = 0; i < 16; i++) before[i] = Read(0xFFF0 + i);
            Write(0xFF90, MapOn | PageOn);
            for (uint i = 0; i < 16; i++) Write(0xFEF0 + i, (byte)(0xC0 + i));
            for (uint i = 0; i < 16; i++) Assert.That(Read(0xFFF0 + i), Is.EqualTo((byte)(0xC0 + i)));
            Write(0xFF90, MapOn);
            for (uint i = 0; i < 16; i++) Assert.That(Read(0xFFF0 + i), Is.EqualTo(before[i]), "page off");
        }

        /// <summary>
        /// A choice, which no page of the maker tells: the page bit alone, without the mapping bit, shows no RAM.
        /// </summary>
        [Test]
        public void ThePageBitAlone_ShowsNothing()
        {
            MoohDat dat = new MoohDat();
            dat.WriteByte(0xFF90, PageOn);
            Assert.That(dat.Translate(0xFE00), Is.EqualTo(-1));
            Assert.That(dat.Translate(0xFFF0), Is.EqualTo(-1));
        }

        /// <summary>
        /// $FF00-$FFEF is never RAM ([fuzix] README, "The upper 256 bytes at FF00 always map I/O").
        /// </summary>
        [Test]
        public void TheIoPage_IsNeverMapped()
        {
            MoohDat dat = new MoohDat();
            dat.WriteByte(0xFFA7, 5);
            for (int page = 0; page < 2; page++)
            {
                dat.WriteByte(0xFF90, (byte)(MapOn | (page * PageOn)));
                for (uint address = 0xFF00; address < 0xFFF0; address++)
                {
                    Assert.That(dat.Translate(address), Is.EqualTo(-1), "$" + address.ToString("X4"));
                }

                Assert.That(dat.Translate(0xFFF0) >= 0, Is.EqualTo(page == 1));
                Assert.That(dat.Translate(0xFDFF), Is.EqualTo((5 * Block) + 0x1DFF));
            }
        }

        /// <summary>
        /// Two systems set the board up in their own way; here is the whole FUZIX start, with its copy of bank 3 into
        /// bank $3F while the page is on ([fuzix] crt0.s).
        /// </summary>
        [Test]
        public void TheStartOfFuzix_EndsWithItsVectorsInPlace()
        {
            byte[] ram = _mooh.Dat.Ram;
            for (int i = 0; i < 0x1F00; i++) ram[(3 * Block) + i] = (byte)(i * 7);
            Write(0xFFA0, 4);
            Write(0xFFA8, 4);
            Write(0xFF90, 64 + 8);
            Write(0xFFA6, 3);
            Write(0xFFA7, 0x3F);
            for (uint from = 0xC000; from < 0xDF00; from++) Write(from + 0x2000, Read(from));
            Write(0xFFA6, 2);
            Write(0xFF91, 1);               // a user program runs
            Write(0xFFAF, 0x10);
            for (uint i = 0; i < 16; i++) Assert.That(Read(0xFFF0 + i), Is.EqualTo((byte)((0x1EF0 + i) * 7)));
            Write(0xFF91, 0);
            Assert.That(Read(0xE123), Is.EqualTo(unchecked((byte)(0x0123 * 7))));
        }

        /// <summary>
        /// Only $FF90, $FF91 and $FFA0-$FFAF belong to the mapping ([forum]).
        /// </summary>
        [Test]
        public void TheOtherAddressesOfTheRange_AreLeftAlone()
        {
            MoohDat dat = new MoohDat();
            for (uint address = 0xFF80; address < 0xFFC0; address++)
            {
                bool register = address is 0xFF90 or 0xFF91 or (>= 0xFFA0 and <= 0xFFAF);
                Assert.That(dat.IsMappedAddress(address), Is.EqualTo(register), "$" + address.ToString("X4"));
                Assert.That(dat.TryWriteRegister(address, 0), Is.EqualTo(register), "$" + address.ToString("X4"));
                Assert.That(dat.TryReadRegister(address, out _), Is.EqualTo(address is >= 0xFFA0 and <= 0xFFAF));
            }
        }

        /// <summary>
        /// A reset turns the mapping off and gives every register of both tasks block 63; the RAM stays.
        /// </summary>
        [Test]
        public void Reset_TurnsTheMappingOff()
        {
            for (uint i = 0; i < 16; i++) Write(0xFFA0 + i, (byte)i);
            Write(0xFF91, 1);
            Write(0xFF90, MapOn | PageOn);
            Write(0x2000, 0x99);
            Write(0xFF64, 0x1A);
            _mooh.Reset();
            Assert.That(_mooh.Dat.DatEnabled || _mooh.Dat.CrmEnabled, Is.False);
            Assert.That(_mooh.Dat.Task, Is.EqualTo(0));
            for (int i = 0; i < 16; i++) Assert.That(_mooh.Dat.GetTaskRegister(i >> 3, i & 7), Is.EqualTo(63));
            Assert.That(_mooh.Dat.Ram[9 * Block], Is.EqualTo(0x99));
            Assert.That(_mooh.RomBank.Config, Is.EqualTo(0));
            Assert.That(_mooh.Dat.Translate(0xE000), Is.EqualTo(-1));
            _mooh.PowerOn();
            Assert.That(_mooh.Dat.Ram[9 * Block], Is.EqualTo(0x00), "power off and on");
        }

        /// <summary>
        /// RAM mapped at $C000 hides the cartridge ROM: the multi-ROM menu starts its copy of a ROM there ([multi]).
        /// </summary>
        [Test]
        public void MappedRam_HidesTheCartridgeRom()
        {
            Write(0xFFA6, 2);
            Write(0xFFA7, 3);
            Write(0xFF90, MapOn);
            Write(0xC000, 0x12);
            Write(0xFEFF, 0x34);
            Assert.That(Read(0xC000), Is.EqualTo(0x12));
            Assert.That(Read(0xFEFF), Is.EqualTo(0x34));
            Write(0xFF90, 0);
            Assert.That(Read(0xC000), Is.EqualTo(0xB0));
            Assert.That(Read(0xFEFF), Is.EqualTo(0xB0));
        }

        /// <summary>
        /// The ROM register as RetroCore has it. The maker's pages do not describe it.
        /// </summary>
        [Test]
        public void RomRegister_EveryBank()
        {
            for (int bank = 0; bank < 8; bank++)
            {
                Write(0xFF64, (byte)bank);
                Assert.That(Read(0xC000), Is.EqualTo(0xB0 + bank));
                Assert.That(Read(0xFEFF), Is.EqualTo(0xB0 + bank));
                Write(0xFF64, (byte)(0x08 | bank));
                Assert.That(Read(0xDFFF), Is.EqualTo(0xB0 + (bank & 6)));
                Assert.That(Read(0xE000), Is.EqualTo(0xB0 + (bank | 1)));
                Assert.That(Read(0xFEFF), Is.EqualTo(0xB0 + (bank | 1)));
            }

            Assert.That(_mooh.RomBank.RomOffset(0xE123), Is.EqualTo(0xE123), "16 KB mode, bank 7");
        }

        /// <summary>
        /// An EPROM image of 8 to 64 KB fills the socket; other sizes are refused.
        /// </summary>
        [Test]
        public void RomImage_Sizes([Values(0x2000, 0x4000, 0x8000, 0x10000)] int size)
        {
            byte[] image = new byte[size];
            for (int i = 0; i < size; i++) image[i] = (byte)(i >> 13);
            MoohRomBank rom = new MoohRomBank(image);
            for (int bank = 0; bank < 8; bank++)
            {
                rom.Write((byte)bank);
                Assert.That(rom.Window[0], Is.EqualTo(bank % (size >> 13)));
            }

            Assert.Throws<ArgumentException>(() => new MoohRomBank(new byte[size + 1]));
            Assert.Throws<ArgumentException>(() => new MoohRomBank(Array.Empty<byte>()));
        }

        /// <summary>
        /// The check SDBOOT makes before it uses the board ([sdboot] spi.s, _spi_setup).
        /// </summary>
        [Test]
        public void TheCheckOfSdboot_FindsThe65Spi()
        {
            Write(0xFF6D, 0x00);
            Write(0xFF6F, 0x0F);
            Assert.That(Read(0xFF6F), Is.EqualTo(0x0F));
            Read(0xFF6C);
            Assert.That(Read(0xFF6D) & 0x80, Is.EqualTo(0));
            Write(0xFF6C, 0x00);
            Assert.That(Read(0xFF6D) & 0x80, Is.EqualTo(0));
        }

        /// <summary>
        /// The card is on select line 0 ([sdboot] kernel.def, "hardcode SEL0 for now"): CMD0 is answered there and on
        /// no other line.
        /// </summary>
        [TestCase(0x0E, 0x01)]
        [TestCase(0x0D, 0xFF)]
        [TestCase(0x0B, 0xFF)]
        [TestCase(0x07, 0xFF)]
        public void TheSdCard_IsOnTheFirstSelectLine(byte select, byte answer)
        {
            byte[] image = new byte[1024 * 1024];
            Assert.That(_machine.StorageManager.MountFromData(MoohCartridge.SdControllerId, 0, "card", image, true), Is.True);
            byte[] command = { 0x40, 0, 0, 0, 0, 0x95 };
            Write(0xFF6F, select);
            for (int i = 0; i < command.Length; i++) Shift(command[i]);
            byte seen = 0xFF;
            for (int i = 0; i < 8 && seen == 0xFF; i++) seen = Shift(0xFF);
            Assert.That(seen, Is.EqualTo(answer));
        }

        /// <summary>
        /// The fast clock of SDBOOT: $04 and divisor 1, on the external clock. The next instruction finds the byte
        /// done ([sdboot] spi.s, "we don't poll the busy bits").
        /// </summary>
        [Test]
        public void TheExternalClock_IsFastEnoughToSkipTheBusyTest()
        {
            Write(0xFF6D, 0x04);
            Write(0xFF6E, 0x01);
            Write(0xFF6C, 0xFF);
            _mooh.Spi.Tick();
            _mooh.Spi.Tick();
            Assert.That(Read(0xFF6D) & 0x20, Is.EqualTo(0));
        }

        /// <summary>
        /// A reset lets go of the card; the card itself has no reset line.
        /// </summary>
        [Test]
        public void Reset_DeselectsTheCard()
        {
            Write(0xFF6F, 0x0E);
            _mooh.Reset();
            Assert.That(_mooh.Spi.Bus.SelectLineLevels, Is.EqualTo(0xFF));
        }

        /// <summary>
        /// A second board in the same machine works in full: its registers, its ROM and its SD card.
        /// </summary>
        [Test]
        public void ABoardFittedLater_TakesOver()
        {
            byte[] image = new byte[0x2000];
            Array.Fill(image, (byte)0x5C);
            MoohCartridge first = _mooh;
            MoohCartridge second = _machine.InstallMoohCartridge(image);
            Write(0xFFA0, 6);
            Write(0xFF90, MapOn);
            Write(0x0000, 0x21);
            Assert.That(second.Dat.Ram[6 * Block], Is.EqualTo(0x21));
            Assert.That(first.Dat.DatEnabled, Is.False);
            Write(0xFF6F, 0x0B);
            Assert.That(second.Spi.PeekByte(0xFF6F), Is.EqualTo(0x0B));

            byte[] card = new byte[1024 * 1024];
            Assert.That(_machine.StorageManager.MountFromData(MoohCartridge.SdControllerId, 0, "card", card, true), Is.True);
            Assert.That(second.SdCard.IsMounted, Is.True);
            Assert.That(second.SdCard.CapacityBlocks, Is.EqualTo(2048));
            second.Uninstall();
            Assert.That(second.SdCard.IsMounted, Is.False, "the card comes out with the board");
        }

        /// <summary>
        /// A look by the debugger changes nothing and shows the registers a program cannot read.
        /// </summary>
        [Test]
        public void ALook_ShowsTheWriteOnlyRegisters()
        {
            Write(0xFF90, 0x40);
            Write(0xFF91, 0x01);
            Write(0xFF64, 0x0B);
            Assert.That(((IMemoryDevice)_mooh.Dat).PeekByte(0xFF90), Is.EqualTo(0x40));
            Assert.That(((IMemoryDevice)_mooh.Dat).PeekByte(0xFF91), Is.EqualTo(0x01));
            Assert.That(((IMemoryDevice)_mooh.Dat).PeekByte(0xFFAF), Is.EqualTo(0x3F));
            Assert.That(((IMemoryDevice)_mooh.RomBank).PeekByte(0xFF64), Is.EqualTo(0x0B));
        }

        // One byte over the SPI bus, as _sd_spi_transmit_byte and _sd_spi_receive_byte do it.
        private byte Shift(byte value)
        {
            Write(0xFF6C, value);
            int ticks = 0;
            while ((Read(0xFF6D) & 0x20) != 0)
            {
                _mooh.Spi.Tick();
                Assert.That(++ticks, Is.LessThan(100), "the byte never ends");
            }

            return Read(0xFF6C);
        }
    }
}
