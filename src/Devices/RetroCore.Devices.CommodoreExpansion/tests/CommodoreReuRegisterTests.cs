//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// Every register rule of the Commodore RAM Expansion Unit, on the device alone with a
    /// made-up computer side (<see cref="FakeExpansionPort"/>). Each test names where its rule
    /// comes from, with the short names <see cref="CommodoreReu"/> uses: HABLE (Commodore
    /// Hacking issue 8), GUIDE (Super 1750 Clone user's guide, programmer's reference), OTHER
    /// (not measured).
    /// </summary>
    [TestFixture]
    public class CommodoreReuRegisterTests
    {
        private const uint Status = 0xDF00;
        private const uint Command = 0xDF01;
        private const uint ComputerLow = 0xDF02;
        private const uint ComputerHigh = 0xDF03;
        private const uint ReuLow = 0xDF04;
        private const uint ReuHigh = 0xDF05;
        private const uint Bank = 0xDF06;
        private const uint LengthLow = 0xDF07;
        private const uint LengthHigh = 0xDF08;
        private const uint InterruptMask = 0xDF09;
        private const uint AddressControl = 0xDF0A;

        // Command bytes: execute + start at once + kind.
        private const byte StashNow = 0x90;
        private const byte FetchNow = 0x91;
        private const byte SwapNow = 0x92;
        private const byte VerifyNow = 0x93;

        private FakeExpansionPort _port = null!;
        private CommodoreReu _reu = null!;

        /// <summary>A 1750 plugged into the made-up port.</summary>
        [SetUp]
        public void SetUp()
        {
            Plug(CommodoreReuModel.Reu1750);
        }

        /// <summary>A debugger's look at the status register shows its bits and does not clear them; a read does.</summary>
        [Test]
        public void ALookAtTheStatus_ClearsNothing()
        {
            _reu.WriteIo(Command, StashNow);
            byte status = _reu.PeekIo(Status);

            Assert.That(status & 0x40, Is.EqualTo(0x40), "end of block");
            Assert.That(_reu.PeekIo(Status), Is.EqualTo(status), "the second look");
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(status), "the read");
            Assert.That(_reu.PeekIo(Status) & 0x40, Is.Zero, "after the read");
        }

        // ── Start values and plain register behaviour ──

        /// <summary>HABLE: the size bit of the status register is set on the 1764 and 1750, clear on the 1700; the version reads 0.</summary>
        [TestCase(CommodoreReuModel.Reu1700, 0x00, 128 * 1024)]
        [TestCase(CommodoreReuModel.Reu1764, 0x10, 256 * 1024)]
        [TestCase(CommodoreReuModel.Reu1750, 0x10, 512 * 1024)]
        public void StatusSizeBit_AndMemorySize_PerModel(CommodoreReuModel model, int status, int bytes)
        {
            Plug(model);
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(status));
            Assert.That(_reu.MemorySize, Is.EqualTo(bytes));
            Assert.That(_reu.Model, Is.EqualTo(model));
        }

        /// <summary>OTHER: the register values after a reset. HABLE: the bits that are not there read 1.</summary>
        [Test]
        public void Reset_PutsTheRegistersToTheirStartValues()
        {
            Assert.That(_reu.ReadIo(Command), Is.EqualTo(0x10), "command");
            Assert.That(_reu.ReadIo(ComputerLow), Is.EqualTo(0x00));
            Assert.That(_reu.ReadIo(ComputerHigh), Is.EqualTo(0x00));
            Assert.That(_reu.ReadIo(ReuLow), Is.EqualTo(0x00));
            Assert.That(_reu.ReadIo(ReuHigh), Is.EqualTo(0x00));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xF8), "bank 0, bits 7-3 read 1");
            Assert.That(_reu.ReadIo(LengthLow), Is.EqualTo(0xFF));
            Assert.That(_reu.ReadIo(LengthHigh), Is.EqualTo(0xFF));
            Assert.That(_reu.ReadIo(InterruptMask), Is.EqualTo(0x1F), "nothing enabled, bits 4-0 read 1");
            Assert.That(_reu.ReadIo(AddressControl), Is.EqualTo(0x3F), "both counting, bits 5-0 read 1");
        }

        /// <summary>HABLE section 3: values written to $DF02-$DF05 stay there (how a program finds the unit).</summary>
        [Test]
        public void AddressAndLengthRegisters_ReadBackWhatWasWritten()
        {
            _reu.WriteIo(ComputerLow, 0x01);
            _reu.WriteIo(ComputerHigh, 0x02);
            _reu.WriteIo(ReuLow, 0x03);
            _reu.WriteIo(ReuHigh, 0x04);
            _reu.WriteIo(LengthLow, 0x55);
            _reu.WriteIo(LengthHigh, 0xAA);
            Assert.That(_reu.ReadIo(ComputerLow), Is.EqualTo(0x01));
            Assert.That(_reu.ReadIo(ComputerHigh), Is.EqualTo(0x02));
            Assert.That(_reu.ReadIo(ReuLow), Is.EqualTo(0x03));
            Assert.That(_reu.ReadIo(ReuHigh), Is.EqualTo(0x04));
            Assert.That(_reu.ReadIo(LengthLow), Is.EqualTo(0x55));
            Assert.That(_reu.ReadIo(LengthHigh), Is.EqualTo(0xAA));
        }

        /// <summary>HABLE: bank bits 2-0 are valid and the others always set; $DF09 bits 4-0 and $DF0A bits 5-0 are unused and set.</summary>
        [Test]
        public void UnusedBits_ReadAsOne_WhateverIsWritten()
        {
            _reu.WriteIo(Bank, 0x05);
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xFD));
            _reu.WriteIo(Bank, 0x00);
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xF8));

            _reu.WriteIo(InterruptMask, 0x00);
            Assert.That(_reu.ReadIo(InterruptMask), Is.EqualTo(0x1F));
            _reu.WriteIo(InterruptMask, 0xE0);
            Assert.That(_reu.ReadIo(InterruptMask), Is.EqualTo(0xFF));

            _reu.WriteIo(AddressControl, 0x00);
            Assert.That(_reu.ReadIo(AddressControl), Is.EqualTo(0x3F));
            _reu.WriteIo(AddressControl, 0x80);
            Assert.That(_reu.ReadIo(AddressControl), Is.EqualTo(0xBF));
            _reu.WriteIo(AddressControl, 0x40);
            Assert.That(_reu.ReadIo(AddressControl), Is.EqualTo(0x7F));
        }

        /// <summary>HABLE: the status register is read only.</summary>
        [Test]
        public void StatusRegister_IgnoresWrites()
        {
            _reu.WriteIo(Status, 0xFF);
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x10));
        }

        /// <summary>
        /// OTHER: the eleven registers repeat every 32 addresses through $DF00-$DFFF and the 21
        /// addresses after them read $FF. The unit does not answer $DE00-$DEFF.
        /// </summary>
        [Test]
        public void RegisterAddresses_RepeatEvery32_AndTheRestReadsFF()
        {
            _reu.WriteIo(ComputerLow, 0x5A);
            Assert.That(_reu.ReadIo(0xDF22), Is.EqualTo(0x5A), "$DF22 is $DF02 again");
            Assert.That(_reu.ReadIo(0xDFE2), Is.EqualTo(0x5A), "$DFE2 is $DF02 again");
            _reu.WriteIo(0xDF43, 0x77);
            Assert.That(_reu.ReadIo(ComputerHigh), Is.EqualTo(0x77), "a write to $DF43 lands in $DF03");
            for (uint address = 0xDF0B; address <= 0xDF1F; address++)
            {
                Assert.That(_reu.ReadIo(address), Is.EqualTo(0xFF), "address $" + address.ToString("X4"));
            }

            _reu.WriteIo(0xDE02, 0x11);
            Assert.That(_reu.ReadIo(0xDE02), Is.EqualTo(0xFF), "I/O 1 is not the unit's");
            Assert.That(_reu.ReadIo(ComputerLow), Is.EqualTo(0x5A), "and a write there changes nothing");
        }

        // ── The four kinds of transfer ──

        /// <summary>
        /// HABLE section 4 (kind 0, computer to unit). GUIDE: afterwards both address registers
        /// point past the block and the byte counter reads 1. Status: end of block.
        /// </summary>
        [Test]
        public void Stash_CopiesComputerMemoryIntoTheUnit()
        {
            FillComputer(0x0400, 0x400, seed: 3);
            SetBlock(computer: 0x0400, reu: 0x1234, bank: 2, length: 0x400);
            _reu.WriteIo(Command, StashNow);

            for (int i = 0; i < 0x400; i++)
            {
                Assert.That(_reu.Memory[0x21234 + i], Is.EqualTo(Pattern(i, 3)), "unit byte " + i);
            }
            Assert.That(_reu.Memory[0x21233], Is.EqualTo(0), "the byte before the block");
            Assert.That(_reu.Memory[0x21634], Is.EqualTo(0), "the byte after the block");
            Assert.That(_port.WriteCount, Is.EqualTo(0), "the computer's memory was only read");

            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x50), "end of block + size");
            Assert.That(ComputerAddress(), Is.EqualTo(0x0800));
            Assert.That(ReuAddress(), Is.EqualTo(0x1634));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xFA));
            Assert.That(Length(), Is.EqualTo(1));
        }

        /// <summary>HABLE section 4 (kind 1, unit to computer).</summary>
        [Test]
        public void Fetch_CopiesTheUnitsMemoryIntoTheComputer()
        {
            FillUnit(0x70000, 0x200, seed: 9);
            SetBlock(computer: 0xC000, reu: 0x0000, bank: 7, length: 0x200);
            _reu.WriteIo(Command, FetchNow);

            for (int i = 0; i < 0x200; i++)
            {
                Assert.That(_port.Ram[0xC000 + i], Is.EqualTo(Pattern(i, 9)), "computer byte " + i);
            }
            Assert.That(_port.Ram[0xBFFF], Is.EqualTo(0));
            Assert.That(_port.Ram[0xC200], Is.EqualTo(0));
            Assert.That(_port.ReadCount, Is.EqualTo(0), "the computer's memory was only written");
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x50));
            Assert.That(ComputerAddress(), Is.EqualTo(0xC200));
            Assert.That(ReuAddress(), Is.EqualTo(0x0200));
            Assert.That(Length(), Is.EqualTo(1));
        }

        /// <summary>HABLE section 5 (kind 2): the two blocks change places.</summary>
        [Test]
        public void Swap_ExchangesTheTwoBlocks()
        {
            FillComputer(0x2000, 0x100, seed: 1);
            FillUnit(0x10000, 0x100, seed: 2);
            SetBlock(computer: 0x2000, reu: 0x0000, bank: 1, length: 0x100);
            _reu.WriteIo(Command, SwapNow);

            for (int i = 0; i < 0x100; i++)
            {
                Assert.That(_port.Ram[0x2000 + i], Is.EqualTo(Pattern(i, 2)), "computer byte " + i);
                Assert.That(_reu.Memory[0x10000 + i], Is.EqualTo(Pattern(i, 1)), "unit byte " + i);
            }
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x50));
            Assert.That(ComputerAddress(), Is.EqualTo(0x2100));
            Assert.That(ReuAddress(), Is.EqualTo(0x0100));
            Assert.That(Length(), Is.EqualTo(1));
        }

        /// <summary>HABLE section 5 (kind 3): equal blocks end with end of block and no fault; nothing is moved.</summary>
        [Test]
        public void Verify_OfEqualBlocks_SetsEndOfBlockOnly()
        {
            FillComputer(0x3000, 0x80, seed: 5);
            FillUnit(0x00100, 0x80, seed: 5);
            SetBlock(computer: 0x3000, reu: 0x0100, bank: 0, length: 0x80);
            _reu.WriteIo(Command, VerifyNow);

            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x50), "end of block, no fault");
            Assert.That(_port.WriteCount, Is.EqualTo(0));
            Assert.That(ComputerAddress(), Is.EqualTo(0x3080));
            Assert.That(ReuAddress(), Is.EqualTo(0x0180));
            Assert.That(Length(), Is.EqualTo(1));
        }

        /// <summary>
        /// GUIDE: on a difference the unit stops and "both Address Registers and the Bank
        /// Register point to one location above the address that failed to verify". HABLE
        /// section 6: "Comparison is stopped once the first difference is found." OTHER: the
        /// byte counter holds the bytes that were left.
        /// </summary>
        [Test]
        public void Verify_StopsAtTheFirstDifference_WithTheRegistersOnePastIt()
        {
            FillComputer(0x3000, 0x80, seed: 5);
            FillUnit(0x00100, 0x80, seed: 5);
            _port.Ram[0x3010] ^= 0xFF;          // byte 16 differs
            _port.Ram[0x3020] ^= 0xFF;          // a later one too: never looked at
            SetBlock(computer: 0x3000, reu: 0x0100, bank: 0, length: 0x80);
            _reu.WriteIo(Command, VerifyNow);

            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x30), "fault, no end of block");
            Assert.That(ComputerAddress(), Is.EqualTo(0x3011));
            Assert.That(ReuAddress(), Is.EqualTo(0x0111));
            Assert.That(Length(), Is.EqualTo(0x80 - 17), "bytes left after the one that differed");
            Assert.That(_port.ReadCount, Is.EqualTo(17), "the unit stopped looking");
        }

        /// <summary>OTHER: a difference in the very last byte sets the fault bit and the end-of-block bit.</summary>
        [Test]
        public void Verify_DifferenceInTheLastByte_SetsFaultAndEndOfBlock()
        {
            FillComputer(0x3000, 0x10, seed: 5);
            FillUnit(0x00000, 0x10, seed: 5);
            _port.Ram[0x300F] ^= 0xFF;
            SetBlock(computer: 0x3000, reu: 0x0000, bank: 0, length: 0x10);
            _reu.WriteIo(Command, VerifyNow);

            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x70));
            Assert.That(ComputerAddress(), Is.EqualTo(0x3010));
            Assert.That(Length(), Is.EqualTo(1));
        }

        /// <summary>
        /// OTHER: a difference in the byte before the last sets the end-of-block bit too when
        /// the last byte is equal, and not when the last byte differs as well.
        /// </summary>
        [TestCase(false, 0x70)]
        [TestCase(true, 0x30)]
        public void Verify_DifferenceInTheByteBeforeTheLast(bool lastDiffersToo, int status)
        {
            FillComputer(0x3000, 0x10, seed: 5);
            FillUnit(0x00000, 0x10, seed: 5);
            _port.Ram[0x300E] ^= 0xFF;
            if (lastDiffersToo)
            {
                _port.Ram[0x300F] ^= 0xFF;
            }
            SetBlock(computer: 0x3000, reu: 0x0000, bank: 0, length: 0x10);
            _reu.WriteIo(Command, VerifyNow);

            Assert.That(_reu.ReadIo(Status), Is.EqualTo(status));
            Assert.That(ComputerAddress(), Is.EqualTo(0x300F));
            Assert.That(Length(), Is.EqualTo(1));
        }

        // ── Status register ──

        /// <summary>GUIDE: "Interrupt flags are cleared upon reading the Status Register." Bits 7-5 go, size and version stay.</summary>
        [Test]
        public void ReadingTheStatusRegister_ClearsBits7To5()
        {
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, StashNow);
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x50), "first read");
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x10), "second read");
        }

        /// <summary>
        /// HABLE section 5: the fault bit "has to be cleared before comparing" by reading the
        /// status register. OTHER: a transfer adds its bits and clears none.
        /// </summary>
        [Test]
        public void StatusBits_StayUntilRead_AcrossTransfers()
        {
            _port.Ram[0x1000] = 1;
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, VerifyNow);                 // differs in the first byte: fault only
            SetBlock(computer: 0x2000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, VerifyNow);                 // equal: end of block
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x70), "the old fault bit is still there");
        }

        // ── Command register ──

        /// <summary>
        /// GUIDE: "The FF00 option is cleared each time it is used." OTHER: after a transfer
        /// the execute bit reads 0 and bit 4 reads 1; the other bits read back as written.
        /// </summary>
        [Test]
        public void CommandRegister_AfterATransfer_ReadsExecuteClearAndBit4Set()
        {
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, 0xB1);                      // execute, autoload, at once, fetch
            Assert.That(_reu.ReadIo(Command), Is.EqualTo(0x31));
        }

        /// <summary>HABLE: bit 7 "must be set to execute a command".</summary>
        [Test]
        public void Command_WithoutTheExecuteBit_MovesNothing()
        {
            FillComputer(0x1000, 4, seed: 1);
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, 0x10);
            Assert.That(_port.ReadCount, Is.EqualTo(0));
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x10));
            Assert.That(_reu.ReadIo(Command), Is.EqualTo(0x10));
        }

        /// <summary>
        /// HABLE: with bit 4 clear "command execution is delayed until write access to memory
        /// position $FF00". GUIDE: "providing the execute bit was previously set". It happens
        /// once: a later write to $FF00 starts nothing.
        /// </summary>
        [Test]
        public void CommandWithBit4Clear_WaitsForAWriteToFF00()
        {
            FillComputer(0x1000, 8, seed: 4);
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 8);
            _reu.WriteIo(Command, 0x80);                      // execute, wait for $FF00, stash

            Assert.That(_port.ReadCount, Is.EqualTo(0), "nothing moved yet");
            Assert.That(_reu.ReadIo(Command), Is.EqualTo(0x80), "the command waits");
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x10));

            _reu.FF00Written(0x00);
            Assert.That(_port.ReadCount, Is.EqualTo(8), "the write to $FF00 started it");
            Assert.That(_reu.Memory[7], Is.EqualTo(Pattern(7, 4)));
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x50));
            Assert.That(_reu.ReadIo(Command), Is.EqualTo(0x10), "execute clear, bit 4 set again");

            _reu.FF00Written(0x00);
            Assert.That(_port.ReadCount, Is.EqualTo(8), "a second write to $FF00 starts nothing");
        }

        /// <summary>A write to $FF00 with no command waiting, or after a command that started at once, does nothing.</summary>
        [Test]
        public void WriteToFF00_WithNothingWaiting_DoesNothing()
        {
            _reu.FF00Written(0x12);
            Assert.That(_port.ReadCount + _port.WriteCount, Is.EqualTo(0));

            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 8);
            _reu.WriteIo(Command, StashNow);
            _reu.FF00Written(0x12);
            Assert.That(_port.ReadCount, Is.EqualTo(8), "the stash ran once");

            _reu.WriteIo(Command, 0x00);                      // bit 4 clear but no execute bit
            _reu.FF00Written(0x12);
            Assert.That(_port.ReadCount, Is.EqualTo(8));
        }

        // ── Length, autoload, fixed addresses ──

        /// <summary>
        /// HABLE: "The value 0 stands for 64 KBytes" and past $FFFF "the C64 address will
        /// overflow and cause C64 memory from 0 on to be accessed".
        /// </summary>
        [Test]
        public void LengthZero_Moves64KB_AndTheComputerAddressWraps()
        {
            for (int i = 0; i < 0x10000; i++)
            {
                _port.Ram[i] = (byte)(i ^ (i >> 8));
            }
            SetBlock(computer: 0x8000, reu: 0x0000, bank: 3, length: 0);
            _reu.WriteIo(Command, StashNow);

            Assert.That(_port.ReadCount, Is.EqualTo(0x10000));
            Assert.That(_reu.Memory[0x30000], Is.EqualTo(_port.Ram[0x8000]), "first byte from $8000");
            Assert.That(_reu.Memory[0x37FFF], Is.EqualTo(_port.Ram[0xFFFF]));
            Assert.That(_reu.Memory[0x38000], Is.EqualTo(_port.Ram[0x0000]), "then on from $0000");
            Assert.That(_reu.Memory[0x3FFFF], Is.EqualTo(_port.Ram[0x7FFF]));
            Assert.That(ComputerAddress(), Is.EqualTo(0x8000), "wrapped back to the start");
            Assert.That(ReuAddress(), Is.EqualTo(0x0000));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xFC), "the bank register moved on to 4");
            Assert.That(Length(), Is.EqualTo(1));
        }

        /// <summary>
        /// GUIDE: with autoload the address, bank and byte counter registers "at the end of a
        /// transfer are automatically reloaded".
        /// </summary>
        [Test]
        public void Autoload_PutsTheRegistersBackToTheirStartValues()
        {
            SetBlock(computer: 0x4000, reu: 0xFF00, bank: 1, length: 0x200);
            _reu.WriteIo(Command, 0xB0);                      // execute, autoload, at once, stash

            Assert.That(_port.ReadCount, Is.EqualTo(0x200), "the transfer ran");
            Assert.That(ComputerAddress(), Is.EqualTo(0x4000));
            Assert.That(ReuAddress(), Is.EqualTo(0xFF00));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xF9));
            Assert.That(Length(), Is.EqualTo(0x200));
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x50));
        }

        /// <summary>
        /// OTHER: writing one byte of a register pair after a transfer without autoload puts
        /// the other byte back to what the program wrote before the transfer.
        /// </summary>
        [Test]
        public void WritingOneByteOfAPair_AfterATransfer_BringsBackTheOtherByte()
        {
            SetBlock(computer: 0x4000, reu: 0x0000, bank: 0, length: 0x200);
            _reu.WriteIo(Command, StashNow);
            Assert.That(ComputerAddress(), Is.EqualTo(0x4200), "counted up");

            _reu.WriteIo(ComputerLow, 0x34);
            Assert.That(ComputerAddress(), Is.EqualTo(0x4034), "high byte is the written $40 again, not the counted $42");
        }

        /// <summary>
        /// HABLE section 9: "By fixing the REU base address, large C64 areas can be fast filled
        /// with a single byte value." GUIDE: the fixed register does not move.
        /// </summary>
        [Test]
        public void FixedUnitAddress_FillsTheComputerBlockWithOneByte()
        {
            _reu.Memory[0x00010] = 0xE7;
            _reu.Memory[0x00011] = 0x11;
            SetBlock(computer: 0x5000, reu: 0x0010, bank: 0, length: 0x40);
            _reu.WriteIo(AddressControl, 0x40);
            _reu.WriteIo(Command, FetchNow);

            for (int i = 0; i < 0x40; i++)
            {
                Assert.That(_port.Ram[0x5000 + i], Is.EqualTo(0xE7), "computer byte " + i);
            }
            Assert.That(ReuAddress(), Is.EqualTo(0x0010), "the fixed address stayed");
            Assert.That(ComputerAddress(), Is.EqualTo(0x5040));
        }

        /// <summary>HABLE, $DF0A bit 7: with the computer address fixed the same computer byte is used for every byte.</summary>
        [Test]
        public void FixedComputerAddress_UsesOneComputerByte()
        {
            _port.Ram[0x6000] = 0x3C;
            _port.Ram[0x6001] = 0x99;
            SetBlock(computer: 0x6000, reu: 0x0100, bank: 0, length: 0x20);
            _reu.WriteIo(AddressControl, 0x80);
            _reu.WriteIo(Command, StashNow);

            for (int i = 0; i < 0x20; i++)
            {
                Assert.That(_reu.Memory[0x100 + i], Is.EqualTo(0x3C), "unit byte " + i);
            }
            Assert.That(ComputerAddress(), Is.EqualTo(0x6000), "the fixed address stayed");
            Assert.That(ReuAddress(), Is.EqualTo(0x0120));
        }

        // ── The unit's address: banks, wrap, missing RAM ──

        /// <summary>GUIDE: past the end of a bank "a 'wrap' occurs into the next bank" and "the Bank pointer is also updated".</summary>
        [Test]
        public void UnitAddress_RunsOnIntoTheNextBank()
        {
            _port.Ram[0x1000] = 0xA1;
            _port.Ram[0x1001] = 0xA2;
            SetBlock(computer: 0x1000, reu: 0xFFFF, bank: 0, length: 2);
            _reu.WriteIo(Command, StashNow);

            Assert.That(_reu.Memory[0x0FFFF], Is.EqualTo(0xA1));
            Assert.That(_reu.Memory[0x10000], Is.EqualTo(0xA2));
            Assert.That(ReuAddress(), Is.EqualTo(0x0001));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xF9));
        }

        /// <summary>HABLE: past 512 KB "the REU address will overflow and cause REU memory from 0 on to be accessed".</summary>
        [Test]
        public void UnitAddress_StartsAgainAtZeroAfter512KB()
        {
            _port.Ram[0x1000] = 0xB1;
            _port.Ram[0x1001] = 0xB2;
            SetBlock(computer: 0x1000, reu: 0xFFFF, bank: 7, length: 2);
            _reu.WriteIo(Command, StashNow);

            Assert.That(_reu.Memory[0x7FFFF], Is.EqualTo(0xB1));
            Assert.That(_reu.Memory[0x00000], Is.EqualTo(0xB2));
            Assert.That(ReuAddress(), Is.EqualTo(0x0001));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xF8), "bank 0");
        }

        /// <summary>OTHER: the 1700 starts again at 0 after 128 KB.</summary>
        [Test]
        public void Reu1700_UnitAddress_StartsAgainAtZeroAfter128KB()
        {
            Plug(CommodoreReuModel.Reu1700);
            _port.Ram[0x1000] = 0xC1;
            _port.Ram[0x1001] = 0xC2;
            SetBlock(computer: 0x1000, reu: 0xFFFF, bank: 1, length: 2);
            _reu.WriteIo(Command, StashNow);

            Assert.That(_reu.Memory[0x1FFFF], Is.EqualTo(0xC1));
            Assert.That(_reu.Memory[0x00000], Is.EqualTo(0xC2));
            Assert.That(ReuAddress(), Is.EqualTo(0x0001));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xF8), "bank 0");
        }

        /// <summary>
        /// The 1764 has RAM in banks 0-3 only: a byte sent to banks 4-7 is lost, and a read from
        /// there gives the byte that was last on the unit's RAM data lines. Source: the public C64
        /// test programs REU/floatingbus, with the results of a real 256 KB unit.
        /// </summary>
        [Test]
        public void Reu1764_Banks4To7_HoldNothing()
        {
            Plug(CommodoreReuModel.Reu1764);
            FillComputer(0x1000, 8, seed: 6);
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 4, length: 8);
            _reu.WriteIo(Command, StashNow);
            for (int i = 0; i < 8; i++)
            {
                Assert.That(_reu.Memory[i], Is.EqualTo(0), "bank 0 was not written in place of bank 4");
            }

            SetBlock(computer: 0x2000, reu: 0x0000, bank: 4, length: 8);
            _reu.WriteIo(Command, FetchNow);
            for (int i = 0; i < 8; i++)
            {
                Assert.That(_port.Ram[0x2000 + i], Is.EqualTo(Pattern(7, 6)), "the last byte stashed, computer byte " + i);
            }

            // Bank 3 is there.
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 3, length: 8);
            _reu.WriteIo(Command, StashNow);
            Assert.That(_reu.Memory[0x30007], Is.EqualTo(Pattern(7, 6)));
        }

        // ── Interrupts ──

        /// <summary>
        /// GUIDE: an interrupt "on an end of block condition ... by enabling interrupts and
        /// setting the corresponding mask bits"; reading the status register clears it. HABLE:
        /// status bit 7 = interrupt pending.
        /// </summary>
        [Test]
        public void EndOfBlockInterrupt_PullsIrq_UntilTheStatusIsRead()
        {
            _reu.WriteIo(InterruptMask, 0xC0);                // enable + end of block
            Assert.That(_port.IrqAsserted, Is.False);
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, StashNow);

            Assert.That(_port.IrqAsserted, Is.True);
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0xD0), "pending + end of block + size");
            Assert.That(_port.IrqAsserted, Is.False, "reading the status let go of IRQ");
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x10));
            Assert.That(_reu.ReadIo(InterruptMask), Is.EqualTo(0xDF), "the mask stays as it was");
        }

        /// <summary>GUIDE: an interrupt on a verify error needs the enable bit and the verify mask bit.</summary>
        [Test]
        public void VerifyFaultInterrupt_PullsIrq()
        {
            _reu.WriteIo(InterruptMask, 0xA0);                // enable + verify error
            _port.Ram[0x1000] = 0x01;                         // the unit holds 0 there
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, VerifyNow);

            Assert.That(_port.IrqAsserted, Is.True);
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0xB0), "pending + fault + size");
        }

        /// <summary>HABLE: bit 7 of the mask register is the enable; without it, or without the fitting mask bit, nothing interrupts.</summary>
        [TestCase(0x40, Description = "end-of-block mask without the enable bit")]
        [TestCase(0x80, Description = "enable bit without a mask bit")]
        [TestCase(0xA0, Description = "enabled for verify errors only")]
        public void NoInterrupt_WithoutEnableAndTheFittingMaskBit(int mask)
        {
            _reu.WriteIo(InterruptMask, (byte)mask);
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, StashNow);

            Assert.That(_port.IrqAsserted, Is.False);
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x50), "no pending bit");
        }

        /// <summary>OTHER: switching an interrupt on while its status flag is already up interrupts at once.</summary>
        [Test]
        public void EnablingAnInterrupt_WhileItsFlagIsUp_PullsIrqAtOnce()
        {
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, StashNow);
            Assert.That(_port.IrqAsserted, Is.False);

            _reu.WriteIo(InterruptMask, 0xC0);
            Assert.That(_port.IrqAsserted, Is.True);
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0xD0));
        }

        // ── Reset, power, port ──

        /// <summary>
        /// GUIDE section 5: "Using the reset button does not clear the expansion RAM banks."
        /// The registers go back to their start values and IRQ is let go.
        /// </summary>
        [Test]
        public void Reset_KeepsTheRam_AndClearsTheRegistersAndIrq()
        {
            FillComputer(0x1000, 4, seed: 8);
            _reu.WriteIo(InterruptMask, 0xC0);
            SetBlock(computer: 0x1000, reu: 0x0200, bank: 5, length: 4);
            _reu.WriteIo(Command, StashNow);
            _reu.WriteIo(AddressControl, 0xC0);
            Assert.That(_port.IrqAsserted, Is.True);

            _reu.Reset();

            Assert.That(_port.IrqAsserted, Is.False);
            Assert.That(_reu.Memory[0x50203], Is.EqualTo(Pattern(3, 8)), "the RAM kept its content");
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x10));
            Assert.That(_reu.ReadIo(Command), Is.EqualTo(0x10));
            Assert.That(ComputerAddress(), Is.EqualTo(0x0000));
            Assert.That(ReuAddress(), Is.EqualTo(0x0000));
            Assert.That(_reu.ReadIo(Bank), Is.EqualTo(0xF8));
            Assert.That(Length(), Is.EqualTo(0xFFFF));
            Assert.That(_reu.ReadIo(InterruptMask), Is.EqualTo(0x1F));
            Assert.That(_reu.ReadIo(AddressControl), Is.EqualTo(0x3F));
        }

        /// <summary>OUR CHOICE: a new unit's RAM is all zero (what a real unit holds at power-on is unknown).</summary>
        [Test]
        public void NewUnit_HasItsRamCleared()
        {
            int sum = 0;
            for (int i = 0; i < _reu.MemorySize; i++)
            {
                sum |= _reu.Memory[i];
            }
            Assert.That(sum, Is.EqualTo(0));
        }

        /// <summary>A unit that is not plugged in keeps its registers working and moves nothing.</summary>
        [Test]
        public void UnpluggedUnit_TakesACommand_AndMovesNothing()
        {
            _reu.Unplugged();
            SetBlock(computer: 0x1000, reu: 0x0000, bank: 0, length: 4);
            _reu.WriteIo(Command, StashNow);
            Assert.That(_port.ReadCount, Is.EqualTo(0));
            Assert.That(_reu.ReadIo(Status), Is.EqualTo(0x10), "no end of block: nothing happened");
        }

        // ── Helpers ──

        private void Plug(CommodoreReuModel model)
        {
            _port = new FakeExpansionPort();
            _reu = new CommodoreReu(model);
            _reu.PluggedIn(_port);
        }

        // Writes the registers in the order GEOS does (address high byte first).
        private void SetBlock(int computer, int reu, int bank, int length)
        {
            _reu.WriteIo(ComputerHigh, (byte)(computer >> 8));
            _reu.WriteIo(ComputerLow, (byte)computer);
            _reu.WriteIo(ReuHigh, (byte)(reu >> 8));
            _reu.WriteIo(ReuLow, (byte)reu);
            _reu.WriteIo(Bank, (byte)bank);
            _reu.WriteIo(LengthHigh, (byte)(length >> 8));
            _reu.WriteIo(LengthLow, (byte)length);
        }

        private int ComputerAddress() => _reu.ReadIo(ComputerLow) | (_reu.ReadIo(ComputerHigh) << 8);

        private int ReuAddress() => _reu.ReadIo(ReuLow) | (_reu.ReadIo(ReuHigh) << 8);

        private int Length() => _reu.ReadIo(LengthLow) | (_reu.ReadIo(LengthHigh) << 8);

        // A byte pattern that never gives 0, so a byte that was not moved shows.
        private static byte Pattern(int index, int seed) => (byte)(((index * 7) + (seed * 31)) | 0x01);

        private void FillComputer(int address, int count, int seed)
        {
            for (int i = 0; i < count; i++)
            {
                _port.Ram[address + i] = Pattern(i, seed);
            }
        }

        private void FillUnit(int address, int count, int seed)
        {
            for (int i = 0; i < count; i++)
            {
                _reu.Memory[address + i] = Pattern(i, seed);
            }
        }
    }
}
