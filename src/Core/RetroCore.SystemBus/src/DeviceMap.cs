//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// Says for each address which devices of a <see cref="MemoryMapper"/> claim it, without asking them again.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The addresses lie in pages of 4 KB. The first access to a page asks every device about each of its addresses,
    /// and the page keeps the answers. A page holds one entry when all its addresses are claimed by the same devices,
    /// and more only when they differ, so a device with much memory costs next to nothing.
    /// </para>
    /// <para>
    /// A map belongs to one list of devices and its answers never change: the mapper makes a new one when a device is
    /// added, removed or moved. Whether a device is enabled is not in it; that is asked at each access.
    /// </para>
    /// </remarks>
    internal sealed class DeviceMap
    {
        private readonly IMemoryDevice[] _devices;
        private readonly AccessWidthRule[]?[] _widthRules;
        private readonly DeviceClaim[]?[]?[] _regions = new DeviceClaim[]?[1 << 32 - RegionShift][];
        // The same pages: the device that has a whole page for itself and no width rules. Null where there is none, or the page is not made.
        private readonly IMemoryDevice?[]?[] _onlyDevices = new IMemoryDevice?[1 << 32 - RegionShift][];
        // Every group of devices found so far. Whoever makes a page holds the lock on it.
        private readonly List<DeviceClaim> _claims = new List<DeviceClaim> { DeviceClaim.Nobody };

        private const int PageShift = 12;
        private const int PageBytes = 1 << PageShift;
        private const int RegionShift = 22;
        private const uint PagesInRegion = 1u << RegionShift - PageShift;

        /// <summary>
        /// Makes an empty map for the devices a mapper has now.
        /// </summary>
        /// <param name="devices">
        /// The devices, in the order in which they are asked.
        /// </param>
        /// <param name="widthRules">
        /// The access-width rules of each device, or null for one that has none.
        /// </param>
        public DeviceMap(List<IMemoryDevice> devices, List<AccessWidthRule[]?> widthRules)
        {
            _devices = devices.ToArray();
            _widthRules = widthRules.ToArray();
        }

        /// <summary>
        /// The devices that claim an address.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The devices, with none of them for an address nobody claims.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DeviceClaim At(uint address)
        {
            DeviceClaim[]?[]? region = _regions[address >> RegionShift];
            if (region != null)
            {
                DeviceClaim[]? page = region[address >> PageShift & (PagesInRegion - 1)];
                if (page != null) return page[address & (uint)(page.Length - 1)];
            }
            return AtNewPage(address);
        }

        /// <summary>
        /// The devices that claim the first byte of an access, and whether they are known to claim all of it.
        /// </summary>
        /// <param name="address">
        /// The bus address of the first byte.
        /// </param>
        /// <param name="widthBytes">
        /// The width of the access.
        /// </param>
        /// <param name="isSameForAll">
        /// True when the access lies in a page that belongs wholly to these devices. False says nothing: the other bytes
        /// must be looked up.
        /// </param>
        /// <returns>
        /// The devices, as from <see cref="At(uint)"/>.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public DeviceClaim At(uint address, int widthBytes, out bool isSameForAll)
        {
            DeviceClaim[]?[]? region = _regions[address >> RegionShift];
            if (region != null)
            {
                DeviceClaim[]? page = region[address >> PageShift & (PagesInRegion - 1)];
                if (page != null)
                {
                    isSameForAll = page.Length == 1 && (address & (PageBytes - 1)) <= (uint)(PageBytes - widthBytes);
                    return page[address & (uint)(page.Length - 1)];
                }
            }
            isSameForAll = false;
            return AtNewPage(address);
        }

        /// <summary>
        /// The device that has the whole page of an access for itself and takes every width, enabled or not. The short way for the memory and
        /// the large chips of a machine; it finds nothing that <see cref="At(uint)"/> does not find.
        /// </summary>
        /// <param name="address">
        /// The bus address of the first byte.
        /// </param>
        /// <param name="widthBytes">
        /// The width of the access.
        /// </param>
        /// <returns>
        /// The device, or null when the map must be asked: more devices claim the page or a part of it, the device has
        /// access-width rules, the access goes over the end of the page, or nobody asked for the page before.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public IMemoryDevice? OnlyDeviceAt(uint address, int widthBytes)
        {
            IMemoryDevice?[]? region = _onlyDevices[address >> RegionShift];
            if (region == null || (address & (PageBytes - 1)) > (uint)(PageBytes - widthBytes)) return null;
            return region[address >> PageShift & (PagesInRegion - 1)];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private DeviceClaim AtNewPage(uint address)
        {
            lock (_claims)
            {
                DeviceClaim[]?[] region = _regions[address >> RegionShift] ??= new DeviceClaim[]?[PagesInRegion];
                DeviceClaim[] page = Shortened(MakePage(address & ~(uint)(PageBytes - 1)));
                region[address >> PageShift & (PagesInRegion - 1)] = page;
                if (page.Length == 1 && page[0].OnlyDevice != null)
                {
                    IMemoryDevice?[] only = _onlyDevices[address >> RegionShift] ??= new IMemoryDevice?[PagesInRegion];
                    only[address >> PageShift & (PagesInRegion - 1)] = page[0].OnlyDevice;
                }
                return page[address & (uint)(page.Length - 1)];
            }
        }

        // The devices are asked one after the other, so each entry gets them in their order.
        private DeviceClaim[] MakePage(uint first)
        {
            DeviceClaim[] page = new DeviceClaim[PageBytes];
            Array.Fill(page, DeviceClaim.Nobody);
            for (int d = 0; d < _devices.Length; d++)
            {
                IMemoryDevice device = _devices[d];
                DeviceClaim before = DeviceClaim.Nobody;
                DeviceClaim? after = null;
                for (uint i = 0; i < PageBytes; i++)
                {
                    if (!device.IsMappedAddress(first + i)) continue;
                    if (after == null || !ReferenceEquals(page[i], before))
                    {
                        before = page[i];
                        after = With(before, device, _widthRules[d]);
                    }
                    page[i] = after;
                }
            }
            return page;
        }

        private DeviceClaim With(DeviceClaim before, IMemoryDevice device, AccessWidthRule[]? widthRules)
        {
            for (int i = 0; i < _claims.Count; i++)
            {
                if (_claims[i].IsWith(before, device)) return _claims[i];
            }
            DeviceClaim claim = new DeviceClaim(before, device, widthRules);
            _claims.Add(claim);
            return claim;
        }

        // Half a page is enough when the other half is the same, and so on down to one entry.
        private static DeviceClaim[] Shortened(DeviceClaim[] page)
        {
            int length = page.Length;
            while (length > 1 && page.AsSpan(0, length / 2).SequenceEqual(page.AsSpan(length / 2, length / 2)))
            {
                length /= 2;
            }
            if (length == page.Length) return page;
            return page[..length];
        }
    }
}
