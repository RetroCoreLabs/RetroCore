//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroIO.Network.Ethernet;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Network;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>net.*</c> commands — attach the attached machine's Ethernet controller to a host
    /// backend (pcap = a real adapter) from the CLI, so a launch script / start-*.bat can wire
    /// networking without the whitespace pitfalls of <c>--args</c>.
    /// </summary>
    /// <remarks>
    /// Routes through the same machine-agnostic surface as the generic config: the host
    /// registers the pcap factory (<see cref="EthernetBackends"/>) and the adapter list
    /// (<see cref="MachineOptionValueProviders"/> key <c>"ethernet-adapters"</c>) at startup,
    /// so this module carries no native pcap dependency. Select an adapter BY INDEX from
    /// <c>net.devices</c> to avoid quoting adapter names that contain spaces.
    /// </remarks>
    [CommandModule(Name = "net", Category = CommandCategories.Network, Description = "Ethernet host networking — attach the machine's NIC to the built-in NAT (net.nat) or to a real wire (pcap). Scriptable.")]
    public sealed class NetworkCommandModule
    {
        // ── Constants ──

        /// <summary>The dynamic option source the host fills with the real host adapters.</summary>
        private const string AdapterSourceKey = "ethernet-adapters";

        // ── Fields ──

        /// <summary>The help text of <c>--card</c>, the same on every command here.</summary>
        private const string CardHelp = "Which network card, when the machine has more than one: its number or name from net.status.";

        private readonly IMachineSession? _session;

        // ── Constructors ──

        /// <summary>Parameterless ctor — used by the reflection discoverer when no host session is registered.</summary>
        public NetworkCommandModule()
        {
            _session = null;
        }

        /// <summary>Ctor — injected with the shared machine session.</summary>
        /// <param name="session">Shared machine session whose <c>Current</c> is the attached machine.</param>
        public NetworkCommandModule(IMachineSession session)
        {
            _session = session;
        }

        // ── Public methods (commands) ──

        /// <summary>Lists the host Ethernet adapters available to bind to (numbered).</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("net.devices", Description = "List the host Ethernet adapters available for net.pcap (numbered).")]
        public void Devices(ICommandContext ctx)
        {
            IReadOnlyList<string> adapters = MachineOptionValueProviders.GetValues(AdapterSourceKey);
            if (adapters.Count == 0)
            {
                // The per-system setup steps live with the pcap backend; net.pcap prints them
                // when the adapter cannot be listed or opened.
                ctx.Output.WriteLine("No Ethernet adapters available (is a pcap driver installed, and did the host enable pcap?)."
                    + " Run net.pcap to see what this system needs: Npcap on Windows, setcap cap_net_raw or root on Linux, ChmodBPF on macOS, a devfs rule on FreeBSD.");
                return;
            }

            ctx.Output.WriteLine("Host Ethernet adapters:");
            for (int i = 0; i < adapters.Count; i++)
            {
                ctx.Output.WriteLine("  " + (i + 1) + ": " + adapters[i]);
            }
            ctx.Output.WriteLine("Attach with: net.pcap <number>");
        }

        /// <summary>Attaches the machine's NIC to a host adapter via pcap.</summary>
        /// <param name="adapter">Adapter number (from <c>net.devices</c>), connection name, part of its description, address, or <c>select:</c> and an address prefix; omit for ND-Loopback when it exists, else the first adapter.</param>
        /// <param name="card">The card, by number or name; not needed with one card.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("net.pcap", Description = "Bridge the machine's Ethernet to a real host adapter via pcap. Arg: adapter NUMBER (from net.devices), its connection name (\"ND-Loopback\", \"Ethernet\"), part of its description, its address, or select:<address prefix> (select:192.168.1); omit for ND-Loopback when it exists, else the first adapter. net.status says which adapter was taken and why."
            + " Needs a WIRED adapter (Wi-Fi does not work) and a pcap driver: Npcap on Windows, libpcap plus setcap cap_net_raw or root on Linux, ChmodBPF on macOS, a devfs rule on FreeBSD."
            + " The computer running the emulator cannot reach the guest through the same adapter; use a second adapter, or on Windows the Microsoft KM-TEST Loopback Adapter.")]
        public void Pcap(
            [Arg(Name = "adapter", Description = "Adapter number (from net.devices), connection name, address or select:<prefix>; omit = ND-Loopback when it exists, else the first.", Required = false)] string? adapter,
            [Opt(Name = "card", Description = CardHelp)] string? card,
            ICommandContext ctx)
        {
            if (!TryGetCard(ctx, card, "net.pcap", out EthernetConnection eth))
            {
                return;
            }

            string spec = "pcap";
            if (!string.IsNullOrWhiteSpace(adapter))
            {
                IReadOnlyList<string> adapters = MachineOptionValueProviders.GetValues(AdapterSourceKey);
                string trimmed = adapter!.Trim();
                int index;
                if (int.TryParse(trimmed, out index) && index >= 1 && index <= adapters.Count)
                {
                    spec = "pcap:" + adapters[index - 1];
                }
                else
                {
                    spec = "pcap:" + trimmed;
                }
            }

            IEthernetBackend? backend = EthernetBackends.Create(spec);
            if (backend == null)
            {
                ctx.Output.WriteError("net.pcap: no pcap backend is registered (the host did not enable pcap).");
                return;
            }

            // Close the adapter the previous backend held before attaching the new one.
            eth.Stop();
            eth.SetBackend(backend, spec);
            try
            {
                eth.Start();
            }
            catch (System.Exception ex)
            {
                // Opening the adapter can fail (no admin / Npcap, adapter busy). Report it
                // clearly rather than leaving a half-attached, silent backend. The pcap backend's
                // message already says what THIS host system needs (Npcap, setcap, ChmodBPF or a
                // devfs rule) and what pcap cannot do, so it is printed as it is.
                eth.SetBackend(null);
                ctx.Output.WriteError("net.pcap: could not open '" + spec + "': " + ex.Message);
                return;
            }

            ctx.Output.WriteLine("net: attached '" + spec + "'" + (backend.IsRunning ? " (running)." : " (NOT running — open failed).") + On(eth));
            Remember(ctx, eth, HostNetworkOptions.Pcap, spec == HostNetworkOptions.Pcap ? string.Empty : spec.Substring(HostNetworkOptions.Pcap.Length + 1));
        }

        /// <summary>Attaches the machine's NIC to the built-in NAT.</summary>
        /// <param name="option">Empty, <c>hostloopback=on</c> or <c>hostloopback=off</c>.</param>
        /// <param name="card">The card, by number or name; not needed with one card.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("net.nat", Description = "Put the machine's Ethernet on the built-in NAT: a small network of its own whose router 10.0.2.2 hands out 10.0.2.15 by DHCP,"
            + " answers name lookups at 10.0.2.3 and relays the guest's TCP and UDP to ordinary sockets on this computer. No admin rights, no change to this computer's network settings."
            + " Connections to 10.0.2.2 reach this computer's own 127.0.0.1 ports; hostloopback=off stops that.")]
        public void Nat(
            [Arg(Name = "option", Description = "hostloopback=off keeps the guest away from this computer's own ports; omit (or hostloopback=on) to allow them.", Required = false)] string? option,
            [Opt(Name = "card", Description = CardHelp)] string? card,
            ICommandContext ctx)
        {
            if (!TryGetCard(ctx, card, "net.nat", out EthernetConnection eth))
            {
                return;
            }

            string spec = HostNetworkOptions.Nat;
            if (!string.IsNullOrWhiteSpace(option))
            {
                spec = HostNetworkOptions.Nat + ":" + option!.Trim();
            }

            IEthernetBackend? backend;
            try
            {
                backend = EthernetBackends.Create(spec);
            }
            catch (System.ArgumentException ex)
            {
                ctx.Output.WriteError("net.nat: " + ex.Message);
                return;
            }
            if (backend == null)
            {
                ctx.Output.WriteError("net.nat: no NAT backend is registered (the host did not enable it).");
                return;
            }

            eth.Stop();
            eth.SetBackend(backend, spec);
            eth.Start();
            ctx.Output.WriteLine("net: attached '" + spec + "'" + (backend.IsRunning ? " (running)." : " (NOT running).") + On(eth));
            if (spec == HostNetworkOptions.Nat || option!.Trim().Equals("hostloopback=on", System.StringComparison.OrdinalIgnoreCase))
            {
                Remember(ctx, eth, HostNetworkOptions.Nat, string.Empty);
            }
            else
            {
                // Saved as plain nat it would open this computer's own ports to the guest.
                ctx.Output.WriteLine("The setup has no place for " + option.Trim() + ": put net.nat " + option.Trim() + " in the machine's startup script to have it at every start.");
            }
        }

        /// <summary>Joins the machine's Ethernet to other emulators.</summary>
        /// <param name="spec">tcp:HOST:PORT, listen:PORT, hub:PORT or udp[:GROUP:PORT].</param>
        /// <param name="card">The card, by number or name; not needed with one card.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("net.link", Description = "Join the machine's Ethernet to other emulators (also the old ND-100 emulator and nd100x: same bytes on the wire)."
            + " tcp:HOST:PORT connects to one emulator or hub; listen:PORT waits for one; hub:PORT lets any number connect with tcp: and joins them;"
            + " udp or udp:GROUP:PORT uses multicast on the local network (default 239.3.9.4:3094). The port is 3094 when left out."
            + " On Linux, tap:IFNAME puts it on a TAP interface an admin made once for you.")]
        public void Link(
            [Arg(Name = "spec", Description = "tcp:HOST:PORT, listen:PORT, hub:PORT, udp, udp:GROUP:PORT or tap:IFNAME.", Required = true)] string spec,
            [Opt(Name = "card", Description = CardHelp)] string? card,
            ICommandContext ctx)
        {
            if (!TryGetCard(ctx, card, "net.link", out EthernetConnection eth))
            {
                return;
            }

            string s = HostNetworkOptions.Normalise(spec);
            if (!HostNetworkOptions.IsLink(s))
            {
                ctx.Output.WriteError("net.link: '" + spec + "' is not a link. Use tcp:HOST:PORT, listen:PORT, hub:PORT, udp[:GROUP:PORT] or tap:IFNAME.");
                return;
            }

            IEthernetBackend? backend;
            try
            {
                backend = EthernetBackends.Create(s);
            }
            catch (System.ArgumentException ex)
            {
                ctx.Output.WriteError("net.link: " + ex.Message);
                return;
            }
            if (backend == null)
            {
                ctx.Output.WriteError("net.link: no link backends are registered (the host did not enable them).");
                return;
            }

            eth.Stop();
            eth.SetBackend(backend, s);
            try
            {
                eth.Start();
            }
            catch (System.Exception ex) when (ex is System.Net.Sockets.SocketException || ex is System.InvalidOperationException || ex is System.PlatformNotSupportedException)
            {
                eth.SetBackend(null);
                ctx.Output.WriteError("net.link: could not open '" + s + "': " + ex.Message);
                return;
            }
            ctx.Output.WriteLine("net: attached '" + s + "'" + (backend.IsRunning ? " (running)." : " (NOT running).") + On(eth));
            Remember(ctx, eth, s, string.Empty);
        }

        /// <summary>Adds, removes or lists port forwards of the built-in NAT.</summary>
        /// <param name="text">add RULE, remove RULE, list, or a bare RULE (the same as add).</param>
        /// <param name="card">The card, by number or name; not needed with one card.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("net.forward", Description = "Forward ports of this computer to the guest on the built-in NAT (net.nat first). Rules can be added and removed while the machine runs."
            + " A rule is PROTOCOL:[LISTEN:]HOSTPORT[-LAST]:[GUEST:]GUESTPORT, or the same with spaces: tcp:2323:23 (or tcp 2323 23) sends host port 2323 to the guest's port 23;"
            + " tcp:127.0.0.1:2323:23 listens on this computer only (without an address the rule listens on every address, so other computers on the network reach the guest too);"
            + " tcp:8080:10.0.2.16:80 names the guest; udp:5353:53 is UDP; tcp:6000-6009:6000 forwards a range."
            + " net.forward add RULE, net.forward remove RULE, net.forward list. In an .ini startup script: net.forward tcp 2323 23.")]
        public void Forward(
            [Arg(Name = "rule", Description = "add RULE, remove RULE, list, or a RULE to add, e.g. tcp 2323 23.", Required = false, Rest = true)] string? text,
            [Opt(Name = "card", Description = CardHelp)] string? card,
            ICommandContext ctx)
        {
            if (!TryGetCard(ctx, card, "net.forward", out EthernetConnection eth))
            {
                return;
            }
            IEthernetPortForwarding? forwards = eth.Backend as IEthernetPortForwarding;
            if (forwards == null)
            {
                ctx.Output.WriteError("net.forward: the machine is not on the built-in NAT; run net.nat first.");
                return;
            }

            string t = (text ?? string.Empty).Trim();
            int space = t.IndexOf(' ');
            string verb = (space < 0 ? t : t.Substring(0, space)).ToLowerInvariant();
            string rule = space < 0 ? string.Empty : t.Substring(space + 1).Trim();
            if (verb.Length == 0 || verb == "list")
            {
                string[] lines = forwards.DescribeForwards();
                if (lines.Length == 0)
                {
                    ctx.Output.WriteLine("net.forward: no port forwards.");
                }
                for (int i = 0; i < lines.Length; i++)
                {
                    ctx.Output.WriteLine("  " + lines[i]);
                }
                return;
            }
            bool remove = verb == "remove" || verb == "del" || verb == "delete";
            if (verb != "add" && !remove)
            {
                // A bare rule, the .ini spelling: net.forward tcp 2323 23.
                rule = t;
            }
            if (rule.Length == 0)
            {
                ctx.Output.WriteError("net.forward: " + verb + " needs a rule, for example tcp:2323:23.");
                return;
            }
            string message;
            bool done = remove ? forwards.RemoveForward(rule, out message) : forwards.AddForward(rule, out message);
            if (!done)
            {
                ctx.Output.WriteError("net.forward: " + message);
                return;
            }
            ctx.Output.WriteLine("net.forward: " + (remove ? "removed " : "added ") + message);
        }

        /// <summary>Detaches host networking (frames are dropped).</summary>
        /// <param name="card">The card, by number or name; not needed with one card.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("net.off", Description = "Detach host networking from the machine's network card, or from the one named with --card (transmits dropped).")]
        public void Off(
            [Opt(Name = "card", Description = CardHelp)] string? card,
            ICommandContext ctx)
        {
            if (!TryGetCard(ctx, card, "net.off", out EthernetConnection eth))
            {
                return;
            }
            eth.Stop();
            eth.SetBackend(null);
            ctx.Output.WriteLine("net: detached (no host networking)." + On(eth));
            Remember(ctx, eth, HostNetworkOptions.None, string.Empty);
        }

        /// <summary>Shows the current networking state for the attached machine.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("net.status", Description = "Show the machine's network cards and what each is connected to.")]
        public void Status(ICommandContext ctx)
        {
            if (!TryGetEthernet(ctx, out EthernetManager eth))
            {
                return;
            }

            IReadOnlyList<EthernetConnection> cards = eth.Cards;
            if (cards.Count < 2)
            {
                DescribeCard(ctx, eth.First, "net: controllers=" + cards.Count + ", ");
                return;
            }

            // Several cards: each has its own connection, so each gets its own lines.
            ctx.Output.WriteLine("net: controllers=" + cards.Count);
            for (int i = 0; i < cards.Count; i++)
            {
                DescribeCard(ctx, cards[i], "card " + (i + 1) + ": ");
            }
        }

        // ── Private methods ──

        // The network is part of the running settings, which machine.setup.save puts in the setup. The
        // setup has one network for all cards without settings of their own.
        private void Remember(ICommandContext ctx, EthernetConnection card, string net, string device)
        {
            card.RememberSetting(net, device);
            if (_session?.Current is not MachineBase machine || !HostNetworkOptions.HasNetOption(machine))
            {
                return;
            }
            EthernetConnection? kept = machine.Ethernet.CardOfTheSetup;
            bool isKept = kept != null && (ReferenceEquals(kept, card) || (machine.Ethernet.SettingsCard.Length == 0 && card.OwnSettings == null));
            ctx.Output.WriteLine(isKept
                ? "machine.setup.save keeps this network in the setup."
                : "machine.setup.save does not keep the network of this one card.");
        }

        /// <summary>
        /// Finds the card a command is for: the one named with <c>--card</c>, or the machine's only
        /// one. Says what is wrong when that is not clear.
        /// </summary>
        private bool TryGetCard(ICommandContext ctx, string? card, string command, out EthernetConnection connection)
        {
            connection = null!;
            if (!TryGetEthernet(ctx, out EthernetManager eth))
            {
                return false;
            }
            if (!eth.TryFind(card, out connection, out string problem))
            {
                ctx.Output.WriteError(command + ": " + problem);
                return false;
            }
            return true;
        }

        /// <summary>Names the card at the end of an answer: which one, or that there is none yet.</summary>
        private static string On(EthernetConnection connection)
        {
            return connection.Controller == null
                ? " The machine has no network card; the first one put in gets this."
                : " Card: " + connection.Name + ".";
        }

        /// <summary>Prints one card's connection: the backend, the counters and a hint when nothing moves.</summary>
        private static void DescribeCard(ICommandContext ctx, EthernetConnection eth, string head)
        {
            string backend = eth.Backend == null ? "none" : (eth.Backend.IsRunning ? "running" : "stopped");
            ctx.Output.WriteLine(head + "backend=" + backend + (eth.Spec.Length == 0 ? string.Empty : " (" + eth.Spec + ")")
                + ", tx=" + eth.TxFrames + " rx=" + eth.RxFrames);
            if (eth.HostNetworkProblem != null)
            {
                ctx.Output.WriteLine("  " + eth.HostNetworkProblem);
            }
            if (eth.Controller != null)
            {
                ctx.Output.WriteLine("  nic: " + eth.Name);
            }
            if (eth.RuntFramesPadded > 0)
            {
                ctx.Output.WriteLine("  padded to 60 bytes: " + eth.RuntFramesPadded
                    + " short frames (a software adapter such as a loopback adapter; a real wire pads these).");
            }
            // The backend's own counters: what it dropped on purpose and why, so a drop is never
            // mistaken for a broken link.
            IEthernetBackendStatus? status = eth.Backend as IEthernetBackendStatus;
            if (status != null)
            {
                string[] lines = status.DescribeStatus();
                for (int i = 0; i < lines.Length; i++)
                {
                    ctx.Output.WriteLine("  " + lines[i]);
                }
            }
            // Quick read of where a "no traffic" problem is: tx=0 => the guest NIC isn't
            // transmitting (OS not up / le0 not configured); tx>0 rx=0 => the host wire isn't
            // returning frames (often Hyper-V vSwitch MAC filtering — enable MAC spoofing, or
            // bridge the physical adapter).
            if (eth.Backend != null && eth.TxFrames == 0)
            {
                ctx.Output.WriteLine("  hint: tx=0 — the guest hasn't transmitted yet (boot to where it brings up networking).");
            }
            else if (eth.Backend != null && eth.RxFrames == 0)
            {
                ctx.Output.WriteLine("  hint: tx>0 rx=0 — frames go out but nothing comes back. On a Hyper-V vSwitch this is usually MAC filtering; enable MAC spoofing or bridge the physical NIC.");
            }
        }

        /// <summary>Resolves the attached machine's <see cref="EthernetManager"/>, or reports no machine.</summary>
        private bool TryGetEthernet(ICommandContext ctx, out EthernetManager eth)
        {
            MachineBase? machine = _session?.Current as MachineBase;
            if (machine == null)
            {
                eth = null!;
                ctx.Output.WriteError("No machine attached.");
                return false;
            }
            eth = machine.Ethernet;
            return true;
        }
    }
}
