//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Buses.Econet.Aun
{
    /// <summary>
    /// Bridges a local <see cref="EconetBus"/> to remote Econet stations over UDP. In AUN mode
    /// it performs the Econet four-way-handshake ↔ AUN collapse (one DATA + one ACK on the wire,
    /// the scout / scout-ack / data-ack halves synthesised locally); in BeebEm-raw mode it
    /// relays whole frames verbatim. The station ↔ endpoint map drives both directions.
    /// </summary>
    /// <remarks>
    /// The four-way model is taken from BeebEm's <c>Econet.cpp</c> <c>fourwaystage</c> machine and
    /// the standard Econet frame formats: a scout is <c>dst,dstnet,src,srcnet,ctrl,port</c> (6
    /// bytes, ctrl bit 7 set), an ack is <c>dst,dstnet,src,srcnet</c> (4 bytes, addresses pointing
    /// back at the sender), and a data frame is <c>dst,dstnet,src,srcnet,…data</c>. AUN strips the
    /// control byte's high bit on the UDP wire; <see cref="AunPacket"/> restores it on decode.
    /// </remarks>
    public sealed class EconetAunGateway : EconetDevice
    {
        /// <summary>Sentinel station for the gateway device itself — never a real station, never addressed.</summary>
        private const int GatewaySentinelStation = 0;

        /// <summary>
        /// Diagnostic callback raised for every AUN datagram the gateway puts on the wire.
        /// </summary>
        /// <param name="type">The AUN packet type sent.</param>
        /// <param name="port">The Econet port byte.</param>
        /// <param name="control">The Econet control byte (bit 7 still set).</param>
        /// <param name="payloadLength">Number of Econet data bytes (no AUN header) in the datagram.</param>
        /// <param name="stage">The four-way stage value the gateway was in when it sent (the raw <c>FourWayStage</c> ordinal).</param>
        /// <param name="firstPayloadByte">The first data byte, or <c>0xFFFF</c> when the payload is empty — lets a tracer spot a scout's <c>[ctrl]</c> leaking into data.</param>
        /// <param name="secondPayloadByte">The second data byte, or <c>0xFFFF</c> when fewer than two — pairs with the first to spot <c>80 99</c>.</param>
        public delegate void AunSendObserver(AunPacketType type, byte port, byte control, int payloadLength, byte stage, int firstPayloadByte, int secondPayloadByte);

        /// <summary>
        /// Raised after each outbound AUN datagram is sent — purely for tracing the four-way collapse
        /// (e.g. catching a scout's <c>[ctrl,port]</c> being forwarded as the file-server payload).
        /// </summary>
        public event AunSendObserver? OnAunSend;

        private readonly IAunDatagramChannel _channel;
        private readonly int _localStation;
        private readonly EconetWireFormat _format;

        // Remote station table. A short linear list (Econet LANs are small) avoids the
        // dictionary enumerator on the broadcast fan-out — and keeps the hot path foreach-free.
        private readonly List<RemoteStation> _remotes = new List<RemoteStation>();

        private byte[] _txBuffer = new byte[AunPacket.HeaderSize + 512];
        private byte[] _rxFrame = new byte[6 + 512];
        private byte[] _rxData = new byte[512];   // saved inbound AUN payload, replayed as the data frame
        private int _rxDataLen;
        private uint _sequence;
        private bool _injecting;     // true while replaying an inbound frame onto the bus (loop guard)

        // ── AUN four-way state ────────────────────────────────────────────────────────
        private FourWayStage _fws;

        // Four-way-handshake timeout (BeebEm Econet.cpp:2144-2163 FOURWAYTIMEOUT). If the gateway is
        // stuck in a non-Idle stage — e.g. it sent the AUN DATA and the peer never ACKs — it MUST
        // fall back to Idle, or it ignores the driver's retry scouts (the default case in AunTx) and
        // the machine hangs forever waiting for a scout-ack. Driven by ServiceTimeouts() once per host
        // poll; the counter restarts whenever the stage advances, so it only fires on a genuine stall.
        private const int FourWayTimeoutTicks = 30;   // ~0.5 s at the 60 Hz host poll, like BeebEm
        private int _fwsTimeoutTicks;
        private FourWayStage _fwsLastSeen;

        private int _peerStation;            // the remote station of the transaction in flight
        private AunEndpoint _peerEndpoint;   // its endpoint
        private byte _txControl;             // control byte of the transaction (bit 7 set)
        private byte _txPort;                // port of the transaction
        private uint _rxSequence;            // sequence of an inbound DATA, echoed in our ACK

        // Optional AUN subnet fallback (RISC OS convention: station N ↔ <subnet>.N). When set, an
        // unmapped station resolves to the subnet host, and an inbound source IP in the subnet
        // resolves back to its last octet as the station. The explicit peer map always wins.
        private string? _subnetPrefix;       // e.g. "192.168.140." (first three octets + dot)
        private int _subnetPort;

        /// <summary>
        /// Create a gateway on <paramref name="bus"/> bridging over <paramref name="channel"/>.
        /// Inbound datagrams are delivered to local station <paramref name="localStation"/>.
        /// </summary>
        /// <param name="bus">The local Econet bus to bridge.</param>
        /// <param name="channel">The datagram transport (UDP, or a test loopback).</param>
        /// <param name="localStation">The local station number inbound frames are addressed to.</param>
        /// <param name="format">The wire format — AUN (default) or BeebEm raw, to match the peer.</param>
        public EconetAunGateway(EconetBus bus, IAunDatagramChannel channel, int localStation, EconetWireFormat format = EconetWireFormat.Aun)
            : base(GatewaySentinelStation)
        {
            _channel = channel;
            _localStation = localStation;
            _format = format;
            bus.AddDevice(this);
            bus.OnFrameRouted += OnBusFrame;
            channel.OnDatagram += OnInboundDatagram;
        }

        /// <summary>
        /// Sets (or clears) the AUN subnet fallback: any station with no explicit map entry resolves to
        /// <c>&lt;subnet-base-first-three-octets&gt;.&lt;station&gt;:&lt;port&gt;</c>, and an inbound source IP in
        /// the subnet resolves back to its last octet as the station (the RISC OS AUN convention).
        /// </summary>
        /// <param name="subnetBase">The subnet base, e.g. <c>192.168.140.0</c>; null/blank clears it.</param>
        /// <param name="port">The UDP port for subnet-mapped stations (defaults to the AUN standard).</param>
        public void SetSubnet(string? subnetBase, int port)
        {
            _subnetPrefix = null;
            if (string.IsNullOrWhiteSpace(subnetBase))
            {
                return;
            }
            int lastDot = subnetBase.LastIndexOf('.');
            if (lastDot <= 0)
            {
                return;   // not a dotted address
            }
            _subnetPrefix = subnetBase.Substring(0, lastDot + 1);   // keep the trailing dot
            _subnetPort = port > 0 ? port : AunEndpoint.AunStandardPort;
        }

        /// <summary>Map a remote station number to its AUN endpoint (both directions).</summary>
        /// <param name="station">The remote station number (1-254).</param>
        /// <param name="endpoint">The host/port the station is reached at.</param>
        public void MapStation(int station, AunEndpoint endpoint)
        {
            for (int i = 0; i < _remotes.Count; i++)
            {
                if (_remotes[i].Station == station)
                {
                    _remotes[i] = new RemoteStation(station, endpoint);
                    return;
                }
            }
            _remotes.Add(new RemoteStation(station, endpoint));
        }

        /// <summary>The gateway never consumes bus frames as a station; outbound is handled by <see cref="OnBusFrame"/>.</summary>
        protected override void OnFrameReceived(ReadOnlySpan<byte> frame)
        {
        }

        /// <summary>
        /// Service the four-way-handshake timeout — call once per host poll (e.g. from
        /// <see cref="EconetUdpLink.Poll"/>). A handshake stuck in a non-Idle stage (the peer never
        /// answered) is forced back to Idle so the driver's retry is treated as a fresh transaction
        /// instead of being ignored — without this the machine hangs. Mirrors BeebEm's FOURWAYTIMEOUT.
        /// </summary>
        public void ServiceTimeouts()
        {
            if (_fws == FourWayStage.Idle)
            {
                _fwsTimeoutTicks = 0;
                _fwsLastSeen = FourWayStage.Idle;
                return;
            }

            // Restart the timer whenever the stage advanced since the last poll — only a genuine
            // stall (no progress for the whole window) trips the timeout.
            if (_fws != _fwsLastSeen)
            {
                _fwsTimeoutTicks = 0;
                _fwsLastSeen = _fws;
            }

            _fwsTimeoutTicks++;
            if (_fwsTimeoutTicks >= FourWayTimeoutTicks)
            {
                _fws = FourWayStage.Idle;
                _fwsLastSeen = FourWayStage.Idle;
                _fwsTimeoutTicks = 0;
            }
        }

        // ── Outbound: local bus frame → UDP ──────────────────────────────────────────

        private void OnBusFrame(int sourceStation, int destStation, ReadOnlySpan<byte> frame)
        {
            if (_injecting) return;            // don't re-process a frame we just injected
            if (frame.Length < 1) return;

            if (_format == EconetWireFormat.BeebEmRaw)
                RawTx(destStation, frame);
            else
                AunTx(destStation, frame);
        }

        /// <summary>BeebEm raw mode: the datagram IS the whole Econet frame, sent verbatim.</summary>
        private void RawTx(int destStation, ReadOnlySpan<byte> frame)
        {
            if (frame.Length < 6) return;
            if (destStation == EconetStation.Broadcast)
            {
                for (int i = 0; i < _remotes.Count; i++) _channel.Send(_remotes[i].Endpoint, frame);
                return;
            }
            for (int i = 0; i < _remotes.Count; i++)
            {
                if (_remotes[i].Station == destStation) { _channel.Send(_remotes[i].Endpoint, frame); return; }
            }
        }

        /// <summary>
        /// AUN mode: drive the four-way handshake. The local ROM emits, per transaction, a scout
        /// then a data frame (outbound), or a scout-ack then a data-ack (replying to an inbound
        /// transaction). The stage — not the frame length — disambiguates them.
        /// </summary>
        private void AunTx(int destStation, ReadOnlySpan<byte> frame)
        {
            // A fresh SCOUT (6 bytes, control bit 7 set) while we are stuck WAITING on the network —
            // the AUN DATA was sent but the peer never ACKed (TxDataSent), or an immediate got no
            // reply (ImmediateSent) — means the driver gave up on that transaction and is retrying.
            // Abandon the dead transaction and treat the scout as a new one, otherwise the gateway
            // silently ignores the retry (the default case below) and the machine hangs. This is the
            // per-frame equivalent of BeebEm's FOURWAYTIMEOUT (Econet.cpp:2144-2163).
            if ((_fws == FourWayStage.TxDataSent || _fws == FourWayStage.ImmediateSent)
                && frame.Length == 6 && (frame[4] & 0x80) != 0)
            {
                _fws = FourWayStage.Idle;
            }

            // Broadcast is a one-shot, no handshake.
            if (destStation == EconetStation.Broadcast)
            {
                byte bcontrol = frame.Length > 4 ? frame[4] : (byte)0x80;
                byte bport = frame.Length > 5 ? frame[5] : (byte)0;
                ReadOnlySpan<byte> bpayload = frame.Length > 6 ? frame.Slice(6) : default;
                for (int i = 0; i < _remotes.Count; i++)
                    SendAun(_remotes[i].Endpoint, AunPacketType.Broadcast, bport, bcontrol, NextSequence(), bpayload);
                return;
            }

            switch (_fws)
            {
                case FourWayStage.Idle:
                    if (!TryGetEndpoint(destStation, out _peerEndpoint)) return;   // unknown peer → drop
                    _peerStation = destStation;
                    _txControl = frame.Length > 4 ? frame[4] : (byte)0x80;
                    _txPort = frame.Length > 5 ? frame[5] : (byte)0;

                    // An immediate op (port 0, control outside 0x82-0x85) is a two-way exchange,
                    // not a four-way: send it as one AUN IMM and await the IMMREP. The immediate
                    // carries its args after the 6-byte header (BeebEm Econet.cpp:1591/1606).
                    if (IsImmediate(frame))
                    {
                        ReadOnlySpan<byte> args = frame.Length > 6 ? frame.Slice(6) : default;
                        SendAun(_peerEndpoint, AunPacketType.Immediate, _txPort, _txControl, NextSequence(), args);
                        _fws = FourWayStage.ImmediateSent;
                        return;
                    }

                    // Otherwise this frame is the SCOUT. The AUN peer never sees a scout; synthesise
                    // the scout-ack back to the ROM and await its data frame.
                    InjectAck(_peerStation);
                    _fws = FourWayStage.TxScoutAcked;
                    break;

                case FourWayStage.TxScoutAcked:
                    // After the scout acknowledge the next frame is the DATA, whatever its length
                    // or first byte. Acorn's Econet Advanced User Guide (October 1983, "The four-way
                    // handshake") lists exactly four frames, scout, acknowledge, data, acknowledge,
                    // and the data frame is the four address bytes followed by the data, so a
                    // two-byte data frame is six bytes long and its byte 4 can have bit 7 set, like a
                    // scout's control byte. A rule here that took such a frame for the scout sent
                    // again swallowed real data (removed 2026-11-22): the DNFS *I AM sends scout then
                    // data with no second scout, read in order from the bus trace.
                    // Send it as one AUN DATA packet; await the remote ACK.
                    ReadOnlySpan<byte> payload = frame.Length > 4 ? frame.Slice(4) : default;
                    SendAun(_peerEndpoint, AunPacketType.Unicast, _txPort, _txControl, NextSequence(), payload);
                    _fws = FourWayStage.TxDataSent;
                    break;

                case FourWayStage.RxScoutSent:
                    // Inbound transaction: the ROM just scout-acked. Hand it the data we are holding.
                    InjectData(_peerStation);
                    _fws = FourWayStage.RxDataSent;
                    break;

                case FourWayStage.RxDataSent:
                    // Inbound transaction: the ROM just data-acked. Tell the remote peer with an AUN ACK.
                    SendAun(_peerEndpoint, AunPacketType.Ack, _txPort, _txControl, _rxSequence, default);
                    _fws = FourWayStage.Idle;
                    break;

                case FourWayStage.ImmediateReceived:
                    // Inbound immediate: the ROM replied — send it back as an AUN IMMREP (the reply
                    // is a 4-byte-header frame + result data).
                    ReadOnlySpan<byte> reply = frame.Length > 4 ? frame.Slice(4) : default;
                    SendAun(_peerEndpoint, AunPacketType.ImmediateReply, _txPort, _txControl, _rxSequence, reply);
                    _fws = FourWayStage.Idle;
                    break;

                default:
                    break;   // TxDataSent / ImmediateSent: waiting on the network — ignore stray frames.
            }
        }

        // ── Inbound: UDP datagram → local bus ────────────────────────────────────────

        private void OnInboundDatagram(AunEndpoint from, ReadOnlySpan<byte> datagram)
        {
            if (_format == EconetWireFormat.BeebEmRaw)
            {
                if (datagram.Length < 6) return;   // a whole Econet frame, injected verbatim
                Inject(datagram);
                return;
            }

            AunRx(from, datagram);
        }

        private void AunRx(AunEndpoint from, ReadOnlySpan<byte> datagram)
        {
            if (!AunPacket.TryDecode(datagram, out AunPacketType type, out byte port, out byte control, out uint sequence, out int payloadOffset))
                return;

            int sourceStation = StationForEndpoint(from);
            ReadOnlySpan<byte> payload = datagram.Slice(payloadOffset);

            switch (type)
            {
                case AunPacketType.Broadcast:
                    InjectBroadcast(sourceStation, control, port, payload);
                    return;

                case AunPacketType.Ack:
                case AunPacketType.Nak:
                    // The remote acknowledged our outbound DATA — release the ROM's final ack.
                    if (_fws == FourWayStage.TxDataSent)
                    {
                        InjectAck(_peerStation);
                        _fws = FourWayStage.Idle;
                    }
                    return;

                case AunPacketType.Unicast:
                    // A remote peer is starting a transaction to us. Drop if we are mid-transaction.
                    if (_fws != FourWayStage.Idle) return;
                    _peerStation = sourceStation;
                    _peerEndpoint = from;
                    _txControl = control;     // bit 7 already restored by AunPacket.TryDecode
                    _txPort = port;
                    _rxSequence = sequence;
                    SaveRxData(payload);
                    // Present the scout to the ROM; its scout-ack arrives back via AunTx.
                    InjectScout(sourceStation, control, port);
                    _fws = FourWayStage.RxScoutSent;
                    return;

                case AunPacketType.Immediate:
                    // A remote immediate op (peek / machine-type / etc.). Present it to the ROM as a
                    // single immediate frame; its reply arrives back via AunTx → an AUN IMMREP.
                    if (_fws != FourWayStage.Idle) return;
                    _peerStation = sourceStation;
                    _peerEndpoint = from;
                    _txControl = control;
                    _txPort = port;
                    _rxSequence = sequence;
                    InjectImmediate(sourceStation, control, port, payload);
                    _fws = FourWayStage.ImmediateReceived;
                    return;

                case AunPacketType.ImmediateReply:
                    // The reply to an immediate we sent — hand it to the ROM and finish.
                    if (_fws == FourWayStage.ImmediateSent)
                    {
                        InjectImmediateReply(_peerStation, payload);
                        _fws = FourWayStage.Idle;
                    }
                    return;

                default:
                    return;   // ImmediateNak etc. not handled yet.
            }
        }

        // ── Frame builders (replayed onto the local bus) ─────────────────────────────

        /// <summary>Inject the 4-byte ack frame addressed back to the local station from <paramref name="peer"/>.</summary>
        private void InjectAck(int peer)
        {
            EnsureRx(4);
            _rxFrame[0] = (byte)_localStation;
            _rxFrame[1] = 0;
            _rxFrame[2] = (byte)peer;
            _rxFrame[3] = 0;
            Inject(_rxFrame.AsSpan(0, 4));
        }

        /// <summary>Inject the 6-byte scout (dst = local, src = peer) that opens an inbound transaction.</summary>
        private void InjectScout(int peer, byte control, byte port)
        {
            EnsureRx(6);
            _rxFrame[0] = (byte)_localStation;
            _rxFrame[1] = 0;
            _rxFrame[2] = (byte)peer;
            _rxFrame[3] = 0;
            _rxFrame[4] = control;
            _rxFrame[5] = port;
            Inject(_rxFrame.AsSpan(0, 6));
        }

        /// <summary>Inject the data frame (dst = local, src = peer, saved AUN payload).</summary>
        private void InjectData(int peer)
        {
            int len = 4 + _rxDataLen;
            EnsureRx(len);
            _rxFrame[0] = (byte)_localStation;
            _rxFrame[1] = 0;
            _rxFrame[2] = (byte)peer;
            _rxFrame[3] = 0;
            Array.Copy(_rxData, 0, _rxFrame, 4, _rxDataLen);
            Inject(_rxFrame.AsSpan(0, len));
        }

        /// <summary>Inject a broadcast frame (dst = 255) to the local station.</summary>
        private void InjectBroadcast(int sourceStation, byte control, byte port, ReadOnlySpan<byte> payload)
        {
            int len = 6 + payload.Length;
            EnsureRx(len);
            _rxFrame[0] = 0xFF;
            _rxFrame[1] = 0xFF;
            _rxFrame[2] = (byte)sourceStation;
            _rxFrame[3] = 0;
            _rxFrame[4] = control;
            _rxFrame[5] = port;
            payload.CopyTo(_rxFrame.AsSpan(6));
            Inject(_rxFrame.AsSpan(0, len));
        }

        /// <summary>Inject an inbound immediate op as a 6-byte-header frame (dst = local, src = peer) + args.</summary>
        private void InjectImmediate(int peer, byte control, byte port, ReadOnlySpan<byte> payload)
        {
            int len = 6 + payload.Length;
            EnsureRx(len);
            _rxFrame[0] = (byte)_localStation;
            _rxFrame[1] = 0;
            _rxFrame[2] = (byte)peer;
            _rxFrame[3] = 0;
            _rxFrame[4] = control;
            _rxFrame[5] = port;
            payload.CopyTo(_rxFrame.AsSpan(6));
            Inject(_rxFrame.AsSpan(0, len));
        }

        /// <summary>Inject the reply to an immediate we sent — a 4-byte-header frame + result data.</summary>
        private void InjectImmediateReply(int peer, ReadOnlySpan<byte> payload)
        {
            int len = 4 + payload.Length;
            EnsureRx(len);
            _rxFrame[0] = (byte)_localStation;
            _rxFrame[1] = 0;
            _rxFrame[2] = (byte)peer;
            _rxFrame[3] = 0;
            payload.CopyTo(_rxFrame.AsSpan(4));
            Inject(_rxFrame.AsSpan(0, len));
        }

        // An immediate op is a port-0 frame whose 7-bit control is outside 0x02-0x05 (BeebEm
        // Econet.cpp:1606); a file-server request (real port) or those reserved controls are not.
        private static bool IsImmediate(ReadOnlySpan<byte> frame)
        {
            if (frame.Length <= 5 || frame[5] != 0) return false;
            int cb = frame[4] & 0x7F;
            return cb < 0x02 || cb > 0x05;
        }

        /// <summary>Replay a frame onto the local bus, guarding against an outbound re-send loop.</summary>
        private void Inject(ReadOnlySpan<byte> frame)
        {
            _injecting = true;
            try
            {
                SendFrame(frame);
            }
            finally
            {
                _injecting = false;
            }
        }

        // ── AUN datagram send ────────────────────────────────────────────────────────

        private void SendAun(AunEndpoint to, AunPacketType type, byte port, byte control, uint sequence, ReadOnlySpan<byte> payload)
        {
            int needed = AunPacket.HeaderSize + payload.Length;
            if (_txBuffer.Length < needed) _txBuffer = new byte[needed];
            int len = AunPacket.Encode(_txBuffer, type, port, control, sequence, payload);
            _channel.Send(to, _txBuffer.AsSpan(0, len));

            // Diagnostic: report what we put on the wire, and the stage we were in when we did.
            // _fws here is the stage BEFORE the caller's post-send transition — i.e. the stage that
            // decided to send this datagram (so a Unicast reported from TxScoutAcked with payload
            // "80 99" is the scout-as-data bug, caught at the exact branch that produced it).
            if (OnAunSend != null)
            {
                int b0 = payload.Length > 0 ? payload[0] : 0xFFFF;
                int b1 = payload.Length > 1 ? payload[1] : 0xFFFF;
                OnAunSend(type, port, control, payload.Length, (byte)_fws, b0, b1);
            }
        }

        // ── Helpers ──────────────────────────────────────────────────────────────────

        // AUN sequence numbers run in steps of 4 (RISC OS convention). The exact value only
        // has to be echoed back in the matching ACK, which the peer does.
        private uint NextSequence() => _sequence += 4;

        private bool TryGetEndpoint(int station, out AunEndpoint endpoint)
        {
            // Explicit per-host map wins (a "divert" overrides the subnet).
            for (int i = 0; i < _remotes.Count; i++)
            {
                if (_remotes[i].Station == station) { endpoint = _remotes[i].Endpoint; return true; }
            }
            // Subnet fallback: station N → <subnet>.N.
            if (_subnetPrefix != null)
            {
                endpoint = new AunEndpoint(_subnetPrefix + station.ToString(), _subnetPort);
                return true;
            }
            endpoint = default;
            return false;
        }

        private int StationForEndpoint(AunEndpoint endpoint)
        {
            for (int i = 0; i < _remotes.Count; i++)
            {
                if (_remotes[i].Endpoint.Equals(endpoint)) return _remotes[i].Station;
            }
            // Subnet fallback: a source IP in the subnet is station = its last octet.
            if (_subnetPrefix != null && endpoint.Host != null && endpoint.Host.StartsWith(_subnetPrefix, StringComparison.Ordinal))
            {
                string tail = endpoint.Host.Substring(_subnetPrefix.Length);
                int dot = tail.IndexOf('.');
                if (dot >= 0) tail = tail.Substring(0, dot);
                int station;
                if (int.TryParse(tail, out station) && station >= 1 && station <= 254)
                {
                    return station;
                }
            }
            return 0;
        }

        private void SaveRxData(ReadOnlySpan<byte> payload)
        {
            if (_rxData.Length < payload.Length) _rxData = new byte[payload.Length];
            payload.CopyTo(_rxData);
            _rxDataLen = payload.Length;
        }

        private void EnsureRx(int length)
        {
            if (_rxFrame.Length < length) _rxFrame = new byte[length];
        }

        private readonly struct RemoteStation
        {
            public readonly int Station;
            public readonly AunEndpoint Endpoint;

            public RemoteStation(int station, AunEndpoint endpoint)
            {
                Station = station;
                Endpoint = endpoint;
            }
        }

        /// <summary>The Econet four-way handshake stages, as bridged to the collapsed AUN exchange.</summary>
        private enum FourWayStage : byte
        {
            /// <summary>No transaction in flight.</summary>
            Idle = 0,

            /// <summary>Outbound: we acked the ROM's scout locally; waiting for it to send the data frame.</summary>
            TxScoutAcked = 1,

            /// <summary>Outbound: we sent the AUN DATA; waiting for the remote AUN ACK.</summary>
            TxDataSent = 2,

            /// <summary>Inbound: we presented the scout to the ROM; waiting for its scout-ack.</summary>
            RxScoutSent = 3,

            /// <summary>Inbound: we handed the data to the ROM; waiting for its data-ack.</summary>
            RxDataSent = 4,

            /// <summary>Outbound: we sent an AUN immediate; waiting for the remote immediate-reply.</summary>
            ImmediateSent = 5,

            /// <summary>Inbound: we presented an immediate to the ROM; waiting for its reply.</summary>
            ImmediateReceived = 6,
        }
    }
}
