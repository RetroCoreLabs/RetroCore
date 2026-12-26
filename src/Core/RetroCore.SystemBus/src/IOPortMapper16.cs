//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Common;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// 16-bit word-oriented I/O port dispatcher — used by the ND-100 <c>IOX</c>
    /// bus and similar word-addressed I/O architectures. Independent from
    /// <see cref="IOPortMapper"/> because the device shape and port-width are
    /// different (<see cref="IIODevice16"/> exposes word-addressed
    /// <c>ReadPort16</c> / <c>WritePort16</c>).
    /// </summary>
    public class IOPortMapper16
    {
        private readonly List<IIODevice16> _ioDevices = new();
        private readonly Dictionary<string, IIODevice16> _devicesByType = new();

        /// <summary>Install a device on the 16-bit I/O bus. Optional <paramref name="deviceType"/> enables later lookup via <see cref="FindDeviceByType"/>.</summary>
        public void InstallDevice(IIODevice16 device, string name, string? deviceType = null)
        {
            _ioDevices.Add(device);
            if (!string.IsNullOrEmpty(deviceType))
                _devicesByType[deviceType] = device;

            Logger.Log($"[IO16] Installed {name} at port 0x{device.IOBase:X4}-0x{device.IOBase + device.IOLength - 1:X4}",
                Logger.LogLevel.Device);
        }

        /// <summary>Find the device that claims the given port, or null if unmapped.</summary>
        public IIODevice16? FindDevice(uint port)
        {
            for (int i = 0; i < _ioDevices.Count; i++)
            {
                if (_ioDevices[i].IsMappedPort(port))
                    return _ioDevices[i];
            }
            return null;
        }

        /// <summary>Find a device by the <c>deviceType</c> tag passed to <see cref="InstallDevice"/> — used by disk-attach operations.</summary>
        public IIODevice16? FindDeviceByType(string deviceType)
        {
            _devicesByType.TryGetValue(deviceType, out IIODevice16? device);
            return device;
        }

        /// <summary>Reset every device, then clear the list (hot-plugging is not supported — call <see cref="InstallDevice"/> again to re-register).</summary>
        public void Reset()
        {
            for (int i = 0; i < _ioDevices.Count; i++)
            {
                _ioDevices[i].Reset();
            }
            _ioDevices.Clear();
            _devicesByType.Clear();
        }

        /// <summary>Device list for iteration by the machine. Called once during setup; the machine caches to an array for fast iteration during clock / IDENT.</summary>
        public IReadOnlyList<IIODevice16> GetDevices() => _ioDevices;
    }
}
