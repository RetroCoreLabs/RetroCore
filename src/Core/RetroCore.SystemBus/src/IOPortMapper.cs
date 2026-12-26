//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Common;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// 8-bit / 16-bit I/O port dispatcher. Holds the list of
    /// <see cref="IIODevice"/> attached to the bus and routes
    /// <c>IN</c> / <c>OUT</c> to the device that claims the port. Used by
    /// Z80, 8080/8085, and x86 machines; not used on purely memory-mapped
    /// architectures (6502 / 6809 / 68000).
    /// </summary>
    public class IOPortMapper
    {
        private readonly List<IIODevice> _ioDevices = new();
        private readonly Dictionary<string, IIODevice> _deviceNames = new();
        private readonly Dictionary<IIODevice, string> _namesByDevice = new();

        /// <summary>Enable per-access logging via <see cref="PortAccessed"/>.</summary>
        public bool DebuggingEnabled { get; set; }

        /// <summary>Raised on every port access when <see cref="DebuggingEnabled"/> is true.</summary>
        public event IOPortLogHandler? PortAccessed;

        /// <summary>Install an I/O device. Device is appended to the dispatch list — first registration wins for overlapping port ranges.</summary>
        public void InstallDevice(IIODevice device, string name)
        {
            _ioDevices.Add(device);
            _deviceNames[name] = device;
            _namesByDevice[device] = name;
            Logger.Log($"[IO PORT] Installed I/O device {name} at ports ${device.StartPort:X2}-${device.EndPort:X2}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Install an I/O device at the FRONT of the dispatch list so it takes PRECEDENCE over
        /// already-installed devices for any port they both claim. Use this for a narrow
        /// special-case handler that must shadow a broad range owned by an earlier device —
        /// e.g. the IBM AT IDE device-control register at 0x3F6, which numerically overlaps the
        /// uPD765 floppy controller's 0x3F0-0x3F7 window but belongs to the IDE channel.
        /// </summary>
        public void InstallDeviceFirst(IIODevice device, string name)
        {
            _ioDevices.Insert(0, device);
            _deviceNames[name] = device;
            _namesByDevice[device] = name;
            Logger.Log($"[IO PORT] Installed (priority) I/O device {name} at ports ${device.StartPort:X2}-${device.EndPort:X2}", Logger.LogLevel.Device);
        }

        /// <summary>Remove a previously installed device by name.</summary>
        public void RemoveDevice(string name)
        {
            if (_deviceNames.TryGetValue(name, out IIODevice? device))
            {
                _ioDevices.Remove(device);
                _deviceNames.Remove(name);
                _namesByDevice.Remove(device);
            }
        }

        /// <summary>Read one byte from the port, walking the device list. Returns <c>0xFF</c> for unmapped ports.</summary>
        public byte ReadPort(uint port)
        {
            port &= 0xFFFF;

            for (int i = 0; i < _ioDevices.Count; i++)
            {
                IIODevice device = _ioDevices[i];
                if (device.IsMappedPort(port))
                {
                    byte value = device.ReadPort(port);
                    if (DebuggingEnabled)
                        PortAccessed?.Invoke(port, value, false);
                    return value;
                }
            }

            if (DebuggingEnabled)
                PortAccessed?.Invoke(port, 0xFF, false);
            return 0xFF;
        }

        /// <summary>Write one byte to whichever device claims the port. Silently discarded for unmapped ports.</summary>
        public void WritePort(uint port, byte value)
        {
            port &= 0xFFFF;

            for (int i = 0; i < _ioDevices.Count; i++)
            {
                IIODevice device = _ioDevices[i];
                if (device.IsMappedPort(port))
                {
                    device.WritePort(port, value);
                    if (DebuggingEnabled)
                        PortAccessed?.Invoke(port, value, true);
                    return;
                }
            }

            if (DebuggingEnabled)
                PortAccessed?.Invoke(port, value, true);
        }

        /// <summary>Call <c>Reset</c> on every installed device.</summary>
        public void Reset()
        {
            for (int i = 0; i < _ioDevices.Count; i++)
            {
                _ioDevices[i].Reset();
            }
        }

        /// <summary>All devices currently installed, in registration order.</summary>
        public IReadOnlyList<IIODevice> GetDevices() => _ioDevices;

        /// <summary>Look up a device by the name it was registered under.</summary>
        public IIODevice? GetDevice(string name)
        {
            _deviceNames.TryGetValue(name, out IIODevice? device);
            return device;
        }

        /// <summary>Reverse lookup — find the name under which a device is registered.</summary>
        public string? GetDeviceName(IIODevice device)
        {
            _namesByDevice.TryGetValue(device, out string? name);
            return name;
        }
    }
}
