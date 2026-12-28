//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The old words beside <c>device add</c>: <c>device types</c> and <c>device remove</c>.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        /// <summary>
        /// Show available device types for 'device add'.
        /// Command: device types
        /// </summary>
        /// <param name="ctx">Context.</param>
        /// <remarks>As the old command, this needs no machine.</remarks>
        [Command("nd100.device-types", Description = "List the card types 'device add' takes for the ND-100.", Aliases = new[] { "device.types" })]
        public void DeviceTypes(ICommandContext ctx)
        {
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("Available Device Types for ND-100:");
            ctx.Output.WriteLine(new string('─', 70));
            ctx.Output.WriteLine($"{"Type",-10} {"Description",-55}");
            ctx.Output.WriteLine(new string('─', 70));
            ctx.Output.WriteLine($"{"TERM",-10} {"Terminal (--port=PORT for TCP, --baud=, --txfifo=, --rxfifo=)",-55}");
            ctx.Output.WriteLine($"{"FD",-10} {"Floppy PIO controller (360KB)",-55}");
            ctx.Output.WriteLine($"{"FX",-10} {"Floppy DMA controller (1.2MB)",-55}");
            ctx.Output.WriteLine($"{"ECC",-10} {"ECC disk controller (38/75MB, SINTRAN-H)",-55}");
            ctx.Output.WriteLine($"{"SMD",-10} {"SMD 10MHz disk controller (SINTRAN J/K/L/M)",-55}");
            ctx.Output.WriteLine($"{"SMD-15",-10} {"SMD 15MHz disk controller",-55}");
            ctx.Output.WriteLine($"{"HD",-10} {"Winchester ST506 controller (75MB Micropolis)",-55}");
            ctx.Output.WriteLine($"{"HAWK",-10} {"Hawk disk controller",-55}");
            ctx.Output.WriteLine($"{"SCSI",-10} {"SCSI disk controller",-55}");
            ctx.Output.WriteLine($"{"PT",-10} {"Paper tape reader",-55}");
            ctx.Output.WriteLine($"{"PTW",-10} {"Paper tape writer/punch",-55}");
            ctx.Output.WriteLine($"{"SYNCMODEM",-10} {"Sync modem 1050 card, 0-15 (--listen/--connect, --bitrate=)",-55}");
            ctx.Output.WriteLine($"{"ETH",-10} {"Ethernet II controller",-55}");
            ctx.Output.WriteLine($"{"HDLC",-10} {"HDLC controller (--listen=PORT or --connect=host:port)",-55}");
            ctx.Output.WriteLine($"{"ND500",-10} {"ND-500 interface (PCB 3022)",-55}");
            ctx.Output.WriteLine($"{"ND5000",-10} {"Octobus/MPM interface (PCB 3096/3109)",-55}");
            ctx.Output.WriteLine(new string('─', 70));
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("Terminal: device add TERM <n> [--port=PORT] [--baud=BPS] [--txfifo=N] [--rxfifo=N]");
            ctx.Output.WriteLine("HDLC:    device add HDLC <n> --listen=PORT | --connect=host:port");
            ctx.Output.WriteLine("Other:   device add <type> <param>");
            ctx.Output.WriteLine("");
        }

        /// <summary>
        /// List all IO devices on the machine.
        /// Command: device list
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("nd100.device-list", Description = "List the cards of the ND-100: index, name, address, interrupt level, ident code, type.", Aliases = new[] { "device.list" }, RequiresMachineThread = true)]
        public void DeviceList(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            ND100Machine.MachineHardwareDevice[] devices = machine.GetHardwareDevices();

            if (devices.Length == 0)
            {
                ctx.Output.WriteLine("No hardware devices registered for this machine");
                return;
            }

            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("IO Devices:");
            ctx.Output.WriteLine(new string('─', 85));
            ctx.Output.WriteLine($"{"#",-4} {"Name",-30} {"Address",-10} {"IRQ",-5} {"Ident",-12} {"Type",-20}");
            ctx.Output.WriteLine(new string('─', 85));

            for (int i = 0; i < devices.Length; i++)
            {
                ND100Machine.MachineHardwareDevice dev = devices[i];

                string name = dev.Name;
                if (name.Length > 30) name = name.Substring(0, 27) + "...";

                string typeName = dev.TypeName;
                if (typeName.Length > 20) typeName = typeName.Substring(0, 17) + "...";

                ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{dev.Index,-4} {name,-30} {dev.Address,-10} {dev.IrqLevel,-5} {dev.IdentCode,-12} {typeName,-20}"));
            }

            ctx.Output.WriteLine(new string('─', 85));
            ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Total: {devices.Length} device(s)"));
            ctx.Output.WriteLine("");
        }

        /// <summary>
        /// Show TCP server status.
        /// Command: tcp status
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("nd100.tcp-status", Description = "Show the TCP servers of the ND-100: port, name, connections, most connections, lines.", Aliases = new[] { "tcp.status" }, RequiresMachineThread = true)]
        public void TcpStatus(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            TcpServerInfo[] servers = machine.ConnectionManager.GetTcpServers();

            ctx.Output.WriteLine("");
            if (servers.Length == 0)
            {
                ctx.Output.WriteLine("TCP Server: not running");
                ctx.Output.WriteLine("Use 'tcp start <port>' to start the server");
            }
            else
            {
                ctx.Output.WriteLine($"{"Port",-8} {"Name",-20} {"Connections",-14} {"Max",-6} {"Devices",-10}");
                ctx.Output.WriteLine(new string('─', 60));
                for (int i = 0; i < servers.Length; i++)
                {
                    TcpServerInfo s = servers[i];
                    ctx.Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{s.Port,-8} {s.Name,-20} {s.ActiveConnections,-14} {s.MaxConnections,-6} {s.AssignedDeviceCount,-10}"));
                }
            }

            ctx.Output.WriteLine("");
        }

        /// <summary>
        /// Remove a device from the machine by index.
        /// Command: device remove &lt;index&gt;
        /// </summary>
        /// <param name="index">The card's index in the list of 'device list'.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// As in the old program, a card cannot be taken out of a machine that is built: the
        /// command says so as an error and changes nothing.
        /// </remarks>
        [Command("nd100.device-remove", Description = "Take a card out of the ND-100. Not possible: cards can only be added. The command says so.", Aliases = new[] { "device.remove" })]
        public void DeviceRemove(
            [Arg(Name = "index", Description = "The card's index in the list of 'device list'.", Required = false)] string index,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(index))
            {
                ctx.Output.WriteError("Usage: device remove <index>");
                ctx.Output.WriteError("Use 'device list' to see device indices");
                return;
            }

            ctx.Output.WriteError("Device removal is not yet implemented");
            ctx.Output.WriteError("Devices can only be added, not removed at runtime");
        }
    }
}
