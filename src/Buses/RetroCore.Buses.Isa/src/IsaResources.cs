//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// Everything a card claims on the bus for one setting of its jumpers: what
    /// <see cref="IIsaCard.GetResources"/> returns.
    /// </summary>
    public sealed class IsaResources
    {
        private readonly List<IsaResource> _items = new List<IsaResource>();

        /// <summary>
        /// Gets the number of resources.
        /// </summary>
        public int Count => _items.Count;

        /// <summary>
        /// Gets one resource by its position.
        /// </summary>
        /// <param name="index">
        /// 0 to <see cref="Count"/> minus 1.
        /// </param>
        /// <returns>
        /// The resource.
        /// </returns>
        public IsaResource this[int index] => _items[index];

        /// <summary>
        /// Claims a run of I/O ports.
        /// </summary>
        /// <param name="first">
        /// The first port.
        /// </param>
        /// <param name="last">
        /// The last port (inclusive).
        /// </param>
        /// <returns>
        /// This set, for chaining.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="last"/> is below <paramref name="first"/> or above FFFFh.
        /// </exception>
        public IsaResources AddPorts(uint first, uint last)
        {
            if (last < first || last > 0xFFFF)
            {
                throw new ArgumentException("A port run must go upward and end at FFFFh or below.", nameof(last));
            }
            _items.Add(new IsaResource(IsaResourceKind.IoPorts, first, last));
            return this;
        }

        /// <summary>
        /// Claims a memory window.
        /// </summary>
        /// <param name="first">
        /// The first address.
        /// </param>
        /// <param name="last">
        /// The last address (inclusive).
        /// </param>
        /// <returns>
        /// This set, for chaining.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="last"/> is below <paramref name="first"/>.
        /// </exception>
        public IsaResources AddMemory(uint first, uint last)
        {
            if (last < first)
            {
                throw new ArgumentException("A memory window must go upward.", nameof(last));
            }
            _items.Add(new IsaResource(IsaResourceKind.Memory, first, last));
            return this;
        }

        /// <summary>
        /// Claims room for an option ROM.
        /// </summary>
        /// <param name="address">
        /// Where the ROM starts.
        /// </param>
        /// <param name="size">
        /// Its size in bytes.
        /// </param>
        /// <returns>
        /// This set, for chaining.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="size"/> is 0.
        /// </exception>
        public IsaResources AddOptionRom(uint address, uint size)
        {
            if (size == 0)
            {
                throw new ArgumentException("An option ROM has at least one byte.", nameof(size));
            }
            _items.Add(new IsaResource(IsaResourceKind.OptionRom, address, address + size - 1));
            return this;
        }

        /// <summary>
        /// Claims an interrupt line.
        /// </summary>
        /// <param name="line">
        /// The line, named by its pin on the slot.
        /// </param>
        /// <returns>
        /// This set, for chaining.
        /// </returns>
        public IsaResources AddIrq(int line)
        {
            _items.Add(new IsaResource(IsaResourceKind.Irq, (uint)line, (uint)line));
            return this;
        }

        /// <summary>
        /// Claims a DMA channel.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <returns>
        /// This set, for chaining.
        /// </returns>
        public IsaResources AddDma(int channel)
        {
            _items.Add(new IsaResource(IsaResourceKind.Dma, (uint)channel, (uint)channel));
            return this;
        }

        /// <summary>
        /// Gets whether a run of ports lies inside one claimed port run.
        /// </summary>
        /// <param name="first">
        /// The first port.
        /// </param>
        /// <param name="last">
        /// The last port (inclusive).
        /// </param>
        /// <returns>
        /// True when one <see cref="IsaResourceKind.IoPorts"/> resource holds the whole run.
        /// </returns>
        public bool CoversPorts(uint first, uint last) => Covers(IsaResourceKind.IoPorts, first, last);

        /// <summary>
        /// Gets whether a run of addresses lies inside one claimed memory window or option ROM.
        /// </summary>
        /// <param name="first">
        /// The first address.
        /// </param>
        /// <param name="last">
        /// The last address (inclusive).
        /// </param>
        /// <returns>
        /// True when one memory or option-ROM resource holds the whole run.
        /// </returns>
        public bool CoversMemory(uint first, uint last)
        {
            return Covers(IsaResourceKind.Memory, first, last) || Covers(IsaResourceKind.OptionRom, first, last);
        }

        /// <summary>
        /// Gets whether an interrupt line is claimed.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// True when it is.
        /// </returns>
        public bool HasIrq(int line) => Covers(IsaResourceKind.Irq, (uint)line, (uint)line);

        /// <summary>
        /// Gets whether a DMA channel is claimed.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <returns>
        /// True when it is.
        /// </returns>
        public bool HasDma(int channel) => Covers(IsaResourceKind.Dma, (uint)channel, (uint)channel);

        /// <summary>
        /// Describes every resource in plain words, separated by commas.
        /// </summary>
        /// <returns>
        /// For example <c>I/O ports 3F8h-3FFh, IRQ 4</c>; <c>nothing</c> for an empty set.
        /// </returns>
        public string Describe()
        {
            if (_items.Count == 0)
            {
                return "nothing";
            }
            string[] parts = new string[_items.Count];
            for (int i = 0; i < _items.Count; i++)
            {
                parts[i] = _items[i].Describe();
            }
            return string.Join(", ", parts);
        }

        // True when one resource of the kind holds first..last.
        private bool Covers(IsaResourceKind kind, uint first, uint last)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                IsaResource r = _items[i];
                if (r.Kind == kind && r.First <= first && last <= r.Last)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
