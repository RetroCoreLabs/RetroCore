//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Network;

using NUnit.Framework;

using RetroIO.Network.Ethernet;
using RetroIO.Network.Nat;

namespace RetroCore.Machines.Base.Tests.Network
{
    /// <summary>
    /// The <c>net-forward</c> option every machine applies after <c>net</c>: the saved rules go on
    /// the backend through <see cref="IEthernetPortForwarding"/>, the same path as the
    /// <c>net.forward</c> command; the saved list is the truth, and a rule already there is left
    /// alone.
    /// </summary>
    [TestFixture]
    public class PortForwardOptionsTests
    {
        /// <summary>
        /// The rules of the arguments are added to the backend, in the full form.
        /// </summary>
        [Test]
        public void Apply_AddsEveryRule()
        {
            EthernetManager mgr = new EthernetManager();
            RecordingForwards nat = new RecordingForwards();
            mgr.SetBackend(nat);

            PortForwardOptions.Apply(mgr, new[] { "--ttyb=terminal", "--net-forward=tcp:2323:23", "--net-forward=udp:127.0.0.1:5353:53;tcp 2121 21" });

            Assert.That(nat.Calls, Is.EqualTo(new[] { "add tcp:0.0.0.0:2323:23", "add udp:127.0.0.1:5353:53", "add tcp:0.0.0.0:2121:21" }));
            Assert.That(nat.Rules.Count, Is.EqualTo(3));
        }

        /// <summary>
        /// Applying the same arguments again changes nothing (no port is closed and opened again);
        /// a new list removes the rules it does not hold and adds the new ones.
        /// </summary>
        [Test]
        public void Apply_Again_KeepsWhatIsThere_AndFollowsANewList()
        {
            EthernetManager mgr = new EthernetManager();
            RecordingForwards nat = new RecordingForwards();
            mgr.SetBackend(nat);
            string[] args = { "--net-forward=tcp:2323:23", "--net-forward=tcp:2121:21" };
            PortForwardOptions.Apply(mgr, args);
            nat.Calls.Clear();

            PortForwardOptions.Apply(mgr, args);
            Assert.That(nat.Calls, Is.Empty, "nothing changed");

            PortForwardOptions.Apply(mgr, new[] { "--net-forward=tcp:0.0.0.0:2121:21", "--net-forward=tcp:8080:80" });
            Assert.That(nat.Calls, Is.EqualTo(new[] { "remove tcp:0.0.0.0:2323:23", "add tcp:0.0.0.0:8080:80" }));
        }

        /// <summary>
        /// A <c>net</c> setting with no forwards clears the rules; arguments that name neither
        /// leave them as they are.
        /// </summary>
        [Test]
        public void Apply_NetWithoutForwardsClears_OtherSettingsLeaveTheRules()
        {
            EthernetManager mgr = new EthernetManager();
            RecordingForwards nat = new RecordingForwards();
            mgr.SetBackend(nat);
            PortForwardOptions.Apply(mgr, new[] { "--net-forward=tcp:2323:23" });

            PortForwardOptions.Apply(mgr, new[] { "--ttyb=printer" });
            Assert.That(nat.Rules.Count, Is.EqualTo(1), "a call with other settings only keeps the rules");

            PortForwardOptions.Apply(mgr, new[] { "--net=nat" });
            Assert.That(nat.Rules, Is.Empty, "the saved list (none) is the truth");
        }

        /// <summary>
        /// A rule the backend refuses (a port in use) stops the start, naming the rule and why.
        /// </summary>
        [Test]
        public void Apply_ARefusedRule_IsReportedByName()
        {
            EthernetManager mgr = new EthernetManager();
            RecordingForwards nat = new RecordingForwards { Refuse = "host port 2323 is in use by another program" };
            mgr.SetBackend(nat);

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => PortForwardOptions.Apply(mgr, new[] { "--net-forward=tcp:2323:23" }));
            Assert.That(ex!.Message, Does.Contain("tcp:0.0.0.0:2323:23").And.Contain("in use"));
        }

        /// <summary>
        /// Forwards on a network that cannot forward (pcap, a link, none) are refused, not dropped.
        /// </summary>
        [Test]
        public void Apply_ForwardsWithoutTheNat_AreRefused()
        {
            EthernetManager mgr = new EthernetManager();
            ArgumentException? ex = Assert.Throws<ArgumentException>(() => PortForwardOptions.Apply(mgr, new[] { "--net-forward=tcp:2323:23" }));
            Assert.That(ex!.Message, Does.Contain("net=nat"));

            Assert.DoesNotThrow(() => PortForwardOptions.Apply(mgr, new[] { "--net=none" }), "no forwards, nothing to refuse");
        }

        /// <summary>
        /// A rule that cannot be read is refused by name.
        /// </summary>
        [Test]
        public void TryRead_ABadRule_IsRefusedByName()
        {
            List<NatPortForward> rules = new List<NatPortForward>();
            Assert.That(PortForwardOptions.TryRead("--net=nat", rules), Is.False);
            ArgumentException? ex = Assert.Throws<ArgumentException>(() => PortForwardOptions.TryRead("--net-forward=tcp:2323:99999", rules));
            Assert.That(ex!.Message, Does.Contain("Guest port"));
        }

        /// <summary>
        /// The rule forms the table writes (Compose) read back through the NAT's reader to the
        /// fields they came from, and the full form reads back to itself.
        /// </summary>
        [TestCase("tcp", "", 2323, 0, "", 23, "tcp:0.0.0.0:2323:23")]
        [TestCase("UDP", "127.0.0.1", 5353, 5353, "", 53, "udp:127.0.0.1:5353:53")]
        [TestCase("tcp", "0.0.0.0", 8080, 0, "10.0.2.16", 80, "tcp:0.0.0.0:8080:10.0.2.16:80")]
        [TestCase("tcp", "127.0.0.1", 6000, 6009, "10.0.2.15", 6000, "tcp:127.0.0.1:6000-6009:10.0.2.15:6000")]
        public void Compose_ReadsBackThroughTheNatReader(string protocol, string listen, int first, int last, string guest, int guestPort, string full)
        {
            string text = PortForwardOptions.Compose(protocol, listen, first, last, guest, guestPort);
            Assert.That(NatPortForward.TryParse(text, out NatPortForward? rule, out string error), Is.True, error);
            Assert.That(rule!.ToString(), Is.EqualTo(full));
            Assert.That(PortForwardOptions.ProtocolText(rule), Is.EqualTo(protocol.ToLowerInvariant()));
            Assert.That(PortForwardOptions.GuestText(rule), Is.EqualTo(guest));
            Assert.That(rule.HostPortFirst, Is.EqualTo(first));
            Assert.That(rule.HostPortLast, Is.EqualTo(last == 0 ? first : last));
        }

        /// <summary>
        /// The check every machine's net-forward option names refuses a bad rule with the NAT's
        /// own reason.
        /// </summary>
        [TestCase("tcp:23", "not a forward rule")]
        [TestCase("sctp:2323:23", "Unknown protocol")]
        [TestCase("tcp:0:23", "Host port")]
        [TestCase("tcp:2323:70000", "Guest port")]
        [TestCase("tcp:2323-2300:23", "Host port range")]
        [TestCase("tcp:1000-1300:23", "at most 256")]
        [TestCase("tcp:300.1.1.1:2323:10.0.2.15:23", "IPv4")]
        public void TheOptionCheck_RefusesABadRule_WithTheNatsReason(string text, string reason)
        {
            Assert.That(new PortForwardRuleCheck().Check(text, out string error), Is.False);
            Assert.That(error, Does.Contain(reason));
            Assert.That(new PortForwardRuleCheck().Check("tcp 2323 23", out error), Is.True, error);
        }

        /// <summary>
        /// A guest address short of four parts is refused. Red, Nuget/BUGS.md: the NAT's reader
        /// (RetroIO.Network.Nat NatPortForward.TryParse) takes "10.0.2" through IPAddress.TryParse,
        /// which reads it as 10.0.0.2, so a mistyped guest address forwards to another address
        /// with no word. The fix belongs in RetroIO's reader (asked of the RetroIO session).
        /// </summary>
        [Test]
        public void TheOptionCheck_RefusesAGuestAddressShortOfFourParts()
        {
            Assert.That(new PortForwardRuleCheck().Check("tcp:127.0.0.1:2323:10.0.2:23", out string error), Is.False,
                "10.0.2 is read as 10.0.0.2");
            Assert.That(error, Does.Contain("IPv4"));
        }

        /// <summary>
        /// A saved list holds one rule per line (or per ;); a bad line is named.
        /// </summary>
        [Test]
        public void TryParseList_ReadsLinesAndSemicolons()
        {
            Assert.That(PortForwardOptions.TryParseList("tcp:2323:23\n\n udp:5353:53 ;tcp:2121:21", out List<NatPortForward> rules, out string error), Is.True, error);
            Assert.That(rules.Count, Is.EqualTo(3));
            Assert.That(rules[1].ToString(), Is.EqualTo("udp:0.0.0.0:5353:53"));
            Assert.That(PortForwardOptions.TryParseList("tcp:2323:23\nbad", out _, out error), Is.False);
            Assert.That(error, Does.Contain("bad"));
        }

        /// <summary>
        /// Every machine with a net option declares net-forward with the table and this check.
        /// </summary>
        [Test]
        public void TheCheck_IsWhatTheOptionNames()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(ForwardMachine));
            Assert.That(options[0].ValueCheck, Is.InstanceOf<PortForwardRuleCheck>());
            MachineOptionParser.BuildArgs(typeof(ForwardMachine), new Dictionary<string, string> { ["net-forward"] = "tcp:0:23" }, out IReadOnlyList<string> errors);
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(errors[0], Does.Contain("Host port"));
        }

        [MachineOption(Name = HostNetworkOptions.NetForward, Repeatable = true, Kind = MachineOptionKind.PortForwards,
            ValueCheck = typeof(PortForwardRuleCheck), Description = HostNetworkOptions.NetForwardHelp)]
        private sealed class ForwardMachine
        {
        }

        // A backend that forwards, keeping its rules in the full form as the NAT does.
        private sealed class RecordingForwards : IEthernetBackend, IEthernetPortForwarding
        {
            public readonly List<string> Calls = new List<string>();

            public readonly List<string> Rules = new List<string>();

            public string Refuse = string.Empty;

            public event EthernetFrameHandler? OnFrameReceived;

            public bool IsRunning => true;

            public void Send(byte[] frame, int offset, int length) => OnFrameReceived?.Invoke(frame, offset, 0);

            public void Poll() { }

            public void Start() { }

            public void Stop() { }

            public bool AddForward(string rule, out string message)
            {
                Calls.Add("add " + rule);
                if (Refuse.Length > 0)
                {
                    message = Refuse;
                    return false;
                }
                NatPortForward.TryParse(rule, out NatPortForward? read, out _);
                Rules.Add(read!.ToString());
                message = read.ToString();
                return true;
            }

            public bool RemoveForward(string rule, out string message)
            {
                Calls.Add("remove " + rule);
                message = rule;
                return Rules.Remove(rule);
            }

            public string[] GetForwards() => Rules.ToArray();

            public string[] DescribeForwards() => Rules.ToArray();
        }
    }
}
