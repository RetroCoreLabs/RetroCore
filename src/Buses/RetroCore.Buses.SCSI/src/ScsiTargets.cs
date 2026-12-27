//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The disks, tapes and CD-ROM drives of one SCSI host adapter: makes them, takes them away and
    /// gives each of them the machine's storage calls.
    /// </summary>
    /// <remarks>
    /// Every adapter card needs the same handling, so it stands here once. The card wakes itself before
    /// it calls <see cref="Create"/> or <see cref="Remove"/>, as the bus changes.
    /// </remarks>
    public sealed class ScsiTargets
    {
        private readonly SCSIBus _bus;
        private readonly SCSIFullDevice?[] _devices;
        private readonly int _clockSpeed;
        private string _controllerId = "scsi0";
        private BlockReadDelegate? _readBlock;
        private BlockWriteDelegate? _writeBlock;
        private IsMountedDelegate? _isMounted;
        private DeviceInfoDelegate? _deviceInfo;

        /// <summary>
        /// Starts with no device.
        /// </summary>
        /// <param name="bus">
        /// The bus the devices are put on.
        /// </param>
        /// <param name="count">
        /// How many SCSI addresses, from 0, may hold a device.
        /// </param>
        /// <param name="clockSpeed">
        /// The rate in Hz the bus is clocked at, for the devices' own times; 0 when not used.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="bus"/> is null.
        /// </exception>
        public ScsiTargets(SCSIBus bus, int count, int clockSpeed = 0)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _devices = new SCSIFullDevice?[count];
            _clockSpeed = clockSpeed;
        }

        /// <summary>
        /// How many SCSI addresses may hold a device.
        /// </summary>
        public int Count => _devices.Length;

        /// <summary>
        /// The name the storage calls carry. It is passed on to every device.
        /// </summary>
        public string ControllerId
        {
            get => _controllerId;
            set
            {
                _controllerId = value;
                for (int i = 0; i < _devices.Length; i++)
                {
                    SCSIFullDevice? device = _devices[i];
                    if (device != null) device.ControllerId = value;
                }
            }
        }

        /// <summary>
        /// The device at an address.
        /// </summary>
        /// <param name="scsiId">
        /// The SCSI address.
        /// </param>
        /// <returns>
        /// The device, or null when there is none or the address is out of range.
        /// </returns>
        public SCSIFullDevice? Get(int scsiId) => (uint)scsiId < (uint)_devices.Length ? _devices[scsiId] : null;

        /// <summary>
        /// Makes a device and puts it on the bus. An address that is taken or out of range is left alone.
        /// </summary>
        /// <param name="scsiId">
        /// The SCSI address.
        /// </param>
        /// <param name="config">
        /// What the device is.
        /// </param>
        public void Create(int scsiId, SCSIDeviceConfig config)
        {
            if ((uint)scsiId >= (uint)_devices.Length || _devices[scsiId] != null) return;
            SCSIFullDevice device = SCSIDeviceFactory.Create(_bus, (byte)scsiId, _clockSpeed, config);
            device.DeviceStart();
            _devices[scsiId] = device;
            Wire(device, scsiId);
        }

        /// <summary>
        /// Takes a device off the bus.
        /// </summary>
        /// <param name="scsiId">
        /// The SCSI address.
        /// </param>
        public void Remove(int scsiId)
        {
            SCSIFullDevice? device = Get(scsiId);
            if (device == null) return;
            _bus.RemoveDevice(device);
            _devices[scsiId] = null;
        }

        /// <summary>
        /// Takes the machine's storage calls and gives them to every device, also those made later.
        /// </summary>
        /// <param name="controllerId">
        /// The name the calls carry.
        /// </param>
        /// <param name="readBlock">
        /// Reads from an image.
        /// </param>
        /// <param name="writeBlock">
        /// Writes to an image.
        /// </param>
        /// <param name="isMounted">
        /// Says if an image is there.
        /// </param>
        /// <param name="deviceInfo">
        /// Tells an image's size and if it may be written.
        /// </param>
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
            for (int i = 0; i < _devices.Length; i++)
            {
                SCSIFullDevice? device = _devices[i];
                if (device != null) Wire(device, i);
            }
        }

        private void Wire(SCSIFullDevice device, int unit)
        {
            device.ControllerId = _controllerId;
            device.DeviceUnit = unit;
            device.BlockReadCallback = _readBlock;
            device.BlockWriteCallback = _writeBlock;
            device.IsMountedCallback = _isMounted;
            device.DeviceInfoCallback = _deviceInfo;
        }
    }
}
