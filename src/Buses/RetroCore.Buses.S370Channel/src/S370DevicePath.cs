//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// One path of an <see cref="IS370MultiPathDevice"/> as the channel sees it: what
    /// <see cref="S370ChannelSubsystem.Attach(ushort, IS370MultiPathDevice, int)"/> puts at the
    /// address. Every call goes to the device with this path's number, so the subsystem's own
    /// per-address state (subchannel, signals, interruption conditions) stays per path.
    /// </summary>
    public sealed class S370DevicePath : IS370Device, IS370SignalingDevice, IS370ResettableDevice, IS370ChainAwareDevice,
        IS370OperationalDevice, IS370StatusSelectingDevice, IS370SelectionRefusedDevice
    {
        /// <summary>The device.</summary>
        private readonly IS370MultiPathDevice _device;

        /// <summary>The path number.</summary>
        private readonly int _path;

        /// <summary>Make the channel's view of one path.</summary>
        /// <param name="device">The device.</param>
        /// <param name="path">The path number, 0 to <see cref="IS370MultiPathDevice.PathCount"/> - 1.</param>
        /// <exception cref="ArgumentOutOfRangeException">The device has no such path.</exception>
        public S370DevicePath(IS370MultiPathDevice device, int path)
        {
            ArgumentNullException.ThrowIfNull(device);
            if ((uint)path >= (uint)device.PathCount)
            {
                throw new ArgumentOutOfRangeException(nameof(path), "The device has " + device.PathCount + " path(s); path " + path + " does not exist.");
            }

            _device = device;
            _path = path;
        }

        /// <summary>Gets the device this path reaches.</summary>
        public IS370MultiPathDevice Device => _device;

        /// <summary>Gets the path number.</summary>
        public int Path => _path;

        /// <inheritdoc/>
        public ushort DeviceType => _device.DeviceType;

        /// <inheritdoc/>
        public S370UnitStatus PendingStatus => _device.PendingStatusOn(_path);

        /// <inheritdoc/>
        public bool Busy => _device.BusyOn(_path);

        /// <inheritdoc/>
        public bool Operational => _device.OperationalOn(_path);

        /// <inheritdoc/>
        public void ClearPendingStatus() => _device.ClearPendingStatusOn(_path);

        /// <inheritdoc/>
        public S370UnitStatus Select(byte command) => _device.SelectOn(_path, command);

        /// <inheritdoc/>
        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds) => _device.ExecuteOn(_path, command, data, out nanoseconds);

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals) => _device.ConnectOn(_path, signals);

        /// <inheritdoc/>
        public void ChainEnded() => _device.ChainEndedOn(_path);

        /// <inheritdoc/>
        public void SystemReset() => _device.SystemResetOn(_path);

        /// <inheritdoc/>
        public bool SelectsWithPendingStatus(byte command) => _device.SelectsWithPendingStatusOn(_path, command);

        /// <inheritdoc/>
        public void SelectionRefused(S370UnitStatus answer) => _device.SelectionRefusedOn(_path, answer);
    }
}
