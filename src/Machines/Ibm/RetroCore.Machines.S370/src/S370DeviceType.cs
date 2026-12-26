//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// One kind of device the machine's device list can name, such as <c>3215</c> or
    /// <c>3270</c>: its name, the values an entry of that kind needs, and how to build it.
    /// </summary>
    /// <remarks>
    /// <para>The machine looks a list entry's type up by name in its
    /// <see cref="S370DeviceRegistry"/> and hands the entry to <see cref="Create"/>. The channel
    /// code never sees the type; it only sees the <see cref="IS370Device"/> that comes back
    /// (s370-channels-devices-plan.md, "Configuration, not fixed values").</para>
    /// <para>The first parameter of every type is the device address; the others are the
    /// type's own (a 3270's TCP port, for example).</para>
    /// </remarks>
    public interface IS370DeviceType
    {
        /// <summary>Gets the name a device list entry uses, such as <c>3215</c>.</summary>
        string Name { get; }

        /// <summary>Gets what the device is, in plain words, for a dropdown and the help text.</summary>
        string Description { get; }

        /// <summary>
        /// Gets the values an entry needs, in the <see cref="RetroCore.Abstractions.Machines.MachineOptionParameter"/>
        /// declaration form (<c>name:Label:text</c> or <c>name:Label:int:MIN:MAX</c>, separated by
        /// <c>;</c>). The first is always the device address.
        /// </summary>
        string ParameterDeclaration { get; }

        /// <summary>
        /// Checks the values of an entry beyond what the declaration checks (a listen address
        /// that must be an IPv4 address, for example).
        /// </summary>
        /// <param name="entry">The entry; its parameters already passed the declaration's checks.</param>
        /// <param name="error">What is wrong, in plain words.</param>
        /// <returns>True when the entry can be built.</returns>
        bool Check(S370DeviceEntry entry, out string error);

        /// <summary>Build the device for an entry.</summary>
        /// <param name="entry">The checked entry.</param>
        /// <returns>The device and what the machine must hook up for it.</returns>
        S370InstalledDevice Create(S370DeviceEntry entry);
    }

    /// <summary>
    /// A device type whose entries may leave values out at the end (an optional second interface,
    /// so the types that do not need it, in this package and in others, are unchanged). The
    /// device list reader takes an entry with fewer values than the declaration when the type
    /// accepts that count; the type reads the missing ones as its own defaults.
    /// </summary>
    /// <remarks>
    /// Added 2026-12-02 for the 3270, whose entry grew a group value and whose short form
    /// <c>3270:0C0</c> means "on the shared serial server, model 2", while the older four-value
    /// form <c>3270:0C0:3270:2:127.0.0.1</c> stays valid as it was.
    /// </remarks>
    public interface IS370DeviceTypeValueCounts
    {
        /// <summary>True when an entry with this many values (the address counted) can be read.</summary>
        /// <param name="count">The number of values after the type name.</param>
        /// <returns>True when the count is accepted.</returns>
        bool AcceptsValueCount(int count);
    }

    /// <summary>
    /// Optional for a device type whose entry takes several device addresses one after another,
    /// such as a 2703 line set (one subchannel per line, GA27-2703-2 page 13). The device list
    /// checks that no other entry uses any of them and that they stay on the entry's channel.
    /// </summary>
    public interface IS370DeviceTypeAddressCount
    {
        /// <summary>How many device addresses an entry takes, from its address on.</summary>
        /// <param name="entry">The entry (already checked).</param>
        /// <returns>1 or more.</returns>
        int AddressCount(S370DeviceEntry entry);
    }

    /// <summary>
    /// A device type that keeps something across the entries of one device list (the tape types:
    /// the named tape controls that several units share). An optional interface, so the other
    /// types are unchanged.
    /// </summary>
    /// <remarks>
    /// The machine calls <see cref="S370DeviceRegistry.BeginDeviceList"/> before it builds the
    /// entries of a list, so a list built again starts from nothing and does not put its units
    /// on the controls of the list it replaces (added 2026-12-02).
    /// </remarks>
    public interface IS370DeviceListBuild
    {
        /// <summary>Forget what was kept for the previous device list; a new one is about to be built.</summary>
        void BeginDeviceList();
    }

    /// <summary>
    /// Something a device runs on the host side, outside the machine thread, that must start
    /// when the machine starts running and stop when the machine is thrown away (a TN3270
    /// server, for example).
    /// </summary>
    public interface IS370HostService : IDisposable
    {
        /// <summary>Gets a short plain-words name for messages, such as <c>TN3270 server for 0C0</c>.</summary>
        string Name { get; }

        /// <summary>Start the service. A failure throws; the machine reports it and goes on without the service.</summary>
        void Start();
    }

    /// <summary>A problem a host service met on its own thread, in plain words.</summary>
    /// <param name="message">What went wrong.</param>
    public delegate void S370ProblemReported(string message);

    /// <summary>
    /// A host service that reports problems on its own thread (a card reader port that refused a
    /// deck, a channel-to-channel link that dropped). An optional second interface, so services
    /// without such problems are unchanged.
    /// </summary>
    /// <remarks>
    /// The machine is one thread: it does not add these to its problem list where they are
    /// raised, it posts them and moves them over on the machine thread (added 2026-12-02).
    /// </remarks>
    public interface IS370ProblemSource
    {
        /// <summary>Raised on the service's own thread; the message already names the service.</summary>
        event S370ProblemReported? ProblemReported;
    }

    /// <summary>
    /// A device built from a device list entry, with what the machine must hook up for it.
    /// </summary>
    public sealed class S370InstalledDevice
    {
        /// <summary>Make the result of building one entry.</summary>
        /// <param name="entry">The entry it was built from.</param>
        /// <param name="device">The channel device.</param>
        /// <param name="console">A host-side byte-stream console, or null.</param>
        /// <param name="schedulable">Something that needs scheduler ticks, or null.</param>
        /// <param name="service">A host-side service started with the machine, or null.</param>
        public S370InstalledDevice(S370DeviceEntry entry, IS370Device device, IMachineConsole? console, ISchedulableDevice? schedulable, IS370HostService? service)
            : this(entry, device, console, schedulable, service, null)
        {
        }

        /// <summary>Make the result of building one entry, with a block terminal for the shared serial server.</summary>
        /// <param name="entry">The entry it was built from.</param>
        /// <param name="device">The channel device.</param>
        /// <param name="console">A host-side byte-stream console, or null.</param>
        /// <param name="schedulable">Something that needs scheduler ticks, or null.</param>
        /// <param name="service">A host-side service started with the machine, or null.</param>
        /// <param name="blockTerminal">A terminal the machine offers through its shared serial server (a shared 3270), or null.</param>
        public S370InstalledDevice(S370DeviceEntry entry, IS370Device device, IMachineConsole? console, ISchedulableDevice? schedulable,
            IS370HostService? service, IBlockTerminalEndpoint? blockTerminal)
            : this(entry, device, console, schedulable, service, blockTerminal, null)
        {
        }

        /// <summary>
        /// Make the result of building one entry, with something the machine must close when the
        /// device goes away (a disk's open image file).
        /// </summary>
        /// <param name="entry">The entry it was built from.</param>
        /// <param name="device">The channel device.</param>
        /// <param name="console">A host-side byte-stream console, or null.</param>
        /// <param name="schedulable">Something that needs scheduler ticks, or null.</param>
        /// <param name="service">A host-side service started with the machine, or null.</param>
        /// <param name="blockTerminal">A terminal the machine offers through its shared serial server, or null.</param>
        /// <param name="owned">Something closed when the device list changes or the machine is disposed, or null.</param>
        public S370InstalledDevice(S370DeviceEntry entry, IS370Device device, IMachineConsole? console, ISchedulableDevice? schedulable,
            IS370HostService? service, IBlockTerminalEndpoint? blockTerminal, IDisposable? owned)
        {
            ArgumentNullException.ThrowIfNull(entry);
            ArgumentNullException.ThrowIfNull(device);
            Entry = entry;
            Device = device;
            Console = console;
            Schedulable = schedulable;
            Service = service;
            BlockTerminal = blockTerminal;
            Owned = owned;
        }

        /// <summary>Gets the entry it was built from.</summary>
        public S370DeviceEntry Entry { get; }

        /// <summary>Gets the channel device.</summary>
        public IS370Device Device { get; }

        /// <summary>Gets the host-side console (printed text out, typed keys in), or null.</summary>
        public IMachineConsole? Console { get; }

        /// <summary>Gets the part that needs scheduler ticks on the machine thread, or null.</summary>
        public ISchedulableDevice? Schedulable { get; }

        /// <summary>Gets the host-side service started with the machine, or null.</summary>
        public IS370HostService? Service { get; }

        /// <summary>Gets the terminal the machine offers through its shared serial server, or null.</summary>
        public IBlockTerminalEndpoint? BlockTerminal { get; }

        /// <summary>
        /// Gets more terminals the machine offers through its shared serial server: the screens of a
        /// device that has several, such as the 3278s behind the SNA 3274s on a 3705's lines.
        /// Empty for every other device.
        /// </summary>
        public IBlockTerminalEndpoint[] MoreBlockTerminals { get; init; } = Array.Empty<IBlockTerminalEndpoint>();

        /// <summary>
        /// Gets the devices at the addresses after the entry's own, in order: the second line of a
        /// 2703 line set at the entry's address plus one, and so on. Empty for every other device.
        /// </summary>
        public IS370Device[] MoreDevices { get; init; } = Array.Empty<IS370Device>();

        /// <summary>
        /// Gets what the machine closes when the device goes away (a disk's image file), or null.
        /// The machine changes it when an operator command mounts or unmounts a tape or a disk.
        /// </summary>
        public IDisposable? Owned { get; internal set; }
    }
}
