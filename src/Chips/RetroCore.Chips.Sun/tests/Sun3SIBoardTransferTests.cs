//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Devices.SCSI;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Runs whole SCSI commands through <see cref="Sun3SIBoard"/>, the way a driver does: select, command
    /// bytes by hand, data by DMA.
    /// </summary>
    /// <remarks>
    /// Sources: the 3/60 schematic, sheet 6 (word buffer, byte counter, status register); the Sun-3
    /// Architecture Manual 2.0, section 5.15; SunOS <c>sundev/sireg.h</c>; the NCR 5380 data sheet for the
    /// registers 0 to 7; the Am9516A data sheet for the chain table.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class Sun3SIBoardTransferTests
    {
        private const uint Output = 0;
        private const uint Initiator = 1;
        private const uint Mode = 2;
        private const uint TargetCommand = 3;
        private const uint BusStatus = 4;
        private const uint StartSend = 5;
        private const uint StartReceive = 7;
        private const uint DmaAddress = 0x08;
        private const uint DmaCount = 0x0C;
        private const uint UdcData = 0x10;
        private const uint UdcAddress = 0x12;
        private const uint WordBuffer = 0x14;
        private const uint ByteCount = 0x16;
        private const uint Status = 0x18;
        private const uint BytePack = 0x1A;

        private const int ResetOff = 0x0001;
        private const int FifoResetOff = 0x0002;
        private const int InterruptOn = 0x0004;
        private const int Send = 0x0008;
        private const int DmaOn = 0x0010;
        private const int Words = 0x0020;
        private const int InterruptFromDma = 0x0100;
        private const int InterruptFrom5380 = 0x0200;
        private const int BufferEmpty = 0x0400;
        private const int BusError = 0x2000;
        private const int TransferActive = 0x8000;

        private const uint Table = 0x2000;
        private const uint Buffer = 0x4000;
        private const int BlockSize = 512;

        private readonly byte[] _memory = new byte[0x10000];
        private readonly byte[] _disc = new byte[64 * 1024];
        private Sun3SIBoard _board = null!;
        private bool _line;
        private uint _badAddress;

        /// <summary>
        /// A processor board with a disc of known bytes at ID 0.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            for (int i = 0; i < _disc.Length; i++) _disc[i] = (byte)((i * 31) + (i >> 8) + 7);
            Array.Clear(_memory);
            _badAddress = uint.MaxValue;
            Build(Sun3SIBoard.SIBoardType.Onboard);
        }

        private void Build(Sun3SIBoard.SIBoardType type)
        {
            SCSIConfigurableHDDRegistration.Register();
            _board = new Sun3SIBoard(0, 0x40, "si", type);
            _board.WireStorageCallbacks("scsi0", ReadDisc, WriteDisc, (_, _) => true,
                (_, _) => new DeviceInfo { FilePath = ":memory:", Size = _disc.Length, IsReadOnly = false });
            SCSIDeviceConfig disk = SCSIDevicePresets.Sun3Disk;
            disk.UnitAttention = false;
            _board.CreateSCSIDevice(0, disk);
            _board.OnInterrupt += asserted => _line = asserted;
            _board.DmaRead = address =>
            {
                if (address == _badAddress) _board.NotifyDmaBusError();
                return _memory[address];
            };
            _board.DmaWrite = (address, value) =>
            {
                if (address == _badAddress) _board.NotifyDmaBusError();
                else _memory[address] = value;
            };
            _line = false;
        }

        private byte[] ReadDisc(string controller, int unit, long offset, int length)
            => _disc.AsSpan((int)offset, length).ToArray();

        private void WriteDisc(string controller, int unit, long offset, byte[] data)
            => data.CopyTo(_disc, (int)offset);

        private int Read16(uint offset) => (_board.ReadByte(offset) << 8) | _board.ReadByte(offset + 1);

        private void Write16(uint offset, int value)
        {
            _board.WriteByte(offset, (byte)(value >> 8));
            _board.WriteByte(offset + 1, (byte)value);
        }

        private void Write32(uint offset, uint value)
        {
            Write16(offset, (int)(value >> 16));
            Write16(offset + 2, (ushort)value);
        }

        private void Udc(int register, int value)
        {
            Write16(UdcAddress, register);
            Write16(UdcData, value);
        }

        private void WaitFor(uint register, int mask, int wanted, string what)
        {
            for (int i = 0; i < 3_000_000; i++)
            {
                if ((_board.PeekByte(register) & mask) == wanted) return;
                _board.Tick();
            }
            Assert.Fail($"{what}: register {register} reads {_board.PeekByte(register):X2}");
        }

        // Selects the disc and gives it the six bytes of READ or WRITE for block 3.
        private void Command(int control, byte operation, byte blocks = 1, bool interruptAtTheDataPhase = false)
        {
            Write16(Status, 0);
            Write16(Status, control);
            _board.WriteByte(Output, 0x80);
            _board.WriteByte(Mode, 0x01);
            WaitFor(Initiator, 0x40, 0x40, "arbitration");
            _board.WriteByte(Output, 0x81);
            _board.WriteByte(Initiator, 0x0D); // BSY, SEL, data on the bus
            _board.WriteByte(Mode, 0x00);
            _board.WriteByte(BusStatus, 0x00);
            _board.WriteByte(Initiator, 0x05);
            WaitFor(BusStatus, 0x40, 0x40, "selection");
            _board.WriteByte(Initiator, 0x00);

            byte[] bytes = { operation, 0, 0, 3, blocks, 0 };
            _board.WriteByte(TargetCommand, 0x02); // command phase
            for (int i = 0; i < bytes.Length; i++)
            {
                WaitFor(BusStatus, 0x20, 0x20, $"request for command byte {i}");
                _board.WriteByte(Output, bytes[i]);
                _board.WriteByte(Initiator, 0x01);
                _board.WriteByte(Initiator, 0x11);
                WaitFor(BusStatus, 0x20, 0x00, $"end of request for command byte {i}");
                if (i == bytes.Length - 1 && interruptAtTheDataPhase)
                {
                    _board.WriteByte(TargetCommand, 0x04); // a phase that never comes
                    _board.WriteByte(Mode, 0x02);
                }
                _board.WriteByte(Initiator, 0x00);
            }
        }

        // The chain table SunOS uses: address, count, mode with "interrupt on EOP", word flyby.
        private void StartUdc(bool send, int words)
        {
            int[] table = { send ? 0x0282 : 0x0182, 0x0000, (int)Buffer, words, 0x0000, send ? 0x00C2 : 0x00D2 };
            for (int i = 0; i < table.Length; i++)
            {
                _memory[Table + (i * 2)] = (byte)(table[i] >> 8);
                _memory[Table + (i * 2) + 1] = (byte)table[i];
            }
            Udc(0x26, 0x0000);
            Udc(0x22, (int)Table);
            Udc(0x38, 0x000D);
            Udc(0x2E, 0x0032);
            Udc(0x2E, 0x00A0);
        }

        private void StartData(bool send, byte mode = 0x0A)
        {
            WaitFor(BusStatus, 0x3C, send ? 0x20 : 0x24, "data phase");
            _board.WriteByte(TargetCommand, (byte)(send ? 0 : 1));
            _board.WriteByte(Initiator, (byte)(send ? 1 : 0));
            _board.WriteByte(Mode, mode); // DMA mode, normally with an interrupt at the end of it
            _board.WriteByte(send ? StartSend : StartReceive, 0);
        }

        private void RunUntilInterrupt()
        {
            for (int i = 0; i < 3_000_000 && !_line; i++) _board.Tick();
            Assert.That(_line, Is.True, "no interrupt");
        }

        private bool MemoryEqualsDisc(int length)
            => _memory.AsSpan((int)Buffer, length).SequenceEqual(_disc.AsSpan(3 * BlockSize, length));

        /// <summary>
        /// Processor board, disc to memory: words by the DMA controller; at count zero the 5380 stops and
        /// interrupts, and the DMA controller, whose mode asks for an interrupt on EOP only, does not.
        /// </summary>
        [Test]
        public void Onboard_ReadsABlock()
        {
            Command(ResetOff | FifoResetOff | InterruptOn, 0x08);
            Write16(ByteCount, BlockSize);
            StartUdc(false, BlockSize / 2);
            Assert.That(Read16(Status) & TransferActive, Is.Zero, "nothing runs before the 5380 is started");
            StartData(false);
            RunUntilInterrupt();

            Assert.That(MemoryEqualsDisc(BlockSize), Is.True);
            Assert.That(_memory[Buffer + BlockSize], Is.Zero);
            Assert.That(Read16(ByteCount), Is.Zero);
            Assert.That(Read16(Status) & (InterruptFrom5380 | InterruptFromDma | TransferActive), Is.EqualTo(InterruptFrom5380));
        }

        /// <summary>
        /// Without the "end of DMA" interrupt of the 5380 the interrupt comes when the disc goes on to the
        /// status phase, which the phase in register 3 does not match (NCR 5380 data sheet).
        /// </summary>
        /// <param name="blocks">
        /// The blocks to read.
        /// </param>
        [TestCase(1)]
        [TestCase(16)]
        public void Onboard_ReadEndsWithThePhaseChange(int blocks)
        {
            Command(ResetOff | FifoResetOff | InterruptOn, 0x08, (byte)blocks);
            Write16(ByteCount, blocks * BlockSize);
            StartUdc(false, blocks * BlockSize / 2);
            StartData(false, 0x02);
            RunUntilInterrupt();

            Assert.That(MemoryEqualsDisc(blocks * BlockSize), Is.True);
            Assert.That(_board.ReadByte(BusStatus) & 0x3C, Is.EqualTo(0x2C), "status phase");
        }

        /// <summary>
        /// A driver that lets the phase mismatch interrupt tell it when the data phase begins (DMA mode on,
        /// a phase in register 3 that never comes) loses no byte by it.
        /// </summary>
        [Test]
        public void Onboard_PhaseMismatchMovesNoByte()
        {
            Write16(Status, ResetOff | FifoResetOff);
            Write16(ByteCount, BlockSize);
            Command(ResetOff | FifoResetOff | InterruptOn, 0x08, interruptAtTheDataPhase: true);
            StartUdc(false, BlockSize / 2);
            RunUntilInterrupt();
            Assert.That(Read16(ByteCount), Is.EqualTo(BlockSize));
            Assert.That(Read16(Status) & 0x8000, Is.Zero, "the 5380 stopped, so no transfer runs");
            _board.WriteByte(TargetCommand, 0x01);
            Assert.That(Read16(ByteCount), Is.EqualTo(BlockSize));

            _board.WriteByte(Mode, 0x00);
            _board.ReadByte(7);
            StartData(false, 0x02);
            RunUntilInterrupt();
            Assert.That(MemoryEqualsDisc(BlockSize), Is.True);
            Assert.That(Read16(ByteCount), Is.Zero);
        }

        /// <summary>
        /// The transfer bit is 1 while bytes still come (schematic sheet 6: bit 15).
        /// </summary>
        [Test]
        public void Onboard_TransferBitShowsARunningTransfer()
        {
            Command(ResetOff | FifoResetOff | InterruptOn, 0x08);
            Write16(ByteCount, BlockSize);
            StartUdc(false, BlockSize / 2);
            StartData(false);
            for (int i = 0; i < 100_000 && Read16(ByteCount) > BlockSize / 2; i++) _board.Tick();
            Assert.That(Read16(ByteCount), Is.InRange(1, BlockSize / 2));
            Assert.That(Read16(Status) & TransferActive, Is.EqualTo(TransferActive));
        }

        /// <summary>
        /// An odd count leaves the last byte in the upper half of the word buffer, not in memory (Architecture
        /// Manual 5.15).
        /// </summary>
        [Test]
        public void Onboard_OddCountLeavesTheLastByteInTheBuffer()
        {
            Command(ResetOff | FifoResetOff | InterruptOn, 0x08);
            Write16(ByteCount, 35);
            StartUdc(false, 17);
            StartData(false);
            RunUntilInterrupt();

            Assert.That(MemoryEqualsDisc(34), Is.True);
            Assert.That(_memory[Buffer + 34], Is.Zero);
            Assert.That(Read16(WordBuffer) >> 8, Is.EqualTo(_disc[(3 * BlockSize) + 34]));
        }

        /// <summary>
        /// Processor board, memory to disc.
        /// </summary>
        [Test]
        public void Onboard_WritesABlock()
        {
            for (int i = 0; i < BlockSize; i++) _memory[Buffer + i] = (byte)(i ^ 0xA5);
            Command(ResetOff | FifoResetOff | InterruptOn | Send, 0x0A);
            Write16(ByteCount, BlockSize);
            StartUdc(true, BlockSize / 2);
            StartData(true, 0x02);
            RunUntilInterrupt();
            Assert.That(_board.ReadByte(BusStatus) & 0x3C, Is.EqualTo(0x2C), "status phase");

            Assert.That(MemoryEqualsDisc(BlockSize), Is.True);
        }

        /// <summary>
        /// A bus error stops the DMA with EOP: the DMA controller interrupts, the error bit stands until the
        /// reset bit is used (Architecture Manual 5.15).
        /// </summary>
        [Test]
        public void Onboard_BusErrorStopsTheTransfer()
        {
            _badAddress = Buffer + 20;
            Command(ResetOff | FifoResetOff | InterruptOn, 0x08);
            Write16(ByteCount, BlockSize);
            StartUdc(false, BlockSize / 2);
            StartData(false);
            RunUntilInterrupt();

            Assert.That(Read16(Status) & (BusError | InterruptFromDma), Is.EqualTo(BusError | InterruptFromDma));
            for (int i = 0; i < 20_000; i++) _board.Tick();
            Assert.That(MemoryEqualsDisc(20), Is.True);
            Assert.That(_memory[Buffer + 22], Is.Zero, "nothing moves after the error");

            Write16(Status, InterruptOn);
            Assert.That(Read16(Status) & (BusError | InterruptFromDma), Is.Zero);
            Assert.That(_line, Is.False);
        }

        /// <summary>
        /// While the reset bit is 0 both chips are held in reset and take no writes (schematic sheet 6).
        /// </summary>
        [Test]
        public void ResetBit_HoldsBothChips()
        {
            Write16(Status, 0);
            _board.WriteByte(Mode, 0x04);
            Udc(0x38, 0x000D);
            Write16(Status, ResetOff);
            Assert.That(_board.ReadByte(Mode), Is.Zero);
            Write16(UdcAddress, 0x38);
            Assert.That(Read16(UdcData), Is.Zero);

            _board.WriteByte(Mode, 0x04);
            Udc(0x38, 0x000D);
            Assert.That(_board.ReadByte(Mode), Is.EqualTo(0x04));
            Assert.That(Read16(UdcData), Is.EqualTo(0x000D));
        }

        /// <summary>
        /// The processor board keeps four control bits; its status bits 10, 12 and 14 are wired (schematic
        /// sheet 6).
        /// </summary>
        [Test]
        public void Onboard_StatusRegisterHasTheWiredBits()
        {
            Assert.That(Read16(Status), Is.EqualTo(BufferEmpty), "after a reset");
            Write16(Status, 0xFFFF);
            Assert.That(Read16(Status), Is.EqualTo(BufferEmpty | 0x000F));
        }

        /// <summary>
        /// VME board: its own address and count, in long words or in words; the bytes left over are in the
        /// byte pack register with their number in bits 7 and 6 (sireg.h).
        /// </summary>
        /// <param name="words">
        /// True for memory cycles of 16 bits.
        /// </param>
        /// <param name="count">
        /// The bytes to read.
        /// </param>
        /// <param name="left">
        /// The bytes left over.
        /// </param>
        [TestCase(false, 512, 0)]
        [TestCase(false, 103, 3)]
        [TestCase(true, 103, 1)]
        public void Vme_ReadsBytesIntoMemory(bool words, int count, int left)
        {
            Build(Sun3SIBoard.SIBoardType.VME);
            int control = ResetOff | FifoResetOff | InterruptOn | (words ? Words : 0);
            Command(control, 0x08);
            Write32(DmaAddress, Buffer);
            Write32(DmaCount, (uint)count);
            StartData(false);
            for (int i = 0; i < 20_000; i++) _board.Tick();
            Assert.That(Read16(ByteCount), Is.EqualTo(count), "nothing moves before the enable bit");

            Write16(Status, control | DmaOn);
            RunUntilInterrupt();

            Assert.That(MemoryEqualsDisc(count - left), Is.True);
            Assert.That(_memory[Buffer + count - left], Is.Zero);
            Assert.That((Read16(Status) >> 6) & 3, Is.EqualTo(left));
            for (int i = 0; i < left; i++)
            {
                Assert.That(_board.ReadByte(BytePack + (uint)i), Is.EqualTo(_disc[(3 * BlockSize) + count - left + i]), $"byte {i}");
            }
            Assert.That(Read16(DmaAddress + 2), Is.EqualTo(Buffer + count - left));
            Assert.That(Read16(DmaCount + 2), Is.EqualTo(left));
        }

        /// <summary>
        /// VME board, memory to disc.
        /// </summary>
        [Test]
        public void Vme_WritesABlock()
        {
            Build(Sun3SIBoard.SIBoardType.VME);
            for (int i = 0; i < BlockSize; i++) _memory[Buffer + i] = (byte)(i ^ 0x5A);
            const int Control = ResetOff | FifoResetOff | InterruptOn | Send;
            Command(Control, 0x0A);
            Write32(DmaAddress, Buffer);
            Write32(DmaCount, BlockSize);
            Write16(Status, Control | DmaOn);
            StartData(true, 0x02);
            RunUntilInterrupt();
            Assert.That(_board.ReadByte(BusStatus) & 0x3C, Is.EqualTo(0x2C), "status phase");

            Assert.That(MemoryEqualsDisc(BlockSize), Is.True);
        }

        /// <summary>
        /// VME board, memory to disc, a length that is no whole number of long words: the last access
        /// counts only the bytes that are left.
        /// </summary>
        [Test]
        public void Vme_WriteStopsAtAnOddLength()
        {
            const int Length = 510;
            Build(Sun3SIBoard.SIBoardType.VME);
            const int Control = ResetOff | FifoResetOff | InterruptOn | Send;
            Command(Control, 0x0A);
            Write32(DmaAddress, Buffer);
            Write32(DmaCount, Length);
            Write16(Status, Control | DmaOn);
            StartData(true);
            RunUntilInterrupt();
            Assert.That(Read16(ByteCount), Is.Zero);
            Assert.That(Read16(DmaCount + 2), Is.Zero);
            Assert.That(Read16(DmaAddress + 2), Is.EqualTo(Buffer + Length));
        }
    }
}
