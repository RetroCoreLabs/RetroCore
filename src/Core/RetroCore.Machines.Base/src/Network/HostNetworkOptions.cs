//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base.Network
{
    /// <summary>
    /// The names, values and help text of the host networking options every machine with an
    /// Ethernet card declares (<c>net</c> and <c>net-device</c>), and the one place they are
    /// read from a command line.
    /// </summary>
    /// <remarks>
    /// Each machine declares its own <c>[MachineOption]</c> entries (each names its own card in
    /// the description), but the spelling, the accepted values and the meaning must be the same
    /// everywhere, or one .ini line would mean different things on two machines. A machine reads
    /// the options with <see cref="TryRead"/> and applies them with
    /// <see cref="EthernetManager.ApplyHostNetworking"/>.
    /// </remarks>
    public static class HostNetworkOptions
    {
        // ── Constants ──

        /// <summary>
        /// Option name: which host network the card is wired to.
        /// </summary>
        public const string Net = "net";

        /// <summary>
        /// Option name: the host adapter pcap binds to.
        /// </summary>
        public const string NetDevice = "net-device";

        /// <summary>
        /// Option name: the port forwards of the built-in NAT, one rule per value
        /// (<see cref="PortForwardOptions"/>).
        /// </summary>
        public const string NetForward = "net-forward";

        /// <summary>
        /// Option name: which network card the other network options are for, on a machine that can
        /// have several (<see cref="EthernetManager.SettingsCard"/>).
        /// </summary>
        public const string NetCard = "net-card";

        /// <summary>
        /// The help text of the <c>net-card</c> option, the same on every machine.
        /// </summary>
        public const string NetCardHelp =
            "Which network card net, net-device and net-forward are for, when the machine has more than one: its number (1 is the first) or its name, as net.status shows them."
            + " Not needed with one card. Empty with several: nat, pcap, tcp: and udp give each card its own connection; listen, hub, tap: and port forwards need the card named."
            + " Other cards get their network in an .ini startup script: net.nat --card=2.";

        /// <summary>
        /// The help text of the <c>net-forward</c> option, the same on every machine.
        /// </summary>
        public const string NetForwardHelp =
            "With net=nat, ports of this computer forwarded to the guest, one rule per row: protocol (tcp or udp), the address of this computer to listen on"
            + " (all addresses by default; 127.0.0.1 for this computer only), the host port (or a range FIRST-LAST, at most 256 ports), the guest's address"
            + " (empty = the first guest the NAT sees) and the guest's port. Saved with the machine's setup and opened again each time the machine starts;"
            + " a port that cannot be opened (in use, or below 1024 without the right) stops the start and says which."
            + " On the command line: --net-forward=tcp:2323:23 (repeat it for more rules; the full form is tcp:0.0.0.0:2323:10.0.2.15:23)."
            + " In an .ini startup script: net.forward tcp 2323 23 (net.forward list shows the rules and whether each is listening).";

        /// <summary>
        /// The <c>net</c> value for no host network (transmits dropped).
        /// </summary>
        public const string None = "none";

        /// <summary>
        /// The <c>net</c> value for a real host adapter through pcap.
        /// </summary>
        public const string Pcap = "pcap";

        /// <summary>
        /// The <c>net</c> value for the built-in NAT: a small network of the guest's own whose
        /// router relays its TCP and UDP to ordinary host sockets (no admin rights, no change to
        /// the host's network settings). src/docs/architecture/host-networking-design.md
        /// section 7.
        /// </summary>
        public const string Nat = "nat";

        /// <summary>
        /// Every accepted <c>net</c> value, in the form a <c>[MachineOption]</c> Values list takes.
        /// </summary>
        public const string NetValues = None + "|" + Nat + "|" + Pcap + "|" + Udp + "|" + Listen + "|" + Hub;

        /// <summary>
        /// The <c>net</c> value for a link to other emulators by UDP multicast on the local
        /// network (<c>udp</c>, or <c>udp:GROUP:PORT</c>; default 239.3.9.4 port 3094). Same bytes
        /// as the old ND-100 code and nd100x: host-networking-design.md section 12.
        /// </summary>
        public const string Udp = "udp";

        /// <summary>
        /// The <c>net</c> value for a TCP link that waits for one other emulator
        /// (<c>listen</c>, or <c>listen:PORT</c>; default port 3094).
        /// </summary>
        public const string Listen = "listen";

        /// <summary>
        /// The <c>net</c> value for a TCP hub that many emulators connect to
        /// (<c>hub</c>, or <c>hub:PORT</c>; default port 3094).
        /// </summary>
        public const string Hub = "hub";

        /// <summary>
        /// The start of a <c>net</c> value that connects to another emulator, or to a hub:
        /// <c>tcp:HOST</c> or <c>tcp:HOST:PORT</c>.
        /// </summary>
        public const string TcpPrefix = "tcp:";

        /// <summary>
        /// The start of a <c>net</c> value for a Linux TAP interface that an admin made once for
        /// this user: <c>tap:IFNAME</c>. RetroCore only opens it (host-networking-design.md 5.1).
        /// </summary>
        public const string TapPrefix = "tap:";

        /// <summary>
        /// The part of the <c>net</c> help every machine shares: what nat does, and what pcap
        /// needs and cannot do. (The name is older than the nat value; every machine's net
        /// option appends this text, so the nat line lives here too.)
        /// </summary>
        public const string PcapHelp =
            " nat = the built-in router: the guest gets 10.0.2.15 by DHCP, the gateway 10.0.2.2 (which also reaches this computer's own 127.0.0.1 ports), name server 10.0.2.3;"
            + " no admin rights and no host settings needed. In an .ini startup script: net.nat (net.nat hostloopback=off keeps the guest away from this computer's own ports)."
            + " pcap needs a pcap driver (Npcap on Windows; libpcap plus setcap cap_net_raw or root on Linux; ChmodBPF on macOS; a devfs rule on FreeBSD)"
            + " and a WIRED adapter - Wi-Fi does not work. The computer running the emulator cannot reach the guest through the same adapter;"
            + " use a second adapter, or on Windows the Microsoft KM-TEST Loopback Adapter. In an .ini startup script: net.devices, then net.pcap NUMBER."
            + " Links to other emulators (also the old ND-100 emulator and nd100x, same bytes): tcp:HOST:PORT connects to one, listen:PORT waits for one,"
            + " hub:PORT joins any number that connect with tcp:, udp or udp:GROUP:PORT uses multicast on the local network (default 239.3.9.4:3094); the port is 3094 when left out."
            + " In an .ini startup script: net.link tcp:HOST:PORT (or listen:PORT, hub:PORT, udp)."
            + " Linux only: tap:IFNAME uses a TAP interface an admin made once (sudo ip tuntap add dev IFNAME mode tap user $USER, then give it an address and set it up),"
            + " so this computer reaches the guest directly; in an .ini startup script: net.link tap:IFNAME."
            + " With nat, host ports can be forwarded to the guest: in an .ini startup script, after net.nat, net.forward tcp 2323 23"
            + " (host port 2323 to the guest's port 23, on every address; tcp:127.0.0.1:2323:23 for this computer only, udp for UDP).";

        // ── Public methods ──

        /// <summary>
        /// Puts a <c>net</c> value in the form the code compares: trimmed and lower-cased, except
        /// the interface name of a <c>tap:</c> value, since Linux interface names are case-sensitive.
        /// </summary>
        /// <param name="value">The value as given; null reads as empty.</param>
        /// <returns>The value to compare and pass on.</returns>
        public static string Normalise(string? value)
        {
            string trimmed = (value ?? string.Empty).Trim();
            string lower = trimmed.ToLowerInvariant();
            if (lower.StartsWith(TapPrefix, StringComparison.Ordinal))
            {
                return TapPrefix + trimmed.Substring(TapPrefix.Length).Trim();
            }
            return lower;
        }

        /// <summary>
        /// Tells whether a <c>net</c> value is a link to other emulators (TCP link, hub or UDP
        /// multicast), with or without its <c>:...</c> part.
        /// </summary>
        /// <param name="net">The lower-cased value.</param>
        /// <returns><c>true</c> for <c>tcp:</c>, <c>listen</c>, <c>hub</c> and <c>udp</c> values.</returns>
        public static bool IsLink(string net)
        {
            if (string.IsNullOrEmpty(net))
            {
                return false;
            }
            return net.StartsWith(TcpPrefix, StringComparison.Ordinal) || net.StartsWith(TapPrefix, StringComparison.Ordinal)
                || HasName(net, Listen) || HasName(net, "tcp-listen") || HasName(net, Hub) || HasName(net, Udp) || HasName(net, "udp-mcast");
        }

        /// <summary>
        /// Reads one command-line argument if it is <c>--net=</c> or <c>--net-device=</c>.
        /// </summary>
        /// <param name="arg">
        /// The argument.
        /// </param>
        /// <param name="mode">
        /// Set to the lower-cased <c>net</c> value when <paramref name="arg"/> is <c>--net=</c>.
        /// </param>
        /// <param name="device">
        /// Set to the <c>net-device</c> value when <paramref name="arg"/> is <c>--net-device=</c>.
        /// </param>
        /// <returns>
        /// <c>true</c> when the argument was one of the two options.
        /// </returns>
        public static bool TryRead(string arg, ref string mode, ref string device)
        {
            if (arg == null)
            {
                return false;
            }
            if (arg.StartsWith("--" + Net + "=", StringComparison.OrdinalIgnoreCase))
            {
                mode = Normalise(arg.Substring(Net.Length + 3));
                return true;
            }
            if (arg.StartsWith("--" + NetDevice + "=", StringComparison.OrdinalIgnoreCase))
            {
                device = arg.Substring(NetDevice.Length + 3).Trim();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Reads <c>--net=</c> and <c>--net-device=</c> from a whole argument list, for a machine
        /// that applies them once with <see cref="EthernetManager.ApplyHostNetworking"/> after the
        /// loop. A later argument wins over an earlier one.
        /// </summary>
        /// <param name="args">
        /// The arguments; null reads as none.
        /// </param>
        /// <param name="mode">
        /// The lower-cased <c>net</c> value, or empty when it was not given.
        /// </param>
        /// <param name="device">
        /// The <c>net-device</c> value, or empty when it was not given.
        /// </param>
        /// <returns>
        /// <c>true</c> when either option was in the list.
        /// </returns>
        public static bool TryReadAll(string[]? args, out string mode, out string device)
        {
            mode = string.Empty;
            device = string.Empty;
            if (args == null)
            {
                return false;
            }
            bool seen = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (TryRead(args[i], ref mode, ref device))
                {
                    seen = true;
                }
            }
            return seen;
        }

        /// <summary>
        /// Reads one command-line argument if it is <c>--net-card=</c>.
        /// </summary>
        /// <param name="arg">The argument.</param>
        /// <param name="ethernet">The machine's cards; <see cref="EthernetManager.SettingsCard"/> is set.</param>
        /// <returns><c>true</c> when the argument was that option.</returns>
        public static bool TryReadCard(string arg, EthernetManager ethernet)
        {
            ArgumentNullException.ThrowIfNull(ethernet);
            if (arg == null || !arg.StartsWith("--" + NetCard + "=", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            ethernet.SettingsCard = arg.Substring(NetCard.Length + 3).Trim();
            return true;
        }

        /// <summary>
        /// Tells whether a <c>net</c> value names something only one card can have: a port of this
        /// computer to listen on, or a TAP interface.
        /// </summary>
        /// <param name="net">The value, as <see cref="Normalise"/> gives it.</param>
        /// <returns><c>true</c> for <c>listen</c>, <c>hub</c> and <c>tap:</c> values.</returns>
        public static bool IsForOneCard(string net)
        {
            return HasName(net, Listen) || HasName(net, "tcp-listen") || HasName(net, Hub)
                || net.StartsWith(TapPrefix, StringComparison.Ordinal);
        }

        // ── Private methods ──

        private static bool HasName(string net, string name)
        {
            return net == name || net.StartsWith(name + ":", StringComparison.Ordinal);
        }
    }
}
