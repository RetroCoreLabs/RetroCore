//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Common;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// A SCSI bus's one trace: the bus activity window's source and the recorder the <c>bus.*</c> commands
    /// and the MCP tools use. Every control-signal edge, and every byte handed over on the REQ/ACK
    /// handshake, with the bus phase.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For the window: one position per bus phase (the low three control bits, DATA OUT through MESSAGE
    /// IN), a <see cref="BusActivityKind.Control"/> sample on every control edge and a
    /// <see cref="BusActivityKind.Data"/> sample for each byte handed over.
    /// </para>
    /// <para>
    /// For the trace, each record has Address = the phase (0-7), and: a control edge has Kind =
    /// <see cref="BusActivityKind.Control"/>, Value = the control lines after the edge
    /// (<see cref="SCSIControl"/> bits) and Member = the byte on the data lines at that moment, which
    /// during selection holds the initiator's and the target's id bits; a byte has Kind =
    /// <see cref="BusActivityKind.Data"/>, Value = the byte and Member = the byte's place in its phase in
    /// the bits from 4 up, and the target's id in bits 3-0, 15 when the target is not known.
    /// </para>
    /// <para>
    /// The target: the bus does not say which device drives a line, so the trace works it out from what is
    /// on the data lines. In arbitration (BSY without SEL) one id bit is the arbitrating device; at
    /// selection (SEL without BSY) the data lines hold that id and the target's. A selection with one id
    /// bit and no arbitration (SCSI-1) names the target alone. In a reselection (SEL with I/O) the
    /// arbitrating device is the target. Anything else (two devices arbitrating, no arbitration and two
    /// ids) leaves the target unknown, and a <c>target:</c> filter then leaves those records out. Edges
    /// before the selection belong to no target yet.
    /// </para>
    /// <para>
    /// A byte is counted on the ACK rising edge while REQ is asserted, which is when DATA is valid for both
    /// target-driven (IN) and initiator-driven (OUT) phases; the same rule the sniffer uses.
    /// </para>
    /// <para>
    /// Built on the bus's shareable <see cref="SCSIBus.OnBusActivity"/> event, joined only while the trace
    /// records or a window watches (<see cref="TracedBusActivitySourceBase"/>). The first byte of a COMMAND
    /// phase is named when the trace is read (the SCSI-2 operation codes, X3.131-1994), and so are the
    /// first STATUS and MESSAGE bytes.
    /// </para>
    /// <para>
    /// When a COMMAND phase ends, one record of kind <see cref="BusActivityKind.Command"/> follows its
    /// bytes: Address = 2 (COMMAND), Value = the number of bytes handed over in bits 15-0 and the
    /// target's id in the bits from 16 up, Member = the block's number in this source's store of kept blocks. The block's bytes are kept raw (the last
    /// <see cref="KeptBlocks"/> blocks) and read as the logical unit, block address and length only when
    /// the trace is read (<see cref="ScsiCommandBlockWords"/>).
    /// </para>
    /// <para>
    /// While it records, the same edges go to a <see cref="ScsiTransferReader"/>, which tells them as
    /// transfers: one for each command, from the call of the device to its last message.
    /// </para>
    /// </remarks>
    public sealed class ScsiBusActivitySource : TracedBusActivitySourceBase, IBusTransferSource, IBusEventSource, IBusMemberSource, IBusFilterFields
    {
        // The keys this bus's own recording test takes as keeping terms.
        private static readonly string[] s_ownFilterKeys = { "kind", "phase", "target" };

        // What this bus can filter on, in the order of the Field* constants. The number of phase: is the phase as the
        // three lines MSG, C/D and I/O give it (0 to 7, as PhaseBits names them).
        private static readonly BusFilterField[] s_filterFields =
        {
            BusFilterField.OfNames("kind", "what was recorded", new[]
            {
                new BusFilterValue("control", 1L << FieldKindControl, "a signal edge", "lines"),
                new BusFilterValue("data", 1L << FieldKindData, "a byte handed over", "byte", "bytes"),
                new BusFilterValue("command", 1L << FieldKindCommand, "a whole command block", "commands", "cdb"),
            }),
            BusFilterField.OfNames("phase", "the bus phase", new[]
            {
                new BusFilterValue("data-out", 1L << 0, "data to the device", "0"),
                new BusFilterValue("data-in", 1L << 1, "data from the device", "1"),
                new BusFilterValue("command", 1L << 2, "the command block", "2"),
                new BusFilterValue("status", 1L << 3, "the status byte", "3"),
                new BusFilterValue("4", 1L << 4, string.Empty),
                new BusFilterValue("5", 1L << 5, string.Empty),
                new BusFilterValue("msg-out", 1L << 6, "a message to the device", "message-out", "6"),
                new BusFilterValue("msg-in", 1L << 7, "a message from the device", "message-in", "7"),
            }),
            BusFilterField.OfDecimal("target", "the SCSI id of the selected device; a signal edge does not carry it", 0, 7, "who", "device"),
            BusFilterField.OfHex("value", "the byte handed over", 0, 0xFF),
        };

        private const int FieldKind = 0;
        private const int FieldPhase = 1;
        private const int FieldTarget = 2;
        private const int FieldValue = 3;

        private const int FieldKindControl = 0;
        private const int FieldKindData = 1;
        private const int FieldKindCommand = 2;

        /// <summary>
        /// Phases are the low three control bits.
        /// </summary>
        private const int PhaseCount = 8;

        private const int KindControl = 1;
        private const int KindData = 2;
        private const int KindCommand = 4;

        /// <summary>
        /// How many command blocks are kept for the trace to read; a power of two.
        /// </summary>
        private const int KeptBlocks = 65536;

        /// <summary>
        /// The bytes of a command block that are kept; SCSI-2 blocks are at most 12.
        /// </summary>
        private const int BlockBytes = 16;

        private readonly SCSIBus _bus;
        private readonly SCSIBus.SCSIBusActivity _handler;
        private int _kindMask = KindControl | KindData | KindCommand;
        private int _phaseMask = 0xFF;
        private int _targetMask = 0xFF;
        private bool _targetFiltered;

        // Emulation thread only: who holds the bus, and where in the phase the next byte falls.
        private uint _arbitrationIds;
        private int _target = UnknownTarget;
        private uint _lastPhase = uint.MaxValue;
        private int _byteIndex;

        // Emulation thread only: the COMMAND phase being carried.
        private readonly byte[] _block = new byte[BlockBytes];
        private int _blockCount;

        // The kept command blocks, written on the emulation thread and read by DescribeRecord. A
        // slot is only written again KeptBlocks blocks later, and its number says which block it
        // holds, so a record whose block was written over says so instead of showing another's.
        // Made on the first block recorded (about 1.3 MB), so a bus that is never traced costs nothing.
        private KeptBlockStore? _store;
        private readonly ScsiTransferReader _transfers;
        private int _nextBlockNumber = 1;

        /// <summary>
        /// Member's target field when the target is not known.
        /// </summary>
        private const int UnknownTarget = 15;

        /// <summary>
        /// Build the source over a bus.
        /// </summary>
        /// <param name="name">
        /// Picker name, normally "SCSI".
        /// </param>
        /// <param name="bus">
        /// The bus.
        /// </param>
        public ScsiBusActivitySource(string name, SCSIBus bus)
            : base(name, "Phase", PhaseCount, BusActivityKind.Control | BusActivityKind.Data, ringCapacity: 4096)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _handler = OnEdge;
            _transfers = new ScsiTransferReader(this);
        }

        /// <inheritdoc/>
        public IReadOnlyList<BusTransfer> Transfers => _transfers.Book.Read();

        /// <inheritdoc/>
        public string EventHelp => BusTransferBook.EventHelp;

        /// <inheritdoc/>
        public override string FilterHelp =>
            "kind:control,data,command (control = every signal edge, data = the bytes handed over, command = each command block read as block address and length)  " +
            "phase:data-out,data-in,command,status,msg-out,msg-in (or 0-7)  target:0-7 (the selected device). Example: kind:data phase:command target:0";

        /// <inheritdoc/>
        public string MemberName(int member) => _transfers.MemberName(member);

        /// <inheritdoc/>
        public void ReadMembers(List<BusMember> into) => _transfers.ReadMembers(into);

        /// <inheritdoc/>
        public bool CheckEventTerm(in BusTraceFilterTerm term, out string error)
        {
            if (term.Key != "text" && (_kindMask & KindData) == 0)
            {
                error = "The trace's filter (" + FilterText + ") leaves out the bytes that '" + term.Key + "' needs.";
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
        public override string DescribePosition(ulong position)
        {
            if (position >= PhaseCount) return "phase " + position;
            string[] names = _bus.ScsiPhaseDescription;
            string name = (int)position < names.Length ? names[(int)position] : string.Empty;
            return name == "*" || name.Length == 0 ? "reserved phase " + position : name;
        }

        /// <inheritdoc/>
        public override string DescribeSample(BusActivitySample sample)
        {
            if (sample.Kind == BusActivityKind.Data)
            {
                return DescribePosition(sample.Position) + " byte 0x" + sample.Value.ToString("X2", CultureInfo.InvariantCulture);
            }

            return DescribePosition(sample.Position) + " control 0x" + sample.Value.ToString("X3", CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        public IReadOnlyList<BusFilterField> FilterFields => s_filterFields;

        /// <inheritdoc/>
        public long FilterFieldValue(in BusTraceRecord record, int field)
        {
            // As OnEdge and EndBlock make them. A signal edge: the phase as address, the lines as value, the data
            // byte as member. A byte: the phase as address, the byte as value, its place in the phase times 16
            // plus the target as member. A command block: address 2, the target in bits 16 and up of the value.
            switch (field)
            {
                case FieldKind:
                    return record.Kind == BusActivityKind.Control ? FieldKindControl
                        : record.Kind == BusActivityKind.Data ? FieldKindData
                        : record.Kind == BusActivityKind.Command ? FieldKindCommand : BusRecordFilter.NoValue;
                case FieldPhase:
                    return record.Address & 7;
                case FieldTarget:
                    long target = record.Kind == BusActivityKind.Data ? record.Member & 0xF
                        : record.Kind == BusActivityKind.Command ? (record.Value >> 16) & 0xFF : UnknownTarget;
                    return target == UnknownTarget ? BusRecordFilter.NoValue : target;
                case FieldValue:
                    return record.Kind == BusActivityKind.Data ? record.Value : BusRecordFilter.NoValue;
                default:
                    return BusRecordFilter.NoValue;
            }
        }

        /// <inheritdoc/>
        public override string DescribeRecord(in BusTraceRecord record)
        {
            string phase = DescribePosition(record.Address);
            if (record.Kind == BusActivityKind.Command)
            {
                return DescribeBlock(record);
            }
            if (record.Kind == BusActivityKind.Data)
            {
                int target = record.Member & 0xF;
                int index = record.Member >> 4;
                string meaning = index == 0 ? Meaning(record.Address, (byte)record.Value) : string.Empty;
                return phase + " byte " + record.Value.ToString("X2", CultureInfo.InvariantCulture) + "h"
                    + (meaning.Length > 0 ? " (" + meaning + ")" : string.Empty)
                    + (target == UnknownTarget ? ", target not known" : ", target " + target.ToString(CultureInfo.InvariantCulture));
            }
            return "lines " + LineNames(record.Value) + " (" + phase + "), data lines "
                + (record.Member & 0xFF).ToString("X2", CultureInfo.InvariantCulture) + "h";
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
                case "kind":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (KindBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not a kind the SCSI bus records; use control, data or command.";
                            return false;
                        }
                    }
                    return true;
                case "phase":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (PhaseBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not a SCSI phase; use data-out, data-in, command, status, msg-out, msg-in or 0-7.";
                            return false;
                        }
                    }
                    return true;
                case "target":
                    for (int v = 0; v < values.Length; v++)
                    {
                        if (TargetBits(values[v]) == 0)
                        {
                            error = "'" + values[v] + "' is not a SCSI id; use 0-7.";
                            return false;
                        }
                    }
                    return true;
                default:
                    error = "The SCSI bus filter knows kind:, phase: and target:; '" + term.Key + ":' is not one of them.";
                    return false;
            }
        }

        /// <inheritdoc/>
        protected override void Compile(IReadOnlyList<BusTraceFilterTerm> terms)
        {
            int kinds = KindControl | KindData | KindCommand;
            int phases = 0xFF;
            int targets = 0xFF;
            bool targetFiltered = false;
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
                else if (term.Key == "target")
                {
                    for (int v = 0; v < values.Length; v++) mask |= TargetBits(values[v]);
                    targets &= mask;
                    targetFiltered = true;
                }
                else
                {
                    for (int v = 0; v < values.Length; v++) mask |= PhaseBits(values[v]);
                    phases &= mask;
                }
            }
            _kindMask = kinds;
            _phaseMask = phases;
            _targetMask = targets;
            _targetFiltered = targetFiltered;
        }

        // SCSI-2 operation codes, checked against table D.2 of the SCSI-2 draft X3T9.2/375R revision 10L
        // (the text approved as X3.131-1994): the common direct-access, sequential and CD-ROM ones.
        // Where two device types give one code different names, both are shown (01h REZERO UNIT on
        // a disk, REWIND on a tape; 16h/17h RESERVE UNIT and RELEASE UNIT on a tape; 1Bh LOAD
        // UNLOAD on a tape; 2Bh LOCATE on a tape). 1Bh is "STOP START UNIT" in table D.2 but
        // "START STOP UNIT" in section 9.2.17 and table 141; the section's name is used.
        internal static string CommandName(byte code)
        {
            switch (code)
            {
                case 0x00: return "TEST UNIT READY";
                case 0x01: return "REZERO UNIT / REWIND";
                case 0x03: return "REQUEST SENSE";
                case 0x04: return "FORMAT UNIT";
                case 0x05: return "READ BLOCK LIMITS";
                case 0x07: return "REASSIGN BLOCKS";
                case 0x08: return "READ(6)";
                case 0x0A: return "WRITE(6)";
                case 0x0B: return "SEEK(6)";
                case 0x10: return "WRITE FILEMARKS";
                case 0x11: return "SPACE";
                case 0x12: return "INQUIRY";
                case 0x15: return "MODE SELECT(6)";
                case 0x16: return "RESERVE / RESERVE UNIT";
                case 0x17: return "RELEASE / RELEASE UNIT";
                case 0x19: return "ERASE";
                case 0x1A: return "MODE SENSE(6)";
                case 0x1B: return "START STOP UNIT / LOAD UNLOAD";
                case 0x1C: return "RECEIVE DIAGNOSTIC RESULTS";
                case 0x1D: return "SEND DIAGNOSTIC";
                case 0x1E: return "PREVENT ALLOW MEDIUM REMOVAL";
                case 0x25: return "READ CAPACITY";
                case 0x28: return "READ(10)";
                case 0x2A: return "WRITE(10)";
                case 0x2B: return "SEEK(10) / LOCATE";
                case 0x2F: return "VERIFY(10)";
                case 0x35: return "SYNCHRONIZE CACHE";
                case 0x37: return "READ DEFECT DATA(10)";
                case 0x3B: return "WRITE BUFFER";
                case 0x3C: return "READ BUFFER";
                case 0x42: return "READ SUB-CHANNEL";
                case 0x43: return "READ TOC";
                case 0x55: return "MODE SELECT(10)";
                case 0x5A: return "MODE SENSE(10)";
                case 0xA8: return "READ(12)";
                case 0xAA: return "WRITE(12)";
                default: return "operation code " + code.ToString("X2", CultureInfo.InvariantCulture) + "h";
            }
        }

        // SCSI-2 status byte codes, table 27 of the same draft: bits 5 to 1 carry the code, bits 7, 6
        // and 0 are reserved (table 26), so they are masked off.
        internal static string StatusName(byte status)
        {
            switch (status & 0x3E)
            {
                case 0x00: return "GOOD";
                case 0x02: return "CHECK CONDITION";
                case 0x04: return "CONDITION MET";
                case 0x08: return "BUSY";
                case 0x10: return "INTERMEDIATE";
                case 0x14: return "INTERMEDIATE-CONDITION MET";
                case 0x18: return "RESERVATION CONFLICT";
                case 0x22: return "COMMAND TERMINATED";
                case 0x28: return "QUEUE FULL";
                default: return "status " + status.ToString("X2", CultureInfo.InvariantCulture) + "h";
            }
        }

        // SCSI-2 message codes, table 10 of the same draft (the one-byte and two-byte ones), 01h the
        // lead byte of an extended message (table 11), and IDENTIFY (80h-FFh, table 13: bit 6 is
        // DiscPriv, bits 2-0 the LUN).
        internal static string MessageName(byte message)
        {
            if ((message & 0x80) != 0)
            {
                return "IDENTIFY, LUN " + (message & 7).ToString(CultureInfo.InvariantCulture)
                    + ((message & 0x40) != 0 ? ", may disconnect" : string.Empty);
            }
            switch (message)
            {
                case 0x00: return "COMMAND COMPLETE";
                case 0x01: return "EXTENDED MESSAGE";
                case 0x02: return "SAVE DATA POINTER";
                case 0x03: return "RESTORE POINTERS";
                case 0x04: return "DISCONNECT";
                case 0x05: return "INITIATOR DETECTED ERROR";
                case 0x06: return "ABORT";
                case 0x07: return "MESSAGE REJECT";
                case 0x08: return "NO OPERATION";
                case 0x09: return "MESSAGE PARITY ERROR";
                case 0x0A: return "LINKED COMMAND COMPLETE";
                case 0x0B: return "LINKED COMMAND COMPLETE (WITH FLAG)";
                case 0x0C: return "BUS DEVICE RESET";
                case 0x0D: return "ABORT TAG";
                case 0x0E: return "CLEAR QUEUE";
                case 0x0F: return "INITIATE RECOVERY";
                case 0x10: return "RELEASE RECOVERY";
                case 0x11: return "TERMINATE I/O PROCESS";
                case 0x20: return "SIMPLE QUEUE TAG";
                case 0x21: return "HEAD OF QUEUE TAG";
                case 0x22: return "ORDERED QUEUE TAG";
                case 0x23: return "IGNORE WIDE RESIDUE";
                default: return "message " + message.ToString("X2", CultureInfo.InvariantCulture) + "h";
            }
        }

        // What the first byte of a phase means: the operation code, the status or the message.
        private static string Meaning(uint phase, byte b)
        {
            switch (phase)
            {
                case 2: return CommandName(b);
                case 3: return StatusName(b);
                case 6:
                case 7: return MessageName(b);
                default: return string.Empty;
            }
        }

        // The id bit a filter word names.
        private static int TargetBits(string word)
        {
            if (NumberText.TryParse(word, out ulong n) && n < 8)
            {
                return 1 << (int)n;
            }
            return 0;
        }

        // "BSY SEL REQ", or "none" when every line is released.
        private static string LineNames(uint lines)
        {
            if ((lines & (uint)SCSIControl.All) == 0)
            {
                return "none";
            }
            StringBuilder sb = new StringBuilder(40);
            Append(sb, lines, SCSIControl.Reset, "RST");
            Append(sb, lines, SCSIControl.Busy, "BSY");
            Append(sb, lines, SCSIControl.Select, "SEL");
            Append(sb, lines, SCSIControl.Attention, "ATN");
            Append(sb, lines, SCSIControl.Request, "REQ");
            Append(sb, lines, SCSIControl.Acknowledge, "ACK");
            Append(sb, lines, SCSIControl.Message, "MSG");
            Append(sb, lines, SCSIControl.Control, "C/D");
            Append(sb, lines, SCSIControl.Input, "I/O");
            return sb.ToString();
        }

        // Adds one line's name when it is asserted.
        private static void Append(StringBuilder sb, uint lines, SCSIControl line, string name)
        {
            if ((lines & (uint)line) == 0)
            {
                return;
            }
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(name);
        }

        // The kind bit a filter word names.
        private static int KindBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "control":
                case "lines": return KindControl;
                case "data":
                case "byte":
                case "bytes": return KindData;
                case "command":
                case "commands":
                case "cdb": return KindCommand;
                default: return 0;
            }
        }

        // The phase bit a filter word names.
        private static int PhaseBits(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "data-out": return 1 << 0;
                case "data-in": return 1 << 1;
                case "command": return 1 << 2;
                case "status": return 1 << 3;
                case "msg-out":
                case "message-out": return 1 << 6;
                case "msg-in":
                case "message-in": return 1 << 7;
            }
            if (NumberText.TryParse(word, out ulong n) && n < PhaseCount)
            {
                return 1 << (int)n;
            }
            return 0;
        }

        /// <summary>
        /// One control edge. Emulation thread.
        /// </summary>
        /// <param name="previous">
        /// Control state before.
        /// </param>
        /// <param name="current">
        /// Control state after.
        /// </param>
        /// <param name="data">
        /// The data byte on the bus.
        /// </param>
        private void OnEdge(SCSIControl previous, SCSIControl current, byte data)
        {
            // Bitwise, never HasFlag: this runs on every edge.
            uint phase = (uint)current & 7u;
            bool ackRose = ((uint)previous & (uint)SCSIControl.Acknowledge) == 0 && ((uint)current & (uint)SCSIControl.Acknowledge) != 0;
            bool reqHeld = ((uint)current & (uint)SCSIControl.Request) != 0;
            bool isByte = ackRose && reqHeld;
            // One moment for all that is made of this edge.
            ulong time = IsTracing ? Now() : 0;
            if (_blockCount > 0 && phase != 2u)
            {
                // The COMMAND phase has ended (another phase, or the bus went free).
                EndBlock(time);
            }
            Follow(current, data);
            int index = 0;
            if (isByte)
            {
                if (phase != _lastPhase)
                {
                    _lastPhase = phase;
                    _byteIndex = 0;
                }
                index = _byteIndex++;
                if (phase == 2u)
                {
                    if (index == 0) _blockCount = 0;
                    if (index < BlockBytes) _block[index] = data;
                    _blockCount = index + 1;
                }
            }

            bool targetPasses = !_targetFiltered || (_target != UnknownTarget && (_targetMask & (1 << _target)) != 0);
            bool phasePasses = (_phaseMask & (1 << (int)phase)) != 0;
            bool control = targetPasses && phasePasses && (_kindMask & KindControl) != 0;
            if (IsTracing)
            {
                // Before the records are made, so that an end is known when its record comes. A byte's own
                // record follows the one of its edge.
                _transfers.Edge((uint)previous, (uint)current, data, isByte, _target == UnknownTarget ? -1 : _target,
                    _targetFiltered ? _targetMask : 0xFF, _transfers.Book.NextRecord + (isByte && control ? 1 : 0), time);
            }
            if (IsTracing && targetPasses && phasePasses)
            {
                if (control)
                {
                    RecordAt(time, phase, (uint)current, BusActivityKind.Control, data);
                }
                if (isByte && (_kindMask & KindData) != 0)
                {
                    RecordAt(time, phase, data, BusActivityKind.Data, (index << 4) | _target);
                }
            }

            Show(phase, BusActivityKind.Control, (uint)current);
            if (isByte)
            {
                Show(phase, BusActivityKind.Data, data);
            }
        }

        // Records the command block just carried, if the filter lets it through, and starts afresh.
        private void EndBlock(ulong time)
        {
            int count = _blockCount;
            _blockCount = 0;
            bool targetPasses = !_targetFiltered || (_target != UnknownTarget && (_targetMask & (1 << _target)) != 0);
            if (!IsTracing || !targetPasses || (_phaseMask & (1 << 2)) == 0 || (_kindMask & KindCommand) == 0)
            {
                return;
            }
            KeptBlockStore store = _store ?? (_store = new KeptBlockStore());
            int number = _nextBlockNumber++;
            int slot = number & (KeptBlocks - 1);
            int kept = count < BlockBytes ? count : BlockBytes;
            System.Threading.Volatile.Write(ref store.Number[slot], 0);
            Array.Copy(_block, 0, store.Bytes, slot * BlockBytes, kept);
            store.Count[slot] = count;
            System.Threading.Volatile.Write(ref store.Number[slot], number);
            RecordAt(time, 2u, (uint)count | ((uint)_target << 16), BusActivityKind.Command, number);
        }

        // A command record in words.
        private string DescribeBlock(in BusTraceRecord record)
        {
            int target = (int)(record.Value >> 16) & 0xF;
            string who = target == UnknownTarget ? "target not known" : "target " + target.ToString(CultureInfo.InvariantCulture);
            int number = record.Member;
            int slot = number & (KeptBlocks - 1);
            KeptBlockStore? store = System.Threading.Volatile.Read(ref _store);
            if (store == null || System.Threading.Volatile.Read(ref store.Number[slot]) != number)
            {
                return "COMMAND block, " + who + ": its bytes are no longer kept (only the last "
                    + KeptBlocks.ToString(CultureInfo.InvariantCulture) + " blocks are)";
            }
            int count = store.Count[slot];
            int kept = count < BlockBytes ? count : BlockBytes;
            ReadOnlySpan<byte> block = new ReadOnlySpan<byte>(store.Bytes, slot * BlockBytes, kept);
            string name = kept > 0 ? CommandName(block[0]) : string.Empty;
            return "COMMAND block " + (name.Length > 0 ? name : (kept > 0 ? "operation " + block[0].ToString("X2", CultureInfo.InvariantCulture) + "h" : "with no bytes"))
                + ", " + who + ": " + ScsiCommandBlockWords.Describe(block, count);
        }

        // Keeps the arbitrating id and the target up to date from the lines and the data byte.
        private void Follow(SCSIControl current, byte data)
        {
            uint lines = (uint)current;
            bool bsy = (lines & (uint)SCSIControl.Busy) != 0;
            bool sel = (lines & (uint)SCSIControl.Select) != 0;
            if (!bsy && !sel)
            {
                // Bus free: nobody holds it.
                _arbitrationIds = 0;
                _target = UnknownTarget;
                _lastPhase = uint.MaxValue;
                return;
            }
            if (bsy && !sel)
            {
                // Arbitration, until a target is selected; after that BSY alone is the target's.
                if (_target == UnknownTarget && data != 0) _arbitrationIds = data;
                return;
            }
            if (bsy || data == 0)
            {
                return;
            }

            // SEL without BSY: a selection, or with I/O a reselection.
            _lastPhase = uint.MaxValue;
            bool arbitrated = _arbitrationIds != 0 && (_arbitrationIds & (_arbitrationIds - 1)) == 0 && (data & _arbitrationIds) != 0;
            uint id;
            if ((lines & (uint)SCSIControl.Input) != 0)
            {
                id = arbitrated ? _arbitrationIds : 0;
            }
            else if (arbitrated)
            {
                id = data & ~_arbitrationIds;
            }
            else
            {
                id = _arbitrationIds == 0 ? (uint)data : 0u;
            }
            _target = id != 0 && (id & (id - 1)) == 0 ? System.Numerics.BitOperations.TrailingZeroCount(id) : UnknownTarget;
        }

        /// <summary>
        /// The kept command blocks: their bytes, how many bytes each phase carried, and which block a slot
        /// holds (0 while it is being written).
        /// </summary>
        private sealed class KeptBlockStore
        {
            /// <summary>
            /// The bytes, <see cref="BlockBytes"/> per slot.
            /// </summary>
            public readonly byte[] Bytes = new byte[KeptBlocks * BlockBytes];

            /// <summary>
            /// The bytes the phase carried, per slot.
            /// </summary>
            public readonly int[] Count = new int[KeptBlocks];

            /// <summary>
            /// The block number a slot holds.
            /// </summary>
            public readonly int[] Number = new int[KeptBlocks];
        }
    }

    /// <summary>
    /// Reads the edges of a SCSI bus as transfers, one for each command: the computer calls a device, hands
    /// it the command, the data goes over, and the device says how it went.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from the SCSI-2 draft X3T9.2/375R revision 10L: the phases of 6.1 (bus free, arbitration,
    /// selection, reselection, and the information transfer phases of table 8), the messages of 6.6, the
    /// status byte of 7.3, and the contingent allegiance of 7.6: after CHECK CONDITION the device keeps the
    /// reason until the computer's next command to it, which is normally REQUEST SENSE.
    /// </para>
    /// <para>
    /// Nothing is allocated while the machine runs; the words are made when the transfers are read.
    /// </para>
    /// </remarks>
    internal sealed class ScsiTransferReader : IBusTransferWords
    {
        // The steps.
        private const int StepCall = 1;
        private const int StepAnswer = 2;
        private const int StepMessageOut = 3;
        private const int StepCommand = 4;
        private const int StepDataOut = 5;
        private const int StepDataIn = 6;
        private const int StepStatus = 7;
        private const int StepMessageIn = 8;
        private const int StepLetGo = 9;
        private const int StepCallBack = 10;
        private const int StepReset = 11;

        // How a transfer ended: a status byte of 0 to FFh, or one of these.
        private const int ResultNoAnswer = 0x100;
        private const int ResultReset = 0x101;
        private const int ResultLeftEarly = 0x102;
        private const int ResultCalledOff = 0x103;

        private const int CommandNotKnown = -1;
        private const int CommandBusReset = -2;

        private const int Targets = 8;
        private const int WaitingSlots = 32;
        private const int AnswerBytes = 36;

        private const uint Free = (uint)(SCSIControl.Busy | SCSIControl.Select);

        private readonly BusTransferBook _book;
        private readonly int[] _types = new int[Targets];
        private readonly byte[] _names = new byte[Targets * AnswerBytes];
        private readonly bool[] _seen = new bool[Targets];

        // A transfer whose device let go of the bus and will call back, by device.
        private readonly int[] _waiting = new int[WaitingSlots];
        private readonly int[] _waitingUnit = new int[WaitingSlots];

        // The last transfer of a device that ended with CHECK CONDITION and is not explained yet; 0 for none.
        private readonly int[] _unexplained = new int[Targets];

        private readonly byte[] _answer = new byte[AnswerBytes];
        private readonly byte[] _command = new byte[12];
        private int _answerCount;
        private int _commandCount;

        private int _now;               // the transfer on the bus; 0 for none
        private int _target;
        private int _unit;              // logical unit and queue tag of the transfer on the bus
        private uint _phase;            // the phase of the last byte; 8 when a new step must start
        private int _messageBytesLeft;  // bytes of a message that are still to come
        private int _messageCode;
        private int _status;            // -1 until the status byte came
        private bool _answered;
        private bool _letsGo;
        private bool _calledBack;
        private bool _complete;
        private bool _calledOff;
        private bool _explains;         // a REQUEST SENSE for the transfer in _unexplained

        private const string LetGoWords = "lets go of the bus while it works, so that others can use it";

        /// <summary>
        /// Builds a reader.
        /// </summary>
        /// <param name="trace">
        /// The bus's trace.
        /// </param>
        internal ScsiTransferReader(IBusTraceSource trace)
        {
            _book = new BusTransferBook(trace, this);
            _types.AsSpan().Fill(ScsiPlainWords.UnknownType);
        }

        /// <summary>
        /// Gets the transfers and their events.
        /// </summary>
        internal BusTransferBook Book => _book;

        /// <inheritdoc/>
        public void TransferInWords(in BusTransferHead head, BusTransfer transfer)
        {
            if (head.Work == CommandBusReset)
            {
                transfer.What = "The bus is reset: every device starts afresh";
                transfer.Result = "done";
                return;
            }
            int type = head.Member >= 0 && head.Member < Targets ? _types[head.Member] : ScsiPlainWords.UnknownType;
            string who = Capital(MemberName(head.Member));
            bool onlyCalled = transfer.IsFinished ? head.Result == ResultNoAnswer : head.Work == CommandNotKnown;
            transfer.What = onlyCalled
                ? "The computer calls number " + head.Member.ToString(CultureInfo.InvariantCulture)
                : who + ": " + (head.Work == CommandNotKnown && head.Result != ResultCalledOff && transfer.IsFinished
                    ? "work that began before the recording"
                    : ScsiPlainWords.Heading(ScsiPlainWords.Ask(head.Work, type, head.Block, head.Blocks)));
            transfer.Work = ScsiPlainWords.Work(head.Work, type == 0x01 ? -1 : head.Block);
            if (!transfer.IsFinished) return;
            int count = 0;
            for (int i = 0; i < transfer.Steps.Count; i++)
            {
                if (transfer.Steps[i].Text == LetGoWords) count++;
            }
            if (count > 0)
            {
                transfer.How = "the bus was free " + (count == 1 ? "once" : count.ToString(CultureInfo.InvariantCulture) + " times") + " while it worked";
            }
            transfer.Result = Result(in head, transfer);
        }

        /// <inheritdoc/>
        public string StepInWords(in BusTransferHead head, in BusTransferMark mark, ReadOnlySpan<byte> bytes)
        {
            string number = head.Member.ToString(CultureInfo.InvariantCulture);
            switch (mark.Code)
            {
                case StepCall: return "calls number " + number + " (selection)";
                case StepAnswer: return "answers";
                case StepCommand:
                    return "gives the command: " + ScsiPlainWords.Ask(head.Work, head.Member >= 0 ? _types[head.Member] : -1, head.Block, head.Blocks)
                        + (head.Work >= 0 ? " (" + ScsiBusActivitySource.CommandName((byte)head.Work) + ")" : string.Empty);
                case StepDataOut: return "sends " + Count(mark.Bytes) + " of data";
                case StepDataIn: return "sends " + Count(mark.Bytes) + " of data";
                case StepStatus: return "says how it went: " + Status(mark.Value) + " (" + ScsiBusActivitySource.StatusName((byte)mark.Value) + ")";
                case StepMessageIn:
                case StepMessageOut: return Message(mark.Value, bytes);
                case StepLetGo: return LetGoWords;
                case StepCallBack: return "calls the computer back (reselection)";
                case StepReset: return "pulls the reset line, or a device does; the lines do not say who";
                default: return string.Empty;
            }
        }

        /// <summary>
        /// The trace joins the bus: what went on unseen in between is not known.
        /// </summary>
        internal void StartAgain()
        {
            _now = 0;
            _waiting.AsSpan().Clear();
            _unexplained.AsSpan().Clear();
        }

        /// <summary>
        /// One edge of the control lines. Machine thread.
        /// </summary>
        /// <param name="previous">
        /// The lines before.
        /// </param>
        /// <param name="current">
        /// The lines after.
        /// </param>
        /// <param name="data">
        /// The byte on the data lines.
        /// </param>
        /// <param name="isByte">
        /// Whether a byte is handed over with this edge.
        /// </param>
        /// <param name="target">
        /// The device that has the bus; -1 when it is not known.
        /// </param>
        /// <param name="targets">
        /// One bit for each device that is recorded.
        /// </param>
        /// <param name="record">
        /// The number of the record this edge gets.
        /// </param>
        /// <param name="time">
        /// When.
        /// </param>
        internal void Edge(uint previous, uint current, byte data, bool isByte, int target, int targets, long record, ulong time)
        {
            if (_book.FollowClear())
            {
                StartAgain();
            }
            uint changed = previous ^ current;
            if (!isByte && (changed & (uint)(SCSIControl.Busy | SCSIControl.Select | SCSIControl.Reset)) == 0 && _now != 0)
            {
                return;
            }
            if ((changed & current & (uint)SCSIControl.Reset) != 0)
            {
                BusReset(record, time);
                return;
            }
            if ((current & Free) == 0)
            {
                if (_now != 0) LeaveBus(record, time);
                return;
            }
            if (target < 0 || (targets & (1 << target)) == 0)
            {
                return;
            }
            bool selecting = (current & (uint)SCSIControl.Select) != 0;
            if (selecting && (current & (uint)SCSIControl.Busy) == 0 && _now == 0)
            {
                Begin(target, (current & (uint)SCSIControl.Input) != 0, record, time);
            }
            if (_now == 0)
            {
                if (isByte)
                {
                    // The recording started in the middle of it.
                    Open(target, record, time);
                    _answered = true;
                }
                else
                {
                    return;
                }
            }
            if (!_answered && (current & (uint)SCSIControl.Busy) != 0)
            {
                // The one that was called pulls BSY (6.1.3.1 and 6.1.4.1).
                _answered = true;
                _seen[target] = true;
                if (!_calledBack) _book.Store.Step(_now, StepAnswer, target, 0, record, time);
            }
            if (isByte)
            {
                Byte(current & 7u, data, record, time);
            }
        }

        // ── Words ──

        /// <summary>
        /// What a device is called.
        /// </summary>
        /// <param name="member">
        /// Its number; -1 for the computer.
        /// </param>
        /// <returns>
        /// The name, e.g. <c>disk 3</c>.
        /// </returns>
        internal string MemberName(int member)
        {
            return member < 0 || member >= Targets
                ? "computer"
                : ScsiPlainWords.DeviceKind(_types[member]) + " " + member.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Gives the computer and the devices that were seen.
        /// </summary>
        /// <param name="into">
        /// Is emptied and filled.
        /// </param>
        internal void ReadMembers(List<BusMember> into)
        {
            _book.FollowClear();
            into.Clear();
            bool works = _now != 0 && _book.Store.Has(_now);
            // Until the device answers the selection there is nobody to talk with.
            string doing = !works ? "asks for nothing now" : (_answered ? "talks with " : "calls ") + MemberName(_target);
            into.Add(new BusMember(-1, "Computer", string.Empty, doing, works) { Kind = BusMemberKind.Computer });
            for (int i = 0; i < Targets; i++)
            {
                if (!_seen[i]) continue;
                string state = "waits to be called";
                bool busy = false;
                if (works && _target == i)
                {
                    busy = true;
                    state = _phase == 0 ? "takes data" : _phase == 1 ? "sends data" : "talks with the computer";
                }
                else if (Waits(i))
                {
                    state = "works, and has let go of the bus";
                }
                into.Add(new BusMember(i, Capital(MemberName(i)), NameOf(i), state, busy) { Kind = KindOf(_types[i]) });
            }
        }

        // The device types of table 46.
        private static BusMemberKind KindOf(int type)
        {
            switch (type)
            {
                case 0x00:
                case 0x04:
                case 0x07: return BusMemberKind.Disk;
                case 0x01: return BusMemberKind.Tape;
                case 0x02: return BusMemberKind.Printer;
                case 0x05: return BusMemberKind.CdRom;
                default: return BusMemberKind.Other;
            }
        }

        private static string Status(int status)
        {
            switch (status & 0x3E)
            {
                case 0x00: return "well";
                case 0x02: return "something is to be looked into";
                case 0x08: return "busy";
                case 0x18: return "kept by another computer";
                case 0x28: return "its list of work is full";
                default: return "another answer";
            }
        }

        private static string Message(int code, ReadOnlySpan<byte> bytes)
        {
            string name = ScsiBusActivitySource.MessageName((byte)code);
            if ((code & 0x80) != 0) return "says which part of the device it is about (" + name + ")";
            switch (code)
            {
                case 0x00: return "says that it is done (" + name + ")";
                case 0x02: return "asks the computer to remember how far the data came (" + name + ")";
                case 0x03: return "asks the computer to go back to where the data was (" + name + ")";
                case 0x04: return "says that it will let go of the bus (" + name + ")";
                case 0x06: return "calls the work off (" + name + ")";
                case 0x07: return "does not take the last message (" + name + ")";
                case 0x08: return "has nothing to say (" + name + ")";
                case 0x0C: return "tells the device to start afresh (" + name + ")";
                // Table 12: the third byte of an extended message is its code; 01h is the synchronous data
                // transfer request, 03h the wide one.
                case 0x01 when bytes.Length > 2 && bytes[2] == 0x01: return "talks about the speed of the data (SYNCHRONOUS DATA TRANSFER REQUEST)";
                case 0x01 when bytes.Length > 2 && bytes[2] == 0x03: return "talks about the width of the data (WIDE DATA TRANSFER REQUEST)";
                case 0x20:
                case 0x21:
                case 0x22: return "gives the work a number, because more than one may wait (" + name + ")";
                default: return "sends a message (" + name + ")";
            }
        }

        private static string Count(int bytes)
        {
            return bytes.ToString("N0", CultureInfo.InvariantCulture) + (bytes == 1 ? " byte" : " bytes");
        }

        private static string Capital(string words)
        {
            return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words.Substring(1);
        }

        private void Open(int target, long record, ulong time)
        {
            _now = _book.Store.Open(target, record, time);
            _book.Store.Head(_now).Work = CommandNotKnown;
            _target = target;
            _unit = 0;
            _phase = 8;
            _messageBytesLeft = 0;
            _status = -1;
            _answered = false;
            _letsGo = false;
            _calledBack = false;
            _complete = false;
            _calledOff = false;
            _explains = false;
            _answerCount = 0;
            _commandCount = 0;
        }

        private void Begin(int target, bool callsBack, long record, ulong time)
        {
            if (!callsBack)
            {
                Open(target, record, time);
                _book.Store.Step(_now, StepCall, -1, target, record, time);
                return;
            }
            // A device calls back (6.1.4). Which of its transfers it is about is said by the IDENTIFY message and,
            // with more than one for the same part, by a queue tag message (6.6.7 and 6.6.17).
            int waits = 0;
            for (int i = 0; i < WaitingSlots; i++)
            {
                if (_waiting[i] != 0 && _book.Store.Has(_waiting[i]) && _book.Store.Head(_waiting[i]).Member == target)
                {
                    if (waits == 0 || _waiting[i] < waits) waits = _waiting[i];
                }
            }
            if (waits == 0)
            {
                // It began before the recording.
                Open(target, record, time);
            }
            else
            {
                Resume(waits);
            }
            _calledBack = true;
            _book.Store.Step(_now, StepCallBack, target, 0, record, time);
        }

        private void Resume(int id)
        {
            _now = id;
            _target = _book.Store.Head(id).Member;
            _phase = 8;
            _messageBytesLeft = 0;
            _status = -1;
            _answered = false;
            _letsGo = false;
            _complete = false;
            _calledOff = false;
            _explains = false;
            _answerCount = 0;
            _commandCount = 0;
            for (int i = 0; i < WaitingSlots; i++)
            {
                if (_waiting[i] != id) continue;
                _waiting[i] = 0;
                _unit = _waitingUnit[i];
            }
        }

        // The message named another of the transfers that wait: that one goes on.
        private void Switch(int unit, long record, ulong time)
        {
            if (!_calledBack || unit == _unit) return;
            for (int i = 0; i < WaitingSlots; i++)
            {
                int id = _waiting[i];
                if (id == 0 || _waitingUnit[i] != unit || !_book.Store.Has(id) || _book.Store.Head(id).Member != _target) continue;
                int wrong = _now;
                int wrongUnit = _unit;
                Resume(id);
                _answered = true;
                _calledBack = true;
                Wait(wrong, wrongUnit);
                _book.Store.Step(_now, StepCallBack, _target, 0, record, time);
                return;
            }
        }

        private void Wait(int id, int unit)
        {
            int at = 0;
            for (int i = 0; i < WaitingSlots; i++)
            {
                if (_waiting[i] == 0)
                {
                    at = i;
                    break;
                }
                if (_waiting[i] < _waiting[at]) at = i;
            }
            _waiting[at] = id;
            _waitingUnit[at] = unit;
        }

        private void Byte(uint phase, byte data, long record, ulong time)
        {
            BusTransferStore store = _book.Store;
            bool first = phase != _phase;
            _phase = phase;
            switch (phase)
            {
                case 0:
                    if (first) store.Step(_now, StepDataOut, -1, 0, record, time);
                    store.Byte(_now, data, true, true, record, time);
                    break;
                case 1:
                    if (first) store.Step(_now, StepDataIn, _target, 0, record, time);
                    store.Byte(_now, data, true, false, record, time);
                    if (_answerCount < AnswerBytes) _answer[_answerCount] = data;
                    _answerCount++;
                    break;
                case 2:
                    if (first)
                    {
                        _commandCount = 0;
                        _answerCount = 0;
                        store.Step(_now, StepCommand, -1, 0, record, time);
                    }
                    store.Byte(_now, data, false, true, record, time);
                    if (_commandCount < _command.Length) _command[_commandCount] = data;
                    _commandCount++;
                    Command();
                    break;
                case 3:
                    store.Step(_now, StepStatus, _target, data, record, time);
                    store.Byte(_now, data, false, false, record, time);
                    _status = data & 0x3E;
                    _phase = 8;
                    break;
                case 6:
                case 7:
                    Message(phase == 7, data, record, time);
                    break;
            }
        }

        // The command block so far: what it asks for.
        private void Command()
        {
            ref BusTransferHead head = ref _book.Store.Head(_now);
            if (_commandCount == 1)
            {
                head.Work = _command[0];
                _explains = _command[0] == 0x03 && _unexplained[_target] != 0;
                if (!_explains) _unexplained[_target] = 0;
            }
            if (_commandCount == 6 || _commandCount == 10 || _commandCount == 12)
            {
                ScsiPlainWords.Extent(new ReadOnlySpan<byte>(_command, 0, _commandCount), out head.Block, out head.Blocks);
            }
        }

        private void Message(bool fromDevice, byte data, long record, ulong time)
        {
            bool first = _messageBytesLeft == 0;
            if (first)
            {
                _messageCode = data;
                _book.Store.Step(_now, fromDevice ? StepMessageIn : StepMessageOut, fromDevice ? _target : -1, data, record, time);
                // Table 9: 01h is an extended message, whose second byte says how many follow; 20h to 2Fh have
                // one byte more; all others are one byte.
                _messageBytesLeft = data == 0x01 ? -1 : data >= 0x20 && data <= 0x2F ? 1 : 0;
            }
            else if (_messageBytesLeft < 0)
            {
                _messageBytesLeft = data == 0 ? 256 : data;
            }
            else
            {
                _messageBytesLeft--;
                if (_messageCode >= 0x20 && _messageCode <= 0x22)
                {
                    // A queue tag: it belongs to the work, so it names the transfer together with the unit.
                    int unit = (_unit & 7) | (data << 8) | 0x10000;
                    Switch(unit, record, time);
                    _unit = unit;
                }
            }
            _book.Store.Byte(_now, data, false, !fromDevice, record, time);
            if (!first) return;
            if ((data & 0x80) != 0)
            {
                int unit = data & 7;
                if (fromDevice && unit != (_unit & 7)) Switch(unit, record, time);
                else if (!fromDevice) _unit = unit;
            }
            else if (fromDevice && (data == 0x00 || data == 0x0A || data == 0x0B))
            {
                // COMMAND COMPLETE, and the two for a linked command: the status before it is what counts.
                _complete = true;
                End(_status < 0 ? ResultLeftEarly : _status, record, time);
                if (data != 0x00) _commandCount = 0;
            }
            else if (fromDevice && data == 0x04)
            {
                _letsGo = true;
            }
            else if (!fromDevice && (data == 0x06 || data == 0x0C || data == 0x0D || data == 0x0E || data == 0x11))
            {
                _calledOff = true;
            }
        }

        private void LeaveBus(long record, ulong time)
        {
            if (_complete)
            {
                // It ended with its message.
            }
            else if (!_answered)
            {
                End(ResultNoAnswer, record, time);
            }
            else if (_letsGo)
            {
                _book.Store.Step(_now, StepLetGo, _target, 0, record, time);
                Wait(_now, _unit);
            }
            else if (_calledOff)
            {
                End(ResultCalledOff, record, time);
            }
            else if (_status >= 0)
            {
                End(_status, record, time);
            }
            else
            {
                // 6.1.1: a device that leaves the bus without a message that allows it is an unexpected disconnect.
                End(ResultLeftEarly, record, time);
            }
            _now = 0;
        }

        private void End(int result, long record, ulong time)
        {
            BusTransferState state;
            switch (result)
            {
                case 0x00:
                case 0x04:
                case 0x10:
                case 0x14:
                    state = BusTransferState.Done;
                    LearnFromAnswer(record);
                    break;
                case 0x08:                  // BUSY
                case 0x28:                  // QUEUE FULL
                case ResultNoAnswer:
                case ResultCalledOff:
                    state = BusTransferState.Note;
                    break;
                case 0x02:
                case 0x22:
                    // Whether it is a fault is known only when the computer has asked for the reason; until then
                    // it is shown as what the device said it is, a condition to look into.
                    state = BusTransferState.Note;
                    _unexplained[_target] = _now;
                    break;
                default:
                    state = BusTransferState.Problem;
                    break;
            }
            _book.Close(_now, result, state, record, time);
        }

        // What the answer to a command that went well says about the device or about an earlier command.
        private void LearnFromAnswer(long record)
        {
            ref BusTransferHead head = ref _book.Store.Head(_now);
            int count = _answerCount < AnswerBytes ? _answerCount : AnswerBytes;
            ReadOnlySpan<byte> answer = new ReadOnlySpan<byte>(_answer, 0, count);
            switch (head.Work)
            {
                case 0x03:
                    if (!ScsiPlainWords.TryReadSense(answer, out int sense)) break;
                    head.Cause = sense;
                    int earlier = _explains ? _unexplained[_target] : 0;
                    _unexplained[_target] = 0;
                    if (earlier != 0 && _book.Store.Has(earlier))
                    {
                        _book.Explain(earlier, sense, ScsiPlainWords.IsNoFault(sense) ? BusTransferState.Note : BusTransferState.Problem, record);
                    }
                    break;
                case 0x12:
                    // The common answer, not a page of it (table 44, EVPD), and only for a unit that is there
                    // (table 46, qualifier 000).
                    if (count < 1 || (_commandCount > 1 && (_command[1] & 1) != 0)) break;
                    head.Extra = count;
                    head.Extra2 = answer[0];
                    if ((answer[0] & 0xE0) != 0 || (_unit & 7) != 0) break;
                    bool news = _types[_target] != (answer[0] & 0x1F);
                    _types[_target] = answer[0] & 0x1F;
                    if (count >= 32) answer.CopyTo(_names.AsSpan(_target * AnswerBytes, AnswerBytes));
                    if (news) _book.Store.Renamed(_target);
                    break;
                case 0x25:
                    // Table 125: the last block, then the length of a block.
                    if (count < 8) break;
                    head.Extra = ((long)answer[0] << 24) | ((long)answer[1] << 16) | ((long)answer[2] << 8) | answer[3];
                    head.Extra2 = ((long)answer[4] << 24) | ((long)answer[5] << 16) | ((long)answer[6] << 8) | answer[7];
                    break;
            }
        }

        private void BusReset(long record, ulong time)
        {
            if (_now != 0)
            {
                _book.Close(_now, ResultReset, BusTransferState.Problem, record, time);
                _now = 0;
            }
            for (int i = 0; i < WaitingSlots; i++)
            {
                if (_waiting[i] != 0 && _book.Store.Has(_waiting[i]))
                {
                    _book.Close(_waiting[i], ResultReset, BusTransferState.Problem, record, time);
                }
                _waiting[i] = 0;
            }
            _unexplained.AsSpan().Clear();
            int id = _book.Store.Open(-1, record, time);
            _book.Store.Head(id).Work = CommandBusReset;
            _book.Store.Step(id, StepReset, -1, 0, record, time);
            _book.Close(id, 0, BusTransferState.Done, record, time);
        }

        private string Result(in BusTransferHead head, BusTransfer transfer)
        {
            switch (head.Result)
            {
                case ResultNoAnswer:
                    transfer.Cause = "No device answered to number " + head.Member.ToString(CultureInfo.InvariantCulture) + ".";
                    return "nobody answers";
                case ResultReset:
                    transfer.Cause = "The bus was reset before the work was done.";
                    return "broken off by a reset of the bus";
                case ResultLeftEarly:
                    transfer.Cause = "The device left the bus without saying that it was done.";
                    return "ended too early";
                case ResultCalledOff:
                    return "called off by the computer";
                case 0x02:
                case 0x22:
                    transfer.Cause = head.Cause >= 0
                        ? ScsiPlainWords.Cause(head.Cause)
                        : "The device reports a condition. The computer has not asked for the reason, or not yet.";
                    return transfer.Cause;
                case 0x08:
                    transfer.Cause = "The device is busy with other work.";
                    return "the device is busy";
                case 0x28:
                    transfer.Cause = "The device has as much work waiting as it can keep.";
                    return "the device's list of work is full";
                case 0x18:
                    transfer.Cause = "Another computer on the bus has kept the device for itself.";
                    return "kept by another computer";
            }
            if (head.Result != 0 && head.Result != 0x04 && head.Result != 0x10 && head.Result != 0x14)
            {
                return ScsiBusActivitySource.StatusName((byte)head.Result);
            }
            switch (head.Work)
            {
                case 0x00: return "it is ready";
                case 0x03: return head.Cause >= 0 ? ScsiPlainWords.Cause(head.Cause) : "answered; the answer is not in a form that is known here";
                case 0x12:
                    if (head.Extra == 0) return "OK";
                    if ((head.Extra2 & 0xE0) != 0 || (head.Extra2 & 0x1F) == 0x1F) return "there is no such part in the device";
                    string name = head.Member >= 0 ? NameOf(head.Member) : string.Empty;
                    return "a " + ScsiPlainWords.DeviceKind((int)(head.Extra2 & 0x1F)) + (name.Length > 0 ? ": " + name : string.Empty);
                case 0x25:
                    return head.Extra2 == 0
                        ? "OK"
                        : (head.Extra + 1).ToString("N0", CultureInfo.InvariantCulture) + " blocks of " + head.Extra2.ToString("N0", CultureInfo.InvariantCulture) + " bytes";
                default: return "OK";
            }
        }

        private string NameOf(int member)
        {
            return ScsiPlainWords.DeviceName(new ReadOnlySpan<byte>(_names, member * AnswerBytes, AnswerBytes));
        }

        private bool Waits(int member)
        {
            for (int i = 0; i < WaitingSlots; i++)
            {
                if (_waiting[i] != 0 && _book.Store.Has(_waiting[i]) && _book.Store.Head(_waiting[i]).Member == member) return true;
            }
            return false;
        }
    }
}
