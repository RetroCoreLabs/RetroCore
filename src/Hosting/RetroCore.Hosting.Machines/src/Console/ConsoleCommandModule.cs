//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using RetroCore.Transports.Tcp;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Cli commands for the host's auto-attach console renderer
    /// (<see cref="ConsoleAutoAttach"/>). Lets the user switch between
    /// a machine's native framebuffer and a VT100 rendering of its
    /// <see cref="IConsoleHost"/> ports, plus diagnose flow with
    /// <c>console.stats</c> and cut/paste with <c>console.paste</c> /
    /// <c>console.copy</c>.
    /// </summary>
    [CommandModule(Name = "console", Category = CommandCategories.Console, Description = "Switch between machine framebuffer and a VT100 rendering of its console / serial port output. Includes paste / copy / stats helpers.")]
    public sealed class ConsoleCommandModule
    {
        private readonly ConsoleAutoAttach _attach;
        private readonly IClipboardSource _clipboard;
        private readonly ConsoleTransportRegistry _transports;

        /// <summary>
        /// The port name that means the machine's own primary console in <c>console.attach</c>.
        /// </summary>
        public const string PrimaryPortAlias = "primary";

        /// <summary>Ctor injected by the Cli reflection discoverer.</summary>
        /// <param name="attach">Host-owned console-attach controller.</param>
        /// <param name="clipboard">Host clipboard service for paste / copy.</param>
        /// <param name="transports">Host-owned transport registry — backs <c>console.attach</c> / <c>console.detach</c> / <c>console.transports</c>.</param>
        public ConsoleCommandModule(ConsoleAutoAttach attach, IClipboardSource clipboard, ConsoleTransportRegistry transports)
        {
            _attach = attach;
            _clipboard = clipboard;
            _transports = transports;
        }

        private static IMachineConsole? ResolvePortByName(System.Collections.Generic.IReadOnlyList<IMachineConsole> consoles, string portName)
        {
            for (int i = 0; i < consoles.Count; i++)
            {
                if (string.Equals(consoles[i].Name, portName, System.StringComparison.OrdinalIgnoreCase))
                    return consoles[i];
            }
            return null;
        }

        /// <summary>
        /// Attach a transport (TCP listen / TCP connect / null / stdio)
        /// to a console port so its byte stream is bridged to a remote
        /// endpoint. Multiple transports may be attached to the same
        /// port — each subscribes to <c>OnByteOutput</c> independently.
        /// </summary>
        /// <param name="portName">Port name from <c>console.list</c>.</param>
        /// <param name="spec">Transport spec — <c>tcp:listen:2323</c>, <c>tcp:connect:host:23</c>, <c>tcp:listen:2323:raw</c> (no telnet IAC filter), <c>null</c>, <c>stdio</c>.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.attach", Description = "Attach a transport (tcp:server:PORT | tcp:client:HOST:PORT | serial:PORT[:BAUD] | file:PATH | modem | null | stdio) to a character device. The port name 'primary' is the machine's own main console, whatever it is called (console.attach primary tcp:server:2323 puts it on telnet port 2323).")]
        public void Attach(
            [Arg(Name = "port", Description = "Port name from `console.list` (e.g. ttya), or 'primary' for the machine's main console.", Required = true)] string portName,
            [Arg(Name = "spec", Description = "Transport spec: tcp:server:<port>[:raw], tcp:client:<host>:<port>[:raw], serial:<port>[:<baud>], file:<path>, modem, null, stdio.", Required = true)] string spec,
            ICommandContext ctx)
        {
            // The character-device manager is the source of truth for what you can attach to
            // — it holds every IConsoleHost serial port AND extra byte-stream devices like the
            // ZX cassette ("tape"), which is not an IConsoleHost console.
            RetroCore.Machines.Base.Console.CharacterDeviceManager? manager = _attach.CharacterDevices;
            if (manager == null || manager.Devices.Count == 0)
            {
                ctx.Output.WriteError("No character devices — no machine attached, or it exposes none.");
                return;
            }

            // 'primary': the console the machine names as its main one (its metadata), so a start
            // option or a script line works for every machine without knowing the port's name.
            if (string.Equals(portName, PrimaryPortAlias, System.StringComparison.OrdinalIgnoreCase))
            {
                string? primary = _attach.PrimaryPortName();
                if (primary == null)
                {
                    ctx.Output.WriteError("The machine names no primary console.");
                    return;
                }
                portName = primary;
            }

            IConsoleTransport transport;
            try
            {
                transport = _transports.Build(spec, manager);   // host-side factory builds the concrete transport
            }
            catch (System.Exception ex)
            {
                ctx.Output.WriteError("console.attach failed: " + ex.Message);
                return;
            }
            string failure = string.Empty;
            transport.OnStateChanged += (state, why) =>
            {
                if (state == ConsoleTransportState.Failed) failure = why;
            };
            // The manager owns the device↔transport state and resolves the device by name.
            bool found;
            try
            {
                found = manager.Attach(portName, transport, spec);
            }
            catch (System.InvalidOperationException ex)
            {
                // The port already has a connection: a second one would double every byte.
                (transport as System.IDisposable)?.Dispose();
                ctx.Output.WriteError("console.attach refused: " + ex.Message);
                return;
            }
            if (!found)
            {
                ctx.Output.WriteError("No console device named '" + portName + "'. Try `console.list`.");
                return;
            }
            if (transport.State == ConsoleTransportState.Failed)
            {
                // It cannot work any more, so the port is free for another try.
                manager.DetachTransport(transport);
                ctx.Output.WriteError("console.attach failed: " + transport.Name + ": " + failure);
                return;
            }
            ctx.Output.WriteLine("Attached " + transport.Name + " to " + portName + " (state=" + transport.State + ").");
        }

        /// <summary>
        /// Shows or sets the terminal format of console ports: data bits and parity, such as 8N1 or 7E1.
        /// </summary>
        /// <param name="portName">
        /// Port name, or empty to list every port.
        /// </param>
        /// <param name="format">
        /// The new format (8N1, 7E1, 7O1, 7M1, 7S1), or empty to show the port's.
        /// </param>
        /// <param name="ctx">
        /// Cli context.
        /// </param>
        /// <remarks>
        /// <para>The host's terminals (the text console, the window terminal, TCP clients, paste and
        /// auto-reply) use the format: on a 7-bit line they drop the parity bit from what the machine
        /// sends and add it to what is typed. A link to a real serial port is not changed. Each machine
        /// sets the format its operating system expects (the Sun-3's ttya and ttyb are 7E1).</para>
        /// </remarks>
        [Command("console.format", Description = "Show or set a console port's terminal format: 8N1 passes bytes unchanged; 7E1 (7 data bits, even parity) drops the parity bit from machine output and adds it to typed keys, in the text console, the window terminal and TCP. Example: console.format ttya 7E1. Without a format it shows the port's; without a port it lists all.")]
        public void Format(
            [Arg(Name = "port", Description = "Port name from `console.list` (e.g. ttya). Omit to list every port.", Required = false)] string portName,
            [Arg(Name = "format", Description = "8N1, 7E1, 7O1, 7M1 or 7S1. Omit to show the port's format.", Required = false)] string format,
            ICommandContext ctx)
        {
            RetroCore.Machines.Base.Console.CharacterDeviceManager? manager = _attach.CharacterDevices;
            if (manager == null || manager.Devices.Count == 0)
            {
                ctx.Output.WriteError("No console ports - no machine attached, or it has none.");
                return;
            }
            if (string.IsNullOrWhiteSpace(portName))
            {
                System.Collections.Generic.IReadOnlyList<IMachineConsole> devices = manager.Devices;
                for (int i = 0; i < devices.Count; i++)
                {
                    ctx.Output.WriteLine("  " + devices[i].Name + "  " + ConsoleLineFormats.Of(devices[i]).ToString()
                        + (devices[i] is IConsoleLineFormat ? string.Empty : "  (fixed)"));
                }
                return;
            }
            IMachineConsole? device = manager.FindDevice(portName);
            if (device == null)
            {
                ctx.Output.WriteError("No console port named '" + portName + "'. Try `console.format` for the list.");
                return;
            }
            if (string.IsNullOrWhiteSpace(format))
            {
                ctx.Output.WriteLine(device.Name + " " + ConsoleLineFormats.Of(device).ToString());
                return;
            }
            if (!ConsoleLineFormat.TryParse(format, out ConsoleLineFormat wanted))
            {
                ctx.Output.WriteError("'" + format + "' is not a format: use 8N1, 7E1, 7O1, 7M1 or 7S1.");
                return;
            }
            if (device is not IConsoleLineFormat settable)
            {
                ctx.Output.WriteError(device.Name + " has a fixed format (" + ConsoleLineFormats.Of(device).ToString() + ").");
                return;
            }
            settable.LineFormat = wanted;
            ctx.Output.WriteLine(device.Name + " " + ConsoleLineFormats.Of(device).ToString());
        }

        /// <summary>
        /// Detach every transport currently bridged to a port (or every
        /// transport on every port when <paramref name="portName"/> is
        /// omitted).
        /// </summary>
        /// <param name="portName">Port name to detach, or empty / omitted for every port.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.detach", Description = "Detach transports from a port (or all ports if omitted).")]
        public void Detach(
            [Arg(Name = "port", Description = "Port name (e.g. ttya). Omit to detach all transports.", Required = false)] string portName,
            ICommandContext ctx)
        {
            RetroCore.Machines.Base.Console.CharacterDeviceManager? manager = _attach.CharacterDevices;
            int detached = manager?.Detach(string.IsNullOrWhiteSpace(portName) ? null : portName) ?? 0;
            if (detached == 0)
            {
                ctx.Output.WriteLine(string.IsNullOrWhiteSpace(portName)
                    ? "No transports were attached."
                    : "No transports were attached to '" + portName + "'.");
                return;
            }
            ctx.Output.WriteLine("Detached " + detached.ToString(CultureInfo.InvariantCulture) + " transport(s).");
        }

        /// <summary>List every transport currently attached to a console port.</summary>
        /// <param name="ctx">Cli context.</param>
        [Command("console.transports", Description = "List every transport currently attached to a console port.")]
        public void Transports(ICommandContext ctx)
        {
            RetroCore.Machines.Base.Console.CharacterDeviceManager? manager = _attach.CharacterDevices;
            System.Collections.Generic.IReadOnlyList<RetroCore.Machines.Base.Console.CharacterDeviceManager.AttachedTransport> entries =
                manager?.AttachedTransports ?? (System.Collections.Generic.IReadOnlyList<RetroCore.Machines.Base.Console.CharacterDeviceManager.AttachedTransport>)System.Array.Empty<RetroCore.Machines.Base.Console.CharacterDeviceManager.AttachedTransport>();
            if (entries.Count == 0)
            {
                ctx.Output.WriteLine("No transports attached. Use `console.attach <port> <spec>`.");
                return;
            }
            ctx.Output.WriteLine("Active console transports:");
            for (int i = 0; i < entries.Count; i++)
            {
                RetroCore.Machines.Base.Console.CharacterDeviceManager.AttachedTransport e = entries[i];
                ctx.Output.WriteLine("  " + (i + 1).ToString(CultureInfo.InvariantCulture) + ". "
                    + e.Device.Name + "  →  " + e.Transport.Name
                    + "  (spec=" + e.Spec + ", state=" + e.Transport.State + ")");
            }
        }

        /// <summary>List every character device the attached machine exposes — serial / console ports plus byte-stream devices such as the cassette.</summary>
        /// <param name="ctx">Cli context.</param>
        [Command("console.list", Description = "List every character device (serial/console ports + the cassette) on the attached machine.")]
        public void List(ICommandContext ctx)
        {
            RetroCore.Machines.Base.Console.CharacterDeviceManager? manager = _attach.CharacterDevices;
            System.Collections.Generic.IReadOnlyList<IMachineConsole> consoles =
                manager?.Devices ?? (System.Collections.Generic.IReadOnlyList<IMachineConsole>)System.Array.Empty<IMachineConsole>();
            if (consoles.Count == 0)
            {
                ctx.Output.WriteLine("No character devices — attached machine exposes none.");
                return;
            }

            ctx.Output.WriteLine("Character devices on the attached machine:");
            for (int i = 0; i < consoles.Count; i++)
            {
                IMachineConsole c = consoles[i];
                string activeMarker = (_attach.CurrentConsole != null && object.ReferenceEquals(_attach.CurrentConsole, c)) ? " *" : "";
                string baud = c.BaudRate.HasValue ? (c.BaudRate.Value.ToString(CultureInfo.InvariantCulture) + " baud") : "n/a";
                ctx.Output.WriteLine("  " + (i + 1).ToString(CultureInfo.InvariantCulture) + ". " + c.Name + " (" + c.Kind + ", " + baud + ")" + activeMarker);
            }
        }

        /// <summary>
        /// Start, stop or show the machine's shared serial server: ONE telnet port (or SSH port)
        /// for every serial port set to <c>shared</c> in the machine's settings. A client sees those
        /// ports with free or busy, picks one, and is on that port's line. The server stops when the
        /// machine stops, so a machine that should always have it puts the line in its startup
        /// script (.ini).
        /// </summary>
        /// <param name="arg">A TCP port number to listen on, <c>stop</c>, or <c>status</c>.</param>
        /// <param name="transport"><c>telnet</c> (default) or <c>ssh</c>.</param>
        /// <param name="reach">Telnet only: <c>local</c> (default: this computer and the local network) or <c>all</c> (any address).</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux", Description = "The machine's shared serial server: one telnet port and/or one SSH port for every serial port set to 'shared'; a client picks a free port from a list. Usage: console.mux <port> [telnet|ssh] [local|all] | console.mux status | console.mux stop. 'local' (default) takes telnet clients from this computer and the local network only. SSH needs a login first (console.mux.ssh.user plus console.mux.ssh.password or console.mux.ssh.keys) and keeps its host key in ssh-host-key.pem in the machine's folder. Stops with the machine: put the lines in the machine's startup script to have them at every start. Which network cards it listens on: console.mux.listen. 3270 terminals share the telnet port: see console.mux.3270.")]
        public void Mux(
            [Arg(Name = "port", Description = "TCP port to listen on (e.g. 2300), 'status' or 'stop'.", Required = true)] string arg,
            [Arg(Name = "transport", Description = "telnet (default) or ssh.", Required = false)] string transport,
            [Arg(Name = "reach", Description = "Telnet only: local (default, this computer and the local network) or all (any address). SSH takes any address and relies on its login.", Required = false)] string reach,
            ICommandContext ctx)
        {
            if (string.Equals(arg, "stop", System.StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteLine(_attach.StopMux() ? "Shared serial server stopped." : "No shared serial server is running.");
                return;
            }
            if (string.Equals(arg, "status", System.StringComparison.OrdinalIgnoreCase))
            {
                WriteMuxStatus(ctx);
                return;
            }
            if (!int.TryParse(arg, System.Globalization.NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) || port < 0 || port > 65535)
            {
                ctx.Output.WriteError("Argument must be a TCP port (0-65535), 'status' or 'stop'.");
                return;
            }

            bool ssh = string.Equals(transport, "ssh", System.StringComparison.OrdinalIgnoreCase);
            if (!ssh && !string.IsNullOrEmpty(transport) && !string.Equals(transport, "telnet", System.StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteError("'" + transport + "' is not telnet or ssh.");
                return;
            }
            if (!string.IsNullOrEmpty(reach))
            {
                if (string.Equals(reach, "all", System.StringComparison.OrdinalIgnoreCase))
                {
                    _attach.MuxOptions.LocalNetworkOnly = false;
                }
                else if (string.Equals(reach, "local", System.StringComparison.OrdinalIgnoreCase))
                {
                    _attach.MuxOptions.LocalNetworkOnly = true;
                }
                else
                {
                    ctx.Output.WriteError("'" + reach + "' is not local or all.");
                    return;
                }
            }

            string? problem = null;
            string result = ssh ? _attach.StartSshMux(port, out problem) : _attach.StartMux(port);
            if (result == "no-machine")
            {
                ctx.Output.WriteError("No machine attached.");
            }
            else if (result == "failed")
            {
                ctx.Output.WriteError("SSH not started: " + problem);
            }
            else if (result == "bind-failed")
            {
                ctx.Output.WriteError("Shared serial server not started: " + _attach.LastMuxProblem);
            }
            else
            {
                string actualPort = result.Substring("started:".Length);
                if (ssh)
                {
                    SshPortSelectorServer? sshServer = _attach.SshMux;
                    ctx.Output.WriteLine("Shared serial server: SSH on port " + actualPort + ", login '" + _attach.MuxOptions.SshUser
                        + "'. Host key " + (sshServer != null ? sshServer.HostKeyFingerprint : string.Empty)
                        + ". Menu key: " + SharedSerialServerOptions.MenuKeyText(_attach.MuxOptions.MenuKey) + " then M.");
                }
                else
                {
                    ctx.Output.WriteLine("Shared serial server: telnet on port " + actualPort
                        + (_attach.MuxOptions.LocalNetworkOnly ? ", this computer and the local network only" : ", any address")
                        + ", listening on " + _attach.MuxOptions.ListenAddress
                        + ". Menu key: " + SharedSerialServerOptions.MenuKeyText(_attach.MuxOptions.MenuKey) + " then M.");
                }
            }
        }

        /// <summary>
        /// Set which network cards of this computer the shared serial server listens on (telnet
        /// and SSH). Holds for servers started after it. Ronny's decision, 2026-12-10: its own
        /// setting (apart from a 3270 display's own port), default every card, a card by name
        /// means its IPv4 addresses.
        /// </summary>
        /// <param name="value">all, local, a card name or an IPv4 address; empty shows the setting.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.listen", Description = "Which network cards of this computer the shared serial server listens on (telnet and SSH). Usage: console.mux.listen all|local|<card name>|<IPv4 address>. Default all (every card); local is this computer only; a card name (as Windows shows it, e.g. Ethernet) is that card's IPv4 addresses. Holds for servers started after it. Who telnet takes is still the local|all word of console.mux. With no value: the setting now and the cards there are.")]
        public void MuxListen(
            [Arg(Name = "value", Description = "all, local, a network card's name or an IPv4 address.", Required = false)] string value,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                ctx.Output.WriteLine("Shared serial server listens on: " + _attach.MuxOptions.ListenAddress
                    + ". Choices: " + string.Join(", ", RetroCore.Abstractions.Network.HostListenAddresses.Choices()) + ".");
                return;
            }
            string text = value.Trim();
            if (!RetroCore.Abstractions.Network.HostListenAddresses.TryResolve(text, out _, out string error))
            {
                ctx.Output.WriteError(error);
                return;
            }
            _attach.MuxOptions.ListenAddress = text;
            ctx.Output.WriteLine("Shared serial server listens on: " + text
                + (_attach.MuxRunning ? " (start the server again with console.mux to use it)." : "."));
        }

        /// <summary>
        /// Set the key that brings the shared serial server's menu back while a client is on a
        /// port: that key, then M. Pressing the key twice sends it once to the guest.
        /// </summary>
        /// <param name="key">The key as <c>ctrl-X</c>, such as <c>ctrl-^</c> (the default) or <c>ctrl-b</c>; empty shows the key.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.key", Description = "Key that brings the shared serial server's menu back: that key then M (default ctrl-^; pressing it twice sends it once to the guest). Usage: console.mux.key ctrl-<char>. Holds for servers started after it.")]
        public void MuxKey(
            [Arg(Name = "key", Description = "ctrl- and one of @ A-Z [ backslash ^ _ (not ctrl-], ctrl-m, ctrl-j, ctrl-h, ctrl-i).", Required = false)] string key,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                ctx.Output.WriteLine("Menu key: " + SharedSerialServerOptions.MenuKeyText(_attach.MuxOptions.MenuKey) + " then M.");
                return;
            }
            if (!SharedSerialServerOptions.TryParseMenuKey(key, out byte b, out string? error))
            {
                ctx.Output.WriteError(error ?? "Not a menu key.");
                return;
            }
            _attach.MuxOptions.MenuKey = b;
            ctx.Output.WriteLine("Menu key: " + SharedSerialServerOptions.MenuKeyText(b) + " then M"
                + (_attach.MuxRunning ? " (start the server again with console.mux to use it)." : "."));
        }

        /// <summary>Set the line shown at the top of the shared serial server's menu.</summary>
        /// <param name="text">The line; empty for the default.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.banner", Description = "Line shown at the top of the shared serial server's menu. Usage: console.mux.banner <text> (no text: the default).")]
        public void MuxBanner(
            [Arg(Name = "text", Description = "The line (ASCII).", Required = false, Rest = true)] string text,
            ICommandContext ctx)
        {
            _attach.MuxOptions.Banner = string.IsNullOrWhiteSpace(text) ? SharedSerialServerOptions.DefaultBanner : text.Trim();
            ctx.Output.WriteLine("Menu top line: " + _attach.MuxOptions.Banner);
        }

        /// <summary>Set the user name an SSH client of the shared serial server logs in with.</summary>
        /// <param name="user">The user name; empty shows it.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.ssh.user", Description = "User name an SSH client of the shared serial server logs in with. Usage: console.mux.ssh.user <name>. The SSH side does not start without it and a password or key file.")]
        public void MuxSshUser(
            [Arg(Name = "name", Description = "The user name (no spaces).", Required = false)] string user,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(user))
            {
                ctx.Output.WriteLine(string.IsNullOrEmpty(_attach.MuxOptions.SshUser) ? "No SSH user is set." : "SSH user: " + _attach.MuxOptions.SshUser);
                return;
            }
            _attach.MuxOptions.SshUser = user.Trim();
            ctx.Output.WriteLine("SSH user: " + _attach.MuxOptions.SshUser + (_attach.SshMux != null ? " (start SSH again with console.mux to use it)." : "."));
        }

        /// <summary>Set the password of the shared serial server's SSH user.</summary>
        /// <param name="password">The password; <c>off</c> turns password login off.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.ssh.password", Description = "Password of the shared serial server's SSH user. Usage: console.mux.ssh.password <password> | console.mux.ssh.password off. Kept as written in the machine's startup script, in your own settings folder.")]
        public void MuxSshPassword(
            [Arg(Name = "password", Description = "The password (the rest of the line), or off.", Required = true, Rest = true)] string password,
            ICommandContext ctx)
        {
            if (string.IsNullOrEmpty(password) || string.Equals(password.Trim(), "off", System.StringComparison.OrdinalIgnoreCase))
            {
                _attach.MuxOptions.SshPassword = string.Empty;
                ctx.Output.WriteLine("SSH password login is off.");
                return;
            }
            _attach.MuxOptions.SshPassword = password;
            ctx.Output.WriteLine("SSH password set" + (_attach.SshMux != null ? " (start SSH again with console.mux to use it)." : "."));
        }

        /// <summary>Set the key file of the shared serial server's SSH user.</summary>
        /// <param name="path">The file, in the OpenSSH authorized_keys form; <c>off</c> turns key login off.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.ssh.keys", Description = "Key file of the shared serial server's SSH user: one public key per line, as in OpenSSH's authorized_keys (ECDSA or RSA keys). Usage: console.mux.ssh.keys <file> | console.mux.ssh.keys off.")]
        public void MuxSshKeys(
            [Arg(Name = "file", Description = "The key file (the rest of the line), or off.", Required = true, Rest = true)] string path,
            ICommandContext ctx)
        {
            string value = (path ?? string.Empty).Trim().Trim('"');
            if (value.Length == 0 || string.Equals(value, "off", System.StringComparison.OrdinalIgnoreCase))
            {
                _attach.MuxOptions.SshKeyFile = string.Empty;
                ctx.Output.WriteLine("SSH key login is off.");
                return;
            }
            _attach.MuxOptions.SshKeyFile = value;
            ctx.Output.WriteLine("SSH key file: " + value + (System.IO.File.Exists(value) ? string.Empty : " (not found yet)")
                + (_attach.SshMux != null ? " (start SSH again with console.mux to use it)." : "."));
        }

        /// <summary>
        /// 3270 mode of the shared server's telnet side: <c>auto</c> (on when the machine shares a
        /// 3270 display station), <c>on</c> or <c>off</c>. With no value, shows every 3270 setting
        /// with its help line (<see cref="SharedSerialServerOptions.Help3270"/>).
        /// </summary>
        /// <param name="value">auto, on or off; empty lists the 3270 settings.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.3270", Description = "3270 terminals on the shared server's telnet port. Usage: console.mux.3270 auto|on|off (default auto: on when the machine shares a 3270 display station). With no value: every console.mux.3270 setting, its help and its value now.")]
        public void Mux3270(
            [Arg(Name = "mode", Description = "auto, on or off; empty lists the 3270 settings.", Required = false)] string value,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                Write3270Help(ctx);
                return;
            }
            Apply3270(SharedSerialServerOptions.Line3270Mode, value, ctx);
        }

        /// <summary>Whether terminal types ending in <c>-E</c> (extended attributes) are taken.</summary>
        /// <param name="value">on or off.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.3270.extended", Description = "Take 3270 terminal types ending in -E (extended attributes). Usage: console.mux.3270.extended on|off. Default on. TN3270E is not modeled yet.")]
        public void Mux3270Extended(
            [Arg(Name = "value", Description = "on or off.", Required = false)] string value,
            ICommandContext ctx)
        {
            Apply3270(SharedSerialServerOptions.Line3270Extended, value, ctx);
        }

        /// <summary>How long the telnet side waits for a client's terminal type.</summary>
        /// <param name="value">Milliseconds, 100-30000.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.3270.wait", Description = "Milliseconds to wait for a telnet client's terminal type before it gets the serial port menu. Usage: console.mux.3270.wait <100-30000>. Default 2000 (a chosen value).")]
        public void Mux3270Wait(
            [Arg(Name = "ms", Description = "Milliseconds, 100 to 30000.", Required = false)] string value,
            ICommandContext ctx)
        {
            Apply3270(SharedSerialServerOptions.Line3270Wait, value, ctx);
        }

        /// <summary>The model a 3270 terminal type without a model number stands for.</summary>
        /// <param name="value">2 to 5.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.3270.model", Description = "The 3278 model a terminal type without a model number (IBM-3278) stands for. Usage: console.mux.3270.model <2-5>. Default 2 (a chosen value).")]
        public void Mux3270Model(
            [Arg(Name = "model", Description = "2, 3, 4 or 5.", Required = false)] string value,
            ICommandContext ctx)
        {
            Apply3270(SharedSerialServerOptions.Line3270Model, value, ctx);
        }

        /// <summary>How a 3270 client that names no station is given one.</summary>
        /// <param name="value">first-free or named.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.3270.assign", Description = "How a 3270 client gets a display station. Usage: console.mux.3270.assign first-free|named. first-free (default): the first free station of its model; named: only the station or group the client adds to its terminal type (IBM-3278-2@0C0).")]
        public void Mux3270Assign(
            [Arg(Name = "how", Description = "first-free or named.", Required = false)] string value,
            ICommandContext ctx)
        {
            Apply3270(SharedSerialServerOptions.Line3270Assign, value, ctx);
        }

        /// <summary>Whether a client naming no group may get a station that is in a group.</summary>
        /// <param name="value">on or off.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.3270.grouped-to-any", Description = "May a 3270 client naming no group get a display station that is in a group. Usage: console.mux.3270.grouped-to-any on|off. Default off.")]
        public void Mux3270GroupedToAny(
            [Arg(Name = "value", Description = "on or off.", Required = false)] string value,
            ICommandContext ctx)
        {
            Apply3270(SharedSerialServerOptions.Line3270GroupedToAny, value, ctx);
        }

        /// <summary>The text a 3270 client sees when no display station is free.</summary>
        /// <param name="text">The text (the rest of the line).</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.3270.busy-text", Description = "Text shown on a 3270 client's screen when no display station is free. Usage: console.mux.3270.busy-text <text>. Default: All 3270 display stations are busy. Try again later.")]
        public void Mux3270BusyText(
            [Arg(Name = "text", Description = "The text (1 to 1900 characters).", Required = false, Rest = true)] string text,
            ICommandContext ctx)
        {
            Apply3270(SharedSerialServerOptions.Line3270BusyText, text, ctx);
        }

        /// <summary>
        /// Write the shared serial server as it runs now (its ports, who may connect, the menu key,
        /// the top line, the SSH login) into the machine's startup script, so it starts the same
        /// way with the machine every time. Replaces the script's old <c>console.mux</c> lines.
        /// </summary>
        /// <param name="ctx">Cli context.</param>
        [Command("console.mux.save", Description = "Write the shared serial server as it runs now (ports, local or all, the cards it listens on, menu key, top line, SSH login) into this machine's startup script, in place of its old console.mux lines, so it starts with the machine every time. A side that is not running is left out. The desktop app's settings window (Ports page) writes the same lines.")]
        public void MuxSave(ICommandContext ctx)
        {
            System.Type? machineType = _attach.MachineType;
            if (machineType == null)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }
            SharedSerialServerOptions o = _attach.MuxOptions;
            SharedSerialServerScript script = new SharedSerialServerScript
            {
                TelnetOn = _attach.TelnetMux != null,
                TelnetPort = _attach.TelnetMux?.Port ?? SharedSerialServerScript.DefaultTelnetPort,
                TelnetAnyAddress = !o.LocalNetworkOnly,
                ListenAddress = o.ListenAddress,
                SshOn = _attach.SshMux != null,
                SshPort = _attach.SshMux?.Port ?? SharedSerialServerScript.DefaultSshPort,
                MenuKey = o.MenuKey,
                Banner = o.Banner,
                SshUser = o.SshUser,
                SshPassword = o.SshPassword,
                SshKeyFile = o.SshKeyFile,
            };
            Copy3270Settings(o, script.Options3270);
            string path = RetroCore.Hosting.Machines.Session.MachineStartupScript.PathFor(machineType);
            if (!script.Save(path, machineType.Name, out string? problem))
            {
                ctx.Output.WriteError("Not saved: " + problem);
                return;
            }
            ctx.Output.WriteLine("Shared serial server written to " + path + ":");
            System.Collections.Generic.List<string> lines = script.Lines();
            if (lines.Count == 0)
            {
                ctx.Output.WriteLine("  (nothing running and nothing set: the script now starts no server)");
            }
            for (int i = 0; i < lines.Count; i++)
            {
                ctx.Output.WriteLine("  " + lines[i]);
            }
        }

        // The shared ports and who holds each, for console.mux status.
        private void WriteMuxStatus(ICommandContext ctx)
        {
            TelnetPortSelectorServer? server = _attach.TelnetMux;
            SshPortSelectorServer? sshServer = _attach.SshMux;
            if (server == null && sshServer == null)
            {
                ctx.Output.WriteLine("No shared serial server is running. Start one with console.mux <port> [telnet|ssh].");
                return;
            }
            if (server != null)
            {
                ctx.Output.WriteLine("Shared serial server: telnet on port " + server.Port.ToString(CultureInfo.InvariantCulture)
                    + (server.Options.LocalNetworkOnly ? " (this computer and the local network only)" : " (any address)")
                    + ", listening on " + server.Options.ListenAddress + ".");
            }
            if (sshServer != null)
            {
                ctx.Output.WriteLine("Shared serial server: SSH on port " + sshServer.Port.ToString(CultureInfo.InvariantCulture)
                    + ", login '" + sshServer.Options.SshUser + "', host key " + sshServer.HostKeyFingerprint + ".");
            }
            System.Collections.Generic.List<SharedPortEntry> ports = server != null ? server.SnapshotPorts() : sshServer!.SnapshotPorts();
            if (ports.Count == 0)
            {
                ctx.Output.WriteLine("  No serial port is set to 'shared'.");
            }
            for (int i = 0; i < ports.Count; i++)
            {
                ctx.Output.WriteLine("  " + ports[i].Label + "  " + (ports[i].Free ? "free" : "busy - " + ports[i].Holder));
            }
            if (server != null) Write3270Stations(server, ctx);
        }

        // The 3270 display stations on the telnet side (TN3270 runs over telnet only), for console.mux status.
        private static void Write3270Stations(TelnetPortSelectorServer server, ICommandContext ctx)
        {
            System.Collections.Generic.IReadOnlyList<IBlockTerminalEndpoint> stations = server.SnapshotBlockTerminals();
            if (stations.Count == 0 && !server.Is3270ModeOn) return;
            ctx.Output.WriteLine("3270 display stations (3270 mode " + (server.Is3270ModeOn ? "on" : "off") + "):");
            if (stations.Count == 0)
            {
                ctx.Output.WriteLine("  None shared by this machine.");
                return;
            }
            for (int i = 0; i < stations.Count; i++)
            {
                IBlockTerminalEndpoint s = stations[i];
                string group = string.IsNullOrEmpty(s.Group) ? "no group" : "group " + s.Group;
                ctx.Output.WriteLine("  " + s.Kind + " " + s.Address + "  model " + s.Model.ToString(CultureInfo.InvariantCulture)
                    + ", " + group + "  " + (s.IsBusy ? "busy - " + s.Holder : "free"));
            }
        }

        // One console.mux.3270... line: applied through the options class, so the rules live once.
        // No value shows the setting's help line and its value now.
        private void Apply3270(string name, string? value, ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                KeyValuePair<string, string>[] help = SharedSerialServerOptions.Help3270();
                for (int i = 0; i < help.Length; i++)
                {
                    if (string.Equals(help[i].Key, name, System.StringComparison.Ordinal)) ctx.Output.WriteLine(name + " " + help[i].Value);
                }
                ctx.Output.WriteLine("Now: " + Value3270(name));
                return;
            }
            if (!_attach.MuxOptions.TryApply3270Setting(name, value, out string? error))
            {
                ctx.Output.WriteError(error ?? (name + ": not a 3270 setting."));
                return;
            }
            // The options object is the running server's own, so a new client sees the change at once.
            ctx.Output.WriteLine(name + " " + Value3270(name));
        }

        // Every 3270 setting with its help line and value now.
        private void Write3270Help(ICommandContext ctx)
        {
            KeyValuePair<string, string>[] help = SharedSerialServerOptions.Help3270();
            ctx.Output.WriteLine("3270 terminals on the shared server's telnet port (the same port as the serial port menu):");
            for (int i = 0; i < help.Length; i++)
            {
                ctx.Output.WriteLine("  " + help[i].Key + " " + help[i].Value);
                ctx.Output.WriteLine("      now: " + Value3270(help[i].Key));
            }
        }

        // The value a 3270 setting has now, as its script line writes it.
        private string Value3270(string name)
        {
            SharedSerialServerOptions o = _attach.MuxOptions;
            if (name == SharedSerialServerOptions.Line3270Mode) return o.Block3270Mode == SharedServer3270Mode.Auto ? "auto" : (o.Block3270Mode == SharedServer3270Mode.On ? "on" : "off");
            if (name == SharedSerialServerOptions.Line3270Extended) return o.Accept3270Extended ? "on" : "off";
            if (name == SharedSerialServerOptions.Line3270Wait) return o.TerminalTypeWaitMilliseconds.ToString(CultureInfo.InvariantCulture);
            if (name == SharedSerialServerOptions.Line3270Model) return o.Default3270Model.ToString(CultureInfo.InvariantCulture);
            if (name == SharedSerialServerOptions.Line3270Assign) return o.Assign3270 == SharedServer3270Assign.FirstFree ? "first-free" : "named";
            if (name == SharedSerialServerOptions.Line3270GroupedToAny) return o.Grouped3270ToAnyClient ? "on" : "off";
            if (name == SharedSerialServerOptions.Line3270BusyText) return o.Busy3270Text;
            return string.Empty;
        }

        // Copies the 3270 settings through their own script lines, so nothing is copied that the lines do not carry.
        private static void Copy3270Settings(SharedSerialServerOptions from, SharedSerialServerOptions to)
        {
            System.Collections.Generic.List<string> lines = from.Setting3270Lines();
            for (int i = 0; i < lines.Count; i++)
            {
                int space = lines[i].IndexOf(' ');
                to.TryApply3270Setting(lines[i].Substring(0, space), lines[i].Substring(space + 1), out _);
            }
        }

        /// <summary>List or press the operator keys of a console (REQUEST, END, CANCEL of an IBM 3215 and the like).</summary>
        /// <param name="name">Port name from <c>console.list</c>.</param>
        /// <param name="key">The key's name, or empty to list them.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.key", Description = "Press an operator key of a console, such as the REQUEST key of an IBM 3215: console.key <port> <key>. Without a key: list that console's keys. The window app shows them under the console's tab.", RequiresMachineThread = true)]
        public void Key(
            [Arg(Name = "name", Description = "Port name from console.list, such as 3215-009.", Required = true)] string name,
            [Arg(Name = "key", Description = "The key, such as request. Empty: list the keys.", Required = false)] string? key,
            ICommandContext ctx)
        {
            IMachineConsole? port = ctx.Host is IConsoleHost host ? ResolvePortByName(host.Consoles, name) : null;
            if (port == null)
            {
                ctx.Output.WriteError("No console port named '" + name + "' on the attached machine. Try `console.list`.");
                return;
            }

            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.OperatorPanel.OperatorKey> keys
                = RetroCore.Abstractions.Machines.OperatorPanel.OperatorPanels.ConsoleKeysOf(ctx.Host, port);
            if (string.IsNullOrWhiteSpace(key))
            {
                if (keys.Count == 0) ctx.Output.WriteLine("The console " + port.Name + " has no operator keys.");
                for (int i = 0; i < keys.Count; i++)
                {
                    string? inactive = keys[i].InactiveReason;
                    ctx.Output.WriteLine("  " + keys[i].Name + "  [" + keys[i].Label + "]  " + keys[i].Help + (inactive == null ? string.Empty : "  (no effect now: " + inactive + ")"));
                }

                return;
            }

            for (int i = 0; i < keys.Count; i++)
            {
                if (!string.Equals(keys[i].Name, key.Trim(), System.StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    ctx.Output.WriteLine(keys[i].Press(null));
                }
                catch (System.InvalidOperationException ex)
                {
                    ctx.Output.WriteError(ex.Message);
                }

                return;
            }

            ctx.Output.WriteError("The console " + port.Name + " has no key named '" + key.Trim() + "'. console.key " + port.Name + " lists its keys.");
        }

        /// <summary>Show the named console (or the primary if no name) as a VT100 rendering in the host window. On dual-surface machines this replaces the framebuffer.</summary>
        /// <param name="name">Port name from <c>console.list</c>. Omit for the machine's primary console.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.show", Description = "Render the named console (or the primary) as a VT100 in the host window.")]
        public void Show(
            [Arg(Name = "name", Description = "Port name (e.g. ttya). Omit for the primary console.", Required = false)] string name,
            ICommandContext ctx)
        {
            string? actual = _attach.ShowConsole(string.IsNullOrWhiteSpace(name) ? null : name);
            if (actual == null)
            {
                ctx.Output.WriteError(string.IsNullOrWhiteSpace(name)
                    ? "Cannot show console — attached machine does not implement IConsoleHost."
                    : "No console port named '" + name + "' on the attached machine. Try `console.list`.");
                return;
            }
            if (actual.StartsWith("armed:", System.StringComparison.Ordinal))
            {
                string port = actual.Substring("armed:".Length);
                ctx.Output.WriteLine("Console armed for next attach: " + port + ". Run `machine.start <id>` and the renderer will be shown from frame 1.");
                return;
            }
            ctx.Output.WriteLine("Showing console: " + actual + ".");
        }

        /// <summary>Hide the console renderer and fall back to the machine's native display (framebuffer for graphics machines, blank for console-only).</summary>
        /// <param name="ctx">Cli context.</param>
        [Command("console.hide", Description = "Hide the console renderer and fall back to the native framebuffer.")]
        public void Hide(ICommandContext ctx)
        {
            if (!_attach.HasConsole)
            {
                ctx.Output.WriteLine("No console renderer is currently shown.");
                return;
            }
            _attach.HideConsole();
            ctx.Output.WriteLine("Console hidden. Native display restored.");
        }

        /// <summary>
        /// Print diagnostic counters for every console port — TX history
        /// depth, RX bytes successfully accepted, RX bytes rejected by
        /// back-pressure, drip-feed paste-queue depth. Useful when the
        /// attached guest doesn't echo and you want to confirm your
        /// keystrokes are reaching the chip.
        /// </summary>
        /// <param name="name">Port name to filter to (optional).</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.stats", Description = "Show diagnostic counters (TX history, RX accepted/rejected, paste-queue depth) for each console port.")]
        public void Stats(
            [Arg(Name = "name", Description = "Port name (e.g. ttya). Omit to show every port.", Required = false)] string name,
            ICommandContext ctx)
        {
            System.Collections.Generic.IReadOnlyList<IMachineConsole> consoles = _attach.ListConsoles();
            if (consoles.Count == 0)
            {
                ctx.Output.WriteLine("No console ports — attached machine does not implement IConsoleHost.");
                return;
            }

            bool filtered = !string.IsNullOrWhiteSpace(name);
            int shown = 0;
            for (int i = 0; i < consoles.Count; i++)
            {
                IMachineConsole c = consoles[i];
                if (filtered && !string.Equals(c.Name, name, System.StringComparison.OrdinalIgnoreCase)) continue;

                bool isActive = _attach.CurrentConsole != null && object.ReferenceEquals(_attach.CurrentConsole, c);
                ctx.Output.WriteLine(c.Name + ":");
                ctx.Output.WriteLine("  Kind            " + c.Kind);
                ctx.Output.WriteLine("  Baud rate       " + (c.BaudRate.HasValue ? c.BaudRate.Value.ToString(CultureInfo.InvariantCulture) : "n/a"));
                ctx.Output.WriteLine("  Encoding        " + c.Encoding.WebName);
                ctx.Output.WriteLine("  Can accept RX   " + (c.CanAcceptInput ? "yes" : "no"));
                ctx.Output.WriteLine("  Active surface  " + (isActive ? "yes (currently rendered)" : "no"));

                if (c is HistoryBufferedConsole hist)
                {
                    ctx.Output.WriteLine("  TX emitted      " + hist.TotalBytesEmitted.ToString(CultureInfo.InvariantCulture) + "  (history ring: " + hist.HistoryCount.ToString(CultureInfo.InvariantCulture) + " of " + hist.HistoryCapacity.ToString(CultureInfo.InvariantCulture) + " bytes)");
                    ctx.Output.WriteLine("  RX accepted     " + hist.TotalBytesAccepted.ToString(CultureInfo.InvariantCulture));
                    ctx.Output.WriteLine("  RX rejected     " + hist.TotalBytesRejected.ToString(CultureInfo.InvariantCulture) + "  (back-pressure — FIFO was full)");
                }
                else if (c is IConsoleHistory h)
                {
                    ctx.Output.WriteLine("  History ring    " + h.HistoryCount.ToString(CultureInfo.InvariantCulture) + " of " + h.HistoryCapacity.ToString(CultureInfo.InvariantCulture) + " bytes");
                }

                if (isActive)
                {
                    ctx.Output.WriteLine("  Paste queued    " + _attach.PendingPasteBytes.ToString(CultureInfo.InvariantCulture) + " bytes pending drip-feed");
                }

                shown++;
            }

            if (filtered && shown == 0)
            {
                ctx.Output.WriteError("No console port named '" + name + "'. Try `console.list`.");
            }
        }

        /// <summary>
        /// Queue a literal text string into the active console port.
        /// Mirror of <c>kb.queue</c> on the console side; drip-fed at a
        /// few bytes per frame through <see cref="ConsoleAutoAttach.EnqueuePaste"/>
        /// so the chip's RX FIFO never overflows. Supports the same
        /// <c>\r \n \t \\ \"</c> escape decoding so multi-line scripts
        /// queue correctly.
        /// </summary>
        /// <param name="text">Text to queue.</param>
        /// <param name="ctx">Cli context.</param>
        [Command("console.queue", Description = "Queue a text string into the active console port (drip-fed). Supports \\r \\n \\t \\e (ESC) \\\\ escapes.",
            Aliases = new[] { "console.type" })]
        public void Queue(
            [Arg(Name = "text", Description = "Text to queue. Wrap in quotes if it contains spaces. Embed \\r for ENTER.")] string text,
            ICommandContext ctx)
        {
            if (string.IsNullOrEmpty(text))
            {
                ctx.Output.WriteError("console.queue requires a text argument.");
                return;
            }
            if (!_attach.HasConsole)
            {
                ctx.Output.WriteError("No console is currently shown. Run `console.show [name]` first.");
                return;
            }
            string decoded = DecodeConsoleEscapes(text);
            int queued = _attach.EnqueuePaste(decoded);
            ctx.Output.WriteLine("console.queue: queued " + queued.ToString(CultureInfo.InvariantCulture) + " bytes into the console.");
        }

        /// <summary>
        /// Decode C-style backslash escapes in a console.queue argument. The
        /// CLI parser only handles <c>\"</c> and <c>\\</c> inside quoted
        /// strings; <c>\r</c> / <c>\n</c> / <c>\t</c> arrive here as two
        /// literal characters and need decoding.
        /// </summary>
        private static string DecodeConsoleEscapes(string text)
        {
            if (text.IndexOf('\\') < 0) return text;
            StringBuilder sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length)
                {
                    char next = text[i + 1];
                    switch (next)
                    {
                        case 'r': sb.Append('\r'); i += 2; continue;
                        case 'n': sb.Append('\n'); i += 2; continue;
                        case 't': sb.Append('\t'); i += 2; continue;
                        case '\\': sb.Append('\\'); i += 2; continue;
                        case '"': sb.Append('"'); i += 2; continue;
                        case '0': sb.Append('\0'); i += 2; continue;
                        case 'e': sb.Append('\x1B'); i += 2; continue;
                        default: sb.Append(c); i++; continue;
                    }
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>Paste the host clipboard into the active console port. Drip-fed at a few bytes per frame so the chip's RX FIFO never overflows.</summary>
        /// <param name="ctx">Cli context.</param>
        [Command("console.paste", Description = "Paste the host clipboard into the active console (drip-fed).")]
        public void Paste(ICommandContext ctx)
        {
            if (!_attach.HasConsole)
            {
                ctx.Output.WriteError("No console is currently shown. Run `console.show [name]` first.");
                return;
            }
            if (!_clipboard.HasText)
            {
                ctx.Output.WriteError("Clipboard is empty.");
                return;
            }
            string text = _clipboard.GetText();
            if (string.IsNullOrEmpty(text))
            {
                ctx.Output.WriteError("Clipboard is empty.");
                return;
            }
            int queued = _attach.EnqueuePaste(text);
            ctx.Output.WriteLine("Queued " + queued.ToString(CultureInfo.InvariantCulture) + " bytes for drip-feed into the console.");
        }

        /// <summary>
        /// Copy the active console's retained TX history (the boot log / banner
        /// / recent output) to the host clipboard as a text string. Useful for
        /// capturing PROM banners + POST output for bug reports.
        /// </summary>
        /// <param name="ctx">Cli context.</param>
        [Command("console.copy", Description = "Copy the active console's retained TX history (boot log / banner) to the clipboard.")]
        public void Copy(ICommandContext ctx)
        {
            if (_attach.CurrentConsole is not IConsoleHistory hist || hist.HistoryCount == 0)
            {
                ctx.Output.WriteError(_attach.CurrentConsole == null
                    ? "No console is currently shown. Run `console.show [name]` first."
                    : "Console has no retained history (or is too new — nothing emitted yet).");
                return;
            }

            // Collect printable + structural bytes. Filter binary / control
            // codes so the clipboard text is human-readable; the user can
            // dump the raw history via a different command if they need
            // every byte.
            StringBuilder sb = new StringBuilder(hist.HistoryCount);
            hist.ReplayHistory(b =>
            {
                if (b == 0x0A) sb.Append('\n');
                else if (b == 0x0D) sb.Append('\n');
                else if (b == 0x09) sb.Append('\t');
                else if (b >= 0x20 && b < 0x7F) sb.Append((char)b);
                // Skip everything else (NUL, ESC sequences, 8-bit) — those
                // would make the clipboard text noisy. console.stats reports
                // the raw byte count when needed.
            });

            // Collapse runs of CR/LF to a single newline.
            string text = sb.ToString().Replace("\r\n", "\n").Replace("\n\n\n", "\n\n");
            _clipboard.SetText(text);
            ctx.Output.WriteLine("Copied " + hist.HistoryCount.ToString(CultureInfo.InvariantCulture) + " bytes of console history to clipboard (" + text.Length.ToString(CultureInfo.InvariantCulture) + " printable chars).");
        }
    }
}
