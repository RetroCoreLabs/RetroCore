//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.Econet.Aun
{
    /// <summary>
    /// Joins an Econet bus to stations that are reached over UDP.
    /// </summary>
    /// <remarks>
    /// On Econet a message takes four frames: scout, scout acknowledge, data, final acknowledge (Acorn, "Econet
    /// Advanced User Guide", "Frames and the four-way handshake"). AUN sends it as one UDP message and gets one
    /// back, an acknowledgement or a rejection (Acorn, "AUN Manager's Guide", "Technical information"). The
    /// gateway makes up the frames that AUN does not have:
    ///  - The machine sends: its scout is acknowledged at once, without knowing whether anybody listens, because
    ///    AUN has no question for that. The final acknowledge is given only when the far side has acknowledged. A
    ///    rejection or no answer gives none, and the machine then reports a network error.
    ///  - The machine receives: it is given the scout, then the data, and must acknowledge both. The far side gets
    ///    an acknowledgement after that, and a rejection when the machine does not listen or does not acknowledge.
    ///
    /// The layout of the UDP message, the types and the numbering are from J. G. Harston, "Econet over IP". The
    /// numbers in answers are compared, so a late answer to an old message is not taken for a new one.
    ///
    /// The gateway handles one exchange at a time, as the cable does. Messages that arrive meanwhile wait in a
    /// small queue. It sends nothing a second time over UDP: the software of the machine repeats the whole
    /// message when the final acknowledge does not come.
    ///
    /// Only one net is known, net 0, "the net the station is on". Frames to other nets are not carried.
    ///
    /// With <see cref="EconetWireFormat.BeebEmRaw"/> none of this applies: every frame is one UDP message as it
    /// is, and the machines at both ends make all four frames themselves.
    /// </remarks>
    public sealed class EconetAunGateway : EconetDevice
    {
        /// <summary>
        /// Told about every AUN message the gateway sends, for diagnosis.
        /// </summary>
        /// <param name="type">
        /// The type of the message.
        /// </param>
        /// <param name="port">
        /// The Econet port.
        /// </param>
        /// <param name="control">
        /// The Econet control byte, with bit 7 set as on the cable.
        /// </param>
        /// <param name="payloadLength">
        /// Data bytes in the message.
        /// </param>
        /// <param name="stage">
        /// Where the gateway stands when the message leaves: 0 no exchange is open; 1 the machine's scout is
        /// acknowledged, its data are awaited; 2 the machine's data are sent, the answer of the far side is
        /// awaited; 3 the same for an immediate operation; 4 a scout is given to the machine, its acknowledge is
        /// awaited; 5 the same for data; 6 an immediate operation is given to the machine, its answer is awaited.
        /// </param>
        /// <param name="firstPayloadByte">
        /// The first data byte, FFFFh when there is none.
        /// </param>
        /// <param name="secondPayloadByte">
        /// The second data byte, FFFFh when there is none.
        /// </param>
        public delegate void AunSendObserver(
            AunPacketType type, byte port, byte control, int payloadLength, byte stage, int firstPayloadByte, int secondPayloadByte);

        // The numbers are given to AunSendObserver and described there.
        private enum Stage : byte
        {
            Idle = 0,
            MachineData = 1,
            RemoteAnswer = 2,
            RemoteImmediateAnswer = 3,
            MachineScoutAck = 4,
            MachineDataAck = 5,
            MachineImmediateAnswer = 6,
        }

        // A message from the network, kept until the machine has it.
        private sealed class Message
        {
            public AunEndpoint From;
            public byte Station;
            public AunPacketType Type;
            public byte Port;
            public byte Control;
            public uint Sequence;
            public long GiveUpAt;
            public int Length;
            public readonly byte[] Data = new byte[MostData];
        }

        // AUN Manager's Guide, "Technical information": the most data in one message.
        private const int MostData = 8192;

        // Frame: to station, to net, from station, from net, then control and port in a scout.
        private const int AddressLength = 4;
        private const int ScoutLength = 6;

        // Immediate operations go to port 0. 82h to 85h (poke and the three calls) have all four frames, the
        // others one question and one answer (Harston, "Econet Packet"). Poke has two addresses in its scout, the
        // calls four bytes. That those four go as type 2, with the extra bytes of the scout in front of the data, is
        // a custom and not in the documents.
        private const byte FirstFourWayOperation = 0x82;
        private const byte LastFourWayOperation = 0x85;
        private const byte PokeOperation = 0x82;
        private const int PokeScoutBytes = 8;
        private const int CallScoutBytes = 4;

        // "Econet over IP": the number goes up by 4 with every new exchange.
        private const uint SequenceStep = 4;

        // Times in milliseconds. A sender on AUN waits at most 5 s for an answer (AUN Manager's Guide). The hardware
        // of a station stops a frame after about 4.5 s (BBC B+ service manual, section 5.11), so no data frame
        // takes longer. The other three are in no document.
        private const long RemoteAnswerTime = 5000;
        private const long DataFrameTime = 4500;
        private const long ScoutTime = 500;             // a machine that has not answered the scout does not listen
        private const long ScoutAgainTime = 100;        // the machine may have been busy with another frame
        private const long MachineDataTime = 1000;
        private const long NewTryTime = 50;             // data follow the scout acknowledge much sooner

        private const int QueueLength = 4;
        private const int NoPayloadByte = 0xFFFF;

        // The broadcast address of the IP network. A program may send to it on any network.
        private const string IpBroadcast = "255.255.255.255";

        private readonly IAunDatagramChannel _channel;
        private readonly byte _localStation;
        private readonly EconetWireFormat _format;

        private readonly AunEndpoint[] _peers = new AunEndpoint[EconetStation.Max + 1];
        private readonly bool[] _hasPeer = new bool[EconetStation.Max + 1];
        private string? _subnetPrefix;                  // "192.168.140."
        private int _subnetPort;
        private readonly AunEndpoint[] _subnetPeers = new AunEndpoint[EconetStation.Max + 1];

        private Stage _stage;
        private byte _remoteStation;                    // the far side of the open exchange
        private long _deadline;
        private long _scoutAgainAt;
        private long _scoutTakenAt;

        // What the machine sends: its scout, with the extra bytes of an immediate operation, and the last number.
        private readonly byte[] _scout = new byte[ScoutLength + PokeScoutBytes];
        private int _scoutLength;
        private uint _sequence;

        // Messages for the machine. The one at _queueHead is the one in hand when the stage is 4, 5 or 6.
        private readonly Message[] _queue = new Message[QueueLength];
        private int _queueHead;
        private int _queueCount;

        private readonly byte[] _datagram = new byte[AunPacket.HeaderSize + MostData];
        private readonly byte[] _frame = new byte[AddressLength + MostData];

        private TimeProvider _clock = TimeProvider.System;
        private long _clockStart;

        /// <summary>
        /// Raised for every AUN message sent, before it leaves. Not raised in raw mode.
        /// </summary>
        public event AunSendObserver? OnAunSend;

        /// <summary>
        /// Makes a gateway and puts it on the bus.
        /// </summary>
        /// <param name="bus">
        /// The bus of the machine.
        /// </param>
        /// <param name="channel">
        /// What carries the UDP messages.
        /// </param>
        /// <param name="localStation">
        /// The station number of the machine, 1 to 254. Only its frames are carried.
        /// </param>
        /// <param name="format">
        /// AUN messages or whole frames.
        /// </param>
        public EconetAunGateway(
            EconetBus bus, IAunDatagramChannel channel, int localStation, EconetWireFormat format = EconetWireFormat.Aun)
            : base(EconetStation.None)
        {
            ArgumentNullException.ThrowIfNull(bus);
            ArgumentNullException.ThrowIfNull(channel);
            CheckStation(localStation, nameof(localStation));
            _channel = channel;
            _localStation = (byte)localStation;
            _format = format;
            for (int i = 0; i < _queue.Length; i++) _queue[i] = new Message();
            _clockStart = _clock.GetTimestamp();

            // The gateway stands in for many stations, so it listens to all frames and not to one number.
            bus.AddDevice(this);
            bus.OnFrameRouted += OnBusFrame;
            channel.OnDatagram += OnDatagram;
        }

        /// <summary>
        /// The clock for the time limits. Normally that of the computer.
        /// </summary>
        public TimeProvider Clock
        {
            get => _clock;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                _clock = value;
                _clockStart = value.GetTimestamp();
            }
        }

        private long Now => (long)_clock.GetElapsedTime(_clockStart).TotalMilliseconds;

        /// <summary>
        /// Reaches every station without an address of its own at the IP address whose last number is the station
        /// number, as AUN does (AUN Manager's Guide, "Technical information").
        /// </summary>
        /// <param name="subnetBase">
        /// The IP address of the subnet, such as "192.168.140.0"; the last number does not count and may be left
        /// out. Null or blank switches this off.
        /// </param>
        /// <param name="port">
        /// The UDP port of these stations. Answers are taken from any port.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The text is not such an address.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The port is not 1 to 65535.
        /// </exception>
        public void SetSubnet(string? subnetBase, int port)
        {
            if (string.IsNullOrWhiteSpace(subnetBase))
            {
                _subnetPrefix = null;
                return;
            }
            if (port < 1 || port > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(port), port, "A UDP port is 1 to 65535.");

            string[] parts = subnetBase.Trim().Split('.');
            bool good = parts.Length == 3 || parts.Length == 4;
            for (int i = 0; good && i < parts.Length; i++) good = IsAddressByte(parts[i], out _);
            if (!good)
                throw new ArgumentException($"\"{subnetBase}\" is not the address of a subnet, such as 192.168.140.0.", nameof(subnetBase));

            string prefix = $"{Plain(parts[0])}.{Plain(parts[1])}.{Plain(parts[2])}.";
            for (int station = EconetStation.Min; station <= EconetStation.Max; station++)
            {
                _subnetPeers[station] = new AunEndpoint(prefix + station, port);
            }
            _subnetPort = port;
            _subnetPrefix = prefix;
        }

        /// <summary>
        /// Gives one station an address of its own. It goes before the subnet.
        /// </summary>
        /// <param name="station">
        /// The station number, 1 to 254.
        /// </param>
        /// <param name="endpoint">
        /// Its address and port. For messages from it to be known, this must be the IP address and not a name.
        /// </param>
        public void MapStation(int station, AunEndpoint endpoint)
        {
            CheckStation(station, nameof(station));
            _peers[station] = endpoint;
            _hasPeer[station] = true;
        }

        /// <summary>
        /// Forgets the open exchange and all waiting messages.
        /// </summary>
        public override void Reset()
        {
            _stage = Stage.Idle;
            _queueCount = 0;
        }

        /// <summary>
        /// Takes a broadcast of the machine from the bus. All other frames come by <see cref="EconetBus.OnFrameRouted"/>.
        /// </summary>
        /// <param name="frame">
        /// The frame.
        /// </param>
        protected override void OnFrameReceived(ReadOnlySpan<byte> frame)
        {
            if (frame.Length < AddressLength || frame[0] != EconetStation.Broadcast || frame[2] != _localStation) return;
            if (_format == EconetWireFormat.BeebEmRaw)
            {
                SendToAll(frame);
                return;
            }

            // One frame, no acknowledge (RISC OS 3 Programmer's Reference Manual, "Econet").
            if (frame.Length < ScoutLength || frame.Length - ScoutLength > MostData) return;
            SendToAll(Encode(AunPacketType.Broadcast, frame[5], frame[4], NextSequence(), [], frame.Slice(ScoutLength)));
        }

        /// <summary>
        /// Ends exchanges that do not go on, and gives the machine the next waiting message. To be called often,
        /// once a picture for example, on the thread of the machine.
        /// </summary>
        public void ServiceTimeouts()
        {
            long now = Now;
            if (_stage == Stage.MachineScoutAck && now < _deadline && now >= _scoutAgainAt)
            {
                _scoutAgainAt = now + ScoutAgainTime;
                GiveScout(_queue[_queueHead]);
            }
            else if (_stage != Stage.Idle && now >= _deadline)
            {
                // The far side is told when it waits. The machine sees that its acknowledge does not come.
                if (_stage >= Stage.MachineScoutAck) RejectHead();
                else _stage = Stage.Idle;
            }

            while (_stage == Stage.Idle && _queueCount != 0)
            {
                if (now >= _queue[_queueHead].GiveUpAt) RejectHead();
                else StartHead();
            }
        }

        // ── From the machine ─────────────────────────────────────────────────

        private void OnBusFrame(int sourceStation, int destStation, ReadOnlySpan<byte> frame)
        {
            if (sourceStation != _localStation || destStation == _localStation) return;
            if (frame.Length < AddressLength || frame[1] != 0 || !TryGetEndpoint(destStation, out AunEndpoint to)) return;

            if (_format == EconetWireFormat.BeebEmRaw)
            {
                _channel.Send(to, frame);
                return;
            }

            // A frame does not say what it is. That follows from the frames before it.
            if (destStation == _remoteStation)
            {
                switch (_stage)
                {
                    case Stage.MachineData when !IsNewTry(frame):
                        SendMachineData(to, frame.Slice(AddressLength));
                        return;
                    case Stage.MachineScoutAck when frame.Length == AddressLength:
                        GiveData(_queue[_queueHead]);
                        return;
                    case Stage.MachineDataAck when frame.Length == AddressLength:
                        AnswerHead(AunPacketType.Ack, []);
                        return;
                    case Stage.MachineImmediateAnswer:
                        if (frame.Length - AddressLength <= MostData)
                            AnswerHead(AunPacketType.ImmediateReply, frame.Slice(AddressLength));
                        return;
                }
            }
            if (frame.Length < ScoutLength) return;

            // The machine starts something new, so whatever was open is over. A message it has not taken yet stays
            // in the queue.
            if (_stage == Stage.MachineDataAck) RejectHead();
            _stage = Stage.Idle;
            TakeScout(to, (byte)destStation, frame);
        }

        // The same scout again, when the machine has missed the acknowledge. Data that look the same come at once.
        private bool IsNewTry(ReadOnlySpan<byte> frame) =>
            Now - _scoutTakenAt >= NewTryTime && frame.SequenceEqual(_scout.AsSpan(0, _scoutLength));

        private void TakeScout(in AunEndpoint to, byte station, ReadOnlySpan<byte> frame)
        {
            byte control = frame[4];
            byte port = frame[5];
            ReadOnlySpan<byte> extra = frame.Slice(ScoutLength);
            _remoteStation = station;

            if (port == EconetPort.Immediate && !IsFourWayOperation(control))
            {
                if (extra.Length > MostData) return;
                _stage = Stage.RemoteImmediateAnswer;
                _deadline = Now + RemoteAnswerTime;
                KeepScout(frame.Slice(0, ScoutLength));
                Send(to, AunPacketType.Immediate, port, control, NextSequence(), [], extra);
                return;
            }

            if (frame.Length > _scout.Length) return;    // no scout is that long
            KeepScout(frame);
            _scoutTakenAt = Now;
            _stage = Stage.MachineData;
            _deadline = _scoutTakenAt + MachineDataTime;
            GiveAcknowledge();
        }

        private void KeepScout(ReadOnlySpan<byte> frame)
        {
            frame.CopyTo(_scout);
            _scoutLength = frame.Length;
        }

        private void SendMachineData(in AunEndpoint to, ReadOnlySpan<byte> data)
        {
            ReadOnlySpan<byte> extra = _scout.AsSpan(ScoutLength, _scoutLength - ScoutLength);
            if (extra.Length + data.Length > MostData)
            {
                _stage = Stage.Idle;    // AUN cannot carry it; the machine gets no final acknowledge
                return;
            }
            _stage = Stage.RemoteAnswer;
            _deadline = Now + RemoteAnswerTime;
            Send(to, AunPacketType.Unicast, _scout[5], _scout[4], NextSequence(), extra, data);
        }

        // Scout acknowledge and final acknowledge are the same four bytes, from the station the scout went to.
        private void GiveAcknowledge() => SendFrame([_scout[2], _scout[3], _scout[0], _scout[1]]);

        // ── From the network ─────────────────────────────────────────────────

        private void OnDatagram(AunEndpoint from, ReadOnlySpan<byte> datagram)
        {
            // Station numbers are not in the message, so a sender without one cannot be passed on. An own
            // broadcast may come back from the network.
            if (!TryGetStation(from, out byte station) || station == _localStation) return;

            if (_format == EconetWireFormat.BeebEmRaw)
            {
                if (datagram.Length >= AddressLength) SendFrame(datagram);
                return;
            }

            if (!AunPacket.TryDecode(datagram, out AunPacketType type, out byte port, out byte control, out uint sequence, out int offset)) return;
            ReadOnlySpan<byte> data = datagram.Slice(offset);
            switch (type)
            {
                case AunPacketType.Ack when IsAnswer(Stage.RemoteAnswer, station, sequence):
                    _stage = Stage.Idle;
                    GiveAcknowledge();
                    break;
                case AunPacketType.Nak when IsAnswer(Stage.RemoteAnswer, station, sequence) || IsAnswer(Stage.RemoteImmediateAnswer, station, sequence):
                    _stage = Stage.Idle;
                    break;
                case AunPacketType.ImmediateReply when IsAnswer(Stage.RemoteImmediateAnswer, station, sequence):
                    if (data.Length > MostData) break;
                    _stage = Stage.Idle;
                    _frame[0] = _scout[2];
                    _frame[1] = _scout[3];
                    _frame[2] = _scout[0];
                    _frame[3] = _scout[1];
                    data.CopyTo(_frame.AsSpan(AddressLength));
                    SendFrame(_frame.AsSpan(0, AddressLength + data.Length));
                    break;
                case AunPacketType.Broadcast:
                case AunPacketType.Unicast:
                case AunPacketType.Immediate:
                    TakeMessage(from, station, type, port, control, sequence, data);
                    break;
            }
        }

        private bool IsAnswer(Stage stage, byte station, uint sequence) =>
            _stage == stage && _remoteStation == station && _sequence == sequence;

        private void TakeMessage(
            in AunEndpoint from, byte station, AunPacketType type, byte port, byte control, uint sequence, ReadOnlySpan<byte> data)
        {
            // The same number again is the same message, sent again because no answer has come yet.
            for (int i = 0; i < _queueCount; i++)
            {
                Message waiting = _queue[(_queueHead + i) % QueueLength];
                if (waiting.Station == station && waiting.Type == type && waiting.Sequence == sequence) return;
            }

            // A machine that waits for this station to acknowledge does not listen to it. Without the rejection two
            // stations that send to each other at the same moment would both wait for the full time.
            bool crossed = type == AunPacketType.Unicast && _stage == Stage.RemoteAnswer && _remoteStation == station;
            if (crossed || data.Length > MostData || _queueCount == QueueLength)
            {
                if (type == AunPacketType.Unicast) Send(from, AunPacketType.Nak, port, control, sequence, [], []);
                return;
            }

            Message message = _queue[(_queueHead + _queueCount) % QueueLength];
            _queueCount++;
            message.From = from;
            message.Station = station;
            message.Type = type;
            message.Port = port;
            message.Control = control;
            message.Sequence = sequence;
            message.GiveUpAt = Now + RemoteAnswerTime;
            message.Length = data.Length;
            data.CopyTo(message.Data);
            if (_stage == Stage.Idle && _queueCount == 1) StartHead();
        }

        // Gives the machine the first frame of the message at the head of the queue.
        private void StartHead()
        {
            Message message = _queue[_queueHead];
            if (message.Type == AunPacketType.Broadcast)
            {
                RemoveHead();
                GiveScoutFrame(message, EconetStation.Broadcast, EconetStation.Broadcast, message.Length);
                return;
            }

            long now = Now;
            _remoteStation = message.Station;
            _deadline = now + ScoutTime;
            _scoutAgainAt = now + ScoutAgainTime;
            _stage = message.Type == AunPacketType.Immediate ? Stage.MachineImmediateAnswer : Stage.MachineScoutAck;
            GiveScout(message);
        }

        private void GiveScout(Message message) =>
            GiveScoutFrame(message, _localStation, 0, message.Type == AunPacketType.Immediate ? message.Length : ScoutBytes(message));

        // To, from, control, port and the bytes that belong into the same frame.
        private void GiveScoutFrame(Message message, byte toStation, byte toNet, int extra)
        {
            Span<byte> frame = extra <= PokeScoutBytes ? stackalloc byte[ScoutLength + extra] : new byte[ScoutLength + extra];
            frame[0] = toStation;
            frame[1] = toNet;
            frame[2] = message.Station;
            frame[3] = 0;
            frame[4] = message.Control;
            frame[5] = message.Port;
            message.Data.AsSpan(0, extra).CopyTo(frame.Slice(ScoutLength));
            SendFrame(frame);
        }

        private void GiveData(Message message)
        {
            _stage = Stage.MachineDataAck;
            _deadline = Now + DataFrameTime;
            int inScout = ScoutBytes(message);
            int length = message.Length - inScout;
            _frame[0] = _localStation;
            _frame[1] = 0;
            _frame[2] = message.Station;
            _frame[3] = 0;
            message.Data.AsSpan(inScout, length).CopyTo(_frame.AsSpan(AddressLength));
            SendFrame(_frame.AsSpan(0, AddressLength + length));
        }

        // How many of the first data bytes belong into the scout: those of an immediate operation.
        private static int ScoutBytes(Message message)
        {
            if (message.Port != EconetPort.Immediate || !IsFourWayOperation(message.Control)) return 0;
            return Math.Min(message.Length, message.Control == PokeOperation ? PokeScoutBytes : CallScoutBytes);
        }

        private static bool IsFourWayOperation(byte control) =>
            control >= FirstFourWayOperation && control <= LastFourWayOperation;

        private void AnswerHead(AunPacketType type, ReadOnlySpan<byte> data)
        {
            Message message = _queue[_queueHead];
            Stage stage = _stage;
            RemoveHead();
            _stage = Stage.Idle;
            Send(message.From, type, message.Port, message.Control, message.Sequence, [], data, stage);
        }

        // Only a data message is rejected: nobody waits for the answer to a broadcast, and for an immediate
        // operation no document has a rejection.
        private void RejectHead()
        {
            if (_queue[_queueHead].Type == AunPacketType.Unicast)
            {
                AnswerHead(AunPacketType.Nak, []);
                return;
            }
            RemoveHead();
            _stage = Stage.Idle;
        }

        private void RemoveHead()
        {
            _queueHead = (_queueHead + 1) % QueueLength;
            _queueCount--;
        }

        // ── Sending ──────────────────────────────────────────────────────────

        private uint NextSequence() => _sequence += SequenceStep;

        private void Send(
            in AunEndpoint to, AunPacketType type, byte port, byte control, uint sequence, ReadOnlySpan<byte> first, ReadOnlySpan<byte> second) =>
            Send(to, type, port, control, sequence, first, second, _stage);

        private void Send(
            in AunEndpoint to, AunPacketType type, byte port, byte control, uint sequence, ReadOnlySpan<byte> data, ReadOnlySpan<byte> more, Stage stage) =>
            _channel.Send(to, Encode(type, port, control, sequence, data, more, stage));

        private ReadOnlySpan<byte> Encode(
            AunPacketType type, byte port, byte control, uint sequence, ReadOnlySpan<byte> first, ReadOnlySpan<byte> second) =>
            Encode(type, port, control, sequence, first, second, _stage);

        // Puts a message together; its data come in two parts.
        private ReadOnlySpan<byte> Encode(
            AunPacketType type, byte port, byte control, uint sequence, ReadOnlySpan<byte> first, ReadOnlySpan<byte> second, Stage stage)
        {
            int length = AunPacket.Encode(_datagram, type, port, control, sequence, first);
            second.CopyTo(_datagram.AsSpan(length));
            length += second.Length;

            if (OnAunSend != null)
            {
                int dataLength = length - AunPacket.HeaderSize;
                OnAunSend(
                    type, port, control, dataLength, (byte)stage,
                    dataLength > 0 ? _datagram[AunPacket.HeaderSize] : NoPayloadByte,
                    dataLength > 1 ? _datagram[AunPacket.HeaderSize + 1] : NoPayloadByte);
            }
            return _datagram.AsSpan(0, length);
        }

        // Every station with an address of its own, and the whole IP network when a subnet is set.
        private void SendToAll(ReadOnlySpan<byte> datagram)
        {
            if (_subnetPrefix != null) _channel.Send(new AunEndpoint(IpBroadcast, _subnetPort), datagram);
            for (int station = EconetStation.Min; station <= EconetStation.Max; station++)
            {
                if (_hasPeer[station] && station != _localStation && !HearsIpBroadcast(_peers[station])) _channel.Send(_peers[station], datagram);
            }
        }

        private bool HearsIpBroadcast(in AunEndpoint peer) =>
            _subnetPrefix != null && peer.Port == _subnetPort && peer.Host.StartsWith(_subnetPrefix, StringComparison.Ordinal);

        // ── Station numbers and IP addresses ─────────────────────────────────

        private bool TryGetEndpoint(int station, out AunEndpoint endpoint)
        {
            endpoint = default;
            if (station < EconetStation.Min || station > EconetStation.Max) return false;
            if (_hasPeer[station]) endpoint = _peers[station];
            else if (_subnetPrefix != null) endpoint = _subnetPeers[station];
            else return false;
            return true;
        }

        private bool TryGetStation(in AunEndpoint from, out byte station)
        {
            for (int i = EconetStation.Min; i <= EconetStation.Max; i++)
            {
                if (_hasPeer[i] && _peers[i].Equals(from))
                {
                    station = (byte)i;
                    return true;
                }
            }
            station = 0;
            return _subnetPrefix != null
                && from.Host.StartsWith(_subnetPrefix, StringComparison.Ordinal)
                && IsAddressByte(from.Host.AsSpan(_subnetPrefix.Length), out station)
                && station >= EconetStation.Min && station <= EconetStation.Max;
        }

        private static bool IsAddressByte(ReadOnlySpan<char> text, out byte value)
        {
            value = 0;
            int number = 0;
            if (text.Length < 1 || text.Length > 3) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (!char.IsAsciiDigit(text[i])) return false;
                number = number * 10 + (text[i] - '0');
            }
            if (number > byte.MaxValue) return false;
            value = (byte)number;
            return true;
        }

        // Without zeros in front, as the network gives addresses.
        private static string Plain(string text)
        {
            IsAddressByte(text, out byte value);
            return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static void CheckStation(int station, string name)
        {
            if (station < EconetStation.Min || station > EconetStation.Max)
                throw new ArgumentOutOfRangeException(name, station, "An Econet station number is 1 to 254.");
        }
    }
}
