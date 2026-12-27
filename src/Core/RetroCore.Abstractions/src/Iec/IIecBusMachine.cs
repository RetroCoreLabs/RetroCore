//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Iec
{
    /// <summary>
    /// Describes one occupied IEC bus address: the device number, the kind id, and
    /// a display name. Returned by <see cref="IIecBusMachine.IecDevices"/> so hosts
    /// and the CLI can list the bus without touching the concrete device classes.
    /// </summary>
    public sealed class IecDeviceSlotInfo
    {
        /// <summary>
        /// Initializes a new <see cref="IecDeviceSlotInfo"/>.
        /// </summary>
        /// <param name="deviceNumber">The IEC device number (bus address).</param>
        /// <param name="kindId">The kind id occupying the address.</param>
        /// <param name="displayName">Human-readable device name.</param>
        public IecDeviceSlotInfo(int deviceNumber, string kindId, string displayName)
        {
            DeviceNumber = deviceNumber;
            KindId = kindId;
            DisplayName = displayName;
        }

        /// <summary>The IEC device number (bus address).</summary>
        public int DeviceNumber { get; }

        /// <summary>The kind id occupying the address.</summary>
        public string KindId { get; }

        /// <summary>Human-readable device name.</summary>
        public string DisplayName { get; }
    }

    /// <summary>
    /// Capability a Commodore machine implements so hosts and the CLI can populate
    /// its IEC serial bus — choose a device kind per address (Option B). Disk I/O
    /// still flows through the unified <c>IStorageMountable</c> path; this interface
    /// only decides <b>which</b> device sits at each address.
    /// </summary>
    public interface IIecBusMachine
    {
        /// <summary>The catalogue of device kinds this machine can place on its IEC bus.</summary>
        IReadOnlyList<IecDeviceKindInfo> AvailableIecKinds { get; }

        /// <summary>The current bus occupants.</summary>
        IReadOnlyList<IecDeviceSlotInfo> IecDevices { get; }

        /// <summary>
        /// Attach a device kind at an IEC address, replacing any current occupant.
        /// </summary>
        /// <param name="deviceNumber">Target IEC device number (disk drives 8-11, a CMD HD 8-30, printers 4-7).</param>
        /// <param name="kindId">One of <see cref="AvailableIecKinds"/>.</param>
        /// <returns><c>true</c> when attached.</returns>
        /// <exception cref="System.IO.FileNotFoundException">
        /// Thrown when the kind needs a ROM that is not installed (the genuine-ROM 1571 disk
        /// drive); the bus is left as it was. The message names the folder and the file names.
        /// </exception>
        bool AttachIecDevice(int deviceNumber, string kindId);

        /// <summary>
        /// Detach the device at an IEC address. The number is empty afterwards: the machine
        /// gets no answer there on the bus ("device not present") until a device is attached
        /// to it again.
        /// </summary>
        /// <param name="deviceNumber">The device number to detach.</param>
        /// <returns><c>true</c> when a device was detached.</returns>
        bool DetachIecDevice(int deviceNumber);
    }
}
