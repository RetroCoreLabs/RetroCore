//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// Groups the records of an IEC trace into transfers a user knows: LOAD, SAVE, a directory, a
    /// drive's status, a command, printing. It is given the records one by one, in order.
    /// </summary>
    /// <remarks>
    /// <para><b>What makes a transfer.</b> OPEN of a channel with a name, up to the CLOSE of that
    /// channel (Commodore's KERNAL does LOAD on channel 0 and SAVE on channel 1); one command to or
    /// one reading of channel 15; what is printed to one printer; a note of a file moved without the
    /// bus; a stretch of a program's own transfer code.</para>
    /// <para><b>The C128's fast LOAD</b> is the command U0, $1F and the name on channel 15, answered
    /// by blocks of fast bytes. Their layout is the one the C128 KERNAL ROM reads at F3FBh to F47Fh:
    /// a status byte in front of each block, 2 there in the first block means the file was not found,
    /// 2 or more an error, 1Fh the last block, whose next byte is the number of bytes in it; every
    /// other block carries 254 bytes, the first one starting with the two bytes of the load
    /// address.</para>
    /// <para><b>The byte before ATN.</b> The C128 sends one fast byte just before it pulls ATN, to
    /// tell the drives it can go fast (seen before every command in the recordings of 2026-12-27).
    /// It is no data, so a fast byte to a device counts only when something other than a command
    /// follows it.</para>
    /// <para><b>The answer to it.</b> A drive that can go fast sends one fast byte (00h) back as soon
    /// as it is told to listen, before the first byte of the computer (seen after every LISTEN in the
    /// same recordings). A listener has nothing to send, so that byte is no data either.</para>
    /// </remarks>
    internal sealed class IecTransferReader
    {
        /// <summary>The oldest transfers are dropped beyond this many.</summary>
        internal const int MaxTransfers = 1000;

        /// <summary>The data bytes of the oldest transfers are dropped beyond this many in all.</summary>
        internal const int MaxDataBytes = 4 * 1024 * 1024;

        /// <summary>How: over the lines, bit by bit.</summary>
        private const string Slow = "normal";

        /// <summary>How: with the fast serial lines of the C128, 1571 and 1581.</summary>
        private const string FastSerial = "fast serial";

        private const int RecentLength = 64;
        private const int StatusLength = 256;
        private const int WordsLength = 256;
        private const int FullBlock = 254;
        private const int CommandChannel = 15;
        private const int FirstPrinter = 4;
        private const int LastPrinter = 7;

        /// <summary>A drive's status is an error from this number on (0 and 1 are messages).</summary>
        private const int FirstErrorNumber = 20;

        /// <summary>The number of the version text a drive gives after power-on, which is no error.</summary>
        private const int VersionNumber = 73;

        private readonly List<BusTransfer> _transfers = new List<BusTransfer>();
        private readonly Dictionary<int, BusTransfer> _open = new Dictionary<int, BusTransfer>();
        private readonly List<byte> _words = new List<byte>();   // the name after OPEN, or a command to channel 15
        private readonly List<byte> _status = new List<byte>();  // what channel 15 sends in this turn
        private readonly List<byte> _recent = new List<byte>();  // the last bytes of this turn, for text: events
        private int _nextId = 1;
        private int _oldestWithData;
        private long _dataBytes;

        // Who is called and what for, from the last command bytes.
        private Turn _turn;
        private int _device = -1;
        private int _channel = -1;
        private bool _naming;
        private long _turnBytes;
        private BusTransfer? _current;
        private BusTransferStep? _step;
        private long _turnRecord;
        private ulong _turnTime;

        // A fast byte to a device that is data only if no command follows it.
        private bool _hasHeldByte;
        private bool _tookHeldByte;
        private byte _heldByte;
        private long _heldRecord;
        private ulong _heldTime;

        // The C128's fast LOAD in progress.
        private BusTransfer? _fastLoad;
        private FastPart _fastPart;
        private int _fastLeft;
        private int _fastBlocks;
        private bool _fastFirst;
        private bool _fastLast;

        private BusTransfer? _otherTraffic;
        private BusTransfer? _memoryWrite;
        private int _memoryWriteStart;
        private int _memoryWriteEnd;

        /// <summary>What the computer has asked for with its last commands.</summary>
        private enum Turn
        {
            None,
            Listen,
            Talk,
        }

        /// <summary>What the next byte of a fast LOAD is.</summary>
        private enum FastPart
        {
            Status,
            Count,
            Data,
        }

        /// <summary>Gets the transfers, oldest first.</summary>
        public IReadOnlyList<BusTransfer> Transfers => _transfers;

        /// <summary>Gets the transfer the last record ended, or null.</summary>
        public BusTransfer? JustEnded { get; private set; }

        /// <summary>Gets the device the last commands called, or -1.</summary>
        public int Device => _device;

        /// <summary>Gets the channel the last commands named, or -1.</summary>
        public int Channel => _channel;

        /// <summary>Forgets everything.</summary>
        public void Clear()
        {
            _transfers.Clear();
            _open.Clear();
            _words.Clear();
            _recent.Clear();
            _status.Clear();
            _nextId = 1;
            _oldestWithData = 0;
            _dataBytes = 0;
            _turn = Turn.None;
            _device = -1;
            _channel = -1;
            _naming = false;
            _current = null;
            _step = null;
            _hasHeldByte = false;
            _fastLoad = null;
            _otherTraffic = null;
            _memoryWrite = null;
            JustEnded = null;
        }

        /// <summary>
        /// Says whether the bytes of the present turn end with a text, or ended with it at a byte the
        /// last record brought in along with its own (a fast byte is held back until the next record).
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>True when the last bytes read as this text.</returns>
        public bool RecentEndsWith(string text)
        {
            return EndsWith(text, 0) || (_tookHeldByte && EndsWith(text, 1));
        }

        private bool EndsWith(string text, int before)
        {
            if (text.Length == 0 || text.Length + before > _recent.Count)
            {
                return false;
            }
            int offset = _recent.Count - before - text.Length;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.ToUpperInvariant(text[i]) != char.ToUpperInvariant(IecDecode.Character(_recent[offset + i])))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Takes the next record of the trace.</summary>
        /// <param name="record">The record; line changes and markers are passed over.</param>
        /// <param name="note">For a shortcut note: what it says.</param>
        public void Feed(in BusTraceRecord record, IecShortcutNote? note)
        {
            JustEnded = null;
            _tookHeldByte = false;
            if (record.Kind == BusActivityKind.Command)
            {
                if (note != null)
                {
                    Shortcut(in record, note);
                }
                return;
            }
            if (record.Kind != BusActivityKind.Data && record.Kind != BusActivityKind.Control)
            {
                return;
            }
            switch (record.Address)
            {
                case IecTraceAddress.CommandByte:
                    _hasHeldByte = false;
                    CommandByte(in record);
                    break;
                case IecTraceAddress.ByteToDevice:
                    TakeHeldByte();
                    Data((byte)record.Value, false, record.Member == 1, false, record.Number, record.Time);
                    break;
                case IecTraceAddress.ByteFromDevice:
                    Data((byte)record.Value, true, record.Member == 1, false, record.Number, record.Time);
                    break;
                case IecTraceAddress.FastByteToDevice:
                    TakeHeldByte();
                    _hasHeldByte = true;
                    _heldByte = (byte)record.Value;
                    _heldRecord = record.Number;
                    _heldTime = record.Time;
                    break;
                case IecTraceAddress.FastByteFromDevice:
                    if (_fastLoad != null && _turn == Turn.None && record.Member == _fastLoad.Member)
                    {
                        FastLoadByte((byte)record.Value, in record);
                    }
                    else if (_turn != Turn.Listen)
                    {
                        Data((byte)record.Value, true, false, true, record.Number, record.Time);
                    }
                    break;
                case IecTraceAddress.OtherStart:
                    OtherStarts(in record);
                    break;
                case IecTraceAddress.OtherEnd:
                    OtherEnds(in record);
                    break;
                case IecTraceAddress.NoAnswer:
                    NoAnswer(in record);
                    break;
                case IecTraceAddress.Reset:
                    BrokenOff("broken off by RESET", true, in record);
                    break;
                case IecTraceAddress.NothingSent:
                    NothingSent(in record);
                    break;
            }
        }

        // ── Commands under ATN ──

        private void CommandByte(in BusTraceRecord record)
        {
            IECCommandInfo info = IECCommandInfo.Decode((byte)record.Value);
            switch (info.Command)
            {
                case IECCommand.Listen:
                    StartTurn(Turn.Listen, info.Address, in record);
                    break;
                case IECCommand.Talk:
                    StartTurn(Turn.Talk, info.Address, in record);
                    break;
                case IECCommand.Secondary:
                    _channel = info.Address;
                    _open.TryGetValue(Key(_device, _channel), out _current);
                    break;
                case IECCommand.Open:
                    OpenChannel(info.Address, in record);
                    break;
                case IECCommand.Close:
                    CloseChannel(info.Address, in record);
                    break;
                case IECCommand.Unlisten:
                case IECCommand.Untalk:
                    EndTurn(in record);
                    break;
            }
        }

        private void StartTurn(Turn turn, int device, in BusTraceRecord record)
        {
            EndTurn(in record);
            if (_fastLoad != null)
            {
                // The computer calls again before the last block: it gave the load up. With no fast
                // byte at all it only asked: a drive without fast serial lets the question pass, and
                // the KERNAL then does the LOAD the slow way.
                bool started = _fastLoad.How == FastSerial;
                if (!started)
                {
                    _fastLoad.What = "Ask " + MemberName(_fastLoad.Member) + " for a fast LOAD";
                }
                Finish(_fastLoad, started ? "stopped before the end" : "no fast byte came", started, record.Number, record.Time);
                _fastLoad = null;
            }
            _turn = turn;
            _device = device;
            _channel = -1;
            _current = null;
            _turnRecord = record.Number;
            _turnTime = record.Time;
        }

        private void OpenChannel(int channel, in BusTraceRecord record)
        {
            _channel = channel;
            if (_open.TryGetValue(Key(_device, channel), out BusTransfer? old))
            {
                Finish(old, old.Result.Length > 0 ? old.Result : "opened again without a CLOSE", old.IsFailed, record.Number, record.Time);
            }
            _current = Begin("OPEN channel " + Number(channel) + " of " + MemberName(_device));
            _open[Key(_device, channel)] = _current;
            _naming = true;
        }

        private void CloseChannel(int channel, in BusTraceRecord record)
        {
            _channel = channel;
            if (!_open.TryGetValue(Key(_device, channel), out BusTransfer? transfer))
            {
                return;
            }
            AddStep(transfer, -1, "closes the channel", record.Number, record.Time);
            string result = transfer.Result;
            if (result.Length == 0)
            {
                result = transfer.BytesToDevice > 0 ? "sent" : transfer.BytesFromDevice > 0 ? "read" : "closed";
            }
            Finish(transfer, result, transfer.IsFailed, record.Number, record.Time);
        }

        // UNLISTEN, UNTALK, or the next call without them.
        private void EndTurn(in BusTraceRecord record)
        {
            Turn turn = _turn;
            BusTransfer? transfer = _current;
            _turn = Turn.None;
            if (transfer != null && _step != null)
            {
                _step.End = record.Time;
            }
            if (turn == Turn.Listen)
            {
                EndListen(transfer, in record);
            }
            else if (turn == Turn.Talk)
            {
                EndTalk(transfer, in record);
            }
            _naming = false;
            _words.Clear();
            _recent.Clear();
            _status.Clear();
            _turnBytes = 0;
            _current = null;
            _step = null;
        }

        private void EndListen(BusTransfer? transfer, in BusTraceRecord record)
        {
            if (transfer == null)
            {
                return;
            }
            Touch(transfer, record.Number, record.Time);
            if (_channel == CommandChannel && _words.Count > 0)
            {
                DriveCommand(transfer, in record);
            }
            else if (_naming)
            {
                Named(transfer);
            }
            else if (IsPrinter(_device) && !_open.ContainsKey(Key(_device, _channel)))
            {
                Finish(transfer, "sent", false, record.Number, record.Time);
            }
        }

        private void EndTalk(BusTransfer? transfer, in BusTraceRecord record)
        {
            if (_turnBytes == 0)
            {
                // Called to send and sent nothing: a drive does that for a file it does not have, and
                // the KERNAL then says FILE NOT FOUND.
                transfer ??= Begin("Read channel " + Number(_channel) + " of " + MemberName(_device));
                AddStep(transfer, _device, "sends nothing", _turnRecord, _turnTime);
                Finish(transfer, "nothing came: file not found", true, record.Number, record.Time);
                return;
            }
            if (transfer == null)
            {
                return;
            }
            Touch(transfer, record.Number, record.Time);
            if (_channel == CommandChannel)
            {
                Status(transfer, in record);
            }
        }

        // OPEN with its name: what the channel is for.
        private void Named(BusTransfer transfer)
        {
            string name = IecDecode.Text(_words);
            string drive = MemberName(_device);
            if (_words.Count == 0 && _channel == CommandChannel)
            {
                // Only opens the way to the command channel; each command and each status read on it
                // is a transfer of its own.
                Drop(transfer);
                return;
            }
            if (_words.Count == 0)
            {
                AddStep(transfer, -1, "opens channel " + Number(_channel), _turnRecord, _turnTime);
                return;
            }
            AddStep(transfer, -1, "opens channel " + Number(_channel) + " with the name \"" + name + "\"", _turnRecord, _turnTime);
            if (_channel == 0)
            {
                transfer.What = _words[0] == (byte)'$' ? "Directory of " + drive : "LOAD \"" + name + "\" from " + drive;
            }
            else if (_channel == 1)
            {
                transfer.What = "SAVE \"" + name + "\" to " + drive;
            }
            else
            {
                transfer.What = "OPEN \"" + name + "\" on channel " + Number(_channel) + " of " + drive;
            }
        }

        // ── Channel 15 ──

        private void DriveCommand(BusTransfer transfer, in BusTraceRecord record)
        {
            string drive = MemberName(_device);
            if (_words.Count >= 3 && Starts("U0") && (_words[2] & 0x1F) == 0x1F)
            {
                _words.RemoveRange(0, 3);
                string name = IecDecode.Text(_words);
                transfer.What = "LOAD \"" + name + "\" from " + drive;
                AddStep(transfer, -1, "asks for a fast load of \"" + name + "\" (U0, $1F)", _turnRecord, _turnTime);
                _open.Remove(Key(_device, CommandChannel));
                transfer.How = string.Empty;
                _fastLoad = transfer;
                _fastPart = FastPart.Status;
                _fastFirst = true;
                _fastLast = false;
                _fastBlocks = 0;
                return;
            }
            if (_words.Count >= 6 && Starts("M-W"))
            {
                MemoryWrite(transfer, in record);
                return;
            }
            string said;
            if (_words.Count >= 5 && Starts("M-E"))
            {
                said = "runs its own code at " + Address(3) + " in";
                transfer.What = "Run code at " + Address(3) + " in " + drive;
            }
            else if (_words.Count >= 5 && Starts("M-R"))
            {
                int count = _words.Count >= 6 ? _words[5] : 1;
                said = "asks for " + Number(count) + " bytes of memory at " + Address(3) + " of";
                transfer.What = "Read " + Number(count) + " bytes of memory at " + Address(3) + " of " + drive;
            }
            else
            {
                said = "sends the command \"" + IecDecode.Text(_words) + "\" to";
                transfer.What = "Command \"" + IecDecode.Text(_words) + "\" to " + drive;
            }
            AddStep(transfer, -1, said + " " + drive, _turnRecord, _turnTime);
            Finish(transfer, "sent", false, record.Number, record.Time);
        }

        // M-W writes at most a page's worth of bytes each time; a program that puts code into a drive
        // sends dozens in a row. Those that follow each other in memory are one transfer.
        private void MemoryWrite(BusTransfer transfer, in BusTraceRecord record)
        {
            int start = _words[3] | (_words[4] << 8);
            int count = _words[5];
            BusTransfer? before = _memoryWrite;
            if (before != null && before.Member == _device && start == _memoryWriteEnd
                && _transfers.Count >= 2 && ReferenceEquals(_transfers[_transfers.Count - 2], before)
                && ReferenceEquals(_transfers[_transfers.Count - 1], transfer))
            {
                _transfers.RemoveAt(_transfers.Count - 1);
                _nextId--;
                _open.Remove(Key(_device, CommandChannel));
                if (transfer.How == FastSerial)
                {
                    before.How = FastSerial;
                }
                transfer = before;
            }
            else
            {
                _memoryWriteStart = start;
            }
            _memoryWrite = transfer;
            _memoryWriteEnd = start + count;
            transfer.BytesToDevice += count;
            for (int i = 6; i < _words.Count; i++)
            {
                KeepData(transfer.DataToDevice, _words[i]);
            }
            transfer.What = "Write " + Hex4(_memoryWriteStart) + " to " + Hex4(_memoryWriteEnd - 1) + " in the memory of " + MemberName(_device);
            AddStep(transfer, -1, "writes " + Number(count) + " bytes at " + Hex4(start) + " (M-W)", _turnRecord, _turnTime);
            Finish(transfer, "sent", false, record.Number, record.Time);
        }

        // What channel 15 sent back: "21, READ ERROR,18,00", or the bytes M-R asked for.
        private void Status(BusTransfer transfer, in BusTraceRecord record)
        {
            string text = IecDecode.Text(_status).Trim();
            int number;
            if (text.Length > 3 && text[2] == ',' && int.TryParse(text.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out number))
            {
                transfer.What = "Status of " + MemberName(_device);
                Finish(transfer, text, number >= FirstErrorNumber && number != VersionNumber, record.Number, record.Time);
                return;
            }
            transfer.What = "Answer of " + MemberName(_device) + " on channel 15";
            Finish(transfer, "read", false, record.Number, record.Time);
        }

        // ── Data ──

        // The fast byte that was held back is data after all: something other than ATN followed it.
        private void TakeHeldByte()
        {
            if (_hasHeldByte)
            {
                _hasHeldByte = false;
                _tookHeldByte = true;
                Data(_heldByte, false, false, true, _heldRecord, _heldTime);
            }
        }

        private void Data(byte value, bool fromDevice, bool last, bool fast, long record, ulong time)
        {
            _turnBytes++;
            if (_recent.Count >= RecentLength)
            {
                _recent.RemoveAt(0);
            }
            _recent.Add(value);

            BusTransfer transfer = _current ?? BeginData(fromDevice);
            _current = transfer;
            Touch(transfer, record, time);
            if (fast)
            {
                transfer.How = FastSerial;
            }
            else if (transfer.How.Length == 0)
            {
                transfer.How = Slow;
            }

            bool toCommandChannel = !fromDevice && _channel == CommandChannel;
            if (_naming || toCommandChannel)
            {
                if (_words.Count < WordsLength)
                {
                    _words.Add(value);
                }
                return;
            }
            if (fromDevice && _channel == CommandChannel && _status.Count < StatusLength)
            {
                _status.Add(value);
            }

            if (fromDevice)
            {
                transfer.BytesFromDevice++;
                KeepData(transfer.DataFromDevice, value);
            }
            else
            {
                transfer.BytesToDevice++;
                KeepData(transfer.DataToDevice, value);
            }
            if (_step == null)
            {
                // A program that reads a file byte by byte calls the drive for each: one step.
                int sender = fromDevice ? _device : -1;
                BusTransferStep? newest = LastStep(transfer);
                _step = newest != null && newest.Bytes > 0 && newest.Member == sender ? newest : AddStep(transfer, sender, string.Empty, record, time);
            }
            _step.End = time;
            _step.Bytes++;
            _step.Text = "sends " + _step.Bytes.ToString("N0", CultureInfo.InvariantCulture) + (_step.Bytes == 1 ? " byte" : " bytes");
            if (last && fromDevice && transfer.Result.Length == 0 && _channel != CommandChannel)
            {
                transfer.Result = "OK";
            }
        }

        // Data on a channel no OPEN was seen for: channel 15, a printer, or a transfer that was
        // already going when the recording started.
        private BusTransfer BeginData(bool fromDevice)
        {
            if (_device < 0)
            {
                return Begin("A transfer that was going on when the recording started");
            }
            if (_channel == CommandChannel)
            {
                return Begin((fromDevice ? "Status of " : "Command to ") + MemberName(_device));
            }
            if (!fromDevice && IsPrinter(_device))
            {
                // A program prints line by line, each line a call of its own: one transfer.
                BusTransfer? newest = _transfers.Count > 0 ? _transfers[_transfers.Count - 1] : null;
                if (newest != null && newest.Member == _device && newest.Channel == _channel && newest.IsFinished && !newest.IsFailed)
                {
                    newest.IsFinished = false;
                    return newest;
                }
                return Begin("Print on " + MemberName(_device));
            }
            BusTransfer transfer = Begin((fromDevice ? "Read channel " : "Write channel ") + Number(_channel) + " of " + MemberName(_device));
            _open[Key(_device, _channel)] = transfer;
            return transfer;
        }

        private void FastLoadByte(byte value, in BusTraceRecord record)
        {
            BusTransfer transfer = _fastLoad!;
            Touch(transfer, record.Number, record.Time);
            transfer.How = FastSerial;
            switch (_fastPart)
            {
                case FastPart.Status:
                    FastLoadStatus(transfer, value, in record);
                    return;
                case FastPart.Count:
                    // The first block's count leaves out the two bytes of the load address: the KERNAL
                    // reads those two and then this many more.
                    _fastLeft = _fastFirst ? value + 2 : value;
                    _fastFirst = false;
                    _fastPart = FastPart.Data;
                    if (_fastLeft == 0)
                    {
                        FastLoadBlockDone(transfer, in record);
                    }
                    return;
                default:
                    transfer.BytesFromDevice++;
                    KeepData(transfer.DataFromDevice, value);
                    _fastLeft--;
                    if (_fastLeft == 0)
                    {
                        FastLoadBlockDone(transfer, in record);
                    }
                    return;
            }
        }

        private void FastLoadStatus(BusTransfer transfer, byte status, in BusTraceRecord record)
        {
            if (status == 0x1F)
            {
                _fastLast = true;
                _fastPart = FastPart.Count;
            }
            else if (status >= 2)
            {
                string why = _fastFirst && status == 2 ? "file not found" : "read error, block status " + Number(status);
                AddStep(transfer, transfer.Member, why, record.Number, record.Time);
                _fastLoad = null;
                Finish(transfer, why, true, record.Number, record.Time);
                return;
            }
            else
            {
                _fastFirst = false;
                _fastLeft = FullBlock;
                _fastPart = FastPart.Data;
            }
            if (_step == null || !ReferenceEquals(_step, LastStep(transfer)))
            {
                _step = AddStep(transfer, transfer.Member, string.Empty, record.Number, record.Time);
            }
        }

        private void FastLoadBlockDone(BusTransfer transfer, in BusTraceRecord record)
        {
            _fastBlocks++;
            _step!.Text = "sends " + Number(_fastBlocks) + (_fastBlocks == 1 ? " block, " : " blocks, ")
                + transfer.BytesFromDevice.ToString("N0", CultureInfo.InvariantCulture) + " bytes, each with a good block status";
            _step.End = record.Time;
            _step.Bytes = transfer.BytesFromDevice;
            _fastPart = FastPart.Status;
            if (_fastLast)
            {
                _fastLoad = null;
                _step = null;
                Finish(transfer, "OK", false, record.Number, record.Time);
            }
        }

        // ── Everything else ──

        private void Shortcut(in BusTraceRecord record, IecShortcutNote note)
        {
            int device = (int)record.Address;
            BusTransfer transfer = Begin(string.Empty, record.Number, record.Time);
            bool load = note.What == IecShortcut.Load;
            transfer.Member = device;
            transfer.Channel = load ? 0 : 1;
            transfer.What = load && note.FileName.StartsWith('$')
                ? "Directory of " + MemberName(device)
                : (load ? "LOAD \"" : "SAVE \"") + note.FileName + (load ? "\" from " : "\" to ") + MemberName(device);
            transfer.How = "shortcut, not on the bus";
            if (load)
            {
                transfer.BytesFromDevice = record.Value;
            }
            else
            {
                transfer.BytesToDevice = record.Value;
            }
            AddStep(transfer, -1, note.Error.Length > 0
                ? "asks the drive straight, without the bus: " + note.Error
                : (load ? "takes the file straight into" : "gives the file straight from") + " memory, without the bus", record.Number, record.Time);
            Finish(transfer, note.Error.Length > 0 ? note.Error : "OK", note.Error.Length > 0, record.Number, record.Time);
        }

        private void OtherStarts(in BusTraceRecord record)
        {
            if (_fastLoad != null)
            {
                return;   // the CLK changes of a fast load whose bytes nobody handed over
            }
            _otherTraffic = Begin("A program's own transfer code" + (_device >= 0 ? " with " + MemberName(_device) : string.Empty), record.Number, record.Time);
            _otherTraffic.How = "own transfer code";
            _otherTraffic.Channel = -1;
            AddStep(_otherTraffic, -1, "the lines move in a way that is not the standard byte protocol; no bytes are read", record.Number, record.Time);
        }

        private void OtherEnds(in BusTraceRecord record)
        {
            BusTransfer? transfer = _otherTraffic;
            _otherTraffic = null;
            if (transfer != null)
            {
                LastStep(transfer)!.End = record.Time;
                Finish(transfer, "bytes not read, " + record.Value.ToString("N0", CultureInfo.InvariantCulture) + " CLK pulses", false, record.Number, record.Time);
            }
        }

        // The device that was told to talk sent no byte and the listener has given up. With nothing
        // sent in the whole turn that is a file the drive does not have, and the turn is over: the
        // computer says nothing more on the bus. After bytes it is left as it is: that was not seen.
        private void NothingSent(in BusTraceRecord record)
        {
            if (_turn == Turn.Talk && _turnBytes == 0)
            {
                EndTurn(in record);
            }
        }

        private void NoAnswer(in BusTraceRecord record)
        {
            _device = record.Member;
            BusTransfer? transfer = _current;
            if (transfer == null || transfer.IsFinished)
            {
                transfer = Begin(_device >= 0 ? "Call to " + MemberName(_device) : "Call on an empty bus");
            }
            transfer.How = Slow;
            AddStep(transfer, -1, "calls" + (_device >= 0 ? " device " + Number(_device) : string.Empty) + ", nobody answers", _turnRecord, _turnTime);
            Finish(transfer, "nobody answered", true, record.Number, record.Time);
            _turn = Turn.None;
            _current = null;
            _naming = false;
        }

        private void BrokenOff(string why, bool failed, in BusTraceRecord record)
        {
            for (int i = _transfers.Count - 1; i >= 0; i--)
            {
                if (!_transfers[i].IsFinished)
                {
                    Finish(_transfers[i], why, failed, record.Number, record.Time);
                }
            }
            _open.Clear();
            _turn = Turn.None;
            _device = -1;
            _channel = -1;
            _naming = false;
            _words.Clear();
            _recent.Clear();
            _status.Clear();
            _turnBytes = 0;
            _current = null;
            _step = null;
            _fastLoad = null;
            _otherTraffic = null;
            _hasHeldByte = false;
        }

        /// <summary>
        /// The recording starts again after it was off: what was going on then has no end here.
        /// </summary>
        /// <param name="record">The first record of the new part.</param>
        public void StartAgain(in BusTraceRecord record)
        {
            BrokenOff("the recording was switched off", false, in record);
        }

        // ── Helpers ──

        // A transfer that starts with the present turn.
        private BusTransfer Begin(string what) => Begin(what, _turnRecord, _turnTime);

        private BusTransfer Begin(string what, long record, ulong time)
        {
            if (_transfers.Count >= MaxTransfers)
            {
                Drop(_transfers[0]);
            }
            BusTransfer transfer = new BusTransfer(_nextId++, record, time)
            {
                What = what,
                Member = _device,
                Channel = _channel,
            };
            _transfers.Add(transfer);
            return transfer;
        }

        private void Drop(BusTransfer transfer)
        {
            int at = _transfers.IndexOf(transfer);
            if (at < 0)
            {
                return;
            }
            _transfers.RemoveAt(at);
            if (at < _oldestWithData)
            {
                _oldestWithData--;
            }
            _dataBytes -= KeptBytes(transfer);
            NoLongerOpen(transfer);
            if (at == _transfers.Count)
            {
                _nextId--;   // the newest one: its number is free again
            }
        }

        private void Finish(BusTransfer transfer, string result, bool failed, long record, ulong time)
        {
            Touch(transfer, record, time);
            transfer.Result = result;
            transfer.IsFailed = failed;
            transfer.IsFinished = true;
            NoLongerOpen(transfer);
            JustEnded = transfer;
        }

        // Its channel may have been opened again since, for another transfer that stays.
        private void NoLongerOpen(BusTransfer transfer)
        {
            int key = Key(transfer.Member, transfer.Channel);
            if (_open.TryGetValue(key, out BusTransfer? open) && ReferenceEquals(open, transfer))
            {
                _open.Remove(key);
            }
        }

        private static void Touch(BusTransfer transfer, long record, ulong time)
        {
            transfer.LastRecord = record;
            transfer.End = time;
        }

        private static BusTransferStep AddStep(BusTransfer transfer, int member, string text, long record, ulong time)
        {
            BusTransferStep step = new BusTransferStep(record, time, member, text);
            transfer.Steps.Add(step);
            return step;
        }

        private static BusTransferStep? LastStep(BusTransfer transfer)
        {
            return transfer.Steps.Count > 0 ? transfer.Steps[transfer.Steps.Count - 1] : null;
        }

        // Keeps a data byte, and lets the oldest transfers' bytes go when there are too many in all.
        private void KeepData(List<byte>? data, byte value)
        {
            if (data == null)
            {
                return;
            }
            data.Add(value);
            _dataBytes++;
            while (_dataBytes > MaxDataBytes && _oldestWithData < _transfers.Count)
            {
                BusTransfer oldest = _transfers[_oldestWithData++];
                _dataBytes -= KeptBytes(oldest);
                oldest.ForgetData();
            }
        }

        private static int KeptBytes(BusTransfer transfer)
        {
            return (transfer.DataToDevice?.Count ?? 0) + (transfer.DataFromDevice?.Count ?? 0);
        }

        private static int Key(int device, int channel)
        {
            return (device << 8) | (channel & 0xFF);
        }

        private static bool IsPrinter(int device)
        {
            return device >= FirstPrinter && device <= LastPrinter;
        }

        /// <summary>Gives a device number its name: computer, printer 4, drive 8, device 40.</summary>
        /// <param name="device">The number; -1 is the computer.</param>
        /// <returns>The name.</returns>
        internal static string MemberName(int device)
        {
            if (device < 0)
            {
                return "computer";
            }
            string kind = IsPrinter(device) ? "printer " : (device >= 8 && device <= 30 ? "drive " : "device ");
            return kind + Number(device);
        }

        private bool Starts(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (_words[i] != text[i])
                {
                    return false;
                }
            }
            return true;
        }

        private string Address(int at)
        {
            return Hex4(_words[at] | (_words[at + 1] << 8));
        }

        private static string Hex4(int value)
        {
            return "$" + (value & 0xFFFF).ToString("X4", CultureInfo.InvariantCulture);
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
