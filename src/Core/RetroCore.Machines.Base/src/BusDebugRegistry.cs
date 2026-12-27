//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// The kind of a debuggable bus, so a consumer can cast <see cref="DebugBusEntry.Bus"/> back to
    /// the concrete bus type and attach that bus's own debug surface.
    /// </summary>
    public enum BusKind
    {
        /// <summary>The CPU memory bus — cast to <c>ISystemBus</c> (MemoryAccessed / IMemoryStreamer).</summary>
        Memory,

        /// <summary>A Commodore IEC serial bus — cast to <c>IECBus</c> (OnBusActivity / IecBusSniffer).</summary>
        Iec,

        /// <summary>A SCSI bus — cast to <c>SCSIBus</c> (OnBusActivity / ScsiBusSniffer).</summary>
        Scsi,

        /// <summary>An ATA / IDE channel — cast to <c>AtaBus</c> (OnBusActivity / AtaBusSniffer).</summary>
        Ata,

        /// <summary>An Econet network bus — cast to <c>EconetBus</c> (OnFrameRouted / EconetBusSniffer).</summary>
        Econet,

        /// <summary>
        /// A PC ISA bus. Unlike the kinds above, the entry holds the bus's own trace object, which
        /// is both an <c>IBusActivitySource</c> (for the bus activity window) and an
        /// <c>IBusTraceSource</c> (for the bus.* commands and the MCP), so every user shares its
        /// one on/off switch and filter.
        /// </summary>
        Isa
    }

    /// <summary>
    /// One discoverable, debuggable bus on a machine: a friendly name, its kind, and the bus object
    /// itself. Declared a <c>readonly struct</c> so enumerating the registry allocates nothing.
    /// </summary>
    /// <remarks>
    /// The bus is held as <see cref="object"/> on purpose: it keeps <c>Machines.Base</c> free of any
    /// dependency on the IEC / SCSI bus packages. A consumer (the Avalonia bus-debug UI, a test, a
    /// tool) switches on <see cref="Kind"/> and casts <see cref="Bus"/> to the concrete bus type to
    /// reach that bus's own debug events and sniffer.
    /// </remarks>
    public readonly struct DebugBusEntry
    {
        /// <summary>Human-friendly bus name, unique within a machine (e.g. "Memory", "IEC", "SCSI #0").</summary>
        public string Name { get; }

        /// <summary>The bus kind — tells the consumer which concrete type <see cref="Bus"/> is.</summary>
        public BusKind Kind { get; }

        /// <summary>The bus instance. Cast it to the type implied by <see cref="Kind"/>.</summary>
        public object Bus { get; }

        /// <summary>
        /// The bus's one trace, for the bus.* commands, the MCP tools and the bus activity window;
        /// null for a bus that has no recorder yet. Found when the bus is registered: the bus
        /// itself when it is an <see cref="IBusTraceSource"/> (the ISA bus registers its trace
        /// object), or what the bus hands out when it is an <see cref="IBusTraceProvider"/> (the
        /// memory, IEC, SCSI, ATA and Econet buses).
        /// </summary>
        public IBusTraceSource? Trace { get; }

        /// <summary>Construct a registry entry.</summary>
        /// <param name="name">Friendly, machine-unique bus name.</param>
        /// <param name="kind">The bus kind.</param>
        /// <param name="bus">The concrete bus instance.</param>
        public DebugBusEntry(string name, BusKind kind, object bus)
            : this(name, kind, bus, bus as IBusTraceSource)
        {
        }

        /// <summary>Construct a registry entry with the bus's trace.</summary>
        /// <param name="name">Friendly, machine-unique bus name.</param>
        /// <param name="kind">The bus kind.</param>
        /// <param name="bus">The concrete bus instance.</param>
        /// <param name="trace">The bus's one trace, or null when it has none.</param>
        public DebugBusEntry(string name, BusKind kind, object bus, IBusTraceSource? trace)
            : this(name, kind, bus, trace, string.Empty)
        {
        }

        /// <summary>Construct a registry entry with the bus's trace and the bus it hangs off.</summary>
        /// <param name="name">Friendly, machine-unique bus name.</param>
        /// <param name="kind">The bus kind.</param>
        /// <param name="bus">The concrete bus instance.</param>
        /// <param name="trace">The bus's one trace, or null when it has none.</param>
        /// <param name="parentId">The id of the bus this one hangs off; empty for a top bus.</param>
        public DebugBusEntry(string name, BusKind kind, object bus, IBusTraceSource? trace, string parentId)
        {
            Name = name;
            Kind = kind;
            Bus = bus;
            Trace = trace;
            ParentId = parentId ?? string.Empty;
        }

        /// <summary>
        /// The id of the bus this one hangs off (section 3.1 of the bus tracing design), for the
        /// tree <c>bus.list</c> and the bus activity window show; empty for the top bus. A bus
        /// whose parent is not registered is shown at the top.
        /// </summary>
        public string ParentId { get; }

        /// <summary>
        /// The short id the bus.* commands and the MCP name this bus by (decision O5 of the bus
        /// tracing design): <see cref="BusDebugRegistry.IdOf"/> of <see cref="Name"/>.
        /// </summary>
        public string Id => BusDebugRegistry.IdOf(Name);
    }

    /// <summary>
    /// The machine-level registry of debuggable buses. Every <see cref="MachineBase"/> owns one and
    /// auto-registers its memory bus; a machine registers its IEC bus and each SCSI controller's bus
    /// as it builds them. The Avalonia bus-debug UI, unit tests and other tools read
    /// <see cref="Buses"/> to discover what can be traced on a machine — one uniform entry point,
    /// regardless of the machine type.
    /// </summary>
    /// <remarks>
    /// Discovery is the only job here: the registry holds references, not traffic. The actual debug
    /// hooks live on each bus (the low-level activity event + the high-level passive sniffer) and are
    /// attached by the consumer only when a debug window is open — so an unused registry costs nothing
    /// beyond the small list it was populated with at construction.
    /// </remarks>
    public sealed class BusDebugRegistry
    {
        private readonly List<DebugBusEntry> _buses = new List<DebugBusEntry>();

        /// <summary>The registered buses, in registration order (memory bus first).</summary>
        public IReadOnlyList<DebugBusEntry> Buses => _buses;

        /// <summary>
        /// Gets or sets what stamps the records of a trace this registry builds (see
        /// <see cref="IBusTraceProvider"/>), normally machine time in cycles of the declared clock; set by
        /// <see cref="MachineBase"/>. A trace takes the clock that was set when its bus was
        /// registered.
        /// </summary>
        public BusTraceClock? Clock { get; set; }

        /// <summary>
        /// Gets the machine's one order counter. Every trace registered here takes its record
        /// numbers from it, so the traces of all buses merge into one list by number
        /// (<c>bus.dump all</c>) and a marker from <c>bus.mark</c> lines up with them (section 3.7
        /// of the bus tracing design).
        /// </summary>
        public BusTraceOrder Order { get; } = new BusTraceOrder();

        /// <summary>Gets the bus events that stop the machine.</summary>
        public BusEventStops Stops { get; } = new BusEventStops();

        /// <summary>
        /// The short id of a bus name: lower case, without spaces or <c>#</c>, so "ISA" is
        /// <c>isa</c> and "SCSI #1" is <c>scsi1</c>. Two names that differ only in case, spaces or
        /// <c>#</c> give the same id; the bus.* commands then take the first one registered.
        /// </summary>
        /// <param name="name">
        /// A registered bus name.
        /// </param>
        /// <returns>
        /// The id.
        /// </returns>
        public static string IdOf(string name)
        {
            if (name == null)
            {
                return string.Empty;
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c != ' ' && c != '#')
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Register a debuggable bus. Call this where the bus is created — the base does the memory
        /// bus, a machine does its IEC bus and each SCSI controller's bus. A null bus is ignored; a
        /// duplicate name is suffixed with an index so names stay unique for the UI.
        /// </summary>
        /// <param name="name">Friendly bus name (e.g. "IEC", "SCSI").</param>
        /// <param name="kind">The bus kind.</param>
        /// <param name="bus">The concrete bus instance; ignored when null.</param>
        /// <remarks>
        /// The bus hangs off the first bus registered (the memory bus, which the CPU reaches every
        /// other bus through); use the overload with a parent for a bus behind another one, such
        /// as an IDE channel on the ISA bus.
        /// </remarks>
        public void Register(string name, BusKind kind, object? bus)
        {
            Register(name, kind, bus, null);
        }

        /// <summary>
        /// Register a debuggable bus that hangs off another bus, which builds the tree of buses
        /// (section 3.1 of the bus tracing design): for example the ISA bus off the memory bus and
        /// an IDE channel off the ISA bus.
        /// </summary>
        /// <param name="name">Friendly bus name (e.g. "IDE").</param>
        /// <param name="kind">The bus kind.</param>
        /// <param name="bus">The concrete bus instance; ignored when null.</param>
        /// <param name="parent">
        /// The name or id of the bus this one hangs off; it may be registered later. Null hangs
        /// it off the first bus registered, or makes it the top bus when it is the first.
        /// </param>
        public void Register(string name, BusKind kind, object? bus, string? parent)
        {
            if (bus == null)
            {
                return;
            }

            string unique = name;
            int suffix = 1;
            while (NameExists(unique))
            {
                unique = name + " #" + suffix.ToString();
                suffix++;
            }

            // The bus's one trace: the bus itself (ISA registers its trace object), or the trace
            // the bus builds and keeps (memory, IEC, SCSI, ATA). Building it costs nothing while
            // it is off.
            IBusTraceSource? trace = bus as IBusTraceSource;
            if (trace == null && bus is IBusTraceProvider provider)
            {
                trace = provider.GetBusTrace(unique, Clock);
            }

            // Every trace numbers its records from the machine's one counter, whichever way it was
            // built (the shared base, the memory trace, the ISA trace). The recorder makes its
            // store only on the first record, so this costs a bus that never records nothing.
            if (trace != null)
            {
                trace.Recorder.Order = Order;
                BusTraceRecorder? lines = trace.LineRecorder;
                if (lines != null)
                {
                    lines.Order = Order;
                }
            }

            string parentId = parent != null
                ? IdOf(parent)
                : (_buses.Count > 0 ? _buses[0].Id : string.Empty);
            _buses.Add(new DebugBusEntry(unique, kind, bus, trace, parentId));
        }

        /// <summary>
        /// Lists the buses as a tree: each top bus followed by the buses that hang off it, depth
        /// first, in registration order among brothers.
        /// </summary>
        /// <param name="ordered">
        /// Filled with the entries in tree order; cleared first.
        /// </param>
        /// <param name="depths">
        /// Filled with each entry's depth, 0 for a top bus; cleared first.
        /// </param>
        public void GetTree(List<DebugBusEntry> ordered, List<int> depths)
        {
            ordered.Clear();
            depths.Clear();
            bool[] placed = new bool[_buses.Count];
            for (int i = 0; i < _buses.Count; i++)
            {
                // A top bus: no parent, or a parent that is not registered (or is itself).
                int parent = IndexOfId(_buses[i].ParentId);
                if (parent < 0 || parent == i)
                {
                    AddSubtree(i, 0, placed, ordered, depths);
                }
            }
            // A loop of parents has no top: show what is left at the top so nothing is hidden.
            for (int i = 0; i < _buses.Count; i++)
            {
                if (!placed[i])
                {
                    AddSubtree(i, 0, placed, ordered, depths);
                }
            }
        }

        /// <summary>
        /// Removes a previously-registered bus by reference. Used for buses whose lifetime is shorter
        /// than the machine's (e.g. a host-attached Econet UDP link that comes and goes with config).
        /// </summary>
        /// <param name="bus">The bus instance to remove; a no-op when not registered or null.</param>
        /// <returns><c>true</c> when a bus was removed.</returns>
        public bool Remove(object? bus)
        {
            if (bus == null)
            {
                return false;
            }
            for (int i = 0; i < _buses.Count; i++)
            {
                if (ReferenceEquals(_buses[i].Bus, bus))
                {
                    _buses.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Puts another bus object in the place of a registered one: same name, same kind, same place
        /// in the tree, so the buses that hang off it stay where they are. Used when a machine
        /// rebuilds its memory bus (see <c>MachineBase.ReplaceBusAndCpu</c>).
        /// </summary>
        /// <remarks>
        /// The new bus gets its own trace, built the way <see cref="Register(string, BusKind, object?, string?)"/>
        /// builds one; what the old bus had recorded stays with the old bus.
        /// </remarks>
        /// <param name="oldBus">The registered bus instance to take out.</param>
        /// <param name="newBus">The bus instance that takes its place.</param>
        /// <returns><c>true</c> when <paramref name="oldBus"/> was registered and has been replaced.</returns>
        public bool Replace(object? oldBus, object? newBus)
        {
            if (oldBus == null || newBus == null)
            {
                return false;
            }
            for (int i = 0; i < _buses.Count; i++)
            {
                if (!ReferenceEquals(_buses[i].Bus, oldBus))
                {
                    continue;
                }

                DebugBusEntry old = _buses[i];
                IBusTraceSource? trace = newBus as IBusTraceSource;
                if (trace == null && newBus is IBusTraceProvider provider)
                {
                    trace = provider.GetBusTrace(old.Name, Clock);
                }
                if (trace != null)
                {
                    trace.Recorder.Order = Order;
                    BusTraceRecorder? lines = trace.LineRecorder;
                    if (lines != null)
                    {
                        lines.Order = Order;
                    }
                }
                _buses[i] = new DebugBusEntry(old.Name, old.Kind, newBus, trace, old.ParentId);
                return true;
            }
            return false;
        }

        // Adds a bus and, below it, every bus that hangs off it.
        private void AddSubtree(int index, int depth, bool[] placed, List<DebugBusEntry> ordered, List<int> depths)
        {
            if (placed[index])
            {
                return;
            }
            placed[index] = true;
            ordered.Add(_buses[index]);
            depths.Add(depth);
            string id = _buses[index].Id;
            for (int i = 0; i < _buses.Count; i++)
            {
                if (!placed[i] && _buses[i].ParentId == id && IndexOfId(id) == index)
                {
                    AddSubtree(i, depth + 1, placed, ordered, depths);
                }
            }
        }

        // The index of the first bus with this id, or -1.
        private int IndexOfId(string id)
        {
            if (id.Length == 0)
            {
                return -1;
            }
            for (int i = 0; i < _buses.Count; i++)
            {
                if (_buses[i].Id == id)
                {
                    return i;
                }
            }
            return -1;
        }

        // True when a bus with this exact name is already registered.
        private bool NameExists(string name)
        {
            for (int i = 0; i < _buses.Count; i++)
            {
                if (_buses[i].Name == name)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
