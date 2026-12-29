//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// One member of a serial bus as it is now, in words: what it is, the disk in it, what it is doing,
    /// the lines it holds and what went wrong last. A copy, so a window can show it without the
    /// machine's lock.
    /// </summary>
    public sealed class IecDeviceCard
    {
        /// <summary>The member number of the computer.</summary>
        public const int Computer = -1;

        private IecDeviceCard(int member, string title)
        {
            Member = member;
            Title = title;
        }

        /// <summary>Gets the device number; <see cref="Computer"/> for the computer.</summary>
        public int Member { get; }

        /// <summary>Gets what it is, e.g. <c>Drive 8: Commodore 1571 disk drive</c>.</summary>
        public string Title { get; }

        /// <summary>Gets whether it is a printer.</summary>
        public bool IsPrinter { get; private set; }

        /// <summary>Gets the disk in it; for the computer, how LOAD and SAVE go.</summary>
        public string Detail { get; private set; } = string.Empty;

        /// <summary>Gets what it is doing, as far as the trace shows it.</summary>
        public string State { get; private set; } = string.Empty;

        /// <summary>Gets what its mechanism does (track, motor, light); empty for a device without one to show.</summary>
        public string Mechanism { get; private set; } = string.Empty;

        /// <summary>Gets the lines it pulls low now, with commas; empty for none.</summary>
        public string Holds { get; private set; } = string.Empty;

        /// <summary>Gets what went wrong in its last transfer; empty when that one went well.</summary>
        public string Error { get; private set; } = string.Empty;

        /// <summary>
        /// Reads every member of the machine's serial bus, the computer first. Call from the machine
        /// thread or under the emulation engine's lock.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="trace">The trace of its serial bus.</param>
        /// <param name="into">Emptied, then given the members.</param>
        public static void Read(MachineBase machine, IBusTraceSource trace, List<IecDeviceCard> into)
        {
            into.Clear();
            List<BusLineState> lines = new List<BusLineState>();
            (trace as IBusLineSource)?.ReadLines(lines);

            IecDeviceCard computer = new IecDeviceCard(Computer, "The computer") { Detail = ShortcutOf(machine as IIecTransportMachine) };
            computer.Holds = HeldBy(lines, Computer);
            into.Add(computer);

            if (!(machine is IIecBusMachine bus))
            {
                return;
            }
            IReadOnlyList<IecDeviceSlotInfo> devices = bus.IecDevices;
            for (int i = 0; i < devices.Count; i++)
            {
                IecDeviceSlotInfo device = devices[i];
                IecDeviceMedia media = IecDeviceMedia.Of(bus, machine as IStorageMountable, device);
                bool printer = media.Kind != null && media.Kind.Category == IecDeviceCategory.Printer;
                IecDeviceCard card = new IecDeviceCard(device.DeviceNumber, (printer ? "Printer " : "Drive ") + device.DeviceNumber + ": " + device.DisplayName)
                {
                    IsPrinter = printer,
                    Detail = media.Text,
                    Holds = HeldBy(lines, device.DeviceNumber),
                    Mechanism = DriveState(machine, device.DeviceNumber)?.ToString() ?? string.Empty,
                };
                card.ReadTransfers(trace);
                into.Add(card);
            }
        }

        /// <summary>
        /// Reads what a drive's mechanism does. Call from the machine thread or under the engine's lock.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="device">The device number.</param>
        /// <returns>The state; null for a device without a mechanism to show.</returns>
        public static IecDriveState? DriveState(MachineBase machine, int device) => DrivesOf(machine)?.ReadDriveState(device);

        /// <summary>
        /// Finds the front panel of a drive. Use it from the machine thread or under the engine's lock.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="device">The device number.</param>
        /// <returns>The panel; null for a device without buttons.</returns>
        public static IIecFrontPanel? FrontPanel(MachineBase machine, int device) => DrivesOf(machine)?.FrontPanelOf(device);

        /// <summary>The words of the card on one line; two cards with the same words look the same.</summary>
        /// <returns>The words.</returns>
        public override string ToString()
        {
            return Title + ". " + Detail + (State.Length > 0 ? ". " + State : string.Empty) + (Mechanism.Length > 0 ? ". " + Mechanism : string.Empty)
                + (Holds.Length > 0 ? ". Pulls " + Holds : string.Empty) + (Error.Length > 0 ? ". ERROR, " + Error : string.Empty);
        }

        // What the device does and what went wrong come from its last transfer in the trace.
        private void ReadTransfers(IBusTraceSource trace)
        {
            if (!trace.IsTracing)
            {
                State = "not followed: recording is off";
                return;
            }
            State = "idle";
            if (!(trace is IBusTransferSource source))
            {
                return;
            }
            IReadOnlyList<BusTransfer> transfers = source.Transfers;
            for (int i = transfers.Count - 1; i >= 0; i--)
            {
                BusTransfer transfer = transfers[i];
                if (transfer.Member != Member)
                {
                    continue;
                }
                if (!transfer.IsFinished)
                {
                    // How the one before ended says nothing about this one.
                    State = "busy: " + transfer.What;
                    return;
                }
                Error = transfer.IsFailed ? transfer.Result : string.Empty;
                return;
            }
        }

        // The machine's serial bus, or null when it has none. No machine has two.
        private static IIecDriveStates? DrivesOf(MachineBase machine)
        {
            IReadOnlyList<DebugBusEntry> buses = machine.DebugBuses.Buses;
            for (int i = 0; i < buses.Count; i++)
            {
                if (buses[i].Kind == BusKind.Iec && buses[i].Bus is IIecDriveStates drives)
                {
                    return drives;
                }
            }
            return null;
        }

        private static string ShortcutOf(IIecTransportMachine? transport)
        {
            if (transport == null || !transport.SupportsFastKernalTrap)
            {
                return "LOAD and SAVE go over the bus";
            }
            return transport.IecTransportMode == IecTransportMode.FastKernalTrap
                ? "LOAD and SAVE with a built-in drive skip the bus"
                : "LOAD and SAVE go over the bus";
        }

        private static string HeldBy(List<BusLineState> lines, int member)
        {
            StringBuilder names = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                if (System.Array.IndexOf(lines[i].Holders, member) >= 0)
                {
                    names.Append(names.Length > 0 ? ", " : string.Empty).Append(lines[i].Name);
                }
            }
            return names.ToString();
        }
    }
}
