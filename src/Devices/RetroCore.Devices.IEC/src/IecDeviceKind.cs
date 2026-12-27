//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Abstractions.Iec;
using RetroCore.Buses.IEC;

namespace RetroCore.Devices.IEC
{
    /// <summary>Builds one IEC device of a kind at a device number.</summary>
    /// <param name="deviceNumber">The IEC device number, already checked against the kind's range.</param>
    /// <param name="options">The caller's options (ROM bytes, folder path); never <see langword="null"/>.</param>
    /// <returns>The new device, ready to add to an <see cref="IECBus"/>.</returns>
    public delegate IECDevice IecDeviceCreate(int deviceNumber, IecDeviceOptions options);

    /// <summary>
    /// One kind of IEC device, complete: what the user is shown about it
    /// (<see cref="Info"/>) and the function that builds it (<see cref="Create"/>).
    /// </summary>
    /// <remarks>
    /// <see cref="IecDeviceFactory"/> keeps one of these per kind. To add a kind, write one
    /// method there that returns its <see cref="IecDeviceKind"/> and put it in the factory's
    /// list; nothing else in the factory, the drive bay, the desktop window or the
    /// <c>machine.iec.*</c> commands needs to change, because they all read the list.
    /// </remarks>
    public sealed class IecDeviceKind
    {
        // ── Constructors ──

        /// <summary>Describes one kind of device.</summary>
        /// <param name="info">Id, display name, category, address range and disk file types.</param>
        /// <param name="create">Builds a device of this kind.</param>
        /// <param name="needsBurstWiring">
        /// True when the device needs the C128's fast-serial (burst) lines wired across to work
        /// as intended (the real-ROM 1571).
        /// </param>
        public IecDeviceKind(IecDeviceKindInfo info, IecDeviceCreate create, bool needsBurstWiring = false)
        {
            Info = info ?? throw new ArgumentNullException(nameof(info));
            Create = create ?? throw new ArgumentNullException(nameof(create));
            NeedsBurstWiring = needsBurstWiring;
        }

        // ── Properties ──

        /// <summary>Id, display name, category, address range and disk file types.</summary>
        public IecDeviceKindInfo Info { get; }

        /// <summary>Builds a device of this kind.</summary>
        public IecDeviceCreate Create { get; }

        /// <summary>True when the device needs the C128's fast-serial (burst) lines wired across.</summary>
        public bool NeedsBurstWiring { get; }
    }
}
