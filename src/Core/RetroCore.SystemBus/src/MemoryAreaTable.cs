//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// The areas found so far for one setting of the overlays of the flat bus.
    /// </summary>
    /// <remarks>
    /// It keeps its own copy of the overlays that are on and of the memory ranges. So what it finds is always right for
    /// its setting, also when another thread asks while the bus switches to another table.
    /// </remarks>
    internal sealed class MemoryAreaTable
    {
        /// <summary>
        /// The area found last for each place. <see cref="PlaceOf"/> gives the place of an address; the area there
        /// may be another one, so it must be asked whether it has the address.
        /// </summary>
        public readonly MemoryArea[] Places = new MemoryArea[PlaceCount];

        private readonly uint _lastAddress;
        private readonly int _shift;
        private readonly bool[] _isOn;
        private readonly MemoryOverlay[] _overlays;
        private readonly FastMemoryRange[] _ranges;
        // The area found last; each knows the one before it.
        private MemoryArea? _newest;

        private const int PlaceCount = 256;

        /// <summary>
        /// Makes a table in which nothing is found yet.
        /// </summary>
        /// <param name="lastAddress">
        /// The last address of the bus, which is also its address mask.
        /// </param>
        /// <param name="overlays">
        /// The overlays of the bus, switched as they are now.
        /// </param>
        /// <param name="overlayCount">
        /// How many of them there are.
        /// </param>
        /// <param name="ranges">
        /// The memory ranges of the bus.
        /// </param>
        /// <param name="rangeCount">
        /// How many of them there are.
        /// </param>
        public MemoryAreaTable(uint lastAddress, MemoryOverlay[] overlays, int overlayCount, FastMemoryRange[] ranges, int rangeCount)
        {
            _lastAddress = lastAddress;
            _shift = ShiftFor(lastAddress);
            _ranges = ranges.AsSpan(0, rangeCount).ToArray();
            _isOn = new bool[overlayCount];
            List<MemoryOverlay> on = new List<MemoryOverlay>();
            for (int i = 0; i < overlayCount; i++)
            {
                _isOn[i] = overlays[i].Enabled;
                if (_isOn[i]) on.Add(overlays[i]);
            }
            _overlays = on.ToArray();
            Array.Fill(Places, new MemoryArea(this));
        }

        /// <summary>
        /// Gives the shift for <see cref="PlaceOf"/>.
        /// </summary>
        /// <param name="lastAddress">
        /// The last address of the bus.
        /// </param>
        /// <returns>
        /// The shift that leaves the top 8 of up to 24 address bits.
        /// </returns>
        public static int ShiftFor(uint lastAddress) => Math.Max(0, BitOperations.PopCount(lastAddress & 0xFFFFFF) - 8);

        /// <summary>
        /// Gives the place of an address in <see cref="Places"/>.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <param name="shift">
        /// The shift from <see cref="ShiftFor"/>.
        /// </param>
        /// <returns>
        /// The place.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint PlaceOf(uint address, int shift) => ((address >> shift) ^ (address >> 24)) & (PlaceCount - 1);

        /// <summary>
        /// Tells whether the table is for the overlays as they are switched now.
        /// </summary>
        /// <param name="overlays">
        /// The overlays of the bus, the same ones the table was made with.
        /// </param>
        /// <param name="overlayCount">
        /// How many of them there are.
        /// </param>
        /// <returns>
        /// True when the same ones are on.
        /// </returns>
        public bool IsFor(MemoryOverlay[] overlays, int overlayCount)
        {
            for (int i = 0; i < overlayCount; i++)
            {
                if (overlays[i].Enabled != _isOn[i]) return false;
            }
            return true;
        }

        /// <summary>
        /// Finds the area of an address that is not at its place, and puts it there.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// The area.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public MemoryArea Find(uint address)
        {
            MemoryArea? area = _newest;
            while (area != null && address - area.Start >= area.Bytes) area = area.Next;
            if (area == null)
            {
                area = new MemoryArea(this, _newest, address, _lastAddress, _overlays, _ranges);
                _newest = area;
            }
            Places[PlaceOf(address, _shift)] = area;
            return area;
        }
    }
}
