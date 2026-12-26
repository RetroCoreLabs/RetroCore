//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Text;
using RetroCore.Devices.S370.CommLines;

namespace RetroCore.Devices.S370.Comm3705.NcpHle
{
    /// <summary>A line for the trace of the high-level emulation of NCP: each PIU in and out, decoded.</summary>
    /// <param name="line">The line.</param>
    public delegate void NcpHleTraced(string line);

    /// <summary>
    /// The SNA side of the high-level emulation of NCP: the physical units (type 4) of a local
    /// and a remote NCP as VTAM and TCAM see them through the channel, and the boundary function
    /// for one switched 3274 that dials in. Requests and responses follow the formats of
    /// GA27-3136-5 (SNA Reference Summary): FID1 transmission headers between the host and the
    /// NCPs (page 2-2), request/response headers (chapter 3), and the request units of chapter 4.
    /// </summary>
    /// <remarks>
    /// <para><b>High-level emulation.</b> A real NCP is a program of the 3705 that the host loads.
    /// This class answers in its place, from the formats of the SNA manual, as Ronny decided on
    /// 2026-12-03 for TK5, whose own loader does not load anything. It is a named, switchable mode
    /// of the 3705 device; the real processor running IBM's read-only storage is the other mode.</para>
    /// <para><b>What it answers.</b> ACTPU and DACTPU to either NCP (the contents ID of RSP(ACTPU)
    /// is the configured load module name), the configuration services requests ACTLINK,
    /// DACTLINK, ACTCONNIN, DACTCONNIN, CONTACT, DISCONTACT, ABCONN, ANA, FNA and SETCV with their
    /// positive response; CONTACTED after CONTACT; REQCONT when a display of the switched 3274 is
    /// switched on (a TN3270 client connects) and a link accepts incoming calls; INOP when the last
    /// display goes. Anything else to an NCP gets a negative response with sense X'1003' (function
    /// not supported) and a problem report; a request for an address no NCP here owns gets
    /// X'8004' (unrecognized destination); a request to an NCP before its ACTPU gets X'8008'.</para>
    /// <para><b>The 3274.</b> Requests for the switched 3274's PU and LUs go, as FID2 PIUs, to
    /// <see cref="Ibm3274Sna"/> of RetroCore.Devices.S370.CommLines, the same code that answers on a
    /// real SDLC line; this class maps the addresses (the boundary function). The LU network
    /// addresses come from ANA, in order, for local addresses 2, 3, ... (a choice: GA27-3136-5 does
    /// not say how a local address is chosen; BUGS.md).</para>
    /// <para>Everything runs on the machine thread.</para>
    /// </remarks>
    public sealed class NcpHleNetwork
    {
        /// <summary>Bytes in a FID1 transmission header (GA27-3136-5 page 2-2).</summary>
        public const int Fid1Length = 10;

        /// <summary>The largest PIU kept; a chosen value, the host's buffers are smaller.</summary>
        public const int MaximumPiu = 4096;

        /// <summary>PIUs kept for the host; a chosen value; more is reported.</summary>
        public const int MaximumWaiting = 128;

        /// <summary>Sense X'1003': function not supported (GA27-3136-5 chapter 6).</summary>
        public const uint SenseFunctionNotSupported = 0x10030000;

        /// <summary>Sense X'8004': unrecognized destination address (path error, GA27-3136-5 chapter 6).</summary>
        public const uint SenseUnrecognizedDestination = 0x80040000;

        /// <summary>Sense X'8008': PU not active. The 3274 manual uses it for the same case (GA23-0061-2 page 5-7).</summary>
        public const uint SensePuNotActive = 0x80080000;

        /// <summary>Sense X'0801': resource not available (GA27-3136-5 chapter 6).</summary>
        public const uint SenseResourceNotAvailable = 0x08010000;

        /// <summary>Sense X'1005': parameter error.</summary>
        public const uint SenseParameterError = 0x10050000;

        // TH byte 0: FID in bits 0-3, mapping field bits 4-5, bit 7 expedited flow (page 2-2).
        private const byte Fid1 = 0x10;
        private const byte Fid2 = 0x20;
        private const byte FidMask = 0xF0;
        private const byte MappingOnly = 0x0C;
        private const byte MappingAndEfiMask = 0x0D;
        private const byte Expedited = 0x01;

        // RH (chapter 3).
        private const byte Response = 0x80;
        private const byte CategoryMask = 0x60;
        private const byte CategoryFmd = 0x00;
        private const byte CategorySc = 0x60;
        private const byte FormatIndicator = 0x08;
        private const byte SenseIndicator = 0x04;
        private const byte OnlyInChain = 0x03;
        private const byte DefiniteResponse1 = 0x80;
        private const byte DefiniteResponse2 = 0x20;
        private const byte ExceptionResponse = 0x10;
        private const byte QueuedResponse = 0x02;

        // Request codes.
        private const byte ActivatePhysicalUnit = 0x11;
        private const byte DeactivatePhysicalUnit = 0x12;
        private const byte StartDataTraffic = 0xA0;
        private const byte NsHeader0 = 0x01;
        private const byte NsHeader1 = 0x02;
        private const byte Contact = 0x01;
        private const byte Discontact = 0x02;
        private const byte IplInit = 0x03;
        private const byte IplText = 0x04;
        private const byte IplFinal = 0x05;
        private const byte ActivateLink = 0x0A;
        private const byte DeactivateLink = 0x0B;
        private const byte AbandonConnection = 0x0F;
        private const byte SetControlVector = 0x11;
        private const byte ActivateConnectIn = 0x16;
        private const byte DeactivateConnectIn = 0x17;
        private const byte AssignNetworkAddresses = 0x19;
        private const byte FreeNetworkAddresses = 0x1A;
        private const byte Contacted = 0x80;
        private const byte Inoperative = 0x81;
        private const byte RequestContact = 0x84;

        /// <summary>The most links the emulation remembers as active; a chosen value.</summary>
        private const int MaximumLinks = 64;

        /// <summary>Host partners of the 3274 (the SSCP and the primary LUs), each given a local address; the SSCP is local address 0.</summary>
        private const int MaximumPartners = 16;

        private readonly NcpHleSettings _settings;
        private readonly int _shift;
        private readonly ushort _elementMask;
        private readonly Node _local;
        private readonly Node? _remote;
        private readonly byte[][] _waiting = new byte[MaximumWaiting][];
        private readonly int[] _waitingLength = new int[MaximumWaiting];
        private readonly ushort[] _links = new ushort[MaximumLinks];
        private readonly bool[] _connectIn = new bool[MaximumLinks];
        private readonly Boundary _boundary;
        private int _linkCount;
        private int _waitingHead;
        private int _waitingCount;

        /// <summary>Make the network side.</summary>
        /// <param name="settings">The settings; checked here.</param>
        public NcpHleNetwork(NcpHleSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            settings.Validate();
            _settings = settings;
            _shift = 16 - settings.SubareaBits;
            _elementMask = (ushort)((1 << _shift) - 1);
            _local = new Node(settings.LocalSubarea, settings.LocalName);
            if (settings.RemoteName.Length > 0) _remote = new Node(settings.RemoteSubarea, settings.RemoteName);
            for (int i = 0; i < MaximumWaiting; i++) _waiting[i] = new byte[MaximumPiu];
            _boundary = new Boundary(this);
        }

        /// <summary>Raised for each PIU in and out, decoded, when somebody listens.</summary>
        public event NcpHleTraced? Traced;

        /// <summary>Raised for something the emulation does not carry out, in plain words.</summary>
        public event Ibm3705Problem? Problem;

        /// <summary>Gets the switched 3274's SNA half: its PU and display LUs.</summary>
        public Ibm3274Sna Cluster => _boundary.Sna;

        /// <summary>Gets the PIUs waiting for the host.</summary>
        public int Waiting => _waitingCount;

        /// <summary>Gets the length of the next PIU for the host, or 0.</summary>
        public int NextLength => _waitingCount == 0 ? 0 : _waitingLength[_waitingHead];

        /// <summary>Gets a value indicating whether the local NCP's SSCP-PU session is active (ACTPU answered).</summary>
        public bool LocalActive => _local.Active;

        /// <summary>Gets a value indicating whether the remote NCP's SSCP-PU session is active.</summary>
        public bool RemoteActive => _remote != null && _remote.Active;

        /// <summary>Gets the network address of the switched 3274's PU (from CONTACT after REQCONT), or 0.</summary>
        public ushort ClusterAddress => _boundary.PuAddress;

        /// <summary>Gets the last problem, or an empty text.</summary>
        public string LastProblem { get; private set; } = string.Empty;

        /// <summary>A network address from its subarea and element.</summary>
        /// <param name="subarea">The subarea.</param>
        /// <param name="element">The element.</param>
        /// <returns>The address.</returns>
        public ushort Address(int subarea, int element) => (ushort)((subarea << _shift) | (element & _elementMask));

        /// <summary>The subarea of a network address.</summary>
        /// <param name="address">The address.</param>
        /// <returns>The subarea.</returns>
        public int SubareaOf(ushort address) => address >> _shift;

        /// <summary>Take the next PIU for the host.</summary>
        /// <param name="target">At least <see cref="NextLength"/> bytes.</param>
        /// <returns>Its length, or 0 when none waits.</returns>
        public int TakeNext(Span<byte> target)
        {
            if (_waitingCount == 0) return 0;
            int length = _waitingLength[_waitingHead];
            _waiting[_waitingHead].AsSpan(0, length).CopyTo(target);
            _waitingHead = (_waitingHead + 1) % MaximumWaiting;
            _waitingCount--;
            return length;
        }

        /// <summary>
        /// One pass of the boundary function, as a real NCP polls its stations: the 3274's units
        /// hand over what their clients did, what they have goes to the host, and a display that
        /// was switched on dials in.
        /// </summary>
        public void Pass() => _boundary.Pass();

        /// <summary>The data of a host Write: one or more FID1 PIUs, one after the other.</summary>
        /// <param name="data">The bytes the channel moved.</param>
        public void FromHost(ReadOnlySpan<byte> data)
        {
            int at = 0;
            while (at < data.Length)
            {
                ReadOnlySpan<byte> rest = data.Slice(at);
                if (rest.Length < Fid1Length + 3 || (rest[0] & FidMask) != Fid1)
                {
                    Report("NCP high-level emulation: the host wrote " + rest.Length + " bytes that are not a FID1 PIU (first byte X'"
                        + rest[0].ToString("X2") + "'); a channel-attached NCP takes FID1 from the host (GA27-3136-5 page 2-2). They are dropped.");
                    return;
                }

                int length = Fid1Length + BinaryPrimitives.ReadUInt16BigEndian(rest.Slice(8));
                if (length > rest.Length || length < Fid1Length + 3)
                {
                    Report("NCP high-level emulation: a PIU from the host says it has " + length + " bytes, the write held " + rest.Length + "; it is dropped.");
                    return;
                }

                OnePiu(rest.Slice(0, length));
                at += length;
            }
        }

        /// <summary>Report a problem.</summary>
        /// <param name="message">The problem.</param>
        internal void Report(string message)
        {
            LastProblem = message;
            Trace("PROBLEM " + message);
            Problem?.Invoke(message);
        }

        /// <summary>Write a trace line when somebody listens.</summary>
        /// <param name="line">The line.</param>
        internal void Trace(string line) => Traced?.Invoke(line);

        /// <summary>Queue a whole FID1 PIU for the host.</summary>
        /// <param name="piu">The PIU.</param>
        internal void ToHost(ReadOnlySpan<byte> piu)
        {
            if (_waitingCount == MaximumWaiting || piu.Length > MaximumPiu)
            {
                Report("NCP high-level emulation: more than " + MaximumWaiting + " PIUs wait for the host (or one is longer than " + MaximumPiu + " bytes); this one is dropped.");
                return;
            }

            int slot = (_waitingHead + _waitingCount) % MaximumWaiting;
            piu.CopyTo(_waiting[slot]);
            _waitingLength[slot] = piu.Length;
            _waitingCount++;
            if (Traced != null) Trace("OUT " + Describe(piu));
        }

        /// <summary>
        /// Build and queue a FID1 PIU: TH (mapping field "only segment", the flow given, DCF counted),
        /// the RH and the unit.
        /// </summary>
        internal void Send(ushort daf, ushort oaf, ushort snf, bool expedited, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            Span<byte> piu = stackalloc byte[Fid1Length + 3 + ru.Length];
            piu[0] = (byte)(Fid1 | MappingOnly | (expedited ? Expedited : 0));
            piu[1] = 0;
            BinaryPrimitives.WriteUInt16BigEndian(piu.Slice(2), daf);
            BinaryPrimitives.WriteUInt16BigEndian(piu.Slice(4), oaf);
            BinaryPrimitives.WriteUInt16BigEndian(piu.Slice(6), snf);
            BinaryPrimitives.WriteUInt16BigEndian(piu.Slice(8), (ushort)(3 + ru.Length));
            rh.CopyTo(piu.Slice(Fid1Length));
            ru.CopyTo(piu.Slice(Fid1Length + 3));
            ToHost(piu);
        }

        /// <summary>
        /// Answer a request the way GA27-3136-5 chapter 3 gives it: a positive response only when a
        /// definite response is asked for, a negative one when any response is asked for; same
        /// category, FI for every category but FMD and for a formatted FMD request, only element of a chain; a negative response
        /// carries the four sense bytes and the first three bytes of the request unit.
        /// </summary>
        private void Respond(ReadOnlySpan<byte> piu, uint sense, ReadOnlySpan<byte> positive)
        {
            ReadOnlySpan<byte> rh = piu.Slice(Fid1Length, 3);
            ReadOnlySpan<byte> ru = piu.Slice(Fid1Length + 3);
            byte modes = (byte)(rh[1] & (DefiniteResponse1 | DefiniteResponse2 | ExceptionResponse));
            if (modes == 0) return;
            if (sense == 0 && (rh[1] & ExceptionResponse) != 0) return;
            byte category = (byte)(rh[0] & CategoryMask);
            Span<byte> header = stackalloc byte[3];
            // FI: 1 for every category but FMD; for FMD the request's own (an NS request is formatted,
            // its response unit begins with the NS header too).
            bool formatted = category != CategoryFmd || (rh[0] & FormatIndicator) != 0;
            header[0] = (byte)(Response | category | (formatted ? FormatIndicator : 0) | (sense != 0 ? SenseIndicator : 0) | OnlyInChain);
            header[1] = (byte)((rh[1] & (DefiniteResponse1 | DefiniteResponse2 | QueuedResponse)) | (sense != 0 ? ExceptionResponse : 0));
            header[2] = 0;
            ushort daf = BinaryPrimitives.ReadUInt16BigEndian(piu.Slice(2));
            ushort oaf = BinaryPrimitives.ReadUInt16BigEndian(piu.Slice(4));
            ushort snf = BinaryPrimitives.ReadUInt16BigEndian(piu.Slice(6));
            bool expedited = (piu[0] & Expedited) != 0;
            if (sense == 0)
            {
                Send(oaf, daf, snf, expedited, header, positive);
                return;
            }

            Span<byte> negative = stackalloc byte[7];
            BinaryPrimitives.WriteUInt32BigEndian(negative, sense);
            int copied = Math.Min(3, ru.Length);
            ru.Slice(0, copied).CopyTo(negative.Slice(4));
            Send(oaf, daf, snf, expedited, header, negative.Slice(0, 4 + copied));
        }

        /// <summary>One PIU from the host.</summary>
        private void OnePiu(ReadOnlySpan<byte> piu)
        {
            if (Traced != null) Trace("IN  " + Describe(piu));
            if ((piu[0] & MappingOnly) != MappingOnly)
            {
                // A segment. VTAM sends whole PIUs to a channel-attached NCP in what has been seen
                // so far; putting segments together is not built and stops loudly.
                Report("NCP high-level emulation: a segment came from the host (mapping field " + ((piu[0] >> 2) & 3) + "); putting segments together is not built. It is dropped.");
                return;
            }

            ushort daf = BinaryPrimitives.ReadUInt16BigEndian(piu.Slice(2));
            bool response = (piu[Fid1Length] & Response) != 0;
            if (_boundary.Owns(daf))
            {
                _boundary.FromHost(piu);
                return;
            }

            Node? node = NodeOf(daf);
            if (node == null)
            {
                if (!response)
                {
                    Report("NCP high-level emulation: a request for network address X'" + daf.ToString("X4") + "' (subarea " + SubareaOf(daf)
                        + "), which no NCP here owns; it gets sense X'8004'.");
                    Respond(piu, SenseUnrecognizedDestination, default);
                }

                return;
            }

            if (response)
            {
                NodeResponse(node, piu);
                return;
            }

            if ((daf & _elementMask) == 0)
            {
                NodeRequest(node, piu);
                return;
            }

            // An element of the NCP: a link, a link station or a PU that is not the switched 3274.
            // VTAM sends nothing to them directly but session requests for resources this
            // emulation does not have (a leased 3274 of the generation, for example).
            ReadOnlySpan<byte> ru = piu.Slice(Fid1Length + 3);
            Report("NCP high-level emulation: a request (first byte X'" + (ru.Length > 0 ? ru[0].ToString("X2") : "--") + "') for X'" + daf.ToString("X4")
                + "', an element of " + node.Name + " that is not the switched 3274; that resource is not built here. It gets sense X'0801' (resource not available).");
            Respond(piu, SenseResourceNotAvailable, default);
        }

        /// <summary>The NCP for an address: the local or the remote one, or null.</summary>
        private Node? NodeOf(ushort address)
        {
            int subarea = SubareaOf(address);
            if (subarea == _local.Subarea) return _local;
            if (_remote != null && subarea == _remote.Subarea) return _remote;
            return null;
        }

        /// <summary>A response from the host to a request of an NCP: a negative one is reported.</summary>
        private void NodeResponse(Node node, ReadOnlySpan<byte> piu)
        {
            ReadOnlySpan<byte> rh = piu.Slice(Fid1Length, 3);
            if ((rh[0] & SenseIndicator) == 0) return;
            ReadOnlySpan<byte> ru = piu.Slice(Fid1Length + 3);
            uint sense = ru.Length >= 4 ? BinaryPrimitives.ReadUInt32BigEndian(ru) : 0;
            Report("NCP high-level emulation: the host answered a request of " + node.Name + " negatively, sense X'" + sense.ToString("X8") + "'.");
        }

        /// <summary>A request for an NCP's PU.</summary>
        private void NodeRequest(Node node, ReadOnlySpan<byte> piu)
        {
            ReadOnlySpan<byte> rh = piu.Slice(Fid1Length, 3);
            ReadOnlySpan<byte> ru = piu.Slice(Fid1Length + 3);
            byte category = (byte)(rh[0] & CategoryMask);
            ushort oaf = BinaryPrimitives.ReadUInt16BigEndian(piu.Slice(4));
            if (category == CategorySc && ru.Length >= 2 && ru[0] == ActivatePhysicalUnit)
            {
                // ACTPU (GA27-3136-5 page 4-16): byte 1 format 0 and the activation type, 1 cold
                // or 2 ERP. RSP(ACTPU) format 0: the request code, the format and type, then the
                // eight-byte contents ID, the load module name here.
                int type = ru[1] & 0x0F;
                if ((ru[1] & 0xF0) != 0 || (type != 1 && type != 2))
                {
                    Report("NCP high-level emulation: ACTPU to " + node.Name + " with byte 1 X'" + ru[1].ToString("X2") + "' (only format 0, cold or ERP, is built); sense X'1005'.");
                    Respond(piu, SenseParameterError, default);
                    return;
                }

                node.Active = true;
                node.Sscp = oaf;
                node.SequenceNumber = 0;
                Span<byte> reply = stackalloc byte[10];
                reply[0] = ActivatePhysicalUnit;
                reply[1] = ru[1];
                node.ContentsId.CopyTo(reply.Slice(2));
                Respond(piu, 0, reply);
                return;
            }

            if (!node.Active)
            {
                Report("NCP high-level emulation: a request for " + node.Name + " before its ACTPU; sense X'8008'.");
                Respond(piu, SensePuNotActive, default);
                return;
            }

            if (category == CategorySc && ru.Length >= 1 && ru[0] == StartDataTraffic)
            {
                // SDT (GA27-3136-5 chapter 4): VTAM sends it to an NCP after RSP(ACTPU) on the
                // SSCP-PU session. The manual gives SDT for sessions with a data traffic state; an NCP
                // answers it positively (measured: VTAM fails the NCP with IST606I when it does not).
                node.DataTraffic = true;
                Respond(piu, 0, stackalloc byte[] { StartDataTraffic });
                return;
            }

            if (category == CategorySc && ru.Length >= 1 && ru[0] == DeactivatePhysicalUnit)
            {
                node.Active = false;
                Respond(piu, 0, stackalloc byte[] { DeactivatePhysicalUnit });
                return;
            }

            if (category == CategoryFmd && (rh[0] & FormatIndicator) != 0 && ru.Length >= 3 && ru[0] == NsHeader0 && ru[1] == NsHeader1)
            {
                ConfigurationServices(node, piu, ru);
                return;
            }

            Report("NCP high-level emulation: request (category X'" + category.ToString("X2") + "', unit " + Hex(ru, 3) + ") for " + node.Name
                + " is not built; it gets sense X'1003'.");
            Respond(piu, SenseFunctionNotSupported, default);
        }

        /// <summary>An NS(c) request (GA27-3136-5 chapter 4, NS header X'0102xx').</summary>
        private void ConfigurationServices(Node node, ReadOnlySpan<byte> piu, ReadOnlySpan<byte> ru)
        {
            byte code = ru[2];
            ushort target = ru.Length >= 5 ? BinaryPrimitives.ReadUInt16BigEndian(ru.Slice(3)) : (ushort)0;
            ReadOnlySpan<byte> header = ru.Slice(0, 3);
            switch (code)
            {
                case ActivateLink:
                case DeactivateLink:
                case ActivateConnectIn:
                case DeactivateConnectIn:
                case AbandonConnection:
                    if (ru.Length < 5)
                    {
                        Respond(piu, SenseParameterError, default);
                        return;
                    }

                    // The link is what the host's definition says it is (no generation here).
                    // ACTCONNIN makes it a link a switched station can dial in on.
                    Link(target, code);
                    Respond(piu, 0, header);
                    if (code == DeactivateLink || code == AbandonConnection) _boundary.LinkGone(target);
                    return;
                case Contact:
                    if (ru.Length < 5)
                    {
                        Respond(piu, SenseParameterError, default);
                        return;
                    }

                    Respond(piu, 0, header);
                    ContactStation(node, target);
                    return;
                case Discontact:
                    Respond(piu, 0, header);
                    _boundary.Discontact(target);
                    return;
                case AssignNetworkAddresses:
                    // ANA (page 4-18): PU address, count, type X'80', the LU addresses.
                    if (ru.Length < 7 || ru[6] != 0x80 || ru.Length < 7 + (2 * ru[5]))
                    {
                        Respond(piu, SenseParameterError, default);
                        return;
                    }

                    _boundary.Assign(target, ru.Slice(7, 2 * ru[5]));
                    Respond(piu, 0, header);
                    return;
                case FreeNetworkAddresses:
                    _boundary.Free(target);
                    Respond(piu, 0, header);
                    return;
                case SetControlVector:
                    // SETCV (page 4-147) sets a value the PU keeps for a resource; the emulation keeps
                    // none of them (it has no timers or routing that use them) and says so in the trace.
                    Trace("SETCV for X'" + target.ToString("X4") + "' key X'" + (ru.Length > 5 ? ru[5].ToString("X2") : "--") + "': kept by no part of the emulation");
                    Respond(piu, 0, header);
                    return;
                case IplInit:
                case IplText:
                case IplFinal:
                    // Loading the remote NCP over the link (chapter 11 of GC30-3004-6). The
                    // emulated remote NCP is loaded from the start; its CONTACTED said so (X'01').
                    Report("NCP high-level emulation: " + (code == IplInit ? "IPLINIT" : code == IplText ? "IPLTEXT" : "IPLFINAL")
                        + " for X'" + target.ToString("X4") + "': loading a remote NCP is not built; sense X'1003'.");
                    Respond(piu, SenseFunctionNotSupported, default);
                    return;
                default:
                    Report("NCP high-level emulation: NS request X'0102" + code.ToString("X2") + "' to " + node.Name + " is not built; sense X'1003'.");
                    Respond(piu, SenseFunctionNotSupported, default);
                    return;
            }
        }

        /// <summary>Remember a link's state.</summary>
        private void Link(ushort address, byte code)
        {
            int i = 0;
            while (i < _linkCount && _links[i] != address) i++;
            if (i == _linkCount)
            {
                if (code == DeactivateLink || code == DeactivateConnectIn || code == AbandonConnection) return;
                if (_linkCount == MaximumLinks)
                {
                    Report("NCP high-level emulation: more than " + MaximumLinks + " links; X'" + address.ToString("X4") + "' is not remembered.");
                    return;
                }

                _links[_linkCount] = address;
                _connectIn[_linkCount] = false;
                _linkCount++;
            }

            if (code == ActivateConnectIn) _connectIn[i] = true;
            if (code == DeactivateConnectIn || code == DeactivateLink || code == AbandonConnection) _connectIn[i] = false;
            if (code == DeactivateLink)
            {
                _linkCount--;
                _links[i] = _links[_linkCount];
                _connectIn[i] = _connectIn[_linkCount];
            }
        }

        /// <summary>The first link that accepts incoming calls, or 0.</summary>
        private ushort ConnectInLink()
        {
            for (int i = 0; i < _linkCount; i++)
            {
                if (_connectIn[i]) return _links[i];
            }

            return 0;
        }

        /// <summary>
        /// CONTACT (page 4-54) for an adjacent link station. Three cases, told apart by the address:
        /// the switched 3274 after its REQCONT is contacted through the boundary (status X'01'); an
        /// address in the remote NCP's subarea, sent to the local NCP, is the remote NCP itself
        /// (measured: VTAM sends CONTACT for X'4000' with N08 in subarea 8, after SETCV key X'02'
        /// names the link that routes to that subarea), which is loaded from the start (X'01'); any
        /// other station is a leased station of the host's definition with nobody on its line here,
        /// and gets X'03', error on contact (a choice: what a real NCP reports, and after how many
        /// polls, is not in the manuals found; BUGS.md).
        /// </summary>
        private void ContactStation(Node node, ushort station)
        {
            byte status;
            if (_boundary.Contact(station))
            {
                status = 0x01;
            }
            else if (_remote != null && node == _local && SubareaOf(station) == _remote.Subarea)
            {
                status = 0x01;
            }
            else
            {
                status = 0x03;
                Trace("CONTACT X'" + station.ToString("X4") + "': nobody is on that station's line here, CONTACTED X'03'");
            }

            SendNodeRequest(node, stackalloc byte[] { NsHeader0, NsHeader1, Contacted, (byte)(station >> 8), (byte)station, status });
        }

        /// <summary>
        /// A request from an NCP to its SSCP: FMD NS(c), only element of the chain, exception
        /// response asked (a choice: GA27-3136-5 does not give the response mode of CONTACTED,
        /// REQCONT or INOP; a negative answer is reported).
        /// </summary>
        private void SendNodeRequest(Node node, ReadOnlySpan<byte> ru)
        {
            node.SequenceNumber++;
            Send(node.Sscp, Address(node.Subarea, 0), node.SequenceNumber, false, stackalloc byte[] { (byte)(CategoryFmd | FormatIndicator | OnlyInChain), (byte)(DefiniteResponse1 | ExceptionResponse), 0 }, ru);
        }

        /// <summary>A unit as hex, at most some bytes.</summary>
        private static string Hex(ReadOnlySpan<byte> bytes, int most)
        {
            StringBuilder sb = new StringBuilder(most * 2);
            for (int i = 0; i < bytes.Length && i < most; i++) sb.Append(bytes[i].ToString("X2"));
            return sb.Length == 0 ? "(none)" : sb.ToString();
        }

        /// <summary>A PIU in words for the trace: TH, RH and the first bytes of the unit.</summary>
        private static string Describe(ReadOnlySpan<byte> piu)
        {
            StringBuilder sb = new StringBuilder(96);
            int n = Math.Min(piu.Length, 160);
            for (int i = 0; i < n; i++)
            {
                if (i == Fid1Length || i == Fid1Length + 3) sb.Append(' ');
                sb.Append(piu[i].ToString("X2"));
            }

            if (piu.Length > n) sb.Append("... (").Append(piu.Length).Append(" bytes)");
            return sb.ToString();
        }

        /// <summary>One NCP: its subarea, name and SSCP-PU session.</summary>
        private sealed class Node
        {
            public Node(int subarea, string name)
            {
                Subarea = subarea;
                Name = name;
                ContentsId = new byte[8];
                Ebcdic(name.ToUpperInvariant().PadRight(8), ContentsId);
            }

            public int Subarea { get; }

            public string Name { get; }

            public byte[] ContentsId { get; }

            public bool Active { get; set; }

            public ushort Sscp { get; set; }

            public ushort SequenceNumber { get; set; }

            public bool DataTraffic { get; set; }

            /// <summary>Letters, digits, blank and the national characters in EBCDIC (GA22-7000-4 appendix).</summary>
            private static void Ebcdic(string text, Span<byte> target)
            {
                for (int i = 0; i < target.Length; i++)
                {
                    char c = text[i];
                    target[i] = c switch
                    {
                        >= 'A' and <= 'I' => (byte)(0xC1 + (c - 'A')),
                        >= 'J' and <= 'R' => (byte)(0xD1 + (c - 'J')),
                        >= 'S' and <= 'Z' => (byte)(0xE2 + (c - 'S')),
                        >= '0' and <= '9' => (byte)(0xF0 + (c - '0')),
                        '$' => 0x5B,
                        '#' => 0x7B,
                        '@' => 0x7C,
                        _ => 0x40,
                    };
                }
            }
        }

        /// <summary>
        /// The boundary function for the switched 3274: network addresses to and from its local
        /// addresses, FID1 to and from FID2, and the dial-in (REQCONT) and its end (INOP).
        /// </summary>
        private sealed class Boundary : ISnaPeripheralLink
        {
            private readonly NcpHleNetwork _owner;
            private readonly ushort[] _luAddress;
            private readonly ushort[] _partners = new ushort[MaximumPartners];
            private readonly byte[] _fid2 = new byte[MaximumPiu];
            private int _partnerCount;
            private bool _dialled;
            private ushort _link;
            private Node? _node;
            private bool _contacted;

            public Boundary(NcpHleNetwork owner)
            {
                _owner = owner;
                _luAddress = new ushort[owner._settings.Units];
                Sna = new Ibm3274Sna(this, owner._settings.Units, owner._settings.DisplayModel);
            }

            public event SdlcMessageReceived? MessageReceived;

            public event SdlcLinkReset? LinkReset;

            public event SdlcAnswering? Answering;

            public Ibm3274Sna Sna { get; }

            public ushort PuAddress { get; private set; }

            /// <summary>Whether a network address is the 3274's PU or one of its LUs.</summary>
            public bool Owns(ushort address)
            {
                if (address == 0) return false;
                if (address == PuAddress) return true;
                for (int i = 0; i < _luAddress.Length; i++)
                {
                    if (_luAddress[i] == address) return true;
                }

                return false;
            }

            public void Report(string message) => _owner.Report(message);

            /// <summary>A FID2 PIU from the 3274: to FID1 for the host.</summary>
            public bool Send(ReadOnlySpan<byte> message)
            {
                if (message.Length < 9 || (message[0] & FidMask) != Fid2)
                {
                    _owner.Report("NCP high-level emulation: the 3274 sent " + message.Length + " bytes that are not a FID2 PIU; dropped.");
                    return true;
                }

                // FID2 (page 2-2): byte 0 FID, mapping field, ODAI, EFI; byte 2 DAF', byte 3 OAF',
                // bytes 4-5 SNF. FID1: the same mapping and flow, the 16-bit addresses, SNF, DCF.
                byte daf = message[2];
                byte oaf = message[3];
                if (daf >= _partnerCount || _partners[daf] == 0)
                {
                    _owner.Report("NCP high-level emulation: the 3274 sent to local address " + daf + ", which has no host partner; dropped.");
                    return true;
                }

                ushort origin = oaf == 0 ? PuAddress : oaf >= 2 && oaf - 2 < _luAddress.Length ? _luAddress[oaf - 2] : (ushort)0;
                if (origin == 0)
                {
                    _owner.Report("NCP high-level emulation: the 3274's local address " + oaf + " has no network address (no ANA for it); its PIU is dropped.");
                    return true;
                }

                int length = message.Length - 6;
                Span<byte> piu = stackalloc byte[Fid1Length + length];
                piu[0] = (byte)(Fid1 | (message[0] & MappingAndEfiMask));
                piu[1] = 0;
                BinaryPrimitives.WriteUInt16BigEndian(piu.Slice(2), _partners[daf]);
                BinaryPrimitives.WriteUInt16BigEndian(piu.Slice(4), origin);
                piu[6] = message[4];
                piu[7] = message[5];
                BinaryPrimitives.WriteUInt16BigEndian(piu.Slice(8), (ushort)length);
                message.Slice(6).CopyTo(piu.Slice(Fid1Length));
                _owner.ToHost(piu);
                return true;
            }

            /// <summary>A FID1 PIU from the host for the 3274: to FID2.</summary>
            public void FromHost(ReadOnlySpan<byte> piu)
            {
                if (!_contacted)
                {
                    _owner.Report("NCP high-level emulation: a PIU for the switched 3274 before it was contacted; dropped.");
                    return;
                }

                ushort daf = BinaryPrimitives.ReadUInt16BigEndian(piu.Slice(2));
                ushort oaf = BinaryPrimitives.ReadUInt16BigEndian(piu.Slice(4));
                byte local = 0;
                if (daf != PuAddress)
                {
                    for (int i = 0; i < _luAddress.Length; i++)
                    {
                        if (_luAddress[i] == daf) local = (byte)(i + 2);
                    }
                }

                // The SSCP is local address 0 (it sends ACTPU, which comes first); each other
                // partner, a primary LU, gets the next one.
                int partner = 0;
                while (partner < _partnerCount && _partners[partner] != oaf) partner++;
                if (partner == _partnerCount)
                {
                    if (_partnerCount == MaximumPartners)
                    {
                        _owner.Report("NCP high-level emulation: more than " + MaximumPartners + " host partners talk to the 3274; dropped.");
                        return;
                    }

                    _partners[_partnerCount++] = oaf;
                }

                int length = piu.Length - Fid1Length;
                Span<byte> fid2 = _fid2.AsSpan(0, 6 + length);
                fid2[0] = (byte)(Fid2 | (piu[0] & MappingAndEfiMask));
                fid2[1] = 0;
                fid2[2] = local;
                fid2[3] = (byte)partner;
                fid2[4] = piu[6];
                fid2[5] = piu[7];
                piu.Slice(Fid1Length).CopyTo(fid2.Slice(6));
                MessageReceived?.Invoke(fid2);
            }

            /// <summary>ANA for the 3274's PU: the LU addresses in order, local addresses 2, 3, ...</summary>
            public void Assign(ushort pu, ReadOnlySpan<byte> addresses)
            {
                if (!_dialled || (pu != PuAddress && PuAddress != 0))
                {
                    _owner.Trace("ANA for X'" + pu.ToString("X4") + "', not the switched 3274 (X'" + PuAddress.ToString("X4") + "'): kept by no part of the emulation");
                    return;
                }

                PuAddress = pu;
                int count = Math.Min(addresses.Length / 2, _luAddress.Length);
                if (addresses.Length / 2 > _luAddress.Length)
                {
                    _owner.Report("NCP high-level emulation: ANA gives " + (addresses.Length / 2) + " LU addresses, the 3274 has " + _luAddress.Length + " units; the rest are not used.");
                }

                for (int i = 0; i < count; i++) _luAddress[i] = BinaryPrimitives.ReadUInt16BigEndian(addresses.Slice(2 * i));
            }

            /// <summary>FNA: the addresses of a resource are free again.</summary>
            public void Free(ushort target)
            {
                if (target != PuAddress && target != 0) return;
                for (int i = 0; i < _luAddress.Length; i++) _luAddress[i] = 0;
            }

            /// <summary>CONTACT: true when it is the 3274 that dialled in; the link to it is set (the 3274 sees SNRM).</summary>
            public bool Contact(ushort station)
            {
                if (!_dialled) return false;
                if (PuAddress != 0 && station != PuAddress) return false;
                PuAddress = station;
                _contacted = true;
                _partnerCount = 0;
                LinkReset?.Invoke();
                return true;
            }

            /// <summary>DISCONTACT of the 3274: the link ends.</summary>
            public void Discontact(ushort station)
            {
                if (station != PuAddress || PuAddress == 0) return;
                _contacted = false;
                _partnerCount = 0;
                LinkReset?.Invoke();
            }

            /// <summary>The link the 3274 dialled in on went: it is no longer connected.</summary>
            public void LinkGone(ushort link)
            {
                if (!_dialled || link != _link) return;
                _dialled = false;
                _contacted = false;
                PuAddress = 0;
                LinkReset?.Invoke();
            }

            /// <summary>One pass: the units hand over, and a display switched on dials in.</summary>
            public void Pass()
            {
                Answering?.Invoke();
                bool anyOn = false;
                ReadOnlySpan<Ibm3274SnaUnit> units = Sna.Units;
                for (int i = 0; i < units.Length; i++) anyOn |= units[i].PowerOn;
                if (anyOn && !_dialled) Dial();
                else if (!anyOn && _dialled && _node != null && _node.Active) HangUp();
            }

            /// <summary>
            /// A display was switched on: the 3274 connects in on the first link that accepts
            /// incoming calls, and its NCP sends REQCONT with the 3274's XID information field
            /// (GA27-3136-5 page 4-137; GA23-0061-2 page 5-59).
            /// </summary>
            private void Dial()
            {
                ushort link = _owner.ConnectInLink();
                if (link == 0) return;
                Node? node = _owner.NodeOf(link);
                if (node == null || !node.Active) return;
                _dialled = true;
                _link = link;
                _node = node;
                Span<byte> ru = stackalloc byte[11];
                ru[0] = NsHeader0;
                ru[1] = NsHeader1;
                ru[2] = RequestContact;
                BinaryPrimitives.WriteUInt16BigEndian(ru.Slice(3), link);
                Ibm3274SdlcStation.WriteIdentification(ru.Slice(5), _owner._settings.TerminalId);
                _owner.SendNodeRequest(node, ru);
            }

            /// <summary>
            /// The last display went: the connection is lost, and the NCP reports the station
            /// inoperative (INOP, page 4-92, reason X'1': loss of contact or connection).
            /// </summary>
            private void HangUp()
            {
                Node node = _node!;
                ushort station = PuAddress != 0 ? PuAddress : _link;
                _dialled = false;
                _contacted = false;
                _owner.SendNodeRequest(node, stackalloc byte[] { NsHeader0, NsHeader1, Inoperative, (byte)(station >> 8), (byte)station, 0x01 });
                PuAddress = 0;
                for (int i = 0; i < _luAddress.Length; i++) _luAddress[i] = 0;
                LinkReset?.Invoke();
            }
        }
    }
}
