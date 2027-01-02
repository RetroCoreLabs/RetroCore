//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// An ATA / IDE channel's one trace: the bus activity window's source and the recorder the
    /// <c>bus.*</c> commands and the MCP tools use. Every task-file register access and every
    /// word over the data port, named by the drive selected at the time.
    /// </summary>
    /// <remarks>
    /// <para>For the window: one position per task-file register (Data through Status/Command),
    /// an <see cref="BusActivityKind.IoRead"/> or <see cref="BusActivityKind.IoWrite"/> sample per
    /// register access, a <see cref="BusActivityKind.Data"/> sample per word over the data port,
    /// and a <see cref="BusActivityKind.Command"/> sample for a write to the Command register.</para>
    /// <para>For the trace, each record has Address = the register offset (0 = data port, 7 =
    /// Status on a read and Command on a write), Value = the byte (or the whole word for the data
    /// port), Kind = <see cref="BusActivityKind.IoRead"/> or <see cref="BusActivityKind.IoWrite"/>
    /// (a data word keeps its direction), or <see cref="BusActivityKind.Command"/> for a Command
    /// write, and Member = the selected drive, 0 (master) or 1 (slave).</para>
    /// <para>Built on the channel's shareable <see cref="AtaBus.OnBusActivity"/> event, joined only
    /// while the trace records or a window watches (<see cref="TracedBusActivitySourceBase"/>).
    /// The control block register is position 8: Device Control on a write, Alternate Status on
    /// a read (ATA-3, X3T13/2008D revision 7b, 5.2.7 and 5.2.1); a Device Control write is read
    /// as its SRST and nIEN bits.</para>
    /// <para>While it records, the same accesses go to an <see cref="AtaTransferReader"/>, which tells them as
    /// transfers: one for each command.</para>
    /// </remarks>
    public sealed class AtaBusActivitySource : TracedBusActivitySourceBase, IBusTransferSource, IBusEventSource, IBusMemberSource, IBusFilterFields
    {
        // The keys this bus's own recording test takes as keeping terms.
        private static readonly string[] s_ownFilterKeys = { "reg", "register", "kind", "drive" };

        // What this bus can filter on, in the order of the Field* constants. The number of reg: is the register's
        // offset (0 to 8), as RegisterBits names them; those of kind: are the FieldKind* constants.
        private static readonly BusFilterField[] s_filterFields =
        {
            BusFilterField.OfNames("kind", "what happened", new[]
            {
                new BusFilterValue("read", 1L << FieldKindRead, "a task-file register is read"),
                new BusFilterValue("write", 1L << FieldKindWrite, "a task-file register is written"),
                new BusFilterValue("command", 1L << FieldKindCommand, "a command is written to the Command register"),
                new BusFilterValue("data", 1L << FieldKindData, "a word goes through the data port"),
            }),
            BusFilterField.OfNames("reg", "the register", new[]
            {
                new BusFilterValue("data", 1L << 0, "the data port", "0"),
                new BusFilterValue("error", 1L << 1, "Error when read, Features when written", "features", "1"),
                new BusFilterValue("count", 1L << 2, "Sector Count", "sector-count", "2"),
                new BusFilterValue("lba-low", 1L << 3, "LBA Low, or Sector Number", "sector", "3"),
                new BusFilterValue("lba-mid", 1L << 4, "LBA Mid, or Cylinder Low", "cylinder-low", "4"),
                new BusFilterValue("lba-high", 1L << 5, "LBA High, or Cylinder High", "cylinder-high", "5"),
                new BusFilterValue("drive-head", 1L << 6, "Drive/Head, or Device", "device", "6"),
                new BusFilterValue("status", 1L << 7, "Status when read, Command when written", "command", "7"),
                new BusFilterValue("control", 1L << ControlPosition, "Device Control when written, Alternate Status when read", "device-control", "alt-status", "alternate-status", "8"),
            }, "register"),
            BusFilterField.OfNames("drive", "the drive that is selected", new[]
            {
                new BusFilterValue("master", 1L << 0, "drive 0", "0"),
                new BusFilterValue("slave", 1L << 1, "drive 1", "1"),
            }, "who"),
            BusFilterField.OfNames("dir", "which way the byte or word goes", new[]
            {
                new BusFilterValue("in", 1L << 0, "from the drive to the computer"),
                new BusFilterValue("out", 1L << 1, "from the computer to the drive"),
            }),
            BusFilterField.OfHex("value", "the byte, or the word of the data port", 0, 0xFFFF),
        };

        private const int FieldKind = 0;
        private const int FieldRegister = 1;
        private const int FieldDrive = 2;
        private const int FieldDirection = 3;
        private const int FieldValue = 4;

        private const int FieldKindRead = 0;
        private const int FieldKindWrite = 1;
        private const int FieldKindCommand = 2;
        private const int FieldKindData = 3;

        /// <summary>The task file's eight registers, then the control block register.</summary>
        private const int RegisterCount = 9;

        /// <summary>The control block register's position.</summary>
        private const int ControlPosition = 8;

        // The filter's kinds, one bit each, never overlapping: a register read, a register
        // write (not the Command register), a word over the data port either way, a command.
        private const int KindRead = 1;
        private const int KindWrite = 2;
        private const int KindCommand = 4;
        private const int KindData = 8;
        private const int AllKindBits = KindRead | KindWrite | KindCommand | KindData;

        private readonly AtaBus _bus;
        private readonly AtaBusActivity _handler;
        private readonly AtaTransferReader _transfers;
        private int _registerMask = 0x1FF;  // bit N = record register N
        private int _kindMask = AllKindBits;
        private int _driveMask = 3;         // bit 0 = master, bit 1 = slave

        /// <summary>Build the source over a channel.</summary>
        /// <param name="name">Picker name, normally "IDE".</param>
        /// <param name="bus">The channel.</param>
        public AtaBusActivitySource(string name, AtaBus bus)
            : base(name, "Register", RegisterCount,
                BusActivityKind.IoRead | BusActivityKind.IoWrite | BusActivityKind.Data | BusActivityKind.Command,
                ringCapacity: 4096)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _handler = OnAccess;
            _transfers = new AtaTransferReader(this);
        }

        /// <inheritdoc/>
        public IReadOnlyList<BusTransfer> Transfers => _transfers.Book.Read();

        /// <inheritdoc/>
        public string EventHelp => BusTransferBook.EventHelp;

        /// <inheritdoc/>
        public string MemberName(int member) => _transfers.MemberName(member);

        /// <inheritdoc/>
        public void ReadMembers(List<BusMember> into) => _transfers.ReadMembers(_bus, into);

        /// <inheritdoc/>
        public bool CheckEventTerm(in BusTraceFilterTerm term, out string error)
        {
            if (term.Key != "text" && (_kindMask != AllKindBits || _registerMask != 0x1FF))
            {
                error = "The trace's filter (" + FilterText + ") leaves out accesses that '" + term.Key + "' needs.";
                return false;
            }
            return BusTransferBook.CheckEventTerm(in term, out error);
        }

        /// <inheritdoc/>
        public bool EventMatches(IReadOnlyList<BusTraceFilterTerm> terms, in BusTraceRecord record)
        {
            return _transfers.Book.EventMatches(terms, in record);
        }

        /// <inheritdoc/>
        public string DescribeEvent(in BusTraceRecord record) => _transfers.Book.DescribeEvent(in record);

        /// <inheritdoc/>
        public override string FilterHelp =>
            "reg:<data, error, features, count, lba-low, lba-mid, lba-high, drive-head, status, command, control (Device Control and Alternate Status), or 0-8>  " +
            "kind:read,write,data,command (read and write are the task-file registers, data the data port)  drive:0,1 (master, slave). Example: kind:command";

        /// <inheritdoc/>
        public override string DescribePosition(ulong position)
        {
            switch (position)
            {
                case 0: return "Data";
                case 1: return "Error / Features";
                case 2: return "Sector count";
                case 3: return "LBA low";
                case 4: return "LBA mid";
                case 5: return "LBA high";
                case 6: return "Drive / head";
                case 7: return "Status / Command";
                case 8: return "Alternate status / Device control";
                default: return "register " + position;
            }
        }

        /// <inheritdoc/>
        public override string DescribeSample(BusActivitySample sample)
        {
            switch (sample.Kind)
            {
                case BusActivityKind.Command:
                    return "command 0x" + sample.Value.ToString("X2", CultureInfo.InvariantCulture);
                case BusActivityKind.Data:
                    return "data word 0x" + sample.Value.ToString("X4", CultureInfo.InvariantCulture);
                case BusActivityKind.IoWrite:
                    return "write " + WriteName(sample.Position) + " = 0x" + sample.Value.ToString("X2", CultureInfo.InvariantCulture);
                default:
                    return "read " + ReadName(sample.Position) + " = 0x" + sample.Value.ToString("X2", CultureInfo.InvariantCulture);
            }
        }

        /// <inheritdoc/>
        public override string DescribeRecord(in BusTraceRecord record)
        {
            string drive = record.Member == 1 ? "slave:  " : "master: ";
            if (record.Kind == BusActivityKind.Command)
            {
                return drive + "command " + record.Value.ToString("X2", CultureInfo.InvariantCulture) + "h ("
                    + AtaBusSniffer.DecodeCommand((byte)record.Value) + ")";
            }
            bool write = record.Kind == BusActivityKind.IoWrite;
            if (record.Address == 0)
            {
                return drive + (write ? "data out " : "data in  ") + record.Value.ToString("X4", CultureInfo.InvariantCulture) + "h";
            }
            string text = drive + (write ? "write " + WriteName(record.Address) : "read  " + ReadName(record.Address))
                + " = " + record.Value.ToString("X2", CultureInfo.InvariantCulture) + "h";
            return write && record.Address == ControlPosition ? text + " (" + DeviceControlBits((byte)record.Value) + ")" : text;
        }

        /// <inheritdoc/>
        public IReadOnlyList<BusFilterField> FilterFields => s_filterFields;

        /// <inheritdoc/>
        public long FilterFieldValue(in BusTraceRecord record, int field)
        {
            // A record holds the register's offset as its address and the selected drive as its member; a write
            // of the Command register has the kind Command (OnAccess).
            bool write = record.Kind != BusActivityKind.IoRead;
            switch (field)
            {
                case FieldKind:
                    return record.Address == 0 ? FieldKindData
                        : record.Kind == BusActivityKind.Command ? FieldKindCommand
                        : write ? FieldKindWrite : FieldKindRead;
                case FieldRegister: return record.Address;
                case FieldDrive: return record.Member;
                case FieldDirection: return write ? 1 : 0;
                case FieldValue: return record.Value;
                default: return BusRecordFilter.NoValue;
            }
        }

        /// <inheritdoc/>
        protected override void Hook()
        {
            _transfers.StartAgain();
            _bus.OnBusActivity += _handler;
        }

        /// <inheritdoc/>
        protected override void Unhook()
        {
            _bus.OnBusActivity -= _handler;
        }

        /// <inheritdoc/>
        protected override string[] OwnFilterKeys => s_ownFilterKeys;

        /// <inheritdoc/>
        protected override bool CheckTerm(in BusTraceFilterTerm term, out string error)
        {
            error = string.Empty;
            string[] values = term.Values;
            switch (term.Key)
            {
                case "reg":
                case "register":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (RegisterBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not an ATA register; use data, error, features, count, lba-low, lba-mid, lba-high, drive-head, status, command, control, or 0-8.";
                            return false;
                        }
                    }
                    return true;
                case "kind":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (KindBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not a kind the IDE channel records; use read, write, data or command.";
                            return false;
                        }
                    }
                    return true;
                case "drive":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (DriveBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not a drive; use 0 (master) or 1 (slave).";
                            return false;
                        }
                    }
                    return true;
                default:
                    error = "The IDE channel filter knows reg:, kind: and drive:; '" + term.Key + ":' is not one of them.";
                    return false;
            }
        }

        /// <inheritdoc/>
        protected override void Compile(IReadOnlyList<BusTraceFilterTerm> terms)
        {
            int registers = 0x1FF;
            int kinds = AllKindBits;
            int drives = 3;
            for (int i = 0; i < terms.Count; i++)
            {
                BusTraceFilterTerm term = terms[i];
                string[] values = term.Values;
                int mask = 0;
                if (term.Key == "kind")
                {
                    for (int v = 0; v < values.Length; v++) mask |= KindBits(values[v]);
                    kinds &= mask;
                }
                else if (term.Key == "drive")
                {
                    for (int v = 0; v < values.Length; v++) mask |= DriveBits(values[v]);
                    drives &= mask;
                }
                else
                {
                    for (int v = 0; v < values.Length; v++) mask |= RegisterBits(values[v]);
                    registers &= mask;
                }
            }
            _registerMask = registers;
            _kindMask = kinds;
            _driveMask = drives;
        }

        /// <summary>One register or data-port access. Emulation thread.</summary>
        /// <param name="register">Which register.</param>
        /// <param name="value">Byte, or the full word for the data port.</param>
        /// <param name="isWrite">Direction.</param>
        private void OnAccess(AtaRegister register, ushort value, bool isWrite)
        {
            int offset = (byte)register;
            // Offset 7 is Status on a read and Command on a write; only the write is a command.
            bool command = isWrite && offset == 7;

            if (IsTracing)
            {
                int kindBit = offset == 0 ? KindData : command ? KindCommand : isWrite ? KindWrite : KindRead;
                int drive = _bus.SelectedDriveNumber;
                // Before the record is made, so that an end is known when its record comes.
                ulong time = Now();
                _transfers.Access(offset, value, isWrite, drive, _driveMask, _bus.HasDevice(drive), _transfers.Book.NextRecord, time);
                if ((_kindMask & kindBit) != 0 && (_registerMask & (1 << offset)) != 0 && (_driveMask & (1 << drive)) != 0)
                {
                    BusActivityKind kind = command ? BusActivityKind.Command : isWrite ? BusActivityKind.IoWrite : BusActivityKind.IoRead;
                    RecordAt(time, (uint)offset, value, kind, drive);
                }
            }

            ulong position = (ulong)offset;
            if (register == AtaRegister.Data)
            {
                Show(position, BusActivityKind.Data, value);
            }
            else if (command)
            {
                Show(position, BusActivityKind.Command, value);
            }
            else
            {
                Show(position, isWrite ? BusActivityKind.IoWrite : BusActivityKind.IoRead, value);
            }
        }

        // The register bits a filter word names; a register with two names on its two sides
        // (Error / Features, Status / Command) has one offset.
        private static int RegisterBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "data": return 1 << 0;
                case "error":
                case "features": return 1 << 1;
                case "count":
                case "sector-count": return 1 << 2;
                case "lba-low":
                case "sector": return 1 << 3;
                case "lba-mid":
                case "cylinder-low": return 1 << 4;
                case "lba-high":
                case "cylinder-high": return 1 << 5;
                case "drive-head":
                case "device": return 1 << 6;
                case "status":
                case "command": return 1 << 7;
                case "control":
                case "device-control":
                case "alt-status":
                case "alternate-status": return 1 << ControlPosition;
            }
            if (int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 0 && n < RegisterCount)
            {
                return 1 << n;
            }
            return 0;
        }

        // The kind bit a filter word names.
        private static int KindBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "read": return KindRead;
                case "write": return KindWrite;
                case "command": return KindCommand;
                case "data": return KindData;
                default: return 0;
            }
        }

        // The drive bits a filter word names.
        private static int DriveBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "0":
                case "master": return 1;
                case "1":
                case "slave": return 2;
                default: return 0;
            }
        }

        /// <summary>Register name on the read side.</summary>
        /// <param name="position">Register index.</param>
        /// <returns>The name.</returns>
        private static string ReadName(ulong position)
        {
            switch (position)
            {
                case 1: return "Error";
                case 7: return "Status";
                case 8: return "Alternate Status";
                default: return ShortName(position);
            }
        }

        /// <summary>Register name on the write side.</summary>
        /// <param name="position">Register index.</param>
        /// <returns>The name.</returns>
        private static string WriteName(ulong position)
        {
            switch (position)
            {
                case 1: return "Features";
                case 7: return "Command";
                case 8: return "Device Control";
                default: return ShortName(position);
            }
        }

        /// <summary>Register name shared by both directions.</summary>
        /// <param name="position">Register index.</param>
        /// <returns>The name.</returns>
        private static string ShortName(ulong position)
        {
            switch (position)
            {
                case 0: return "Data";
                case 2: return "Sector count";
                case 3: return "LBA low";
                case 4: return "LBA mid";
                case 5: return "LBA high";
                case 6: return "Drive / head";
                default: return "register " + position;
            }
        }

        /// <summary>
        /// A Device Control byte in words (ATA-3, X3T13/2008D revision 7b, 5.2.7): bit 2 SRST, the
        /// software reset, held while it is one; bit 1 nIEN, the device interrupt enabled when it is
        /// zero. Bit 0 shall be written as zero and bits 7-3 are reserved; a one in them is named.
        /// </summary>
        /// <param name="value">The byte written.</param>
        /// <returns>The words.</returns>
        private static string DeviceControlBits(byte value)
        {
            string text = (value & 0x04) != 0 ? "SRST, software reset held; " : string.Empty;
            text += (value & 0x02) != 0 ? "nIEN, interrupt disabled" : "interrupt enabled";
            if ((value & 0x01) != 0) text += "; bit 0 set, which shall be zero";
            if ((value & 0xF8) != 0) text += "; reserved bits " + (value & 0xF8).ToString("X2", CultureInfo.InvariantCulture) + "h set";
            return text;
        }
    }

    /// <summary>
    /// Reads the accesses on an ATA channel as transfers, one for each command: the computer writes where and how
    /// much, then the command; the data goes over the data port; the Status register says how it went.
    /// </summary>
    /// <remarks>
    /// <para>Written from ATA-3, X3T13/2008D revision 7b: the registers of 5.2, the Error register bits of 5.2.9,
    /// the Status register bits of 5.2.13, the commands of clause 7, the protocols of clause 8 and the
    /// IDENTIFY DEVICE words of 7.7. The PACKET command and the words of IDENTIFY PACKET DEVICE are those of
    /// ATA/ATAPI-4, NCITS 317-1998; the packet of a CD-ROM drive holds a SCSI command.</para>
    /// <para>Nothing is allocated while the machine runs; the words are made when the transfers are read.</para>
    /// </remarks>
    internal sealed class AtaTransferReader : IBusTransferWords
    {
        private const int StepPlace = 1;
        private const int StepCommand = 2;
        private const int StepDataOut = 3;
        private const int StepDataIn = 4;
        private const int StepPacket = 5;
        private const int StepStatus = 6;
        private const int StepError = 7;
        private const int StepReset = 8;

        private const int ResultOk = 0;
        private const int ResultError = 1;
        private const int ResultNotSeen = 2;
        private const int ResultReset = 3;
        private const int ResultNoDrive = 4;

        private const int WorkReset = -2;
        private const int PacketWork = 0x1000;  // plus the SCSI operation code

        // Status register bits (5.2.13).
        private const int Busy = 0x80;
        private const int DataRequest = 0x08;
        private const int Error = 0x01;

        private const int AnswerBytes = 108;    // IDENTIFY words 0 to 53; the sense and INQUIRY data are shorter
        private const int NameBytes = 40;       // words 27 to 46

        private readonly BusTransferBook _book;
        private readonly byte[] _registers = new byte[9];
        private readonly byte[] _answer = new byte[AnswerBytes];
        private readonly byte[] _names = new byte[2 * NameBytes];
        private readonly bool[] _named = new bool[2];
        private readonly bool[] _isCdRom = new bool[2];
        private readonly int[] _unexplained = new int[2];
        private int _answerCount;
        private int _now;
        private int _drive;
        private int _command;
        private long _expected;         // data bytes the command moves; -1 when it is not known
        private long _moved;
        private int _packetLeft;        // packet bytes still to come
        private int _lastStep;
        private long _placeRecord;      // the first register written for the next command; 0 for none
        private ulong _placeTime;
        private int _placeWritten;      // one bit for each register written since then

        /// <summary>Builds a reader.</summary>
        /// <param name="trace">The channel's trace.</param>
        internal AtaTransferReader(IBusTraceSource trace)
        {
            _book = new BusTransferBook(trace, this);
        }

        /// <summary>Gets the transfers and their events.</summary>
        internal BusTransferBook Book => _book;

        /// <summary>The trace joins the channel: what went on unseen in between is not known.</summary>
        internal void StartAgain()
        {
            _now = 0;
            _placeRecord = 0;
            _unexplained.AsSpan().Clear();
        }

        /// <summary>One access. Machine thread.</summary>
        /// <param name="register">The register, 0 to 8.</param>
        /// <param name="value">The byte, or the word of the data port.</param>
        /// <param name="isWrite">The direction.</param>
        /// <param name="drive">The drive that is selected.</param>
        /// <param name="drives">One bit for each drive that is recorded.</param>
        /// <param name="isThere">Whether that drive is fitted.</param>
        /// <param name="record">The number of the record this access gets.</param>
        /// <param name="time">When.</param>
        internal void Access(int register, ushort value, bool isWrite, int drive, int drives, bool isThere, long record, ulong time)
        {
            if (_book.FollowClear())
            {
                StartAgain();
            }
            bool wanted = (drives & (1 << drive)) != 0;
            if (register == 0)
            {
                if (_now != 0 && drive == _drive) Data(value, isWrite, record, time);
                return;
            }
            if (isWrite)
            {
                if (register == 8)
                {
                    if ((value & 0x04) != 0 && (_registers[8] & 0x04) == 0) Reset(record, time);
                    _registers[8] = (byte)value;
                    return;
                }
                if (register != 7)
                {
                    _registers[register] = (byte)value;
                    // A register written a second time takes the place of what was there: a command that starts later is
                    // about the last of each. A drive that is not there gives no reads to tell a look for drives by.
                    if (_placeRecord == 0 || (_placeWritten & (1 << register)) != 0)
                    {
                        _placeWritten = 0;
                        _placeRecord = record;
                        _placeTime = time;
                    }
                    _placeWritten |= 1 << register;
                    return;
                }
                if (_now != 0) End(ResultNotSeen, record, time);
                if (wanted) Begin(value & 0xFF, drive, isThere, record, time);
                _placeRecord = 0;
                return;
            }
            // Only writes after each other, up to the command, say what that command is about: a program that
            // looks for drives writes the same registers and reads them back.
            _placeRecord = 0;
            if (_now == 0 || drive != _drive)
            {
                // The Error register is often read after the Status register told of the error.
                if (register == 1 && wanted && _unexplained[drive] != 0) Explain(value & 0xFF, drive, record, time);
                return;
            }
            if (register == 7 || register == 8)
            {
                Status(value & 0xFF, record, time);
            }
        }

        private void Begin(int command, int drive, bool isThere, long record, ulong time)
        {
            _drive = drive;
            _command = command;
            _moved = 0;
            _answerCount = 0;
            _packetLeft = 0;
            _unexplained[drive] = 0;
            bool place = _placeRecord != 0;
            _now = _book.Store.Open(drive, place ? _placeRecord : record, place ? _placeTime : time);
            ref BusTransferHead head = ref _book.Store.Head(_now);
            head.Work = command;
            bool blocks = IsAboutBlocks(command);
            if (blocks)
            {
                // 5.2.11: a count of 0 is 256 sectors. Bit 6 of the Device/Head register says whether the place is a
                // block number or cylinder, head and sector (5.2.8).
                head.Blocks = _registers[2] == 0 ? 256 : _registers[2];
                if ((_registers[6] & 0x40) != 0)
                {
                    head.Block = ((long)(_registers[6] & 0x0F) << 24) | ((long)_registers[5] << 16) | ((long)_registers[4] << 8) | _registers[3];
                }
                head.Extra = ((long)((_registers[5] << 8) | _registers[4]) << 16) | ((long)(_registers[6] & 0x0F) << 8) | _registers[3];
            }
            if (place && blocks) _book.Store.Step(_now, StepPlace, -1, 0, _placeRecord, _placeTime);
            _book.Store.Step(_now, StepCommand, -1, command, record, time);
            _lastStep = StepCommand;
            _expected = MovesData(command) ? blocks ? head.Blocks * 512 : 512 : 0;
            if (command == 0xA0)
            {
                _packetLeft = 12;
                _expected = -1;
            }
            if (!isThere) End(ResultNoDrive, record, time);
        }

        private void Data(ushort value, bool isWrite, long record, ulong time)
        {
            if (_packetLeft > 0 && isWrite)
            {
                if (_packetLeft == 12) _book.Store.Step(_now, StepPacket, -1, 0, record, time);
                Packet((byte)value, record, time);
                Packet((byte)(value >> 8), record, time);
                return;
            }
            int step = isWrite ? StepDataOut : StepDataIn;
            if (_lastStep != step)
            {
                _book.Store.Step(_now, step, isWrite ? -1 : _drive, 0, record, time);
                _lastStep = step;
            }
            // The low byte of a word is the first byte on the disk.
            _book.Store.Byte(_now, (byte)value, true, isWrite, record, time);
            _book.Store.Byte(_now, (byte)(value >> 8), true, isWrite, record, time);
            _moved += 2;
            if (_answerCount + 1 < AnswerBytes)
            {
                _answer[_answerCount] = (byte)value;
                _answer[_answerCount + 1] = (byte)(value >> 8);
                _answerCount += 2;
            }
            if (!isWrite && _expected > 0 && _moved == _expected)
            {
                // The last word of a read: nothing more comes, whether the computer looks at Status again or not.
                End(ResultOk, record, time);
            }
        }

        private void Packet(byte value, long record, ulong time)
        {
            int at = 12 - _packetLeft;
            _answer[at] = value;
            _packetLeft--;
            _book.Store.Byte(_now, value, false, true, record, time);
            if (_packetLeft > 0) return;
            ref BusTransferHead head = ref _book.Store.Head(_now);
            head.Work = PacketWork + _answer[0];
            ScsiPlainWords.Extent(new ReadOnlySpan<byte>(_answer, 0, 12), out head.Block, out head.Blocks);
            _lastStep = StepPacket;
            _answerCount = 0;
        }

        private void Status(int status, long record, ulong time)
        {
            if ((status & Busy) != 0)
            {
                return;
            }
            if ((status & Error) != 0)
            {
                _book.Store.Step(_now, StepStatus, _drive, status, record, time);
                End(ResultError, record, time);
                return;
            }
            if ((status & DataRequest) != 0 || _packetLeft > 0)
            {
                return;
            }
            if (_expected > 0 && _moved < _expected && !IsByDma(_command))
            {
                // Not busy and no data wanted, and yet not all of it went over: between two blocks.
                return;
            }
            _book.Store.Step(_now, StepStatus, _drive, status, record, time);
            End(ResultOk, record, time);
        }

        private void End(int result, long record, ulong time)
        {
            BusTransferState state = BusTransferState.Done;
            if (result == ResultError)
            {
                // A packet device reports an empty drive or a reset the same way as a fault; the reason comes with
                // the computer's next REQUEST SENSE.
                state = _command == 0xA0 ? BusTransferState.Note : BusTransferState.Problem;
                _unexplained[_drive] = _now;
            }
            else if (result == ResultReset)
            {
                state = BusTransferState.Problem;
            }
            else if (result != ResultOk)
            {
                state = BusTransferState.Note;
            }
            if (result == ResultOk) Learn(record);
            _book.Close(_now, result, state, record, time);
            _now = 0;
        }

        // What an answer says about the drive, or about an earlier command.
        private void Learn(long record)
        {
            if ((_command == 0xEC || _command == 0xA1) && _moved == 512)
            {
                // Words 27 to 46 hold the model number, two characters in a word with the first in the high byte.
                for (int i = 0; i < NameBytes; i += 2)
                {
                    _names[(_drive * NameBytes) + i] = _answer[54 + i + 1];
                    _names[(_drive * NameBytes) + i + 1] = _answer[54 + i];
                }
                bool news = !_named[_drive];
                _named[_drive] = true;
                // Table 29 of ATA/ATAPI-4: word 0 bits 12 to 8 are the SCSI device type of a packet device.
                _isCdRom[_drive] = _command == 0xA1 && (_answer[1] & 0x1F) == 0x05;
                if (news) _book.Store.Renamed(_drive);
                return;
            }
            ref BusTransferHead head = ref _book.Store.Head(_now);
            if (head.Work == PacketWork + 0x03
                && ScsiPlainWords.TryReadSense(new ReadOnlySpan<byte>(_answer, 0, _answerCount), out int sense))
            {
                head.Cause = sense;
                int earlier = _unexplained[_drive];
                _unexplained[_drive] = 0;
                if (earlier != 0 && _book.Store.Has(earlier))
                {
                    _book.Explain(earlier, sense, ScsiPlainWords.IsNoFault(sense) ? BusTransferState.Note : BusTransferState.Problem, record);
                }
            }
        }

        private void Explain(int error, int drive, long record, ulong time)
        {
            int id = _unexplained[drive];
            if (!_book.Store.Has(id))
            {
                _unexplained[drive] = 0;
                return;
            }
            ref BusTransferHead head = ref _book.Store.Head(id);
            if (head.Work >= PacketWork) return;
            _unexplained[drive] = 0;
            _book.Store.Step(id, StepError, drive, error, record, time);
            _book.Explain(id, error, BusTransferState.Problem, record);
        }

        private void Reset(long record, ulong time)
        {
            if (_now != 0) End(ResultReset, record, time);
            _unexplained.AsSpan().Clear();
            _placeRecord = 0;
            int id = _book.Store.Open(-1, record, time);
            _book.Store.Head(id).Work = WorkReset;
            _book.Store.Step(id, StepReset, -1, 0, record, time);
            _book.Close(id, ResultOk, BusTransferState.Done, record, time);
        }

        private static bool IsAboutBlocks(int command)
        {
            switch (command)
            {
                case 0x20:
                case 0x21:
                case 0x30:
                case 0x31:
                case 0x40:
                case 0x41:
                case 0xC4:
                case 0xC5:
                case 0xC8:
                case 0xC9:
                case 0xCA:
                case 0xCB: return true;
                default: return false;
            }
        }

        private static bool MovesData(int command)
        {
            return (IsAboutBlocks(command) && command != 0x40 && command != 0x41) || command == 0xEC || command == 0xA1;
        }

        private static bool IsByDma(int command)
        {
            return command >= 0xC8 && command <= 0xCB;
        }

        // ── Words ──

        /// <summary>What a drive is called.</summary>
        /// <param name="member">Its number; -1 for the computer.</param>
        /// <returns>The name, e.g. <c>disk 0</c>.</returns>
        internal string MemberName(int member)
        {
            if (member < 0 || member > 1) return "computer";
            string number = member.ToString(CultureInfo.InvariantCulture);
            return _isCdRom[member] ? "CD-ROM drive " + number : (_named[member] ? "disk " : "drive ") + number;
        }

        /// <summary>Gives the computer and the drives that are fitted.</summary>
        /// <param name="bus">The channel.</param>
        /// <param name="into">Is emptied and filled.</param>
        internal void ReadMembers(AtaBus bus, List<BusMember> into)
        {
            _book.FollowClear();
            into.Clear();
            bool works = _now != 0 && _book.Store.Has(_now);
            into.Add(new BusMember(-1, "Computer", string.Empty, works ? "talks with " + MemberName(_drive) : "asks for nothing now", works) { Kind = BusMemberKind.Computer });
            for (int i = 0; i < 2; i++)
            {
                if (!bus.HasDevice(i)) continue;
                bool busy = works && _drive == i;
                string state = !busy ? "waits to be called" : _lastStep == StepDataIn ? "sends data" : _lastStep == StepDataOut ? "takes data" : "works on a command";
                into.Add(new BusMember(i, Capital(MemberName(i)), NameOf(i), state, busy) { Kind = _isCdRom[i] ? BusMemberKind.CdRom : BusMemberKind.Disk });
            }
        }

        /// <inheritdoc/>
        public void TransferInWords(in BusTransferHead head, BusTransfer transfer)
        {
            if (head.Work == WorkReset)
            {
                transfer.What = "The computer resets both drives";
                transfer.Result = "done";
                return;
            }
            transfer.What = Capital(MemberName(head.Member)) + ": " + ScsiPlainWords.Heading(Ask(in head));
            if (head.Blocks >= 0)
            {
                transfer.Work = head.Work >= PacketWork ? ScsiPlainWords.Work(head.Work - PacketWork, head.Block)
                    : head.Work == 0x40 || head.Work == 0x41 ? string.Empty
                    : (head.Work & 0xF0) == 0x30 || head.Work == 0xC5 || head.Work == 0xCA || head.Work == 0xCB ? "written" : "read";
                // A place given as cylinder, head and sector is not a block number.
                if (head.Block < 0) transfer.Work = string.Empty;
            }
            if (IsByDma(head.Work))
            {
                transfer.How = "by DMA: the bytes went past the data port and are not in the recording";
            }
            if (!transfer.IsFinished) return;
            switch (head.Result)
            {
                case ResultError:
                    transfer.Cause = head.Work >= PacketWork
                        ? head.Cause >= 0 ? ScsiPlainWords.Cause(head.Cause) : "The drive reports a condition. The computer has not asked for the reason, or not yet."
                        : head.Cause >= 0 ? Cause(head.Cause) : "The drive reports an error. The computer has not read the reason, or not yet.";
                    transfer.Result = transfer.Cause;
                    break;
                case ResultReset:
                    transfer.Cause = "The computer reset the drives before the work was done.";
                    transfer.Result = "broken off by a reset";
                    break;
                case ResultNotSeen:
                    transfer.Cause = "The computer gave the next command without reading how this one ended.";
                    transfer.Result = "its end was not looked at";
                    break;
                case ResultNoDrive:
                    transfer.Cause = "No drive is fitted there.";
                    transfer.Result = "nobody answers";
                    break;
                default:
                    bool named = (head.Work == 0xEC || head.Work == 0xA1) && head.Member >= 0 && _named[head.Member];
                    transfer.Result = named ? NameOf(head.Member)
                        : head.Work == PacketWork + 0x03 && head.Cause >= 0 ? ScsiPlainWords.Cause(head.Cause)
                        : head.Work == PacketWork ? "it is ready" : "OK";
                    break;
            }
        }

        /// <inheritdoc/>
        public string StepInWords(in BusTransferHead head, in BusTransferMark mark, ReadOnlySpan<byte> bytes)
        {
            switch (mark.Code)
            {
                case StepPlace: return "says where and how much: " + Count(head.Blocks, "block") + " from " + Place(in head);
                case StepCommand: return "gives the command: " + Ask(in head) + " (" + AtaBusSniffer.DecodeCommand((byte)mark.Value) + ")";
                case StepPacket: return "sends the packet with the command: " + ScsiPlainWords.Ask(head.Work - PacketWork, 5, head.Block, head.Blocks);
                case StepDataOut:
                case StepDataIn: return "sends " + Count(mark.Bytes, "byte") + " of data";
                case StepStatus: return (mark.Value & Error) != 0
                    ? "says that something went wrong (Status " + Hex(mark.Value) + ")"
                    : "says that it is done (Status " + Hex(mark.Value) + ")";
                case StepError: return "says why: " + Cause(mark.Value) + " (Error " + Hex(mark.Value) + ")";
                case StepReset: return "resets the drives (SRST in Device Control)";
                default: return string.Empty;
            }
        }

        private static string Ask(in BusTransferHead head)
        {
            if (head.Work >= PacketWork) return ScsiPlainWords.Ask(head.Work - PacketWork, 5, head.Block, head.Blocks);
            string blocks = Count(head.Blocks, "block") + " from " + Place(in head);
            switch (head.Work)
            {
                case 0x20:
                case 0x21:
                case 0xC4:
                case 0xC8:
                case 0xC9: return "read " + blocks;
                case 0x30:
                case 0x31:
                case 0xC5:
                case 0xCA:
                case 0xCB: return "write " + blocks;
                case 0x40:
                case 0x41: return "check " + blocks;
                case 0x90: return "test itself";
                case 0x91: return "set how many heads and sectors it has";
                case 0xA0: return "a command in a packet";
                case 0xA1:
                case 0xEC: return "say what it is";
                case 0xC6: return "set how many blocks go over at a time";
                case 0xE0:
                case 0x94: return "stop its motor now";
                case 0xE1:
                case 0x95: return "start its motor now";
                case 0xE5:
                case 0x98: return "say if its motor runs";
                case 0xE7: return "put everything it holds in its memory on the disk";
                case 0xEF: return "change its settings";
                default:
                    if ((head.Work & 0xF0) == 0x10) return "go back to the first track";
                    if ((head.Work & 0xF0) == 0x70) return "move to another place";
                    return "command " + Hex(head.Work);
            }
        }

        private static string Place(in BusTransferHead head)
        {
            if (head.Block >= 0) return "block " + head.Block.ToString("N0", CultureInfo.InvariantCulture);
            return "cylinder " + (head.Extra >> 16).ToString("N0", CultureInfo.InvariantCulture)
                + ", head " + ((head.Extra >> 8) & 0xFF).ToString(CultureInfo.InvariantCulture)
                + ", sector " + (head.Extra & 0xFF).ToString(CultureInfo.InvariantCulture);
        }

        // Error register bits (5.2.9).
        private static string Cause(int error)
        {
            if ((error & 0x40) != 0) return "The data at this place cannot be read.";
            if ((error & 0x10) != 0) return "The drive did not find the place.";
            if ((error & 0x01) != 0) return "The drive found the place, but not the data.";
            if ((error & 0x02) != 0) return "The drive did not find its first track.";
            if ((error & 0x20) != 0) return "The disc was changed.";
            if ((error & 0x08) != 0) return "Somebody asks for the disc to be taken out.";
            if ((error & 0x04) != 0) return "The drive does not take this command, or broke it off.";
            return "The drive does not say why.";
        }

        private string NameOf(int drive)
        {
            if (!_named[drive]) return string.Empty;
            System.Text.StringBuilder name = new System.Text.StringBuilder(NameBytes);
            for (int i = 0; i < NameBytes; i++)
            {
                byte b = _names[(drive * NameBytes) + i];
                char c = b > 0x20 && b < 0x7F ? (char)b : ' ';
                if (c == ' ' && (name.Length == 0 || name[name.Length - 1] == ' ')) continue;
                name.Append(c);
            }
            return name.ToString().TrimEnd();
        }

        private static string Hex(int value)
        {
            return value.ToString("X2", CultureInfo.InvariantCulture) + "h";
        }

        private static string Count(long count, string what)
        {
            return count.ToString("N0", CultureInfo.InvariantCulture) + " " + what + (count == 1 ? string.Empty : "s");
        }

        private static string Capital(string words)
        {
            return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words.Substring(1);
        }
    }
}
