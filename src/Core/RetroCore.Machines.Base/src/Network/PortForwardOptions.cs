//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

using RetroCore.Abstractions.Machines;

using RetroIO.Network.Ethernet;
using RetroIO.Network.Nat;

namespace RetroCore.Machines.Base.Network
{
    /// <summary>
    /// Reads the <c>net-forward</c> option (<see cref="HostNetworkOptions.NetForward"/>) from a
    /// machine's arguments and puts its rules on the attached backend, through the same
    /// <see cref="IEthernetPortForwarding"/> the <c>net.forward</c> command uses.
    /// </summary>
    /// <remarks>
    /// <para>Every machine with an Ethernet card calls <see cref="Apply"/> after it applied
    /// <c>net</c> / <c>net-device</c>, so the rules saved with a setup are listening each time the
    /// machine is built (host-networking-design.md section 7.15; the settings window's table is
    /// <see cref="MachineOptionKind.PortForwards"/>).</para>
    /// <para>Every rule is read by the NAT's own reader, <see cref="NatPortForward.TryParse"/>: the
    /// settings window's table, the option check and <see cref="Apply"/> all come here, so there is
    /// one reader and one set of error messages.</para>
    /// <para>The saved list is the truth: a rule on the backend that is not in the list is removed,
    /// and a rule in the list that is not on the backend is added. Rules that are on both are left
    /// alone, so applying the same arguments again (a setting changed while the machine runs) does
    /// not close and reopen a port that is in use.</para>
    /// </remarks>
    public static class PortForwardOptions
    {
        // ── Public methods ──

        /// <summary>
        /// Reads a list of rules, one per line (the way a repeatable option holds its values) or
        /// separated by <c>;</c>. Empty lines are skipped.
        /// </summary>
        /// <param name="text">The list.</param>
        /// <param name="rules">The rules read, in order; those before a bad one when it fails.</param>
        /// <param name="error">Why a rule could not be read, or empty.</param>
        /// <returns><c>true</c> when every rule was read.</returns>
        public static bool TryParseList(string? text, out List<NatPortForward> rules, out string error)
        {
            rules = new List<NatPortForward>();
            error = string.Empty;
            string[] lines = (text ?? string.Empty).Split(new[] { '\n', ';' });
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }
                if (!NatPortForward.TryParse(line, out NatPortForward? rule, out error))
                {
                    return false;
                }
                rules.Add(rule!);
            }
            return true;
        }

        /// <summary>
        /// Writes the fields of a table row as rule text, for <see cref="NatPortForward.TryParse"/> to
        /// read and check. Nothing is checked here.
        /// </summary>
        /// <param name="protocol"><see cref="PortForwardChoices.Tcp"/> or <see cref="PortForwardChoices.Udp"/>.</param>
        /// <param name="listenAddress">The address to listen on; empty for every address.</param>
        /// <param name="hostPort">The host port; 0 when the field is empty.</param>
        /// <param name="hostPortLast">The last host port of a range; 0 (or the host port) for one port.</param>
        /// <param name="guestAddress">The guest's address; empty for the guest the NAT knows.</param>
        /// <param name="guestPort">The guest's port; 0 when the field is empty.</param>
        /// <returns>The rule as text, such as <c>tcp:0.0.0.0:2323:23</c>.</returns>
        public static string Compose(string protocol, string listenAddress, int hostPort, int hostPortLast, string guestAddress, int guestPort)
        {
            string listen = string.IsNullOrWhiteSpace(listenAddress) ? PortForwardChoices.AllAddresses : listenAddress.Trim();
            string ports = hostPortLast <= 0 || hostPortLast == hostPort
                ? hostPort.ToString(CultureInfo.InvariantCulture)
                : hostPort.ToString(CultureInfo.InvariantCulture) + "-" + hostPortLast.ToString(CultureInfo.InvariantCulture);
            string guest = string.IsNullOrWhiteSpace(guestAddress) ? string.Empty : guestAddress.Trim() + ":";
            return (protocol ?? string.Empty).Trim().ToLowerInvariant() + ":" + listen + ":" + ports + ":" + guest
                + guestPort.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Gives a rule's protocol as a table shows it.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns><see cref="PortForwardChoices.Tcp"/> or <see cref="PortForwardChoices.Udp"/>.</returns>
        public static string ProtocolText(NatPortForward rule)
        {
            if (rule == null) throw new ArgumentNullException(nameof(rule));
            return rule.Protocol == NatForwardProtocol.Udp ? PortForwardChoices.Udp : PortForwardChoices.Tcp;
        }

        /// <summary>
        /// Gives a rule's guest address as a table shows it.
        /// </summary>
        /// <param name="rule">The rule.</param>
        /// <returns>The address in dotted form, or empty for the guest the NAT knows.</returns>
        public static string GuestText(NatPortForward rule)
        {
            if (rule == null) throw new ArgumentNullException(nameof(rule));
            return rule.GuestAddress == 0 ? string.Empty : NatPacket.Dotted(rule.GuestAddress);
        }

        /// <summary>
        /// Reads one argument if it is <c>--net-forward=</c>.
        /// </summary>
        /// <param name="arg">The argument.</param>
        /// <param name="rules">Gets each rule of the value (several may be separated by <c>;</c>).</param>
        /// <returns><c>true</c> when the argument was <c>--net-forward=</c>.</returns>
        /// <exception cref="ArgumentException">A rule cannot be read; the message says why.</exception>
        public static bool TryRead(string arg, List<NatPortForward> rules)
        {
            if (rules == null) throw new ArgumentNullException(nameof(rules));
            string prefix = "--" + HostNetworkOptions.NetForward + "=";
            if (arg == null || !arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!TryParseList(arg.Substring(prefix.Length), out List<NatPortForward> read, out string error))
            {
                throw new ArgumentException(HostNetworkOptions.NetForward + ": " + error, nameof(arg));
            }
            rules.AddRange(read);
            return true;
        }

        /// <summary>
        /// Puts the <c>net-forward</c> rules of an argument list on the backend of
        /// <paramref name="ethernet"/>. Does nothing when the list names neither <c>net</c> nor
        /// <c>net-forward</c>, so a call with other settings only leaves the rules as they are.
        /// </summary>
        /// <param name="ethernet">The machine's Ethernet manager, after <c>net</c> was applied.</param>
        /// <param name="args">The machine's arguments; null reads as none.</param>
        /// <exception cref="ArgumentException">
        /// A rule cannot be read; there are rules but the backend cannot forward (the machine is
        /// not on <c>net=nat</c>); or the backend refused a rule (a port in use, two rules on the
        /// same port). The message names the rule and the reason.
        /// </exception>
        public static void Apply(EthernetManager ethernet, string[]? args)
        {
            if (ethernet == null) throw new ArgumentNullException(nameof(ethernet));
            if (args == null)
            {
                return;
            }

            List<NatPortForward> wanted = new List<NatPortForward>();
            bool netSeen = false;
            bool forwardSeen = false;
            string netPrefix = "--" + HostNetworkOptions.Net + "=";
            for (int i = 0; i < args.Length; i++)
            {
                if (TryRead(args[i], wanted))
                {
                    forwardSeen = true;
                }
                else if (args[i] != null && args[i].StartsWith(netPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    netSeen = true;
                }
            }
            if (!netSeen && !forwardSeen)
            {
                return;
            }

            bool machineCard = false;
            for (int i = 0; i < ethernet.Cards.Count; i++)
            {
                machineCard |= ethernet.Cards[i].OwnSettings == null;
            }
            if (ethernet.Cards.Count > 0 && !machineCard)
            {
                // Every card has its own network settings, its port forwards with them.
                return;
            }

            if (wanted.Count == 0 && ethernet.SettingsCard.Length == 0 && ethernet.Cards.Count > 1)
            {
                // Several cards and none named: no card can have a rule from here, so none to take out.
                return;
            }

            EthernetConnection card = ethernet.CardOfSettings(HostNetworkOptions.NetForward);
            if (card.OwnSettings == null)
            {
                ApplyTo(card, wanted, nameof(args));
            }
        }

        /// <summary>
        /// Makes the port forwards on one card's connection the ones of a list.
        /// </summary>
        /// <param name="connection">
        /// The card's connection.
        /// </param>
        /// <param name="list">
        /// The rules, joined by <c>;</c> or one on each line; empty for none.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when a rule does not read, its port cannot be opened, or the card is not on the
        /// built-in NAT.
        /// </exception>
        public static void ApplyTo(EthernetConnection connection, string list)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (!TryParseList(list, out List<NatPortForward> wanted, out string error))
            {
                throw new ArgumentException(HostNetworkOptions.NetForward + ": " + error, nameof(list));
            }
            ApplyTo(connection, wanted, nameof(list));
        }

        /// <summary>
        /// Whether two lists hold the same rules, in any order and in the short or the full form.
        /// </summary>
        /// <param name="first">
        /// A list as <see cref="TryParseList"/> reads it.
        /// </param>
        /// <param name="second">
        /// The other list.
        /// </param>
        /// <returns>
        /// <c>false</c> when they differ, or when a rule of either cannot be read.
        /// </returns>
        public static bool SameRules(string? first, string? second)
        {
            if (!TryParseList(first, out List<NatPortForward> a, out _) || !TryParseList(second, out List<NatPortForward> b, out _) || a.Count != b.Count)
            {
                return false;
            }
            for (int i = 0; i < a.Count; i++)
            {
                if (IndexOf(b, a[i].ToString()) < 0) return false;
            }
            return true;
        }

        // ── Private methods ──

        // Makes the port forwards on a connection's backend the ones wanted.
        private static void ApplyTo(EthernetConnection connection, List<NatPortForward> wanted, string argument)
        {
            IEthernetPortForwarding? forwards = connection.Backend as IEthernetPortForwarding;
            if (forwards == null)
            {
                if (wanted.Count > 0)
                {
                    throw new ArgumentException(
                        HostNetworkOptions.NetForward + ": port forwards need the built-in NAT (net=nat); this machine's network cannot forward ports. First rule: "
                        + wanted[0] + ".",
                        argument);
                }
                return;
            }

            // The rules on the backend now, in the full form, to compare with the list.
            string[] present = forwards.GetForwards();
            string[] presentText = new string[present.Length];
            for (int i = 0; i < present.Length; i++)
            {
                presentText[i] = NatPortForward.TryParse(present[i], out NatPortForward? rule, out _) ? rule!.ToString() : present[i];
            }

            // Remove first, so a rule moved to another guest port can take its host port again.
            for (int i = 0; i < presentText.Length; i++)
            {
                if (IndexOf(wanted, presentText[i]) < 0 && !forwards.RemoveForward(present[i], out string message))
                {
                    throw new ArgumentException(HostNetworkOptions.NetForward + ": could not remove " + present[i] + ": " + message, argument);
                }
            }
            for (int i = 0; i < wanted.Count; i++)
            {
                string text = wanted[i].ToString();
                if (Array.IndexOf(presentText, text) >= 0)
                {
                    continue;
                }
                if (!forwards.AddForward(text, out string message))
                {
                    throw new ArgumentException(HostNetworkOptions.NetForward + ": " + text + ": " + message, argument);
                }
            }
        }

        private static int IndexOf(List<NatPortForward> rules, string text)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i].ToString() == text)
                {
                    return i;
                }
            }
            return -1;
        }
    }

    /// <summary>
    /// The check of one <c>net-forward</c> value, named by every machine's option
    /// (<see cref="MachineOptionAttribute.ValueCheck"/>): the NAT's reader, so the settings window
    /// refuses a rule with the same words the NAT would use.
    /// </summary>
    public sealed class PortForwardRuleCheck : IMachineOptionValueCheck
    {
        /// <inheritdoc/>
        public bool Check(string value, out string error)
        {
            return NatPortForward.TryParse(value, out _, out error);
        }
    }
}
