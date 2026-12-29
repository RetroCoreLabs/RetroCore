//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Buses.NDBus.Serial;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.ND100.Utilities.FileLoader;

namespace RetroCore.Machines.ND100
{
    /// <summary>
    /// The ND-100's own set-up commands: CPU type and memory, cards, terminal lines over TCP,
    /// disc and floppy files in drives, and boot from a drive.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Machine-scoped command module (the pattern of <c>S370CommandModule</c>): the hosts find it
    /// in the machine's assembly when they start, and it is active only while an ND-100 machine
    /// is attached.
    /// </para>
    /// <para>
    /// The commands for cards and drives have the structure of the other commands here:
    /// <c>device.add</c>, <c>device.attach</c>, <c>device.boot</c>. The old words map to them in
    /// docs/ND100-COMMAND-STRUCTURE.md. A command calls the same method of the machine that the
    /// old command called, and the texts it prints are the old ones apart from command names.
    /// </para>
    /// </remarks>
    [CommandModule(
        Name = "nd100",
        Category = CommandCategories.ThisMachine,
        Description = "Norsk Data ND-100 set-up: CPU type and memory, cards, TCP lines, drives and boot (active only when an ND-100 is attached).",
        RequireContextType = typeof(ND100Machine))]
    public sealed partial class ND100CommandModule
    {
        /// <summary>Sets one setting, or several and builds the CPU again with them.</summary>
        /// <param name="settings">A name and a value, or words of the form <c>--name=value</c>.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.config.set", Description = "Set the ND-100's settings. One: nd100.config.set sintran K (a setting the CPU is built with waits until it is built again). Several, and the CPU is built again at once: nd100.config.set --cpu=ND100CX --memory=4096. nd100.config.show lists them.", RequiresMachineThread = true)]
        public void ConfigSet(
            [Arg(Name = "settings", Description = "A name and a value, or --name=value words in any order.", Required = false, Rest = true)] string settings,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            List<string> words = SplitWords(settings);
            if (words.Count == 2 && !words[0].StartsWith("--", StringComparison.Ordinal))
            {
                SetOneSetting(machine, words[0], words[1], ctx);
                return;
            }

            if (words.Count == 0 || !words[0].StartsWith("--", StringComparison.Ordinal))
            {
                ctx.Output.WriteError("Usage: nd100.config.set <name> <value>, or nd100.config.set --name=value [--name=value ...]");
                return;
            }

            bool anySet = false;
            for (int i = 0; i < words.Count; i++)
            {
                string arg = words[i];
                if (!arg.StartsWith("--", StringComparison.Ordinal))
                {
                    ctx.Output.WriteLine("Warning: Ignoring unknown argument '" + arg + "'");
                    continue;
                }

                int eqPos = arg.IndexOf('=');
                if (eqPos < 0)
                {
                    ctx.Output.WriteLine("Warning: Missing value in '" + arg + "' (expected --key=value)");
                    continue;
                }

                string key = arg.Substring(2, eqPos - 2).ToLowerInvariant();
                string value = arg.Substring(eqPos + 1);
                string oldValue = machine.GetCpuConfigValue(key);

                if (!machine.SetCpuConfigValue(key, value))
                {
                    string[] validValues = machine.GetCpuConfigValidValues(key);
                    if (validValues.Length > 0)
                    {
                        ctx.Output.WriteError("Invalid value '" + value + "' for '" + key + "'. Valid values: " + string.Join(", ", validValues));
                    }
                    else
                    {
                        ctx.Output.WriteError("Unknown config key '" + key + "'");
                    }
                    return;
                }

                ctx.Output.WriteLine("  " + key + ": " + oldValue + " -> " + value);
                anySet = true;
            }

            if (anySet)
            {
                if (machine.ApplyCpuConfig())
                {
                    ctx.Output.WriteLine("CPU configuration applied successfully");
                }
                else
                {
                    ctx.Output.WriteError("Failed to apply CPU configuration");
                }
            }
        }

        /// <summary>Lists the machine's settings, shows one, or shows the whole machine.</summary>
        /// <param name="name">The setting's name; omit to list all.</param>
        /// <param name="all">Also show the TCP servers, the cards and the files in the drives.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.config.show", Description = "List the ND-100's settings with the values they take, or show one: nd100.config.show sintran. With --all also the TCP servers, the cards and the files in the drives.", RequiresMachineThread = true)]
        public void ConfigShow(
            [Arg(Name = "name", Description = "The setting's name. Omit to list all.", Required = false)] string name,
            [Opt(Name = "all", Description = "Also show the TCP servers, the cards and the files in the drives.")] bool all,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (all)
            {
                ShowWholeMachine(machine, ctx);
                return;
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                ShowCpuSettings(machine, ctx);
                return;
            }

            string current = machine.GetCpuConfigValue(name);
            if (!string.IsNullOrEmpty(current))
            {
                ctx.Output.WriteLine(name + " = " + current);
            }
            else
            {
                ctx.Output.WriteLine(name + ": not set");
            }
        }

        // The old command handed a name the machine did not know to a general store of settings
        // and said nothing. That store is not in this repository, so such a name is an error here.
        private static void SetOneSetting(ND100Machine machine, string name, string value, ICommandContext ctx)
        {
            if (!machine.SetCpuConfigValue(name, value))
            {
                ctx.Output.WriteError("The ND-100 has no setting '" + name + "', or '" + value + "' is not a value it takes. 'nd100.config.show' lists the settings.");
                return;
            }
            ctx.Output.WriteLine(name + " = " + value);
        }

        /// <summary>Puts a card in the machine.</summary>
        /// <param name="type">The card type, such as TERM, HDLC, SMD, FX, ETH.</param>
        /// <param name="number">The card's number.</param>
        /// <param name="options">The card's options.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// <c>--net=select</c> shows a menu of the host's network cards, also in the middle of a
        /// set-up file, and <c>--net=select:192.168.1</c> takes the card on that network when only
        /// Enter is pressed. The question is asked before the work goes to the machine's thread, so
        /// the machine does not stand still while the menu waits.
        /// </remarks>
        [Command("device.add", Category = CommandCategories.Media, Description = "Put a card in the ND-100: device.add TERM 8 --port=9000 | HDLC 1 --listen=1360 | HDLC 2 --connect=host:4000 | HDLC 1 --serial=COM10[:baud] | SYNCMODEM 0 --listen=2780 --bitrate=4800 | ETH 0 --net=... | SMD 0 | FX 0 | HD 0 | SCSI 0 | ND5000 0 --cpus=1 | ND500 0 --cpus=1. TERM also takes --baud= --txfifo= --rxfifo=. ETH --net=select shows a menu of the network cards.")]
        public void DeviceAdd(
            [Arg(Name = "type", Description = "Card type: TERM, HDLC, SYNCMODEM, SMD, HD, FX, SCSI, ETH, ND500, ND5000 and the others the machine knows.", Required = true)] string type,
            [Arg(Name = "number", Description = "The card's number (which one of its kind).", Required = true)] string number,
            [Arg(Name = "options", Description = "--port= --listen= --connect= --serial= --net= --bitrate= --baud= --txfifo= --rxfifo= --cpus= --microcode= --accp", Required = false, Rest = true)] string options,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(number))
            {
                ctx.Output.WriteError("Usage: device.add <type> <number> [options]");
                return;
            }

            string deviceType = type.Trim().ToUpperInvariant();
            if (!byte.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte deviceParam))
            {
                ctx.Output.WriteError("Invalid device parameter '" + number + "' (expected a number)");
                return;
            }

            int tcpPort = 0;
            int listenPort = 0;
            string? connectEndpoint = null;
            string? netSpec = null;
            string? serialSpec = null;
            int lineBitRate = 0;
            int termBaud = 0;
            int termTxFifo = -1;
            int termRxFifo = -1;
            Nd500ProcessorChoice processors = default;

            List<string> words = SplitWords(options);
            for (int i = 0; i < words.Count; i++)
            {
                string word = words[i];
                if (word.StartsWith("--baud=", StringComparison.OrdinalIgnoreCase))
                {
                    // TERM line speed in bits per second: sets how long one character takes
                    string baudStr = word.Substring(7);
                    if (!int.TryParse(baudStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out termBaud) || termBaud <= 0)
                    {
                        ctx.Output.WriteError("Invalid baud rate '" + baudStr + "' (expected bits per second above 0)");
                        return;
                    }
                }
                else if (word.StartsWith("--txfifo=", StringComparison.OrdinalIgnoreCase)
                    || word.StartsWith("--rxfifo=", StringComparison.OrdinalIgnoreCase))
                {
                    // TERM send / receive FIFO size in characters, 0 = none (the real card has none)
                    string sizeStr = word.Substring(9);
                    if (!int.TryParse(sizeStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int size) || size < 0 || size > 65535)
                    {
                        ctx.Output.WriteError("Invalid FIFO size '" + sizeStr + "' (expected 0-65535 characters)");
                        return;
                    }
                    if (word[2] == 't' || word[2] == 'T')
                    {
                        termTxFifo = size;
                    }
                    else
                    {
                        termRxFifo = size;
                    }
                }
                else if (word.StartsWith("--cpus=", StringComparison.OrdinalIgnoreCase))
                {
                    // ND5000 / ND500: how many processors stand behind the card
                    string countStr = word.Substring(7);
                    if (!int.TryParse(countStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out processors.Count) || processors.Count < 0 || processors.Count > 4)
                    {
                        ctx.Output.WriteError("Invalid number of processors '" + countStr + "' (expected 0 to 4)");
                        return;
                    }
                }
                else if (word.StartsWith("--microcode=", StringComparison.OrdinalIgnoreCase))
                {
                    // The processor runs the real control store in this file, one microword at a time
                    processors.MicrocodeFile = word.Substring(12);
                    if (!File.Exists(processors.MicrocodeFile))
                    {
                        ctx.Output.WriteError("Microcode file not found: " + processors.MicrocodeFile);
                        return;
                    }
                }
                else if (word.Equals("--accp", StringComparison.OrdinalIgnoreCase))
                {
                    processors.RealControlProcessor = true;
                }
                else if (word.StartsWith("--bitrate=", StringComparison.OrdinalIgnoreCase))
                {
                    // SYNCMODEM line clock in bits per second (the modem supplies the clock)
                    string rateStr = word.Substring(10);
                    if (!int.TryParse(rateStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out lineBitRate) || lineBitRate <= 0)
                    {
                        ctx.Output.WriteError("Invalid bit rate '" + rateStr + "' (expected bits per second above 0)");
                        return;
                    }
                }
                else if (word.StartsWith("--serial=", StringComparison.OrdinalIgnoreCase))
                {
                    // HDLC on a host serial port: COMx[:baud] (Windows) or /dev/ttyX[:baud]
                    serialSpec = word.Substring(9);
                    if (!SerialModem.TryParseSpec(serialSpec, out _, out _))
                    {
                        ctx.Output.WriteError("Invalid serial port '" + serialSpec + "' (expected COMx[:baud] or /dev/ttyX[:baud])");
                        return;
                    }
                }
                else if (word.StartsWith("--net=", StringComparison.OrdinalIgnoreCase))
                {
                    // ETH / ETHHLE host network (shared path, LanceHostLink.SpecHelp lists every value)
                    netSpec = word.Substring(6);
                    if (string.IsNullOrEmpty(netSpec))
                    {
                        ctx.Output.WriteError("Empty --net= spec (expected " + LanceHostLink.SpecHelp + ")");
                        return;
                    }
                }
                else if (word.StartsWith("--port=", StringComparison.OrdinalIgnoreCase))
                {
                    string portStr = word.Substring(7);
                    if (!int.TryParse(portStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out tcpPort) || tcpPort <= 0 || tcpPort > 65535)
                    {
                        ctx.Output.WriteError("Invalid port number '" + portStr + "'");
                        return;
                    }
                }
                else if (word.StartsWith("--listen=", StringComparison.OrdinalIgnoreCase))
                {
                    string portStr = word.Substring(9);
                    if (!int.TryParse(portStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out listenPort) || listenPort <= 0 || listenPort > 65535)
                    {
                        ctx.Output.WriteError("Invalid listen port '" + portStr + "'");
                        return;
                    }
                }
                else if (word.StartsWith("--connect=", StringComparison.OrdinalIgnoreCase))
                {
                    connectEndpoint = word.Substring(10);
                    if (string.IsNullOrEmpty(connectEndpoint) || connectEndpoint.IndexOf(':') < 0)
                    {
                        ctx.Output.WriteError("Invalid connect endpoint '" + connectEndpoint + "' (expected host:port)");
                        return;
                    }
                }
                else
                {
                    ctx.Output.WriteError("device.add does not know the option '" + word + "'");
                    return;
                }
            }

            // A web page gets no network and no serial port, and trying to open one stops the whole page.
            if (OperatingSystem.IsBrowser()
                && (tcpPort > 0 || listenPort > 0 || !string.IsNullOrEmpty(connectEndpoint) || !string.IsNullOrEmpty(netSpec) || !string.IsNullOrEmpty(serialSpec)))
            {
                ctx.Output.WriteError(ND100Machine.NoLinesInABrowser + " Add the card without --port, --listen, --connect, --net and --serial.");
                return;
            }

            if (!string.IsNullOrEmpty(netSpec) && netSpec.StartsWith("select", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryChooseNetwork(netSpec, ctx, out netSpec)) return;
            }

            string? refusal = processors.RefusalFor(deviceType);
            if (refusal != null)
            {
                ctx.Output.WriteError(refusal);
                return;
            }

            // The machine's own thread puts the card in; a fault there is told by the dispatcher here.
            Exception? fault = null;
            MachineThreadAction add = () =>
            {
                try
                {
                    AddCard(machine, deviceType, deviceParam, tcpPort, listenPort, connectEndpoint, netSpec, serialSpec, lineBitRate, termBaud, termTxFifo, termRxFifo, processors, ctx);
                }
                catch (Exception ex)
                {
                    fault = ex;
                }
            };
            if (ctx.IsOnMachineThread) add();
            else ctx.InvokeOnMachineThread(add);
            if (fault != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(fault);
        }

        /// <summary>Puts a new Ethernet card on a network, and tells when that did not work or the card has no use for one.</summary>
        /// <param name="card">The card.</param>
        /// <param name="netSpec">The network, as <c>LanceHostLink.SpecHelp</c> says.</param>
        /// <param name="ctx">Context the message goes to.</param>
        /// <returns><c>true</c> when the card is on the network.</returns>
        private static bool TryAttachNetwork(NDBusDeviceBase card, string netSpec, ICommandContext ctx)
        {
            string message;
            bool attached;
            if (card is NDBusEthernetII ethernet) attached = ethernet.AttachNetwork(netSpec, out message);
            else if (card is NDBusEthernetIIShared ethernetWithoutFirmware) attached = ethernetWithoutFirmware.AttachNetwork(netSpec, out message);
            else
            {
                ctx.Output.WriteLine("Note: --net only applies to ETH and ETHHLE; ignored");
                return false;
            }

            if (!attached) ctx.Output.WriteError(message + " The card is added without a network.");
            return attached;
        }

        /// <summary>The part of <c>device.add</c> that runs on the machine's thread: makes the card and tells what was added.</summary>
        private static void AddCard(ND100Machine machine, string deviceType, byte deviceParam, int tcpPort, int listenPort, string? connectEndpoint,
            string? netSpec, string? serialSpec, int lineBitRate, int termBaud, int termTxFifo, int termRxFifo, Nd500ProcessorChoice processors, ICommandContext ctx)
        {
            NDBusDeviceBase? device = machine.CreateAndRegisterDevice(deviceType, deviceParam, tcpPort, listenPort, connectEndpoint, null, serialSpec, lineBitRate);
            if (device == null)
            {
                ctx.Output.WriteError(machine.LastAddError ?? "The card could not be made");
                return;
            }

            if (device is NDBusTerminal term)
            {
                if (termBaud > 0) term.BaudRate = termBaud;
                if (termTxFifo >= 0) term.TransmitFifoSize = termTxFifo;
                if (termRxFifo >= 0) term.ReceiveFifoSize = termRxFifo;
            }
            else if (termBaud > 0 || termTxFifo >= 0 || termRxFifo >= 0)
            {
                ctx.Output.WriteLine("Note: --baud, --txfifo and --rxfifo only apply to TERM; ignored");
            }

            // The network is attached here and not by the machine, which can only write to the log why it did not start.
            if (!string.IsNullOrEmpty(netSpec) && !TryAttachNetwork(device, netSpec, ctx)) netSpec = null;

            string connectionInfo = string.Empty;
            if (!string.IsNullOrEmpty(netSpec))
            {
                connectionInfo = " net=" + netSpec;
            }
            else if (!string.IsNullOrEmpty(serialSpec))
            {
                connectionInfo = " serial=" + serialSpec;
            }
            else if (listenPort > 0)
            {
                connectionInfo = " listen=" + listenPort.ToString(CultureInfo.InvariantCulture);
            }
            else if (!string.IsNullOrEmpty(connectEndpoint))
            {
                connectionInfo = " connect=" + connectEndpoint;
            }
            else if (tcpPort > 0)
            {
                connectionInfo = " port=" + tcpPort.ToString(CultureInfo.InvariantCulture);
            }

            if (device is NDBusTerminal && tcpPort > 0 && !HasTcpServer(machine, tcpPort))
            {
                ctx.Output.WriteError("TCP port " + tcpPort.ToString(CultureInfo.InvariantCulture)
                    + " could not be opened (another program has it): the terminal is added without a line. Give it another with 'connection.port "
                    + deviceParam.ToString(CultureInfo.InvariantCulture) + " <port>'");
                connectionInfo = string.Empty;
            }

            ctx.Output.WriteLine("Added: " + device.Name + " (addr=" + Numeric.Num2Str((uint)device.NDBusAddressBase)
                + ", IRQ=" + device.InterruptLevel.ToString(CultureInfo.InvariantCulture) + connectionInfo + ")");

            if (processors.Count > 0) AttachProcessors(machine, device, processors, ctx);
        }

        /// <summary>Tells whether one of the machine's TCP servers has this port.</summary>
        private static bool HasTcpServer(ND100Machine machine, int port)
        {
            RetroCore.Buses.NDBus.OldFramework.Machine.TcpServerInfo[] servers = machine.ConnectionManager.GetTcpServers();
            for (int i = 0; i < servers.Length; i++)
            {
                if (servers[i].Port == port) return true;
            }

            return false;
        }

        /// <summary>Starts a TCP server that terminal lines can be put on.</summary>
        /// <param name="port">The TCP port.</param>
        /// <param name="name">A name for the server.</param>
        /// <param name="ctx">Context.</param>
        [Command("connection.serve", Category = CommandCategories.Console, Description = "Start a TCP (Telnet) server on a port and give it a name. Not needed for a terminal: device.add TERM n --port=P, connection.port and console.serve open the port themselves.", RequiresMachineThread = true)]
        public void TcpStart(
            [Arg(Name = "port", Description = "TCP port, 1 to 65535.", Required = true)] string port,
            [Opt(Name = "name", Description = "A name for the server (shown in lists).")] string name,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (!TryParsePort(port, out int tcpPort))
            {
                ctx.Output.WriteError("Invalid port number '" + port + "'");
                return;
            }

            if (OperatingSystem.IsBrowser())
            {
                ctx.Output.WriteError(ND100Machine.NoLinesInABrowser);
                return;
            }

            string serverName = string.IsNullOrEmpty(name) ? string.Empty : name.Trim('"');
            if (machine.ConnectionManager.StartTcpServer(tcpPort, serverName))
            {
                ctx.Output.WriteLine("TCP telnet server started on port " + tcpPort.ToString(CultureInfo.InvariantCulture));
                ctx.Output.WriteLine("Add terminals with --port=<port> to make them accessible via telnet");
            }
            else
            {
                ctx.Output.WriteError("Failed to start TCP server on port " + tcpPort.ToString(CultureInfo.InvariantCulture) + " (already running here, or another program has the port)");
            }
        }

        /// <summary>Puts the console terminal on a TCP port.</summary>
        /// <param name="port">The TCP port, or <c>off</c>.</param>
        /// <param name="ctx">Context.</param>
        [Command("console.serve", Category = CommandCategories.Console, Description = "Make the console terminal (IOX 0300) reachable on a TCP port, move it to another port, or take it off with console.serve off.", RequiresMachineThread = true)]
        public void TcpConsole(
            [Arg(Name = "port", Description = "TCP port, 1 to 65535, or off.", Required = true)] string port,
            ICommandContext ctx)
        {
            SetTerminalPort(1, port, ctx);
        }

        /// <summary>Puts a terminal on a TCP port, moves it, or takes it off.</summary>
        /// <param name="terminal">The terminal's number, as <c>device.add TERM</c> takes it.</param>
        /// <param name="port">The TCP port, or <c>off</c>.</param>
        /// <param name="ctx">Context.</param>
        [Command("connection.port", Category = CommandCategories.Console, Description = "Put a terminal of the ND-100 on a TCP port, move it to another port, or take it off: connection.port 5 9005 | connection.port 5 off. Terminal 1 is the console. A caller on the old port is hung up.", RequiresMachineThread = true)]
        public void ConnectionPort(
            [Arg(Name = "terminal", Description = "The terminal's number, as device.add TERM takes it. 1 is the console.", Required = true)] string terminal,
            [Arg(Name = "port", Description = "TCP port, 1 to 65535, or off.", Required = true)] string port,
            ICommandContext ctx)
        {
            if (!byte.TryParse(terminal, NumberStyles.None, CultureInfo.InvariantCulture, out byte number)
                || number < 1 || number > ND100Machine.LastTerminalNumber)
            {
                ctx.Output.WriteError("Invalid terminal number '" + terminal + "' (expected 1 to "
                    + ND100Machine.LastTerminalNumber.ToString(CultureInfo.InvariantCulture) + ")");
                return;
            }

            SetTerminalPort(number, port, ctx);
        }

        private static void SetTerminalPort(byte number, string port, ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            int tcpPort = 0;
            if (!string.Equals(port?.Trim(), "off", StringComparison.OrdinalIgnoreCase) && !TryParsePort(port!, out tcpPort))
            {
                ctx.Output.WriteError("Invalid port number '" + port + "'");
                return;
            }

            if (!machine.TrySetTerminalPort(number, tcpPort, out string problem))
            {
                ctx.Output.WriteError(problem);
                return;
            }

            string who = number == 1 ? "CONSOLE terminal (IOX 0300)" : "Terminal " + number.ToString(CultureInfo.InvariantCulture);
            ctx.Output.WriteLine(tcpPort == 0
                ? who + " is on no TCP port"
                : who + " is now reachable on TCP port " + tcpPort.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Puts a disc, floppy or tape file in a drive.</summary>
        /// <param name="device">The drive, by its ND name.</param>
        /// <param name="file">The file; for a SCSI unit it may start with what the unit is.</param>
        /// <param name="ctx">Context.</param>
        [Command("device.attach", Category = CommandCategories.Media, Description = "Put a file in a drive by the drive's ND name: device.attach HD0 disk.img | FD0 floppy.img | SMD0 pack.img | SI0 tape:backup.tap. The card must be in the machine first (device.add).", RequiresMachineThread = true)]
        public void Attach(
            [Arg(Name = "device", Description = "Drive name: FD0, HD0, WD0, BD0, SMD0, SI0 and so on.", Required = true)] string device,
            [Arg(Name = "file", Description = "The file. For a SCSI unit a prefix says what the unit is, e.g. tape:backup.tap.", Required = true, Rest = true)] string file,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(device) || string.IsNullOrWhiteSpace(file))
            {
                ctx.Output.WriteError("Usage: device.attach [device] [fileName]");
                return;
            }

            string fname = file.Trim().Trim('"');

            // A "TYPE:" prefix (e.g. the ND-100 SCSI "tape:backup.tap") names what the
            // unit is, not part of the file name: look for the file after it. The full
            // text still goes to the machine, which reads the prefix. Two or more
            // letters before the first ':' with no path separator ahead of it is a
            // prefix; one letter is a drive letter.
            string checkName = fname;
            int colon = fname.IndexOf(':');
            int sep = fname.IndexOfAny(PathSeparators);
            if (colon > 1 && (sep < 0 || colon < sep))
            {
                bool letters = true;
                for (int i = 0; i < colon; i++)
                {
                    if (!char.IsLetter(fname[i])) { letters = false; break; }
                }
                if (letters) checkName = fname.Substring(colon + 1);
            }

            if (!File.Exists(checkName))
            {
                // Show the RESOLVED path: a relative filename here resolves against the process
                // working directory, which is not necessarily where the .ini or the images live.
                string resolved = checkName;
                try { resolved = Path.GetFullPath(checkName); } catch (ArgumentException) { } catch (NotSupportedException) { } catch (PathTooLongException) { }
                ctx.Output.WriteError("ATTACH FAILED: file not found: " + resolved);
                return;
            }

            if (!machine.AttachDeviceFile(device, fname, null))
            {
                string? reason = machine.LastAttachError;
                if (string.IsNullOrEmpty(reason)) reason = "reason not reported by the machine layer";
                ctx.Output.WriteError("ATTACH FAILED: '" + fname + "' was NOT attached to '" + device + "'. Reason: " + reason);
                return;
            }
            ctx.Output.WriteLine("Attached '" + fname + "' to " + device);
        }

        /// <summary>Starts the machine from a drive.</summary>
        /// <param name="drive">The drive, by its ND name.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The card must be in the machine and a file must be in the drive; several drives can
        /// hold a file, and this command picks one. It works only while the ND-100 is not started.
        /// </remarks>
        [Command("device.boot", Category = CommandCategories.Media, Description = "Start the machine from a drive: device.boot BD0 | HD0 | FD0 | SI0. The card (device.add) and the file (device.attach) must be in place, and the ND-100 must not be started already.", RequiresMachineThread = true)]
        public void Boot(
            [Arg(Name = "drive", Description = "Drive name: FD0, HD0, WD0, BD0, SMD0, SI0 and so on.", Required = true)] string drive,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(drive))
            {
                ctx.Output.WriteError("Usage: device.boot <drive>");
                return;
            }

            drive = drive.Trim();
            if (!machine.BootFromDrive(drive, out string problem))
            {
                ctx.Output.WriteError("BOOT FAILED: " + problem);
                return;
            }

            // A host with a run loop of its own is told to run; without one, the next run starts it.
            if (ctx.Services.GetService(typeof(IMachineRunControl)) is IMachineRunControl run) run.SetAutoRun(true);
            ctx.Output.WriteLine("Booting from " + drive + ".");
        }

        /// <summary>Loads a program in ND boot format (BPUN) from a file into memory.</summary>
        /// <param name="file">The file.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// As the old command: the binary part of the file goes into memory at the address the
        /// file names, and the program counter is set to the address the file's text part jumps to
        /// when the program is in memory. A checksum that does not match is told, and the program stays loaded.
        /// </remarks>
        [Command("nd100.bpun", Description = "Load a program in ND boot format (BPUN) from a file into memory and set the program counter to the start address the file names.", Aliases = new[] { "bpun" }, RequiresMachineThread = true)]
        public void Bpun(
            [Arg(Name = "file", Description = "The BPUN file.", Required = true, Rest = true)] string file,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(file))
            {
                ctx.Output.WriteError("Usage: bpun [fileName]");
                return;
            }

            string fname = file.Trim().Trim('"');
            if (!File.Exists(fname))
            {
                ctx.Output.WriteError("BPUN load failed: file not found: " + fname);
                return;
            }

            // The bytes are read here and handed over, not the file name: the reader's own
            // "load from a file name" leaves the file open (named in src/BUGS.md).
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(fname);
            }
            catch (IOException ex)
            {
                ctx.Output.WriteError("BPUN load failed: " + ex.Message);
                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                ctx.Output.WriteError("BPUN load failed: " + ex.Message);
                return;
            }

            BPUN bpun = new BPUN();
            if (!bpun.LoadBPUN(bytes) || bpun.Code == null)
            {
                ctx.Output.WriteError("BPUN load failed: '" + fname + "' is not a BPUN file");
                return;
            }

            bpun.Code.Seek(0, SeekOrigin.Begin);
            uint startByteAddress = (uint)(bpun.Address * 2);
            uint counter = 0;
            int b = bpun.Code.ReadByte();
            while (b >= 0)
            {
                machine.mem.WriteMemory(counter + startByteAddress, (byte)b);
                b = bpun.Code.ReadByte();
                counter++;
            }

            // (old: PC = bpun.Start; - that is where the loader in the file's text part goes, which is
            // not put in memory here. The word it jumps to is bpun.Boot.)
            machine.cpu.CpuRegisters.PC = bpun.Boot;

            ctx.Output.WriteLine("BPUN loaded: " + (counter / 2).ToString(CultureInfo.InvariantCulture) + " words at " + Numeric.Num2Str(bpun.Address, 2)
                + ", start " + Numeric.Num2Str(bpun.Boot, 2));
            if (bpun.Checksum != bpun.CalculatedChecksum)
            {
                ctx.Output.WriteError("BPUN checksum does not match: the file says " + Numeric.Num2Str(bpun.Checksum, 2)
                    + ", the words add up to " + Numeric.Num2Str(bpun.CalculatedChecksum, 2));
            }
            if (counter != (uint)(bpun.Count * 2))
            {
                ctx.Output.WriteError("BPUN: the file says " + bpun.Count.ToString(CultureInfo.InvariantCulture) + " words, " + (counter / 2).ToString(CultureInfo.InvariantCulture) + " were in it");
            }
        }

        // The complete overview the old "show config" printed.
        private static void ShowWholeMachine(ND100Machine machine, ICommandContext ctx)
        {
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine(machine.GetType().Name + " Configuration");
            ctx.Output.WriteLine(new string('─', 80));

            // CPU info via generic interface
            ctx.Output.WriteLine("CPU: " + machine.cpu.GetType().Name);
            string[] cpuKeys = machine.GetCpuConfigKeys();
            for (int i = 0; i < cpuKeys.Length; i++)
            {
                ctx.Output.WriteLine("  " + cpuKeys[i] + ": " + machine.GetCpuConfigValue(cpuKeys[i]));
            }

            // TCP server info via ConnectionManager
            TcpServerInfo[] tcpServers = machine.ConnectionManager.GetTcpServers();
            if (tcpServers.Length > 0)
            {
                for (int s = 0; s < tcpServers.Length; s++)
                {
                    ctx.Output.WriteLine("TCP: port " + tcpServers[s].Port.ToString(CultureInfo.InvariantCulture) + " (" + tcpServers[s].Name + ", "
                        + tcpServers[s].ActiveConnections.ToString(CultureInfo.InvariantCulture) + " connections, "
                        + tcpServers[s].AssignedDeviceCount.ToString(CultureInfo.InvariantCulture) + " devices)");
                }
            }
            else
            {
                ctx.Output.WriteLine("TCP: not running");
            }

            ctx.Output.WriteLine("");

            // Hardware devices via generic interface
            ND100Machine.MachineHardwareDevice[] devices = machine.GetHardwareDevices();
            if (devices.Length > 0)
            {
                ctx.Output.WriteLine("Devices:");
                for (int i = 0; i < devices.Length; i++)
                {
                    ND100Machine.MachineHardwareDevice dev = devices[i];
                    string devName = dev.Name;
                    if (devName.Length > 28) devName = devName.Substring(0, 25) + "...";
                    ctx.Output.WriteLine("  [" + dev.Index.ToString(CultureInfo.InvariantCulture).PadLeft(2) + "] " + devName.PadRight(28)
                        + " addr=" + dev.Address + "  IRQ=" + dev.IrqLevel.ToString(CultureInfo.InvariantCulture) + "  ident=" + dev.IdentCode);
                }
            }

            // Mounted media
            string[] controllers = machine.StorageManager.GetControllers();
            int totalMounted = 0;

            for (int i = 0; i < controllers.Length; i++)
            {
                totalMounted += machine.StorageManager.GetMountedDevices(controllers[i]).Length;
            }

            if (totalMounted > 0)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Mounted Media:");
                for (int i = 0; i < controllers.Length; i++)
                {
                    string controllerId = controllers[i];
                    int[] mountedDevices = machine.StorageManager.GetMountedDevices(controllerId);

                    for (int j = 0; j < mountedDevices.Length; j++)
                    {
                        int deviceNum = mountedDevices[j];
                        DeviceInfo? info = machine.StorageManager.GetDeviceInfo(controllerId, deviceNum);
                        if (info != null)
                        {
                            ctx.Output.WriteLine("  " + controllerId + ":" + deviceNum.ToString(CultureInfo.InvariantCulture) + "  " + Path.GetFileName(info.FilePath)
                                + "  " + FormatMediaSize(info.Size) + "  " + (info.IsReadOnly ? "R/O" : "R/W"));
                        }
                    }
                }
            }
            else
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Mounted Media: (none)");
            }

            // Controllers
            IReadOnlyList<string> controllerIds = machine.GetControllerIds();
            if (controllerIds.Count > 0)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Controllers:");
                for (int i = 0; i < controllerIds.Count; i++)
                {
                    string cid = controllerIds[i];
                    object? ctrl = machine.GetController(cid);
                    string typeName = ctrl != null ? ctrl.GetType().Name : "(null)";
                    int[] mounted = machine.StorageManager.GetMountedDevices(cid);
                    ctx.Output.WriteLine("  " + cid.PadRight(15) + " " + typeName.PadRight(30) + " " + mounted.Length.ToString(CultureInfo.InvariantCulture) + " mounted");
                }
            }

            ctx.Output.WriteLine(new string('─', 80));
            ctx.Output.WriteLine("");
        }

        // A file size in the old program's short form: whole B, KB, MB or GB, rounded down.
        private static string FormatMediaSize(long bytes)
        {
            if (bytes < 1024)
                return bytes.ToString(CultureInfo.InvariantCulture) + " B";

            if (bytes < 1024 * 1024)
                return (bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KB";

            if (bytes < 1024L * 1024 * 1024)
                return (bytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture) + " MB";

            return (bytes / (1024L * 1024 * 1024)).ToString(CultureInfo.InvariantCulture) + " GB";
        }

        private static readonly char[] PathSeparators = new[] { '/', '\\' };

        private static void ShowCpuSettings(ND100Machine machine, ICommandContext ctx)
        {
            string[] keys = machine.GetCpuConfigKeys();
            for (int i = 0; i < keys.Length; i++)
            {
                string current = machine.GetCpuConfigValue(keys[i]);
                string[] valid = machine.GetCpuConfigValidValues(keys[i]);
                ctx.Output.WriteLine("  --" + keys[i] + "=" + current + "  (valid: " + string.Join(", ", valid) + ")");
            }
        }

        private static bool TryParsePort(string text, out int port)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) && port > 0 && port <= 65535;
        }

        // The words of the rest of a line, split at blanks. A value in double quotes keeps its
        // blanks and loses the quotes.
        private static List<string> SplitWords(string? text)
        {
            List<string> words = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return words;

            System.Text.StringBuilder word = new System.Text.StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"')
                {
                    quoted = !quoted;
                }
                else if (!quoted && char.IsWhiteSpace(c))
                {
                    if (word.Length > 0)
                    {
                        words.Add(word.ToString());
                        word.Clear();
                    }
                }
                else
                {
                    word.Append(c);
                }
            }
            if (word.Length > 0) words.Add(word.ToString());
            return words;
        }

        private static ND100Machine? Machine(ICommandContext ctx)
        {
            ND100Machine? machine = ctx.Host as ND100Machine;
            if (machine == null) ctx.Output.WriteError("No ND-100 machine is attached.");
            return machine;
        }
    }
}
