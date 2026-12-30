//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Chips.Amd;
using RetroCore.Machines.Base.Network;
using RetroIO.Network.Ethernet;
using RetroIO.Network.Nat;
using RetroIO.Network.Pcap;

namespace RetroCore.Buses.NDBus.Network
{
    /// <summary>
    /// Connects a legacy <see cref="Am7990Lance"/> (the LANCE on the ND-100 Ethernet II card and
    /// on the legacy Sun-3) to the host network through the same path every NuGet machine uses:
    /// RetroIO's backends (pcap, the built-in NAT, TCP / hub / UDP links to other emulators, TAP on
    /// Linux), made from a text spec by <see cref="EthernetBackends"/>, and RetroCore's
    /// <see cref="EthernetManager"/>, which pads short received frames to 60 bytes.
    /// </summary>
    /// <remarks>
    /// <para>Threading: the backends never call the card from their own threads. They queue what
    /// they receive, and <see cref="Poll"/> hands it over. The card calls <see cref="Clock"/> once
    /// per bus clock on the emulation thread, and that calls <see cref="Poll"/> every
    /// <see cref="PollIntervalClocks"/> clocks, so a received frame reaches the LANCE on the
    /// emulation thread only.</para>
    /// <para>What this link does NOT do, because the shared path already does it once: dropping the
    /// card's own frames echoed back by a capture (the pcap backend learns the guest's address from
    /// the frames it sends and drops captured copies; UDP multicast drops its own; the NAT, TCP link,
    /// hub and TAP never echo), and repairing IPv4/TCP/UDP checksums a host NIC leaves unfinished
    /// (the pcap backend). Padding to 60 bytes is done by <see cref="EthernetManager"/>.</para>
    /// <para>The old spellings of the legacy <c>--net=</c> option are read as before; see
    /// <see cref="TranslateSpec"/>. Design: Nuget/_shared/docs/architecture/host-networking-design.md,
    /// section "One host network path for every controller".</para>
    /// </remarks>
    public sealed class LanceHostLink : IEthernetController
    {
        // ── Fields ──

        private static readonly object s_registerGate = new object();
        private static bool s_registered;

        private readonly Am7990Lance _lance;
        private readonly string _name;
        private readonly EthernetManager _manager = new EthernetManager();

        // DeliverFrame with a non-zero offset copies here first; EnqueueReceivedPacket copies the
        // bytes out again before it returns, so one buffer is enough. 2048 covers the largest frame
        // any backend hands over (links refuse more than 2048).
        private readonly byte[] _slice = new byte[2048];

        // The card's connection. The backend is on it, so that it can be changed there (the net.*
        // commands) as well as with Attach here.
        private readonly EthernetConnection _connection;
        private IEthernetBackend? _backend => _connection.Backend;
        private string _spec => _connection.Spec;
        private IEthernetBackend? _announcedTo;
        private int _pollCountdown = PollIntervalClocks;

        // The card address the backend was last told about (IEthernetGuestAddresses), all zeros
        // for none. A pcap backend passes unicast only for addresses it knows; without this it
        // knows the card only after the card's first frame, and a host that still has the card's
        // address in its ARP cache from an earlier run gets no answers until then.
        private byte[] _announced = new byte[6];

        // Set when the LANCE address changed or a backend was attached; the backend is told on
        // the emulation thread in Clock, the thread that calls Send, as RetroIO asks.
        private volatile bool _addressDirty;

        // ── Constants ──

        /// <summary>
        /// Bus clocks between two <see cref="Poll"/> calls made by <see cref="Clock"/>. The ND-100
        /// card is clocked once per ND-100 bus clock; 4096 of them is well under a millisecond of
        /// guest time, so a received frame waits far less than the 16 ms a NuGet host waits for
        /// its next video frame. A poll with nothing queued costs one lock-free check per backend.
        /// </summary>
        public const int PollIntervalClocks = 4096;

        /// <summary>The help line listing every accepted <c>--net=</c> value.</summary>
        public const string SpecHelp =
            "nat | pcap | pcap:<adapter name, number from NET list, IPv4 address> | select[:<IPv4 prefix>] | "
            + "tcp:<host>:<port> | <host>:<port> | listen[:<port>] | hub[:<port>] | udp[:<group>][:<port>] | tap:<name> (Linux)";

        // ── Events ──

        /// <inheritdoc/>
        public event EthernetFrameHandler? FrameTransmitted;

        // ── Constructors ──

        /// <summary>
        /// Creates the link for one LANCE. Nothing is connected until <see cref="Attach"/>.
        /// </summary>
        /// <param name="name">Controller name shown in status text, for example "ethernet0".</param>
        /// <param name="lance">The card's LANCE.</param>
        public LanceHostLink(string name, Am7990Lance lance)
        {
            _name = string.IsNullOrEmpty(name) ? "le" : name;
            _lance = lance ?? throw new ArgumentNullException(nameof(lance));
            // A network backend carries frames without the FCS, so the chip hands them over so.
            _lance.TransmitEventIncludesFcs = false;
            _lance.OnPacketTransmit += OnLanceTransmit;
            _lance.OnPhysicalAddressChanged += OnLanceAddressChanged;
            _connection = _manager.Register(this);
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string Name => _name;

        /// <summary>The attached backend, or null when the card is not networked.</summary>
        public IEthernetBackend? Backend => _backend;

        /// <summary>The shared manager that routes frames and pads short ones.</summary>
        public EthernetManager Manager => _manager;

        /// <summary>The card's connection, for the machine's list of network cards.</summary>
        public EthernetConnection Connection => _connection;

        /// <summary>True when a backend is attached and running.</summary>
        public bool IsActive => _backend != null && _backend.IsRunning;

        /// <summary>The spec the backend was made from (after <see cref="TranslateSpec"/>), or empty.</summary>
        public string Spec => _spec;

        /// <summary>Received frames padded up to 60 bytes by the shared manager.</summary>
        public long RuntFramesPadded => _manager.RuntFramesPadded;

        /// <summary>
        /// One line naming the backend, then the backend's own status lines when it has them
        /// (pcap: adapter and why it was chosen, counters; NAT: addresses; links: peer).
        /// </summary>
        public string Description
        {
            get
            {
                IEthernetBackend? b = _backend;
                if (b == null)
                {
                    return string.Empty;
                }
                string text = _spec + " (" + b.GetType().Name + (b.IsRunning ? ", running" : ", stopped") + ")";
                if (b is IEthernetBackendStatus status)
                {
                    string[] lines = status.DescribeStatus();
                    for (int i = 0; i < lines.Length; i++)
                    {
                        text += Environment.NewLine + "    " + lines[i];
                    }
                }
                return text;
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Registers RetroIO's backend factories (pcap, NAT, links) with
        /// <see cref="EthernetBackends"/> once per process. Safe to call any number of times;
        /// the registry ignores a factory it already has.
        /// </summary>
        public static void RegisterBackends()
        {
            lock (s_registerGate)
            {
                if (s_registered)
                {
                    return;
                }
                PcapEthernetBackend.RegisterFactory();
                NatEthernetBackend.RegisterFactory();
                EthernetLinks.RegisterFactories();
                s_registered = true;
            }
        }

        /// <summary>
        /// Turns a legacy <c>--net=</c> spec into the spec RetroIO's registry reads. Every old
        /// spelling keeps working:
        /// - <c>pcap:N</c> with a number: the Nth adapter of <see cref="ListAdapters"/>
        ///   (the numbers <c>NET list</c> prints), turned into that adapter's label;
        /// - <c>pcap:ID</c> with a Windows interface id (<c>Get-NetAdapter</c> shows it as
        ///   InterfaceGuid): the pcap name of that adapter;
        /// - <c>pcap:NAME</c>: unchanged (connection name, pcap name, part of the description,
        ///   an IPv4 address, or <c>select:</c> and an address prefix);
        /// - <c>HOST:PORT</c> with no prefix: <c>tcp:HOST:PORT</c>, as the old TCP backend read it;
        /// - <c>tcp:</c>, <c>listen</c>, <c>tcp-listen</c>, <c>udp</c>, <c>udp:...</c>,
        ///   <c>udp-mcast:...</c>: unchanged (RetroIO reads the old spellings).
        /// New values pass through: <c>nat</c>, <c>pcap</c> (the default adapter), <c>hub</c>,
        /// <c>hub:PORT</c>, <c>tap:NAME</c>.
        /// </summary>
        /// <param name="spec">The spec as typed.</param>
        /// <returns>The spec for <see cref="EthernetBackends.Create"/>; empty for none.</returns>
        public static string TranslateSpec(string? spec)
        {
            if (string.IsNullOrWhiteSpace(spec))
            {
                return string.Empty;
            }
            string s = spec.Trim();

            if (s.StartsWith("pcap:", StringComparison.OrdinalIgnoreCase))
            {
                string device = s.Substring("pcap:".Length).Trim();
                if (device.Length > 0 && IsAllDigits(device))
                {
                    int index = int.Parse(device, System.Globalization.CultureInfo.InvariantCulture);
                    IReadOnlyList<string> labels = ListAdapters();
                    if (index < 0 || index >= labels.Count)
                    {
                        throw new ArgumentException(
                            "There is no network adapter number " + index + " (there are " + labels.Count + "). Use NET list.",
                            nameof(spec));
                    }
                    return "pcap:" + labels[index];
                }
                // Windows names a capture device \Device\NPF_{interface id}; RetroIO wants that name
                // whole, the old backend took any part of it.
                if (Guid.TryParse(device, out Guid interfaceId))
                {
                    return "pcap:\\Device\\NPF_" + interfaceId.ToString("B").ToUpperInvariant();
                }
                return s;
            }

            // Bare HOST:PORT, the old TCP backend's dial form. Any word before the colon that is
            // a known prefix is left to the registry.
            int colon = s.LastIndexOf(':');
            if (colon > 0 && colon < s.Length - 1 && IsAllDigits(s.Substring(colon + 1)))
            {
                string head = s.Substring(0, s.IndexOf(':'));
                if (!IsKnownPrefix(head))
                {
                    return "tcp:" + s;
                }
            }
            return s;
        }

        /// <summary>
        /// The host's capture adapters, one label each: the system's connection name, the
        /// driver's description and the IPv4 addresses ("ND-Loopback: Microsoft KM-TEST Loopback
        /// Adapter  [192.168.199.1]"). The position in this list is the number <c>pcap:N</c>,
        /// <c>NET N</c> and the <c>--net=select</c> menu use. Empty when no capture driver is installed.
        /// </summary>
        public static IReadOnlyList<string> ListAdapters()
        {
            return PcapEthernetBackend.ListDeviceLabels();
        }

        /// <summary>
        /// Makes a backend from <paramref name="spec"/> (any legacy or new spelling), replaces any
        /// backend already attached, and starts it.
        /// </summary>
        /// <param name="spec">The <c>--net=</c> value.</param>
        /// <param name="message">What happened, in words fit for the console.</param>
        /// <returns>True when a backend is attached and started.</returns>
        public bool Attach(string? spec, out string message)
        {
            RegisterBackends();
            string translated;
            IEthernetBackend? backend;
            try
            {
                translated = TranslateSpec(spec);
                backend = translated.Length == 0 ? null : EthernetBackends.Create(translated);
            }
            catch (ArgumentException ex)
            {
                message = ex.Message;
                return false;
            }
            if (backend == null)
            {
                message = "Unknown network spec '" + spec + "'. Use one of: " + SpecHelp;
                return false;
            }
            return Attach(backend, translated, out message);
        }

        /// <summary>
        /// Attaches a backend made elsewhere (a test's fake, an in-process segment), replacing and
        /// stopping any backend already attached, and starts it.
        /// </summary>
        /// <param name="backend">The backend.</param>
        /// <param name="spec">Text shown as the backend's name in status output.</param>
        /// <param name="message">What happened, in words fit for the console.</param>
        /// <returns>True when the backend started.</returns>
        public bool Attach(IEthernetBackend backend, string spec, out string message)
        {
            if (backend == null)
            {
                throw new ArgumentNullException(nameof(backend));
            }
            Detach();
            _connection.SetBackend(backend, spec ?? string.Empty);
            try
            {
                backend.Start();
            }
            catch (Exception ex)
            {
                // A pcap backend that cannot open its adapter says why (driver missing, no
                // permission, which adapter is the default); hand that text on unchanged.
                _manager.SetBackend(null);
                message = "The network '" + spec + "' did not start: " + ex.Message;
                return false;
            }
            // The new backend knows no card address yet; tell it the current one on the next Clock.
            _announcedTo = backend;
            _announced = new byte[6];
            _addressDirty = true;
            message = "Network attached: " + Description;
            return true;
        }

        /// <summary>
        /// Port forwards on the built-in NAT: ports of this computer sent to the guest. The same
        /// command text as the NuGet hosts' <c>net.forward</c>: <c>list</c> (or nothing),
        /// <c>add RULE</c>, <c>remove RULE</c>, or a bare RULE to add. A rule is
        /// <c>PROTOCOL:[LISTEN:]HOSTPORT[-LAST]:[GUEST:]GUESTPORT</c> or the same with spaces,
        /// e.g. <c>tcp 2323 23</c>; RetroIO's NAT reads it (<see cref="IEthernetPortForwarding"/>).
        /// </summary>
        /// <param name="text">The command text after <c>forward</c>.</param>
        /// <param name="lines">What to print: the rules for <c>list</c>, else one line saying what was done or why not.</param>
        /// <returns><c>true</c> when the command did what it asked.</returns>
        public bool Forward(string? text, out string[] lines)
        {
            IEthernetPortForwarding? forwards = _backend as IEthernetPortForwarding;
            if (forwards == null)
            {
                lines = new[] { "forward: the card is not on the built-in NAT (--net=nat or net attach nat first)." };
                return false;
            }
            string t = (text ?? string.Empty).Trim();
            int space = t.IndexOf(' ');
            string verb = (space < 0 ? t : t.Substring(0, space)).ToLowerInvariant();
            string rule = space < 0 ? string.Empty : t.Substring(space + 1).Trim();
            if (verb.Length == 0 || verb == "list")
            {
                string[] described = forwards.DescribeForwards();
                lines = described.Length == 0 ? new[] { "forward: no port forwards." } : described;
                return true;
            }
            bool remove = verb == "remove" || verb == "del" || verb == "delete";
            if (verb != "add" && !remove)
            {
                // A bare rule, the .ini spelling: NET forward tcp 2323 23.
                rule = t;
            }
            if (rule.Length == 0)
            {
                lines = new[] { "forward: " + verb + " needs a rule, for example tcp 2323 23." };
                return false;
            }
            string message;
            bool done = remove ? forwards.RemoveForward(rule, out message) : forwards.AddForward(rule, out message);
            lines = new[] { "forward: " + (done ? (remove ? "removed " : "added ") : string.Empty) + message };
            return done;
        }

        /// <summary>Stops and removes the backend; the card is self-contained again.</summary>
        public void Detach()
        {
            IEthernetBackend? b = _backend;
            _manager.SetBackend(null);
            if (b != null)
            {
                try
                {
                    b.Stop();
                }
                catch (Exception ex)
                {
                    Logger.Log("Network backend stop failed: " + ex.Message, Logger.LogLevel.Error);
                }
            }
        }

        /// <summary>
        /// Called by the card once per bus clock on the emulation thread. Polls the backend every
        /// <see cref="PollIntervalClocks"/> clocks.
        /// </summary>
        public void Clock()
        {
            if (_backend == null)
            {
                return;
            }
            if (!ReferenceEquals(_announcedTo, _backend))
            {
                // A backend put on the connection from outside: it knows no card address yet either.
                _announcedTo = _backend;
                _announced = new byte[6];
                _addressDirty = true;
            }
            if (_addressDirty)
            {
                AnnounceGuestAddress();
            }
            if (--_pollCountdown > 0)
            {
                return;
            }
            _pollCountdown = PollIntervalClocks;
            _manager.Poll();
        }

        /// <summary>
        /// Hands every frame the backend has queued to the LANCE now. Emulation thread only.
        /// </summary>
        public void Poll()
        {
            if (!ReferenceEquals(_announcedTo, _backend))
            {
                _announcedTo = _backend;
                _announced = new byte[6];
                _addressDirty = true;
            }
            if (_backend != null && _addressDirty)
            {
                AnnounceGuestAddress();
            }
            _manager.Poll();
        }

        /// <inheritdoc/>
        public void DeliverFrame(byte[] frame, int offset, int length)
        {
            if (frame == null || length <= 0)
            {
                return;
            }
            if (offset == 0)
            {
                _lance.EnqueueReceivedPacket(frame, length);
                return;
            }
            if (length > _slice.Length)
            {
                return;
            }
            Array.Copy(frame, offset, _slice, 0, length);
            _lance.EnqueueReceivedPacket(_slice, length);
        }

        // ── Private methods ──

        private void OnLanceTransmit(byte[] data, int length)
        {
            FrameTransmitted?.Invoke(data, 0, length);
        }

        private void OnLanceAddressChanged(byte[] oldAddress, byte[] newAddress)
        {
            _addressDirty = true;
        }

        // Tells a backend that filters by card address (IEthernetGuestAddresses) which address
        // the LANCE has now: the old one removed, the new one added. Emulation thread only.
        private void AnnounceGuestAddress()
        {
            _addressDirty = false;
            IEthernetGuestAddresses? addresses = _backend as IEthernetGuestAddresses;
            if (addresses == null)
            {
                return;
            }
            byte[] now = _lance.GetPhysicalAddress();
            if (SameAddress(now, _announced))
            {
                return;
            }
            if (!IsZeroAddress(_announced))
            {
                addresses.RemoveGuestAddress(_announced);
            }
            if (!IsZeroAddress(now))
            {
                addresses.AddGuestAddress(now);
            }
            _announced = now;
        }

        private static bool SameAddress(byte[] a, byte[] b)
        {
            for (int i = 0; i < 6; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsZeroAddress(byte[] a)
        {
            for (int i = 0; i < 6; i++)
            {
                if (a[i] != 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsAllDigits(string s)
        {
            if (s.Length == 0)
            {
                return false;
            }
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] < '0' || s[i] > '9')
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsKnownPrefix(string head)
        {
            string h = head.ToLowerInvariant();
            return h == "tcp" || h == "listen" || h == "tcp-listen" || h == "hub" || h == "udp" || h == "udp-mcast"
                || h == "pcap" || h == "tap" || h == "nat" || h == "select";
        }
    }
}
