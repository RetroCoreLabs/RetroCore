//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Buses.IEC;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// Per-machine registry of which IEC device kind sits at each bus address, and
    /// the driver of attach/detach. The IEC analogue of an expansion host: it owns
    /// the address→kind map and the persistence of that map, but delegates every
    /// hardware action (adding/removing the device on the bus, updating the drive
    /// array, wiring the C128 burst path) back to the owning machine through two
    /// callbacks. That keeps this class free of any machine or Machines.Base
    /// dependency — it lives in <c>Devices.IEC</c> alongside the factory.
    /// </summary>
    /// <remarks>
    /// The machine seeds the default map at construction (four 1541s at #8-#11)
    /// with <see cref="SeedDefault"/> — the devices already exist, so seeding only
    /// records the map without re-applying. Later <see cref="Attach"/> / <see cref="Detach"/>
    /// mutate the live bus through the machine's apply/detach delegates.
    /// </remarks>
    public sealed class IecBusManager
    {
        /// <summary>
        /// Machine-supplied action that performs the hardware attach: add
        /// <paramref name="device"/> to the bus at <paramref name="deviceNumber"/>,
        /// remove whatever was there, and wire anything kind-specific (the C128
        /// burst path for <c>lle1571</c>). Returns <c>false</c> to reject the kind
        /// (e.g. a machine that does not support <c>lle1571</c>), leaving the map unchanged.
        /// </summary>
        /// <param name="deviceNumber">Target IEC device number.</param>
        /// <param name="kindId">The kind being attached.</param>
        /// <param name="device">The freshly constructed device.</param>
        /// <param name="info">The kind descriptor.</param>
        /// <returns><c>true</c> when the machine accepted and wired the device.</returns>
        public delegate bool ApplyAttach(int deviceNumber, string kindId, IECDevice device, IecDeviceKindInfo info);

        /// <summary>
        /// Machine-supplied action that performs the hardware detach: remove the
        /// device at <paramref name="deviceNumber"/> from the bus and restore the
        /// machine's default (a plain HLE 1541). Returns <c>false</c> to refuse.
        /// </summary>
        /// <param name="deviceNumber">The device number to detach.</param>
        /// <param name="kindId">The kind currently at that address.</param>
        /// <returns><c>true</c> when detached.</returns>
        public delegate bool ApplyDetach(int deviceNumber, string kindId);

        private const string StateKeyPrefix = "iec.";

        // Saved for a number the machine starts with a device on, after the user took it off.
        private const string NoDevice = "none";

        private readonly ApplyAttach _apply;
        private readonly ApplyDetach _detach;
        private readonly Action? _onChanged;

        // Address → kind id. Only entries that differ from a bare empty bus are
        // meaningful; the machine seeds its defaults so this always reflects reality.
        private readonly SortedDictionary<int, string> _map = new SortedDictionary<int, string>();

        // The numbers that hold a device when the machine is made.
        private readonly List<int> _seeded = new List<int>();

        /// <summary>
        /// Initializes a new <see cref="IecBusManager"/>.
        /// </summary>
        /// <param name="apply">Machine callback that wires an attached device onto the bus.</param>
        /// <param name="detach">Machine callback that removes a device and restores the default.</param>
        /// <param name="onChanged">Raised after any successful attach/detach so the host/UI can refresh and re-persist. May be <c>null</c>.</param>
        public IecBusManager(ApplyAttach apply, ApplyDetach detach, Action? onChanged)
        {
            _apply = apply ?? throw new ArgumentNullException(nameof(apply));
            _detach = detach ?? throw new ArgumentNullException(nameof(detach));
            _onChanged = onChanged;
        }

        /// <summary>The catalogue of selectable kinds (from <see cref="IecDeviceFactory"/>).</summary>
        public IReadOnlyList<IecDeviceKindInfo> Catalogue => IecDeviceFactory.Catalogue;

        /// <summary>
        /// Record a default occupant at <paramref name="deviceNumber"/> without
        /// touching hardware. The machine calls this at construction for each drive
        /// it already created (four 1541s), so the map reflects the live bus.
        /// </summary>
        /// <param name="deviceNumber">The device number.</param>
        /// <param name="kindId">The kind already present.</param>
        public void SeedDefault(int deviceNumber, string kindId)
        {
            _map[deviceNumber] = kindId;
            if (!_seeded.Contains(deviceNumber))
            {
                _seeded.Add(deviceNumber);
            }
        }

        /// <summary>
        /// Attach a device kind at <paramref name="deviceNumber"/>, replacing any
        /// current occupant. Constructs the device via the factory then hands it to
        /// the machine's apply callback for wiring.
        /// </summary>
        /// <param name="deviceNumber">Target IEC device number.</param>
        /// <param name="kindId">One of the catalogue kind ids.</param>
        /// <param name="options">Per-kind options (ROM bytes, folder path).</param>
        /// <returns><c>true</c> when attached; <c>false</c> when the kind is unknown, the address is out of range, or the machine rejected it.</returns>
        /// <exception cref="FileNotFoundException">
        /// Thrown when the kind needs a ROM that is not installed (the genuine-ROM 1571); nothing
        /// on the bus is changed. The message names the folder and the file names.
        /// </exception>
        public bool Attach(int deviceNumber, string kindId, IecDeviceOptions options)
        {
            if (!IecDeviceFactory.TryGetKind(kindId, out IecDeviceKindInfo? info) || info == null)
            {
                return false;
            }
            if (!info.AllowsAddress(deviceNumber))
            {
                return false;
            }

            IECDevice device = IecDeviceFactory.Create(kindId, deviceNumber, options ?? IecDeviceOptions.None);
            if (!_apply(deviceNumber, info.KindId, device, info))
            {
                return false;
            }

            _map[deviceNumber] = info.KindId;
            _onChanged?.Invoke();
            return true;
        }

        /// <summary>
        /// Detach the device at <paramref name="deviceNumber"/>: the machine takes it off
        /// the bus and the number is empty afterwards.
        /// </summary>
        /// <param name="deviceNumber">The device number to detach.</param>
        /// <returns><c>true</c> when a device was present and detached.</returns>
        public bool Detach(int deviceNumber)
        {
            if (!_map.TryGetValue(deviceNumber, out string? kind))
            {
                return false;
            }
            if (!_detach(deviceNumber, kind))
            {
                return false;
            }
            _map.Remove(deviceNumber);
            _onChanged?.Invoke();
            return true;
        }

        /// <summary>Return the kind id currently at <paramref name="deviceNumber"/>, or <c>null</c> when empty.</summary>
        /// <param name="deviceNumber">The device number to query.</param>
        /// <returns>The kind id, or <c>null</c>.</returns>
        public string? KindAt(int deviceNumber)
        {
            return _map.TryGetValue(deviceNumber, out string? kind) ? kind : null;
        }

        /// <summary>The current bus occupants as (address, kindId) pairs, ascending by address.</summary>
        public IReadOnlyList<KeyValuePair<int, string>> Devices
        {
            get
            {
                List<KeyValuePair<int, string>> list = new List<KeyValuePair<int, string>>(_map.Count);
                SortedDictionary<int, string>.Enumerator e = _map.GetEnumerator();
                while (e.MoveNext())
                {
                    list.Add(e.Current);
                }
                return list;
            }
        }

        /// <summary>
        /// Serialize the device map into <paramref name="writer"/> as
        /// <c>iec.&lt;dev&gt; = &lt;kind&gt;</c> entries, for host persistence. A number the machine starts with a
        /// device on, and which is empty now, is saved as <c>none</c>, so that it stays empty.
        /// </summary>
        /// <param name="writer">The persisted-state sink.</param>
        public void WriteState(IMachineStateWriter writer)
        {
            SortedDictionary<int, string>.Enumerator e = _map.GetEnumerator();
            while (e.MoveNext())
            {
                writer.Write(StateKeyPrefix + e.Current.Key, e.Current.Value);
            }
            for (int i = 0; i < _seeded.Count; i++)
            {
                if (!_map.ContainsKey(_seeded[i]))
                {
                    writer.Write(StateKeyPrefix + _seeded[i], NoDevice);
                }
            }
        }

        /// <summary>
        /// Restore the device map from <paramref name="reader"/>, re-attaching each
        /// non-default entry through <see cref="Attach"/>. The default four 1541s
        /// need no attach (they already exist); only entries whose kind differs from
        /// the currently-seeded kind are applied. A number saved as <c>none</c> is emptied.
        /// </summary>
        /// <param name="reader">The persisted-state source.</param>
        /// <remarks>
        /// A saved device that cannot be built because its ROM is not installed (the genuine-ROM
        /// 1571) is left out: that address keeps the device it has. Every other saved device is
        /// still attached, and then the first such error is thrown on, so the host can tell the
        /// user which ROM is missing and where it belongs.
        /// </remarks>
        /// <param name="optionsFor">Callback that supplies per-kind options (ROM bytes, folder) for a re-attach, or <c>null</c> for none.</param>
        /// <exception cref="FileNotFoundException">
        /// Thrown after every saved device was tried, when one of them needs a ROM that is not
        /// installed. The message names the folder and the file names.
        /// </exception>
        public void ReadState(IMachineStateReader reader, Func<int, string, IecDeviceOptions>? optionsFor)
        {
            FileNotFoundException? missingRom = null;
            IEnumerator<string> keys = reader.Keys.GetEnumerator();
            while (keys.MoveNext())
            {
                string key = keys.Current;
                if (!key.StartsWith(StateKeyPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string devText = key.Substring(StateKeyPrefix.Length);
                if (!int.TryParse(devText, out int dev))
                {
                    continue;
                }
                if (!reader.TryRead(key, out string kind) || string.IsNullOrEmpty(kind))
                {
                    continue;
                }
                if (string.Equals(kind, NoDevice, StringComparison.OrdinalIgnoreCase))
                {
                    Detach(dev);
                    continue;
                }
                // Skip when the seeded default already matches — avoids a needless re-attach.
                if (string.Equals(KindAt(dev), kind, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                IecDeviceOptions opts = optionsFor != null ? optionsFor(dev, kind) : IecDeviceOptions.None;
                try
                {
                    Attach(dev, kind, opts);
                }
                catch (FileNotFoundException ex)
                {
                    // Not swallowed: kept, and thrown on below once the other devices are in.
                    if (missingRom == null)
                    {
                        missingRom = new FileNotFoundException(
                            "IEC device " + dev.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + " (" + kind + ") was not attached. " + ex.Message, ex);
                    }
                }
            }
            if (missingRom != null)
            {
                throw missingRom;
            }
        }
    }
}
