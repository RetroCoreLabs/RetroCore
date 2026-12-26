//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Buses.ATA;
using RetroCore.Buses.Econet;
using RetroCore.Buses.IEC;
using RetroCore.Buses.SCSI;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Turns the buses a machine registers in <see cref="MachineBase.DebugBuses"/> into
    /// <see cref="IBusActivitySource"/>s a viewer can pick from. The registry holds each bus as a
    /// plain object so Machines.Base stays free of the bus packages; this is the one place that
    /// knows which concrete bus type goes with which <see cref="BusKind"/>, for every host.
    /// </summary>
    public static class BusActivitySources
    {
        /// <summary>
        /// A source for every registered bus this host knows how to watch, in registry order.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <returns>The sources; empty when the machine registers nothing watchable.</returns>
        public static List<IBusActivitySource> ForMachine(MachineBase machine)
        {
            List<IBusActivitySource> result = new List<IBusActivitySource>();
            if (machine == null) return result;

            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            ulong memoryExtent = (ulong)machine.Cpu.AddressMask + 1;
            for (int i = 0; i < buses.Count; i++)
            {
                IBusActivitySource? source = TryCreate(buses[i], memoryExtent);
                if (source != null) result.Add(source);
            }

            return result;
        }

        /// <summary>
        /// A source for one registry entry, or null when the entry's kind or bus type is not one
        /// this host can watch.
        /// </summary>
        /// <param name="entry">The registry entry.</param>
        /// <param name="memoryExtent">Addresses on the memory bus: the CPU's address mask plus one.</param>
        /// <returns>The source, or null.</returns>
        public static IBusActivitySource? TryCreate(DebugBusEntry entry, ulong memoryExtent)
        {
            // A bus whose one trace is also a window source (IEC, SCSI, ATA, ISA, Econet) is handed out
            // as it is, never a new copy, so the window and the bus.* commands share one on/off
            // switch and one filter.
            if (entry.Kind != BusKind.Memory && entry.Trace is IBusActivitySource shared)
            {
                return shared;
            }

            switch (entry.Kind)
            {
                case BusKind.Memory:
                    return entry.Bus is ISystemBus memory ? new MemoryBusActivitySource(entry.Name, memory, memoryExtent) : null;
                case BusKind.Iec:
                    return entry.Bus is IECBus iec ? new IecBusActivitySource(entry.Name, iec) : null;
                case BusKind.Scsi:
                    return entry.Bus is SCSIBus scsi ? new ScsiBusActivitySource(entry.Name, scsi) : null;
                case BusKind.Ata:
                    return entry.Bus is AtaBus ata ? new AtaBusActivitySource(entry.Name, ata) : null;
                case BusKind.Econet:
                    return entry.Bus is EconetBus econet ? new EconetBusActivitySource(entry.Name, econet) : null;
                case BusKind.Isa:
                    // The machine registered the bus's own source: handed out as it is, never a
                    // new one, so the window and the bus.* commands share one on/off switch.
                    return entry.Bus as IBusActivitySource;
                default:
                    return null;
            }
        }
    }
}
