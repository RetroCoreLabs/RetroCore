//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The 3112 floppy DMA controller in a machine whose memory does not answer at an address the
// card uses. The card has three error codes for it (octal, in the error code tables of
// ND-06.015.02 ND-100 Functional Description, ND-60.128.5 SINTRAN III Reference Manual and the
// SINTRAN III Monitor Calls manual):
//   40  ND-100 bus error command fetch
//   41  ND-100 bus error status transfer
//   42  ND-100 bus error data transfer
//
// The card sits on a real ND-100 memory of 64 K words here, so an address from 200000 octal
// up has no memory behind it.

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Common;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Buses.NDBus.Tests.ControllerFloppyDMA
{
    /// <summary>
    /// The three "ND-100 bus error" codes of the floppy card, each with the card on real memory.
    /// </summary>
    [TestFixture]
    public class TestNDBusFloppyDMANoMemory
    {
        // IOX registers, the offset from the card's address.
        private const int ReadData = 0;
        private const int ReadStatusRegister1 = 2;
        private const int LoadControlWord = 3;
        private const int LoadPointerHigh = 5;
        private const int LoadPointerLow = 7;

        private const ushort ControlInterrupt = 1 << 1;
        private const ushort ControlExecute = 1 << 8;

        private const ushort StatusActive = 1 << 2;
        private const ushort StatusReady = 1 << 3;
        private const ushort StatusOrOfErrors = 1 << 4;
        private const ushort StatusHardError = 1 << 7;

        private const ushort FunctionReadData = 0x00;
        private const ushort FunctionWriteData = 0x01;

        private const int CommandFetch = 0x20;   // 40 octal
        private const int StatusTransfer = 0x21; // 41 octal
        private const int DataTransfer = 0x22;   // 42 octal

        private const int Level = 11;
        private const int ImageBytes = 1261568;
        private const uint MemoryWords = 65536;
        private const uint CommandBlock = 0x0600;

        private ND100Memory _memory = null!;
        private NDBusFloppyDMA _floppy = null!;
        private byte[] _image = null!;
        private int _written;

        /// <summary>A card with a diskette in unit 0, on 64 K words of memory.</summary>
        [SetUp]
        public void SetUp()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _memory = new ND100Memory(2 * MemoryWords, CpuND100.CpuType.ND110, MachineEnvironment.Test);
            _floppy = new NDBusFloppyDMA(thumbwheel: 0);
            _image = new byte[ImageBytes];
            for (int k = 0; k < ImageBytes; k++)
            {
                _image[k] = (byte)(k * 7 + 3);
            }
            _written = 0;
            _floppy.ControllerId = "floppy0";
            _floppy.IsMountedCallback = Mounted;
            _floppy.DeviceInfoCallback = Info;
            _floppy.BlockReadCallback = ReadBlock;
            _floppy.BlockWriteCallback = WriteBlock;
            _memory.RegisterIODevice(_floppy);
            _floppy.Reset();
        }

        private static bool Mounted(string id, int unit) => unit == 0;

        private static DeviceInfo Info(string id, int unit) =>
            new DeviceInfo { Size = unit == 0 ? ImageBytes : 0, IsReadOnly = false };

        private byte[] ReadBlock(string id, int unit, long position, int count)
        {
            byte[] block = new byte[count];
            Array.Copy(_image, position, block, 0, count);
            return block;
        }

        private void WriteBlock(string id, int unit, long position, byte[] data)
        {
            _written++;
            Array.Copy(data, 0, _image, position, data.Length);
        }

        private ushort Word(uint address) => _memory.Bus.ReadMemory16(address << 1);

        private void Store(uint address, ushort value) => _memory.Bus.WriteMemory16(address << 1, value);

        /// <summary>Builds a command block and runs the command to its end.</summary>
        /// <param name="block">Word address of the command block.</param>
        /// <param name="function">The function code.</param>
        /// <param name="memoryAddress">Word address of the data in ND-100 memory.</param>
        /// <param name="store">False when the block is at an address with no memory.</param>
        private void Run(uint block, ushort function, uint memoryAddress, bool store = true)
        {
            if (store)
            {
                Store(block + 0, (ushort)(function | (0x7 << 8))); // format 7: 1024 bytes a sector, two sides
                Store(block + 1, 18);                               // logical sector 18
                Store(block + 2, (ushort)(memoryAddress >> 16));
                Store(block + 3, (ushort)memoryAddress);
                Store(block + 4, 0);                                // a count of sectors
                Store(block + 5, 1);
            }
            _floppy.Write(LoadPointerHigh, (ushort)(block >> 16));
            _floppy.Write(LoadPointerLow, (ushort)block);
            _floppy.Write(LoadControlWord, (ushort)(ControlExecute | ControlInterrupt));
            for (int i = 0; i < 305; i++)
            {
                _floppy.Clock();
            }
        }

        private void CheckEnded(int code)
        {
            ushort status = _floppy.Read(ReadStatusRegister1);
            Assert.That(status & (StatusActive | StatusReady), Is.EqualTo(StatusReady), "not active, ready");
            Assert.That(status & StatusOrOfErrors, Is.Not.Zero, "the OR of errors");
            Assert.That((_floppy.InterruptBits & (1 << Level)) != 0, Is.True, "the interrupt");
            Assert.That((_floppy.Read(ReadData) >> 9) & 0x3F, Is.EqualTo(code), "the code in status word 1, read at IOX +0");
        }

        /// <summary>The command block is where no memory is: error 40.</summary>
        [Test]
        public void NoMemoryAtTheCommandBlock_IsError40()
        {
            Run(MemoryWords + 0x100, FunctionReadData, 0x4000, store: false);
            CheckEnded(CommandFetch);
        }

        /// <summary>A read to memory that is not there: error 42, also in the status block.</summary>
        [Test]
        public void ReadData_ToNoMemory_IsError42()
        {
            Run(CommandBlock, FunctionReadData, MemoryWords);
            CheckEnded(DataTransfer);
            Assert.That((Word(CommandBlock + 6) >> 9) & 0x3F, Is.EqualTo(DataTransfer), "status word 1 in the block");
        }

        /// <summary>A write from memory that is not there: error 42, and the diskette is not written.</summary>
        [Test]
        public void WriteData_FromNoMemory_IsError42_AndWritesNothing()
        {
            Run(CommandBlock, FunctionWriteData, MemoryWords);
            CheckEnded(DataTransfer);
            Assert.That((Word(CommandBlock + 6) >> 9) & 0x3F, Is.EqualTo(DataTransfer), "status word 1 in the block");
            Assert.That(_written, Is.Zero, "nothing written to the diskette");
        }

        /// <summary>
        /// The six command words are the last six words of memory, so the status block after them
        /// has no memory: error 41, with the hard error bit, since the block cannot tell.
        /// </summary>
        [Test]
        public void NoMemoryAtTheStatusBlock_IsError41WithHardError()
        {
            Run(MemoryWords - 6, FunctionReadData, 0x4000);
            CheckEnded(StatusTransfer);
            Assert.That(_floppy.Read(ReadStatusRegister1) & StatusHardError, Is.Not.Zero, "hard error, bit 7");
            Assert.That(Word(0x4000), Is.EqualTo((ushort)((_image[18 * 1024] << 8) | _image[18 * 1024 + 1])), "the data itself arrived");
        }
    }
}
