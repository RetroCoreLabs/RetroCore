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
    /// Memory-device dispatcher. Holds the list of <see cref="IMemoryDevice"/>
    /// attached to the bus, and routes reads/writes to whichever device claims
    /// the address (first-wins order by registration). Unmapped reads return
    /// <c>0xFF</c> to match the behaviour of most retro systems when the
    /// address decoder isn't driven.
    ///
    /// <para>This is the "slow path" of <see cref="SystemBus"/> — the fast
    /// path (byte-array RAM/ROM regions) and the overlay path are checked
    /// before the mapper fires, so this code runs only for actual I/O-mapped
    /// devices (chipset registers, VDC control blocks, etc.).</para>
    /// </summary>
    public class MemoryMapper
    {
        private readonly List<IMemoryDevice> _devices = new();
        private readonly Dictionary<string, IMemoryDevice> _deviceNames = new();
        private readonly Dictionary<IMemoryDevice, string> _namesByDevice = new();
        // Index-parallel to _devices: each device's access-width rules
        // (ChipRegisterAccessWidthAttribute), or null when it declares none.
        private readonly List<AccessWidthRule[]?> _widthRules = new();
        private int _devicesWithWidthRules;
        private bool _debuggingEnabled;

        // Told when a device is installed or removed, or the per-access logging is switched: the
        // bus that owns this mapper then decides again whether its paged read windows may stay
        // open (SystemBus.OpenPagedMemoryWindow).
        internal MemoryMapperChanged? Changed;

        /// <summary>
        /// Says that the device list or the per-access logging of a mapper has changed.
        /// </summary>
        internal delegate void MemoryMapperChanged();

        /// <summary>
        /// True when an installed device declares access-width rules. The space asks
        /// <see cref="AdmitsWidth"/> only then, so a space without such a device pays one test.
        /// </summary>
        public bool HasWidthRules => _devicesWithWidthRules != 0;

        /// <summary>Enable per-access logging via <see cref="MemoryAccessed"/>. Default false — leaves the hot path branchless.</summary>
        public bool DebuggingEnabled
        {
            get => _debuggingEnabled;
            set
            {
                _debuggingEnabled = value;
                Changed?.Invoke();
            }
        }

        /// <summary>Raised on every access to a mapper-routed address when <see cref="DebuggingEnabled"/> is true.</summary>
        public event IOPortLogHandler? MemoryAccessed;

        /// <summary>Install a memory device. Device is appended to the dispatch list — first registration wins for overlapping ranges.</summary>
        public void InstallDevice(IMemoryDevice device, string name)
        {
            _devices.Add(device);
            AccessWidthRule[]? rules = ChipRegisterInspection.GetAccessWidthRules(device);
            _widthRules.Add(rules);
            if (rules != null) _devicesWithWidthRules++;
            _deviceNames[name] = device;
            _namesByDevice[device] = name;
            Logger.Log($"[MEMORY] Installed memory device {name} at ${device.StartAddress:X4}-${device.EndAddress:X4}", Logger.LogLevel.Device);
            Changed?.Invoke();
        }

        /// <summary>Remove a previously installed device by name.</summary>
        public void RemoveDevice(string name)
        {
            if (_deviceNames.TryGetValue(name, out IMemoryDevice? device))
            {
                int index = _devices.IndexOf(device);
                if (index >= 0)
                {
                    if (_widthRules[index] != null) _devicesWithWidthRules--;
                    _devices.RemoveAt(index);
                    _widthRules.RemoveAt(index);
                }
                _deviceNames.Remove(name);
                _namesByDevice.Remove(device);
                Changed?.Invoke();
            }
        }

        /// <summary>Read one byte, walking the device list. Returns <c>0xFF</c> for unmapped addresses.</summary>
        public byte Read(uint address)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                IMemoryDevice device = _devices[i];
                if (device.IsEnabled && device.IsMappedAddress(address))
                {
                    byte value = device.ReadByte(address);
                    if (DebuggingEnabled)
                        MemoryAccessed?.Invoke(address, value, false);
                    return value;
                }
            }

            if (DebuggingEnabled)
                MemoryAccessed?.Invoke(address, 0xFF, false);
            return 0xFF;
        }

        /// <summary>
        /// Attempt to read one byte. Returns <c>true</c> and writes the byte to
        /// <paramref name="value"/> when a device claims the address; returns
        /// <c>false</c> when no device matched (caller decides whether to return
        /// a default byte, raise a bus error, etc.). Used by the per-space
        /// unmapped-access policy in <see cref="SystemBus"/>.
        /// </summary>
        public bool TryRead(uint address, out byte value)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                IMemoryDevice device = _devices[i];
                if (device.IsEnabled && device.IsMappedAddress(address))
                {
                    value = device.ReadByte(address);
                    if (DebuggingEnabled)
                        MemoryAccessed?.Invoke(address, value, false);
                    return true;
                }
            }

            value = 0xFF;
            return false;
        }

        /// <summary>
        /// The device that claims both bytes of a word, or null when no single device does.
        /// </summary>
        /// <remarks>
        /// On the same terms as <see cref="TryRead16"/>.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <returns>
        /// The device, or null.
        /// </returns>
        public IMemoryDevice? DeviceForWord(uint address) => OneDeviceFor(address, 2);

        /// <summary>
        /// Attempt a 2-byte read as one call to the device that claims both bytes.
        /// </summary>
        /// <remarks>
        /// Succeeds only when the device that answers the first byte, by the same first-wins
        /// order as <see cref="TryRead"/>, is also the one that answers the second; otherwise,
        /// and while <see cref="DebuggingEnabled"/> is set (its event is per byte), it reads
        /// nothing and the caller reads byte by byte.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the high byte.
        /// </param>
        /// <param name="value">
        /// The value read, or 0 when nothing was read.
        /// </param>
        /// <returns>
        /// True when the device answered the access.
        /// </returns>
        public bool TryRead16(uint address, bool bigEndian, out ushort value)
        {
            IMemoryDevice? device = OneDeviceFor(address, 2);
            if (device == null)
            {
                value = 0;
                return false;
            }
            value = device.Read16(address, bigEndian);
            return true;
        }

        /// <summary>
        /// Attempt a 4-byte read as one call to the device that claims all four bytes.
        /// </summary>
        /// <remarks>
        /// On the same terms as <see cref="TryRead16"/>.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the most significant.
        /// </param>
        /// <param name="value">
        /// The value read, or 0 when nothing was read.
        /// </param>
        /// <returns>
        /// True when the device answered the access.
        /// </returns>
        public bool TryRead32(uint address, bool bigEndian, out uint value)
        {
            IMemoryDevice? device = OneDeviceFor(address, 4);
            if (device == null)
            {
                value = 0;
                return false;
            }
            value = device.Read32(address, bigEndian);
            return true;
        }

        /// <summary>
        /// Attempt a 2-byte write as one call to the device that claims both bytes.
        /// </summary>
        /// <remarks>
        /// On the same terms as <see cref="TryRead16"/>.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="value">
        /// The value to write.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the high byte.
        /// </param>
        /// <returns>
        /// True when the device took the access; false when nothing was written.
        /// </returns>
        public bool TryWrite16(uint address, ushort value, bool bigEndian)
        {
            IMemoryDevice? device = OneDeviceFor(address, 2);
            if (device == null)
            {
                return false;
            }
            device.Write16(address, value, bigEndian);
            return true;
        }

        /// <summary>
        /// Attempt a 4-byte write as one call to the device that claims all four bytes.
        /// </summary>
        /// <remarks>
        /// On the same terms as <see cref="TryRead16"/>.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="value">
        /// The value to write.
        /// </param>
        /// <param name="bigEndian">
        /// True when the first byte is the most significant.
        /// </param>
        /// <returns>
        /// True when the device took the access; false when nothing was written.
        /// </returns>
        public bool TryWrite32(uint address, uint value, bool bigEndian)
        {
            IMemoryDevice? device = OneDeviceFor(address, 4);
            if (device == null)
            {
                return false;
            }
            device.Write32(address, value, bigEndian);
            return true;
        }

        /// <summary>
        /// Attempt to read one byte for a debugger, without the read's side effects.
        ///         /// </summary>
        /// <remarks>
        /// Same device match as <see cref="TryRead"/>, but it asks the device for
        /// <see cref="IMemoryDevice.PeekByte"/>, which returns what a read would return without
        /// clearing a status flag, popping a FIFO or claiming an interrupt. No access event is
        /// raised: a debugger looking at memory is not the guest touching it.
        /// </remarks>
        /// <param name="address">
        /// The bus address to read.
        /// </param>
        /// <param name="value">
        /// The byte, or <c>0xFF</c> when no device claims the address.
        /// </param>
        /// <returns>
        /// True when a device claims the address.
        /// </returns>
        public bool TryPeek(uint address, out byte value)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                IMemoryDevice device = _devices[i];
                if (device.IsEnabled && device.IsMappedAddress(address))
                {
                    value = device.PeekByte(address);
                    return true;
                }
            }

            value = 0xFF;
            return false;
        }

        /// <summary>
        /// True when an enabled device claims <paramref name="address"/>: the same match as
        /// <see cref="TryRead"/>, without reading anything.
        /// </summary>
        /// <param name="address">
        /// The bus address to ask about.
        /// </param>
        /// <returns>
        /// True when a read or write there would reach a device.
        /// </returns>
        public bool IsAddressMapped(uint address)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                IMemoryDevice device = _devices[i];
                if (device.IsEnabled && device.IsMappedAddress(address)) return true;
            }
            return false;
        }

        /// <summary>
        /// Check an access against the width rules of the device that claims its address, and
        /// tell the device when it is refused.
        /// </summary>
        /// <remarks>
        /// The register is found by the access's first byte. An address no device claims, a
        /// device without rules, and an offset no rule covers all take every width. On a refusal
        /// the device's <see cref="IWrongWidthAccessDevice.OnWrongWidthAccess"/> runs; the caller
        /// then reports it to the machine and moves no byte.
        /// </remarks>
        /// <param name="address">
        /// The bus address of the first byte.
        /// </param>
        /// <param name="widthBytes">
        /// The width of the access: 1, 2 or 4.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        /// <returns>
        /// False when the device refuses the width.
        /// </returns>
        public bool AdmitsWidth(uint address, int widthBytes, bool isWrite)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                IMemoryDevice device = _devices[i];
                if (device.IsEnabled && device.IsMappedAddress(address))
                {
                    AccessWidthRule[]? rules = _widthRules[i];
                    if (rules == null) return true;
                    ulong offset = address - device.StartAddress;
                    for (int r = 0; r < rules.Length; r++)
                    {
                        if (offset >= rules[r].FirstOffset && offset <= rules[r].LastOffset)
                        {
                            if ((rules[r].Accepted & (AccessWidths)widthBytes) != 0) return true;
                            if (device is IWrongWidthAccessDevice wrongWidth)
                            {
                                wrongWidth.OnWrongWidthAccess(address, widthBytes, isWrite);
                            }
                            return false;
                        }
                    }
                    return true;
                }
            }
            return true;
        }

        /// <summary>Write one byte to whichever device claims the address. Silently discarded for unmapped addresses.</summary>
        public void Write(uint address, byte value)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                IMemoryDevice device = _devices[i];
                if (device.IsEnabled && device.IsMappedAddress(address))
                {
                    device.WriteByte(address, value);
                    if (DebuggingEnabled)
                        MemoryAccessed?.Invoke(address, value, true);
                    return;
                }
            }

            if (DebuggingEnabled)
                MemoryAccessed?.Invoke(address, value, true);
        }

        /// <summary>
        /// Attempt to write one byte. Returns <c>true</c> when a device
        /// claimed the address (write applied); returns <c>false</c> when no
        /// device matched (caller decides whether to silently drop the write
        /// or raise a bus error). Companion to <see cref="TryRead"/>.
        /// </summary>
        public bool TryWrite(uint address, byte value)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                IMemoryDevice device = _devices[i];
                if (device.IsEnabled && device.IsMappedAddress(address))
                {
                    device.WriteByte(address, value);
                    if (DebuggingEnabled)
                        MemoryAccessed?.Invoke(address, value, true);
                    return true;
                }
            }

            if (DebuggingEnabled)
                MemoryAccessed?.Invoke(address, value, true);
            return false;
        }

        /// <summary>Enable a previously installed device. Used for runtime ROM/RAM banking — disabled devices are skipped during address decode.</summary>
        public bool EnableDevice(string name)
        {
            if (_deviceNames.TryGetValue(name, out IMemoryDevice? device))
            {
                device.IsEnabled = true;
                return true;
            }
            return false;
        }

        /// <summary>Disable a previously installed device so lower-priority overlapping devices become visible.</summary>
        public bool DisableDevice(string name)
        {
            if (_deviceNames.TryGetValue(name, out IMemoryDevice? device))
            {
                device.IsEnabled = false;
                return true;
            }
            return false;
        }

        /// <summary>Call <c>Reset</c> on every installed device.</summary>
        public void Reset()
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                _devices[i].Reset();
            }
        }

        /// <summary>All devices currently installed, in registration order.</summary>
        public IReadOnlyList<IMemoryDevice> GetDevices() => _devices;

        /// <summary>Look up a device by the name it was registered under.</summary>
        public IMemoryDevice? GetDevice(string name)
        {
            _deviceNames.TryGetValue(name, out IMemoryDevice? device);
            return device;
        }

        /// <summary>Reverse lookup — find the name under which a device is registered.</summary>
        public string? GetDeviceName(IMemoryDevice device)
        {
            _namesByDevice.TryGetValue(device, out string? name);
            return name;
        }

        /// <summary>
        /// The device that answers every byte of an access, or null when the bytes would go to
        /// more than one device, or to none, or the per-byte access event is on.
        /// </summary>
        /// <remarks>
        /// Byte by byte, each byte goes to the first enabled device in installation order that
        /// claims it. The access goes to one device only when the device found for the first
        /// byte claims the others too and no device installed before it claims any of them.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="widthBytes">
        /// 2 or 4.
        /// </param>
        /// <returns>
        /// The device, or null.
        /// </returns>
        private IMemoryDevice? OneDeviceFor(uint address, int widthBytes)
        {
            if (DebuggingEnabled)
            {
                return null;
            }
            for (int i = 0; i < _devices.Count; i++)
            {
                IMemoryDevice device = _devices[i];
                if (device.IsEnabled && device.IsMappedAddress(address))
                {
                    for (uint k = 1; k < (uint)widthBytes; k++)
                    {
                        uint next = address + k;
                        if (next < address || !device.IsMappedAddress(next))
                        {
                            return null;
                        }
                        for (int j = 0; j < i; j++)
                        {
                            IMemoryDevice earlier = _devices[j];
                            if (earlier.IsEnabled && earlier.IsMappedAddress(next))
                            {
                                return null;
                            }
                        }
                    }
                    return device;
                }
            }
            return null;
        }
    }
}
