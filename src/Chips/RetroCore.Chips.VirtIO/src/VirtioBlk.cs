//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO) Version 1.2, OASIS Committee Specification 01, section 5.2
//   "Block Device" (feature bits 5.2.3, configuration layout 5.2.4, requests 5.2.6).
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// The virtio-blk device: one disk, read and written in 512-byte sectors through the
    /// machine's storage manager.
    /// </summary>
    /// <remarks>
    /// A block device in the RetroCore sense: it holds no image, it pulls and pushes bytes with
    /// the block callbacks the machine wires in through <see cref="IStorageCallbackReceiver"/>,
    /// unit 0 of its controller ID.
    /// <para><b>Features offered</b></para>
    /// VIRTIO_F_VERSION_1, VIRTIO_BLK_F_FLUSH, and VIRTIO_BLK_F_RO while the image is mounted
    /// read-only. No size, segment, geometry or topology limits are offered, so the
    /// configuration space holds only the capacity.
    /// <para><b>Requests</b></para>
    /// Every request starts with a 16-byte header in the readable buffers (type u32, reserved
    /// u32, sector u64) and ends with a one-byte status in the writable ones:
    ///  - IN (0): reads the writable length minus one bytes from the sector into the writable buffers.
    ///  - OUT (1): writes the readable bytes after the header to the sector.
    ///  - FLUSH (4): nothing to do, the storage manager holds no write cache here; status OK.
    ///  - GET_ID (8): 20 bytes of serial number, all zero (no serial set, as QEMU answers without one).
    ///  - any other type: status UNSUPP.
    /// A transfer that is not a whole number of sectors, runs past the end of the disk, writes
    /// a read-only disk or finds no disk gets status IOERR. A chain too short for the header
    /// and the status byte is answered with nothing written.
    /// <para><b>Not modelled</b></para>
    /// A disk mounted or unmounted while the driver runs is not announced: no configuration
    /// generation change and no configuration-change interrupt. Mount before the guest starts.
    /// </remarks>
    public sealed class VirtioBlk : IVirtioDevice, IStorageCallbackReceiver
    {
        private readonly byte[] _header = new byte[HeaderSize];
        private string _controllerId = string.Empty;
        private BlockReadDelegate? _readBlock;
        private BlockWriteDelegate? _writeBlock;
        private IsMountedDelegate? _isMounted;
        private DeviceInfoDelegate? _deviceInfo;
        private ulong _accepted;

        /// <summary>
        /// Device ID of a block device.
        /// </summary>
        public const uint BlockDeviceId = 2;

        /// <summary>
        /// Sector size: requests address the disk in 512-byte sectors whatever the image is.
        /// </summary>
        public const int SectorSize = 512;

        /// <summary>
        /// VIRTIO_BLK_F_RO: the disk is read-only (bit 5).
        /// </summary>
        public const ulong FeatureReadOnly = 1ul << 5;

        /// <summary>
        /// VIRTIO_BLK_F_FLUSH: the device takes FLUSH requests (bit 9).
        /// </summary>
        public const ulong FeatureFlush = 1ul << 9;

        /// <summary>
        /// Request type IN: read from the disk.
        /// </summary>
        public const uint TypeIn = 0;

        /// <summary>
        /// Request type OUT: write to the disk.
        /// </summary>
        public const uint TypeOut = 1;

        /// <summary>
        /// Request type FLUSH.
        /// </summary>
        public const uint TypeFlush = 4;

        /// <summary>
        /// Request type GET_ID: the serial number.
        /// </summary>
        public const uint TypeGetId = 8;

        /// <summary>
        /// Status: done.
        /// </summary>
        public const byte StatusOk = 0;

        /// <summary>
        /// Status: device or driver error.
        /// </summary>
        public const byte StatusIoError = 1;

        /// <summary>
        /// Status: the request type is not supported.
        /// </summary>
        public const byte StatusUnsupported = 2;

        private const int HeaderSize = 16;
        private const int IdSize = 20;
        private const int QueueSize = 256;

        /// <inheritdoc/>
        public uint DeviceId => BlockDeviceId;

        /// <inheritdoc/>
        public ulong DeviceFeatures
            => VirtioMmio.FeatureVersion1 | FeatureFlush | (IsReadOnly ? FeatureReadOnly : 0ul);

        /// <inheritdoc/>
        public int QueueCount => 1;

        /// <inheritdoc/>
        public ushort QueueSizeMax => QueueSize;

        /// <inheritdoc/>
        public int StorageSlotCount => 1;

        /// <summary>
        /// The features the driver accepted at its last FEATURES_OK.
        /// </summary>
        public ulong AcceptedFeatures => _accepted;

        /// <summary>
        /// True when a disk is mounted on unit 0.
        /// </summary>
        public bool HasMedia => _isMounted != null && _isMounted(_controllerId, 0);

        /// <summary>
        /// Disk size in 512-byte sectors; 0 with no disk. A partial last sector is not counted.
        /// </summary>
        public ulong Capacity
        {
            get
            {
                if (!HasMedia || _deviceInfo == null) return 0;
                DeviceInfo? info = _deviceInfo(_controllerId, 0);
                return info == null ? 0ul : (ulong)info.Size / SectorSize;
            }
        }

        private bool IsReadOnly
        {
            get
            {
                if (!HasMedia || _deviceInfo == null) return false;
                DeviceInfo? info = _deviceInfo(_controllerId, 0);
                return info != null && info.IsReadOnly;
            }
        }

        /// <inheritdoc/>
        public void WireStorageCallbacks(string controllerId, BlockReadDelegate readBlock, BlockWriteDelegate writeBlock,
                                         IsMountedDelegate isMounted, DeviceInfoDelegate deviceInfo)
        {
            _controllerId = controllerId;
            _readBlock = readBlock;
            _writeBlock = writeBlock;
            _isMounted = isMounted;
            _deviceInfo = deviceInfo;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Offset 0 holds the capacity, a little-endian u64 in sectors; nothing else is offered.
        /// </remarks>
        public byte ReadConfig(uint offset)
        {
            if (offset >= 8) return 0;
            return (byte)(Capacity >> (int)(offset * 8));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Nothing is writable: the only writable field, writeback, needs VIRTIO_BLK_F_CONFIG_WCE.
        /// </remarks>
        public void WriteConfig(uint offset, byte value)
        {
        }

        /// <inheritdoc/>
        public void AcceptFeatures(ulong features)
        {
            _accepted = features;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            _accepted = 0;
        }

        /// <inheritdoc/>
        public uint Process(int queue, VirtqChain chain)
        {
            if (chain.ReadableLength < HeaderSize || chain.WritableLength < 1) return 0;
            if (!chain.Read(0, _header)) return 0;
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(_header);
            ulong sector = BinaryPrimitives.ReadUInt64LittleEndian(_header.AsSpan(8));
            uint statusAt = chain.WritableLength - 1;

            switch (type)
            {
                case TypeIn:
                    return Finish(chain, statusAt, ReadSectors(chain, sector, statusAt), statusAt);
                case TypeOut:
                    return Finish(chain, statusAt, WriteSectors(chain, sector, chain.ReadableLength - HeaderSize), 0);
                case TypeFlush:
                    return Finish(chain, statusAt, StatusOk, 0);
                case TypeGetId:
                    if (statusAt < IdSize) return Finish(chain, statusAt, StatusIoError, 0);
                    Span<byte> id = stackalloc byte[IdSize];
                    id.Clear();
                    if (!chain.Write(0, id)) return 0;
                    return Finish(chain, statusAt, StatusOk, IdSize);
                default:
                    return Finish(chain, statusAt, StatusUnsupported, 0);
            }
        }

        // Writes the status byte; the used length counts the data written plus that byte.
        private static uint Finish(VirtqChain chain, uint statusAt, byte status, uint dataWritten)
        {
            Span<byte> one = stackalloc byte[1];
            one[0] = status;
            if (!chain.Write(statusAt, one)) return 0;
            return (status == StatusOk ? dataWritten : 0) + 1;
        }

        private byte ReadSectors(VirtqChain chain, ulong sector, uint length)
        {
            if (!InRange(sector, length) || _readBlock == null) return StatusIoError;
            if (length == 0) return StatusOk;
            byte[] data = _readBlock(_controllerId, 0, (long)(sector * SectorSize), (int)length);
            if (data.Length < length) return StatusIoError;
            return chain.Write(0, data.AsSpan(0, (int)length)) ? StatusOk : StatusIoError;
        }

        private byte WriteSectors(VirtqChain chain, ulong sector, uint length)
        {
            if (!InRange(sector, length) || _writeBlock == null || IsReadOnly) return StatusIoError;
            if (length == 0) return StatusOk;
            byte[] data = new byte[length];
            if (!chain.Read(HeaderSize, data)) return StatusIoError;
            _writeBlock(_controllerId, 0, (long)(sector * SectorSize), data);
            return StatusOk;
        }

        // A whole number of sectors that ends on the disk.
        private bool InRange(ulong sector, uint length)
        {
            if (length % SectorSize != 0 || !HasMedia) return false;
            ulong capacity = Capacity;
            ulong count = length / SectorSize;
            return sector <= capacity && count <= capacity - sector;
        }
    }
}
