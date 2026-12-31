//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// The devices that claim an address, in the order in which a <see cref="MemoryMapper"/> asks them.
    /// </summary>
    internal sealed class DeviceClaim
    {
        /// <summary>
        /// The claim of an address no device has.
        /// </summary>
        public static readonly DeviceClaim Nobody = new DeviceClaim();

        private readonly IMemoryDevice[] _devices;
        private readonly AccessWidthRule[]?[] _widthRules;
        // The same devices, null for one that does not mind to get a word as two bytes.
        private readonly IWordBusDevice?[] _wordDevices;

        private DeviceClaim()
        {
            _devices = Array.Empty<IMemoryDevice>();
            _widthRules = Array.Empty<AccessWidthRule[]?>();
            _wordDevices = Array.Empty<IWordBusDevice?>();
        }

        /// <summary>
        /// Makes the claim of some devices and one more behind them.
        /// </summary>
        /// <param name="before">
        /// The devices in front.
        /// </param>
        /// <param name="device">
        /// The device behind them.
        /// </param>
        /// <param name="widthRules">
        /// Its access-width rules, or null.
        /// </param>
        public DeviceClaim(DeviceClaim before, IMemoryDevice device, AccessWidthRule[]? widthRules)
        {
            int count = before._devices.Length;
            _devices = new IMemoryDevice[count + 1];
            _widthRules = new AccessWidthRule[]?[count + 1];
            Array.Copy(before._devices, _devices, count);
            Array.Copy(before._widthRules, _widthRules, count);
            _devices[count] = device;
            _widthRules[count] = widthRules;
            _wordDevices = new IWordBusDevice?[count + 1];
            Array.Copy(before._wordDevices, _wordDevices, count);
            _wordDevices[count] = device as IWordBusDevice;
            HasWordDevice = before.HasWordDevice || _wordDevices[count] != null;
        }

        /// <summary>
        /// True when one of the devices must see a word as one access.
        /// </summary>
        public bool HasWordDevice { get; }

        /// <summary>
        /// True when no device claims the address, not even one that is switched off.
        /// </summary>
        public bool IsEmpty => _devices.Length == 0;

        /// <summary>
        /// The device when just one claims the address and it takes every width, enabled or not; else null.
        /// </summary>
        public IMemoryDevice? OnlyDevice => _devices.Length == 1 && _widthRules[0] == null ? _devices[0] : null;

        /// <summary>
        /// The device that answers now: the first one that is enabled.
        /// </summary>
        /// <returns>
        /// The device, or null.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IMemoryDevice? Answering()
        {
            IMemoryDevice[] devices = _devices;
            for (int i = 0; i < devices.Length; i++)
            {
                if (devices[i].IsEnabled) return devices[i];
            }
            return null;
        }

        /// <summary>
        /// The device that answers now, when it must see a word as one access.
        /// </summary>
        /// <returns>
        /// The device, or null when another kind of device answers, or none.
        /// </returns>
        public IWordBusDevice? AnsweringWords()
        {
            IMemoryDevice[] devices = _devices;
            for (int i = 0; i < devices.Length; i++)
            {
                if (devices[i].IsEnabled) return _wordDevices[i];
            }
            return null;
        }

        /// <summary>
        /// The device that answers now, with its access-width rules.
        /// </summary>
        /// <param name="widthRules">
        /// The rules, or null when it has none.
        /// </param>
        /// <returns>
        /// The device, or null.
        /// </returns>
        public IMemoryDevice? Answering(out AccessWidthRule[]? widthRules)
        {
            for (int i = 0; i < _devices.Length; i++)
            {
                if (!_devices[i].IsEnabled) continue;
                widthRules = _widthRules[i];
                return _devices[i];
            }
            widthRules = null;
            return null;
        }

        /// <summary>
        /// Says whether this is the claim of some devices and one more.
        /// </summary>
        /// <param name="before">
        /// The devices in front.
        /// </param>
        /// <param name="device">
        /// The device behind them.
        /// </param>
        /// <returns>
        /// True when it is.
        /// </returns>
        public bool IsWith(DeviceClaim before, IMemoryDevice device)
        {
            int count = before._devices.Length;
            return _devices.Length == count + 1 && ReferenceEquals(_devices[count], device)
                && _devices.AsSpan(0, count).SequenceEqual(before._devices);
        }
    }
}
