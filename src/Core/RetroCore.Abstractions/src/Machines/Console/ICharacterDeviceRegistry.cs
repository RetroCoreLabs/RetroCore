//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// The minimal view of a machine's character-device manager that host-side networking
    /// services (e.g. a telnet/SSH port-selector multiplexer) need: enumerate the devices,
    /// ask whether one is already in use, and attach / detach transports by device name.
    /// </summary>
    /// <remarks>
    /// <para>Implemented by <c>CharacterDeviceManager</c> (in <c>Machines.Base</c>). It lives in
    /// <c>Abstractions</c> so a transport-layer component can drive the manager WITHOUT a
    /// dependency on <c>Machines.Base</c> — and so it can be faked in unit tests.</para>
    /// <para>"Busy" is defined as "has at least one transport attached" — that is how a multiplexer
    /// avoids handing a second client a port that is already bridged elsewhere.</para>
    /// </remarks>
    public interface ICharacterDeviceRegistry
    {
        /// <summary>All character devices the machine currently exposes (the live, runtime-truth list).</summary>
        IReadOnlyList<IMachineConsole> Devices { get; }

        /// <summary>
        /// True when the named device already has at least one transport attached — i.e. it is in
        /// use and should not be offered to another client.
        /// </summary>
        /// <param name="deviceName">Device name (case-insensitive), e.g. <c>"serial0"</c>.</param>
        /// <returns><c>true</c> when a transport is attached to that device; <c>false</c> when it is free or unknown.</returns>
        bool IsBusy(string deviceName);

        /// <summary>
        /// Attach a transport to the named device. The manager owns the device↔transport state.
        /// </summary>
        /// <param name="deviceName">Target device name (case-insensitive).</param>
        /// <param name="transport">Transport to bridge to the device.</param>
        /// <param name="spec">Original spec / origin tag, kept for diagnostics.</param>
        /// <returns><c>true</c> on success; <c>false</c> when no device has that name.</returns>
        bool Attach(string deviceName, IConsoleTransport transport, string spec);

        /// <summary>
        /// Detach every transport on the named device, or on all devices when <paramref name="deviceName"/> is null.
        /// </summary>
        /// <param name="deviceName">Device name, or null for all.</param>
        /// <returns>The number of transports detached.</returns>
        int Detach(string? deviceName);

        /// <summary>
        /// True when the named device is set to be offered by the machine's shared serial server
        /// (the per-port connection choice <c>shared</c>). Only these ports are listed to a client
        /// of that server.
        /// </summary>
        /// <param name="deviceName">Device name (case-insensitive).</param>
        /// <returns><c>true</c> when the device's connection setting is the shared server.</returns>
        /// <remarks>Safe to call from any thread.</remarks>
        bool IsShared(string deviceName);

        /// <summary>
        /// Asks for a transport to be attached to the named device, from any thread. The attach is
        /// made on the machine's own thread, the next time the host hands the machine its queued
        /// console input, so the machine and its chips only ever see one thread.
        /// </summary>
        /// <param name="deviceName">Target device name (case-insensitive).</param>
        /// <param name="transport">Transport to bridge to the device.</param>
        /// <param name="spec">Origin label, kept for diagnostics.</param>
        void PostAttach(string deviceName, IConsoleTransport transport, string spec);

        /// <summary>
        /// Asks for one transport to be detached, from any thread. Done on the machine's own thread
        /// in the order asked, so a detach asked before an attach is done before it.
        /// </summary>
        /// <param name="transport">The transport to detach.</param>
        void PostDetach(IConsoleTransport transport);
    }
}
