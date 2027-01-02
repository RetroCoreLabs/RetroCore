//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Devices.SCSI;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// A disk write through the ESP board on the DMA2 engine: the same register sequence the SunOS
    /// installer's label write uses (select with ATN carrying the message and a WRITE(6), then a
    /// transfer-information command with DMA for the 512 data bytes).
    /// </summary>
    /// <remarks>
    /// Sequence taken from a register trace of the SunOS 4.1.4 miniroot on the LX: D_ADDR to the
    /// command buffer, ESP transfer count 7, D_CSR 0x210 (EN_DMA and INT_EN, WRITE clear so the data
    /// goes from memory to the device), ESP command 0xC2; then D_ADDR to the data buffer, transfer
    /// count 0x200, D_CSR 0x210, ESP command 0x90.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class SunESPBoardDataOutTests
    {
        private const uint BoardBase = 0x78800000;
        private const uint DmaBase = 0x78400000;
        private const uint CommandBufferAddress = 0x100;
        private const uint DataBufferAddress = 0x400;
        private const int SectorSize = 512;

        private readonly byte[] _memory = new byte[0x1000];
        private readonly byte[] _disk = new byte[64 * SectorSize];
        private SunESPBoard _board = null!;
        private int _writeCalls;
        private long _lastWriteOffset;
        private int _lastWriteLength;

        [SetUp]
        public void SetUp()
        {
            Array.Clear(_memory);
            Array.Clear(_disk);
            _writeCalls = 0;
            _board = new SunESPBoard(BoardBase, 0x40, "esp", DmaBase, dmaDeviceId: SunESPBoard.DmaRevisionDma2);
            _board.DmaRead = DmaRead;
            _board.DmaWrite = DmaWrite;
            _board.WireStorageCallbacks("scsi0", BlockRead, BlockWrite, IsMounted, DeviceInfo);
            SCSIConfigurableHDDRegistration.Register();
            SCSIDeviceConfig disk = SCSIDevicePresets.Sun3Disk;
            disk.UnitAttention = false;
            _board.CreateSCSIDevice(0, disk);
        }

        [Test]
        public void Write6_OneBlock_ThroughDma2_ReachesTheDisk()
        {
            // The message byte, then WRITE(6) at block 0 for one block.
            byte[] command = { 0xC0, 0x0A, 0x00, 0x00, 0x00, 0x01, 0x00 };
            Array.Copy(command, 0, _memory, CommandBufferAddress, command.Length);
            for (int i = 0; i < SectorSize; i++)
            {
                _memory[DataBufferAddress + i] = unchecked((byte)(i * 7 + 3));
            }

            // Selection with the command bytes by DMA.
            _board.WriteDmaRegister((uint)SunESPDmaRegister.Address, CommandBufferAddress);
            _board.WriteEspRegister(0, (byte)command.Length);
            _board.WriteEspRegister(1, 0);
            _board.WriteEspRegister(4, 0);
            _board.WriteDmaRegister((uint)SunESPDmaRegister.CSR, 0x210u);
            _board.WriteEspRegister(3, 0xC2);
            Run(4000);

            // Clear the selection interrupt, as the driver does.
            _board.ReadEspRegister(5);
            _board.ReadEspRegister(6);

            // The data phase: 512 bytes from memory to the disk.
            _board.WriteDmaRegister((uint)SunESPDmaRegister.Address, DataBufferAddress);
            _board.WriteEspRegister(0, 0x00);
            _board.WriteEspRegister(1, 0x02);
            _board.WriteDmaRegister((uint)SunESPDmaRegister.CSR, 0x210u);
            _board.WriteEspRegister(3, 0x90);
            Run(20000);

            Assert.That(_board.DmaMemoryErrors, Is.EqualTo(0L));
            Assert.That(_board.DmaBytesToDevice, Is.EqualTo(command.Length + SectorSize), "message, command and 512 data bytes left memory");
            Assert.That(_writeCalls, Is.EqualTo(1), "the disk was handed one block");
            Assert.That(_lastWriteOffset, Is.EqualTo(0L));
            Assert.That(_disk[1], Is.EqualTo((byte)(1 * 7 + 3)));
            Assert.That(_disk[SectorSize - 1], Is.EqualTo(unchecked((byte)((SectorSize - 1) * 7 + 3))));
        }

        private void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                _board.Tick();
            }
        }

        private bool DmaRead(uint address, out byte value)
        {
            value = _memory[address & 0xFFF];
            return true;
        }

        private bool DmaWrite(uint address, byte value)
        {
            _memory[address & 0xFFF] = value;
            return true;
        }

        private byte[] BlockRead(string controllerId, int deviceNum, long offset, int length)
        {
            byte[] block = new byte[length];
            Array.Copy(_disk, (int)offset, block, 0, Math.Min(length, _disk.Length - (int)offset));
            return block;
        }

        private void BlockWrite(string controllerId, int deviceNum, long offset, byte[] data)
        {
            _writeCalls++;
            _lastWriteOffset = offset;
            _lastWriteLength = data.Length;
            Array.Copy(data, 0, _disk, (int)offset, Math.Min(data.Length, _disk.Length - (int)offset));
        }

        private bool IsMounted(string controllerId, int deviceNum) => true;

        private DeviceInfo? DeviceInfo(string controllerId, int deviceNum)
            => new DeviceInfo { FilePath = ":memory:", Size = _disk.Length, IsReadOnly = false };
    }
}
