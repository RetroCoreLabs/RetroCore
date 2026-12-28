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
using RetroCore.CPU.ND100.OldFramework.Machine;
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
    /// Each command also answers to the words of the old ND emulator's set-up files
    /// (<c>cpu config</c>, <c>device add</c>, <c>tcp start</c>, <c>tcp console</c>,
    /// <c>attach</c>, <c>boot</c>, <c>config</c>, <c>show config</c>), so a line from such a
    /// file runs as it stands. Every command calls the same method of the machine that the old
    /// command called; the texts it prints are the old ones.
    /// </para>
    /// </remarks>
    [CommandModule(
        Name = "nd100",
        Description = "Norsk Data ND-100 set-up: CPU type and memory, cards, TCP lines, drives and boot (active only when an ND-100 is attached).",
        RequireContextType = typeof(ND100Machine))]
    public sealed partial class ND100CommandModule
    {
        /// <summary>Shows the CPU settings, or sets some and builds the CPU again with them.</summary>
        /// <param name="settings">Words of the form <c>--name=value</c>; none to show the settings.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.cpu-config", Description = "Show the CPU settings, or set some and apply them: --cpu=ND100CX --mms=... --fpp=... --memory=KB and the others the list shows. The CPU is built again with the new values.", Aliases = new[] { "cpu.config" }, RequiresMachineThread = true)]
        public void CpuConfig(
            [Arg(Name = "settings", Description = "--name=value words, in any order. Omit to show the settings.", Required = false, Rest = true)] string settings,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            List<string> words = SplitWords(settings);
            if (words.Count == 0)
            {
                ShowCpuSettings(machine, ctx);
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

        /// <summary>Lists the machine's settings, shows one, or sets one.</summary>
        /// <param name="name">The setting's name; omit to list all.</param>
        /// <param name="value">The new value; omit to show the setting.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The old command handed a name the machine did not know to a general store of settings
        /// and said nothing. That store is not in this repository, so such a name is an error here.
        /// </remarks>
        [Command("nd100.config", Description = "List the ND-100's settings, show one, or set one (for example: config sintran K, config sysno 100). A setting that needs the CPU built again waits for cpu config.", Aliases = new[] { "config" }, RequiresMachineThread = true)]
        public void Config(
            [Arg(Name = "name", Description = "The setting's name. Omit to list all.", Required = false)] string name,
            [Arg(Name = "value", Description = "The new value. Omit to show the setting.", Required = false)] string value,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(name))
            {
                string[] keys = machine.GetCpuConfigKeys();
                for (int i = 0; i < keys.Length; i++)
                {
                    string current = machine.GetCpuConfigValue(keys[i]);
                    string[] valid = machine.GetCpuConfigValidValues(keys[i]);
                    if (valid.Length > 0)
                    {
                        ctx.Output.WriteLine("  " + keys[i] + " = " + current + "  (" + string.Join(", ", valid) + ")");
                    }
                    else
                    {
                        ctx.Output.WriteLine("  " + keys[i] + " = " + current);
                    }
                }
                return;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                string current = machine.GetCpuConfigValue(name);
                if (!string.IsNullOrEmpty(current))
                {
                    ctx.Output.WriteLine(name + " = " + current);
                }
                else
                {
                    ctx.Output.WriteLine(name + ": not set");
                }
                return;
            }

            if (!machine.SetCpuConfigValue(name, value))
            {
                ctx.Output.WriteError("The ND-100 has no setting '" + name + "', or '" + value + "' is not a value it takes. 'config' lists the settings.");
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
        /// <c>--net=select</c> of the old command (a menu of the host's network cards, shown in
        /// the middle of the set-up file) is not here: it is refused with a text that says what
        /// to write instead.
        /// </remarks>
        [Command("nd100.device-add", Description = "Put a card in the ND-100: device add TERM 8 --port=9000 | HDLC 1 --listen=1360 | HDLC 2 --connect=host:4000 | HDLC 1 --serial=COM10[:baud] | SYNCMODEM 0 --listen=2780 --bitrate=4800 | ETH 0 --net=... | SMD 0 | FX 0 | HD 0 | SCSI 0. TERM also takes --baud= --txfifo= --rxfifo=.", Aliases = new[] { "device.add" }, RequiresMachineThread = true)]
        public void DeviceAdd(
            [Arg(Name = "type", Description = "Card type: TERM, HDLC, SYNCMODEM, SMD, HD, FX, SCSI, ETH and the others the machine knows.", Required = true)] string type,
            [Arg(Name = "number", Description = "The card's number (which one of its kind).", Required = true)] string number,
            [Arg(Name = "options", Description = "--port= --listen= --connect= --serial= --net= --bitrate= --baud= --txfifo= --rxfifo=", Required = false, Rest = true)] string options,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(number))
            {
                ctx.Output.WriteError("Usage: device add <type> <number> [options]");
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
                    ctx.Output.WriteError("device add does not know the option '" + word + "'");
                    return;
                }
            }

            if (!string.IsNullOrEmpty(netSpec) && netSpec.StartsWith("select", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteError("--net=select (a menu of the host's network cards) is not in this program. Name the network: " + LanceHostLink.SpecHelp);
                return;
            }

            NDBusDeviceBase? device = machine.CreateAndRegisterDevice(deviceType, deviceParam, tcpPort, listenPort, connectEndpoint, netSpec, serialSpec, lineBitRate);
            if (device == null)
            {
                ctx.Output.WriteError("Unknown device type '" + deviceType + "'");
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

            ctx.Output.WriteLine("Added: " + device.Name + " (addr=" + Numeric.Num2Str((uint)device.NDBusAddressBase)
                + ", IRQ=" + device.InterruptLevel.ToString(CultureInfo.InvariantCulture) + connectionInfo + ")");
        }

        /// <summary>Starts a TCP server that terminal lines can be put on.</summary>
        /// <param name="port">The TCP port.</param>
        /// <param name="name">A name for the server.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.tcp-start", Description = "Start a TCP (Telnet) server on a port. Terminal cards added with --port=<the same port> are then reached through it.", Aliases = new[] { "tcp.start" }, RequiresMachineThread = true)]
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

            string serverName = string.IsNullOrEmpty(name) ? string.Empty : name.Trim('"');
            if (machine.ConnectionManager.StartTcpServer(tcpPort, serverName))
            {
                ctx.Output.WriteLine("TCP telnet server started on port " + tcpPort.ToString(CultureInfo.InvariantCulture));
                ctx.Output.WriteLine("Add terminals with --port=<port> to make them accessible via telnet");
            }
            else
            {
                ctx.Output.WriteError("Failed to start TCP server on port " + tcpPort.ToString(CultureInfo.InvariantCulture) + " (already running?)");
            }
        }

        /// <summary>Puts the console terminal on a TCP port.</summary>
        /// <param name="port">The TCP port; its server must have been started.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.tcp-console", Description = "Make the console terminal (IOX 0300) reachable on a TCP port. Start the server first with tcp start <port>.", Aliases = new[] { "tcp.console" }, RequiresMachineThread = true)]
        public void TcpConsole(
            [Arg(Name = "port", Description = "TCP port of a started server.", Required = true)] string port,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (!TryParsePort(port, out int tcpPort))
            {
                ctx.Output.WriteError("Invalid port number '" + port + "'");
                return;
            }

            string portText = tcpPort.ToString(CultureInfo.InvariantCulture);
            if (machine.AttachConsoleToTcp(tcpPort))
            {
                ctx.Output.WriteLine("CONSOLE terminal (IOX 0300) is now reachable on TCP port " + portText);
            }
            else
            {
                ctx.Output.WriteError("could not attach the console to port " + portText + " (is 'tcp start " + portText + "' done?)");
            }
        }

        /// <summary>Puts a disc, floppy or tape file in a drive.</summary>
        /// <param name="device">The drive, by its ND name.</param>
        /// <param name="file">The file; for a SCSI unit it may start with what the unit is.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.attach", Description = "Put a file in a drive by the drive's ND name: attach HD0 disk.img | FD0 floppy.img | SMD0 pack.img | SI0 tape:backup.tap. The card must be in the machine first (device add).", Aliases = new[] { "attach" }, RequiresMachineThread = true)]
        public void Attach(
            [Arg(Name = "device", Description = "Drive name: FD0, HD0, WD0, BD0, SMD0, SI0 and so on.", Required = true)] string device,
            [Arg(Name = "file", Description = "The file. For a SCSI unit a prefix says what the unit is, e.g. tape:backup.tap.", Required = true, Rest = true)] string file,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(device) || string.IsNullOrWhiteSpace(file))
            {
                ctx.Output.WriteError("Usage: attach [device] [fileName]");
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

        /// <summary>Loads the boot strap from a drive and points the CPU at it.</summary>
        /// <param name="device">The drive, by its ND name.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// This is what the old command did while a set-up file was read: the program counter is
        /// set and the halt is taken off, and the machine is started by whoever runs it next
        /// (<c>machine.run</c>). The old command typed by hand also ran the machine itself.
        /// </remarks>
        [Command("nd100.boot", Description = "Load the boot strap from a drive (boot HD0, boot FD0 ...), set the program counter to its start and take the halt off. Start the machine with machine.run.", Aliases = new[] { "boot" }, RequiresMachineThread = true)]
        public void Boot(
            [Arg(Name = "device", Description = "Drive name: FD0, HD0, WD0, BD0, SMD0, SI0 and so on.", Required = true)] string device,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(device))
            {
                ctx.Output.WriteError("Usage: boot [device]");
                return;
            }

            int startAddress = machine.LoadBootStrapperFromDevice(device);
            if (startAddress < 0)
            {
                ctx.Output.WriteError("BOOT FAILED: no boot strap could be loaded from '" + device + "' (is a file attached to it?)");
                return;
            }

            CpuBase cpu = machine.cpu;
            cpu.CpuRegisters.PC = (uint)startAddress;
            StopMode kept = cpu.StopMode & ~StopMode.HALT;
            if (kept != cpu.StopMode)
            {
                if (kept == StopMode.NONE) cpu.ClearStopMode();
                else cpu.EnterStopMode(kept, cpu.LastStopReason);
            }
            ctx.Output.WriteLine("Bootstrap loaded, PC set to " + startAddress.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Loads a program in ND boot format (BPUN) from a file into memory.</summary>
        /// <param name="file">The file.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// As the old command: the binary part of the file goes into memory at the address the
        /// file names, and the program counter is set to the start address the file's text part
        /// names. A checksum that does not match is told, and the program stays loaded.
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

            machine.cpu.CpuRegisters.PC = bpun.Start;

            ctx.Output.WriteLine("BPUN loaded: " + (counter / 2).ToString(CultureInfo.InvariantCulture) + " words at " + Numeric.Num2Str(bpun.Address, 2)
                + ", start " + Numeric.Num2Str(bpun.Start, 2) + ", boot " + Numeric.Num2Str(bpun.Boot, 2));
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

        /// <summary>
        /// Show complete machine configuration overview.
        /// Command: show config
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("nd100.show-config", Description = "Show the ND-100's CPU settings, TCP servers, cards and the files in its drives.", Aliases = new[] { "show.config" }, RequiresMachineThread = true)]
        public void ShowConfig(ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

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
