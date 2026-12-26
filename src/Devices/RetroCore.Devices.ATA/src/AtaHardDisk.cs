//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Storage;
using RetroCore.Buses.ATA;
using RetroCore.Common;

namespace RetroCore.Devices.ATA
{
    /// <summary>
    /// An IDE / PATA hard disk on an <see cref="AtaBus"/>, backed by the machine's
    /// <c>StorageManager</c>. Its 512-byte sectors flow through the
    /// <see cref="IStorageCallbackReceiver"/> block callbacks, so a host wires it
    /// with <c>MachineBase.AddController(id, disk)</c> — the same seam the SCSI and
    /// floppy controllers use.
    /// </summary>
    /// <remarks>
    /// The drive addresses its image as controller <c>id</c> + the configured
    /// storage unit at a byte position of <c>lba * 512</c>. Until the
    /// callbacks are wired (or when no image is mounted) reads return zero-filled
    /// sectors and writes are dropped, so an unmounted drive is inert rather than
    /// faulting.
    /// </remarks>
    public class AtaHardDisk : AtaDevice, IStorageCallbackReceiver
    {
        private readonly int _unit;

        private string _controllerId = string.Empty;
        private BlockReadDelegate? _readBlock;
        private BlockWriteDelegate? _writeBlock;
        private IsMountedDelegate? _isMounted;
        private DeviceInfoDelegate? _deviceInfo;

        // How many writes this drive has refused; the first and then every 256th is logged, so a guest that
        // keeps retrying does not flood the log while the refusals stay visible.
        private long _refusedWrites;

        /// <summary>
        /// Construct a hard disk.
        /// </summary>
        /// <param name="config">Geometry / identity for the drive.</param>
        /// <param name="deviceId">Channel position: 0 (master) or 1 (slave).</param>
        /// <param name="unit">Storage unit index passed to the block callbacks (default 0).</param>
        public AtaHardDisk(IAtaConfigurable config, int deviceId = 0, int unit = 0)
            : base(config, deviceId)
        {
            _unit = unit;
        }

        /// <summary><c>true</c> when the backing image is mounted in the StorageManager.</summary>
        public bool IsMounted => _isMounted?.Invoke(_controllerId, _unit) ?? false;

        // ── IStorageCallbackReceiver ─────────────────────────────────────────

        /// <inheritdoc/>
        public int StorageSlotCount => 1;

        /// <inheritdoc/>
        public void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo)
        {
            _controllerId = controllerId;
            _readBlock = readBlock;
            _writeBlock = writeBlock;
            _isMounted = isMounted;
            _deviceInfo = deviceInfo;
        }

        // ── AtaDevice block hooks ────────────────────────────────────────────

        /// <inheritdoc/>
        protected override void ReadBlock(uint lba, byte[] destination)
        {
            if (_readBlock == null)
            {
                System.Array.Clear(destination, 0, destination.Length);
                return;
            }

            // The drive's geometry can be bigger than its image file: the PC/AT snaps a disk to a BIOS drive
            // type and never grows the file. A sector past the end of the file reads as zeros, and so does the
            // part of a sector the file only half holds. The file is not touched.
            long position = (long)lba * SectorSize;
            long backed = BackedBytes();
            int want = SectorSize;
            if (backed >= 0)
            {
                long left = backed - position;
                want = left <= 0 ? 0 : (left < SectorSize ? (int)left : SectorSize);
            }
            if (want == 0)
            {
                System.Array.Clear(destination, 0, destination.Length);
                return;
            }

            byte[] data = _readBlock(_controllerId, _unit, position, want);
            int n = data.Length < SectorSize ? data.Length : SectorSize;
            System.Array.Copy(data, 0, destination, 0, n);
            if (n < SectorSize)
                System.Array.Clear(destination, n, SectorSize - n);
        }

        /// <inheritdoc/>
        protected override void WriteBlock(uint lba, byte[] source)
        {
            // StorageManager.WriteBlock consumes the buffer synchronously, so the
            // device's reused sector buffer can be handed over directly (matches
            // the SCSI / floppy controllers).
            _writeBlock?.Invoke(_controllerId, _unit, (long)lba * SectorSize, source);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A write to a read-only image is aborted. A write to a sector past the end of the image file is
        /// aborted with "ID not found" (the sector is not there): the file is never grown to make room. Both
        /// are logged.
        /// </remarks>
        protected override AtaError CheckWrite(uint lba)
        {
            DeviceInfo? info = _deviceInfo?.Invoke(_controllerId, _unit);
            if (info == null)
            {
                // No image mounted: the drive is inert and the write is dropped (see the class remarks).
                return AtaError.None;
            }

            long end = ((long)lba + 1) * SectorSize;
            if (info.IsReadOnly)
            {
                LogRefusedWrite(lba, "the image is mounted read-only");
                return AtaError.Aborted;
            }
            if (end > info.Size)
            {
                LogRefusedWrite(lba, "the sector is past the end of the image file (" + info.Size + " bytes), and the file is never grown");
                return AtaError.IdNotFound;
            }
            return AtaError.None;
        }

        // Bytes the mounted image holds, or -1 when the drive cannot ask (no callbacks wired).
        private long BackedBytes()
        {
            DeviceInfo? info = _deviceInfo?.Invoke(_controllerId, _unit);
            return info == null ? -1 : info.Size;
        }

        private void LogRefusedWrite(uint lba, string why)
        {
            _refusedWrites++;
            if (_refusedWrites == 1 || (_refusedWrites & 0xFF) == 0)
            {
                Logger.Log($"[ATA] {_controllerId}: write to sector {lba} refused as a disk error: {why}"
                    + (_refusedWrites > 1 ? $" ({_refusedWrites} writes refused so far)" : string.Empty), Logger.LogLevel.Warning);
            }
        }
    }
}
